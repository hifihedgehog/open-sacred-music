using Hymns.Core.Music;
using MeltySynth;

namespace Hymns.Core.Services;

/// <summary>Renders an accompaniment to a WAV file (faster than real time), with the same instruments,
/// tempo and verses as playback, e.g. for a meeting where no one plays and no laptop is available.</summary>
public static class AudioExport
{
    const int SampleRate = 44100;

    /// <param name="Emphasis">A practice track: the channel (0 soprano/melody … 3 bass) brought forward; the others play softly to the sides.</param>
    public sealed record Options(int[] Programs, int Reverb, double Tempo, int Mute, int Solo, PlayFrom From, IReadOnlyList<int>? Verses, int? Emphasis = null, bool Introduction = true);

    public static async Task RenderWavAsync(string bankPath, PlaybackScore score, Options o, string path, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            var synth = new Synthesizer(bankPath, new SynthesizerSettings(SampleRate) { EnableReverbAndChorus = true, MaximumPolyphony = 128 });
            int[] pans = [56, 72, 56, 72, 64];
            for (int ch = 0; ch < 5; ch++)
            {
                synth.ProcessMidiMessage(ch, 0xC0, o.Programs[ch], 0);
                bool lead = o.Emphasis == ch;
                synth.ProcessMidiMessage(ch, 0xB0, 10, o.Emphasis == null || lead ? (lead ? 64 : pans[ch]) : (ch % 2 == 0 ? 30 : 98));
                synth.ProcessMidiMessage(ch, 0xB0, 7, o.Emphasis == null ? 100 : lead ? 127 : 48);
                synth.ProcessMidiMessage(ch, 0xB0, 91, o.Reverb);
                synth.ProcessMidiMessage(ch, 0xB0, 93, o.Reverb / 6);
            }
            var seq = new Sequencer { Tempo = o.Tempo, Mute = o.Mute, Solo = o.Solo };
            var sink = new Sink(synth);
            seq.Start(score, o.From, verses: o.Verses, sink: sink, introduction: o.Introduction);

            // Rough length for progress: the music once per section.
            int sections = o.From == PlayFrom.FullHymn ? Math.Max(1, o.Verses?.Count ?? 1) + (o.Introduction && score.Introduction.Count > 0 ? 1 : 0) : 1;
            double expected = sections * score.Length * 60 / (score.Bpm * o.Tempo) + 2;

            const int block = 512;
            float[] l = new float[block], r = new float[block];
            string tmp = path + ".part";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(fs))
            {
                WriteHeader(w, 0);
                long frames = 0, tail = SampleRate * 3;   // let the last chord and the hall ring out
                long limit = (long)SampleRate * 60 * 30;  // 30 minutes at most
                while ((seq.IsPlaying || tail > 0) && frames < limit)
                {
                    ct.ThrowIfCancellationRequested();
                    if (seq.IsPlaying) seq.Advance((double)block / SampleRate, sink); else tail -= block;
                    synth.Render(l, r);
                    for (int i = 0; i < block; i++)
                    {
                        w.Write((short)Math.Clamp(l[i] * 0.9f * 32767f, -32768f, 32767f));
                        w.Write((short)Math.Clamp(r[i] * 0.9f * 32767f, -32768f, 32767f));
                    }
                    frames += block;
                    if (frames % (SampleRate * 2) < block) progress?.Report(Math.Min(0.99, frames / (double)SampleRate / expected));
                }
                fs.Position = 0;
                WriteHeader(w, frames * 4);
            }
            File.Move(tmp, path, overwrite: true);
            progress?.Report(1);
        }, ct);
    }

    static void WriteHeader(BinaryWriter w, long dataBytes)
    {
        w.Write("RIFF"u8); w.Write((int)(36 + dataBytes)); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(SampleRate); w.Write(SampleRate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write((int)dataBytes);
    }

    sealed class Sink(Synthesizer s) : ISynthSink
    {
        public void NoteOn(int channel, int key, int velocity) => s.NoteOn(channel, key, velocity);
        public void NoteOff(int channel, int key) => s.NoteOff(channel, key);
        public void AllNotesOff() => s.NoteOffAll(false);
    }
}
