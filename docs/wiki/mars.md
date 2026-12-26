# Mars (AI actions on selected text)

**State.** The parts underneath exist: reading the selection, the link guard, the provider client and the keys. No window or hotkey opens them yet, so the feature cannot be used. Rules and reasons: [ADR 0006](../adr/0006-mars.md).

**Files.** `Services/Ai/Mars.cs` (providers, address, "leaves the PC", how a prompt is built), `Services/Ai/AskAi.cs` (the one client `AskAiClient`, the key store `AiKeyStore`), `Models/Features/MarsSettings.cs`, `Services/SelectionGrab.cs` (selection and clipboard), `Services/SelectionDesk.cs` (the Windows calls), `Services/LinkGuard.cs`.

**Use.**
- `using var desk = new WindowsSelectionDesk(); var read = await SelectionGrab.GrabAsync(virtualKeyOfTheHotkey, desk);` on the window thread. A `Clipped` result must not offer "Replace selection".
- `AskAiClient.StreamAsync(settings, Mars.Ask(instruction, read.Text), onText, token)`. It does not throw; the second value is a UiText key or null. For `MarsRefused` remove the pieces already shown.
- `AskAiClient.ModelsAsync(settings, token)` fills the model list.
- `await LinkGuard.AllowedAsync(link, token)` before a link is opened or previewed; open the returned address, through `ShortcutPolicy.Allowed`.

**Invariants.** Nothing is sent without an act of the person. No text or answer is logged. A key goes only to its host. An address that is not safe is refused, never replaced by the default one. The clipboard is put back after every copy made here.

**Traps.**
- `OpenClipboard` without a window makes `SetClipboardData` fail after `EmptyClipboard`, hence the message-only window.
- Ctrl+C in a terminal with nothing selected stops the running program. A terminal inside an editor window cannot be told apart.
- Tests must never send a key or open the clipboard: `ISelectionDesk` and `IClipboardApi` are the seams.
