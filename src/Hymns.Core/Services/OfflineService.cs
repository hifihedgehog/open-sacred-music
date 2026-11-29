using Hymns.Core.Data;

namespace Hymns.Core.Services;

/// <summary>Makes songs available without the Internet: the Church's recordings (accompaniment and
/// with voices) and any songs whose music isn't stored yet. Runs only when the user asks, one file at a
/// time with a short pause, skipping what's already stored, so it can stop and pick up again.</summary>
public sealed class OfflineService(SongService songs)
{
    public enum Kind { Music, Accompaniment, Vocal }

    public sealed record Item(Song Song, Kind Kind);

    public sealed record Plan(IReadOnlyList<Item> Items, int AlreadyOffline, long EstimatedBytes)
    {
        public bool IsEmpty => Items.Count == 0;
    }

    public sealed record Status(int Done, int Total, int Failed, string Current);

    public sealed record Result(int Downloaded, int Failed, bool Cancelled, IReadOnlyList<string> FailedTitles);

    // Typical sizes: a recording about 5 MB; a song's music, words and printed page about 150 KB.
    const long RecordingBytes = 5_000_000, MusicBytes = 150_000;

    /// <summary>What still needs downloading for <paramref name="scope"/>.</summary>
    public Plan PlanFor(IEnumerable<Song> scope, bool accompaniment, bool vocal)
    {
        var items = new List<Item>();
        int already = 0;
        long bytes = 0;
        foreach (var s in scope.DistinctBy(s => s.Id))
        {
            if (songs.NeedsDownload(s)) { items.Add(new Item(s, Kind.Music)); bytes += MusicBytes; }
            if (accompaniment && !string.IsNullOrEmpty(s.AccompanimentUrl))
            {
                if (songs.HasRecording(s, false)) already++;
                else { items.Add(new Item(s, Kind.Accompaniment)); bytes += RecordingBytes; }
            }
            if (vocal && !string.IsNullOrEmpty(s.VocalUrl))
            {
                if (songs.HasRecording(s, true)) already++;
                else { items.Add(new Item(s, Kind.Vocal)); bytes += RecordingBytes; }
            }
        }
        return new Plan(items, already, bytes);
    }

    /// <summary>Downloads the plan's items in order. Failed items are tried three times, then skipped.</summary>
    public async Task<Result> RunAsync(Plan plan, IProgress<Status>? progress = null, CancellationToken ct = default, TimeSpan? pause = null)
    {
        var gap = pause ?? TimeSpan.FromMilliseconds(400);
        int done = 0, failed = 0, downloaded = 0;
        var failedTitles = new List<string>();
        foreach (var item in plan.Items)
        {
            if (ct.IsCancellationRequested) return new Result(downloaded, failed, true, failedTitles);
            string what = item.Kind switch { Kind.Music => "music", Kind.Vocal => "recording with voices", _ => "recording" };
            progress?.Report(new Status(done, plan.Items.Count, failed, $"{item.Song.Title} ({what})"));
            bool ok = false;
            for (int attempt = 1; attempt <= 3 && !ok; attempt++)
            {
                try
                {
                    switch (item.Kind)
                    {
                        case Kind.Music: await songs.DownloadSongAsync(item.Song, ct); break;
                        case Kind.Accompaniment: await songs.GetRecordingAsync(item.Song, vocal: false, ct); break;
                        case Kind.Vocal: await songs.GetRecordingAsync(item.Song, vocal: true, ct); break;
                    }
                    ok = true;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new Result(downloaded, failed, true, failedTitles); }
                catch (Exception) when (attempt < 3)
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(attempt * 3), ct); } catch (OperationCanceledException) { return new Result(downloaded, failed, true, failedTitles); }
                }
                catch (Exception) { }
            }
            if (ok) downloaded++; else { failed++; failedTitles.Add(item.Song.Title); }
            done++;
            progress?.Report(new Status(done, plan.Items.Count, failed, ""));
            try { await Task.Delay(gap, ct); } catch (OperationCanceledException) { return new Result(downloaded, failed, true, failedTitles); }
        }
        return new Result(downloaded, failed, false, failedTitles);
    }
}
