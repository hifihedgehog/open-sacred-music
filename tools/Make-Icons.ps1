<#
  Draws the app's icons and tiles into src\Hymns.App\Assets (run with Windows PowerShell 5.1).
  Original artwork: a white beamed-note glyph on the app's accent blue. No Church symbols or logotypes.
#>
param([string]$Out = (Join-Path $PSScriptRoot '..\src\Hymns.App\Assets'))
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$blue = [System.Drawing.ColorTranslator]::FromHtml('#006184')
$fontName = if ((New-Object System.Drawing.Text.InstalledFontCollection).Families.Name -contains 'Segoe Fluent Icons') { 'Segoe Fluent Icons' } else { 'Segoe MDL2 Assets' }
$glyph = [string][char]0xEC4F   # MusicNote

function New-Canvas([int]$w, [int]$h) {
  $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.InterpolationMode = 'HighQualityBicubic'
  return $bmp, $g
}

function Draw-Glyph($g, [float]$cx, [float]$cy, [float]$size, $color) {
  $font = New-Object System.Drawing.Font($fontName, $size, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
  $fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
  $brush = New-Object System.Drawing.SolidBrush $color
  $g.DrawString($glyph, $font, $brush, (New-Object System.Drawing.RectangleF(($cx - $size), ($cy - $size), (2 * $size), (2 * $size))), $fmt)
  $font.Dispose(); $brush.Dispose()
}

function Fill-Plate($g, [int]$x, [int]$y, [int]$w, [int]$h, [float]$radius) {
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $r = [Math]::Max(1, $radius * 2)
  $path.AddArc($x, $y, $r, $r, 180, 90); $path.AddArc($x + $w - $r, $y, $r, $r, 270, 90)
  $path.AddArc($x + $w - $r, $y + $h - $r, $r, $r, 0, 90); $path.AddArc($x, $y + $h - $r, $r, $r, 90, 90); $path.CloseFigure()
  $g.FillPath((New-Object System.Drawing.SolidBrush $blue), $path)
}

# App list / taskbar icon: a blue plate with the note (plated) and the bare note (unplated).
function Save-Square44([int]$px, [string]$name, [bool]$plated) {
  $bmp, $g = New-Canvas $px $px
  if ($plated) {
    $inset = [Math]::Round($px * 0.04)
    Fill-Plate $g $inset $inset ($px - 2 * $inset) ($px - 2 * $inset) ($px * 0.12)
    Draw-Glyph $g ($px / 2) ($px / 2 + $px * 0.02) ($px * 0.56) ([System.Drawing.Color]::White)
  } else {
    Draw-Glyph $g ($px / 2) ($px / 2 + $px * 0.02) ($px * 0.78) $blue
  }
  $bmp.Save((Join-Path $Out $name), [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
}

function Save-Tile([int]$w, [int]$h, [string]$name, [float]$glyphScale) {
  $bmp, $g = New-Canvas $w $h
  $g.Clear([System.Drawing.Color]::Transparent)
  Draw-Glyph $g ($w / 2) ($h / 2) ([Math]::Min($w, $h) * $glyphScale) ([System.Drawing.Color]::White)
  $bmp.Save((Join-Path $Out $name), [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
}

foreach ($s in @(@(100, 44), @(125, 55), @(150, 66), @(200, 88), @(400, 176))) { Save-Square44 $s[1] "Square44x44Logo.scale-$($s[0]).png" $true }
# Windows shows the "unplated" sizes in Start, the taskbar and search. They carry the same blue plate as
# the window icon, so the app looks the same everywhere (and a bare blue note would vanish on a dark taskbar).
foreach ($t in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
  Save-Square44 $t "Square44x44Logo.targetsize-$t.png" $true
  Save-Square44 $t "Square44x44Logo.altform-unplated_targetsize-$t.png" $true
  Save-Square44 $t "Square44x44Logo.altform-lightunplated_targetsize-$t.png" $true
}
foreach ($s in @(@(100, 1), @(200, 2), @(400, 4))) {
  Save-Tile (150 * $s[1]) (150 * $s[1]) "Square150x150Logo.scale-$($s[0]).png" 0.42
  Save-Tile (310 * $s[1]) (150 * $s[1]) "Wide310x150Logo.scale-$($s[0]).png" 0.42
  Save-Tile (71 * $s[1]) (71 * $s[1]) "SmallTile.scale-$($s[0]).png" 0.5
  Save-Tile (310 * $s[1]) (310 * $s[1]) "LargeTile.scale-$($s[0]).png" 0.36
  Save-Tile (620 * $s[1]) (300 * $s[1]) "SplashScreen.scale-$($s[0]).png" 0.3
  Save-Square44 (50 * $s[1]) "StoreLogo.scale-$($s[0]).png" $true
}

# Window icon (.ico with PNG images).
$sizes = 16, 24, 32, 48, 64, 256
$pngs = foreach ($s in $sizes) { $bmp, $g = New-Canvas $s $s; $inset = [Math]::Max(0, [Math]::Round($s * 0.04)); Fill-Plate $g $inset $inset ($s - 2 * $inset) ($s - 2 * $inset) ($s * 0.12); Draw-Glyph $g ($s / 2) ($s / 2 + $s * 0.02) ($s * 0.56) ([System.Drawing.Color]::White); $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose(); , $ms.ToArray() }
$ico = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ico
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
  $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0); $w.Write([UInt16]1); $w.Write([UInt16]32)
  $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset); $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
[IO.File]::WriteAllBytes((Join-Path $Out 'Hymns.ico'), $ico.ToArray())
"Icons written to $Out ($((Get-ChildItem $Out).Count) files, glyph font: $fontName)"
