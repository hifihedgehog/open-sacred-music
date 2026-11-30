using System.Xml.Linq;
using Hymns.Core;
using Hymns.Core.Music;
using Xunit;

namespace Hymns.Tests;

public class KeyTests
{
    [Theory]
    [InlineData(0, false, "C major")]
    [InlineData(-3, false, "E♭ major")]
    [InlineData(2, false, "D major")]
    [InlineData(0, true, "A minor")]
    [InlineData(-6, false, "G♭ major")]
    public void Names(int fifths, bool minor, string expected) => Assert.Equal(expected, Keys.Name(fifths, minor));

    [Theory]
    [InlineData(2, 0, 1, 2)]     // C → D: up a whole step
    [InlineData(-1, 0, 3, 5)]    // C → F: up a fourth (nearest)
    [InlineData(1, 0, -3, -5)]   // C → G: down a fourth (nearest)
    [InlineData(1, 1, 4, 7)]     // C → G, forced up: up a fifth
    [InlineData(0, 1, 7, 12)]    // same key, up an octave
    [InlineData(-7, 0, 0, -1)]   // G → G♭: the same letter, down a semitone
    [InlineData(7, 0, 0, 1)]     // C → C♯: the same letter, up a semitone
    [InlineData(-5, 0, 1, 1)]    // C → D♭: the next letter, up a semitone
    public void Intervals(int delta, int octave, int letters, int semis) =>
        Assert.Equal((letters, semis), Keys.Interval(delta, octave));

    [Fact]
    public void TwelveDistinctChoices()
    {
        var choices = Keys.Choices(-1);   // F major
        Assert.Equal(12, choices.Count);
        Assert.Equal(12, choices.Select(c => ((c.Semitones % 12) + 12) % 12).Distinct().Count());
        Assert.Contains(choices, c => c.FifthsDelta == 0 && c.Semitones == 0 && c.Name == "F major");
        Assert.All(choices, c => Assert.InRange(c.TargetFifths, -6, 5));
    }

    [Fact]
    public void EveryIntervalIsSpelledSensibly()
    {
        // The letters moved and the semitones moved must agree (no G with eleven sharps).
        int[] scale = [0, 2, 4, 5, 7, 9, 11];
        for (int d = -12; d <= 12; d++)
            foreach (int octave in new[] { -1, 0, 1 })
            {
                var (letters, semis) = Keys.Interval(d, octave);
                int byLetters = (int)Math.Floor(letters / 7.0) * 12 + scale[((letters % 7) + 7) % 7];
                Assert.InRange(semis - byLetters, -2, 2);
            }
    }

    [Theory]
    [InlineData(6)] [InlineData(7)] [InlineData(-7)]
    public void WrittenKeyIsAlwaysOffered(int fifths) =>
        Assert.Contains(Keys.Choices(fifths), c => c.FifthsDelta == 0 && c.Semitones == 0);
}

public class TransformTests
{
    static XDocument Doc() => MusicXml.Parse(TestData.Satb);
    static List<(string step, int alter, int oct)> Pitches(XDocument d) =>
        d.Descendants("pitch").Select(p => (p.Element("step")!.Value, (int)MusicXml.ParseDouble(p.Element("alter")?.Value), int.Parse(p.Element("octave")!.Value))).ToList();

    [Fact]
    public void TransposeUpWholeStep()
    {
        var d = Doc();
        ScoreTransforms.Transpose(d, 2);
        var p = Pitches(d);
        Assert.Equal(("F", 1, 5), p[0]);   // E5 → F♯5
        Assert.Equal(("D", 0, 5), p[1]);   // C5 → D5
        Assert.Equal(("G", 1, 5), p[2]);   // F♯5 → G♯5
        Assert.Equal("sharp", d.Descendants("accidental").First().Value);
        Assert.All(d.Descendants("key"), k => Assert.Equal("2", k.Element("fifths")!.Value));
    }

    [Fact]
    public void TransposeToFlatKeyRespellsAccidentals()
    {
        var d = Doc();
        ScoreTransforms.Transpose(d, -1);   // C → F, up a fourth
        var p = Pitches(d);
        Assert.Equal(("A", 0, 5), p[0]);   // E5 → A5
        Assert.Equal(("B", 0, 5), p[2]);   // F♯5 → B♮5
        Assert.Equal("natural", d.Descendants("accidental").First().Value);
        Assert.Equal("-1", d.Descendants("fifths").First().Value);
    }

    [Fact]
    public void TransposeKeepsMidiDistance()
    {
        var before = ScoreAnalyzer.Analyze(Doc()).Events.Select(e => e.Midi).ToList();
        var d = Doc();
        ScoreTransforms.Transpose(d, -3, -1);  // C → E♭ forced down: down a major sixth (−9)
        var after = ScoreAnalyzer.Analyze(d).Events.Select(e => e.Midi).ToList();
        Assert.Equal(before.Select(m => m - 9), after);
    }

    [Fact]
    public void TransposesChordSymbols()
    {
        var d = MusicXml.Parse("""
            <?xml version="1.0"?><score-partwise><part-list><score-part id="P1"/></part-list><part id="P1"><measure number="1">
            <attributes><divisions>1</divisions><key><fifths>0</fifths></key></attributes>
            <harmony><root><root-step>F</root-step></root><kind>major</kind><bass><bass-step>A</bass-step></bass></harmony>
            <note><pitch><step>F</step><octave>4</octave></pitch><duration>4</duration></note></measure></part></score-partwise>
            """);
        ScoreTransforms.Transpose(d, -3);    // C → E♭ (nearest: up a minor third)
        var h = d.Descendants("harmony").Single();
        Assert.Equal("A", h.Element("root")!.Element("root-step")!.Value);       // F → A♭
        Assert.Equal("-1", h.Element("root")!.Element("root-alter")!.Value);
        Assert.Equal("C", h.Element("bass")!.Element("bass-step")!.Value);       // A → C
        Assert.Null(h.Element("bass")!.Element("bass-alter"));
    }

    [Fact]
    public void KeepVersesRemovesOtherLyrics()
    {
        var d = Doc();
        ScoreTransforms.KeepVerses(d, ["2"]);
        Assert.All(d.Descendants("lyric"), l => Assert.Equal("2", l.Attribute("number")!.Value));
        Assert.Equal(3, d.Descendants("lyric").Count());
    }

    [Fact]
    public void MelodyOnlyKeepsTheTuneAndWords()
    {
        var d = Doc();
        ScoreTransforms.MelodyOnly(d);
        Assert.Single(d.Root!.Elements("part"));
        Assert.Single(d.Descendants("score-part"));
        Assert.Empty(d.Descendants("chord"));
        Assert.Empty(d.Descendants("backup"));
        var midi = ScoreAnalyzer.Analyze(d).Events.Select(e => e.Midi).ToList();
        Assert.Equal([76, 78, 79], midi);
        Assert.Equal(6, d.Descendants("lyric").Count());
    }

    [Fact]
    public void MelodyOnlyMovesWordsToTopNote()
    {
        var d = MusicXml.Parse("""
            <?xml version="1.0"?><score-partwise><part-list><score-part id="P1"/></part-list><part id="P1"><measure number="1">
            <attributes><divisions>1</divisions></attributes>
            <note><pitch><step>C</step><octave>5</octave></pitch><duration>4</duration><voice>1</voice><lyric number="1"><text>Joy</text></lyric></note>
            <note><chord/><pitch><step>E</step><octave>5</octave></pitch><duration>4</duration><voice>1</voice></note>
            </measure></part></score-partwise>
            """);
        ScoreTransforms.MelodyOnly(d);
        var note = Assert.Single(d.Descendants("note"));
        Assert.Equal("E", note.Element("pitch")!.Element("step")!.Value);
        Assert.Equal("Joy", note.Element("lyric")!.Element("text")!.Value);
        Assert.Null(note.Element("chord"));
    }

    [Fact]
    public void KeepMensParts()
    {
        var d = Doc();
        ScoreTransforms.KeepParts(d, VoicePart.Tenor | VoicePart.Bass);
        Assert.Single(d.Root!.Elements("part"));
        Assert.Equal("P2", d.Root!.Element("part")!.Attribute("id")!.Value);
        var midi = ScoreAnalyzer.Analyze(d).Events.Select(e => e.Midi).OrderBy(m => m).ToList();
        Assert.Equal([43, 48, 55, 59], midi);
    }

    [Fact]
    public void KeepAltoMovesTheWordsToIt()
    {
        var d = Doc();
        ScoreTransforms.KeepParts(d, VoicePart.Alto);
        Assert.Single(d.Root!.Elements("part"));
        var e = ScoreAnalyzer.Analyze(d).Events;
        Assert.Equal([(0.0, 72), (2.0, 69), (4.0, 79)], e.Select(x => (x.T, x.Midi)));
        var sung = d.Descendants("note").Where(n => n.Element("pitch") != null).ToList();
        Assert.All(sung, n => Assert.NotEmpty(n.Elements("lyric")));   // every alto note carries its words
        Assert.Equal("Praise", sung[0].Elements("lyric").First().Element("text")!.Value);
        Assert.Equal("God", sung[1].Elements("lyric").First().Element("text")!.Value);
    }

    [Theory]
    [InlineData("only:SA")]
    [InlineData("only:TB")]
    [InlineData("only:S")]
    [InlineData("only:A")]
    [InlineData("only:T")]
    [InlineData("only:B")]
    public void ShowOnlyWorksOnRealHymns(string parts)
    {
        foreach (var slug in new[] { "the-morning-breaks", "a-mighty-fortress-is-our-god", "i-stand-all-amazed" })
        {
            var p = ScoreBuilder.Prepare(TestData.SeedXml("hymns", slug), new SongPrefs { Parts = parts });
            MusicXml.Parse(p.Xml);
            Assert.NotEmpty(p.Info.Events);
            // No measure is lost (fermata holds may differ slightly with fewer parts).
            Assert.Equal(p.Written.Measures.Count, p.Info.Measures.Count);
            Assert.InRange(p.Info.Length, p.Written.Length - 4, p.Written.Length + 0.01);
        }
    }

    [Fact]
    public void MensPartsKeepEveryVerseWhenWordsAreOnTheWomensStaff()
    {
        // The Morning Breaks: treble (words) and bass are separate parts.
        var written = ScoreBuilder.Prepare(TestData.SeedXml("hymns", "the-morning-breaks"), new SongPrefs());
        var men = ScoreBuilder.Prepare(TestData.SeedXml("hymns", "the-morning-breaks"), new SongPrefs { Parts = "only:TB" });
        static List<string> Words(string xml, int verse) => System.Xml.Linq.XDocument.Parse(xml).Descendants("lyric")
            .Where(l => (l.Attribute("number")?.Value ?? "1") == verse.ToString())
            .Select(l => l.Element("text")?.Value ?? "").ToList();
        for (int v = 1; v <= 5; v++)
        {
            var all = Words(written.Xml, v);
            var kept = Words(men.Xml, v);
            Assert.NotEmpty(all);
            // Every syllable the men sing survives; only the women's "The dawning of a brighter day"
            // (8 syllables, sung while the men rest) goes, since the men have their own echo of it.
            Assert.True(kept.Count == all.Count - 8, $"verse {v}: {kept.Count} of {all.Count} syllables: {string.Join(" ", kept)}");
        }
        Assert.Contains("morn", Words(men.Xml, 1));
        Assert.Contains("world.", Words(men.Xml, 1));
    }

    [Fact]
    public void DescantWordsAreNotVerses()
    {
        // Mary's Lullaby: two verses with a chorus, and an optional descant in its own part (lyrics 3–6).
        var p = ScoreBuilder.Prepare(TestData.SeedXml("childrens-songbook", "marys-lullaby"), new SongPrefs());
        Assert.Equal(2, p.VerseCount);
        Assert.Equal(["1", "2"], p.Written.LyricNumbers);
        // The descant isn't played (it's optional), so every played note is from the accompaniment's parts.
        var doc = System.Xml.Linq.XDocument.Parse(p.Xml);
        var descant = doc.Root!.Elements("part").Single(ScoreTransforms.IsDescant);
        Assert.Contains(descant.Descendants("lyric"), l => l.Attribute("number")?.Value == "3");
        // Choosing verse 1 keeps the descant's own words.
        var v1 = ScoreBuilder.Prepare(TestData.SeedXml("childrens-songbook", "marys-lullaby"), new SongPrefs { Verses = [0] });
        var d1 = System.Xml.Linq.XDocument.Parse(v1.Xml).Root!.Elements("part").Single(ScoreTransforms.IsDescant);
        Assert.NotEmpty(d1.Descendants("lyric"));
        Assert.DoesNotContain(System.Xml.Linq.XDocument.Parse(v1.Xml).Root!.Elements("part").Where(x => !ScoreTransforms.IsDescant(x)).SelectMany(x => x.Descendants("lyric")),
            l => l.Attribute("number")?.Value == "2");

        var text = Hymns.Core.Text.SongTextParser.Parse(File.ReadAllText(Path.Combine(TestData.SeedFolder, "childrens-songbook", "marys-lullaby.json")));
        Assert.Equal(2, text.Verses.Count(v => !v.IsChorus));
        var note = Assert.Single(text.Notes);
        Assert.Equal(new NoteLine("Optional descant (verse 1)", true), note.Lines[0]);
        Assert.Equal(new NoteLine("While Joseph watches through the night,", false), note.Lines[1]);
        Assert.Contains(note.Lines, l => l.Italic && l.Text == "Optional descant (verse 2)");
    }

    [Fact]
    public void InstructionsInManySongsAreNotCountedAsVerses()
    {
        int checkedSongs = 0;
        foreach (var file in Directory.EnumerateFiles(TestData.SeedFolder, "*.json", SearchOption.AllDirectories))
        {
            string json = File.ReadAllText(file);
            if (!json.Contains("\"Instructions\"")) continue;
            var text = Hymns.Core.Text.SongTextParser.Parse(json);
            Assert.NotEmpty(text.Notes);
            Assert.DoesNotContain(text.Verses, v => v.Lines.Any(l => l.StartsWith("Optional descant", StringComparison.OrdinalIgnoreCase)));
            checkedSongs++;
        }
        Assert.True(checkedSongs > 150);
    }

    [Fact]
    public void FocusAltoGreysOtherParts()
    {
        var d = Doc();
        ScoreTransforms.FocusPart(d, VoicePart.Alto);
        var colored = d.Descendants("note").Where(n => n.Attribute("color") != null).Select(n => MusicXml.Midi(n.Element("pitch")!)).ToList();
        Assert.Contains(76, colored);      // soprano E5
        Assert.DoesNotContain(72, colored);// alto C5
        Assert.DoesNotContain(69, colored);// alto A4
        Assert.DoesNotContain(79, colored);// unison G5 (soprano and alto)
        Assert.Contains(43, colored);      // bass G2
    }
}

public class AnalyzerTests
{
    [Fact]
    public void ReadsKeyTempoVersesAndParts()
    {
        var info = ScoreAnalyzer.Analyze(MusicXml.Parse(TestData.Satb));
        Assert.Equal("C major", info.KeyName);
        Assert.Equal(96, info.Bpm);
        Assert.Equal("satb", info.Layout);
        Assert.Equal(["1", "2"], info.LyricNumbers);
        Assert.Equal(8, info.Length);
        int S = (int)VoicePart.Soprano, A = (int)VoicePart.Alto, T = (int)VoicePart.Tenor, B = (int)VoicePart.Bass;
        Assert.Contains(info.Events, e => e.Midi == 76 && e.Parts == S && e.T == 0);
        Assert.Contains(info.Events, e => e.Midi == 72 && e.Parts == A);
        Assert.Contains(info.Events, e => e.Midi == 78 && e.Parts == S && e.T == 2);
        Assert.Contains(info.Events, e => e.Midi == 69 && e.Parts == A && e.T == 2);
        Assert.Contains(info.Events, e => e.Midi == 79 && e.Parts == (S | A) && e.T == 4 && e.D == 4);
        Assert.Contains(info.Events, e => e.Midi == 55 && e.Parts == T);
        Assert.Contains(info.Events, e => e.Midi == 48 && e.Parts == B);
    }

    [Fact]
    public void FindsBracketedIntroduction()
    {
        var info = ScoreAnalyzer.Analyze(MusicXml.Parse(TestData.Satb));
        var span = Assert.Single(info.Introduction);
        Assert.Equal(0, span.Start);
        Assert.Equal(4, span.End);
    }

    [Fact]
    public void JoinsTiedNotes()
    {
        var d = MusicXml.Parse("""
            <?xml version="1.0"?><score-partwise><part-list><score-part id="P1"/></part-list><part id="P1">
            <measure number="1"><attributes><divisions>2</divisions><time><beats>2</beats><beat-type>4</beat-type></time></attributes>
            <note><pitch><step>D</step><octave>4</octave></pitch><duration>4</duration><tie type="start"/></note></measure>
            <measure number="2"><note><pitch><step>D</step><octave>4</octave></pitch><duration>2</duration><tie type="stop"/></note>
            <note><pitch><step>E</step><octave>4</octave></pitch><duration>2</duration></note></measure></part></score-partwise>
            """);
        var e = ScoreAnalyzer.Analyze(d).Events;
        Assert.Equal(2, e.Count);
        Assert.Equal(3, e[0].D);   // 2 + 1 quarter notes
    }

    static List<XElement> Measures(params string[] barlines) =>
        barlines.Select((b, i) => XElement.Parse($"<measure number=\"{i + 1}\">{b}</measure>")).ToList();

    [Fact]
    public void FollowsRepeats()
    {
        var m = Measures(
            "<barline location=\"left\"><repeat direction=\"forward\"/></barline>",
            "<barline location=\"right\"><repeat direction=\"backward\"/></barline>",
            "");
        Assert.Equal([0, 1, 0, 1, 2], ScoreAnalyzer.PlayOrder(m));
    }

    [Fact]
    public void FollowsFirstAndSecondEndings()
    {
        var m = Measures(
            "",
            "<barline location=\"left\"><ending number=\"1\" type=\"start\"/></barline><barline location=\"right\"><ending number=\"1\" type=\"stop\"/><repeat direction=\"backward\"/></barline>",
            "<barline location=\"left\"><ending number=\"2\" type=\"start\"/></barline><barline location=\"right\"><ending number=\"2\" type=\"discontinue\"/></barline>",
            "");
        Assert.Equal([0, 1, 0, 2, 3], ScoreAnalyzer.PlayOrder(m));
    }

    [Fact]
    public void RealHymnTheMorningBreaks()
    {
        var info = ScoreAnalyzer.Analyze(MusicXml.Parse(TestData.SeedXml("hymns", "the-morning-breaks")));
        Assert.Equal("satb", info.Layout);
        Assert.Equal(5, info.LyricNumbers.Count);
        Assert.Equal(2, info.Introduction.Count);
        Assert.Equal(100, info.Bpm);
        Assert.True(info.Events.Count > 100);
        Assert.Contains(info.Events, e => (e.Parts & (int)VoicePart.Soprano) != 0);
        Assert.Contains(info.Events, e => (e.Parts & (int)VoicePart.Bass) != 0);
    }

    [Theory]
    [InlineData("hymns", "the-morning-breaks")]
    [InlineData("hymns-for-home-and-church", "come-thou-fount-of-every-blessing")]
    [InlineData("childrens-songbook", "i-am-a-child-of-god-wolford")]
    public void EveryTransformRunsOnRealSongs(string collection, string slug)
    {
        string xml = TestData.SeedXml(collection, slug);
        foreach (var prefs in new[]
        {
            new SongPrefs(), new SongPrefs { Verses = [1] }, new SongPrefs { Transpose = 2 }, new SongPrefs { Transpose = -3, TransposeOctave = -1 },
            new SongPrefs { Parts = "melody" }, new SongPrefs { Parts = "T" }, new SongPrefs { Parts = "melody", Transpose = 1, Verses = [0] },
        })
        {
            var p = ScoreBuilder.Prepare(xml, prefs);
            Assert.StartsWith("<?xml", p.Xml);
            Assert.NotEmpty(p.Info.Events);
            MusicXml.Parse(p.Xml);
        }
    }

    [Fact]
    public void ChildrensSongMelodyIsTheWordsStaff()
    {
        var info = ScoreAnalyzer.Analyze(MusicXml.Parse(TestData.SeedXml("childrens-songbook", "i-am-a-child-of-god-wolford")));
        Assert.Equal("melody", info.Layout);
        Assert.Contains(info.Events, e => e.Parts == (int)VoicePart.Melody);
        Assert.Contains(info.Events, e => e.Parts == (int)VoicePart.Accompaniment);
    }

    [Fact]
    public void ReadsMidiFiles()
    {
        // One track, 96 ticks per quarter, tempo 120, C4 for a quarter then E4 for a half.
        byte[] trk =
        [
            0x00, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20,
            0x00, 0x90, 60, 100, 0x60, 0x80, 60, 0,
            0x00, 0x90, 64, 90, 0x81, 0x40, 0x90, 64, 0,
            0x00, 0xFF, 0x2F, 0x00,
        ];
        var bytes = new List<byte>();
        bytes.AddRange("MThd"u8.ToArray()); bytes.AddRange([0, 0, 0, 6, 0, 0, 0, 1, 0, 96]);
        bytes.AddRange("MTrk"u8.ToArray()); bytes.AddRange([0, 0, 0, (byte)trk.Length]); bytes.AddRange(trk);
        var song = MidiFile.Read(bytes.ToArray());
        Assert.Equal(120, song.Bpm, 3);
        Assert.Equal(2, song.Events.Count);
        Assert.Equal((0.0, 1.0, 60), (song.Events[0].T, song.Events[0].D, song.Events[0].Midi));
        Assert.Equal((1.0, 2.0, 64), (song.Events[1].T, song.Events[1].D, song.Events[1].Midi));
    }

    [Fact]
    public void LyricsFromScoreJoinsSyllables()
    {
        var verses = ScoreBuilder.LyricsFromScore(TestData.Satb);
        Assert.Equal(2, verses.Count);
        Assert.Equal("Praise God high.", verses[0].Lines[0]);
        Assert.Equal("Sing now loud.", verses[1].Lines[0]);
    }
}
