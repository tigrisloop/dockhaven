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
- Network use: Open-Meteo, MET Norway and Aladhan (weather and prayer times), place-name lookup, and GitHub (update checks and downloads; see "Updates" below), frankfurter.app (currency rates while that widget is shown) and LRCLIB (song title and artist, only after lyrics are allowed). A low-level keyboard hook that sees only Print Screen and Win+Shift+S runs only while live glass is on and the dock can be hidden from screen capture; live glass is on by default (Glass theme, Full quality, no battery saver), so by default the hook is installed. It reads the key code only, stores nothing and blocks nothing; its only job is to show the dock in screenshots.
- Low-level keyboard hooks exist only for Alt+Tab (when the 3D switcher is on), and the volume keys; keystrokes are never stored or sent anywhere.
- Settings are stored in `%LOCALAPPDATA%\Dockhaven`.
- The songs you played (title, artist, album, player, cover, and the video id or file that plays them again) are kept there too, in `recent-songs`, for 30 days after the last play. They are never sent anywhere by themselves, are not part of a backup, and Settings, Lyrics deletes them. Clicking a browser song without a kept video looks it up on YouTube; a Spotify song opens Spotify's search.
- Clicking a Windows notification opens its protocol link only for ordinary schemes. Links that run diagnostics, install packages, open remote Office files, search or file paths are refused (`NotificationLinkPolicy`).
- A restored settings backup is checked, stripped of commands, and written beside the real file and moved over it, so a failure never leaves a half-written file.
- Phone Link uses HTTP on the local network while a share is open. Use it on a trusted network and close the share afterward. Anyone who can read its network traffic can read the link and the files in transit.
- A settings backup you share leaves out what is personal: the note text, the calendar link, the voice-memo folder, to-dos, the recent-apps list, the Ramadan dua, tray rules that name a program path, and the text of desktop sticky notes. Pins and shortcuts stay (they are the dock). Restoring a backup never switches on MCP or Ask AI, never accepts a script or network path as a program, and clears the voice-memo folder and the calendar link.
- Builds are not code-signed yet. Verify a download against the checksum GitHub shows for the release asset, or build from source.

## Updates

Automatic install is on by default for every install, per-user and all-users (switch it off in Settings, App options, or About). The installer is not code-signed, so the SHA-256 check below proves integrity against GitHub's listing, not who published it. For an installed copy Dockhaven reads the latest release from GitHub's API, accepts only a public, non-draft, newer version of the exact asset name, and checks size (at most 256 MB) and a SHA-256 while downloading and again before setup starts.

What that proves: the file is the one GitHub lists for that release, unchanged in transit. What it does **not** prove: who published it. The checksum comes from the same release as the installer, and the installer is not code-signed (see [docs/CODE_SIGNING.md](docs/CODE_SIGNING.md)), so anyone who can publish to the repository's releases (a stolen token, a hijacked account) can publish an installer and a matching checksum. With automatic install on, per-user installs run it without a prompt; all-users installs show only Windows' administrator prompt, which names no verified publisher. If you answer No to that prompt, that version is not tried again automatically.

Dockhaven does not check an Authenticode signature yet. A check that accepts unsigned files adds nothing against this attack, and requiring a signature before there is one would block every update, so signature pinning will arrive together with code signing. Until then: protect the GitHub account (two-factor sign-in), and keep automatic install off if you cannot accept this risk.

## MCP server (1.1.9)

Off by default. When on, the running dock listens on a named pipe that only the current Windows user can open (network clients are denied); there is no TCP port. Each tool is off until switched on in Settings; actions can ask first; reading notification text always asks. There is no tool that runs a command or opens a path or web address; tools take ids from lists Dockhaven produced. Messages are capped (16 KB in, 64 KB out). The log keeps tool names only. See `docs/MCP.md` and `docs/THREAT_MODEL_1.1.9.md`.

## 1.1.9 review

The findings table for 1.1.9 (MCP server, Ask AI, imported settings) is in [docs/security-review-1.1.9.md](docs/security-review-1.1.9.md). Ask AI stores its key encrypted (DPAPI) bound to the address it was saved for, outside backups; a restored backup never switches on the MCP server or Ask AI.
