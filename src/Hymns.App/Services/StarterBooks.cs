using Hymns.Core;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Hymns.Core.Text;

namespace Hymns.App.Services;

/// <summary>The three main books — Hymns, Hymns—For Home and Church and the Children's Songbook — in the
/// app's language, with their music and words, ready without the Internet. On the first start (and the
/// first start in another app language) they're added from the Church's music library and downloaded in
/// the background. The books are added once (one the user later removes stays removed); the download is
/// tried again at later starts until it has finished, a few times at most, or the user cancels it.</summary>
public sealed class StarterBooks(SongService songs, LibraryDb db, OfflineDownloader downloader)
{
    public static readonly string[] Books = ["hymns", "hymns-for-home-and-church", "childrens-songbook"];
    const string Category = "hymnbooks";
    const int MostTries = 5;

    static string DoneKey(string lang) => "starter_books:" + lang;
    static string AddedKey(string lang) => "starter_books_added:" + lang;
    static string TriesKey(string lang) => "starter_books_tries:" + lang;

    /// <summary>Adds and downloads what's missing. Returns true if it added a collection. Never throws:
    /// without the Internet it waits for the next start.</summary>
    public async Task<bool> RunAsync()
    {
        string lang = L.Language;
        if (db.GetMeta(DoneKey(lang)) == "done") return false;
        int tries = int.TryParse(db.GetMeta(TriesKey(lang)), out int n) ? n : 0;
        if (tries >= MostTries) { db.SetMeta(DoneKey(lang), "done"); return false; }
        db.SetMeta(TriesKey(lang), (tries + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        bool added = false;
        try
        {
            if (db.GetMeta(AddedKey(lang)) != "yes")
            {
                foreach (var book in Books)
                {
                    string key = CollectionKey.Of(book, lang);
                    if (db.GetCollections().Any(c => c.Slug == key)) continue;
                    // A book the Church hasn't published in this language is simply left out.
                    try { await songs.AddCollectionAsync(book, lang, Category); added = true; }
                    catch (InvalidOperationException) { }
                }
                db.SetMeta(AddedKey(lang), "yes");
            }
            // The books as they are now (any the user removed stay removed).
            var keys = Books.Select(b => CollectionKey.Of(b, lang)).ToHashSet();
            var plan = await Task.Run(() =>
            {
                var all = db.GetCollections().Where(c => keys.Contains(c.Slug)).SelectMany(c => db.GetSongs(c.Slug)).ToList();
                return downloader.PlanFor(all, accompaniment: false, vocal: false, music: true);
            });
            if (plan.IsEmpty) { db.SetMeta(DoneKey(lang), "done"); return added; }

            void Done(OfflineService.Result r)
            {
                downloader.Finished -= Done;
                // Finished, or stopped by the user: either way, not started again by itself.
                if (r.Cancelled || r.Failed == 0) db.SetMeta(DoneKey(lang), "done");
            }
            string name = AppLanguage.Available().FirstOrDefault(i => i.Code == lang)?.Name ?? lang;
            downloader.Finished += Done;
            if (downloader.Start(plan, name))
                App.Window?.Notify(L.F("Downloading {0} for “{1}”. You can keep working.", L.P(plan.Items.Count, "{0} file|{0} files"), name));
            else downloader.Finished -= Done;   // another download is running: next start
        }
        catch (Exception)
        {
            // No connection, the library busy or answering oddly: it's tried again at the next start (a few
            // times at most). It runs in the background, so it must never take the app down.
        }
        return added;
    }
}
