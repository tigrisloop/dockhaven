# Localization

What it does: every interface text comes from `UiText` (`Services/UiText.cs`); English is written in the code, every other language is a JSON file.

## Files

- `Services/UiText.cs`: `Entries` (key to English), `ErrorTranslations` (Turkish source message to English), the language switch. `UiText.Plural.cs`: count texts. `PluralRules.cs`: CLDR plural categories.
- `Assets/Lang/<code>.json`: one file per language in the i18next JSON v4 shape Weblate reads (flat key to text). `tr.json` and `ar.json` are written by hand; the rest are machine translated drafts. English has no file.
- `tools/en_keys.json`: the English base of all those files. It holds the `Entries`, the English of each error message, and the English first argument of every inline `T("English", "Arabic")`.
- `Models/DockSettings.cs`: the `[Language]` lines of `AppLanguage` (code, own name, `Rtl`, culture). `BuiltIn` is true for English only.

- `tools/lang_report.py`: per language untranslated (also "identical to English"), placeholder mismatches and long short labels; the inline Arabic; interpolated `T($"...")` calls; the `Desk.L` count. It exits 1 when Turkish or Arabic has an untranslated or broken text. Texts that are rightly English are in its `ALLOWED` list. Its tests: `python -m unittest discover -s tools -p "test_*.py"`.
- [translation-glossary.md](../translation-glossary.md): the Turkish and Arabic word for the 20 most used terms.

## Invariants

- `tools/en_keys.json` has exactly the code's texts: `Tests/EnglishKeysTests.cs` fails on a missing, stale or changed one. `python tools/gather.py` adds missing inline texts.
- Count texts are `Name_one`, `Name_few`... next to `Name_other` (i18next v4). A plain text key never ends in one of those suffixes (`BtKind_device`, not `BtKind_other`).
- Right-to-left layout comes from the language's `Rtl` flag, not from a list of codes.
- Turkish still writes error messages in the code (`LocalizeError` returns them as they are); the other languages look the English of the message up in their file.
- Never rename or reorder `AppLanguage` members: Settings saves the member name.

## Adding UI keys

Run `python tools/add_strings.py strings.json`. Each key in the input maps to an object with `en`, `tr` and `ar` strings. The script adds English to `UiText.cs` and `tools/en_keys.json`, writes the Turkish and Arabic text to their files, and fills required texts in the other language files with English. Existing keys are skipped.

For a count text, include `Name.other` and any variants you have, such as `Name.one`. The script writes the underscore forms and uses each language's plural categories. It leaves optional variants in the machine-translated files for translators. Run `python tools/check_lang.py` after adding keys.

For inline `T("English", "Arabic")` calls, run `python tools/gather.py` and update the language files by English sentence. The 1.2.0 migration keeps the Weblate sentence keys whose inline callers moved to named keys so their translations remain available. `tools/port_pre_weblate_strings.py` records that one-time migration from the two branches.

## Traps

- A `T($"...", $"...")` call cannot be looked up in a language file: every language except Arabic sees English. Build the text from a fixed `T` call plus the value.
- `Desk.L(turkish, english, arabic)` knows three languages; the others see English (plan in ticket 1.2.1/X02).
- The first language is Turkish before `SetLanguage` runs: `SetLanguage(Turkish)` must still load `tr.json` (the guard checks the overlay).
- Texts that no translator has written yet are filled with their English text in the JSON files (check_lang wants every key); Weblate shows them as translated. Review them before calling a language complete.
- `T("English", "Arabic")` still carries its Arabic inline (`ar.json` holds the same Arabic by English text); the inline Arabic is not read from `ar.json` yet.
- Weblate component, badge and link do not exist yet (TODO in `CONTRIBUTING.md`). Check that sentence keys with dots round trip in its i18next v4 format when it is set up.
