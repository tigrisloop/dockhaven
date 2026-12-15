# Dockhaven theme files

A theme file is a small JSON file that holds the colours of one look. Share it, and others import it from
**Settings → Appearance → Import theme…**. They see it on the real dock first and choose **Keep** or **Undo**;
nothing is saved until they keep it.

```json
{
  "format": "dockhaven-theme",
  "version": 1,
  "name": "Night Garden",
  "base": "dark",
  "dockTop": "#FF1B2A22",
  "dockBottom": "#FF101A15",
  "tile": "#FF24382D",
  "tileStroke": "#33FFFFFF",
  "text": "#FFF2FFF6",
  "textSecondary": "#FFA9C7B5",
  "accent": "#FF7BE0A1",
  "popup": "#FF15221B",
  "edge": "#44FFFFFF"
}
```

## Rules (all checked on import, and again every time the settings load)

- At most 16 KB, UTF-8 JSON. Fields this version does not know are ignored (never acted on); a field written twice refuses the file.
- `format` is `dockhaven-theme`; `version` is `1`. A newer version says "update Dockhaven" instead of guessing.
- `name`: 1 to 40 characters; control and direction-changing characters are removed.
- `base`: `dark` or `light` (which palette the look sits on).
- Colours: `#RRGGBB` or `#AARRGGBB`.
- `dockTop`, `dockBottom`, `tile` and `popup` carry text, so their alpha must be at least `CC`; `text` must be fully opaque.
- `text` needs a contrast of at least 4.5:1 on each of those four surfaces (on black and on white behind them);
  `textSecondary` at least 3:1 and `accent` at least 2:1 on `dockBottom` and `popup`.
- A theme only sets colours. It cannot run anything, load a file or open an address.
- Up to 12 imported themes are kept. The same file imported twice is the same theme (its id comes from its content).

**Export theme…** writes the look you have selected in this format (Glass has no fixed colours, so it cannot be exported).
