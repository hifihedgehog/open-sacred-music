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
    /// <summary>An audio device is open (false while there's none, or another app has it to itself).</summary>
    public bool HasOutput => output != null;

    public SoundEngine(AppEnvironment env) => this.env = env;

    /// <summary>Loads the sound bank (about half a second, once) and opens the audio device (again, if it
    /// was lost).</summary>
    public async Task EnsureReadyAsync()
    {
        // A load that failed is tried again the next time.
        if (loading is { IsFaulted: true } or { IsCanceled: true }) loading = null;
        await (loading ??= Task.Run(LoadBank));
        if (output == null) await OpenOutputAsync();
        // Without a device the music waits (it doesn't move on unheard); the watchdog opens one when it can.
        watchdog ??= new Timer(_ => _ = CheckOutputAsync(), null, 2000, 2000);
    }

    void LoadBank()
    {
        var s = new Synthesizer(BankPath, new SynthesizerSettings(SampleRate) { EnableReverbAndChorus = true, MaximumPolyphony = 128 });
        lock (gate)
        {
            synth = s;
            sink = new Sink(s);
            ApplyInstruments();
        }
    }

    // ---------------------------------------------------------------- the audio device
    // The output follows the default playback device (Windows moves the stream when it changes). If the
    // stream stops anyway (the device was unplugged, disabled, or taken by another app for its own use),
    // a watchdog notices that sound is no longer being asked for and opens the device again every couple of
    // seconds until it works, so the sound comes back by itself: no restart needed. The music waits meanwhile.
    readonly SemaphoreSlim opening = new(1, 1);
    Timer? watchdog;
    long lastRead = Environment.TickCount64;
    volatile bool disposed;

    async Task OpenOutputAsync()
    {
        await opening.WaitAsync();
        try
        {
            // Someone else opened it meanwhile, and it works: nothing to do.
            if (disposed || (output != null && !Stalled)) return;
            Log($"open: output={(output == null ? "none" : "stalled")}, last read {Environment.TickCount64 - Interlocked.Read(ref lastRead)} ms ago");
            CloseOutput();
            // On a background thread: the device's audio thread is set up there, never on the UI thread.
            await Task.Run(async () =>
            {
                var player = await new WasapiPlayerBuilder().WithLatency(50).WithDefaultDeviceStreamRouting().BuildAsync();
                if (disposed) { player.Dispose(); return; }   // the app closed meanwhile
                try
                {
                    var provider = new Provider(this);
                    player.Init(provider);
                    // It stopped by itself (an error): look again at the next check. (One closed here doesn't count.)
                    player.PlaybackStopped += (sender, e) => { Log($"stopped: current={ReferenceEquals(sender, output)} {e.Exception?.Message}"); if (ReferenceEquals(sender, output)) Interlocked.Exchange(ref lastRead, 0); };
                    Interlocked.Exchange(ref lastRead, Environment.TickCount64);
                    output = player; source = provider;
                    player.Play();
                    if (disposed) CloseOutput();   // the app closed while it started
                }
                catch { output = null; source = null; player.Dispose(); throw; }
            });
        }
        catch (Exception ex) { output = null; source = null; Log("open failed: " + ex.Message); }   // no device, or it's in use: the watchdog tries again
        finally { opening.Release(); }
    }

    [System.Diagnostics.Conditional("DEBUG")]
    void Log(string what)
    {
        try { File.AppendAllText(Path.Combine(env.LocalFolder, "viewer.log"), $"{DateTime.Now:HH:mm:ss.fff} [sound] {what}{Environment.NewLine}"); } catch { }
    }

    /// <summary>The device hasn't asked for sound for a while (it always does while open, silence included).</summary>
    bool Stalled => Environment.TickCount64 - Interlocked.Read(ref lastRead) > 1500;

    Provider? source;   // what feeds the open device

    /// <summary>Retires the open device: its source goes silent at once, so it can never move the music on
    /// alongside a new one, and it's closed in the background, where a device that hangs on closing holds
    /// nothing up.</summary>
    void CloseOutput()
    {
        var old = output;
        if (source != null) source.Retired = true;
        output = null; source = null;
        if (old != null) _ = Task.Run(() => { try { old.Stop(); } catch { } try { old.Dispose(); } catch { } });
    }

    /// <summary>Every 2 seconds: is the device still asking for sound? If not (or there's no device open),
    /// open it again.</summary>
    async Task CheckOutputAsync()
    {
        if (disposed || opening.CurrentCount == 0) return;
        if (output == null || Stalled) await OpenOutputAsync();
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

    /// <summary>The loudness set for one part (0–127).</summary>
    public int PartVolume(int part) { lock (gate) return volumes[part]; }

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
        public volatile bool Retired;

        public int Read(Span<byte> buffer)
        {
            if (Retired) { buffer.Clear(); return buffer.Length; }
            Interlocked.Exchange(ref engine.lastRead, Environment.TickCount64);
            var output = MemoryMarshal.Cast<byte, float>(buffer);
            int frames = output.Length / 2;
            int done = 0;
            while (done < frames)
            {
                int n = Math.Min(Block, frames - done);
                lock (engine.gate)
                {
                    if (Retired) { output.Slice(done * 2).Clear(); return frames * 2 * sizeof(float); }   // retired mid-buffer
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
        disposed = true;
        watchdog?.Dispose();
        CloseOutput();
    }
}
