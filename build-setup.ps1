<#
.SYNOPSIS
  Builds Open-Sacred-Music-Setup.exe: one file that installs Open Sacred Music as an MSIX app on any Windows 10 or 11 PC
  (x64, ARM64 or x86). It trusts the app's signing certificate (administrator permission, once per PC),
  then installs the signed bundle with the Windows App Runtime it needs.

.EXAMPLE
  .\build-setup.ps1                     # builds the signed bundle (build.ps1), then Setup
  .\build-setup.ps1 -UseExistingBundle  # packs the bundle already in artifacts\publish
#>
param(
  [string]$Version,
  [string]$OutDir = (Join-Path $PSScriptRoot 'artifacts\publish'),
  [switch]$UseExistingBundle
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not $Version) { [xml]$m = Get-Content (Join-Path $root 'src\Hymns.App\Package.appxmanifest') -Raw; $Version = $m.Package.Identity.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Version must look like 2.6.0.0' }

if (-not $UseExistingBundle) { & (Join-Path $root 'build.ps1') -Version $Version -PublishDir $OutDir }
$publish = (Resolve-Path $OutDir).Path
foreach ($need in 'Hymns.msixbundle', 'HymnsSigning.cer', 'Dependencies') {
  if (-not (Test-Path (Join-Path $publish $need))) { throw "$need is missing from $publish (run build.ps1 first)." }
}
Write-Host "Building Open-Sacred-Music-Setup.exe $Version" -ForegroundColor Cyan

# The payload: the bundle, the certificate and each processor's Windows App Runtime. MSIX files are already
# compressed, so they're stored as they are. Paths use forward slashes.
$work = Join-Path $root 'artifacts\setup'
New-Item -ItemType Directory -Force $work | Out-Null
$zip = Join-Path $work 'payload.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$files = @(
  @{ src = Join-Path $publish 'Hymns.msixbundle'; name = 'Hymns.msixbundle' },
  @{ src = Join-Path $publish 'HymnsSigning.cer'; name = 'HymnsSigning.cer' }
)
foreach ($d in Get-ChildItem (Join-Path $publish 'Dependencies') -Recurse -File -Filter *.msix) {
  $files += @{ src = $d.FullName; name = "Dependencies/$($d.Directory.Name)/$($d.Name)" }
}
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
  foreach ($f in $files) {
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.src, $f.name, [IO.Compression.CompressionLevel]::NoCompression)
  }
}
finally { $archive.Dispose() }

& (Join-Path $root 'tools\Pack-Setup.ps1') -Version $Version | Out-Null
$exe = Join-Path $publish 'Open-Sacred-Music-Setup.exe'
Write-Host "Done: $exe ($([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB)" -ForegroundColor Green
