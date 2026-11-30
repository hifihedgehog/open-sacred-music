using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Hymns.Core.Text;
using Xunit;

namespace Hymns.Tests;

/// <summary>One library built from the real bundled songs, shared by the tests in this class.</summary>
public sealed class LibraryFixture : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "hymns-tests-" + Guid.NewGuid().ToString("N"));
    public LibraryDb Db { get; }
    public bool Imported { get; }

    public LibraryFixture()
    {
        Db = new LibraryDb(new LibraryPaths(TestData.SeedFolder, Folder));
        Imported = Db.EnsureSeed();
    }

    public void Dispose()
    {
        Db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, true); } catch { }
    }
}

public class LibraryTests(LibraryFixture f) : IClassFixture<LibraryFixture>
{
    readonly LibraryDb db = f.Db;

    [Fact]
    public void ImportsTheBundledSongsOnce()
    {
        Assert.True(f.Imported);
        Assert.False(db.EnsureSeed());
        var colls = db.GetCollections();
        Assert.Equal(["hymns", "hymns-for-home-and-church", "childrens-songbook", "mine"], colls.Select(c => c.Slug));
        Assert.Equal("Hymns—For Home and Church", colls[1].Title);
        Assert.Equal(341, db.GetSongs("hymns").Count);
        Assert.Equal(90, db.GetSongs("hymns-for-home-and-church").Count);
        Assert.Equal(268, db.GetSongs("childrens-songbook").Count);
        var all = db.GetAllSongs();
        Assert.Equal(699, all.Count(s => s.Collection != Collection.Mine));
        Assert.Equal("hymns/the-morning-breaks", all[0].Id);
    }

    [Fact]
    public void FindsByNumberTitleWordsAndPeople()
    {
        Assert.Equal("I Am a Child of God", db.FindByNumber("hymns", "301")!.Title);
        Assert.Equal("hymns/the-morning-breaks", db.Search("morning breaks")[0].Id);
        Assert.Equal("1001", db.Search("1001")[0].Number);
        Assert.Contains(db.Search("shadows flee"), s => s.Id == "hymns/the-morning-breaks");                // words of verse 1
        Assert.Contains(db.Search("\"Zion's standard\""), s => s.Id == "hymns/the-morning-breaks");        // phrase
        Assert.Contains(db.Search("Parley Pratt"), s => s.Id == "hymns/the-morning-breaks");                // author
        Assert.All(db.Search("child", new LibraryDb.SearchFilter(Collection: "childrens-songbook")), s => Assert.Equal("childrens-songbook", s.Collection));
        Assert.Empty(db.Search("zzzqqq"));
    }

    [Fact]
    public void FiltersByTopicAndPerson()
    {
        Assert.NotEmpty(db.AllTags());
        var bySacrament = db.Search("", new LibraryDb.SearchFilter(Tag: "sacrament"));
        Assert.NotEmpty(bySacrament);
        Assert.All(bySacrament, s => Assert.Contains("sacrament", s.Tags));
        var byPratt = db.Search("", new LibraryDb.SearchFilter(Person: "Parley P. Pratt"));
        Assert.Contains(byPratt, s => s.Id == "hymns/the-morning-breaks");
    }

    [Fact]
    public void LoadsWordsAndCredits()
    {
        var t = db.GetText("hymns/the-morning-breaks");
        Assert.Equal(5, t.Verses.Count);
        Assert.Equal("The morning breaks, the shadows flee;", t.Verses[0].Lines[0]);
        Assert.Contains(t.Credits, c => c.Label == "Text:" && c.Text.StartsWith("Parley P. Pratt"));
        Assert.Contains("Isaiah 60:1–3", t.Scriptures);
    }

    [Fact]
    public void KeepsFavouritesRecentsNotesAndPrefs()
    {
        const string id = "hymns/the-spirit-of-god";
        db.SetFavorite(id, true);
        Assert.True(db.IsFavorite(id));
        Assert.Contains(db.GetFavorites(), s => s.Id == id);
        db.Touch(id);
        Assert.Equal(id, db.GetRecents()[0].Id);
        db.SetNote(id, "Sing with energy", 5);
        Assert.Equal(("Sing with energy", 5), db.GetNote(id));
        db.SavePrefs(id, new SongPrefs { Transpose = -2, Verses = [0, 3], Parts = "A" });
        var p = db.GetPrefs(id);
        Assert.Equal(-2, p.Transpose);
        Assert.Equal([0, 3], p.Verses!);
        db.SaveInk(id, "v1", "[{\"p\":[1,2]}]");
        Assert.Equal("[{\"p\":[1,2]}]", db.GetInk(id, "v1"));
        db.SetUserTags(id, ["Ward choir", "ward choir", "Easter"]);
        Assert.Equal(["Easter", "Ward choir"], db.GetUserTags(id));
        db.SetFavorite(id, false);
        Assert.False(db.IsFavorite(id));
    }

    [Fact]
    public void SetlistsRoundTripThroughFiles()
    {
        var s = new Setlist
        {
            Name = "Sacrament meeting", Date = new DateTime(2026, 12, 6),
            Items =
            [
                new SetlistItem { SongId = "hymns/the-morning-breaks", Role = ProgramRole.OpeningHymn },
                new SetlistItem { SongId = "hymns/i-stand-all-amazed", Role = ProgramRole.SacramentHymn, Verses = [0, 1, 2] },
                new SetlistItem { SongId = "hymns-for-home-and-church/come-thou-fount-of-every-blessing", Role = ProgramRole.ClosingHymn },
            ],
        };
        long id = db.SaveSetlist(s);
        var loaded = db.GetSetlist(id)!;
        Assert.Equal(3, loaded.Items.Count);
        Assert.Equal([0, 1, 2], loaded.Items[1].Verses!);

        string json = SetlistFiles.Export(loaded, db);
        var (back, unmatched) = SetlistFiles.Import(json, db);
        Assert.Equal(0, unmatched);
        Assert.Equal(loaded.Items.Select(i => i.SongId), back.Items.Select(i => i.SongId));

        string text = SetlistFiles.ProgramText(loaded, db);
        Assert.Contains("Opening hymn: “The Morning Breaks,” Hymns, no. 1", text);
        Assert.Contains("(verses 1, 2, 3)", text);
        Assert.Contains("<h1>Sacrament meeting</h1>", SetlistFiles.ProgramHtml(loaded, db));
        db.DeleteSetlist(id);
        Assert.Null(db.GetSetlist(id));
    }

    [Fact]
    public void ImportsAndRemovesUserMusic()
    {
        string file = Path.Combine(f.Folder, "My Test Song.musicxml");
        File.WriteAllText(file, TestData.Satb);
        var result = new ImportService(db).Import([file, Path.Combine(f.Folder, "missing.pdf")]);
        var song = Assert.Single(result.Added);
        Assert.Equal("Test Hymn", song.Title);
        Assert.Single(result.Skipped);
        Assert.Contains(db.GetSongs(Collection.Mine), s => s.Id == song.Id);
        Assert.Contains(db.Search("Praise God"), s => s.Id == song.Id);
        db.RemoveUserSong(song.Id);
        Assert.Null(db.GetSong(song.Id));
    }

    [Fact]
    public async Task PlansOfflineDownloads()
    {
        var songs = new SongService(db, new ChurchMusicLibrary(new HttpClient()));
        var offline = new OfflineService(songs);
        var hymns = db.GetSongs("hymns");
        int withRecordings = hymns.Count(s => !string.IsNullOrEmpty(s.AccompanimentUrl));
        Assert.True(withRecordings > 300);

        // Bundled songs need no music download; every recording is needed at first.
        var plan = offline.PlanFor(hymns, accompaniment: true, vocal: false);
        Assert.DoesNotContain(plan.Items, i => i.Kind == OfflineService.Kind.Music);
        Assert.Equal(withRecordings, plan.Items.Count);
        Assert.True(plan.EstimatedBytes > 1_000_000_000);

        // A recording already stored is skipped, so a stopped download picks up where it left off.
        var first = hymns.First(s => !string.IsNullOrEmpty(s.AccompanimentUrl));
        string path = songs.RecordingPath(first, vocal: false);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        var again = offline.PlanFor(hymns, accompaniment: true, vocal: false);
        Assert.Equal(1, again.AlreadyOffline);
        Assert.Equal(withRecordings - 1, again.Items.Count);

        // Cancelling stops before anything is fetched.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var result = await offline.RunAsync(again, ct: cts.Token);
        Assert.True(result.Cancelled);
        Assert.Equal(0, result.Downloaded);
    }

    [Fact]
    public void RemovingDownloadedMusicLeavesBuiltInSongsAlone()
    {
        // A library of its own, so the shared one isn't changed.
        string data = Path.Combine(Path.GetTempPath(), "hymns-dl-" + Guid.NewGuid().ToString("N"));
        using var lib = new LibraryDb(new LibraryPaths(TestData.SeedFolder, data));
        try
        {
            lib.EnsureSeed();
            var songs = new SongService(lib, new ChurchMusicLibrary(new HttpClient()));

            // A newly released hymn: on the song list, nothing stored yet.
            lib.MergeCatalog(new SeedCollection { Slug = "hymns", Title = "Hymns", Short = "Hymns",
                Songs = [new SeedSong { Number = "9999", Title = "A New Hymn", Slug = "a-new-hymn" }] });
            var fresh = lib.GetSong(SongId.Of("hymns", "a-new-hymn"))!;
            Assert.True(songs.NeedsDownload(fresh));

            // "Downloaded" (as SongService does): files in Downloads, recorded in the library.
            string dir = Path.Combine(lib.Paths.DownloadsFolder, "hymns");
            Directory.CreateDirectory(dir);
            string mxl = Path.Combine(dir, "a-new-hymn.mxl"), json = Path.Combine(dir, "a-new-hymn.json");
            File.Copy(Path.Combine(TestData.SeedFolder, "hymns", "the-morning-breaks.mxl"), mxl);
            File.Copy(Path.Combine(TestData.SeedFolder, "hymns", "the-morning-breaks.json"), json);
            lib.CompleteDownload(fresh.Id, mxl, null, json);
            Assert.False(songs.NeedsDownload(fresh));
            Assert.Equal(1, lib.CountDownloadedSongs());

            // Settings > Remove downloads > music and words: forget them, delete the folder.
            lib.ForgetDownloadedSongs();
            Directory.Delete(lib.Paths.DownloadsFolder, true);

            Assert.Equal(0, lib.CountDownloadedSongs());
            Assert.True(songs.NeedsDownload(lib.GetSong(fresh.Id)!));            // downloads again when opened
            var builtIn = lib.GetSongs("hymns").First(s => s.Number == "1");
            Assert.False(songs.NeedsDownload(builtIn));                           // built-in songs untouched
            Assert.True(File.Exists(Path.Combine(TestData.SeedFolder, "hymns", "the-morning-breaks.mxl")));
        }
        finally
        {
            lib.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(data, true); } catch { }
        }
    }

    [Fact]
    public void AddedCollectionsInOtherLanguagesSurviveAnAppUpdate()
    {
        // A seed folder whose song list can change version, as when the app is updated.
        string root = Path.Combine(Path.GetTempPath(), "hymns-lang-" + Guid.NewGuid().ToString("N"));
        string seed = Path.Combine(root, "Seed");
        Directory.CreateDirectory(seed);
        string catalogJson = File.ReadAllText(Path.Combine(TestData.SeedFolder, "catalog.json"));
        File.WriteAllText(Path.Combine(seed, "catalog.json"), catalogJson);
        using var lib = new LibraryDb(new LibraryPaths(seed, Path.Combine(root, "data")));
        try
        {
            lib.EnsureSeed();
            var english = lib.GetSongs("hymns").First(s => s.Number == "1");
            lib.SetFavorite(english.Id, true);

            // Spanish hymns: the same song names as English, under their own key.
            lib.MergeCatalog(new SeedCollection { Slug = CollectionKey.Of("hymns", "spa"), Title = "Himnos", Short = "Himnos",
                Songs = [new SeedSong { Number = "1", Title = "Ya rompe el alba", Slug = "the-morning-breaks" }] }, "spa", optional: true, "hymnbooks");
            var spanish = lib.GetSong(SongId.Of("hymns@spa", "the-morning-breaks"))!;
            Assert.Equal("Ya rompe el alba", spanish.Title);
            Assert.Equal("The Morning Breaks", lib.GetSong(english.Id)!.Title);       // English untouched
            Assert.Equal("hymns", english.Id.Split('/')[0]);                           // English ids unchanged
            lib.SetFavorite(spanish.Id, true);
            var himnos = lib.GetCollections().Single(c => c.Slug == "hymns@spa");
            Assert.True(himnos.Optional);
            Assert.Equal("spa", himnos.Lang);
            Assert.Equal("hymns", himnos.Book);

            // The app is updated: the bundled song list has a new version.
            File.WriteAllText(Path.Combine(seed, "catalog.json"),
                System.Text.RegularExpressions.Regex.Replace(catalogJson, "\"version\"\\s*:\\s*\"[^\"]*\"", "\"version\":\"updated\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)));
            Assert.True(lib.EnsureSeed());
            Assert.NotNull(lib.GetSong(spanish.Id));                                    // added collection kept
            Assert.Contains(lib.GetCollections(), c => c.Slug == "hymns@spa");
            Assert.True(lib.IsFavorite(english.Id));
            Assert.True(lib.IsFavorite(spanish.Id));

            // Only collections the user added can be removed.
            Assert.Empty(lib.RemoveCollection("hymns"));
            Assert.NotEmpty(lib.GetSongs("hymns"));
            Assert.Single(lib.RemoveCollection("hymns@spa"));
            Assert.Null(lib.GetSong(spanish.Id));
            Assert.False(lib.IsFavorite(spanish.Id));
            Assert.True(lib.IsFavorite(english.Id));
        }
        finally
        {
            lib.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void RecordingOnlySongsOpenWithoutSheetMusic()
    {
        string data = Path.Combine(Path.GetTempPath(), "hymns-rec-" + Guid.NewGuid().ToString("N"));
        using var lib = new LibraryDb(new LibraryPaths(TestData.SeedFolder, data));
        try
        {
            lib.EnsureSeed();
            var songs = new SongService(lib, new ChurchMusicLibrary(new HttpClient()));
            lib.MergeCatalog(new SeedCollection { Slug = "tabernacle-choir-christmas-music", Title = "Tabernacle Choir Christmas Music", Short = "Tabernacle Choir",
                Songs = [new SeedSong { Title = "Joy to the World", Slug = "joy-to-the-world-tc", SheetMusic = false, RecordingOnly = true }] }, optional: true);
            var song = lib.GetSong("tabernacle-choir-christmas-music/joy-to-the-world-tc")!;
            Assert.Equal(SongKind.Audio, song.Kind);
            Assert.True(songs.NeedsDownload(song));

            // Downloaded: words only, plus the recording's address.
            string dir = Path.Combine(lib.Paths.DownloadsFolder, song.Collection);
            Directory.CreateDirectory(dir);
            string json = Path.Combine(dir, song.Slug + ".json");
            File.Copy(Path.Combine(TestData.SeedFolder, "hymns", "the-morning-breaks.json"), json);
            lib.CompleteDownload(song.Id, null, null, json, "https://example.invalid/joy.mp3", null);
            song = lib.GetSong(song.Id)!;
            Assert.Equal(SongKind.Audio, song.Kind);
            Assert.Equal("https://example.invalid/joy.mp3", song.AccompanimentUrl);
            Assert.False(songs.NeedsDownload(song));
        }
        finally
        {
            lib.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(data, true); } catch { }
        }
    }

    [Theory]
    [InlineData("<ruby>恵<rp>(</rp><rt>めぐ</rt><rp>)</rp></ruby>みの<ruby>泉<rp>(</rp><rt>いずみ</rt><rp>)</rp></ruby>", "恵みの泉")]
    [InlineData("Ya rompe el alba", "Ya rompe el alba")]
    [InlineData("Come, Come, Ye Saints &amp; Friends", "Come, Come, Ye Saints & Friends")]
    public void TitlesFromTheLibraryAreCleanText(string raw, string expected) => Assert.Equal(expected, ChurchMusicLibrary.PlainText(raw));

    [Fact]
    public void CollectionKeysKeepEnglishUnchanged()
    {
        Assert.Equal("hymns", CollectionKey.Of("hymns", "eng"));
        Assert.Equal("hymns@spa", CollectionKey.Of("hymns", "spa"));
        Assert.Equal(("hymns-for-home-and-church", "jpn"), CollectionKey.Parse("hymns-for-home-and-church@jpn"));
        Assert.Equal(("childrens-songbook", "eng"), CollectionKey.Parse("childrens-songbook"));
    }

    [Fact]
    public void BackupContainsTheLibrary()
    {
        string zip = Path.Combine(f.Folder, "backup.zip");
        BackupService.Create(db, zip, null);
        string restoreTo = Path.Combine(f.Folder, "restore-test");
        Directory.CreateDirectory(restoreTo);
        BackupService.Stage(zip, restoreTo);
        Assert.True(BackupService.ApplyPending(restoreTo));
        Assert.True(File.Exists(Path.Combine(restoreTo, "library.db")));
    }
}

public class TextTests(LibraryFixture f) : IClassFixture<LibraryFixture>
{
    [Fact]
    public void ParsesVerseHtml()
    {
        var lines = SongTextParser.Lines("<p data-aid=\"1\">The Spirit of God like a fire is burning!</p><br><br><p>The latter&#8209;day glory</p>");
        Assert.Equal(2, lines.Count);
        Assert.Equal("The Spirit of God like a fire is burning!", lines[0]);
    }

    [Fact]
    public void ParsesCredits()
    {
        var c = SongTextParser.Credits("<p><i>Text:</i> Parley P. Pratt, 1807–1857</p><p><i>Music:</i> George Careless, 1839–1932</p><p>© 1985 IRI</p>");
        Assert.Equal(3, c.Count);
        Assert.Equal(new Credit("Text:", "Parley P. Pratt, 1807–1857"), c[0]);
        Assert.Equal(new Credit("", "© 1985 IRI"), c[2]);
    }

    [Fact]
    public void CitesInChurchStyle()
    {
        var hymn = new Song { Collection = "hymns", Slug = "x", Number = "301", Title = "I Am a Child of God" };
        Assert.Equal("“I Am a Child of God,” Hymns, no. 301", Citation.For(hymn, "Hymns"));
        var cs = new Song { Collection = "childrens-songbook", Slug = "y", Number = "12", Title = "A Child’s Prayer" };
        Assert.Equal("“A Child’s Prayer,” Children’s Songbook, 12", Citation.For(cs, "Children’s Songbook"));
    }

    [Theory]
    [InlineData("morning breaks", "\"morning\"* AND \"breaks\"*")]
    [InlineData("\"shadows flee\"", "\"shadows flee\"")]
    [InlineData("Zion’s", "\"Zion's\"*")]
    [InlineData("  ", "")]
    [InlineData("Latter-day", "\"Latter\"* AND \"day\"*")]          // punctuation separates words, as in the index
    [InlineData("हिंदी", "\"हिंदी\"*")]                               // vowel signs stay in the word
    public void BuildsSearchQueries(string input, string expected) => Assert.Equal(expected, LibraryDb.FtsQuery(input));

    [Fact]
    public void SearchesAcrossPunctuationAndOddCharacters()
    {
        Assert.NotEmpty(f.Db.Search("Latter-day"));
        // Topics and names with an apostrophe, an ampersand or an accent (stored escaped in JSON) still filter.
        foreach (var tag in f.Db.AllTags().Where(t => t.Any(ch => ch is '\'' or '&' || ch > 127)).Take(5))
            Assert.NotEmpty(f.Db.Search("", new LibraryDb.SearchFilter(Tag: tag)));
        foreach (var person in f.Db.AllPeople().Where(t => t.Any(ch => ch is '\'' || ch > 127)).Take(5))
            Assert.NotEmpty(f.Db.Search("", new LibraryDb.SearchFilter(Person: person)));
        Assert.Contains(f.Db.Search("", new LibraryDb.SearchFilter(Person: "parley p. pratt")), s => s.Id == "hymns/the-morning-breaks");
    }
}

/// <summary>A library of its own, for tests that change it.</summary>
public sealed class LibraryUpdateTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "hymns-tests-" + Guid.NewGuid().ToString("N"));
    readonly LibraryDb db;

    public LibraryUpdateTests()
    {
        db = new LibraryDb(new LibraryPaths(TestData.SeedFolder, folder));
        db.EnsureSeed();
    }

    public void Dispose()
    {
        db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(folder, true); } catch { }
    }

    [Fact]
    public void AnAppUpdateKeepsWhatTheUserAdded()
    {
        // A recording attached to a built-in hymn, and a new release added by "Check for new songs".
        string mp3 = Path.Combine(folder, "Music", "mine.mp3");
        Directory.CreateDirectory(Path.GetDirectoryName(mp3)!);
        File.WriteAllBytes(mp3, [1, 2, 3]);
        db.SetFiles("hymns/the-morning-breaks", audio: mp3);
        db.MergeCatalog(new SeedCollection { Slug = "hymns", Title = "Hymns", Short = "Hymns", Songs = [new SeedSong { Number = "9999", Title = "A New Release", Slug = "a-new-release" }] });
        db.SetFavorite("hymns/a-new-release", true);

        db.SetMeta("seed_version", "older");
        Assert.True(db.EnsureSeed());

        Assert.Equal(mp3, db.GetFiles("hymns/the-morning-breaks").audio);
        Assert.NotNull(db.GetSong("hymns/a-new-release"));
        Assert.True(db.IsFavorite("hymns/a-new-release"));
        Assert.Equal(341, db.GetSongs("hymns").Count(s => s.Slug != "a-new-release"));
    }

    [Fact]
    public void RemovingDownloadsTakesTheirWordsOutOfSearch()
    {
        db.MergeCatalog(new SeedCollection { Slug = "hymns", Title = "Hymns", Short = "Hymns", Songs = [new SeedSong { Number = "9998", Title = "Downloaded Song", Slug = "downloaded-song" }] });
        string text = Path.Combine(folder, "Downloads", "hymns", "downloaded-song.json");
        Directory.CreateDirectory(Path.GetDirectoryName(text)!);
        File.WriteAllText(text, File.ReadAllText(Path.Combine(TestData.SeedFolder, "hymns", "the-morning-breaks.json")).Replace("shadows flee", "zebras quietly wander"));
        db.CompleteDownload("hymns/downloaded-song", null, null, text);
        Assert.Contains(db.Search("zebras quietly wander"), s => s.Id == "hymns/downloaded-song");

        db.ForgetDownloadedSongs();
        Assert.DoesNotContain(db.Search("zebras quietly wander"), s => s.Id == "hymns/downloaded-song");
        Assert.NotNull(db.GetSong("hymns/downloaded-song"));
    }

    [Fact]
    public void DownloadsFromManyThreadsAtOnce()
    {
        // The offline downloader finishes songs on many threads while the window reads the library.
        var ids = db.GetSongs("childrens-songbook").Take(40).Select(s => s.Id).ToList();
        Parallel.ForEach(ids, new ParallelOptions { MaxDegreeOfParallelism = 8 }, id =>
        {
            db.CompleteDownload(id, null, null, null);
            db.Search("child");
            db.SaveSetlist(new Setlist { Name = "t" });
        });
        Assert.Equal(40, db.GetSetlists().Count(s => s.Name == "t"));
    }

    [Fact]
    public void FindsWordsInsideLinesWrittenWithoutSpaces()
    {
        // Chinese, Japanese and Thai lines have no spaces between words: any run of characters is found.
        var zh = db.AddUserSong("讚美詩", SongKind.Audio, null, null, null, new SongText { Verses = [new Verse(1, false, ["我們感謝神賜先知指引"])] });
        var ja = db.AddUserSong("賛美歌", SongKind.Audio, null, null, null, new SongText { Verses = [new Verse(1, false, ["かみのみこころをおしえて"])] });
        var th = db.AddUserSong("เพลงสรรเสริญ", SongKind.Audio, null, null, null, new SongText { Verses = [new Verse(1, false, ["ขอบคุณพระผู้เป็นเจ้า"])] });
        Assert.Contains(db.Search("先知"), s => s.Id == zh.Id);
        Assert.Contains(db.Search("みこころ"), s => s.Id == ja.Id);
        Assert.Contains(db.Search("พระผู้"), s => s.Id == th.Id);
        Assert.DoesNotContain(db.Search("知先"), s => s.Id == zh.Id);   // in that order only
    }

    [Fact]
    public void RebuildingTheIndexKeepsTheWordsOfMusicTheUserAdded()
    {
        db.AddUserSong("My Song", SongKind.Audio, null, null, null, new SongText { Verses = [new Verse(1, false, ["first line here", "kumquats are lovely"])] });
        Assert.Single(db.Search("kumquats"));
        db.SetMeta("search_index", "1");
        db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var again = new LibraryDb(new LibraryPaths(TestData.SeedFolder, folder));
        Assert.Single(again.Search("kumquats"));
        Assert.Equal("3", again.GetMeta("search_index"));
    }

    [Fact]
    public void FindsRareChineseCharacters()
    {
        var song = db.AddUserSong("𠀋字歌", SongKind.Audio, null, null, null, new SongText { Verses = [new Verse(1, false, ["我們唱𠀋字之歌"])] });
        Assert.Contains(db.Search("𠀋"), s => s.Id == song.Id);
    }
}
