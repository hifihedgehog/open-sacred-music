using System.Text.Json.Nodes;
using Hymns.App.Services;
using Hymns.App.ViewModels;
using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Music;
using Hymns.Core.Services;
using Hymns.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;
using Windows.System;

namespace Hymns.App.Views;

public sealed partial class SongPage : Page
{
    readonly SongViewModel vm = new();
    readonly LibraryDb db = App.Get<LibraryDb>();
    readonly AppSettings settings = App.Get<AppSettings>();
    readonly AppEnvironment env = App.Get<AppEnvironment>();
    readonly WindowsShell shell = App.Get<WindowsShell>();
    readonly PresenterService presenter = App.Get<PresenterService>();
    readonly SoundEngine engine = App.Get<SoundEngine>();
    readonly MediaKeys media = App.Get<MediaKeys>();
    readonly TaskbarButtons taskbarButtons = App.Get<TaskbarButtons>();
    readonly PlayQueue queue = App.Get<PlayQueue>();
    bool queueMode;              // this song is being played as part of a list
    int openToken;               // counts songs opened (a pending move to the next song checks it's still for this one)
    int queueDirection = 1;      // the way the list was last moved: a song with nothing to play is skipped that way
    bool isLoaded;
    DateTime songStarted;        // when it started playing (Previous within a few seconds goes back a song)
    bool prelude;
    bool opening;                // a song is being opened
    static string? listSource;   // the sound a list being played plays with (a recording, too)
    static int preludeSkipped;   // songs in a row the prelude found nothing to play in
    double resumeAt;
    bool paused, lastFull;
    double? seekPos;
    ViewerHost? host;
    Task? viewerReady;
    SongNav? current;
    bool building, playing, recordingPlaying;
    string source = "organ";
    int mute, solo;
    int? loopFrom, loopTo;
    string numberBuffer = "";
    DispatcherTimer? numberTimer;

    public SongPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { isLoaded = true; presenter.StateChanged += UpdatePresenterButtons; presenter.Key += Presenter_Key; UpdatePresenterButtons(); engine.Sequencer.NoteStarted += OnNoteStarted; engine.Sequencer.Ended += OnEnded; engine.Sequencer.SectionStarted += OnSection; media.Pressed += OnMediaKey; };
        Unloaded += (_, _) => { presenter.StateChanged -= UpdatePresenterButtons; presenter.Key -= Presenter_Key; engine.Sequencer.NoteStarted -= OnNoteStarted; engine.Sequencer.Ended -= OnEnded; engine.Sequencer.SectionStarted -= OnSection; media.Pressed -= OnMediaKey; isLoaded = false; LeaveList(); StopAll(); media.Clear(); taskbarButtons.Update(false, false); };
        KeyDown += Page_KeyDown;
        CountInButton.IsChecked = settings.CountIn;
        FullHymnButton.IsChecked = settings.PlayFullHymn;
        MetronomeButton.IsChecked = settings.Metronome;
        VolumeSlider.Value = settings.Volume * 100;
        LargePrintItem.IsChecked = settings.LargePrint;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is SongNav nav) Open(nav);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        LeaveList();
        StopAll();
    }

    /// <summary>Leaving the song page ends the list being played (its music stops with the page).</summary>
    void LeaveList()
    {
        listSource = null;
        if (queueMode) queue.Stop();
        queueMode = false;
    }

    Task EnsureViewer()
    {
        return viewerReady ??= Init();
        async Task Init()
        {
            host = new ViewerHost(Viewer, env);
            host.Message += OnViewerMessage;
            await host.InitializeAsync();
        }
    }

    // ---------------------------------------------------------------- opening
    public async void Open(SongNav nav)
    {
        int token = ++openToken;
        Trace($"Open {nav.Id} queue={nav.Queue}");
        bookIds = null;   // the book may have gained songs since
        StopAll();
        media.Timeline(0, 0);   // no progress bar until a recording reports one
        RecBar.Visibility = Visibility.Collapsed;
        current = nav;
        // Playing a list: this song is its current one. Any other song (or a prelude) ends the list.
        queueMode = nav.Queue && queue.Active && queue.Current == nav.Id;
        if (!queueMode && queue.Active) queue.Stop();
        if (!queueMode) listSource = null;
        opening = true;   // the last song's recording may still report its position: not this song's
        ErrorPanel.Visibility = Visibility.Collapsed;
        Busy.Visibility = Visibility.Visible;
        BusyText.Text = L.T("Opening…");
        var song = db.GetSong(nav.Id);
        TitleText.Text = song?.Title ?? "";
        SubtitleText.Text = "";
        try
        {
            var viewer = EnsureViewer();
            await vm.OpenAsync(nav, new Progress<string>(m => BusyText.Text = m));
            await viewer;
            if (current != nav || token != openToken) return;
            settings.LastSong = nav.Id;
            prelude = nav.Prelude && vm.Setlist != null;
            Fill();
            SendLoad();
            PushToPresenter();
            if (prelude) StartPrelude();
            else if (queueMode) StartQueueSong();
        }
        catch (Exception ex)
        {
            if (current != nav || token != openToken) return;
            ErrorText.Text = L.F("This song couldn't be opened. {0}", ex.Message);
            ErrorPanel.Visibility = Visibility.Visible;
            if (queueMode) QueueSkip();   // a list goes on past a song that can't be opened
        }
        finally
        {
            if (token == openToken) opening = false;
            if (current == nav) Busy.Visibility = Visibility.Collapsed;
        }
    }

    void Retry_Click(object sender, RoutedEventArgs e) { if (current != null) Open(current); }

    /// <summary>Updates every control for the opened song.</summary>
    void Fill()
    {
        building = true;
        var s = vm.Song!;
        TitleText.Text = vm.Title;
        SubtitleText.Text = vm.Subtitle;
        ToolTipService.SetToolTip(SubtitleText, vm.CitationText);
        bool fav = db.IsFavorite(s.Id);
        FavoriteButton.IsChecked = fav;
        FavoriteIcon.Glyph = fav ? "" : "";
        var (note, rating) = db.GetNote(s.Id);
        NotesIcon.Glyph = note.Length > 0 || rating > 0 ? "" : "";
        ToolTipService.SetToolTip(NotesButton, note.Length > 0 ? L.F("Notes: {0}", note.Length > 120 ? note[..120] + "…" : note) : L.T("Notes, rating and tags"));

        ViewMusic.Visibility = vm.HasMusic ? Visibility.Visible : Visibility.Collapsed;
        ViewWords.Visibility = vm.HasWords ? Visibility.Visible : Visibility.Collapsed;
        ViewPdf.Visibility = vm.HasPdf ? Visibility.Visible : Visibility.Collapsed;
        ViewBar.SelectedItem = vm.Prefs.View switch { "words" => ViewWords, "pdf" => ViewPdf, _ => ViewMusic };
        ShareLinkItem.IsEnabled = s.Collection != Collection.Mine;
        OpenWebItem.Visibility = s.Collection != Collection.Mine ? Visibility.Visible : Visibility.Collapsed;

        BuildVerseButtons();
        BuildKeyMenu();
        BuildPartsMenu();
        BuildSources();
        BuildMixer();
        UpdateToolVisibility();
        FitButton.IsChecked = vm.Prefs.Fit;
        TempoSlider.Value = Math.Clamp(vm.Prefs.TempoPercent, 50, 150);
        UpdateTempoText();
        UpdateFullHymnText();
        BuildStartAt();
        BuildPracticeTracks();
        seekPos = null;
        SectionText.Text = "";
        loopFrom = loopTo = null;
        LoopButton.IsChecked = false;
        LoopText.Text = L.T("Repeat");
        if (vm.Score != null) { LoopFrom.Maximum = LoopTo.Maximum = vm.Score.Info.WrittenMeasureCount; LoopFrom.Value = 1; LoopTo.Value = vm.Score.Info.WrittenMeasureCount; }

        // Setlist strip, or the list being played
        if (queueMode) UpdateQueueBar();
        else if (vm.Setlist != null)
        {
            SetlistBar.Visibility = Visibility.Visible;
            QueueTools.Visibility = Visibility.Collapsed;
            SetlistRole.Text = vm.SetlistRoleText ?? "";
            SetlistPos.Text = L.F("{0} · {1} of {2}", vm.Setlist.Name, vm.SetlistIndex + 1, vm.Setlist.Items.Count);
            PrevSongButton.IsEnabled = vm.Neighbor(-1) != null;
            NextSongButton.IsEnabled = vm.Neighbor(1) != null;
            ToolTipService.SetToolTip(PrevSongButton, L.T("Previous song in setlist (Ctrl+Left)"));
            ToolTipService.SetToolTip(NextSongButton, L.T("Next song in setlist (Ctrl+Right)"));
        }
        else SetlistBar.Visibility = Visibility.Collapsed;
        PenButton.IsChecked = false;
        SetPen(false);   // the viewer's pen too, or it would keep drawing on the next song
        UpdateReset();
        building = false;
        ShowInWindows(playing || recordingPlaying);
    }

    void UpdateToolVisibility()
    {
        string view = vm.Prefs.View;
        bool music = view == "music" && vm.HasMusic;
        VerseGroup.Visibility = view != "pdf" && vm.VerseCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        SizeGroup.Visibility = view != "pdf" ? Visibility.Visible : Visibility.Collapsed;
        ScoreGroup.Visibility = vm.HasMusic && view != "pdf" ? Visibility.Visible : Visibility.Collapsed;
        PenButton.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        if (!music && PenButton.IsChecked == true) { PenButton.IsChecked = false; SetPen(false); }
        PlayBar.Visibility = vm.Sources().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        IntroButton.Visibility = vm.HasIntroduction ? Visibility.Visible : Visibility.Collapsed;
    }

    string Paper() => settings.Paper switch
    {
        "light" or "sepia" or "dark" => settings.Paper,
        _ => App.Window?.ActualTheme == ElementTheme.Dark ? "dark" : "light",
    };

    void SendLoad()
    {
        if (host == null || vm.Opened == null) return;
        host.Send(vm.Payload("main", Paper(), settings.LargePrint));
    }

    public void OnThemeChanged()
    {
        if (settings.Paper == "auto") host?.Send(new { type = "set", paper = Paper() });
    }

    public void PushToPresenter()
    {
        if (!presenter.IsOpen || vm.Opened == null) return;
        presenter.Show(vm.Payload("present", settings.PresenterPaper, false, PresenterVerses(sectionsShowing && lastSection >= 0 ? [lastSection] : vm.Prefs.Verses)));
    }

    void UpdatePresenterButtons()
    {
        PresentText.Text = presenter.IsOpen ? L.T("Stop presenting") : L.T("Present");
        AutomationProperties.SetName(PresentButton, PresentText.Text);
        BlackButton.Visibility = presenter.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        BlackButton.IsChecked = presenter.IsBlack;
        KeepAwake.Set("presenter", presenter.IsOpen);
    }

    // ---------------------------------------------------------------- viewer messages
    void OnViewerMessage(JsonObject m)
    {
        string type = m["type"]?.GetValue<string>() ?? "";
        switch (type)
        {
            case "rendered":
            case "size":
            {
                double size = m["size"]?.GetValue<double>() ?? 1;
                if (!double.IsFinite(size) || size <= 0) size = 1;
                bool fit = m["fit"]?.GetValue<bool>() ?? false;
                building = true;
                SizeSlider.Value = Math.Round(size * 100);
                FitButton.IsChecked = fit;
                building = false;
                if (type == "size") { vm.Prefs.Size = size; vm.Prefs.Fit = false; vm.SavePrefs(); }
                break;
            }
            case "playstate":
            {
                Trace("viewer: " + m.ToJsonString());
                bool isPlaying = m["playing"]?.GetValue<bool>() ?? false;
                bool rec = m["recording"]?.GetValue<bool>() ?? false;
                // A late report about an earlier play (a song since left): nothing to do with this one.
                if (rec && m["id"]?.GetValue<int>() is int pid && pid != recPlayId) break;
                // A play ends once: one that ended or failed (a failure can be reported twice) is acted on
                // once, and anything more about it is late news.
                if (rec && !isPlaying && m["id"] != null && (m["ended"]?.GetValue<bool>() == true || m["message"] != null)) recPlayId++;
                if (rec) recordingPlaying = isPlaying; else playing = isPlaying;
                SetPlayIcon(playing || recordingPlaying);
                if (rec && m["ended"]?.GetValue<bool>() == true) AfterSong(recording: true);
                // A recording that can't be played: a list goes on to the next song.
                else if (rec && queueMode && !isPlaying && m["message"]?.GetValue<string>() is { Length: > 0 }) QueueSkip();
                if (m["message"]?.GetValue<string>() is { Length: > 0 } msg) App.Window!.Notify(msg, isError: true);
                break;
            }
            case "seek":
                Seek(m["m"]?.GetValue<int>() ?? 0);
                break;
            case "recpos":
                ShowRecordingPosition(m["t"]?.GetValue<double>() ?? 0, m["d"]?.GetValue<double>() ?? 0);
                break;
            case "ink":
                if ((m["songId"]?.GetValue<string>() is { Length: > 0 } inkSong ? inkSong : vm.Song?.Id) is { } inkId) db.SaveInk(inkId, m["layoutKey"]?.GetValue<string>() ?? vm.LayoutKey, m["json"]?.GetValue<string>());
                break;
            case "key":
                HandleKey(m["key"]?.GetValue<string>() ?? "", m["ctrl"]?.GetValue<bool>() ?? false, m["shift"]?.GetValue<bool>() ?? false, m["alt"]?.GetValue<bool>() ?? false);
                break;
            case "error":
                App.Window!.Notify(m["message"]?.GetValue<string>() ?? L.T("The viewer had a problem."), isError: true);
                break;
            case "log":
#if DEBUG
                try { File.AppendAllText(Path.Combine(env.LocalFolder, "viewer.log"), $"{DateTime.Now:HH:mm:ss.fff} {m["message"]?.GetValue<string>()}{Environment.NewLine}"); } catch { }
#endif
                break;
        }
    }

    // ---------------------------------------------------------------- keyboard
    void Page_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox or AutoSuggestBox or NumberBox or ComboBox or Slider) return;
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        string key = e.Key switch
        {
            VirtualKey.Space => " ", VirtualKey.Left => "ArrowLeft", VirtualKey.Right => "ArrowRight", VirtualKey.Up => "ArrowUp", VirtualKey.Down => "ArrowDown",
            VirtualKey.PageUp => "PageUp", VirtualKey.PageDown => "PageDown", VirtualKey.Home => "Home", VirtualKey.Escape => "Escape", VirtualKey.Enter => "Enter",
            VirtualKey.F5 => "F5", VirtualKey.Back => "Backspace",
            (VirtualKey)187 => "=", (VirtualKey)189 => "-",
            >= VirtualKey.Number0 and <= VirtualKey.Number9 => ((int)(e.Key - VirtualKey.Number0)).ToString(),
            >= VirtualKey.NumberPad0 and <= VirtualKey.NumberPad9 => ((int)(e.Key - VirtualKey.NumberPad0)).ToString(),
            >= VirtualKey.A and <= VirtualKey.Z => ((char)('a' + (e.Key - VirtualKey.A))).ToString(),
            _ => "",
        };
        if (key.Length == 0) return;
        if (e.OriginalSource is ButtonBase && key is " " or "Enter") return;   // let buttons work
        if (HandleKey(key, ctrl, shift, false)) e.Handled = true;
    }

    void Presenter_Key(string key, bool shift) => HandleKey(key, false, shift, false);

    /// <summary>Keyboard shortcuts on the song page (also used for keys typed in the score and the presenter).</summary>
    bool HandleKey(string key, bool ctrl, bool shift, bool alt)
    {
        if (vm.Opened == null) return false;
        string k = key.Length == 1 ? key.ToLowerInvariant() : key;
        if (ctrl)
        {
            switch (k)
            {
                case "=" or "+": Resize(1.1); return true;
                case "-": Resize(1 / 1.1); return true;
                case "0": SetSize(1); return true;
                case "ArrowUp": ChangeKey(1); return true;
                case "ArrowDown": ChangeKey(-1); return true;
                case "ArrowRight": Trace("Ctrl+Right"); NextSong_Click(this, new RoutedEventArgs()); return true;
                case "ArrowLeft": PrevSong_Click(this, new RoutedEventArgs()); return true;
                case "p": Print_Click(this, new RoutedEventArgs()); return true;
                case "s": SavePdf_Click(this, new RoutedEventArgs()); return true;
                case "z" when PenButton.IsChecked == true: host?.Send(new { type = "ink", undo = true }); return true;
                case "e" or "f": App.Window!.FocusSearch(); return true;
                case "l": App.Window!.Navigate("library"); return true;
            }
            if (k == "c" && shift) { CopyPicture_Click(this, new RoutedEventArgs()); return true; }
            return false;
        }
        if (alt) return false;
        if (k.Length == 1 && char.IsDigit(k[0]))
        {
            numberBuffer += k;
            ShowNumberToast();
            return true;
        }
        switch (k)
        {
            case "Enter" when numberBuffer.Length > 0:
            {
                var song = db.FindByNumber(vm.Song!.Collection == Collection.Mine ? "hymns" : vm.Song!.Collection, numberBuffer);
                if (song != null) App.Window!.OpenSong(song.Id);
                else App.Window!.Notify(L.F("There's no song {0} in {1}.", numberBuffer, vm.CollectionTitle));
                numberBuffer = "";
                return true;
            }
            case "Backspace" when numberBuffer.Length > 0: numberBuffer = numberBuffer[..^1]; ShowNumberToast(); return true;
            case " ": Play_Click(this, new RoutedEventArgs()); return true;
            case "ArrowRight" or "PageDown": StepVerse(1); return true;
            case "ArrowLeft" or "PageUp": StepVerse(-1); return true;
            case "Home" or "a": SetVerses(null); return true;
            case "f": SetFit(); return true;
            case "m" when vm.HasMusic || vm.HasPdf: SetView(vm.HasMusic ? "music" : "pdf"); return true;
            case "w" when vm.HasWords: SetView("words"); return true;
            case "i" when vm.HasIntroduction: Intro_Click(this, new RoutedEventArgs()); return true;
            case "l": LoopButton.IsChecked = LoopButton.IsChecked != true; Loop_Click(this, new RoutedEventArgs()); return true;
            case "p" when PenButton.Visibility == Visibility.Visible: PenButton.IsChecked = PenButton.IsChecked != true; SetPen(PenButton.IsChecked == true); return true;
            case "F5": Present_Click(this, new RoutedEventArgs()); return true;
            case "b" when presenter.IsOpen: presenter.SetBlack(!presenter.IsBlack); return true;
            case "dblclick": App.Window!.ToggleFullScreen(); return true;
            case "Escape":
                if (numberBuffer.Length > 0) { numberBuffer = ""; return true; }
                if (playing || recordingPlaying) { StopAll(); return true; }
                if (App.Window!.IsFullScreen) { App.Window.ToggleFullScreen(); return true; }
                return false;
        }
        return false;
    }

    void ShowNumberToast()
    {
        if (numberBuffer.Length == 0) return;
        var book = vm.Song!.Collection == Collection.Mine ? "hymns" : vm.Song!.Collection;
        var song = db.FindByNumber(book, numberBuffer);
        App.Window!.Notify(song != null ? L.F("{0}  {1} — press Enter to open", numberBuffer, song.Title) : L.F("{0} — no song with this number", numberBuffer));
        numberTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        numberTimer.Tick -= ClearNumber; numberTimer.Tick += ClearNumber;
        numberTimer.Stop(); numberTimer.Start();
    }

    void ClearNumber(object? s, object e) { numberBuffer = ""; numberTimer?.Stop(); }

    // ---------------------------------------------------------------- view, verses, size
    void ViewBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (building || sender.SelectedItem?.Tag is not string v) return;
        SetView(v);
    }

    void SetView(string v)
    {
        if (vm.Prefs.View == v) return;
        StopAll();
        vm.Prefs.View = v;
        vm.SavePrefs();
        building = true;
        ViewBar.SelectedItem = v switch { "words" => ViewWords, "pdf" => ViewPdf, _ => ViewMusic };
        building = false;
        UpdateToolVisibility();
        SendLoad();   // pen marks belong to the view, so reload them too
    }

    void BuildVerseButtons()
    {
        VerseButtons.Children.Clear();
        int n = vm.VerseCount;
        if (n < 2) return;
        var sel = vm.Prefs.Verses;
        var all = new ToggleButton { Content = L.T("All"), Style = (Style)Resources["ToolToggle"], IsChecked = sel == null };
        ToolTipService.SetToolTip(all, L.T("All verses (A)"));
        all.Click += (_, _) => SetVerses(null);
        VerseButtons.Children.Add(all);
        for (int i = 0; i < n; i++)
        {
            int idx = i;
            var b = new ToggleButton { Content = (i + 1).ToString(), Style = (Style)Resources["ToolToggle"], IsChecked = sel != null && sel.Contains(i) };
            ToolTipService.SetToolTip(b, L.F("Verse {0}: shown and played (Ctrl+click to choose several; ← → to step)", i + 1));
            AutomationProperties.SetName(b, L.F("Verse {0}", i + 1));
            b.Click += (_, _) =>
            {
                bool add = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
                        || Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                if (add)
                {
                    var set = new SortedSet<int>(vm.Prefs.Verses ?? Enumerable.Range(0, n));
                    if (vm.Prefs.Verses == null) set.Clear();
                    if (!set.Add(idx)) set.Remove(idx);
                    SetVerses(set.Count == 0 || set.Count == n ? null : set.ToArray());
                }
                else SetVerses([idx]);
            };
            VerseButtons.Children.Add(b);
        }
    }

    async void SetVerses(int[]? verses)
    {
        if (vm.Opened == null || vm.VerseCount < 2) return;
        vm.Prefs.Verses = verses;
        vm.SavePrefs();
        BuildVerseButtons();
        UpdateFullHymnText();
        BuildStartAt();
        await vm.RebuildAsync();
        SendScoreUpdate();
    }

    void StepVerse(int d)
    {
        int n = vm.VerseCount;
        var sel = vm.Prefs.Verses;
        // Past the last verse (or before the first), a page-turner moves through the setlist.
        bool atEnd = n < 2 || (sel is { Length: 1 } && sel[0] + d >= n) || (sel is { Length: 1 } && sel[0] + d < 0) || (sel == null && d < 0);
        if (atEnd && vm.Neighbor(d) is { } song) { Open(song); return; }
        if (n < 2) return;
        int cur = sel is { Length: 1 } ? sel[0] : (d > 0 ? -1 : n);
        int next = Math.Clamp(cur + d, 0, n - 1);
        if (sel is { Length: 1 } && next == cur) return;
        SetVerses([next]);
    }

    /// <summary>Sends the re-prepared score (verses, key, parts) to the viewer and presenter.</summary>
    void SendScoreUpdate()
    {
        // The notes change, so the instruments stop; a recording plays on (an operator steps verses along with it).
        if (!recordingPlaying) StopAll();
        SubtitleText.Text = vm.Subtitle;
        KeyButton.Content = vm.KeyLabel;
        BuildMixer();
        UpdateToolVisibility();
        UpdateReset();
        if (host != null && vm.Opened != null)
        {
            string? ink = vm.Song != null ? db.GetInk(vm.Song.Id, vm.LayoutKey) : null;
            host.Send(new
            {
                type = "set",
                xml = vm.Score?.Xml ?? "",
                verseSel = vm.Prefs.Verses ?? [],
                layoutKey = vm.LayoutKey,
                ink = ink == null ? null : new { json = ink },
            });
        }
        PushToPresenter();
    }

    void Smaller_Click(object sender, RoutedEventArgs e) => Resize(1 / 1.1);
    void Bigger_Click(object sender, RoutedEventArgs e) => Resize(1.1);
    void Resize(double factor) => SetSize(Math.Clamp((SizeSlider.Value / 100) * factor, 0.3, 4));

    void SetSize(double s)
    {
        vm.Prefs.Size = s; vm.Prefs.Fit = false; vm.SavePrefs();
        building = true; SizeSlider.Value = Math.Round(s * 100); FitButton.IsChecked = false; building = false;
        host?.Send(new { type = "set", size = s });
        UpdateReset();
    }

    void SizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (building || vm.Opened == null) return;
        SetSize(e.NewValue / 100);
    }

    void Fit_Click(object sender, RoutedEventArgs e) => SetFit();

    void SetFit()
    {
        vm.Prefs.Fit = true; vm.SavePrefs();
        FitButton.IsChecked = true;
        host?.Send(new { type = "set", fit = true });
        UpdateReset();
    }

    // ---------------------------------------------------------------- key and parts
    void BuildKeyMenu()
    {
        KeyMenu.Items.Clear();
        KeyButton.Content = vm.KeyLabel;
        if (vm.Score == null) return;
        int current = vm.Prefs.Transpose;
        foreach (var k in vm.KeyChoices.Reverse())
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = k.FifthsDelta == 0 ? L.F("{0} (as written)", k.Name)
                    : k.Semitones > 0 ? L.F("{0}  (up {1})", k.Name, L.P(Math.Abs(k.Semitones), "{0} semitone|{0} semitones"))
                    : L.F("{0}  (down {1})", k.Name, L.P(Math.Abs(k.Semitones), "{0} semitone|{0} semitones")),
                GroupName = "key", IsChecked = k.FifthsDelta == current,
            };
            var choice = k;
            item.Click += async (_, _) => { vm.Prefs.Transpose = choice.FifthsDelta; vm.Prefs.TransposeOctave = 0; await ApplyScoreChange(); };
            KeyMenu.Items.Add(item);
        }
        KeyMenu.Items.Add(new MenuFlyoutSeparator());
        var up = new MenuFlyoutItem { Text = L.T("Up an octave") };
        up.Click += async (_, _) => { vm.Prefs.TransposeOctave = Math.Min(1, vm.Prefs.TransposeOctave + 1); await ApplyScoreChange(); };
        var down = new MenuFlyoutItem { Text = L.T("Down an octave") };
        down.Click += async (_, _) => { vm.Prefs.TransposeOctave = Math.Max(-1, vm.Prefs.TransposeOctave - 1); await ApplyScoreChange(); };
        var reset = new MenuFlyoutItem { Text = L.T("Back to the written key"), IsEnabled = vm.Prefs.Transpose != 0 || vm.Prefs.TransposeOctave != 0 };
        reset.Click += async (_, _) => { vm.Prefs.Transpose = 0; vm.Prefs.TransposeOctave = 0; await ApplyScoreChange(); };
        KeyMenu.Items.Add(up); KeyMenu.Items.Add(down); KeyMenu.Items.Add(reset);
    }

    async void ChangeKey(int semitones)
    {
        if (vm.Score == null) return;
        vm.StepKey(semitones);
        await ApplyScoreChange();
        App.Window!.Notify(vm.Score!.Info.KeyName);
    }

    async Task ApplyScoreChange()
    {
        vm.SavePrefs();
        await vm.RebuildAsync();
        BuildKeyMenu();
        BuildPartsMenu();
        SendScoreUpdate();
    }

    void BuildPartsMenu()
    {
        PartsMenu.Items.Clear();
        if (vm.Score == null) return;
        bool satb = vm.Score.Written.Layout == "satb";
        void Add(string id, string name)
        {
            var item = new RadioMenuFlyoutItem { Text = name, GroupName = "parts", IsChecked = vm.Prefs.Parts == id };
            item.Click += async (_, _) => { vm.Prefs.Parts = id; await ApplyScoreChange(); };
            PartsMenu.Items.Add(item);
        }
        Add("all", L.T("All parts"));
        Add("melody", L.T("Melody and words only"));
        if (satb)
        {
            PartsMenu.Items.Add(new MenuFlyoutSeparator());
            PartsMenu.Items.Add(new MenuFlyoutItem { Text = L.T("Show only"), IsEnabled = false });
            Add("only:SA", L.T("Women's parts (soprano and alto)"));
            Add("only:TB", L.T("Men's parts (tenor and bass)"));
            Add("only:S", L.T("Soprano"));
            Add("only:A", L.T("Alto"));
            Add("only:T", L.T("Tenor"));
            Add("only:B", L.T("Bass"));
            PartsMenu.Items.Add(new MenuFlyoutSeparator());
            PartsMenu.Items.Add(new MenuFlyoutItem { Text = L.T("Highlight one part"), IsEnabled = false });
            Add("S", L.T("Soprano"));
            Add("A", L.T("Alto"));
            Add("T", L.T("Tenor"));
            Add("B", L.T("Bass"));
        }
        PartsButton.Content = PartsLabel(vm.Prefs.Parts);
    }

    static string PartsLabel(string parts) => parts switch
    {
        "melody" => L.T("Melody only"),
        "only:SA" => L.T("Women's parts"), "only:TB" => L.T("Men's parts"),
        "only:S" => L.T("Soprano only"), "only:A" => L.T("Alto only"), "only:T" => L.T("Tenor only"), "only:B" => L.T("Bass only"),
        "S" => L.T("Soprano highlighted"), "A" => L.T("Alto highlighted"), "T" => L.T("Tenor highlighted"), "B" => L.T("Bass highlighted"),
        _ => L.T("All parts"),
    };

    // ---------------------------------------------------------------- playback
    // Music is played by the SoundEngine (sampled instruments); the viewer shows the cursor.
    // Church recordings and the user's own MP3s play in the viewer's audio element.
    void BuildSources()
    {
        bool wasBuilding = building; building = true;
        var sources = vm.Sources();
        SourceBox.ItemsSource = sources;
        // Playing a list, each song keeps the sound the list was playing with (a recording too), if it has it.
        var pick = (queueMode && listSource != null ? sources.FirstOrDefault(s => s.Id == listSource) : null)
            ?? sources.FirstOrDefault(s => s.Id == settings.Instrument) ?? sources.FirstOrDefault();
        SourceBox.SelectedItem = pick;
        source = pick?.Id ?? "organ";
        building = wasBuilding;
        UpdatePlayControls();
    }

    void Source_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (building || SourceBox.SelectedItem is not PlaySource s) return;
        // From one set of instruments to another, the music carries on where it is in the new sound.
        // A recording or an attached MIDI file is different music, so that change starts again.
        if (IsEnsemble(source) && IsEnsemble(s.Id))
        {
            source = s.Id;
            settings.Instrument = s.Id;
            if (queueMode) listSource = s.Id;
            ApplyInstruments();
            BuildMixer();
            return;
        }
        bool wasPlaying = playing;
        StopAll();
        source = s.Id;
        RecBar.Visibility = Visibility.Collapsed;   // shown again once this recording plays
        if (queueMode) listSource = s.Id;
        if (!IsRecording) { settings.Instrument = s.Id; ApplyInstruments(); }
        UpdatePlayControls();
        BuildMixer();
        BuildStartAt();
        if (wasPlaying && !IsRecording) Play("start");
    }

    bool IsRecording => source is "accompaniment" or "vocal" or "file";

    /// <summary>A set of sampled instruments (an ensemble, or the user's own choice) playing the music.</summary>
    static bool IsEnsemble(string id) => id is not ("accompaniment" or "vocal" or "file" or "midi");

    /// <summary>Instruments for soprano, alto, tenor, bass and accompaniment from the chosen ensemble (or the user's own choice).</summary>
    int[] CurrentPrograms() =>
        source == "custom" ? (settings.CustomInstruments is { Length: 5 } c ? c : [19, 19, 19, 19, 19]) : Instruments.GetEnsemble(source).Programs;

    void ApplyInstruments()
    {
        int reverb = source == "custom" ? settings.Reverb : Instruments.GetEnsemble(source).Reverb;
        engine.SetInstruments(CurrentPrograms(), reverb);
    }

    void UpdatePlayControls()
    {
        bool synth = !IsRecording;
        MixButton.Visibility = synth ? Visibility.Visible : Visibility.Collapsed;
        LoopRangeButton.Visibility = synth ? Visibility.Visible : Visibility.Collapsed;
        LoopButton.Visibility = synth ? Visibility.Visible : Visibility.Collapsed;
        CountInButton.Visibility = synth ? Visibility.Visible : Visibility.Collapsed;
        MetronomeButton.Visibility = synth ? Visibility.Visible : Visibility.Collapsed;
        IntroButton.Visibility = synth && vm.HasIntroduction ? Visibility.Visible : Visibility.Collapsed;
        // "Full hymn" is about playing the written music; a recording plays as recorded.
        FullHymnButton.Visibility = synth ? Visibility.Visible : Visibility.Collapsed;
        UpdateTempoText();
    }

    /// <summary>The Instruments flyout: an instrument for each part, its loudness, mute and solo, and the hall reverb.</summary>
    void BuildMixer()
    {
        MixPanel.Children.Clear();
        bool satb = vm.Layout == "satb" && vm.Score != null;
        var parts = satb
            ? new[] { (0, 1, L.T("Soprano")), (1, 2, L.T("Alto")), (2, 4, L.T("Tenor")), (3, 8, L.T("Bass")) }
            : vm.Score != null ? new[] { (0, 1, L.T("Melody")), (4, 16, L.T("Accompaniment")) } : new[] { (0, 0xFF, L.T("Music")) };
        var res = Application.Current.Resources;
        MixPanel.Children.Add(new TextBlock { Text = L.T("Instruments and parts"), Style = (Style)res["SectionHeaderStyle"] });
        MixPanel.Children.Add(new TextBlock { Text = L.T("Choose an instrument for each part. Mute a part, or solo one to hear it alone while you practice."), Style = (Style)res["DescriptionStyle"] });
        var programs = CurrentPrograms();
        foreach (var (channel, bit, name) in parts)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var pick = new ComboBox { ItemsSource = Instruments.All, SelectedItem = Instruments.Get(programs[channel]), HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 480 };
            AutomationProperties.SetName(pick, L.F("{0} instrument", name));
            int ch = channel;
            pick.SelectionChanged += (_, _) =>
            {
                if (pick.SelectedItem is not Instrument inst) return;
                var custom = CurrentPrograms().ToArray();
                custom[ch] = inst.Program;
                if (ch == 0 && !satb && vm.Score == null) custom = [inst.Program, inst.Program, inst.Program, inst.Program, inst.Program];
                settings.CustomInstruments = custom;
                if (source != "custom")
                {
                    settings.Reverb = Instruments.GetEnsemble(source).Reverb;
                    source = "custom"; settings.Instrument = "custom";
                    if (queueMode) listSource = "custom";   // the rest of the list too
                    building = true; SourceBox.SelectedItem = vm.Sources().FirstOrDefault(s => s.Id == "custom"); building = false;
                }
                ApplyInstruments();
                if (!playing) _ = PreviewAsync(ch);
            };
            var vol = new Slider { Minimum = 0, Maximum = 127, Value = engine.PartVolume(ch), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(vol, L.F("{0} volume", name));
            vol.ValueChanged += (_, e) => engine.SetPartVolume(ch, (int)e.NewValue);
            var m = new ToggleButton { Content = L.T("Mute"), Style = (Style)Resources["ToolToggle"], IsChecked = (mute & bit) != 0 };
            var s = new ToggleButton { Content = L.T("Solo"), Style = (Style)Resources["ToolToggle"], IsChecked = (solo & bit) != 0 };
            AutomationProperties.SetName(m, L.F("Mute {0}", name)); AutomationProperties.SetName(s, L.F("Solo {0}", name));
            int b = bit;
            m.Click += (_, _) => { mute = m.IsChecked == true ? mute | b : mute & ~b; engine.Sequencer.Mute = mute; UpdateMixLabel(); };
            s.Click += (_, _) => { solo = s.IsChecked == true ? solo | b : solo & ~b; engine.Sequencer.Solo = solo; UpdateMixLabel(); };
            Grid.SetColumn(pick, 1); Grid.SetColumn(vol, 2); Grid.SetColumn(m, 3); Grid.SetColumn(s, 4);
            row.Children.Add(pick); row.Children.Add(vol); row.Children.Add(m); row.Children.Add(s);
            MixPanel.Children.Add(row);
        }
        var reverbRow = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        reverbRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        reverbRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        reverbRow.Children.Add(new TextBlock { Text = L.T("Hall"), VerticalAlignment = VerticalAlignment.Center });
        var reverb = new Slider { Minimum = 0, Maximum = 127, Value = source == "custom" ? settings.Reverb : Instruments.GetEnsemble(source).Reverb };
        AutomationProperties.SetName(reverb, L.T("Reverb"));
        ToolTipService.SetToolTip(reverb, L.T("From a dry room to a large chapel"));
        reverb.ValueChanged += (_, e) => { settings.Reverb = (int)e.NewValue; engine.SetInstruments(CurrentPrograms(), settings.Reverb); };
        Grid.SetColumn(reverb, 1);
        reverbRow.Children.Add(reverb);
        MixPanel.Children.Add(reverbRow);
        UpdateMixLabel();
    }

    async Task PreviewAsync(int channel)
    {
        try { await engine.EnsureReadyAsync(); engine.Preview(channel, channel switch { 0 => 72, 1 => 67, 2 => 60, 3 => 48, _ => 64 }); }
        catch (Exception ex) { App.Window!.Notify(L.F("The instruments couldn't be loaded: {0}", ex.Message), isError: true); }
    }

    void UpdateMixLabel() => MixButton.Content = solo != 0 ? L.T("Instruments: solo") : mute != 0 ? L.T("Instruments: muted") : L.T("Instruments");

    async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (host == null || vm.Opened == null) return;
        if (playing) { Pause(); return; }
        if (recordingPlaying) { host.Send(new { type = "recording", cmd = "pause" }); return; }
        if (IsRecording) { await PlayRecording(); return; }
        if (paused && engine.Sequencer.CanResume) { engine.Resume(); paused = false; playing = true; SetPlayIcon(true); return; }
        Play(FullHymnButton.IsChecked == true && LoopButton.IsChecked != true ? "full" : "start");
    }

    async void Play(string from)
    {
        var score = vm.PlaybackScore(source == "midi");
        if (score == null) { App.Window!.Notify(L.T("There are no notes to play in this song.")); return; }
        try
        {
            if (!engine.IsReady)
            {
                BusyText.Text = L.T("Getting the instruments ready…");
                Busy.Visibility = Visibility.Visible;
            }
            await engine.EnsureReadyAsync();
        }
        catch (Exception ex)
        {
            App.Window!.Notify(L.F("Sound couldn't start: {0}", ex.Message), isError: true);
            if (queueMode) QueueSkip();
            return;
        }
        finally { Busy.Visibility = Visibility.Collapsed; }
        // No speakers just now (unplugged, or taken by another app): it plays as soon as they're back.
        if (!engine.HasOutput) App.Window!.Notify(L.T("No audio device can be used right now. Check that speakers or headphones are connected and not in use by another app."), isError: true);
        ApplyInstruments();
        var seq = engine.Sequencer;
        seq.Tempo = TempoSlider.Value / 100;
        seq.Mute = mute; seq.Solo = solo;
        seq.Metronome = MetronomeButton.IsChecked == true;
        engine.Volume = (float)(VolumeSlider.Value / 100 * (prelude ? 0.7 : 1));
        bool loop = LoopButton.IsChecked == true;
        var start = from switch { "intro" => PlayFrom.Introduction, "position" => PlayFrom.Position, "full" => PlayFrom.FullHymn, _ => PlayFrom.Start };
        double position = resumeAt;
        int startVerse = 0;
        bool introduction = true;
        if (start == PlayFrom.FullHymn)
        {
            (startVerse, introduction) = StartAtChoice();
            if (seekPos is double sp)
            {
                position = sp; introduction = false;
                // A place in a written-out form belongs to one verse (or the closing part): start from there.
                var chosen = VersesToPlay();
                startVerse = score.StartIndex(sp, chosen, chosen.Count > startVerse ? chosen[startVerse] : 0);
            }
        }
        else if (start == PlayFrom.Start && seekPos is double sp2) { start = PlayFrom.Position; position = sp2; }
        seekPos = null;
        lastFull = start == PlayFrom.FullHymn;
        lastStart = start;
        if (start == PlayFrom.Start) host?.Send(new { type = "stop" });
        engine.Play(score, start, position, loop,
            loop && loopFrom != null ? loopFrom - 1 : null, loop && loopTo != null ? loopTo - 1 : null,
            CountInButton.IsChecked == true && start != PlayFrom.Position && position <= 0,
            start == PlayFrom.FullHymn ? VersesToPlay() : null, startVerse, introduction);
        paused = false;
        resumeAt = 0;
        playing = true;
        SetPlayIcon(true);
    }

    void Pause()
    {
        engine.Pause();
        playing = false;
        paused = true;
        SetPlayIcon(false);
    }

    (int m, double o) lastSung = (-1, -1);

    void OnNoteStarted(int measure, double offset) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!playing) return;
        host?.Send(new { type = "cursor", m = measure, o = offset });
        // Follow along: the presenter highlights the syllable sung here (once per moment, though every part's notes start).
        // (An attached MIDI file is laid out in its own bars, not the written measures: it can't be followed.)
        if (!presenter.IsOpen || !settings.PresenterFollow || source == "midi" || lastSung == (measure, offset)) return;
        lastSung = (measure, offset);
        int verse = SungVerse();
        var numbers = vm.Score?.Written.LyricNumbers;
        string? n = verse >= 0 && numbers != null && verse < numbers.Count ? numbers[verse] : verse == 0 ? "1" : null;
        presenter.Set(new { type = "sing", m = measure, o = offset, v = n == null ? -1 : verse, n });
    });

    PlayFrom lastStart;   // how the music now playing began

    /// <summary>The verse being sung, or -1: none in the introduction (played on its own or in the full
    /// hymn) or a prelude, which is only listened to.</summary>
    int SungVerse()
    {
        if (prelude || lastStart == PlayFrom.Introduction) return -1;
        if (lastFull) return lastSection;
        return vm.Prefs.Verses is { Length: > 0 } v ? v[0] : 0;
    }

    void ClearSung()
    {
        lastSung = (-1, -1);
        presenter.Set(new { type = "sing", v = -1 });   // no syllable is being sung
    }

    void OnEnded() => DispatcherQueue.TryEnqueue(() =>
    {
        playing = false; paused = false; resumeAt = 0;
        SetPlayIcon(recordingPlaying);
        host?.Send(new { type = "stop" });
        ClearSung();
        EndSections();
        AfterSong();
    });

    int recPlayId;   // which play of a recording the viewer's reports are about

    /// <summary>Development builds: what the page did, in viewer.log, for following a list as it plays.</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    void Trace(string what)
    {
        try { File.AppendAllText(Path.Combine(env.LocalFolder, "viewer.log"), $"{DateTime.Now:HH:mm:ss.fff} [page] {what} (song {vm.Song?.Number}, queue {queueMode}, playing {playing}, rec {recordingPlaying}, opening {opening}){Environment.NewLine}"); } catch { }
    }

    async Task PlayRecording()
    {
        int token = openToken;
        try
        {
            BusyText.Text = L.T("Getting the recording…");
            Busy.Visibility = Visibility.Visible;
            string url = await vm.RecordingUrlAsync(source);
            if (token != openToken) return;   // another song opened while this one's recording was fetched
            Trace("PlayRecording " + (recPlayId + 1));
            host!.Send(new { type = "recording", cmd = "play", id = ++recPlayId, url, tempo = TempoSlider.Value / 100, volume = VolumeSlider.Value / 100 });
        }
        catch (Exception ex)
        {
            if (token != openToken) return;
            App.Window!.Notify(ex.Message, isError: true);
            if (queueMode) QueueSkip();
        }
        finally { if (token == openToken) Busy.Visibility = Visibility.Collapsed; }
    }

    // ---------------------------------------------------------------- recording position
    bool recPosFromViewer;
    DateTime lastRecSeek;

    /// <summary>The viewer reports where the recording is; the seek bar follows (unless the user is moving it).</summary>
    void ShowRecordingPosition(double t, double d)
    {
        if (opening || !double.IsFinite(d) || !double.IsFinite(t) || d <= 0 || !IsRecording) return;
        t = Math.Max(0, t);
        media.Timeline(t, d);
        RecBar.Visibility = Visibility.Visible;
        RecTotal.Text = FormatTime(d);
        if ((DateTime.UtcNow - lastRecSeek).TotalMilliseconds < 700) return;   // let a drag finish
        recPosFromViewer = true;
        RecSeek.Maximum = d;
        RecSeek.Value = Math.Min(d, t);
        recPosFromViewer = false;
        RecTime.Text = FormatTime(t);
    }

    void RecSeek_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (recPosFromViewer || host == null) return;
        lastRecSeek = DateTime.UtcNow;
        RecTime.Text = FormatTime(e.NewValue);
        host.Send(new { type = "recording", cmd = "seek", t = e.NewValue });
    }

    void RecBack_Click(object sender, RoutedEventArgs e) => host?.Send(new { type = "recording", cmd = "skip", dt = -10 });
    void RecForward_Click(object sender, RoutedEventArgs e) => host?.Send(new { type = "recording", cmd = "skip", dt = 10 });

    static string FormatTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    void Stop_Click(object sender, RoutedEventArgs e) { prelude = false; StopAll(); }

    void StopAll()
    {
        engine.Stop();
        host?.Send(new { type = "stop" });
        host?.Send(new { type = "recording", cmd = "stop" });
        recPlayId++;   // whatever the stopped recording still reports is about a play that's over
        ClearSung();
        playing = recordingPlaying = false;
        paused = false;
        resumeAt = 0;
        SetPlayIcon(false);
        EndSections();
    }

    void Intro_Click(object sender, RoutedEventArgs e)
    {
        if (!vm.HasIntroduction) return;
        StopAll();
        Play("intro");
    }

    /// <summary>What's playing, in the Windows media overlay (and lock screen) and the taskbar preview's buttons.</summary>
    void ShowInWindows(bool isPlaying)
    {
        if (vm.Song == null || !isLoaded) return;
        // In a list or setlist, its songs; else the songs either side in the book (see MoveSong).
        bool canPrevious = queueMode || (vm.Setlist != null ? vm.Neighbor(-1) != null : BookPlace(-1) != null);
        bool canNext = queueMode ? queue.HasNext : vm.Setlist != null ? vm.Neighbor(1) != null : BookPlace(1) != null;
        string detail = queueMode ? L.F("{0} · {1} of {2}", queue.Name, queue.Index + 1, queue.Items.Count) : vm.CitationText;
        media.Show(isPlaying, vm.Title, detail, canPrevious, canNext);
        taskbarButtons.Update(true, isPlaying, canPrevious, canNext);
    }

    void SetPlayIcon(bool isPlaying)
    {
        PlayIcon.Glyph = isPlaying ? "\uE769" : "\uE768";
        ShowInWindows(isPlaying);
        KeepAwake.Set("playing", isPlaying);
        ToolTipService.SetToolTip(PlayButton, isPlaying ? L.T("Pause (Space)") : L.T("Play (Space)"));
        AutomationProperties.SetName(PlayButton, isPlaying ? L.T("Pause") : L.T("Play"));
    }

    void Tempo_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (building || vm.Opened == null) return;
        vm.Prefs.TempoPercent = (int)e.NewValue;
        vm.SavePrefs();
        UpdateTempoText();
        UpdateReset();
        engine.Sequencer.Tempo = e.NewValue / 100;
        if (recordingPlaying) host?.Send(new { type = "recording", cmd = "rate", tempo = e.NewValue / 100 });
    }

    void UpdateTempoText()
    {
        double bpm = vm.WrittenBpm;
        double pct = TempoSlider.Value;
        if (IsRecording || bpm == 0) TempoText.Text = $"{pct:0}%";
        else if (Math.Abs(pct - 100) < 0.5) TempoText.Text = $"♩ = {Math.Round(bpm)}";
        else TempoText.Text = L.F("♩ = {0} (written {1})", Math.Round(bpm * pct / 100), Math.Round(bpm));
        ToolTipService.SetToolTip(TempoSlider, L.F("{0:0}% of the written tempo", pct));
    }

    void Volume_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (TempoText == null) return;
        settings.Volume = e.NewValue / 100;
        engine.Volume = (float)(e.NewValue / 100);
    }

    void Loop_Click(object sender, RoutedEventArgs e)
    {
        LoopText.Text = LoopButton.IsChecked == true && loopFrom != null ? L.F("Repeat {0}–{1}", loopFrom, loopTo) : L.T("Repeat");
        if (playing) { StopAll(); Play("start"); }
    }

    void LoopRange_Click(object sender, RoutedEventArgs e)
    {
        int a = (int)(double.IsNaN(LoopFrom.Value) ? 1 : LoopFrom.Value), b = (int)(double.IsNaN(LoopTo.Value) ? a : LoopTo.Value);
        if (b < a) (a, b) = (b, a);
        loopFrom = a; loopTo = b;
        LoopButton.IsChecked = true;
        Loop_Click(sender, e);
        LoopRangeButton.Flyout.Hide();
    }

    void LoopWhole_Click(object sender, RoutedEventArgs e)
    {
        loopFrom = loopTo = null;
        LoopButton.IsChecked = true;
        Loop_Click(sender, e);
        LoopRangeButton.Flyout.Hide();
    }

    void CountIn_Click(object sender, RoutedEventArgs e) { settings.CountIn = CountInButton.IsChecked == true; }
    void Metronome_Click(object sender, RoutedEventArgs e) { settings.Metronome = MetronomeButton.IsChecked == true; engine.Sequencer.Metronome = settings.Metronome; }

    // ---------------------------------------------------------------- full hymn (introduction, then every verse)
    /// <summary>The verses the full hymn plays: the ones chosen, or all of them.</summary>
    IReadOnlyList<int> VersesToPlay() =>
        vm.Prefs.Verses is { Length: > 0 } v ? v : Enumerable.Range(0, Math.Max(1, vm.VerseCount)).ToArray();

    void UpdateFullHymnText()
    {
        int n = VersesToPlay().Count;
        string verses = L.P(n, "{0} verse|{0} verses");
        FullHymnText.Text = vm.HasIntroduction && WithIntroduction ? L.F("Introduction + {0}", verses) : L.F("Full hymn: {0}", verses);
    }

    /// <summary>Whether the full hymn starts with the hymnbook's introduction: this song's choice, else the setting.</summary>
    bool WithIntroduction => vm.Prefs.Introduction ?? settings.PlayIntroduction;

    void SetWithIntroduction(bool on)
    {
        vm.Prefs.Introduction = on;
        vm.SavePrefs();
        UpdateFullHymnText();
        BuildStartAt();
        // Playing the full hymn: start it again the new way, so what's heard matches what the bar shows.
        if (playing && lastFull) { seekPos = null; StopAll(); Play("full"); }
    }

    void FullHymn_Click(object sender, RoutedEventArgs e)
    {
        settings.PlayFullHymn = FullHymnButton.IsChecked == true;
        BuildStartAt();
        if (playing) { StopAll(); Play(settings.PlayFullHymn ? "full" : "start"); }
    }

    bool sectionsShowing;
    int lastSection = -1;   // the verse being played in the full hymn (-1: the introduction, or not playing)

    /// <summary>The verses the presenter shows: those chosen, or with "One verse at a time", one of them.</summary>
    int[] PresenterVerses(IReadOnlyList<int>? sel)
    {
        var s = sel?.ToArray() ?? [];
        if (!settings.PresenterOneVerse || vm.VerseCount < 2 || s.Length == 1) return s;
        return [s.Length > 0 ? s[0] : 0];
    }

    /// <summary>A new section began: say which, and turn the presenter (and the words view) to that verse.</summary>
    void OnSection(int section) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!playing) return;
        if (prelude) { SectionText.Text = L.F("Prelude · {0} of {1}", vm.SetlistIndex + 1, vm.Setlist?.Items.Count); return; }
        var verses = VersesToPlay();
        if (section < 0) SectionText.Text = L.T("Introduction");
        else if (vm.VerseCount > 1) SectionText.Text = L.F("Verse {0} of {1}", section + 1, vm.VerseCount);
        else SectionText.Text = "";
        lastSection = section;
        if (vm.VerseCount < 2 || FullHymnButton.IsChecked != true) return;
        if (section < 0)
        {
            // The introduction: one verse at a time shows the verse about to be sung.
            if (!settings.PresenterOneVerse || verses.Count == 0) return;
            sectionsShowing = true;
            presenter.Set(new { type = "set", verseSel = new[] { verses[Math.Clamp(StartAtChoice().verse, 0, verses.Count - 1)] } });
            return;
        }
        sectionsShowing = true;
        presenter.Set(new { type = "set", verseSel = new[] { section } });
        if (vm.Prefs.View == "words") host?.Send(new { type = "set", verseSel = new[] { section } });
    });

    /// <summary>After playing, the words views show the chosen verses again.</summary>
    void EndSections()
    {
        SectionText.Text = "";
        lastSection = -1;
        if (!sectionsShowing) return;
        sectionsShowing = false;
        var sel = vm.Prefs.Verses ?? [];
        presenter.Set(new { type = "set", verseSel = PresenterVerses(sel) });
        if (vm.Prefs.View == "words") host?.Send(new { type = "set", verseSel = sel });
    }
    // ---------------------------------------------------------------- start anywhere
    /// <summary>One menu for how the full hymn begins: whether the hymnbook's introduction comes first (this
    /// song's choice), then where to start, the introduction or any verse being played.</summary>
    void BuildStartAt()
    {
        var items = new List<string>();
        if (vm.HasIntroduction && WithIntroduction) items.Add(L.T("Introduction"));
        foreach (int v in VersesToPlay()) items.Add(vm.VerseCount > 1 ? L.F("Verse {0}", v + 1) : L.T("Beginning"));
        startAtIndex = 0;
        StartAtMenu.Items.Clear();
        if (vm.HasIntroduction)
        {
            var intro = new ToggleMenuFlyoutItem { Text = L.T("With introduction"), IsChecked = WithIntroduction };
            ToolTipService.SetToolTip(intro, L.T("Play the hymnbook's introduction before the verses (remembered for this song)"));
            intro.Click += (_, _) => SetWithIntroduction(intro.IsChecked);
            StartAtMenu.Items.Add(intro);
            if (items.Count > 1) StartAtMenu.Items.Add(new MenuFlyoutSeparator());
        }
        if (items.Count > 1)
            for (int i = 0; i < items.Count; i++)
            {
                int index = i;
                var item = new RadioMenuFlyoutItem { Text = items[i], GroupName = "startat", IsChecked = i == 0 };
                item.Click += (_, _) => ChooseStart(index, items[index]);
                StartAtMenu.Items.Add(item);
            }
        StartAtText.Text = items.Count > 0 ? items[0] : "";
        // For the full hymn, and for every song of a list being played (each plays in full).
        StartAtButton.Visibility = (FullHymnButton.IsChecked == true || queueMode) && !IsRecording && StartAtMenu.Items.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    int startAtIndex;

    (int verse, bool introduction) StartAtChoice()
    {
        int i = startAtIndex;
        if (!vm.HasIntroduction || !WithIntroduction) return (i, false);
        return i == 0 ? (0, true) : (i - 1, false);
    }

    void ChooseStart(int index, string text)
    {
        startAtIndex = index;
        StartAtText.Text = text;
        seekPos = null;
        if (playing && lastFull) { StopAll(); Play("full"); }
    }

    /// <summary>A measure was clicked: play from there (now if playing, otherwise when Play is pressed).</summary>
    void Seek(int measure)
    {
        var score = vm.PlaybackScore(source == "midi");
        if (score == null || IsRecording) return;
        var verses = VersesToPlay().ToList();
        // In a written-out form a measure comes round in several verses: the one in the verse playing (or
        // the verse chosen to start from), else the first verse being played that has it.
        int current = playing && lastFull ? engine.Sequencer.Section : (StartAtChoice().verse is var sv && sv < verses.Count ? verses[sv] : 0);
        var pm = score.Occurrence(measure, current);
        if (pm == null) return;
        if (playing)
        {
            bool loop = LoopButton.IsChecked == true;
            if (lastFull)
            {
                int idx = score.StartIndex(pm.Start, verses, current);
                engine.Play(score, PlayFrom.FullHymn, pm.Start, false, null, null, false, verses, idx, false);
            }
            else { lastStart = PlayFrom.Position; engine.Play(score, PlayFrom.Position, pm.Start, loop, null, null, false); }
            return;
        }
        paused = false;
        seekPos = pm.Start;
        SectionText.Text = L.F("From measure {0}", measure + 1);
    }

    // ---------------------------------------------------------------- save as audio
    void SaveAudio_Click(object sender, RoutedEventArgs e) => SaveAudio(null, null);

    /// <summary>Practice tracks: one part loud and in the middle, the others soft to the sides.</summary>
    void BuildPracticeTracks()
    {
        PracticeTrackItem.Items.Clear();
        bool satb = vm.Layout == "satb" && vm.Score != null;
        var parts = satb ? new[] { (0, L.T("Soprano")), (1, L.T("Alto")), (2, L.T("Tenor")), (3, L.T("Bass")) } : new[] { (0, L.T("Melody")) };
        foreach (var (ch, name) in parts)
        {
            var item = new MenuFlyoutItem { Text = name + "…" };
            item.Click += (_, _) => SaveAudio(ch, name);
            PracticeTrackItem.Items.Add(item);
        }
        PracticeTrackItem.Visibility = vm.PlaybackScore(source == "midi") != null ? Visibility.Visible : Visibility.Collapsed;
    }

    async void SaveAudio(int? emphasis, string? partName)
    {
        var score = vm.PlaybackScore(source == "midi");
        if (score == null) { App.Window!.Notify(L.T("This song has no music to record.")); return; }
        bool full = FullHymnButton.IsChecked == true;
        string fileName = vm.FileBaseName;
        if (partName != null) fileName = L.F("{0} ({1} practice)", fileName, partName.ToLowerInvariant());
        if (full) fileName = vm.HasIntroduction && WithIntroduction ? L.F("{0} (introduction and verses)", fileName) : L.F("{0} (all verses)", fileName);
        var path = await shell.PickSaveFileAsync(fileName, L.T("WAV audio"), ".wav", Windows.Storage.Pickers.PickerLocationId.MusicLibrary);
        if (path == null) return;
        string ensemble = IsRecording ? settings.Instrument : source;
        int[] programs = ensemble == "custom" ? (settings.CustomInstruments is { Length: 5 } c ? c : [19, 19, 19, 19, 19]) : Instruments.GetEnsemble(ensemble).Programs;
        int reverb = ensemble == "custom" ? settings.Reverb : Instruments.GetEnsemble(ensemble).Reverb;
        Busy.Visibility = Visibility.Visible;
        BusyText.Text = L.T("Recording the accompaniment…");
        try
        {
            await AudioExport.RenderWavAsync(engine.BankPath, score,
                new AudioExport.Options(programs, reverb, TempoSlider.Value / 100, mute, solo, full ? PlayFrom.FullHymn : PlayFrom.Start, full ? VersesToPlay() : null, emphasis, Introduction: WithIntroduction),
                path, new Progress<double>(p => BusyText.Text = L.F("Recording the accompaniment… {0:P0}", p)));
            App.Window!.Notify(L.F("Saved {0}. It plays on any phone, speaker or computer.", Path.GetFileName(path)));
        }
        catch (Exception ex) { App.Window!.Notify(L.F("The recording couldn't be saved: {0}", ex.Message), isError: true); }
        finally { Busy.Visibility = Visibility.Collapsed; }
    }
    // ---------------------------------------------------------------- media keys, setlists and prelude
    void OnMediaKey(string key) => DispatcherQueue.TryEnqueue(() =>
    {
        switch (key)
        {
            case "play": if (!playing && !recordingPlaying) Play_Click(this, new RoutedEventArgs()); break;
            case "pause": if (playing) Pause(); else if (recordingPlaying) host?.Send(new { type = "recording", cmd = "pause" }); break;
            case "next": MoveSong(1); break;
            case "previous": MoveSong(-1); break;
            case "stop": prelude = false; StopAll(); break;
        }
    });

    // ---------------------------------------------------------------- playing a list
    /// <summary>The list's strip in the header: where we are in it, shuffle, repeat, what's next.</summary>
    void UpdateQueueBar()
    {
        if (!queueMode) return;
        SetlistBar.Visibility = Visibility.Visible;
        QueueTools.Visibility = Visibility.Visible;
        SetlistRole.Text = L.F("Playing: {0}", queue.Name);
        SetlistPos.Text = L.F("{0} of {1}", queue.Index + 1, queue.Items.Count);
        PrevSongButton.IsEnabled = true;                      // at the first song: from the beginning again
        NextSongButton.IsEnabled = queue.HasNext;
        ToolTipService.SetToolTip(PrevSongButton, L.T("Previous song (Ctrl+Left)"));
        ToolTipService.SetToolTip(NextSongButton, L.T("Next song (Ctrl+Right)"));
        ShuffleButton.IsChecked = queue.Shuffle;
        RepeatButton.IsChecked = queue.Repeat != QueueRepeat.Off;
        RepeatIcon.Glyph = queue.Repeat == QueueRepeat.One ? "" : "";
        string repeat = queue.Repeat switch { QueueRepeat.All => L.T("Repeat: the whole list"), QueueRepeat.One => L.T("Repeat: this song"), _ => L.T("Repeat: off") };
        ToolTipService.SetToolTip(RepeatButton, repeat);
        AutomationProperties.SetName(RepeatButton, repeat);
    }

    /// <summary>Plays the song just opened from the list: through, with its chosen verses (or its recording).
    /// A song with nothing to play is skipped, unless nothing in the list can be played.</summary>
    void StartQueueSong()
    {
        songStarted = DateTime.Now;
        if (vm.PlaybackScore(source == "midi") == null && !IsRecording) { QueueSkip(); return; }
        queue.Skipped = 0;
        if (IsRecording) _ = PlayRecording();
        else Play("full");
    }

    /// <summary>A song that can't be played (nothing to play, or it failed): on to the next one the way the list
    /// was moving, unless nothing in the whole list can be played.</summary>
    void QueueSkip()
    {
        Trace("QueueSkip");
        if (!queueMode) return;
        if (++queue.Skipped >= queue.Items.Count)
        {
            EndList(L.T("Nothing in this list can be played."));
            return;
        }
        QueueAdvance(finished: false, delayMs: 0, back: queueDirection < 0);
    }

    /// <summary>The list is over: say so, and show the setlist strip again if the song is from one.</summary>
    void EndList(string message)
    {
        queue.Stop(); queueMode = false; queue.Skipped = 0;
        listSource = null;
        Fill();
        ShowInWindows(false);
        App.Window!.Notify(message);
    }

    /// <summary>After a song ends (or is skipped): the next one opens and plays, or the list ends. Nothing
    /// happens if, meanwhile, another song was opened, the page was left, or something is playing again.</summary>
    async void QueueAdvance(bool finished, int delayMs = 1200, bool back = false)
    {
        int token = openToken;
        if (delayMs > 0) await Task.Delay(delayMs);   // a moment between songs
        Trace($"QueueAdvance finished={finished} back={back} stale={token != openToken}");
        if (token != openToken || !queueMode || !isLoaded || playing || recordingPlaying) return;
        var item = back ? queue.Previous() : queue.Next(finished);
        // Going back from the first song (not repeating), there's nothing before it: go forward instead.
        if (back && item != null && queue.Index == 0 && queue.Repeat == QueueRepeat.Off && item.Id == vm.Song?.Id)
        {
            queueDirection = 1;
            item = queue.Next(false);
        }
        if (item == null) { EndList(L.T("The list has finished.")); return; }
        App.Window!.OpenQueued(item);
    }

    /// <summary>Next / previous (media keys, the Windows media controls, the taskbar preview): the next song in
    /// the list or setlist; for a song opened on its own, the next in its book, as a music player goes through
    /// an album, carrying on from there. (← → on the page still step through the verses.)</summary>
    void MoveSong(int delta)
    {
        Trace($"MoveSong {delta}");
        if (queueMode) { if (delta > 0) QueueNext(); else QueuePrevious(); return; }
        // From the song being opened, not the one still showing, so quick presses each move one song.
        if (vm.Setlist is { } list && current is { SetlistId: > 0 } at && at.SetlistId == list.Id)
        {
            int n = at.Index + delta;
            if (n >= 0 && n < list.Items.Count) Open(new SongNav(list.Items[n].SongId, list.Id, n));
            return;
        }
        if (BookPlace(delta) is not var (ids, i)) return;
        // Nothing playing: just open it. Playing: carry on through the book with it.
        if (!playing && !recordingPlaying) { App.Window!.OpenSong(ids[i + delta]); return; }
        listSource = source;
        queue.Start(ids.ToList(), vm.CollectionTitle, i);
        queueMode = true;
        queueDirection = delta;
        queue.Skipped = 0;
        if ((delta > 0 ? queue.Next(finished: false) : queue.Previous()) is { } item) App.Window!.OpenQueued(item);
    }

    List<string>? bookIds;

    /// <summary>The songs of the book of the song being opened (or open) and its place in it, if there is a
    /// song that way.</summary>
    (List<string> ids, int index)? BookPlace(int delta)
    {
        if (current?.Id is not { } id) return null;
        if (bookIds == null || !bookIds.Contains(id))
        {
            if (db.GetSong(id) is not { } song) return null;
            bookIds = db.GetSongs(song.Collection).Select(s => s.Id).ToList();
        }
        int i = bookIds.IndexOf(id);
        return i < 0 || i + delta < 0 || i + delta >= bookIds.Count ? null : (bookIds, i);
    }

    void QueueNext()
    {
        Trace("QueueNext");
        queueDirection = 1; queue.Skipped = 0;
        if (queue.Next(finished: false) is { } item) App.Window!.OpenQueued(item);
    }

    /// <summary>As a music player does: a few seconds into a song, back to its start; else the song before.</summary>
    void QueuePrevious()
    {
        queue.Skipped = 0;
        // (While the next song is still opening, back means back.)
        if (!opening && (DateTime.Now - songStarted).TotalSeconds > 3)
        {
            StopAll();
            StartQueueSong();
            return;
        }
        queueDirection = -1;
        if (queue.Previous() is { } item) App.Window!.OpenQueued(item);
    }

    void Shuffle_Click(object sender, RoutedEventArgs e) { queue.SetShuffle(ShuffleButton.IsChecked == true); UpdateQueueBar(); ShowInWindows(playing || recordingPlaying); }
    void Repeat_Click(object sender, RoutedEventArgs e) { queue.CycleRepeat(); UpdateQueueBar(); ShowInWindows(playing || recordingPlaying); }

    void StopList_Click(object sender, RoutedEventArgs e)
    {
        queue.Stop(); queueMode = false;
        StopAll();
        SetlistBar.Visibility = vm.Setlist != null ? Visibility.Visible : Visibility.Collapsed;
        Fill();
    }

    /// <summary>The list from here on (and the songs before, for going back), to jump to any of them.</summary>
    void UpNext_Opening(object sender, object e)
    {
        UpNextMenu.Items.Clear();
        int from = Math.Max(0, queue.Index - 3), to = Math.Min(queue.Items.Count, queue.Index + 30);
        for (int i = from; i < to; i++)
        {
            int at = i;
            var song = db.GetSong(queue.Items[i]);
            var item = new ToggleMenuFlyoutItem { Text = $"{i + 1}. {song?.Title ?? queue.Items[i]}", IsChecked = i == queue.Index };
            item.Click += (_, _) => { queueDirection = 1; queue.Skipped = 0; if (queue.JumpTo(at) is { } q) App.Window!.OpenQueued(q); };
            UpNextMenu.Items.Add(item);
        }
    }

    /// <summary>A hymn finished. In a list being played, the next one plays; in a prelude the next one plays
    /// by itself (around the list); in a setlist the next song is opened and ready for when it's needed.</summary>
    async void AfterSong(bool recording = false)
    {
        // In a list, only a whole song played through moves on (not the introduction played on its own).
        if (queueMode) { if (recording || lastFull) { queueDirection = 1; QueueAdvance(finished: true); } return; }
        if (vm.Setlist is not { } list || list.Items.Count == 0) return;
        var nav = current;
        if (prelude)
        {
            int next = (vm.SetlistIndex + 1) % list.Items.Count;
            await Task.Delay(3000);
            if (!prelude || current != nav) return;
            App.Window!.OpenSong(list.Items[next].SongId, list.Id, next, prelude: true);
            return;
        }
        if (vm.Neighbor(1) is not { } n) return;
        await Task.Delay(1500);
        if (playing || current != nav) return;
        var song = db.GetSong(n.Id);
        Open(n);
        App.Window!.Notify(L.F("Ready: {0} — {1}. Press Play when it's time.", ProgramRoles.Name(list.Items[n.Index].Role, list.Items[n.Index].Label), song?.Title));
    }

    /// <summary>Prelude: each hymn once through, softly, then the next.</summary>
    void StartPrelude()
    {
        if (vm.PlaybackScore(source == "midi") == null && !IsRecording)
        {
            // Nothing to play here: go on to the next, unless nothing in the whole list can be played.
            if (++preludeSkipped >= vm.Setlist!.Items.Count)
            {
                prelude = false; preludeSkipped = 0;
                App.Window!.Notify(L.T("Nothing in this list can be played, so the prelude stopped."));
                return;
            }
            AfterSong();
            return;
        }
        preludeSkipped = 0;
        if (IsRecording) _ = PlayRecording(); else Play("start");
        SectionText.Text = L.F("Prelude · {0} of {1}", vm.SetlistIndex + 1, vm.Setlist!.Items.Count);
    }
    // ---------------------------------------------------------------- back to the original
    void UpdateReset()
    {
        var changes = vm.Changes();
        ResetButton.IsEnabled = changes.Count > 0;
        ToolTipService.SetToolTip(ResetButton, changes.Count == 0
            ? L.T("This is the song as written")
            : vm.WrittenBpm > 0
                ? L.F("Back to the song as written ({0}): {1}, ♩ = {2}", string.Join(", ", changes), vm.WrittenKeyName, Math.Round(vm.WrittenBpm))
                : L.F("Back to the song as written ({0}): {1}", string.Join(", ", changes), vm.WrittenKeyName));
    }

    async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (vm.Opened == null) return;
        StopAll();
        vm.ResetToOriginal();
        mute = solo = 0;
        engine.Sequencer.Mute = engine.Sequencer.Solo = 0;
        vm.SavePrefs();
        await vm.RebuildAsync();
        building = true;
        TempoSlider.Value = 100;
        FitButton.IsChecked = true;
        building = false;
        BuildVerseButtons();
        BuildKeyMenu();
        BuildPartsMenu();
        BuildMixer();
        UpdateTempoText();
        SendLoad();
        PushToPresenter();
        SubtitleText.Text = vm.Subtitle;
        UpdateReset();
        App.Window!.Notify(vm.WrittenBpm > 0
            ? L.F("Back to the song as written: {0}, ♩ = {1}.", vm.WrittenKeyName, Math.Round(vm.WrittenBpm))
            : L.F("Back to the song as written: {0}.", vm.WrittenKeyName));
    }
    // ---------------------------------------------------------------- pen
    void Pen_Click(object sender, RoutedEventArgs e) => SetPen(PenButton.IsChecked == true);

    void SetPen(bool on)
    {
        PenTools.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on && PenToolChoice.SelectedIndex < 0) PenToolChoice.SelectedIndex = 0;
        host?.Send(new { type = "ink", on });
    }

    void PenTool_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if ((PenToolChoice.SelectedItem as RadioButton)?.Tag is not string tag) return;
        if (tag.StartsWith("pen:")) host?.Send(new { type = "ink", tool = "pen", color = tag[4..] });
        else host?.Send(new { type = "ink", tool = tag });
    }

    void PenUndo_Click(object sender, RoutedEventArgs e) => host?.Send(new { type = "ink", undo = true });

    async void PenClear_Click(object sender, RoutedEventArgs e)
    {
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = L.T("Clear all pen marks?"), Content = L.T("Pen marks on this song in this layout are deleted."),
            PrimaryButtonText = L.T("Clear"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Close,
        };
        if (await d.ShowAsync() == ContentDialogResult.Primary) host?.Send(new { type = "ink", clear = true });
    }

    // ---------------------------------------------------------------- presenter
    async void Present_Click(object sender, RoutedEventArgs e)
    {
        if (presenter.IsOpen) { presenter.Close(); return; }
        await presenter.OpenAsync();
        PushToPresenter();
    }

    void Black_Click(object sender, RoutedEventArgs e) => presenter.SetBlack(BlackButton.IsChecked == true);

    // ---------------------------------------------------------------- header actions
    void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (vm.Song == null) return;
        bool on = FavoriteButton.IsChecked == true;
        db.SetFavorite(vm.Song.Id, on);
        FavoriteIcon.Glyph = on ? "" : "";
    }

    async void Notes_Click(object sender, RoutedEventArgs e)
    {
        if (vm.Song == null) return;
        var (text, rating) = db.GetNote(vm.Song.Id);
        var notes = new TextBox { Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 140, Header = L.T("Notes"), PlaceholderText = L.T("Tempo, registration, who's singing…") };
        var stars = new RatingControl { Value = rating == 0 ? -1 : rating, IsClearEnabled = true, HorizontalAlignment = HorizontalAlignment.Left, Caption = "" };
        var tags = new TextBox { Text = string.Join(", ", db.GetUserTags(vm.Song.Id)), Header = L.T("Your tags (separate with commas)"), PlaceholderText = L.T("Easter, ward choir") };
        var panel = new StackPanel { Spacing = 12, MinWidth = 380 };
        panel.Children.Add(new TextBlock { Text = L.T("Rating"), Style = (Style)Application.Current.Resources["DescriptionStyle"] });
        panel.Children.Add(stars); panel.Children.Add(notes); panel.Children.Add(tags);
        var d = new ContentDialog { XamlRoot = XamlRoot, Title = vm.Title, Content = panel, PrimaryButtonText = L.T("Save"), CloseButtonText = L.T("Cancel"), DefaultButton = ContentDialogButton.Primary };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        db.SetNote(vm.Song.Id, notes.Text, stars.Value < 0 ? 0 : (int)stars.Value);
        db.SetUserTags(vm.Song.Id, tags.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Fill();
    }

    void PrevSong_Click(object sender, RoutedEventArgs e) => MoveSong(-1);
    void NextSong_Click(object sender, RoutedEventArgs e) => MoveSong(1);

    // ---------------------------------------------------------------- share, save, print
    async Task<byte[]?> Picture()
    {
        if (host == null) return null;
        if (vm.Prefs.View == "pdf") { App.Window!.Notify(L.T("Switch to Music or Words to make a picture.")); return null; }
        try { return await host.ExportPngAsync(2); }
        catch (Exception ex) { App.Window!.Notify(L.F("The picture couldn't be made: {0}", ex.Message), isError: true); return null; }
    }

    async void SharePicture_Click(object sender, RoutedEventArgs e)
    {
        if (await Picture() is { } png) await shell.ShareFileAsync(vm.FileBaseName + ".png", png, vm.Title, vm.CitationText, image: true);
    }

    void ShareLink_Click(object sender, RoutedEventArgs e)
    {
        if (vm.Opened?.Url is { } url) shell.ShareLink(vm.Title, new Uri(url), $"{vm.CitationText}\n{url}");
    }

    async void CopyPicture_Click(object sender, RoutedEventArgs e)
    {
        if (await Picture() is { } png) { await shell.CopyImageAsync(png); App.Window!.Notify(L.T("Picture copied. Paste it into a message, document or slide.")); }
    }

    void CopyWords_Click(object sender, RoutedEventArgs e) { WindowsShell.CopyText(vm.WordsText); App.Window!.Notify(L.T("Words copied.")); }
    void CopyCitation_Click(object sender, RoutedEventArgs e) { WindowsShell.CopyText(vm.CitationText); App.Window!.Notify(L.F("Citation copied: {0}", vm.CitationText)); }

    async void SavePicture_Click(object sender, RoutedEventArgs e)
    {
        if (await Picture() is not { } png) return;
        var path = await shell.PickSaveFileAsync(vm.FileBaseName, L.T("PNG picture"), ".png", Windows.Storage.Pickers.PickerLocationId.PicturesLibrary);
        if (path == null) return;
        await File.WriteAllBytesAsync(path, png);
        App.Window!.Notify(L.F("Saved {0}", Path.GetFileName(path)));
    }

    void SavePdf_Click(object sender, RoutedEventArgs e) => ShowPrintDialog(pdf: true);
    void Print_Click(object sender, RoutedEventArgs e) => ShowPrintDialog(pdf: false);

    ViewerHost? printHost;
    Task? printReady;

    /// <summary>Print or save as PDF what's on screen (key, verses, parts) at a chosen size, laid out for paper.</summary>
    async void ShowPrintDialog(bool pdf)
    {
        if (vm.Opened == null) return;
        // Words print as words, even for a song whose music is only a printed page.
        bool wordsOnly = vm.Score == null;
        if (vm.Prefs.View == "pdf" || wordsOnly && vm.Prefs.View != "words")
        {
            // The Church's printed page: print it from the PDF reader, or save a copy.
            if (vm.Opened.PdfPath == null) { App.Window!.Notify(L.T("This song has no music to print.")); return; }
            if (pdf)
            {
                var copyTo = await shell.PickSaveFileAsync(vm.FileBaseName, L.T("PDF document"), ".pdf");
                if (copyTo != null) { File.Copy(vm.Opened.PdfPath, copyTo, overwrite: true); App.Window!.Notify(L.F("Saved {0}", Path.GetFileName(copyTo))); }
            }
            else await Launcher.LaunchFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(vm.Opened.PdfPath));
            return;
        }

        var res = Application.Current.Resources;
        var panel = new StackPanel { Spacing = 14, MinWidth = 420 };
        string verses = vm.Prefs.Verses is { Length: > 0 } v ? L.F("Verses {0}", string.Join(", ", v.Select(i => i + 1))) : (vm.VerseCount > 1 ? L.T("All verses") : "");
        panel.Children.Add(new TextBlock
        {
            Text = L.F("{0}. Change the key or verses on the song page first if you need to.", string.Join("  ·  ", new[] { vm.Score?.Info.KeyName ?? "", verses }.Where(s => s.Length > 0))),
            Style = (Style)res["DescriptionStyle"],
        });
        var what = new RadioButtons { Header = L.T("Print"), MaxColumns = 2 };
        what.Items.Add(L.T("Music")); what.Items.Add(L.T("Words only"));
        what.SelectedIndex = vm.Prefs.View == "words" ? 1 : 0;
        if (!wordsOnly) panel.Children.Add(what);
        var parts = new ComboBox { Header = L.T("Parts"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var partChoices = new List<(string id, string name)> { (vm.Prefs.Parts, L.F("As shown: {0}", PartsLabel(vm.Prefs.Parts))) };
        if (vm.Score?.Written.Layout == "satb")
        {
            foreach (var p in new[] { "all", "only:SA", "only:TB", "only:S", "only:A", "only:T", "only:B", "melody" })
                if (p != vm.Prefs.Parts) partChoices.Add((p, p == "all" ? L.T("All parts") : PartsLabel(p)));
        }
        else
        {
            if (vm.Prefs.Parts != "all") partChoices.Add(("all", L.T("All parts")));
            if (vm.Prefs.Parts != "melody") partChoices.Add(("melody", L.T("Melody only")));
        }
        foreach (var (_, name) in partChoices) parts.Items.Add(name);
        parts.SelectedIndex = 0;
        if (!wordsOnly) panel.Children.Add(parts);
        var sizeLabel = new TextBlock { Style = (Style)res["DescriptionStyle"] };
        var size = new Slider { Header = wordsOnly ? L.T("Size") : L.T("Size of the music"), Minimum = 60, Maximum = 170, StepFrequency = 5, Value = 100 };
        void SizeText() => sizeLabel.Text = size.Value < 90 ? L.F("{0:0}%: smaller notes, more on a page", size.Value) : size.Value > 110 ? L.F("{0:0}%: larger notes, easier to read", size.Value) : L.F("{0:0}%: hymnbook size", size.Value);
        size.ValueChanged += (_, _) => SizeText();
        SizeText();
        panel.Children.Add(size); panel.Children.Add(sizeLabel);
        var fitPage = new CheckBox { Content = L.T("Fit on one page (as large as it can be)") };
        fitPage.Checked += (_, _) => { size.IsEnabled = false; sizeLabel.Opacity = 0.5; };
        fitPage.Unchecked += (_, _) => { size.IsEnabled = true; sizeLabel.Opacity = 1; };
        panel.Children.Add(fitPage);
        var paper = new RadioButtons { Header = L.T("Paper"), MaxColumns = 2 };
        paper.Items.Add(L.T("Letter (8½ × 11 in)")); paper.Items.Add("A4");
        paper.SelectedIndex = System.Globalization.RegionInfo.CurrentRegion.IsMetric ? 1 : 0;
        panel.Children.Add(paper);
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = L.F("Print “{0}”", vm.Title), Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = L.T("Print…"), SecondaryButtonText = L.T("Save as PDF…"), CloseButtonText = L.T("Cancel"),
            DefaultButton = pdf ? ContentDialogButton.Secondary : ContentDialogButton.Primary,
        };
        var choice = await d.ShowAsync();
        if (choice == ContentDialogResult.None) return;

        bool a4 = paper.SelectedIndex == 1;
        string partsId = partChoices[Math.Max(0, parts.SelectedIndex)].id;
        string? savePath = null;
        if (choice == ContentDialogResult.Secondary)
        {
            string suffix = partsId.StartsWith("only:") ? $" ({PartsLabel(partsId).ToLowerInvariant()})" : "";
            savePath = await shell.PickSaveFileAsync(vm.FileBaseName + suffix, L.T("PDF document"), ".pdf");
            if (savePath == null) return;
        }
        try
        {
            BusyText.Text = L.T("Laying out the page…");
            Busy.Visibility = Visibility.Visible;
            var core = await LayoutForPrintAsync(wordsOnly || what.SelectedIndex == 1 ? "words" : "music", partsId, size.Value / 100, a4, fitPage.IsChecked == true);
            var ps = core.Environment.CreatePrintSettings();
            ps.ShouldPrintHeaderAndFooter = false;
            ps.ShouldPrintBackgrounds = false;
            ps.PageWidth = a4 ? 8.27 : 8.5; ps.PageHeight = a4 ? 11.69 : 11;
            ps.MarginTop = ps.MarginBottom = ps.MarginLeft = ps.MarginRight = 0.5;
            ps.ScaleFactor = 1;
            if (savePath != null)
            {
                if (!await core.PrintToPdfAsync(savePath, ps)) throw new IOException(L.T("The PDF couldn't be written."));
                App.Window!.Notify(L.F("Saved {0}", Path.GetFileName(savePath)));
            }
            else core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
        }
        catch (Exception ex) { App.Window!.Notify(L.F("Printing didn't work: {0}", ex.Message), isError: true); }
        finally { Busy.Visibility = Visibility.Collapsed; }
    }

    /// <summary>Lays the song out in the hidden print viewer at the paper's printable width.</summary>
    async Task<CoreWebView2> LayoutForPrintAsync(string view, string partsId, double scale, bool a4, bool onePage = false)
    {
        printReady ??= Init();
        async Task Init()
        {
            printHost = new ViewerHost(PrintViewer, env, "print");
            await printHost.InitializeAsync();
        }
        await printReady;
        string xml = vm.Score?.Xml ?? "";
        if (vm.Score != null && partsId != vm.Prefs.Parts)
        {
            var prefs = new SongPrefs { Verses = vm.Prefs.Verses, Transpose = vm.Prefs.Transpose, TransposeOctave = vm.Prefs.TransposeOctave, Parts = partsId };
            xml = (await Task.Run(() => ScoreBuilder.Prepare(vm.Opened!.WrittenXml!, prefs))).Xml;
        }
        var rendered = new TaskCompletionSource();
        void OnMsg(System.Text.Json.Nodes.JsonObject m) { if (m["type"]?.GetValue<string>() == "rendered") rendered.TrySetResult(); }
        printHost!.Message += OnMsg;
        try
        {
            var o = vm.Opened!;
            printHost.Send(new
            {
                type = "load",
                song = new
                {
                    title = vm.Title,
                    number = vm.Song!.Collection == Collection.Mine ? "" : vm.Song.Number,
                    credits = o.Text.Credits.Select(c => new { label = c.Label, text = c.Text }),
                    scriptures = o.Text.Scriptures,
                    verses = o.Text.Verses.Select(x => new { n = x.Number, chorus = x.IsChorus, lines = x.Lines }),
                    notes = o.Text.Notes.Select(n => n.Lines.Select(l => new { t = l.Text, i = l.Italic })),
                    xml,
                },
                // 100% is about hymnbook size: a four-line hymn fills one page.
                view, size = scale * (view == "words" ? 0.8 : 0.52), fit = false, paper = "light", large = false,
                verseSel = vm.Prefs.Verses ?? [],
                printWidth = (a4 ? 7.27 : 7.5) * 96,
                fitHeight = onePage ? (a4 ? 10.69 : 10) * 96 - 8 : 0,
            });
            await rendered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally { printHost.Message -= OnMsg; }
        return printHost.Core!;
    }
    // ---------------------------------------------------------------- more
    void MoreMenu_Opening(object sender, object e)
    {
        AddToSetlistItem.Items.Clear();
        foreach (var s in db.GetSetlists().Take(12))
        {
            var sl = s;
            var item = new MenuFlyoutItem { Text = s.Name };
            item.Click += (_, _) =>
            {
                sl.Items.Add(new SetlistItem { SongId = vm.Song!.Id, Role = ProgramRole.Other, Verses = vm.Prefs.Verses });
                db.SaveSetlist(sl);
                App.Window!.Notify(L.F("Added to {0}.", sl.Name));
            };
            AddToSetlistItem.Items.Add(item);
        }
        if (AddToSetlistItem.Items.Count > 0) AddToSetlistItem.Items.Add(new MenuFlyoutSeparator());
        var create = new MenuFlyoutItem { Text = L.T("New setlist…") };
        create.Click += (_, _) => App.Window!.Navigate("setlists", "new:" + vm.Song!.Id);
        AddToSetlistItem.Items.Add(create);
        foreach (var r in MoreMenu.Items.OfType<MenuFlyoutSubItem>().SelectMany(s => s.Items.OfType<RadioMenuFlyoutItem>()))
            r.IsChecked = (string)r.Tag == settings.Paper;
    }

    async void AttachAudio_Click(object sender, RoutedEventArgs e)
    {
        if (vm.Song == null) return;
        var files = await shell.PickFilesAsync([".mp3", ".mid", ".midi"], multiple: false);
        if (files.Count == 0) return;
        try
        {
            App.Get<ImportService>().AttachAudio(vm.Song.Id, files[0]);
            App.Window!.Notify(L.T("Recording attached. Choose “Your recording” in the playback bar."));
            if (current != null) Open(current);
        }
        catch (Exception ex) { App.Window!.Notify(ex.Message, isError: true); }
    }

    async void OpenWeb_Click(object sender, RoutedEventArgs e)
    {
        if (vm.Opened?.Url is { } url) await Launcher.LaunchUriAsync(new Uri(url));
    }

    void LargePrint_Click(object sender, RoutedEventArgs e)
    {
        settings.LargePrint = LargePrintItem.IsChecked;
        host?.Send(new { type = "set", large = settings.LargePrint });
    }

    void Paper_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as RadioMenuFlyoutItem)?.Tag is not string p) return;
        settings.Paper = p;
        host?.Send(new { type = "set", paper = Paper() });
    }

    void FullScreen_Click(object sender, RoutedEventArgs e) => App.Window!.ToggleFullScreen();

    async void Shortcuts_Click(object sender, RoutedEventArgs e)
    {
        var lines = new (string keys, string what)[]
        {
            (L.T("Number, then Enter"), L.T("Open that song in the same book")),
            (L.T("← →  or  Page Up / Page Down"), L.T("Previous or next verse")),
            (L.T("A  or  Home"), L.T("All verses")),
            ("M  /  W", L.T("Music  /  words")),
            ("F", L.T("Fit to the screen")),
            ("Ctrl + =  /  Ctrl + −  /  Ctrl + 0", L.T("Bigger, smaller, actual size (or Ctrl + mouse wheel)")),
            ("Ctrl + ↑  /  Ctrl + ↓", L.T("Key up or down a semitone")),
            (L.T("Space"), L.T("Play or pause")),
            ("I", L.T("Play the introduction")),
            ("L", L.T("Repeat on or off")),
            ("P", L.T("Pen on or off;  Ctrl + Z undoes a mark")),
            ("F5", L.T("Present on a second screen")),
            ("B", L.T("Black screen while presenting")),
            ("Ctrl + ←  /  Ctrl + →", L.T("Previous or next song in a setlist")),
            ("Ctrl + P  /  Ctrl + S", L.T("Print  /  save as PDF")),
            ("Ctrl + Shift + C", L.T("Copy a picture of the song")),
            ("Ctrl + E", L.T("Search")),
            ("F11", L.T("Full screen")),
            ("Alt + ←", L.T("Back")),
        };
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < lines.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = lines[i].keys, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var w = new TextBlock { Text = lines[i].what, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(k, i); Grid.SetRow(w, i); Grid.SetColumn(w, 1);
            grid.Children.Add(k); grid.Children.Add(w);
        }
        await new ContentDialog { XamlRoot = XamlRoot, Title = L.T("Keyboard shortcuts"), Content = new ScrollViewer { Content = grid, MaxHeight = 520 }, CloseButtonText = L.T("Close") }.ShowAsync();
    }

    public void OnClosing() => StopAll();
}
