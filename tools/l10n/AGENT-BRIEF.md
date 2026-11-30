# Brief for one translator

You translate the Open Sacred Music app's interface into **one** language, given in your prompt with its Church language code, culture and native name.

1. Read `C:\Users\dbfor\Documents\HymnApp\tools\l10n\TRANSLATING.md` and follow it exactly. The source strings are in `C:\Users\dbfor\Documents\HymnApp\tools\l10n\english.json` (669 strings). Don't edit that file.
2. Write `C:\Users\dbfor\Documents\HymnApp\src\Hymns.App\Strings\<code>.json`.
   - Set `"@culture"` and `"@name"` exactly as given in your prompt, `"@machine": true`, and `"@plural"` as TRANSLATING.md says.
   - Write it in a few chunks if needed (for example, write the first part, then use Edit to append), but it must end as one valid JSON object.
   - Look at `C:\Users\dbfor\Documents\HymnApp\src\Hymns.App\Strings\spa.json` for an example of the format. Don't copy its Spanish.
3. Check only your own file:
   `powershell -NoProfile -File C:\Users\dbfor\Documents\HymnApp\tools\Extract-Strings.ps1 -Check <code>`
   Fix it until the line shows 0 missing, 0 placeholder and 0 plural, and the untranslated count is low.
   - Don't run the script without `-Check`.
   - Don't build, test or commit anything.
   - Touch no file other than your own.
4. If you know the language only thinly (some smaller languages), still produce your most careful translation. Prefer words the Church's materials in that language use, and loanwords speakers really use. Don't leave English.
5. Report in at most 4 lines:
   - your check line
   - the 2–3 terms you're least sure of
   - an honest one-line confidence rating: high, medium or low
6. Other translators work at the same time. Any temporary or partial file you write must have your language code in its name (for example `<code>-part2.txt`). Never read or reuse anyone else's temporary files.
