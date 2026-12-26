# -*- coding: utf-8 -*-
# Генератор двух пиксель-арт иконок 128×128 для материалов разбора v0.48: Проводка (wiring) и Кристальная пыль (crystal_dust).
# Рисуем на сетке 32×32 и увеличиваем ×4 (nearest), чтобы совпадать по стилю с остальными иконками Resources/Prototype/Icons.
# Запуск: python3 Tools/generate_salvage_icons.py
import math, os, struct, zlib

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "Assets", "Resources", "Prototype", "Icons"))
os.makedirs(OUT_DIR, exist_ok=True)

def write_png(path, pixels, w, h):
    # pixels: list of rows [y][x] = (r,g,b,a)
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        for x in range(w):
            r, g, b, a = pixels[y][x]
            raw.extend((r, g, b, a))
    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")
    open(path, "wb").write(png)
    print("icon ok:", path, len(png), "bytes")

def hexc(s):
    s = s.lstrip("#")
    return (int(s[0:2], 16), int(s[2:4], 16), int(s[4:6], 16), 255)

class Canvas:
    def __init__(self, size=32): self.n = size; self.px = [[(0, 0, 0, 0) for _ in range(size)] for _ in range(size)]
    def put(self, x, y, c):
        if 0 <= x < self.n and 0 <= y < self.n: self.px[y][x] = c
    def rect(self, x0, y0, x1, y1, c):
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1): self.put(x, y, c)
    def upscale(self, k=4):
        out = []
        for y in range(self.n):
            row = []
            for x in range(self.n):
                row.extend([self.px[y][x]] * k)
            for _ in range(k): out.append(list(row))
        return out

OUTLINE = hexc("#10141f")
STEEL = hexc("#b8c2d0"); STEEL_D = hexc("#7f8a9c")

def make_wiring():
    c = Canvas(32)
    wires = [("#e8633c", "#ff9a6a", 8), ("#48b8e0", "#9fe6ff", 15), ("#f0c040", "#fff0a0", 22)]
    for j, (col, hi, base) in enumerate(wires):
        pts = []
        for x in range(4, 28):
            y = base + int(round(2.1 * math.sin((x - 4) * 0.52 + j * 1.25)))
            pts.append((x, y))
        # Тёмная обводка кабеля.
        for x, y in pts: c.rect(x, y - 2, x, y + 2, OUTLINE)
        # Цветная жила + блик.
        for x, y in pts:
            colc = hexc(col); hic = hexc(hi)
            c.rect(x, y - 1, x, y + 1, colc); c.put(x, y - 1, hic)
        # Концевые разъёмы слева и справа.
        for (px, py) in ((pts[0][0], pts[0][1]), (pts[-1][0], pts[-1][1])):
            c.rect(px - 3, py - 3, px + 3, py + 3, OUTLINE)
            c.rect(px - 2, py - 2, px + 2, py + 2, STEEL)
            c.rect(px - 2, py + 1, px + 2, py + 2, STEEL_D)
            c.put(px, py - 1, OUTLINE); c.put(px, py, OUTLINE)
    return c.upscale(4)

def make_crystal_dust():
    c = Canvas(32)
    # Тёмная обводка кучи порошка (полусфера у основания) + цветные слои.
    for y in range(17, 29):
        t = (y - 16) / 13.0
        half = int(round(11.5 * math.sqrt(max(0.0, 1.0 - (1.0 - t) ** 2))))
        half = max(4, min(12, half))
        c.rect(16 - half - 1, y, 16 + half + 1, y, OUTLINE)
    for y in range(18, 28):
        t = (y - 16) / 13.0
        half = int(round(11.0 * math.sqrt(max(0.0, 1.0 - (1.0 - t) ** 2))))
        half = max(3, min(11, half))
        for x in range(16 - half, 16 + half + 1):
            dx = (x - 16) / max(1.0, float(half))
            if y >= 23: col = hexc("#6c55c8") if dx < 0.0 else hexc("#4a86c8")
            elif y >= 20: col = hexc("#9a7ae8") if (x + y) % 3 else hexc("#7f66d8")
            else: col = hexc("#5fbfe6") if (x + y) % 2 else hexc("#67d6f2")
            c.put(x, y, col)
    # Светлые крупинки и искры-ромбы над кучей.
    c.rect(13, 25, 15, 26, hexc("#b6a2ff")); c.rect(18, 24, 20, 25, hexc("#7fe3fa")); c.rect(15, 21, 16, 22, hexc("#d8c8ff")); c.rect(20, 21, 21, 22, hexc("#9fe9ff")); c.rect(11, 22, 12, 23, hexc("#7f66d8"))
    def spark(cx, cy, r, col, hi):
        for d in range(-r, r + 1): c.put(cx + d, cy, col); c.put(cx, cy + d, col)
        c.put(cx, cy, hi)
        for d in (-1, 1):
            c.put(cx + d, cy + d, col) if abs(d) <= r - 1 else None
    # Тёмные подложки под искрами для читаемости.
    for (sx, sy, sr) in ((8, 10, 2), (22, 8, 2), (16, 6, 1)):
        for d in range(-sr - 1, sr + 2): c.put(sx + d, sy, OUTLINE); c.put(sx, sy + d, OUTLINE)
    spark(8, 10, 2, hexc("#57c8e8"), hexc("#e8fbff"))
    spark(22, 8, 2, hexc("#a37cff"), hexc("#f1e8ff"))
    spark(16, 6, 1, hexc("#7fe3fa"), hexc("#ffffff"))
    for (px, py) in ((5, 15), (26, 14), (12, 14), (20, 13)):
        c.put(px, py, hexc("#9fe9ff")); c.put(px, py + 1, hexc("#57c8e8"))
    return c.upscale(4)

write_png(os.path.join(OUT_DIR, "wiring.png"), make_wiring(), 128, 128)
write_png(os.path.join(OUT_DIR, "crystal_dust.png"), make_crystal_dust(), 128, 128)
print("SALVAGE_ICONS_OK", OUT_DIR)
