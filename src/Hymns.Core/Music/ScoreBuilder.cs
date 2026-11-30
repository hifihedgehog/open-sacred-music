using System.Xml.Linq;

namespace Hymns.Core.Music;

/// <summary>What the viewer needs to draw and play one song.</summary>
public sealed class PreparedScore
{
    public required string Xml { get; init; }
    public required ScoreInfo Info { get; init; }          // after transforms (what is drawn and played)
    public required ScoreInfo Written { get; init; }       // as written (key, verses)
    public int VerseCount => Written.LyricNumbers.Count;
}

public static class ScoreBuilder
{
    /// <summary>Applies the user's choices to the written score.</summary>
    public static PreparedScore Prepare(string writtenXml, SongPrefs prefs)
    {
        var doc = MusicXml.Parse(writtenXml);
        ScoreTransforms.MoveSongMarkingsOffDescant(doc);
        var written = ScoreAnalyzer.Analyze(doc);

        if (prefs.Verses is { Length: > 0 } verses && written.LyricNumbers.Count > 1)
        {
            var keep = verses.Where(i => i >= 0 && i < written.LyricNumbers.Count).Select(i => written.LyricNumbers[i]).ToList();
            if (keep.Count > 0 && keep.Count < written.LyricNumbers.Count) ScoreTransforms.KeepVerses(doc, keep, written.LyricNumbers);
        }
        if (prefs.Transpose != 0 || prefs.TransposeOctave != 0) ScoreTransforms.Transpose(doc, prefs.Transpose, prefs.TransposeOctave);
        if (prefs.Parts == "melody") ScoreTransforms.MelodyOnly(doc);
        else if (prefs.Parts.StartsWith("only:", StringComparison.Ordinal)) ScoreTransforms.KeepParts(doc, ScoreTransforms.ParseOnly(prefs.Parts[5..]));
        else if (ScoreTransforms.ParsePart(prefs.Parts) is var focus and not VoicePart.None) ScoreTransforms.FocusPart(doc, focus);

        var info = ScoreAnalyzer.Analyze(doc, written);
        return new PreparedScore { Xml = MusicXml.ToText(doc), Info = info, Written = written };
    }

    /// <summary>Words assembled from the score's lyrics, for songs without separate verse text.</summary>
    public static IReadOnlyList<Verse> LyricsFromScore(string xml)
    {
        var doc = MusicXml.Parse(xml);
        var info = ScoreAnalyzer.Analyze(doc);
        var verses = new List<Verse>();
        int n = 0;
        foreach (var num in info.LyricNumbers)
        {
            var sb = new System.Text.StringBuilder();
            // Walk the first part that has this verse, in score order.
            foreach (var ly in doc.Descendants("lyric").Where(l => (l.Attribute("number")?.Value ?? "1") == num))
            {
                string t = string.Concat(ly.Elements("text").Select(e => e.Value));
                string syl = ly.Element("syllabic")?.Value ?? "single";
                sb.Append(t);
                if (syl is "single" or "end") sb.Append(' ');
            }
            string text = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
            if (text.Length > 0) verses.Add(new Verse(++n, false, [text]));
        }
        return verses;
    }
}
