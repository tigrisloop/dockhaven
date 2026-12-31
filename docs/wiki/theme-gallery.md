# Theme gallery

**What it does.** Settings, Dock extras, Theme gallery: the person types the https address of an index, presses Show themes, and installs, updates or uninstalls theme files. The address is empty at first.

**Files.** `Services/ThemeGallery.cs`, `SettingsWindow.ThemeGallery.cs`, `Models/Features/ThemeGallerySettings.cs`, `Tests/ThemeGalleryTests.cs`.

**Index.** JSON, at most 256 KB and 200 themes. `url` may be relative to the index and must end in `.dockhaven-theme`; `size` (at most 16 KB) and `sha256` (64 hex characters) are of the file's exact bytes. Keep the theme files byte-for-byte: a repository that rewrites line endings changes the hash (add `*.dockhaven-theme -text` to its `.gitattributes`).

```json
{ "format": "dockhaven-theme-index", "version": 1, "themes": [
  { "id": "night-garden", "name": "Night Garden", "author": "someone",
    "url": "themes/night-garden.dockhaven-theme", "size": 512, "sha256": "<64 hex characters>" } ] }
```

`id` is lower-case letters, digits and hyphens. A changed hash under the same `id` is offered as an update.

**Rules.** Nothing is asked of the network before a button is pressed. A request is dropped when the address changes, the tab is left, the page is built again or the window closes. https only, also after a redirect. A download goes through `ReleaseUpdate.DownloadAsync` (exact size and SHA-256), then through `ThemeFile` like an import by hand, with the same Keep or Undo bar. The hash shows that a file is unchanged, not who made it. The address is in no backup and no restore sets it; what was installed travels with the themes. Uninstall removes only themes the gallery added, never one the person already had.

**Not done.** No pictures. No real index has been tried: the repository does not exist yet.
