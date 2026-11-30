using System.Xml.Linq;
using Hymns.Core;
using Hymns.Core.Music;
using Xunit;

namespace Hymns.Tests;

/// <summary>How songs are played through: repeats, numbered endings, D.C., D.S., Fine and Coda, checked
/// against the printed hymnbooks, and the verses the written form carries.</summary>
public class FormTests
{
    static ScoreInfo Song(string name) =>
        ScoreAnalyzer.Analyze(MusicXml.Parse(MusicXml.ReadText(File.ReadAllBytes(Path.Combine(TestData.SeedFolder, name + ".mxl")))));

    static string Xml(string name) => MusicXml.ReadText(File.ReadAllBytes(Path.Combine(TestData.SeedFolder, name + ".mxl")));

    // Written measure numbers (counting from 1) in played order.
    static List<int> Order(ScoreInfo s) => s.Measures.Select(m => m.Index + 1).ToList();
    static List<int> Range(int from, int to) => Enumerable.Range(from, to - from + 1).ToList();

    [Fact]
    public void DaCapoAlFineGoesRoundForEachVerse()
    {
        // Refrain, verse 1, D.C. (written as words only) … the refrain the fifth time, then Fine.
        var s = Song("childrens-songbook/all-things-bright-and-beautiful");
        var expected = Range(1, 17).Concat(Range(1, 17)).Concat(Range(1, 17)).Concat(Range(1, 17)).Concat(Range(1, 8)).ToList();
        Assert.Equal(expected, Order(s));
        Assert.Equal(4, s.VerseSpans.Count);
        Assert.NotNull(s.VerseTail);                       // the closing refrain
        Assert.Equal(s.Length, s.VerseTail!.End, 3);
    }

    [Fact]
    public void FineOnTheFourthTime()
    {
        var s = Song("hymns-for-home-and-church/go-tell-it-on-the-mountain");
        Assert.Equal(Range(1, 17).Concat(Range(1, 17)).Concat(Range(1, 17)).Concat(Range(1, 8)).ToList(), Order(s));
        Assert.Equal(3, s.VerseSpans.Count);
    }

    [Fact]
    public void ToCodaAfterTheThirdVerse()
    {
        var s = Song("hymns-for-home-and-church/close-as-a-quiet-prayer");
        var o = Order(s);
        Assert.Equal(3, s.Measures.Count(m => m.Index == 0));       // three times from the top
        Assert.Equal(42, o[o.IndexOf(17, o.LastIndexOf(1)) + 1]);    // the third time, from "to Coda" to the coda
        Assert.Equal(49, o[^1]);
    }

    [Fact]
    public void DalSegnoToAPickupThenTheFourthEnding()
    {
        // Child, mother, both, then D.S. back to the "Mother," pickup and the fourth ending (fine).
        var s = Song("childrens-songbook/mother-tell-me-the-story");
        var last = s.Measures.SkipWhile(m => m.Pass < 3).Select(m => m.Index + 1).ToList();
        Assert.Equal(Range(10, 17).Append(19).ToList(), last);
        Assert.Equal(3, s.Measures.Count(m => m.Index == 17));     // the ending for times 1, 2 and 3
    }

    [Fact]
    public void PlainDalSegnoSkipsRepeatsAndGoesToTheCoda()
    {
        var s = Song("childrens-songbook/teacher-do-you-love-me");
        var after = s.Measures.SkipWhile(m => m.Pass < 3).Select(m => m.Index + 1).ToList();
        Assert.Equal(Range(19, 24).Concat(Range(41, 46)).ToList(), after);
    }

    [Fact]
    public void EndingsPrintedAsOneTwoAreTakenTwice()
    {
        // Numbered "1" but printed "1. 2.": verses 1 and 2 take it, verse 3 the third ending.
        var s = Song("hymns/ring-out-wild-bells");
        Assert.Equal(Range(1, 14).Concat(Range(1, 14)).Concat(Range(1, 13)).Append(15).ToList(), Order(s));
        Assert.Equal(3, s.VerseSpans.Count);
    }

    [Fact]
    public void ARepeatAroundTheWholeSongIsOncePerVerse()
    {
        var s = Song("childrens-songbook/the-nativity-song");
        Assert.Equal(3, s.Measures.Count(m => m.Index == 0));
        Assert.Equal(3, s.VerseSpans.Count);
    }

    [Theory]
    [InlineData("hymns/called-to-serve", 2)]
    [InlineData("hymns/families-can-be-together-forever", 2)]
    [InlineData("childrens-songbook/beautiful-savior", 3)]
    [InlineData("hymns-for-home-and-church/were-you-there", 4)]
    public void RepeatsThatCarryTheVerses(string name, int verses) => Assert.Equal(verses, Song(name).VerseSpans.Count);

    [Theory]
    [InlineData("hymns/the-morning-breaks")]        // verses stacked under the music: played once per verse
    [InlineData("hymns/scatter-sunshine")]          // a repeated chorus, sung in every verse
    public void OtherSongsPlayOncePerVerse(string name) => Assert.Empty(Song(name).VerseSpans);

    [Fact]
    public void ChoosingVersesDoesNotChangeTheForm()
    {
        var all = ScoreBuilder.Prepare(Xml("hymns/called-to-serve"), new SongPrefs());
        var second = ScoreBuilder.Prepare(Xml("hymns/called-to-serve"), new SongPrefs { Verses = [1] });
        Assert.Equal(Order(all.Info), Order(second.Info));
        Assert.Equal(2, second.Info.VerseSpans.Count);
    }

    [Fact]
    public void EveryBundledSongHasAnEndingForm()
    {
        // No song loops for ever or leaves written measures unplayed.
        foreach (var path in Directory.EnumerateFiles(TestData.SeedFolder, "*.mxl", SearchOption.AllDirectories))
        {
            var s = ScoreAnalyzer.Analyze(MusicXml.Parse(MusicXml.ReadText(File.ReadAllBytes(path))));
            Assert.True(s.Measures.Count < s.WrittenMeasureCount * 20, path);
            Assert.True(s.Measures.Select(m => m.Index).Distinct().Count() >= s.WrittenMeasureCount - 2, path);
        }
    }

    // ---------------- meter, tempo and key changes ----------------

    static XDocument Score(string measures) => MusicXml.Parse($"""
        <score-partwise version="4.0"><part-list><score-part id="P1"><part-name>Music</part-name></score-part></part-list>
        <part id="P1">{measures}</part></score-partwise>
        """);

    static string Note(string step = "C", int octave = 4, int duration = 1, string type = "quarter") =>
        $"<note><pitch><step>{step}</step><octave>{octave}</octave></pitch><duration>{duration}</duration><type>{type}</type></note>";

    [Fact]
    public void TheMetronomeFollowsAChangeOfMeter()
    {
        var s = ScoreAnalyzer.Analyze(Score(
            "<measure number=\"1\"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>" + string.Concat(Enumerable.Repeat(Note(), 4)) + "</measure>" +
            "<measure number=\"2\"><attributes><time><beats>3</beats><beat-type>4</beat-type></time></attributes>" + string.Concat(Enumerable.Repeat(Note(), 3)) + "</measure>" +
            "<measure number=\"3\">" + string.Concat(Enumerable.Repeat(Note(), 3)) + "</measure>"));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8, 9], s.MetronomeBeats.Select(b => b.T));
        Assert.Equal([0.0, 4, 7], s.MetronomeBeats.Where(b => b.Down).Select(b => b.T));
    }

    [Fact]
    public void ThePickupsBeatsFallWhereTheyAreFelt()
    {
        // 3/4 with a one-beat pickup: the pickup is beat 3, and the next measure starts on a downbeat.
        var s = ScoreAnalyzer.Analyze(Score(
            "<measure number=\"0\" implicit=\"yes\"><attributes><divisions>1</divisions><time><beats>3</beats><beat-type>4</beat-type></time></attributes>" + Note() + "</measure>" +
            "<measure number=\"1\">" + string.Concat(Enumerable.Repeat(Note(), 3)) + "</measure>"));
        Assert.Equal([(0.0, false), (1, true), (2, false), (3, false)], s.MetronomeBeats.Select(b => (b.T, b.Down)));
    }

    [Fact]
    public void ALaterTempoMarkChangesTheSpeed()
    {
        // At 60, then 120 from measure 2: measure 2's four beats take the time of two at the opening tempo.
        var s = ScoreAnalyzer.Analyze(Score(
            "<measure number=\"1\"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes><sound tempo=\"60\"/>" + string.Concat(Enumerable.Repeat(Note(), 4)) + "</measure>" +
            "<measure number=\"2\"><sound tempo=\"120\"/>" + string.Concat(Enumerable.Repeat(Note(), 4)) + "</measure>"));
        Assert.Equal(60, s.Bpm);
        Assert.Equal(4, s.Measures[1].Start, 3);
        Assert.Equal(2, s.Measures[1].Length, 3);
        Assert.Equal(0.5, s.Events[^1].D, 3);
    }

    [Fact]
    public void AKeyChangeThatWouldPassSevenSharpsIsRespelled()
    {
        // E major (4 sharps) changing to B major (5): up a major third, B becomes D♯ (not "B♯♯") in a key
        // of E♭ written as 3 flats, after G♯ major would have needed 8 sharps.
        var doc = Score(
            "<measure number=\"1\"><attributes><divisions>1</divisions><key><fifths>4</fifths></key><time><beats>1</beats><beat-type>4</beat-type></time></attributes>" + Note("E") + "</measure>" +
            "<measure number=\"2\"><attributes><key><fifths>5</fifths></key></attributes>" + Note("B") + "</measure>");
        ScoreTransforms.Transpose(doc, 4);   // up a major third
        var keys = doc.Descendants("fifths").Select(f => int.Parse(f.Value)).ToList();
        Assert.Equal([-4, -3], keys);       // A♭ major, then E♭ major (not G♯ major with 8 sharps)
        var notes = doc.Descendants("pitch").Select(p => (p.Element("step")!.Value, (int?)int.Parse(p.Element("alter")?.Value ?? "0"))).ToList();
        Assert.Equal(("A", -1), notes[0]);   // E → A♭ (first key, spelled in flats as chosen)
        Assert.Equal(("E", -1), notes[1]);   // B → E♭, matching the E♭ key
    }

    // ---------------- the player ----------------

    sealed class Recorder : ISynthSink
    {
        public double Now;
        public readonly List<(double t, int ch, int key)> Ons = [];
        public void NoteOn(int channel, int key, int velocity) => Ons.Add((Now, channel, key));
        public void NoteOff(int channel, int key) { }
        public void AllNotesOff() { }
    }

    static void Run(Sequencer s, Recorder r, double seconds)
    {
        for (double t = 0; t < seconds && s.IsPlaying; t += 0.01) { r.Now += 0.01; s.Advance(0.01, r); }
    }

    // A written-out form: verse 1 (0–3), verse 2 (3–6), a closing refrain (6–9); one note each beat, 60 bpm.
    static PlaybackScore WrittenOut() => new()
    {
        Events = Enumerable.Range(0, 9).Select(t => new NoteEvent(t, 1, 60 + t, (int)VoicePart.Soprano, t / 3, t % 3)).ToList(),
        Measures = Enumerable.Range(0, 3).Select(i => new PlayedMeasure(i, i * 3, 3)).ToList(),
        Bpm = 60, PulseCount = 3, PulseLength = 1,
        VerseSpans = [new TimeSpanQ(0, 3), new TimeSpanQ(3, 6)],
        VerseTail = new TimeSpanQ(6, 9),
    };

    [Fact]
    public void FullHymnPlaysAWrittenOutFormOnce()
    {
        var s = new Sequencer(); var r = new Recorder();
        s.Start(WrittenOut(), PlayFrom.FullHymn, verses: [0, 1], introduction: false, sink: r);
        Run(s, r, 30);
        Assert.Equal(Enumerable.Range(60, 9), r.Ons.Select(o => o.key));   // each note once, refrain at the end
    }

    [Fact]
    public void FullHymnWithOneVerseStillEndsWithTheRefrain()
    {
        var s = new Sequencer(); var r = new Recorder();
        s.Start(WrittenOut(), PlayFrom.FullHymn, verses: [1], introduction: false, sink: r);
        Run(s, r, 30);
        Assert.Equal(Enumerable.Range(63, 6), r.Ons.Select(o => o.key));
    }

    [Fact]
    public void TheMetronomeClicksOnTheGivenBeats()
    {
        // A held note pushed the second measure later: its downbeat is at 3.5, not 3.
        var score = new PlaybackScore
        {
            Events = [new NoteEvent(0, 3.5, 60, (int)VoicePart.Soprano, 0, 0), new NoteEvent(3.5, 3, 62, (int)VoicePart.Soprano, 1, 0)],
            Measures = [new PlayedMeasure(0, 0, 3.5), new PlayedMeasure(1, 3.5, 3)],
            Bpm = 60, PulseCount = 3, PulseLength = 1,
            Beats = [new Beat(0, true), new Beat(1, false), new Beat(2, false), new Beat(3.5, true), new Beat(4.5, false), new Beat(5.5, false)],
        };
        var s = new Sequencer { Metronome = true }; var r = new Recorder();
        s.Start(score, PlayFrom.Start, sink: r);
        Run(s, r, 10);
        var accents = r.Ons.Where(o => o.ch == Sequencer.PercussionChannel && o.key == Sequencer.ClickAccent).Select(o => o.t).ToList();
        Assert.Equal(2, accents.Count);
        Assert.InRange(accents[1], 3.45, 3.6);
    }

    // ---------------- from the review of these changes ----------------

    [Fact]
    public void ARepeatMetFirstInTheCodaIsTaken()
    {
        // Gethsemane: D.S. al Coda, then the coda's own repeat with first and second endings.
        var o = Order(Song("hymns-for-home-and-church/gethsemane"));
        Assert.Equal(Range(40, 47).Concat(Range(40, 46)).Append(48).ToList(), o.Skip(o.IndexOf(40)).ToList());
    }

    [Fact]
    public void AWordsOnlyDaCapoOverWrittenOutMusicIsNotFollowed()
    {
        // "Every Star Is Different" writes the second verse out after the chorus; its "D.C." is just print.
        var s = Song("childrens-songbook/every-star-is-different");
        Assert.Equal(Range(1, 50), Order(s));
    }

    [Fact]
    public void AClosingLineBeyondTheVersesIsPlayedAfterThem()
    {
        // "Mother, I Love You": two verses, then a closing line everyone sings.
        var info = Song("childrens-songbook/mother-i-love-you");
        var score = PlaybackScore.From(info, verseCount: 2);
        Assert.Equal(2, score.VerseSpans.Count);
        Assert.NotNull(score.VerseTail);
        Assert.Equal(info.Length, score.VerseTail!.End, 3);
    }

    [Fact]
    public void ClickingAMeasureFindsItInThatVerse()
    {
        var score = PlaybackScore.From(Song("hymns-for-home-and-church/go-tell-it-on-the-mountain"), 3);
        var inVerse2 = score.Occurrence(4, 1)!;
        Assert.Equal(1, score.VerseAt(inVerse2.Start));
        Assert.Equal(0, score.VerseAt(score.Occurrence(4)!.Start));
    }

    [Fact]
    public void RepeatingAPassageStaysInOnePlaceOfAWrittenOutForm()
    {
        // Measures 3–5 of Go Tell It on the Mountain: their first time, not from verse 1 to verse 3.
        var score = PlaybackScore.From(Song("hymns-for-home-and-church/go-tell-it-on-the-mountain"), 3);
        var s = new Sequencer(); var r = new Recorder();
        var heard = new List<int>();
        s.NoteStarted += (m, _) => heard.Add(m);
        s.Start(score, PlayFrom.Start, loop: true, loopFrom: 2, loopTo: 4, sink: r);
        double passage = score.Occurrence(4)!.Start + score.Occurrence(4)!.Length - score.Occurrence(2)!.Start;
        Run(s, r, (passage * 2.5) * 60 / score.Bpm);   // about two and a half times through the passage
        Assert.All(heard, m => Assert.InRange(m, 2, 4));
        Assert.True(heard.Count(m => m == 2) > heard.Distinct().Count());   // it came back round, more than once
    }

    [Fact]
    public void NothingToPlayEndsInsteadOfSpinning()
    {
        var s = new Sequencer(); var r = new Recorder();
        s.Start(WrittenOut(), PlayFrom.FullHymn, position: 9, loop: true, verses: [1], startVerse: 0, introduction: false, sink: r);
        Run(s, r, 20);   // returns: a place past the verse plays the verse from its start, and looping keeps time moving
        Assert.NotEmpty(r.Ons);
    }

    [Fact]
    public void ToCodaWrittenAsWordsIsFollowed()
    {
        var m = Measures(
            "",
            "<direction><direction-type><segno/></direction-type></direction>",
            "<direction><direction-type><words>to Coda</words></direction-type></direction>",
            "<direction><direction-type><words>D.S. al Coda</words></direction-type></direction>",
            "<direction><direction-type><coda/></direction-type></direction>",
            "");
        Assert.Equal([0, 1, 2, 3, 1, 2, 4, 5], ScoreAnalyzer.PlayOrder(m));
    }

    static List<XElement> Measures(params string[] content) =>
        content.Select((c, i) => XElement.Parse($"<measure number=\"{i + 1}\">{c}</measure>")).ToList();

    // ---------------- from the final review ----------------

    static int WordsVerses(string name) =>
        Hymns.Core.Text.SongTextParser.Parse(File.ReadAllText(Path.Combine(TestData.SeedFolder, name + ".json"))).Verses.Count(v => !v.IsChorus);

    [Theory]
    [InlineData("childrens-songbook/love-is-spoken-here")]
    [InlineData("childrens-songbook/teacher-do-you-love-me")]
    [InlineData("childrens-songbook/where-love-is")]
    [InlineData("childrens-songbook/the-things-i-do")]
    public void ExtraVersesInTheWordsDontReplayAWrittenOutForm(string name)
    {
        // The words list more verses than the music writes out, but they're in the written form already:
        // the full hymn plays it once, to its end.
        var info = Song(name);
        var score = PlaybackScore.From(info, Math.Max(info.LyricNumbers.Count, WordsVerses(name)));
        var heard = new List<int>();
        var s = new Sequencer(); var r = new Recorder();
        s.NoteStarted += (m, _) => heard.Add(m);
        s.Start(score, PlayFrom.FullHymn, verses: Enumerable.Range(0, Math.Max(info.LyricNumbers.Count, WordsVerses(name))).ToList(), introduction: false, sink: r);
        Run(s, r, score.Length * 60 / score.Bpm * 1.5 + 5);
        Assert.False(s.IsPlaying);
        Assert.Equal(info.Events.Select(e => e.Measure).Distinct().Count(), heard.Distinct().Count());
        Assert.Equal(info.Measures[^1].Index, heard[^1]);      // ends where the written form ends
        Assert.True(heard.Count <= info.Events.Select(e => e.T).Distinct().Count());   // nothing played twice over
    }

    [Fact]
    public void ClickingInTheCodaPlaysOnFromThere()
    {
        var info = Song("childrens-songbook/teacher-do-you-love-me");
        var score = PlaybackScore.From(info, 2);
        var coda = score.Occurrence(41, 1)!;                     // measure 42, only in the closing part
        Assert.Equal(-1, score.VerseAt(coda.Start));
        var heard = new List<int>();
        var s = new Sequencer(); var r = new Recorder();
        s.NoteStarted += (m, _) => heard.Add(m);
        s.Start(score, PlayFrom.FullHymn, position: coda.Start, verses: [0, 1], startVerse: score.StartIndex(coda.Start, [0, 1], 1), introduction: false, sink: r);
        Run(s, r, 60);
        Assert.Equal(41, heard[0]);
        Assert.All(heard, m => Assert.True(m >= 41));
    }

    [Fact]
    public void AnEndingPrintedTwoFinePlaysToItsEnd()
    {
        var m = Measures(
            "",
            "<barline location=\"left\"><ending number=\"1\" type=\"start\"/></barline><barline location=\"right\"><ending number=\"1\" type=\"stop\"/><repeat direction=\"backward\"/></barline>",
            "<barline location=\"left\"><ending number=\"2\" type=\"start\">2. Fine</ending></barline>",
            "<barline location=\"right\"><ending number=\"2\" type=\"stop\"/></barline>",
            "<direction><direction-type><words>D.C. al Fine</words></direction-type></direction>");
        Assert.Equal([0, 1, 0, 2, 3, 4, 0, 2, 3], ScoreAnalyzer.PlayOrder(m));
    }

    [Fact]
    public void AnIntroductionIsJustTheBracketedPhrases()
    {
        // The second bracket closes in the last ending: the introduction is that ending, not most of the song.
        var s = Song("childrens-songbook/healthy-wealthy-and-wise");
        Assert.Equal(2, s.Introduction.Count);
        Assert.True(s.Introduction[1].End - s.Introduction[1].Start < 8);
        var m = Song("childrens-songbook/mother-tell-me-the-story");
        Assert.Equal(Range(15, 18), m.Measures.Where(x => x.Start >= m.Introduction[0].Start - 1e-6 && x.Start < m.Introduction[0].End - 1e-6).Select(x => x.Index + 1).ToList());
    }
}
