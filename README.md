# Open Sacred Music

A personal Windows app for finding, displaying, practicing, playing, presenting and sharing the hymns and other
music of The Church of Jesus Christ of Latter-day Saints, along with your own sheet music. It was made to replace
the Church's retired Sacred Music app, and runs on x86, x64 and ARM64 PCs.

> Open Sacred Music is a personal, noncommercial app. It isn't made, sponsored or endorsed by The Church of Jesus
> Christ of Latter-day Saints. Songs, words and recordings come from the Church's music library and are
> for noncommercial church and home use; copyright notices shown with a song stay on every copy.

## What it does

**Library**
- *Hymns* (1985, 341 songs), *Hymns—For Home and Church* (90) and the *Children's Songbook* (268) are
  bundled with the app, so they work offline. *Check for new songs* adds newly released hymns, which are
  downloaded the first time you open them.
- In another language, the first start adds the three books in the app's language from the Church's music
  library and downloads their music and words in the background, so they work offline too. A book you
  remove stays removed.
- Search by number, title, first line, any line of any verse, topic, author, composer or scripture.
  Words in Chinese, Japanese, Thai, Lao, Khmer and Burmese are found anywhere in a line.
- Type a number and press Enter to open that song, from the library or while viewing a song.
- Favorites, recently opened songs, ratings, notes and your own tags.
- **Church music**: add more of the Church's music library as optional downloads. That includes the
  other collections (youth albums, Simplified Hymns, Music for Children, choir, instrumental, General
  Conference and more) and the hymnbooks and songs in every language the Church publishes them in. The
  app checks which collections exist in the language you choose. An added collection brings its song
  list, and each song downloads when first opened, or all at once from Settings › Offline. Recording-only
  albums play from their recordings. *Remove* takes an added collection away again, but the built-in
  books always stay.
- Descants show under the music as in the Church's apps. Their words and other notes (alternate words,
  how to sing it) appear below the song.
- **My music**: add MusicXML (`.mxl`, `.musicxml`), PDF, MIDI or MP3 files by dragging them in, with
  *Add music*, by opening them from File Explorer, or by watching a folder.

**Display**
- Music that reflows to fit the window (the Size control changes the notation, and lines hold more or fewer measures), words only, or the printed page (PDF). An **Original** button returns to the key, tempo, verses and parts as written.
- Choose verses; the music shows only those words.
- Fit to the screen, or set the size (Ctrl + mouse wheel). Large print. White, sepia or dark paper.
- Change the key to any of the 12 keys (accidentals and chord symbols respelled), up or down an octave.
- Melody and words only, show only some parts (women, men, or one voice), or highlight soprano, alto, tenor or bass.
- **Print** or save as PDF exactly what you've set up (key, verses, parts) at any size, or fit on one page,
  on Letter or A4 paper.
- Write on the music with a pen (or mouse); marks are kept for each song and layout.
- **Presenter**: a second window, full screen on a projector or TV, showing words (or music). The main
  window steps through verses and songs; B blacks the screen.

**Playback and practice**
- **Start anywhere**: click a measure to play from there (in full-hymn mode it carries on through the remaining verses), or choose an earlier or later verse in the *Start at* menu.
- Plays like an accompanist: fermatas are held, and the last verse slows gently at the end.
- **Save the accompaniment as audio** (WAV) to play on any phone or speaker when no one can play and no computer is available.
- The screen stays on while music plays or the presenter is open.
- **Practice tracks**: save audio with one part (soprano, alto, tenor or bass) loud in the middle and the others soft to the sides.
- **Media keys and remotes**: play/pause, next and previous from keyboards, headsets, Bluetooth remotes, the Windows media overlay and lock screen (with the song's name and, for recordings, a progress bar), and the buttons in the app's taskbar preview. Next and previous move through the list being played; in a setlist, to its next song, opened and ready; otherwise through the song's book, and while a song or its recording plays, the next one plays on the same way. Page-turner pedals (Page Up/Down or arrows) step through verses, then on to the next song in a setlist.
- **Full hymn** (on by default): Play accompanies a congregation from start to finish: the introduction marked in the hymnbook, then the hymn once for every verse (or the verses you chose), with a breath between. The play bar shows *Introduction* / *Verse 2 of 4*, and the presenter turns to each verse as it begins.
- Plays from the music with sampled instruments and a moving cursor: pipe organ, grand piano, choir,
  string, brass and woodwind quartets, flute or violin with piano, guitar, banjo and fiddle, harp,
  bells and more (16 ensembles), or choose any of about 50 instruments for each part, with
  adjustable hall reverb.
- Plays the introduction marked in the hymnbook.
- Tempo, count-in, metronome, repeat (the whole song or chosen measures).
- Mute or solo soprano, alto, tenor or bass to practice one part.
- Plays the Church's recorded accompaniment or vocal track when one exists, at any tempo (pitch kept), with a seek bar: drag or click to any point, or go back or forward 10 seconds.
- Plays an MP3 or MIDI file you attach to a song.

**Setlists**
- Plan a meeting: opening, sacrament, intermediate, rest and closing hymns (or any label), with verses
  and notes. Drag to reorder.
- Present a setlist in order; Ctrl + ← / → moves between its songs. When a hymn ends, the next song is opened and ready.
- **Play as prelude**: every song in a setlist once through, softly, one after another, until you stop.
- **Play all / Shuffle**: play a book, favorites, recent songs, My music, search results or a setlist one song after another, as a music player does. Each song opens as it plays; next and previous (a few seconds in, previous starts the song again), shuffle, repeat the list or one song, and an *Up next* list to jump to any song. A setlist plays each song with the verses chosen for it there.
- **Introduction and verses**: *With introduction*, in the *Start at* menu beside *Full hymn*, chooses whether the hymnbook's introduction is played first, remembered for each song (the default is in Settings). The verse buttons choose the verses shown and played: in the music, the words, on the presenter and in the full hymn.
- Print a program, save it as PDF, share or copy it. Export and import setlist files (`.hymnset`).

**Offline (for weak or no Internet)**
- Every bundled song's music, words and printed page, and all the instruments, are always on the PC.
- **Download all for offline** (Library, or Settings › Offline) gets the Church's recordings for all three books, one book, your favorites or a setlist, with a size estimate first. It downloads up to 8 files at once, each large file in 3 parts at once, shows speed and time left, runs in the background, can be stopped, and continues where it left off. Choose music and words, accompaniment recordings and recordings with voices separately; *Remove downloads* frees the space again (songs built into the app are never removed). A setlist's **…** menu has *Download for offline* for just its songs.

**App language**
- The app's menus, buttons and messages come in other languages (Settings › Appearance › *App
  language*). The default follows Windows. These translations are machine-made and marked as such in the
  app. Right-to-left languages mirror the app, but the music still reads left to right.
- For translators: `tools/Extract-Strings.ps1` collects every English string into `tools/l10n/english.json`.
  The translations are in `src/Hymns.App/Strings/<language code>.json`, and `tools/l10n/TRANSLATING.md`
  has the rules. Run `Extract-Strings.ps1 -Check` to validate them, or `-Pseudo` to find text that isn't
  translated.

**Sharing and output**
- Share a picture of the song or a link to it with the Windows share sheet; copy a picture, the words
  or a citation (“I Am a Child of God,” *Hymns*, no. 301). Save a PNG or PDF, or print.
- Credits and copyright lines are included on every picture, print and PDF.
- Back up and restore your whole library (`.zip`). Keep the library in a OneDrive folder to share it
  between your PCs.

## Keyboard shortcuts

| Keys | Action |
|---|---|
| Number, then Enter | Open that song |
| ← → or Page Up / Page Down | Previous or next verse |
| A or Home | All verses |
| M / W | Music / words |
| F | Fit to the screen |
| Ctrl + = / Ctrl + − / Ctrl + 0 | Bigger, smaller, actual size |
| Ctrl + ↑ / Ctrl + ↓ | Key up or down a semitone |
| Space | Play or pause |
| I | Play the introduction |
| L | Repeat on or off |
| P | Pen on or off (Ctrl + Z undoes a mark) |
| F5 | Present on a second screen |
| B | Black screen while presenting |
| Ctrl + ← / Ctrl + → | Previous or next song: in the list being played or the setlist, else in the book |
| Ctrl + P / Ctrl + S | Print / save as PDF |
| Ctrl + Shift + C | Copy a picture of the song |
| Ctrl + E | Search |
| F11 | Full screen |
| Alt + ← | Back |

## Installing

**The simple way: `Open-Sacred-Music-Setup.exe`.** One file for every Windows 10 and 11 PC (x64, ARM64 and x86).
Double-click it and select **Install**. It installs Open Sacred Music as an MSIX app, like a Microsoft Store app:
it's in Start, and uninstalls from Start (right-click › **Uninstall**) or **Settings › Apps**. The first
time on a PC, Windows asks for administrator permission once, so Setup can add the app's signing
certificate (`HymnsSigning.cer`) to the PC's Trusted People; after that, installs and updates need no
permission. Running a newer Setup updates the app and keeps favorites, setlists, notes and settings
(a library from an earlier non-MSIX install is brought over). Because Setup itself isn't signed by a
public authority, Windows may show "Windows protected your PC" the first time a downloaded copy runs:
select **More info › Run anyway**. `Open-Sacred-Music-Setup.exe /quiet` installs without a window.

Keep the certificate's private key (`.pfx`) safe and out of the repository: any PC that trusts the
certificate trusts packages signed with it.

The publish folder also has the bundle on its own for PCs that already trust the certificate
(double-click `Hymns.msixbundle`), and `Install-Hymns.ps1`, which installs through `Hymns.appinstaller`
so a copy on OneDrive or a network share checks that folder for updates each time the app starts.

## Building

Requirements: Windows 10 19041 or later, the .NET 10 SDK and the Windows SDK (Visual Studio Build
Tools, or the SDK on its own).

```powershell
dotnet test --project tests\Hymns.Tests\Hymns.Tests.csproj   # unit tests
.\build-setup.ps1                                             # signed bundle + Open-Sacred-Music-Setup.exe in artifacts\publish
.\build.ps1                                                   # signed MSIX bundle only
.\build.ps1 -Version 2.1.0.0 -PublishDir "$env:OneDrive\Apps\Hymns"
```

For quick development runs without installing:

```powershell
dotnet build src\Hymns.App\Hymns.App.csproj -p:Platform=ARM64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -p:EnableMsixTooling=false -o artifacts\dev-arm64
artifacts\dev-arm64\Hymns.exe
```

GitHub Actions (`.github/workflows/build.yml`) runs the tests and builds the bundle on every push. Add
the repository secrets `HYMNS_SIGNING_PFX` (the signing certificate as base64) and
`HYMNS_SIGNING_PASSWORD` to sign it; pushing a tag such as `v2.1.0` creates a release.

## How it's built

| Part | What it does |
|---|---|
| `src/Hymns.Core` | MusicXML reading, transposition, verse filtering, melody-only and part focus; playback analysis (repeats and numbered endings, D.C., D.S., Fine and Coda, verses written out through the form, ties, SATB parts, meter and tempo changes, the hymnbook's introduction marks); MIDI reading; the SQLite library with FTS5 search; setlists, import, backup; the Church music library client. |
| `src/Hymns.App` | WinUI 3 app (Windows App SDK 2.7, .NET 10, MVVM with CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting). Native XAML for all controls. |
| `src/Hymns.App/Web` | The score viewer inside WebView2: OpenSheetMusicDisplay draws the music; Web Audio plays it; pen marks; picture export. The app owns all data and sends the viewer what to draw. |
| `src/Hymns.App/Seed` | Bundled songs: `catalog.json` plus each song's words (`.json`), music (`.mxl`) and printed page (`.pdf`). |
| `tests/Hymns.Tests` | xUnit tests for parsing, transposition, verse filtering, part analysis, search, setlists and backup. |
| `tools/` | `Build-Seed.ps1` (rebuilds the bundled songs), `Make-Icons.ps1` (draws the icons), UI test helpers. |

### Design

The look follows the Church's web design language as practiced on churchofjesuschrist.org, expressed
with native Windows controls: accent blue `#006184` (light) / `#49CCE6` (dark), text `#212225`, square
2-pixel corners, 1-pixel `#E0E2E2` dividers, a formal serif (Georgia) for titles and words, sentence-case
labels, and the Church's citation style for hymns. The app uses no Church symbol, logotype or name mark.

### Licenses

OpenSheetMusicDisplay is used under the BSD 3-Clause License (`src/Hymns.App/Web/lib/OSMD-LICENSE.txt`).
The GeneralUser GS sound bank by S. Christian Collins is used under the GeneralUser GS License v2.0
(`src/Hymns.App/Sounds/GeneralUser-GS-LICENSE.txt`); MeltySynth and NAudio are MIT-licensed.
