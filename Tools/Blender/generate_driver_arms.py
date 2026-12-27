# -*- coding: utf-8 -*-
# v0.66: Blender-генератор детализированных рук водителя для кабины Lunar Board:
#   DriverHand.fbx  — тактическая перчатка с 5 пальцами, обхватывающими обод руля (ось обода — локальная Y,
#                     центр обода в (0,0,+0.025), водительская сторона -Z, тыльная сторона кисти -Z).
#   DriverSleeve.fbx — гладкий рукав-труба единичной длины/диаметра вдоль Y для IK-сегментов плеча/предплечья.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_driver_arms.py
import bpy, math, os, sys
from mathutils import Vector
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Character"))
os.makedirs(OUT_DIR, exist_ok=True)

# Имена материалов (в Unity ремапятся на CharGlove/CharSuitDark/CharAccent/CharHazard/ArSeat и т.п.).
MAT_SPECS = {
    "DriverGlove": ((0.16, 0.19, 0.23), 0.05, 0.42, None),
    "DriverSuit": ((0.08, 0.34, 0.42), 0.05, 0.50, None),
    "DriverTrim": ((0.90, 0.66, 0.18), 0.20, 0.42, None),
    "PalmPad": ((0.07, 0.085, 0.11), 0.05, 0.60, None),
    "WristCuff": ((0.09, 0.11, 0.14), 0.25, 0.48, None),
    "KnucklePads": ((0.11, 0.13, 0.17), 0.20, 0.45, None),
    "CuffAccent": ((0.90, 0.66, 0.18), 0.20, 0.42, None),
    "SleeveFolds": ((0.07, 0.27, 0.34), 0.05, 0.55, None),
}

def setup():
    rk.setup_scene()
    for name, (col, met, rough, emis) in MAT_SPECS.items():
        rk.make_mat(name, col, met, rough, emis, 1.0, 1.0)

def part(name, mat, parent, subsurf=0):
    p = rk.Part(name, mat, parent)
    if subsurf > 0: p.subsurf = int(subsurf)
    return p

def export(name):
    path = os.path.join(OUT_DIR, name + ".fbx")
    rk.export_fbx(path)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    verts = sum(len(o.data.vertices) for o in meshes)
    tris = sum(sum(max(0, len(p.vertices) - 2) for p in o.data.polygons) for o in meshes)
    print("LUNAR_DRIVER_ARM_MODEL", name, "meshes=", len(meshes), "verts=", verts, "tris=", tris, "size=", os.path.getsize(path))

RIM_Z = 0.025   # центр обода руля относительно origin кисти (origin смещён к водителю на 0.025 м).
ARC_R = 0.0408  # радиус обхвата по центральной линии пальцев: труба обода 0.028 + перчатка/палец ~0.0128.

def wrap_point(theta_deg, y, radius=ARC_R):
    t = math.radians(theta_deg)
    return (radius * math.cos(t), y, RIM_Z + radius * math.sin(t))

def build_driver_hand():
    setup(); root = rk.new_empty("DriverHand", None)
    glove = part("Glove", "DriverGlove", root, 1)
    palm_pad = part("PalmPad", "PalmPad", root)
    knuckles = part("KnucklePads", "KnucklePads", root)
    cuff = part("WristCuff", "WristCuff", root)
    accent = part("CuffAccent", "CuffAccent", root)

    # --- Ладонь + запястье единым мягким объёмом (Subdivision + скруглённые грани, без шара) ---
    glove.box((-0.004, 0.002, -0.046), (0.036, 0.090, 0.070), bevel=0.016, seg=4)
    glove.sphere((-0.004, 0.0, -0.052), 0.045, (0.72, 0.96, 0.86), seg=18, rings=10) # мягкое утолщение тыла ладони.
    glove.cyl((-0.003, 0.0, -0.084), 0.035, 0.050, axis='Z', seg=20, bevel=0.010, bseg=2) # запястье уходит к рукаву.

    # --- 4 пальца обхватывают обод с внешней стороны (+X) и спереди (+Z); 3 фаланги + суставы ---
    fingers = [(0.028, 82.0, 0.0120), (0.009, 86.0, 0.0126), (-0.010, 84.0, 0.0122), (-0.028, 72.0, 0.0114)] # указательный → мизинец.
    for fi, (y, end_deg, r0) in enumerate(fingers):
        # Точки-дуги обхвата: от тыльной стороны ладони (-100°) через внешнюю сторону (0°) к передней (+end).
        degs = [-102.0, -74.0, -44.0, -12.0, 22.0, end_deg - 22.0, end_deg]
        pts = []
        for d in degs:
            # Кончики чуть сходятся к центру ладони по Y (естественный обхват).
            tt = (d - degs[0]) / (degs[-1] - degs[0])
            yy = y * (1.0 - 0.06 * tt * tt) + (0.0015 if fi == 0 else (-0.0015 if fi == 3 else 0.0)) * tt
            pts.append(wrap_point(d, yy))
        glove.tube(pts, r0, sides=12, per_seg=4, caps=True, radius_fn=lambda t, r0=r0: r0 * (1.0 - 0.24 * t) + 0.0011 * math.sin(t * math.pi * 5.0))
        # Защитные накладки на костяшках/сгибах пальцев (тёмный плотный пластик/резина) с внешней стороны.
        for d in (-70.0, -30.0, 10.0, 46.0):
            if d > end_deg - 12.0: continue
            c = wrap_point(d, y, ARC_R + 0.0105)
            knuckles.sphere(c, 1.0, (0.0155, 0.0150, 0.0068), seg=12, rings=7, rot=(0, 90.0 - d, 0))
        # Рёбристая накладка на сгибе (тёмная полоска поперёк пальца у основания).
        cb = wrap_point(-88.0, y, ARC_R + 0.004)
        knuckles.box(cb, (0.012, 0.026, 0.012), rot=(0, 0, 0), bevel=0.004, seg=2)

    # --- Большой палец: отдельный, противопоставлен, обхватывает обод с внутренней стороны (-X) ---
    thumb_pts = [
        wrap_point(242.0, 0.030, ARC_R * 1.02),
        wrap_point(220.0, 0.029, ARC_R * 1.02),
        wrap_point(196.0, 0.026, ARC_R),
        wrap_point(170.0, 0.022, ARC_R),
        wrap_point(145.0, 0.018, ARC_R * 0.99),
        wrap_point(122.0, 0.014, ARC_R * 0.97),
    ]
    glove.tube(thumb_pts, 0.0130, sides=12, per_seg=4, caps=True, radius_fn=lambda t: 0.0130 * (1.0 - 0.26 * t) + 0.0009 * math.sin(t * math.pi * 4.0))
    for d, yy in ((214.0, 0.029), (176.0, 0.022), (140.0, 0.017)):
        c = wrap_point(d, yy, ARC_R + 0.0100)
        knuckles.sphere(c, 1.0, (0.0145, 0.0135, 0.0065), seg=12, rings=7, rot=(0, 90.0 - d, 0))

    # --- Тыльная защитная пластина на кисти (видна водителю) и рёбра сгиба ---
    knuckles.box((-0.004, 0.002, -0.086), (0.072, 0.080, 0.014), bevel=0.010, seg=3)
    knuckles.box((-0.004, 0.002, -0.095), (0.058, 0.052, 0.010), bevel=0.007, seg=2)
    for k in range(4): # рёбра-гармошка у основания пальцев на тыле ладони.
        knuckles.box((0.024 - k * 0.003, 0.002, -0.069 + 0.0), (0.010, 0.076 - k * 0.006, 0.008), bevel=0.004, seg=2)
    # Прорезиненная ладонная накладка (боковые валики ладони, прилегающие к ободу).
    palm_pad.box((-0.026, 0.002, -0.040), (0.012, 0.078, 0.054), bevel=0.010, seg=3)
    palm_pad.box((0.016, 0.002, -0.042), (0.010, 0.072, 0.050), bevel=0.008, seg=3)
    palm_pad.box((-0.004, 0.002, -0.014), (0.048, 0.084, 0.012), bevel=0.008, seg=3) # резиновая полоса на сгибе ладони.

    # --- Герметичное кольцо-манжета на запястье, ремешок и пряжка ---
    cuff.cyl((-0.003, 0.0, -0.088), 0.040, 0.046, axis='Z', seg=22, bevel=0.012, bseg=3)
    cuff.torus((-0.003, 0.0, -0.070), 0.036, 0.010, axis='Z', major=24, minor=8, scale=(1.0, 1.0, 1.0))
    cuff.torus((-0.003, 0.0, -0.104), 0.037, 0.008, axis='Z', major=24, minor=8)
    cuff.box((-0.043, 0.0, -0.088), (0.012, 0.040, 0.034), bevel=0.008, seg=2)
    accent.torus((-0.003, 0.0, -0.096), 0.0395, 0.0045, axis='Z', major=24, minor=8)
    accent.box((-0.049, 0.0, -0.088), (0.007, 0.020, 0.018), bevel=0.004, seg=2) # жёлтая пряжка ремешка.

    parts = [glove, palm_pad, knuckles, cuff, accent]
    for p in parts: p.finish()
    export("DriverHand")

def build_driver_sleeve():
    setup(); root = rk.new_empty("DriverSleeve", None)
    sleeve = part("Sleeve", "DriverSuit", root, 1)
    folds = part("SleeveFolds", "SleeveFolds", root)
    trim = part("SleeveTrim", "DriverTrim", root)
    # Единичный рукав вдоль Y от -0.5 (плечо/локоть) до +0.5 (локоть/запястье): при IK масштабируется (thickness, length, thickness).
    # Лёгкие продольные складки-рёбра и сужение к концам (без резких цилиндров).
    pts = [(0.0, -0.5, 0.0), (0.0, -0.34, 0.0), (0.0, -0.15, 0.0), (0.0, 0.05, 0.0), (0.0, 0.24, 0.0), (0.0, 0.40, 0.0), (0.0, 0.5, 0.0)]
    sleeve.tube(pts, 0.45, sides=22, per_seg=8, caps=True,
                radius_fn=lambda t: 0.405 + 0.060 * math.sin(t * math.pi) + 0.010 * math.sin(t * math.pi * 7.0) + 0.006 * math.sin(t * math.pi * 13.0))
    # Мягкие кольца-складки у локтя/запястья (тёмный кант) и цветная манжета у +Y конца (у предплечья — у кисти).
    for fy, rr, tr in [(-0.36, 0.435, 0.022), (-0.22, 0.462, 0.018), (0.22, 0.462, 0.018), (0.37, 0.438, 0.022)]:
        folds.torus((0.0, fy, 0.0), rr, tr, axis='Y', major=26, minor=9)
    trim.torus((0.0, 0.425, 0.0), 0.412, 0.052, axis='Y', major=26, minor=10)
    for p in (sleeve, folds, trim): p.finish()
    export("DriverSleeve")

if __name__ == "__main__":
    build_driver_hand()
    build_driver_sleeve()
    print("LUNAR_DRIVER_ARMS_OK", OUT_DIR)
