<#
  Development helper: saves a screenshot of a process's main window (for checking the UI).
    Snap-Window.ps1 -ProcessName Hymns -Out shot.png [-WaitSeconds 20] [-TitleLike "*Presenter*"]
#>
param([string]$ProcessName = 'Hymns', [Parameter(Mandatory)][string]$Out, [int]$WaitSeconds = 20, [string]$TitleLike = '*', [int]$ProcessId = 0)
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int s);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
}
"@
$deadline = (Get-Date).AddSeconds($WaitSeconds)
$hwnd = [IntPtr]::Zero
while ((Get-Date) -lt $deadline -and $hwnd -eq [IntPtr]::Zero) {
  $pids = if ($ProcessId -gt 0) { @($ProcessId) } else { @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | % Id) }
  [W]::EnumWindows({ param($h, $l)
      $p = 0; [void][W]::GetWindowThreadProcessId($h, [ref]$p)
      if ($pids -contains $p -and [W]::IsWindowVisible($h)) {
        $sb = New-Object Text.StringBuilder 256; [void][W]::GetWindowText($h, $sb, 256)
        if ($sb.Length -gt 0 -and $sb.ToString() -like $TitleLike) { $script:hwnd = $h; return $false }
      }
      return $true }, [IntPtr]::Zero) | Out-Null
  if ($hwnd -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 500 }
}
if ($hwnd -eq [IntPtr]::Zero) { throw "No window found for $ProcessName" }
$r = New-Object W+RECT
[void][W]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
$w = $r.R - $r.L; $h = $r.B - $r.T
$bmp = New-Object Drawing.Bitmap $w, $h
$g = [Drawing.Graphics]::FromImage($bmp)
$dc = $g.GetHdc(); $ok = [W]::PrintWindow($hwnd, $dc, 2); $g.ReleaseHdc($dc)
$bmp.Save($Out, [Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
"saved $Out ($w x $h) printwindow=$ok"
