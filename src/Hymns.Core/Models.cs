namespace Hymns.Core;

/// <summary>A book of songs, or the user's own imported music ("mine").</summary>
public sealed record Collection(string Slug, string Title, string Short, int SortOrder)
{
    public const string Mine = "mine";
    public bool IsMine => Slug == Mine;
}

/// <summary>What kind of file a song is shown from.</summary>
public enum SongKind
{
    MusicXml = 0,   // reflowing score (.mxl / .musicxml)
    Pdf = 1,        // fixed pages, zoom only
    Audio = 2,      // MIDI or MP3 only, nothing to show but words
}

/// <summary>One song in the library (catalog fields only; words and files are loaded on demand).</summary>
public sealed class Song
{
    public required string Collection { get; init; }
    public required string Slug { get; init; }
    public string Id => SongId.Of(Collection, Slug);
    public string Number { get; init; } = "";
    public required string Title { get; init; }
    public string Section { get; init; } = "";
    public string FirstLine { get; init; } = "";
    public IReadOnlyList<string> Authors { get; init; } = [];
    public IReadOnlyList<string> Composers { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyList<string> Scriptures { get; init; } = [];
    public SongKind Kind { get; init; } = SongKind.MusicXml;
    public bool HasMusic { get; init; }
    public bool HasPdf { get; init; }
    public string? AccompanimentUrl { get; init; }
    public string? VocalUrl { get; init; }
    public int Position { get; init; }

    /// <summary>Number shown in lists ("1001", "2"), empty for imported songs.</summary>
    public string DisplayNumber => Number;
    public override string ToString() => string.IsNullOrEmpty(Number) ? Title : $"{Number}  {Title}";
}

/// <summary>Words, credits and scripture references for one song.</summary>
public sealed class SongText
{
    public IReadOnlyList<Verse> Verses { get; init; } = [];
    public IReadOnlyList<Credit> Credits { get; init; } = [];
    public IReadOnlyList<string> Scriptures { get; init; } = [];
}

public sealed record Verse(int Number, bool IsChorus, IReadOnlyList<string> Lines);

/// <summary>A credit line such as ("Text:", "Parley P. Pratt, 1807–1857").</summary>
public sealed record Credit(string Label, string Text)
{
    public override string ToString() => string.IsNullOrEmpty(Label) ? Text : $"{Label} {Text}";
}

public static class SongId
{
    public static string Of(string collection, string slug) => collection + "/" + slug;
    public static (string Collection, string Slug) Parse(string id)
    {
        int i = id.IndexOf('/');
        return i < 0 ? ("", id) : (id[..i], id[(i + 1)..]);
    }
}

/// <summary>Things the user keeps per song: display choices, notes, rating.</summary>
public sealed class SongPrefs
{
    public double? Size { get; set; }
    public bool Fit { get; set; } = true;
    public string View { get; set; } = "music";       // music | words | pdf
    public int[]? Verses { get; set; }                 // 0-based verse indexes, null = all
    public int Transpose { get; set; }                 // key change in fifths (-6..6); 0 = written key
    public int TransposeOctave { get; set; }           // -1 down, 0 nearest, 1 up
    public string Parts { get; set; } = "all";         // all | melody | S | A | T | B (focus)
    public int TempoPercent { get; set; } = 100;
}

public enum ProgramRole { OpeningHymn, SacramentHymn, IntermediateHymn, RestHymn, ClosingHymn, MusicalNumber, Other }

public sealed class Setlist
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime? Date { get; set; }
    public string Notes { get; set; } = "";
    public List<SetlistItem> Items { get; set; } = [];
    public DateTime Modified { get; set; }
}

public sealed class SetlistItem
{
    public string SongId { get; set; } = "";
    public ProgramRole Role { get; set; } = ProgramRole.Other;
    public string Label { get; set; } = "";            // custom label for Other
    public int[]? Verses { get; set; }                 // verses to sing, null = all
    public string Note { get; set; } = "";
}

public static class ProgramRoles
{
    public static string Name(ProgramRole r, string custom = "") => r switch
    {
        ProgramRole.OpeningHymn => "Opening hymn",
        ProgramRole.SacramentHymn => "Sacrament hymn",
        ProgramRole.IntermediateHymn => "Intermediate hymn",
        ProgramRole.RestHymn => "Rest hymn",
        ProgramRole.ClosingHymn => "Closing hymn",
        ProgramRole.MusicalNumber => "Musical number",
        _ => string.IsNullOrWhiteSpace(custom) ? "Song" : custom.Trim(),
    };
}
