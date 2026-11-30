using System.Text.Json;
using System.Text.RegularExpressions;
using Hymns.Core.Text;
using Xunit;

namespace Hymns.Tests;

[CollectionDefinition("Language", DisableParallelization = true)]
public class LanguageCollection { }

/// <summary>The app's words in other languages: anything untranslated stays English, values fill in, and
/// counted nouns take the language's plural forms.</summary>
[Collection("Language")]
public class LocalizationTests
{
    static void With(string lang, string json, Action test)
    {
        L.Load(lang, json);
        try { test(); } finally { L.Load("eng", null); }
    }

    [Fact]
    public void MissingWordsStayEnglish() => With("spa", """{"Open": "Abrir"}""", () =>
    {
        Assert.Equal("Abrir", L.T("Open"));
        Assert.Equal("Remove", L.T("Remove"));
        Assert.Equal("Removed Hymns.", L.F("Removed {0}.", "Hymns"));
    });

    [Fact]
    public void ValuesFillTheTranslatedSentence() => With("spa", """{"Added {0} ({1}).": "Se agregó {0} ({1})."}""", () =>
        Assert.Equal("Se agregó Himnos (3).", L.F("Added {0} ({1}).", "Himnos", 3)));

    [Fact]
    public void ABrokenTranslationFallsBackToEnglish() => With("spa", """{"Added {0}.": "Se agregó {1}."}""", () =>
        Assert.Equal("Added Himnos.", L.F("Added {0}.", "Himnos")));

    [Fact]
    public void EnglishCountsSongs()
    {
        Assert.Equal("1 song", L.P(1, "{0} song|{0} songs"));
        Assert.Equal("0 songs", L.P(0, "{0} song|{0} songs"));
        Assert.Equal("12 songs", L.P(12, "{0} song|{0} songs"));
    }

    [Fact]
    public void RussianHasThreeForms() => With("rus", """{"{0} song|{0} songs": "{0} песня|{0} песни|{0} песен"}""", () =>
    {
        Assert.Equal("1 песня", L.P(1, "{0} song|{0} songs"));
        Assert.Equal("21 песня", L.P(21, "{0} song|{0} songs"));
        Assert.Equal("3 песни", L.P(3, "{0} song|{0} songs"));
        Assert.Equal("11 песен", L.P(11, "{0} song|{0} songs"));
        Assert.Equal("25 песен", L.P(25, "{0} song|{0} songs"));
    });

    [Fact]
    public void LanguagesWithoutPluralsUseOneForm() => With("jpn", """{"{0} song|{0} songs": "{0} 曲"}""", () =>
    {
        Assert.Equal("1 曲", L.P(1, "{0} song|{0} songs"));
        Assert.Equal("5 曲", L.P(5, "{0} song|{0} songs"));
    });

    [Fact]
    public void ArabicIsRightToLeft() => With("ara", """{"Open": "فتح"}""", () => Assert.True(L.RightToLeft));

    [Fact]
    public void TableSettingsAreNotWords() => With("spa", """{"@culture": "es", "@machine": true, "Open": "Abrir"}""", () =>
    {
        Assert.Equal(1, L.Count);
        Assert.Equal("es", L.Culture.Name);
    });

    static readonly (string, string)[] Tables =
    [
        ("eng", "en"), ("spa", "es"), ("aym", "ay"), ("quh", "quh"), ("por", "pt-BR"), ("ept", "pt-PT"),
        ("zhs", "zh-Hans"), ("zho", "zh-Hant"), ("yue", "yue"), ("nor", "nb"), ("hye", "hy"), ("hyw", "hyw"), ("srp", "sr-Cyrl"),
    ];

    [Theory]
    [InlineData("es-MX", "spa")]
    [InlineData("es-ES", "spa")]
    [InlineData("pt-BR", "por")]
    [InlineData("pt-PT", "ept")]
    [InlineData("pt-AO", "ept")]
    [InlineData("zh-CN", "zhs")]
    [InlineData("zh-TW", "zho")]
    [InlineData("zh-HK", "zho")]
    [InlineData("nb-NO", "nor")]
    [InlineData("hy-AM", "hye")]
    [InlineData("sr-Latn-RS", "srp")]
    [InlineData("en-US", "eng")]
    [InlineData("he-IL", "eng")]
    public void WindowsLanguagePicksTheRightTable(string windows, string expected) =>
        Assert.Equal(expected, L.Resolve(Tables, System.Globalization.CultureInfo.GetCultureInfo(windows)));

    [Fact]
    public void EnglishIsNeverMirrored()
    {
        L.Load("eng", null, "he-IL");
        Assert.False(L.RightToLeft);
    }

    /// <summary>Each shipped table names the culture assigned to its language in tools/l10n/languages.json,
    /// so two languages never claim the same Windows language.</summary>
    [Fact]
    public void EveryTableHasItsAssignedCulture()
    {
        if (!Directory.Exists(StringsFolder)) return;
        string repo = new DirectoryInfo(StringsFolder).Parent!.Parent!.Parent!.FullName;
        using var langs = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "tools", "l10n", "languages.json")));
        foreach (var file in Directory.EnumerateFiles(StringsFolder, "*.json"))
        {
            string code = Path.GetFileNameWithoutExtension(file);
            if (code == "pseudo") continue;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            Assert.Equal(langs.RootElement.GetProperty(code).GetProperty("culture").GetString(), doc.RootElement.GetProperty("@culture").GetString());
        }
    }

    static string StringsFolder
    {
        get
        {
            var dir = new DirectoryInfo(TestData.SeedFolder).Parent!;
            return Path.Combine(dir.FullName, "Strings");
        }
    }

    /// <summary>Every shipped translation keeps its English sentence's {0}, {1}… so values land in it.</summary>
    [Fact]
    public void EveryTranslationKeepsItsPlaceholders()
    {
        if (!Directory.Exists(StringsFolder)) return;
        var holes = new Regex(@"\{\d+(?::[^}]*)?\}");
        string Set(string s) => string.Join(",", holes.Matches(s).Select(m => m.Value).Distinct().Order());
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(StringsFolder, "*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Name.StartsWith('@') || p.Value.ValueKind != JsonValueKind.String) continue;
                string v = p.Value.GetString()!;
                if (string.IsNullOrWhiteSpace(v)) { bad.Add($"{Path.GetFileName(file)}: empty for “{p.Name}”"); continue; }
                foreach (var form in v.Split('|'))
                    if (Set(form) != Set(p.Name.Split('|')[0]) && Set(form) != Set(p.Name))
                        bad.Add($"{Path.GetFileName(file)}: “{p.Name}” → “{v}”");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(20)));
    }
}
