using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hymns.Core.Data;

/// <summary>What the Church's music library offers beyond the bundled books (Seed\music-library.json):
/// its categories of collections and the languages it's published in. Collections are added to the
/// library by choice; each song downloads when first opened.</summary>
public sealed class MusicLibraryCatalog
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("categories")] public List<Category> Categories { get; set; } = [];
    [JsonPropertyName("titles")] public Dictionary<string, string> Titles { get; set; } = [];
    [JsonPropertyName("languages")] public List<Language> Languages { get; set; } = [];

    public sealed class Category
    {
        [JsonPropertyName("slug")] public string Slug { get; set; } = "";
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("collections")] public List<string> Collections { get; set; } = [];
    }

    public sealed record Language([property: JsonPropertyName("code")] string Code, [property: JsonPropertyName("name")] string Name);

    /// <summary>Every collection once, in the order the Church's library lists them.</summary>
    public IEnumerable<string> AllCollections() => Categories.SelectMany(c => c.Collections).Distinct();

    /// <summary>The English title of a collection (the language's own title comes from the library).</summary>
    public string TitleOf(string book) => Titles.TryGetValue(book, out var t) ? t : book;

    public string LanguageName(string code) => Languages.FirstOrDefault(l => l.Code == code)?.Name ?? code;

    public static MusicLibraryCatalog Load(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<MusicLibraryCatalog>(File.ReadAllText(path)) ?? new() : new();
}
