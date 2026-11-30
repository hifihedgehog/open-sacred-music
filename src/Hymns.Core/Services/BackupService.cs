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

    /// <summary>Called at start-up, before the database opens: applies a staged restore.</summary>
    public static bool ApplyPending(string dataFolder)
    {
        string staging = Path.Combine(dataFolder, "restore-pending");
        if (!Directory.Exists(staging) || !File.Exists(Path.Combine(staging, "library.db"))) return false;
        foreach (var name in new[] { "library.db", "library.db-wal", "library.db-shm" })
        {
            string f = Path.Combine(dataFolder, name);
            if (File.Exists(f)) File.Delete(f);
        }
        foreach (var sub in new[] { "Music", "Downloads" })
        {
            string d = Path.Combine(dataFolder, sub);
            if (Directory.Exists(d)) Directory.Delete(d, true);
        }
        foreach (var f in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(dataFolder, Path.GetRelativePath(staging, f));
            if (Path.GetFileName(f) == Marker) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Move(f, dest, overwrite: true);
        }
        Directory.Delete(staging, true);
        return true;
    }
}
