# Stage mode, voice control, layout kit (1.2.0)

> **Removed before release (commit `ca15cf8`).** Stage mode and Voice control are not in the build; only `Services/StageRecovery.cs` remains (it puts back windows an earlier test build parked, and may be deleted once nothing writes `stage-recovery.json`). Radial menu, wallpaper scenes and the speaker badge were removed too. The two paragraphs below are history; the layout kit and the other 1.2.0 pieces are current.

**Stage mode** (`Services/StageMode.cs`, `StageLayout.cs`, `StageStrip.cs`): front window centred, others parked at x=-24000 with live DWM thumbnails in a solid strip window (DWM draws no thumbnails on see-through windows). Placements saved in memory and in `%LOCALAPPDATA%\Dockhaven\stage-recovery.json`; `RecoverAfterCrash` at start restores them. SetWindowPlacement is clamped to a display, so parking uses SetWindowPos. Off costs nothing.

**Voice** (`VoiceControl.cs`, `VoiceCommands.cs`): one hotkey press listens once; a SpeechRecognizer with a list constraint is created and disposed per press. Phrases come from pinned and running app names, verbs per language (en, tr, ar).

**Layout kit** (`DockLayoutKit.cs`): `dockhaven-spacer-<id>` / `dockhaven-separator-<id>` targets are custom shortcuts (allowed by ShortcutPolicy, never launched). Running marks: `DockApp.Indicator` drives the template in `Design/Theme.xaml`; the extra-display dock uses the same maths.

Other 1.2.0 pieces: `RamadanMode/RamadanHost`, `DockClickActions`, `DockAudioBadges`, `TrayRules`, `ThemeStudioState/ThemeStudioWindow`, `tools/add_strings.py` (adds texts to UiText, Arabic and en_keys.json; then run translate.py --missing).
