using System;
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
    readonly Installer.Payload payload;
    readonly bool dark = IsDarkMode();
    readonly Color back, text, subtle, accent, accentText, buttonBack, track;

    readonly Label title = new(), details = new(), heading = new(), bullets = new(), status = new();
    readonly ProgressLine progress = new();
    readonly CheckBox option = new();
    readonly Button primary = new(), secondary = new();
    readonly CancellationTokenSource cts = new();
    bool busy, finished, closeWhenDone;

    static readonly Color Brand = Color.FromArgb(0x00, 0x61, 0x84);

    public SetupForm(Installer.Payload payload)
    {
        this.payload = payload;
        back = dark ? Color.FromArgb(0x20, 0x20, 0x20) : Color.FromArgb(0xF9, 0xF9, 0xF9);
        text = dark ? Color.White : Color.FromArgb(0x1A, 0x1A, 0x1A);
        subtle = dark ? Color.FromArgb(0xC8, 0xC8, 0xC8) : Color.FromArgb(0x5C, 0x5C, 0x5C);
        accent = dark ? Color.FromArgb(0x49, 0xCC, 0xE6) : Brand;
        accentText = dark ? Color.Black : Color.White;
        buttonBack = dark ? Color.FromArgb(0x2D, 0x2D, 0x2D) : Color.White;
        track = dark ? Color.FromArgb(0x45, 0x45, 0x45) : Color.FromArgb(0xD6, 0xD6, 0xD6);

        Text = "Open Sacred Music Setup";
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
        heading.SetBounds(38, 188, 620, 24);
        heading.ForeColor = subtle;
        bullets.SetBounds(38, 214, 630, 120);
        bullets.ForeColor = subtle;
        status.SetBounds(38, 214, 620, 50);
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
        ShowInstall();
        // Fonts are in points and already follow the display's DPI; scale the positions and sizes to match.
        float dpi;
        using (var g = CreateGraphics()) dpi = g.DpiX / 96f;
        if (dpi > 1.01f) Scale(new SizeF(dpi, dpi));
    }

    void ShowInstall()
    {
        var installed = Installer.InstalledVersion;
        var version = Installer.SetupVersion;
        bool trusted = false;
        try { trusted = Installer.CertificateTrusted(payload); } catch { }
        bool old = Installer.OldInstallPresent;
        int cmp = installed == null ? 1 : version.CompareTo(installed);
        title.Text = installed == null ? "Install " : cmp > 0 ? "Update " : cmp == 0 ? "Reinstall " : "Install an older version?";
        details.Text = $"Publisher: {Installer.PublisherName}\nVersion: {Installer.Display(version)}"
            + (installed != null && cmp != 0 ? $"  (installed: {Installer.Display(installed)})" : "")
            + "\nInstalls for: you";
        heading.Text = "What Setup does:";
        bullets.Text =
            (trusted ? "" : "• Asks once for administrator permission, to trust the app's signing certificate on this PC\n")
            + "• Installs Open Sacred Music like a Microsoft Store app: it's in Start, and uninstalls from Start or Settings\n"
            + "• Includes every song's music, words and printed page, so it works without Internet\n"
            + (old ? "• Replaces the earlier Hymns install and brings over your favorites, setlists and notes\n"
                : installed != null ? "• Keeps your favorites, setlists, notes and settings\n" : "");
        option.Text = "Open Open Sacred Music when it's ready";
        option.Checked = true;
        primary.Text = installed == null ? "Install" : cmp > 0 ? "Update" : cmp == 0 ? "Reinstall" : "Install";
        secondary.Text = "Cancel";
    }

    async void Primary_Click(object sender, EventArgs e)
    {
        if (finished)
        {
            if (option.Visible && option.Checked) { try { Installer.Launch(); } catch { } }
            Close();
            return;
        }
        if (busy) return;
        if (Installer.AppRunning &&
            MessageBox.Show(this, "Open Sacred Music is open. Setup will close it to continue (anything you were playing stops).",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;

        busy = true;
        bool launch = option.Checked;
        // While installing, only Cancel shows (like Windows' installer); greyed-out controls are hard to read.
        primary.Visible = false;
        option.Visible = false;
        heading.Visible = bullets.Visible = false;
        status.Visible = progress.Visible = true;
        void Report(string s, double f) => BeginInvoke(new Action(() =>
        {
            status.Text = f > 0 && f < 1 ? $"{s} {f:0%}" : s;
            progress.Value = f;   // -1: still working, no percentage
        }));
        try
        {
            await Task.Run(() => Installer.Install(payload, Report, cts.Token));
            finished = true;
            progress.Value = 1;
            title.Text = "Open Sacred Music is installed";
            details.Text = $"Publisher: {Installer.PublisherName}\nVersion: {Installer.Display(Installer.SetupVersion)}\nInstalls for: you";
            status.Text = "Find it in Start. To uninstall it, right-click it in Start and choose Uninstall.";
            option.Visible = true;
            option.Checked = launch;
            primary.Visible = true;
            primary.Text = launch ? "Open" : "Close";
            option.CheckedChanged += (_, _) => primary.Text = option.Checked ? "Open" : "Close";
            primary.Enabled = true;
            secondary.Visible = false;
            primary.Focus();
        }
        catch (OperationCanceledException) { closeWhenDone = true; }
        catch (Exception ex)
        {
            title.Text = "Open Sacred Music wasn't installed";
            status.ForeColor = dark ? Color.FromArgb(0xFF, 0x99, 0xA4) : Color.FromArgb(0xC4, 0x2B, 0x1C);
            status.Text = ex.Message;
            progress.Visible = false;
            option.Visible = false;
            primary.Text = "Close";
            finished = true;
            primary.Visible = true;
            primary.Enabled = true;
            secondary.Visible = false;
        }
        finally
        {
            busy = false;
            if (closeWhenDone) BeginInvoke(new Action(Close));
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Mid-install, Cancel stops the install and the window closes once it has stopped and tidied up.
        if (busy)
        {
            e.Cancel = true;
            closeWhenDone = true;
            cts.Cancel();
            secondary.Enabled = false;
            status.Text = "Cancelling…";
            return;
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
    /// <summary>A negative value shows a moving segment: still working, no percentage to show.</summary>
    sealed class ProgressLine : Control
    {
        double value;
        int phase;
        readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
        public Color Fill { get; set; }
        public Color Track { get; set; }
        public double Value
        {
            get => value;
            set
            {
                this.value = value < 0 ? -1 : Math.Min(1, value);
                timer.Enabled = this.value < 0;
                Invalidate();
            }
        }
        public ProgressLine()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            timer.Tick += (_, _) => { phase = (phase + Math.Max(2, Width / 120)) % (Width + Width / 3); Invalidate(); };
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            using var t = new SolidBrush(Track);
            using var f = new SolidBrush(Fill);
            e.Graphics.FillRectangle(t, ClientRectangle);
            if (value < 0) e.Graphics.FillRectangle(f, phase - Width / 3, 0, Width / 3, Height);
            else e.Graphics.FillRectangle(f, 0, 0, (int)(Width * value), Height);
        }
        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
    }
}
