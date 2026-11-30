using Hymns.Core.Text;

namespace Hymns.Core.Music;

/// <summary>Key signatures: names and the choices offered for transposing.</summary>
public static class Keys
{
    static readonly string[] Major = ["C♭", "G♭", "D♭", "A♭", "E♭", "B♭", "F", "C", "G", "D", "A", "E", "B", "F♯", "C♯"];
    static readonly string[] Minor = ["A♭", "E♭", "B♭", "F", "C", "G", "D", "A", "E", "B", "F♯", "C♯", "G♯", "D♯", "A♯"];

    /// <summary>"E♭ major" for fifths -3, mode major.</summary>
    public static string Name(int fifths, bool minor = false)
    {
        fifths = Math.Clamp(fifths, -7, 7);
        string tonic = (minor ? Minor : Major)[fifths + 7];
        return minor ? L.F("{0} minor", tonic) : L.F("{0} major", tonic);
    }

    /// <summary>How many semitones a change of key by <paramref name="fifthsDelta"/> moves the music
    /// (nearest direction unless <paramref name="octave"/> asks for up (1) or down (-1)).</summary>
    public static (int letters, int semitones) Interval(int fifthsDelta, int octave = 0)
    {
        // Each fifth is 4 letters and 7 semitones. Take whole octaves off both together, so the letters
        // and semitones still describe the same interval (G to G♭ is the same letter, a semitone down).
        int letters = 4 * fifthsDelta, semis = 7 * fifthsDelta;
        int octaves = (int)Math.Floor(semis / 12.0);
        letters -= 7 * octaves; semis -= 12 * octaves;
        if (semis == 0 && letters == 0) return (7 * octave, 12 * octave);
        bool down = octave < 0 || (octave == 0 && semis > 6);
        if (down) { letters -= 7; semis -= 12; }
        return (letters, semis);
    }

    public sealed record KeyChoice(int FifthsDelta, int TargetFifths, int Semitones, string Name);

    /// <summary>The twelve keys a song written in <paramref name="writtenFifths"/> can be moved to,
    /// from lowest to highest (nearest-direction semitone shifts −6…+5).</summary>
    public static IReadOnlyList<KeyChoice> Choices(int writtenFifths, bool minor = false)
    {
        var list = new List<KeyChoice>();
        for (int s = -6; s <= 5; s++)
        {
            int d = Mod(7 * s, 12);            // fifths change for s semitones (7·7 ≡ 1 mod 12)
            int target = writtenFifths + d;
            while (target > 5) target -= 12;   // spell in the range G♭…B (flats preferred)
            while (target < -6) target += 12;
            if (s == 0) target = writtenFifths;   // the written key stays as written (F♯, C♯ and C♭ too)
            int delta = target - writtenFifths;
            var (_, semis) = Interval(delta);
            list.Add(new KeyChoice(delta, target, semis, Name(target, minor)));
        }
        return list.OrderBy(k => k.Semitones).ToList();
    }

    static int Mod(int a, int m) => ((a % m) + m) % m;
}
