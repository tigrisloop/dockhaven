# ADR 0004: Ask AI about this window

Status: replaced by [ADR 0006](0006-mars.md) (1.2.1)

**Decision.** Alt+Shift+A reads the text of the window in front through UI Automation, shows exactly that text (editable) and a question box, and sends only when the user clicks Send. The answer is shown in a read-only box. Off by default; the hotkey does nothing until it is switched on in Settings.

**Provider.** The user's own API key for an OpenAI-compatible service (https only), or a server on this PC such as Ollama (http allowed only for localhost). Dockhaven creates no account and ships no key. A screenshot option was left out: text only keeps what leaves the PC readable and checkable.

**What leaves the PC.** The system line, the question and the text shown in the preview. Password boxes are skipped. A private browser window gets a warning. Text is capped at 12,000 characters. Nothing is sent without the click.

**Key.** Encrypted with DPAPI for the current Windows user in `ai-key.bin`, separate from `settings.json`, so it is in no backup or export. The key is saved with its host and is sent only to that host, so an address changed by an imported file gets no key; the preview shows the destination. Never logged. The log keeps only "answered" or "failed (reason)".

**Prompt injection.** The window text may say anything. The request tells the model to treat it as data, but the real protection is that the answer is only text in a read-only box: nothing from it is run, opened, pasted or turned into a tool call. It is a different thing from the MCP server (ADR 0002): MCP lets an outside AI app act on the dock; Ask AI lets the user send one window's text out and read one answer. They share no code, switch or permission, and Ask AI gives the AI no tools.

**Network rules.** https for remote hosts; no redirects (a redirect could carry the key to another host); 30 s timeout; response capped at 256 KB; a bad key, a missing model, a busy service, a timeout and an empty answer each give a clear message.

**Rejected.** Sending the screenshot; a streaming answer; letting the answer fill the clipboard or start a command.
