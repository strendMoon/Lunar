# -*- coding: utf-8 -*-
# Генератор потолочной панели 4×4 с поручнем — OverheadShutterPanel.fbx (v0.60, стиль Pacific Drive):
#  • детализированный корпус потолочной консоли над лобовым стеклом (мягкие фаски, Subdivision Surface, Weighted Normal);
#  • массивная скруглённая ручка-поручень с кожаной обмоткой, рёбрами хвата и хромовыми фланцами;
#  • защитные стальные скобы по краям для двух мастер-кнопок (янтарная и красная с подсветкой);
#  • 8 аккуратных клавиш с подсветкой (гало-подсветка по контуру и светящиеся пиктограммы на клавишах, без 3D-текста);
#  • центральная матрица 4×4 из 16 круглых ламп-индикаторов, провода, крепления к крыше, вентиляция.
# Локальные оси: X вправо, Y вверх (к задней части салона после установки), Z — к крыше; лицо панели смотрит в -Z.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_overhead_panel.py
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix, Euler
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk
from retro_kit import Part, make_mat, new_empty

OUT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Vehicle", "OverheadShutterPanel.fbx"))
BLEND = os.path.join(os.path.dirname(os.path.abspath(__file__)), "OverheadShutterPanel.blend")
os.makedirs(os.path.dirname(OUT), exist_ok=True)
rk.setup_scene()

MAT = {
    "CockpitMetalDark": make_mat("CockpitMetalDark", (0.050, 0.060, 0.065), 0.38, 0.56),
    "CockpitMetalMid": make_mat("CockpitMetalMid", (0.115, 0.130, 0.130), 0.34, 0.58),
    "CockpitPlasticBeige": make_mat("CockpitPlasticBeige", (0.43, 0.40, 0.29), 0.06, 0.70),
    "CockpitPlasticOlive": make_mat("CockpitPlasticOlive", (0.25, 0.28, 0.20), 0.05, 0.74),
    "CockpitSteel": make_mat("CockpitSteel", (0.46, 0.47, 0.43), 0.82, 0.38),
    "CockpitChrome": make_mat("CockpitChrome", (0.74, 0.76, 0.78), 0.95, 0.16, coat=0.3),
    "CockpitRubber": make_mat("CockpitRubber", (0.022, 0.025, 0.027), 0.0, 0.92),
    "CockpitLeather": make_mat("CockpitLeather", (0.070, 0.052, 0.040), 0.0, 0.74, coat=0.08),
    "CockpitLeatherWarm": make_mat("CockpitLeatherWarm", (0.185, 0.125, 0.070), 0.0, 0.70, coat=0.06),
    "CockpitStitch": make_mat("CockpitStitch", (0.58, 0.47, 0.30), 0.0, 0.85),
    "CockpitAmberGlow": make_mat("CockpitAmberGlow", (1.0, 0.62, 0.22), 0.0, 0.30, emission=(1.9, 0.95, 0.28), emission_strength=2.6),
    "CockpitAmberDim": make_mat("CockpitAmberDim", (0.85, 0.42, 0.12), 0.05, 0.42, emission=(0.75, 0.32, 0.07), emission_strength=1.3),
    "CockpitGreenGlow": make_mat("CockpitGreenGlow", (0.20, 0.95, 0.45), 0.0, 0.30, emission=(0.16, 1.55, 0.5), emission_strength=2.6),
    "CockpitRedGlow": make_mat("CockpitRedGlow", (1.0, 0.12, 0.07), 0.0, 0.30, emission=(1.9, 0.12, 0.06), emission_strength=2.6),
    "CockpitCyanGlow": make_mat("CockpitCyanGlow", (0.28, 0.86, 1.0), 0.0, 0.32, emission=(0.2, 0.95, 1.65), emission_strength=2.4),
    "CockpitWireBlack": make_mat("CockpitWireBlack", (0.014, 0.015, 0.017), 0.0, 0.58),
    "CockpitWireRed": make_mat("CockpitWireRed", (0.48, 0.075, 0.05), 0.0, 0.52),
    "CockpitWireYellow": make_mat("CockpitWireYellow", (0.72, 0.55, 0.12), 0.0, 0.52),
    "CockpitKeyCap": make_mat("CockpitKeyCap", (0.032, 0.036, 0.045), 0.15, 0.42, coat=0.12),
    "CockpitKeyGlow": make_mat("CockpitKeyGlow", (1.0, 0.76, 0.42), 0.0, 0.35, emission=(1.65, 0.95, 0.35), emission_strength=2.8),
    "CockpitInk": make_mat("CockpitInk", (0.025, 0.025, 0.022), 0.0, 0.55),
}

def M(name): return MAT[name]

# ---------- Пиктограммы на клавишах (та же геометрия, что и в кабине; без текста) ----------
def bar_between(p, cx, cy, zf, x0, y0, x1, y1, thick=0.0022, depth=0.0030, bevel=0.0007):
    dx = x1 - x0; dy = y1 - y0; L = math.sqrt(dx * dx + dy * dy)
    if L < 1e-6: return
    ang = math.degrees(math.atan2(dy, dx))
    p.box((cx + (x0 + x1) * 0.5, cy + (y0 + y1) * 0.5, zf + depth * 0.5), (L, thick, depth), rot=(0, 0, ang), bevel=bevel, seg=2)

def tri(p, cx, cy, zf, pts, depth=0.0030): p.poly2d(pts, cx, cy, zf, depth)

def icon_light(p, cx, cy, zf, s=1.0, kind="head"):
    if kind == "head":
        p.cyl((cx - 0.006 * s, cy, zf + 0.0015), 0.009 * s, 0.0030, axis='Z', seg=18, bevel=0.0012, bseg=2)
        for a in (-26.0, 0.0, 26.0):
            r = math.radians(a); x0 = -0.006 * s + 0.011 * s * math.cos(r); y0 = 0.011 * s * math.sin(r)
            bar_between(p, cx, cy, zf, x0, y0, x0 + 0.012 * s * math.cos(r), y0 + 0.012 * s * math.sin(r), thick=0.0026 * s)
    else:
        p.cyl((cx, cy - 0.002 * s, zf + 0.0015), 0.0075 * s, 0.0030, axis='Z', seg=18, bevel=0.001, bseg=2)
        bar_between(p, cx, cy, zf, -0.006 * s, -0.013 * s, 0.006 * s, -0.013 * s, thick=0.0026 * s)
        for (dx, dy) in ((0, 1), (-1, 0), (1, 0), (-0.7, 0.7), (0.7, 0.7)):
            L = math.hypot(dx, dy); dx /= L; dy /= L
            bar_between(p, cx, cy, zf, dx * 0.011 * s, dy * 0.011 * s, dx * 0.017 * s, dy * 0.017 * s, thick=0.0024 * s)

def icon_fan(p, cx, cy, zf, s=1.0):
    p.cyl((cx, cy, zf + 0.0015), 0.004 * s, 0.0030, axis='Z', seg=14, bevel=0.001, bseg=2)
    for a in (0, 90, 180, 270):
        r = math.radians(a + 30.0); ox = 0.010 * s * math.cos(math.radians(a)); oy = 0.010 * s * math.sin(math.radians(a))
        bar_between(p, cx, cy, zf, ox - 0.004 * s * math.cos(r), oy - 0.004 * s * math.sin(r), ox + 0.005 * s * math.cos(r), oy + 0.005 * s * math.sin(r), thick=0.0052 * s)

def icon_defrost(p, cx, cy, zf, s=1.0):
    bar_between(p, cx, cy, zf, -0.010 * s, 0.009 * s, 0.010 * s, 0.009 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.010 * s, 0.009 * s, -0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0.010 * s, 0.009 * s, 0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.013 * s, -0.007 * s, 0.013 * s, -0.007 * s, 0.0022 * s)
    for ox in (-0.005 * s, 0.005 * s):
        bar_between(p, cx, cy, zf, ox - 0.003 * s, -0.003 * s, ox + 0.002 * s, 0.004 * s, 0.0020 * s)

def icon_hazard(p, cx, cy, zf, s=1.0):
    bar_between(p, cx, cy, zf, -0.004 * s, 0.012 * s, 0.004 * s, 0.012 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.004 * s, 0.012 * s, -0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0.004 * s, 0.012 * s, 0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.013 * s, -0.007 * s, 0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0, 0.004 * s, 0, -0.001 * s, 0.0032 * s)
    p.cyl((cx, cy - 0.0045 * s, zf + 0.0015), 0.0016 * s, 0.0030, axis='Z', seg=12)

def icon_radio(p, cx, cy, zf, s=1.0):
    bar_between(p, cx, cy, zf, -0.010 * s, -0.008 * s, 0.010 * s, -0.008 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.010 * s, -0.008 * s, -0.010 * s, 0.006 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0.010 * s, -0.008 * s, 0.010 * s, 0.006 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.010 * s, 0.006 * s, 0.010 * s, 0.006 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0.006 * s, 0.006 * s, 0.012 * s, 0.014 * s, 0.0022 * s)
    p.cyl((cx - 0.003 * s, cy - 0.001 * s, zf + 0.0015), 0.004 * s, 0.0030, axis='Z', seg=14)
    p.cyl((cx + 0.004 * s, cy - 0.001 * s, zf + 0.0015), 0.0022 * s, 0.0030, axis='Z', seg=12)

def icon_wiper(p, cx, cy, zf, s=1.0):
    p.torus((cx, cy - 0.006 * s, zf + 0.0015), 0.013 * s, 0.0020 * s, axis='Z', major=16, minor=6, arc_start=math.radians(15), arc=math.radians(150))
    bar_between(p, cx, cy, zf, 0.0, -0.007 * s, 0.011 * s, 0.004 * s, 0.0024 * s)
    p.cyl((cx, cy - 0.007 * s, zf + 0.0015), 0.003 * s, 0.0030, axis='Z', seg=12)

def icon_horn(p, cx, cy, zf, s=1.0):
    tri(p, cx, cy, zf, [(-0.009 * s, 0.002 * s), (-0.009 * s, -0.006 * s), (-0.002 * s, -0.006 * s), (0.004 * s, -0.011 * s), (0.004 * s, 0.007 * s), (-0.002 * s, 0.002 * s)])
    p.torus((cx + 0.004 * s, cy - 0.002 * s, zf + 0.0015), 0.008 * s, 0.0018 * s, axis='Z', major=14, minor=6, arc_start=math.radians(-55), arc=math.radians(110))
    p.torus((cx + 0.004 * s, cy - 0.002 * s, zf + 0.0015), 0.013 * s, 0.0016 * s, axis='Z', major=16, minor=6, arc_start=math.radians(-45), arc=math.radians(90))

def add_screw(part, cx, cy, z_front, r=0.0055, depth=0.005, slot_angle=30.0):
    part.cyl((cx, cy, z_front + depth * 0.5), r, depth, axis='Z', seg=16, bevel=r * 0.28, bseg=2)
    a = math.radians(slot_angle)
    bar_between(part, 0, 0, z_front - 0.0012, cx - math.cos(a) * r * 0.75, cy - math.sin(a) * r * 0.75, cx + math.cos(a) * r * 0.75, cy + math.sin(a) * r * 0.75, thick=r * 0.22, depth=0.0018, bevel=0.0004)

# ---------- Корень ----------
root = new_empty("OverheadShutterPanel", None)

o_metal = Part("Overhead_HousingMetal", "CockpitMetalDark", root)
o_mid = Part("Overhead_HousingMid", "CockpitMetalMid", root)
o_beige = Part("Overhead_PlasticBeige", "CockpitPlasticBeige", root)
o_olive = Part("Overhead_PlasticOlive", "CockpitPlasticOlive", root)
o_steel = Part("Overhead_Steel", "CockpitSteel", root)
o_chrome = Part("Overhead_Chrome", "CockpitChrome", root)
o_rubber = Part("Overhead_Rubber", "CockpitRubber", root)
o_leather = Part("Overhead_Leather", "CockpitLeather", root)
o_warm = Part("Overhead_LeatherWarm", "CockpitLeatherWarm", root)
o_stitch = Part("Overhead_Stitch", "CockpitStitch", root)
o_amber = Part("Overhead_AmberGlow", "CockpitAmberGlow", root)
o_dim = Part("Overhead_AmberDim", "CockpitAmberDim", root)
o_green = Part("Overhead_GreenGlow", "CockpitGreenGlow", root)
o_red = Part("Overhead_RedGlow", "CockpitRedGlow", root)
o_cyan = Part("Overhead_CyanGlow", "CockpitCyanGlow", root)
o_wire = Part("Overhead_WireBlack", "CockpitWireBlack", root)
o_wire_red = Part("Overhead_WireRed", "CockpitWireRed", root)
o_wire_yel = Part("Overhead_WireYellow", "CockpitWireYellow", root)
o_key = Part("Overhead_KeyCap", "CockpitKeyCap", root)
o_icon = Part("Overhead_KeyGlow", "CockpitKeyGlow", root)
o_ink = Part("Overhead_Ink", "CockpitInk", root)

# ============ 1. КОРПУС ПОТОЛОЧНОЙ КОНСОЛИ ============
# Задняя несущая плита и мягкий объёмный корпус (крупные фаски + Subdivision Surface для обтекаемости).
o_metal.rounded_plate(0.0, 0.0, 0.042, 1.98, 0.235, 0.030, r=0.045, bevel=0.008, bseg=2, seg=8)
o_metal.box((0.0, 0.0, 0.010), (2.10, 0.315, 0.078), bevel=0.032, seg=4)
o_metal.subsurf = 1
# Передняя лицевая панель (тёмный серо-зелёный металл) со скруглённым контуром.
o_mid.rounded_plate(0.0, 0.0, -0.049, 2.04, 0.262, 0.020, r=0.050, bevel=0.006, bseg=3, seg=8)
# Тёплые кожаные бруски-валики по верхнему и нижнему краю (мягкая обивка с прострочкой).
o_warm.box((0.0, 0.168, -0.030), (2.02, 0.048, 0.090), bevel=0.022, seg=5)
o_warm.subsurf = 1
o_warm.box((0.0, -0.166, -0.024), (2.00, 0.040, 0.084), bevel=0.019, seg=5)
for i in range(56):
    x = -0.96 + i * (1.92 / 55.0)
    o_stitch.box((x, 0.150, -0.082), (0.016, 0.0034, 0.0034), bevel=0.0011, seg=1)
    o_stitch.box((x, -0.150, -0.074), (0.016, 0.0032, 0.0032), bevel=0.0011, seg=1)
# Боковые торцевые накладки (бежевый пластик) с вентиляционными прорезями.
for side in (-1.0, 1.0):
    o_beige.box((side * 1.035, 0.0, -0.006), (0.075, 0.300, 0.104), bevel=0.028, seg=4)
    o_chrome.box((side * 1.043, 0.0, -0.060), (0.022, 0.200, 0.010), bevel=0.004, seg=2)
    for k in range(4):
        o_ink.box((side * 1.028, 0.070 - k * 0.040, -0.056), (0.048, 0.012, 0.012), bevel=0.004, seg=2)
    add_screw(o_steel, side * 1.036, 0.118, -0.062, r=0.0065, depth=0.005, slot_angle=20 + side * 40)
    add_screw(o_steel, side * 1.036, -0.118, -0.062, r=0.0065, depth=0.005, slot_angle=65 - side * 30)
# Хром-молдинги и тёплая янтарная линия подсветки под нижней кромкой.
o_chrome.box((0.0, 0.132, -0.067), (1.86, 0.0075, 0.010), bevel=0.0028, seg=2)
o_chrome.box((0.0, -0.132, -0.062), (1.82, 0.0075, 0.010), bevel=0.0028, seg=2)
o_dim.box((0.0, -0.146, -0.071), (1.70, 0.0075, 0.009), bevel=0.0028, seg=2)
# Декоративные винты по углам лицевой панели.
for (sx, sy) in ((-0.985, 0.120), (0.985, 0.120), (-0.985, -0.120), (0.985, -0.120), (-0.60, 0.120), (0.60, 0.120)):
    add_screw(o_steel, sx, sy, -0.063, r=0.0060, depth=0.005, slot_angle=25 + sx * 120)

# ============ 2. МАССИВНАЯ СКРУГЛЁННАЯ РУЧКА-ПОРУЧЕНЬ ============
# Несущая U-образная стальная труба (гладкая, Катмулл-Ром, 14 сторон) + кожаная обмотка с рёбрами хвата.
handle_pts = [(-0.455, -0.078, -0.050), (-0.452, -0.090, -0.098), (-0.425, -0.108, -0.122), (-0.350, -0.118, -0.132),
              (0.0, -0.120, -0.134), (0.350, -0.118, -0.132), (0.425, -0.108, -0.122), (0.452, -0.090, -0.098), (0.455, -0.078, -0.050)]
o_steel.tube(handle_pts, 0.0225, sides=16, per_seg=10, radius_fn=lambda t: 0.021 + 0.0045 * math.sin(math.pi * t))
# Массивная кожаная хват-накладка по центру (толстая, скруглённая, 56×24).
o_leather.cyl((0.0, -0.118, -0.132), 0.0325, 0.585, axis='X', seg=36, bevel=0.016, bseg=4)
# Хромовые фланцы-обжимы по краям хвата.
for sx in (-0.300, 0.300):
    o_chrome.cyl((sx, -0.118, -0.132), 0.0350, 0.034, axis='X', seg=32, bevel=0.008, bseg=3)
    o_chrome.torus((sx, -0.118, -0.132), 0.0325, 0.0038, axis='X', major=32, minor=8)
# Рёбра хвата (мягкие валики-насечки) вдоль кожаной ручки.
for k in range(-3, 4):
    x = k * 0.078
    o_leather.torus((x, -0.118, -0.132), 0.0325, 0.0058, axis='X', major=32, minor=10)
# Стальные кронштейны-площадки крепления поручня к панели (с болтами).
for side in (-1.0, 1.0):
    o_steel.rounded_plate(side * 0.462, -0.070, -0.060, 0.086, 0.118, 0.028, r=0.020, bevel=0.007, bseg=3)
    o_chrome.torus((side * 0.456, -0.079, -0.075), 0.0255, 0.0045, axis='X', major=28, minor=8)
    add_screw(o_steel, side * 0.462, -0.033, -0.077, r=0.0055, depth=0.004, slot_angle=40)
    add_screw(o_steel, side * 0.462, -0.108, -0.077, r=0.0055, depth=0.004, slot_angle=110)

# ============ 3. КЛАВИШИ С ПОДСВЕТКОЙ (8 штук, 2 блока 2×2 по краям от центра) ============
key_cols_left = [-0.795, -0.675]
key_cols_right = [0.675, 0.795]
key_rows = [0.052, -0.050]
key_icons = [
    [("head", "fan"), ("cabin", "defrost")],    # левый блок: фары, вентилятор / салонный свет, обдув стекла
    [("hazard", "radio"), ("wiper", "horn")],   # правый блок: аварийка, радио / дворники, клаксон
]
key_index = 0
for block, cols in enumerate((key_cols_left, key_cols_right)):
    for r in range(2):
        for c in range(2):
            cx = cols[c]; cy = key_rows[r]
            # 1) Утопленное гнездо-безель клавиши.
            o_metal.frame_ring(cx, cy, -0.056, 0.104, 0.094, 0.078, 0.068, 0.028, r_out=0.020, r_in=0.013, seg=5, bevel=0.0045, bseg=2)
            # 2) Светящееся гало-кольцо подсветки клавиши (янтарное слева, бирюзовое справа).
            halo = o_amber if block == 0 else o_cyan
            halo.frame_ring(cx, cy, -0.0640, 0.094, 0.084, 0.086, 0.076, 0.007, r_out=0.016, r_in=0.012, seg=5, bevel=0.0018, bseg=1)
            # 3) Сама клавиша: скруглённый колпачок с мягкой фаской и лёгким наклоном.
            o_key.rounded_plate(cx, cy, -0.0705, 0.080, 0.070, 0.030, r=0.014, bevel=0.007, bseg=3, seg=6)
            # Внутренняя светлая вставка-окошко под пиктограмму.
            o_key.rounded_plate(cx, cy, -0.0858, 0.060, 0.050, 0.003, r=0.010, bevel=0.001, bseg=1, seg=5)
            # 4) Светящаяся пиктограмма на клавише (объёмная геометрия, без текста).
            kind = key_icons[block][r][c]
            if kind in ("head", "cabin"):
                icon_light(o_icon, cx, cy, -0.0880, 1.05, kind)
            elif kind == "fan": icon_fan(o_icon, cx, cy, -0.0880, 1.05)
            elif kind == "defrost": icon_defrost(o_icon, cx, cy, -0.0880, 1.05)
            elif kind == "hazard": icon_hazard(o_icon, cx, cy, -0.0880, 1.05)
            elif kind == "radio": icon_radio(o_icon, cx, cy, -0.0880, 1.05)
            elif kind == "wiper": icon_wiper(o_icon, cx, cy, -0.0880, 1.05)
            else: icon_horn(o_icon, cx, cy, -0.0880, 1.05)
            # 5) Микро-светодиод состояния в углу клавиши.
            (o_green if (key_index % 3 == 0) else (o_amber if key_index % 3 == 1 else o_dim)).cyl((cx + 0.028, cy - 0.025, -0.0858), 0.0032, 0.003, axis='Z', seg=12)
            key_index += 1

# ============ 4. МАСТЕР-КНОПКИ С ЗАЩИТНЫМИ СКОБАМИ ПО КРАЯМ ============
for side, glow in ((-1.0, o_amber), (1.0, o_red)):
    bx, by = side * 0.918, -0.004
    # Подиум и безель.
    o_metal.rounded_plate(bx, by, -0.062, 0.126, 0.190, 0.022, r=0.024, bevel=0.006, bseg=2)
    o_olive.rounded_plate(bx, by, -0.074, 0.112, 0.170, 0.012, r=0.020, bevel=0.004, bseg=2)
    o_steel.cyl((bx, by, -0.084), 0.054, 0.026, axis='Z', seg=36, bevel=0.008, bseg=3)
    o_chrome.torus((bx, by, -0.097), 0.050, 0.0068, axis='Z', major=40, minor=10, scale=(1.0, 1.0, 0.85))
    o_rubber.cyl((bx, by, -0.099), 0.045, 0.008, axis='Z', seg=32, bevel=0.003, bseg=2)
    # Светящийся купол мастер-кнопки + внутреннее кольцо.
    glow.sphere((bx, by, -0.103), 0.038, scale=(1.0, 1.0, 0.42), seg=32, rings=16)
    glow.torus((bx, by, -0.103), 0.041, 0.0030, axis='Z', major=36, minor=8)
    o_ink.torus((bx, by, -0.1175), 0.026, 0.0026, axis='Z', major=28, minor=8, arc_start=math.radians(-140), arc=math.radians(280))
    # Защитные скобы: две боковые стальные стойки + верхняя и нижняя перемычки (клетка вокруг кнопки).
    for sx in (-0.064, 0.064):
        o_steel.box((bx + sx, by, -0.088), (0.015, 0.176, 0.078), bevel=0.007, seg=4)
        o_chrome.box((bx + sx, by, -0.126), (0.009, 0.150, 0.010), bevel=0.004, seg=3)
        add_screw(o_steel, bx + sx, by + 0.070, -0.127, r=0.0050, depth=0.004, slot_angle=35)
        add_screw(o_steel, bx + sx, by - 0.070, -0.127, r=0.0050, depth=0.004, slot_angle=120)
    for sy in (-0.080, 0.080):
        o_steel.box((bx, by + sy, -0.088), (0.142, 0.015, 0.078), bevel=0.007, seg=4)
        o_chrome.box((bx, by + sy, -0.126), (0.118, 0.009, 0.010), bevel=0.004, seg=3)
        add_screw(o_steel, bx, by + sy, -0.127, r=0.0050, depth=0.004, slot_angle=60)
    # Крепёжные ушки скоб к лицевой панели.
    o_steel.box((bx, by, -0.054), (0.160, 0.190, 0.016), bevel=0.008, seg=3)

# ============ 5. ЦЕНТРАЛЬНАЯ МАТРИЦА 4×4 (16 круглых ламп-индикаторов) ============
o_metal.rounded_plate(0.0, 0.032, -0.052, 0.292, 0.206, 0.016, r=0.032, bevel=0.006, bseg=2, seg=6)
o_chrome.frame_ring(0.0, 0.032, -0.061, 0.302, 0.216, 0.272, 0.186, 0.010, r_out=0.034, r_in=0.030, seg=6, bevel=0.003, bseg=2)
o_rubber.rounded_plate(0.0, 0.032, -0.060, 0.270, 0.184, 0.006, r=0.028, bevel=0.002, bseg=1, seg=6)
lamp_colors = [
    [o_amber, o_amber, o_green, o_amber],
    [o_green, o_amber, o_amber, o_red],
    [o_cyan, o_cyan, o_green, o_green],
    [o_amber, o_red, o_amber, o_red],
]
for r in range(4):
    for c in range(4):
        lx = (c - 1.5) * 0.062
        ly = 0.032 + (1.5 - r) * 0.046
        o_steel.torus((lx, ly, -0.0655), 0.0118, 0.0030, axis='Z', major=22, minor=8)
        o_ink.cyl((lx, ly, -0.0645), 0.0100, 0.004, axis='Z', seg=20)
        lamp_colors[r][c].sphere((lx, ly, -0.0680), 0.0086, scale=(1.0, 1.0, 0.55), seg=18, rings=10)
        lamp_colors[r][c].cyl((lx, ly, -0.0655), 0.0052, 0.008, axis='Z', seg=14)
# Тонкие разделительные линии матрицы (гравировка).
for r in range(1, 4):
    o_ink.box((0.0, 0.032 + (1.5 - r) * 0.046 + 0.023, -0.0625), (0.256, 0.0026, 0.003), bevel=0.0008, seg=1)

# ============ 6. КРЕПЛЕНИЯ К КРЫШЕ, КАБЕЛИ, ЗАДНЯЯ КРЫШКА ============
# Задняя крышка-кожух и мощные кронштейны к потолку (в локальных осях +Z — к крыше).
o_metal.rounded_plate(0.0, 0.0, 0.064, 1.92, 0.220, 0.046, r=0.040, bevel=0.010, bseg=2, seg=8)
for sx in (-0.74, 0.74):
    o_steel.box((sx, 0.0, 0.100), (0.130, 0.240, 0.060), bevel=0.016, seg=3)
    o_chrome.box((sx, 0.0, 0.131), (0.094, 0.200, 0.012), bevel=0.004, seg=2)
for sx in (-0.22, 0.22):
    o_steel.box((sx, 0.0, 0.094), (0.085, 0.170, 0.052), bevel=0.014, seg=3)
# Проводка: жгуты уходят от задней крышки к крыше, с хомутами и разъёмами.
o_wire.tube([(-0.88, 0.030, 0.070), (-0.90, 0.040, 0.105), (-0.86, 0.060, 0.135), (-0.80, 0.080, 0.150)], 0.011, sides=12, per_seg=8)
o_wire_red.tube([(-0.84, 0.020, 0.070), (-0.86, 0.030, 0.110), (-0.82, 0.055, 0.142), (-0.77, 0.075, 0.155)], 0.0075, sides=10, per_seg=8)
o_wire_yel.tube([(0.80, 0.045, 0.070), (0.84, 0.052, 0.104), (0.82, 0.070, 0.134), (0.78, 0.085, 0.150)], 0.0070, sides=10, per_seg=8)
o_wire.tube([(0.42, 0.032, 0.070), (0.46, 0.030, 0.100), (0.44, 0.048, 0.130), (0.40, 0.062, 0.146)], 0.0085, sides=10, per_seg=8)
for (wx, wy, wz) in ((-0.86, 0.040, 0.082), (0.82, 0.050, 0.082), (0.44, 0.034, 0.082)):
    o_chrome.box((wx, wy, wz), (0.036, 0.022, 0.020), bevel=0.006, seg=2)
# Маленькие клеммные шпильки на задней крышке (для фактуры).
for k in range(3):
    o_steel.cyl((0.60 + k * 0.045, -0.055, 0.074), 0.010, 0.016, axis='Z', seg=16, bevel=0.003, bseg=2)

for mb in (o_metal, o_mid, o_beige, o_olive, o_steel, o_chrome, o_rubber, o_leather, o_warm, o_stitch, o_amber, o_dim, o_green, o_red, o_cyan, o_wire, o_wire_red, o_wire_yel, o_key, o_icon, o_ink):
    mb.finish()

rk.export_fbx(OUT, save_blend=BLEND)
print("OVERHEAD_SHUTTER_PANEL_FBX_OK", OUT)
