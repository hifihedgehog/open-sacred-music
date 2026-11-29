using Hymns.Core.Music;
using Xunit;

namespace Hymns.Tests;

public class SequencerTests
{
    sealed class Recorder : ISynthSink
    {
        public double Now;
        public readonly List<(double t, string what, int ch, int key)> Log = [];
        public void NoteOn(int channel, int key, int velocity) => Log.Add((Now, "on", channel, key));
        public void NoteOff(int channel, int key) => Log.Add((Now, "off", channel, key));
        public void AllNotesOff() => Log.Add((Now, "all", -1, -1));
        public List<(double t, string what, int ch, int key)> Ons(int ch = -2) => Log.Where(l => l.what == "on" && (ch == -2 || l.ch == ch)).ToList();
    }

    // 4 measures of 3/4 at 60 bpm (one quarter per second): soprano and bass notes on every beat.
    static PlaybackScore Score()
    {
        var events = new List<NoteEvent>();
        for (int t = 0; t < 12; t++)
        {
            events.Add(new NoteEvent(t, 1, 72 + t % 3, (int)VoicePart.Soprano, t / 3, t % 3));
            events.Add(new NoteEvent(t, 1, 48, (int)VoicePart.Bass, t / 3, t % 3));
        }
        return new PlaybackScore
        {
            Events = events,
            Measures = Enumerable.Range(0, 4).Select(i => new PlayedMeasure(i, i * 3, 3)).ToList(),
            Introduction = [new TimeSpanQ(0, 3), new TimeSpanQ(9, 12)],
            Bpm = 60, PulseCount = 3, PulseLength = 1,
        };
    }

    static void Run(Sequencer s, Recorder r, double seconds, double step = 0.01)
    {
        for (double t = 0; t < seconds && s.IsPlaying; t += step) { r.Now += step; s.Advance(step, r); }
    }

    [Fact]
    public void PlaysEveryNoteOnItsChannelAndEnds()
    {
        var s = new Sequencer(); var r = new Recorder(); bool ended = false;
        s.Ended += () => ended = true;
        s.Start(Score(), PlayFrom.Start, sink: r);
        Run(s, r, 20);
        Assert.True(ended);
        Assert.Equal(12, r.Ons(0).Count);   // soprano
        Assert.Equal(12, r.Ons(3).Count);   // bass
        Assert.InRange(r.Ons(0)[5].t, 5.0, 5.1);   // beat 6 at 5 s
    }

    [Fact]
    public void TempoScalesTime()
    {
        var s = new Sequencer { Tempo = 2 }; var r = new Recorder();
        s.Start(Score(), PlayFrom.Start, sink: r);
        Run(s, r, 10);
        Assert.InRange(r.Ons(0)[5].t, 2.5, 2.6);
    }

    [Fact]
    public void MuteAndSoloParts()
    {
        var s = new Sequencer { Mute = (int)VoicePart.Bass }; var r = new Recorder();
        s.Start(Score(), PlayFrom.Start, sink: r);
        Run(s, r, 20);
        Assert.Empty(r.Ons(3));
        Assert.Equal(12, r.Ons(0).Count);

        s = new Sequencer { Solo = (int)VoicePart.Bass }; r = new Recorder();
        s.Start(Score(), PlayFrom.Start, sink: r);
        Run(s, r, 20);
        Assert.Empty(r.Ons(0));
        Assert.Equal(12, r.Ons(3).Count);
    }

    [Fact]
    public void IntroductionPlaysOnlyTheBracketedMeasures()
    {
        var s = new Sequencer(); var r = new Recorder();
        s.Start(Score(), PlayFrom.Introduction, sink: r);
        Run(s, r, 20);
        var keys = r.Ons(0).Select(o => o.key).ToList();
        Assert.Equal(6, keys.Count);        // measure 1 and measure 4
    }

    [Fact]
    public void RepeatsAPassage()
    {
        var s = new Sequencer(); var r = new Recorder(); var measures = new List<int>();
        s.NoteStarted += (m, _) => measures.Add(m);
        s.Start(Score(), PlayFrom.Start, loop: true, loopFrom: 1, loopTo: 2, sink: r);
        Run(s, r, 15);
        Assert.True(s.IsPlaying);
        Assert.All(measures, m => Assert.InRange(m, 1, 2));
        Assert.True(measures.Count > 12);
        s.Stop(r);
        Assert.False(s.IsPlaying);
    }

    [Fact]
    public void CountInAndMetronomeClick()
    {
        var s = new Sequencer { Metronome = true }; var r = new Recorder();
        s.Start(Score(), PlayFrom.Start, countIn: true, sink: r);
        Run(s, r, 20);
        var clicks = r.Ons(Sequencer.PercussionChannel);
        Assert.Equal(3 + 12, clicks.Count);                 // a measure of count-in, then every beat
        Assert.Equal(Sequencer.ClickAccent, clicks[0].key);
        Assert.InRange(r.Ons(0)[0].t, 3.0, 3.15);           // music starts after the count-in
    }

    [Fact]
    public void FullHymnPlaysTheIntroductionThenEveryVerse()
    {
        var s = new Sequencer(); var r = new Recorder(); var sections = new List<(double t, int section)>();
        s.SectionStarted += v => sections.Add((r.Now, v));
        bool ended = false; s.Ended += () => ended = true;
        s.Start(Score(), PlayFrom.FullHymn, verses: [0, 1, 2], sink: r);
        Run(s, r, 60);
        Assert.True(ended);
        Assert.Equal([-1, 0, 1, 2], sections.Select(x => x.section));
        Assert.Equal(6 + 3 * 12, r.Ons(0).Count);            // introduction (2 measures) + three verses
        // A one-beat breath (1 s at 60 bpm) after the introduction and between verses.
        Assert.InRange(sections[2].t - sections[1].t, 12.9, 13.2);
    }

    [Fact]
    public void PauseAndResumeKeepTheVerse()
    {
        var s = new Sequencer(); var r = new Recorder(); var sections = new List<int>();
        s.SectionStarted += sections.Add;
        s.Start(Score(), PlayFrom.FullHymn, verses: [0, 1], sink: r);
        Run(s, r, 20);                                         // in verse 1 (index 0)
        s.Pause(r);
        Assert.False(s.IsPlaying);
        Assert.True(s.CanResume);
        int before = r.Ons(0).Count;
        s.Resume();
        Run(s, r, 60);
        Assert.Equal([-1, 0, 1], sections);
        Assert.Equal(6 + 2 * 12, r.Ons(0).Count + 0 * before);
    }

    [Fact]
    public void FullHymnFromTheMiddleSkipsTheIntroduction()
    {
        var s = new Sequencer(); var r = new Recorder(); var sections = new List<int>();
        s.SectionStarted += sections.Add;
        s.Start(Score(), PlayFrom.FullHymn, position: 6, verses: [0, 1, 2], startVerse: 1, sink: r);
        Run(s, r, 60);
        Assert.Equal([1, 2], sections);                       // carries on through the remaining verses
        Assert.Equal(6 + 12, r.Ons(0).Count);                 // half of verse 2, then all of verse 3
    }

    [Fact]
    public void LastVerseSlowsAtTheEnd()
    {
        var s = new Sequencer(); var r = new Recorder();
        s.Start(Score(), PlayFrom.FullHymn, verses: [0], sink: r);
        Run(s, r, 60);
        var on = r.Ons(0).Select(o => o.t).ToList();          // introduction (6) then the verse (12)
        double early = on[8] - on[7], late = on[^1] - on[^2];
        Assert.InRange(early, 0.95, 1.05);
        Assert.True(late > early * 1.1, $"last beat {late:0.00}s should be slower than {early:0.00}s");
    }

    [Fact]
    public void FermatasAreHeld()
    {
        var d = MusicXml.Parse("""
            <?xml version="1.0"?><score-partwise><part-list><score-part id="P1"/></part-list><part id="P1">
            <measure number="1"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>
            <note><pitch><step>C</step><octave>4</octave></pitch><duration>2</duration></note>
            <note><pitch><step>D</step><octave>4</octave></pitch><duration>2</duration><notations><fermata/></notations></note></measure>
            <measure number="2"><note><pitch><step>E</step><octave>4</octave></pitch><duration>4</duration></note></measure>
            </part></score-partwise>
            """);
        var info = ScoreAnalyzer.Analyze(d);
        var e = info.Events;
        Assert.Equal(2, e[0].D);
        Assert.Equal(3.5, e[1].D);                            // a half note held 1¾ times
        Assert.Equal(5.5, e[2].T);                            // the next measure starts later
        Assert.Equal(5.5, info.Measures[0].Length);
        Assert.Equal(5.5, info.Measures[1].Start);
    }

    [Fact]
    public void StartsFromAPosition()
    {
        var s = new Sequencer(); var r = new Recorder();
        s.Start(Score(), PlayFrom.Position, position: 6, sink: r);
        Run(s, r, 20);
        Assert.Equal(6, r.Ons(0).Count);
    }
}
