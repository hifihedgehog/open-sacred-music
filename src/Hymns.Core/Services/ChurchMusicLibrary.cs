using System.Net;
using System.Text.Json;
using Hymns.Core.Data;
using Hymns.Core.Text;

namespace Hymns.Core.Services;

/// <summary>Reads from the Church's music library, one request at a time and only when the user asks
/// (updating the song list, or opening a song that isn't stored yet).</summary>
public sealed class ChurchMusicLibrary(HttpClient http)
{
    public const string Api = "https://www.churchofjesuschrist.org/media/music/api";
    public static string SongPage(string slug, string lang = CollectionKey.English) =>
        $"https://www.churchofjesuschrist.org/media/music/songs/{Uri.EscapeDataString(slug)}?lang={Uri.EscapeDataString(lang)}";

    public static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, MaxConnectionsPerServer = 32, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("HymnsApp/2.0 (personal use)");
        return h;
    }

    /// <summary>The current song list of one collection ("book" in the Church's library) in one language.
    /// <paramref name="key"/> is the library's key for it (see <see cref="CollectionKey"/>).</summary>
    public async Task<SeedCollection> GetCollectionAsync(string book, string title, string shortName, CancellationToken ct = default,
        string lang = CollectionKey.English, string? key = null)
    {
        var c = new SeedCollection { Slug = key ?? CollectionKey.Of(book, lang), Title = title, Short = shortName };
        // Songs come in pages of 100 (larger pages can time out on the library's side).
        const int Page = 100;
        for (int offset = 0; ; offset += Page)
        {
            string ident = JsonSerializer.Serialize(new { lang, limit = Page, offset, orderByKey = new[] { "bookSongPosition" }, bookQueryList = new[] { book } });
            string url = $"{Api}?type=songsFilteredList&lang={Uri.EscapeDataString(lang)}&identifier={Uri.EscapeDataString(ident)}&batchSize={Page}";
            using var doc = JsonDocument.Parse(await GetStringAsync(url, ct));
            int count = 0;
            foreach (var s in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                count++;
                var song = new SeedSong
                {
                    Number = Str(s, "songNumber"), Title = PlainText(Str(s, "title")), Slug = Str(s, "slug"), Section = PlainText(Str(s, "bookSectionTitle")),
                    Authors = Names(s, "authors"), Composers = Names(s, "composers"),
                    Tags = s.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array ? t.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : [],
                    Audio = new SeedAudio(),
                    SheetMusic = s.TryGetProperty("sheetMusicAvailable", out var sm) && sm.ValueKind is JsonValueKind.True or JsonValueKind.False ? sm.GetBoolean() : null,
                    RecordingOnly = s.TryGetProperty("recordingAvailable", out var ra) && ra.ValueKind == JsonValueKind.True,
                };
                if (s.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                    foreach (var a in assets.EnumerateArray()) AddRecording(song.Audio, Str(a, "assetType"), Str(a, "distributionUrl"));
                if (song.Slug.Length > 0) c.Songs.Add(song);
            }
            int total = doc.RootElement.TryGetProperty("total", out var tt) && tt.ValueKind == JsonValueKind.Number ? tt.GetInt32() : 0;
            if (count < Page || offset + count >= total) break;
        }
        return c;
    }

    /// <summary>Accompaniment (or instrumental) and vocal recordings, from the Church's asset types.</summary>
    static void AddRecording(SeedAudio audio, string type, string url)
    {
        if (url.Length == 0) return;
        if (type is "AUDIO_ACCOMPANIMENT") audio.Accompaniment = url;
        else if (type is "AUDIO_INSTRUMENTAL") audio.Accompaniment ??= url;
        else if (type.StartsWith("AUDIO_VOCAL", StringComparison.Ordinal)) audio.Vocal ??= url;
    }

    /// <summary>A collection's title in a language, from the Church's library ("Himnos" for hymns in Spanish).</summary>
    public async Task<string> GetBookTitleAsync(string book, string lang, CancellationToken ct = default)
    {
        string json = await GetStringAsync($"{Api}?type=book&lang={Uri.EscapeDataString(lang)}&identifier={Uri.EscapeDataString(book)}", ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("data", out var d) ? PlainText(Str(d, "title")) : "";
    }

    /// <summary>How many songs a collection has in a language (0 when it isn't available in that language).</summary>
    public async Task<int> CountSongsAsync(string book, string lang, CancellationToken ct = default)
    {
        string ident = JsonSerializer.Serialize(new { lang, limit = 1, offset = 0, orderByKey = new[] { "bookSongPosition" }, bookQueryList = new[] { book } });
        string json = await GetStringAsync($"{Api}?type=songsFilteredList&lang={Uri.EscapeDataString(lang)}&identifier={Uri.EscapeDataString(ident)}&batchSize=1", ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("total", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : 0;
    }

    public sealed record SongDownload(string DetailsJson, string? MxlUrl, string? PdfUrl, string? AccompanimentUrl = null, string? VocalUrl = null);

    /// <summary>A song's details (words, credits, scriptures) and the addresses of its music files and recordings.</summary>
    public async Task<SongDownload> GetSongAsync(string slug, CancellationToken ct = default, string lang = CollectionKey.English)
    {
        string json = await GetStringAsync($"{Api}?type=song&lang={Uri.EscapeDataString(lang)}&identifier={Uri.EscapeDataString(slug)}", ct);
        using var doc = JsonDocument.Parse(json);
        string? mxl = null, pdf = null, mobilePdf = null;
        var audio = new SeedAudio();
        if (doc.RootElement.TryGetProperty("data", out var d) && d.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
            {
                string type = Str(a, "assetType"), u = Str(a, "distributionUrl");
                if (type == "MXL") mxl ??= u;
                else if (type == "PDF") pdf ??= u;
                else if (type == "MOBILE_PDF") mobilePdf ??= u;
                else AddRecording(audio, type, u);
            }
        return new SongDownload(json, mxl, pdf ?? mobilePdf, audio.Accompaniment, audio.Vocal);
    }

    /// <summary>Text without markup. Japanese titles carry reading aids (<c>&lt;ruby&gt;恵&lt;rt&gt;めぐ&lt;/rt&gt;&lt;/ruby&gt;</c>):
    /// the readings are left out, keeping the characters themselves.</summary>
    public static string PlainText(string s)
    {
        if (s.IndexOf('<') < 0 && s.IndexOf('&') < 0) return s;
        s = System.Text.RegularExpressions.Regex.Replace(s, @"<(rt|rp)\b[^>]*>.*?</\1>", "", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"<[^>]+>", "");
        return WebUtility.HtmlDecode(s).Trim();
    }

    public async Task<byte[]> GetBytesAsync(string url, CancellationToken ct = default)
    {
        using var r = await SendAsync(url, ct);
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Downloads a file to <paramref name="path"/> (written to a temporary file first). Files over
    /// 2 MB from servers that allow it are fetched as <paramref name="parts"/> pieces at once.
    /// <paramref name="onBytes"/> is told how many bytes arrived (from any thread).</summary>
    public async Task DownloadAsync(string url, string path, CancellationToken ct = default, int parts = 1, Action<long>? onBytes = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // A name of its own, so two downloads of the same file at once don't write over each other.
        string tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
        try
        {
            long length = 0;
            bool ranges = false;
            if (parts > 1)
            {
                try
                {
                    using var head = new HttpRequestMessage(HttpMethod.Head, url);
                    using var hr = await http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (hr.IsSuccessStatusCode)
                    {
                        length = hr.Content.Headers.ContentLength ?? 0;
                        ranges = hr.Headers.AcceptRanges.Contains("bytes");
                    }
                }
                catch (HttpRequestException) { /* fall back to one piece */ }
            }
    
            if (ranges && length > 2_000_000)
            {
                await using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) f.SetLength(length);
                long size = (length + parts - 1) / parts;
                await Task.WhenAll(Enumerable.Range(0, parts).Select(async i =>
                {
                    long from = i * size, to = Math.Min(length, from + size) - 1;
                    if (from > to) return;
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, to);
                    using var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (r.StatusCode != HttpStatusCode.PartialContent) throw new IOException(L.F("The Church music library didn't send part of the file ({0}).", (int)r.StatusCode));
                    await using var src = await r.Content.ReadAsStreamAsync(ct);
                    await using var dst = new FileStream(tmp, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                    dst.Position = from;
                    var buffer = new byte[81920];
                    long want = to - from + 1;
                    int n;
                    while (want > 0 && (n = await src.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, want)), ct)) > 0)
                    {
                        await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                        want -= n;
                        onBytes?.Invoke(n);
                    }
                    if (want != 0) throw new IOException(L.T("A download was cut short."));
                }));
            }
            else
            {
                using var r = await SendAsync(url, ct);
                await using var src = await r.Content.ReadAsStreamAsync(ct);
                await using var f = File.Create(tmp);
                var buffer = new byte[81920];
                int n;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await f.WriteAsync(buffer.AsMemory(0, n), ct);
                    onBytes?.Invoke(n);
                }
            }
            File.Move(tmp, path, overwrite: true);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } }
    }

    async Task<string> GetStringAsync(string url, CancellationToken ct)
    {
        using var r = await SendAsync(url, ct);
        return await r.Content.ReadAsStringAsync(ct);
    }

    async Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct)
    {
        HttpResponseMessage r;
        // The library's gateway sometimes times out or is briefly busy (502, 503, 504): try again a few times.
        for (int attempt = 0; ; attempt++)
        {
            try { r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct); }
            catch (HttpRequestException) { throw new IOException(L.T("Couldn't reach the Church music library. Check your internet connection.")); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new IOException(L.T("The Church music library didn't answer in time. Try again later.")); }
            if (r.IsSuccessStatusCode) return r;
            if ((int)r.StatusCode is 502 or 503 or 504 && attempt < 3)
            {
                r.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(1 + attempt * 2), ct);
                continue;
            }
            break;
        }
        int code = (int)r.StatusCode;
        r.Dispose();
        throw new IOException(code is 403 or 429
            ? L.F("The Church music library declined the request ({0}). Try again later.", code)
            : L.F("The Church music library returned an error ({0}).", code));
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static List<string> Names(JsonElement e, string name) =>
        e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Select(p => Str(p, "personName")).Where(n => n.Length > 0).ToList()
            : [];
}
