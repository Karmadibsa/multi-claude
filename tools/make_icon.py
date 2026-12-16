"""Dessine app/icon.ico : trois barres de quota sur un carré arrondi. Bibliothèque standard uniquement."""
import struct
import zlib
from pathlib import Path

SIZES = (16, 20, 24, 32, 48, 64, 256)
# gauche, haut, droite, bas, rayon, couleur (sur une grille de 32)
SHAPES = [(1, 1, 31, 31, 7.5, (0x2A, 0x28, 0x25)),
          (6, 7.5, 26, 11.5, 2, (0xE0, 0x8A, 0x6A)),
          (6, 14, 20, 18, 2, (0xEC, 0xE6, 0xDA)),
          (6, 20.5, 12, 24.5, 2, (0xEC, 0xE6, 0xDA))]


def inside(x, y, left, top, right, bottom, radius, _color):
    dx = max(left + radius - x, x - right + radius, 0)
    dy = max(top + radius - y, y - bottom + radius, 0)
    return left <= x <= right and top <= y <= bottom and dx * dx + dy * dy <= radius * radius


def png(size):
    grid = 4 if size < 256 else 2
    rows = b""
    for py in range(size):
        rows += b"\0"
        for px in range(size):
            total = [0, 0, 0, 0]
            for sy in range(grid):
                for sx in range(grid):
                    x = (px + (sx + 0.5) / grid) * 32 / size
                    y = (py + (sy + 0.5) / grid) * 32 / size
                    color = next((s[5] for s in reversed(SHAPES) if inside(x, y, *s)), None)
                    if color:
                        total = [total[0] + color[0], total[1] + color[1], total[2] + color[2], total[3] + 1]
            hits = total[3]
            rows += bytes([*(c // hits for c in total[:3]), hits * 255 // grid ** 2]) if hits else b"\0\0\0\0"

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    header = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b"")


images = [png(size) for size in SIZES]
offset, entries = 6 + 16 * len(SIZES), b""
for size, data in zip(SIZES, images):
    entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset)
    offset += len(data)
(Path(__file__).parent.parent / "app" / "icon.ico").write_bytes(
    struct.pack("<HHH", 0, 1, len(SIZES)) + entries + b"".join(images))
