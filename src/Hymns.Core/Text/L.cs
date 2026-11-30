using System.Globalization;
using System.Text.Json;

namespace Hymns.Core.Text;

/// <summary>The app's words in the chosen language. The English text is the key; a language's table
/// (Strings/xxx.json, {"English": "translation"}) gives its words, and anything missing stays English.
/// Placeholders are {0}, {1}…; counted nouns are written "{0} song|{0} songs" and the table gives
/// one form per plural category of the language, joined by "|".</summary>
public static class L
{
    static Dictionary<string, string> table = [];

    /// <summary>The language the words are shown in (a Church language code, such as "eng" or "spa").</summary>
    public static string Language { get; private set; } = "eng";

    /// <summary>The culture used for numbers and plural rules.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentCulture;

    /// <summary>True for languages written right to left.</summary>
    public static bool RightToLeft { get; private set; }

    /// <summary>Loads a language's table from its JSON text (null or empty for English).</summary>
    public static void Load(string language, string? json, string? culture = null)
    {
        Language = language;
        table = [];
        if (!string.IsNullOrWhiteSpace(json))
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String && !p.Name.StartsWith('@')) table[p.Name] = p.Value.GetString()!;
                    else if (p.Name == "@culture" && culture == null) culture = p.Value.GetString();
                }
            }
            catch { table = []; }
        CultureInfo? own = null;
        try { if (culture is { Length: > 0 }) own = CultureInfo.GetCultureInfo(culture); } catch { }
        Culture = own ?? CultureInfo.CurrentCulture;
        // From the language shown, never from Windows: English on Hebrew Windows stays left to right.
        RightToLeft = table.Count > 0 && (language is "ara" or "fas" or "pes" or "urd" or "heb" || own?.TextInfo.IsRightToLeft == true);
    }

    /// <summary>Which table to show for a Windows display language: the same culture, else (for Chinese) the
    /// same script, else the same base language; "eng" when there's none. <paramref name="tables"/> is
    /// (Church code, culture) for each table, English included.</summary>
    public static string Resolve(IEnumerable<(string Code, string Culture)> tables, CultureInfo ui)
    {
        var all = tables.Where(t => t.Culture.Length > 0).ToList();
        var exact = all.FirstOrDefault(t => t.Culture.Equals(ui.Name, StringComparison.OrdinalIgnoreCase));
        if (exact.Code != null) return exact.Code;
        string lang = ui.TwoLetterISOLanguageName;
        if (lang == "zh")
        {
            bool trad = ui.Name.Contains("Hant") || ui.Name is "zh-TW" or "zh-HK" or "zh-MO";
            var zh = all.FirstOrDefault(t => t.Culture.Equals(trad ? "zh-Hant" : "zh-Hans", StringComparison.OrdinalIgnoreCase));
            if (zh.Code != null) return zh.Code;
        }
        // Base language: prefer a table for the plain language ("pt") or the closest region ("pt-PT" for pt-AO).
        var same = all.Where(t => t.Culture.Split('-')[0].Equals(lang, StringComparison.OrdinalIgnoreCase)).ToList();
        if (same.Count == 0) return "eng";
        return (same.FirstOrDefault(t => !t.Culture.Contains('-')) is { Code: not null } plain ? plain : same.OrderBy(t => t.Code, StringComparer.Ordinal).First()).Code;
    }

    /// <summary>The current table (English → translation), for the score viewer.</summary>
    public static IReadOnlyDictionary<string, string> Table => table;

    /// <summary>How many of the English words have a translation in the current table.</summary>
    public static int Count => table.Count;

    /// <summary>The words in the current language.</summary>
    public static string T(string english) =>
        table.TryGetValue(english, out var t) && !string.IsNullOrWhiteSpace(t) ? t : english;

    /// <summary>The words in the current language with {0}, {1}… filled in.</summary>
    public static string F(string english, params object?[] args)
    {
        string format = T(english);
        try { return string.Format(Culture, format, args); }
        catch (FormatException) { return string.Format(CultureInfo.InvariantCulture, english, args); }
    }

    /// <summary>A counted noun: P(3, "{0} song|{0} songs") → "3 songs", in the current language's plural form.</summary>
    public static string P(int n, string english)
    {
        string[] en = english.Split('|');
        string translated = T(english);
        string form;
        if (translated == english) form = n == 1 ? en[0] : en[^1];
        else
        {
            string[] forms = translated.Split('|');
            form = forms[Math.Min(PluralIndex(Language, n, forms.Length), forms.Length - 1)];
        }
        try { return string.Format(Culture, form, n); }
        catch (FormatException) { return string.Format(CultureInfo.InvariantCulture, n == 1 ? en[0] : en[^1], n); }
    }

    /// <summary>Which plural form a count takes (CLDR categories, in the order one, few, many, other — or
    /// zero, one, two, few, many, other for Arabic). A table with fewer forms falls to the last ("other").</summary>
    public static int PluralIndex(string lang, int n, int forms)
    {
        if (forms <= 1) return 0;
        int n10 = n % 10, n100 = n % 100;
        switch (lang)
        {
            // East Slavic, Serbo-Croatian: one, few, many(other)
            case "rus" or "ukr" or "bel" or "hrv" or "srp" or "bos":
                if (n10 == 1 && n100 != 11) return 0;
                if (n10 is >= 2 and <= 4 && n100 is not (>= 12 and <= 14)) return 1;
                return 2;
            case "pol":
                if (n == 1) return 0;
                if (n10 is >= 2 and <= 4 && n100 is not (>= 12 and <= 14)) return 1;
                return 2;
            case "ces" or "slk":
                return n == 1 ? 0 : n is >= 2 and <= 4 ? 1 : 2;
            case "lit":
                if (n10 == 1 && n100 is not (>= 11 and <= 19)) return 0;
                if (n10 is >= 2 and <= 9 && n100 is not (>= 11 and <= 19)) return 1;
                return 2;
            case "lav":
                if (n10 == 0 || n100 is >= 11 and <= 19) return 0; // zero
                return n10 == 1 && n100 != 11 ? 1 : 2;
            case "ron":
                if (n == 1) return 0;
                return n == 0 || n100 is >= 2 and <= 19 ? 1 : 2;
            case "slv":
                return n100 == 1 ? 0 : n100 == 2 ? 1 : n100 is 3 or 4 ? 2 : 3;
            case "ara":
                if (n == 0) return 0;
                if (n == 1) return 1;
                if (n == 2) return 2;
                if (n100 is >= 3 and <= 10) return 3;
                if (n100 is >= 11 and <= 99) return 4;
                return 5;
            // French and Portuguese count 0 as one.
            case "fra" or "por":
                return n is 0 or 1 ? 0 : 1;
            default:
                return n == 1 ? 0 : 1;
        }
    }
}
