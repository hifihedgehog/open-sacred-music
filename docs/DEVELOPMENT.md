# Development notes

## Status (2026-11-29)
Hymns 2 is built end to end on the stack the original handoff chose. `README.md` describes the
features, shortcuts, building and installing.

- **Stack:** WinUI 3 + Windows App SDK 2.7 + .NET 10. A single-project MSIX builds x86, x64 and
  ARM64 into one signed `Hymns.msixbundle` (`build.ps1`). The Windows App Runtime is a declared
  dependency, shipped beside the bundle and listed in `Hymns.appinstaller`, which also checks for
  updates on launch.
- **Architecture:**
  - `Hymns.Core` (net10.0) owns all data and music logic.
  - `Hymns.App` is native XAML with MVVM (CommunityToolkit.Mvvm) and dependency injection
    (Microsoft.Extensions.Hosting).
  - The score is drawn in WebView2 with OpenSheetMusicDisplay. C# sends the prepared MusicXML and
    playback data, and the page only draws, plays and takes pen marks (`ViewerHost` and
    `Web/viewer.js`).
- **Library:**
  - SQLite with FTS5 over number, title, first line, all verses, people, topics and scriptures.
  - The 699 songs of the three books are bundled (`Seed/`, rebuilt by `tools/Build-Seed.ps1`).
    689 have MusicXML; the other 10 are PDF only because the music library has no MXL for them.
  - New releases are added by *Check for new songs* and downloaded one at a time when first opened.
- **Roadmap items done:**
  - Foundation: NavigationView, Mica, light/dark/high contrast, window restore, SQLite, viewer port,
    import (drag and drop, picker, file association, watched folder).
  - Display: reflow, fit, verses, music/words/PDF, transpose (12 keys and octave), melody only,
    SATB focus, large print, remembered per-song settings, presenter with black screen, pen marks.
  - Playback: organ/piano synthesis with cursor, tempo, the hymnbook introduction (⌜ ⌝ marks),
    count-in, metronome, mute/solo SATB, loop of measures, Church MP3s, attached MP3/MIDI.
  - Organizing: favorites, recents, tags, ratings, notes, setlists with meeting roles, printable
    and shareable programs, full-text search with topic and person filters.
  - Sharing: share sheet (picture or link), copy picture, words or citation, PNG, PDF, print.
    Credits stay on output. Setlist files and library backups. OneDrive library location.
  - Quality: 46 unit tests; UI smoke tests through UI Automation (`tools/Ui.ps1`,
    `tools/Snap-Window.ps1`); accessible names on controls; CI in `.github/workflows/build.yml`.
- **Design:** follows the Church's Eden web design language: accent `#006184`/`#49CCE6`, 2px
  corners, serif for titles and words, sentence case, the Church's citation style. It uses no
  Church symbol or logotype.

## Known limits and ideas
- **Melody only** keeps the top part's staff. Passages where only the men sing the tune (e.g. Hymn 1,
  "The dawning of a brighter day") show rests there.
- **Pen marks** belong to a layout (view, verses, key, parts). While marks exist, line breaks are
  pinned so the marks stay on their notes.
- **Ink** is drawn in the web view with pointer events (pen, mouse). Windows Ink isn't available in
  WinUI 3.
- **Verovio** wasn't adopted; OpenSheetMusicDisplay handles the hymnal scores well.
- **Signing** uses the self-signed certificate. A real certificate (e.g. Azure Trusted Signing)
  would remove the one-time "trust the certificate" step.
- **Terms of use:** the Church's terms of use forbid automated copying of its site. The app only
  fetches a song list or one song when the user asks. The bundled seed was gathered once, so keep
  the app personal and noncommercial.
