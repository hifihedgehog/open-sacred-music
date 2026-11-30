using Hymns.Core.Data;
using Hymns.Core.Music;
using Hymns.Core.Text;

namespace Hymns.Core.Services;

/// <summary>Adds the user's own files to "My music".</summary>
public sealed class ImportService(LibraryDb db)
{
    public static readonly string[] Extensions = [".mxl", ".musicxml", ".xml", ".pdf", ".mid", ".midi", ".mp3"];

    public static bool CanImport(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public sealed record Result(IReadOnlyList<Song> Added, IReadOnlyList<string> Skipped);

    public Result Import(IEnumerable<string> files)
    {
        var added = new List<Song>();
        var skipped = new List<string>();
        Directory.CreateDirectory(db.Paths.MusicFolder);
        foreach (var file in files)
        {
            try
            {
                var s = ImportOne(file);
                if (s != null) added.Add(s); else skipped.Add(Path.GetFileName(file));
            }
            catch (Exception) { skipped.Add(Path.GetFileName(file)); }
        }
        return new Result(added, skipped);
    }

    Song? ImportOne(string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        string baseTitle = Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Trim();
        switch (ext)
        {
            case ".mxl" or ".musicxml" or ".xml":
            {
                var bytes = File.ReadAllBytes(file);
                string xml = MusicXml.ReadText(bytes);
                var doc = MusicXml.Parse(xml);              // throws if it isn't a score
                string title = MusicXml.Title(doc) ?? baseTitle;
                string dest = Copy(file, bytes);
                var verses = ScoreBuilder.LyricsFromScore(xml);
                return db.AddUserSong(title, SongKind.MusicXml, dest, null, null, new SongText { Verses = verses });
            }
            case ".pdf":
            {
                var bytes = File.ReadAllBytes(file);
                if (bytes.Length < 5 || bytes[0] != '%' || bytes[1] != 'P' || bytes[2] != 'D' || bytes[3] != 'F') return null;
                return db.AddUserSong(baseTitle, SongKind.Pdf, null, Copy(file, bytes), null);
            }
            case ".mid" or ".midi":
            {
                var bytes = File.ReadAllBytes(file);
                if (bytes.Length < 14 || bytes[0] != 'M' || bytes[1] != 'T' || bytes[2] != 'h' || bytes[3] != 'd') return null;
                return db.AddUserSong(baseTitle, SongKind.Audio, null, null, Copy(file, bytes));
            }
            case ".mp3":
            {
                var bytes = File.ReadAllBytes(file);
                return db.AddUserSong(baseTitle, SongKind.Audio, null, null, Copy(file, bytes));
            }
        }
        return null;
    }

    /// <summary>Attaches an audio file (MP3 or MIDI) to an existing song.</summary>
    public void AttachAudio(string songId, string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        if (ext is not (".mp3" or ".mid" or ".midi")) throw new InvalidDataException(L.T("Choose an MP3 or MIDI file."));
        Directory.CreateDirectory(db.Paths.MusicFolder);
        db.SetFiles(songId, audio: Copy(file, File.ReadAllBytes(file)));
    }

    string Copy(string file, byte[] bytes)
    {
        string name = Guid.NewGuid().ToString("N")[..12] + Path.GetExtension(file).ToLowerInvariant();
        string dest = Path.Combine(db.Paths.MusicFolder, name);
        File.WriteAllBytes(dest, bytes);
        return dest;
    }
}
