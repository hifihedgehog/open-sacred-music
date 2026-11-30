using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Hymns.App.Services;
using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Text;

namespace Hymns.App.ViewModels;

/// <summary>One row in a song list.</summary>
public sealed partial class SongRow : ObservableObject
{
    public required Song Song { get; init; }
    public string Id => Song.Id;
    public string Number => Song.Number;
    public string Title => Song.Title;
    public string Detail { get; init; } = "";
    public bool HasDetail => Detail.Length > 0;
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    public string FavoriteGlyph => IsFavorite ? "" : "";
    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteGlyph));
    public string AutomationName => string.IsNullOrEmpty(Number) ? Title : $"{Number}, {Title}";
    /// <summary>What screen readers announce for the list item.</summary>
    public override string ToString() => AutomationName;
}

public sealed class SongGroup(string key, IEnumerable<SongRow> rows) : List<SongRow>(rows)
{
    public string Key { get; } = key;
    public bool HasKey => Key.Length > 0;
    public override string ToString() => HasKey ? Key : L.T("Songs");
}

public sealed partial class LibraryViewModel : ObservableObject
{
    readonly LibraryDb db = App.Get<LibraryDb>();
    readonly AppSettings settings = App.Get<AppSettings>();
    Dictionary<string, string> books = new();

    public string Mode { get; private set; } = "library";          // library | mine | favorites | recent | search
    public string Query { get; private set; } = "";
    public ObservableCollection<Collection> Collections { get; } = [];
    public ObservableCollection<SongGroup> Groups { get; } = [];
    public List<string> Topics { get; private set; } = [];
    public List<string> People { get; private set; } = [];

    [ObservableProperty] public partial string Title { get; set; } = L.T("Library");
    /// <summary>What a list being played is called: the book's name in the library, else the page's.</summary>
    public string ListName => Mode == "library" && books.TryGetValue(Collection, out var name) ? name : Title;
    /// <summary>The songs shown, in order (to play them all).</summary>
    public IReadOnlyList<string> ShownIds => Groups.SelectMany(g => g).Select(r => r.Id).ToList();
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial string Collection { get; set; } = "hymns";
    [ObservableProperty] public partial string Filter { get; set; } = "";
    [ObservableProperty] public partial string? Topic { get; set; }
    [ObservableProperty] public partial string? Person { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string EmptyText { get; set; } = "";

    public bool ShowsCollections => Mode == "library";
    public bool ShowsFilters => Mode is "library" or "search";
    public bool IsMine => Mode == "mine";

    public void Start(string param)
    {
        Mode = param.StartsWith("search:", StringComparison.Ordinal) ? "search" : param;
        Query = Mode == "search" ? param[7..] : "";
        books = db.GetCollections().ToDictionary(c => c.Slug, c => c.Lang == "eng" ? L.T(c.Title) : c.Title);
        Collections.Clear();
        foreach (var c in db.GetCollections().Where(c => !c.IsMine)) Collections.Add(c);
        if (Mode == "library") Collection = Collections.Any(c => c.Slug == settings.LibraryCollection) ? settings.LibraryCollection : Collections.FirstOrDefault()?.Slug ?? "hymns";
        if (Mode == "mine") Collection = Core.Collection.Mine;
        Topics = db.AllTags().ToList();
        People = db.AllPeople().ToList();
        Title = Mode switch
        {
            "favorites" => L.T("Favorites"),
            "recent" => L.T("Recent"),
            "mine" => L.T("My music"),
            "search" => L.F("Results for “{0}”", Query),
            _ => L.T("Library"),
        };
        Reload();
    }

    partial void OnCollectionChanged(string value)
    {
        if (Mode == "library") settings.LibraryCollection = value;
    }

    public void Reload()
    {
        IReadOnlyList<Song> songs;
        var favorites = db.GetFavorites().Select(s => s.Id).ToHashSet();
        bool grouped = false;
        switch (Mode)
        {
            case "favorites": songs = db.GetFavorites(); break;
            case "recent": songs = db.GetRecents(60); break;
            case "mine": songs = db.GetSongs(Core.Collection.Mine); break;
            case "search":
                songs = db.Search(Query, new LibraryDb.SearchFilter(Tag: Topic, Person: Person), 300);
                break;
            default:
            {
                bool filtered = Filter.Trim().Length > 0 || Topic != null || Person != null;
                songs = filtered
                    ? db.Search(Filter.Trim(), new LibraryDb.SearchFilter(Collection: Collection, Tag: Topic, Person: Person), 400)
                    : db.GetSongs(Collection);
                grouped = !filtered;
                break;
            }
        }
        bool showBook = Mode is "favorites" or "recent" or "search";
        SongRow Row(Song s) => new()
        {
            Song = s,
            IsFavorite = favorites.Contains(s.Id),
            Detail = string.Join(" · ", new[]
            {
                showBook ? books.GetValueOrDefault(s.Collection, "") : "",
                settings.ShowFirstLines && !string.IsNullOrEmpty(s.FirstLine) && !s.FirstLine.StartsWith(s.Title.TrimEnd('!', '?', '.'), StringComparison.OrdinalIgnoreCase) ? s.FirstLine : "",
            }.Where(x => x.Length > 0)),
        };

        Groups.Clear();
        if (grouped)
        {
            foreach (var g in songs.GroupBy(s => s.Section).ToList()) Groups.Add(new SongGroup(g.Key, g.Select(Row)));
        }
        else if (Mode is "search")
        {
            foreach (var g in songs.GroupBy(s => s.Collection)) Groups.Add(new SongGroup(books.GetValueOrDefault(g.Key, g.Key), g.Select(Row)));
        }
        else Groups.Add(new SongGroup("", songs.Select(Row)));

        int n = songs.Count;
        Summary = Mode switch
        {
            "library" => Filter.Length > 0 || Topic != null || Person != null ? L.P(n, "{0} song matches|{0} songs match") : L.P(n, "{0} song|{0} songs"),
            "mine" => n == 0 ? "" : L.P(n, "{0} song you've added|{0} songs you've added"),
            _ => n == 0 ? "" : L.P(n, "{0} song|{0} songs"),
        };
        IsEmpty = n == 0;
        EmptyText = Mode switch
        {
            "favorites" => L.T("No favorites yet. Select the star next to a song to add it here."),
            "recent" => L.T("Songs you open will appear here."),
            "mine" => L.T("Add your own music: MusicXML (.mxl, .musicxml), PDF, MIDI or MP3 files. Select Add music, or drop files here."),
            "search" => L.T("No songs match. Try fewer words, a hymn number, or a line from any verse."),
            _ => L.T("No songs match these filters."),
        };
    }

    public void ToggleFavorite(SongRow row)
    {
        row.IsFavorite = !row.IsFavorite;
        db.SetFavorite(row.Id, row.IsFavorite);
        if (Mode == "favorites" && !row.IsFavorite) Reload();
    }

    public Song? FindByNumber(string number) =>
        Mode == "library" ? db.FindByNumber(Collection, number)
        : Groups.SelectMany(g => g).FirstOrDefault(r => r.Number == number)?.Song ?? db.FindByNumber("hymns", number);
}
