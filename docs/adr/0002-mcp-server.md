# ADR 0002: MCP server transport and permissions

Status: accepted (1.1.9), withdrawn in 1.2.1 (the server was removed; `--mcp` exits at once)

**Decision.** stdio transport (`Dockhaven.exe --mcp`) as a thin bridge to a named pipe in the running dock. The protocol (JSON-RPC 2.0, MCP 2025-06-18 with fallbacks) is written by hand in `Services/Mcp/McpServer.cs`; no SDK package.

**Why a bridge and not a stand-alone server.** Permissions and the "ask" popup must live in the running app (it owns the settings and can show a window); a second process could not show a popup in the user's dock. The bridge has no power of its own.

**Why a pipe and not TCP.** A pipe can be limited to the current user and can deny network clients (ACL); a TCP port needs a token and exposes more. No network listener exists.

**Permissions.** Off by default; per tool Off / Ask / Allow; the notification reader always asks; unknown tools and states in a file count as Off; no "run command" tool. Ask times out as No after 60 s.

**Rejected.** Official MCP C# SDK (a new package for a small surface); HTTP transport; a tool that takes paths or commands.
