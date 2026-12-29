# Mars (AI actions on selected text)

**State.** The shortcut opens the ring, the box streams the answer and reads it aloud, and Settings, Mars holds the provider, key, model, language, shortcuts and the person's own actions. With nothing selected, or an administrator window in front, the box offers to read text from the screen or to chat. After the Local Whisper download, the chat and the box's follow-up field have a microphone button. Rules and reasons: [ADR 0006](../adr/0006-mars.md).

**Files.** `Services/Ai/Mars.cs` (providers, address, "leaves the PC", how a prompt is built), `Services/Ai/AskAi.cs` (the one client `AskAiClient`, the key store `AiKeyStore`), `Models/Features/MarsSettings.cs`, `Services/SelectionGrab.cs` (selection and clipboard), `Services/SelectionDesk.cs` (the Windows calls), `Services/LinkGuard.cs`, `Services/Ai/LocalWhisper.cs` (voice input: pinned download, recording, transcription). The UI: `MarsSession.cs` (what the shortcut does), `MarsRingWindow.cs`, `MarsBoxWindow.cs`, `SettingsWindow.Mars.cs`, `MarsChatWindow.cs` (the chat), `Services/Ai/MarsSpeech.cs` (reading aloud), `Services/Ai/MarsActions.cs` (the actions, their tasks and the chat's system message), `Services/Ai/MarsLayout.cs` (where the windows go).

Each window is a thin host around a view (`MarsRingView`, `MarsBoxView`, `MarsChatView`, `MarsSettingsView`) that tests build off screen. The box and the chat are both a `MarsPanel` and share the window `MarsBoxWindow`. What reaches outside (provider, clipboard, paste, browser, voice) is handed to `MarsBoxView` in `MarsBox`; the chat gets only the provider call.

**Use.**
- `using var desk = new WindowsSelectionDesk(); var read = await SelectionGrab.GrabAsync(virtualKeyOfTheHotkey, desk);` on the window thread. A `Clipped` result must not offer "Replace selection".
- `AskAiClient.StreamAsync(settings, Mars.Ask(instruction, read.Text), onText, token)`. It does not throw; the second value is a UiText key or null. For `MarsRefused` remove the pieces already shown.
- `AskAiClient.ModelsAsync(settings, token)` fills the model list.
- `await LinkGuard.AllowedAsync(link, token)` before a link is opened or previewed; open the returned address, through `ShortcutPolicy.Allowed`.

- `await SelectionGrab.PasteAsync(window, answer, virtualKey, desk, readText)` for "Replace selection"; false when nothing was pasted, also when another text is selected there now. True only means Ctrl+V was sent: the box stays open.
- `HeldKeys.Ignore(window, isDown)` in the constructor of every window of Mars, before its own key handlers: a key that was down when it opened does nothing until it is up.
- `LocalWhisper.Shared.DeleteRecordings` runs when the dock starts and ends; `whisper-cli` is in `KillOnCloseJob.OfTheDock`.
- `MarsBoxView.Message(text, readScreen, chat)` is the box for "nothing to work on"; without the two actions it only says why (password box).
- `ScreenTextGrab.ReadRegionAsync()` gives the text of a dragged part of the screen and leaves the clipboard alone; `MarsSession.FromScreen` makes a selection of it. Then there is no window to paste into: `MarsBox.Replace` is null.
- `await MarsSpeech.SpeakAsync(text, preferredTag, token)` returns when the text is said or stopped; the value is a UiText key or null. The language comes from Windows' language detection (`elscore.dll`), the voice from the voices Windows has.
- `LocalWhisper.Shared.Installed` is null until the program and one model are there; only then does a window get `HearAsync` (a `MarsHear`) and show the microphone. `InstallAsync` and `Remove` are called from Settings, Mars only. There is no setting: the files are the setting.
- A new whisper.cpp version or model revision: change the constants in `LocalWhisper` (address, size, SHA-256 of the release asset; size and Git LFS SHA-256 of each model, not the SHA-1 list in the model repository).
- A new box key: a `BoxKey` row in `ShortcutActions`, a case in `MarsBoxView.Press`, and a recorder row in `MarsSettingsView`.

**Invariants.** Nothing is sent without an act of the person. No text or answer is logged. A key goes only to its host. An address that is not safe is refused, never replaced by the default one. After a copy or a paste made here the clipboard is put back, unless something newer is on it. A copy is taken only from the program in front and only without a privacy mark; one that names no window is taken only when it is what the copy key brought first. "Newer" is told by the clipboard sequence number read while the clipboard is held; closing after a write counts it on, so after a paste it is read in a second opening. An open window of Mars closes when the provider, the address that is used (`Mars.Address`) or the model changes (`MarsSession.CloseWhenMoved`).

**Traps.**
- A PC may have voices for one language only; the box then says so instead of reading with a wrong voice.
- A box button that runs async work from a key drops its exception: a test that presses a key must check the button's state too.
- Read the selection before any window of Mars takes the focus, and take the pointer position at the key press.
- UI Automation returns without waiting for the hotkey's keys, so a window of Mars can open while they are still down.
- Text from a program has bare CR or VT line ends: `AskAi.Lines` makes them "\n". A read is capped at `SelectionGrab.ReadChars`, twice the limit, so that a shortened text is still known as cut.
- WPF ignores the Unicode embedding marks: a left-to-right mark after a closing bracket keeps "name (host)" right in an Arabic sentence.
- `OpenClipboard` without a window makes `SetClipboardData` fail after `EmptyClipboard`, hence the message-only window.
- Ctrl+C in a terminal with nothing selected stops the running program. A terminal inside an editor window cannot be told apart.
- Tests must never send a key or open the clipboard: `ISelectionDesk` and `IClipboardApi` are the seams.
- Tests never download, open the microphone or start whisper: `LocalWhisper` takes a `HttpMessageHandler`, a recorder and a runner.
- `whisper-cli` reads its arguments in the PC's code page: it is started in the `whisper` folder with plain file names, not full paths.
- The Windows release of whisper.cpp needs the Microsoft Visual C++ runtime; without it the program ends with 0xC0000135, which is said as such.
