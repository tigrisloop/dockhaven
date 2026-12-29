# Picture in picture

**What it does.** A live, croppable picture of any window in a corner, always on top, with opacity and click-through (item 27). Opened from the dock icon's menu (next to Always on top) or by a shortcut the person records; at most 4 windows.

**Files.** `Services/PipGeometry.cs` (pure: size, place, chosen area, the thumbnail's source rectangle), `Services/PipHost.cs` (which windows are pinned, window events, lock state), `Services/PipMenu.cs` (the items of the dock menus and of the picture's own menu), `PipWindow.cs` (the window and its DWM thumbnail), `App.Pip.cs` (the Windows calls, choosing an area), `App.Hud.cs` (short messages of the whole app while the full dock is not there), `SettingsWindow.Pip.cs` (help and the two shortcut rows). The area is chosen with the one screen picker (`ScreenCapture.PickAreaAsync` in `Services/ScreenCapture.cs`).

**Invariants.**
- Nothing pinned: no hook, listener or timer. The window events and the lock state are heard from the first pinned window to the last.
- Nothing is saved: no setting, no window title in a file or log, no click-through after a restart.
- The thumbnail is dropped while the source is minimized or hidden, the session is locked, the display is off or the picture's window is hidden.
- "Closed" is a window that no longer exists (destroy event, and a look at all sources when another window comes to the front). Cloaked or on another desktop is not closed.
- A click-through picture has a way back in every dock menu (icon and background, all pinned windows listed) and by the shortcut.

- A change of display, scale or work area puts a picture back into its corner; a dragged one is only brought inside the work area.
- `Ui.ShowHud` must always lead somewhere: the full dock takes `Ui.HudHandler` while it is open, `App.TakeMessages` otherwise. A non-null handler does not mean the full dock is there.
- The closing note keeps the title short (`PipHost.Short`): the full dock's card is one line.

**Traps.**
- A window that moves to a display with another scale is resized by Windows on the way: move it there first, then give it its size.
- The source rectangle of a thumbnail is counted from the window's rectangle (invisible border included), but `DwmQueryThumbnailSourceSize` gives the size of the visible frame. Measured 2026-12-26 on an own test window.
- WPF takes `WS_EX_LAYERED` off a window without per-pixel transparency, without which there is no opacity and no click-through. A comctl32 subclass puts it back after WPF's own handling; `HwndSource.AddHook` did not keep it.
- A window with per-pixel transparency cannot show a DWM thumbnail.
- A dock menu lists all pinned windows on purpose: the dock icon's window may not be the one that is pinned.
- The note that a source window closed is nobody's request, so it is dropped while a full-screen app is in front.
