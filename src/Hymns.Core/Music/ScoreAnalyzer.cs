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

/// <summary>A measure as it is played: which written measure, when it starts and how long it lasts.</summary>
public sealed record PlayedMeasure(int Index, double Start, double Length);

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

    public static ScoreInfo Analyze(XDocument doc) => Analyze(doc, out _);

    /// <summary>Analyzes the score; <paramref name="noteParts"/> maps each pitched note element to its voice parts.</summary>
    public static ScoreInfo Analyze(XDocument doc, out Dictionary<XElement, VoicePart> noteParts)
    {
        var root = doc.Root!;
        var parts = root.Elements("part").ToList();
        var notes = new List<RawNote>();
        var measureLen = new List<double>();
        int keyFifths = 0; bool minor = false, haveKey = false;
        int beats = 4, beatType = 4; bool haveTime = false;
        double? bpm = null;
        var introMarks = new List<(int measure, double t, bool start)>();
        var fermataMarks = new List<(int measure, double start, double dur)>();
        var lyricNums = new SortedSet<string>(Comparer<string>.Create(CompareVerse));
        var stacked = new HashSet<string>();   // lyric lines that share notes with another line: the verses
        // The introduction brackets are on the hymn's own first part (a descant above it is its own part).
        int introPart = Math.Max(0, parts.FindIndex(p => !ScoreTransforms.IsDescant(p)));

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
                            if (!haveTime && el.Element("time") is { } time && time.Element("beats") is { } b)
                            {
                                beats = (int)Math.Max(1, MusicXml.ParseDouble(b.Value.Split('+')[0], 4));
                                beatType = (int)Math.Max(1, MusicXml.ParseDouble(time.Element("beat-type")?.Value, 4));
                                haveTime = true;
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
                            if (pi == introPart)
                                foreach (var w in el.Descendants("words"))
                                {
                                    if (w.Value.Contains(IntroStart)) introMarks.Add((mi, t, true));
                                    if (w.Value.Contains(IntroEnd)) introMarks.Add((mi, t, false));
                                }
                            if (bpm == null && el.Element("sound")?.Attribute("tempo") is { } tempo && MusicXml.ParseDouble(tempo.Value) is > 0 and var tv) bpm = tv;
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
                            if (bpm == null && el.Attribute("tempo") is { } st && MusicXml.ParseDouble(st.Value) is > 0 and var sv) bpm = sv;
                            break;
                    }
                }
                while (measureLen.Count <= mi) measureLen.Add(0);
                measureLen[mi] = Math.Max(measureLen[mi], maxT);
            }
        }
        double fullMeasure = beats * 4.0 / beatType;
        for (int i = 0; i < measureLen.Count; i++) if (measureLen[i] <= 0) measureLen[i] = fullMeasure;

        string layout = AssignParts(notes);

        // Played order (repeats and first/second endings).
        var first = parts.Count > 0 ? parts[0].Elements("measure").ToList() : [];
        var order = PlayOrder(first);
        var played = new List<PlayedMeasure>();
        var firstPlay = new Dictionary<int, double>();
        double clock = 0;
        foreach (int m in order)
        {
            double len = m < measureLen.Count ? measureLen[m] : fullMeasure;
            played.Add(new PlayedMeasure(m, clock, len));
            firstPlay.TryAdd(m, clock);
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
                double T = pm.Start + n.Start;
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

        // Introduction brackets → played time.
        var intro = new List<TimeSpanQ>();
        double? openStart = null;
        foreach (var (m, t, isStart) in introMarks.OrderBy(x => x.measure).ThenBy(x => x.t))
        {
            if (!firstPlay.TryGetValue(m, out double ms)) continue;
            if (isStart) openStart ??= ms + t;
            else if (openStart != null)
            {
                double end = ms + t;
                // An end mark at the very start of a measure means "through the previous note".
                if (end > openStart) intro.Add(new TimeSpanQ(openStart.Value, end));
                openStart = null;
            }
        }

        // Fermatas: hold the note about 1¾ times as long, as a congregation would, and move
        // everything after it later.
        var fermatas = new Dictionary<(int measure, double start), double>();
        foreach (var (fm, fs, fd) in fermataMarks)
            fermatas[(fm, fs)] = Math.Max(fermatas.GetValueOrDefault((fm, fs)), fd);
        var holds = new List<(double end, double extra)>();
        foreach (var pm in played)
            foreach (var ((m, start), dur) in fermatas)
                if (m == pm.Index) holds.Add((pm.Start + start + dur, Math.Max(dur * 0.75, 0.5)));
        holds.Sort();
        if (holds.Count > 0)
        {
            double Shift(double t) { double s = t; foreach (var (end, extra) in holds) if (end <= t + 1e-6) s += extra; return s; }
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                double t0 = Shift(e.T), t1 = Shift(e.T + e.D);
                events[i] = e with { T = Math.Round(t0, 4), D = Math.Round(t1 - t0, 4) };
            }
            for (int i = 0; i < played.Count; i++)
            {
                var pm = played[i];
                double s0 = Shift(pm.Start), s1 = Shift(pm.Start + pm.Length);
                played[i] = pm with { Start = s0, Length = s1 - s0 };
            }
            for (int i = 0; i < intro.Count; i++) intro[i] = new TimeSpanQ(Shift(intro[i].Start), Shift(intro[i].End));
        }

        noteParts = notes.ToDictionary(n => n.El, n => (VoicePart)n.Parts);
        return new ScoreInfo
        {
            KeyFifths = keyFifths, Minor = minor, Beats = beats, BeatType = beatType,
            Bpm = bpm is > 20 and < 400 ? bpm.Value : 90,
            Layout = layout,
            // A line of words that never shares notes with another (when others do) is sung by everyone,
            // such as a closing "Lullaby, lullaby…" after the verses: it isn't a verse of its own.
            LyricNumbers = stacked.Count > 0 ? lyricNums.Where(stacked.Contains).ToList() : lyricNums.ToList(),
            Events = events,
            Measures = played,
            WrittenMeasureCount = measureLen.Count,
            Introduction = intro,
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

    /// <summary>Order measures are played in, following repeat signs and numbered endings.</summary>
    internal static List<int> PlayOrder(List<XElement> measures)
    {
        int n = measures.Count;
        var order = new List<int>(n);
        if (n == 0) return order;
        var passes = new Dictionary<int, int>();
        int repeatStart = 0, pass = 1, i = 0, guard = n * 8;
        bool jumpedBack = false;
        while (i < n && order.Count < guard)
        {
            var m = measures[i];
            var barlines = m.Elements("barline").ToList();
            var endingStart = barlines.SelectMany(b => b.Elements("ending")).FirstOrDefault(e => e.Attribute("type")?.Value == "start");
            if (endingStart != null)
            {
                var nums = (endingStart.Attribute("number")?.Value ?? "1")
                    .Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out int v) ? v : 1).ToList();
                if (!nums.Contains(pass))
                {
                    // Skip to just after this ending finishes.
                    int j = i;
                    while (j < n && !measures[j].Elements("barline").SelectMany(b => b.Elements("ending"))
                               .Any(e => e.Attribute("type")?.Value is "stop" or "discontinue")) j++;
                    i = j + 1;
                    continue;
                }
            }
            if (barlines.Any(b => b.Element("repeat")?.Attribute("direction")?.Value == "forward"))
            {
                if (!jumpedBack) pass = 1;
                repeatStart = i;
            }
            jumpedBack = false;
            order.Add(i);
            var back = barlines.Select(b => b.Element("repeat")).FirstOrDefault(r => r?.Attribute("direction")?.Value == "backward");
            if (back != null)
            {
                int times = (int)MusicXml.ParseDouble(back.Attribute("times")?.Value, 2);
                passes.TryGetValue(i, out int done);
                if (done + 1 < times)
                {
                    passes[i] = done + 1;
                    pass = done + 2;
                    jumpedBack = true;
                    i = repeatStart;
                    continue;
                }
                pass = 1;
                repeatStart = i + 1;
            }
            i++;
        }
        return order;
    }

    static int CompareVerse(string a, string b)
    {
        bool na = double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x);
        bool nb = double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y);
        if (na && nb) return x.CompareTo(y);
        if (na != nb) return na ? -1 : 1;
        return string.CompareOrdinal(a, b);
    }
}
