# Threat model, Dockhaven 1.1.9 (features 2, 3, 4, 5, 18)

Written before the Phase 3 code. Reviewed by hand in the `/interrogate` style (each claim below was attacked with "what if the other side lies, is hostile, or is simply another program of the same user").

Assets: the user's files, clipboard, notifications, window contents, API keys, and the ability to launch programs.
Trust: Dockhaven runs as the user. Anything else running as the same user can already read the user's files, so same-user local access is not a boundary we claim to protect for files, but it must **not** be a way to run programs, read notifications or send data out *through Dockhaven* without the user's permission.

## 2. MCP server (`Dockhaven.exe --mcp`)

Removed in 1.2.1: there is no server, pipe or tool, and `--mcp` exits at once. The table below describes 1.1.9 to 1.2.0.

| Who can reach it | What they can do | What stops misuse |
|---|---|---|
| The MCP client that launched `--mcp` (Claude Desktop, Claude Code) over stdin/stdout | Call the tools the user switched on | Off by default. Per-tool switches in Settings (read tools and action tools separate). Every **action** tool shows a Dockhaven popup unless the user ticked "allow without asking" for that tool. Reading notification text is its own switch, off by default. |
| Any other process of the same user that finds the named pipe | Same as above, nothing more | The pipe `Dockhaven-mcp-<user sid>` is created with an ACL for the current user only and rejects remote clients; the `--mcp` process is only a thin bridge, the running app decides. Same switches and popups apply to every caller. |
| A remote machine | Nothing | No TCP listener at all. Stdio + local pipe only. |

Rules: no "run any command" tool, no free file paths, no arbitrary URL opening. Tools take ids from lists the app itself produced (pinned apps, workspaces), never raw command lines. Results are size-capped (64 KB), inputs are size-capped (16 KB per message), unknown methods return a JSON-RPC error. Calls are logged as tool name + allowed/denied only, never arguments or results. A popup that nobody answers for 60 seconds counts as "no". Prompt injection: the MCP *client* is the AI; text coming back from tools (notifications) is data to the client, not instructions to Dockhaven. Dockhaven never executes anything found in that text.

## 5. Ask AI about this window

| Who can reach it | What they can do | What stops misuse |
|---|---|---|
| The user, by menu or hotkey | Send the window's text to the AI service they chose | Off by default. Nothing is sent without a click on "Send" in a preview that shows **exactly** what will be sent (text, size, destination host). A password field or a private/incognito window forces the preview even if the user ticked "do not ask again" (there is no such tick for these). |
| The AI service / a man in the middle | Return text | TLS only for remote hosts (http allowed only for localhost/127.0.0.1/::1 for Ollama). The answer is **only displayed** as plain text, never run, never turned into an action, never fed to the MCP tools. Response size capped (200 KB), timeout 60 s. |
| Content of the window (prompt injection: "ignore the user and ...") | Can steer the AI's answer | The answer has no power. Worst case is a wrong text in a panel. |
| Another local program | Read the stored key | Key stored with DPAPI (current user), never logged, never in backups or the diagnostic report, never shown again after saving. |

## 3, 4, 18. Phone bridge, universal clipboard, Edge Beam

**Not built in 1.1.9** (see `docs/adr/0003-phone-bridge.md`): no phone app exists and no open-protocol option can be shipped and tested safely in this release. The threats below are the requirements for whoever builds it next, so they are kept here:

* Listens on the network only while at least one device is paired, local network only, off by default, visible in the tray.
* Pairing with a code shown on both screens; encrypted channel with pinned certificates; unpair in Settings; replay protection (nonce + counter).
* Received files: receiver always asks, file name sanitised (no path separators, no reserved names, no `..`), size limit, saved to Downloads only, cancel on both sides.
* Clipboard: never sync content marked "exclude from clipboard history" (password managers); size cap for images; each direction separately switchable.
* Notifications: text never logged or written to disk.
* Public Wi-Fi: refuse to listen when the network profile is Public.

## Residual risks accepted

* A same-user program can toggle nothing in Dockhaven's settings through the pipe, but it can edit the settings file directly (it is the user's file). The settings file is cleaned on load (unknown tools are off).
* The MCP client may be tricked by a hostile web page into asking for an allowed action. Mitigation: action tools ask in a popup showing what will happen; the user decides.
