"""Builds the setup wizard artwork in installer/art from docs/images/logo.png (the Harbor D tile).
Run from the repository root: python tools/make_installer_art.py

Inno Setup 6.6+ picks the right file for the Windows light or dark mode (WizardStyle=modern dynamic):
  wizard-light-<scale>.png  large welcome/finish panel for light mode
  wizard-dark-<scale>.png   the same panel for dark mode (WizardImageFileDynamicDark)
  small-<scale>.png         header logo, transparent so it works on both
Scales 100/125/150/200 are the display scaling the wizard runs at. No text but the product name is drawn, so the
art is right in every setup language, including right-to-left ones."""
import math, random
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "installer" / "art"
OUT.mkdir(exist_ok=True)
TILE = Image.open(ROOT / "docs/images/logo.png").convert("RGBA")
BOLD = "C:/Windows/Fonts/segoeuib.ttf"
SCALES = [(1.0, "100"), (1.25, "125"), (1.5, "150"), (2.0, "200")]

DARK = dict(top=(9, 24, 58), bot=(4, 10, 28), glow1=((70, 130, 255), 0.30), glow2=((170, 90, 255), 0.26),
            text=(255, 255, 255), wave=(120, 170, 255), stars=True,
            glass=(255, 255, 255, 34), glass_edge=(255, 255, 255, 70), tile_edge=(255, 255, 255, 90), tint_alpha=150)
LIGHT = dict(top=(247, 249, 255), bot=(214, 226, 250), glow1=((120, 175, 255), 0.26), glow2=((205, 160, 255), 0.24),
             text=(10, 24, 58), wave=(80, 120, 220), stars=False,
             glass=(255, 255, 255, 150), glass_edge=(70, 100, 180, 90), tile_edge=(255, 255, 255, 220), tint_alpha=170)

def gradient(w, h, top, bot):
    img = Image.new("RGB", (w, h))
    px = ImageDraw.Draw(img)
    for y in range(h):
        t = y / max(h - 1, 1)
        px.line([(0, y), (w, y)], fill=tuple(int(top[i] + (bot[i] - top[i]) * t) for i in range(3)))
    return img

def glow(base, cx, cy, radius, color, strength):
    layer = Image.new("RGBA", base.size, (0, 0, 0, 0))
    ImageDraw.Draw(layer).ellipse([cx - radius, cy - radius, cx + radius, cy + radius], fill=color + (int(255 * strength),))
    layer = layer.filter(ImageFilter.GaussianBlur(radius / 2))
    base.alpha_composite(layer)

def rounded(size, r, fill, outline=None):
    s = Image.new("RGBA", size, (0, 0, 0, 0))
    ImageDraw.Draw(s).rounded_rectangle([0, 0, size[0] - 1, size[1] - 1], r, fill=fill, outline=outline, width=2)
    return s

def dock_strip(unit, theme):
    """A row of glass app tiles like the Dockhaven dock; the middle one is the Harbor D."""
    n, size, gap = 5, int(unit * 1.0), int(unit * 0.28)
    total = n * size + (n - 1) * gap + 2 * gap
    strip = Image.new("RGBA", (total, size + 2 * gap), (0, 0, 0, 0))
    strip.alpha_composite(rounded(strip.size, int(size * 0.42), theme["glass"], theme["glass_edge"]))
    tints = [(86, 160, 255), (120, 120, 255), None, (190, 110, 255), (80, 200, 230)]
    for i in range(n):
        x = gap + i * (size + gap)
        if tints[i] is None:
            strip.alpha_composite(TILE.resize((size, size), Image.LANCZOS), (x, gap))
        else:
            tile = rounded((size, size), int(size * 0.26), tints[i] + (theme["tint_alpha"],), theme["tile_edge"])
            strip.alpha_composite(tile, (x, gap))
    return strip

def large(scale, theme):
    w, h = 164 * scale, 314 * scale
    S = 4
    W, H = w * S, h * S
    img = gradient(W, H, theme["top"], theme["bot"]).convert("RGBA")
    rnd = random.Random(7)
    glow(img, int(W * 0.15), int(H * 0.18), int(W * 0.7), *theme["glow1"])
    glow(img, int(W * 0.95), int(H * 0.62), int(W * 0.8), *theme["glow2"])
    d = ImageDraw.Draw(img)
    if theme["stars"]:  # soft starlight
        for _ in range(46):
            x, y, r = rnd.randrange(W), rnd.randrange(int(H * 0.62)), rnd.choice([1, 1, 2, 3]) * S // 2 + 1
            d.ellipse([x - r, y - r, x + r, y + r], fill=(200, 220, 255, rnd.choice([50, 90, 140])))
    for k in range(4):  # harbour waves
        y0 = int(H * (0.62 + 0.045 * k))
        pts = [(x, y0 + math.sin(x / (W / 5.5) + k) * S * 5) for x in range(0, W + 8 * S, 8 * S)]
        d.line(pts, fill=theme["wave"] + (70 - k * 12,), width=2 * S)
    mark = int(W * 0.50)
    shadow = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle([(W - mark) // 2, int(H * 0.22) - mark // 2 + S * 6, (W + mark) // 2, int(H * 0.22) + mark // 2 + S * 6],
                                             int(mark * 0.22), fill=(10, 20, 60, 70 if theme is LIGHT else 0))
    img.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(S * 7)))
    glow(img, W // 2, int(H * 0.22), int(mark * 0.8), (110, 120, 255), 0.45 if theme is DARK else 0.25)
    img.alpha_composite(TILE.resize((mark, mark), Image.LANCZOS), ((W - mark) // 2, int(H * 0.22) - mark // 2))
    d = ImageDraw.Draw(img)
    d.text((W // 2, int(H * 0.43)), "Dockhaven", font=ImageFont.truetype(BOLD, int(W * 0.145)), fill=theme["text"], anchor="mm")
    strip = dock_strip(int(W * 0.115), theme)
    img.alpha_composite(strip, ((W - strip.width) // 2, int(H * 0.84)))
    return img.resize((w, h), Image.LANCZOS).convert("RGB")

def small(size):
    """The header logo: the Harbor D tile on a transparent square, so it sits right on a light and a dark page."""
    S = 4
    img = Image.new("RGBA", (size * S, size * S), (0, 0, 0, 0))
    m = int(size * S * 0.92)
    img.alpha_composite(TILE.resize((m, m), Image.LANCZOS), ((size * S - m) // 2,) * 2)
    return img.resize((size, size), Image.LANCZOS)

for old in OUT.iterdir():  # drop the earlier bitmap set and the unused edition banner
    if old.suffix.lower() == ".bmp":
        old.unlink()
for scale, tag in SCALES:
    w, h = round(164 * scale), round(314 * scale)
    for name, theme in (("light", LIGHT), ("dark", DARK)):
        large(4, theme).resize((w, h), Image.LANCZOS).save(OUT / f"wizard-{name}-{tag}.png", optimize=True)
    small(round(55 * scale)).save(OUT / f"small-{tag}.png", optimize=True)
print("ok", sorted(p.name for p in OUT.iterdir()))
