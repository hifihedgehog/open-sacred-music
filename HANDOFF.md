# Hymns: handoff

## Goal
A personal music app for Windows (x86, x64, ARM64): the best way for one person to find, display,
practise, play, present and share hymns and other sheet music. It should feel as polished as a
first-party Windows app.

## Direction (best practice)
- **WinUI 3 + Windows App SDK + .NET 10**, packaged as MSIX, one project building x86/x64/ARM64.
  This is the same stack as the Church's Gospel Library for Windows (v7.1.1). UWP is in
  maintenance only, so don't build new work on it.
- **Native XAML for all the UI**: library, search, setlists, verse picker, settings, playback controls.
- **Music engraving in a WebView2 control** using a proven engine:
  - OpenSheetMusicDisplay (BSD-3) is in use now.
  - Verovio (LGPL) is worth evaluating for hymnal-quality output.
  - C# owns the data; the web view only draws. Use the message bridge pattern already in `HostBridge.cs`.
- **MVVM** with CommunityToolkit.Mvvm; dependency injection with Microsoft.Extensions.Hosting.
- **SQLite** (Microsoft.Data.Sqlite) with **FTS5** full-text search over titles, first lines and
  all verses.
- **CI**: GitHub Actions builds and signs the x86/x64/ARM64 MSIX on every push. The `gh` CLI on this
  PC is signed in as `hifihedgehog`, with `repo` and `workflow` scopes. Ask the user before creating
  repos or pushing.

## Distribution (decided: personal use)
- **Format:** one `Hymns.msixbundle` containing x86, x64 and ARM64; Windows installs the matching one.
- **Delivery:** the bundle plus a `Hymns.appinstaller` file, hosted on GitHub Releases or a OneDrive or
  network folder the user controls.
  - Installing: double-click the `.appinstaller` file.
  - Updates: `.appinstaller` checks on launch (e.g. `<OnLaunch HoursBetweenUpdateChecks="0"/>`).
  - Runtime: the Windows App SDK runtime is a declared dependency and installs automatically.
- **Signing:**
  - Now: the existing self-signed certificate (trusted once per PC in LocalMachine\TrustedPeople, needs admin).
  - Later, if needed: a real code-signing certificate such as Azure Trusted Signing.
  - Sign in CI.
- **Not chosen:**
  - Microsoft Store: public listing, plus copyright questions about Church content.
  - Unpackaged exe/zip: no clean install or uninstall, no auto-update, and a separate build per processor.

## Current code (starting point, UWP prototype)
Use this as reference and port it into the WinUI 3 project.
- `Hymns/web/`: the working viewer, tested in a browser preview.
  - `app.js`: library tabs and search, number + Enter to open a song, Music/Words views, verse
    chips (filters `<lyric number>` before render), size slider, Ctrl+wheel, Fit (searches for the
    largest zoom that fits), Light/Sepia/Dark themes, PNG export, MusicXML import.
  - `bridge.js`: host messaging plus a small .mxl (zip) reader.
  - `lib/opensheetmusicdisplay.min.js` (1.9.0).
  - `seed/hymns/`: bundled songs, `<slug>.json` (verses, scriptures, fullCreditsText) + `<slug>.mxl`.
    Currently Hymn 1 "the-morning-breaks" and Hymn 143 "let-the-holy-spirit-guide-shaw".
- `Hymns/HostBridge.cs`: commands catalog, song (cache, then seed, then download), shareFile,
  shareLink, copyImage, saveFile, savePdf.
  - The Church music API's song endpoint (`api?type=song&identifier=<slug>`) returns verses,
    credits, scriptures, and assets: MXL, MIDI, PDF, and MP3 accompaniment/vocal.
- `Hymns/*.xaml`, `Hymns.csproj`, `Package.appxmanifest`: UWP shell (never fully built). Replace with WinUI 3.
- `build.ps1`, `Install-Hymns.ps1`, `HymnsSigning.cer`: self-signed sideload setup.
  - Certificate CN=Hymns App Publisher, thumbprint 9AC7438B34964CEBF9E312D8265F5837669FF4BA,
    in CurrentUser\My.
- VS 2022 Build Tools with the UWP workload is installed. WinUI 3 also needs the
  "Windows application development" workload, or the .NET SDK + Windows App SDK packages.

## Feature roadmap

### 1. Foundation
- WinUI 3 project with NavigationView, Mica backdrop, light/dark/high-contrast, and window size and
  position restore.
- SQLite library: collections, songs, verses, credits, tags, plus file paths for .mxl, .pdf, .midi and .mp3.
- Port the viewer (WebView2 + OSMD) and the bridge.
- Import: MusicXML/.mxl, PDF (shown as pages, zoom only), MIDI, MP3. Drag and drop or a watched folder.

### 2. Display
- Reflow and resize, Fit to screen, verse selection, Music/Words views (already prototyped).
- **Transpose** by key or semitone (OSMD has a transposition calculator).
- **Part focus**: highlight or isolate Soprano/Alto/Tenor/Bass; option for melody + words only.
- Large-print mode; per-song remembered size, verses and key.
- **Presenter mode**: second window on another monitor or projector showing words (or music) full
  screen; control verses from the main window; black-screen toggle.
- Ink annotations with pen (Windows Ink canvas over the score), saved per song.

### 3. Playback and practice
- Play the song's MIDI with a moving cursor on the score (OSMD cursor).
- Tempo slider; play the introduction, count-in and metronome.
- **Part mixer**: mute/solo SATB for practising a single part.
- Loop a selected passage. Play the official MP3 accompaniment when present.
- Audio: Windows MIDI synth, or a bundled SoundFont (organ/piano) via NAudio or MeltySynth.

### 4. Organising
- Favourites, recently opened, tags, ratings, notes.
- **Setlists / meeting programs**: opening, sacrament, intermediate, closing hymns. Step through them
  in presenter mode. Print or share a program.
- Full-text search across all words; filter by topic, scripture, tune, author or composer.

### 5. Sharing and output
- Share a picture or link via the Windows share sheet; copy a picture; save PNG/PDF; print.
- Keep credits/copyright lines on every picture, print and PDF.
- Export/import setlists and personal library backups (zip).
- Optional OneDrive folder sync for library, setlists and annotations across the user's PCs.

### 6. Quality
- Unit tests for MusicXML parsing, lyric filtering and transposition; UI smoke tests.
- Accessibility pass: keyboard-only use, Narrator labels, contrast.
- Signed MSIX from GitHub Actions; App Installer file for auto-update (or the Microsoft Store).

## Next steps
1. Create the WinUI 3 solution (`Hymns.App`, `Hymns.Core` for data/parsing, `Hymns.Tests`)
   targeting x86/x64/ARM64.
2. Port the viewer and bridge; get Hymns 1 and 143 displaying.
3. Add the SQLite library and import; then presenter mode, transpose and MIDI playback.
4. Set up the GitHub repo and Actions build, after asking the user.
