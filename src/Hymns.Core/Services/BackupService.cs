using System.IO.Compression;
using System.Text.Json;
using Hymns.Core.Data;
using Hymns.Core.Text;

namespace Hymns.Core.Services;

/// <summary>Library backups (.zip): the database, imported music, downloaded songs and settings.</summary>
public static class BackupService
{
    const string Marker = "hymns-backup.json";

    public static void Create(LibraryDb db, string zipPath, string? settingsFile)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "hymns-backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            db.BackupTo(Path.Combine(tmp, "library.db"));
            if (File.Exists(zipPath)) File.Delete(zipPath);
            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(Path.Combine(tmp, "library.db"), "library.db", CompressionLevel.Optimal);
            foreach (var folder in new[] { db.Paths.MusicFolder, db.Paths.DownloadsFolder })
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    zip.CreateEntryFromFile(f, Path.GetRelativePath(db.Paths.DataFolder, f).Replace('\\', '/'), CompressionLevel.Optimal);
            }
            if (settingsFile != null && File.Exists(settingsFile)) zip.CreateEntryFromFile(settingsFile, "settings.json");
            var marker = zip.CreateEntry(Marker);
            using (var w = new StreamWriter(marker.Open()))
                w.Write(JsonSerializer.Serialize(new { app = "Hymns", version = 1, created = DateTime.UtcNow }));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    /// <summary>Checks a backup and unpacks it into a staging folder that replaces the data folder on next start.</summary>
    public static string Stage(string zipPath, string dataFolder)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.GetEntry(Marker) == null || zip.GetEntry("library.db") == null)
            throw new InvalidDataException(L.T("That file isn't an Open Sacred Music library backup."));
        string staging = Path.Combine(dataFolder, "restore-pending");
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        string root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            string dest = Path.GetFullPath(Path.Combine(staging, e.FullName));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // ignore paths that escape the folder
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, overwrite: true);
        }
        return staging;
    }

    /// <summary>Called at start-up, before the database opens: applies a staged restore. The current library
    /// is set aside first and put back if anything can't be moved (a file open in another app, say),
    /// so a restore either happens completely or not at all; it's tried again on the next start.</summary>
    public static bool ApplyPending(string dataFolder)
    {
        string staging = Path.Combine(dataFolder, "restore-pending");
        if (!Directory.Exists(staging) || !File.Exists(Path.Combine(staging, "library.db"))) return false;
        string aside = Path.Combine(dataFolder, "restore-previous");
        if (Directory.Exists(aside)) Directory.Delete(aside, true);
        Directory.CreateDirectory(aside);

        var incoming = Directory.EnumerateFileSystemEntries(staging).Select(Path.GetFileName).OfType<string>()
            .Where(n => n != Marker)
            .OrderBy(n => n == "library.db" ? 1 : 0)   // the database goes in last
            .ToList();
        // Folders first: they're the likeliest to be in use, and nothing has changed yet if they are.
        var replaced = new[] { "Music", "Downloads" }.Concat(incoming.Where(n => n is not ("Music" or "Downloads")))
            .Concat(["library.db", "library.db-wal", "library.db-shm"]).Distinct().ToList();

        var setAside = new List<string>();
        var movedIn = new List<string>();
        try
        {
            foreach (var n in replaced)
                if (Move(Path.Combine(dataFolder, n), Path.Combine(aside, n))) setAside.Add(n);
            foreach (var n in incoming)
                if (Move(Path.Combine(staging, n), Path.Combine(dataFolder, n))) movedIn.Add(n);
        }
        catch
        {
            // Put everything back as it was, and keep the staged backup for the next try.
            foreach (var n in movedIn) try { Move(Path.Combine(dataFolder, n), Path.Combine(staging, n)); } catch { }
            foreach (var n in setAside) try { Move(Path.Combine(aside, n), Path.Combine(dataFolder, n)); } catch { }
            throw;
        }
        try { Directory.Delete(staging, true); } catch { }
        try { Directory.Delete(aside, true); } catch { }
        return true;
    }

    static bool Move(string from, string to)
    {
        if (Directory.Exists(from)) { Directory.Move(from, to); return true; }
        if (File.Exists(from)) { File.Move(from, to); return true; }
        return false;
    }
}
