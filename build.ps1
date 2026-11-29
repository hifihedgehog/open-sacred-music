<#
.SYNOPSIS
  Builds Hymns.msixbundle (x86, x64, ARM64), signs it, and writes a publish folder with an
  App Installer file (automatic updates), the Windows App Runtime packages, the certificate and
  the install script.

.EXAMPLE
  .\build.ps1                                   # version from Package.appxmanifest, publish to .\artifacts\publish
  .\build.ps1 -Version 2.1.0.0 -PublishDir "$env:OneDrive\Apps\Hymns"
  .\build.ps1 -PfxPath cert.pfx -PfxPassword $pw  # sign with a .pfx (CI) instead of the certificate store

.NOTES
  Needs the .NET 10 SDK and the Windows SDK (signtool, makeappx). Signing uses the certificate
  with thumbprint $Thumbprint in CurrentUser\My unless -PfxPath is given; -NoSign skips signing.
#>
param(
  [string]$Version,
  [string]$PublishDir = (Join-Path $PSScriptRoot 'artifacts\publish'),
  [string]$PublishUri,                     # where the publish folder is reachable from other PCs (default: its file path)
  [string[]]$Platforms = @('x64', 'ARM64', 'x86'),
  [string]$Thumbprint = '9AC7438B34964CEBF9E312D8265F5837669FF4BA',
  [string]$PfxPath,
  [string]$PfxPassword,
  [switch]$NoSign
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$proj = Join-Path $root 'src\Hymns.App\Hymns.App.csproj'
$manifestPath = Join-Path $root 'src\Hymns.App\Package.appxmanifest'
$work = Join-Path $root 'artifacts\msix'

# ---- tools ----
$kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$hostArch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } elseif ([Environment]::Is64BitOperatingSystem) { 'x64' } else { 'x86' }
$sdkBin = Get-ChildItem $kits -Directory | Where-Object { $_.Name -match '^10\.' -and (Test-Path (Join-Path $_.FullName "$hostArch\makeappx.exe")) } | Sort-Object { [version]$_.Name } | Select-Object -Last 1
if (-not $sdkBin) { throw "Windows SDK tools (makeappx.exe) not found under $kits." }
$makeappx = Join-Path $sdkBin.FullName "$hostArch\makeappx.exe"
$signtool = Join-Path $sdkBin.FullName "$hostArch\signtool.exe"

function Sign([string]$file) {
  if ($NoSign) { return }
  $args = @('sign', '/fd', 'SHA256', '/q')
  if ($PfxPath) { $args += @('/f', $PfxPath); if ($PfxPassword) { $args += @('/p', $PfxPassword) } }
  else { $args += @('/sha1', $Thumbprint, '/s', 'My') }
  & $signtool @args $file
  if ($LASTEXITCODE -ne 0) { throw "Signing failed for $file" }
}

# ---- version ----
[xml]$manifest = Get-Content $manifestPath -Raw
if ($Version) {
  if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Version must look like 2.1.0.0' }
  $manifest.Package.Identity.Version = $Version
  $manifest.Save($manifestPath)
}
$Version = $manifest.Package.Identity.Version
$identity = $manifest.Package.Identity.Name
$publisher = $manifest.Package.Identity.Publisher
Write-Host "Building Hymns $Version for $($Platforms -join ', ')" -ForegroundColor Cyan

# ---- build one package per platform ----
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$packages = @()
foreach ($p in $Platforms) {
  $rid = "win-$($p.ToLowerInvariant())"
  Write-Host "  $p..."
  dotnet publish $proj -c Release -p:Platform=$p -p:RuntimeIdentifier=$rid -p:GenerateAppxPackageOnBuild=true `
    -p:AppxPackageDir="$work\$p\" -p:AppxSymbolPackageEnabled=false -nologo -v:minimal
  if ($LASTEXITCODE -ne 0) { throw "Build failed for $p" }
  $msix = Get-ChildItem "$work\$p" -Recurse -Filter '*.msix' | Where-Object { $_.Directory.Name -notmatch 'Dependencies|^(x86|x64|arm64|win32)$' } | Select-Object -First 1
  if (-not $msix) { throw "No package produced for $p" }
  $packages += $msix
}

# ---- bundle ----
$bundleDir = Join-Path $work 'bundle'
New-Item -ItemType Directory -Force $bundleDir | Out-Null
foreach ($m in $packages) { Copy-Item $m.FullName $bundleDir; Sign (Join-Path $bundleDir $m.Name) }
$bundle = Join-Path $work 'Hymns.msixbundle'
& $makeappx bundle /o /d $bundleDir /p $bundle /bv $Version | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makeappx bundle failed' }
Sign $bundle

# ---- publish folder ----
New-Item -ItemType Directory -Force $PublishDir | Out-Null
$PublishDir = (Resolve-Path $PublishDir).Path
Copy-Item $bundle (Join-Path $PublishDir 'Hymns.msixbundle') -Force
Copy-Item (Join-Path $root 'HymnsSigning.cer') $PublishDir -Force
Copy-Item (Join-Path $root 'Install-Hymns.ps1') $PublishDir -Force

# Windows App Runtime (framework) packages, one per processor.
$runtimeRoot = Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windowsappsdk.runtime" -Directory | Sort-Object { [version]($_.Name -replace '-.*$', '') } | Select-Object -Last 1
$deps = @()
foreach ($a in @(@('x64', 'win10-x64'), @('arm64', 'win10-arm64'), @('x86', 'win10-x86'))) {
  $src = Get-ChildItem (Join-Path $runtimeRoot.FullName "tools\MSIX\$($a[1])") -Filter 'Microsoft.WindowsAppRuntime.*.msix' |
    Where-Object { $_.Name -notmatch 'DDLM|Main|Singleton' } | Select-Object -First 1
  if (-not $src) { continue }
  $destDir = Join-Path $PublishDir "Dependencies\$($a[0])"
  New-Item -ItemType Directory -Force $destDir | Out-Null
  Copy-Item $src.FullName $destDir -Force
  # Read the framework's identity from its manifest.
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $zip = [IO.Compression.ZipFile]::OpenRead($src.FullName)
  try { [xml]$fm = (New-Object IO.StreamReader($zip.GetEntry('AppxManifest.xml').Open())).ReadToEnd() } finally { $zip.Dispose() }
  $deps += [pscustomobject]@{ Name = $fm.Package.Identity.Name; Publisher = $fm.Package.Identity.Publisher; Version = $fm.Package.Identity.Version; Arch = $a[0]; File = "Dependencies/$($a[0])/$($src.Name)" }
}

# App Installer file: installs the bundle and its runtime, and checks for updates at each start.
$base = if ($PublishUri) { $PublishUri.TrimEnd('/') + '/' } else { ([Uri]($PublishDir + '\')).AbsoluteUri }
$esc = [Security.SecurityElement]
$sb = New-Object Text.StringBuilder
[void]$sb.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
[void]$sb.AppendLine("<AppInstaller xmlns=""http://schemas.microsoft.com/appx/appinstaller/2021"" Version=""$Version"" Uri=""$($base)Hymns.appinstaller"">")
[void]$sb.AppendLine("  <MainBundle Name=""$identity"" Publisher=""$($esc::Escape($publisher))"" Version=""$Version"" Uri=""$($base)Hymns.msixbundle"" />")
[void]$sb.AppendLine('  <Dependencies>')
foreach ($d in $deps) { [void]$sb.AppendLine("    <Package Name=""$($d.Name)"" Publisher=""$($esc::Escape($d.Publisher))"" Version=""$($d.Version)"" ProcessorArchitecture=""$($d.Arch)"" Uri=""$base$($d.File)"" />") }
[void]$sb.AppendLine('  </Dependencies>')
[void]$sb.AppendLine('  <UpdateSettings>')
[void]$sb.AppendLine('    <OnLaunch HoursBetweenUpdateChecks="0" ShowPrompt="true" UpdateBlocksActivation="false" />')
[void]$sb.AppendLine('    <AutomaticBackgroundTask />')
[void]$sb.AppendLine('    <ForceUpdateFromAnyVersion>true</ForceUpdateFromAnyVersion>')
[void]$sb.AppendLine('  </UpdateSettings>')
[void]$sb.AppendLine('</AppInstaller>')
[IO.File]::WriteAllText((Join-Path $PublishDir 'Hymns.appinstaller'), $sb.ToString(), (New-Object Text.UTF8Encoding($false)))

$size = [math]::Round((Get-Item (Join-Path $PublishDir 'Hymns.msixbundle')).Length / 1MB, 1)
Write-Host "Done: $PublishDir\Hymns.msixbundle ($size MB), Hymns.appinstaller, Install-Hymns.ps1" -ForegroundColor Green
