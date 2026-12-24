"""Draws app.ico (enabled), off.ico (paused) and icon.png. Run: python assets/make_icons.py"""
import io, struct, sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
THEMES = {
    "app": dict(top=(46, 168, 255), bottom=(10, 92, 224), edge=(178, 208, 243), glyph=(14, 98, 222)),
    "off": dict(top=(150, 156, 166), bottom=(92, 98, 108), edge=(190, 194, 201), glyph=(112, 118, 128)),
}

def command_glyph(d, cx, cy, a, r, w, color):
    """The looped square: four 3/4 circles joined by four straight bars."""
    e = a + r
    for s in (-1, 1):
        d.line([(cx + s * a, cy - e), (cx + s * a, cy + e)], fill=color, width=round(w))
        d.line([(cx - e, cy + s * a), (cx + e, cy + s * a)], fill=color, width=round(w))
    o = r + w / 2
    for sx, sy, start in ((-1, -1, 90), (1, -1, 180), (1, 1, 270), (-1, 1, 0)):
        x, y = cx + sx * e, cy + sy * e
        d.arc([x - o, y - o, x + o, y + o], start, start + 270, fill=color, width=round(w))

def draw(size, t):
    S = 1024
    k = S / 256
    grad = Image.new("RGB", (1, S))
    for y in range(S):
        grad.putpixel((0, y), tuple(round(a + (b - a) * y / S) for a, b in zip(t["top"], t["bottom"])))
    small, m = size < 40, (4 if size < 40 else 12) * k
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([m, m, S - m, S - m], 56 * k, fill=255)
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    img.paste(grad.resize((S, S)), (0, 0), mask)
    d = ImageDraw.Draw(img)

    if small:  # keycap only: details would blur
        cap, depth, radius = (30, 26, 226, 212), 18, 40
        glyph = (22, 23, 21)
    else:
        for sx in (0, 1):  # window-fit corner marks
            for sy in (0, 1):
                p = lambda x, y: ((256 - x if sx else x) * k, (256 - y if sy else y) * k)
                pts = [p(36, 66), p(36, 36), p(66, 36)]
                d.line(pts, fill="white", width=round(9 * k), joint="curve")
                for x, y in pts:
                    d.ellipse([x - 4.5 * k, y - 4.5 * k, x + 4.5 * k, y + 4.5 * k], fill="white")
        cap, depth, radius = (58, 54, 198, 188), 14, 32
        glyph = (17, 17, 11)
    x0, y0, x1, y1 = (v * k for v in cap)
    if not small:
        shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
        ImageDraw.Draw(shadow).rounded_rectangle([x0, y0 + 20 * k, x1, y1 + (depth + 8) * k], radius * k, fill=(0, 20, 70, 110))
        img.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(8 * k)))
        d = ImageDraw.Draw(img)
    d.rounded_rectangle([x0, y0 + depth * k, x1, y1 + depth * k], radius * k, fill=t["edge"])
    d.rounded_rectangle([x0, y0, x1, y1], radius * k, fill="white")
    a, r, w = (v * k for v in glyph)
    command_glyph(d, (x0 + x1) / 2, (y0 + y1) / 2, a, r, w, t["glyph"])
    return img.resize((size, size), Image.LANCZOS)

def write_ico(path, images):
    blobs = []
    for im in images:
        b = io.BytesIO(); im.save(b, "PNG"); blobs.append(b.getvalue())
    out, offset = struct.pack("<HHH", 0, 1, len(blobs)), 6 + 16 * len(blobs)
    for im, b in zip(images, blobs):
        out += struct.pack("<BBBBHHII", im.width % 256, im.height % 256, 0, 0, 1, 32, len(b), offset)
        offset += len(b)
    path.write_bytes(out + b"".join(blobs))

here, sheets = Path(__file__).parent, []
for name, theme in THEMES.items():
    images = [draw(s, theme) for s in SIZES]
    write_ico(here / f"{name}.ico", images)
    sheets.append(images)
    if name == "app": images[-1].save(here / "icon.png")  # for the README
if len(sys.argv) > 1:  # optional preview sheet
    sheet = Image.new("RGB", (1000, 640), (32, 32, 32))
    ImageDraw.Draw(sheet).rectangle([0, 320, 1000, 640], fill=(240, 240, 240))
    for row, images in enumerate(sheets):
        x = 10
        for im in images[::-1]:
            if im.width > 128 or im.width <= 48:
                z = im if im.width > 48 else im.resize((im.width * (3 if im.width < 32 else 2),) * 2, Image.NEAREST)
                sheet.paste(z, (x, 20 + row * 320), z)
                if im.width <= 48: sheet.paste(im, (x, 180 + row * 320), im)
                x += z.width + 14
    sheet.save(sys.argv[1])
