using Hymns.Core.Text;

namespace Hymns.Core.Music;

/// <summary>A sampled instrument (a General MIDI program in the bundled sound bank).
/// <see cref="Name"/> is in the current language each time it's read.</summary>
public sealed record Instrument(int Program, Func<string> NameText, string Family)
{
    public string Name => NameText();
    public override string ToString() => Name;
}

/// <summary>Instruments for each voice part: soprano, alto, tenor, bass, and accompaniment.
/// <see cref="Id"/> is what settings store; <see cref="Name"/> is in the current language each time it's read.</summary>
public sealed record Ensemble(string Id, Func<string> NameText, int Soprano, int Alto, int Tenor, int Bass, int Accompaniment, int Reverb = 70)
{
    public string Name => NameText();
    public int[] Programs => [Soprano, Alto, Tenor, Bass, Accompaniment];
    public override string ToString() => Name;
}

public static class Instruments
{
    public static readonly IReadOnlyList<Instrument> All =
    [
        new(0, () => L.T("Grand piano"), "Keyboards"), new(1, () => L.T("Bright piano"), "Keyboards"), new(4, () => L.T("Electric piano"), "Keyboards"),
        new(6, () => L.T("Harpsichord"), "Keyboards"), new(8, () => L.T("Celesta"), "Keyboards"),
        new(19, () => L.T("Pipe organ"), "Organs"), new(20, () => L.T("Reed organ"), "Organs"), new(16, () => L.T("Drawbar organ"), "Organs"), new(21, () => L.T("Accordion"), "Organs"),
        new(40, () => L.T("Violin"), "Strings"), new(41, () => L.T("Viola"), "Strings"), new(42, () => L.T("Cello"), "Strings"), new(43, () => L.T("Double bass"), "Strings"),
        new(45, () => L.T("Pizzicato strings"), "Strings"), new(48, () => L.T("String ensemble"), "Strings"), new(49, () => L.T("Slow strings"), "Strings"), new(46, () => L.T("Harp"), "Strings"),
        new(52, () => L.T("Choir (aahs)"), "Voices"), new(53, () => L.T("Voices (oohs)"), "Voices"),
        new(73, () => L.T("Flute"), "Woodwinds"), new(72, () => L.T("Piccolo"), "Woodwinds"), new(74, () => L.T("Recorder"), "Woodwinds"), new(75, () => L.T("Pan flute"), "Woodwinds"),
        new(68, () => L.T("Oboe"), "Woodwinds"), new(69, () => L.T("English horn"), "Woodwinds"), new(71, () => L.T("Clarinet"), "Woodwinds"), new(70, () => L.T("Bassoon"), "Woodwinds"),
        new(64, () => L.T("Soprano sax"), "Woodwinds"), new(65, () => L.T("Alto sax"), "Woodwinds"), new(66, () => L.T("Tenor sax"), "Woodwinds"), new(79, () => L.T("Ocarina"), "Woodwinds"),
        new(56, () => L.T("Trumpet"), "Brass"), new(60, () => L.T("French horn"), "Brass"), new(57, () => L.T("Trombone"), "Brass"), new(58, () => L.T("Tuba"), "Brass"), new(61, () => L.T("Brass section"), "Brass"),
        new(24, () => L.T("Nylon guitar"), "Guitars"), new(25, () => L.T("Steel guitar"), "Guitars"), new(105, () => L.T("Banjo"), "Guitars"), new(32, () => L.T("Acoustic bass"), "Guitars"),
        new(104, () => L.T("Sitar"), "Guitars"), new(107, () => L.T("Koto"), "Guitars"),
        new(9, () => L.T("Glockenspiel"), "Bells and mallets"), new(10, () => L.T("Music box"), "Bells and mallets"), new(11, () => L.T("Vibraphone"), "Bells and mallets"),
        new(12, () => L.T("Marimba"), "Bells and mallets"), new(13, () => L.T("Xylophone"), "Bells and mallets"), new(14, () => L.T("Tubular bells"), "Bells and mallets"),
        new(108, () => L.T("Kalimba"), "Bells and mallets"), new(114, () => L.T("Steel drums"), "Bells and mallets"),
        new(110, () => L.T("Fiddle"), "Folk"), new(109, () => L.T("Bagpipe"), "Folk"), new(22, () => L.T("Harmonica"), "Folk"), new(77, () => L.T("Shakuhachi"), "Folk"), new(78, () => L.T("Whistle"), "Folk"),
    ];

    public static Instrument Get(int program) => All.FirstOrDefault(i => i.Program == program) ?? All[0];

    public static readonly IReadOnlyList<Ensemble> Ensembles =
    [
        new("organ", () => L.T("Pipe organ"), 19, 19, 19, 19, 19, 80),
        new("piano", () => L.T("Grand piano"), 0, 0, 0, 0, 0, 55),
        new("choir", () => L.T("Choir"), 52, 52, 52, 52, 48, 85),
        new("strings", () => L.T("String quartet"), 40, 41, 42, 43, 48, 75),
        new("brass", () => L.T("Brass quartet"), 56, 60, 57, 58, 61, 75),
        new("woodwinds", () => L.T("Woodwind quartet"), 73, 68, 71, 70, 48, 70),
        new("flute-piano", () => L.T("Flute and piano"), 73, 0, 0, 0, 0, 60),
        new("violin-piano", () => L.T("Violin and piano"), 40, 0, 0, 0, 0, 60),
        new("trumpet-organ", () => L.T("Trumpet and organ"), 56, 19, 19, 19, 19, 80),
        new("choir-strings", () => L.T("Choir and strings"), 52, 52, 48, 48, 48, 85),
        new("guitar", () => L.T("Acoustic guitar"), 24, 24, 24, 24, 24, 45),
        new("folk", () => L.T("Banjo and fiddle"), 110, 105, 105, 32, 105, 40),
        new("harp", () => L.T("Harp"), 46, 46, 46, 46, 46, 75),
        new("bells", () => L.T("Bells"), 14, 9, 11, 12, 11, 80),
        new("music-box", () => L.T("Music box"), 10, 10, 10, 10, 10, 70),
        new("harpsichord", () => L.T("Harpsichord"), 6, 6, 6, 6, 6, 55),
    ];

    public static Ensemble GetEnsemble(string? id) => Ensembles.FirstOrDefault(e => e.Id == id) ?? Ensembles[0];
}
