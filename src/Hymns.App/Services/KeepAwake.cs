using System.Runtime.InteropServices;

namespace Hymns.App.Services;

/// <summary>Keeps the screen on (and the PC awake) while music plays or the presenter is open.</summary>
public static class KeepAwake
{
    const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001, ES_DISPLAY_REQUIRED = 0x00000002;
    static readonly HashSet<string> reasons = [];

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);

    public static void Set(string reason, bool on)
    {
        App.RunOnUi(() =>
        {
            bool changed = on ? reasons.Add(reason) : reasons.Remove(reason);
            if (!changed) return;
            // The request belongs to the UI thread, which lives as long as the app.
            SetThreadExecutionState(reasons.Count > 0 ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED : ES_CONTINUOUS);
        });
    }
}
