# Security review 1.1.9

Method: hand review of the whole 1.1.9 diff against `docs/THREAT_MODEL_1.1.9.md`: MCP server, Ask AI, every `Process.Start`/launch path, imported settings, every new HTTP call. The `/security-review` skill and the gstack/pstack skills were not run as separate agents in this job; this is a manual review with a test for each fix.

| Severity | File:line | What an attacker could do | Fix | Test |
|---|---|---|---|---|
| Medium | `Services/Ai/AskAi.cs` `AiKeyStore` | A settings file from someone else (backup, imported profile) sets Ask AI's address to their server; the user's saved key is then sent to it on the next Send | Key is saved together with its host and is only returned for that host; the preview shows the destination host; a backup restore drops the `Mcp` and `AskAi` settings | `TheKeyIsEncryptedOnDiskAndBoundToItsHost`, `ARestoredBackupNeverSwitchesOnMcpOrAskAi` |
| Medium | `Services/SettingsBackup.cs` `Import` | A shared backup could switch the MCP server on with tools set to "allow" | Restore removes `Mcp` and `AskAi` from `feature-settings.json` | same |
| Low | `Services/Mcp/McpServer.cs` `HandleAsync` | A client sends `"jsonrpc": 2` or `"name": 7`; the wrong type threw `InvalidOperationException` out of the handler (connection dropped, no error reply) | Wrong types give a JSON-RPC "Invalid request" reply | `WrongTypesGetAnErrorReplyNotAnException` |
| Low | `App.xaml.cs` `--mcp` | The bridge hung when no dock was running (blocked the WPF UI thread); a client would wait forever | Bridge runs off the UI thread; verified with the real exe (exit 1 and the error reply) | real-exe check |
| Info | `Process.Start` paths | Only two exist in the diff and both were there in 1.1.8 (restart, `DockWindow.Actions`). New launch paths (hot corner, radial, profiles, MCP `pin_app`) go through pinned apps or `ShortcutPolicy.Allowed` | none needed | `RadialMenuModelTests`, `DockProfileLogicTests`, `McpServerTests` |
| Info | Ask AI answer | The answer could contain instructions (prompt injection through the window text) | The answer is a read-only text box; nothing from it is run, opened, copied or turned into a tool call | by design (ADR 0004) |

Checked and fine: the MCP pipe (current user only, network SID denied, 16 KB in, 64 KB out); `read_notifications` can never be "allow"; Ask AI refuses plain http except for localhost with the local provider, never follows redirects, caps the response at 256 KB and waits 30 s at most; the log never holds message text, notification text, window text, the question, the answer or the key.

Not reviewed (not built): phone bridge, clipboard sync, Edge Beam, live scores.
