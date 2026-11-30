using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Text;

namespace Hymns.App.ViewModels;

public sealed class SetlistRow(Setlist s)
{
    public Setlist Setlist { get; } = s;
    public long Id => Setlist.Id;
    public string Name => Setlist.Name;
    public string Detail =>
        (Setlist.Date is { } d ? d.ToString("ddd, MMM d, yyyy") + "  ·  " : "") + L.P(Setlist.Items.Count, "{0} song|{0} songs");
}

public sealed record RoleChoice(ProgramRole Role)
{
    /// <summary>The role's name, looked up each time so it follows the current language.</summary>
    public string Name => Role == ProgramRole.Other ? L.T("Other") : ProgramRoles.Name(Role);
    public override string ToString() => Name;
    public static readonly IReadOnlyList<RoleChoice> All =
        Enum.GetValues<ProgramRole>().Select(r => new RoleChoice(r)).ToList();
}

/// <summary>One song in the setlist being edited.</summary>
public sealed partial class SetlistItemRow : ObservableObject
{
    public required SetlistItem Item { get; init; }
    public required Song? Song { get; init; }
    public string Number => Song?.Number ?? "";
    public string Title => Song?.Title ?? L.T("(Song not found)");
    public string Book { get; init; } = "";
    public IReadOnlyList<RoleChoice> Roles => RoleChoice.All;
    public RoleChoice Role
    {
        get => RoleChoice.All.First(r => r.Role == Item.Role);
        set { if (value != null && value.Role != Item.Role) { Item.Role = value.Role; OnPropertyChanged(); OnPropertyChanged(nameof(IsOther)); Changed?.Invoke(); } }
    }
    public bool IsOther => Item.Role == ProgramRole.Other;
    public string Label { get => Item.Label; set { if (value != Item.Label) { Item.Label = value; Changed?.Invoke(); } } }
    public string Note { get => Item.Note; set { if (value != Item.Note) { Item.Note = value; Changed?.Invoke(); } } }
    public string Verses
    {
        get => Item.Verses is { Length: > 0 } v ? string.Join(", ", v.Select(i => i + 1)) : "";
        set
        {
            var list = value.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out int n) ? n - 1 : -1).Where(n => n >= 0).Distinct().Order().ToArray();
            Item.Verses = list.Length == 0 ? null : list;
            Changed?.Invoke();
        }
    }
    public Action? Changed { get; set; }
}

public sealed partial class SetlistEditor : ObservableObject
{
    public required Setlist Setlist { get; init; }
    public ObservableCollection<SetlistItemRow> Items { get; } = [];
}
