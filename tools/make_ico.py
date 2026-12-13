"""Packs PNG icons into one .ico.  Usage: python tools/make_ico.py <png folder> <output.ico>
The folder holds icon-<size>.png files; 16, 24, 32, 48, 64, 128 and 256 px go into the .ico."""
import sys
from pathlib import Path
from PIL import Image

SIZES = [16, 24, 32, 48, 64, 128, 256]

def main(folder: str, output: str) -> None:
    folder_path = Path(folder)
    images = [Image.open(folder_path / f"icon-{size}.png").convert("RGBA") for size in SIZES]
    images[-1].save(output, format="ICO", sizes=[(size, size) for size in SIZES], append_images=images[:-1])

if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])
