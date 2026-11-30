using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace Hymns.App.Services;

/// <summary>Play/pause, next and previous from media keys, headsets, Bluetooth remotes, the Windows media
/// overlay (and lock screen) and the taskbar preview's buttons, and what's playing shown there with the
/// app's picture. (Page-turner pedals send Page Up/Page Down or arrow keys, handled by the song page.)</summary>
public sealed class MediaKeys : IDisposable
{
    readonly MediaPlayer player = new();
    readonly SystemMediaTransportControls smtc;
    RandomAccessStreamReference? thumbnail;   // the app's picture, for the overlay

    /// <summary>"play", "pause", "next", "previous" or "stop" (may be raised on a background thread).</summary>
    public event Action<string>? Pressed;

    public MediaKeys(AppEnvironment env)
    {
        _ = LoadThumbnailAsync(Path.Combine(env.InstallFolder, "Assets", "Square150x150Logo.scale-200.png"));
        player.CommandManager.IsEnabled = false;
        smtc = player.SystemMediaTransportControls;
        smtc.IsEnabled = true;
        smtc.IsPlayEnabled = smtc.IsPauseEnabled = smtc.IsNextEnabled = smtc.IsPreviousEnabled = smtc.IsStopEnabled = true;
        smtc.ButtonPressed += (_, e) =>
        {
            string? b = e.Button switch
            {
                SystemMediaTransportControlsButton.Play => "play",
                SystemMediaTransportControlsButton.Pause => "pause",
                SystemMediaTransportControlsButton.Next => "next",
                SystemMediaTransportControlsButton.Previous => "previous",
                SystemMediaTransportControlsButton.Stop => "stop",
                _ => null,
            };
            if (b != null) Pressed?.Invoke(b);
        };
    }

    async Task LoadThumbnailAsync(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            thumbnail = RandomAccessStreamReference.CreateFromFile(file);
        }
        catch { /* the picture is optional */ }
    }

    /// <summary>The same as pressing a media key (from the taskbar preview's buttons).</summary>
    public void Press(string button) => Pressed?.Invoke(button);

    /// <summary>Shows what's playing in the Windows media overlay.</summary>
    public void Show(bool playing, string title, string detail, bool canPrevious = true, bool canNext = true)
    {
        try
        {
            smtc.IsEnabled = true;
            smtc.PlaybackStatus = playing ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
            smtc.IsPreviousEnabled = canPrevious;
            smtc.IsNextEnabled = canNext;
            var d = smtc.DisplayUpdater;
            d.Type = MediaPlaybackType.Music;
            d.MusicProperties.Title = title;
            d.MusicProperties.Artist = detail;
            d.MusicProperties.AlbumTitle = "Open Sacred Music";
            if (thumbnail != null) d.Thumbnail = thumbnail;
            d.Update();
        }
        catch { /* the overlay is optional */ }
    }

    /// <summary>Where a recording is, for the overlay's and lock screen's progress bar.</summary>
    public void Timeline(double seconds, double duration)
    {
        try
        {
            smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero, Position = TimeSpan.FromSeconds(Math.Max(0, seconds)),
                EndTime = TimeSpan.FromSeconds(Math.Max(0, duration)), MaxSeekTime = TimeSpan.FromSeconds(Math.Max(0, duration)),
            });
        }
        catch { }
    }

    /// <summary>Nothing to play here any more (the song page was left): the overlay goes away.</summary>
    public void Clear()
    {
        try
        {
            smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            smtc.DisplayUpdater.ClearAll();
            smtc.DisplayUpdater.Update();
            smtc.IsEnabled = false;
        }
        catch { }
    }

    public void Dispose() => player.Dispose();
}
