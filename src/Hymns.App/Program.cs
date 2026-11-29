using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Hymns.App;

/// <summary>Starts the app as a single instance: opening a file while Hymns is running hands it to
/// the running window.</summary>
public static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (Redirected()) return 0;
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }

    static bool Redirected()
    {
        var args = AppInstance.GetCurrent().GetActivatedEventArgs();
        var main = AppInstance.FindOrRegisterForKey("Hymns.Main");
        if (main.IsCurrent)
        {
            main.Activated += (_, e) => App.OnRedirectedActivation(e);
            return false;
        }
        // Another window is already open: give it this activation (e.g. a file to open) and exit.
        Task.Run(() => main.RedirectActivationToAsync(args).AsTask()).Wait();
        return true;
    }
}
