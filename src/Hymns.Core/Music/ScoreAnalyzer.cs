using System.Xml.Linq;

namespace Hymns.Core.Music;

/// <summary>Voice parts a note belongs to (bit flags).</summary>
[Flags]
public enum VoicePart
{
    None = 0,
    Soprano = 1,
    Alto = 2,
    Tenor = 4,
    Bass = 8,
    Accompaniment = 16,
    Melody = Soprano,
}

/// <summary>One sounding note, in played order (repeats written out). Times are in quarter notes.</summary>
public sealed record NoteEvent(double T, double D, int Midi, int Parts, int Measure, double Offset);

/// <summary>A measure as it is played: which written measure, when it starts and how long it lasts.
/// <see cref="From"/>: where in the written measure play starts (after a D.S. sign partway through it).
/// <see cref="Pass"/>: how many times the music has gone back (repeat, D.C., D.S.) before it.</summary>
public sealed record PlayedMeasure(int Index, double Start, double Length)
{
    public double From { get; init; }
    public int Pass { get; init; }
}

/// <summary>A metronome beat (quarter-note time); <see cref="Down"/> is a measure's first beat.</summary>
public sealed record Beat(double T, bool Down);

public sealed record TimeSpanQ(double Start, double End);

public sealed class ScoreInfo
{
    public int KeyFifths { get; init; }
    public bool Minor { get; init; }
    public int Beats { get; init; } = 4;
    public int BeatType { get; init; } = 4;
    public double Bpm { get; init; } = 90;           // quarter notes per minute
    /// <summary>"satb" (two staves, four voices) or "melody" (a melody line plus anything else).</summary>
    public string Layout { get; init; } = "satb";
    public IReadOnlyList<string> LyricNumbers { get; init; } = [];
    public IReadOnlyList<NoteEvent> Events { get; init; } = [];
    public IReadOnlyList<PlayedMeasure> Measures { get; init; } = [];
    public int WrittenMeasureCount { get; init; }
    /// <summary>The bracketed introduction marked in the hymnbook (played-time spans), if any.</summary>
    public IReadOnlyList<TimeSpanQ> Introduction { get; init; } = [];
    /// <summary>Where the metronome clicks, following each measure's meter, fermatas and tempo changes.</summary>
    public IReadOnlyList<Beat> MetronomeBeats { get; init; } = [];
    /// <summary>When the written form already goes through the verses (repeats, D.C. or D.S. that take the
    /// next verse each time), each verse's span; empty when the form is played once for each verse.</summary>
    public IReadOnlyList<TimeSpanQ> VerseSpans { get; init; } = [];
    /// <summary>What the written form plays after its last verse (a closing refrain), if anything.</summary>
    public TimeSpanQ? VerseTail { get; init; }
    // The verse lines each written measure has, and the song's verse numbers, as written: they decide the form.
    internal IReadOnlyDictionary<int, HashSet<string>> FormLyrics { get; init; } = new Dictionary<int, HashSet<string>>();
    internal IReadOnlyList<string> FormLyricNumbers { get; init; } = [];
    public double Length => Measures.Count == 0 ? 0 : Measures[^1].Start + Measures[^1].Length;
    public string KeyName => Keys.Name(KeyFifths, Minor);

    /// <summary>Beats felt per measure and their length in quarters (6/8 → 2 beats of 1.5).</summary>
    public (int count, double length) Pulse =>
        BeatType == 8 && Beats % 3 == 0 && Beats > 3 ? (Beats / 3, 1.5) : (Beats, 4.0 / BeatType);
}

/// <summary>Reads a MusicXML score into what playback and display need.</summary>
public static class ScoreAnalyzer
{
    const char IntroStart = '⌜', IntroEnd = '⌝';

    sealed class RawNote
    {
        public required XElement El;
        public int Part, Staff, Measure;
        public string Voice = "1";
        public double Start, Dur;
        public int Midi;
        public bool TieStart, TieStop, Chord;
        public int Parts;
        /// <summary>From an optional descant: shown, but not played.</summary>
        public bool Descant;
    }

    public static ScoreInfo Analyze(XDocument doc, ScoreInfo? written = null) => Analyze(doc, out _, written);

    /// <summary>Analyzes the score; <paramref name="noteParts"/> maps each pitched note element to its voice parts.
    /// <paramref name="written"/>: the song as written, when this is a changed copy (some verses left out,
    /// say): its verse lines decide the form, so the music is played the same way.</summary>
    public static ScoreInfo Analyze(XDocument doc, out Dictionary<XElement, VoicePart> noteParts, ScoreInfo? written = null)
    {
        var root = doc.Root!;
        var parts = root.Elements("part").ToList();
        var notes = new List<RawNote>();
        var measureLen = new List<double>();
        int keyFifths = 0; bool minor = false, haveKey = false;
        int beats = 4, beatType = 4; bool haveTime = false;
        double? bpm = null;
        // Introduction brackets, by part: they're read from the first part that has them (an optional
        // instrument's staff above the hymn may not).
        var introByPart = new SortedDictionary<int, List<(int measure, double t, bool start)>>();
        List<(int measure, double t, bool start)> PartMarks(int p) => introByPart.TryGetValue(p, out var l) ? l : introByPart[p] = [];
        var fermataMarks = new List<(int measure, double start, double dur)>();
        var lyricNums = new SortedSet<string>(Comparer<string>.Create(CompareVerse));
        var stacked = new HashSet<string>();   // lyric lines that share notes with another line: the verses
        // The introduction brackets are on the hymn's own first part (a descant above it is its own part).
        int introPart = Math.Max(0, parts.FindIndex(p => !ScoreTransforms.IsDescant(p)));
        // Read from that part too: changes of meter and tempo, and (from every sung part) which verse lines each measure has.
        var meterAt = new SortedDictionary<int, (int beats, int beatType)>();
        var tempoMarks = new List<(int measure, double t, double bpm)>();
        var measureLyrics = new Dictionary<int, HashSet<string>>();

        for (int pi = 0; pi < parts.Count; pi++)
        {
            // An optional descant (its own part, sung on some verses): its words aren't verses and it isn't played.
            bool descant = ScoreTransforms.IsDescant(parts[pi]);
            double divisions = 1;
            var measures = parts[pi].Elements("measure").ToList();
            for (int mi = 0; mi < measures.Count; mi++)
            {
                double t = 0, maxT = 0, lastStart = 0;
                foreach (var el in measures[mi].Elements())
                {
                    switch (el.Name.LocalName)
                    {
                        case "attributes":
                            if (el.Element("divisions") is { } dv) divisions = Math.Max(1, MusicXml.ParseDouble(dv.Value, 1));
                            if (!haveKey && el.Element("key") is { } key && key.Element("fifths") is { } f)
                            {
                                keyFifths = (int)MusicXml.ParseDouble(f.Value);
                                minor = key.Element("mode")?.Value == "minor";
                                haveKey = true;
                            }
                            if (el.Element("time") is { } time && time.Element("beats") is { } b)
                            {
                                // "3+2" is five beats.
                                int tb = Math.Max(1, b.Value.Split('+').Sum(x => (int)MusicXml.ParseDouble(x.Trim(), 0)));
                                int tt = (int)Math.Max(1, MusicXml.ParseDouble(time.Element("beat-type")?.Value, 4));
                                if (!haveTime) { beats = tb; beatType = tt; haveTime = true; }
                                if (pi == introPart) meterAt[mi] = (tb, tt);
                            }
                            break;
                        case "note":
                        {
                            if (el.Element("grace") != null) break;
                            double dur = MusicXml.ParseDouble(el.Element("duration")?.Value) / divisions;
                            bool chord = el.Element("chord") != null;
                            double start = chord ? lastStart : t;
                            if (!chord) { lastStart = start; t += dur; maxT = Math.Max(maxT, t); }
                            if (!descant)
                            {
                                var nums = el.Elements("lyric").Select(ly => ly.Attribute("number")?.Value ?? "1").Distinct().ToList();
                                foreach (var num in nums) lyricNums.Add(num);
                                if (nums.Count > 0) { if (!measureLyrics.TryGetValue(mi, out var ml)) measureLyrics[mi] = ml = []; ml.UnionWith(nums); }
                                if (nums.Count > 1) foreach (var num in nums) stacked.Add(num);
                                if (el.Element("notations")?.Element("fermata") != null) fermataMarks.Add((mi, Math.Round(start, 4), dur));
                            }
                            if (el.Element("rest") != null || el.Element("cue") != null) break;   // cue notes take time but aren't sung
                            var pitch = el.Element("pitch");
                            int? midi = pitch == null ? null : MusicXml.Midi(pitch);
                            if (midi == null) break;
                            var ties = el.Elements("tie").Select(x => x.Attribute("type")?.Value).ToList();
                            notes.Add(new RawNote
                            {
                                El = el, Part = pi, Measure = mi, Start = start, Dur = dur, Midi = midi.Value, Chord = chord,
                                Staff = (int)MusicXml.ParseDouble(el.Element("staff")?.Value, 1),
                                Voice = el.Element("voice")?.Value.Trim() ?? "1",
                                TieStart = ties.Contains("start"), TieStop = ties.Contains("stop"), Descant = descant,
                            });
                            break;
                        }
                        case "backup":
                            t -= MusicXml.ParseDouble(el.Element("duration")?.Value) / divisions;
                            if (t < 0) t = 0;
                            break;
                        case "forward":
                            t += MusicXml.ParseDouble(el.Element("duration")?.Value) / divisions;
                            maxT = Math.Max(maxT, t);
                            break;
                        case "direction":
                            if (!descant)
                                foreach (var w in el.Descendants("words"))
                                {
                                    if (w.Value.Contains(IntroStart)) PartMarks(pi).Add((mi, t, true));
                                    if (w.Value.Contains(IntroEnd)) PartMarks(pi).Add((mi, t, false));
                                }
                            if (el.Element("sound")?.Attribute("tempo") is { } tempo && MusicXml.ParseDouble(tempo.Value) is > 0 and var tv)
                            {
                                bpm ??= tv;
                                if (!descant) tempoMarks.Add((mi, Math.Round(t, 4), tv));
                            }
                            if (bpm == null && el.Descendants("metronome").FirstOrDefault() is { } met && met.Element("per-minute") is { } pm)
                            {
                                // "♩ = 63–72" (an en dash in the hymnbooks), in quarters; a dotted or half-note beat is longer.
                                double unit = met.Element("beat-unit")?.Value switch { "quarter" => 1, "half" => 2, "eighth" => 0.5, "whole" => 4, _ => 0 };
                                if (met.Element("beat-unit-dot") != null) unit *= 1.5;
                                double per = MusicXml.ParseDouble(pm.Value.Split('-', '–', '—')[0].Trim());
                                if (unit > 0 && per > 0) bpm = per * unit;
                            }
                            break;
                        case "sound":
                            if (el.Attribute("tempo") is { } st && MusicXml.ParseDouble(st.Value) is > 0 and var sv)
                            {
                                bpm ??= sv;
                                if (!descant) tempoMarks.Add((mi, Math.Round(t, 4), sv));
                            }
                            break;
                    }
                }
                while (measureLen.Count <= mi) measureLen.Add(0);
                measureLen[mi] = Math.Max(measureLen[mi], maxT);
            }
        }
        double fullMeasure = beats * 4.0 / beatType;
        (int b, int bt) MeterOf(int m)
        {
            (int, int) r = (beats, beatType);
            foreach (var (k, v) in meterAt) { if (k > m) break; r = v; }
            return r;
        }
        double FullOf(int m) { var (b, bt) = MeterOf(m); return b * 4.0 / bt; }
        for (int i = 0; i < measureLen.Count; i++) if (measureLen[i] <= 0) measureLen[i] = FullOf(i);
        double WrittenLength(int m) => m < measureLen.Count ? measureLen[m] : FullOf(m);

        string layout = AssignParts(notes);

        // Played order: repeats, numbered endings, D.C., D.S., Fine and Coda.
        IReadOnlyDictionary<int, HashSet<string>> formLyrics = written?.FormLyrics ?? measureLyrics;
        var partMeasures = parts.Select(p => p.Elements("measure").ToList()).ToList();
        var form = PlayForm(parts.Count > 0 ? partMeasures[introPart] : [], formLyrics, parts.Count > 0 ? partMeasures : null, introPart);
        var played = new List<PlayedMeasure>();
        var firstPlay = new Dictionary<int, double>();   // written measure → when its beginning is first played
        double clock = 0;
        foreach (var step in form)
        {
            double len = WrittenLength(step.Measure) - step.From;
            if (len <= 1e-9) continue;
            played.Add(new PlayedMeasure(step.Measure, clock, len) { From = step.From, Pass = step.Pass });
            firstPlay.TryAdd(step.Measure, clock - step.From);
            clock += len;
        }

        // Events in played order, ties joined.
        // An optional descant is shown but not played.
        var byMeasure = notes.Where(n => !n.Descant).GroupBy(n => n.Measure).ToDictionary(g => g.Key, g => g.OrderBy(n => n.Start).ToList());
        var events = new List<NoteEvent>();
        var open = new Dictionary<(int part, int staff, int midi), int>();
        foreach (var pm in played)
        {
            if (!byMeasure.TryGetValue(pm.Index, out var list)) continue;
            foreach (var n in list)
            {
                if (n.Start < pm.From - 1e-6) continue;   // before a D.S. sign partway through the measure
                double T = pm.Start + n.Start - pm.From;
                var key = (n.Part, n.Staff, n.Midi);
                if (n.TieStop && open.TryGetValue(key, out int idx) && Math.Abs(events[idx].T + events[idx].D - T) < 0.01)
                {
                    events[idx] = events[idx] with { D = events[idx].D + n.Dur, Parts = events[idx].Parts | n.Parts };
                    if (!n.TieStart) open.Remove(key);
                    continue;
                }
                events.Add(new NoteEvent(Math.Round(T, 4), Math.Round(n.Dur, 4), n.Midi, n.Parts, pm.Index, Math.Round(n.Start, 4)));
                if (n.TieStart) open[key] = events.Count - 1; else open.Remove(key);
            }
        }
        events.Sort((a, b) => a.T != b.T ? a.T.CompareTo(b.T) : b.Midi.CompareTo(a.Midi));

        // Introduction brackets → played time. Each ⌜ … ⌝ pair is the shortest stretch of the played music from
        // a time the ⌜ is reached to a time the ⌝ is: in a form that goes round, the bracket may close in a last
        // ending, played right after the phrase it closes. A ⌝ at the very start of a measure means "through
        // the previous measure". Pairs keep their written order (first phrase, then last phrase).
        var intro = new List<TimeSpanQ>();
        var introMarks = introByPart.Values.FirstOrDefault() ?? [];
        tempoMarks = tempoMarks.Distinct().ToList();   // the same mark on several staves counts once
        IEnumerable<double> TimesOf(int m, double t) =>
            played.Where(p => p.Index == m && t >= p.From - 1e-6).Select(p => p.Start - p.From + t);
        IEnumerable<double> EndsOf(int m, double t) =>
            m > 0 && t < 1e-6 ? played.Where(p => p.Index == m - 1).Select(p => p.Start + p.Length) : TimesOf(m, t);
        (int m, double t)? bracket = null;
        foreach (var (m, t, isStart) in introMarks.OrderBy(x => x.measure).ThenBy(x => x.t))
        {
            // A ⌜ written after a measure's last note opens at the start of the next measure.
            if (isStart) { bracket ??= t >= WrittenLength(m) - 1e-6 && m + 1 < measureLen.Count ? (m + 1, 0) : (m, t); continue; }
            if (bracket is not { } o) continue;
            bracket = null;
            var starts = TimesOf(o.m, o.t).ToList();
            var best = EndsOf(m, t)
                .SelectMany(end => starts.Where(s => s < end - 1e-6).Select(s => (s, end)))
                .OrderBy(x => x.end - x.s).ThenBy(x => x.s)
                .FirstOrDefault(x => x.end > x.s);
            if (best.end > best.s) intro.Add(new TimeSpanQ(best.s, best.end));
        }

        // The metronome's beats, measure by measure in each measure's own meter. A short first measure
        // (a pickup) counts back from its end, so its beats fall where they're felt.
        var beatsAt = new List<Beat>();
        foreach (var pm in played)
        {
            var (b, bt) = MeterOf(pm.Index);
            var (_, plen) = PulseOf(b, bt);
            double wlen = WrittenLength(pm.Index), origin = pm.Start - pm.From;
            bool pickup = pm.Index == 0 && wlen < b * 4.0 / bt - 1e-6;
            double o = pickup ? wlen - Math.Floor(wlen / plen + 1e-9) * plen : 0;
            for (; o < wlen - 1e-6; o += plen)
                if (o >= pm.From - 1e-6) beatsAt.Add(new Beat(origin + o, !pickup && o < 1e-9));
        }

        // Tempo marks after the first ("slower" for a last verse, say) stretch the music after them, so
        // everything plays on the opening tempo's clock.
        double baseBpm = bpm is > 20 and < 400 ? bpm.Value : 90;
        var tempoAt = new List<(double t, double bpm)>();
        foreach (var pm in played)
            foreach (var (m, t, v) in tempoMarks)
                if (m == pm.Index && t >= pm.From - 1e-6 && v is > 20 and < 400) tempoAt.Add((pm.Start + t - pm.From, v));
        tempoAt.Sort();
        bool tempoChanges = tempoAt.Any(x => Math.Abs(x.bpm - baseBpm) > 0.5);
        double Tempo(double t)
        {
            if (!tempoChanges) return t;
            double outT = 0, at = 0, rate = baseBpm;
            foreach (var (tt, v) in tempoAt)
            {
                if (tt >= t) break;
                outT += (tt - at) * baseBpm / rate; at = tt; rate = v;
            }
            return outT + (t - at) * baseBpm / rate;
        }

        // Fermatas: hold the note about 1¾ times as long, as a congregation would, and move
        // everything after it later.
        var fermatas = new Dictionary<(int measure, double start), double>();
        foreach (var (fm, fs, fd) in fermataMarks)
            fermatas[(fm, fs)] = Math.Max(fermatas.GetValueOrDefault((fm, fs)), fd);
        var holds = new List<(double end, double extra)>();
        foreach (var pm in played)
            foreach (var ((m, start), dur) in fermatas)
                if (m == pm.Index && start >= pm.From - 1e-6)
                {
                    double s0 = Tempo(pm.Start + start - pm.From), s1 = Tempo(pm.Start + start - pm.From + dur);
                    holds.Add((s1, Math.Max((s1 - s0) * 0.75, 0.5)));
                }
        holds.Sort();
        double Map(double t)
        {
            double s = Tempo(t), r = s;
            foreach (var (end, extra) in holds) if (end <= s + 1e-6) r += extra;
            return r;
        }
        if (tempoChanges || holds.Count > 0)
        {
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                double t0 = Map(e.T), t1 = Map(e.T + e.D);
                events[i] = e with { T = Math.Round(t0, 4), D = Math.Round(t1 - t0, 4) };
            }
            for (int i = 0; i < played.Count; i++)
            {
                var pm = played[i];
                double s0 = Map(pm.Start), s1 = Map(pm.Start + pm.Length);
                played[i] = pm with { Start = s0, Length = s1 - s0 };
            }
            for (int i = 0; i < intro.Count; i++) intro[i] = new TimeSpanQ(Map(intro[i].Start), Map(intro[i].End));
            for (int i = 0; i < beatsAt.Count; i++) beatsAt[i] = beatsAt[i] with { T = Map(beatsAt[i].T) };
        }

        // A line of words that never shares notes with another (when others do) is sung by everyone,
        // such as a closing "Lullaby, lullaby…" after the verses: it isn't a verse of its own.
        var lyricNumbers = stacked.Count > 0 ? lyricNums.Where(stacked.Contains).ToList() : lyricNums.ToList();
        var (verseSpans, verseTail) = WrittenOutVerses(played, formLyrics, written?.FormLyricNumbers ?? lyricNumbers);

        noteParts = notes.ToDictionary(n => n.El, n => (VoicePart)n.Parts);
        return new ScoreInfo
        {
            KeyFifths = keyFifths, Minor = minor, Beats = beats, BeatType = beatType,
            Bpm = baseBpm,
            Layout = layout,
            LyricNumbers = lyricNumbers,
            Events = events,
            Measures = played,
            WrittenMeasureCount = measureLen.Count,
            Introduction = intro,
            MetronomeBeats = beatsAt,
            VerseSpans = verseSpans,
            VerseTail = verseTail,
            FormLyrics = formLyrics,
            FormLyricNumbers = written?.FormLyricNumbers ?? lyricNumbers,
        };
    }


    /// <summary>Hymn layout: two staves holding soprano+alto and tenor+bass. Otherwise the staff
    /// with the most words is the melody and the rest is accompaniment.</summary>
    static string AssignParts(List<RawNote> notes)
    {
        var staves = notes.Select(n => (n.Part, n.Staff)).Distinct().OrderBy(s => s.Part).ThenBy(s => s.Staff).ToList();
        if (staves.Count == 0) return "melody";

        bool TwoVoices((int Part, int Staff) s)
        {
            var sn = notes.Where(n => n.Part == s.Part && n.Staff == s.Staff).ToList();
            return sn.Select(n => n.Voice).Distinct().Count() > 1 || sn.Any(n => n.Chord);
        }

        if (staves.Count == 2 && staves.All(TwoVoices))
        {
            for (int k = 0; k < 2; k++)
            {
                int upper = k == 0 ? (int)VoicePart.Soprano : (int)VoicePart.Tenor;
                int lower = k == 0 ? (int)VoicePart.Alto : (int)VoicePart.Bass;
                var s = staves[k];
                var sn = notes.Where(n => n.Part == s.Part && n.Staff == s.Staff).ToList();
                string topVoice = sn.Select(n => n.Voice).Distinct().OrderBy(v => v, StringComparer.Ordinal).First();
                var lowerNotes = sn.Where(n => n.Voice != topVoice).ToList();
                foreach (var group in sn.Where(n => n.Voice == topVoice).GroupBy(n => (n.Measure, n.Start)))
                {
                    var g = group.OrderByDescending(n => n.Midi).ToList();
                    if (g.Count > 1)
                    {
                        g[0].Parts = upper;
                        foreach (var n in g.Skip(1)) n.Parts = lower;
                    }
                    else
                    {
                        var n = g[0];
                        bool otherVoiceSounds = lowerNotes.Any(o => o.Measure == n.Measure && o.Start < n.Start + n.Dur - 1e-6 && o.Start + o.Dur > n.Start + 1e-6);
                        n.Parts = otherVoiceSounds ? upper : upper | lower;
                    }
                }
                foreach (var n in lowerNotes) n.Parts = lower;
            }
            return "satb";
        }

        // Melody: the staff carrying the most lyrics (ties → the upper staff).
        var melody = staves.OrderByDescending(s => notes.Count(n => n.Part == s.Part && n.Staff == s.Staff && n.El.Element("lyric") != null))
                           .ThenBy(s => staves.IndexOf(s)).First();
        foreach (var n in notes)
        {
            if (n.Part != melody.Part || n.Staff != melody.Staff) { n.Parts = (int)VoicePart.Accompaniment; continue; }
            n.Parts = (int)VoicePart.Melody;
        }
        // In a melody staff with chords, only the top note is the tune.
        foreach (var g in notes.Where(n => n.Parts == (int)VoicePart.Melody).GroupBy(n => (n.Measure, n.Start, n.Voice)))
            foreach (var n in g.OrderByDescending(n => n.Midi).Skip(1)) n.Parts = (int)VoicePart.Accompaniment;
        return "melody";
    }

    static (int count, double length) PulseOf(int beats, int beatType) =>
        beatType == 8 && beats % 3 == 0 && beats > 3 ? (beats / 3, 1.5) : (beats, 4.0 / beatType);

    static List<int> Numbers(IEnumerable<string> lyricNumbers) =>
        lyricNumbers.Select(s => int.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : 0)
            .Where(v => v > 0).Distinct().ToList();

    /// <summary>When the written form carries the verses (each time back through a repeat, D.C. or D.S.
    /// sings the next verse line, as in "Families Can Be Together Forever" or "Go Tell It on the Mountain"),
    /// the played span of each verse, and what follows the last verse (a closing refrain). Otherwise none:
    /// the form is played once for each verse.</summary>
    static (List<TimeSpanQ> spans, TimeSpanQ? tail) WrittenOutVerses(List<PlayedMeasure> played, IReadOnlyDictionary<int, HashSet<string>> measureLyrics, IReadOnlyList<string> lyricNumbers)
    {
        var verses = Numbers(lyricNumbers);
        if (verses.Count < 2) return ([], null);
        // Each measure's verse: how many times the music has gone back so far, or a later verse written
        // out on its own (verse 3 after the repeat that held verses 1 and 2). It never goes down.
        var labels = new int[played.Count];
        var sung = new HashSet<int>();
        var seen = new HashSet<int>();   // lyric lines already met (a refrain's line comes back every time)
        int label = 0, count = verses.Max();
        for (int i = 0; i < played.Count; i++)
        {
            label = Math.Max(label, played[i].Pass);
            var nums = measureLyrics.TryGetValue(played[i].Index, out var ls) ? Numbers(ls) : [];
            if (nums.Count == 1 && nums[0] == label + 2 && !seen.Contains(nums[0])) { label = nums[0] - 1; count = Math.Max(count, nums[0]); }
            seen.UnionWith(nums);
            if (nums.Contains(label + 1)) sung.Add(label + 1);
            labels[i] = label;
        }
        if (!verses.All(sung.Contains)) return ([], null);
        var spans = new List<TimeSpanQ>();
        for (int v = 0; v < count; v++)
        {
            var ms = Enumerable.Range(0, played.Count).Where(i => labels[i] == v).ToList();
            spans.Add(ms.Count == 0 ? new TimeSpanQ(0, 0) : new TimeSpanQ(played[ms[0]].Start, played[ms[^1]].Start + played[ms[^1]].Length));
        }
        var rest = Enumerable.Range(0, played.Count).Where(i => labels[i] >= count).ToList();
        TimeSpanQ? tail = rest.Count == 0 ? null : new TimeSpanQ(played[rest[0]].Start, played[rest[^1]].Start + played[rest[^1]].Length);
        return (spans, tail);
    }

    /// <summary>One measure as played: the written measure, the offset into it play starts from (after a
    /// D.S. sign partway through it), and how many times the music has gone back before it.</summary>
    internal readonly record struct FormStep(int Measure, double From, int Pass);

    /// <summary>What one measure says about the form.</summary>
    sealed class FormMarks
    {
        public bool Forward, Backward, EndingStop, Fine, ToCoda, DaCapo, DalSegno, Segno, CodaSign;
        public int? BackwardTimes;
        public int[]? Ending;
        public HashSet<int>? FineTimes, ToCodaTimes, DaCapoTimes, DalSegnoTimes;
        public string? SegnoLabel, CodaLabel, ToCodaLabel, DalSegnoLabel;
        public double SegnoAt;
    }

    static HashSet<int>? TimeOnly(XElement sound) =>
        sound.Attribute("time-only")?.Value is { Length: > 0 } s
            ? s.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out int v) ? v : 0).Where(v => v > 0).ToHashSet()
            : null;

    /// <summary>Reads the form's marks. Repeats and endings come from <paramref name="formPart"/>; Fine,
    /// D.C., D.S., signs and Coda from any part (they're often written on one staff only, which may be an
    /// optional instrument's).</summary>
    static FormMarks[] ReadForm(IReadOnlyList<List<XElement>> parts, int formPart)
    {
        int n = parts.Count == 0 ? 0 : parts[formPart].Count;
        var marks = new FormMarks[n];
        for (int i = 0; i < n; i++) marks[i] = new FormMarks();
        var length = new double[n];      // how much music each measure holds
        var full = new double[n];        // a whole measure in its meter
        var segnoAfterNotes = new bool[n];
        var soundFine = new bool[n];
        var wordsFine = new bool[n];
        var wordsDaCapo = new bool[n];
        var wordsDalSegno = new bool[n];
        var wordsToCoda = new bool[n];
        var endingFine = new bool[n];

        for (int p = 0; p < parts.Count; p++)
        {
            double divisions = 1, meterFull = 4;
            for (int i = 0; i < Math.Min(n, parts[p].Count); i++)
            {
                var mk = marks[i];
                double t = 0, tMax = 0;
                bool segnoHere = false;
                double segnoAt = 0;
                void Sound(XElement s)
                {
                    if (s.Attribute("segno") is { } sg && !mk.Segno) { mk.Segno = segnoHere = true; mk.SegnoLabel = sg.Value; segnoAt = t; }
                    if (s.Attribute("coda") is { } cd) mk.CodaLabel ??= cd.Value;
                    if (s.Attribute("fine") != null && !mk.Fine) { mk.Fine = soundFine[i] = true; mk.FineTimes = TimeOnly(s); }
                    if (s.Attribute("tocoda") is { } tc && !mk.ToCoda) { mk.ToCoda = true; mk.ToCodaLabel = tc.Value; mk.ToCodaTimes = TimeOnly(s); }
                    if (s.Attribute("dacapo")?.Value == "yes" && !mk.DaCapo) { mk.DaCapo = true; mk.DaCapoTimes = TimeOnly(s); }
                    if (s.Attribute("dalsegno") is { } ds && !mk.DalSegno) { mk.DalSegno = true; mk.DalSegnoLabel = ds.Value; mk.DalSegnoTimes = TimeOnly(s); }
                }
                foreach (var el in parts[p][i].Elements())
                {
                    switch (el.Name.LocalName)
                    {
                        case "attributes":
                            if (el.Element("divisions") is { } dv) divisions = Math.Max(1, MusicXml.ParseDouble(dv.Value, 1));
                            if (el.Element("time") is { } meter && meter.Element("beats") is { } tb)
                                meterFull = Math.Max(1, tb.Value.Split('+').Sum(x => (int)MusicXml.ParseDouble(x.Trim(), 0))) * 4.0 / Math.Max(1, MusicXml.ParseDouble(meter.Element("beat-type")?.Value, 4));
                            break;
                        case "note":
                            if (el.Element("grace") == null && el.Element("chord") == null) t += MusicXml.ParseDouble(el.Element("duration")?.Value) / divisions;
                            tMax = Math.Max(tMax, t);
                            break;
                        case "backup": t = Math.Max(0, t - MusicXml.ParseDouble(el.Element("duration")?.Value) / divisions); break;
                        case "forward": t += MusicXml.ParseDouble(el.Element("duration")?.Value) / divisions; tMax = Math.Max(tMax, t); break;
                        case "sound": Sound(el); break;
                        case "direction":
                        {
                            var words = el.Descendants("words").Select(w => w.Value.Trim()).ToList();
                            // "D.S. 𝄋 al fine" draws the sign as part of the instruction: that isn't where the D.S. goes back to.
                            bool instruction = words.Any(w => w.StartsWith("D.S", StringComparison.OrdinalIgnoreCase) || w.StartsWith("D.C", StringComparison.OrdinalIgnoreCase))
                                || el.Element("sound")?.Attribute("dalsegno") != null || el.Element("sound")?.Attribute("dacapo") != null;
                            bool toCoda = words.Any(w => w.Contains("to Coda", StringComparison.OrdinalIgnoreCase));
                            if (!instruction && !toCoda && el.Descendants("segno").Any() && !mk.Segno) { mk.Segno = segnoHere = true; segnoAt = t; }
                            if (!instruction && !toCoda && el.Descendants("coda").Any()) mk.CodaSign = true;
                            if (words.Any(w => w.Equals("fine", StringComparison.OrdinalIgnoreCase))) wordsFine[i] = true;
                            if (words.Any(w => w.StartsWith("D.C", StringComparison.OrdinalIgnoreCase))) wordsDaCapo[i] = true;
                            if (words.Any(w => w.StartsWith("D.S", StringComparison.OrdinalIgnoreCase))) wordsDalSegno[i] = true;
                            if (toCoda) wordsToCoda[i] = true;
                            if (el.Element("sound") is { } s) Sound(s);
                            break;
                        }
                        case "barline":
                            // An ending printed "2. fine" ends there.
                            if (el.Element("ending") is { } fe && fe.Value.Contains("fine", StringComparison.OrdinalIgnoreCase)) endingFine[i] = true;
                            if (p != formPart) break;
                            if (el.Element("repeat") is { } r)
                            {
                                if (r.Attribute("direction")?.Value == "forward") mk.Forward = true;
                                if (r.Attribute("direction")?.Value == "backward")
                                {
                                    mk.Backward = true;
                                    if (r.Attribute("times") is { } tm && int.TryParse(tm.Value, out int times)) mk.BackwardTimes = times;
                                }
                            }
                            if (el.Element("ending") is { } en)
                            {
                                string type = en.Attribute("type")?.Value ?? "";
                                if (type == "start")
                                {
                                    // The printed text counts too: an ending numbered "1" but printed "1. 2." is taken both times.
                                    static IEnumerable<int> Digits(string? s) => (s ?? "").Split([',', ' ', '.'], StringSplitOptions.RemoveEmptyEntries)
                                        .Select(x => int.TryParse(x, out int v) ? v : 0).Where(v => v > 0);
                                    mk.Ending = Digits(en.Attribute("number")?.Value).Union(Digits(en.Value)).DefaultIfEmpty(1).Distinct().ToArray();
                                }
                                if (type is "stop" or "discontinue") mk.EndingStop = true;
                            }
                            break;
                    }
                }
                length[i] = Math.Max(length[i], tMax);
                full[i] = meterFull;
                if (segnoHere)
                {
                    mk.SegnoAt = segnoAt;
                    segnoAfterNotes[i] = tMax > 0 && segnoAt >= tMax - 1e-6;
                }
            }
        }

        // An ending printed "2. Fine" ends at the ending's last measure.
        for (int i = 0; i < n; i++)
            if (endingFine[i])
            {
                int j = i;
                while (j < n - 1 && !marks[j].EndingStop) j++;
                wordsFine[j] = true;
            }
        // Written as words only (no playback marking): "fine" ends the song after a D.C. or D.S.; "to Coda" goes
        // on to the coda after going back.
        for (int i = 0; i < n; i++)
        {
            if (wordsFine[i] && !soundFine[i]) marks[i].Fine = true;
            if (wordsToCoda[i] && !marks[i].ToCoda) marks[i].ToCoda = true;
        }
        // "D.C." or "D.S." as words goes back when the song can end after it: it's the last measure, or there's
        // a Fine or a Coda. Otherwise the music after it is written out already ("Every Star Is Different").
        bool canEnd = marks.Any(m => m.Fine || m.ToCoda || m.CodaLabel != null);
        for (int i = 0; i < n; i++)
        {
            var mk = marks[i];
            bool follow = canEnd || i == n - 1;
            if (follow && wordsDaCapo[i] && !mk.DaCapo && !mk.DalSegno) mk.DaCapo = true;
            if (follow && wordsDalSegno[i] && !mk.DalSegno && !mk.DaCapo) mk.DalSegno = true;
            // A sign written after a measure's notes marks where the next music starts. When this measure is the
            // second, short part of a bar split in two (a pickup on its own, as in "Mother, Tell Me the Story"),
            // that's this measure's start; otherwise it's the start of the next measure.
            if (segnoAfterNotes[i])
            {
                bool shortPickup = length[i] < full[i] - 1e-6
                    && (i == 0 || Math.Abs(length[i - 1] + length[i] - full[i]) < 1e-6)
                    && !(i + 1 < n && Math.Abs(length[i] + length[i + 1] - full[i]) < 1e-6 && i > 0 && Math.Abs(length[i - 1] - full[i]) < 1e-6);
                mk.SegnoAt = 0;
                if (!shortPickup && i + 1 < n)
                {
                    mk.Segno = false;
                    marks[i + 1].Segno = true;
                    marks[i + 1].SegnoLabel ??= mk.SegnoLabel;
                    marks[i + 1].SegnoAt = 0;
                }
            }
        }
        return marks;
    }

    /// <summary>The order measures are played in: repeats (with as many passes as their numbered endings
    /// call for), D.C. and D.S. (with "time-only", as when the D.C. is how the song goes on to its next
    /// verse), Fine and To Coda. After a plain D.C. or D.S. the repeats aren't taken again and the last
    /// ending is played, as is usual.</summary>
    internal static List<FormStep> PlayForm(List<XElement> measures, IReadOnlyDictionary<int, HashSet<string>>? lyrics = null,
        IReadOnlyList<List<XElement>>? allParts = null, int formPart = 0)
    {
        int n = measures.Count;
        // A plain repeat around the whole song, over several verse lines, is sung once for each verse.
        int firstWords = lyrics is { Count: > 0 } ? lyrics.Keys.Min() : int.MaxValue;
        int VersesIn(int from, int to) => lyrics == null ? 0 : Enumerable.Range(from, to - from + 1)
            .Where(i => lyrics.TryGetValue(i, out var l) && l.Count > 1).SelectMany(i => lyrics[i]).Distinct().Count();
        var steps = new List<FormStep>();
        if (n == 0) return steps;
        var mk = allParts == null ? ReadForm([measures], 0) : ReadForm(allParts, formPart);
        bool looping = mk.Any(m => m.FineTimes != null || m.ToCodaTimes != null || m.DaCapoTimes != null || m.DalSegnoTimes != null);

        // Numbered endings that follow one another form a group; note each ending's last measure.
        var group = Enumerable.Repeat(-1, n).ToArray();      // for every measure inside an ending
        var endOf = new int[n];
        var groupNums = new Dictionary<int, HashSet<int>>();
        var lastEnding = new Dictionary<int, int>();
        int current = -1, lastStop = -2;
        for (int i = 0; i < n; i++)
        {
            if (mk[i].Ending is not { } nums) continue;
            if (!(current >= 0 && i == lastStop + 1)) current = i;
            int j = i;
            while (j < n - 1 && !mk[j].EndingStop) j++;
            endOf[i] = j;
            for (int k = i; k <= j; k++) group[k] = current;
            if (!groupNums.TryGetValue(current, out var set)) groupNums[current] = set = [];
            set.UnionWith(nums);
            lastEnding[current] = i;
            lastStop = j;
        }
        int lastJump = Enumerable.Range(0, n).Where(i => mk[i].DaCapo || mk[i].DalSegno).DefaultIfEmpty(-1).Max();

        (int, double) SegnoTarget(string? label, int from)
        {
            var segnos = Enumerable.Range(0, n).Where(i => mk[i].Segno).ToList();
            int s = segnos.FirstOrDefault(i => label != null && mk[i].SegnoLabel == label, -1);
            if (s < 0) s = segnos.LastOrDefault(i => i <= from, -1);
            if (s < 0) s = segnos.FirstOrDefault(-1);
            return s < 0 ? (0, 0) : (s, mk[s].SegnoAt);
        }
        int CodaTarget(string? label, int from)
        {
            int c = Enumerable.Range(0, n).FirstOrDefault(i => label != null && mk[i].CodaLabel == label, -1);
            if (c < 0) c = Enumerable.Range(Math.Max(from, lastJump) + 1, Math.Max(0, n - Math.Max(from, lastJump) - 1)).FirstOrDefault(i => mk[i].CodaSign || mk[i].CodaLabel != null, -1);
            if (c < 0 && lastJump > from) c = lastJump + 1;
            return c;
        }

        var visits = new int[n];
        var arrivals = new Dictionary<int, int>();
        var backCount = new Dictionary<int, int>();
        int at = 0, repeatStart = 0, pass = 0, jumps = 0;
        double from = 0;
        bool plainJumped = false;
        int[]? visitedBefore = null;                         // at the plain jump: how often each measure had been played
        Dictionary<int, int>? arrivedBefore = null;          // and each ending group reached
        while (at < n && steps.Count < n * 24)
        {
            var m = mk[at];
            if (m.Ending is { } endingNums)
            {
                int g = group[at];
                if (at == g) arrivals[g] = arrivals.GetValueOrDefault(g) + 1;
                int p = arrivals.GetValueOrDefault(g);
                // After a plain D.C. or D.S., endings already sung go straight to the last one; endings met for the
                // first time (in a coda, say) are taken in turn.
                bool sungBefore = plainJumped && arrivedBefore!.GetValueOrDefault(g) > 0;
                bool take = sungBefore || !groupNums[g].Contains(p) ? at == lastEnding[g] : endingNums.Contains(p);
                if (!take) { at = endOf[at] + 1; from = 0; continue; }
            }
            if (m.Forward) repeatStart = at;
            int time = ++visits[at];
            steps.Add(new FormStep(at, from, pass));
            from = 0;
            bool afterJump = jumps > 0;

            if (m.Fine && (m.FineTimes?.Contains(time) ?? afterJump)) break;
            if (m.ToCoda && (m.ToCodaTimes?.Contains(time) ?? afterJump) && CodaTarget(m.ToCodaLabel, at) is int coda and > 0 && coda > at)
            {
                at = coda;
                continue;
            }
            if (m.DaCapo || m.DalSegno)
            {
                var times = m.DaCapo ? m.DaCapoTimes : m.DalSegnoTimes;
                if (times?.Contains(time) ?? (looping || jumps == 0))
                {
                    jumps++; pass++;
                    // A jump from inside an ending keeps that ending group's count, so the next time through
                    // takes its next ending; every other repeat starts over.
                    if (!looping && visitedBefore == null) { visitedBefore = (int[])visits.Clone(); arrivedBefore = new Dictionary<int, int>(arrivals); }
                    int keep = group[at];
                    foreach (var k in arrivals.Keys.ToList()) if (k != keep) arrivals[k] = 0;
                    backCount.Clear();
                    plainJumped = !looping;
                    (at, from) = m.DaCapo ? (0, 0.0) : SegnoTarget(m.DalSegnoLabel, at);
                    repeatStart = at;
                    continue;
                }
            }
            if (m.Backward && !(plainJumped && visitedBefore![at] > 0))
            {
                int g = group[at];
                bool again;
                if (g >= 0) again = arrivals.GetValueOrDefault(g) < groupNums[g].Max();   // more endings to come
                else
                {
                    int done = backCount.GetValueOrDefault(at) + 1;
                    int times = m.BackwardTimes ?? (repeatStart <= firstWords ? Math.Max(2, VersesIn(repeatStart, at)) : 2);
                    again = done < times;
                    backCount[at] = again ? done : 0;
                }
                if (again) { pass++; at = repeatStart; continue; }
                repeatStart = at + 1;
            }
            at++;
        }
        return steps;
    }

    /// <summary>The written measures in played order (see <see cref="PlayForm"/>).</summary>
    internal static List<int> PlayOrder(List<XElement> measures) => PlayForm(measures).Select(s => s.Measure).ToList();

    static int CompareVerse(string a, string b)
    {
        bool na = double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x);
        bool nb = double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y);
        if (na && nb) return x.CompareTo(y);
        if (na != nb) return na ? -1 : 1;
        return string.CompareOrdinal(a, b);
    }
}
