namespace Hymns.Core.Services;

public enum QueueRepeat { Off, All, One }

/// <summary>One song in a list being played; from a setlist, its place there (so its verses and role apply).</summary>
public sealed record QueueItem(string Id, int SetlistIndex = -1);

/// <summary>A list of songs played one after another, as a music player does: a book, favorites, search
/// results, a setlist… Each song opens as it plays. Next and previous move through it; shuffle plays it in
/// a random order (the song playing stays where it is); repeat plays the list again, or the one song.</summary>
public sealed class PlayQueue
{
    List<QueueItem> order = [];      // as played (shuffled or not)
    List<QueueItem> written = [];    // as given
    readonly Random random = new();

    public bool Active { get; private set; }
    public string Name { get; private set; } = "";
    /// <summary>The setlist the list is, if it is one (0 otherwise).</summary>
    public long SetlistId { get; private set; }
    public int Index { get; private set; }
    public bool Shuffle { get; private set; }
    public QueueRepeat Repeat { get; private set; }
    public IReadOnlyList<string> Items => order.Select(i => i.Id).ToList();
    public QueueItem? CurrentItem => Active && Index >= 0 && Index < order.Count ? order[Index] : null;
    public string? Current => CurrentItem?.Id;
    /// <summary>Songs in a row that had nothing to play (so a list of only such songs stops).</summary>
    public int Skipped { get; set; }

    /// <summary>Raised when the list, the place in it, shuffle or repeat changes.</summary>
    public event Action? Changed;

    /// <summary>Plays songs (each once, in the order given).</summary>
    public void Start(IEnumerable<string> ids, string name, int start = 0, bool shuffle = false) =>
        Start(ids.Distinct().Select(id => new QueueItem(id)), name, 0, start, shuffle);

    /// <summary>Plays a list's items; <paramref name="setlistId"/> when they're a setlist's (with their places in it).</summary>
    public void Start(IEnumerable<QueueItem> items, string name, long setlistId, int start = 0, bool shuffle = false)
    {
        written = items.ToList();
        order = [.. written];
        Name = name;
        SetlistId = setlistId;
        Index = Math.Clamp(start, 0, Math.Max(0, order.Count - 1));
        Active = order.Count > 0;
        Skipped = 0;
        Shuffle = false;
        if (shuffle) SetShuffle(true, fromStart: true);
        Changed?.Invoke();
    }

    public void Stop()
    {
        if (!Active) return;
        Active = false;
        Changed?.Invoke();
    }

    /// <summary>Shuffle on or off. The song playing stays playing; the rest follow in the new order.
    /// <paramref name="fromStart"/>: a new shuffled list starts anywhere.</summary>
    public void SetShuffle(bool on, bool fromStart = false)
    {
        if (order.Count == 0) { Shuffle = on; return; }
        var current = fromStart ? null : CurrentItem;
        if (on)
        {
            var rest = written.Where(i => !ReferenceEquals(i, current)).ToList();
            for (int i = rest.Count - 1; i > 0; i--) { int j = random.Next(i + 1); (rest[i], rest[j]) = (rest[j], rest[i]); }
            order = current != null ? [current, .. rest] : rest;
            Index = 0;
        }
        else
        {
            order = [.. written];
            Index = current != null ? Math.Max(0, order.FindIndex(i => ReferenceEquals(i, current))) : 0;
        }
        Shuffle = on;
        Changed?.Invoke();
    }

    /// <summary>Off → the whole list → this song → off.</summary>
    public void CycleRepeat()
    {
        Repeat = Repeat switch { QueueRepeat.Off => QueueRepeat.All, QueueRepeat.All => QueueRepeat.One, _ => QueueRepeat.Off };
        Changed?.Invoke();
    }

    /// <summary>The song to play after this one, or null at the end. <paramref name="finished"/>: the song
    /// ended by itself (repeating one song plays it again; pressing Next always moves on).</summary>
    public QueueItem? Next(bool finished)
    {
        if (!Active || order.Count == 0) return null;
        if (finished && Repeat == QueueRepeat.One) return CurrentItem;
        if (Index + 1 < order.Count) Index++;
        else if (Repeat != QueueRepeat.Off) Index = 0;
        else return null;
        Changed?.Invoke();
        return CurrentItem;
    }

    /// <summary>The song before this one (at the start: the last one when repeating, else this one again).</summary>
    public QueueItem? Previous()
    {
        if (!Active || order.Count == 0) return null;
        if (Index > 0) Index--;
        else if (Repeat != QueueRepeat.Off) Index = order.Count - 1;
        Changed?.Invoke();
        return CurrentItem;
    }

    public QueueItem? JumpTo(int index)
    {
        if (!Active || index < 0 || index >= order.Count) return null;
        Index = index;
        Changed?.Invoke();
        return CurrentItem;
    }

    public bool HasNext => Active && (Index + 1 < order.Count || Repeat != QueueRepeat.Off);
    public bool HasPrevious => Active && (Index > 0 || Repeat != QueueRepeat.Off);
}
