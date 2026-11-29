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
    public string? Url => Song.Collection == Collection.Mine ? null : ChurchMusicLibrary.SongPage(Song.Slug);
    public int VerseCount => Math.Max(Written?.LyricNumbers.Count ?? 0, Text.Verses.Count(v => !v.IsChorus));
}

public sealed class SongService(LibraryDb db, ChurchMusicLibrary library)
{
    /// <summary>Opens a song, fetching it from the Church music library first if it isn't stored yet.</summary>
    public async Task<OpenedSong> OpenAsync(string id, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var song = db.GetSong(id) ?? throw new KeyNotFoundException("This song is no longer in the library.");
        var (music, pdf, text, audio) = db.GetFiles(id);
        bool missing = (music == null || !File.Exists(music)) && (pdf == null || !File.Exists(pdf)) && (audio == null || !File.Exists(audio));
        if (missing && song.Collection != Collection.Mine)
        {
            progress?.Report("Getting this song from the Church music library…");
            await DownloadAsync(song, ct);
            (music, pdf, text, audio) = db.GetFiles(id);
            song = db.GetSong(id)!;
        }
        if ((music == null || !File.Exists(music)) && (pdf == null || !File.Exists(pdf)) && (audio == null || !File.Exists(audio)))
            throw new FileNotFoundException("The music for this song isn't available.");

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
        var (music, pdf, _, audio) = db.GetFiles(song.Id);
        return !(music != null && File.Exists(music)) && !(pdf != null && File.Exists(pdf)) && !(audio != null && File.Exists(audio));
    }

    /// <summary>Fetches a song's words and music from the Church music library and stores them.</summary>
    public Task DownloadSongAsync(Song song, CancellationToken ct = default) => DownloadAsync(song, ct);

    async Task DownloadAsync(Song song, CancellationToken ct)
    {
        var dl = await library.GetSongAsync(song.Slug, ct);
        string dir = Path.Combine(db.Paths.DownloadsFolder, song.Collection);
        Directory.CreateDirectory(dir);
        string textPath = Path.Combine(dir, song.Slug + ".json");
        await File.WriteAllTextAsync(textPath, dl.DetailsJson, ct);
        string? musicPath = null, pdfPath = null;
        if (dl.MxlUrl != null) { musicPath = Path.Combine(dir, song.Slug + ".mxl"); await library.DownloadAsync(dl.MxlUrl, musicPath, ct); }
        if (dl.PdfUrl != null) { pdfPath = Path.Combine(dir, song.Slug + ".pdf"); await library.DownloadAsync(dl.PdfUrl, pdfPath, ct); }
        if (musicPath == null && pdfPath == null) throw new FileNotFoundException("The Church music library has no sheet music for this song.");
        db.CompleteDownload(SongId.Of(song.Collection, song.Slug), musicPath, pdfPath, textPath);
    }

    /// <summary>Checks the Church music library for new songs. Returns how many were added.</summary>
    public async Task<int> UpdateSongListAsync(CancellationToken ct = default)
    {
        int added = 0;
        foreach (var c in db.GetCollections().Where(c => !c.IsMine))
        {
            var latest = await library.GetCollectionAsync(c.Slug, c.Title, c.Short, ct);
            if (latest.Songs.Count > 0) added += db.MergeCatalog(latest);
        }
        return added;
    }

    /// <summary>Downloads (once) and returns the local path of a song's recorded accompaniment or vocal track.</summary>
    public async Task<string> GetRecordingAsync(Song song, bool vocal, CancellationToken ct = default, int parts = 1, Action<long>? onBytes = null)
    {
        string? url = vocal ? song.VocalUrl : song.AccompanimentUrl;
        if (string.IsNullOrEmpty(url)) throw new FileNotFoundException("There's no recording for this song.");
        string path = RecordingPath(song, vocal);
        if (!File.Exists(path)) await library.DownloadAsync(url, path, ct, parts, onBytes);
        return path;
    }
}
