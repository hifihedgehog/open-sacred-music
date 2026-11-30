using Hymns.Core.Data;
using Hymns.Core.Services;

namespace Hymns.App.Services;

/// <summary>Adds music files that appear in a chosen folder to "My music".</summary>
public sealed class FolderWatcher(ImportService importer, LibraryDb db, AppSettings settings) : IDisposable
{
    FileSystemWatcher? watcher;
    readonly HashSet<string> queued = new(StringComparer.OrdinalIgnoreCase);
    System.Threading.Timer? flush;

    public event Action<ImportService.Result>? Imported;

    /// <summary>Starts watching the chosen folder. Returns false (and watches nothing) if it can't be read,
    /// for example a network drive that's offline or a folder without permission.</summary>
    public bool Start()
    {
        Stop();
        string? folder = settings.WatchFolder;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;
        try
        {
            // Pick up anything added while the app was closed.
            var seen = Seen();
            foreach (var f in Directory.EnumerateFiles(folder))
                if (ImportService.CanImport(f) && !seen.Contains(Key(f))) Queue(f);
            watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, EnableRaisingEvents = true };
            watcher.Created += (_, e) => Queue(e.FullPath);
            watcher.Renamed += (_, e) => Queue(e.FullPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Stop();
            return false;
        }
    }

    public void Stop()
    {
        watcher?.Dispose();
        watcher = null;
    }

    void Queue(string path)
    {
        if (!ImportService.CanImport(path)) return;
        lock (queued) queued.Add(path);
        flush?.Dispose();
        flush = new System.Threading.Timer(_ => Flush(), null, 1500, System.Threading.Timeout.Infinite);
    }

    void Flush()
    {
        List<string> files;
        lock (queued) { files = queued.Where(File.Exists).ToList(); queued.Clear(); }
        // A file still being copied in waits for the copy to finish.
        var busy = files.Where(f => !Finished(f)).ToList();
        foreach (var f in busy) Queue(f);
        files = files.Except(busy).ToList();
        if (files.Count == 0) return;
        var seen = Seen();
        files = files.Where(f => !seen.Contains(Key(f))).ToList();
        if (files.Count == 0) return;
        App.RunOnUi(() =>
        {
            var result = importer.Import(files);
            foreach (var f in files) seen.Add(Key(f));
            db.SetMeta("watched_files", string.Join("\n", seen));
            Imported?.Invoke(result);
        });
    }

    HashSet<string> Seen() =>
        new((db.GetMeta("watched_files") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    static bool Finished(string path)
    {
        try { using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return true; }   // not ours to wait for; the import says what's wrong
    }

    static string Key(string path)
    {
        var fi = new FileInfo(path);
        return fi.Name + "|" + (fi.Exists ? fi.Length : 0);
    }

    public void Dispose() { Stop(); flush?.Dispose(); }
}
