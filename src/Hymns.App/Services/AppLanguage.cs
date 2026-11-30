using System.Globalization;
using System.Text.Json;
using Hymns.Core.Text;

namespace Hymns.App.Services;

/// <summary>The languages the app's own words come in (Strings/xxx.json, named by the Church's language
/// codes), and choosing one: the setting, or else the Windows display language when there's a table for it.</summary>
public static class AppLanguage
{
    public sealed record Info(string Code, string Culture, string Name, bool Machine);

    static string Folder => Path.Combine(AppContext.BaseDirectory, "Strings");

    /// <summary>Every language with a table, plus English.</summary>
    public static IReadOnlyList<Info> Available()
    {
        var list = new List<Info> { new("eng", "en", "English", false) };
        if (!Directory.Exists(Folder)) return list;
        foreach (var f in Directory.EnumerateFiles(Folder, "*.json"))
        {
            string code = Path.GetFileNameWithoutExtension(f);
            if (code is "eng" or "pseudo") continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var r = doc.RootElement;
                string culture = r.TryGetProperty("@culture", out var c) ? c.GetString() ?? "" : "";
                string name = r.TryGetProperty("@name", out var n) ? n.GetString() ?? code : code;
                bool machine = !r.TryGetProperty("@machine", out var m) || m.ValueKind != JsonValueKind.False;
                list.Add(new Info(code, culture, name, machine));
            }
            catch { }
        }
        return list;
    }

    /// <summary>The table to use for a setting ("" follows Windows).</summary>
    public static string Resolve(string setting)
    {
        if (setting is { Length: > 0 } && (setting == "eng" || File.Exists(Path.Combine(Folder, setting + ".json")))) return setting;
        var ui = CultureInfo.CurrentUICulture;
        var all = Available();
        var exact = all.FirstOrDefault(i => i.Culture.Equals(ui.Name, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact.Code;
        // Chinese: traditional for Taiwan, Hong Kong and Macau, simplified elsewhere.
        if (ui.TwoLetterISOLanguageName == "zh")
        {
            bool trad = ui.Name.Contains("Hant") || ui.Name is "zh-TW" or "zh-HK" or "zh-MO";
            var zh = all.FirstOrDefault(i => i.Culture.Equals(trad ? "zh-Hant" : "zh-Hans", StringComparison.OrdinalIgnoreCase));
            if (zh != null) return zh.Code;
        }
        var near = all.FirstOrDefault(i => i.Culture.Split('-')[0].Equals(ui.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase));
        return near?.Code ?? "eng";
    }

    /// <summary>Loads the words for a setting ("" follows Windows).</summary>
    public static void Apply(string setting)
    {
        string code = Resolve(setting);
        string file = Path.Combine(Folder, code + ".json");
        string? json = code != "eng" && File.Exists(file) ? File.ReadAllText(file) : null;
        string? culture = null;
        if (json != null)
            try { using var doc = JsonDocument.Parse(json); if (doc.RootElement.TryGetProperty("@culture", out var c)) culture = c.GetString(); } catch { }
        L.Load(code, json, culture);
    }
}
