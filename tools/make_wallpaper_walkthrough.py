"""Draws the annotated mock panels for docs/wallpaper-walkthrough.md (Harbor D palette; no real footage).
Usage: python tools/make_wallpaper_walkthrough.py docs/images   (writes wallpaper-walkthrough-1..4 PNGs; needs Pillow and Segoe UI)."""
import sys
from PIL import Image, ImageDraw, ImageFont
OUT = sys.argv[1]
NAVY, PANEL, EDGE = (5, 16, 42), (14, 30, 66), (44, 70, 130)
SKY, VIOLET, ROSE, TEXT, DIM = (111, 184, 255), (124, 92, 242), (240, 98, 158), (235, 242, 255), (150, 168, 205)
W, H = 1100, 640
def font(size, bold=False): return ImageFont.truetype("C:/Windows/Fonts/segoeui%s.ttf" % ("b" if bold else ""), size)
F, FB, FS = font(18), font(18, True), font(15)

def base(title):
    im = Image.new("RGB", (W, H), NAVY); d = ImageDraw.Draw(im, "RGBA")
    d.rounded_rectangle((24, 20, W - 24, H - 20), 14, fill=PANEL, outline=EDGE, width=2)
    d.text((48, 36), "Dockhaven Settings  ·  Live wallpaper", font=FB, fill=SKY)
    d.line((48, 72, W - 48, 72), fill=EDGE, width=1)
    d.text((W - 48, H - 50), "Illustration, not a screenshot", font=FS, fill=DIM, anchor="rs")
    d.text((48, H - 50), title, font=FS, fill=DIM, anchor="ls")
    return im, d

def button(d, xy, text, primary=False):
    x, y, w, h = xy
    d.rounded_rectangle((x, y, x + w, y + h), 8, fill=VIOLET if primary else (30, 52, 104), outline=SKY if primary else EDGE, width=2)
    d.text((x + w / 2, y + h / 2), text, font=F, fill=TEXT, anchor="mm")

def arrow(d, x, y):
    d.polygon([(x - 6, y - 3), (x + 6, y - 3), (x, y + 4)], fill=TEXT)

def checkbox(d, x, y, on=True):
    d.rounded_rectangle((x, y, x + 18, y + 18), 4, fill=VIOLET if on else None, outline=SKY, width=2)
    if on: d.line([(x + 4, y + 9), (x + 8, y + 13), (x + 14, y + 5)], fill=(255, 255, 255), width=2)

def star(d, x, y, on):
    d.text((x, y), "\u2605" if on else "\u2606", font=ImageFont.truetype("C:/Windows/Fonts/seguisym.ttf", 24), fill=SKY if on else DIM, anchor="mm")

def badge(d, x, y, n):
    d.ellipse((x - 16, y - 16, x + 16, y + 16), fill=ROSE)
    d.text((x, y), str(n), font=FB, fill=(255, 255, 255), anchor="mm")

def note(d, x, y, text, width=330):
    lines = []; line = ""
    for word in text.split():
        if d.textlength(line + " " + word, font=FS) > width: lines.append(line); line = word
        else: line = (line + " " + word).strip()
    lines.append(line)
    d.rounded_rectangle((x, y, x + width + 24, y + 20 + 22 * len(lines)), 10, fill=(8, 22, 52), outline=ROSE, width=2)
    for i, l in enumerate(lines): d.text((x + 12, y + 10 + 22 * i), l, font=FS, fill=TEXT)

def thumb(d, x, y, w, h, hue=0):
    for i in range(h):  # a made-up sky gradient, not real footage
        t = i / h
        d.line((x, y + i, x + w, y + i), fill=(int(20 + 40 * t), int(40 + 70 * t), int(110 + 90 * t)))
    cx, cy, r = x + w / 2, y + h / 2, h / 5
    d.polygon([(cx - r * 0.8, cy - r), (cx - r * 0.8, cy + r), (cx + r * 1.1, cy)], fill=(255, 255, 255, 200))

def card(d, x, y, w, name, line, status=None, star=False, use=True, locate=False):
    d.rounded_rectangle((x, y, x + w, y + 92), 10, fill=(10, 24, 56), outline=EDGE, width=1)
    thumb(d, x + 12, y + 19, 96, 54)
    d.text((x + 124, y + 16), name, font=FB, fill=TEXT)
    d.text((x + 124, y + 42), line, font=FS, fill=DIM)
    if status: d.text((x + 124, y + 64), status, font=FS, fill=ROSE)
    bx = x + w - 12
    for label, primary in ([("Locate…", True)] if locate else []) + ([("Use", True)] if use else []):
        bw = 84; bx -= bw; button(d, (bx, y + 26, bw, 40), label, primary); bx -= 8
    globals()["star"](d, bx - 26, y + 46, star)

# 1 ---------------------------------------------------------------
im, d = base("Step 1 · Open the page")
d.text((48, 92), "Library", font=font(28, True), fill=TEXT)
d.text((48, 134), "Import your videos, give each display its own, or rotate them in a playlist.", font=F, fill=DIM)
button(d, (48, 180, 200, 44), "Import video…", True); button(d, (262, 180, 220, 44), "Browse MotionBGS")
d.rounded_rectangle((48, 244, W - 48, 330), 12, outline=SKY, width=2)
d.text((W / 2, 287), "Drop video files here to import them", font=F, fill=SKY, anchor="mm")
d.text((48, 360), "No videos here yet. Import a video or drop files above.", font=F, fill=DIM)
badge(d, 50, 182, 1); note(d, 520, 176, "Press Import video… and pick a file, or drag video files from Explorer onto the box below.")
badge(d, 264, 182, 2); note(d, 520, 392, "Browse MotionBGS only opens motionbgs.com in your browser. Dockhaven downloads nothing from it: save a video there yourself, then import the file.")
im.save(f"{OUT}/wallpaper-walkthrough-1-open.png")

# 2 ---------------------------------------------------------------
im, d = base("Step 2 · The video is read, not copied")
d.text((48, 92), "Library", font=font(28, True), fill=TEXT)
d.text((48, 132), "Imported Night Sky.", font=F, fill=SKY)
card(d, 48, 176, W - 96, "Night Sky", "3840 × 2160 · 4K · 0:15 · 30 fps · 22.9 MB", star=True)
card(d, 48, 282, W - 96, "Mountain Landscape", "1920 × 1080 · 1080p · 0:20 · 30 fps · 14.2 MB")
badge(d, 452, 232, 1); note(d, 620, 396, "Dockhaven asks Windows for the real size, length, frame rate and file size, and makes a small preview picture. Your file stays where it is.", 400)
badge(d, 922, 192, 2); note(d, 48, 396, "The star adds a video to Favorites. The x button removes it from the library only: your file is never deleted.", 460)
im.save(f"{OUT}/wallpaper-walkthrough-2-import.png")

# 3 ---------------------------------------------------------------
im, d = base("Step 3 · Choose a display and how the video fills it")
d.text((48, 92), "Library", font=font(28, True), fill=TEXT)
d.text((48, 140), "Use on", font=F, fill=TEXT)
d.rounded_rectangle((120, 128, 470, 168), 6, fill=(10, 24, 56), outline=SKY, width=2); d.text((134, 148), "1 · Left monitor (main) · 3440 × 1440", font=FS, fill=TEXT, anchor="lm"); arrow(d, 452, 148)
d.text((496, 140), "Size on screen", font=F, fill=TEXT)
d.rounded_rectangle((636, 128, 800, 168), 6, fill=(10, 24, 56), outline=SKY, width=2); d.text((650, 148), "Fill", font=FS, fill=TEXT, anchor="lm"); arrow(d, 782, 148)
button(d, (824, 124, 200, 44), "Restore previous")
card(d, 48, 196, W - 96, "Night Sky", "3840 × 2160 · 4K · 0:15 · 30 fps · 22.9 MB", status="In use on Left monitor", star=True)
badge(d, 124, 128, 1); badge(d, 640, 128, 2); badge(d, 950, 214, 3); badge(d, 828, 124, 4)
note(d, 48, 320, "1. Pick the display. Each display is remembered by its own Windows monitor ID, never by its number, so plugging them in another order is fine.", 460)
note(d, 560, 320, "2. Fill covers the display, Fit shows the whole picture, Span stretches one video across every display. 3. Press Use. 4. Restore previous undoes the last change.", 460)
d.text((48, 478), "Unplugged displays are remembered below, and their video comes back when they are connected again.", font=F, fill=DIM)
d.rounded_rectangle((48, 512, W - 48, 560), 10, fill=(10, 24, 56), outline=EDGE, width=1)
d.text((66, 536), "Right monitor · Mountain Landscape · Fit · Not connected", font=FS, fill=TEXT, anchor="lm"); button(d, (W - 160, 518, 100, 36), "Forget")
im.save(f"{OUT}/wallpaper-walkthrough-3-display.png")

# 4 ---------------------------------------------------------------
im, d = base("Step 4 · Playlists, and what happens when a file goes missing")
d.text((48, 92), "Playlists", font=font(28, True), fill=TEXT)
d.rounded_rectangle((48, 136, W - 48, 262), 10, fill=(10, 24, 56), outline=EDGE, width=1)
d.rounded_rectangle((64, 148, 300, 184), 6, outline=EDGE, width=1); d.text((76, 166), "Evening", font=F, fill=TEXT, anchor="lm")
button(d, (W - 260, 146, 90, 40), "Play", True); button(d, (W - 160, 146, 100, 40), "Delete")
d.text((64, 198), "2 videos · Night Sky, Mountain Landscape", font=FS, fill=DIM)
d.text((64, 238), "Change every", font=FS, fill=TEXT); d.rounded_rectangle((170, 224, 270, 254), 5, outline=SKY, width=2); d.text((180, 239), "30 min", font=FS, fill=TEXT, anchor="lm"); arrow(d, 254, 239)
checkbox(d, 300, 229); d.text((326, 238), "Shuffle", font=FS, fill=TEXT)
d.text((420, 238), "On several displays", font=FS, fill=TEXT); d.rounded_rectangle((570, 224, 810, 254), 5, outline=SKY, width=2); d.text((580, 239), "The same video on all", font=FS, fill=TEXT, anchor="lm"); arrow(d, 792, 239)
badge(d, 64, 148, 1); note(d, 560, 270, "Add videos with the + button on a video. The playlist moves on after the time you choose and needs at least two videos.", 400)
d.text((48, 296), "Library", font=font(28, True), fill=TEXT)
card(d, 48, 344, W - 96, "Night Sky", "3840 × 2160 · 4K · 0:15 · 30 fps · 22.9 MB", star=True)
card(d, 48, 450, W - 96, "Beach Sunset", "1920 × 1080 · 1080p · 0:18 · 30 fps · 12 MB", status="File not found. The last playable background stays on.", use=False, locate=True)
badge(d, 590, 526, 2)
im.save(f"{OUT}/wallpaper-walkthrough-4-playlist.png")
