using Hymns.App.Services;
using Hymns.App.ViewModels;
using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Hymns.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Hymns.App.Views;

public sealed partial class LibraryPage : Page
{
    public LibraryViewModel Vm { get; } = new();
    readonly LibraryDb db = App.Get<LibraryDb>();
    string numberBuffer = "";
    DispatcherTimer? numberTimer, filterTimer;
    bool loading;
    string? shownParam, shownBooks;

    public LibraryPage()
    {
        InitializeComponent();
        GroupedSongs.Source = Vm.Groups;
        // Play all and Shuffle, when there are songs to play.
        Vm.Groups.CollectionChanged += (_, _) =>
            PlayAllButton.Visibility = ShuffleAllButton.Visibility = Vm.Groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        KeyDown += Page_KeyDown;
    }

    /// <summary>Collections were added while the library is showing (the first start's books, say): show them.</summary>
    public void CollectionsChanged()
    {
        if (Vm.Mode != "library") return;
        loading = true;
        shownBooks = string.Join("|", App.Get<Hymns.Core.Data.LibraryDb>().GetCollections().Select(c => c.Slug));
        Vm.Start(shownParam ?? "library");
        BuildBooks();
        loading = false;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        string param = e.Parameter as string ?? "library";
        loading = true;
        // Back to the same list (the page is kept): just refresh it. A different search, or collections
        // added or removed meanwhile, start it over.
        string books = string.Join("|", App.Get<Hymns.Core.Data.LibraryDb>().GetCollections().Select(c => c.Slug));
        bool same = e.NavigationMode == NavigationMode.Back && param == shownParam && books == shownBooks;
        shownParam = param; shownBooks = books;
        if (same)
        {
            Vm.Reload();   // favorites may have changed
        }
        else
        {
            Vm.Start(param);
            BuildBooks();
            TopicBox.ItemsSource = new[] { L.T("Any topic") }.Concat(Vm.Topics).ToList();
            TopicBox.SelectedIndex = 0;
            FilterBox.Text = ""; PersonBox.Text = "";
        }
        Books.Visibility = Vm.ShowsCollections ? Visibility.Visible : Visibility.Collapsed;
        FilterRow.Visibility = Vm.ShowsFilters ? Visibility.Visible : Visibility.Collapsed;
        FilterBox.Visibility = Vm.Mode == "library" ? Visibility.Visible : Visibility.Collapsed;
        FilterColumn.Width = Vm.Mode == "library" ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        FilterColumn.MaxWidth = Vm.Mode == "library" ? 360 : 0;
        AddMusicButton.Visibility = Vm.IsMine ? Visibility.Visible : Visibility.Collapsed;
        UpdateListButton.Visibility = Vm.Mode == "library" ? Visibility.Visible : Visibility.Collapsed;
        OfflineButton.Visibility = Vm.Mode == "library" ? Visibility.Visible : Visibility.Collapsed;
        ClearRecentButton.Visibility = Vm.Mode == "recent" && !Vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        loading = false;
        DispatcherQueue.TryEnqueue(() => SongList.Focus(FocusState.Programmatic));
    }

    // ---------------- play the list ----------------
    void PlayAll_Click(object sender, RoutedEventArgs e) => PlayList(shuffle: false);
    void ShuffleAll_Click(object sender, RoutedEventArgs e) => PlayList(shuffle: true);

    /// <summary>Plays the songs shown, one after another, as a music player does (each opens as it plays).</summary>
    void PlayList(bool shuffle)
    {
        var ids = Vm.ShownIds;
        if (ids.Count == 0) return;
        var queue = App.Get<PlayQueue>();
        queue.Start(ids, Vm.ListName, 0, shuffle);
        if (queue.CurrentItem is { } item) App.Window!.OpenQueued(item);
    }

    // ---------------- open ----------------
    void SongList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SongRow row) App.Window!.OpenSong(row.Id);
    }

    void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SongRow row) Vm.ToggleFavorite(row);
    }

    // ---------------- type a number, press Enter ----------------
    void Page_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox or AutoSuggestBox or ComboBox) return;
        int digit = e.Key switch
        {
            >= Windows.System.VirtualKey.Number0 and <= Windows.System.VirtualKey.Number9 => e.Key - Windows.System.VirtualKey.Number0,
            >= Windows.System.VirtualKey.NumberPad0 and <= Windows.System.VirtualKey.NumberPad9 => e.Key - Windows.System.VirtualKey.NumberPad0,
            _ => -1,
        };
        if (digit >= 0 && numberBuffer.Length < 5)
        {
            numberBuffer += digit;
            ShowNumberHint();
            e.Handled = true;
            return;
        }
        if (e.Key == Windows.System.VirtualKey.Back && numberBuffer.Length > 0)
        {
            numberBuffer = numberBuffer[..^1];
            ShowNumberHint();
            e.Handled = true;
            return;
        }
        if (e.Key == Windows.System.VirtualKey.Enter && numberBuffer.Length > 0)
        {
            var song = Vm.FindByNumber(numberBuffer);
            HideNumberHint();
            if (song != null) App.Window!.OpenSong(song.Id);
            else App.Window!.Notify(L.F("There's no song {0} in this book.", numberBuffer));
            e.Handled = true;
        }
        if (e.Key == Windows.System.VirtualKey.Escape && numberBuffer.Length > 0) { HideNumberHint(); e.Handled = true; }
    }

    void SongList_KeyDown(object sender, KeyRoutedEventArgs e) { }

    void ShowNumberHint()
    {
        if (numberBuffer.Length == 0) { HideNumberHint(); return; }
        var song = Vm.FindByNumber(numberBuffer);
        NumberHintText.Text = numberBuffer;
        NumberHintTitle.Text = song != null ? song.Title + "  ·  " + L.T("Enter to open") : L.T("No song with this number");
        NumberHint.Visibility = Visibility.Visible;
        numberTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        numberTimer.Tick -= NumberTimer_Tick;
        numberTimer.Tick += NumberTimer_Tick;
        numberTimer.Stop(); numberTimer.Start();
    }

    void NumberTimer_Tick(object? sender, object e) => HideNumberHint();

    void HideNumberHint()
    {
        numberBuffer = "";
        NumberHint.Visibility = Visibility.Collapsed;
        numberTimer?.Stop();
    }

    // ---------------- filters ----------------
    const string MoreTag = "__more";

    /// <summary>The bundled books as tabs, then the collection you're in (if you added it), then "More":
    /// collections you've added, by language, and a way to add or remove them.</summary>
    void BuildBooks()
    {
        bool was = loading;
        loading = true;
        Books.Items.Clear();
        foreach (var c in Vm.Collections.Where(c => !c.Optional || c.Slug == Vm.Collection))
            Books.Items.Add(new SelectorBarItem { Text = DisplayTitle(c), Tag = c.Slug, IsSelected = c.Slug == Vm.Collection });
        bool added = Vm.Collections.Any(c => c.Optional);
        var more = new SelectorBarItem { Text = added ? L.T("More") : L.T("More music"), Tag = MoreTag };
        ToolTipService.SetToolTip(more, added ? L.T("Collections you've added, and more from the Church's music library") : L.T("Add collections and other languages from the Church's music library"));
        Books.Items.Add(more);
        loading = was;
    }

    /// <summary>A collection's title as shown: English names the app owns are translated; titles in other languages stay as they are.</summary>
    static string DisplayTitle(Collection c) => c.Lang == "eng" ? L.T(c.Title) : c.Title;

    void Books_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (loading || sender.SelectedItem?.Tag is not string slug || slug == Vm.Collection) return;
        if (slug == MoreTag) { ShowMore(sender.SelectedItem); return; }
        OpenCollection(slug);
    }

    void OpenCollection(string slug)
    {
        Vm.Collection = slug;
        Vm.Reload();
        BuildBooks();
        if (SongList.Items.Count > 0) SongList.ScrollIntoView(SongList.Items[0]);
    }

    void ShowMore(SelectorBarItem anchor)
    {
        var catalog = App.Get<MusicLibraryCatalog>();
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
        var added = Vm.Collections.Where(c => c.Optional).ToList();
        var byLang = added.GroupBy(c => c.Lang).OrderBy(g => g.Key == "eng" ? 0 : 1).ThenBy(g => catalog.LanguageName(g.Key)).ToList();
        bool chosen = false;
        MenuFlyoutItem Item(Collection c)
        {
            var i = new MenuFlyoutItem { Text = DisplayTitle(c) };
            i.Click += (_, _) => { chosen = true; OpenCollection(c.Slug); };
            return i;
        }
        if (byLang.Count == 1)
            foreach (var c in byLang[0]) menu.Items.Add(Item(c));
        else
            foreach (var g in byLang)
            {
                var sub = new MenuFlyoutSubItem { Text = catalog.LanguageName(g.Key) };
                foreach (var c in g) sub.Items.Add(Item(c));
                menu.Items.Add(sub);
            }
        if (added.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        var manage = new MenuFlyoutItem { Text = L.T("Add or remove collections and languages…"), Icon = new FontIcon { Glyph = "" } };
        manage.Click += (_, _) => { chosen = true; App.Window!.Navigate("church"); };
        menu.Items.Add(manage);
        // Closed without a choice: the tab of the collection you're in stays selected.
        menu.Closed += (_, _) => { if (!chosen) BuildBooks(); };
        menu.ShowAt(anchor);
    }

    void Filter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (loading) return;
        filterTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        filterTimer.Tick -= FilterTick;
        filterTimer.Tick += FilterTick;
        filterTimer.Stop(); filterTimer.Start();
    }

    void FilterTick(object? s, object e)
    {
        filterTimer?.Stop();
        Vm.Filter = FilterBox.Text;
        Vm.Reload();
        UpdateClear();
    }

    void FilterBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && Vm.Groups.SelectMany(g => g).FirstOrDefault() is { } first)
        {
            FilterTick(null, null!);
            if (Vm.Groups.SelectMany(g => g).FirstOrDefault() is { } top) App.Window!.OpenSong(top.Id);
            e.Handled = true;
        }
    }

    void Topic_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        Vm.Topic = TopicBox.SelectedIndex > 0 ? TopicBox.SelectedItem as string : null;
        Vm.Reload();
        UpdateClear();
    }

    void Person_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        string q = sender.Text.Trim();
        sender.ItemsSource = q.Length == 0 ? null : Vm.People.Where(p => p.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(10).ToList();
        if (q.Length == 0 && Vm.Person != null) { Vm.Person = null; Vm.Reload(); UpdateClear(); }
    }

    void Person_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        string? person = args.ChosenSuggestion as string ?? Vm.People.FirstOrDefault(p => p.Contains(args.QueryText.Trim(), StringComparison.OrdinalIgnoreCase));
        if (args.QueryText.Trim().Length == 0) person = null;
        sender.Text = person ?? "";
        Vm.Person = person;
        Vm.Reload();
        UpdateClear();
    }

    void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        loading = true;
        FilterBox.Text = ""; PersonBox.Text = ""; TopicBox.SelectedIndex = 0;
        loading = false;
        Vm.Filter = ""; Vm.Topic = null; Vm.Person = null;
        Vm.Reload();
        UpdateClear();
    }

    void UpdateClear() =>
        ClearFilters.Visibility = Vm.Filter.Length > 0 || Vm.Topic != null || Vm.Person != null ? Visibility.Visible : Visibility.Collapsed;

    // ---------------- commands ----------------
    async void UpdateList_Click(object sender, RoutedEventArgs e)
    {
        UpdateListButton.IsEnabled = false;
        try
        {
            int added = await App.Get<SongService>().UpdateSongListAsync();
            Vm.Reload();
            App.Window!.Notify(added == 0 ? L.T("Your song list is up to date.") : L.F("Added {0}. They're downloaded when you first open them.", L.P(added, "{0} new song|{0} new songs")));
        }
        catch (Exception ex) { App.Window!.Notify(ex.Message, isError: true); }
        finally { UpdateListButton.IsEnabled = true; }
    }

    /// <summary>Opens the Offline settings with all three books chosen (size shown before anything downloads).</summary>
    void Offline_Click(object sender, RoutedEventArgs e) => App.Window!.Navigate("settings", "offline");

    void ClearRecent_Click(object sender, RoutedEventArgs e)
    {
        db.ClearRecents();
        Vm.Reload();
        ClearRecentButton.Visibility = Visibility.Collapsed;
    }

    async void AddMusic_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var files = await App.Get<WindowsShell>().PickFilesAsync(ImportService.Extensions);
            if (files.Count > 0) Import(files);
        }
        catch (Exception ex) { App.Window!.Notify(L.F("That didn't work: {0}", ex.Message), isError: true); }
    }

    void Import(IReadOnlyList<string> files)
    {
        var r = App.Get<ImportService>().Import(files);
        if (Vm.Mode != "mine") App.Window!.Navigate("mine"); else Vm.Reload();
        if (r.Added.Count > 0)
            App.Window!.Notify(L.F("Added {0} to My music.", L.P(r.Added.Count, "{0} song|{0} songs")) + (r.Skipped.Count > 0 ? " " + L.F("Couldn't read: {0}.", string.Join(", ", r.Skipped)) : ""));
        else App.Window!.Notify(L.T("Those files couldn't be read as music."), isError: true);
    }

    // ---------------- drag and drop ----------------
    void Page_DragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = L.T("Add to My music");
        DropHint.Visibility = Visibility.Visible;
    }

    protected override void OnDragLeave(DragEventArgs e) { base.OnDragLeave(e); DropHint.Visibility = Visibility.Collapsed; }

    async void Page_Drop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.OfType<StorageFile>().Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (paths.Count > 0) App.Window!.OpenFiles(paths);
        }
        catch (Exception ex) { App.Window!.Notify(L.F("That didn't work: {0}", ex.Message), isError: true); }
    }

    // ---------------- context menu ----------------
    void Row_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is not SongRow row) return;
        args.Handled = true;
        var menu = new MenuFlyout();
        menu.Items.Add(Item(L.T("Open"),"", () => App.Window!.OpenSong(row.Id)));
        menu.Items.Add(Item(row.IsFavorite ? L.T("Remove from favorites") : L.T("Add to favorites"),row.IsFavorite ? "" : "", () => Vm.ToggleFavorite(row)));
        var add = new MenuFlyoutSubItem { Text = L.T("Add to setlist"), Icon = new FontIcon { Glyph = "" } };
        foreach (var s in db.GetSetlists().Take(12))
        {
            var sl = s;
            add.Items.Add(Item(s.Name, null, () =>
            {
                sl.Items.Add(new SetlistItem { SongId = row.Id, Role = ProgramRole.Other });
                db.SaveSetlist(sl);
                App.Window!.Notify(L.F("Added “{0}” to {1}.", row.Title, sl.Name));
            }));
        }
        if (add.Items.Count > 0) add.Items.Add(new MenuFlyoutSeparator());
        add.Items.Add(Item(L.T("New setlist…"),"", () => App.Window!.Navigate("setlists", "new:" + row.Id)));
        menu.Items.Add(add);
        menu.Items.Add(Item(L.T("Copy citation"),"", () =>
        {
            var title = db.GetCollections().FirstOrDefault(c => c.Slug == row.Song.Collection)?.Title ?? "";
            WindowsShell.CopyText(Citation.For(row.Song, title));
            App.Window!.Notify(L.T("Citation copied."));
        }));
        if (row.Song.Collection == Collection.Mine)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Item(L.T("Rename…"),"", async () =>
            {
                var box = new TextBox { Text = row.Title, AcceptsReturn = false };
                var d = new ContentDialog { XamlRoot = XamlRoot, Title = L.T("Rename"), Content = box, PrimaryButtonText = L.T("Rename"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Primary };
                if (await d.ShowAsync() == ContentDialogResult.Primary && box.Text.Trim().Length > 0) { db.RenameUserSong(row.Id, box.Text.Trim()); Vm.Reload(); }
            }));
            menu.Items.Add(Item(L.T("Remove from My music"),"", async () =>
            {
                var d = new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = L.F("Remove “{0}”?", row.Title),
                    Content = L.T("The file you added, your notes and pen marks for it are deleted. This can't be undone."),
                    PrimaryButtonText = L.T("Remove"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Close,
                };
                if (await d.ShowAsync() == ContentDialogResult.Primary) { db.RemoveUserSong(row.Id); Vm.Reload(); }
            }));
        }
        if (args.TryGetPosition(sender, out var pt)) menu.ShowAt(sender, pt); else menu.ShowAt((FrameworkElement)sender);
    }

    static MenuFlyoutItem Item(string text, string? glyph, Action click)
    {
        var i = new MenuFlyoutItem { Text = text };
        if (glyph != null) i.Icon = new FontIcon { Glyph = glyph };
        i.Click += (_, _) => click();
        return i;
    }
}
