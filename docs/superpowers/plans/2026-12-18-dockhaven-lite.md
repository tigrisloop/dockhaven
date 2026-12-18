# Dockhaven Lite implementation plan

Dockhaven Lite is a portable Windows 10 and 11 x64 dock derived from Dockhaven 1.2.0's core dock behavior. It uses Rust and native Win32 controls. The Lite profile is stored separately in LocalAppData.

- [x] Implement pinned executables, running-window tracking, launch and switch, and a native dock menu.
- [x] Implement edge placement, auto-hide, and compact mode using native controls and system colors.
- [x] Verify settings and dock behavior, then measure a release build with a constrained CPU and memory profile. Record the Windows versions and environments actually tested.
