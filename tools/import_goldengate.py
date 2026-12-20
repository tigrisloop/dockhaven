"""Import full-color app art and aliases from the supplied GoldenGate themes."""

import hashlib
import io
import posixpath
import sys
import tarfile
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw


size = 384
mask = Image.new("L", (size * 2, size * 2))
ImageDraw.Draw(mask).rounded_rectangle((0, 0, size * 2 - 1, size * 2 - 1), radius=78, fill=255)
mask = mask.resize((size, size), Image.Resampling.LANCZOS)


def import_theme(archive, mode, output):
    with tarfile.open(archive) as theme:
        members = {
            entry.name: entry for entry in theme.getmembers()
            if "/apps/1024/" in entry.name and entry.name.endswith(".png")
        }
        images = {}
        for name, entry in members.items():
            if not entry.isfile():
                continue
            with Image.open(theme.extractfile(entry)) as source:
                image = source.convert("RGBA")
            bounds = image.getbbox()
            if bounds is None:
                continue
            image = image.crop(bounds)
            image.thumbnail((size, size), Image.Resampling.LANCZOS)
            canvas = Image.new("RGBA", (size, size))
            canvas.paste(image, ((size - image.width) // 2, (size - image.height) // 2))
            canvas.putalpha(ImageChops.multiply(canvas.getchannel("A"), mask))
            buffer = io.BytesIO()
            canvas.save(buffer, format="PNG", optimize=True)
            data = buffer.getvalue()
            asset = hashlib.sha256(data).hexdigest()[:24]
            (output / f"{asset}.png").write_bytes(data)
            images[name] = asset

        for name in sorted(members):
            target = name
            visited = set()
            while target in members and members[target].issym() and target not in visited:
                visited.add(target)
                target = posixpath.normpath(posixpath.join(posixpath.dirname(target), members[target].linkname))
            if target in images:
                yield f"{mode}\t{Path(name).stem.lower()}\t{images[target]}"


output = Path(__file__).resolve().parents[1] / "Assets/IconPacks/GoldenGateThemes"
output.mkdir(exist_ok=True)
light, dark = sys.argv[1:]
rows = [*import_theme(light, "light", output), *import_theme(dark, "dark", output)]
(output / "index.tsv").write_text("\n".join(rows) + "\n", encoding="utf-8")
assets = {row.rsplit("\t", 1)[-1] for row in rows}
for old in output.glob("*.png"):
    if old.stem not in assets and len(old.stem) == 24 and all(c in "0123456789abcdef" for c in old.stem):
        old.unlink()
print(f"{len(rows)} app mappings, {len(assets)} unique images")
