using System.Text.Json;
using Hymns.App.Services;
using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Hymns.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace Hymns.App.Views;

/// <summary>The Church's music library beyond the bundled books: every collection, in every language it's
/// published in, to add to Hymns (song list only; songs download when opened) or remove again.</summary>
public sealed partial class ChurchMusicPage : Page
{
    readonly MusicLibraryCatalog catalog = App.Get<MusicLibraryCatalog>();
    readonly SongService songs = App.Get<SongService>();
    readonly LibraryDb db = App.Get<LibraryDb>();
    readonly AppSettings settings = App.Get<AppSettings>();
    readonly AppEnvironment env = App.Get<AppEnvironment>();
    CancellationTokenSource? probing;
    bool loading;

    /// <summary>What the library has in each language, remembered for a month: (language → book → songs, title).</summary>
    sealed class Probe
    {
        public DateTime Checked { get; set; }
        public Dictionary<string, Entry> Books { get; set; } = [];
        public sealed class Entry { public int Songs { get; set; } public string? Title { get; set; } }
    }
    string CacheFile => Path.Combine(env.LocalFolder, "church-music.json");

    public ChurchMusicPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        loading = true;
        LanguageBox.Items.Clear();
        foreach (var l in catalog.Languages.OrderBy(l => l.Code == "eng" ? 0 : 1).ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
            LanguageBox.Items.Add(new ComboBoxItem { Content = l.Name, Tag = l.Code });
        string want = e.Parameter is string p && p.Length == 3 ? p : settings.ChurchMusicLanguage;
        LanguageBox.SelectedItem = LanguageBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == want) ?? LanguageBox.Items[0];
        loading = false;
        _ = ShowLanguageAsync(force: false);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        probing?.Cancel();
        base.OnNavigatedFrom(e);
    }

    string Lang => (LanguageBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "eng";

    void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        settings.ChurchMusicLanguage = Lang;
        App.Get<SettingsService>().SaveSoon();
        _ = ShowLanguageAsync(force: false);
    }

    void Recheck_Click(object sender, RoutedEventArgs e) => _ = ShowLanguageAsync(force: true);

    /// <summary>Finds which collections the library has in the chosen language (remembered for a month), then lists them.</summary>
    async Task ShowLanguageAsync(bool force)
    {
        probing?.Cancel();
        var cts = probing = new CancellationTokenSource();
        string lang = Lang;
        Categories.Children.Clear();
        RecheckButton.Visibility = Visibility.Collapsed;

        var cache = LoadCache();
        if (force || !cache.TryGetValue(lang, out var probe) || (DateTime.UtcNow - probe.Checked).TotalDays > 30)
        {
            probe = new Probe { Checked = DateTime.UtcNow };
            var books = catalog.AllCollections().ToList();
            int done = 0, failed = 0;
            Exception? firstError = null;
            CheckingPanel.Visibility = Visibility.Visible;
            CheckingText.Text = L.F("Checking what the Church's music library has in {0}…", catalog.LanguageName(lang));
            try
            {
                await Parallel.ForEachAsync(books, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cts.Token }, async (book, ct) =>
                {
                    // One collection that can't be checked doesn't stop the others.
                    try
                    {
                        var (n, title) = await songs.ProbeCollectionAsync(book, lang, ct);
                        lock (probe) probe.Books[book] = new Probe.Entry { Songs = n, Title = title };
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        Interlocked.Increment(ref failed);
                        Interlocked.CompareExchange(ref firstError, ex, null);
                    }
                    int d = Interlocked.Increment(ref done);
                    DispatcherQueue.TryEnqueue(() => { if (!cts.IsCancellationRequested) CheckingText.Text = L.F("Checking {0} of {1} collections…", d, books.Count); });
                });
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                CheckingPanel.Visibility = Visibility.Collapsed;
                Categories.Children.Add(new TextBlock { Text = L.F("The Church's music library couldn't be reached: {0}", ex.Message), TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["BodyStyle"] });
                RecheckButton.Visibility = Visibility.Visible;
                return;
            }
            if (failed == books.Count && firstError != null)
            {
                CheckingPanel.Visibility = Visibility.Collapsed;
                Categories.Children.Add(new TextBlock { Text = L.F("The Church's music library couldn't be reached: {0}", firstError.Message), TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["BodyStyle"] });
                RecheckButton.Visibility = Visibility.Visible;
                return;
            }
            // Remembered only when every collection was checked, so the missing ones are tried again next time.
            if (failed == 0) { cache[lang] = probe; SaveCache(cache); }
        }
        if (cts.IsCancellationRequested) return;
        CheckingPanel.Visibility = Visibility.Collapsed;
        RecheckButton.Visibility = Visibility.Visible;
        Build(lang, probe);
    }

    void Build(string lang, Probe probe)
    {
        Categories.Children.Clear();
        var inLibrary = db.GetCollections().ToDictionary(c => c.Slug);
        var res = Application.Current.Resources;
        int shown = 0;
        foreach (var cat in catalog.Categories)
        {
            var rows = cat.Collections.Where(b => probe.Books.TryGetValue(b, out var en) && en.Songs > 0).ToList();
            if (rows.Count == 0) continue;
            var list = new StackPanel { Spacing = 4 };
            foreach (var book in rows) list.Children.Add(Row(lang, book, probe.Books[book], cat.Slug, inLibrary));
            shown += rows.Count;
            if (cat.Slug == "hymnbooks")
            {
                Categories.Children.Add(new TextBlock { Text = L.T(cat.Title), Style = (Style)res["SectionHeaderStyle"], Margin = new Thickness(0, 8, 0, 4) });
                Categories.Children.Add(list);
            }
            else
            {
                var ex = new Expander
                {
                    Header = $"{L.T(cat.Title)}  ({rows.Count})", Content = list, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0),
                };
                Categories.Children.Add(ex);
            }
        }
        if (shown == 0)
            Categories.Children.Add(new TextBlock
            {
                Text = L.F("The Church's music library has no collections in {0} yet.", catalog.LanguageName(lang)),
                TextWrapping = TextWrapping.Wrap, Style = (Style)res["BodyStyle"], Margin = new Thickness(0, 12, 0, 0),
            });
    }

    FrameworkElement Row(string lang, string book, Probe.Entry info, string category, Dictionary<string, Collection> inLibrary)
    {
        var res = Application.Current.Resources;
        string key = CollectionKey.Of(book, lang);
        string title = TitleFor(book, lang, info, translate: false);  // stored with the collection
        string shown = TitleFor(book, lang, info, translate: true);   // shown on this page
        var grid = new Grid { Style = (Style)Resources["CollectionCard"] };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = shown, FontSize = 15, TextWrapping = TextWrapping.Wrap });
        var detail = new TextBlock { Style = (Style)res["DescriptionStyle"] };
        text.Children.Add(detail);
        grid.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(buttons, 1);
        grid.Children.Add(buttons);

        void Refresh()
        {
            buttons.Children.Clear();
            var c = db.GetCollections().FirstOrDefault(x => x.Slug == key);
            detail.Text = L.P(info.Songs, "{0} song|{0} songs") + (c != null ? " · " + (c.Optional ? L.T("in your library") : L.T("built in")) : "");
            if (c != null)
            {
                var open = new Button { Content = L.T("Open") };
                AutomationName(open, L.F("Open {0}", shown));
                open.Click += (_, _) => { settings.LibraryCollection = key; App.Window!.Navigate("library"); };
                buttons.Children.Add(open);
            }
            if (c == null)
            {
                var add = new Button { Content = L.T("Add"), Style = (Style)res["AccentButtonStyle"], MinWidth = 96 };
                AutomationName(add, L.F("Add {0}", shown));
                add.Click += async (_, _) =>
                {
                    add.IsEnabled = false;
                    add.Content = new ProgressRing { Width = 16, Height = 16, IsActive = true };
                    try
                    {
                        int n = await songs.AddCollectionAsync(book, lang, category, title);
                        App.Window!.Notify(L.F("Added {0} ({1}). Its songs download as you open them.", shown, L.P(n, "{0} song|{0} songs")), actionLabel: L.T("Open"),
                            action: () => { settings.LibraryCollection = key; App.Window!.Navigate("library", force: true); });
                    }
                    catch (Exception ex) { App.Window!.Notify(L.F("It couldn't be added: {0}", ex.Message), isError: true); }
                    Refresh();
                };
                buttons.Children.Add(add);
            }
            else if (c.Optional)
            {
                var remove = new Button { Content = L.T("Remove"), MinWidth = 96 };
                AutomationName(remove, L.F("Remove {0}", shown));
                remove.Click += async (_, _) =>
                {
                    if (App.Get<OfflineDownloader>().IsRunning) { App.Window!.Notify(L.T("Stop the download first.")); return; }
                    var d = new ContentDialog
                    {
                        XamlRoot = XamlRoot, Title = L.F("Remove {0}?", shown),
                        Content = L.F("Its {0} leave your library, with anything downloaded for them and their favorites. You can add it again any time.", L.P(db.GetSongs(key).Count, "{0} song|{0} songs")),
                        PrimaryButtonText = L.T("Remove"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Close,
                    };
                    if (await d.ShowAsync() != ContentDialogResult.Primary) return;
                    songs.RemoveCollection(key);
                    if (settings.LibraryCollection == key) settings.LibraryCollection = "hymns";
                    App.Window!.Notify(L.F("Removed {0}.", shown));
                    Refresh();
                };
                buttons.Children.Add(remove);
            }
        }
        Refresh();
        return grid;
    }

    /// <summary>The collection's name in the language (from the library), told apart from the English one when
    /// they're the same (as for sign-language collections). With <paramref name="translate"/>, the English name
    /// is shown in the app's language; the library's own name in another language never is.</summary>
    string TitleFor(string book, string lang, Probe.Entry info, bool translate)
    {
        string english = catalog.TitleOf(book);
        string englishShown = translate ? L.T(english) : english;
        if (lang == CollectionKey.English) return englishShown;
        string t = info.Title ?? english;
        return t == english ? $"{englishShown} ({catalog.LanguageName(lang)})" : t;
    }

    static void AutomationName(FrameworkElement e, string name) => Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(e, name);

    Dictionary<string, Probe> LoadCache()
    {
        try { return File.Exists(CacheFile) ? JsonSerializer.Deserialize<Dictionary<string, Probe>>(File.ReadAllText(CacheFile)) ?? [] : []; }
        catch { return []; }
    }

    void SaveCache(Dictionary<string, Probe> cache)
    {
        try { File.WriteAllText(CacheFile, JsonSerializer.Serialize(cache)); } catch { }
    }
}
