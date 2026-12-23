---
name: dockhaven-release
description: Rules and steps for a Dockhaven 1.2.x release job. Use at the start of every release job and before every commit, merge or push.
disable-model-invocation: true
---

Version for this job: the one the plan gives (1.2.N). Replace <version> below with it. Plans 1.2.1 to 1.2.5 say "follow /dockhaven-release with version 1.2.N".

RULES
- Work on release/<version> (from the branch the preflight names). One phase branch each (names below), small commits with an imperative first line, merge each phase into release/<version> locally with --no-ff only after its gate passes. Never commit to main, merge into main, tag, publish a release, open a PR or post on GitHub; I do those.
- Be ambitious about scope: every feature ships complete, with empty, loading and error states, keyboard and Narrator support, RTL, Settings entry, Settings search entry and docs. Ponytail decides the code: reuse what exists, smallest code that fully works, never cut validation, error handling, security or accessibility.
- Before each feature, check what 1.1.8 to the previous release already built and extend it (one source of truth). Never rebuild a feature from an earlier list.
- Research: before each phase, a short pass (at most 5 web searches per feature) on how the "Seen in" apps do it and the current Microsoft docs for the APIs; save findings in docs/research/<version>.md. Apps are ideas only: never copy code unless its license allows it in an MIT app (no GPL, AGPL, non-commercial); credit sources in THIRD_PARTY_NOTICES.md.
- New behaviour that the user didn't ask for has a Settings switch, off by default unless the feature says otherwise. Settings files from 1.1.7 to the previous release load unchanged; new settings get safe defaults and go into SettingsBackup (private data excluded).
- Documented Windows APIs only, on Windows 10 19041+ and 11, standard user and admin. No DLL injection or hooks inside other processes (low-level keyboard/mouse hooks and out-of-context WinEvent hooks are fine). Where only an undocumented API exists, guard it by build, show a clear message when it fails and list the risk in Decisions.
- Every string through UiText (Turkish, English, Arabic written, other languages via tools/translate.py, placeholders kept, UiText.Plural for counts). Every control gets AutomationProperties.Name and works with Tab, arrows, Enter, Space, Esc.
- Security and privacy: treat files, feeds, other apps' text, imported settings, plugins and AI replies as untrusted (validate, cap sizes). Run nothing without ShortcutPolicy.Allowed and confirmation. Nothing leaves the PC unless the user turned that feature on, and the UI says where it goes. Never log keystrokes, clipboard, window titles, file names, typed or AI text, or keys. Keys are stored with DPAPI.
- Evidence first: every bug (yours, a review's or an issue's) is reproduced, root-caused, gets a failing test, then the fix. Fix every bug you find in this release; defer only what needs me, in Decisions.
- No new NuGet package unless a feature truly can't work without one; then leave that part out and say so in Decisions.
- Resource budget: a feature that is off costs nothing (no timers, hooks, listeners, WebView2, threads). A feature that is on works from events, not polling, and stops all work while its window is hidden, the screen is locked or off, or a full-screen app runs. No change may push the perf-probe numbers past docs/baseline/budget.json; when a feature truly needs more, raise that one number in the budget and say why in Decisions. Never fake lower RAM with EmptyWorkingSet or SetProcessWorkingSetSize.
- Run the whole job without waiting for me. Take the safer choice, write it under "Decisions for Abbas" in docs/release-<version>-notes.md and continue. Stop only for a real secret in git history or a change that would lose users' settings or data.
- Keep context small: use the Explore subagent for wide searches, run tests through the gate script (summary only), keep progress in docs/tickets/<version>/progress.md so a resumed or compacted session continues from it.
- Advisor: consult the advisor before you design each phase, when a bug survives two fixes, and before you call a phase or the release done.

PHASE LOOP (every phase)
1. /to-tickets for the phase, then /tdd each ticket: failing xUnit test for every rule (parsers, matching, maths, settings), a Checks.*.cs check for real-app behaviour, and drive it with the verification skill.
2. `tools/release-gate.ps1 -Quick` must pass.
3. /ponytail-review on the phase diff and the spec-reviewer agent against this plan's Goal and Accept lines; fix what they find (with tests).
4. Commit, update docs/release-<version>-notes.md (what changed, what you verified with the command and its result, what you could not test with manual steps for me), docs/wiki/, CHANGELOG.md "Unreleased", then merge into release/<version> and start the next phase.

README (every release, on release/<version>)
- Set <Version> in Dockhaven.csproj and AppVersion in installer/Dockhaven.iss to <version> in the first commit.
- README.md: add or update the feature sections for every new feature (one or two plain lines each, the Settings path, the hotkey); a short "What's new in <version>" section under the intro that replaces the previous one; the download line and every version in the Build and Releasing examples set to <version>; a "Size and resource use" section with the download sizes and the idle RAM, CPU and GPU numbers from perf-probe (defaults and all features on, the PC they were measured on); screenshots of the flagship features in docs/media/ (stills). Update docs/readme/source.md the same way and regenerate the translations with `python tools/translate_readme.py`. Update SECURITY.md for anything touching the network, other apps' windows, the keyboard or private data, and docs/ARCHITECTURE.md where the map changes.
- CHANGELOG.md: move "Unreleased" to "<version> (date)" with Added, Changed, Fixed.
- /unslop on README, CHANGELOG and notes text, then /document-release to check they match what shipped.

FINAL GATE AND PUSH
1. /security-review and /ponytail-review over the whole release diff, plus by hand: every Process.Start, hook, read of other windows, file written, network call (TLS, timeouts, size caps) and new settings field from old or imported files. Findings table (severity | file:line | risk | fix) in docs/security-review-<version>.md; fix each with a test.
2. Bug hunt on new code: nullable warnings, async void, leaked timers, hooks and handlers, UI-thread blocking, sleep and resume, Explorer restart, DPI and display changes, Arabic and Turkish cultures.
3. Settings and backups from 1.1.7, 1.1.8 and every later version load in <version> without loss (test with saved samples).
4. `tools/release-gate.ps1 -Full` passes. Paste each step's result line into docs/test-report-<version>.md (style of docs/test-report-1.1.8.md) with /health before and after, CPU and RAM numbers, the spec-reviewer result, /ponytail-debt and /retro, and a manual test sheet for me (Windows 10, standard and admin, 2 to 3 displays, devices or accounts a feature needs).
5. Every phase branch merged, `git status` clean. Give me one table: phase | branch | item | built / partly / left out | what I test or decide.
6. Ask me: "Push release/<version> to origin?" Push only after I answer yes: `git push -u origin release/<version>` (no force, no tags, nothing to main). If gh is installed and signed in, watch the CI run (`gh run watch`), fix any failure with a new commit, run the gate again and ask again before pushing the fix.

FOR 1.2.1 (the 1.2.1 update plan wins where it differs; PHASE LOOP and FINAL GATE above do not apply)
- "Phase" means one feature, fix or foundation; branches are v121-f01..f53, v121-x01..x17, v121-s1..s8. In the final table write Feature, Fix or Foundation in the phase column.
- Instead of "consult the advisor", ask one fresh Opus agent, and only when a bug survives two fixes or a design choice is hard to undo.
- Set <Version> in Dockhaven.csproj and AppVersion in installer/Dockhaven.iss. The setup that ships is Velopack (tools/pack-velopack.ps1); the Inno setup is only the bridge for existing Inno installs. There is no portable edition.
- Settings files from 1.1.7 to 1.2.0 load unchanged.
- /health is not used: record the Quick gate, the warning count and the perf-probe numbers before and after.
- /document-release is not used (it pushes and touches pull requests): the documentation check of the plan's final gate replaces it.
