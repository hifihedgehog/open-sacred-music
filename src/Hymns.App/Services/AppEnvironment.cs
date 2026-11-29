using System.Text.Json;

namespace Hymns.App.Services;

/// <summary>Where the app's files are: bundled content next to the executable, the user's library in a
/// data folder (local app data by default, or a folder the user picks, such as one in OneDrive).</summary>
public sealed class AppEnvironment
{
    public string InstallFolder { get; } = AppContext.BaseDirectory;
    public string SeedFolder => Path.Combine(InstallFolder, "Seed");
    public string WebFolder => Path.Combine(InstallFolder, "Web");
    public string LocalFolder { get; }
    public string DataFolder { get; private set; }
    public string SettingsFile => Path.Combine(DataFolder, "settings.json");
    public string WebViewDataFolder => Path.Combine(LocalFolder, "WebView2");
    public bool IsPackaged { get; }
    public string Version { get; }
    /// <summary>Run straight from a build folder rather than installed.</summary>
    public bool IsDevelopmentBuild { get; }

    string LocationFile => Path.Combine(LocalFolder, "library-location.json");

    public AppEnvironment()
    {
        try
        {
            var pkg = Windows.ApplicationModel.Package.Current;
            IsPackaged = true;
            LocalFolder = Windows.Storage.ApplicationData.Current.LocalFolder.Path;
            var v = pkg.Id.Version;
            Version = $"{v.Major}.{v.Minor}.{v.Build}";
        }
        catch
        {
            IsPackaged = false;
            LocalFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hymns");
            // Installed by Hymns-Setup.exe: the build stamps the release version on the assembly.
            var v = typeof(AppEnvironment).Assembly.GetName().Version;
            IsDevelopmentBuild = v == null || v.Major <= 1 && v.Minor == 0;
            Version = v?.ToString(3) ?? "1.0.0";
        }
        Directory.CreateDirectory(LocalFolder);
        DataFolder = ReadLocation() ?? LocalFolder;
        try { Directory.CreateDirectory(DataFolder); }
        catch { DataFolder = LocalFolder; }
    }

    string? ReadLocation()
    {
        try
        {
            if (!File.Exists(LocationFile)) return null;
            var path = JsonSerializer.Deserialize<string>(File.ReadAllText(LocationFile));
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch { return null; }
    }

    /// <summary>Uses <paramref name="folder"/> for the library from the next start (null = default).</summary>
    public void SetLibraryLocation(string? folder)
    {
        if (folder == null) { if (File.Exists(LocationFile)) File.Delete(LocationFile); }
        else File.WriteAllText(LocationFile, JsonSerializer.Serialize(folder));
    }

    public bool UsesCustomLocation => !string.Equals(DataFolder, LocalFolder, StringComparison.OrdinalIgnoreCase);
}
