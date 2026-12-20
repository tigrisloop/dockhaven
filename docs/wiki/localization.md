# Localization

What it does: every interface text comes from `UiText` (`Services/UiText.cs`); English is written in the code, every other language is a JSON file.

## Files

- `Services/UiText.cs`: `Entries` (key to English), `ErrorTranslations` (Turkish source message to English), the language switch. `UiText.Plural.cs`: count texts. `PluralRules.cs`: CLDR plural categories.
- `Assets/Lang/<code>.json`: one file per language in the i18next JSON v4 shape Weblate reads (flat key to text). `tr.json` and `ar.json` are written by hand; the rest are machine translated drafts. English has no file.
- `tools/en_keys.json`: the English base of all those files. It holds the `Entries`, the English of each error message, and the English first argument of every inline `T("English", "Arabic")`.
- `Models/DockSettings.cs`: the `[Language]` lines of `AppLanguage` (code, own name, `Rtl`, culture). `BuiltIn` is true for English only.

## Invariants

- `tools/en_keys.json` has exactly the code's texts: `Tests/EnglishKeysTests.cs` fails on a missing, stale or changed one. `python tools/gather.py` adds missing inline texts.
- Count texts are `Name_one`, `Name_few`... next to `Name_other` (i18next v4). A plain text key never ends in one of those suffixes (`BtKind_device`, not `BtKind_other`).
- Right-to-left layout comes from the language's `Rtl` flag, not from a list of codes.
- Turkish still writes error messages in the code (`LocalizeError` returns them as they are); the other languages look the English of the message up in their file.
- Never rename or reorder `AppLanguage` members: Settings saves the member name.

## Traps

- The first language is Turkish before `SetLanguage` runs: `SetLanguage(Turkish)` must still load `tr.json` (the guard checks the overlay).
- Texts that no translator has written yet are filled with their English text in the JSON files (check_lang wants every key); Weblate shows them as translated. Review them before calling a language complete.
- `T("English", "Arabic")` still carries its Arabic inline (`ar.json` holds the same Arabic by English text); the inline Arabic is not read from `ar.json` yet.
- Weblate component, badge and link do not exist yet (TODO in `CONTRIBUTING.md`). Check that sentence keys with dots round trip in its i18next v4 format when it is set up.
