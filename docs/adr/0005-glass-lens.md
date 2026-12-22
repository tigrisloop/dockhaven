# ADR 0005: Glass style "Lens"

Status: accepted (1.1.9). Off by default; "Classic" glass stays the default.

**Decision.** The dock's live glass already copies the screen behind the dock every 125 ms with the dock excluded from capture (`SetWindowDisplayAffinity`, `WDA_EXCLUDEFROMCAPTURE`). The lens reuses that capture. The copy goes through a pixel shader (`Assets/Shaders/Lens.hlsl`) that bends the dock's edges toward the inside, splits red/green/blue slightly, draws a thin bright rim and applies a dark veil. The result is one picture used as the dock's background, so icons and text are never inside the effect.

**Update 2026-12-22.** The dock is no longer hidden from capture, and a plain screen copy does contain the dock on Windows 11, so the glass showed itself. Both looks now draw what is behind the dock from the desktop and the windows below it (`ScreenGlass.Behind` and `ScreenGlass.Copy`, `PrintWindow`).

**Why a shader on a rendered picture, not on the dock.** A WPF effect on the dock would also bend the icons. Rendering the picture first keeps the effect on the glass only.

**Shader compile.** There is no Windows SDK `fxc.exe` on the build PC and no package is wanted. `tools/compile_shader.ps1` calls `d3dcompiler_47.dll` (part of Windows) and writes `Assets/Shaders/Lens.ps`, which is committed and embedded. Pixel shader 2.0 is used so WPF can also run it in software when no GPU path exists.

**Capture choice.** Windows.Graphics.Capture needs a consent border or an app picker on some builds and a new API surface; a DWM thumbnail cannot be post-processed. The existing GDI copy with capture exclusion works on Windows 10 and 11 and is already used by the live glass.

**Readability.** The veil is never weaker than 62 percent (80 percent when a window is maximised behind the dock): white icons and text keep at least 4.5:1 contrast over pure white behind the dock (unit test). The rim is a thin line, not the body.

**Fallback.** High contrast, battery saver, Solid glass quality or a failed capture use the Classic glass, with a message once.

**Cost.** A frame is only redrawn when the pixels behind the dock changed. Measured by `--check` on the development PC while it was busy: about 18 percent of one core with the lens against about 14 percent with Classic glass (the check PC was not idle, so both numbers include its own activity). Software shader at 8 updates a second; not measured on Windows 10 or on other GPUs.

**Rejected.** Shader on the whole dock; per-frame GPU capture; ps_3_0 (no software path).
