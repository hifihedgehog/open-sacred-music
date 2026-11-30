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
        try { Culture = culture is { Length: > 0 } ? CultureInfo.GetCultureInfo(culture) : CultureInfo.CurrentCulture; }
        catch { Culture = CultureInfo.CurrentCulture; }
        RightToLeft = Culture.TextInfo.IsRightToLeft || language is "ara" or "fas" or "pes" or "urd" or "heb";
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
