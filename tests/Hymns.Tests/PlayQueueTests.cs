using Hymns.Core.Services;
using Xunit;

namespace Hymns.Tests;

/// <summary>Playing a list of songs, as a music player does.</summary>
public class PlayQueueTests
{
    static PlayQueue Queue(int n = 5, bool shuffle = false)
    {
        var q = new PlayQueue();
        q.Start(Enumerable.Range(1, n).Select(i => "s" + i), "Hymns", 0, shuffle);
        return q;
    }

    [Fact]
    public void PlaysInOrderAndEnds()
    {
        var q = Queue(3);
        Assert.Equal("s1", q.Current);
        Assert.Equal("s2", q.Next(finished: true)!.Id);
        Assert.Equal("s3", q.Next(finished: true)!.Id);
        Assert.False(q.HasNext);
        Assert.Null(q.Next(finished: true));                 // the end of the list
    }

    [Fact]
    public void PreviousAtTheStartStaysOnTheFirstSong()
    {
        var q = Queue(3);
        Assert.Equal("s1", q.Previous()!.Id);
        Assert.Equal(0, q.Index);
    }

    [Fact]
    public void RepeatingTheListGoesRound()
    {
        var q = Queue(2);
        q.CycleRepeat();                                     // the whole list
        Assert.Equal(QueueRepeat.All, q.Repeat);
        q.Next(true);
        Assert.Equal("s1", q.Next(true)!.Id);
        Assert.Equal("s2", q.Previous()!.Id);                // and backwards from the first
    }

    [Fact]
    public void RepeatingOneSongPlaysItAgainButNextMovesOn()
    {
        var q = Queue(3);
        q.CycleRepeat(); q.CycleRepeat();                    // this song
        Assert.Equal(QueueRepeat.One, q.Repeat);
        Assert.Equal("s1", q.Next(finished: true)!.Id);      // ended by itself: again
        Assert.Equal("s2", q.Next(finished: false)!.Id);     // Next pressed: the next song
        q.CycleRepeat();
        Assert.Equal(QueueRepeat.Off, q.Repeat);
    }

    [Fact]
    public void ShuffleKeepsTheSongPlayingAndEverySong()
    {
        var q = Queue(20);
        q.Next(true); q.Next(true);                          // on s3
        q.SetShuffle(true);
        Assert.Equal("s3", q.Current);
        Assert.Equal(0, q.Index);
        Assert.Equal(Enumerable.Range(1, 20).Select(i => "s" + i).OrderBy(s => s), q.Items.OrderBy(s => s));
        q.SetShuffle(false);
        Assert.Equal("s3", q.Current);                       // back in order, still on the same song
        Assert.Equal(2, q.Index);
    }

    [Fact]
    public void AShuffledListPlaysEverySongOnce()
    {
        var q = Queue(30, shuffle: true);
        var heard = new List<string> { q.Current! };
        while (q.Next(true) is { } item) heard.Add(item.Id);
        Assert.Equal(30, heard.Distinct().Count());
        Assert.Equal(30, heard.Count);
    }

    [Fact]
    public void SetlistItemsKeepTheirPlaces()
    {
        var q = new PlayQueue();
        q.Start([new QueueItem("a", 0), new QueueItem("b", 2), new QueueItem("a", 3)], "Sunday", setlistId: 7);
        Assert.Equal(7, q.SetlistId);
        Assert.Equal(3, q.Items.Count);                      // the same song twice in a setlist stays twice
        q.JumpTo(2);
        Assert.Equal(3, q.CurrentItem!.SetlistIndex);
    }

    [Fact]
    public void StoppingEndsIt()
    {
        var q = Queue(3);
        q.Stop();
        Assert.False(q.Active);
        Assert.Null(q.Current);
        Assert.Null(q.Next(true));
    }
}
