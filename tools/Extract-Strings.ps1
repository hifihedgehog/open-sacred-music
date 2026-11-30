<#
.SYNOPSIS
  Collects every English string the app shows (L.T/L.F/L.P in C#, l:Tr.* in XAML, tr() in viewer.js,
  category titles in music-library.json) into tools/l10n/english.json: { "English": "where it's used" }.
  -Check also reports, for each Strings/xxx.json, the keys missing or stale and placeholder mismatches.
  -Pseudo writes Strings/pseudo.json (every string bracketed) to find words that aren't translated.
#>
param([switch]$Check, [switch]$Pseudo)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path $root 'src'
$strings = Join-Path $src 'Hymns.App\Strings'
$found = [ordered]@{}

function Add-Key([string]$key, [string]$where) {
  if ([string]::IsNullOrWhiteSpace($key)) { return }
  if ($found.Contains($key)) { if ($found[$key].Split(';').Count -lt 3) { $found[$key] += "; $where" } }
  else { $found[$key] = $where }
}
function Unescape-CSharp([string]$s) { [regex]::Replace($s, '\\(u[0-9a-fA-F]{4}|.)', { param($m) $c = $m.Groups[1].Value
  switch -CaseSensitive ($c) { 'n' { "`n" } 't' { "`t" } '"' { '"' } '\' { '\' } "'" { "'" } default { if ($c.StartsWith('u')) { [string][char][Convert]::ToInt32($c.Substring(1), 16) } else { $c } } } }) }

$lit = '"((?:[^"\\]|\\.)*)"'
Get-ChildItem $src -Recurse -Include *.cs | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } | ForEach-Object {
  $rel = $_.FullName.Substring($src.Length + 1)
  $lines = Get-Content $_.FullName -Encoding utf8
  for ($i = 0; $i -lt $lines.Count; $i++) {
    foreach ($m in [regex]::Matches($lines[$i], "\bL\.(?:T|F)\(\s*$lit")) { Add-Key (Unescape-CSharp $m.Groups[1].Value) "${rel}:$($i+1)" }
    foreach ($m in [regex]::Matches($lines[$i], "\bL\.P\([^`"]*?,\s*$lit")) { Add-Key (Unescape-CSharp $m.Groups[1].Value) "${rel}:$($i+1)" }
  }
}
Get-ChildItem (Join-Path $src 'Hymns.App') -Recurse -Include *.xaml | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } | ForEach-Object {
  $rel = $_.FullName.Substring($src.Length + 1)
  $lines = Get-Content $_.FullName -Encoding utf8
  for ($i = 0; $i -lt $lines.Count; $i++) {
    foreach ($m in [regex]::Matches($lines[$i], 'l:Tr\.\w+="([^"]*)"')) { Add-Key ([System.Net.WebUtility]::HtmlDecode($m.Groups[1].Value)) "${rel}:$($i+1)" }
  }
}
$js = Join-Path $src 'Hymns.App\Web\viewer.js'
$lines = Get-Content $js -Encoding utf8
for ($i = 0; $i -lt $lines.Count; $i++) {
  foreach ($m in [regex]::Matches($lines[$i], "\btr\(\s*$lit")) { Add-Key (Unescape-CSharp $m.Groups[1].Value) "Hymns.App\Web\viewer.js:$($i+1)" }
}
$lib = Get-Content (Join-Path $src 'Hymns.App\Seed\music-library.json') -Raw -Encoding utf8 | ConvertFrom-Json
foreach ($c in $lib.categories) { Add-Key $c.title 'music-library.json: category' }

$sorted = [ordered]@{}
foreach ($k in ($found.Keys | Sort-Object { $_.ToLowerInvariant() })) { $sorted[$k] = $found[$k] }
$outDir = Join-Path $PSScriptRoot 'l10n'
New-Item -ItemType Directory -Force $outDir | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $outDir 'english.json'), ($sorted | ConvertTo-Json -Depth 3), $utf8)
Write-Host "$($sorted.Count) strings → tools\l10n\english.json"

function Holes([string]$s) { ([regex]::Matches($s, '\{\d+(?::[^}]*)?\}') | ForEach-Object Value | Sort-Object -Unique) -join ',' }

if ($Pseudo) {
  $p = [ordered]@{ '@culture' = 'en'; '@name' = 'Pseudo'; '@machine' = $true }
  foreach ($k in $sorted.Keys) {
    $v = ($k.Split('|') | ForEach-Object { "⟦$_⟧" }) -join '|'
    $p[$k] = $v
  }
  New-Item -ItemType Directory -Force $strings | Out-Null
  [IO.File]::WriteAllText((Join-Path $strings 'pseudo.json'), ($p | ConvertTo-Json -Depth 3), $utf8)
  Write-Host "Wrote Strings\pseudo.json"
}

if ($Check) {
  $bad = 0
  Get-ChildItem $strings -Filter *.json | Where-Object { $_.BaseName -ne 'pseudo' } | ForEach-Object {
    $t = Get-Content $_.FullName -Raw -Encoding utf8 | ConvertFrom-Json
    $keys = @($t.PSObject.Properties | Where-Object { -not $_.Name.StartsWith('@') })
    $have = @{}; foreach ($p in $keys) { $have[$p.Name] = [string]$p.Value }
    $missing = @($sorted.Keys | Where-Object { -not $have.ContainsKey($_) -or [string]::IsNullOrWhiteSpace($have[$_]) })
    $stale = @($have.Keys | Where-Object { -not $sorted.Contains($_) })
    $holes = @($sorted.Keys | Where-Object { $have.ContainsKey($_) -and $have[$_] -and (Holes $_) -ne (Holes $have[$_]) })
    $plural = @($sorted.Keys | Where-Object { $_.Contains('|') -and $have.ContainsKey($_) -and -not $have[$_].Contains('|') -and $t.'@plural' -ne 'none' })
    $same = @($sorted.Keys | Where-Object { $have.ContainsKey($_) -and $have[$_] -eq $_ -and $_ -match '[a-z]{4} [a-z]{3}' })
    $line = "{0,-8} {1,4} missing  {2,3} stale  {3,3} placeholder  {4,3} plural  {5,3} untranslated" -f $_.BaseName, $missing.Count, $stale.Count, $holes.Count, $plural.Count, $same.Count
    if ($missing.Count -or $holes.Count -or $same.Count -gt 5) { $bad++ }
    Write-Host $line
    foreach ($h in $holes | Select-Object -First 3) { Write-Host "    placeholders differ: $h" }
  }
  if ($bad) { exit 1 }
}
