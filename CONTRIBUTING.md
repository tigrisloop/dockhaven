# Contributing to Dockhaven

Thank you for helping. Dockhaven is a free, open-source Windows 11 dock, and it gets better with every bug report, translation fix, idea and pull request. You do not need to be an expert: many tasks below need no code at all.

New here? Pick an issue labelled [**good first issue**](https://github.com/tigrisloop/dockhaven/labels/good%20first%20issue) or [**help wanted**](https://github.com/tigrisloop/dockhaven/labels/help%20wanted), say "I'll take this" in a comment, and ask questions in [Discussions](https://github.com/tigrisloop/dockhaven/discussions).

By taking part you agree to follow the [Code of Conduct](CODE_OF_CONDUCT.md). Contributions are accepted under the project's [MIT licence](LICENSE).

## Ways to help

| You can... | How |
| --- | --- |
| **Test** on your hardware | Different monitors, scaling, laptops, keyboards, languages. Report what breaks. |
| **Report a bug** | Use the [bug template](https://github.com/tigrisloop/dockhaven/issues/new?template=bug_report.md). Attach `%LOCALAPPDATA%\Dockhaven\app.log` after removing anything private. |
| **Suggest a feature** | Use the [feature template](https://github.com/tigrisloop/dockhaven/issues/new?template=feature_request.md). Say what you want to do, not only what to build. |
| **Fix a translation** | See [Translations](#translations). Native speakers are the most valuable reviewers. |
| **Write code** | See [Build and test](#build-and-test) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). |
| **Improve the docs** | The README, this file and `docs/` are all editable. Typos welcome. |
| **Spread the word** | Star the repo, share screenshots, tell a friend who dislikes the Windows taskbar. |

## Build and test

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Rust](https://rustup.rs) (for the small native part in `native/`; without Microsoft's C++ build tools also run `rustup toolchain install stable-x86_64-pc-windows-gnu`), on Windows 10 (build 19041+) or Windows 11 (x64).

```powershell
git clone https://github.com/tigrisloop/dockhaven.git
cd dockhaven
dotnet build -c Release
dotnet run -c Release
```

Unit tests (xUnit, in `Tests/`) cover the pure logic: the calculator, Hijri dates, Qibla, prayer-time parsing, plural rules, the language list and shortcut rules. They run in a second and need no internet. CI runs them on every pull request:

```powershell
dotnet test Tests/Dockhaven.Tests.csproj -c Release
```

Add a test there when you change that logic. Run `dotnet build -c Release` from the repo root (not from `Tests/`).

Dockhaven also ships with a built-in self-test that drives the real app (windows, keyboard, display and settings checks). It uses your mouse and keyboard for a few minutes, so leave the PC alone while it runs:

```powershell
dotnet publish -c Release -p:PublishProfile=WindowsInstaller -o out
.\out\Dockhaven.exe --check report.txt
```

The run ends with `PASS all checks`. Two checks that move real windows can fail once if something else steals focus; run again before assuming a bug. Run from a published folder, not from `bin\`.

Useful developer flags: `--check <report>`, `--check-updater <report>`, `--settings` (open Settings), `--dump-text <file>` (all English texts), `--preview-shot`, `--island-shot`, `--alttab-shot` (render UI to PNG without opening windows).

Dockhaven replaces the Windows taskbar. If a test build leaves it hidden, run **Dockhaven Recovery.exe** (built next to the app) to bring it back.

## Testing on Windows 10

The installer and the app run on Windows 10 version 2004 (build 19041) or later (`MinVersion=10.0.19041` in `installer/Dockhaven.iss`). Windows 11 only features, such as the system backdrop and rounded window corners, are skipped on Windows 10, and frosted glass and virtual desktop calls may behave differently. Dockhaven is mainly tested on Windows 11. See [issue #8](https://github.com/tigrisloop/dockhaven/issues/8).

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and clone the repo.
2. Publish the program with the `WindowsInstaller` profile (the same build the setup installs; you can also use the released setup instead of building):

   ```powershell
   dotnet publish -c Release -p:PublishProfile=WindowsInstaller -o out
   ```

3. **Before you start Dockhaven**, find `Dockhaven Recovery.exe` in `out` and keep it handy. Dockhaven hides the Windows taskbar, and Recovery brings it back.
4. Run `out\Dockhaven.exe`. Try the dock, Settings, the Start menu, Alt+Tab and the widgets. Note what works, what looks wrong and what fails.
5. Report with the **Windows 10 report** issue template: your Windows 10 build number (`winver`), monitor setup and scaling, and what worked or broke. Add `%LOCALAPPDATA%\Dockhaven\app.log` if something failed, after removing anything private.
6. If the taskbar stays hidden after you close Dockhaven (or it crashes), run `Dockhaven Recovery.exe`.

## Pull requests

1. Open or comment on an issue first for anything bigger than a small fix, so we agree on the approach.
2. Fork, branch from `main`, and keep the change small and focused. One topic per pull request.
3. Follow the code around you. No new dependency without a good reason.
4. `dotnet build -c Release` has no errors or new warnings.
5. Add a unit test in `Tests/` for pure logic, or a check in a `Checks.*.cs` file for behaviour that needs the real app, and run both (`dotnet test`, `--check`).
6. Add or update texts in every language file when you add user-visible text (an empty value falls back to English).
7. Include a screenshot or short video for any visual change, at 100% and at a high scaling such as 200%.
8. Explain what you tested and what you could not test.

Commit messages: a short imperative first line ("Fix Start menu height on small screens"), then details if needed.

Maintainers review as time allows, usually within a week. A review is feedback on the change, not on you.

## Translations

Translate on Weblate first: <!-- TODO: add the Weblate project link and badge here once the Weblate project exists. -->
Until then, and any time you prefer it, a GitHub pull request is just as welcome.

Texts live in `Assets/Lang/<code>.json` (one file per language code, for example `es`, `ja`, `zh-TW`, `sr-Latn`), in the i18next JSON v4 format Weblate reads. Each file maps a text key (or an English sentence) to its translation. The English base is `tools/en_keys.json`; the English source itself is written in `Services/UiText.cs` (and as inline `T("English", "Arabic")` texts). An empty or missing value falls back to English. Keep `{0}`, `{1}` placeholders as they are. Turkish (`tr.json`) and Arabic (`ar.json`) are written by hand; every other language is machine translated and needs native review.

Open the app in your language, look for awkward or wrong texts, fix them on Weblate, or in the JSON file on GitHub, and send a pull request. You do not need to build the app: editing the file on GitHub is enough. Changing an English text means changing `Services/UiText.cs` and `tools/en_keys.json` together (a test fails when they differ).

To add a new language you touch two places:

1. Create `Assets/Lang/<code>.json`. `python tools/translate.py tools/en_keys.json <code>` makes a machine-translated first draft (it uses a public web translation endpoint; review the result). `Dockhaven.exe --dump-text out.json` writes every English text, which is the template.
2. Add one member at the END of `AppLanguage` in `Models/DockSettings.cs`, with its line: `[Language("he", "עברית", Rtl = true)] Hebrew`. The line holds the code, the language's own name (shown in the Settings list) and `Rtl = true` for right-to-left languages (the whole interface then mirrors). Never rename or reorder existing members: Settings saves the member name.

Count texts ("3 files") are written as `Name_one`, `Name_few`, `Name_many` and so on next to `Name_other`, using the CLDR categories of the language (see `Services/PluralRules.cs`). A missing category falls back to `Name_other`, then to English. In code use `UiText.Plural("Name", count)`. A key that is not a count text must not end in `_one`, `_two`, `_few`, `_many`, `_zero` or `_other`.

Run `python tools/check_lang.py` before you send the change; CI runs it too. It checks that every key exists, no value is empty, placeholders match English, plural categories are valid for the language, and the language has both its JSON file and its `[Language]` line.

To add UI keys, run `python tools/add_strings.py strings.json` with a UTF-8 JSON file containing the English, Turkish and Arabic text for each key.

```json
{"ExampleKey": {"en": "Example", "tr": "Örnek", "ar": "مثال"}}
```

The script updates the code, English catalog and language files. It accepts `Name.one` and `Name.other` in the input and stores `Name_one` and `Name_other`. It skips existing keys and fills untranslated required texts with English. See [Localization](docs/wiki/localization.md#adding-ui-keys) for plural and inline text details.

## Security

Do not report security problems in public issues. Use [private vulnerability reporting](https://github.com/tigrisloop/dockhaven/security/advisories/new). See [SECURITY.md](SECURITY.md).
