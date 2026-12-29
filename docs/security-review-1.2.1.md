# Security review 1.2.1

## Keyboard, mouse, AI and private data

Twelve findings. Each was checked in the code; eleven were real and are fixed, each with a test that failed before the fix.

| # | Severity | File | Risk | Result |
|---|---|---|---|---|
| 1 | Medium | `Services/SelectionGrab.cs`, `Services/SelectionDesk.cs` | Mars could take an unrelated clipboard item (a password manager's, say) as the selection and send it, and write over a newer copy while cleaning up | A copy is taken only when its owner is the program in front (same process, or a window inside it) or names no window, and it carries none of the three privacy marks. The saved clipboard goes back only while the clipboard still holds what Mars saw, or after a paste, what Mars wrote |
| 2 | Medium | `Services/Ai/AskAi.cs`, `Services/Mcp/McpServer.cs`, `Services/Mcp/McpTransport.cs` | A JSON object with a name given twice throws only when it is read, past the parsers' catch blocks | Refused while parsing: an answer or a model list fails as usual, an MCP request gets a parse error, the `--mcp` bridge goes on. The currency, holiday and update readers use `JsonDocument`, which does not throw there (tried for currency and holidays). A settings restore already refused it |
| 3 | Medium | `Services/SelectionGrab.cs`, `MarsBoxWindow.cs` | Mars could paste into another program after waiting for a busy clipboard, also after the box was closed | The box's cancellation goes into the paste, and it and the window in front are checked again right before Ctrl+V |
| 4 | Medium | `MarsSession.cs` | Open windows of Mars went on sending to the provider they were opened with | The ring, the box and the chat close, which cancels what runs, when the provider, its address or the model changes. The settings are read again after a selection or a part of the screen was read |
| 5 | Medium | `Services/Mcp/McpServer.cs`, `Services/Mcp/McpHost.cs` | A queued call still ran after MCP or its tool was switched off; the question's timer closed every dialog of Dockhaven | Both steps on the window thread are cancelled with the call, and the tool is looked up again after the answer and when the call's turn comes. The question is a dialog that counts its own 60 seconds, and closes when the call is cancelled or the tool is switched off |
| 6 | Medium | `Files/FilePreviewWindow.cs` | A link changed between the check of a path and its opening could lead to a network share | Pictures, texts and PDFs: the opened file is judged again (share, mapped drive, online-only) and nothing is read from it before a click. Accepted: opening a changed link still reaches the share (and its sign-in), and the Windows player needs a path, so sound and video keep theirs. Whoever can swap links in the person's own folders can already do more |
| 7 | Medium | `QuickSearch.Pictures.cs` | A file row asked the disk and the shell for its icon on the window thread | The row shows the icon of the kind at once; the file's own is read on another thread and lands only in the row that asked |
| 8 | Medium | `Services/QuickLookHost.cs` | After a hung Explorer read, the next Space started a thread and waited for it inside the hook | The window thread starts the new reader; the hook only queues |
| 9 | Medium | `Services/SnippetHost.cs` | Snippet undo counted one Backspace for each mark; an editor that deletes a letter with its marks lost text before the snippet | Ctrl+Z is left to the editor for any expansion with a sign made of several (marks, joined emoji, flags) |
| 10 | Medium | `Services/Ai/LocalWhisper.cs` | Recording could start after it was cancelled, while its file was being made | Checked again right before the start; an empty recording is not written down |
| 11 | Low | `Services/ShortcutActions.cs`, `Services/ShortcutHost.cs` | A key of the closed Mars box could take another shortcut's keys, and then nobody got them | A box key keeps no shortcut from its keys. While the box is open they go to the box |
| 12 | Low | `Services/ApplicationWindowMenu.cs` | Menu search reads `MNS_NOTIFYBYPOS` from the root menu but sends for the submenu | No change. Microsoft's page on [MENUINFO](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-menuinfo) says it "is a menu header style and has no effect when applied to individual sub menus", so the root menu is the one to ask |

Limits of these fixes:

- A copy marked as private is not read, also when it is the program's own, and a clipboard tool that takes over every copy counts as another program. Mars then says nothing is selected. Text that UI Automation gives, which is asked first, is not affected.
- A snippet keyword that itself holds combining marks is still erased with one Backspace for each when it expands.

Checked and right: Mars keys use DPAPI of the user, stay out of backups and are looked up by host; the AI client follows no redirects. Clipboard history is in memory only, honours both privacy marks and skips Mars's own changes. Local Whisper checks size and SHA-256 before installing; dictation only fills the field. MCP is a pipe of the current user with no network clients; notifications need approval, and there is no command or path launcher. The shared mouse hook pairs presses and releases; Quick Look lets Space through; controls have names for screen readers. Diagnostic drafts use crash codes, not texts.

Not checked: live providers, clipboard timing and the owners of copies made by real programs, MCP side by side and its dialog on screen, a microphone, remote files, Explorer tabs, RDP and lock, Narrator, Arabic input.


### Second check

A second reviewer read the merged fixes. Three points of this part were real and are fixed, each with a test that failed before.

| Severity | File | Risk | Result |
|---|---|---|---|
| Medium | `Services/SelectionGrab.cs` | The clean-up read the clipboard's number, and after a paste its owner, after letting go of the clipboard: a copy made in that gap could be written over | The number is read while the clipboard is held. Windows counts it on when a written clipboard is closed (measured in a window station of its own: 2 while held, 5 after), so after a paste it is read in a second opening that also sees the owner. A newer copy stays, and then nothing is pasted |
| Medium | `Services/Mcp/McpHost.cs`, `Services/Mcp/McpServer.cs` | A call that was allowed when it came ran without a question when its tool was set to "ask" before its turn | The call carries whether it was answered. At its turn an unanswered one is asked about, then run or refused |
| Low | `MarsSession.cs` | Writing out the provider's own default address closed Mars although nothing changed | The address that is used is compared |

Accepted: a copy that names no window is still read when it carries no privacy mark and is the first thing on the clipboard after
Mars's own copy key, because many programs open the clipboard without a window. A password manager that names no window, marks
nothing and writes in exactly that moment, while nothing is selected, would be taken for the selection. A later change without a
window is left alone.

Not tested: the real clipboard and real programs (the tests use a stand-in, the number was measured in a window station of its
own), and a real MCP client.
