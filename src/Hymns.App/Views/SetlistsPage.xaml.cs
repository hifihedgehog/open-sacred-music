using Hymns.App.Services;
using Hymns.App.ViewModels;
using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Hymns.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;

namespace Hymns.App.Views;

public sealed partial class SetlistsPage : Page
{
    readonly LibraryDb db = App.Get<LibraryDb>();
    readonly WindowsShell shell = App.Get<WindowsShell>();
    SetlistEditor? editor;
    bool loading;
    DispatcherTimer? saveTimer;

    static long lastShown;   // the setlist open when the page was left

    public SetlistsPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Coming back (from a song, say) shows the setlist that was open; only a new visit makes a new one.
        bool back = e.NavigationMode != NavigationMode.New;
        long select = back ? lastShown : 0;
        if (!back && e.Parameter is long id) select = id;
        else if (!back && e.Parameter is string s && s.StartsWith("new:", StringComparison.Ordinal))
        {
            var song = db.GetSong(s[4..]);
            var created = new Setlist { Name = NewName(), Date = NextSunday() };
            if (song != null) created.Items.Add(new SetlistItem { SongId = song.Id, Role = ProgramRole.OpeningHymn });
            select = db.SaveSetlist(created);
        }
        LoadLists(select);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        SaveNow();
    }

    static DateTime NextSunday()
    {
        var d = DateTime.Today;
        return d.AddDays(((int)DayOfWeek.Sunday - (int)d.DayOfWeek + 7) % 7);
    }

    static string NewName() => L.T("Sacrament meeting");

    void LoadLists(long select = 0)
    {
        loading = true;
        var rows = db.GetSetlists().Select(s => new SetlistRow(s)).ToList();
        ListsView.ItemsSource = rows;
        NoLists.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        loading = false;
        var pick = rows.FirstOrDefault(r => r.Id == select) ?? (select == 0 && editor != null ? rows.FirstOrDefault(r => r.Id == editor.Setlist.Id) : null);
        if (pick != null) ListsView.SelectedItem = pick;
        else ShowEditor(null);
    }

    void Lists_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        SaveNow();
        ShowEditor((ListsView.SelectedItem as SetlistRow)?.Setlist);
    }

    void ShowEditor(Setlist? s)
    {
        lastShown = s?.Id ?? 0;
        if (s == null)
        {
            editor = null;
            Editor.Visibility = Visibility.Collapsed;
            NoSelection.Visibility = Visibility.Visible;
            return;
        }
        loading = true;
        var fresh = db.GetSetlist(s.Id) ?? s;
        editor = new SetlistEditor { Setlist = fresh };
        var books = db.GetCollections().ToDictionary(c => c.Slug, c => c.Lang == "eng" ? L.T(c.Title) : c.Title);
        foreach (var it in fresh.Items)
        {
            var song = db.GetSong(it.SongId);
            var row = new SetlistItemRow { Item = it, Song = song, Book = song == null ? "" : books.GetValueOrDefault(song.Collection, "") };
            row.Changed = SaveSoon;
            editor.Items.Add(row);
        }
        ItemsView.ItemsSource = editor.Items;
        NameBox.Text = fresh.Name;
        DateBox.Date = fresh.Date is { } d ? new DateTimeOffset(d) : null;
        NotesBox.Text = fresh.Notes;
        Editor.Visibility = Visibility.Visible;
        NoSelection.Visibility = Visibility.Collapsed;
        PresentButton.IsEnabled = editor.Items.Count > 0;
        loading = false;
    }

    // ---------------- editing ----------------
    void SaveSoon()
    {
        if (loading || editor == null) return;
        saveTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        saveTimer.Tick -= SaveTick; saveTimer.Tick += SaveTick;
        saveTimer.Stop(); saveTimer.Start();
    }

    void SaveTick(object? s, object e) { saveTimer?.Stop(); SaveNow(); RefreshListRow(); }

    void SaveNow()
    {
        if (editor == null) return;
        saveTimer?.Stop();
        var s = editor.Setlist;
        s.Items = editor.Items.Select(r => r.Item).ToList();
        db.SaveSetlist(s);
        PresentButton.IsEnabled = s.Items.Count > 0;
    }

    void RefreshListRow()
    {
        if (editor == null) return;
        long id = editor.Setlist.Id;
        loading = true;
        var rows = db.GetSetlists().Select(r => new SetlistRow(r)).ToList();
        ListsView.ItemsSource = rows;
        ListsView.SelectedItem = rows.FirstOrDefault(r => r.Id == id);
        loading = false;
    }

    void Name_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (loading || editor == null) return;
        editor.Setlist.Name = NameBox.Text.Trim().Length == 0 ? L.T("Untitled setlist") : NameBox.Text.Trim();
        SaveSoon();
    }

    void Date_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (loading || editor == null) return;
        editor.Setlist.Date = sender.Date?.Date;
        SaveSoon();
    }

    void Notes_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (loading || editor == null) return;
        editor.Setlist.Notes = NotesBox.Text;
        SaveSoon();
    }

    void Items_DragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => SaveSoon();

    void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SetlistItemRow row && editor != null) { editor.Items.Remove(row); SaveSoon(); }
    }

    void OpenItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not SetlistItemRow row || editor == null || row.Song == null) return;
        SaveNow();
        App.Window!.OpenSong(row.Song.Id, editor.Setlist.Id, editor.Items.IndexOf(row));
    }

    void AddSong_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        string q = sender.Text.Trim();
        var books = db.GetCollections().ToDictionary(c => c.Slug, c => c.Short);
        sender.ItemsSource = q.Length == 0 ? null : db.Search(q, limit: 10).Select(s => new SongSuggestion(s.Id, s.Number, s.Title, books.GetValueOrDefault(s.Collection, ""))).ToList();
    }

    void AddSong_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (editor == null) return;
        var song = args.ChosenSuggestion is SongSuggestion s ? db.GetSong(s.Id) : db.Search(args.QueryText.Trim(), limit: 1).FirstOrDefault();
        if (song == null) { App.Window!.Notify(L.T("No song matches that.")); return; }
        // Suggest the next role in a typical sacrament meeting.
        var used = editor.Items.Select(i => i.Item.Role).ToHashSet();
        var role = new[] { ProgramRole.OpeningHymn, ProgramRole.SacramentHymn, ProgramRole.IntermediateHymn, ProgramRole.ClosingHymn }.FirstOrDefault(r => !used.Contains(r), ProgramRole.Other);
        var item = new SetlistItem { SongId = song.Id, Role = role };
        var books = db.GetCollections().ToDictionary(c => c.Slug, c => c.Lang == "eng" ? L.T(c.Title) : c.Title);
        var row = new SetlistItemRow { Item = item, Song = song, Book = books.GetValueOrDefault(song.Collection, "") };
        row.Changed = SaveSoon;
        editor.Items.Add(row);
        sender.Text = "";
        sender.ItemsSource = null;
        SaveSoon();
    }

    // ---------------- commands ----------------
    void New_Click(object sender, RoutedEventArgs e)
    {
        SaveNow();
        long id = db.SaveSetlist(new Setlist { Name = NewName(), Date = NextSunday() });
        LoadLists(id);
        NameBox.Focus(FocusState.Programmatic);
        NameBox.SelectAll();
    }

    async void Import_Click(object sender, RoutedEventArgs e)
    {
        var files = await shell.PickFilesAsync([".hymnset", ".json"], multiple: false);
        if (files.Count == 0) return;
        try
        {
            var (s, unmatched) = SetlistFiles.Import(await File.ReadAllTextAsync(files[0]), db);
            long id = db.SaveSetlist(s);
            LoadLists(id);
            App.Window!.Notify(L.F("Imported “{0}”.", s.Name) + (unmatched > 0 ? " " + L.F("{0} couldn't be found in your library.", L.P(unmatched, "{0} song|{0} songs")) : ""));
        }
        catch (Exception ex) { App.Window!.Notify(ex.Message, isError: true); }
    }

    async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SaveNow();
        var path = await shell.PickSaveFileAsync(editor.Setlist.Name, L.T("Open Sacred Music setlist"), ".hymnset");
        if (path == null) return;
        try
        {
            await File.WriteAllTextAsync(path, SetlistFiles.Export(editor.Setlist, db));
            App.Window!.Notify(L.F("Saved {0}", Path.GetFileName(path)));
        }
        catch (Exception ex) { App.Window!.Notify(L.F("That didn't work: {0}", ex.Message), isError: true); }
    }

    void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SaveNow();
        var src = editor.Setlist;
        var copy = new Setlist
        {
            Name = L.F("{0} (copy)", src.Name), Date = src.Date, Notes = src.Notes,
            Items = src.Items.Select(i => new SetlistItem { SongId = i.SongId, Role = i.Role, Label = i.Label, Verses = i.Verses, Note = i.Note }).ToList(),
        };
        LoadLists(db.SaveSetlist(copy));
    }

    async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = L.F("Delete “{0}”?", editor.Setlist.Name), Content = L.T("The setlist is removed. The songs stay in your library."),
            PrimaryButtonText = L.T("Delete"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Close,
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        db.DeleteSetlist(editor.Setlist.Id);
        editor = null;
        LoadLists();
    }

    async void Present_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null || editor.Items.Count == 0) return;
        SaveNow();
        var first = editor.Items.FirstOrDefault(i => i.Song != null);
        if (first == null) return;
        try { await App.Get<PresenterService>().OpenAsync(); }
        catch (Exception ex) { App.Window!.Notify(L.F("The presenter couldn't open: {0}", ex.Message), isError: true); return; }
        App.Window!.OpenSong(first.Song!.Id, editor.Setlist.Id, editor.Items.IndexOf(first));
    }

    /// <summary>Gets this setlist's recordings (and any songs not stored yet) for a chapel without Internet.</summary>
    void Offline_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SaveNow();
        var dl = App.Get<OfflineDownloader>();
        var songs = editor.Items.Where(i => i.Song != null).Select(i => i.Song!).ToList();
        var plan = dl.PlanFor(songs, accompaniment: true, vocal: true);
        if (plan.IsEmpty) { App.Window!.Notify(L.F("“{0}” is ready to use offline.", editor.Setlist.Name)); return; }
        if (!dl.Start(plan, $"“{editor.Setlist.Name}”")) { App.Window!.Notify(L.T("Another download for offline is still running. It's shown at the top of the window.")); return; }
        App.Window!.Notify(L.F("Downloading {0} for “{1}”. You can keep working.", L.P(plan.Items.Count, "{0} file|{0} files"), editor.Setlist.Name));
    }
    /// <summary>Plays the setlist's songs one after another, as a music player does.</summary>
    void PlayAll_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SaveNow();
        // Each with its place in the setlist, so the verses chosen there are the ones played.
        var items = editor.Items.Select((row, i) => (row, i)).Where(x => x.row.Song != null).Select(x => new QueueItem(x.row.Song!.Id, x.i)).ToList();
        if (items.Count == 0) { App.Window!.Notify(L.T("Add some songs first.")); return; }
        var queue = App.Get<PlayQueue>();
        queue.Start(items, editor.Setlist.Name, editor.Setlist.Id);
        if (queue.CurrentItem is { } item) App.Window!.OpenQueued(item);
    }

    void Prelude_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SaveNow();
        var first = editor.Items.FirstOrDefault(i => i.Song != null);
        if (first == null) { App.Window!.Notify(L.T("Add some songs first.")); return; }
        App.Window!.OpenSong(first.Song!.Id, editor.Setlist.Id, editor.Items.IndexOf(first), prelude: true);
    }
    void OpenFirst_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SaveNow();
        var first = editor.Items.FirstOrDefault(i => i.Song != null);
        if (first != null) App.Window!.OpenSong(first.Song!.Id, editor.Setlist.Id, editor.Items.IndexOf(first));
    }

    // ---------------- program ----------------
    async Task<CoreWebView2> RenderProgramAsync()
    {
        SaveNow();
        await PrintView.EnsureCoreWebView2Async();
        var tcs = new TaskCompletionSource();
        void Done(CoreWebView2 s, CoreWebView2NavigationCompletedEventArgs a) { s.NavigationCompleted -= Done; tcs.TrySetResult(); }
        PrintView.CoreWebView2.NavigationCompleted += Done;
        PrintView.CoreWebView2.NavigateToString(SetlistFiles.ProgramHtml(editor!.Setlist, db));
        await tcs.Task;
        return PrintView.CoreWebView2;
    }

    async void PrintProgram_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        try { (await RenderProgramAsync()).ShowPrintUI(CoreWebView2PrintDialogKind.Browser); }
        catch (Exception ex) { App.Window!.Notify(L.F("That didn't work: {0}", ex.Message), isError: true); }
    }

    async void PdfProgram_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        var path = await shell.PickSaveFileAsync(editor.Setlist.Name, L.T("PDF document"), ".pdf");
        if (path == null) return;
        try
        {
            var core = await RenderProgramAsync();
            var ps = core.Environment.CreatePrintSettings();
            ps.ShouldPrintHeaderAndFooter = false;
            if (await core.PrintToPdfAsync(path, ps)) App.Window!.Notify(L.F("Saved {0}", Path.GetFileName(path)));
            else App.Window!.Notify(L.T("The PDF couldn't be written."), isError: true);
        }
        catch (Exception ex) { App.Window!.Notify(L.F("That didn't work: {0}", ex.Message), isError: true); }
    }

    void ShareProgram_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SaveNow();
        shell.ShareText(editor.Setlist.Name, SetlistFiles.ProgramText(editor.Setlist, db));
    }

    void CopyProgram_Click(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SaveNow();
        WindowsShell.CopyText(SetlistFiles.ProgramText(editor.Setlist, db));
        App.Window!.Notify(L.T("Program copied."));
    }
}
