# Plugins and workspaces

**Workspaces** (`Services/Workspaces.cs`): a saved set of windows (program or Windows app, display key, place as fractions of the work area). Lives in `DockSettings.Workspaces`; a pinned dock item is `dockhaven-workspace:<id>`. Opening is `Workspaces.OpenAsync` (start, wait up to 20 s, place twice). One at a time. Targets are checked on load and again before each start.

**Plugins** (`Services/Plugins.cs`, `docs/PLUGIN_SDK.md`): declarative JSON v1, no code. Folder `%LOCALAPPDATA%\Dockhaven\plugins\<id>\plugin.json`. `Plugins.Loaded` is read once (Refresh in Settings reads again). `EnabledPlugins` holds the id and the file hash; a changed file is off again. Quick Search rows come from `Plugins.FindSearch`; they are all a plugin adds (the "Plugins" dock tile and its `panel` were removed in 1.2.0, an old `panel` is ignored).

Invariants: a plugin is untrusted data (limits in the SDK doc); the action to run is looked up in the loaded manifest, never parsed from a target string; an address is checked again when it runs; never add to a rank that can be `int.MaxValue` (it wraps).

Traps: `Plugins.ApprovalSource` and `QuickSearchActions.WorkspaceSource` default to the running app; tests replace them. A new dock widget id must be in `WidgetIds.All` and an `AddedIn...` list (hidden for existing layouts).

Open: code plugins (see the proposal in the SDK doc).
