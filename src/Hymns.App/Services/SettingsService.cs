using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Hymns.App.Services;

public sealed class WindowPlacementData
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>App-wide preferences, saved as JSON in the library folder.</summary>
public sealed partial class AppSettings : ObservableObject
{
    [ObservableProperty] public partial string AppTheme { get; set; } = "system";       // system | light | dark
    [ObservableProperty] public partial string Paper { get; set; } = "auto";            // auto | light | sepia | dark
    [ObservableProperty] public partial string DefaultView { get; set; } = "music";     // music | words
    [ObservableProperty] public partial bool LargePrint { get; set; }
    [ObservableProperty] public partial string Instrument { get; set; } = "organ";      // an ensemble id, or "custom"
    [ObservableProperty] public partial int[] CustomInstruments { get; set; } = [19, 19, 19, 19, 19];  // S, A, T, B, accompaniment
    [ObservableProperty] public partial int Reverb { get; set; } = 70;                  // 0–127
    [ObservableProperty] public partial bool CountIn { get; set; } = true;
    [ObservableProperty] public partial bool PlayFullHymn { get; set; } = true;       // introduction, then every verse
    [ObservableProperty] public partial bool PlayIntroduction { get; set; } = true;   // the full hymn starts with the introduction
    [ObservableProperty] public partial int OfflineConcurrency { get; set; } = 6;     // files downloaded at once
    [ObservableProperty] public partial bool Metronome { get; set; }
    [ObservableProperty] public partial double Volume { get; set; } = 0.8;
    [ObservableProperty] public partial string PresenterContent { get; set; } = "words"; // words | music
    [ObservableProperty] public partial string? PresenterDisplay { get; set; }
    [ObservableProperty] public partial string PresenterPaper { get; set; } = "dark";
    /// <summary>The presenter shows one verse at a time: the one being sung (else the first chosen).</summary>
    [ObservableProperty] public partial bool PresenterOneVerse { get; set; }
    /// <summary>The presenter highlights each syllable as it's sung (when the music plays from the notes).</summary>
    [ObservableProperty] public partial bool PresenterFollow { get; set; }
    [ObservableProperty] public partial string? WatchFolder { get; set; }
    [ObservableProperty] public partial string LibraryCollection { get; set; } = "hymns";
    /// <summary>The language last browsed on the Church music page (the Church's code, such as "spa").</summary>
    /// <summary>The language of the app's own words (the Church's code); empty follows Windows.</summary>
    [ObservableProperty] public partial string AppLanguage { get; set; } = "";
    [ObservableProperty] public partial string ChurchMusicLanguage { get; set; } = "eng";
    [ObservableProperty] public partial bool ShowFirstLines { get; set; } = true;
    [ObservableProperty] public partial bool NavPaneOpen { get; set; } = true;
    public WindowPlacementData? Window { get; set; }
    public string? LastSong { get; set; }
}

public sealed class SettingsService
{
    readonly AppEnvironment env;
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    System.Threading.Timer? saveTimer;

    public AppSettings Current { get; }

    public SettingsService(AppEnvironment env)
    {
        this.env = env;
        Current = Load();
        Current.PropertyChanged += (_, _) => SaveSoon();
    }

    AppSettings Load()
    {
        try
        {
            if (File.Exists(env.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(env.SettingsFile), Options) ?? new AppSettings();
        }
        catch { /* start fresh if the file is damaged */ }
        return new AppSettings();
    }

    public void SaveSoon()
    {
        saveTimer?.Dispose();
        saveTimer = new System.Threading.Timer(_ => Save(), null, 600, System.Threading.Timeout.Infinite);
    }

    public void Save()
    {
        try
        {
            string tmp = env.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Options));
            File.Move(tmp, env.SettingsFile, overwrite: true);
        }
        catch { /* settings are best effort */ }
    }
}
