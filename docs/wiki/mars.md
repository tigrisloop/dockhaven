# Mars (AI actions on selected text)

**State.** The shortcut opens the ring, the box streams the answer, and Settings, Mars holds the provider, key, model, language, shortcuts and the person's own actions. Not there yet: OCR when nothing is selected, the chat window, reading aloud (two more box keys) and Local Whisper. Rules and reasons: [ADR 0006](../adr/0006-mars.md).

**Files.** `Services/Ai/Mars.cs` (providers, address, "leaves the PC", how a prompt is built), `Services/Ai/AskAi.cs` (the one client `AskAiClient`, the key store `AiKeyStore`), `Models/Features/MarsSettings.cs`, `Services/SelectionGrab.cs` (selection and clipboard), `Services/SelectionDesk.cs` (the Windows calls), `Services/LinkGuard.cs`. The UI: `MarsSession.cs` (what the shortcut does), `MarsRingWindow.cs`, `MarsBoxWindow.cs`, `SettingsWindow.Mars.cs`, `Services/Ai/MarsActions.cs` (the actions and their tasks), `Services/Ai/MarsLayout.cs` (where the windows go).

Each window is a thin host around a view (`MarsRingView`, `MarsBoxView`, `MarsSettingsView`) that tests build off screen. What reaches outside (provider, clipboard, paste, browser) is handed to `MarsBoxView` in `MarsBox`.

**Use.**
- `using var desk = new WindowsSelectionDesk(); var read = await SelectionGrab.GrabAsync(virtualKeyOfTheHotkey, desk);` on the window thread. A `Clipped` result must not offer "Replace selection".
- `AskAiClient.StreamAsync(settings, Mars.Ask(instruction, read.Text), onText, token)`. It does not throw; the second value is a UiText key or null. For `MarsRefused` remove the pieces already shown.
- `AskAiClient.ModelsAsync(settings, token)` fills the model list.
- `await LinkGuard.AllowedAsync(link, token)` before a link is opened or previewed; open the returned address, through `ShortcutPolicy.Allowed`.

- `await SelectionGrab.PasteAsync(window, answer, virtualKey, desk)` for "Replace selection"; false when nothing was pasted.
- `MarsBoxView.Message(text)` is the box for "nothing to work on"; OCR and chat go there.
- A new box key: a `BoxKey` row in `ShortcutActions`, a case in `MarsBoxView.Press`, and a recorder row in `MarsSettingsView`.

**Invariants.** Nothing is sent without an act of the person. No text or answer is logged. A key goes only to its host. An address that is not safe is refused, never replaced by the default one. The clipboard is put back after every copy made here.

**Traps.**
- Read the selection before any window of Mars takes the focus, and take the pointer position at the key press.
- WPF ignores the Unicode embedding marks: a left-to-right mark after a closing bracket keeps "name (host)" right in an Arabic sentence.
- `OpenClipboard` without a window makes `SetClipboardData` fail after `EmptyClipboard`, hence the message-only window.
- Ctrl+C in a terminal with nothing selected stops the running program. A terminal inside an editor window cannot be told apart.
- Tests must never send a key or open the clipboard: `ISelectionDesk` and `IClipboardApi` are the seams.
