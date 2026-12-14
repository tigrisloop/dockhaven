# Glass audit (1.1.6, stream B)

Setting: `GlassQuality` in the dock settings (0 Full glass, default and the current look; 1 Frosted; 2 Solid), shown under Settings > Appearance and applied live. `GlassQuality.Effective` drops to Solid when Windows transparency is off, high contrast or battery saver is on. A failed screen capture is not a global switch: each surface that captures keeps its own solid fallback (`?? GlassLook.Frost`, or its theme material).

Shared values are named resources in `Design/Theme.xaml` (`SurfaceTint`, `SurfaceTintBrush`, `SurfaceBorderBrush`, `SurfaceShadowColor`, `SurfaceCornerRadius`, `SurfaceTintOpacity`). `Services/GlassQuality.cs` writes the chosen level over them, and `ThemeManager.SetSurfaceOpacity` also uses the level to set the alpha of the five shared materials below. Dense-text surfaces keep text at 4.5:1 or better on a white, black, grey, yellow or blue backdrop (`Tests/GlassQualityTests.cs`, dark and light, all three levels; the focus ring is checked at 3:1).

| Surface | Uses today | Follows GlassQuality |
|---|---|---|
| Dock (both editions) | `DockMaterial`, `GlassLook.Dock` wallpaper glass, live capture (`MainWindow.DockGlass.cs`, `ScreenGlass`) | Yes. Frosted: no live capture, denser material. Solid: no wallpaper glass, opaque material |
| Top bar | `DockMaterial` or `GlassLook.Frost` | Yes (Frost is skipped when Solid) |
| Island | Hard-coded `#EE0B0B0E` (`IslandWindow.cs`) | No. Already 93% dense; left alone |
| Widgets, popups, Quick Search card, banners, USB toast, transfer card | `WidgetPopupFill`, `PanelFrostTint` | Yes (alpha floor, opaque when Solid) |
| Context menus, Start, Volume HUD, Settings combo lists | `MenuMaterial` | Yes |
| Settings, About (inside Settings), Files, dialogs (`GlassDialog`), city picker, compact Settings | `SettingsGlassMaterial` + `SettingsBackdrop` (Windows 11 acrylic) | Yes. Solid also skips the acrylic backdrop for windows opened later |
| Notification centre and banner, Control Center (`EdgePanel`) | `PanelFrostTint`, `WidgetPopupFill`, `DockMaterial` | Yes |
| Alt+Tab grid | `SurfacePopup` (opaque) | Already solid |
| Alt+Tab Flip and other 3D styles | Hard-coded `#B8` scrim behind the cards | No. A scrim, not a text surface |
| All Apps overlay | `GlassLook.Surface` + `ScreenGlass` (`AppGrid.cs`, owned by another stream) | No |
| Desktop widget cards | `DeskCardFace` wallpaper glass | No (outside this task) |

Known limits: styles other than Glass bring their own surface colours, so only the Glass style (dark and light) is covered by the contrast test; the alpha floors still apply to every style. The test checks the colours, not a photograph; a pass over a white page does not replace looking at the real screen.
