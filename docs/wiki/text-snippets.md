# Text snippets

**What it does.** A keyword typed in any app becomes a saved text, with `{date}`, `{time}`, `{clipboard}` and `{cursor}`. Ctrl+Z right after brings the keyword back. Off by default.

**Files.** `Services/Snippets.cs` (keyword rules, matching, placeholders), `Services/SnippetStore.cs` (`snippets.json`, import, export), `Services/SnippetHost.cs` (the hook user and the working thread), `Services/SnippetWindows.cs` (what Windows is asked), `SettingsWindow.Snippets.cs`, `Models/Features/SnippetsSettings.cs`, `App.Snippets.cs`.

**Invariants.**
- Hooks and thread exist only while the switch is on and there is a snippet.
- What is typed stays in memory, no longer than the longest keyword, and is written nowhere: log lines carry only an exception's type.
- Nothing expands unless UI Automation says the focused element is a text field that is not a password field. No answer within a second means no.
- Skipped: excluded programs, programs with more rights than Dockhaven, Dockhaven itself, full-screen apps.
- Snippet texts are in no backup, and a restore never takes the settings record.
- The hook decides one thing from memory: keep Ctrl+Z right after an expansion. Every key or click raises a turn number; work for an older turn is dropped.
- Keys another program sends never expand anything.

**Traps.**
- `ToUnicodeEx` is called with flag 4 so a waiting dead key is not used up. The character after a dead key is not guessed.
- Modifiers must be up before anything is typed: Ctrl+Backspace deletes words, Shift+arrow selects.
- Lines are typed as Shift+Enter, so a chat does not send half a message.
- A keyword may not be complete before another one has been typed to its end.

**Open.** Password prompts in a terminal cannot be detected. A read-only document counts as a text field. A keyword typed with a dead key does not expand. An app that completes or pairs characters while they are typed (address bars, code editors) can make the result or the undo differ.
