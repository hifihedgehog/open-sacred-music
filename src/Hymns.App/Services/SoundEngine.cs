using System.Runtime.InteropServices;
using Hymns.Core.Music;
using MeltySynth;
using NAudio.Wave;

namespace Hymns.App.Services;

/// <summary>Plays music with sampled instruments (the GeneralUser GS sound bank through MeltySynth, with
/// concert-hall reverb) to the default audio device. One instrument per voice part:
/// channel 0 soprano/melody, 1 alto, 2 tenor, 3 bass, 4 accompaniment; 9 is percussion (clicks).</summary>
public sealed class SoundEngine : IDisposable
{
    const int SampleRate = 48000;
    readonly AppEnvironment env;
    readonly object gate = new();
    Synthesizer? synth;
    Sink? sink;
    IWavePlayer? output;
    Task? loading;
    readonly int[] programs = [19, 19, 19, 19, 19];
    readonly int[] volumes = [100, 100, 100, 100, 100];
    int reverb = 70;

    public Sequencer Sequencer { get; } = new();
    public float Volume { get; set; } = 0.8f;
    public bool IsReady => synth != null;

    public SoundEngine(AppEnvironment env) => this.env = env;

    /// <summary>Loads the sound bank (about half a second, once) and opens the audio device.</summary>
    public Task EnsureReadyAsync()
    {
        // A start that failed (no audio device yet, say) is tried again the next time.
        if (loading is { IsFaulted: true } or { IsCanceled: true }) loading = null;
        return loading ??= Task.Run(() =>
    {
        string bank = Path.Combine(env.InstallFolder, "Sounds", "GeneralUser-GS.sf2");
        var s = new Synthesizer(bank, new SynthesizerSettings(SampleRate) { EnableReverbAndChorus = true, MaximumPolyphony = 128 });
        lock (gate)
        {
            synth = s;
            sink = new Sink(s);
            ApplyInstruments();
        }
        var player = new WasapiPlayerBuilder().WithLatency(50).Build();
        player.Init(new Provider(this));
        player.Play();
        output = player;
    });
    }

    /// <summary>Chooses the instrument for each part (soprano, alto, tenor, bass, accompaniment) and the reverb (0–127).</summary>
    public void SetInstruments(IReadOnlyList<int> programsPerPart, int reverbAmount)
    {
        lock (gate)
        {
            for (int i = 0; i < 5 && i < programsPerPart.Count; i++) programs[i] = programsPerPart[i];
            reverb = Math.Clamp(reverbAmount, 0, 127);
            ApplyInstruments();
        }
    }

    /// <summary>Loudness of one part (0–127).</summary>
    public void SetPartVolume(int part, int volume)
    {
        lock (gate)
        {
            volumes[part] = Math.Clamp(volume, 0, 127);
            synth?.ProcessMidiMessage(part, 0xB0, 7, volumes[part]);
        }
    }

    void ApplyInstruments()
    {
        if (synth == null) return;
        int[] pans = [56, 72, 56, 72, 64];   // a little width between the parts
        for (int ch = 0; ch < 5; ch++)
        {
            synth.ProcessMidiMessage(ch, 0xC0, programs[ch], 0);
            synth.ProcessMidiMessage(ch, 0xB0, 7, volumes[ch]);
            synth.ProcessMidiMessage(ch, 0xB0, 10, pans[ch]);
            synth.ProcessMidiMessage(ch, 0xB0, 91, reverb);        // reverb send
            synth.ProcessMidiMessage(ch, 0xB0, 93, reverb / 6);    // a touch of chorus
        }
        synth.ProcessMidiMessage(Sequencer.PercussionChannel, 0xB0, 7, 90);
        synth.ProcessMidiMessage(Sequencer.PercussionChannel, 0xB0, 91, 10);
    }

    public void Play(PlaybackScore score, PlayFrom from, double position, bool loop, int? loopFrom, int? loopTo, bool countIn,
        IReadOnlyList<int>? verses = null, int startVerse = 0, bool introduction = true)
    {
        lock (gate) Sequencer.Start(score, from, position, loop, loopFrom, loopTo, countIn, sink, verses, startVerse, introduction);
    }

    public string BankPath => Path.Combine(env.InstallFolder, "Sounds", "GeneralUser-GS.sf2");

    public void Pause()
    {
        lock (gate) Sequencer.Pause(sink);
    }

    public void Resume() => Sequencer.Resume();

    public void Stop()
    {
        lock (gate) Sequencer.Stop(sink);
    }

    /// <summary>Plays one note now (used to preview an instrument).</summary>
    public void Preview(int part, int key)
    {
        lock (gate) synth?.NoteOn(part, key, 90);
        _ = Task.Delay(700).ContinueWith(_ => { lock (gate) synth?.NoteOff(part, key); });
    }

    sealed class Sink(Synthesizer s) : ISynthSink
    {
        public void NoteOn(int channel, int key, int velocity) => s.NoteOn(channel, key, velocity);
        public void NoteOff(int channel, int key) => s.NoteOff(channel, key);
        public void AllNotesOff() => s.NoteOffAll(false);
    }

    /// <summary>Feeds the audio device: advances the sequencer in small steps and renders the synthesizer.</summary>
    sealed class Provider(SoundEngine engine) : IWaveProvider
    {
        const int Block = 256;
        readonly float[] left = new float[Block], right = new float[Block];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

        public int Read(Span<byte> buffer)
        {
            var output = MemoryMarshal.Cast<byte, float>(buffer);
            int frames = output.Length / 2;
            int done = 0;
            while (done < frames)
            {
                int n = Math.Min(Block, frames - done);
                lock (engine.gate)
                {
                    var s = engine.synth;
                    if (s == null || engine.sink == null) { output.Slice(done * 2, n * 2).Clear(); done += n; continue; }
                    engine.Sequencer.Advance((double)n / SampleRate, engine.sink);
                    s.Render(left.AsSpan(0, n), right.AsSpan(0, n));
                }
                float v = engine.Volume;
                for (int i = 0; i < n; i++)
                {
                    output[(done + i) * 2] = left[i] * v;
                    output[(done + i) * 2 + 1] = right[i] * v;
                }
                done += n;
            }
            return frames * 2 * sizeof(float);
        }
    }

    public void Dispose()
    {
        try { output?.Stop(); output?.Dispose(); } catch { }
    }
}
