using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Hymns.Setup;

static class Program
{
    /// <summary>
    /// Hymns-Setup.exe            install or update (with the app appended to the exe)
    /// Hymns-Setup.exe /quiet     install without any window (for deploying to several PCs)
    /// "Uninstall Hymns.exe" /uninstall [/quiet] [/removedata]
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
        bool Has(string s) => args.Any(a => string.Equals(a, s, StringComparison.OrdinalIgnoreCase));
        var payload = Installer.Payload.Find();
        bool uninstall = Has("/uninstall") || payload == null;   // the copy without the app inside is the uninstaller
        bool quiet = Has("/quiet");

        if (uninstall && !Has("/fromtemp") && Installer.RelaunchFromTempIfInstalled(args)) return 0;
        try
        {
            if (quiet)
            {
                try
                {
                    if (uninstall) Installer.Uninstall(Has("/removedata"), (_, _) => { });
                    else Installer.Install(payload, (_, _) => { }, CancellationToken.None);
                    return 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(uninstall ? SetupForm.Mode.Uninstall : SetupForm.Mode.Install, payload));
            return 0;
        }
        finally { if (Has("/fromtemp")) Installer.DeleteSelfLater(); }
    }
}
