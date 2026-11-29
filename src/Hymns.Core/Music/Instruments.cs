namespace Hymns.Core.Music;

/// <summary>A sampled instrument (a General MIDI program in the bundled sound bank).</summary>
public sealed record Instrument(int Program, string Name, string Family)
{
    public override string ToString() => Name;
}

/// <summary>Instruments for each voice part: soprano, alto, tenor, bass, and accompaniment.</summary>
public sealed record Ensemble(string Id, string Name, int Soprano, int Alto, int Tenor, int Bass, int Accompaniment, int Reverb = 70)
{
    public int[] Programs => [Soprano, Alto, Tenor, Bass, Accompaniment];
    public override string ToString() => Name;
}

public static class Instruments
{
    public static readonly IReadOnlyList<Instrument> All =
    [
        new(0, "Grand piano", "Keyboards"), new(1, "Bright piano", "Keyboards"), new(4, "Electric piano", "Keyboards"),
        new(6, "Harpsichord", "Keyboards"), new(8, "Celesta", "Keyboards"),
        new(19, "Pipe organ", "Organs"), new(20, "Reed organ", "Organs"), new(16, "Drawbar organ", "Organs"), new(21, "Accordion", "Organs"),
        new(40, "Violin", "Strings"), new(41, "Viola", "Strings"), new(42, "Cello", "Strings"), new(43, "Double bass", "Strings"),
        new(45, "Pizzicato strings", "Strings"), new(48, "String ensemble", "Strings"), new(49, "Slow strings", "Strings"), new(46, "Harp", "Strings"),
        new(52, "Choir (aahs)", "Voices"), new(53, "Voices (oohs)", "Voices"),
        new(73, "Flute", "Woodwinds"), new(72, "Piccolo", "Woodwinds"), new(74, "Recorder", "Woodwinds"), new(75, "Pan flute", "Woodwinds"),
        new(68, "Oboe", "Woodwinds"), new(69, "English horn", "Woodwinds"), new(71, "Clarinet", "Woodwinds"), new(70, "Bassoon", "Woodwinds"),
        new(64, "Soprano sax", "Woodwinds"), new(65, "Alto sax", "Woodwinds"), new(66, "Tenor sax", "Woodwinds"), new(79, "Ocarina", "Woodwinds"),
        new(56, "Trumpet", "Brass"), new(60, "French horn", "Brass"), new(57, "Trombone", "Brass"), new(58, "Tuba", "Brass"), new(61, "Brass section", "Brass"),
        new(24, "Nylon guitar", "Guitars"), new(25, "Steel guitar", "Guitars"), new(105, "Banjo", "Guitars"), new(32, "Acoustic bass", "Guitars"),
        new(104, "Sitar", "Guitars"), new(107, "Koto", "Guitars"),
        new(9, "Glockenspiel", "Bells and mallets"), new(10, "Music box", "Bells and mallets"), new(11, "Vibraphone", "Bells and mallets"),
        new(12, "Marimba", "Bells and mallets"), new(13, "Xylophone", "Bells and mallets"), new(14, "Tubular bells", "Bells and mallets"),
        new(108, "Kalimba", "Bells and mallets"), new(114, "Steel drums", "Bells and mallets"),
        new(110, "Fiddle", "Folk"), new(109, "Bagpipe", "Folk"), new(22, "Harmonica", "Folk"), new(77, "Shakuhachi", "Folk"), new(78, "Whistle", "Folk"),
    ];

    public static Instrument Get(int program) => All.FirstOrDefault(i => i.Program == program) ?? All[0];

    public static readonly IReadOnlyList<Ensemble> Ensembles =
    [
        new("organ", "Pipe organ", 19, 19, 19, 19, 19, 80),
        new("piano", "Grand piano", 0, 0, 0, 0, 0, 55),
        new("choir", "Choir", 52, 52, 52, 52, 48, 85),
        new("strings", "String quartet", 40, 41, 42, 43, 48, 75),
        new("brass", "Brass quartet", 56, 60, 57, 58, 61, 75),
        new("woodwinds", "Woodwind quartet", 73, 68, 71, 70, 48, 70),
        new("flute-piano", "Flute and piano", 73, 0, 0, 0, 0, 60),
        new("violin-piano", "Violin and piano", 40, 0, 0, 0, 0, 60),
        new("trumpet-organ", "Trumpet and organ", 56, 19, 19, 19, 19, 80),
        new("choir-strings", "Choir and strings", 52, 52, 48, 48, 48, 85),
        new("guitar", "Acoustic guitar", 24, 24, 24, 24, 24, 45),
        new("folk", "Banjo and fiddle", 110, 105, 105, 32, 105, 40),
        new("harp", "Harp", 46, 46, 46, 46, 46, 75),
        new("bells", "Bells", 14, 9, 11, 12, 11, 80),
        new("music-box", "Music box", 10, 10, 10, 10, 10, 70),
        new("harpsichord", "Harpsichord", 6, 6, 6, 6, 6, 55),
    ];

    public static Ensemble GetEnsemble(string? id) => Ensembles.FirstOrDefault(e => e.Id == id) ?? Ensembles[0];
}
