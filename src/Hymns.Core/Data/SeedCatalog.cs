using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hymns.Core.Data;

/// <summary>The bundled song list (Seed\catalog.json).</summary>
public sealed class SeedCatalog
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("collections")] public List<SeedCollection> Collections { get; set; } = [];

    public static SeedCatalog Load(string path) =>
        JsonSerializer.Deserialize<SeedCatalog>(File.ReadAllText(path)) ?? new SeedCatalog();
}

public sealed class SeedCollection
{
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("short")] public string Short { get; set; } = "";
    [JsonPropertyName("songs")] public List<SeedSong> Songs { get; set; } = [];
}

public sealed class SeedSong
{
    [JsonPropertyName("number")] public string Number { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("section")] public string Section { get; set; } = "";
    [JsonPropertyName("authors")] public List<string> Authors { get; set; } = [];
    [JsonPropertyName("composers")] public List<string> Composers { get; set; } = [];
    [JsonPropertyName("tags")] public List<string> Tags { get; set; } = [];
    [JsonPropertyName("hasMusic")] public bool HasMusic { get; set; }
    [JsonPropertyName("hasPdf")] public bool HasPdf { get; set; }
    [JsonPropertyName("hasWords")] public bool HasWords { get; set; }
    [JsonPropertyName("audio")] public SeedAudio? Audio { get; set; }
    /// <summary>From the Church's song list: whether sheet music exists (null when not known).</summary>
    [JsonPropertyName("sheetMusic")] public bool? SheetMusic { get; set; }
    /// <summary>From the Church's song list: a recording exists, but the list didn't give its address.</summary>
    [JsonPropertyName("recordingOnly")] public bool RecordingOnly { get; set; }
}

public sealed class SeedAudio
{
    [JsonPropertyName("accompaniment")] public string? Accompaniment { get; set; }
    [JsonPropertyName("vocal")] public string? Vocal { get; set; }
}
