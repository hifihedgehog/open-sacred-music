using System.Runtime.InteropServices;
using Hymns.Core.Text;

namespace Hymns.App.Services;

/// <summary>Previous, play/pause and next buttons in the window's taskbar preview (hover over the app in
/// the taskbar), as music players have. They do what the media keys do.</summary>
public sealed class TaskbarButtons : IDisposable
{
    const uint IdPrevious = 1, IdPlay = 2, IdNext = 3;
    const uint WM_COMMAND = 0x0111, THBN_CLICKED = 0x1800;
    const uint THB_ICON = 0x2, THB_TOOLTIP = 0x4, THB_FLAGS = 0x8;
    const uint THBF_ENABLED = 0, THBF_DISABLED = 0x1, THBF_HIDDEN = 0x8;

    readonly MediaKeys media;
    ITaskbarList3? taskbar;
    IntPtr hwnd;
    bool added;
    uint createdMessage;
    SubclassProc? proc;                 // kept alive while the window is subclassed
    IntPtr iconPrevious, iconPlay, iconPause, iconNext;
    bool visible, playing, hasPrevious, hasNext;

    public TaskbarButtons(MediaKeys media) => this.media = media;

    /// <summary>Attaches to the main window. Safe to call once the window has a taskbar button.</summary>
    public void Attach(IntPtr window)
    {
        if (hwnd != IntPtr.Zero) return;
        hwnd = window;
        try
        {
            createdMessage = RegisterWindowMessage("TaskbarButtonCreated");
            proc = WndProc;
            SetWindowSubclass(hwnd, proc, 0x48594D4E, IntPtr.Zero);
            taskbar = (ITaskbarList3)new TaskbarList();
            taskbar.HrInit();
            MakeIcons();
            AddButtons();
        }
        catch { taskbar = null; }   // the preview buttons are a nicety
    }

    /// <summary>Shows the buttons (when something can be played) and the play or pause state.</summary>
    public void Update(bool show, bool isPlaying, bool previous = true, bool next = true)
    {
        visible = show; playing = isPlaying; hasPrevious = previous; hasNext = next;
        UpdateButtons();
    }

    void AddButtons()
    {
        if (taskbar == null || added) return;
        added = taskbar.ThumbBarAddButtons(hwnd, 3, Buttons()) >= 0;
    }

    void UpdateButtons()
    {
        if (taskbar == null) return;
        if (!added) { AddButtons(); if (!added) return; }
        try { taskbar.ThumbBarUpdateButtons(hwnd, 3, Buttons()); } catch { }
    }

    THUMBBUTTON[] Buttons()
    {
        uint Flags(bool enabled) => !visible ? THBF_HIDDEN : enabled ? THBF_ENABLED : THBF_DISABLED;
        return
        [
            new() { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = IdPrevious, hIcon = iconPrevious, szTip = L.T("Previous song"), dwFlags = Flags(hasPrevious) },
            new() { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = IdPlay, hIcon = playing ? iconPause : iconPlay, szTip = playing ? L.T("Pause") : L.T("Play"), dwFlags = Flags(true) },
            new() { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = IdNext, hIcon = iconNext, szTip = L.T("Next song"), dwFlags = Flags(hasNext) },
        ];
    }

    IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
    {
        if (msg == createdMessage && createdMessage != 0)
        {
            // The taskbar button was just made, or Explorer restarted: the buttons go (back) on. If they're
            // already there, adding fails and they're simply updated.
            if (taskbar != null) added = taskbar.ThumbBarAddButtons(hwnd, 3, Buttons()) >= 0 || added;
            UpdateButtons();
        }
        else if (msg == WM_COMMAND && ((long)wParam >> 16 & 0xFFFF) == THBN_CLICKED)
        {
            switch ((uint)((long)wParam & 0xFFFF))
            {
                case IdPrevious: media.Press("previous"); break;
                case IdPlay: media.Press(playing ? "pause" : "play"); break;
                case IdNext: media.Press("next"); break;
            }
            return IntPtr.Zero;
        }
        return DefSubclassProc(h, msg, wParam, lParam);
    }

    // ---------------- icons, drawn at the taskbar's small-icon size in the taskbar's colors ----------------
    void MakeIcons()
    {
        int size = (int)GetSystemMetricsForDpi(49 /* SM_CXSMICON */, Math.Max(96u, GetDpiForWindow(hwnd)));
        bool light = TaskbarIsLight();
        iconPrevious = Icon(size, light, (x, y) => Bar(x, y, 0.20, 0.32) || Tri(1 - x, y));
        iconPlay = Icon(size, light, (x, y) => InTriangle(x, y, (0.28, 0.16), (0.28, 0.84), (0.84, 0.5)));
        iconPause = Icon(size, light, (x, y) => Bar(x, y, 0.24, 0.42) || Bar(x, y, 0.58, 0.76));
        iconNext = Icon(size, light, (x, y) => Bar(x, y, 0.68, 0.80) || Tri(x, y));

        static bool Bar(double x, double y, double x0, double x1) => x >= x0 && x <= x1 && y >= 0.2 && y <= 0.8;
        static bool Tri(double x, double y) => InTriangle(x, y, (0.2, 0.2), (0.2, 0.8), (0.66, 0.5));
    }

    static bool InTriangle(double x, double y, (double x, double y) a, (double x, double y) b, (double x, double y) c)
    {
        double Side((double x, double y) p, (double x, double y) q) => (q.x - p.x) * (y - p.y) - (q.y - p.y) * (x - p.x);
        double d1 = Side(a, b), d2 = Side(b, c), d3 = Side(c, a);
        return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
    }

    static bool TaskbarIsLight()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }

    /// <summary>A glyph as a 32-bit icon, smoothed by sampling each pixel 4×4 times.</summary>
    static IntPtr Icon(int size, bool light, Func<double, double, bool> inside)
    {
        var pixels = new int[size * size];
        uint rgb = light ? 0x1F1F1Fu : 0xFFFFFFu;
        for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                int hits = 0;
                for (int sy = 0; sy < 4; sy++)
                    for (int sx = 0; sx < 4; sx++)
                        if (inside((px + (sx + 0.5) / 4) / size, (py + (sy + 0.5) / 4) / size)) hits++;
                uint alpha = (uint)(hits * 255 / 16);
                pixels[py * size + px] = (int)(alpha << 24 | (alpha == 0 ? 0 : rgb));
            }
        var bmi = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = size, biHeight = -size, biPlanes = 1, biBitCount = 32 };
        IntPtr color = CreateDIBSection(IntPtr.Zero, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        if (color == IntPtr.Zero) return IntPtr.Zero;
        Marshal.Copy(pixels, 0, bits, pixels.Length);
        IntPtr mask = CreateBitmap(size, size, 1, 1, IntPtr.Zero);
        var info = new ICONINFO { fIcon = true, hbmColor = color, hbmMask = mask };
        IntPtr icon = CreateIconIndirect(ref info);
        DeleteObject(color); DeleteObject(mask);
        return icon;
    }

    public void Dispose()
    {
        foreach (var i in new[] { iconPrevious, iconPlay, iconPause, iconNext }) if (i != IntPtr.Zero) DestroyIcon(i);
        if (proc != null && hwnd != IntPtr.Zero) RemoveWindowSubclass(hwnd, proc, 0x48594D4E);
    }

    // ---------------- Windows ----------------
    delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data);

    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, nuint id, IntPtr data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref ICONINFO info);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr CreateBitmap(int w, int h, uint planes, uint bits, IntPtr data);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    [StructLayout(LayoutKind.Sequential)]
    struct ICONINFO { [MarshalAs(UnmanagedType.Bool)] public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct THUMBBUTTON
    {
        public uint dwMask, iId, iBitmap;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szTip;
        public uint dwFlags;
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
    class TaskbarList { }

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, int flags);
        void RegisterTab(IntPtr tab, IntPtr main);
        void UnregisterTab(IntPtr tab);
        void SetTabOrder(IntPtr tab, IntPtr before);
        void SetTabActive(IntPtr tab, IntPtr main, uint reserved);
        [PreserveSig] int ThumbBarAddButtons(IntPtr hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] THUMBBUTTON[] buttons);
        [PreserveSig] int ThumbBarUpdateButtons(IntPtr hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] THUMBBUTTON[] buttons);
        void ThumbBarSetImageList(IntPtr hwnd, IntPtr images);
        void SetOverlayIcon(IntPtr hwnd, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
        void SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string tip);
        void SetThumbnailClip(IntPtr hwnd, IntPtr clip);
    }
}
