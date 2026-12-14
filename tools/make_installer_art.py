"""Builds the installer artwork in installer/art from docs/images/logo.png (the Harbor D tile).
Run from the repository root: python tools/make_installer_art.py"""
import math, random
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "installer" / "art"
OUT.mkdir(exist_ok=True)
TILE = Image.open(ROOT / "docs/images/logo.png").convert("RGBA")
BOLD = "C:/Windows/Fonts/segoeuib.ttf"
REG = "C:/Windows/Fonts/segoeui.ttf"
NAVY_TOP, NAVY_BOT = (9, 24, 58), (4, 10, 28)

def gradient(w, h):
    img = Image.new("RGB", (w, h))
    px = ImageDraw.Draw(img)
    for y in range(h):
        t = y / max(h - 1, 1)
        px.line([(0, y), (w, y)], fill=tuple(int(NAVY_TOP[i] + (NAVY_BOT[i] - NAVY_TOP[i]) * t) for i in range(3)))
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

def dock_strip(width, unit):
    """A row of glass app tiles like the Dockhaven dock; the middle one is the Harbor D."""
    n, size, gap = 5, int(unit * 1.0), int(unit * 0.28)
    total = n * size + (n - 1) * gap + 2 * gap
    strip = Image.new("RGBA", (total, size + 2 * gap), (0, 0, 0, 0))
    strip.alpha_composite(rounded(strip.size, int(size * 0.42), (255, 255, 255, 34), (255, 255, 255, 70)))
    tints = [(86, 160, 255), (120, 120, 255), None, (190, 110, 255), (80, 200, 230)]
    for i in range(n):
        x = gap + i * (size + gap)
        if tints[i] is None:
            strip.alpha_composite(TILE.resize((size, size), Image.LANCZOS), (x, gap))
        else:
            tile = rounded((size, size), int(size * 0.26), tints[i] + (150,), (255, 255, 255, 90))
            strip.alpha_composite(tile, (x, gap))
    return strip

def large(scale):
    w, h = 164 * scale, 314 * scale
    S = 4
    W, H = w * S, h * S
    img = gradient(W, H).convert("RGBA")
    rnd = random.Random(7)
    glow(img, int(W * 0.15), int(H * 0.18), int(W * 0.7), (70, 130, 255), 0.30)
    glow(img, int(W * 0.95), int(H * 0.62), int(W * 0.8), (170, 90, 255), 0.26)
    d = ImageDraw.Draw(img)
    for _ in range(46):  # soft starlight
        x, y, r = rnd.randrange(W), rnd.randrange(int(H * 0.62)), rnd.choice([1, 1, 2, 3]) * S // 2 + 1
        d.ellipse([x - r, y - r, x + r, y + r], fill=(200, 220, 255, rnd.choice([50, 90, 140])))
    for k in range(4):  # harbour waves
        y0 = int(H * (0.60 + 0.045 * k))
        pts = [(x, y0 + math.sin(x / (W / 5.5) + k) * S * 5) for x in range(0, W + 8 * S, 8 * S)]
        d.line(pts, fill=(120, 170, 255, 60 - k * 10), width=2 * S)
    mark = int(W * 0.50)
    glow(img, W // 2, int(H * 0.19), int(mark * 0.8), (110, 120, 255), 0.45)
    img.alpha_composite(TILE.resize((mark, mark), Image.LANCZOS), ((W - mark) // 2, int(H * 0.19) - mark // 2))
    f1 = ImageFont.truetype(BOLD, int(W * 0.145)); f2 = ImageFont.truetype(REG, int(W * 0.068))
    d = ImageDraw.Draw(img)
    d.text((W // 2, int(H * 0.40)), "Dockhaven", font=f1, fill=(255, 255, 255), anchor="mm")
    d.text((W // 2, int(H * 0.455)), "Dock  ·  Widgets  ·  Start", font=f2, fill=(160, 190, 240), anchor="mm")
    strip = dock_strip(W, int(W * 0.115))
    img.alpha_composite(strip, ((W - strip.width) // 2, int(H * 0.835)))
    d.text((W // 2, int(H * 0.955)), "Free · open source · no account", font=ImageFont.truetype(REG, int(W * 0.052)), fill=(130, 160, 215), anchor="mm")
    return img.resize((w, h), Image.LANCZOS).convert("RGB")

def small(size):
    S = 4
    img = gradient(size * S, size * S).convert("RGBA")
    glow(img, size * S // 2, size * S // 2, size * S // 2, (110, 120, 255), 0.35)
    m = int(size * S * 0.86)
    img.alpha_composite(TILE.resize((m, m), Image.LANCZOS), ((size * S - m) // 2,) * 2)
    return img.resize((size, size), Image.LANCZOS).convert("RGB")

def banner(w, h):
    S = 3
    img = gradient(w * S, h * S).convert("RGBA")
    glow(img, int(w * S * 0.2), h * S // 2, int(h * S * 1.6), (70, 130, 255), 0.30)
    glow(img, int(w * S * 0.85), h * S // 2, int(h * S * 1.6), (170, 90, 255), 0.28)
    strip = dock_strip(w * S, int(h * S * 0.38))
    img.alpha_composite(strip, ((w * S - strip.width) // 2, (h * S - strip.height) // 2))
    return img.resize((w, h), Image.LANCZOS).convert("RGB")

for scale, tag in [(1.0, "100"), (1.25, "125"), (1.5, "150"), (2.0, "200")]:
    w, h = round(164 * scale), round(314 * scale)
    big = large(4).resize((w, h), Image.LANCZOS)
    big.save(OUT / f"wizard-{tag}.bmp")
    sz = round(55 * scale)
    small(sz).save(OUT / f"small-{tag}.bmp")
banner(497, 96).save(OUT / "edition-banner.bmp")
print("ok", sorted(p.name for p in OUT.iterdir()))
