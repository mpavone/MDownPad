#!/usr/bin/env python3
"""Generates the MDownPad application icons (original artwork, standard library only).

Writes src/MDownPad.App/Assets/mdownpad.png (256x256, Linux window icon),
src/MDownPad.App/Assets/mdownpad.ico (16, 24, 32, 48, 64 px as 32-bit DIB entries, 256 px as a PNG entry) and the
Microsoft Store package logos in build/store/Assets/, and the Store listing art (box art, poster art, app tile
icon; uploaded in Partner Center) in build/store/listing/.
The design is a blue rounded square with a white "M" and a down arrow. Output is deterministic.

Usage: python3 build/make-icons.py
"""

import struct
import zlib
from pathlib import Path

ASSETS = Path(__file__).resolve().parent.parent / "src" / "MDownPad.App" / "Assets"
STORE_ASSETS = Path(__file__).resolve().parent / "store" / "Assets"
LISTING_ART = Path(__file__).resolve().parent / "store" / "listing"
BACKGROUND = (0x2F, 0x6F, 0xB3)
FOREGROUND = (0xFF, 0xFF, 0xFF)
SUPERSAMPLE = 4

# Shapes in a unit square (x right, y down).
CORNER_MARGIN = 0.04
CORNER_RADIUS = 0.18
LETTER_M = [
    (0.14, 0.74), (0.14, 0.26), (0.27, 0.26), (0.375, 0.43), (0.48, 0.26), (0.61, 0.26),
    (0.61, 0.74), (0.495, 0.74), (0.495, 0.47), (0.375, 0.64), (0.255, 0.47), (0.255, 0.74),
]
ARROW = [
    (0.71, 0.26), (0.81, 0.26), (0.81, 0.53), (0.88, 0.53), (0.76, 0.74), (0.64, 0.53), (0.71, 0.53),
]


def in_rounded_square(x: float, y: float) -> bool:
    lo, hi = CORNER_MARGIN, 1.0 - CORNER_MARGIN
    if not (lo <= x <= hi and lo <= y <= hi):
        return False
    cx = min(max(x, lo + CORNER_RADIUS), hi - CORNER_RADIUS)
    cy = min(max(y, lo + CORNER_RADIUS), hi - CORNER_RADIUS)
    return (x - cx) ** 2 + (y - cy) ** 2 <= CORNER_RADIUS ** 2


def in_polygon(x: float, y: float, points: list[tuple[float, float]]) -> bool:
    inside = False
    j = len(points) - 1
    for i, (xi, yi) in enumerate(points):
        xj, yj = points[j]
        if (yi > y) != (yj > y) and x < (xj - xi) * (y - yi) / (yj - yi) + xi:
            inside = not inside
        j = i
    return inside


def render(size: int) -> list[list[tuple[int, int, int, int]]]:
    """Returns rows of straight (non-premultiplied) RGBA pixels, top row first."""
    rows = []
    samples = SUPERSAMPLE * SUPERSAMPLE
    for py in range(size):
        row = []
        for px in range(size):
            covered = 0
            fg = 0
            for sy in range(SUPERSAMPLE):
                for sx in range(SUPERSAMPLE):
                    x = (px + (sx + 0.5) / SUPERSAMPLE) / size
                    y = (py + (sy + 0.5) / SUPERSAMPLE) / size
                    if in_rounded_square(x, y):
                        covered += 1
                        if in_polygon(x, y, LETTER_M) or in_polygon(x, y, ARROW):
                            fg += 1
            if covered == 0:
                row.append((0, 0, 0, 0))
                continue
            t = fg / covered
            color = tuple(round(b + (f - b) * t) for b, f in zip(BACKGROUND, FOREGROUND))
            row.append((*color, round(255 * covered / samples)))
        rows.append(row)
    return rows


def crossings(points: list[tuple[float, float]], y: float) -> list[float]:
    """The sorted x positions where the horizontal line at y crosses the polygon's edges (even-odd pairs)."""
    xs = []
    j = len(points) - 1
    for i, (xi, yi) in enumerate(points):
        xj, yj = points[j]
        if (yi > y) != (yj > y):
            xs.append((xj - xi) * (y - yi) / (yj - yi) + xi)
        j = i
    return sorted(xs)


def render_art(width: int, height: int, glyph_width: float, centre_y: float = 0.5) -> list[list[tuple[int, int, int, int]]]:
    """
    Opaque Store listing art: the "M" and arrow on a full-bleed background. The glyph is glyph_width of the
    canvas width, centred horizontally and at centre_y of the height. Scanline coverage (exact horizontally,
    SUPERSAMPLE lines vertically), so large sizes render quickly.
    """
    glyph = LETTER_M + ARROW
    left, right = min(x for x, _ in glyph), max(x for x, _ in glyph)
    top, bottom = min(y for _, y in glyph), max(y for _, y in glyph)
    scale = glyph_width * width / (right - left)  # canvas pixels per glyph unit
    origin_x = width / 2 - (left + right) / 2 * scale
    origin_y = centre_y * height - (top + bottom) / 2 * scale

    rows = []
    for py in range(height):
        cover = [0.0] * width
        for sy in range(SUPERSAMPLE):
            v = (py + (sy + 0.5) / SUPERSAMPLE - origin_y) / scale
            for shape in (LETTER_M, ARROW):
                xs = crossings(shape, v)
                for a, b in zip(xs[0::2], xs[1::2]):
                    x0, x1 = origin_x + a * scale, origin_x + b * scale
                    for px in range(max(0, int(x0)), min(width, int(x1) + 1)):
                        overlap = min(x1, px + 1) - max(x0, px)
                        if overlap > 0:
                            cover[px] += overlap / SUPERSAMPLE
        rows.append([
            (*(round(b + (f - b) * min(t, 1.0)) for b, f in zip(BACKGROUND, FOREGROUND)), 255) for t in cover
        ])
    return rows


def place(icon_size: int, width: int, height: int) -> list[list[tuple[int, int, int, int]]]:
    """The icon rendered at icon_size, centred on a transparent width x height canvas."""
    icon = render(icon_size)
    left, top = (width - icon_size) // 2, (height - icon_size) // 2
    rows = [[(0, 0, 0, 0)] * width for _ in range(height)]
    for y, row in enumerate(icon):
        rows[top + y][left:left + icon_size] = row
    return rows


def png_bytes(rows: list[list[tuple[int, int, int, int]]]) -> bytes:
    width, height = len(rows[0]), len(rows)
    raw = b"".join(b"\x00" + bytes(c for pixel in row for c in pixel) for row in rows)

    def chunk(kind: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    header = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")


def dib_bytes(rows: list[list[tuple[int, int, int, int]]]) -> bytes:
    """A 32-bit BGRA DIB as stored in an ICO entry: bottom-up rows, doubled height, 1-bit AND mask."""
    size = len(rows)
    header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = b"".join(bytes((b, g, r, a)) for row in reversed(rows) for (r, g, b, a) in row)
    mask_stride = ((size + 31) // 32) * 4
    mask = bytearray()
    for row in reversed(rows):
        bits = bytearray(mask_stride)
        for x, pixel in enumerate(row):
            if pixel[3] == 0:
                bits[x // 8] |= 0x80 >> (x % 8)
        mask += bits
    return header + pixels + bytes(mask)


def ico_bytes(images: list[tuple[int, bytes]]) -> bytes:
    directory = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = b""
    for size, data in images:
        dim = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    return directory + entries + b"".join(data for _, data in images)


def main() -> None:
    ASSETS.mkdir(parents=True, exist_ok=True)
    large = render(256)
    (ASSETS / "mdownpad.png").write_bytes(png_bytes(large))
    images = [(size, dib_bytes(render(size))) for size in (16, 24, 32, 48, 64)]
    images.append((256, png_bytes(large)))
    (ASSETS / "mdownpad.ico").write_bytes(ico_bytes(images))
    print(f"wrote {ASSETS / 'mdownpad.png'} and {ASSETS / 'mdownpad.ico'}")

    # Store logos (scale 100). Tiles keep a transparent margin, as Windows recommends; the taskbar/Start icons
    # (Square44x44 and its target sizes) use the full square.
    STORE_ASSETS.mkdir(parents=True, exist_ok=True)
    store = {
        "StoreLogo.png": render(50),
        "Square44x44Logo.png": render(44),
        "Square150x150Logo.png": place(100, 150, 150),
        "Wide310x150Logo.png": place(100, 310, 150),
    }
    for size in (16, 24, 32, 48, 256):
        image = large if size == 256 else render(size)
        store[f"Square44x44Logo.targetsize-{size}.png"] = image
        store[f"Square44x44Logo.targetsize-{size}_altform-unplated.png"] = image
    for name, rows in store.items():
        (STORE_ASSETS / name).write_bytes(png_bytes(rows))
    print(f"wrote {len(store)} Store logos to {STORE_ASSETS}")

    # Store listing art, uploaded in Partner Center (Store listing > Store logos), not part of the package.
    LISTING_ART.mkdir(parents=True, exist_ok=True)
    listing = {
        "BoxArt-2160x2160.png": render_art(2160, 2160, 0.56),
        "PosterArt-1440x2160.png": render_art(1440, 2160, 0.62, centre_y=0.45),
        "AppTileIcon-300x300.png": render_art(300, 300, 0.62),
    }
    for name, rows in listing.items():
        (LISTING_ART / name).write_bytes(png_bytes(rows))
    print(f"wrote {len(listing)} Store listing images to {LISTING_ART}")


if __name__ == "__main__":
    main()
