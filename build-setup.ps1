<#
.SYNOPSIS
  Builds Hymns-Setup.exe: one file that installs Hymns on any Windows 10 or 11 PC (x64, ARM64 or x86)
  for the current user, with no certificate and no administrator permission.

.DESCRIPTION
  1. Publishes the app (not as an MSIX) for each processor, self-contained.
  2. Packs the files every processor shares (songs, sounds, web viewer) once, and each processor's own files.
  3. Appends that zip to Hymns-Setup.exe (a small .NET Framework program every Windows PC can run).

.EXAMPLE
  .\build-setup.ps1                        # version from Package.appxmanifest
  .\build-setup.ps1 -Version 2.6.0.0
#>
param(
  [string]$Version,
  [string]$OutDir = (Join-Path $PSScriptRoot 'artifacts\publish'),
  [string[]]$Platforms = @('x64', 'ARM64', 'x86')
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$proj = Join-Path $root 'src\Hymns.App\Hymns.App.csproj'
$setupProj = Join-Path $root 'src\Hymns.Setup\Hymns.Setup.csproj'
$work = Join-Path $root 'artifacts\setup'
if (-not $Version) { [xml]$m = Get-Content (Join-Path $root 'src\Hymns.App\Package.appxmanifest') -Raw; $Version = $m.Package.Identity.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Version must look like 2.6.0.0' }
Write-Host "Building Hymns-Setup.exe $Version for $($Platforms -join ', ')" -ForegroundColor Cyan

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$payload = Join-Path $work 'payload'
$shared = @('Seed', 'Sounds', 'Web')   # the same for every processor: packed once

foreach ($p in $Platforms) {
  $arch = $p.ToLowerInvariant()
  Write-Host "  $p..."
  $out = Join-Path $work "app-$arch"
  dotnet publish $proj -c Release -p:Platform=$p -r "win-$arch" --self-contained -p:WindowsPackageType=None `
    -p:WindowsAppSDKSelfContained=true -p:GenerateAppxPackageOnBuild=false `
    -p:Version=$Version -o $out -nologo -v:minimal
  if ($LASTEXITCODE -ne 0) { throw "Build failed for $p" }
  if (-not (Test-Path (Join-Path $payload 'common'))) {
    foreach ($s in $shared) { Copy-Item (Join-Path $out $s) (Join-Path $payload "common\$s") -Recurse }
  }
  foreach ($s in $shared) { Remove-Item (Join-Path $out $s) -Recurse -Force }
  Move-Item $out (Join-Path $payload $arch)
}

Write-Host '  Packing...'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $work 'payload.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($payload, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host '  Setup...'
dotnet build $setupProj -c Release -p:Version=$Version -nologo -v:minimal | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed' }
$stub = Join-Path $root 'src\Hymns.Setup\bin\Release\net48\Hymns-Setup.exe'

# Hymns-Setup.exe = [Setup][zip][zip length, 8 bytes][HYMNSPK1]
New-Item -ItemType Directory -Force $OutDir | Out-Null
$exe = Join-Path (Resolve-Path $OutDir).Path 'Hymns-Setup.exe'
$dst = [IO.File]::Create($exe)
try {
  foreach ($f in @($stub, $zip)) { $src = [IO.File]::OpenRead($f); try { $src.CopyTo($dst) } finally { $src.Dispose() } }
  $len = (Get-Item $zip).Length
  $dst.Write([BitConverter]::GetBytes([long]$len), 0, 8)
  $marker = [Text.Encoding]::ASCII.GetBytes('HYMNSPK1')
  $dst.Write($marker, 0, 8)
}
finally { $dst.Dispose() }

$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Done: $exe ($size MB)" -ForegroundColor Green
