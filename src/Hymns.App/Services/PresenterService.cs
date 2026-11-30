using Hymns.App.Views;
using Hymns.Core.Text;
using Microsoft.UI.Windowing;

namespace Hymns.App.Services;

/// <summary>The presenter: a second, full-screen window (normally on a projector or TV) that shows
/// words or music while the main window keeps the controls.</summary>
public sealed class PresenterService(AppEnvironment env, AppSettings settings)
{
    PresenterWindow? window;
    object? lastLoad;
    bool black;

    public bool IsOpen => window != null;
    public bool IsBlack => black;
    public event Action? StateChanged;
    /// <summary>Keys pressed while the presenter has focus (the main window decides what they do).</summary>
    public event Action<string, bool>? Key;

    public sealed record Display(string Id, string Name, bool IsPrimary);

    public static IReadOnlyList<Display> Displays()
    {
        var list = new List<Display>();
        var areas = DisplayArea.FindAll();
        for (int i = 0; i < areas.Count; i++)
        {
            var a = areas[i];
            var b = a.OuterBounds;
            bool primary = a.DisplayId.Value == DisplayArea.Primary.DisplayId.Value;
            list.Add(new Display(a.DisplayId.Value.ToString(), primary ? L.F("Display {0} (main) — {1}×{2}", i + 1, b.Width, b.Height) : L.F("Display {0} — {1}×{2}", i + 1, b.Width, b.Height), primary));
        }
        return list;
    }

    /// <summary>Opens the presenter on the chosen display (or the first one that isn't the main display).</summary>
    public async Task OpenAsync()
    {
        if (window != null) { window.Activate(); return; }
        var areas = DisplayArea.FindAll();
        DisplayArea? target = null;
        for (int i = 0; i < areas.Count; i++)
            if (areas[i].DisplayId.Value.ToString() == settings.PresenterDisplay) target = areas[i];
        if (target == null)
            for (int i = 0; i < areas.Count; i++)
                if (areas[i].DisplayId.Value != DisplayArea.Primary.DisplayId.Value) { target = areas[i]; break; }
        target ??= DisplayArea.Primary;
        bool sameScreen = target.DisplayId.Value == DisplayArea.Primary.DisplayId.Value && areas.Count == 1;

        window = new PresenterWindow(env);
        window.Closed += (_, _) => { window = null; black = false; StateChanged?.Invoke(); };
        window.KeyPressed += (k, shift) => Key?.Invoke(k, shift);
        window.Place(target, fullScreen: !sameScreen);
        window.Activate();
        await window.ReadyAsync();
        window.SetBlack(black);
        if (lastLoad != null) window.Send(lastLoad);
        StateChanged?.Invoke();
        if (sameScreen) App.Window?.Notify(L.T("Only one display is connected, so the presenter opened in a window. Connect a projector or TV to present full screen."));
    }

    public void Close() { window?.Close(); window = null; }

    public void Show(object loadMessage)
    {
        lastLoad = loadMessage;
        window?.Send(loadMessage);
    }

    public void Set(object setMessage) => window?.Send(setMessage);

    public void SetBlack(bool on)
    {
        black = on;
        window?.SetBlack(on);
        StateChanged?.Invoke();
    }
}
