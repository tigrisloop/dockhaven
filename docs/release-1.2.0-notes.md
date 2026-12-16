# Dockhaven 1.2.0 release notes: The dock, reimagined

Built from `main` at 1.1.9 (tag v1.1.9). Branch `release/1.2.0`.

## Decisions for Abbas

1. 1.1.9 is already in `main` and tagged, so 1.2.0 starts from `main`.
2. Unanswered 1.1.9 decisions that touch this release: Azkar hadith sources (1.1.9 item 5), Restoring a backup removes the `Mcp` and `AskAi` settings (1.1.9 item 8). Neither blocks 1.2.0.
3. Fixed on the way: the test host hang (`TransferList.Update` waited on a dispatcher thread that no longer ran). Test: `UpdateDoesNotHangWhenTheApplicationThreadHasEnded`.

## Phase 0 audit

| # | Feature | Status | Builds on | Files | Plan |
|---|---|---|---|---|---|
| 1 | Stage mode | missing (DWM thumbnails exist only in the preview code) | Alt+Tab preview, NativeWindowTracker | Services/WindowThumbnailPreview.cs, Services/NativeWindowTracker.cs | new Services/StageMode.cs |
| 2 | Voice control | missing (no SpeechRecognition use) | none | new Services/VoiceControl.cs | list grammar from pinned + running apps |
| 3 | Theme Studio + 8 themes | partly (theme files, ThemeFile.cs, ThemeStyles.cs, ThemeManager.cs, gallery) | 1.1.8 theme files | SettingsWindow.AppearanceGallery.cs, SettingsWindow.ThemeFiles.cs | live editor + WCAG check |
| 4 | Tray icon manager | partly (TrayHost lists icons with Hidden flag, TrayWidget) | TrayHost | Services/TrayHost.cs, Widgets/TrayWidget.cs | rules keyed by GUID or path |
| 5 | Per-app mute | partly (AudioSessions has Muted and Playing) | AudioSessions | Services/Widgets/AudioSessions.cs, DockWindow.cs | speaker badge on dock icon |
| 6 | Dock layout kit | partly (indicators in DockWindow.cs, ThemeStyles.cs) | existing dock items | DockWindow.cs, DockSettings.cs | spacer item kind, indicator styles |
| 7 | Dock click actions | partly (middle-click handling in dock) | dock click code | DockWindow.Actions.cs | action map per modifier |
| 8 | Ramadan mode | partly (Hijri.cs has DaysUntil, Format; PrayerTimes) | Hijri, PrayerSchedule, NextPrayer | Services/Hijri.cs, Island | pure time maths + island row |
