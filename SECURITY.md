# Security policy

## Supported versions

Only the latest release receives security fixes. Dockhaven checks for updates from **Settings → About Dockhaven → Check for updates**.

## Reporting a vulnerability

Please do **not** open a public issue for a security problem.

Report it privately through GitHub: **Security → Report a vulnerability** on this repository
(<https://github.com/tigrisloop/dockhaven/security/advisories/new>). Include the version, what you did, and what happened. You will get a reply within a few days, and a fix or a mitigation as soon as it is ready.

## What Dockhaven does and does not do

- No telemetry, no account, no background uploads.
- It installs one keyboard hook and one mouse hook, and only while a feature that needs them is on (shortcuts, text snippets, the shortcut sheet, mouse tools, the Alt+Tab switcher, the volume keys); keystrokes are never stored or sent anywhere.
- Settings are stored in `%LOCALAPPDATA%\Dockhaven`.
- The songs you played (title, artist, album, player, cover, and the video id or file that plays them again) are kept there too, in `recent-songs`, for 30 days after the last play. They are never sent anywhere by themselves, are not part of a backup, and Settings, Lyrics deletes them. Clicking a browser song without a kept video looks it up on YouTube; a Spotify song opens Spotify's search.
- Public holidays are off until a country is chosen. Then only that country and the year are sent to Nager.Date, about once a year; the answer is limited in size and time.
- Exchange rates: one request a day to frankfurter.dev for the rate table. The request carries no personal data; the last table is kept on this PC for offline use.
- Lyrics: a song without a local .lrc file is looked up on lrclib.net by its title and artist. Answers are kept on this PC (found lyrics for 30 days after their last use) and Settings, Lyrics clears them.
- The battery health view asks Windows for a report that holds serial numbers. It is written to the temporary folder, read and deleted at once, and never logged.
- Clicking a Windows notification opens its protocol link only for ordinary schemes. Links that run diagnostics, install packages, open remote Office files, search or file paths are refused (`NotificationLinkPolicy`).
- Mars voice input is off until you download it: whisper.cpp from its GitHub release and one model from Hugging Face, each with a fixed size and SHA-256. The microphone is open only after a press of its button (60 seconds at most); the recording is turned into text on this PC, deleted, and never sent (one that a crash leaves behind is deleted when Dockhaven starts again).
- A restored settings backup is checked, stripped of commands, and written beside the real file and moved over it, so a failure never leaves a half-written file.
- Phone Link uses HTTP on the local network while a share is open. Use it on a trusted network and close the share afterward. Anyone who can read its network traffic can read the link and the files in transit.
- A settings backup you share leaves out what is personal: the note text, the calendar link, the voice-memo folder, to-dos, the recent-apps list, the Ramadan dua, tray rules that name a program path, and the text of desktop sticky notes. Pins and shortcuts stay (they are the dock). Hidden apps, chosen app categories and the wallpaper library go in without paths that name a user. Restoring a backup never switches on MCP or Mars (the Mars provider, address and model are never taken from a file), never takes a voice-memo folder or a calendar link from the file, never takes a script as a program, and takes no network path for anything (a wallpaper, a folder, an icon, a launcher entry); whatever a backup leaves out or a restore refuses stays as it is on this PC.
- Builds are not code-signed yet. Verify a download against the checksum GitHub shows for the release asset, or build from source.

## Updates

Velopack checks the public GitHub repository named in the build. Turning both update switches off disables background requests. Dockhaven checks asset names and repository URLs, rejects draft and prerelease metadata, and verifies each feed, full or delta package, and migration installer against its size and SHA-256 digest from GitHub. Downloads have size and time limits. An elevated Dockhaven asks to be reopened as a standard user before applying an update.

Per-user migration runs the verified Setup at its default install location outside the settings folder. Dockhaven checks the old uninstall registration and refuses redirected or overlapping paths. The old program closes before the new copy runs the per-user Inno uninstaller. All-users copies require explicit user action and manual removal through Windows Settings.

GitHub provides both the files and their digests. A publisher with control of a release can supply a matching digest for a modified file. Builds are unsigned until an Authenticode signing command is available during Velopack packaging. See [Code signing](docs/CODE_SIGNING.md).

## MCP server (1.1.9)

Off by default. When on, the running dock listens on a named pipe that only the current Windows user can open (network clients are denied); there is no TCP port. Each tool is off until switched on in Settings; actions can ask first; reading notification text always asks. There is no tool that runs a command or opens a path or web address; tools take ids from lists Dockhaven produced. Messages are capped (16 KB in, 64 KB out). The log keeps tool names only. See `docs/MCP.md` and `docs/THREAT_MODEL_1.1.9.md`.

## 1.1.9 review

The findings table for 1.1.9 (MCP server, Ask AI, imported settings) is in [docs/security-review-1.1.9.md](docs/security-review-1.1.9.md). Since 1.2.1 Mars replaces Ask AI ([ADR 0006](docs/adr/0006-mars.md)): keys are encrypted (DPAPI), one per host, outside backups; a restored backup never switches on the MCP server or Mars.
