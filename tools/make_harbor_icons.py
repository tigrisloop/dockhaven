"""Renders the Harbor D icon PNGs from the approved artwork (docs/images/harbor-d.png).
Writes docs/images/icons/icon-<size>.png (the app icon: the D on a navy tile) and
docs/images/icons-recovery/icon-<size>.png (a white D on a rose tile), then Assets/Icons/app.png at 256 px."""
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "docs/images/harbor-d.png"
NAVY, ROSE = (8, 19, 44), (240, 98, 158)
SIZES = [16, 24, 32, 48, 64, 128, 256, 512, 1024]
D_BOX = (225, 175, 705, 600)  # the D in the horizontal artwork

def tile(size: int, color: tuple[int, int, int]) -> Image.Image:
    scale = 4
    big = Image.new("RGBA", (size * scale, size * scale), (0, 0, 0, 0))
    ImageDraw.Draw(big).rounded_rectangle((0, 0, size * scale - 1, size * scale - 1), radius=int(size * scale * 0.22), fill=color + (255,))
    return big

def render(size: int, recovery: bool) -> Image.Image:
    art = Image.open(SOURCE).convert("RGB").crop(D_BOX)
    background = Image.new("RGB", art.size, (5, 16, 41))
    # How far each pixel is from the artwork's navy background: that is the D itself.
    mask = ImageChops.difference(art, background).convert("L").point(lambda v: min(255, v * 4))
    if recovery:
        # A crisper white D: a softer gain keeps the ribbon edges, and the raised tile gets a rose halo so it stays visible.
        mask = mask.point(lambda v: 0 if v < 28 else 255 if v > 60 else min(255, v * 4))
        art = Image.new("RGB", art.size, (255, 255, 255))
        tile_box = (147, 243, 230, 320)  # the raised tile in the cropped artwork
        draw = ImageDraw.Draw(art)
        draw.rounded_rectangle(tile_box, radius=12, fill=ROSE)
        inner = (tile_box[0] + 16, tile_box[1] + 16, tile_box[2] - 16, tile_box[3] - 16)
        draw.rounded_rectangle(inner, radius=8, fill=(255, 255, 255))
    base = tile(size, ROSE if recovery else NAVY)
    side = base.width
    target = int(side * 0.70)
    scale = target / max(art.size)
    fitted = art.resize((round(art.width * scale), round(art.height * scale)), Image.LANCZOS)
    fitted_mask = mask.resize(fitted.size, Image.LANCZOS)
    base.paste(fitted, ((side - fitted.width) // 2, (side - fitted.height) // 2), fitted_mask)
    if size <= 48 and not recovery:
        # A thin sky-blue rim keeps the navy tile visible on black and high-contrast backgrounds at small sizes.
        draw = ImageDraw.Draw(base)
        width = max(base.width // size, 1) * (2 if size <= 24 else 1)
        draw.rounded_rectangle((0, 0, base.width - 1, base.height - 1), radius=int(base.width * 0.22), outline=(111, 184, 255, 255), width=width)
    return base.resize((size, size), Image.LANCZOS)

def main() -> None:
    for recovery, folder in ((False, "docs/images/icons"), (True, "docs/images/icons-recovery")):
        out = ROOT / folder
        out.mkdir(parents=True, exist_ok=True)
        for size in SIZES:
            render(size, recovery).save(out / f"icon-{size}.png")
    render(256, False).save(ROOT / "Assets/Icons/app.png")

if __name__ == "__main__":
    main()
