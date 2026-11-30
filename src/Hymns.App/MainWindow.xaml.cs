using Hymns.App.Services;
using Hymns.App.Views;
using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.Graphics;

namespace Hymns.App;

/// <summary>A song as shown in search suggestions.</summary>
public sealed record SongSuggestion(string Id, string Number, string Title, string Detail)
{
    public override string ToString() => Title;
}

/// <summary>Opening a song, optionally as part of a setlist.</summary>
public sealed record SongNav(string Id, long SetlistId = 0, int Index = 0, bool Prelude = false);

public sealed partial class MainWindow : Window
{
    readonly AppSettings settings = App.Get<AppSettings>();
    readonly LibraryDb db = App.Get<LibraryDb>();
    DispatcherTimer? noticeTimer;
    bool ready;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Hymns.ico"));
        AppWindow.Title = "Open Sacred Music";
        SystemBackdrop = new MicaBackdrop();
        RestorePlacement();
        ApplyTheme();
        settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppSettings.AppTheme)) ApplyTheme(); };
        Nav.IsPaneOpen = settings.NavPaneOpen;
        AppWindow.Changed += (_, e) => { if (e.DidSizeChange || e.DidPositionChange) SavePlacementSoon(); };
        Closed += OnClosed;
        TitleBar.SizeChanged += (_, _) => UpdateDragRegions();
        Root.Loaded += (_, _) => UpdateDragRegions();

        // App-wide shortcuts
        AddAccelerator(Windows.System.VirtualKey.Left, Windows.System.VirtualKeyModifiers.Menu, (_, a) => { a.Handled = GoBack(); });
        AddAccelerator(Windows.System.VirtualKey.L, Windows.System.VirtualKeyModifiers.Control, (_, a) => { a.Handled = true; Navigate("library"); });
        AddAccelerator(Windows.System.VirtualKey.F11, Windows.System.VirtualKeyModifiers.None, (_, a) => { a.Handled = true; ToggleFullScreen(); });
        Root.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(Root).Properties;
            if (p.IsXButton1Pressed) { GoBack(); e.Handled = true; }
        };

        var dl = App.Get<OfflineDownloader>();
        dl.Changed += () =>
        {
            ActivityButton.Visibility = dl.IsRunning ? Visibility.Visible : Visibility.Collapsed;
            ActivityRing.IsActive = dl.IsRunning;
            if (dl.Last is { } s) ActivityText.Text = $"Downloading for offline: {s.Done} of {s.Total}" + (s.BytesPerSecond > 0 ? $" · {s.BytesPerSecond / 1e6:0.0} MB/s" : "");
            UpdateDragRegions();
        };
        dl.Finished += r =>
        {
            string msg = r.Cancelled ? $"Download for offline stopped after {MainWindow.Plural(r.Downloaded, "file")}. Start it again to continue where it left off."
                : r.Failed == 0 ? $"{dl.Scope} is ready to use offline ({MainWindow.Plural(r.Downloaded, "file")} downloaded)."
                : $"{dl.Scope}: {MainWindow.Plural(r.Downloaded, "file")} downloaded; {r.Failed} couldn't be. Try again when the connection is better.";
            Notify(msg, isError: r.Failed > 0 && !r.Cancelled);
        };
        App.Get<FolderWatcher>().Imported += r =>
        {
            if (r.Added.Count > 0) Notify($"Added {Plural(r.Added.Count, "song")} from your watched folder to My music.");
        };
    }

    void AddAccelerator(Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers mods, Windows.Foundation.TypedEventHandler<KeyboardAccelerator, KeyboardAcceleratorInvokedEventArgs> h)
    {
        var a = new KeyboardAccelerator { Key = key, Modifiers = mods };
        a.Invoked += h;
        Root.KeyboardAccelerators.Add(a);
    }

    // ---------------- start-up ----------------
    public async Task StartAsync(IReadOnlyList<string> files)
    {
        bool firstRun = db.GetMeta("seed_version") == null;
        if (firstRun) Loading.Visibility = Visibility.Visible;
        try
        {
            await Task.Run(() => db.EnsureSeed());
        }
        catch (Exception ex)
        {
            Notify("The bundled songs couldn't be loaded: " + ex.Message, isError: true);
        }
        Loading.Visibility = Visibility.Collapsed;
        ready = true;
        App.Get<FolderWatcher>().Start();
        Navigate("library");
        if (files.Count > 0) OpenFiles(files);
        else if (firstRun) Notify("Welcome! Type a hymn number and press Enter, or search above.");
    }

    // ---------------- navigation ----------------
    public void Navigate(string tag, object? parameter = null)
    {
        if (!ready) return;
        Type page = tag switch
        {
            "favorites" or "recent" or "mine" or "library" or "search" => typeof(LibraryPage),
            "setlists" => typeof(SetlistsPage),
            "church" => typeof(ChurchMusicPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(LibraryPage),
        };
        object param = parameter ?? tag;
        if (ContentFrame.Content is FrameworkElement current && current.GetType() == page && Equals(currentParam, param)) return;
        currentParam = param;
        ContentFrame.Navigate(page, param, new EntranceNavigationTransitionInfo());
    }
    object? currentParam;

    public void OpenSong(string id, long setlistId = 0, int index = 0, bool prelude = false)
    {
        var nav = new SongNav(id, setlistId, index, prelude);
        if (ContentFrame.Content is SongPage sp) { sp.Open(nav); return; }
        currentParam = nav;
        ContentFrame.Navigate(typeof(SongPage), nav, new DrillInNavigationTransitionInfo());
    }

    public bool GoBack()
    {
        if (!ContentFrame.CanGoBack) return false;
        ContentFrame.GoBack();
        return true;
    }

    void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    void Activity_Click(object sender, RoutedEventArgs e) => Navigate("settings", "offline");

    void ContentFrame_Navigated(object sender, NavigationEventArgs e)
    {
        BackButton.IsEnabled = ContentFrame.CanGoBack;
        currentParam = e.Parameter;
        string? tag = e.SourcePageType == typeof(SettingsPage) ? "settings"
            : e.SourcePageType == typeof(SetlistsPage) ? "setlists"
            : e.SourcePageType == typeof(ChurchMusicPage) ? "church"
            : e.SourcePageType == typeof(LibraryPage) ? (e.Parameter as string) switch
            {
                "favorites" => "favorites", "recent" => "recent", "mine" => "mine", "library" => "library", _ => null,
            }
            : null;
        syncingNav = true;
        if (tag == "settings") Nav.SelectedItem = Nav.SettingsItem;
        else Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);
        syncingNav = false;
    }
    bool syncingNav;

    /// <summary>Every click on the pane navigates, even if that item already looks selected.</summary>
    void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked) { Navigate("settings"); return; }
        if (args.InvokedItemContainer is NavigationViewItem item && item.Tag is string tag && item.SelectsOnInvoked) Navigate(tag);
    }

    void Nav_PaneChanged(NavigationView sender, object args) => settings.NavPaneOpen = sender.IsPaneOpen;

    async void Presenter_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        var p = App.Get<PresenterService>();
        if (p.IsOpen) p.Close();
        else
        {
            await p.OpenAsync();
            if (ContentFrame.Content is SongPage sp) sp.PushToPresenter();
        }
    }

    // ---------------- search ----------------
    void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Keyboard);
    }

    public void FocusSearch() => SearchBox.Focus(FocusState.Keyboard);

    void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput || !ready) return;
        string q = sender.Text.Trim();
        if (q.Length == 0) { sender.ItemsSource = null; return; }
        var books = db.GetCollections().ToDictionary(c => c.Slug, c => c.Title);
        sender.ItemsSource = db.Search(q, limit: 8).Select(s => new SongSuggestion(s.Id, s.Number, s.Title,
            books.GetValueOrDefault(s.Collection, "") + (string.IsNullOrEmpty(s.FirstLine) || s.FirstLine == s.Title ? "" : " · " + s.FirstLine))).ToList();
    }

    void Search_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args) { }

    void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is SongSuggestion s)
        {
            sender.Text = "";
            sender.ItemsSource = null;
            OpenSong(s.Id);
            return;
        }
        string q = args.QueryText.Trim();
        if (q.Length == 0) return;
        sender.ItemsSource = null;
        ContentFrame.Navigate(typeof(LibraryPage), "search:" + q, new EntranceNavigationTransitionInfo());
    }

    // ---------------- files ----------------
    public async void OpenFiles(IReadOnlyList<string> files)
    {
        if (!ready) return;
        var setlists = files.Where(f => f.EndsWith(".hymnset", StringComparison.OrdinalIgnoreCase)).ToList();
        var music = files.Except(setlists).Where(ImportService.CanImport).ToList();
        foreach (var f in setlists)
        {
            try
            {
                var (s, unmatched) = SetlistFiles.Import(await File.ReadAllTextAsync(f), db);
                long id = db.SaveSetlist(s);
                Navigate("setlists", id);
                Notify($"Added the setlist “{s.Name}”." + (unmatched > 0 ? $" {Plural(unmatched, "song")} couldn't be found." : ""));
            }
            catch (Exception ex) { Notify(ex.Message, isError: true); }
        }
        if (music.Count > 0)
        {
            var r = App.Get<ImportService>().Import(music);
            if (r.Added.Count > 0)
            {
                Notify($"Added {Plural(r.Added.Count, "song")} to My music." + (r.Skipped.Count > 0 ? $" {Plural(r.Skipped.Count, "file")} couldn't be read." : ""));
                OpenSong(r.Added[0].Id);
            }
            else Notify("Those files couldn't be read as music.", isError: true);
        }
    }

    // ---------------- notices ----------------
    public void Notify(string message, bool isError = false, string? actionLabel = null, Action? action = null)
    {
        App.RunOnUi(() =>
        {
            Notice.Severity = isError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
            Notice.Message = message;
            Notice.ActionButton = null;
            if (actionLabel != null && action != null)
            {
                var b = new Button { Content = actionLabel };
                b.Click += (_, _) => { Notice.IsOpen = false; action(); };
                Notice.ActionButton = b;
            }
            Notice.IsOpen = true;
            noticeTimer?.Stop();
            noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(isError || action != null ? 9 : 5) };
            noticeTimer.Tick += (_, _) => { Notice.IsOpen = false; noticeTimer?.Stop(); };
            noticeTimer.Start();
        });
    }

    public static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    // ---------------- window ----------------
    public void ApplyTheme()
    {
        Root.RequestedTheme = settings.AppTheme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        var tb = AppWindow.TitleBar;
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = dark ? Colors.White : Windows.UI.Color.FromArgb(255, 0x21, 0x22, 0x25);
        tb.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x29, 255, 255, 255) : Windows.UI.Color.FromArgb(255, 0xEF, 0xF0, 0xF0);
        tb.ButtonHoverForegroundColor = tb.ButtonForegroundColor;
        Root.ActualThemeChanged -= Root_ActualThemeChanged;
        Root.ActualThemeChanged += Root_ActualThemeChanged;
    }

    void Root_ActualThemeChanged(FrameworkElement sender, object args)
    {
        Root.ActualThemeChanged -= Root_ActualThemeChanged;
        ApplyTheme();
        (ContentFrame.Content as SongPage)?.OnThemeChanged();
    }

    public ElementTheme ActualTheme => Root.ActualTheme;

    void UpdateDragRegions()
    {
        if (AppWindow.TitleBar is not { } tb) return;
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        RightInset.Width = new GridLength(tb.RightInset / scale);
        LeftInset.Width = new GridLength(tb.LeftInset / scale);
        // Everything in the title bar drags except the back button and search box.
        var src = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        var rects = new List<RectInt32>();
        foreach (FrameworkElement e in new FrameworkElement[] { BackButton, SearchBox, ActivityButton })
        {
            if (e.ActualWidth == 0) continue;
            var t = e.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
            rects.Add(new RectInt32((int)(t.X * scale), (int)(t.Y * scale), (int)(t.Width * scale), (int)(t.Height * scale)));
        }
        src.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter op && op.State == OverlappedPresenterState.Minimized) op.Restore();
        Activate();
    }

    public void ToggleFullScreen()
    {
        AppWindow.SetPresenter(AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen ? AppWindowPresenterKind.Overlapped : AppWindowPresenterKind.FullScreen);
    }

    public bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    void RestorePlacement()
    {
        var w = settings.Window;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        if (w == null || w.Width < 400 || w.Height < 300)
        {
            int width = Math.Min(1400, area.Width - 80), height = Math.Min(900, area.Height - 80);
            AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
            return;
        }
        // Keep the window on a connected screen.
        var rect = new RectInt32(w.X, w.Y, w.Width, w.Height);
        var target = DisplayArea.GetFromRect(rect, DisplayAreaFallback.Nearest).WorkArea;
        rect.Width = Math.Min(rect.Width, target.Width);
        rect.Height = Math.Min(rect.Height, target.Height);
        rect.X = Math.Clamp(rect.X, target.X, target.X + target.Width - rect.Width);
        rect.Y = Math.Clamp(rect.Y, target.Y, target.Y + target.Height - rect.Height);
        AppWindow.MoveAndResize(rect);
        if (w.Maximized && AppWindow.Presenter is OverlappedPresenter op) op.Maximize();
    }

    DispatcherTimer? placementTimer;
    void SavePlacementSoon()
    {
        placementTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        placementTimer.Tick -= PlacementTick;
        placementTimer.Tick += PlacementTick;
        placementTimer.Stop(); placementTimer.Start();
    }

    void PlacementTick(object? s, object e) { placementTimer?.Stop(); SavePlacement(); UpdateDragRegions(); }

    void SavePlacement()
    {
        if (AppWindow.Presenter is not OverlappedPresenter op || op.State == OverlappedPresenterState.Minimized) return;
        bool max = op.State == OverlappedPresenterState.Maximized;
        var w = settings.Window ?? new WindowPlacementData();
        if (!max)
        {
            w.X = AppWindow.Position.X; w.Y = AppWindow.Position.Y;
            w.Width = AppWindow.Size.Width; w.Height = AppWindow.Size.Height;
        }
        w.Maximized = max;
        settings.Window = w;
        App.Get<SettingsService>().SaveSoon();
    }

    void OnClosed(object sender, WindowEventArgs args)
    {
        SavePlacement();
        (ContentFrame.Content as SongPage)?.OnClosing();
        App.Get<PresenterService>().Close();
        App.Get<SettingsService>().Save();
        App.Get<FolderWatcher>().Dispose();
    }
}
