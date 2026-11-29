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

    public void Start()
    {
        Stop();
        string? folder = settings.WatchFolder;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        // Pick up anything added while the app was closed.
        var seen = Seen();
        foreach (var f in Directory.EnumerateFiles(folder))
            if (ImportService.CanImport(f) && !seen.Contains(Key(f))) Queue(f);
        watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, EnableRaisingEvents = true };
        watcher.Created += (_, e) => Queue(e.FullPath);
        watcher.Renamed += (_, e) => Queue(e.FullPath);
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

    static string Key(string path)
    {
        var fi = new FileInfo(path);
        return fi.Name + "|" + (fi.Exists ? fi.Length : 0);
    }

    public void Dispose() { Stop(); flush?.Dispose(); }
}
