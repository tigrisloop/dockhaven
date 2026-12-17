"""Dev tool (not shipped): shrinks the two bundled font families to the scripts Dockhaven draws itself.
Needs `pip install fonttools`. Run from the repo root; keeps every OpenType feature and the OFL notices.
Other scripts (CJK, Thai, Devanagari, Bengali, Hebrew...) use the Windows fonts, as before."""
import pathlib, sys
from fontTools import subset

FONTS = pathlib.Path(__file__).resolve().parent.parent / "Assets" / "Fonts"
RANGES = {
    "Inter": "U+0000-024F,U+0300-036F,U+0370-03FF,U+0400-052F,U+1E00-1EFF,U+2000-206F,U+20A0-20CF,U+2100-218F,U+2190-21FF,U+2200-22FF,U+2300-23FF,U+25A0-25FF,U+2600-26FF",
    "NotoSansArabic": "U+0000-007F,U+00A0,U+00AB,U+00BB,U+0600-06FF,U+0750-077F,U+08A0-08FF,U+2000-206F,U+25CC,U+FB50-FDFF,U+FE70-FEFF",
}
for family, unicodes in RANGES.items():
    for path in sorted(FONTS.glob(family + "-*.ttf")):
        before = path.stat().st_size
        options = subset.Options()
        options.layout_features = ["*"]
        options.name_IDs = ["*"]
        options.notdef_outline = True
        options.glyph_names = False
        options.hinting = True
        options.legacy_kern = True
        font = subset.load_font(str(path), options)
        subsetter = subset.Subsetter(options)
        subsetter.populate(unicodes=subset.parse_unicodes(unicodes))
        subsetter.subset(font)
        subset.save_font(font, str(path), options)
        print(f"{path.name}: {before:,} -> {path.stat().st_size:,}")
