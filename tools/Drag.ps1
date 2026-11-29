<#
  Development helper: drags the mouse through points given as fractions of a window's area
  (for testing pen marks).   Drag.ps1 -Points "0.3,0.4 0.5,0.45 0.7,0.4" [-TitleLike "Hymns"]
#>
param([Parameter(Mandatory)][string]$Points, [string]$ProcessName = 'Hymns', [string]$TitleLike = 'Hymns')
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class M {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
}
"@
$pids = @(Get-Process -Name $ProcessName | % Id)
$script:hwnd = [IntPtr]::Zero
[M]::EnumWindows({ param($h, $l) $p = 0; [void][M]::GetWindowThreadProcessId($h, [ref]$p)
  if ($pids -contains $p -and [M]::IsWindowVisible($h)) { $sb = New-Object Text.StringBuilder 256; [void][M]::GetWindowText($h, $sb, 256); if ($sb.ToString() -like $TitleLike) { $script:hwnd = $h; return $false } }
  return $true }, [IntPtr]::Zero) | Out-Null
if ($script:hwnd -eq [IntPtr]::Zero) { throw 'window not found' }
[void][M]::SetForegroundWindow($script:hwnd)
# Windows may refuse SetForegroundWindow from a background process; UI Automation focus brings it forward.
try { Add-Type -AssemblyName UIAutomationClient; ([Windows.Automation.AutomationElement]::FromHandle($script:hwnd)).SetFocus() } catch { }
Start-Sleep -Milliseconds 400
$r = New-Object M+RECT; [void][M]::GetWindowRect($script:hwnd, [ref]$r)
$pts = $Points.Split(' ') | % { $xy = $_.Split(','); [int]($r.L + [double]$xy[0] * ($r.R - $r.L)), [int]($r.T + [double]$xy[1] * ($r.B - $r.T)) }
$flat = @($pts)
[void][M]::SetCursorPos($flat[0], $flat[1]); Start-Sleep -Milliseconds 150
[M]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero)   # left down
for ($i = 2; $i -lt $flat.Count; $i += 2) {
  $x0 = $flat[$i - 2]; $y0 = $flat[$i - 1]; $x1 = $flat[$i]; $y1 = $flat[$i + 1]
  for ($s = 1; $s -le 12; $s++) { $x = $x0 + ($x1 - $x0) * $s / 12; $y = $y0 + ($y1 - $y0) * $s / 12; [M]::mouse_event(0x8001, [int]($x * 65535 / ([M]::GetSystemMetrics(0) - 1)), [int]($y * 65535 / ([M]::GetSystemMetrics(1) - 1)), 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 20 }  # real (absolute) mouse moves
}
[M]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)   # left up
"dragged through $($flat.Count / 2) points"
