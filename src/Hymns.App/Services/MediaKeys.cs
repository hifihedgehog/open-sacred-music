using Windows.Media;
using Windows.Media.Playback;

namespace Hymns.App.Services;

/// <summary>Play/pause, next and previous from media keys, headsets, Bluetooth remotes and the Windows
/// media overlay. (Page-turner pedals send Page Up/Page Down or arrow keys, handled by the song page.)</summary>
public sealed class MediaKeys : IDisposable
{
    readonly MediaPlayer player = new();
    readonly SystemMediaTransportControls smtc;

    /// <summary>"play", "pause", "next", "previous" or "stop" (raised on a background thread).</summary>
    public event Action<string>? Pressed;

    public MediaKeys()
    {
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

    /// <summary>Shows what's playing in the Windows media overlay.</summary>
    public void Show(bool playing, string title, string detail)
    {
        try
        {
            smtc.PlaybackStatus = playing ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
            var d = smtc.DisplayUpdater;
            d.Type = MediaPlaybackType.Music;
            d.MusicProperties.Title = title;
            d.MusicProperties.Artist = detail;
            d.Update();
        }
        catch { /* the overlay is optional */ }
    }

    public void Dispose() => player.Dispose();
}
