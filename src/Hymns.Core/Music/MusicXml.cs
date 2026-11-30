using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Hymns.Core.Text;

namespace Hymns.Core.Music;

/// <summary>Reading MusicXML files (.musicxml/.xml text or compressed .mxl) and pitch arithmetic.</summary>
public static class MusicXml
{
    /// <summary>Returns the MusicXML text from .mxl (zip) or plain MusicXML bytes.</summary>
    public static string ReadText(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0x50 && bytes[1] == 0x4B) // "PK": zip
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            string? root = null;
            var container = zip.GetEntry("META-INF/container.xml");
            if (container != null)
            {
                using var s = container.Open();
                var doc = XDocument.Load(s);
                root = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
            }
            var entry = (root != null ? zip.GetEntry(root) : null)
                ?? zip.Entries.FirstOrDefault(e => !e.FullName.StartsWith("META-INF", StringComparison.OrdinalIgnoreCase)
                                                   && (e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".musicxml", StringComparison.OrdinalIgnoreCase)))
                ?? throw new InvalidDataException(L.T("No MusicXML score inside this file."));
            using var es = entry.Open();
            using var sr = new StreamReader(es, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return sr.ReadToEnd();
        }
        using var ms = new MemoryStream(bytes);
        using var reader = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Parses MusicXML text without fetching its DTD.</summary>
    public static XDocument Parse(string xml)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var r = XmlReader.Create(new StringReader(xml), settings);
        var doc = XDocument.Load(r, LoadOptions.PreserveWhitespace);
        if (doc.Root == null || (doc.Root.Name.LocalName != "score-partwise"))
            throw new InvalidDataException(doc.Root?.Name.LocalName == "score-timewise"
                ? L.T("Timewise MusicXML isn't supported. Export the score as partwise MusicXML.")
                : L.T("This file isn't a MusicXML score."));
        return doc;
    }

    public static bool LooksLikeScore(byte[] bytes)
    {
        try { Parse(ReadText(bytes)); return true; } catch { return false; }
    }

    /// <summary>Serializes with an XML declaration (the score engine requires one).</summary>
    public static string ToText(XDocument doc)
    {
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = false }))
            doc.Root!.WriteTo(w);
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + sb;
    }

    public static string? Title(XDocument doc)
    {
        var r = doc.Root!;
        string? t = r.Element("work")?.Element("work-title")?.Value ?? r.Element("movement-title")?.Value;
        if (string.IsNullOrWhiteSpace(t))
            t = r.Element("credit")?.Elements("credit-words").Select(e => e.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        return string.IsNullOrWhiteSpace(t) ? null : t.Trim();
    }

    // ---------- pitch ----------
    static readonly string Steps = "CDEFGAB";
    static readonly int[] StepSemis = [0, 2, 4, 5, 7, 9, 11];

    public static int StepIndex(string step) => Steps.IndexOf(char.ToUpperInvariant(step.Trim()[0]));
    public static string StepName(int index) => Steps[((index % 7) + 7) % 7].ToString();
    public static int StepSemitone(int index) => StepSemis[((index % 7) + 7) % 7];

    /// <summary>MIDI note number (middle C = 60).</summary>
    public static int Midi(string step, double alter, int octave) =>
        (octave + 1) * 12 + StepSemitone(StepIndex(step)) + (int)Math.Round(alter);

    public static int? Midi(XElement pitch)
    {
        var step = pitch.Element("step")?.Value;
        if (string.IsNullOrWhiteSpace(step) || !int.TryParse(pitch.Element("octave")?.Value, out int oct)) return null;
        double.TryParse(pitch.Element("alter")?.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double alter);
        return Midi(step, alter, oct);
    }

    public static string AccidentalName(int alter) => alter switch
    {
        <= -2 => "flat-flat",
        -1 => "flat",
        0 => "natural",
        1 => "sharp",
        _ => "double-sharp",
    };

    public static double ParseDouble(string? s, double fallback = 0) =>
        double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
}
