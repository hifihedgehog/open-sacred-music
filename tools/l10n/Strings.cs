// Collects and checks the app's words for translation. Run through tools\Extract-Strings.ps1:
//   (no args)        write tools/l10n/english.json: { "English": "where it's used" } (only if changed)
//   -Pseudo          also write Strings/pseudo.json (every string in ⟦brackets⟧) to find untranslated text
//   -Check [code]    check every Strings/*.json (or one), without rewriting english.json
// Keys are compared exactly (case matters).
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

string root = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(root, "Hymns.sln"))) root = Path.GetDirectoryName(root) ?? throw new Exception("Run inside the repo.");
string src = Path.Combine(root, "src"), stringsDir = Path.Combine(src, "Hymns.App", "Strings"), l10n = Path.Combine(root, "tools", "l10n");
bool check = args.Contains("-Check"), pseudo = args.Contains("-Pseudo");
string? only = args.SkipWhile(a => a != "-Check").Skip(1).FirstOrDefault(a => !a.StartsWith('-'));

var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
void Add(string key, string where)
{
    if (string.IsNullOrWhiteSpace(key)) return;
    if (!found.TryGetValue(key, out var l)) found[key] = l = [];
    if (l.Count < 3) l.Add(where);
}
string Unescape(string s) => Regex.Replace(s, @"\\(u[0-9a-fA-F]{4}|.)", m =>
{
    string c = m.Groups[1].Value;
    return c switch { "n" => "\n", "t" => "\t", "\"" => "\"", "\\" => "\\", "'" => "'", _ when c.Length == 5 => ((char)Convert.ToInt32(c[1..], 16)).ToString(), _ => c };
});
const string Lit = "\"((?:[^\"\\\\]|\\\\.)*)\"";
var csT = new Regex(@"\bL\.(?:T|F)\(\s*" + Lit);
var csP = new Regex(@"\bL\.P\([^""]*?,\s*" + Lit);
var xaml = new Regex(@"l:Tr\.\w+=""([^""]*)""");
var js = new Regex(@"\btr\(\s*" + Lit);
string Rel(string p) => Path.GetRelativePath(src, p);
IEnumerable<string> Files(string dir, string pattern) => Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories)
    .Where(f => !f.Contains(@"\bin\") && !f.Contains(@"\obj\"));

foreach (var f in Files(src, "*.cs"))
{
    var lines = File.ReadAllLines(f);
    for (int i = 0; i < lines.Length; i++)
    {
        foreach (Match m in csT.Matches(lines[i])) Add(Unescape(m.Groups[1].Value), $"{Rel(f)}:{i + 1}");
        foreach (Match m in csP.Matches(lines[i])) Add(Unescape(m.Groups[1].Value), $"{Rel(f)}:{i + 1}");
    }
}
foreach (var f in Files(Path.Combine(src, "Hymns.App"), "*.xaml"))
{
    var lines = File.ReadAllLines(f);
    for (int i = 0; i < lines.Length; i++)
        foreach (Match m in xaml.Matches(lines[i])) Add(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), $"{Rel(f)}:{i + 1}");
}
{
    string f = Path.Combine(src, "Hymns.App", "Web", "viewer.js");
    var lines = File.ReadAllLines(f);
    for (int i = 0; i < lines.Length; i++)
        foreach (Match m in js.Matches(lines[i])) Add(Unescape(m.Groups[1].Value), $"{Rel(f)}:{i + 1}");
}
using (var lib = JsonDocument.Parse(File.ReadAllText(Path.Combine(src, "Hymns.App", "Seed", "music-library.json"))))
    foreach (var c in lib.RootElement.GetProperty("categories").EnumerateArray()) Add(c.GetProperty("title").GetString()!, "music-library.json: category title");

var keys = found.Keys.OrderBy(k => k.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(k => k, StringComparer.Ordinal).ToList();
var jsonOpts = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
var utf8 = new UTF8Encoding(false);
void WriteIfChanged(string path, string text)
{
    if (File.Exists(path) && File.ReadAllText(path) == text) return;
    File.WriteAllText(path, text, utf8);
}
if (!check || pseudo)
{
    var en = new JsonObject();
    foreach (var k in keys) en[k] = string.Join("; ", found[k]);
    Directory.CreateDirectory(l10n);
    WriteIfChanged(Path.Combine(l10n, "english.json"), en.ToJsonString(jsonOpts) + "\n");
    Console.WriteLine($"{keys.Count} strings → tools\\l10n\\english.json");
}
if (pseudo)
{
    var p = new JsonObject { ["@culture"] = "en", ["@name"] = "Pseudo", ["@machine"] = true };
    foreach (var k in keys) p[k] = string.Join("|", k.Split('|').Select(s => $"⟦{s}⟧"));
    Directory.CreateDirectory(stringsDir);
    File.WriteAllText(Path.Combine(stringsDir, "pseudo.json"), p.ToJsonString(jsonOpts), utf8);
    Console.WriteLine("Wrote Strings\\pseudo.json");
}
if (!check) return 0;

// Plural forms per language (Hymns.Core.Text.L.PluralIndex); anything else has one|other, or one form if "@plural": "none".
var pluralForms = new Dictionary<string, int>
{
    ["rus"] = 3, ["ukr"] = 3, ["bel"] = 3, ["hrv"] = 3, ["srp"] = 3, ["bos"] = 3, ["pol"] = 3, ["ces"] = 3, ["slk"] = 3, ["lit"] = 3,
    ["lav"] = 3, ["ron"] = 3, ["slv"] = 4, ["ara"] = 6,
};
var languages = JsonNode.Parse(File.ReadAllText(Path.Combine(l10n, "languages.json")))!.AsObject();
var holes = new Regex(@"\{\d+(?::[^}]*)?\}");
string Holes(string s) => string.Join(",", holes.Matches(s).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal));
int bad = 0;
foreach (var file in Directory.EnumerateFiles(stringsDir, "*.json").OrderBy(f => f))
{
    string code = Path.GetFileNameWithoutExtension(file);
    if (code == "pseudo" || (only != null && code != only)) continue;
    var problems = new List<string>();
    JsonObject t;
    try { t = JsonNode.Parse(File.ReadAllText(file))!.AsObject(); }
    catch (Exception ex) { Console.WriteLine($"{code,-8} not valid JSON: {ex.Message}"); bad++; continue; }
    var have = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var (k, v) in t) if (!k.StartsWith('@') && v is JsonValue jv && jv.TryGetValue<string>(out var s)) have[k] = s;
    string? culture = t["@culture"]?.GetValue<string>();
    string? want = languages[code]?["culture"]?.GetValue<string>();
    if (want == null) problems.Add($"{code} isn't in tools\\l10n\\languages.json");
    else if (culture != want) problems.Add($"@culture should be \"{want}\" (is \"{culture}\")");
    if (t["@name"] == null) problems.Add("no @name");
    bool none = t["@plural"]?.GetValue<string>() == "none";
    int forms = none ? 1 : pluralForms.GetValueOrDefault(code, 2);
    var missing = keys.Where(k => !have.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v)).ToList();
    var stale = have.Keys.Where(k => !found.ContainsKey(k)).ToList();
    var placeholder = keys.Where(k => have.TryGetValue(k, out var v) && v.Length > 0
        && v.Split('|').Any(f => Holes(f) != Holes(k.Split('|')[0]))).ToList();
    var plural = keys.Where(k => k.Contains('|') && have.TryGetValue(k, out var v) && v.Split('|').Length != forms).ToList();
    var notPlural = keys.Where(k => !k.Contains('|') && have.TryGetValue(k, out var v) && v.Contains('|')).ToList();
    var same = keys.Where(k => have.TryGetValue(k, out var v) && v == k && Regex.IsMatch(k, "[a-z]{4} [a-z]{3}") && k != "Open Sacred Music").ToList();
    Console.WriteLine($"{code,-8} {missing.Count,4} missing  {stale.Count,3} stale  {placeholder.Count,3} placeholder  {plural.Count + notPlural.Count,3} plural  {same.Count,3} untranslated");
    foreach (var x in missing.Take(5)) Console.WriteLine($"    missing: {x}");
    foreach (var x in placeholder.Take(5)) Console.WriteLine($"    placeholders differ: {x} → {have[x]}");
    foreach (var x in plural.Take(5)) Console.WriteLine($"    needs {forms} plural form(s): {x} → {have[x]}");
    foreach (var x in notPlural.Take(5)) Console.WriteLine($"    '|' in a string that isn't counted: {x}");
    foreach (var x in same.Take(5)) Console.WriteLine($"    still English: {x}");
    foreach (var x in stale.Take(5)) Console.WriteLine($"    not used any more: {x}");
    foreach (var x in problems) Console.WriteLine($"    {x}");
    if (missing.Count > 0 || placeholder.Count > 0 || plural.Count > 0 || notPlural.Count > 0 || same.Count > 5 || problems.Count > 0) bad++;
}
return bad == 0 ? 0 : 1;
