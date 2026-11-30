using Hymns.App.Services;
using Hymns.Core.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Hymns.App.Views;

/// <summary>Full-screen song display for a projector or TV. Controlled from the main window;
/// keys pressed here (arrows, B, Esc) are passed back to it.</summary>
public sealed partial class PresenterWindow : Window
{
    readonly ViewerHost host;
    readonly Task ready;

    public event Action<string, bool>? KeyPressed;

    public PresenterWindow(AppEnvironment env)
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Hymns.ico"));
        Title = L.T("Open Sacred Music — Presenter");
        AppWindow.Title = Title;
        host = new ViewerHost(Viewer, env, "present");
        host.Message += m =>
        {
            if (m["type"]?.GetValue<string>() != "key") return;
            string key = m["key"]?.GetValue<string>() ?? "";
            if (key == "Escape") { Close(); return; }
            KeyPressed?.Invoke(key, m["shift"]?.GetValue<bool>() ?? false);
        };
        ready = host.InitializeAsync();
    }

    public Task ReadyAsync() => ready;

    public void Place(DisplayArea area, bool fullScreen)
    {
        var b = area.OuterBounds;
        if (fullScreen)
        {
            AppWindow.Move(new Windows.Graphics.PointInt32(b.X + 40, b.Y + 40));
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
        else
        {
            var w = area.WorkArea;
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(w.X + w.Width / 2, w.Y + 40, w.Width / 2 - 40, w.Height / 2));
        }
    }

    public void Send(object message) => host.Send(message);

    public void SetBlack(bool on) => host.Send(new { type = "set", black = on });
}
