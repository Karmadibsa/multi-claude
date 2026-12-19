"""Dev tool (needs Pillow, not shipped). Usage: python tools/make_icon.py app/icon.ico app/logo.png preview.png
Quotax icon: a dark rounded tile, a black island pill, three quota-level dots (green, yellow, red)."""
import sys
from pathlib import Path
from PIL import Image, ImageDraw

out_ico, out_png, preview = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3])
S = 1024


def draw(size: int) -> Image.Image:
    big = S
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    pad = int(big * 0.04)
    # tile: vertical gradient, deep ink
    tile = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    grad = Image.new("RGBA", (big, big))
    gd = ImageDraw.Draw(grad)
    for y in range(big):
        t = y / big
        r = int(38 + (18 - 38) * t); g = int(44 + (20 - 44) * t); b = int(60 + (28 - 60) * t)
        gd.line([(0, y), (big, y)], fill=(r, g, b, 255))
    mask = Image.new("L", (big, big), 0)
    ImageDraw.Draw(mask).rounded_rectangle([pad, pad, big - pad, big - pad], radius=int(big * 0.23), fill=255)
    tile.paste(grad, (0, 0), mask)
    img.alpha_composite(tile)
    # island pill, wide, in the upper-middle part (like the island at the top of the screen)
    pw, ph = int(big * 0.78), int(big * 0.36) if size <= 24 else int(big * 0.30)
    px, py = (big - pw) // 2, int(big * 0.35) if size > 24 else (big - ph) // 2
    d.rounded_rectangle([px, py, px + pw, py + ph], radius=ph // 2, fill=(0, 0, 0, 255),
                        outline=(70, 76, 92, 255) if size > 32 else None, width=max(1, big // 128))
    # three dots: quota levels
    colors = [(62, 207, 110), (245, 200, 75), (255, 92, 72)]
    r = int(ph * (0.30 if size <= 24 else 0.26))
    gap = (pw - 2 * ph * 0.42) / 2
    cy = py + ph // 2
    for i, col in enumerate(colors):
        cx = int(px + ph * 0.42 + gap * i + (0 if size > 24 else 0))
        cx = int(px + pw * (0.24 + 0.26 * i))
        d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=col + (255,))
    if size > 32:
        # small gauge bars under the pill: the quota line, echoing the island at rest
        by = py + ph + int(big * 0.09)
        bw = int(pw * 0.62); bx = (big - bw) // 2; bh = int(big * 0.05)
        d.rounded_rectangle([bx, by, bx + bw, by + bh], radius=bh // 2, fill=(58, 63, 78, 255))
        d.rounded_rectangle([bx, by, bx + int(bw * 0.68), by + bh], radius=bh // 2, fill=(62, 207, 110, 255))
    return img.resize((size, size), Image.LANCZOS)


sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
frames = [draw(s) for s in sizes]
frames[-1].save(out_ico, format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[:-1])
draw(256).save(out_png)
# preview sheet on light and dark
sheet = Image.new("RGBA", (sum(sizes) + 20 * len(sizes) + 20, 2 * 280), (245, 245, 245, 255))
ImageDraw.Draw(sheet).rectangle([0, 280, sheet.width, 560], fill=(30, 30, 30, 255))
x = 20
for s, f in zip(sizes, frames):
    sheet.alpha_composite(f, (x, 140 - s // 2)); sheet.alpha_composite(f, (x, 420 - s // 2)); x += s + 20
sheet.save(preview)
print("ok")
