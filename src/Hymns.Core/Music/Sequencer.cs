namespace Hymns.Core.Music;

/// <summary>Receives what the sequencer plays (a General MIDI synthesizer).</summary>
public interface ISynthSink
{
    void NoteOn(int channel, int key, int velocity);
    void NoteOff(int channel, int key);
    void AllNotesOff();
}

/// <summary>What to play: note events in played order (quarter-note times) and the measures.</summary>
public sealed class PlaybackScore
{
    public required IReadOnlyList<NoteEvent> Events { get; init; }
    public required IReadOnlyList<PlayedMeasure> Measures { get; init; }
    public IReadOnlyList<TimeSpanQ> Introduction { get; init; } = [];
    public double Bpm { get; init; } = 90;
    public int PulseCount { get; init; } = 4;
    public double PulseLength { get; init; } = 1;
    /// <summary>Metronome beats; when empty, every pulse from the start of each measure.</summary>
    public IReadOnlyList<Beat> Beats { get; init; } = [];
    /// <summary>Each verse's span when the written form goes through the verses itself (see <see cref="ScoreInfo.VerseSpans"/>).</summary>
    public IReadOnlyList<TimeSpanQ> VerseSpans { get; init; } = [];
    public TimeSpanQ? VerseTail { get; init; }
    public double Length => Measures.Count == 0 ? (Events.Count == 0 ? 0 : Events.Max(e => e.T + e.D)) : Measures[^1].Start + Measures[^1].Length;

    /// <summary>What to play for a score. <paramref name="verseCount"/>: the song's verses (from its words);
    /// a written-out part beyond them (a closing line everyone sings) is played after the last verse chosen.</summary>
    public static PlaybackScore From(ScoreInfo info, int verseCount = 0)
    {
        var spans = info.VerseSpans;
        var tail = info.VerseTail;
        if (verseCount > 0 && spans.Count > verseCount)
        {
            var extra = spans.Skip(verseCount).Where(s => s.End > s.Start).ToList();
            if (tail != null) extra.Add(tail);
            tail = extra.Count == 0 ? null : new TimeSpanQ(extra.Min(s => s.Start), extra.Max(s => s.End));
            spans = spans.Take(verseCount).ToList();
        }
        return new()
        {
            Events = info.Events, Measures = info.Measures, Introduction = info.Introduction, Bpm = info.Bpm,
            PulseCount = info.Pulse.count, PulseLength = info.Pulse.length,
            Beats = info.MetronomeBeats, VerseSpans = spans, VerseTail = tail,
        };
    }

    /// <summary>The verse (index into <see cref="VerseSpans"/>) a played time falls in, or -1.</summary>
    public int VerseAt(double t)
    {
        for (int i = 0; i < VerseSpans.Count; i++)
            if (t >= VerseSpans[i].Start - 1e-6 && t < VerseSpans[i].End - 1e-6) return i;
        return -1;
    }

    /// <summary>The music a verse is played to in a written-out form: its own span; for a verse the form doesn't
    /// write out (more verses in the words than in the music), the first verse's, but only when every verse
    /// is played to the same measures. Otherwise null: that verse is already in the written form.</summary>
    public TimeSpanQ? SpanFor(int verse) =>
        verse < 0 || VerseSpans.Count == 0 ? null : verse < VerseSpans.Count ? VerseSpans[verse] : SpansAlike ? VerseSpans[0] : null;

    bool? alike;
    bool SpansAlike => alike ??= VerseTail == null && VerseSpans.Count > 0 && VerseSpans.All(s => MeasuresIn(s).SequenceEqual(MeasuresIn(VerseSpans[0])));
    IEnumerable<int> MeasuresIn(TimeSpanQ s) => Measures.Where(m => m.Start >= s.Start - 1e-6 && m.Start < s.End - 1e-6).Select(m => m.Index);

    static bool Within(double t, TimeSpanQ? s) => s != null && t >= s.Start - 1e-6 && t < s.End - 1e-6;

    /// <summary>Where a written measure is played: in <paramref name="verse"/>'s music when the written form
    /// carries the verses, else in the closing part, else its first time.</summary>
    public PlayedMeasure? Occurrence(int measure, int verse = -1)
    {
        var span = SpanFor(verse);
        return Measures.FirstOrDefault(m => m.Index == measure && Within(m.Start, span))
            ?? (verse >= 0 ? Measures.FirstOrDefault(m => m.Index == measure && Within(m.Start, VerseTail)) : null)
            ?? Measures.FirstOrDefault(m => m.Index == measure);
    }

    /// <summary>Which of <paramref name="verses"/> to start from to play from <paramref name="position"/>, while
    /// <paramref name="current"/> is the verse playing or chosen.</summary>
    public int StartIndex(double position, IReadOnlyList<int> verses, int current)
    {
        int keep = Math.Max(0, verses.ToList().IndexOf(current));
        if (VerseSpans.Count == 0 || Within(position, SpanFor(current))) return keep;
        int v = VerseAt(position);
        return v >= 0 && verses.Contains(v) ? verses.ToList().IndexOf(v) : keep;   // else the closing part
    }

    /// <summary>The beats to click: <see cref="Beats"/>, or each measure's pulses.</summary>
    internal IReadOnlyList<Beat> ClickBeats()
    {
        if (Beats.Count > 0) return Beats;
        var list = new List<Beat>();
        foreach (var m in Measures)
            for (double o = 0; o < m.Length - 1e-6; o += PulseLength) list.Add(new Beat(m.Start + o, o < 1e-9));
        return list;
    }
}

public enum PlayFrom { Start, Position, Introduction, FullHymn }

/// <summary>Plays a score through a synthesizer in real time: tempo, count-in, metronome, mute/solo of
/// voice parts, the hymnbook introduction, and repeating a passage. Call <see cref="Advance"/> from the
/// audio thread with the time each audio block covers; everything else may be called from any thread.</summary>
public sealed class Sequencer
{
    public const int PercussionChannel = 9;
    public const int ClickAccent = 76, Click = 77;          // GM hi / low wood block

    readonly object gate = new();
    PlaybackScore? score;
    List<TimeSpanQ> segments = [];
    List<int> labels = [];                                   // per segment: -1 introduction, else verse index
    double breath;                                           // quarters of silence between sections
    int segment, nextEvent;
    double pos;                                              // quarters, within the score
    double countInLeft;                                      // quarters of count-in still to play
    double gapLeft;                                          // seconds of silence between segments
    int countInBeat;
    int nextBeat;                                            // index into beats
    double slowFromAt;                                       // where the closing ritardando begins
    IReadOnlyList<Beat> beats = [];
    bool loop;
    bool ritard;                                             // slow down at the very end (full hymn)
    readonly List<(int channel, int key, double end)> sounding = [];

    public double Tempo { get; set; } = 1.0;                 // 1 = as written
    public int Mute { get; set; }                            // VoicePart bits
    public int Solo { get; set; }
    public bool Metronome { get; set; }
    public bool IsPlaying { get; private set; }
    public double Position { get { lock (gate) return pos; } }
    /// <summary>Raised (on the audio thread) when a note group starts: written measure index and offset.</summary>
    public event Action<int, double>? NoteStarted;
    /// <summary>Raised (on the audio thread) when playback reaches the end.</summary>
    public event Action? Ended;
    /// <summary>Raised (on the audio thread) when a section begins: -1 the introduction, else the verse index (0-based).</summary>
    public event Action<int>? SectionStarted;
    /// <summary>The section playing: -1 the introduction, else the verse index.</summary>
    public int Section { get { lock (gate) return segment < labels.Count ? labels[segment] : 0; } }

    /// <summary>Which MIDI channel plays a part. Soprano/melody 0, alto 1, tenor 2, bass 3, accompaniment 4.</summary>
    public static int ChannelFor(int parts) =>
        (parts & (int)VoicePart.Soprano) != 0 ? 0 :
        (parts & (int)VoicePart.Alto) != 0 ? 1 :
        (parts & (int)VoicePart.Tenor) != 0 ? 2 :
        (parts & (int)VoicePart.Bass) != 0 ? 3 : 4;

    bool Audible(int parts) => (parts & (Solo != 0 ? Solo : ~Mute)) != 0;

    /// <summary>Starts playing. <paramref name="loopFrom"/>/<paramref name="loopTo"/> are written measure
    /// indexes (inclusive) of a passage to repeat; <paramref name="loop"/> repeats it (or the whole song).</summary>
    /// <para><see cref="PlayFrom.FullHymn"/> plays the hymnbook introduction, then the whole hymn once for each
    /// of <paramref name="verses"/> (verse indexes), with a breath between, as an accompanist would.</para>
    public void Start(PlaybackScore s, PlayFrom from, double position = 0, bool loop = false, int? loopFrom = null, int? loopTo = null, bool countIn = false, ISynthSink? sink = null, IReadOnlyList<int>? verses = null, int startVerse = 0, bool introduction = true)
    {
        lock (gate)
        {
            sink?.AllNotesOff();
            sounding.Clear();
            score = s;
            this.loop = loop;
            double end = s.Length;
            segments = [];
            labels = [];
            breath = s.PulseLength;
            if (from == PlayFrom.FullHymn)
            {
                // From the top: introduction, then each verse. From the middle (a verse, or a place in it):
                // carry on from there through the remaining verses.
                IReadOnlyList<int> list = verses is { Count: > 0 } ? verses : [0];
                int first = Math.Clamp(startVerse, 0, list.Count - 1);
                bool fromTop = introduction && first == 0 && position <= 1e-6;
                if (fromTop) foreach (var span in s.Introduction) { segments.Add(span); labels.Add(-1); }
                if (s.VerseSpans.Count > 0 && s.VerseTail is { } closing && position > closing.Start + 1e-6 && position < closing.End - 1e-6)
                {
                    // From a place in the closing part (a coda clicked on): play on from there.
                    segments.Add(new TimeSpanQ(position, closing.End)); labels.Add(list[first]);
                }
                else if (s.VerseSpans.Count > 0)
                {
                    // The written form already goes through the verses: play each chosen verse's part of it,
                    // then whatever closes the song.
                    for (int i = first; i < list.Count; i++)
                    {
                        // A verse the form doesn't write out is sung to the first verse's music, when that's how the
                        // song goes round; otherwise it's already in the written form.
                        if (s.SpanFor(list[i]) is not { } span || span.End <= span.Start) continue;
                        double begin = i == first && position > span.Start + 1e-6 && position < span.End - 1e-6 ? position : span.Start;
                        segments.Add(new TimeSpanQ(begin, span.End)); labels.Add(list[i]);
                    }
                    if (s.VerseTail is { } tail && segments.Count > 0 && segments[^1].End < tail.End - 1e-6)
                    {
                        // Joined to the last verse when it follows straight on, so there's no breath before it.
                        if (Math.Abs(segments[^1].End - tail.Start) < 1e-6) segments[^1] = segments[^1] with { End = tail.End };
                        else { segments.Add(tail); labels.Add(labels[^1]); }
                    }
                }
                else
                    for (int i = first; i < list.Count; i++) { segments.Add(new TimeSpanQ(i == first ? Math.Clamp(position, 0, end) : 0, end)); labels.Add(list[i]); }
                countIn = countIn && (!fromTop || s.Introduction.Count == 0);
            }
            else if (from == PlayFrom.Introduction && s.Introduction.Count > 0)
            {
                segments.AddRange(s.Introduction);
                labels.AddRange(s.Introduction.Select(_ => -1));
            }
            else if (loopFrom is int a && loopTo is int b)
            {
                var ma = s.Measures.FirstOrDefault(m => m.Index == a);
                var mb = ma == null ? null : s.Measures.FirstOrDefault(m => m.Index == b && m.Start >= ma.Start - 1e-6);
                if (ma != null && mb != null && mb.Start + mb.Length > ma.Start) segments.Add(new TimeSpanQ(ma.Start, mb.Start + mb.Length));
            }
            // Nothing to play in a section (a place past its end, say) is dropped, so looping can never spin.
            for (int i = segments.Count - 1; i >= 0; i--)
                if (segments[i].End <= segments[i].Start + 1e-9) { segments.RemoveAt(i); if (i < labels.Count) labels.RemoveAt(i); }
            if (segments.Count == 0) segments.Add(new TimeSpanQ(from == PlayFrom.Position ? Math.Clamp(position, 0, end) : 0, end));
            if (segments[0].End <= segments[0].Start + 1e-9) { IsPlaying = false; return; }   // nothing to play at all
            while (labels.Count < segments.Count) labels.Add(0);
            ritard = from == PlayFrom.FullHymn;
            // The slowing at the end covers the last two measures of the last section.
            var lastSeg = segments[^1];
            var lastTwo = s.Measures.Where(m => m.Start >= lastSeg.Start - 1e-6 && m.Start < lastSeg.End - 1e-6).TakeLast(2).ToList();
            slowFromAt = lastTwo.Count > 0 ? lastTwo[0].Start : lastSeg.End - 2 * s.PulseCount * s.PulseLength;
            segment = 0;
            BeginSegment();
            countInLeft = countIn && from != PlayFrom.Introduction ? s.PulseCount * s.PulseLength : 0;
            countInBeat = 0;
            gapLeft = 0.05;                                  // a breath before the first note
            IsPlaying = true;
        }
    }

    void BeginSegment()
    {
        if (segment == 0 || labels[segment] != labels[segment - 1]) SectionStarted?.Invoke(labels[segment]);
        pos = segments[segment].Start;
        nextEvent = 0;
        while (nextEvent < score!.Events.Count && score.Events[nextEvent].T < pos - 1e-6) nextEvent++;
        beats = score.ClickBeats();
        nextBeat = 0;
        while (nextBeat < beats.Count && beats[nextBeat].T < pos - 1e-6) nextBeat++;
    }

    /// <summary>Stops the sound but keeps the place (section and position) so <see cref="Resume"/> continues.</summary>
    public void Pause(ISynthSink? sink = null)
    {
        lock (gate)
        {
            IsPlaying = false;
            foreach (var n in sounding) sink?.NoteOff(n.channel, n.key);
            sounding.Clear();
            if (score != null)
            {
                nextEvent = 0;
                while (nextEvent < score.Events.Count && score.Events[nextEvent].T < pos - 1e-6) nextEvent++;
            }
        }
    }

    public bool CanResume { get { lock (gate) return score != null && !IsPlaying && segment < segments.Count; } }

    public void Resume()
    {
        lock (gate)
        {
            if (score == null || segment >= segments.Count) return;
            gapLeft = 0.05;
            IsPlaying = true;
        }
    }

    public void Stop(ISynthSink? sink = null)
    {
        lock (gate)
        {
            IsPlaying = false;
            sounding.Clear();
            sink?.AllNotesOff();
        }
    }

    /// <summary>Moves playback on by <paramref name="seconds"/> of audio, sending notes to <paramref name="sink"/>.</summary>
    public void Advance(double seconds, ISynthSink sink)
    {
        bool ended = false;
        lock (gate)
        {
            if (!IsPlaying || score == null) return;
            double qps = score.Bpm * Math.Max(0.1, Tempo) / 60.0;   // quarters per second
            while (seconds > 1e-9 && IsPlaying)
            {
                if (gapLeft > 0)
                {
                    double g = Math.Min(gapLeft, seconds);
                    gapLeft -= g; seconds -= g;
                    continue;
                }
                if (countInLeft > 0)
                {
                    double len = score.PulseLength, total = score.PulseCount * len;
                    double done = total - countInLeft;
                    while (countInBeat < score.PulseCount && countInBeat * len <= done + 1e-9)
                    {
                        int key = countInBeat == 0 ? ClickAccent : Click;
                        sink.NoteOn(PercussionChannel, key, 100);
                        sink.NoteOff(PercussionChannel, key);
                        countInBeat++;
                    }
                    double nextClick = countInBeat < score.PulseCount ? countInBeat * len : total;
                    double dq = Math.Min(Math.Max(nextClick - done, 1e-9), seconds * qps);
                    countInLeft = Math.Max(0, countInLeft - dq); seconds -= dq / qps;
                    continue;
                }

                var seg = segments[segment];
                // A gentle ritardando over the last two measures of the last verse (to about 80%).
                double q = qps;
                if (ritard && segment == segments.Count - 1)
                {
                    double slowFrom = slowFromAt, span = seg.End - slowFrom;
                    if (span > 1e-6 && pos > slowFrom) q = qps * (1 - 0.2 * Math.Min(1, (pos - slowFrom) / span));
                }
                double target = Math.Min(Math.Min(seg.End, pos + seconds * q), pos + 0.25);

                // Notes ending before the target time.
                for (int i = sounding.Count - 1; i >= 0; i--)
                    if (sounding[i].end <= target + 1e-9) { sink.NoteOff(sounding[i].channel, sounding[i].key); sounding.RemoveAt(i); }

                // Metronome clicks.
                while (nextBeat < beats.Count && beats[nextBeat].T < target - 1e-9)
                {
                    var b = beats[nextBeat++];
                    if (!Metronome || b.T < pos - 1e-9 || b.T < seg.Start - 1e-9) continue;
                    sink.NoteOn(PercussionChannel, b.Down ? ClickAccent : Click, b.Down ? 100 : 80);
                    sink.NoteOff(PercussionChannel, b.Down ? ClickAccent : Click);
                }

                // New notes.
                double lastOnset = double.NaN;
                while (nextEvent < score.Events.Count && score.Events[nextEvent].T < target - 1e-9)
                {
                    var e = score.Events[nextEvent++];
                    if (e.T < seg.Start - 1e-6 || e.T >= seg.End - 1e-6) continue;
                    if (e.T != lastOnset) { lastOnset = e.T; NoteStarted?.Invoke(e.Measure, e.Offset); }
                    if (!Audible(e.Parts)) continue;
                    int audible = e.Parts & (Solo != 0 ? Solo : ~Mute);
                    int ch = e.Parts == 0xFF ? 0 : ChannelFor(audible);
                    int vel = ch == 0 ? 96 : 84;
                    // A unison (one note for two parts) isn't doubled; a repeated key restarts cleanly.
                    int same = sounding.FindIndex(n => n.channel == ch && n.key == e.Midi);
                    if (same >= 0) { sink.NoteOff(ch, e.Midi); sounding.RemoveAt(same); }
                    sink.NoteOn(ch, e.Midi, vel);
                    sounding.Add((ch, e.Midi, Math.Min(seg.End, e.T + e.D) - 0.02));
                }

                seconds -= (target - pos) / q;
                pos = target;
                if (pos >= seg.End - 1e-9)
                {
                    foreach (var n in sounding) sink.NoteOff(n.channel, n.key);
                    sounding.Clear();
                    double endedAt = seg.End;
                    segment++;
                    if (segment >= segments.Count)
                    {
                        if (!loop) { IsPlaying = false; ended = true; break; }
                        segment = 0;
                    }
                    BeginSegment();
                    // A breath of one beat between sections, but not where the music runs straight on (a D.C. back
                    // into the refrain for the next verse).
                    bool runsOn = Math.Abs(segments[segment].Start - endedAt) < 1e-6;
                    gapLeft = (segments.Count > 1 || loop) && !runsOn ? breath / qps : 0;
                }
            }
        }
        if (ended) Ended?.Invoke();
    }
}
