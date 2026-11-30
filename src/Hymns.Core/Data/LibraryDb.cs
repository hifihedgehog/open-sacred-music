using System.Globalization;
using System.Text;
using System.Text.Json;
using Hymns.Core.Text;
using Microsoft.Data.Sqlite;

namespace Hymns.Core.Data;

/// <summary>Where files live. Paths stored in the database are "seed:…" (bundled with the app,
/// read-only) or "data:…" (in the user's data folder).</summary>
public sealed class LibraryPaths(string seedFolder, string dataFolder)
{
    public string SeedFolder { get; } = seedFolder;
    public string DataFolder { get; } = dataFolder;
    public string Database => Path.Combine(DataFolder, "library.db");
    public string MusicFolder => Path.Combine(DataFolder, "Music");
    public string DownloadsFolder => Path.Combine(DataFolder, "Downloads");
    public string AudioCacheFolder => Path.Combine(DataFolder, "Audio");

    public string? Resolve(string? location)
    {
        if (string.IsNullOrEmpty(location)) return null;
        if (location.StartsWith("seed:", StringComparison.Ordinal)) return Path.Combine(SeedFolder, location[5..].Replace('/', Path.DirectorySeparatorChar));
        if (location.StartsWith("data:", StringComparison.Ordinal)) return Path.Combine(DataFolder, location[5..].Replace('/', Path.DirectorySeparatorChar));
        return location;
    }

    public string ToData(string fullPath) =>
        "data:" + Path.GetRelativePath(DataFolder, fullPath).Replace(Path.DirectorySeparatorChar, '/');
}

/// <summary>The music library: songs, search, and everything the user keeps.</summary>
public sealed class LibraryDb : IDisposable
{
    readonly SqliteConnection db;
    readonly LibraryPaths paths;
    static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public LibraryPaths Paths => paths;

    public LibraryDb(LibraryPaths paths)
    {
        this.paths = paths;
        Directory.CreateDirectory(paths.DataFolder);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.Database, Pooling = false }.ToString());
        db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;");
        CreateSchema();
        if (GetMeta("search_index") != SearchIndexVersion) RebuildSearch();
    }

    // 3: words in scripts written without spaces (Chinese, Japanese, Thai, Lao, Khmer, Burmese) are indexed
    // character by character, so any part of a line can be found; each entry shares its song's row number.
    const string SearchIndexVersion = "3";

    /// <summary>Indexes every song again (once, when the way songs are indexed has changed). If that fails, the
    /// library still opens with its old index and it's tried again next time.</summary>
    void RebuildSearch()
    {
        try
        {
            using var tx = Begin();
            // Music the user added keeps its words only in the index: carry them over.
            var kept = Query("SELECT id, words FROM song_fts", r => (id: r.GetString(0), words: Str(r, 1) ?? ""))
                .GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First().words);
            Exec("DELETE FROM song_fts");
            foreach (var s in GetAllSongs())
            {
                SongText? text = null;
                try { text = GetText(s.Id); } catch { /* words are optional */ }
                IndexSong(s, text, kept.GetValueOrDefault(s.Id));
            }
            SetMeta("search_index", SearchIndexVersion);
            tx.Commit();
        }
        catch (Exception) { /* the old index stays; tried again at the next start */ }
    }

    /// <summary>Characters of scripts written without spaces between words.</summary>
    static bool Unspaced(char ch) =>
        ch is >= '぀' and <= 'ヿ'      // Japanese kana
        or >= '㐀' and <= '鿿'         // Chinese characters
        or >= '豈' and <= '﫿'
        or >= '฀' and <= '໿'         // Thai, Lao
        or >= 'ក' and <= '៿'         // Khmer
        or >= 'က' and <= '႟'         // Burmese (and S'gaw Karen)
        || char.IsHighSurrogate(ch);           // rarer Chinese characters

    static bool Joins(char ch) => char.IsLowSurrogate(ch)
        || char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark;

    /// <summary>Text with a space around each character of those scripts (vowel signs and other marks stay
    /// with their letter), so the index has a word for each and a search can match any run of them.</summary>
    internal static string Spaced(string s)
    {
        if (!s.Any(Unspaced)) return s;
        var sb = new StringBuilder(s.Length * 2);
        bool lastUnspaced = false;
        foreach (char ch in s)
        {
            if (Joins(ch)) { sb.Append(ch); continue; }
            bool u = Unspaced(ch);
            if (u || lastUnspaced) sb.Append(' ');
            sb.Append(ch);
            lastUnspaced = u;
        }
        return sb.ToString();
    }

    public void Dispose() => db.Dispose();

    // ---------------- schema ----------------
    void CreateSchema()
    {
        Exec("""
            CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE IF NOT EXISTS collections(slug TEXT PRIMARY KEY, title TEXT NOT NULL, short TEXT NOT NULL, sort INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS songs(
              id TEXT PRIMARY KEY, collection TEXT NOT NULL, slug TEXT NOT NULL, number TEXT NOT NULL DEFAULT '',
              title TEXT NOT NULL, section TEXT NOT NULL DEFAULT '', first_line TEXT NOT NULL DEFAULT '',
              authors TEXT NOT NULL DEFAULT '[]', composers TEXT NOT NULL DEFAULT '[]', tags TEXT NOT NULL DEFAULT '[]',
              scriptures TEXT NOT NULL DEFAULT '[]', kind INTEGER NOT NULL DEFAULT 0,
              has_music INTEGER NOT NULL DEFAULT 0, has_pdf INTEGER NOT NULL DEFAULT 0,
              acc_url TEXT, vocal_url TEXT, position INTEGER NOT NULL DEFAULT 0,
              music_file TEXT, pdf_file TEXT, text_file TEXT, audio_file TEXT, added TEXT);
            CREATE INDEX IF NOT EXISTS songs_by_collection ON songs(collection, position);
            CREATE VIRTUAL TABLE IF NOT EXISTS song_fts USING fts5(
              id UNINDEXED, number, title, first_line, words, people, tags, scriptures,
              tokenize = 'unicode61 remove_diacritics 2');
            CREATE TABLE IF NOT EXISTS favorites(song_id TEXT PRIMARY KEY, added TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS recents(song_id TEXT PRIMARY KEY, opened TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS notes(song_id TEXT PRIMARY KEY, text TEXT NOT NULL DEFAULT '', rating INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS user_tags(song_id TEXT NOT NULL, tag TEXT NOT NULL, PRIMARY KEY(song_id, tag));
            CREATE TABLE IF NOT EXISTS prefs(song_id TEXT PRIMARY KEY, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS ink(song_id TEXT NOT NULL, layout TEXT NOT NULL, json TEXT NOT NULL, PRIMARY KEY(song_id, layout));
            CREATE TABLE IF NOT EXISTS setlists(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, date TEXT, notes TEXT NOT NULL DEFAULT '', modified TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS setlist_items(setlist_id INTEGER NOT NULL REFERENCES setlists(id) ON DELETE CASCADE,
              pos INTEGER NOT NULL, song_id TEXT NOT NULL, role INTEGER NOT NULL, label TEXT NOT NULL DEFAULT '',
              verses TEXT, note TEXT NOT NULL DEFAULT '', PRIMARY KEY(setlist_id, pos));
            INSERT OR IGNORE INTO collections(slug,title,short,sort) VALUES('mine','My music','My music',1000);
            """);
        // Added in 2.7: collections in other languages, and ones the user adds (optional, removable).
        var cols = Query("PRAGMA table_info(collections)", r => r.GetString(1)).ToHashSet();
        if (!cols.Contains("lang")) Exec("ALTER TABLE collections ADD COLUMN lang TEXT NOT NULL DEFAULT 'eng'");
        if (!cols.Contains("optional")) Exec("ALTER TABLE collections ADD COLUMN optional INTEGER NOT NULL DEFAULT 0");
        if (!cols.Contains("category")) Exec("ALTER TABLE collections ADD COLUMN category TEXT NOT NULL DEFAULT ''");
    }

    // ---------------- seed import ----------------
    /// <summary>Loads the bundled songs when the app is new or its song list has changed. Returns true if it imported.</summary>
    public bool EnsureSeed()
    {
        string catalogPath = Path.Combine(paths.SeedFolder, "catalog.json");
        if (!File.Exists(catalogPath)) return false;
        var catalog = SeedCatalog.Load(catalogPath);
        if (GetMeta("seed_version") == catalog.Version && Scalar<long>("SELECT COUNT(*) FROM songs WHERE collection <> 'mine'") > 0) return false;

        using var tx = Begin();
        // Only the bundled books are replaced; collections the user added (other books, other languages) stay.
        var bundled = catalog.Collections.Select(c => c.Slug).ToList();
        string inList = string.Join(",", bundled.Select((_, i) => "$b" + i));
        var bundledArgs = bundled.Select((b, i) => ("$b" + i, (object?)b)).ToArray();
        // What the user added to these books stays: files downloaded later (Downloads), recordings they
        // attached, and songs added by "Update song list" since this version of the app was made.
        var previous = Query($"SELECT id, music_file, pdf_file, text_file, audio_file, acc_url, vocal_url FROM songs WHERE collection IN ({inList})",
            r => (id: r.GetString(0), music: Str(r, 1), pdf: Str(r, 2), text: Str(r, 3), audio: Str(r, 4), acc: Str(r, 5), voc: Str(r, 6)), bundledArgs).ToDictionary(x => x.id);
        static string? Dl(string? f) => f != null && f.StartsWith("data:Downloads/", StringComparison.Ordinal) ? f : null;
        var seeded = catalog.Collections.SelectMany(c => c.Songs.Select(s => SongId.Of(c.Slug, s.Slug))).ToHashSet();
        // Rows for songs the new song list no longer has are removed only if they came from the old bundled files.
        foreach (var p in previous.Values.Where(p => !seeded.Contains(p.id) && new[] { p.music, p.pdf, p.text }.Any(f => f?.StartsWith("seed:", StringComparison.Ordinal) == true)))
            Exec("DELETE FROM song_fts WHERE id=$id; DELETE FROM songs WHERE id=$id;", ("$id", p.id));
        Exec($"DELETE FROM collections WHERE slug IN ({inList});", bundledArgs);
        int sort = 0;
        foreach (var c in catalog.Collections)
        {
            Exec("INSERT INTO collections(slug,title,short,sort,lang,optional,category) VALUES($s,$t,$h,$o,'eng',0,'')", ("$s", c.Slug), ("$t", c.Title), ("$h", c.Short), ("$o", sort++));
            int pos = 0;
            foreach (var s in c.Songs)
            {
                string dir = c.Slug + "/" + s.Slug;
                SongText? text = null;
                string? textFile = s.HasWords ? "seed:" + dir + ".json" : null;
                string? music = s.HasMusic ? "seed:" + dir + ".mxl" : null;
                string? pdf = s.HasPdf ? "seed:" + dir + ".pdf" : null;
                string? audio = null, acc = s.Audio?.Accompaniment, voc = s.Audio?.Vocal;
                if (previous.TryGetValue(SongId.Of(c.Slug, s.Slug), out var old))
                {
                    music ??= Dl(old.music); pdf ??= Dl(old.pdf); textFile ??= Dl(old.text);
                    audio = old.audio; acc ??= old.acc; voc ??= old.voc;
                }
                if (paths.Resolve(textFile) is { } tf && File.Exists(tf))
                {
                    try { text = SongTextParser.Parse(File.ReadAllText(tf)); } catch { /* words are optional */ }
                }
                var song = new Song
                {
                    Collection = c.Slug, Slug = s.Slug, Number = s.Number, Title = s.Title, Section = s.Section,
                    FirstLine = text?.Verses.FirstOrDefault()?.Lines.FirstOrDefault() ?? "",
                    Authors = s.Authors, Composers = s.Composers, Tags = s.Tags, Scriptures = text?.Scriptures ?? [],
                    Kind = music != null ? SongKind.MusicXml : SongKind.Pdf,
                    HasMusic = music != null, HasPdf = pdf != null,
                    AccompanimentUrl = acc, VocalUrl = voc, Position = pos++,
                };
                InsertSong(song, music, pdf, textFile, audio, text);
            }
        }
        SetMeta("seed_version", catalog.Version);
        tx.Commit();
        return true;
    }

    void InsertSong(Song s, string? music, string? pdf, string? textFile, string? audio, SongText? text)
    {
        // The song's search entry shares its row number; take it out before the row is replaced.
        Exec("DELETE FROM song_fts WHERE rowid IN (SELECT rowid FROM songs WHERE id=$id)", ("$id", s.Id));
        Exec("""
            INSERT OR REPLACE INTO songs(id,collection,slug,number,title,section,first_line,authors,composers,tags,scriptures,kind,has_music,has_pdf,acc_url,vocal_url,position,music_file,pdf_file,text_file,audio_file,added)
            VALUES($id,$c,$s,$n,$t,$sec,$fl,$a,$co,$tg,$sc,$k,$hm,$hp,$acc,$voc,$pos,$mf,$pf,$tf,$af,$add)
            """,
            ("$id", s.Id), ("$c", s.Collection), ("$s", s.Slug), ("$n", s.Number), ("$t", s.Title), ("$sec", s.Section),
            ("$fl", s.FirstLine), ("$a", JsonSerializer.Serialize(s.Authors)), ("$co", JsonSerializer.Serialize(s.Composers)),
            ("$tg", JsonSerializer.Serialize(s.Tags)), ("$sc", JsonSerializer.Serialize(s.Scriptures)), ("$k", (int)s.Kind),
            ("$hm", s.HasMusic ? 1 : 0), ("$hp", s.HasPdf ? 1 : 0), ("$acc", s.AccompanimentUrl), ("$voc", s.VocalUrl),
            ("$pos", s.Position), ("$mf", music), ("$pf", pdf), ("$tf", textFile), ("$af", audio), ("$add", DateTime.UtcNow.ToString("o")));
        IndexSong(s, text);
    }

    /// <summary>Puts a song's title, first line, words, people, topics and scriptures in the search index, in the
    /// row numbered like the song's own (so it's found and replaced quickly). <paramref name="keptWords"/>: words
    /// already indexed for a song that keeps no words file (music the user added).</summary>
    void IndexSong(Song s, SongText? text, string? keptWords = null)
    {
        string words = text is { Verses.Count: > 0 } ? string.Join("\n", text.Verses.SelectMany(v => v.Lines)) : keptWords ?? "";
        Exec("INSERT INTO song_fts(rowid,id,number,title,first_line,words,people,tags,scriptures) VALUES((SELECT rowid FROM songs WHERE id=$id),$id,$n,$t,$fl,$w,$p,$tg,$sc)",
            ("$id", s.Id), ("$n", s.Number), ("$t", Spaced(s.Title)), ("$fl", Spaced(s.FirstLine)), ("$w", Spaced(words)),
            ("$p", string.Join("; ", s.Authors.Concat(s.Composers))), ("$tg", string.Join("; ", s.Tags)),
            ("$sc", string.Join("; ", s.Scriptures)));
    }

    // ---------------- songs ----------------
    const string SongCols = "id,collection,slug,number,title,section,first_line,authors,composers,tags,scriptures,kind,has_music,has_pdf,acc_url,vocal_url,position";

    static Song ReadSong(SqliteDataReader r) => new()
    {
        Collection = r.GetString(1), Slug = r.GetString(2), Number = r.GetString(3), Title = r.GetString(4),
        Section = r.GetString(5), FirstLine = r.GetString(6),
        Authors = JsonList(r.GetString(7)), Composers = JsonList(r.GetString(8)), Tags = JsonList(r.GetString(9)),
        Scriptures = JsonList(r.GetString(10)), Kind = (SongKind)r.GetInt32(11), HasMusic = r.GetInt32(12) != 0,
        HasPdf = r.GetInt32(13) != 0, AccompanimentUrl = Str(r, 14), VocalUrl = Str(r, 15), Position = r.GetInt32(16),
    };

    public IReadOnlyList<Collection> GetCollections()
    {
        var list = Query("SELECT slug,title,short,sort,lang,optional,category FROM collections WHERE slug <> 'mine' ORDER BY sort",
            r => new Collection(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetString(4), r.GetInt32(5) != 0, r.GetString(6)));
        list.Add(new Collection(Collection.Mine, L.T("My music"), L.T("My music"), 1000));
        return list;
    }

    public IReadOnlyList<Song> GetSongs(string collection) =>
        Query($"SELECT {SongCols} FROM songs WHERE collection=$c ORDER BY position, title COLLATE NOCASE", ReadSong, ("$c", collection));

    public IReadOnlyList<Song> GetAllSongs() =>
        Query($"SELECT {Prefix("s")} FROM songs s JOIN collections c ON c.slug = s.collection ORDER BY c.sort, s.position", ReadSong);

    public Song? GetSong(string id) =>
        Query($"SELECT {SongCols} FROM songs WHERE id=$id", ReadSong, ("$id", id)).FirstOrDefault();

    public IReadOnlyList<Song> GetSongs(IEnumerable<string> ids)
    {
        var list = new List<Song>();
        foreach (var id in ids) if (GetSong(id) is { } s) list.Add(s);
        return list;
    }

    public Song? FindByNumber(string collection, string number) =>
        Query($"SELECT {SongCols} FROM songs WHERE collection=$c AND number=$n LIMIT 1", ReadSong, ("$c", collection), ("$n", number.Trim())).FirstOrDefault();

    public (string? music, string? pdf, string? text, string? audio) GetFiles(string id) =>
        Query("SELECT music_file,pdf_file,text_file,audio_file FROM songs WHERE id=$id",
            r => (paths.Resolve(Str(r, 0)), paths.Resolve(Str(r, 1)), paths.Resolve(Str(r, 2)), paths.Resolve(Str(r, 3))), ("$id", id))
        .FirstOrDefault();

    public void SetFiles(string id, string? music = null, string? pdf = null, string? text = null, string? audio = null)
    {
        if (music != null) Exec("UPDATE songs SET music_file=$v, has_music=1, kind=0 WHERE id=$id", ("$v", paths.ToData(music)), ("$id", id));
        if (pdf != null) Exec("UPDATE songs SET pdf_file=$v, has_pdf=1 WHERE id=$id", ("$v", paths.ToData(pdf)), ("$id", id));
        if (text != null) Exec("UPDATE songs SET text_file=$v WHERE id=$id", ("$v", paths.ToData(text)), ("$id", id));
        if (audio != null) Exec("UPDATE songs SET audio_file=$v WHERE id=$id", ("$v", paths.ToData(audio)), ("$id", id));
    }

    /// <summary>Words, credits and scriptures for a song (empty if none are stored).</summary>
    public SongText GetText(string id)
    {
        var (_, _, text, _) = GetFiles(id);
        if (text == null || !File.Exists(text)) return new SongText();
        try { return SongTextParser.Parse(File.ReadAllText(text)); } catch { return new SongText(); }
    }

    /// <summary>Adds songs from the Church music library that aren't in the library yet: new releases in a
    /// bundled book, or a whole collection the user chose to add (<paramref name="optional"/>), in any language.
    /// Only the song list is stored; each song's music and words download when it's first opened.</summary>
    public int MergeCatalog(SeedCollection collection, string lang = CollectionKey.English, bool optional = false, string category = "")
    {
        int added = 0;
        using var tx = Begin();
        if (Scalar<long>("SELECT COUNT(*) FROM collections WHERE slug=$s", ("$s", collection.Slug)) == 0)
            Exec("INSERT INTO collections(slug,title,short,sort,lang,optional,category) VALUES($s,$t,$h,(SELECT IFNULL(MAX(sort),0)+1 FROM collections WHERE slug<>'mine'),$l,$o,$c)",
                ("$s", collection.Slug), ("$t", collection.Title), ("$h", collection.Short), ("$l", lang), ("$o", optional ? 1 : 0), ("$c", category));
        int pos = 0;
        foreach (var s in collection.Songs)
        {
            string id = SongId.Of(collection.Slug, s.Slug);
            if (GetSong(id) is { } existing)
            {
                Exec("UPDATE songs SET position=$p, number=$n, section=$sec, acc_url=COALESCE($acc,acc_url), vocal_url=COALESCE($voc,vocal_url) WHERE id=$id",
                    ("$p", pos++), ("$n", s.Number), ("$sec", s.Section), ("$acc", s.Audio?.Accompaniment), ("$voc", s.Audio?.Vocal), ("$id", id));
                continue;
            }
            InsertSong(new Song
            {
                Collection = collection.Slug, Slug = s.Slug, Number = s.Number, Title = s.Title, Section = s.Section,
                Authors = s.Authors, Composers = s.Composers, Tags = s.Tags,
                // Recording-only songs (no sheet music in the Church's library) show their words and play.
                Kind = s.SheetMusic == false && (s.Audio?.Accompaniment != null || s.Audio?.Vocal != null || s.RecordingOnly) ? SongKind.Audio : SongKind.MusicXml,
                AccompanimentUrl = s.Audio?.Accompaniment, VocalUrl = s.Audio?.Vocal, Position = pos++,
            }, null, null, null, null, null);
            added++;
        }
        tx.Commit();
        return added;
    }

    /// <summary>Removes a collection the user added, with its songs and their favorites and recent entries
    /// (notes, pen marks and settings stay, in case it's added again). Returns the song ids removed.
    /// The bundled books and My music can't be removed.</summary>
    public IReadOnlyList<string> RemoveCollection(string slug)
    {
        if (Scalar<long>("SELECT COUNT(*) FROM collections WHERE slug=$s AND optional=1", ("$s", slug)) == 0) return [];
        var ids = Query("SELECT id FROM songs WHERE collection=$c", r => r.GetString(0), ("$c", slug));
        using var tx = Begin();
        Exec("""
            DELETE FROM favorites WHERE song_id IN (SELECT id FROM songs WHERE collection=$c);
            DELETE FROM recents WHERE song_id IN (SELECT id FROM songs WHERE collection=$c);
            DELETE FROM song_fts WHERE id IN (SELECT id FROM songs WHERE collection=$c);
            DELETE FROM songs WHERE collection=$c;
            DELETE FROM collections WHERE slug=$c;
            """, ("$c", slug));
        tx.Commit();
        return ids;
    }

    /// <summary>Records files fetched for a song that wasn't bundled, and indexes its words.</summary>
    public void CompleteDownload(string id, string? musicPath, string? pdfPath, string? textPath, string? accompanimentUrl = null, string? vocalUrl = null)
    {
        // All or nothing, so a failure can't leave a song recorded as downloaded but missing from search.
        using var tx = Begin();
        SetFiles(id, musicPath, pdfPath, textPath);
        var song = GetSong(id);
        if (song == null) return;
        var text = textPath != null ? GetText(id) : null;
        string? acc = accompanimentUrl ?? song.AccompanimentUrl, voc = vocalUrl ?? song.VocalUrl;
        var updated = new Song
        {
            Collection = song.Collection, Slug = song.Slug, Number = song.Number, Title = song.Title, Section = song.Section,
            FirstLine = text?.Verses.FirstOrDefault()?.Lines.FirstOrDefault() ?? song.FirstLine,
            Authors = song.Authors, Composers = song.Composers, Tags = song.Tags, Scriptures = text?.Scriptures ?? song.Scriptures,
            // No sheet music at all: a recording-only song (words and playback).
            Kind = musicPath != null ? SongKind.MusicXml : pdfPath != null ? SongKind.Pdf : (acc != null || voc != null) && !song.HasMusic && !song.HasPdf ? SongKind.Audio : song.Kind,
            HasMusic = musicPath != null || song.HasMusic, HasPdf = pdfPath != null || song.HasPdf,
            AccompanimentUrl = acc, VocalUrl = voc, Position = song.Position,
        };
        var (m, p, t, a) = Query("SELECT music_file,pdf_file,text_file,audio_file FROM songs WHERE id=$id", r => (Str(r, 0), Str(r, 1), Str(r, 2), Str(r, 3)), ("$id", id)).First();
        InsertSong(updated, m, p, t, a, text);
        tx.Commit();
    }

    /// <summary>How many songs have music, words or printed pages downloaded (not built in).</summary>
    public int CountDownloadedSongs() =>
        (int)Scalar<long>("SELECT COUNT(*) FROM songs WHERE music_file LIKE 'data:Downloads/%' OR pdf_file LIKE 'data:Downloads/%' OR text_file LIKE 'data:Downloads/%'");

    /// <summary>Forgets downloaded music, words and printed pages (the files are deleted separately);
    /// those songs are fetched again when next opened. Built-in songs aren't affected.</summary>
    public void ForgetDownloadedSongs()
    {
        using var tx = Begin();
        // Their words are gone, so search shouldn't find them by their words until they're fetched again.
        Exec("UPDATE song_fts SET words='', first_line='', scriptures='' WHERE id IN (SELECT id FROM songs WHERE text_file LIKE 'data:Downloads/%')");
        Exec("""
            UPDATE songs SET has_music = CASE WHEN music_file LIKE 'data:Downloads/%' THEN 0 ELSE has_music END,
                             has_pdf = CASE WHEN pdf_file LIKE 'data:Downloads/%' THEN 0 ELSE has_pdf END,
                             music_file = CASE WHEN music_file LIKE 'data:Downloads/%' THEN NULL ELSE music_file END,
                             pdf_file = CASE WHEN pdf_file LIKE 'data:Downloads/%' THEN NULL ELSE pdf_file END,
                             text_file = CASE WHEN text_file LIKE 'data:Downloads/%' THEN NULL ELSE text_file END
            WHERE music_file LIKE 'data:Downloads/%' OR pdf_file LIKE 'data:Downloads/%' OR text_file LIKE 'data:Downloads/%'
            """);
        tx.Commit();
    }
    // ---------------- imported music ("My music") ----------------
    public Song AddUserSong(string title, SongKind kind, string? musicPath, string? pdfPath, string? audioPath, SongText? text = null, string? number = null)
    {
        using var tx = Begin();
        string slug = "u" + DateTime.UtcNow.Ticks.ToString("x", CultureInfo.InvariantCulture);
        int pos = (int)Scalar<long>("SELECT IFNULL(MAX(position),0)+1 FROM songs WHERE collection='mine'");
        var song = new Song
        {
            Collection = Collection.Mine, Slug = slug, Title = title, Number = number ?? "", Kind = kind,
            FirstLine = text?.Verses.FirstOrDefault()?.Lines.FirstOrDefault() ?? "",
            HasMusic = musicPath != null, HasPdf = pdfPath != null, Position = pos, Scriptures = text?.Scriptures ?? [],
        };
        InsertSong(song, musicPath == null ? null : paths.ToData(musicPath), pdfPath == null ? null : paths.ToData(pdfPath),
            null, audioPath == null ? null : paths.ToData(audioPath), text);
        tx.Commit();
        return song;
    }

    public void RenameUserSong(string id, string title)
    {
        Exec("UPDATE songs SET title=$t WHERE id=$id AND collection='mine'", ("$t", title), ("$id", id));
        Exec("UPDATE song_fts SET title=$t WHERE id=$id", ("$t", Spaced(title)), ("$id", id));
    }

    public void RemoveUserSong(string id)
    {
        var (music, pdf, _, audio) = GetFiles(id);
        Exec("DELETE FROM songs WHERE id=$id AND collection='mine'; DELETE FROM song_fts WHERE id=$id; DELETE FROM favorites WHERE song_id=$id; DELETE FROM recents WHERE song_id=$id; DELETE FROM prefs WHERE song_id=$id; DELETE FROM ink WHERE song_id=$id; DELETE FROM notes WHERE song_id=$id; DELETE FROM user_tags WHERE song_id=$id;", ("$id", id));
        foreach (var f in new[] { music, pdf, audio })
            if (f != null && f.StartsWith(paths.MusicFolder, StringComparison.OrdinalIgnoreCase) && File.Exists(f)) File.Delete(f);
    }

    // ---------------- search ----------------
    public sealed record SearchFilter(string? Collection = null, string? Tag = null, string? Person = null, string? Scripture = null);

    /// <summary>Full-text search over numbers, titles, first lines, every verse, people, topics and scriptures.</summary>
    public IReadOnlyList<Song> Search(string query, SearchFilter? filter = null, int limit = 200)
    {
        filter ??= new SearchFilter();
        string q = query.Trim();
        var where = new List<string>();
        var args = new List<(string, object?)>();
        if (filter.Collection != null) { where.Add("s.collection=$c"); args.Add(("$c", filter.Collection)); }
        // Lists are stored as JSON (with ' & and accented letters escaped), so match their decoded values.
        if (filter.Tag != null) { where.Add("(EXISTS(SELECT 1 FROM json_each(s.tags) WHERE value=$tagx COLLATE NOCASE) OR EXISTS(SELECT 1 FROM user_tags u WHERE u.song_id=s.id AND u.tag=$tagx COLLATE NOCASE))"); args.Add(("$tagx", filter.Tag)); }
        if (filter.Person != null) { where.Add("(EXISTS(SELECT 1 FROM json_each(s.authors) WHERE value=$per COLLATE NOCASE) OR EXISTS(SELECT 1 FROM json_each(s.composers) WHERE value=$per COLLATE NOCASE))"); args.Add(("$per", filter.Person)); }
        if (filter.Scripture != null) { where.Add("EXISTS(SELECT 1 FROM json_each(s.scriptures) WHERE instr(lower(value), lower($scr)) > 0)"); args.Add(("$scr", filter.Scripture)); }
        string extra = where.Count > 0 ? " AND " + string.Join(" AND ", where) : "";

        if (q.Length == 0)
            return Query($"SELECT {Prefix("s")} FROM songs s JOIN collections c ON c.slug=s.collection WHERE 1=1{extra} ORDER BY c.sort, s.position LIMIT {limit}", ReadSong, args.ToArray());

        // A number goes straight to that song (and songs whose number starts with it).
        if (q.All(char.IsDigit))
        {
            args.Add(("$n", q)); args.Add(("$np", q + "%"));
            var byNumber = Query($"SELECT {Prefix("s")} FROM songs s JOIN collections c ON c.slug=s.collection WHERE s.number LIKE $np{extra} ORDER BY (s.number=$n) DESC, length(s.number), c.sort, s.position LIMIT {limit}", ReadSong, args.ToArray());
            if (byNumber.Count > 0) return byNumber;
            args.RemoveAll(a => a.Item1 is "$n" or "$np");
        }

        string match = FtsQuery(q);
        if (match.Length == 0) return [];
        args.Add(("$m", match));
        // bm25 weights: number, title, first line, words, people, tags, scriptures
        return Query($"""
            SELECT {Prefix("s")} FROM song_fts f JOIN songs s ON s.id=f.id JOIN collections c ON c.slug=s.collection
            WHERE song_fts MATCH $m{extra}
            ORDER BY bm25(song_fts, 0, 8.0, 10.0, 6.0, 1.0, 3.0, 3.0, 3.0), c.sort, s.position LIMIT {limit}
            """, ReadSong, args.ToArray());
    }

    static string Prefix(string alias) => string.Join(",", SongCols.Split(',').Select(c => alias + "." + c));

    /// <summary>Each word must appear (as a word start). Quotes keep phrases together.</summary>
    internal static string FtsQuery(string text)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        bool inQuote = false;
        void Flush()
        {
            // Punctuation (as in "Latter-day") separates words, as it does in the index. Vowel signs and
            // other combining marks belong to their word (Hindi, Thai, Tamil and many more).
            string t = new string(sb.ToString().Select(ch => char.IsLetterOrDigit(ch) || char.IsSurrogate(ch) || ch == '\'' || ch == '’'
                || char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark
                ? ch : ' ').ToArray()).Trim();
            sb.Clear();
            if (t.Length == 0) return;
            t = t.Replace("’", "'");
            if (inQuote) parts.Add("\"" + Spaced(t).Replace("\"", "").Trim() + "\"");
            else foreach (var w in t.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    // Chinese, Thai and the like: those characters in that order, anywhere in a line.
                    parts.Add(w.Any(Unspaced) ? "\"" + Spaced(w).Trim() + "\"" : "\"" + w.Trim('\'') + "\"*");
        }
        foreach (char ch in text)
        {
            if (ch == '"') { Flush(); inQuote = !inQuote; continue; }
            sb.Append(ch);
        }
        Flush();
        return string.Join(" AND ", parts.Where(p => p != "\"\"*"));
    }

    public IReadOnlyList<string> AllTags() =>
        Query("SELECT DISTINCT value FROM songs, json_each(songs.tags) UNION SELECT DISTINCT tag FROM user_tags ORDER BY 1 COLLATE NOCASE", r => r.GetString(0));

    public IReadOnlyList<string> AllPeople() =>
        Query("SELECT DISTINCT value FROM songs, json_each(songs.authors) UNION SELECT DISTINCT value FROM songs, json_each(songs.composers) ORDER BY 1 COLLATE NOCASE", r => r.GetString(0));

    // ---------------- favorites, recents, notes, tags ----------------
    public bool IsFavorite(string id) => Scalar<long>("SELECT COUNT(*) FROM favorites WHERE song_id=$id", ("$id", id)) > 0;

    public void SetFavorite(string id, bool on)
    {
        if (on) Exec("INSERT OR IGNORE INTO favorites(song_id,added) VALUES($id,$t)", ("$id", id), ("$t", DateTime.UtcNow.ToString("o")));
        else Exec("DELETE FROM favorites WHERE song_id=$id", ("$id", id));
    }

    public IReadOnlyList<Song> GetFavorites() =>
        Query($"SELECT {Prefix("s")} FROM favorites f JOIN songs s ON s.id=f.song_id ORDER BY f.added DESC", ReadSong);

    public void Touch(string id) =>
        Exec("INSERT INTO recents(song_id,opened) VALUES($id,$t) ON CONFLICT(song_id) DO UPDATE SET opened=excluded.opened; DELETE FROM recents WHERE song_id NOT IN (SELECT song_id FROM recents ORDER BY opened DESC LIMIT 100);",
            ("$id", id), ("$t", DateTime.UtcNow.ToString("o")));

    public IReadOnlyList<Song> GetRecents(int limit = 30) =>
        Query($"SELECT {Prefix("s")} FROM recents r JOIN songs s ON s.id=r.song_id ORDER BY r.opened DESC LIMIT {limit}", ReadSong);

    public void ClearRecents() => Exec("DELETE FROM recents");

    public (string text, int rating) GetNote(string id) =>
        Query("SELECT text, rating FROM notes WHERE song_id=$id", r => (r.GetString(0), r.GetInt32(1)), ("$id", id)).FirstOrDefault(("", 0));

    public void SetNote(string id, string text, int rating)
    {
        if (string.IsNullOrWhiteSpace(text) && rating == 0) Exec("DELETE FROM notes WHERE song_id=$id", ("$id", id));
        else Exec("INSERT INTO notes(song_id,text,rating) VALUES($id,$t,$r) ON CONFLICT(song_id) DO UPDATE SET text=excluded.text, rating=excluded.rating",
            ("$id", id), ("$t", text ?? ""), ("$r", Math.Clamp(rating, 0, 5)));
    }

    public IReadOnlyList<string> GetUserTags(string id) =>
        Query("SELECT tag FROM user_tags WHERE song_id=$id ORDER BY tag COLLATE NOCASE", r => r.GetString(0), ("$id", id));

    public void SetUserTags(string id, IEnumerable<string> tags)
    {
        using var tx = Begin();
        Exec("DELETE FROM user_tags WHERE song_id=$id", ("$id", id));
        foreach (var t in tags.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            Exec("INSERT INTO user_tags(song_id,tag) VALUES($id,$t)", ("$id", id), ("$t", t));
        tx.Commit();
    }

    // ---------------- per-song display choices and pen marks ----------------
    public SongPrefs GetPrefs(string id) =>
        Query("SELECT json FROM prefs WHERE song_id=$id", r => r.GetString(0), ("$id", id)).Select(j =>
        {
            try { return JsonSerializer.Deserialize<SongPrefs>(j, Json); } catch { return null; }
        }).FirstOrDefault() ?? new SongPrefs();

    public void SavePrefs(string id, SongPrefs prefs) =>
        Exec("INSERT INTO prefs(song_id,json) VALUES($id,$j) ON CONFLICT(song_id) DO UPDATE SET json=excluded.json",
            ("$id", id), ("$j", JsonSerializer.Serialize(prefs, Json)));

    public string? GetInk(string id, string layout) =>
        Query("SELECT json FROM ink WHERE song_id=$id AND layout=$l", r => r.GetString(0), ("$id", id), ("$l", layout)).FirstOrDefault();

    public IReadOnlyList<string> GetInkLayouts(string id) =>
        Query("SELECT layout FROM ink WHERE song_id=$id", r => r.GetString(0), ("$id", id));

    public void SaveInk(string id, string layout, string? json)
    {
        if (string.IsNullOrEmpty(json) || json == "[]") Exec("DELETE FROM ink WHERE song_id=$id AND layout=$l", ("$id", id), ("$l", layout));
        else Exec("INSERT INTO ink(song_id,layout,json) VALUES($id,$l,$j) ON CONFLICT(song_id,layout) DO UPDATE SET json=excluded.json", ("$id", id), ("$l", layout), ("$j", json));
    }

    // ---------------- setlists ----------------
    public IReadOnlyList<Setlist> GetSetlists()
    {
        var lists = Query("SELECT id,name,date,notes,modified FROM setlists ORDER BY COALESCE(date, modified) DESC, id DESC",
            r => new Setlist { Id = r.GetInt64(0), Name = r.GetString(1), Date = ParseDate(Str(r, 2)), Notes = r.GetString(3), Modified = ParseDate(r.GetString(4)) ?? DateTime.MinValue });
        foreach (var l in lists) l.Items = GetSetlistItems(l.Id);
        return lists;
    }

    public Setlist? GetSetlist(long id) => GetSetlists().FirstOrDefault(s => s.Id == id);

    List<SetlistItem> GetSetlistItems(long id) =>
        Query("SELECT song_id,role,label,verses,note FROM setlist_items WHERE setlist_id=$id ORDER BY pos",
            r => new SetlistItem
            {
                SongId = r.GetString(0), Role = (ProgramRole)r.GetInt32(1), Label = r.GetString(2),
                Verses = Str(r, 3) is { } v ? JsonSerializer.Deserialize<int[]>(v) : null, Note = r.GetString(4),
            }, ("$id", id));

    public long SaveSetlist(Setlist s)
    {
        using var tx = Begin();
        s.Modified = DateTime.UtcNow;
        string? date = s.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (s.Id == 0)
        {
            Exec("INSERT INTO setlists(name,date,notes,modified) VALUES($n,$d,$no,$m)", ("$n", s.Name), ("$d", date), ("$no", s.Notes), ("$m", s.Modified.ToString("o")));
            s.Id = Scalar<long>("SELECT last_insert_rowid()");
        }
        else Exec("UPDATE setlists SET name=$n,date=$d,notes=$no,modified=$m WHERE id=$id", ("$n", s.Name), ("$d", date), ("$no", s.Notes), ("$m", s.Modified.ToString("o")), ("$id", s.Id));
        Exec("DELETE FROM setlist_items WHERE setlist_id=$id", ("$id", s.Id));
        for (int i = 0; i < s.Items.Count; i++)
        {
            var it = s.Items[i];
            Exec("INSERT INTO setlist_items(setlist_id,pos,song_id,role,label,verses,note) VALUES($id,$p,$s,$r,$l,$v,$no)",
                ("$id", s.Id), ("$p", i), ("$s", it.SongId), ("$r", (int)it.Role), ("$l", it.Label),
                ("$v", it.Verses == null ? null : JsonSerializer.Serialize(it.Verses)), ("$no", it.Note));
        }
        tx.Commit();
        return s.Id;
    }

    public void DeleteSetlist(long id) => Exec("DELETE FROM setlists WHERE id=$id", ("$id", id));

    // ---------------- meta & helpers ----------------
    public string? GetMeta(string key) => Query("SELECT value FROM meta WHERE key=$k", r => Str(r, 0), ("$k", key)).FirstOrDefault();
    public void SetMeta(string key, string? value) =>
        Exec("INSERT INTO meta(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));

    /// <summary>Copies the database to <paramref name="path"/> (consistent while in use).</summary>
    public void BackupTo(string path)
    {
        if (File.Exists(path)) File.Delete(path);
        using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        dest.Open();
        lock (gate) db.BackupDatabase(dest);
    }

    static DateTime? ParseDate(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

    static string? Str(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    static IReadOnlyList<string> JsonList(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; } catch { return []; }
    }

    SqliteCommand Cmd(string sql, (string, object?)[] args)
    {
        var c = db.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in args) c.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return c;
    }

    // One connection serves the whole app, and downloads finish on background threads, so every
    // statement and every transaction holds this lock (it's re-entrant, so a transaction's own
    // statements run inside it).
    readonly object gate = new();

    sealed class Tx(SqliteTransaction t, object gate) : IDisposable
    {
        public void Commit() => t.Commit();
        public void Dispose() { try { t.Dispose(); } finally { Monitor.Exit(gate); } }
    }

    Tx Begin()
    {
        Monitor.Enter(gate);
        try { return new Tx(db.BeginTransaction(), gate); }
        catch { Monitor.Exit(gate); throw; }
    }

    void Exec(string sql, params (string, object?)[] args)
    {
        lock (gate)
        {
            using var c = Cmd(sql, args);
            c.ExecuteNonQuery();
        }
    }

    T Scalar<T>(string sql, params (string, object?)[] args)
    {
        lock (gate)
        {
            using var c = Cmd(sql, args);
            var v = c.ExecuteScalar();
            return v == null || v is DBNull ? default! : (T)Convert.ChangeType(v, typeof(T), CultureInfo.InvariantCulture);
        }
    }

    List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string, object?)[] args)
    {
        lock (gate)
        {
            using var c = Cmd(sql, args);
            using var r = c.ExecuteReader();
            var list = new List<T>();
            while (r.Read()) list.Add(read(r));
            return list;
        }
    }
}
