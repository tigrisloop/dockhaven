# Dockhaven MCP server

Lets an AI app (Claude Desktop, Claude Code, any MCP client) use your dock, only as far as you allow. Off by default.

1. Settings > Dock features > **Dockhaven MCP server**: turn it on, then choose per tool: Off, Ask each time, or Allow without asking. "Read notifications" can only be Off or Ask.
2. Tools: `list_pinned_apps`, `list_workspaces`, `list_installed_apps`, `search_apps`, `read_notifications` (read); `pin_app`, `open_workspace`, `open_quick_search` (actions). There is no tool that runs a command, opens a file path or a web address.
3. The client starts `Dockhaven.exe --mcp` itself (stdio). That process only talks to the running dock; start Dockhaven first.

## Claude Desktop (`claude_desktop_config.json`)

```json
{ "mcpServers": { "dockhaven": { "command": "C:\\Users\\YOU\\AppData\\Local\\tigrisloop.Dockhaven\\current\\Dockhaven.exe", "args": ["--mcp"] } } }
```

## Claude Code

```
claude mcp add dockhaven -- "C:\Users\YOU\AppData\Local\tigrisloop.Dockhaven\current\Dockhaven.exe" --mcp
```

The Settings page has buttons that copy both with your real path. Protocol versions spoken: 2025-06-18, 2025-03-26, 2024-11-05 (tools only).

Privacy: the log keeps only "MCP runs: tool name". Arguments and results are never logged. Details: `docs/THREAT_MODEL_1.1.9.md`.
