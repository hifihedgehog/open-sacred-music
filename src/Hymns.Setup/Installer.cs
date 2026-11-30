using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace Hymns.Setup;

/// <summary>
/// Installs Hymns as an MSIX app, like a Microsoft Store app: it appears in Start and in Settings &gt; Apps and
/// uninstalls from either. The package is signed with the app's own certificate, which Windows has to trust first:
/// the first time on a PC, Setup asks for administrator permission once to add it to the PC's Trusted People.
/// </summary>
static class Installer
{
    public const string AppName = "Open Sacred Music";
    public const string PublisherName = "Open Sacred Music";
    const string PackageName = "HymnsApp.Hymns";
    const string PackagePublisher = "CN=Hymns App Publisher";
    const string Marker = "HYMNSPK1";
    /// <summary>Where the earlier, non-MSIX Setup put Hymns (replaced by the MSIX).</summary>
    const string OldUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Hymns";
    static string OldDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hymns");   // the library folder keeps its first name

    public static string SelfPath => Assembly.GetEntryAssembly().Location;
    /// <summary>The version this Setup installs (the build stamps it on Setup's own assembly).</summary>
    public static Version SetupVersion => Normal(Assembly.GetEntryAssembly().GetName().Version);
    public static string Display(Version v) => v == null ? "" : v.ToString(v.Revision > 0 ? 4 : 3);
    /// <summary>"2.6.0" and "2.6.0.0" are the same version.</summary>
    static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    // ------------------------------------------------------------------ what's on this PC
    static Windows.ApplicationModel.Package FindPackage()
    {
        try { return new PackageManager().FindPackagesForUser(string.Empty, PackageName, PackagePublisher).FirstOrDefault(); }
        catch { return null; }
    }

    /// <summary>The installed MSIX version, if Hymns is installed.</summary>
    public static Version InstalledVersion
    {
        get
        {
            var v = FindPackage()?.Id.Version;
            return v == null ? null : new Version(v.Value.Major, v.Value.Minor, v.Value.Build, v.Value.Revision);
        }
    }

    /// <summary>True when the earlier, non-MSIX Hymns is installed (Setup replaces it).</summary>
    public static bool OldInstallPresent
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(OldUninstallKey); return key?.GetValue("UninstallString") is string; }
    }

    /// <summary>True when this PC already trusts the certificate Hymns is signed with.</summary>
    public static bool CertificateTrusted(Payload p)
    {
        var cert = new X509Certificate2(p.ReadFile("HymnsSigning.cer"));
        using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        return store.Certificates.Find(X509FindType.FindByThumbprint, cert.Thumbprint, false).Count > 0;
    }

    // ------------------------------------------------------------------ payload
    /// <summary>The app, zipped, appended to this exe: [exe][zip][zip length: 8 bytes][HYMNSPK1].
    /// The zip holds Hymns.msixbundle, HymnsSigning.cer and Dependencies\&lt;arch&gt;\*.msix.</summary>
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

        public ZipArchive Open(out Stream file)
        {
            file = File.OpenRead(SelfPath);
            return new ZipArchive(new SubStream(file, Offset, Length), ZipArchiveMode.Read);
        }

        public byte[] ReadFile(string name)
        {
            using var zip = Open(out var file);
            using (file)
            {
                var e = zip.Entries.First(x => PathOf(x).Equals(name, StringComparison.OrdinalIgnoreCase));
                using var s = e.Open();
                using var m = new MemoryStream();
                s.CopyTo(m);
                return m.ToArray();
            }
        }
    }

    /// <summary>An entry's path with forward slashes (zips made by Windows PowerShell use backslashes).</summary>
    static string PathOf(ZipArchiveEntry e) => e.FullName.Replace('\\', '/');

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

    // ------------------------------------------------------------------ install
    public static void Install(Payload p, Action<string, double> progress, CancellationToken ct)
    {
        string temp = Path.Combine(Path.GetTempPath(), "Hymns-Setup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(temp);
        try
        {
            // 1) Unpack the package, certificate and this processor's Windows App Runtime.
            string arch = Architecture;
            progress("Preparing…", 0);
            using (var zip = p.Open(out var file))
            using (file)
            {
                var entries = zip.Entries.Where(e => e.Name.Length > 0 && (!PathOf(e).StartsWith("Dependencies/", StringComparison.OrdinalIgnoreCase)
                    || PathOf(e).StartsWith($"Dependencies/{arch}/", StringComparison.OrdinalIgnoreCase))).ToList();
                long total = Math.Max(1, entries.Sum(e => e.Length)), done = 0;
                var buffer = new byte[1 << 20];
                foreach (var e in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    string dest = Path.GetFullPath(Path.Combine(temp, PathOf(e).Replace('/', Path.DirectorySeparatorChar)));
                    if (!dest.StartsWith(temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using var src = e.Open();
                    using var dst = File.Create(dest);
                    int n;
                    while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        dst.Write(buffer, 0, n);
                        done += n;
                        progress("Preparing…", 0.3 * done / total);
                    }
                }
            }

            // 2) Trust the signing certificate (administrator permission, once per PC).
            string cer = Path.Combine(temp, "HymnsSigning.cer");
            if (!CertificateTrusted(p))
            {
                progress("Waiting for permission to trust the app's certificate…", 0.3);
                TrustCertificateElevated(cer);
                if (!CertificateTrusted(p)) throw new InvalidOperationException("The certificate wasn't trusted, so Open Sacred Music can't be installed.");
            }

            // 3) Note an earlier non-MSIX install, to replace once this one is in (keeping its library).
            bool hadOld = OldInstallPresent;
            // 4) Install the MSIX with its runtime.
            ct.ThrowIfCancellationRequested();
            progress("Installing…", 0.35);
            var deps = Directory.Exists(Path.Combine(temp, "Dependencies", arch))
                ? Directory.GetFiles(Path.Combine(temp, "Dependencies", arch), "*.msix").Select(f => new Uri(f)).ToList()
                : new List<Uri>();
            var pm = new PackageManager();
            var op = pm.AddPackageAsync(new Uri(Path.Combine(temp, "Hymns.msixbundle")), deps,
                DeploymentOptions.ForceApplicationShutdown | DeploymentOptions.ForceUpdateFromAnyVersion);
            // Windows sits near the end for a while as it registers the app: say so, with a moving bar (-1).
            var reporter = new Progress<DeploymentProgress>(d =>
            {
                if (d.percentage >= 90) progress("Finishing installation. This can take a minute…", -1);
                else progress("Installing…", 0.35 + 0.6 * d.percentage / 90.0);
            });
            DeploymentResult result = Task.Run(() => op.AsTask(ct, reporter)).GetAwaiter().GetResult();
            if (result.ExtendedErrorCode != null)
                throw new InvalidOperationException(result.ErrorText + (result.ExtendedErrorCode != null ? $" (0x{result.ExtendedErrorCode.HResult:X8})" : ""));

            // The earlier version is removed only once the new one is in, so a failed install leaves it working.
            if (hadOld) { progress("Replacing the earlier version…", 0.96); RemoveOldInstall(); }

            // 5) Bring the earlier library (favorites, setlists, notes, settings) into the new install.
            progress("Finishing…", 0.97);
            if (hadOld || Directory.Exists(OldDataDir)) MigrateLibrary();
            progress("Done", 1);
        }
        finally { TryDeleteDir(temp); }
    }

    /// <summary>Asks for administrator permission and adds the certificate to the PC's Trusted People
    /// (by running this Setup again, elevated, with /trustcert).</summary>
    static void TrustCertificateElevated(string cer)
    {
        try
        {
            var psi = new ProcessStartInfo(SelfPath, $"/trustcert \"{cer}\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            using var proc = Process.Start(psi);
            proc.WaitForExit();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("Administrator permission is needed once on this PC, to trust the app's certificate. Run Setup again and choose Yes.");
        }
    }

    /// <summary>Runs elevated (/trustcert): adds the certificate to the PC's Trusted People.</summary>
    public static int TrustCertificate(string cer)
    {
        try
        {
            var cert = new X509Certificate2(cer);
            using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);
            store.Add(cert);
            return 0;
        }
        catch { return 1; }
    }

    /// <summary>Removes the earlier non-MSIX install (its library stays, to bring over).</summary>
    static void RemoveOldInstall()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(OldUninstallKey);
            string dir = key?.GetValue("InstallLocation") as string;
            string uninstaller = dir == null ? null : Path.Combine(dir, "Uninstall Hymns.exe");
            if (uninstaller != null && File.Exists(uninstaller))
            {
                using var proc = Process.Start(new ProcessStartInfo(uninstaller, "/uninstall /quiet") { UseShellExecute = false, CreateNoWindow = true });
                proc.WaitForExit(120000);
                // The uninstaller hands off to a copy of itself in the temp folder; wait for that to finish too.
                for (int i = 0; i < 120 && Registry.CurrentUser.OpenSubKey(OldUninstallKey) != null; i++) Thread.Sleep(500);
            }
        }
        catch { }
    }

    /// <summary>Copies the earlier library into the MSIX app's own folder, if it doesn't have one yet.</summary>
    static void MigrateLibrary()
    {
        try
        {
            var pkg = FindPackage();
            if (pkg == null || !Directory.Exists(OldDataDir)) return;
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", pkg.Id.FamilyName, "LocalState");
            Directory.CreateDirectory(local);
            if (File.Exists(Path.Combine(local, "library.db"))) return;
            CopyDir(OldDataDir, local, skip: "WebView2");
        }
        catch { }
    }

    static void CopyDir(string from, string to, string skip)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), false);
        foreach (var d in Directory.GetDirectories(from))
            if (!string.Equals(Path.GetFileName(d), skip, StringComparison.OrdinalIgnoreCase)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)), skip);
    }

    /// <summary>Opens Hymns (the installed MSIX app).</summary>
    public static void Launch()
    {
        var pkg = FindPackage();
        if (pkg == null) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{pkg.Id.FamilyName}!App") { UseShellExecute = true });
    }

    /// <summary>True when Hymns (the MSIX app) is open; installing closes it.</summary>
    public static bool AppRunning => Process.GetProcessesByName("Hymns").Any(pr =>
    {
        string path = ImagePath(pr.Id);
        return path != null && path.IndexOf(@"\WindowsApps\HymnsApp.Hymns_", StringComparison.OrdinalIgnoreCase) >= 0;
    });

    // ------------------------------------------------------------------ helpers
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

    static void TryDeleteDir(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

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

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(int access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);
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
