using Hymns.Core.Text;

namespace Hymns.Core;

/// <summary>A book or collection of songs in one language, or the user's own imported music ("mine").
/// <paramref name="Slug"/> is the key used in song ids: the Church's book name for English ("hymns"), or
/// the book name and language for others ("hymns@spa"). <paramref name="Optional"/> collections were added
/// by the user (anything beyond the three bundled English books) and can be removed again.</summary>
public sealed record Collection(string Slug, string Title, string Short, int SortOrder, string Lang = "eng", bool Optional = false, string Category = "")
{
    public const string Mine = "mine";
    public bool IsMine => Slug == Mine;
    /// <summary>The Church's name for the book ("hymns"), without the language.</summary>
    public string Book => CollectionKey.Parse(Slug).Book;
    /// <summary>The Children's Songbook (in any language) is cited by page, not by number.</summary>
    public static bool ByPage(string slug) => CollectionKey.Parse(slug).Book == "childrens-songbook";
}

/// <summary>Collection keys: "hymns" (English) or "hymns@spa" (another language).</summary>
public static class CollectionKey
{
    public const string English = "eng";
    public static string Of(string book, string lang) =>
        string.IsNullOrEmpty(lang) || lang == English ? book : book + "@" + lang;
    public static (string Book, string Lang) Parse(string key)
    {
        int i = key.LastIndexOf('@');
        return i < 0 ? (key, English) : (key[..i], key[(i + 1)..]);
    }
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
    /// <summary>Notes printed with the song, not sung as verses: an optional descant's words, alternate words,
    /// how to sing it, or background. Shown below the music and the verses.</summary>
    public IReadOnlyList<SongNote> Notes { get; init; } = [];
}

/// <summary>One block of notes; a line marked <see cref="NoteLine.Italic"/> is a heading such as "Optional descant (verse 1)".</summary>
public sealed record SongNote(IReadOnlyList<NoteLine> Lines);
public sealed record NoteLine(string Text, bool Italic);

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
    public bool? Introduction { get; set; }            // play the hymnbook introduction first (null = the app's setting)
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
        ProgramRole.OpeningHymn => L.T("Opening hymn"),
        ProgramRole.SacramentHymn => L.T("Sacrament hymn"),
        ProgramRole.IntermediateHymn => L.T("Intermediate hymn"),
        ProgramRole.RestHymn => L.T("Rest hymn"),
        ProgramRole.ClosingHymn => L.T("Closing hymn"),
        ProgramRole.MusicalNumber => L.T("Musical number"),
        _ => string.IsNullOrWhiteSpace(custom) ? L.T("Song") : custom.Trim(),
    };
}
