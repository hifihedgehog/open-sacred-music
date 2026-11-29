using System.Net;
using System.Text.Json;
using Hymns.Core.Data;

namespace Hymns.Core.Services;

/// <summary>Reads from the Church's music library, one request at a time and only when the user asks
/// (updating the song list, or opening a song that isn't stored yet).</summary>
public sealed class ChurchMusicLibrary(HttpClient http)
{
    public const string Api = "https://www.churchofjesuschrist.org/media/music/api";
    public static string SongPage(string slug) => $"https://www.churchofjesuschrist.org/media/music/songs/{Uri.EscapeDataString(slug)}?lang=eng";

    public static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, MaxConnectionsPerServer = 32, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("HymnsApp/2.0 (personal use)");
        return h;
    }

    /// <summary>The current song list of one collection.</summary>
    public async Task<SeedCollection> GetCollectionAsync(string slug, string title, string shortName, CancellationToken ct = default)
    {
        string ident = JsonSerializer.Serialize(new { lang = "eng", limit = 500, offset = 0, orderByKey = new[] { "bookSongPosition" }, bookQueryList = new[] { slug } });
        string url = $"{Api}?type=songsFilteredList&lang=eng&identifier={Uri.EscapeDataString(ident)}&batchSize=500";
        using var doc = JsonDocument.Parse(await GetStringAsync(url, ct));
        var c = new SeedCollection { Slug = slug, Title = title, Short = shortName };
        foreach (var s in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var song = new SeedSong
            {
                Number = Str(s, "songNumber"), Title = Str(s, "title"), Slug = Str(s, "slug"), Section = Str(s, "bookSectionTitle"),
                Authors = Names(s, "authors"), Composers = Names(s, "composers"),
                Tags = s.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array ? t.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : [],
                Audio = new SeedAudio(),
            };
            if (s.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    string type = Str(a, "assetType"), u = Str(a, "distributionUrl");
                    if (type == "AUDIO_ACCOMPANIMENT") song.Audio.Accompaniment = u;
                    else if (type.StartsWith("AUDIO_VOCAL", StringComparison.Ordinal)) song.Audio.Vocal = u;
                }
            if (song.Slug.Length > 0) c.Songs.Add(song);
        }
        return c;
    }

    public sealed record SongDownload(string DetailsJson, string? MxlUrl, string? PdfUrl);

    /// <summary>A song's details (words, credits, scriptures) and the addresses of its music files.</summary>
    public async Task<SongDownload> GetSongAsync(string slug, CancellationToken ct = default)
    {
        string json = await GetStringAsync($"{Api}?type=song&lang=eng&identifier={Uri.EscapeDataString(slug)}", ct);
        using var doc = JsonDocument.Parse(json);
        string? mxl = null, pdf = null, mobilePdf = null;
        if (doc.RootElement.TryGetProperty("data", out var d) && d.TryGetProperty("assets", out var assets))
            foreach (var a in assets.EnumerateArray())
            {
                string type = Str(a, "assetType"), u = Str(a, "distributionUrl");
                if (type == "MXL") mxl ??= u;
                else if (type == "PDF") pdf ??= u;
                else if (type == "MOBILE_PDF") mobilePdf ??= u;
            }
        return new SongDownload(json, mxl, pdf ?? mobilePdf);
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
        string tmp = path + ".part";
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
                if (r.StatusCode != HttpStatusCode.PartialContent) throw new IOException($"The Church music library didn't send part of the file ({(int)r.StatusCode}).");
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
                if (want != 0) throw new IOException("A download was cut short.");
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

    async Task<string> GetStringAsync(string url, CancellationToken ct)
    {
        using var r = await SendAsync(url, ct);
        return await r.Content.ReadAsStringAsync(ct);
    }

    async Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct)
    {
        HttpResponseMessage r;
        try { r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException) { throw new IOException("Couldn't reach the Church music library. Check your internet connection."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("The Church music library didn't answer in time. Try again later."); }
        if (r.IsSuccessStatusCode) return r;
        int code = (int)r.StatusCode;
        r.Dispose();
        throw new IOException(code is 403 or 429
            ? $"The Church music library declined the request ({code}). Try again later."
            : $"The Church music library returned an error ({code}).");
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static List<string> Names(JsonElement e, string name) =>
        e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Select(p => Str(p, "personName")).Where(n => n.Length > 0).ToList()
            : [];
}
