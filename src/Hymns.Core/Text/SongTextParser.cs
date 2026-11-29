using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hymns.Core.Text;

/// <summary>Turns the music library's song details (HTML snippets) into plain verses and credits.</summary>
public static partial class SongTextParser
{
    [GeneratedRegex(@"<p\b[^>]*>(.*?)</p>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Paragraph();
    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex Break();
    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();
    [GeneratedRegex(@"<i\b[^>]*>(.*?)</i>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Italic();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();

    public static string PlainText(string html) =>
        Space().Replace(WebUtility.HtmlDecode(Tag().Replace(html, "")), " ").Trim();

    /// <summary>Lines of one verse body ("&lt;p&gt;line&lt;/p&gt;…").</summary>
    public static IReadOnlyList<string> Lines(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return [];
        var ps = Paragraph().Matches(html).Select(m => PlainText(m.Groups[1].Value)).Where(s => s.Length > 0).ToList();
        if (ps.Count > 0) return ps;
        return Break().Split(html).Select(PlainText).Where(s => s.Length > 0).ToList();
    }

    /// <summary>Credit lines: "&lt;p&gt;&lt;i&gt;Text:&lt;/i&gt; Name&lt;/p&gt;" → ("Text:", "Name").</summary>
    public static IReadOnlyList<Credit> Credits(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return [];
        var list = new List<Credit>();
        var ps = Paragraph().Matches(html).Select(m => m.Groups[1].Value).ToList();
        if (ps.Count == 0) ps = Break().Split(html).ToList();
        foreach (var p in ps)
        {
            var im = Italic().Match(p);
            string label = im.Success ? PlainText(im.Groups[1].Value) : "";
            string rest = PlainText(im.Success ? p.Remove(im.Index, im.Length) : p);
            if (label.Length == 0 && rest.Length == 0) continue;
            list.Add(new Credit(label, rest));
        }
        return list;
    }

    /// <summary>Reads a song details file ({"data": {verses, scriptures, fullCreditsText}}).</summary>
    public static SongText Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var d = doc.RootElement.TryGetProperty("data", out var data) ? data : doc.RootElement;
        var verses = new List<Verse>();
        if (d.TryGetProperty("verses", out var vs) && vs.ValueKind == JsonValueKind.Array)
        {
            int auto = 0;
            foreach (var v in vs.EnumerateArray())
            {
                string type = v.TryGetProperty("verseType", out var t) ? t.GetString() ?? "" : "";
                bool chorus = type.Contains("chorus", StringComparison.OrdinalIgnoreCase) || type.Contains("refrain", StringComparison.OrdinalIgnoreCase);
                int num = v.TryGetProperty("verseNumber", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : 0;
                var lines = Lines(v.TryGetProperty("verseBody", out var b) ? b.GetString() : null);
                if (lines.Count == 0) continue;
                if (!chorus) auto++;
                verses.Add(new Verse(chorus ? 0 : (num > 0 ? num : auto), chorus, lines));
            }
        }
        var scriptures = new List<string>();
        if (d.TryGetProperty("scriptures", out var ss) && ss.ValueKind == JsonValueKind.Array)
            foreach (var s in ss.EnumerateArray())
                if (s.TryGetProperty("linkText", out var lt) && lt.GetString() is { Length: > 0 } text) scriptures.Add(PlainText(text));
        string credits = d.TryGetProperty("fullCreditsText", out var c) ? c.GetString() ?? "" : "";
        return new SongText { Verses = verses, Scriptures = scriptures, Credits = Credits(credits) };
    }
}

/// <summary>Citations in the Church's style: "I Am a Child of God," Hymns, no. 301.</summary>
public static class Citation
{
    public static string For(Song song, string collectionTitle)
    {
        if (song.Collection == Collection.Mine || string.IsNullOrEmpty(song.Number)) return $"“{song.Title}”";
        // The Children's Songbook is cited by page; the hymnbooks by number.
        string where = song.Collection == "childrens-songbook" ? $"{collectionTitle}, {song.Number}" : $"{collectionTitle}, no. {song.Number}";
        return $"“{song.Title},” {where}";
    }
}
