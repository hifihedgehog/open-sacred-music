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
    public double Length => Measures.Count == 0 ? (Events.Count == 0 ? 0 : Events.Max(e => e.T + e.D)) : Measures[^1].Start + Measures[^1].Length;

    public static PlaybackScore From(ScoreInfo info) => new()
    {
        Events = info.Events, Measures = info.Measures, Introduction = info.Introduction, Bpm = info.Bpm,
        PulseCount = info.Pulse.count, PulseLength = info.Pulse.length,
    };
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
    double nextBeat = double.NaN;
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
                var mb = s.Measures.LastOrDefault(m => m.Index == b);
                if (ma != null && mb != null && mb.Start + mb.Length > ma.Start) segments.Add(new TimeSpanQ(ma.Start, mb.Start + mb.Length));
            }
            if (segments.Count == 0) segments.Add(new TimeSpanQ(from == PlayFrom.Position ? Math.Clamp(position, 0, end) : 0, end));
            while (labels.Count < segments.Count) labels.Add(0);
            ritard = from == PlayFrom.FullHymn;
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
        nextBeat = Math.Ceiling(pos / score.PulseLength - 1e-6) * score.PulseLength;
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
                    double span = 2 * score.PulseCount * score.PulseLength, slowFrom = seg.End - span;
                    if (pos > slowFrom) q = qps * (1 - 0.2 * Math.Min(1, (pos - slowFrom) / span));
                }
                double target = Math.Min(Math.Min(seg.End, pos + seconds * q), pos + 0.25);

                // Notes ending before the target time.
                for (int i = sounding.Count - 1; i >= 0; i--)
                    if (sounding[i].end <= target + 1e-9) { sink.NoteOff(sounding[i].channel, sounding[i].key); sounding.RemoveAt(i); }

                // Metronome clicks.
                if (Metronome)
                    while (nextBeat < target - 1e-9)
                    {
                        if (nextBeat >= pos - 1e-9)
                        {
                            bool down = score.Measures.Any(m => Math.Abs(m.Start - nextBeat) < 1e-6);
                            sink.NoteOn(PercussionChannel, down ? ClickAccent : Click, down ? 100 : 80);
                            sink.NoteOff(PercussionChannel, down ? ClickAccent : Click);
                        }
                        nextBeat += score.PulseLength;
                    }
                else while (nextBeat < target - 1e-9) nextBeat += score.PulseLength;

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
                    segment++;
                    if (segment >= segments.Count)
                    {
                        if (!loop) { IsPlaying = false; ended = true; break; }
                        segment = 0;
                    }
                    BeginSegment();
                    gapLeft = segments.Count > 1 || loop ? breath / qps : 0;   // a breath of one beat
                }
            }
        }
        if (ended) Ended?.Invoke();
    }
}
