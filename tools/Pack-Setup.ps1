<#
  Development helper: rebuilds only Setup and reattaches the app already packed by build-setup.ps1
  (artifacts\setup\payload.zip), for quick changes to Setup's window.
#>
param([string]$Version = '2.6.0.0')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
dotnet build (Join-Path $root 'src\Hymns.Setup\Hymns.Setup.csproj') -c Release -p:Version=$Version -nologo -v:quiet | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed' }
$stub = Join-Path $root 'src\Hymns.Setup\bin\Release\net48\Open-Sacred-Music-Setup.exe'
$zip = Join-Path $root 'artifacts\setup\payload.zip'
$exe = Join-Path $root 'artifacts\publish\Open-Sacred-Music-Setup.exe'
$dst = [IO.File]::Create($exe)
try {
  foreach ($f in @($stub, $zip)) { $src = [IO.File]::OpenRead($f); try { $src.CopyTo($dst) } finally { $src.Dispose() } }
  $dst.Write([BitConverter]::GetBytes([long](Get-Item $zip).Length), 0, 8)
  $marker = [Text.Encoding]::ASCII.GetBytes('HYMNSPK1'); $dst.Write($marker, 0, 8)
}
finally { $dst.Dispose() }
"packed $exe"
