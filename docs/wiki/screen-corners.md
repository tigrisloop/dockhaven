# Rounded screen corners

**What it does.** Off by default (Settings, Appearance). On, every display gets four black quarter-circle windows in its corners, radius 1
to 100 in WPF units, scaled by that display's DPI.

**Files.** `CornerWindows.cs` (geometry, timer and window handling), `native/src/corner.rs` (the native windows and their picture), `SettingsWindow.ScreenCorners.cs`, `Models/Features/ScreenCornersSettings.cs`,
`Tests/CornerGeometryTests.cs`. The app owns the windows (`App.xaml.cs`), so they work with the full and the compact dock. The place in
Settings is in the full dock's Settings window only, as for every feature place.

**Invariants.**
- Click-through, never focused, no taskbar button, not in Alt+Tab, left out of screen captures (`WDA_EXCLUDEFROMCAPTURE`). Hot corners read
  the pointer's position, not a window's mouse events.
- They stand on the whole display, not on the work area.
- Off: no window, no timer, no listener.
- On: one timer of one second. It asks `FullScreen.AppInFront` (a question; Windows has no event for every kind of full-screen app), hides
  or shows the corners and puts them on top again without the focus. It is the one timer that goes on while the corners are hidden for a
  full-screen app. It stops while the session is locked or the display is off.
- `WM_DISPLAYCHANGE` and `WM_DPICHANGED` place them again. `MinimizeGuard` watches each one.

**Native since 1.2.1.** The four windows of a display are plain layered windows made by `dockhaven_native.dll`, not WPF windows: no
render target and no GDI object stays. They are therefore not in `Application.Windows`; a check looks them up by the class name
`DockhavenCorner`. Close requests are refused, and a minimize or a display change calls back into `CornerWindows`. `tools/build-native.ps1`
builds the DLL (MSVC if present, else Rust's GNU toolchain with its bundled linker).

**Traps.** A test that sends `WM_DPICHANGED` must pass a real DPI and rectangle: WPF reads the rectangle.
