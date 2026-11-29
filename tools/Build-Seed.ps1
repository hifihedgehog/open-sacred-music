<#
  Builds src\Hymns.App\Seed: the songs bundled with the app.
    Seed\catalog.json            all collections and songs (number, title, section, people, topics, audio links)
    Seed\<collection>\<slug>.json  words, scriptures and credits
    Seed\<collection>\<slug>.mxl   MusicXML (compressed)
    Seed\<collection>\<slug>.pdf   the official letter-size sheet music

  -Staging is a folder laid out like the one the one-time download made:
    <Staging>\HymnSeed\<collection>\<slug>.json|.mxl
    <Staging>\HymnSeed\log_<collection>.csv              (maps titles/numbers to slugs)
    <Staging>\Sheet Music PDFs\<n> - <Book>\<num> - <title>.pdf
  The song lists (3 requests) are read from the Church music library for topics, people and audio links.
#>
param(
  [Parameter(Mandatory)] [string]$Staging,
  [string]$Out = (Join-Path $PSScriptRoot '..\src\Hymns.App\Seed')
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$api = 'https://www.churchofjesuschrist.org/media/music/api'
$books = @(
  @{ slug = 'hymns'; title = 'Hymns'; short = 'Hymns'; pdf = '1 - Hymns (1985)' },
  @{ slug = 'hymns-for-home-and-church'; title = "Hymns$([char]0x2014)For Home and Church"; short = 'Home and Church'; pdf = '2 - Hymns - For Home and Church' },
  @{ slug = 'childrens-songbook'; title = "Children$([char]0x2019)s Songbook"; short = 'Children'; pdf = '3 - Children''s Songbook' })

New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$tmp = Join-Path $env:TEMP 'hymns-seed-list.json'
$collections = @()

foreach ($b in $books) {
  $ident = [uri]::EscapeDataString(('{"lang":"eng","limit":500,"offset":0,"orderByKey":["bookSongPosition"],"bookQueryList":["' + $b.slug + '"]}'))
  & curl.exe -s -f -A 'Mozilla/5.0' --retry 3 --max-time 120 -o $tmp "$api`?type=songsFilteredList&lang=eng&identifier=$ident&batchSize=500"
  if ($LASTEXITCODE -ne 0) { throw "Couldn't read the $($b.slug) song list." }
  $list = ([System.IO.File]::ReadAllText($tmp, [System.Text.Encoding]::UTF8) | ConvertFrom-Json).data

  $src = Join-Path $Staging "HymnSeed\$($b.slug)"
  $dst = Join-Path $Out $b.slug
  New-Item -ItemType Directory -Force $dst | Out-Null
  $pdfDir = Join-Path $Staging "Sheet Music PDFs\$($b.pdf)"
  $songs = @()
  foreach ($s in $list) {
    $slug = $s.slug
    foreach ($ext in 'json', 'mxl') {
      $f = Join-Path $src "$slug.$ext"
      if (Test-Path $f) { & robocopy.exe $src $dst "$slug.$ext" /NFL /NDL /NJH /NJS /NP | Out-Null }
    }
    $num = "$($s.songNumber)"
    $pad = if ($num -match '^\d+$') { $num.PadLeft(3, '0') } else { $num }
    $safe = ($s.title -replace '[\\/:*?"<>|]', '' -replace '\s+', ' ').Trim()
    $pdf = Join-Path $pdfDir "$pad - $safe.pdf"
    $hasPdf = Test-Path $pdf
    if ($hasPdf) { Copy-Item -LiteralPath $pdf -Destination "\\?\$dst\$slug.pdf" -Force }
    $audio = [ordered]@{}
    foreach ($a in @($s.assets)) {
      if ($a.assetType -eq 'AUDIO_ACCOMPANIMENT') { $audio.accompaniment = $a.distributionUrl }
      elseif ($a.assetType -like 'AUDIO_VOCAL*') { $audio.vocal = $a.distributionUrl }
    }
    $songs += [pscustomobject][ordered]@{
      number    = $num
      title     = "$($s.title)"
      slug      = "$slug"
      section   = "$($s.bookSectionTitle)"
      authors   = @($s.authors | ForEach-Object { "$($_.personName)" } | Where-Object { $_ })
      composers = @($s.composers | ForEach-Object { "$($_.personName)" } | Where-Object { $_ })
      tags      = @($s.tags | Where-Object { $_ })
      hasMusic  = [bool](Test-Path (Join-Path $dst "$slug.mxl"))
      hasPdf    = $hasPdf
      hasWords  = [bool](Test-Path (Join-Path $dst "$slug.json"))
      audio     = [pscustomobject]$audio
    }
  }
  $collections += [pscustomobject][ordered]@{ slug = $b.slug; title = $b.title; short = $b.short; songs = $songs }
  "{0}: {1} songs, {2} with music, {3} with PDF" -f $b.slug, $songs.Count, @($songs | Where-Object hasMusic).Count, @($songs | Where-Object hasPdf).Count
}
$catalog = [pscustomobject][ordered]@{ version = (Get-Date -Format 'yyyyMMddHHmm'); collections = $collections }
[System.IO.File]::WriteAllText((Join-Path $Out 'catalog.json'), (ConvertTo-Json $catalog -Depth 8 -Compress), $utf8)
"catalog.json written to $Out"
