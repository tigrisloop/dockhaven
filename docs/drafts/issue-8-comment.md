DRAFT, not posted. Review, then paste into issue #8 yourself.

---

Thanks for helping test Windows 10. The 1.1.6 installer now accepts Windows 10 2004 or later (`MinVersion=10.0.19041`). Either run it, or use the portable build:

1. Clone the repo and run `dotnet publish -c Release -p:PublishProfile=WindowsPortable -o out` (needs the .NET 10 SDK).
2. Keep `out\Dockhaven Recovery.exe` handy before you start. Dockhaven hides the Windows taskbar, and Recovery brings it back.
3. Run `out\Dockhaven.exe` and try the dock, Settings, Start menu, Alt+Tab and widgets.
4. Tell us what you find with the new **Windows 10 report** issue template (Windows build from `winver`, scaling, what worked, what broke).

The full steps are in "Testing on Windows 10" in CONTRIBUTING.md. No promise yet that Windows 10 will be supported. Your reports decide whether it can be.
