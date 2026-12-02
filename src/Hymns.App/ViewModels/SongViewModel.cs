using Hymns.App.Services;
using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Music;
using Hymns.Core.Services;
using Hymns.Core.Text;

namespace Hymns.App.ViewModels;

/// <summary>A sound the playback bar can play.</summary>
public sealed record PlaySource(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>The opened song and the user's choices for it.</summary>
public sealed class SongViewModel
{
    readonly LibraryDb db = App.Get<LibraryDb>();
    readonly SongService songs = App.Get<SongService>();
    readonly AppEnvironment env = App.Get<AppEnvironment>();
    readonly AppSettings settings = App.Get<AppSettings>();

    public OpenedSong? Opened { get; private set; }
    public Song? Song => Opened?.Song;
    public SongPrefs Prefs { get; private set; } = new();
    int[]? ownVerses, setlistVerses;
    public PreparedScore? Score { get; private set; }
    public MidiFile.Song? Midi { get; private set; }
    public Setlist? Setlist { get; private set; }
    public int SetlistIndex { get; private set; }
    public string CollectionTitle { get; private set; } = "";

    public bool HasMusic => Opened?.WrittenXml != null;
    public bool HasPdf => Opened?.PdfPath != null;
    public bool HasWords => Opened?.Text.Verses.Count > 0;
    public int VerseCount => Opened?.VerseCount ?? 0;
    public string Layout => Score?.Info.Layout ?? "melody";
    public bool HasIntroduction => Score?.Info.Introduction.Count > 0;

    public async Task OpenAsync(SongNav nav, IProgress<string>? progress)
    {
        var opened = await songs.OpenAsync(nav.Id, progress);
        Opened = opened;
        CollectionTitle = db.GetCollections().FirstOrDefault(c => c.Slug == opened.Song.Collection)?.Title ?? "";
        Prefs = db.GetPrefs(nav.Id);
        Setlist = nav.SetlistId != 0 ? db.GetSetlist(nav.SetlistId) : null;
        SetlistIndex = nav.Index;
        // A setlist's verses apply while it's open from the setlist; the song's own choice is kept for other times.
        ownVerses = Prefs.Verses; setlistVerses = null;
        if (Setlist != null && SetlistIndex < Setlist.Items.Count && Setlist.Items[SetlistIndex].Verses is { Length: > 0 } sv)
            Prefs.Verses = setlistVerses = sv;
        if (Prefs.Verses != null && Prefs.Verses.Any(v => v >= VerseCount)) Prefs.Verses = null;
        // A view the song can't show falls back to one it can.
        if (Prefs.View == "music" && !HasMusic) Prefs.View = HasPdf ? "pdf" : "words";
        if (Prefs.View == "pdf" && !HasPdf) Prefs.View = HasMusic ? "music" : "words";
        if (Prefs.View == "words" && !HasWords) Prefs.View = HasMusic ? "music" : HasPdf ? "pdf" : "words";
        if (!db.GetMeta("prefs_seen:" + nav.Id)?.Equals("1") ?? true)
        {
            if (settings.DefaultView == "words" && HasWords) Prefs.View = "words";
        }
        Midi = null;
        if (opened.AudioPath != null && opened.AudioPath.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) || (opened.AudioPath?.EndsWith(".midi", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            try { Midi = MidiFile.Read(await File.ReadAllBytesAsync(opened.AudioPath!)); } catch { Midi = null; }
        }
        await RebuildAsync();
    }

    /// <summary>Applies verses, key and part choices to the written score.</summary>
    public async Task RebuildAsync()
    {
        if (Opened?.WrittenXml is not { } xml) { Score = null; return; }
        var prefs = new SongPrefs { Verses = Prefs.Verses, Transpose = Prefs.Transpose, TransposeOctave = Prefs.TransposeOctave, Parts = Prefs.Parts };
        Score = await Task.Run(() => ScoreBuilder.Prepare(xml, prefs));
    }

    public void SavePrefs()
    {
        if (Song == null) return;
        var keep = Prefs;
        if (setlistVerses != null && Prefs.Verses != null && Prefs.Verses.SequenceEqual(setlistVerses))
            keep = new SongPrefs { Size = Prefs.Size, Fit = Prefs.Fit, View = Prefs.View, Verses = ownVerses, Transpose = Prefs.Transpose, TransposeOctave = Prefs.TransposeOctave, Parts = Prefs.Parts, TempoPercent = Prefs.TempoPercent, Introduction = Prefs.Introduction };
        db.SavePrefs(Song.Id, keep);
        db.SetMeta("prefs_seen:" + Song.Id, "1");
    }

    // ---------------- text for the header ----------------
    public string Title => Song?.Title ?? "";

    public string Subtitle
    {
        get
        {
            if (Song == null) return "";
            var parts = new List<string>();
            if (Song.Collection == Collection.Mine) parts.Add(L.T("My music"));
            else if (Song.Number.Length > 0)
                parts.Add(Hymns.Core.Collection.ByPage(Song.Collection) ? L.F("{0}, page {1}", CollectionTitle, Song.Number) : L.F("{0}, no. {1}", CollectionTitle, Song.Number));
            else parts.Add(CollectionTitle);
            if (Song.Section.Length > 0) parts.Add(Song.Section);
            if (Score != null) parts.Add(Score.Info.KeyName);
            return string.Join("  ·  ", parts);
        }
    }

    public string CitationText => Song == null ? "" : Citation.For(Song, CollectionTitle);

    public string WordsText
    {
        get
        {
            if (Opened == null) return "";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Title);
            sb.AppendLine();
            var main = Opened.Text.Verses.Where(v => !v.IsChorus).ToList();
            var chorus = Opened.Text.Verses.Where(v => v.IsChorus).ToList();
            var sel = Prefs.Verses is { Length: > 0 } s ? s : Enumerable.Range(0, main.Count).ToArray();
            foreach (int i in sel)
            {
                if (i >= main.Count) continue;
                if (main.Count > 1) sb.Append(i + 1).Append(". ");
                sb.AppendLine(string.Join(Environment.NewLine + (main.Count > 1 ? "   " : ""), main[i].Lines));
                sb.AppendLine();
                foreach (var c in chorus) { sb.AppendLine(string.Join(Environment.NewLine, c.Lines)); sb.AppendLine(); }
            }
            foreach (var c in Opened.Text.Credits) sb.AppendLine(c.ToString());
            sb.AppendLine(CitationText);
            return sb.ToString().TrimEnd();
        }
    }

    public string FileBaseName => WindowsShell.CleanFileName((Song?.Number is { Length: > 0 } n ? n + " - " : "") + Title);

    // ---------------- key ----------------
    public IReadOnlyList<Keys.KeyChoice> KeyChoices =>
        Score == null ? [] : Keys.Choices(Score.Written.KeyFifths, Score.Written.Minor);

    public string KeyLabel => Score == null ? L.T("Key")
        : Prefs.Transpose != 0 || Prefs.TransposeOctave != 0
            ? L.F("Key: {0} (written in {1})", Score.Info.KeyName, Score.Written.KeyName)
            : L.F("Key: {0}", Score.Info.KeyName);

    /// <summary>Moves the key up or down a semitone.</summary>
    public void StepKey(int semitones)
    {
        if (Score == null) return;
        var choices = KeyChoices;
        int current = Keys.Interval(Prefs.Transpose, Prefs.TransposeOctave).semitones;
        int target = current + semitones;
        if (target > 6 || target < -6) return;
        var match = choices.FirstOrDefault(c => ((c.Semitones - target) % 12 + 12) % 12 == 0);
        if (match == null) return;
        Prefs.Transpose = match.FifthsDelta;
        int nearest = Keys.Interval(match.FifthsDelta).semitones;
        Prefs.TransposeOctave = nearest == target ? 0 : (target > nearest ? 1 : -1);
    }

    // ---------------- viewer messages ----------------
    public string LayoutKey => $"{Prefs.View}|{(Prefs.Verses is { } v ? string.Join(",", v) : "all")}|{Prefs.Transpose}:{Prefs.TransposeOctave}|{Prefs.Parts}";

    public object Payload(string mode, string paper, bool large, IReadOnlyList<int>? verseSel = null)
    {
        var o = Opened!;
        string view = Prefs.View;
        if (mode == "present") view = settings.PresenterContent == "music" && (HasMusic || HasPdf) ? (HasMusic ? "music" : "pdf") : (HasWords ? "words" : (HasMusic ? "music" : "pdf"));
        var info = Score?.Info;
        string? ink = mode == "main" && Song != null ? db.GetInk(Song.Id, LayoutKey) : null;
        return new
        {
            type = "load",
            song = new
            {
                id = Song!.Id,
                title = Title,
                number = Song!.Collection == Collection.Mine ? "" : Song.Number,
                credits = o.Text.Credits.Select(c => new { label = c.Label, text = c.Text }),
                scriptures = o.Text.Scriptures,
                verses = o.Text.Verses.Select(v => new { n = v.Number, chorus = v.IsChorus, lines = v.Lines }),
                notes = o.Text.Notes.Select(n => n.Lines.Select(l => new { t = l.Text, i = l.Italic })),
                xml = Score?.Xml,
                pdfUrl = o.PdfPath != null ? ViewerHost.FileUrl(env, o.PdfPath) : null,
            },
            view,
            size = Prefs.Size ?? 1.0,
            fit = mode == "present" || Prefs.Fit,
            paper,
            large,
            verseSel = verseSel ?? Prefs.Verses ?? [],
            layoutKey = LayoutKey,
            ink = ink == null ? null : new { json = ink },
        };
    }

    // ---------------- playback sources ----------------
    /// <summary>Ensembles of sampled instruments (when there's music to play), then recordings.</summary>
    public IReadOnlyList<PlaySource> Sources()
    {
        var list = new List<PlaySource>();
        if (PlaybackScore() != null)
        {
            foreach (var e in Instruments.Ensembles) list.Add(new PlaySource(e.Id, e.Name));
            list.Add(new PlaySource("custom", L.T("Your choice of instruments")));
        }
        if (Song?.AccompanimentUrl is { Length: > 0 }) list.Add(new PlaySource("accompaniment", L.T("Recording: accompaniment")));
        if (Song?.VocalUrl is { Length: > 0 }) list.Add(new PlaySource("vocal", L.T("Recording: with voices")));
        if (Opened?.AudioPath is { } && Midi == null) list.Add(new PlaySource("file", L.T("Your recording")));
        // An attached MIDI file plays when chosen (with the first set of instruments).
        if (Midi is { Events.Count: > 0 }) list.Add(new PlaySource("midi", L.T("Your recording")));
        return list;
    }

    /// <summary>The notes to play: the score with the chosen key and parts, or an attached MIDI file (when
    /// <paramref name="midi"/> asks for it as the source, or the song has no score).</summary>
    public PlaybackScore? PlaybackScore(bool midi = false)
    {
        bool hasScore = Score is { } sc0 && sc0.Info.Events.Count > 0;
        if ((midi || !hasScore) && Midi is { } m && m.Events.Count > 0)
        {
            double bar = m.Beats * 4.0 / m.BeatType;
            int count = Math.Max(1, (int)Math.Ceiling(m.Length / bar));
            return new PlaybackScore
            {
                Events = m.Events, Bpm = m.Bpm, PulseCount = m.Beats, PulseLength = 4.0 / m.BeatType,
                Measures = Enumerable.Range(0, count).Select(i => new PlayedMeasure(i, i * bar, bar)).ToList(),
            };
        }
        if (Score is { } s && s.Info.Events.Count > 0) return Hymns.Core.Music.PlaybackScore.From(s.Info, VerseCount);
        return null;
    }

    public double WrittenBpm => Score?.Info.Bpm ?? Midi?.Bpm ?? 0;

    // ---------------- back to the original ----------------
    /// <summary>What differs from the song as written, for the Reset button.</summary>
    public IReadOnlyList<string> Changes()
    {
        var list = new List<string>();
        if (Prefs.Transpose != 0 || Prefs.TransposeOctave != 0) list.Add(L.T("the key"));
        if (Prefs.Parts != "all") list.Add(L.T("the parts"));
        if (Prefs.Verses != null) list.Add(L.T("the verses"));
        if (Prefs.TempoPercent != 100) list.Add(L.T("the tempo"));
        if (!Prefs.Fit) list.Add(L.T("the size"));
        return list;
    }

    public void ResetToOriginal()
    {
        Prefs.Transpose = 0; Prefs.TransposeOctave = 0; Prefs.Parts = "all"; Prefs.Verses = null;
        Prefs.TempoPercent = 100; Prefs.Fit = true; Prefs.Size = null;
    }

    public string WrittenKeyName => Score?.Written.KeyName ?? "";

    public async Task<string> RecordingUrlAsync(string source)
    {
        string path = source switch
        {
            "file" => Opened!.AudioPath!,
            "vocal" => await songs.GetRecordingAsync(Song!, vocal: true),
            _ => await songs.GetRecordingAsync(Song!, vocal: false),
        };
        return ViewerHost.FileUrl(env, path);
    }

    // ---------------- setlist ----------------
    public string? SetlistRoleText =>
        Setlist == null || SetlistIndex >= Setlist.Items.Count ? null : ProgramRoles.Name(Setlist.Items[SetlistIndex].Role, Setlist.Items[SetlistIndex].Label);

    public SongNav? Neighbor(int delta)
    {
        if (Setlist == null) return null;
        int i = SetlistIndex + delta;
        if (i < 0 || i >= Setlist.Items.Count) return null;
        return new SongNav(Setlist.Items[i].SongId, Setlist.Id, i);
    }
}
