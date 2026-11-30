# Contributing to Open Sacred Music

Thank you for helping. Bug reports, ideas, translation corrections and code are all welcome.

## Reporting a problem

[Open an issue](https://github.com/hifihedgehog/open-sacred-music/issues/new/choose) and include:

- the app's version (Settings › About) and your Windows version,
- the song (book and number) and what you did, step by step,
- what you expected and what happened instead, with a screenshot if you can.

If the app showed "Something went wrong", the details are saved in `errors.log` in the library folder
(Settings shows where that folder is). Attaching that file helps a great deal.

## Translations

The app's translations were machine-made, so corrections from fluent speakers are especially valuable.
Each language is one file, `src/Hymns.App/Strings/<language code>.json`.
[`tools/l10n/TRANSLATING.md`](tools/l10n/TRANSLATING.md) explains the format and the rules (placeholders
such as `{0}`, plural forms and words to keep as they are). Run
`tools\Extract-Strings.ps1 -Check` before sending a change.

## Code

1. Build and run the app as described in [Build from source](README.md#build-from-source).
2. Keep changes focused, and match the style around them: user-facing text is plain, friendly and
   sentence-case, and goes through `L.T(...)` / `l:Tr` so it can be translated.
3. Add or update tests in `tests/Hymns.Tests` for logic in `Hymns.Core`, and run
   `dotnet test --project tests\Hymns.Tests\Hymns.Tests.csproj`.
4. If you add or change English text, run `tools\Extract-Strings.ps1` so `tools/l10n/english.json` stays
   current.
5. Open a pull request describing what changed and how you checked it.

Please don't add the Church's logos or name marks to the app, and never commit a signing key (`.pfx`).
