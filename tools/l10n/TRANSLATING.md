# Translating Open Sacred Music's menus

Open Sacred Music is a Windows app for playing, showing and printing the hymns and songs of The Church of Jesus Christ of Latter-day Saints. Its users are members in wards and branches: music leaders, organists and pianists, choir directors, and families at home.

## Input
`tools/l10n/english.json` maps each English string (the key) to where it's used (`file:line`). That context helps you tell a button from a sentence, or a noun from a verb.

## Output
Write `src/Hymns.App/Strings/<code>.json` as UTF-8 JSON, one object:

```json
{
  "@culture": "es",            // the .NET culture name (BCP-47) closest to this language
  "@name": "Español",          // the language's own name for itself
  "@machine": true,
  "@plural": "one|other",      // the plural categories you used, in order; "none" if the language has none
  "Open": "Abrir",
  "{0} song|{0} songs": "{0} canción|{0} canciones",
  ...
}
```

**Every key in english.json must appear, exactly as written.** Copy keys character for character, including curly quotes “ ” ’, `…`, `·`, `—`, double spaces and the `'` apostrophes (that's just `'`).

## Rules
1. **Placeholders.** Keep `{0}`, `{1}`… (and formats like `{0:0.0}`, `{0:P0}`) exactly. Each must appear in your translation. Reorder them as the grammar needs.
2. **Plurals** (keys with `|`: "singular|plural"). Give one form per plural category of your language, joined by `|`, in this order:
   - Most languages: `one|other`.
   - French, Portuguese: `one|other`.
   - Russian, Ukrainian, Belarusian, Croatian, Serbian, Bosnian, Polish, Czech, Slovak, Lithuanian: `one|few|many`.
   - Latvian: `zero|one|other`.
   - Romanian: `one|few|other`.
   - Slovenian: `one|two|few|other`.
   - Arabic: `zero|one|two|few|many|other`.
   - No plural inflection (Japanese, Korean, Chinese, Thai, Vietnamese, Indonesian, Malay, Khmer, Lao, Burmese, and others): one form, no `|`, and `"@plural": "none"`.

   Every form keeps `{0}`.
3. **Church terms.** Use the terms the Church itself uses in your language, as in its hymnbook, Gospel Library and meetinghouses:
   - Hymns, Children's Songbook, sacrament meeting, ward, branch, Primary, prelude, opening/closing hymn, sacrament hymn, choir, organist, chorister/music leader.
   - "My music" means the user's own added songs.

   Never invent Church-sounding phrases.
4. **Keep the English names:**
   - The app name "Open Sacred Music"
   - File types: MusicXML, PDF, MIDI, MP3, PNG, .zip, .hymnset
   - Key names on the keyboard (Ctrl, Alt, Shift, Enter, Space, Page Up/Down, Home, F5…): use the labels printed on keyboards in your language if they differ (for example German "Strg" for Ctrl), otherwise keep them.
5. **Tone.** Use the plain, warm, concise style of Windows apps in your language. Address the user the way Windows itself does in your language.
   - Keep button and menu labels short.
   - Keep sentence punctuation; trailing `…` means "opens a dialog" and stays.
6. **Musical terms.** Use the standard musical vocabulary in your language: key, semitone, measure, tempo, soprano, alto, tenor, bass, descant, count-in, metronome, verse, chorus.
7. **Instrument names.** These are General MIDI sounds; translate them as instrument names.
8. **Nothing added.** Never add words that aren't in the English.
9. **If a string truly can't be translated,** give your best rendering anyway. Never leave English unless the English word is what speakers of your language actually use.

## Check
Run `powershell -NoProfile -File tools\Extract-Strings.ps1 -Check` and fix anything it reports for your file:
- missing
- placeholder
- plural (missing `|` forms)
- untranslated

It also rewrites english.json identically; that's fine.
