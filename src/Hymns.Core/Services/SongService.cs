using Hymns.Core.Data;
using Hymns.Core.Music;
using Hymns.Core.Text;

namespace Hymns.Core.Services;

/// <summary>Everything about one opened song: its files, words and the written score.</summary>
public sealed class OpenedSong
{
    public required Song Song { get; init; }
    public required SongText Text { get; init; }
    public string? WrittenXml { get; init; }        // null for PDF-only and audio-only songs
    public string? PdfPath { get; init; }
    public string? AudioPath { get; init; }          // imported MP3 or MIDI
    public ScoreInfo? Written { get; init; }
    public string? Url => Song.Collection == Collection.Mine ? null : ChurchMusicLibrary.SongPage(Song.Slug, CollectionKey.Parse(Song.Collection).Lang);
    public int VerseCount => Math.Max(Written?.LyricNumbers.Count ?? 0, Text.Verses.Count(v => !v.IsChorus));
}

public sealed class SongService(LibraryDb db, ChurchMusicLibrary library)
{
    /// <summary>Opens a song, fetching it from the Church music library first if it isn't stored yet.</summary>
    public async Task<OpenedSong> OpenAsync(string id, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var song = db.GetSong(id) ?? throw new KeyNotFoundException(L.T("This song is no longer in the library."));
        var (music, pdf, text, audio) = db.GetFiles(id);
        if (NeedsDownload(song) && song.Collection != Collection.Mine)
        {
            progress?.Report(L.T("Getting this song from the Church music library…"));
            await DownloadSongAsync(song, ct);
            (music, pdf, text, audio) = db.GetFiles(id);
            song = db.GetSong(id)!;
        }
        // A song may be a recording only (no sheet music in the Church's library): its words show, and it plays.
        bool recordingOnly = song.Kind == SongKind.Audio && (song.AccompanimentUrl != null || song.VocalUrl != null);
        if ((music == null || !File.Exists(music)) && (pdf == null || !File.Exists(pdf)) && (audio == null || !File.Exists(audio)) && !recordingOnly)
            throw new FileNotFoundException(L.T("The music for this song isn't available."));

        string? xml = null;
        ScoreInfo? written = null;
        if (music != null && File.Exists(music))
        {
            xml = MusicXml.ReadText(await File.ReadAllBytesAsync(music, ct));
            written = ScoreAnalyzer.Analyze(MusicXml.Parse(xml));
        }
        var songText = db.GetText(id);
        if (songText.Verses.Count == 0 && xml != null)
            songText = new SongText { Verses = ScoreBuilder.LyricsFromScore(xml), Credits = songText.Credits, Scriptures = songText.Scriptures };
        db.Touch(id);
        return new OpenedSong
        {
            Song = song, Text = songText, WrittenXml = xml, Written = written,
            PdfPath = pdf != null && File.Exists(pdf) ? pdf : null,
            AudioPath = audio != null && File.Exists(audio) ? audio : null,
        };
    }

    /// <summary>Where a Church recording of a song is kept once downloaded.</summary>
    public string RecordingPath(Song song, bool vocal) =>
        Path.Combine(db.Paths.AudioCacheFolder, song.Collection, song.Slug + (vocal ? ".vocal.mp3" : ".mp3"));

    public bool HasRecording(Song song, bool vocal) => File.Exists(RecordingPath(song, vocal));

    /// <summary>True when the song's music isn't stored yet (a new release, fetched on first open).</summary>
    public bool NeedsDownload(Song song)
    {
        if (song.Collection == Collection.Mine) return false;
        var (music, pdf, text, audio) = db.GetFiles(song.Id);
        if (music != null && File.Exists(music) || pdf != null && File.Exists(pdf) || audio != null && File.Exists(audio)) return false;
        // A recording-only song is stored once its words are (the recording itself downloads when played).
        return !(song.Kind == SongKind.Audio && text != null && File.Exists(text));
    }

    /// <summary>Fetches a song's words and music from the Church music library and stores them.</summary>
    public Task DownloadSongAsync(Song song, CancellationToken ct = default) => Once("song:" + song.Id, () => DownloadAsync(song, ct));

    // A song or recording being fetched (by the offline download and by opening it, say) is fetched once;
    // everyone asking waits for the same download.
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task>> inFlight = new();

    async Task Once(string key, Func<Task> start)
    {
        var job = inFlight.GetOrAdd(key, _ => new Lazy<Task>(start));
        try { await job.Value; }
        finally { inFlight.TryRemove(new KeyValuePair<string, Lazy<Task>>(key, job)); }
    }

    async Task DownloadAsync(Song song, CancellationToken ct)
    {
        string lang = CollectionKey.Parse(song.Collection).Lang;
        var dl = await library.GetSongAsync(song.Slug, ct, lang);
        // Each collection (and language) has its own folder: the same song name exists in many languages.
        string dir = Path.Combine(db.Paths.DownloadsFolder, song.Collection);
        Directory.CreateDirectory(dir);
        string textPath = Path.Combine(dir, song.Slug + ".json");
        string textTmp = textPath + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
        await File.WriteAllTextAsync(textTmp, dl.DetailsJson, ct);
        File.Move(textTmp, textPath, overwrite: true);
        string? musicPath = null, pdfPath = null;
        if (dl.MxlUrl != null) { musicPath = Path.Combine(dir, song.Slug + ".mxl"); await library.DownloadAsync(dl.MxlUrl, musicPath, ct); }
        if (dl.PdfUrl != null) { pdfPath = Path.Combine(dir, song.Slug + ".pdf"); await library.DownloadAsync(dl.PdfUrl, pdfPath, ct); }
        bool recording = dl.AccompanimentUrl != null || dl.VocalUrl != null;
        if (musicPath == null && pdfPath == null && !recording)
            throw new FileNotFoundException(L.T("The Church music library has no sheet music or recording for this song."));
        db.CompleteDownload(song.Id, musicPath, pdfPath, textPath, dl.AccompanimentUrl, dl.VocalUrl);
    }

    /// <summary>Checks the Church music library for new songs in every collection in the library.
    /// Returns how many were added.</summary>
    public async Task<int> UpdateSongListAsync(CancellationToken ct = default)
    {
        int added = 0;
        foreach (var c in db.GetCollections().Where(c => !c.IsMine))
        {
            var latest = await library.GetCollectionAsync(c.Book, c.Title, c.Short, ct, c.Lang, c.Slug);
            if (latest.Songs.Count > 0) added += db.MergeCatalog(latest, c.Lang, c.Optional, c.Category);
        }
        return added;
    }

    /// <summary>Adds a collection from the Church's music library in a language: its song list only
    /// (each song downloads when first opened, or with Download for offline). Returns the number of songs.</summary>
    public async Task<int> AddCollectionAsync(string book, string lang, string category = "", string? title = null, CancellationToken ct = default)
    {
        string key = CollectionKey.Of(book, lang);
        if (db.GetCollections().Any(c => c.Slug == key)) return db.GetSongs(key).Count;
        title ??= await library.GetBookTitleAsync(book, lang, ct);
        if (string.IsNullOrWhiteSpace(title)) title = book;
        var list = await library.GetCollectionAsync(book, title, ShortTitle(title), ct, lang, key);
        if (list.Songs.Count == 0) throw new InvalidOperationException(L.T("This collection has no songs in that language."));
        db.MergeCatalog(list, lang, optional: true, category);
        return list.Songs.Count;
    }

    /// <summary>What one collection has in a language: how many songs (0 = not published in it) and its
    /// title in that language (English titles come from the bundled list).</summary>
    public async Task<(int Songs, string? Title)> ProbeCollectionAsync(string book, string lang, CancellationToken ct = default)
    {
        int n = await library.CountSongsAsync(book, lang, ct);
        string? title = n > 0 && lang != CollectionKey.English ? await library.GetBookTitleAsync(book, lang, ct) : null;
        return (n, string.IsNullOrWhiteSpace(title) ? null : title);
    }

    /// <summary>Removes a collection the user added, and every file downloaded for it.</summary>
    public void RemoveCollection(string key)
    {
        var removed = db.RemoveCollection(key);
        if (removed.Count == 0) return;
        foreach (var dir in new[] { Path.Combine(db.Paths.DownloadsFolder, key), Path.Combine(db.Paths.AudioCacheFolder, key) })
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static string ShortTitle(string title)
    {
        // "Hymns of The Church of Jesus Christ of Latter-day Saints" → "Hymns"
        foreach (var sep in new[] { " of The Church of Jesus Christ", " de La Iglesia de Jesucristo", "—", " – ", ": " })
        {
            int i = title.IndexOf(sep, StringComparison.OrdinalIgnoreCase);
            if (i > 0) return title[..i].Trim();
        }
        return title.Length <= 28 ? title : title[..26].TrimEnd() + "…";
    }

    /// <summary>Downloads (once) and returns the local path of a song's recorded accompaniment or vocal track.</summary>
    public async Task<string> GetRecordingAsync(Song song, bool vocal, CancellationToken ct = default, int parts = 1, Action<long>? onBytes = null)
    {
        string? url = vocal ? song.VocalUrl : song.AccompanimentUrl;
        if (string.IsNullOrEmpty(url)) throw new FileNotFoundException(L.T("There's no recording for this song."));
        string path = RecordingPath(song, vocal);
        if (!File.Exists(path)) await Once("rec:" + path, () => File.Exists(path) ? Task.CompletedTask : library.DownloadAsync(url, path, ct, parts, onBytes));
        return path;
    }
}
