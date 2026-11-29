using System.Xml.Linq;

namespace Hymns.Core.Music;

/// <summary>Changes made to a score before it is drawn: verses, key, melody-only and part focus.
/// Each method changes the document in place.</summary>
public static class ScoreTransforms
{
    public const string DimColor = "#A9ADB1";

    /// <summary>Keeps only the lyric lines whose verse number is in <paramref name="keep"/>.</summary>
    public static void KeepVerses(XDocument doc, IReadOnlyCollection<string> keep)
    {
        var set = new HashSet<string>(keep);
        foreach (var ly in doc.Descendants("lyric").ToList())
            if (!set.Contains(ly.Attribute("number")?.Value ?? "1")) ly.Remove();
    }

    /// <summary>Moves the whole score by a change of key of <paramref name="fifthsDelta"/> fifths
    /// (e.g. +2 = up a whole step, C → D). <paramref name="octave"/>: 0 nearest, 1 up, -1 down.</summary>
    public static void Transpose(XDocument doc, int fifthsDelta, int octave = 0)
    {
        if (fifthsDelta == 0 && octave == 0) return;
        var (letters, semis) = Keys.Interval(fifthsDelta, octave);

        foreach (var key in doc.Descendants("key"))
            if (key.Element("fifths") is { } f)
            {
                int nf = (int)MusicXml.ParseDouble(f.Value) + fifthsDelta;
                while (nf > 7) nf -= 12;
                while (nf < -7) nf += 12;
                f.Value = nf.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

        foreach (var note in doc.Descendants("note"))
        {
            var pitch = note.Element("pitch");
            if (pitch == null) continue;
            var (step, alter, oct) = Move(pitch.Element("step")!.Value, MusicXml.ParseDouble(pitch.Element("alter")?.Value), (int)MusicXml.ParseDouble(pitch.Element("octave")?.Value, 4), letters, semis);
            pitch.Element("step")!.Value = step;
            pitch.Element("octave")!.Value = oct.ToString(System.Globalization.CultureInfo.InvariantCulture);
            SetAlter(pitch, alter, "alter", "step");
            if (note.Element("accidental") is { } acc) acc.Value = MusicXml.AccidentalName(alter);
        }

        foreach (var h in doc.Descendants("harmony"))
        {
            MoveChordTone(h.Element("root"), "root-step", "root-alter", letters, semis);
            MoveChordTone(h.Element("bass"), "bass-step", "bass-alter", letters, semis);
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
