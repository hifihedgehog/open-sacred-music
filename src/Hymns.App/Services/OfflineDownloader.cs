using Hymns.Core.Services;

namespace Hymns.App.Services;

/// <summary>Runs one offline download at a time in the background, so the user can keep using the app.</summary>
public sealed class OfflineDownloader(OfflineService offline)
{
    CancellationTokenSource? cts;

    public bool IsRunning { get; private set; }
    public OfflineService.Status? Last { get; private set; }
    public string Scope { get; private set; } = "";
    /// <summary>Raised on the UI thread when progress changes.</summary>
    public event Action? Changed;
    /// <summary>Raised on the UI thread when a download finishes or is cancelled.</summary>
    public event Action<OfflineService.Result>? Finished;

    public OfflineService.Plan PlanFor(IEnumerable<Hymns.Core.Song> songs, bool accompaniment, bool vocal, bool music = true) => offline.PlanFor(songs, accompaniment, vocal, music);

    /// <summary>Files downloaded at the same time (1–8).</summary>
    public int Concurrency { get; set; } = 6;

    /// <summary>Starts downloading (call on the UI thread). Returns false if a download is already running.</summary>
    public bool Start(OfflineService.Plan plan, string scope)
    {
        if (IsRunning || plan.IsEmpty) return false;
        cts = new CancellationTokenSource();
        IsRunning = true;
        Scope = scope;
        Last = new OfflineService.Status(0, plan.Items.Count, 0, "");
        KeepAwake.Set("download", true);
        Changed?.Invoke();
        var progress = new Progress<OfflineService.Status>(s => { Last = s; Changed?.Invoke(); });
        _ = Run();
        return true;

        async Task Run()
        {
            OfflineService.Result result;
            try { result = await offline.RunAsync(plan, progress, cts.Token, Concurrency, parts: 3); }
            catch (Exception) { result = new OfflineService.Result(0, plan.Items.Count, false, []); }
            IsRunning = false;
            KeepAwake.Set("download", false);
            Changed?.Invoke();
            Finished?.Invoke(result);
        }
    }

    public void Cancel() => cts?.Cancel();
}
