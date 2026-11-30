using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Hymns.Core.Data;
using Hymns.Core.Text;

namespace Hymns.Core.Services;

/// <summary>Setlist files (.hymnset, JSON) and printable meeting programs.</summary>
public static class SetlistFiles
{
    sealed class FileItem
    {
        public string Song { get; set; } = "";
        public string Collection { get; set; } = "";
        public string Number { get; set; } = "";
        public string Title { get; set; } = "";
        public ProgramRole Role { get; set; }
        public string Label { get; set; } = "";
        public int[]? Verses { get; set; }
        public string Note { get; set; } = "";
    }
    sealed class FileSetlist
    {
        public string Format { get; set; } = "hymns-setlist";
        public int Version { get; set; } = 1;
        public string Name { get; set; } = "";
        public string? Date { get; set; }
        public string Notes { get; set; } = "";
        public List<FileItem> Items { get; set; } = [];
    }

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Export(Setlist s, LibraryDb db)
    {
        var f = new FileSetlist { Name = s.Name, Date = s.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Notes = s.Notes };
        foreach (var it in s.Items)
        {
            var song = db.GetSong(it.SongId);
            f.Items.Add(new FileItem
            {
                Song = it.SongId, Collection = song?.Collection ?? "", Number = song?.Number ?? "", Title = song?.Title ?? "",
                Role = it.Role, Label = it.Label, Verses = it.Verses, Note = it.Note,
            });
        }
        return JsonSerializer.Serialize(f, Options);
    }

    /// <summary>Reads a setlist file; songs are matched by id, then by book and number, then by title.</summary>
    public static (Setlist setlist, int unmatched) Import(string json, LibraryDb db)
    {
        var f = JsonSerializer.Deserialize<FileSetlist>(json, Options);
        if (f == null || f.Format != "hymns-setlist") throw new InvalidDataException(L.T("That file isn't an Open Sacred Music setlist."));
        var s = new Setlist
        {
            Name = string.IsNullOrWhiteSpace(f.Name) ? L.T("Imported setlist") : f.Name,
            Date = DateTime.TryParse(f.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
            Notes = f.Notes,
        };
        int unmatched = 0;
        foreach (var it in f.Items)
        {
            var song = db.GetSong(it.Song)
                ?? (it.Collection.Length > 0 && it.Number.Length > 0 ? db.FindByNumber(it.Collection, it.Number) : null)
                ?? (it.Title.Length > 0 ? db.Search("\"" + it.Title + "\"", limit: 1).FirstOrDefault() : null);
            if (song == null) { unmatched++; continue; }
            s.Items.Add(new SetlistItem { SongId = song.Id, Role = it.Role, Label = it.Label, Verses = it.Verses, Note = it.Note });
        }
        return (s, unmatched);
    }

    /// <summary>Plain-text program, e.g. for a message or a bulletin.</summary>
    public static string ProgramText(Setlist s, LibraryDb db)
    {
        var sb = new StringBuilder();
        sb.AppendLine(s.Name);
        if (s.Date is { } date) sb.AppendLine(date.ToString("D", L.Culture));
        sb.AppendLine();
        var titles = db.GetCollections().ToDictionary(c => c.Slug, c => c.Title);
        foreach (var it in s.Items)
        {
            var song = db.GetSong(it.SongId);
            if (song == null) continue;
            string role = ProgramRoles.Name(it.Role, it.Label);
            string cite = Citation.For(song, titles.GetValueOrDefault(song.Collection, ""));
            string verses = it.Verses is { Length: > 0 } v ? "  " + L.F("(verses {0})", string.Join(", ", v.Select(i => i + 1))) : "";
            sb.AppendLine($"{role}: {cite}{verses}");
            if (!string.IsNullOrWhiteSpace(it.Note)) sb.AppendLine("    " + it.Note.Trim());
        }
        if (!string.IsNullOrWhiteSpace(s.Notes)) { sb.AppendLine(); sb.AppendLine(s.Notes.Trim()); }
        return sb.ToString().TrimEnd();
    }

    /// <summary>A printable program page (HTML) styled like the rest of the app.</summary>
    public static string ProgramHtml(Setlist s, LibraryDb db)
    {
        static string E(string x) => WebUtility.HtmlEncode(x);
        var titles = db.GetCollections().ToDictionary(c => c.Slug, c => c.Title);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"").Append(L.Culture.Name.Length > 0 ? L.Culture.Name : "en").Append("\"><head><meta charset=\"utf-8\"><title>").Append(E(s.Name)).Append("</title><style>")
          .Append("@page{margin:0.75in}body{font-family:Georgia,'Noto Serif',serif;color:#212225;margin:0;}")
          .Append("h1{font-weight:400;font-size:28px;margin:0 0 4px}p.date{font-family:'Segoe UI',Roboto,Arial,sans-serif;color:#53575B;margin:0 0 28px;font-size:15px}")
          .Append("table{border-collapse:collapse;width:100%}td{padding:10px 0;border-bottom:1px solid #E0E2E2;vertical-align:top;font-size:17px}")
          .Append("td.role{font-family:'Segoe UI',Roboto,Arial,sans-serif;color:#53575B;font-size:14px;width:34%;padding-right:16px}")
          .Append("small{display:block;color:#53575B;font-size:13px;margin-top:2px}.notes{margin-top:28px;white-space:pre-wrap;font-size:15px}</style></head><body>");
        sb.Append("<h1>").Append(E(s.Name)).Append("</h1>");
        if (s.Date is { } date) sb.Append("<p class=\"date\">").Append(E(date.ToString("D", L.Culture))).Append("</p>");
        sb.Append("<table>");
        foreach (var it in s.Items)
        {
            var song = db.GetSong(it.SongId);
            if (song == null) continue;
            string book = titles.GetValueOrDefault(song.Collection, "");
            string num = song.Collection == Collection.Mine || song.Number.Length == 0 ? "" : (Hymns.Core.Collection.ByPage(song.Collection) ? L.F("{0}, {1}", book, song.Number) : L.F("{0}, no. {1}", book, song.Number));
            sb.Append("<tr><td class=\"role\">").Append(E(ProgramRoles.Name(it.Role, it.Label))).Append("</td><td>")
              .Append("“").Append(E(song.Title)).Append("”");
            if (num.Length > 0) sb.Append("<small>").Append(E(num)).Append("</small>");
            if (it.Verses is { Length: > 0 } v) sb.Append("<small>").Append(E(L.F("Verses {0}", string.Join(", ", v.Select(i => i + 1))))).Append("</small>");
            if (!string.IsNullOrWhiteSpace(it.Note)) sb.Append("<small>").Append(E(it.Note.Trim())).Append("</small>");
            sb.Append("</td></tr>");
        }
        sb.Append("</table>");
        if (!string.IsNullOrWhiteSpace(s.Notes)) sb.Append("<div class=\"notes\">").Append(E(s.Notes.Trim())).Append("</div>");
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
