using Hymns.App.Services;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.AppLifecycle;

namespace Hymns.App.Views;

public sealed partial class SettingsPage : Page
{
    readonly AppSettings s = App.Get<AppSettings>();
    readonly AppEnvironment env = App.Get<AppEnvironment>();
    readonly LibraryDb db = App.Get<LibraryDb>();
    readonly WindowsShell shell = App.Get<WindowsShell>();
    bool loading;

    public SettingsPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        loading = true;
        Select(ThemeBox, s.AppTheme);
        Select(PaperBox, s.Paper);
        Select(DefaultViewBox, s.DefaultView);
        InstrumentBox.ItemsSource = Hymns.Core.Music.Instruments.Ensembles.Select(e => new ComboBoxItem { Content = e.Name, Tag = e.Id }).Append(new ComboBoxItem { Content = "Your choice of instruments", Tag = "custom" }).ToList();
        InstrumentBox.SelectedItem = InstrumentBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.Instrument) ?? InstrumentBox.Items.OfType<ComboBoxItem>().FirstOrDefault();
        Select(PresenterContentBox, s.PresenterContent);
        Select(PresenterPaperBox, s.PresenterPaper);
        LargePrintSwitch.IsOn = s.LargePrint;
        FirstLinesSwitch.IsOn = s.ShowFirstLines;
        CountInSwitch.IsOn = s.CountIn;
        MetronomeSwitch.IsOn = s.Metronome;
        var displays = PresenterService.Displays();
        DisplayBox.ItemsSource = new[] { "Automatic (a screen other than the main one)" }.Concat(displays.Select(d => d.Name)).ToList();
        int idx = displays.ToList().FindIndex(d => d.Id == s.PresenterDisplay);
        DisplayBox.SelectedIndex = idx < 0 ? 0 : idx + 1;
        DisplayBox.Tag = displays;
        UpdateWatch();
        UpdateLocation();
        VersionText.Text = $"Hymns {env.Version}" + (env.IsPackaged ? "" : " (development build)");
        loading = false;
    }

    static void Select(ComboBox box, string tag) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault();

    static string Tag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    void Theme_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.AppTheme = Tag(ThemeBox); }
    void Paper_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.Paper = Tag(PaperBox); }
    void DefaultView_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.DefaultView = Tag(DefaultViewBox); }
    void Instrument_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.Instrument = Tag(InstrumentBox); }
    void PresenterContent_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.PresenterContent = Tag(PresenterContentBox); }
    void PresenterPaper_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.PresenterPaper = Tag(PresenterPaperBox); }
    void LargePrint_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.LargePrint = LargePrintSwitch.IsOn; }
    void FirstLines_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.ShowFirstLines = FirstLinesSwitch.IsOn; }
    void CountIn_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.CountIn = CountInSwitch.IsOn; }
    void Metronome_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.Metronome = MetronomeSwitch.IsOn; }

    void Display_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading || DisplayBox.Tag is not IReadOnlyList<PresenterService.Display> list) return;
        s.PresenterDisplay = DisplayBox.SelectedIndex <= 0 ? null : list[DisplayBox.SelectedIndex - 1].Id;
    }

    // ---------------- watched folder ----------------
    void UpdateWatch()
    {
        WatchText.Text = string.IsNullOrEmpty(s.WatchFolder)
            ? "Music files saved into a folder you choose are added to My music automatically."
            : "Watching " + s.WatchFolder;
        WatchClear.Visibility = string.IsNullOrEmpty(s.WatchFolder) ? Visibility.Collapsed : Visibility.Visible;
    }

    async void WatchPick_Click(object sender, RoutedEventArgs e)
    {
        var folder = await shell.PickFolderAsync();
        if (folder == null) return;
        s.WatchFolder = folder;
        App.Get<FolderWatcher>().Start();
        UpdateWatch();
    }

    void WatchClear_Click(object sender, RoutedEventArgs e)
    {
        s.WatchFolder = null;
        App.Get<FolderWatcher>().Stop();
        UpdateWatch();
    }

    // ---------------- library location ----------------
    void UpdateLocation()
    {
        LocationText.Text = env.UsesCustomLocation
            ? $"In {env.DataFolder}. Put it in a OneDrive folder to share favorites, setlists and notes between your PCs (use Hymns on one PC at a time)."
            : "On this PC. Move it to a OneDrive folder to share favorites, setlists and notes between your PCs.";
        LocationReset.Visibility = env.UsesCustomLocation ? Visibility.Visible : Visibility.Collapsed;
    }

    async void Move_Click(object sender, RoutedEventArgs e)
    {
        var folder = await shell.PickFolderAsync();
        if (folder == null) return;
        string target = Path.Combine(folder, "Hymns library");
        if (string.Equals(target, env.DataFolder, StringComparison.OrdinalIgnoreCase)) return;
        bool existing = File.Exists(Path.Combine(target, "library.db"));
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = existing ? "Use the library in this folder?" : "Move your library?",
            Content = existing
                ? $"“{target}” already has a Hymns library (perhaps from another PC). Hymns will restart and use it. The library on this PC stays where it is."
                : $"Your favorites, notes, setlists, pen marks, settings and added music will be copied to “{target}”, and Hymns will restart.",
            PrimaryButtonText = existing ? "Use it" : "Move", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            if (!existing)
            {
                Directory.CreateDirectory(target);
                db.BackupTo(Path.Combine(target, "library.db"));
                foreach (var sub in new[] { "Music", "Downloads" })
                {
                    string src = Path.Combine(env.DataFolder, sub);
                    if (!Directory.Exists(src)) continue;
                    foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
                    {
                        string dest = Path.Combine(target, Path.GetRelativePath(env.DataFolder, f));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        File.Copy(f, dest, overwrite: true);
                    }
                }
                App.Get<SettingsService>().Save();
                if (File.Exists(env.SettingsFile)) File.Copy(env.SettingsFile, Path.Combine(target, "settings.json"), overwrite: true);
            }
            env.SetLibraryLocation(target);
            AppInstance.Restart("");
        }
        catch (Exception ex) { App.Window!.Notify("The library couldn't be moved: " + ex.Message, isError: true); }
    }

    async void LocationReset_Click(object sender, RoutedEventArgs e)
    {
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Use the library on this PC?",
            Content = "Hymns will restart and use the library stored on this PC. The library in the other folder isn't changed.",
            PrimaryButtonText = "Restart", CloseButtonText = "Cancel",
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        env.SetLibraryLocation(null);
        AppInstance.Restart("");
    }

    // ---------------- backup ----------------
    async void Backup_Click(object sender, RoutedEventArgs e)
    {
        var path = await shell.PickSaveFileAsync($"Hymns backup {DateTime.Now:yyyy-MM-dd}", "Hymns backup", ".zip");
        if (path == null) return;
        try
        {
            App.Get<SettingsService>().Save();
            await Task.Run(() => BackupService.Create(db, path, env.SettingsFile));
            App.Window!.Notify("Backup saved: " + Path.GetFileName(path));
        }
        catch (Exception ex) { App.Window!.Notify("The backup couldn't be made: " + ex.Message, isError: true); }
    }

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var files = await shell.PickFilesAsync([".zip"], multiple: false);
        if (files.Count == 0) return;
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Restore this backup?",
            Content = "Your current favorites, notes, setlists, pen marks, settings and added music are replaced by the backup, and Hymns restarts. This can't be undone, so make a backup first if you're unsure.",
            PrimaryButtonText = "Restore", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close,
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            BackupService.Stage(files[0], env.DataFolder);
            AppInstance.Restart("");
        }
        catch (Exception ex) { App.Window!.Notify(ex.Message, isError: true); }
    }
}
