<#
  Installs (or updates) Hymns on this PC. Run it from the folder that holds Hymns.msixbundle:
    Right-click Install-Hymns.ps1 > Run with PowerShell
  The first time on a PC it asks for administrator permission once, to trust the app's
  signing certificate (HymnsSigning.cer). After that, Hymns updates itself from this folder.
#>
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$cer = Join-Path $here 'HymnsSigning.cer'

# 1) Trust the signing certificate (needs administrator; once per PC).
$thumb = (New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $cer).Thumbprint
if (-not (Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $thumb)) {
  Write-Host 'Hymns needs administrator permission once, to trust its signing certificate.'
  $cmd = "Import-Certificate -FilePath '$cer' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null"
  $p = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList "-NoProfile -Command $cmd"
  if ($p.ExitCode -ne 0 -or -not (Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $thumb)) {
    throw 'The certificate was not trusted, so Hymns cannot be installed.'
  }
}

# 2) Install through the App Installer file (adds automatic updates), or the bundle directly.
$appinstaller = Join-Path $here 'Hymns.appinstaller'
try {
  Add-AppxPackage -AppInstallerFile $appinstaller -ForceUpdateFromAnyVersion
}
catch {
  Write-Host "App Installer route failed ($($_.Exception.Message)); installing the bundle directly."
  $arch = switch ($env:PROCESSOR_ARCHITECTURE) { 'ARM64' { 'arm64' } 'AMD64' { 'x64' } default { 'x86' } }
  $deps = Get-ChildItem (Join-Path $here "Dependencies\$arch") -Filter *.msix -ErrorAction SilentlyContinue | ForEach-Object FullName
  Add-AppxPackage -Path (Join-Path $here 'Hymns.msixbundle') -DependencyPath $deps -ForceUpdateFromAnyVersion
}
Write-Host 'Hymns is installed. Find it in the Start menu.' -ForegroundColor Green
