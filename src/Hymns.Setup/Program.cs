using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Hymns.Setup;

static class Program
{
    /// <summary>
    /// Hymns-Setup.exe              install or update Hymns (the app is appended to the exe)
    /// Hymns-Setup.exe /quiet       install without a window (still asks for administrator permission once per PC)
    /// Hymns-Setup.exe /trustcert   internal: run elevated to trust the signing certificate
    /// Uninstall Hymns like any app: right-click it in Start, or Settings > Apps > Installed apps.
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0].Equals("/trustcert", StringComparison.OrdinalIgnoreCase))
            return Installer.TrustCertificate(args[1]);

        bool quiet = args.Any(a => a.Equals("/quiet", StringComparison.OrdinalIgnoreCase));
        var payload = Installer.Payload.Find();
        if (payload == null)
        {
            if (!quiet) MessageBox.Show("This copy of Open Sacred Music Setup is incomplete. Download it again.", "Open Sacred Music Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
        if (quiet)
        {
            try { Installer.Install(payload, (_, _) => { }, CancellationToken.None); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm(payload));
        return 0;
    }
}
