using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Hymns.Setup;

/// <summary>
/// Installs Hymns for the current user: copies the app to %LOCALAPPDATA%\Programs\Hymns, adds it to the
/// Start menu, lists it in Settings &gt; Apps (with an uninstaller), and offers it for MusicXML and setlist files.
/// No certificate and no administrator permission are needed.
/// </summary>
static class Installer
{
    public const string AppName = "Hymns";
    public const string PublisherName = "Hymns App";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Hymns";
    const string Marker = "HYMNSPK1";

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
    public static string AppExe => Path.Combine(InstallDir, "Hymns.exe");
    public static string UninstallerExe => Path.Combine(InstallDir, "Uninstall Hymns.exe");
    /// <summary>Favorites, setlists, notes, settings and downloads (the app's own data folder).</summary>
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
    static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

    public static string SelfPath => Assembly.GetEntryAssembly().Location;
    /// <summary>The version this Setup installs (the build stamps it on Setup's own assembly).</summary>
    public static Version SetupVersion => Normal(Assembly.GetEntryAssembly().GetName().Version);

    /// <summary>"2.6.0" and "2.6.0.0" are the same version.</summary>
    static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    public static string Display(Version v) => v == null ? "" : v.ToString(v.Revision > 0 ? 4 : 3);

    /// <summary>The installed version, from Settings &gt; Apps, if Hymns is installed and still there.</summary>
    public static Version InstalledVersion
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            if (key?.GetValue("DisplayVersion") is string s && File.Exists(AppExe) && Version.TryParse(s, out var v)) return Normal(v);
            return null;
        }
    }

    // ------------------------------------------------------------------ payload
    /// <summary>The app, zipped, appended to this exe: [exe][zip][zip length: 8 bytes][HYMNSPK1].</summary>
    public sealed class Payload
    {
        public long Offset, Length;
        public static Payload Find()
        {
            using var f = File.OpenRead(SelfPath);
            if (f.Length < 16) return null;
            f.Seek(-16, SeekOrigin.End);
            var tail = new byte[16];
            ReadExactly(f, tail);
            if (Encoding.ASCII.GetString(tail, 8, 8) != Marker) return null;
            long len = BitConverter.ToInt64(tail, 0);
            long offset = f.Length - 16 - len;
            return len > 0 && offset > 0 ? new Payload { Offset = offset, Length = len } : null;
        }
    }

    /// <summary>This PC's processor (not the one Setup happens to run as).</summary>
    public static string Architecture
    {
        get
        {
            try
            {
                if (IsWow64Process2(Process.GetCurrentProcess().Handle, out _, out ushort native))
                    return native switch { 0xAA64 => "arm64", 0x8664 => "x64", 0x014C => "x86", _ => Environment.Is64BitOperatingSystem ? "x64" : "x86" };
            }
            catch (EntryPointNotFoundException) { }
            return Environment.Is64BitOperatingSystem ? "x64" : "x86";
        }
    }

    /// <summary>Space the app takes once installed on this PC.</summary>
    public static long InstalledSize(Payload p)
    {
        using var zip = OpenZip(p, out var file);
        using (file) return Entries(zip).Sum(e => e.Length);
    }

    static ZipArchive OpenZip(Payload p, out Stream file)
    {
        file = File.OpenRead(SelfPath);
        return new ZipArchive(new SubStream(file, p.Offset, p.Length), ZipArchiveMode.Read);
    }

    /// <summary>An entry's path with forward slashes (zips made by Windows PowerShell use backslashes).</summary>
    static string PathOf(ZipArchiveEntry e) => e.FullName.Replace('\\', '/');

    /// <summary>The files for this PC: everything shared, plus this processor's own.</summary>
    static IEnumerable<ZipArchiveEntry> Entries(ZipArchive zip)
    {
        string arch = Architecture + "/";
        bool hasArch = zip.Entries.Any(e => PathOf(e).StartsWith(arch, StringComparison.OrdinalIgnoreCase));
        if (!hasArch) throw new InvalidOperationException($"This copy of Setup doesn't include Hymns for {Architecture} PCs.");
        return zip.Entries.Where(e => e.Name.Length > 0 &&
            (PathOf(e).StartsWith("common/", StringComparison.OrdinalIgnoreCase) || PathOf(e).StartsWith(arch, StringComparison.OrdinalIgnoreCase)));
    }

    // ------------------------------------------------------------------ install
    public static void Install(Payload p, Action<string, double> progress, CancellationToken ct)
    {
        string staging = InstallDir + ".new", old = InstallDir + ".old";
        DeleteDir(staging);
        DeleteDir(old);
        Directory.CreateDirectory(staging);

        progress("Copying files…", 0);
        using (var zip = OpenZip(p, out var file))
        using (file)
        {
            var entries = Entries(zip).ToList();
            long total = Math.Max(1, entries.Sum(e => e.Length)), done = 0;
            var buffer = new byte[1 << 20];
            foreach (var e in entries)
            {
                ct.ThrowIfCancellationRequested();
                string rel = PathOf(e).Substring(PathOf(e).IndexOf('/') + 1).Replace('/', Path.DirectorySeparatorChar);
                string dest = Path.GetFullPath(Path.Combine(staging, rel));
                if (!dest.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;   // never outside the folder
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                using var src = e.Open();
                using var dst = File.Create(dest);
                int n;
                while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    dst.Write(buffer, 0, n);
                    done += n;
                    progress("Copying files…", (double)done / total);
                }
            }
        }

        // The uninstaller: this Setup without the app inside.
        using (var self = File.OpenRead(SelfPath))
        using (var dst = File.Create(Path.Combine(staging, Path.GetFileName(UninstallerExe))))
            CopyBytes(self, dst, p.Offset);

        progress("Finishing…", 1);
        CloseRunningApp();
        if (Directory.Exists(InstallDir)) MoveWithRetry(InstallDir, old);
        MoveWithRetry(staging, InstallDir);
        DeleteDir(old);

        long size = Directory.EnumerateFiles(InstallDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        CreateShortcut(StartMenuLink, AppExe, "Find, display, practice, play, present and share hymns and sheet music.");
        Register(size);
        RegisterFileTypes();
    }

    static void Register(long size)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", Display(SetupVersion));
        key.SetValue("Publisher", PublisherName);
        key.SetValue("DisplayIcon", AppExe + ",0");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{UninstallerExe}\" /uninstall");
        key.SetValue("QuietUninstallString", $"\"{UninstallerExe}\" /uninstall /quiet");
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, size / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    // File types Hymns opens. Offered in "Open with" (MusicXML) or made the default (its own setlists).
    static readonly (string ext, string progId, string description, bool own)[] FileTypes =
    [
        (".mxl", "Hymns.MusicXML", "MusicXML score", false),
        (".musicxml", "Hymns.MusicXML", "MusicXML score", false),
        (".hymnset", "Hymns.Setlist", "Hymns setlist", true),
    ];

    static void RegisterFileTypes()
    {
        using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
        foreach (var (ext, progId, description, own) in FileTypes)
        {
            using (var pk = classes.CreateSubKey(progId))
            {
                pk.SetValue("", description);
                using (var icon = pk.CreateSubKey("DefaultIcon")) icon.SetValue("", AppExe + ",0");
                using (var cmd = pk.CreateSubKey(@"shell\open\command")) cmd.SetValue("", $"\"{AppExe}\" \"%1\"");
            }
            using var ek = classes.CreateSubKey(ext);
            using (var owp = ek.CreateSubKey("OpenWithProgids")) owp.SetValue(progId, "");
            if (own && string.IsNullOrEmpty(ek.GetValue("") as string)) ek.SetValue("", progId);
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED
    }

    // ------------------------------------------------------------------ uninstall
    public static void Uninstall(bool removeData, Action<string, double> progress)
    {
        progress("Closing Hymns…", 0);
        CloseRunningApp();
        progress("Removing Hymns…", 0.3);
        TryDelete(StartMenuLink);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        using (var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true))
        {
            if (classes != null)
                foreach (var (ext, progId, _, own) in FileTypes)
                {
                    classes.DeleteSubKeyTree(progId, false);
                    using var ek = classes.OpenSubKey(ext, true);
                    if (ek == null) continue;
                    using (var owp = ek.OpenSubKey("OpenWithProgids", true)) owp?.DeleteValue(progId, false);
                    if (own && ek.GetValue("") as string == progId) ek.DeleteValue("", false);
                }
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        progress("Removing files…", 0.6);
        DeleteDir(InstallDir);
        if (removeData) DeleteDir(DataDir);
        progress("Done", 1);
    }

    /// <summary>The uninstaller can't delete itself while it runs, so it runs from a copy in the temp folder.</summary>
    public static bool RelaunchFromTempIfInstalled(string[] args)
    {
        if (!SelfPath.StartsWith(InstallDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
        string temp = Path.Combine(Path.GetTempPath(), "Hymns-Uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
        File.Copy(SelfPath, temp);
        Process.Start(new ProcessStartInfo(temp, string.Join(" ", args.Select(a => "\"" + a + "\"")) + " /fromtemp") { UseShellExecute = false });
        return true;
    }

    /// <summary>Removes the temporary uninstaller copy a few seconds after it exits.</summary>
    public static void DeleteSelfLater()
    {
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 4 >nul & del /f /q \"{SelfPath}\"")
            { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch { }
    }

    // ------------------------------------------------------------------ helpers
    /// <summary>Copies of Hymns running from the install folder.</summary>
    public static List<Process> RunningApp()
    {
        var list = new List<Process>();
        foreach (var p in Process.GetProcessesByName("Hymns"))
        {
            string path = ImagePath(p.Id);
            if (path != null && path.StartsWith(InstallDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) list.Add(p);
        }
        return list;
    }

    /// <summary>A process's exe path (works across processor types, unlike Process.MainModule).</summary>
    static string ImagePath(int pid)
    {
        IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(int access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);

    static void CloseRunningApp()
    {
        foreach (var p in RunningApp())
        {
            try
            {
                p.CloseMainWindow();
                if (!p.WaitForExit(8000)) { p.Kill(); p.WaitForExit(5000); }
            }
            catch { }
        }
    }

    static void CreateShortcut(string path, string target, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        dynamic shell = Activator.CreateInstance(shellType);
        try
        {
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = target;
            link.WorkingDirectory = Path.GetDirectoryName(target);
            link.IconLocation = target + ",0";
            link.Description = description;
            link.Save();
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    static void MoveWithRetry(string from, string to)
    {
        for (int i = 0; ; i++)
        {
            try { Directory.Move(from, to); return; }
            catch (IOException) when (i < 20) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException) when (i < 20) { Thread.Sleep(500); }
        }
    }

    static void DeleteDir(string dir)
    {
        for (int i = 0; i < 10 && Directory.Exists(dir); i++)
        {
            try { Directory.Delete(dir, true); }
            catch (Exception) when (i < 9) { Thread.Sleep(500); }
        }
    }

    static void TryDelete(string file) { try { if (File.Exists(file)) File.Delete(file); } catch { } }

    static void CopyBytes(Stream src, Stream dst, long count)
    {
        var buffer = new byte[1 << 20];
        while (count > 0)
        {
            int n = src.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (n <= 0) throw new EndOfStreamException();
            dst.Write(buffer, 0, n);
            count -= n;
        }
    }

    static void ReadExactly(Stream s, byte[] buffer)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = s.Read(buffer, read, buffer.Length - read);
            if (n <= 0) throw new EndOfStreamException();
            read += n;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
}

/// <summary>A read-only window onto part of a stream (the zip at the end of Setup.exe).</summary>
sealed class SubStream(Stream inner, long offset, long length) : Stream
{
    long pos;
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get => pos; set => pos = value; }
    public override int Read(byte[] buffer, int off, int count)
    {
        long left = length - pos;
        if (left <= 0) return 0;
        inner.Position = offset + pos;
        int n = inner.Read(buffer, off, (int)Math.Min(count, left));
        pos += n;
        return n;
    }
    public override long Seek(long o, SeekOrigin origin)
    {
        pos = origin switch { SeekOrigin.Begin => o, SeekOrigin.Current => pos + o, _ => length + o };
        return pos;
    }
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int off, int count) => throw new NotSupportedException();
}
