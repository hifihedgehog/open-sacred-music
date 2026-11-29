using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Hymns.Setup;

/// <summary>The Setup window, laid out like Windows' own app installer: what's being installed on the left,
/// the app's tile on the right, one main button at the bottom.</summary>
sealed class SetupForm : Form
{
    public enum Mode { Install, Uninstall }

    readonly Mode mode;
    readonly Installer.Payload payload;
    readonly bool dark = IsDarkMode();
    readonly Color back, text, subtle, accent, accentText, buttonBack, track;

    readonly Label title = new(), details = new(), heading = new(), bullets = new(), status = new();
    readonly ProgressLine progress = new();
    readonly CheckBox option = new();
    readonly Button primary = new(), secondary = new();
    readonly CancellationTokenSource cts = new();
    bool busy, finished;

    static readonly Color Brand = Color.FromArgb(0x00, 0x61, 0x84);

    public SetupForm(Mode mode, Installer.Payload payload)
    {
        this.mode = mode;
        this.payload = payload;
        back = dark ? Color.FromArgb(0x20, 0x20, 0x20) : Color.FromArgb(0xF9, 0xF9, 0xF9);
        text = dark ? Color.White : Color.FromArgb(0x1A, 0x1A, 0x1A);
        subtle = dark ? Color.FromArgb(0xC8, 0xC8, 0xC8) : Color.FromArgb(0x5C, 0x5C, 0x5C);
        accent = dark ? Color.FromArgb(0x49, 0xCC, 0xE6) : Brand;
        accentText = dark ? Color.Black : Color.White;
        buttonBack = dark ? Color.FromArgb(0x2D, 0x2D, 0x2D) : Color.White;
        track = dark ? Color.FromArgb(0x45, 0x45, 0x45) : Color.FromArgb(0xD6, 0xD6, 0xD6);

        Text = mode == Mode.Uninstall ? "Uninstall Hymns" : "Hymns Setup";
        Font = new Font("Segoe UI", 10.5f);
        AutoScaleMode = AutoScaleMode.None;   // laid out at 96 DPI and scaled below
        ClientSize = new Size(700, 440);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = back;
        ForeColor = text;
        try { Icon = Icon.ExtractAssociatedIcon(Installer.SelfPath); } catch { }

        title.SetBounds(36, 28, 470, 52);
        title.Font = new Font("Segoe UI Semibold", 24f);
        details.SetBounds(38, 88, 470, 84);
        details.ForeColor = text;
        heading.SetBounds(38, 188, 600, 24);
        heading.ForeColor = subtle;
        bullets.SetBounds(38, 214, 620, 100);
        bullets.ForeColor = subtle;
        status.SetBounds(38, 214, 620, 50);
        status.ForeColor = text;
        status.Visible = false;
        progress.SetBounds(40, 270, 620, 4);
        progress.Fill = accent; progress.Track = track;
        progress.Visible = false;

        var tile = new Panel { Bounds = new Rectangle(540, 28, 128, 128), BackColor = Brand };
        var logo = LoadLogo();
        if (logo != null) tile.Paint += (_, e) =>
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(logo, new Rectangle(0, 0, tile.Width, tile.Height));
        };

        option.SetBounds(38, 384, 330, 28);
        option.ForeColor = text;
        option.FlatStyle = FlatStyle.Flat;
        option.FlatAppearance.BorderColor = subtle;
        option.FlatAppearance.CheckedBackColor = accent;
        option.AccessibleRole = AccessibleRole.CheckButton;

        Style(primary, true);
        Style(secondary, false);
        primary.SetBounds(400, 378, 130, 36);
        secondary.SetBounds(542, 378, 126, 36);
        primary.Click += Primary_Click;
        secondary.Click += (_, _) => Close();
        AcceptButton = primary;
        CancelButton = secondary;

        Controls.AddRange([title, details, heading, bullets, status, progress, tile, option, primary, secondary]);
        if (mode == Mode.Install) ShowInstall(); else ShowUninstall();
        // Fonts are in points and already follow the display's DPI; scale the positions and sizes to match.
        float dpi;
        using (var g = CreateGraphics()) dpi = g.DpiX / 96f;
        if (dpi > 1.01f) Scale(new SizeF(dpi, dpi));
    }

    // ------------------------------------------------------------------ pages
    void ShowInstall()
    {
        var installed = Installer.InstalledVersion;
        var version = Installer.SetupVersion;
        string sizeText = "";
        try { sizeText = $"• Uses about {Math.Round(Installer.InstalledSize(payload) / 1048576.0 / 10) * 10:0} MB of disk space"; } catch { }
        int cmp = installed == null ? 1 : version.CompareTo(installed);
        title.Text = installed == null ? "Install Hymns?" : cmp > 0 ? "Update Hymns?" : cmp == 0 ? "Reinstall Hymns?" : "Install an older Hymns?";
        details.Text = $"Publisher: {Installer.PublisherName}\nVersion: {Installer.Display(version)}"
            + (installed != null && cmp != 0 ? $"  (installed: {Installer.Display(installed)})" : "")
            + "\nInstalls for: you (no administrator permission needed)";
        heading.Text = "What Setup does:";
        bullets.Text = "• Adds Hymns to the Start menu and to Settings > Apps, where you can uninstall it\n"
            + "• Includes every song's music, words and printed page, so it works without Internet\n"
            + (installed != null ? "• Keeps your favorites, setlists, notes and settings\n" : "")
            + sizeText;
        option.Text = "Open Hymns when it's ready";
        option.Checked = true;
        primary.Text = installed == null ? "Install" : cmp > 0 ? "Update" : cmp == 0 ? "Reinstall" : "Install";
        secondary.Text = "Cancel";
    }

    void ShowUninstall()
    {
        title.Text = "Uninstall Hymns?";
        var installed = Installer.InstalledVersion;
        details.Text = $"Publisher: {Installer.PublisherName}" + (installed != null ? $"\nVersion: {Installer.Display(installed)}" : "")
            + $"\nInstalled in: {Installer.InstallDir}";
        heading.Text = "Your library:";
        bullets.Text = "Favorites, setlists, notes, pen marks, settings and downloaded recordings are kept unless you choose to remove them. "
            + "Music you've added stays where it is.";
        option.Text = "Also remove my library from this PC";
        option.Checked = false;
        option.Width = 360;
        primary.Text = "Uninstall";
        secondary.Text = "Cancel";
    }

    // ------------------------------------------------------------------ actions
    async void Primary_Click(object sender, EventArgs e)
    {
        if (finished)
        {
            if (mode == Mode.Install && option.Checked) Launch();
            Close();
            return;
        }
        if (busy) return;

        if (Installer.RunningApp().Count > 0 &&
            MessageBox.Show(this, "Hymns is open. Setup will close it to continue (anything you were playing stops).",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;

        busy = true;
        bool launch = option.Checked, removeData = option.Checked;
        primary.Enabled = false;
        option.Enabled = false;
        heading.Visible = bullets.Visible = false;
        status.Visible = progress.Visible = true;
        secondary.Text = "Cancel";
        secondary.Enabled = mode == Mode.Install;
        void Report(string s, double f) => BeginInvoke(new Action(() =>
        {
            status.Text = f > 0 && f < 1 ? $"{s} {f:0%}" : s;
            progress.Value = f;
        }));
        try
        {
            if (mode == Mode.Install) await Task.Run(() => Installer.Install(payload, Report, cts.Token));
            else await Task.Run(() => Installer.Uninstall(removeData, Report));
            finished = true;
            progress.Value = 1;
            title.Text = mode == Mode.Install ? "Hymns is installed" : "Hymns is uninstalled";
            if (mode == Mode.Install)
                details.Text = $"Publisher: {Installer.PublisherName}\nVersion: {Installer.Display(Installer.SetupVersion)}\nInstalled in: {Installer.InstallDir}";
            status.Text = mode == Mode.Install
                ? "Find it in the Start menu. To uninstall it later, use Settings > Apps > Installed apps."
                : removeData ? "Hymns and your library were removed from this PC." : "Your library is still on this PC, ready if you install Hymns again.";
            option.Visible = mode == Mode.Install;
            option.Enabled = true;
            option.Checked = launch;
            primary.Text = mode == Mode.Install && launch ? "Open Hymns" : "Close";
            option.CheckedChanged += (_, _) => primary.Text = option.Checked ? "Open Hymns" : "Close";
            primary.Enabled = true;
            secondary.Visible = false;
            primary.Focus();
        }
        catch (OperationCanceledException) { Close(); }
        catch (Exception ex)
        {
            title.Text = mode == Mode.Install ? "Hymns wasn't installed" : "Hymns wasn't fully uninstalled";
            status.ForeColor = dark ? Color.FromArgb(0xFF, 0x99, 0xA4) : Color.FromArgb(0xC4, 0x2B, 0x1C);
            status.Text = ex.Message;
            progress.Visible = false;
            primary.Text = "Close";
            finished = true;
            option.Checked = false;
            primary.Enabled = true;
            secondary.Visible = false;
        }
        finally { busy = false; }
    }

    static void Launch()
    {
        try { Process.Start(new ProcessStartInfo(Installer.AppExe) { WorkingDirectory = Installer.InstallDir, UseShellExecute = true }); } catch { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy)
        {
            if (mode == Mode.Uninstall) { e.Cancel = true; return; }
            cts.Cancel();
        }
        base.OnFormClosing(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = dark ? 1 : 0;
        try { DwmSetWindowAttribute(Handle, 20, ref on, 4); } catch { }   // dark title bar
    }

    // ------------------------------------------------------------------ look
    void Style(Button b, bool isPrimary)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = isPrimary ? 0 : 1;
        b.FlatAppearance.BorderColor = dark ? Color.FromArgb(0x55, 0x55, 0x55) : Color.FromArgb(0xC8, 0xC8, 0xC8);
        b.BackColor = isPrimary ? accent : buttonBack;
        b.ForeColor = isPrimary ? accentText : text;
        b.FlatAppearance.MouseOverBackColor = isPrimary ? ControlPaint.Light(accent, 0.15f) : (dark ? Color.FromArgb(0x38, 0x38, 0x38) : Color.FromArgb(0xF0, 0xF0, 0xF0));
        b.Cursor = Cursors.Hand;
        b.UseVisualStyleBackColor = false;
        b.AccessibleRole = AccessibleRole.PushButton;   // flat buttons otherwise read as plain panes to screen readers
        b.EnabledChanged += (_, _) =>
        {
            b.BackColor = !b.Enabled ? (dark ? Color.FromArgb(0x3A, 0x3A, 0x3A) : Color.FromArgb(0xE0, 0xE0, 0xE0)) : isPrimary ? accent : buttonBack;
            b.ForeColor = !b.Enabled ? subtle : isPrimary ? accentText : text;
        };
    }

    static Image LoadLogo()
    {
        try { using var s = typeof(SetupForm).Assembly.GetManifestResourceStream("logo.png"); return s == null ? null : Image.FromStream(new MemoryStream(ReadAll(s))); }
        catch { return null; }
    }

    static byte[] ReadAll(Stream s) { using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }

    static bool IsDarkMode()
    {
        try { return Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")?.GetValue("AppsUseLightTheme") is int v && v == 0; }
        catch { return false; }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>A thin progress line in the accent color, like Windows' installer.</summary>
    sealed class ProgressLine : Control
    {
        double value;
        public Color Fill { get; set; }
        public Color Track { get; set; }
        public double Value { get => value; set { this.value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        public ProgressLine() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            using var t = new SolidBrush(Track);
            using var f = new SolidBrush(Fill);
            e.Graphics.FillRectangle(t, ClientRectangle);
            e.Graphics.FillRectangle(f, 0, 0, (int)(Width * value), Height);
        }
    }
}
