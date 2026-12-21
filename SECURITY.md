# Security policy

## Supported versions

Only the latest release receives security fixes. Dockhaven checks for updates from **Settings → About Dockhaven → Check for updates**.

## Reporting a vulnerability

Please do **not** open a public issue for a security problem.

Report it privately through GitHub: **Security → Report a vulnerability** on this repository
(<https://github.com/tigrisloop/dockhaven/security/advisories/new>). Include the version, what you did, and what happened. You will get a reply within a few days, and a fix or a mitigation as soon as it is ready.

## What Dockhaven does and does not do

- No telemetry, no account, no background uploads.
- Network use: Open-Meteo, MET Norway and Aladhan (weather and prayer times), place-name lookup, and GitHub (update checks and downloads, verified with SHA-256), frankfurter.app (currency rates while that widget is shown) and LRCLIB (title, artist, album and length of the song that is playing, only after lyrics are allowed; found lyrics are kept on this PC in `lyrics-cache`, up to 50 MB, and can be cleared in Settings). A low-level keyboard hook that sees only Print Screen and Win+Shift+S runs only while live glass is on; it stores nothing and blocks nothing.
- It installs a low-level keyboard hook only for Alt+Tab (when the 3D switcher is on) and the volume keys; keystrokes are never stored or sent anywhere.
- Settings are stored in `%LOCALAPPDATA%\Dockhaven`.
- Clicking a Windows notification opens its protocol link only for ordinary schemes. Links that run diagnostics, install packages, open remote Office files, search or file paths are refused (`NotificationLinkPolicy`).
- A restored settings backup is checked, stripped of commands, and written beside the real file and moved over it, so a failure never leaves a half-written file.
- Phone Link uses HTTP on the local network while a share is open. Use it on a trusted network and close the share afterward. Anyone who can read its network traffic can read the link and the files in transit.
- Builds are not code-signed yet. Verify a download against the checksum GitHub shows for the release asset, or build from source.

## MCP server (1.1.9)

Off by default. When on, the running dock listens on a named pipe that only the current Windows user can open (network clients are denied); there is no TCP port. Each tool is off until switched on in Settings; actions can ask first; reading notification text always asks. There is no tool that runs a command or opens a path or web address; tools take ids from lists Dockhaven produced. Messages are capped (16 KB in, 64 KB out). The log keeps tool names only. See `docs/MCP.md` and `docs/THREAT_MODEL_1.1.9.md`.

## 1.1.9 review

The findings table for 1.1.9 (MCP server, Ask AI, imported settings) is in [docs/security-review-1.1.9.md](docs/security-review-1.1.9.md). Ask AI stores its key encrypted (DPAPI) bound to the address it was saved for, outside backups; a restored backup never switches on the MCP server or Ask AI.
