# -*- coding: utf-8 -*-
# Генератор детализированной ретро-индустриальной кабины Lunar Board (v0.60, стиль Pacific Drive / графика 2018):
#  • мягкая обтекаемая торпеда конца 80-х с фактурной обивкой (CockpitLeather + строчка), козырьком от бликов,
#    боковыми дефлекторами-«глазками», радиоприёмником, бардачком и нижней консолью;
#  • приборная ниша с плавной литой рамкой, аналоговыми круглыми шкалами со стрелками (2 доп. прибора + безель Гейгера/заряда),
#    тумблерами с подсвеченными пиктограммами (без 3D-текста);
#  • центральная консоль с пиктограммами на клавишах-легендах и точёными ручками;
#  • пузатый ЭЛТ-корпус радара со скруглёнными формами, козырьком, вентиляцией, ручками и проводами;
#  • эргономичный руль с утолщённым ободом, литыми спицами, ступицей с эмблемой и подрулевыми рычагами на колонке.
# Геометрия: Bevel (2–5 сегментов), Subdivision Surface для мягких подушек, Weighted Normal на каждой части.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_cockpit.py
# Узлы-контракты FBX (в локальном нуле, как в v0.43): DashBody, DashPanelFrame, ConsoleFrame, CrtHousing, SteeringWheel.
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix, Euler
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk
from retro_kit import Part, make_mat, new_empty

OUT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Vehicle", "LunarRover_Cockpit.fbx"))
BLEND = os.path.join(os.path.dirname(os.path.abspath(__file__)), "LunarRover_Cockpit.blend")
os.makedirs(os.path.dirname(OUT), exist_ok=True)

rk.setup_scene()

# ---------- Материалы: расширенная ретро-индустриальная палитра (имена Cockpit* совместимы с LunarCockpitAssetSetup) ----------
MAT = {
    "CockpitMetalDark": make_mat("CockpitMetalDark", (0.050, 0.060, 0.065), 0.38, 0.56),
    "CockpitMetalMid": make_mat("CockpitMetalMid", (0.115, 0.130, 0.130), 0.34, 0.58),
    "CockpitPlasticBeige": make_mat("CockpitPlasticBeige", (0.43, 0.40, 0.29), 0.06, 0.70),
    "CockpitPlasticOlive": make_mat("CockpitPlasticOlive", (0.25, 0.28, 0.20), 0.05, 0.74),
    "CockpitSteel": make_mat("CockpitSteel", (0.46, 0.47, 0.43), 0.82, 0.38),
    "CockpitRubber": make_mat("CockpitRubber", (0.022, 0.025, 0.027), 0.0, 0.92),
    "CockpitAmberGlow": make_mat("CockpitAmberGlow", (1.0, 0.62, 0.22), 0.0, 0.30, emission=(1.9, 0.95, 0.28), emission_strength=2.4),
    "CockpitAmberDim": make_mat("CockpitAmberDim", (0.85, 0.42, 0.12), 0.05, 0.42, emission=(0.75, 0.32, 0.07), emission_strength=1.2),
    # --- новые материалы v0.60 ---
    "CockpitLeather": make_mat("CockpitLeather", (0.070, 0.052, 0.040), 0.0, 0.74, coat=0.08),            # тёмная фактурная кожа/винил торпедо.
    "CockpitLeatherWarm": make_mat("CockpitLeatherWarm", (0.185, 0.125, 0.070), 0.0, 0.70, coat=0.06),     # тёплая бежево-коричневая обивка козырька/поручня.
    "CockpitStitch": make_mat("CockpitStitch", (0.58, 0.47, 0.30), 0.0, 0.85),                            # строчка/нитки.
    "CockpitChrome": make_mat("CockpitChrome", (0.74, 0.76, 0.78), 0.95, 0.16, coat=0.3),                 # хром безелей и ручек.
    "CockpitCopper": make_mat("CockpitCopper", (0.55, 0.27, 0.12), 0.90, 0.34),                           # медь клемм/катушек.
    "CockpitDialFace": make_mat("CockpitDialFace", (0.80, 0.74, 0.56), 0.0, 0.48, emission=(0.85, 0.62, 0.30), emission_strength=0.55), # тёплое ламповое поле шкалы.
    "CockpitInk": make_mat("CockpitInk", (0.025, 0.025, 0.022), 0.0, 0.55),                               # тёмные риски/надписи на шкалах.
    "CockpitNeedleRed": make_mat("CockpitNeedleRed", (1.0, 0.22, 0.06), 0.0, 0.40, emission=(1.0, 0.16, 0.04), emission_strength=1.6), # светящаяся стрелка.
    "CockpitGreenGlow": make_mat("CockpitGreenGlow", (0.20, 0.95, 0.45), 0.0, 0.30, emission=(0.16, 1.55, 0.5), emission_strength=2.6),
    "CockpitRedGlow": make_mat("CockpitRedGlow", (1.0, 0.12, 0.07), 0.0, 0.30, emission=(1.9, 0.12, 0.06), emission_strength=2.6),
    "CockpitCyanGlow": make_mat("CockpitCyanGlow", (0.28, 0.86, 1.0), 0.0, 0.32, emission=(0.2, 0.95, 1.65), emission_strength=2.4),
    "CockpitGlass": make_mat("CockpitGlass", (0.30, 0.42, 0.5), 0.10, 0.04, alpha=0.20, coat=0.6),        # прозрачное стекло шкал.
    "CockpitWireBlack": make_mat("CockpitWireBlack", (0.014, 0.015, 0.017), 0.0, 0.58),
    "CockpitWireRed": make_mat("CockpitWireRed", (0.48, 0.075, 0.05), 0.0, 0.52),
    "CockpitWireYellow": make_mat("CockpitWireYellow", (0.72, 0.55, 0.12), 0.0, 0.52),
    "CockpitKeyCap": make_mat("CockpitKeyCap", (0.032, 0.036, 0.045), 0.15, 0.42, coat=0.12),             # матовый тёмный пластик клавиш.
    "CockpitKeyGlow": make_mat("CockpitKeyGlow", (1.0, 0.76, 0.42), 0.0, 0.35, emission=(1.65, 0.95, 0.35), emission_strength=2.8), # светящиеся пиктограммы клавиш.
}

def M(name): return MAT[name]

# ---------- ИКОНОГРАФИКА (геометрия, без 3D-текста) ----------
def bar_between(p, cx, cy, zf, x0, y0, x1, y1, thick=0.0022, depth=0.0032, bevel=0.0008):
    dx = x1 - x0; dy = y1 - y0; L = math.sqrt(dx * dx + dy * dy)
    if L < 1e-6: return
    ang = math.degrees(math.atan2(dy, dx))
    p.box((cx + (x0 + x1) * 0.5, cy + (y0 + y1) * 0.5, zf + depth * 0.5), (L, thick, depth), rot=(0, 0, ang), bevel=bevel, seg=2)

def tri(p, cx, cy, zf, pts, depth=0.0032):
    p.poly2d(pts, cx, cy, zf, depth)

def icon_light(p, cx, cy, zf, s=1.0, kind="head"):
    """Пиктограммы освещения/фар/салона (светящиеся)."""
    if kind == "head":
        p.cyl((cx - 0.006 * s, cy, zf + 0.0016), 0.009 * s, 0.0032, axis='Z', seg=18, bevel=0.0012, bseg=2)
        for a in (-26.0, 0.0, 26.0):
            r = math.radians(a); x0 = -0.006 * s + 0.011 * s * math.cos(r); y0 = cy - cy + 0.011 * s * math.sin(r)
            bar_between(p, cx, cy, zf, x0, y0, x0 + 0.012 * s * math.cos(r), y0 + 0.012 * s * math.sin(r), thick=0.0026 * s)
    else:  # салонная лампа-колба
        p.cyl((cx, cy - 0.002 * s, zf + 0.0016), 0.0075 * s, 0.0032, axis='Z', seg=18, bevel=0.001, bseg=2)
        bar_between(p, cx, cy, zf, -0.006 * s, -0.013 * s, 0.006 * s, -0.013 * s, thick=0.0026 * s)
        for (dx, dy) in ((0, 1), (-1, 0), (1, 0), (-0.7, 0.7), (0.7, 0.7)):
            L = math.hypot(dx, dy); dx /= L; dy /= L
            bar_between(p, cx, cy, zf, dx * 0.011 * s, dy * 0.011 * s, dx * 0.017 * s, dy * 0.017 * s, thick=0.0024 * s)

def icon_fan(p, cx, cy, zf, s=1.0):
    p.cyl((cx, cy, zf + 0.0016), 0.004 * s, 0.0032, axis='Z', seg=14, bevel=0.001, bseg=2)
    for a in (0, 90, 180, 270):
        r = math.radians(a + 30.0); ox = 0.010 * s * math.cos(math.radians(a)); oy = 0.010 * s * math.sin(math.radians(a))
        bar_between(p, cx, cy, zf, ox - 0.004 * s * math.cos(r), oy - 0.004 * s * math.sin(r), ox + 0.005 * s * math.cos(r), oy + 0.005 * s * math.sin(r), thick=0.0052 * s)

def icon_defrost(p, cx, cy, zf, s=1.0):
    # Трапеция стекла + две стрелки обдува.
    bar_between(p, cx, cy, zf, -0.010 * s, 0.008 * s, 0.010 * s, 0.008 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.010 * s, 0.008 * s, -0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0.010 * s, 0.008 * s, 0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.013 * s, -0.007 * s, 0.013 * s, -0.007 * s, 0.0022 * s)
    for ox in (-0.005 * s, 0.005 * s):
        bar_between(p, cx, cy, zf, ox - 0.003 * s, -0.003 * s, ox + 0.002 * s, 0.003 * s, 0.0020 * s)

def icon_hazard(p, cx, cy, zf, s=1.0):
    # Треугольник из трёх полос + восклицательный знак.
    bar_between(p, cx, cy, zf, -0.004 * s, 0.012 * s, 0.004 * s, 0.012 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.004 * s, 0.012 * s, -0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0.004 * s, 0.012 * s, 0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.013 * s, -0.007 * s, 0.013 * s, -0.007 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0, 0.004 * s, 0, -0.001 * s, 0.0032 * s)
    p.cyl((cx, cy - 0.0045 * s, zf + 0.0016), 0.0016 * s, 0.0032, axis='Z', seg=12)

def icon_radio(p, cx, cy, zf, s=1.0):
    bar_between(p, cx, cy, zf, -0.010 * s, -0.008 * s, 0.010 * s, -0.008 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.010 * s, -0.008 * s, -0.010 * s, 0.006 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0.010 * s, -0.008 * s, 0.010 * s, 0.006 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, -0.010 * s, 0.006 * s, 0.010 * s, 0.006 * s, 0.0022 * s)
    bar_between(p, cx, cy, zf, 0.006 * s, 0.006 * s, 0.012 * s, 0.014 * s, 0.0022 * s)
    p.cyl((cx - 0.003 * s, cy - 0.001 * s, zf + 0.0016), 0.004 * s, 0.0032, axis='Z', seg=14)
    p.cyl((cx + 0.004 * s, cy - 0.001 * s, zf + 0.0016), 0.0022 * s, 0.0032, axis='Z', seg=12)

def icon_wiper(p, cx, cy, zf, s=1.0):
    p.torus((cx, cy - 0.006 * s, zf + 0.0016), 0.013 * s, 0.0020 * s, axis='Z', major=16, minor=6, arc_start=math.radians(15), arc=math.radians(150))
    bar_between(p, cx, cy, zf, 0.0, -0.007 * s, 0.011 * s, 0.004 * s, 0.0024 * s)
    p.cyl((cx, cy - 0.007 * s, zf + 0.0016), 0.003 * s, 0.0032, axis='Z', seg=12)

def icon_horn(p, cx, cy, zf, s=1.0):
    tri(p, cx, cy, zf, [(-0.009 * s, 0.002 * s), (-0.009 * s, -0.006 * s), (-0.002 * s, -0.006 * s), (0.004 * s, -0.011 * s), (0.004 * s, 0.007 * s), (-0.002 * s, 0.002 * s)])
    p.torus((cx + 0.004 * s, cy - 0.002 * s, zf + 0.0016), 0.008 * s, 0.0018 * s, axis='Z', major=14, minor=6, arc_start=math.radians(-55), arc=math.radians(110))
    p.torus((cx + 0.004 * s, cy - 0.002 * s, zf + 0.0016), 0.013 * s, 0.0016 * s, axis='Z', major=16, minor=6, arc_start=math.radians(-45), arc=math.radians(90))

def icon_door(p, cx, cy, zf, s=1.0):
    # Дверь-створка с проёмом и стрелкой выхода.
    bar_between(p, cx, cy, zf, -0.011 * s, -0.010 * s, -0.011 * s, 0.010 * s, 0.0024 * s)
    bar_between(p, cx, cy, zf, -0.011 * s, 0.010 * s, 0.001 * s, 0.010 * s, 0.0024 * s)
    bar_between(p, cx, cy, zf, -0.011 * s, -0.010 * s, 0.001 * s, -0.010 * s, 0.0024 * s)
    bar_between(p, cx, cy, zf, 0.001 * s, -0.008 * s, 0.011 * s, -0.004 * s, 0.0024 * s)
    bar_between(p, cx, cy, zf, 0.001 * s, 0.008 * s, 0.011 * s, 0.004 * s, 0.0024 * s)
    bar_between(p, cx, cy, zf, -0.005 * s, 0.0, 0.006 * s, 0.0, 0.0024 * s)
    p.cyl((cx - 0.006 * s, cy - 0.002 * s, zf + 0.0016), 0.0022 * s, 0.0032, axis='Z', seg=12)

def icon_seal(p, cx, cy, zf, s=1.0):
    # Герметизация: окно со створками-жалюзи и замком.
    bar_between(p, cx, cy, zf, -0.011 * s, 0.009 * s, 0.011 * s, 0.009 * s, 0.0024 * s)
    bar_between(p, cx, cy, zf, -0.011 * s, -0.009 * s, 0.011 * s, -0.009 * s, 0.0024 * s)
    bar_between(p, cx, cy, zf, -0.011 * s, -0.009 * s, -0.011 * s, 0.009 * s, 0.0024 * s)
    bar_between(p, cx, cy, zf, 0.011 * s, -0.009 * s, 0.011 * s, 0.009 * s, 0.0024 * s)
    for oy in (0.003 * s, -0.003 * s):
        bar_between(p, cx, cy, zf, -0.007 * s, oy, 0.007 * s, oy, 0.0020 * s)
    p.cyl((cx, cy - 0.011 * s, zf + 0.0016), 0.0035 * s, 0.0032, axis='Z', seg=12)

def icon_reset(p, cx, cy, zf, s=1.0):
    # Перезапуск: круговая стрелка.
    p.torus((cx, cy, zf + 0.0016), 0.009 * s, 0.0022 * s, axis='Z', major=20, minor=6, arc_start=math.radians(-60), arc=math.radians(285))
    tri(p, cx, cy, zf, [(0.004 * s, 0.012 * s), (0.012 * s, 0.008 * s), (0.012 * s, 0.004 * s), (0.007 * s, 0.006 * s)])
    p.cyl((cx, cy, zf + 0.0016), 0.0026 * s, 0.0032, axis='Z', seg=12)

def icon_boost(p, cx, cy, zf, s=1.0):
    # Форсаж: двойная шеврон-стрелка.
    for ox in (-0.006 * s, 0.003 * s):
        bar_between(p, cx, cy, zf, ox, 0.008 * s, ox + 0.007 * s, 0.0, 0.0028 * s)
        bar_between(p, cx, cy, zf, ox + 0.007 * s, 0.0, ox, -0.008 * s, 0.0028 * s)
    p.cyl((cx + 0.010 * s, cy, zf + 0.0016), 0.0024 * s, 0.0032, axis='Z', seg=12)

# ---------- ДОПОЛНИТЕЛЬНЫЕ ДЕТАЛИ ----------
def add_knob(body, trim, cx, cy, z_front, r, depth=0.030, angle=0.0, seg=28):
    """Точёная ручка с проточкой и насечкой (body — корпус, trim — хром/сталь)."""
    body.cyl((cx, cy, z_front + depth * 0.5), r, depth, axis='Z', seg=seg, bevel=r * 0.20, bseg=3, radius2=r * 0.86)
    trim.torus((cx, cy, z_front + r * 0.20), r * 0.92, r * 0.085, axis='Z', major=seg, minor=8)
    trim.cyl((cx, cy, z_front - 0.0035), r * 0.66, 0.007, axis='Z', seg=24, bevel=r * 0.12, bseg=2)
    a = math.radians(angle)
    nx = cx + math.cos(a) * r * 0.34; ny = cy + math.sin(a) * r * 0.34
    bar_between(body, 0, 0, z_front - 0.0095, nx - math.cos(a) * r * 0.30, ny - math.sin(a) * r * 0.30, nx + math.cos(a) * r * 0.30, ny + math.sin(a) * r * 0.30, thick=r * 0.16, depth=0.0028)
    # Мелкие насечки по ободу.
    for k in range(16):
        b = 2.0 * math.pi * k / 16.0
        trim.box((cx + math.cos(b) * r * 0.985, cy + math.sin(b) * r * 0.985, z_front + depth * 0.42), (r * 0.10, r * 0.06, depth * 0.55), rot=(0, 0, math.degrees(b) + 90.0), bevel=r * 0.025, seg=2)

def add_screw(part, cx, cy, z_front, r=0.005, depth=0.004, slot_angle=30.0):
    part.cyl((cx, cy, z_front + depth * 0.5), r, depth, axis='Z', seg=16, bevel=r * 0.28, bseg=2)
    a = math.radians(slot_angle)
    bar_between(part, 0, 0, z_front - 0.0012, cx - math.cos(a) * r * 0.75, cy - math.sin(a) * r * 0.75, cx + math.cos(a) * r * 0.75, cy + math.sin(a) * r * 0.75, thick=r * 0.22, depth=0.0018, bevel=0.0004)

def add_eyeball_vent(bezel, ball, trim, cx, cy, cz, r=0.052, tilt=(10.0, 14.0)):
    """Круглый дефлектор-«глазок» (смотрит на водителя, -Z): хромированный безель, тёмный шар, хромированные ламели."""
    bezel.torus((cx, cy, cz), r, r * 0.14, axis='Z', major=40, minor=12)
    bezel.torus((cx, cy, cz - r * 0.08), r * 0.86, r * 0.07, axis='Z', major=36, minor=8)
    ball.sphere((cx, cy, cz + r * 0.18), r * 0.80, scale=(1.0, 1.0, 0.62), seg=28, rings=16, rot=(tilt[0], tilt[1], 0.0))
    for k in range(3):
        oy = (k - 1) * r * 0.30
        trim.box((cx, cy + oy * 0.92, cz - r * 0.18), (r * 1.32 - abs(k - 1) * r * 0.22, r * 0.085, r * 0.08), rot=(0, 0, 0), bevel=r * 0.028, seg=2)
    trim.box((cx, cy, cz - r * 0.20), (r * 0.085, r * 1.18, r * 0.08), rot=(0, 0, 0), bevel=r * 0.028, seg=2)

def add_analog_gauge(bucket, bezel, dial, ink, accent_red, accent_green, needle, hub, glass, cx, cy, r, needle_deg, red_zone=None, amber_zone=None, tick_count=11, sweep=240.0):
    """Круглый аналоговый прибор: стакан, хром-безель, тёплое поле, риски, цветные дуги, стрелка, стекло."""
    bucket.cyl((cx, cy, -0.010), r + 0.013, 0.056, axis='Z', seg=40, bevel=r * 0.10, bseg=3)
    bezel.torus((cx, cy, -0.041), r + 0.004, r * 0.12, axis='Z', major=44, minor=12, scale=(1.0, 1.0, 0.82))
    bezel.torus((cx, cy, -0.0435), r - 0.0075, r * 0.045, axis='Z', major=40, minor=8)
    dial.cyl((cx, cy, -0.0400), r - 0.0085, 0.007, axis='Z', seg=40, bevel=0.0012, bseg=2)
    # Риски по дуге (угол от +Y по часовой стрелке).
    for i in range(tick_count):
        a_deg = -sweep * 0.5 + sweep * i / float(tick_count - 1)
        a = math.radians(a_deg); major = (i % 2 == 0) or (i == tick_count - 1)
        rad = r - 0.021; L = 0.011 if major else 0.0065
        ink.box((cx + math.sin(a) * rad, cy + math.cos(a) * rad, -0.0448), (0.0028 if major else 0.0020, L, 0.0024), rot=(0, 0, -a_deg), bevel=0.0006, seg=1)
    # Цветные дуги (светящиеся).
    def arc(part, a1, a2, rad, thick):
        if a2 <= a1: return
        part.torus((cx, cy, -0.0445), rad, thick, axis='Z', major=18, minor=6, arc_start=math.radians(90.0 - a2), arc=math.radians(a2 - a1))
    if amber_zone is not None: arc(accent_red if accent_red is not None and False else (dial if False else accent_green), amber_zone[0], amber_zone[1], r - 0.0175, 0.0021)
    if red_zone is not None: arc(accent_red, red_zone[0], red_zone[1], r - 0.0175, 0.0024)
    # Декоративные строки-«надписи» в нижней части поля (без текста).
    ink.box((cx - r * 0.18, cy - r * 0.46, -0.0448), (r * 0.36, 0.0022, 0.0022), bevel=0.0005, seg=1)
    ink.box((cx + r * 0.20, cy - r * 0.46, -0.0448), (r * 0.24, 0.0022, 0.0022), bevel=0.0005, seg=1)
    # Стрелка-веретено + латунная/хромовая ось.
    needle.poly2d([(-0.0046, -0.014), (-0.0038, 0.006), (0.0, r - 0.016), (0.0038, 0.006), (0.0046, -0.014)], cx, cy, -0.0462, 0.0030, rot=(0, 0, -needle_deg))
    hub.cyl((cx, cy, -0.0475), 0.0075, 0.007, axis='Z', seg=22, bevel=0.002, bseg=2)
    glass.cyl((cx, cy, -0.0502), r - 0.002, 0.0024, axis='Z', seg=40)

def merge_transformed(dst, src, rot, trans):
    """Переносит геометрию временной детали src в dst с поворотом (Euler XYZ, Unity-оси) и сдвигом."""
    R = rk.rot_matrix(rot); T = Vector(trans); base = len(dst.verts)
    for v in src.verts:
        p = R @ Vector(v) + T; dst.verts.append((p.x, p.y, p.z))
    dst.faces.extend(tuple(base + i for i in f) for f in src.faces)

# ================= КОРНИ-КОНТРАКТЫ =================
root = new_empty("LunarRover_Cockpit", None)
dash_body = new_empty("DashBody", root)
dash_frame = new_empty("DashPanelFrame", root)
console_frame = new_empty("ConsoleFrame", root)
crt_housing = new_empty("CrtHousing", root)
steering = new_empty("SteeringWheel", root)

# =====================================================================================
# 1. DASH BODY (VISUAL LOCAL): торпеда, обивка, козырёк, дефлекторы, радио, консоль, колонка с рычагами
# =====================================================================================
b_metal = Part("DashBody_Metal", "CockpitMetalDark", dash_body)
b_mid = Part("DashBody_MetalMid", "CockpitMetalMid", dash_body)
b_beige = Part("DashBody_PlasticBeige", "CockpitPlasticBeige", dash_body)
b_olive = Part("DashBody_PlasticOlive", "CockpitPlasticOlive", dash_body)
b_steel = Part("DashBody_Steel", "CockpitSteel", dash_body)
b_chrome = Part("DashBody_Chrome", "CockpitChrome", dash_body)
b_rubber = Part("DashBody_Rubber", "CockpitRubber", dash_body)
b_leather = Part("DashBody_Leather", "CockpitLeather", dash_body)
b_warm = Part("DashBody_LeatherWarm", "CockpitLeatherWarm", dash_body)
b_stitch = Part("DashBody_Stitch", "CockpitStitch", dash_body)
b_amber = Part("DashBody_AmberDim", "CockpitAmberDim", dash_body)
b_glow = Part("DashBody_AmberGlow", "CockpitAmberGlow", dash_body)
b_red = Part("DashBody_RedGlow", "CockpitRedGlow", dash_body)
b_green = Part("DashBody_GreenGlow", "CockpitGreenGlow", dash_body)
b_needle = Part("DashBody_NeedleRed", "CockpitNeedleRed", dash_body)
b_dial = Part("DashBody_DialFace", "CockpitDialFace", dash_body)
b_ink = Part("DashBody_Ink", "CockpitInk", dash_body)
b_glass = Part("DashBody_Glass", "CockpitGlass", dash_body)
b_wire = Part("DashBody_WireBlack", "CockpitWireBlack", dash_body)
b_wire_red = Part("DashBody_WireRed", "CockpitWireRed", dash_body)
b_wire_yel = Part("DashBody_WireYellow", "CockpitWireYellow", dash_body)
b_key = Part("DashBody_KeyCap", "CockpitKeyCap", dash_body)
b_keyglow = Part("DashBody_KeyGlow", "CockpitKeyGlow", dash_body)
b_copper = Part("DashBody_Copper", "CockpitCopper", dash_body)

# --- 1.1. Основной мягкий корпус торпедо (обтекаемый, с крупными фасками и Subdivision Surface) ---
b_metal.box((0.00, 1.972, 2.992), (2.86, 0.390, 0.600), bevel=0.098, seg=5)
# Мягкая верхняя подушка-обивка (кожа с Subdivision Surface): лёгкий «валик» к водителю.
b_leather.box((0.00, 2.198, 3.075), (2.80, 0.082, 0.565), bevel=0.038, seg=4)
b_leather.subsurf = 1
# Верхняя накладка-козырёк торпедо со скруглённой передней кромкой (тёплая кожа).
b_warm.box((0.00, 2.170, 2.808), (2.84, 0.060, 0.105), bevel=0.028, seg=5)
# Фактурные валики-секции обивки (лёгкий рельеф «простеганной» кожи) и строчка по швам.
for sx in (-0.94, 0.94):
    b_leather.box((sx, 2.236, 3.075), (0.86, 0.030, 0.50), bevel=0.014, seg=3, rot=(0, 0, sx * 0.0))
# Строчка: частые короткие стежки вдоль передней кромки подушки и по бокам.
for i in range(46):
    x = -1.34 + i * (2.68 / 45.0)
    b_stitch.box((x, 2.220, 2.858), (0.034, 0.0042, 0.0042), bevel=0.0014, seg=1)
for sx in (-0.985, 0.985):
    for i in range(14):
        z = 2.92 + i * (0.30 / 13.0)
        b_stitch.box((sx, 2.238, z), (0.0042, 0.0040, 0.034), bevel=0.0014, seg=1)
# Хромированный молдинг и тёплая янтарная подсветка под кромкой торпедо.
b_chrome.box((0.00, 2.128, 2.742), (2.62, 0.0105, 0.0165), bevel=0.004, seg=3)
b_amber.box((0.00, 2.112, 2.742), (2.36, 0.011, 0.015), bevel=0.0045, seg=2)
# Дополнительный мягкий валик-подушка безопасности пассажира (справа) с рамкой-строчкой.
b_beige.rounded_plate(1.06, 1.988, 2.700, 0.50, 0.215, 0.030, r=0.06, bevel=0.012, bseg=3)
b_leather.rounded_plate(1.06, 1.988, 2.688, 0.435, 0.155, 0.020, r=0.045, bevel=0.010, bseg=3)
for i in range(16):
    x = 0.875 + i * (0.37 / 15.0)
    b_stitch.box((x, 2.046, 2.679), (0.018, 0.004, 0.004), bevel=0.0012, seg=1)
    b_stitch.box((x, 1.930, 2.679), (0.018, 0.004, 0.004), bevel=0.0012, seg=1)

# --- 1.2. Нижняя передняя панель/борода с хром-вставкой и бардачком ---
b_mid.box((0.00, 1.870, 2.760), (2.58, 0.150, 0.095), bevel=0.036, seg=4)
b_beige.box((0.00, 1.846, 2.702), (2.34, 0.058, 0.045), bevel=0.020, seg=4)
b_chrome.box((0.00, 1.866, 2.676), (2.10, 0.009, 0.012), bevel=0.0035, seg=2)
# Бардачок справа (дверца со скруглением, хром-ручка, петли).
b_beige.rounded_plate(1.10, 1.838, 2.690, 0.36, 0.100, 0.030, r=0.028, bevel=0.009, bseg=3)
b_olive.rounded_plate(1.10, 1.838, 2.678, 0.325, 0.070, 0.016, r=0.022, bevel=0.006, bseg=3)
b_chrome.box((1.10, 1.858, 2.664), (0.072, 0.012, 0.014), bevel=0.005, seg=3)
for hx in (0.955, 1.245):
    b_steel.cyl((hx, 1.790, 2.694), 0.012, 0.026, axis='X', seg=16, bevel=0.003, bseg=2)

# --- 1.3. v0.63: боковые дефлекторы-«глазки» убраны с торпедо (слева был конфликт с ЭЛТ, справа — «рогатые» обрубки у края консоли). ---

# --- 1.4. Верхние дефростерные решётки на подушке торпедо (тёмные ниши с ламелями) ---
for vx in (-0.62, 0.62):
    b_rubber.rounded_plate(vx, 2.243, 3.225, 0.74, 0.070, 0.020, r=0.03, bevel=0.007, bseg=2)
    for i in range(10):
        x = vx - 0.315 + i * (0.63 / 9.0)
        b_steel.box((x, 2.252, 3.225), (0.022, 0.010, 0.056), bevel=0.0035, seg=2)
    b_amber.box((vx, 2.239, 3.262), (0.60, 0.006, 0.008), bevel=0.002, seg=1)

# --- 1.5. Радиоприёмник (ретро-кассетник) на панели пассажира ---
rx, ry, rz = 1.06, 2.088, 2.676
b_metal.rounded_plate(rx, ry, rz, 0.305, 0.160, 0.040, r=0.026, bevel=0.008, bseg=3)
b_chrome.frame_ring(rx, ry, rz - 0.020, 0.295, 0.150, 0.275, 0.130, 0.012, r_out=0.024, r_in=0.018, seg=5, bevel=0.003, bseg=2)
# Янтарное окно настройки с рисками и красной стрелкой.
b_amber.rounded_plate(rx - 0.028, ry + 0.040, rz - 0.024, 0.150, 0.042, 0.008, r=0.012, bevel=0.003, bseg=2)
for i in range(9):
    b_ink.box((rx - 0.090 + i * 0.0155, ry + 0.040, rz - 0.0295), (0.0022, 0.024 if i % 2 == 0 else 0.014, 0.0022), bevel=0.0004, seg=1)
b_needle.box((rx - 0.020, ry + 0.040, rz - 0.0312), (0.0036, 0.034, 0.0026), bevel=0.001, seg=1)
# Кассетная щель с хром-губой и тенью.
b_rubber.rounded_plate(rx - 0.028, ry - 0.012, rz - 0.024, 0.165, 0.026, 0.010, r=0.012, bevel=0.004, bseg=2)
b_chrome.box((rx - 0.028, ry - 0.026, rz - 0.030), (0.150, 0.006, 0.006), bevel=0.002, seg=2)
# Ручка настройки и кнопки-пианино с пиктограммами.
b_metal_k = Part("DashBody_RadioKnob", "CockpitMetalDark", dash_body)
add_knob(b_metal_k, b_chrome, rx + 0.103, ry + 0.040, rz - 0.040, 0.022, 0.026, -40.0)
for i in range(4):
    bx = rx - 0.094 + i * 0.032
    b_key.rounded_plate(bx, ry - 0.052, rz - 0.028, 0.026, 0.020, 0.014, r=0.005, bevel=0.003, bseg=2)
    b_olive.box((bx, ry - 0.052, rz - 0.020), (0.022, 0.004, 0.004), bevel=0.0012, seg=1)
b_glow.cyl((rx + 0.128, ry - 0.052, rz - 0.026), 0.0055, 0.006, axis='Z', seg=14, bevel=0.0015, bseg=2)
b_ink.box((rx - 0.028, ry + 0.070, rz - 0.021), (0.14, 0.0035, 0.003), bevel=0.001, seg=1)

# --- 1.6. Нижняя центральная консоль (туннель): скруглённый корпус, ниша, подсветка, стаканы ---
b_metal.box((0.45, 1.625, 3.000), (0.78, 0.680, 0.430), bevel=0.086, seg=4)
b_beige.rounded_plate(0.45, 1.640, 2.782, 0.63, 0.38, 0.038, r=0.048, bevel=0.012, bseg=3)
b_olive.rounded_plate(0.45, 1.640, 2.764, 0.54, 0.30, 0.014, r=0.036, bevel=0.005, bseg=2)
# Дверца ниши с хром-ручкой и тёплой подсветкой снизу.
b_olive.rounded_plate(0.45, 1.700, 2.756, 0.42, 0.140, 0.026, r=0.028, bevel=0.009, bseg=3)
b_chrome.box((0.45, 1.752, 2.736), (0.105, 0.016, 0.018), bevel=0.006, seg=3)
b_amber.box((0.45, 1.470, 2.746), (0.46, 0.011, 0.016), bevel=0.0045, seg=2)
b_steel.box((0.45, 1.418, 2.760), (0.56, 0.012, 0.018), bevel=0.004, seg=2)
# Нижняя подушка-болстер коленей водителя (мягкая кожа).
b_olive.box((-0.68, 1.728, 2.985), (0.96, 0.270, 0.300), bevel=0.082, seg=5)
b_beige.box((-0.68, 1.834, 2.845), (0.86, 0.050, 0.040), bevel=0.016, seg=3)
b_chrome.box((-0.68, 1.805, 2.824), (0.62, 0.008, 0.010), bevel=0.003, seg=2)
b_wire.tube([(-1.15, 2.02, 2.66), (-0.90, 1.96, 2.68), (-0.55, 1.94, 2.69), (-0.10, 1.96, 2.68), (0.30, 1.90, 2.70), (0.45, 1.80, 2.74)], 0.0075, sides=10, per_seg=7)
b_wire_red.tube([(-1.20, 2.00, 2.67), (-0.92, 1.94, 2.69), (-0.58, 1.925, 2.70), (-0.12, 1.945, 2.69), (0.28, 1.885, 2.71), (0.36, 1.80, 2.75)], 0.0045, sides=8, per_seg=7)
b_wire_yel.tube([(0.80, 1.99, 2.67), (0.40, 1.92, 2.69), (0.05, 1.90, 2.70), (-0.30, 1.93, 2.69)], 0.0040, sides=8, per_seg=7)
# Клипсы жгута.
for cxp in (-0.78, -0.26, 0.26):
    b_steel.box((cxp, 1.94, 2.675), (0.030, 0.022, 0.022), bevel=0.007, seg=2)

# --- 1.7. Рулевая колонка: литой кожух, гофра, подрулевые рычаги ---
col = Vector((-0.68, 1.90, 3.08)); col_dir = Vector((0.0, 0.342, -0.940))  # Ось колонки к водителю (наклон 20°).
b_metal.cyl(col, 0.058, 0.90, axis='Z', seg=32, bevel=0.010, bseg=3, rot=(20, 0, 0))
# Гофра-пыльник у торпедо.
for k in range(4):
    c_k = col + col_dir * (0.04 + k * 0.032)
    b_rubber.torus(tuple(c_k), 0.072 - k * 0.003, 0.015, axis='Z', major=28, minor=8, rot=(20, 0, 0))
b_rubber.cyl(tuple(col + col_dir * 0.085), 0.086, 0.12, axis='Z', seg=28, bevel=0.015, bseg=3, rot=(20, 0, 0))
# Литой кожух подрулевого переключателя (мягкий, с Subdivision Surface).
c_sh = col + col_dir * 0.30
b_olive.box(tuple(c_sh), (0.250, 0.215, 0.360), rot=(20, 0, 0), bevel=0.060, seg=5)
b_olive.subsurf = 1
b_beige.box(tuple(c_sh + Vector((0, 0.045, -0.02))), (0.110, 0.048, 0.300), rot=(20, 0, 0), bevel=0.022, seg=4)
b_chrome.torus(tuple(c_sh + col_dir * 0.115), 0.088, 0.010, axis='Z', major=32, minor=8, rot=(20, 0, 0))
b_chrome.box(tuple(c_sh + Vector((0.0, 0.004, -0.176))), (0.180, 0.016, 0.020), rot=(20, 0, 0), bevel=0.006, seg=3)
# Подрулевые рычаги (левый — поворотники/свет, правый — дворники/стеклоомыватель).
def add_stalk(side, base_pt, pts, grip_colors):
    """side=-1 левый, +1 правый. Трубчатый рычаг с утолщённым основанием, насечкой и подсвеченным торцом."""
    base = Vector(base_pt)
    b_metal.cyl(tuple(base), 0.024, 0.070, axis='X', seg=24, bevel=0.008, bseg=3, rot=(20, 0, 0))
    b_chrome.torus(tuple(base + Vector((side * 0.030, 0.0, 0.0))), 0.023, 0.0045, axis='X', major=24, minor=8)
    b_metal.tube(pts, 0.0135, sides=12, per_seg=8, radius_fn=lambda t: 0.0165 - 0.0055 * t)
    # Утолщённая вращающаяся муфта с насечкой.
    mid = Vector(pts[1]); ax = (Vector(pts[2]) - Vector(pts[0])).normalized()
    rot_q = ax.to_track_quat('Z', 'Y').to_euler('XYZ')
    rot_deg = (math.degrees(rot_q.x), math.degrees(rot_q.y), math.degrees(rot_q.z))
    b_olive.cyl(tuple(mid), 0.0215, 0.058, axis='Z', seg=24, bevel=0.006, bseg=3, rot=rot_deg)
    for k in range(8):
        ang = 2.0 * math.pi * k / 8.0
        off = Vector((math.cos(ang) * 0.0215, math.sin(ang) * 0.0215, 0.0))
        off.rotate(Euler((math.radians(rot_deg[0]), math.radians(rot_deg[1]), math.radians(rot_deg[2])), 'XYZ'))
        b_olive.box(tuple(mid + off), (0.005, 0.005, 0.050), rot=rot_deg, bevel=0.0018, seg=2)
    # Наконечник-колпачок с цветным кольцом.
    tip = Vector(pts[-1]); tip_prev = Vector(pts[-2]); tax = (tip - tip_prev).normalized()
    tq = tax.to_track_quat('Z', 'Y').to_euler('XYZ'); trot = (math.degrees(tq.x), math.degrees(tq.y), math.degrees(tq.z))
    b_rubber.cyl(tuple(tip + tax * 0.018), 0.0135, 0.052, axis='Z', seg=24, bevel=0.008, bseg=3, rot=trot)
    b_amber.torus(tuple(tip + tax * 0.028), 0.0142, 0.0026, axis='Z', major=24, minor=8, rot=trot)
    b_metal.sphere(tuple(tip + tax * 0.047), 0.0105, seg=18, rings=10)
    # Маленькие светящиеся пиктограммы на муфте (точки-индикаторы).
    if grip_colors is not None:
        b_amber.cyl(tuple(mid + Vector((0.0, 0.0, -0.031))), 0.0042, 0.004, axis='Z', seg=12, rot=rot_deg)
        b_green.cyl(tuple(mid + Vector((0.011, 0.0, -0.031))), 0.0036, 0.004, axis='Z', seg=12, rot=rot_deg)

add_stalk(-1, (-0.792, 2.012, 2.752), [(-0.80, 2.012, 2.752), (-0.885, 2.030, 2.720), (-0.965, 2.046, 2.692), (-1.010, 2.054, 2.678)], True)
add_stalk(1, (-0.568, 2.012, 2.752), [(-0.56, 2.012, 2.752), (-0.475, 2.030, 2.720), (-0.395, 2.046, 2.692), (-0.350, 2.054, 2.678)], True)

# --- 1.8. Декоративная полка-основание под приборным щитком (мягкая кожаная подушка) ---
b_olive.box((-0.06, 2.235, 2.842), (2.02, 0.085, 0.190), bevel=0.040, seg=4)

# --- 1.6. v0.63: манометры перенесены в вертикальную планку-крыло приборной панели (секция 2.7), встроенную в торпедо. ---

for mb in (b_metal, b_mid, b_beige, b_olive, b_steel, b_chrome, b_rubber, b_leather, b_warm, b_stitch, b_amber, b_glow, b_red, b_green, b_needle, b_dial, b_ink, b_glass, b_wire, b_wire_red, b_wire_yel, b_key, b_keyglow, b_copper, b_metal_k):
    mb.finish()

# =====================================================================================
# 2. DASH PANEL FRAME (DASHBOARD LOCAL, наклон 50°, лицо к водителю = -Z)
# =====================================================================================
p_metal = Part("DashFrame_Metal", "CockpitMetalDark", dash_frame)
p_mid = Part("DashFrame_MetalMid", "CockpitMetalMid", dash_frame)
p_beige = Part("DashFrame_PlasticBeige", "CockpitPlasticBeige", dash_frame)
p_olive = Part("DashFrame_PlasticOlive", "CockpitPlasticOlive", dash_frame)
p_steel = Part("DashFrame_Steel", "CockpitSteel", dash_frame)
p_chrome = Part("DashFrame_Chrome", "CockpitChrome", dash_frame)
p_rubber = Part("DashFrame_Rubber", "CockpitRubber", dash_frame)
p_glow = Part("DashFrame_AmberGlow", "CockpitAmberGlow", dash_frame)
p_dim = Part("DashFrame_AmberDim", "CockpitAmberDim", dash_frame)
p_red = Part("DashFrame_RedGlow", "CockpitRedGlow", dash_frame)
p_green = Part("DashFrame_GreenGlow", "CockpitGreenGlow", dash_frame)
p_leather = Part("DashFrame_Leather", "CockpitLeather", dash_frame)
p_warm = Part("DashFrame_LeatherWarm", "CockpitLeatherWarm", dash_frame)
p_stitch = Part("DashFrame_Stitch", "CockpitStitch", dash_frame)
p_dial = Part("DashFrame_DialFace", "CockpitDialFace", dash_frame)
p_ink = Part("DashFrame_Ink", "CockpitInk", dash_frame)
p_needle = Part("DashFrame_NeedleRed", "CockpitNeedleRed", dash_frame)
p_glass = Part("DashFrame_Glass", "CockpitGlass", dash_frame)
p_wire = Part("DashFrame_WireBlack", "CockpitWireBlack", dash_frame)
p_wire_red = Part("DashFrame_WireRed", "CockpitWireRed", dash_frame)
p_keyglow = Part("DashFrame_KeyGlow", "CockpitKeyGlow", dash_frame)

# --- 2.1. Задняя плита и массивная мягкая литая рамка-ниша с внутренним хром-кантом ---
p_metal.rounded_plate(0.0, 0.0, 0.048, 1.07, 0.345, 0.050, r=0.055, bevel=0.012, bseg=3, seg=8)
p_beige.frame_ring(0.0, 0.0, -0.008, 1.075, 0.345, 0.940, 0.220, 0.086, r_out=0.080, r_in=0.044, seg=8, bevel=0.013, bseg=3)
p_olive.frame_ring(0.0, 0.0, -0.045, 1.040, 0.310, 0.946, 0.226, 0.022, r_out=0.062, r_in=0.044, seg=8, bevel=0.006, bseg=2)
p_chrome.frame_ring(0.0, 0.0, -0.056, 0.962, 0.242, 0.938, 0.218, 0.014, r_out=0.047, r_in=0.042, seg=8, bevel=0.0035, bseg=2)
# Тёмная глубокая ниша за приборами (чтобы между приборами не просвечивала плита).
p_rubber.rounded_plate(0.0, 0.0, -0.016, 0.955, 0.235, 0.014, r=0.045, bevel=0.004, bseg=2, seg=8)
# Мелкие винты по углам рамки.
for (sx, sy) in ((-0.485, 0.130), (-0.485, -0.130), (0.485, 0.130), (0.485, -0.130), (-0.32, 0.144), (0.32, 0.144)):
    add_screw(p_steel, sx, sy, -0.052, r=0.0065, depth=0.006, slot_angle=20 + sx * 200)

# --- 2.2. Мягкий кожаный козырёк от бликов над нишей приборов (Subdivision Surface) с хром-кантом и строчкой ---
# v0.63: единая длинная планка-козырёк продлена влево до датчика/ЭЛТ (заменяет его верхнюю планку; стык безшевный).
p_leather.box((-0.206, 0.176, -0.036), (1.528, 0.074, 0.215), rot=(-9, 0, 0), bevel=0.030, seg=5)
p_leather.subsurf = 1
p_warm.box((-0.200, 0.204, 0.004), (1.540, 0.056, 0.118), bevel=0.024, seg=5)
p_chrome.box((-0.215, 0.161, -0.142), (1.470, 0.010, 0.012), bevel=0.0035, seg=2)
p_dim.box((-0.250, 0.150, -0.139), (1.340, 0.0075, 0.010), bevel=0.003, seg=2)
for i in range(56):
    x = -0.93 + i * (1.43 / 55.0)
    p_stitch.box((x, 0.2315, -0.056), (0.017, 0.0038, 0.0038), bevel=0.0012, seg=1)
    p_stitch.box((x, 0.1705, -0.131), (0.017, 0.0036, 0.0036), bevel=0.0012, seg=1)

# --- 2.3. Нижняя литая бровь рамки с хром-молдингом, точёными ручками яркости и подсветкой ---
p_olive.box((0.0, -0.160, -0.020), (1.045, 0.040, 0.092), bevel=0.016, seg=4)
p_chrome.box((0.0, -0.178, -0.062), (0.96, 0.008, 0.012), bevel=0.003, seg=2)
p_dim.box((0.0, -0.132, -0.065), (0.52, 0.0065, 0.009), bevel=0.0025, seg=2)
add_knob(p_metal, p_chrome, -0.405, -0.140, -0.088, 0.021, 0.026, 130.0)
add_knob(p_metal, p_chrome, 0.405, -0.140, -0.088, 0.021, 0.026, 40.0)

# --- 2.4. Шикарный безель детектора Гейгера (вокруг существующей интерактивной шкалы) и стекло ---
gx, gy = -0.210, 0.0
p_metal.torus((gx, gy, -0.024), 0.082, 0.0100, axis='Z', major=44, minor=12, scale=(1.0, 1.0, 0.85))
p_steel.torus((gx, gy, -0.036), 0.0755, 0.0082, axis='Z', major=44, minor=12, scale=(1.0, 1.0, 0.80))
p_chrome.torus((gx, gy, -0.043), 0.0690, 0.0042, axis='Z', major=44, minor=8)
p_dim.torus((gx, gy, -0.039), 0.0650, 0.0024, axis='Z', major=44, minor=6)
for k in range(12):  # Мелкие деления-насечки на внешнем стальном безеле.
    a = 2.0 * math.pi * k / 12.0
    p_steel.box((gx + math.cos(a) * 0.0755, gy + math.sin(a) * 0.0755, -0.044), (0.0045, 0.0030, 0.006), rot=(0, 0, math.degrees(a) + 90), bevel=0.001, seg=1)
p_glass.cyl((gx, gy, -0.0475), 0.0605, 0.0022, axis='Z', seg=40)
for (sx, sy) in ((gx - 0.073, gy + 0.060), (gx + 0.073, gy + 0.060), (gx - 0.073, gy - 0.060), (gx + 0.073, gy - 0.060)):
    add_screw(p_steel, sx, sy, -0.049, r=0.0045, depth=0.004, slot_angle=45)

# --- 2.5. Хром-рамка и стекло шкалы заряда (вокруг 5 интерактивных сегментов) ---
cxq, cyq = -0.020, 0.0
p_metal.frame_ring(cxq, cyq, -0.026, 0.300, 0.118, 0.262, 0.082, 0.024, r_out=0.030, r_in=0.020, seg=6, bevel=0.006, bseg=2)
p_chrome.frame_ring(cxq, cyq, -0.039, 0.276, 0.096, 0.258, 0.078, 0.012, r_out=0.024, r_in=0.018, seg=6, bevel=0.003, bseg=2)
p_dim.box((cxq, cyq + 0.052, -0.041), (0.220, 0.0065, 0.008), bevel=0.0025, seg=2)
p_glass.rounded_plate(cxq, cyq, -0.0468, 0.252, 0.072, 0.0022, r=0.016, bevel=0.0008, bseg=1, seg=5)
for (sx, sy) in ((cxq - 0.128, cyq + 0.047), (cxq + 0.128, cyq + 0.047), (cxq - 0.128, cyq - 0.047), (cxq + 0.128, cyq - 0.047)):
    add_screw(p_steel, sx, sy, -0.044, r=0.0042, depth=0.004, slot_angle=15)

# --- 2.6. Подиумы тумблеров с хром-рамками и светящимися пиктограммами (вместо 3D-текста) ---
for ti, tx in enumerate((0.205, 0.375)):
    p_metal.rounded_plate(tx, 0.0, 0.006, 0.152, 0.172, 0.036, r=0.022, bevel=0.006, bseg=2)
    p_olive.rounded_plate(tx, 0.0, -0.016, 0.132, 0.150, 0.022, r=0.018, bevel=0.005, bseg=2)
    p_chrome.frame_ring(tx, 0.0, -0.030, 0.132, 0.152, 0.098, 0.118, 0.016, r_out=0.020, r_in=0.016, seg=5, bevel=0.004, bseg=2)
    # v0.63: тёмная подложка-«кнопка» под пиктограммой тумблера возвращена и теперь цельная (rounded_rect исправлен).
    p_rubber.rounded_plate(tx, -0.093, -0.036, 0.104, 0.036, 0.012, r=0.010, bevel=0.004, bseg=2, seg=8)
    p_dim.box((tx, -0.0745, -0.043), (0.084, 0.0035, 0.006), bevel=0.0012, seg=1)
    if ti == 0:
        icon_light(p_keyglow, tx, -0.094, -0.0445, 0.62, "head")
    else:
        icon_light(p_keyglow, tx, -0.094, -0.0445, 0.62, "cabin")

# --- 2.7. v0.63: узкая вертикальная планка-колонка с двумя манометрами в стыке приборной рамки и центральной консоли, в том же наклоне 50°, что и рычаги (встроена в торпедо) ---
GX, GY1, GY2 = 0.535, 0.057, -0.057  # Стык рамки приборки и консоли (панель local x); датчики строго друг над другом.
GZ = -0.018  # v0.63: колонка манометров чуть впереди консоли, чтобы стекло/ободки не резались её кромкой, но без высокого бортика.
_g_start = {q.name: len(q.verts) for q in (p_metal, p_leather, p_warm, p_chrome, p_dim, p_stitch, p_rubber, p_dial, p_ink, p_red, p_green, p_needle, p_glass)}
p_metal.rounded_plate(GX, 0.0, 0.000, 0.140, 0.255, 0.080, r=0.030, bevel=0.009, bseg=3, seg=8)  # Силовая основа, утопленная в панель (вровень с рамками).
p_leather.rounded_plate(GX, 0.0, -0.016, 0.126, 0.236, 0.044, r=0.024, bevel=0.008, bseg=3, seg=8)  # Кожаная подушка-планка в стиле верхнего козырька.
p_leather.subsurf = 1
p_warm.rounded_plate(GX, 0.112, -0.028, 0.124, 0.018, 0.022, r=0.008, bevel=0.004, bseg=2, seg=6)  # Тонкий тёплый верхний валик.
p_chrome.box((GX - 0.055, 0.0, -0.035), (0.005, 0.208, 0.008), bevel=0.002, seg=2)  # Хром-молдинг по левой кромке.
p_dim.box((GX - 0.048, 0.0, -0.036), (0.0035, 0.200, 0.006), bevel=0.0012, seg=2)  # Янтарная подсветка рядом.
for i in range(19):  # Строчка по бокам подушки.
    y = -0.104 + i * (0.208 / 18.0)
    p_stitch.box((GX - 0.044, y, -0.035), (0.0030, 0.012, 0.0030), bevel=0.0009, seg=1)
    p_stitch.box((GX + 0.044, y, -0.035), (0.0030, 0.012, 0.0030), bevel=0.0009, seg=1)
# v0.63: правая чёрная окантовка-бортик у манометров убрана — колонка переходит в консоль заподлицо.
p_rubber.box((GX, -0.121, -0.002), (0.132, 0.014, 0.070), bevel=0.005, seg=2)  # Чёрный нижний торец.
# Два компактных датчика друг над другом (в единой плоскости с рычагами/тумблерами).
add_analog_gauge(p_metal, p_chrome, p_dial, p_ink, p_red, p_green, p_needle, p_chrome, p_glass,
                 GX, GY1, 0.0415, -38.0, red_zone=(68.0, 118.0), amber_zone=(-40.0, 68.0), tick_count=11)
add_analog_gauge(p_metal, p_chrome, p_dial, p_ink, p_red, p_green, p_needle, p_chrome, p_glass,
                 GX, GY2, 0.0415, 58.0, red_zone=(60.0, 118.0), amber_zone=(-20.0, 52.0), tick_count=11)
for q in (p_metal, p_leather, p_warm, p_chrome, p_dim, p_stitch, p_rubber, p_dial, p_ink, p_red, p_green, p_needle, p_glass):  # Сдвигаем вперёд только геометрию колонки.
    for vi in range(_g_start[q.name], len(q.verts)):
        vx, vy, vz = q.verts[vi]; q.verts[vi] = (vx, vy, vz + GZ)

# --- 2.8. Декоративные провода/жгут за рамкой (видны сбоку/снизу) ---
p_wire.tube([(-0.46, -0.10, 0.02), (-0.34, -0.125, -0.005), (-0.22, -0.135, -0.008), (-0.05, -0.13, -0.005), (0.15, -0.12, 0.0), (0.30, -0.115, 0.01)], 0.0055, sides=8, per_seg=6)
p_wire_red.tube([(-0.44, -0.115, 0.02), (-0.30, -0.14, -0.01), (-0.10, -0.145, -0.012), (0.12, -0.132, -0.004), (0.26, -0.12, 0.0)], 0.0036, sides=8, per_seg=6)

for mb in (p_metal, p_mid, p_beige, p_olive, p_steel, p_chrome, p_rubber, p_glow, p_dim, p_red, p_green, p_leather, p_warm, p_stitch, p_dial, p_ink, p_needle, p_glass, p_wire, p_wire_red, p_keyglow):
    mb.finish()

# =====================================================================================
# 3. CONSOLE FRAME (CENTER CONSOLE LOCAL, наклон 50°, лицо к водителю = -Z)
# =====================================================================================
c_metal = Part("ConsoleFrame_Metal", "CockpitMetalDark", console_frame)
c_beige = Part("ConsoleFrame_PlasticBeige", "CockpitPlasticBeige", console_frame)
c_olive = Part("ConsoleFrame_PlasticOlive", "CockpitPlasticOlive", console_frame)
c_steel = Part("ConsoleFrame_Steel", "CockpitSteel", console_frame)
c_chrome = Part("ConsoleFrame_Chrome", "CockpitChrome", console_frame)
c_rubber = Part("ConsoleFrame_Rubber", "CockpitRubber", console_frame)
c_dim = Part("ConsoleFrame_AmberDim", "CockpitAmberDim", console_frame)
c_glow = Part("ConsoleFrame_AmberGlow", "CockpitAmberGlow", console_frame)
c_key = Part("ConsoleFrame_KeyCap", "CockpitKeyCap", console_frame)
c_keyglow = Part("ConsoleFrame_KeyGlow", "CockpitKeyGlow", console_frame)
c_ink = Part("ConsoleFrame_Ink", "CockpitInk", console_frame)

# --- 3.1. v0.63: чистая слоёная рамка консоли без glitch-колец frame_ring (раньше на торцах были полые «крючки»-призраки) ---
# v0.63: только box с bevel (надёжные замкнутые меши; rounded_plate с n-gon крышками Unity отбрасывал как self-intersecting, оставляя «рога»-кромки).
c_metal.box((0.0, 0.0, 0.020), (0.910, 0.280, 0.050), bevel=0.038, seg=3)  # Тёмная силовая основа.
c_beige.box((0.0, 0.010, 0.000), (0.900, 0.270, 0.060), bevel=0.038, seg=3)  # Бежевый наружный контур (front z=-0.030).
c_olive.box((0.0, 0.010, -0.010), (0.860, 0.238, 0.050), bevel=0.034, seg=3)  # Оливковое поле (front z=-0.035).
c_chrome.box((0.0, 0.010, -0.020), (0.800, 0.216, 0.040), bevel=0.030, seg=3)  # Тонкий хромовый кант (front z=-0.040).
c_rubber.box((0.0, 0.010, -0.028), (0.772, 0.208, 0.032), bevel=0.028, seg=3)  # Тёмное полотно под кнопками (front z=-0.044).
for (sx, sy) in ((-0.405, 0.122), (-0.405, -0.102), (0.405, 0.122), (0.405, -0.102)):
    add_screw(c_steel, sx, sy, -0.033, r=0.0060, depth=0.005, slot_angle=30 + sx * 150)  # Винты на бежевом канте.

# --- 3.2. Пять пиктограмм-легенд под интерактивными кнопками (вместо 3D-текста) ---
for i, bx in enumerate((-0.30, -0.15, 0.0, 0.15, 0.30)):
    c_rubber.rounded_plate(bx, -0.062, -0.043, 0.084, 0.038, 0.008, r=0.012, bevel=0.003, bseg=2, seg=8)  # v0.63: аккуратная тёмная подложка-«кнопка» под пиктограммой (теперь цельная, без рваных кромок).
    c_dim.box((bx, -0.0405, -0.046), (0.070, 0.0035, 0.006), bevel=0.0012, seg=1)  # Янтарная полоска-метка.
    zf = -0.050
    if i == 0: icon_door(c_keyglow, bx, -0.064, zf, 0.95)
    elif i == 1: icon_seal(c_keyglow, bx, -0.064, zf, 0.95)
    elif i == 2: icon_reset(c_keyglow, bx, -0.064, zf, 0.95)
    elif i == 3: icon_boost(c_keyglow, bx, -0.064, zf, 0.95)
    else: icon_horn(c_keyglow, bx, -0.064, zf, 0.95)

# --- 3.3. Нижняя полоса консоли: точёные ручки и янтарная линия (посажены на плоскость панели, без «парения») ---
add_knob(c_metal, c_chrome, -0.330, -0.118, -0.046, 0.021, 0.026, 120.0)
add_knob(c_metal, c_chrome, 0.330, -0.118, -0.046, 0.021, 0.026, 55.0)
c_dim.box((0.0, -0.118, -0.047), (0.46, 0.0065, 0.009), bevel=0.0025, seg=2)
# Декоративные воздуховоды-прорези по краям рамки.
for side in (-1.0, 1.0):
    for k in range(3):
        c_ink.box((side * 0.382, -0.055 + k * 0.024, -0.046), (0.012, 0.012, 0.010), bevel=0.003, seg=2)

for mb in (c_metal, c_beige, c_olive, c_steel, c_chrome, c_rubber, c_dim, c_glow, c_key, c_keyglow, c_ink):
    mb.finish()

# =====================================================================================
# 4. CRT HOUSING (DASHBOARD LOCAL): пузатый ЭЛТ-корпус радара/НВ вокруг существующего экрана
#    Экран RadarMonitor.Screen: центр (0.025, 0.194, -0.1275), 0.253×0.190; кнопка питания (0.177, 0.217).
# =====================================================================================
r_beige = Part("CrtHousing_PlasticBeige", "CockpitPlasticBeige", crt_housing)
r_metal = Part("CrtHousing_Metal", "CockpitMetalDark", crt_housing)
r_mid = Part("CrtHousing_MetalMid", "CockpitMetalMid", crt_housing)
r_steel = Part("CrtHousing_Steel", "CockpitSteel", crt_housing)
r_chrome = Part("CrtHousing_Chrome", "CockpitChrome", crt_housing)
r_rubber = Part("CrtHousing_Rubber", "CockpitRubber", crt_housing)
r_dim = Part("CrtHousing_AmberDim", "CockpitAmberDim", crt_housing)
r_glow = Part("CrtHousing_AmberGlow", "CockpitAmberGlow", crt_housing)
r_green = Part("CrtHousing_GreenGlow", "CockpitGreenGlow", crt_housing)
r_red = Part("CrtHousing_RedGlow", "CockpitRedGlow", crt_housing)
r_wire = Part("CrtHousing_WireBlack", "CockpitWireBlack", crt_housing)
r_wire_red = Part("CrtHousing_WireRed", "CockpitWireRed", crt_housing)
r_ink = Part("CrtHousing_Ink", "CockpitInk", crt_housing)
r_key = Part("CrtHousing_KeyCap", "CockpitKeyCap", crt_housing)
r_dial = Part("CrtHousing_DialFace", "CockpitDialFace", crt_housing)

SCX, SCY = 0.025, 0.194
# --- 4.1. Передняя массивная маска с плавным скруглением (вокруг окна экрана) ---
# v0.63: старая бежевая маска-рамка (frame_ring с фаской) давала кривые шипы в углах — убрана; экран обрамляют кожаная накладка и янтарный контур (секция 4.6).
r_metal.frame_ring(SCX, SCY, -0.112, 0.282, 0.220, 0.256, 0.192, 0.020, r_out=0.028, r_in=0.020, seg=8, bevel=0.006, bseg=2)
r_chrome.frame_ring(SCX, SCY, -0.122, 0.274, 0.210, 0.260, 0.196, 0.008, r_out=0.022, r_in=0.018, seg=8, bevel=0.0025, bseg=2)
r_ink.frame_ring(SCX, SCY, -0.1205, 0.270, 0.208, 0.262, 0.198, 0.008, r_out=0.022, r_in=0.018, seg=8, bevel=0.0015, bseg=1)
# v0.63: верхняя планка-козырёк самого ЭЛТ убрана — её заменяет единая длинная планка торпедо (DashPanelFrame), продлённая влево над датчиком.
# v0.63: старые чёрные «щёки»-кронштейны убраны — их место занимают кожаные планки-рамка в стиле верхнего козырька (секция 4.6).

# --- 4.2. Правая колонка с кнопкой питания (существующая) — панель-подиум с вентиляцией ---
r_metal.rounded_plate(0.178, 0.217, -0.112, 0.094, 0.094, 0.014, r=0.016, bevel=0.004, bseg=2)
for k in range(4):
    r_rubber.box((0.108, 0.132 - k * 0.016, -0.120), (0.060, 0.008, 0.010), bevel=0.003, seg=2)
r_key.rounded_plate(0.178, 0.117, -0.117, 0.052, 0.022, 0.012, r=0.006, bevel=0.003, bseg=2)
r_dim.box((0.178, 0.117, -0.1245), (0.034, 0.004, 0.004), bevel=0.0012, seg=1)
# Индикатор-«глазок» записи/питания под вентиляцией.
r_green.cyl((0.178, 0.068, -0.118), 0.0075, 0.006, axis='Z', seg=18, bevel=0.002, bseg=2)
r_chrome.torus((0.178, 0.068, -0.119), 0.0105, 0.0022, axis='Z', major=20, minor=8)

# --- 4.3. Нижняя «борода» с двумя точёными ручками яркости/контраста и шильдиком ---
r_chrome.box((SCX, 0.062, -0.112), (0.250, 0.006, 0.008), bevel=0.0025, seg=2)
r_metal.rounded_plate(SCX, 0.052, -0.110, 0.250, 0.064, 0.016, r=0.014, bevel=0.004, bseg=2)
add_knob(r_metal, r_chrome, -0.056, 0.066, -0.130, 0.0165, 0.022, 20.0)
add_knob(r_metal, r_chrome, 0.070, 0.066, -0.130, 0.0165, 0.022, 150.0)
r_key.rounded_plate(SCX, 0.038, -0.120, 0.092, 0.016, 0.010, r=0.005, bevel=0.0025, bseg=2)
r_dim.box((SCX, 0.038, -0.1262), (0.070, 0.0035, 0.0035), bevel=0.001, seg=1)

# --- 4.4. Пузатая задняя часть ЭЛТ (ступенчатые скруглённые кожухи, горловина, вентиляция) ---
r_beige.box((SCX, SCY, 0.024), (0.430, 0.332, 0.115), bevel=0.058, seg=5)
# v0.63: subsurf убран у всей детали r_beige — он выворачивал и корёжил лицевую маску-рамку ЭЛТ (шипы по углам); скруглённый bevel корпуса оставлен.
r_beige.box((SCX, SCY, 0.108), (0.385, 0.292, 0.130), bevel=0.056, seg=4)
r_mid.box((SCX, SCY, 0.186), (0.305, 0.232, 0.130), bevel=0.052, seg=4)
r_metal.box((SCX, SCY, 0.252), (0.215, 0.165, 0.110), bevel=0.045, seg=4)
r_rubber.cyl((SCX, SCY, 0.312), 0.068, 0.075, axis='Z', seg=32, bevel=0.014, bseg=3)
r_rubber.torus((SCX, SCY, 0.346), 0.070, 0.012, axis='Z', major=32, minor=10)
# Вентиляционные прорези на боках пузатого кожуха.
for k in range(5):
    r_rubber.box((0.228, SCY + 0.060 - k * 0.026, 0.070), (0.016, 0.010, 0.085), bevel=0.004, seg=2)
    r_rubber.box((-0.178, SCY + 0.060 - k * 0.026, 0.070), (0.016, 0.010, 0.085), bevel=0.004, seg=2)
# Держатели-хомуты кожуха.
for zc in (0.10, 0.20):
    r_chrome.box((SCX, SCY + 0.125, zc), (0.36, 0.012, 0.020), bevel=0.004, seg=2)
    r_chrome.box((SCX, SCY - 0.125, zc), (0.36, 0.012, 0.020), bevel=0.004, seg=2)
# Толстые кабели от горловины ЭЛТ вниз в торпедо.
r_wire.tube([(SCX + 0.025, SCY - 0.020, 0.345), (SCX + 0.075, SCY - 0.090, 0.330), (SCX + 0.115, SCY - 0.155, 0.250), (SCX + 0.100, SCY - 0.185, 0.120)], 0.013, sides=12, per_seg=8)
r_wire_red.tube([(SCX - 0.030, SCY - 0.030, 0.345), (SCX - 0.080, SCY - 0.105, 0.320), (SCX - 0.090, SCY - 0.160, 0.210), (SCX - 0.060, SCY - 0.180, 0.110)], 0.0085, sides=10, per_seg=8)
r_chrome.torus((SCX + 0.025, SCY - 0.020, 0.352), 0.016, 0.0045, axis='Z', major=22, minor=8)
r_chrome.torus((SCX - 0.030, SCY - 0.030, 0.352), 0.012, 0.0038, axis='Z', major=20, minor=8)

# --- 4.5. Дополнительный маленький круглый аналоговый прибор-«часы» на козырьке ЭЛТ (слева от подписи) ---
add_analog_gauge(r_metal, r_chrome, r_dial, r_ink, r_red, r_green, r_chrome, r_chrome, r_dial,
                 -0.130, 0.372, 0.031, 35.0, red_zone=(70.0, 118.0), amber_zone=None, tick_count=9, sweep=220.0)

# --- 4.6. v0.63: лишняя кожаная накладка-«призрак» вокруг ЭЛТ убрана — экран обрамляет собственный тёмный безель. ---

for mb in (r_beige, r_metal, r_mid, r_steel, r_chrome, r_rubber, r_dim, r_glow, r_green, r_red, r_wire, r_wire_red, r_ink, r_key, r_dial):
    mb.finish()

# =====================================================================================
# 5. STEERING WHEEL (локальные оси пивота: XY-плоскость, ось Z; водитель смотрит с -Z)
#    Радиус обода 0.230 м сохранён (точки хвата IK рук).
# =====================================================================================
w_rubber = Part("Steering_Rubber", "CockpitRubber", steering)
w_leather = Part("Steering_Leather", "CockpitLeather", steering)
w_metal = Part("Steering_Metal", "CockpitMetalDark", steering)
w_beige = Part("Steering_PlasticBeige", "CockpitPlasticBeige", steering)
w_olive = Part("Steering_PlasticOlive", "CockpitPlasticOlive", steering)
w_steel = Part("Steering_Steel", "CockpitSteel", steering)
w_chrome = Part("Steering_Chrome", "CockpitChrome", steering)
w_dim = Part("Steering_AmberDim", "CockpitAmberDim", steering)
w_glow = Part("Steering_AmberGlow", "CockpitAmberGlow", steering)
w_ink = Part("Steering_Ink", "CockpitInk", steering)
w_key = Part("Steering_KeyCap", "CockpitKeyCap", steering)
w_red = Part("Steering_NeedleRed", "CockpitNeedleRed", steering)

# --- 5.1. Утолщённый кожаный обод R=0.230 (тор 64×20) с перфо-вставками и меткой «12 часов» ---
w_leather.torus((0.0, 0.0, 0.0), 0.230, 0.0295, axis='Z', major=64, minor=20, scale=(1.0, 1.0, 1.12))
# Швы-обмотка (4 стыка) и мягкие насечки хвата в зонах 10 и 2 часов.
for ang in (10.0, 80.0, 170.0, 260.0, 350.0):
    a = math.radians(ang)
    w_leather.torus((math.cos(a) * 0.230, math.sin(a) * 0.230, 0.0), 0.0308, 0.0042, axis='Z', major=28, minor=8, rot=(0, 0, 0), scale=(1.0, 1.0, 1.0))
# Ромбовидные утолщения хвата в зоне 10 и 2 часов.
for ang in (132.0, 48.0):
    a = math.radians(ang)
    w_leather.box((math.cos(a) * 0.230, math.sin(a) * 0.230, 0.0), (0.095, 0.048, 0.060), rot=(0, 0, ang - 90.0), bevel=0.020, seg=4)
# Янтарная метка «нуля» на ободе (12 часов).
w_dim.box((0.0, 0.230, -0.0335), (0.010, 0.044, 0.006), bevel=0.0025, seg=2)
w_glow.box((0.0, 0.230, -0.0365), (0.0045, 0.030, 0.0035), bevel=0.0012, seg=1)

# --- 5.2. Литые спицы (3 и 9 часов — широкие с прорезями, 6 часов — с хромированной вставкой) ---
for side in (-1.0, 1.0):
    w_metal.box((side * 0.112, 0.0, -0.006), (0.175, 0.050, 0.034), bevel=0.018, seg=4, taper=(0.0, 0.06))
    w_metal.subsurf = 0
    # Тёмная вставка-прорезь и хромированная накладка на спице.
    w_ink.box((side * 0.118, 0.0, -0.025), (0.088, 0.020, 0.008), bevel=0.007, seg=3)
    w_chrome.box((side * 0.148, 0.0, -0.028), (0.052, 0.011, 0.007), bevel=0.004, seg=2)
    # Мини-клавиши на спицах (пиктограммы-точки, кликабельных коллайдеров не добавляем).
    w_key.rounded_plate(side * 0.098, 0.0, -0.032, 0.030, 0.016, 0.010, r=0.004, bevel=0.0025, bseg=2)
    w_glow.cyl((side * 0.098, 0.0, -0.0395), 0.0032, 0.003, axis='Z', seg=12)
w_metal.box((0.0, -0.118, -0.006), (0.052, 0.170, 0.034), bevel=0.018, seg=4, taper=(0.06, 0.0))
w_chrome.box((0.0, -0.140, -0.026), (0.018, 0.078, 0.008), bevel=0.005, seg=2)
w_ink.box((0.0, -0.132, -0.031), (0.008, 0.032, 0.004), bevel=0.002, seg=1)

# --- 5.3. Массивная ступица: ступичный барабан, кожаная подушка сигнала, хром-кольцо, янтарное кольцо, эмблема ---
w_metal.cyl((0.0, 0.0, 0.006), 0.078, 0.074, axis='Z', seg=40, bevel=0.016, bseg=4)
w_beige.torus((0.0, 0.0, -0.020), 0.072, 0.010, axis='Z', major=44, minor=12, scale=(1.0, 1.0, 0.9))
w_leather.cyl((0.0, 0.0, -0.040), 0.066, 0.034, axis='Z', seg=40, bevel=0.016, bseg=4)
w_leather.subsurf = 0
w_chrome.torus((0.0, 0.0, -0.058), 0.050, 0.0065, axis='Z', major=40, minor=10)
w_dim.torus((0.0, 0.0, -0.0535), 0.060, 0.0028, axis='Z', major=44, minor=8)
# Эмблема: стилизованная «планета с орбитой» из геометрии (без текста).
w_chrome.torus((0.0, 0.0, -0.061), 0.020, 0.0034, axis='Z', major=34, minor=8)
w_steel.sphere((0.0, 0.0, -0.061), 0.0095, scale=(1.0, 1.0, 0.5), seg=20, rings=12)
w_chrome.torus((0.0, 0.0, -0.0595), 0.030, 0.0026, axis='Z', major=36, minor=8, scale=(1.0, 0.42, 1.0), rot=(0, 0, 24), arc_start=math.radians(15), arc=math.radians(330))
w_red.cyl((0.026, 0.010, -0.060), 0.0034, 0.004, axis='Z', seg=12)
# Вал руля за ступицей.
w_metal.cyl((0.0, 0.0, 0.052), 0.036, 0.080, axis='Z', seg=28, bevel=0.008, bseg=3)
for k in range(8):
    a = 2.0 * math.pi * k / 8.0
    w_ink.box((math.cos(a) * 0.075, math.sin(a) * 0.075, -0.024), (0.008, 0.016, 0.012), rot=(0, 0, math.degrees(a) + 90.0), bevel=0.003, seg=2)

for mb in (w_rubber, w_leather, w_metal, w_beige, w_olive, w_steel, w_chrome, w_dim, w_glow, w_ink, w_key, w_red):
    mb.finish()

# ---------- Экспорт ----------
rk.export_fbx(OUT, save_blend=BLEND)
print("LUNAR_COCKPIT_FBX_OK", OUT)
