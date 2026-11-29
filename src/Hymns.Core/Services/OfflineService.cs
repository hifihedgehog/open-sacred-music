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

    /// <summary>Progress: files done of total, failures, bytes so far, current speed (bytes/second) and what's downloading.</summary>
    public sealed record Status(int Done, int Total, int Failed, string Current, long Bytes = 0, double BytesPerSecond = 0, long EstimatedBytes = 0)
    {
        public TimeSpan? Remaining => BytesPerSecond > 1000 && EstimatedBytes > Bytes ? TimeSpan.FromSeconds((EstimatedBytes - Bytes) / BytesPerSecond) : null;
    }

    public sealed record Result(int Downloaded, int Failed, bool Cancelled, IReadOnlyList<string> FailedTitles);

    // Typical sizes: a recording about 5 MB; a song's music, words and printed page about 150 KB.
    const long RecordingBytes = 5_000_000, MusicBytes = 150_000;

    /// <summary>What still needs downloading for <paramref name="scope"/>.</summary>
    public Plan PlanFor(IEnumerable<Song> scope, bool accompaniment, bool vocal, bool music = true)
    {
        var items = new List<Item>();
        int already = 0;
        long bytes = 0;
        foreach (var s in scope.DistinctBy(s => s.Id))
        {
            if (music && songs.NeedsDownload(s)) { items.Add(new Item(s, Kind.Music)); bytes += MusicBytes; }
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

    /// <summary>Downloads the plan: <paramref name="concurrency"/> files at once, each large file in
    /// <paramref name="parts"/> pieces at once. A file that fails is tried three times, then skipped.
    /// Files already stored were left out of the plan, so a stopped download continues where it was.</summary>
    public async Task<Result> RunAsync(Plan plan, IProgress<Status>? progress = null, CancellationToken ct = default, int concurrency = 6, int parts = 3)
    {
        int done = 0, failed = 0, downloaded = 0;
        long bytes = 0;
        var failedTitles = new System.Collections.Concurrent.ConcurrentBag<string>();
        var active = new System.Collections.Concurrent.ConcurrentDictionary<Item, string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // Speed over the last few seconds.
        var samples = new Queue<(double t, long b)>();
        object sampleGate = new();
        double Speed()
        {
            lock (sampleGate)
            {
                double now = clock.Elapsed.TotalSeconds;
                samples.Enqueue((now, Interlocked.Read(ref bytes)));
                while (samples.Count > 2 && now - samples.Peek().t > 5) samples.Dequeue();
                var first = samples.Peek();
                return now - first.t > 0.3 ? (Interlocked.Read(ref bytes) - first.b) / (now - first.t) : 0;
            }
        }
        void Report() => progress?.Report(new Status(done, plan.Items.Count, failed, string.Join(", ", active.Values.Take(3)), Interlocked.Read(ref bytes), Speed(), plan.EstimatedBytes));

        using var ticker = new Timer(_ => Report(), null, 500, 500);
        Report();
        try
        {
            await Parallel.ForEachAsync(plan.Items, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 16), CancellationToken = ct }, async (item, token) =>
            {
                active[item] = item.Song.Title;
                bool ok = false;
                for (int attempt = 1; attempt <= 3 && !ok; attempt++)
                {
                    try
                    {
                        switch (item.Kind)
                        {
                            case Kind.Music: await songs.DownloadSongAsync(item.Song, token); break;
                            case Kind.Accompaniment: await songs.GetRecordingAsync(item.Song, vocal: false, token, parts, n => Interlocked.Add(ref bytes, n)); break;
                            case Kind.Vocal: await songs.GetRecordingAsync(item.Song, vocal: true, token, parts, n => Interlocked.Add(ref bytes, n)); break;
                        }
                        ok = true;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception) when (attempt < 3) { await Task.Delay(TimeSpan.FromSeconds(attempt * 2), token); }
                    catch (Exception) { }
                }
                active.TryRemove(item, out _);
                if (ok) Interlocked.Increment(ref downloaded);
                else { Interlocked.Increment(ref failed); failedTitles.Add(item.Song.Title); }
                Interlocked.Increment(ref done);
            });
        }
        catch (OperationCanceledException) { Report(); return new Result(downloaded, failed, true, failedTitles.ToList()); }
        Report();
        return new Result(downloaded, failed, false, failedTitles.ToList());
    }
}