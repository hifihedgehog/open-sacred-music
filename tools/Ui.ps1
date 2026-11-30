<#
  Development helper: drives the running app through Windows UI Automation (the same interface
  screen readers use), for smoke tests.
    Ui.ps1 -Action invoke -Name "1, The Morning Breaks"
    Ui.ps1 -Action list [-Filter "*Verse*"]
    Ui.ps1 -Action type -Name "Search songs" -Text "shadows flee"
    Ui.ps1 -Action keys -Text "{RIGHT}"
#>
param(
  [ValidateSet('invoke', 'list', 'type', 'keys', 'toggle', 'select', 'focus', 'expand')] [string]$Action = 'list',
  [string]$Name, [string]$AutomationId, [string]$Text, [string]$Filter = '*', [string]$Window = 'Hymns', [int]$Index = 0,
  # Only this process's window (e.g. a test copy, when an installed Hymns is open too).
  [int]$ProcessId = 0
)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$root = [Windows.Automation.AutomationElement]::RootElement
$cond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $Window)
if ($ProcessId -gt 0) {
  $cond = New-Object Windows.Automation.AndCondition($cond, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)))
}
$win = $null
for ($i = 0; $i -lt 40 -and -not $win; $i++) {
  $win = $root.FindFirst([Windows.Automation.TreeScope]::Children, $cond)
  if (-not $win) { Start-Sleep -Milliseconds 250 }
}
if (-not $win) { throw "Window '$Window' not found" }

# Walks the tree in order, skipping the inside of web views (their pages are huge and can stop FindAll).
function Get-All {
  $walker = [Windows.Automation.TreeWalker]::ControlViewWalker
  $out = New-Object System.Collections.Generic.List[object]
  $stack = New-Object System.Collections.Stack
  $stack.Push($win)
  while ($stack.Count -gt 0) {
    $e = $stack.Pop()
    if ($e -ne $win) { $out.Add($e) }
    try { if ($e.Current.ClassName -like 'Chrome_*' -or $e.Current.FrameworkId -eq 'Chrome') { continue } } catch { continue }
    $kids = New-Object System.Collections.Generic.List[object]
    try { $c = $walker.GetFirstChild($e); while ($c) { $kids.Add($c); $c = $walker.GetNextSibling($c) } } catch { }
    for ($k = $kids.Count - 1; $k -ge 0; $k--) { $stack.Push($kids[$k]) }
  }
  return $out
}

function Find-El {
  for ($i = 0; $i -lt 20; $i++) {
    $all = Get-All | Where-Object { if ($AutomationId) { $_.Current.AutomationId -eq $AutomationId } else { $_.Current.Name -eq $Name } }
    if (@($all).Count -gt $Index) { return @($all)[$Index] }
    Start-Sleep -Milliseconds 300
  }
  throw "Element not found: $Name$AutomationId"
}

switch ($Action) {
  'list' {
    $all = Get-All
    foreach ($e in $all) {
      $n = $e.Current.Name; $t = $e.Current.ControlType.ProgrammaticName -replace 'ControlType\.', ''
      if ($n -and $n -like $Filter) { "{0,-14} {1}" -f $t, $n }
    }
  }
  'invoke' {
    $e = Find-El
    $p = $null
    if ($e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke() }
    elseif ($e.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { $p.Select() }
    elseif ($e.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $p.Toggle() }
    else { $e.SetFocus(); [Windows.Forms.SendKeys]::SendWait('{ENTER}') }
    "invoked $($e.Current.Name)"
  }
  'toggle' { $e = Find-El; $p = $null; [void]$e.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$p); $p.Toggle(); "toggled $($e.Current.Name): $($p.Current.ToggleState)" }
  'select' { $e = Find-El; $p = $null; [void]$e.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p); $p.Select(); "selected $($e.Current.Name)" }
  'expand' { $e = Find-El; $p = $null; [void]$e.TryGetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$p); $p.Expand(); "expanded $($e.Current.Name)" }
  'focus' { $e = Find-El; $e.SetFocus(); "focused $($e.Current.Name)" }
  'type' {
    $e = Find-El
    $p = $null
    if (-not $e.TryGetCurrentPattern([Windows.Automation.ValuePattern]::Pattern, [ref]$p)) {
      # e.g. a search box: type into the text field inside it
      $edit = $e.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Edit)))
      if ($edit) { $e = $edit; [void]$e.TryGetCurrentPattern([Windows.Automation.ValuePattern]::Pattern, [ref]$p) }
    }
    $e.SetFocus()
    if ($p) { $p.SetValue($Text) } else { [Windows.Forms.SendKeys]::SendWait($Text) }
    "typed into $($e.Current.Name)"
  }
  'keys' { [Windows.Forms.SendKeys]::SendWait($Text); "sent $Text" }
}
