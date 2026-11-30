using Hymns.Core.Text;

namespace Hymns.Core.Music;

/// <summary>Reads Standard MIDI Files into the same note events the score player uses
/// (times in quarter notes; every note counts as "all parts").</summary>
public static class MidiFile
{
    public sealed record Song(IReadOnlyList<NoteEvent> Events, double Bpm, int Beats, int BeatType)
    {
        public double Length => Events.Count == 0 ? 0 : Events.Max(e => e.T + e.D);
    }

    public static Song Read(byte[] data)
    {
        int p = 0;
        string Chunk() { var s = System.Text.Encoding.ASCII.GetString(data, p, 4); p += 4; return s; }
        int U32() { int v = data[p] << 24 | data[p + 1] << 16 | data[p + 2] << 8 | data[p + 3]; p += 4; return v; }
        int U16() { int v = data[p] << 8 | data[p + 1]; p += 2; return v; }

        if (data.Length < 14 || Chunk() != "MThd") throw new InvalidDataException(L.T("Not a MIDI file."));
        int hlen = U32();
        int start = p;
        U16(); // format
        int tracks = U16();
        int division = U16();
        if ((division & 0x8000) != 0) throw new InvalidDataException(L.T("SMPTE-timed MIDI files aren't supported."));
        double ppq = Math.Max(1, division);
        p = start + hlen;

        // Notes are collected in ticks, then timed with every tempo change (a ritardando, a held last chord).
        var notes = new List<(long from, long to, int note)>();
        var tempos = new List<(long tick, double usPerQuarter)>();
        int beats = 4, beatType = 4;
        for (int t = 0; t < tracks && p + 8 <= data.Length; t++)
        {
            if (Chunk() != "MTrk") break;
            int len = U32();
            int end = Math.Min(data.Length, p + len);
            long tick = 0;
            int status = 0;
            var on = new Dictionary<(int ch, int note), long>();
            while (p < end)
            {
                tick += VarLen(data, ref p);
                int b = data[p];
                if (b >= 0x80) { status = b; p++; }
                int type = status & 0xF0, ch = status & 0x0F;
                if (status == 0xFF)
                {
                    int meta = data[p++];
                    int mlen = (int)VarLen(data, ref p);
                    if (meta == 0x51 && mlen == 3) tempos.Add((tick, Math.Max(1, data[p] << 16 | data[p + 1] << 8 | data[p + 2])));
                    if (meta == 0x58 && mlen >= 2 && tick == 0) { beats = Math.Max(1, (int)data[p]); beatType = 1 << Math.Min(6, (int)data[p + 1]); }
                    p += mlen;
                    if (meta == 0x2F) break;
                }
                else if (status is 0xF0 or 0xF7) { p += (int)VarLen(data, ref p); }
                else if (type is 0x80 or 0x90)
                {
                    int note = data[p++], vel = data[p++];
                    var key = (ch, note);
                    // A key struck again before it was let go ends the first note there.
                    if (on.Remove(key, out var from) && ch != 9 && tick > from) notes.Add((from, tick, note));
                    if (type == 0x90 && vel > 0) on[key] = tick;
                }
                else if (type is 0xA0 or 0xB0 or 0xE0) p += 2;
                else if (type is 0xC0 or 0xD0) p += 1;
                else p++;
            }
            p = end;
        }

        // Times are in quarter notes at the opening tempo, so a later change of tempo shows up as
        // notes that are longer or shorter.
        tempos.Sort((a, b) => a.tick.CompareTo(b.tick));
        double first = tempos.Count > 0 && tempos[0].tick == 0 ? tempos[0].usPerQuarter : 600_000;
        double Quarters(long tick)
        {
            double us = 0, rate = 600_000; long at = 0;
            if (tempos.Count > 0 && tempos[0].tick == 0) rate = tempos[0].usPerQuarter;
            foreach (var (tt, r) in tempos)
            {
                if (tt >= tick) break;
                us += (tt - at) / ppq * rate; at = tt; rate = r;
            }
            us += (tick - at) / ppq * rate;
            return us / first;
        }
        double bar = beats * 4.0 / beatType;
        var events = notes.Select(n =>
        {
            double s = Quarters(n.from), e = Quarters(n.to);
            return new NoteEvent(Math.Round(s, 4), Math.Round(e - s, 4), n.note, 0xFF, (int)(s / bar), 0);
        }).Where(e => e.D > 0).ToList();
        events.Sort((a, b) => a.T.CompareTo(b.T));
        return new Song(events, 60_000_000.0 / first, beats, beatType);
    }

    static long VarLen(byte[] d, ref int p)
    {
        long v = 0;
        for (int i = 0; i < 4 && p < d.Length; i++)
        {
            byte b = d[p++];
            v = (v << 7) | (uint)(b & 0x7F);
            if ((b & 0x80) == 0) break;
        }
        return v;
    }
}
