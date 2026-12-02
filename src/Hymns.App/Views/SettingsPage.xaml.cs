using Hymns.App.Services;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Hymns.Core.Text;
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

    readonly OfflineDownloader downloader = App.Get<OfflineDownloader>();

    public SettingsPage() => InitializeComponent();

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        downloader.Changed -= UpdateOffline;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        loading = true;
        BuildAppLanguages();
        Select(ThemeBox, s.AppTheme);
        Select(PaperBox, s.Paper);
        Select(DefaultViewBox, s.DefaultView);
        InstrumentBox.Items.Clear();
        foreach (var en in Hymns.Core.Music.Instruments.Ensembles) InstrumentBox.Items.Add(new ComboBoxItem { Content = en.Name, Tag = en.Id });
        InstrumentBox.Items.Add(new ComboBoxItem { Content = L.T("Your choice of instruments"), Tag = "custom" });
        Select(InstrumentBox, s.Instrument);
        Select(PresenterContentBox, s.PresenterContent);
        Select(PresenterPaperBox, s.PresenterPaper);
        LargePrintSwitch.IsOn = s.LargePrint;
        FirstLinesSwitch.IsOn = s.ShowFirstLines;
        CountInSwitch.IsOn = s.CountIn;
        IntroductionSwitch.IsOn = s.PlayIntroduction;
        PresenterOneVerseSwitch.IsOn = s.PresenterOneVerse;
        PresenterFollowSwitch.IsOn = s.PresenterFollow;
        MetronomeSwitch.IsOn = s.Metronome;
        var displays = PresenterService.Displays();
        DisplayBox.ItemsSource = new[] { L.T("Automatic (a screen other than the main one)") }.Concat(displays.Select(d => d.Name)).ToList();
        int idx = displays.ToList().FindIndex(d => d.Id == s.PresenterDisplay);
        DisplayBox.SelectedIndex = idx < 0 ? 0 : idx + 1;
        DisplayBox.Tag = displays;
        UpdateWatch();
        UpdateLocation();
        VersionText.Text = env.IsDevelopmentBuild ? L.F("Open Sacred Music {0} (development build)", env.Version) : $"Open Sacred Music {env.Version}";
        BuildOfflineScopes();
        OfflineConcurrency.Value = Math.Clamp(s.OfflineConcurrency, 1, 8);
        downloader.Concurrency = OfflineConcurrency.Value is var cv ? (int)cv : 6;
        loading = false;
        UpdateOffline();
        downloader.Changed += UpdateOffline;
        if (e.Parameter as string == "offline")
        {
            void Scroll(object sender, RoutedEventArgs args)
            {
                Loaded -= Scroll;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => OfflineHeader.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = true }));
            }
            if (IsLoaded) Scroll(this, null!); else Loaded += Scroll;
        }
    }

    static void Select(ComboBox box, string tag) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault();

    static string SelectedTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    void Theme_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.AppTheme = SelectedTag(ThemeBox); }
    void Paper_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.Paper = SelectedTag(PaperBox); }
    void DefaultView_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.DefaultView = SelectedTag(DefaultViewBox); }
    void Instrument_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.Instrument = SelectedTag(InstrumentBox); }
    void PresenterContent_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.PresenterContent = SelectedTag(PresenterContentBox); }
    void PresenterPaper_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) s.PresenterPaper = SelectedTag(PresenterPaperBox); }
    void LargePrint_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.LargePrint = LargePrintSwitch.IsOn; }
    void FirstLines_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.ShowFirstLines = FirstLinesSwitch.IsOn; }
    void CountIn_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.CountIn = CountInSwitch.IsOn; }
    void Introduction_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.PlayIntroduction = IntroductionSwitch.IsOn; }
    void PresenterOneVerse_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.PresenterOneVerse = PresenterOneVerseSwitch.IsOn; }
    void PresenterFollow_Toggled(object sender, RoutedEventArgs e) { if (!loading) s.PresenterFollow = PresenterFollowSwitch.IsOn; }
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
            ? L.T("Music files saved into a folder you choose are added to My music automatically.")
            : L.F("Watching {0}", s.WatchFolder);
        WatchClear.Visibility = string.IsNullOrEmpty(s.WatchFolder) ? Visibility.Collapsed : Visibility.Visible;
    }

    async void WatchPick_Click(object sender, RoutedEventArgs e)
    {
        var folder = await shell.PickFolderAsync();
        if (folder == null) return;
        s.WatchFolder = folder;
        if (!App.Get<FolderWatcher>().Start()) App.Window!.Notify(L.T("That folder can't be read, so it isn't being watched."), isError: true);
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
            ? L.F("In {0}. Put it in a OneDrive folder to share favorites, setlists and notes between your PCs (use Open Sacred Music on one PC at a time).", env.DataFolder)
            : L.T("On this PC. Move it to a OneDrive folder to share favorites, setlists and notes between your PCs.");
        LocationReset.Visibility = env.UsesCustomLocation ? Visibility.Visible : Visibility.Collapsed;
    }

    async void Move_Click(object sender, RoutedEventArgs e)
    {
        var folder = await shell.PickFolderAsync();
        if (folder == null) return;
        string target = Path.Combine(folder, "Open Sacred Music library");
        if (string.Equals(target, env.DataFolder, StringComparison.OrdinalIgnoreCase)) return;
        bool existing = File.Exists(Path.Combine(target, "library.db"));
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = existing ? L.T("Use the library in this folder?") : L.T("Move your library?"),
            Content = existing
                ? L.F("“{0}” already has an Open Sacred Music library (perhaps from another PC). Open Sacred Music will restart and use it. The library on this PC stays where it is.", target)
                : L.F("Your favorites, notes, setlists, pen marks, settings and added music will be copied to “{0}”, and Open Sacred Music will restart.", target),
            PrimaryButtonText = existing ? L.T("Use it") : L.T("Move"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            if (!existing)
            {
                Directory.CreateDirectory(target);
                db.BackupTo(Path.Combine(target, "library.db"));
                foreach (var sub in new[] { "Music", "Downloads", "Audio" })   // Audio: recordings kept for offline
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
        catch (Exception ex) { App.Window!.Notify(L.F("The library couldn't be moved: {0}", ex.Message), isError: true); }
    }

    async void LocationReset_Click(object sender, RoutedEventArgs e)
    {
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = L.T("Use the library on this PC?"),
            Content = L.T("Open Sacred Music will restart and use the library stored on this PC. The library in the other folder isn't changed."),
            PrimaryButtonText = L.T("Restart"), CloseButtonText = L.T("Cancel"),
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        env.SetLibraryLocation(null);
        AppInstance.Restart("");
    }

    // ---------------- app language ----------------
    void BuildAppLanguages()
    {
        AppLanguageTitle.Text = L.Language == "eng" ? "App language" : L.T("App language") + "  ·  App language";
        AppLanguageBox.Items.Clear();
        AppLanguageBox.Items.Add(new ComboBoxItem { Content = L.T("Same as Windows"), Tag = "" });
        var all = AppLanguage.Available();
        foreach (var l in all.OrderBy(l => l.Code == "eng" ? 0 : 1).ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
            AppLanguageBox.Items.Add(new ComboBoxItem { Content = l.Name, Tag = l.Code });
        Select(AppLanguageBox, s.AppLanguage);
        var current = all.FirstOrDefault(l => l.Code == L.Language);
        AppLanguageNote.Text = current is { Rough: true }
            ? L.T("The app's menus and buttons. This language was machine translated as a rough first draft, so many words may be wrong; a fluent member's corrections are welcome. Songs come in the languages you add from Church music.")
            : current is { Machine: true }
            ? L.T("The app's menus and buttons. This language was machine translated, so some words may be awkward. Songs come in the languages you add from Church music.")
            : L.T("The app's menus and buttons. Songs come in the languages you add from Church music.");
    }

    async void AppLanguage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        string want = SelectedTag(AppLanguageBox);
        if (want == s.AppLanguage) return;
        s.AppLanguage = want;
        App.Get<SettingsService>().Save();
        if (AppLanguage.Resolve(want) == L.Language) return;
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = L.T("Restart to change the language?"),
            Content = L.T("Open Sacred Music restarts to show its menus in the new language."),
            PrimaryButtonText = L.T("Restart"), CloseButtonText = L.T("Later"), DefaultButton = ContentDialogButton.Primary,
        };
        if (await d.ShowAsync() == ContentDialogResult.Primary) AppInstance.Restart("");
    }

    // ---------------- backup ----------------
    async void Backup_Click(object sender, RoutedEventArgs e)
    {
        var path = await shell.PickSaveFileAsync(L.F("Open Sacred Music backup {0}", DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), L.T("Open Sacred Music backup"), ".zip");
        if (path == null) return;
        try
        {
            App.Get<SettingsService>().Save();
            await Task.Run(() => BackupService.Create(db, path, env.SettingsFile));
            App.Window!.Notify(L.F("Backup saved: {0}", Path.GetFileName(path)));
        }
        catch (Exception ex) { App.Window!.Notify(L.F("The backup couldn't be made: {0}", ex.Message), isError: true); }
    }

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var files = await shell.PickFilesAsync([".zip"], multiple: false);
        if (files.Count == 0) return;
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = L.T("Restore this backup?"),
            Content = L.T("Your current favorites, notes, setlists, pen marks, settings and added music are replaced by the backup, and Open Sacred Music restarts. This can't be undone, so make a backup first if you're unsure."),
            PrimaryButtonText = L.T("Restore"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Close,
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            BackupService.Stage(files[0], env.DataFolder);
            AppInstance.Restart("");
        }
        catch (Exception ex) { App.Window!.Notify(ex.Message, isError: true); }
    }

    // ---------------- offline ----------------
    /// <summary>A choice of songs to download: Name is shown in the list, Label names it while it downloads.</summary>
    sealed record Scope(string Name, string Label, Func<IEnumerable<Hymns.Core.Song>> Songs)
    {
        public override string ToString() => Name;
    }

    void BuildOfflineScopes()
    {
        // First the three built-in books (what "Download all for offline" in the library promises), then everything.
        var builtIn = db.GetCollections().Where(c => !c.Optional && !c.IsMine).Select(c => c.Slug).ToHashSet();
        string three = L.T("All three books");
        var scopes = new List<Scope> { new(three, three, () => db.GetAllSongs().Where(s => builtIn.Contains(s.Collection))) };
        if (db.GetCollections().Any(c => c.Optional))
        {
            string all = L.T("Every collection in your library");
            scopes.Add(new(all, all, () => db.GetAllSongs().Where(s => s.Collection != Hymns.Core.Collection.Mine)));
        }
        foreach (var c in db.GetCollections().Where(c => !c.IsMine)) { var slug = c.Slug; scopes.Add(new(c.Title, c.Title, () => db.GetSongs(slug))); }
        string favorites = L.T("Favorites");
        scopes.Add(new(favorites, favorites, () => db.GetFavorites()));
        foreach (var s in db.GetSetlists().Take(20)) { var id = s.Id; scopes.Add(new(L.F("Setlist: {0}", s.Name), s.Name, () => db.GetSongs(db.GetSetlist(id)?.Items.Select(i => i.SongId) ?? []))); }
        OfflineScope.ItemsSource = scopes;
        OfflineScope.SelectedIndex = 0;
    }

    OfflineService.Plan? CurrentPlan()
    {
        if (OfflineScope.SelectedItem is not Scope scope) return null;
        return downloader.PlanFor(scope.Songs(), OfflineAccompaniment.IsChecked == true, OfflineVocal.IsChecked == true, OfflineMusic.IsChecked == true);
    }

    void OfflineOptions_Changed(object sender, object e) { if (!loading) UpdateOffline(); }

    void OfflineConcurrency_Changed(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (OfflineConcurrencyText == null) return;
        int n = (int)e.NewValue;
        OfflineConcurrencyText.Text = n == 1 ? L.T("1 file at a time") : L.F("{0} files at a time, each in 3 parts", n);
        if (loading) return;
        s.OfflineConcurrency = n;
        downloader.Concurrency = n;
    }

    void UpdateOffline()
    {
        bool running = downloader.IsRunning;
        OfflineStart.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        OfflineCancel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        OfflineProgressPanel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        OfflineScope.IsEnabled = OfflineMusic.IsEnabled = OfflineAccompaniment.IsEnabled = OfflineVocal.IsEnabled = OfflineConcurrency.IsEnabled = !running;
        if (running && downloader.Last is { } st)
        {
            OfflineProgress.Value = st.Total == 0 ? 0 : (double)st.Done / st.Total;
            string speed = st.BytesPerSecond > 0 ? " · " + L.F("{0:0.0} MB/s", st.BytesPerSecond / 1e6) : "";
            string left = st.Remaining is { } r ? " · " + (r.TotalMinutes >= 1 ? L.F("about {0} min left", Math.Ceiling(r.TotalMinutes)) : L.T("less than a minute left")) : "";
            OfflineProgressText.Text = L.F("{0}: {1} of {2} files", downloader.Scope, st.Done, st.Total) + $" · {Size(st.Bytes)}{speed}{left}"
                + (st.Failed > 0 ? " · " + L.F("{0} failed", st.Failed) : "") + (st.Current.Length > 0 ? Environment.NewLine + L.F("Now: {0}", st.Current) : "");
            return;
        }
        var plan = CurrentPlan();
        if (plan == null) return;
        string ready = plan.AlreadyOffline > 0 ? " " + L.F("{0} already on this PC.", L.P(plan.AlreadyOffline, "{0} recording|{0} recordings")) : "";
        string builtIn = OfflineMusic.IsChecked == true && !plan.Items.Any(i => i.Kind == OfflineService.Kind.Music)
            ? " " + L.T("Music and words for these songs are built in.") : "";
        OfflineEstimate.Text = plan.IsEmpty
            ? L.T("Everything chosen is already on this PC.") + builtIn + ready
            : L.F("About {0} to download ({1}).", Size(plan.EstimatedBytes), L.P(plan.Items.Count, "{0} file|{0} files")) + builtIn + ready
                + " " + L.F("Free space on this drive: {0}.", Size(FreeSpace()));
        OfflineStart.IsEnabled = !plan.IsEmpty;
    }

    long FreeSpace()
    {
        try { return new DriveInfo(Path.GetPathRoot(env.DataFolder)!).AvailableFreeSpace; } catch { return 0; }
    }

    static string Size(long bytes) => bytes >= 1_000_000_000 ? L.F("{0:0.0} GB", bytes / 1e9) : L.F("{0} MB", Math.Max(1, bytes / 1_000_000));

    void OfflineStart_Click(object sender, RoutedEventArgs e)
    {
        var plan = CurrentPlan();
        if (plan == null || plan.IsEmpty) return;
        if (plan.EstimatedBytes > FreeSpace() && FreeSpace() > 0) { App.Window!.Notify(L.T("There isn't enough free space on this drive for these downloads."), isError: true); return; }
        downloader.Concurrency = s.OfflineConcurrency;
        downloader.Start(plan, (OfflineScope.SelectedItem as Scope)?.Label ?? L.T("Your songs"));
    }

    void OfflineCancel_Click(object sender, RoutedEventArgs e) => downloader.Cancel();

    static long FolderSize(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;

    /// <summary>Shows how much each kind of download takes, and disables what there's none of.</summary>
    void OfflineRemoveMenu_Opening(object sender, object e)
    {
        long rec = FolderSize(db.Paths.AudioCacheFolder), mus = FolderSize(db.Paths.DownloadsFolder);
        RemoveRecordingsItem.Text = rec > 0 ? L.F("Remove downloaded recordings ({0})…", Size(rec)) : L.T("No downloaded recordings");
        RemoveMusicItem.Text = mus > 0 ? L.F("Remove downloaded music and words ({0})…", Size(mus)) : L.T("No downloaded music and words");
        RemoveAllItem.Text = rec + mus > 0 ? L.F("Remove all downloads ({0})…", Size(rec + mus)) : L.T("Nothing downloaded yet");
        RemoveRecordingsItem.IsEnabled = rec > 0; RemoveMusicItem.IsEnabled = mus > 0; RemoveAllItem.IsEnabled = rec + mus > 0;
        BuiltInItem.Text = L.F("About the built-in music and words ({0})…", Size(FolderSize(db.Paths.SeedFolder)));
    }

    /// <summary>The bundled songs are part of the installed app (read-only, managed by Windows).</summary>
    async void BuiltIn_Click(object sender, RoutedEventArgs e)
    {
        long size = FolderSize(db.Paths.SeedFolder);
        await new ContentDialog
        {
            XamlRoot = XamlRoot, Title = L.T("Built-in music and words"),
            Content = L.F("The music, words and printed pages of every song in the three books ({0}) come with the app, so they're always available, even with no Internet. They're part of the app's installation, which Windows keeps read-only, so they can't be removed separately; uninstalling the app removes them. Only what's downloaded later (recordings, and newly released songs) can be removed here.", Size(size)),
            CloseButtonText = L.T("OK"),
        }.ShowAsync();
    }

    /// <summary>Removes downloaded recordings, downloaded music and words, or both. Built-in songs and the
    /// user's own music are never touched.</summary>
    async void OfflineRemove_Click(object sender, RoutedEventArgs e)
    {
        if (downloader.IsRunning) { App.Window!.Notify(L.T("Stop the download first.")); return; }
        string what = (sender as FrameworkElement)?.Tag as string ?? "recordings";
        bool recordings = what is "recordings" or "all", music = what is "music" or "all";
        long size = (recordings ? FolderSize(db.Paths.AudioCacheFolder) : 0) + (music ? FolderSize(db.Paths.DownloadsFolder) : 0);
        int songs = music ? db.CountDownloadedSongs() : 0;
        if (size == 0) { BuiltIn_Click(sender, e); return; }
        string detail = what switch
        {
            "music" => L.F("Music and words for {0} added since the app was installed are removed; they download again when opened.", L.P(songs, "{0} song|{0} songs")),
            "all" => L.T("Recordings, and music and words for songs added since the app was installed, are removed. They download again when used."),
            _ => L.T("Recordings play from the Internet again (or can be downloaded again)."),
        };
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = what switch { "music" => L.T("Remove downloaded music and words?"), "all" => L.T("Remove all downloads?"), _ => L.T("Remove downloaded recordings?") },
            Content = L.F("This frees {0}.", Size(size)) + " " + detail + " " + L.T("The songs built into the app, and the music you've added, aren't affected."),
            PrimaryButtonText = L.T("Remove"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Close,
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            if (recordings && Directory.Exists(db.Paths.AudioCacheFolder)) Directory.Delete(db.Paths.AudioCacheFolder, true);
            if (music)
            {
                db.ForgetDownloadedSongs();
                if (Directory.Exists(db.Paths.DownloadsFolder)) Directory.Delete(db.Paths.DownloadsFolder, true);
            }
            App.Window!.Notify(L.F("Removed {0} of downloads.", Size(size)));
        }
        catch (Exception ex) { App.Window!.Notify(ex.Message, isError: true); }
        UpdateOffline();
    }
}
