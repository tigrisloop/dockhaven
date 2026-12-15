# Dockhaven plugin SDK (declarative v1)

Status: **v1 is built** (declarative JSON, no code loading). Loading .NET assemblies is a **proposal** only (see the end).

## What a plugin can do

A plugin is one folder with one file, `plugin.json`. In v1 it can add:

| Capability | What the user sees | Built in 1.1.8 |
|---|---|---|
| **Quick Search entries** | Extra rows in Quick Search (Alt+Shift+Space), found by title or keywords. Choosing one opens a web address or copies a text. | yes |
| **A dock panel** (a dock widget) | One shared "Plugins" tile in the dock. Its card shows, for each enabled plugin, a title, a few lines of text and buttons that open a web address or copy a text. | yes |
| **A desktop widget** | The same panel as a card on the wallpaper. | not yet (planned for v1.1) |

A plugin **cannot** run a program, a script or a command, read or write files, use the network by itself, read settings, or draw its own window. It only describes entries; Dockhaven draws them and performs the two actions below.

Actions (the only two in v1):

- `open-url`: opens an `http` or `https` address in the default browser.
- `copy-text`: puts a text on the clipboard.

## Where plugins live, and how they are loaded

- Folder: `%LOCALAPPDATA%\Dockhaven\plugins\<id>\plugin.json`. The folder name must equal the plugin `id`.
- Settings, **Plugins** lists every folder found there (at most 50). "Open plugins folder" creates and opens it.
- **No plugin is ever downloaded or installed by Dockhaven.** You put the folder there yourself.
- **Every plugin is off until you enable it**, one by one, in Settings, Plugins. Enabling shows a warning and what the plugin can open.
- The enable is tied to the exact `plugin.json` (its SHA-256). If the file changes afterwards (a web address swapped, an entry added), the plugin is switched off again until you enable it again.
- Plugins are read once at start and when you press Refresh in Settings.

## Security model

A plugin is data, not code, so it cannot take over your PC, but it can still mislead (a row titled "Bank" that opens another site). Therefore:

1. Off by default; each plugin enabled by hand; an enable never survives a change of the file (hash).
2. Warning text before enabling: "Plugins are written by other people and are not checked by Dockhaven. Only enable plugins from people you trust." The card lists the web sites the plugin can open.
3. `plugin.json` is treated as untrusted input: at most 64 KB; strict JSON; unknown fields ignored; every string cut to a limit; control characters removed; at most 50 search entries, 20 panel actions and 20 lines; ids must match `[a-z0-9-]{3,40}`.
4. Web addresses: `http`/`https` only, at most 2,048 characters, a host, no user name or password in the address, passed through the same check as dock shortcuts (`ShortcutPolicy`). Nothing else is ever opened.
5. The site a button opens is shown in its tooltip and in the Quick Search row, so the title cannot hide where it goes.
6. Only `plugin.json` is read; a folder or file that is a link (reparse point) is ignored; other files in the folder are never touched.
7. Nothing a plugin says is run as a command. No code from a plugin is loaded, so there is nothing to sandbox.
8. A broken or hostile plugin is shown as "could not be read" with the reason, and never stops Dockhaven or other plugins.

## `plugin.json` v1

```json
{
  "format": "dockhaven-plugin",
  "formatVersion": 1,
  "id": "hello-links",
  "name": "Hello links",
  "version": "1.0.0",
  "author": "Dockhaven",
  "description": "Sample plugin: two Quick Search entries and a small panel.",
  "search": [
    { "title": "Dockhaven wiki", "keywords": ["wiki", "docs"], "action": { "type": "open-url", "url": "https://github.com/tigrisloop/dockhaven" } },
    { "title": "Copy a greeting", "keywords": ["hello"], "action": { "type": "copy-text", "text": "Hello from a Dockhaven plugin" } }
  ],
  "panel": {
    "title": "Hello links",
    "lines": ["Two buttons from the sample plugin."],
    "actions": [
      { "label": "Open the project page", "action": { "type": "open-url", "url": "https://github.com/tigrisloop/dockhaven" } },
      { "label": "Copy greeting", "action": { "type": "copy-text", "text": "Hello from a Dockhaven plugin" } }
    ]
  }
}
```

| Field | Rule |
|---|---|
| `format` | must be `dockhaven-plugin` |
| `formatVersion` | must be `1` (a newer number is refused with a clear message) |
| `id` | `[a-z0-9][a-z0-9-]{2,39}`, equals the folder name |
| `name` | 1 to 60 characters; `version`, `author` up to 40; `description` up to 200 |
| `search[]` | up to 50; `title` 1 to 80; `keywords` up to 8 words of up to 30 characters; `action` |
| `panel` | `title` 1 to 60; `lines` up to 20 of up to 200; `actions[]` up to 20 with `label` 1 to 60 and an `action` |
| `action.url` | `http`/`https`, up to 2,048 characters |
| `action.text` | up to 2,000 characters |

Translations: a plugin writes its own words; Dockhaven does not translate them. Right-to-left text works (the cards mirror).

## Compared: declarative JSON or .NET assemblies

| | Declarative JSON (built) | Loading .NET assemblies (not built) |
|---|---|---|
| Power | Two actions, static text | Anything: live data, any UI, any API |
| Security | Data only; cannot run code or touch files | A plugin is full-trust code in Dockhaven's process (the dock's rights, your files, your network). .NET has no in-process sandbox; `AssemblyLoadContext` isolates versions, not permissions |
| Failure | A bad file is skipped | A crash, hang or memory leak takes the dock down; a loaded assembly cannot be fully unloaded |
| Supply chain | Nothing to compromise but a text file | A DLL from the internet is the classic way to ship malware; needs signing, trust prompts and updates |
| Compatibility | One format number | Every Dockhaven update can break a plugin (WPF, internal types) |
| Tests | Fully unit-testable | Needs a host, permissions and isolation tests |

**Proposal for later (not built):** if code plugins are ever wanted, run them **out of process**: a separate plugin host `.exe` that speaks a small JSON message protocol with Dockhaven over a named pipe, started with a restricted token (or AppContainer) and a job object (memory and CPU limits, killed with Dockhaven), only for plugins signed by a publisher the user trusted, with permissions the user grants one by one (network hosts, folders). Dockhaven would draw all UI from the messages, as it does for v1. Until that exists, code plugins stay out.

## Writing and testing a plugin

1. Copy `docs/sample-plugins/hello-links` to `%LOCALAPPDATA%\Dockhaven\plugins\hello-links`.
2. Settings, Plugins, Refresh, then Enable. Read the warning.
3. Quick Search: type `hello`. Add the "Plugins" tile from the dock's widget list to see the panel.
4. Change the file: the plugin turns itself off; enable it again.
