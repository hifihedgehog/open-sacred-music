using System.Xml.Linq;

namespace Hymns.Core.Music;

/// <summary>Changes made to a score before it is drawn: verses, key, melody-only and part focus.
/// Each method changes the document in place.</summary>
public static class ScoreTransforms
{
    public const string DimColor = "#A9ADB1";

    /// <summary>Keeps only the lyric lines whose verse number is in <paramref name="keep"/>.</summary>
    public static void KeepVerses(XDocument doc, IReadOnlyCollection<string> keep, IReadOnlyCollection<string>? verses = null)
    {
        var set = new HashSet<string>(keep);
        var verseSet = verses == null ? null : new HashSet<string>(verses);
        // A descant's words are its own (numbered apart from the verses), and lines sung by everyone
        // (not verses) are sung whichever verse is chosen: both stay.
        foreach (var part in doc.Root!.Elements("part").Where(p => !IsDescant(p)))
            foreach (var ly in part.Descendants("lyric").ToList())
            {
                string num = ly.Attribute("number")?.Value ?? "1";
                if (!set.Contains(num) && (verseSet == null || verseSet.Contains(num))) ly.Remove();
            }
    }

    /// <summary>Tempo marks and other markings that belong to the whole song but sit on a descant part (the top
    /// part in the file) move to the first other part, so they still show where the descant isn't drawn.
    /// The descant's own label ("Optional descant") stays with it.</summary>
    public static void MoveSongMarkingsOffDescant(XDocument doc)
    {
        var parts = doc.Root!.Elements("part").ToList();
        var main = parts.FirstOrDefault(p => !IsDescant(p));
        if (main == null) return;
        var mainMeasures = main.Elements("measure").ToList();
        foreach (var part in parts.Where(IsDescant))
        {
            var measures = part.Elements("measure").ToList();
            int firstSung = measures.FindIndex(m => m.Elements("note").Any(n => n.Element("rest") == null));
            for (int i = 0; i < measures.Count && i < mainMeasures.Count; i++)
            {
                // Only measures where the descant doesn't sing: a marking where it sings is its own.
                if (measures[i].Elements("note").Any(n => n.Element("rest") == null)) continue;
                foreach (var dir in measures[i].Elements("direction").ToList())
                {
                    if (dir.Descendants("words").Any(w => w.Value.Contains("descant", StringComparison.OrdinalIgnoreCase)))
                    {
                        // The descant's own label goes where it starts singing (that line shows the descant).
                        if (firstSung > i)
                        {
                            dir.Remove();
                            var at = measures[firstSung].Elements().FirstOrDefault(e => e.Name.LocalName is "note" or "backup" or "forward");
                            if (at != null) at.AddBeforeSelf(dir); else measures[firstSung].Add(dir);
                        }
                        continue;
                    }
                    dir.Remove();
                    var target = mainMeasures[i];
                    var firstNote = target.Elements().FirstOrDefault(e => e.Name.LocalName is "note" or "backup" or "forward");
                    if (firstNote != null) firstNote.AddBeforeSelf(dir); else target.Add(dir);
                }
            }
        }
    }

    /// <summary>True for an optional descant or obbligato: a part named so in the score's part list.</summary>
    public static bool IsDescant(XElement part)
    {
        string? id = part.Attribute("id")?.Value;
        var sp = part.Document?.Root?.Element("part-list")?.Elements("score-part").FirstOrDefault(s => s.Attribute("id")?.Value == id);
        string name = (sp?.Element("part-name")?.Value ?? "") + " " + (sp?.Element("part-abbreviation")?.Value ?? "");
        return name.Contains("descant", StringComparison.OrdinalIgnoreCase) || name.Contains("obbligato", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Moves the whole score by a change of key of <paramref name="fifthsDelta"/> fifths
    /// (e.g. +2 = up a whole step, C → D). <paramref name="octave"/>: 0 nearest, 1 up, -1 down.
    /// A key change partway through that would pass seven sharps or flats is written in the enharmonic
    /// key instead (E♯ major → F major), and the notes after it are spelled to match.</summary>
    public static void Transpose(XDocument doc, int fifthsDelta, int octave = 0)
    {
        if (fifthsDelta == 0 && octave == 0) return;
        var (letters, semis) = Keys.Interval(fifthsDelta, octave);

        foreach (var part in doc.Root!.Elements("part"))
        {
            // Same pitches, one letter up (key written 12 fifths flatter) or down (12 fifths sharper).
            int shift = 0;
            foreach (var el in part.Elements("measure").SelectMany(m => m.Descendants()))
            {
                switch (el.Name.LocalName)
                {
                    case "key" when el.Element("fifths") is { } f:
                    {
                        int nf = (int)MusicXml.ParseDouble(f.Value) + fifthsDelta;
                        shift = 0;
                        if (nf > 7) { nf -= 12; shift = 1; }
                        else if (nf < -7) { nf += 12; shift = -1; }
                        f.Value = nf.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        break;
                    }
                    case "note" when el.Element("pitch") is { } pitch:
                    {
                        var (step, alter, oct) = Move(pitch.Element("step")!.Value, MusicXml.ParseDouble(pitch.Element("alter")?.Value), (int)MusicXml.ParseDouble(pitch.Element("octave")?.Value, 4), letters + shift, semis);
                        pitch.Element("step")!.Value = step;
                        pitch.Element("octave")!.Value = oct.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        SetAlter(pitch, alter, "alter", "step");
                        if (el.Element("accidental") is { } acc) acc.Value = MusicXml.AccidentalName(alter);
                        break;
                    }
                    case "harmony":
                        MoveChordTone(el.Element("root"), "root-step", "root-alter", letters + shift, semis);
                        MoveChordTone(el.Element("bass"), "bass-step", "bass-alter", letters + shift, semis);
                        break;
                }
            }
        }
    }

    static (string step, int alter, int octave) Move(string step, double alter, int octave, int letters, int semis)
    {
        int idx = MusicXml.StepIndex(step) + octave * 7 + letters;
        int newOct = (int)Math.Floor(idx / 7.0);
        int newStep = idx - newOct * 7;
        int midi = MusicXml.Midi(step, alter, octave) + semis;
        int natural = (newOct + 1) * 12 + MusicXml.StepSemitone(newStep);
        return (MusicXml.StepName(newStep), midi - natural, newOct);
    }

    static void MoveChordTone(XElement? tone, string stepName, string alterName, int letters, int semis)
    {
        var s = tone?.Element(stepName);
        if (tone == null || s == null) return;
        var (step, alter, _) = Move(s.Value, MusicXml.ParseDouble(tone.Element(alterName)?.Value), 4, letters, semis);
        s.Value = step;
        SetAlter(tone, alter, alterName, stepName);
    }

    static void SetAlter(XElement parent, int alter, string alterName, string afterName)
    {
        var a = parent.Element(alterName);
        if (alter == 0) { a?.Remove(); return; }
        if (a == null) { a = new XElement(alterName); parent.Element(afterName)!.AddAfterSelf(a); }
        a.Value = alter.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Shows only the tune: the melody staff, its top voice, and the top note of any chord.
    /// Words stay with the tune.</summary>
    public static void MelodyOnly(XDocument doc)
    {
        ScoreAnalyzer.Analyze(doc, out var noteParts);
        var root = doc.Root!;
        var parts = root.Elements("part").ToList();
        if (parts.Count == 0) return;

        // Which (part, staff) holds the melody?
        var melodyNote = noteParts.FirstOrDefault(kv => kv.Value.HasFlag(VoicePart.Soprano)).Key;
        var melodyPart = melodyNote?.Ancestors("part").FirstOrDefault() ?? parts[0];
        int melodyStaff = (int)MusicXml.ParseDouble(melodyNote?.Element("staff")?.Value, 1);

        // Drop the other parts.
        string? keepId = melodyPart.Attribute("id")?.Value;
        foreach (var p in parts.Where(p => p != melodyPart)) p.Remove();
        foreach (var sp in root.Element("part-list")?.Elements("score-part").ToList() ?? [])
            if (sp.Attribute("id")?.Value != keepId) sp.Remove();
        foreach (var pg in root.Element("part-list")?.Elements("part-group").ToList() ?? []) pg.Remove();

        string? topVoice = melodyPart.Descendants("note")
            .Where(n => n.Element("rest") == null && (int)MusicXml.ParseDouble(n.Element("staff")?.Value, 1) == melodyStaff && noteParts.TryGetValue(n, out var vp) && vp.HasFlag(VoicePart.Soprano))
            .Select(n => n.Element("voice")?.Value).FirstOrDefault() ?? "1";

        foreach (var measure in melodyPart.Elements("measure"))
        {
            // A measure is a series of runs (one voice each) separated by <backup>. Keep the tune's
            // run(s); from the others keep only things that aren't notes or timing.
            var runs = new List<List<XElement>> { new() };
            foreach (var c in measure.Elements().ToList())
            {
                if (c.Name.LocalName == "backup") runs.Add([c]); else runs[^1].Add(c);
            }
            bool IsTune(XElement n) => (int)MusicXml.ParseDouble(n.Element("staff")?.Value, 1) == melodyStaff && (n.Element("voice")?.Value ?? "1") == topVoice;
            var tuneRuns = runs.Where(r => r.Any(e => e.Name.LocalName == "note" && e.Element("chord") == null && IsTune(e))).ToList();
            if (tuneRuns.Count == 0) tuneRuns.Add(runs[0]);
            foreach (var run in runs)
            {
                bool tune = tuneRuns.Contains(run);
                foreach (var e in run)
                {
                    string name = e.Name.LocalName;
                    if (name == "backup") { e.Remove(); continue; }
                    if (tune)
                    {
                        if (name == "note" && !IsTune(e) && e.Element("chord") == null && e.Element("rest") == null) e.Remove();
                        else if (name == "direction" && e.Element("staff") is { } s && (int)MusicXml.ParseDouble(s.Value, 1) != melodyStaff) e.Remove();
                    }
                    else if (name is "note" or "forward" or "direction" or "harmony" or "figured-bass") e.Remove();
                }
            }
            ReduceChordsToTop(measure);
            foreach (var n in measure.Elements("note")) n.Element("staff")?.Remove();
            foreach (var at in measure.Elements("attributes"))
            {
                at.Element("staves")?.Remove();
                foreach (var e in at.Elements().Where(e => e.Attribute("number") is { } num && num.Value != melodyStaff.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList())
                    if (e.Name.LocalName is "clef" or "staff-details" or "transpose") e.Remove();
                foreach (var e in at.Elements().Where(e => e.Name.LocalName is "clef" or "staff-details")) e.Attribute("number")?.Remove();
            }
        }
    }

    static void ReduceChordsToTop(XElement measure)
    {
        var notes = measure.Elements("note").ToList();
        for (int i = 0; i < notes.Count; i++)
        {
            if (notes[i].Element("chord") != null) continue;
            var group = new List<XElement> { notes[i] };
            while (i + 1 < notes.Count && notes[i + 1].Element("chord") != null) group.Add(notes[++i]);
            if (group.Count < 2) continue;
            var pitched = group.Where(n => n.Element("pitch") != null).ToList();
            if (pitched.Count < 2) continue;
            var top = pitched.OrderByDescending(n => MusicXml.Midi(n.Element("pitch")!) ?? 0).First();
            var head = group[0];
            if (top != head)
            {
                // The first note carries the words, beams and timing; give them to the top note.
                foreach (var ly in head.Elements("lyric").ToList()) { ly.Remove(); top.Add(ly); }
                foreach (var bm in head.Elements("beam").ToList()) { bm.Remove(); (top.Element("notations") ?? top.Elements().Last()).AddBeforeSelf(bm); }
                top.Element("chord")?.Remove();
                head.AddBeforeSelf(new XElement(top));
                top.Remove();
            }
            foreach (var n in group.Where(n => n != top)) n.Remove();
        }
    }

    /// <summary>Keeps only the notes of <paramref name="keep"/> (e.g. tenor and bass): staves and parts with
    /// none of them are removed, other voices dropped, chords reduced, and words moved onto the kept notes.</summary>
    public static void KeepParts(XDocument doc, VoicePart keep)
    {
        if (keep == VoicePart.None) return;
        ScoreAnalyzer.Analyze(doc, out var noteParts);
        // Cue and grace notes aren't voice parts: leave them as they are.
        bool Kept(XElement n) => n.Element("rest") == null && (noteParts.TryGetValue(n, out var p) ? (p & keep) != 0 : n.Element("cue") != null || n.Element("grace") != null);
        var root = doc.Root!;

        // Words on notes about to go (often on the women's staff, which may be its own part) move to a kept
        // note sounding at the same moment, so men's parts still have every verse under them.
        var lostWords = new Dictionary<(int Measure, double At), List<XElement>>();
        foreach (var part in root.Elements("part"))
        {
            int mi = 0;
            foreach (var measure in part.Elements("measure"))
            {
                foreach (var (n, at) in Onsets(measure))
                    if (n.Elements("lyric").Any() && !Kept(n))
                        lostWords.TryAdd((mi, at), n.Elements("lyric").Select(l => new XElement(l)).ToList());
                mi++;
            }
        }

        // Parts with nothing to keep go entirely.
        foreach (var part in root.Elements("part").ToList())
        {
            if (part.Descendants("note").Any(Kept)) continue;
            string? id = part.Attribute("id")?.Value;
            part.Remove();
            root.Element("part-list")?.Elements("score-part").FirstOrDefault(sp => sp.Attribute("id")?.Value == id)?.Remove();
        }
        foreach (var pg in root.Element("part-list")?.Elements("part-group").ToList() ?? []) pg.Remove();

        foreach (var part in root.Elements("part"))
        {
            // A part with several staves keeps only the staves that have kept notes.
            var keptStaves = part.Descendants("note").Where(Kept).Select(n => (int)MusicXml.ParseDouble(n.Element("staff")?.Value, 1)).ToHashSet();
            double partDivisions = 1;
            int measureIndex = -1;
            foreach (var measure in part.Elements("measure"))
            {
                measureIndex++;
                if (measure.Element("attributes")?.Element("divisions") is { } pdv) partDivisions = Math.Max(1, MusicXml.ParseDouble(pdv.Value, 1));
                double lengthBefore = MeasureLength(measure);
                // Runs (voices) separated by <backup>.
                var runs = new List<List<XElement>> { new() };
                foreach (var c in measure.Elements().ToList())
                {
                    if (c.Name.LocalName == "backup") runs.Add([c]); else runs[^1].Add(c);
                }
                var startOf = Onsets(measure);

                var keepRuns = runs.Where(r => r.Any(e => e.Name.LocalName == "note" && Kept(e)
                                                     && keptStaves.Contains((int)MusicXml.ParseDouble(e.Element("staff")?.Value, 1)))).ToList();
                bool anyKept = keepRuns.Count > 0;
                if (!anyKept)
                {
                    // Nothing sounds here for these parts: keep the first run as a rest of the same length.
                    keepRuns.Add(runs[0]);
                }
                foreach (var run in runs)
                {
                    bool keepRun = keepRuns.Contains(run);
                    foreach (var e in run)
                    {
                        if (!keepRun && e.Name.LocalName is "note" or "forward" or "direction" or "harmony" or "figured-bass" or "backup") e.Remove();
                    }
                }
                // Backups: none before the first remaining run, one before each later run.
                bool first = true;
                foreach (var run in keepRuns)
                {
                    var b = run.FirstOrDefault(e => e.Name.LocalName == "backup" && e.Parent != null);
                    if (first) b?.Remove();
                    first = false;
                }
                // Chords and single notes: drop what isn't kept, keeping the rhythm.
                var notes = measure.Elements("note").ToList();
                for (int i = 0; i < notes.Count; i++)
                {
                    if (notes[i].Element("chord") != null) continue;
                    var group = new List<XElement> { notes[i] };
                    while (i + 1 < notes.Count && notes[i + 1].Element("chord") != null) group.Add(notes[++i]);
                    if (group[0].Element("rest") != null) continue;
                    var kept = group.Where(Kept).ToList();
                    var head = group[0];
                    if (kept.Count == 0)
                    {
                        // Becomes a rest of the same length.
                        foreach (var n in group.Skip(1)) n.Remove();
                        foreach (var name in new[] { "pitch", "tie", "stem", "beam", "lyric", "accidental", "notehead" })
                            foreach (var x in head.Elements(name).ToList()) x.Remove();
                        head.Element("notations")?.Elements().Where(x => x.Name.LocalName is "tied" or "slur").Remove();
                        if (head.Element("rest") == null) head.Element("duration")?.AddBeforeSelf(new XElement("rest"));
                        continue;
                    }
                    if (!kept.Contains(head))
                    {
                        var top = kept[0];
                        foreach (var ly in head.Elements("lyric").ToList()) { ly.Remove(); top.Add(ly); }
                        foreach (var bm in head.Elements("beam").ToList()) { bm.Remove(); (top.Element("notations") ?? top.Elements().Last()).AddBeforeSelf(bm); }
                        top.Element("chord")?.Remove();
                        var moved = new XElement(top);
                        if (startOf.TryGetValue(head, out double headAt)) startOf[moved] = headAt;
                        head.AddBeforeSelf(moved);
                        top.Remove();
                        foreach (var n in group.Where(n => n != head && n != top && !kept.Contains(n))) n.Remove();
                        head.Remove();
                    }
                    else foreach (var n in group.Where(n => !kept.Contains(n))) n.Remove();
                }
                // Words from removed notes go to the kept note at the same moment, if it has none.
                foreach (var n in measure.Elements("note").Where(n => n.Element("rest") == null && !n.Elements("lyric").Any() && n.Element("chord") == null))
                    if (startOf.TryGetValue(n, out double at) && lostWords.Remove((measureIndex, at), out var lyrics))
                        AddLyrics(n, lyrics);
                // Never lose time: pad a measure that came out shorter (e.g. a part written across two voices).
                double lengthAfter = MeasureLength(measure);
                if (lengthAfter < lengthBefore - 1e-6)
                {
                    var pad = new XElement("forward", new XElement("duration", (lengthBefore - lengthAfter).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    var barline = measure.Elements("barline").FirstOrDefault(b => b.Attribute("location")?.Value != "left");
                    if (barline != null) barline.AddBeforeSelf(pad); else measure.Add(pad);
                }
                // Drop other staves' leftovers in multi-staff parts.
                if (keptStaves.Count > 0)
                    foreach (var n in measure.Elements("note").ToList())
                        if (!keptStaves.Contains((int)MusicXml.ParseDouble(n.Element("staff")?.Value, 1)) && anyKept) n.Remove();
            }
            if (keptStaves.Count == 1)
                foreach (var at in part.Descendants("attributes"))
                {
                    int only = keptStaves.First();
                    at.Element("staves")?.Remove();
                    foreach (var e in at.Elements().Where(e => e.Name.LocalName is "clef" or "staff-details" && e.Attribute("number") is { } num && num.Value != only.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList()) e.Remove();
                    foreach (var e in at.Elements().Where(e => e.Name.LocalName is "clef" or "staff-details")) e.Attribute("number")?.Remove();
                }
            if (keptStaves.Count == 1) foreach (var n in part.Descendants("note")) n.Element("staff")?.Remove();
        }
    }

    /// <summary>When each note in a measure starts, in quarter notes from the barline (grace notes left out).</summary>
    static Dictionary<XElement, double> Onsets(XElement measure)
    {
        double t = 0, last = 0, div = 1;
        var startOf = new Dictionary<XElement, double>();
        // Divisions carry over from earlier measures; find the latest one at or before this measure.
        for (var m = measure; m != null; m = m.ElementsBeforeSelf("measure").LastOrDefault())
            if (m.Element("attributes")?.Element("divisions") is { } d0) { div = Math.Max(1, MusicXml.ParseDouble(d0.Value, 1)); break; }
        foreach (var e in measure.Elements())
        {
            switch (e.Name.LocalName)
            {
                case "attributes": if (e.Element("divisions") is { } dv) div = Math.Max(1, MusicXml.ParseDouble(dv.Value, 1)); break;
                case "backup": t -= MusicXml.ParseDouble(e.Element("duration")?.Value) / div; break;
                case "forward": t += MusicXml.ParseDouble(e.Element("duration")?.Value) / div; break;
                case "note":
                    if (e.Element("grace") != null) break;
                    double s = e.Element("chord") != null ? last : t;
                    if (e.Element("chord") == null) { last = s; t += MusicXml.ParseDouble(e.Element("duration")?.Value) / div; }
                    startOf[e] = Math.Round(s, 4);
                    break;
            }
        }
        return startOf;
    }

    /// <summary>Adds lyrics to a note, before its notations-free tail as MusicXML orders them.</summary>
    static void AddLyrics(XElement note, List<XElement> lyrics)
    {
        // <lyric> follows <notations> and comes before <play>/<listen>.
        var before = note.Elements().FirstOrDefault(x => x.Name.LocalName is "play" or "listen");
        foreach (var ly in lyrics)
        {
            var copy = new XElement(ly);
            if (before != null) before.AddBeforeSelf(copy); else note.Add(copy);
        }
    }

    /// <summary>A measure's length in its own divisions (the furthest point any voice reaches).</summary>
    static double MeasureLength(XElement measure)
    {
        double t = 0, max = 0;
        foreach (var e in measure.Elements())
        {
            switch (e.Name.LocalName)
            {
                case "note":
                    if (e.Element("chord") != null || e.Element("grace") != null) break;
                    t += MusicXml.ParseDouble(e.Element("duration")?.Value);
                    break;
                case "backup": t -= MusicXml.ParseDouble(e.Element("duration")?.Value); break;
                case "forward": t += MusicXml.ParseDouble(e.Element("duration")?.Value); break;
            }
            max = Math.Max(max, t);
        }
        return max;
    }
    /// <summary>Parts named in a "show only" choice: "SA" women, "TB" men, or single letters.</summary>
    public static VoicePart ParseOnly(string letters)
    {
        var p = VoicePart.None;
        foreach (char c in letters.ToUpperInvariant())
            p |= c switch { 'S' => VoicePart.Soprano, 'A' => VoicePart.Alto, 'T' => VoicePart.Tenor, 'B' => VoicePart.Bass, 'M' => VoicePart.Melody, 'C' => VoicePart.Accompaniment, _ => VoicePart.None };
        return p;
    }

    /// <summary>Greys out every note that isn't in <paramref name="focus"/>.</summary>
    public static void FocusPart(XDocument doc, VoicePart focus)
    {
        if (focus == VoicePart.None) return;
        ScoreAnalyzer.Analyze(doc, out var noteParts);
        foreach (var (note, parts) in noteParts)
        {
            if ((parts & focus) != 0) continue;
            note.SetAttributeValue("color", DimColor);
            var head = note.Element("notehead");
            if (head == null)
            {
                head = new XElement("notehead", "normal");
                var after = note.Element("stem") ?? note.Element("time-modification") ?? note.Element("accidental") ?? note.Element("dot") ?? note.Element("type");
                if (after != null) after.AddAfterSelf(head); else note.Add(head);
            }
            head.SetAttributeValue("color", DimColor);
            note.Element("stem")?.SetAttributeValue("color", DimColor);
            foreach (var acc in note.Elements("accidental")) acc.SetAttributeValue("color", DimColor);
        }
    }

    public static VoicePart ParsePart(string? s) => (s ?? "").Trim().ToUpperInvariant() switch
    {
        "S" or "SOPRANO" => VoicePart.Soprano,
        "A" or "ALTO" => VoicePart.Alto,
        "T" or "TENOR" => VoicePart.Tenor,
        "B" or "BASS" => VoicePart.Bass,
        _ => VoicePart.None,
    };
}
