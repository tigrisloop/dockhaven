# Workspaces

**Workspaces** (`Services/Workspaces.cs`): a saved set of windows (program or Windows app, display key, place as fractions of the work area). Lives in `DockSettings.Workspaces`; a pinned dock item is `dockhaven-workspace:<id>`. Opening is `Workspaces.OpenAsync` (start, wait up to 20 s, place twice). One at a time. Targets are checked on load and again before each start.

Invariant: never add to a Quick Search rank that can be `int.MaxValue` (it wraps).

Traps: `QuickSearchActions.WorkspaceSource` defaults to the running app; tests replace it. A new dock widget id must be in `WidgetIds.All` and an `AddedIn...` list (hidden for existing layouts).

Plugin support was removed in 1.2.1. Old settings may hold `EnabledPlugins` (ignored), and a person's `%LOCALAPPDATA%\Dockhaven\plugins` folder is left as it is.
