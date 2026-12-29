# Text snippets

**What it does.** A keyword typed in any app becomes a saved text, with `{date}`, `{time}`, `{clipboard}` and `{cursor}`. Ctrl+Z right after brings the keyword back. Off by default.

**Files.** `Services/Snippets.cs` (keyword rules, matching, placeholders), `Services/SnippetStore.cs` (`snippets.json`, import, export), `Services/SnippetHost.cs` (the hook user and the working thread), `Services/SnippetWindows.cs` (what Windows is asked), `SettingsWindow.Snippets.cs`, `Models/Features/SnippetsSettings.cs`, `App.Snippets.cs`.

**Invariants.**
- Hooks and thread exist only while the switch is on and there is a snippet.
- What is typed stays in memory, no longer than the longest keyword, and is written nowhere: log lines carry only an exception's type.
- Nothing expands unless UI Automation says the focused element is no password field and can be written to: a text box that is not read-only, or anything else that says it is not read-only. No answer within a second means no.
- Ctrl+Z never erases what is not from the snippet: where that is not sure, it is left to the app. That includes any text with a sign made of several code points (combining marks, joined emoji, flags).
- Whatever is saved or exported is read back (16 MB, more than 500 snippets of 5000 characters take).
- Skipped: excluded programs (a Store app goes by the program inside its frame), programs with more rights than Dockhaven, Dockhaven itself, full-screen apps.
- Snippet texts are in no backup, and a restore never takes the settings record.
- The hook decides one thing from memory: keep Ctrl+Z right after an expansion. Every key or click raises a turn number; work for an older turn is dropped.
- Keys another program sends never expand anything.

**Traps.**
- `ToUnicodeEx` is called with flag 4 so a waiting dead key is not used up. The character after a dead key is not guessed.
- Modifiers must be up before anything is typed: Ctrl+Backspace deletes words, Shift+arrow selects.
- Lines are typed as Shift+Enter, so a chat does not send half a message. Excel leaves the cell on that: there it is Alt+Enter.
- The last line ends of the clipboard are dropped: a copied line or cell ends in one, which would send a search box off.
- A browser may answer the first question with its read-only page root, before it knows its fields. That is why a read-only element is no answer.
- Right-to-left text runs the arrows the other way: with right-to-left letters the cursor stays at the end, and with a right-to-left keyboard installed Ctrl+Z is left to the app once the cursor was moved.
- Some keyboards compose what appears from plain letters (Chinese, Japanese, Korean, Vietnamese, Yi, Amharic, Tigrinya, and the phonetic ones for Indian languages and Nepali): nothing expands there. The other layouts of India and Nepal type their own script and work.
- A keyword may not be complete before another one has been typed to its end.

**Open.**
- Password prompts in a terminal cannot be detected.
- A field that does not say whether it can be written to gets nothing, unless it is a plain text box.
- A new line in a one-line web form field sends the form, with Shift held too. In a web spreadsheet (Google Sheets) it leaves the cell, and the next line lands in another one. Keep snippets for such fields to one line.
- LibreOffice Calc wants Ctrl+Enter inside a cell, and Writer makes a page break of that; both run as the same program, so Calc gets Shift+Enter too.
- A keyword typed with a dead key does not expand.
- An app that rewrites or pairs characters while they are typed (autocorrect, address bars, code editors) can make the result differ, and then Ctrl+Z may erase the wrong number of characters.
