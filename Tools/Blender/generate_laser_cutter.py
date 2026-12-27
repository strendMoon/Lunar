# -*- coding: utf-8 -*-
# Генератор детализированного ручного лазерного резака / Мультитула Lunar Board (v0.64; v0.82 — Assets/Models/Tools):
# сглаженный индустриальный корпус (Bevel + Weighted Normal), радиаторные рёбра, оптическая линза спереди,
# индикатор заряда, энергоячейка, кабели и потёртые крепёжные детали. Оси: +Z вперёд, Y вверх.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_laser_cutter.py
import bpy, math, os, sys
from mathutils import Vector
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Tools"))
os.makedirs(OUT_DIR, exist_ok=True)

# Имена материалов совпадают с Env*-ассетами (PBR + GPU Instancing из Resources/Prototype/Environment/Materials).
MAT_SPECS = {
    "EnvMetalDark": ((0.10, 0.11, 0.14), 0.45, 0.46, None, 1.0),
    "EnvMetalSteel": ((0.42, 0.44, 0.47), 0.60, 0.34, None, 1.0),
    "EnvRubber": ((0.03, 0.03, 0.035), 0.00, 0.78, None, 1.0),
    "EnvOrangeEnamel": ((0.86, 0.32, 0.08), 0.15, 0.38, None, 1.0),
    "EnvHazardYellow": ((0.80, 0.58, 0.18), 0.20, 0.42, None, 1.0),
    "EnvLampCyan": ((0.40, 0.92, 1.00), 0.00, 0.25, (0.45, 1.35, 1.80), 1.0),
    "EnvLampAmber": ((1.00, 0.62, 0.25), 0.00, 0.25, (2.20, 1.00, 0.25), 1.0),
    "EnvLampRed": ((1.00, 0.30, 0.20), 0.00, 0.28, (1.35, 0.28, 0.14), 1.0),
    "EnvScreenDark": ((0.02, 0.05, 0.06), 0.15, 0.22, None, 1.0),
    "EnvPlasticBeige": ((0.55, 0.50, 0.38), 0.05, 0.42, None, 1.0),
}

def make_mats():
    for name, (col, metallic, rough, emission, alpha) in MAT_SPECS.items():
        rk.make_mat(name, col, metallic, rough, emission, 1.0 if emission is not None else 1.0, alpha)

def part(name, mat, parent, subsurf=0):
    p = rk.Part(name, mat, parent)
    if subsurf > 0: p.subsurf = int(subsurf)
    return p

def build_laser_cutter():
    rk.setup_scene(); make_mats()
    root = rk.new_empty("LaserCutter", None)
    grip = part("Grip", "EnvRubber", root); body = part("Body", "EnvMetalDark", root); trim = part("BodyTrim", "EnvMetalSteel", root)
    fins = part("RadiatorFins", "EnvMetalSteel", root); shroud = part("FrontShroud", "EnvOrangeEnamel", root); emitter = part("Emitter", "EnvMetalDark", root)
    ring = part("LensRing", "EnvMetalSteel", root); lens = part("Lens", "EnvLampCyan", root); indicator = part("ChargeIndicator", "EnvScreenDark", root)
    bars = part("ChargeBars", "EnvLampCyan", root); stripe = part("Stripe", "EnvHazardYellow", root); cell = part("Cell", "EnvMetalSteel", root)
    cell_glow = part("CellGlow", "EnvLampCyan", root); cable = part("Cable", "EnvRubber", root); bolts = part("Bolts", "EnvMetalSteel", root); trigger = part("Trigger", "EnvHazardYellow", root)
    # Эргономичная рукоять с пальцевыми выемками, пяткой и спусковой скобой.
    grip.box((0.0, -0.078, -0.036), (0.050, 0.130, 0.058), rot=(-14, 0, 0), bevel=0.020, seg=4)
    grip.sphere((0.0, -0.145, -0.052), 0.036, (1.0, 0.65, 1.05), rot=(-14, 0, 0), seg=18, rings=10)
    for k in range(3):
        grip.torus((0.0, -0.060 - k * 0.030, -0.064 - k * 0.007), 0.030, 0.0075, axis='X', major=20, minor=8, scale=(0.62, 0.95, 0.95))
    grip.tube([(0.0, 0.005, -0.008), (0.0, -0.010, -0.080), (0.0, -0.048, -0.112), (0.0, -0.090, -0.090)], 0.008, sides=10, per_seg=8, caps=True)
    trigger.box((0.0, -0.033, -0.050), (0.018, 0.052, 0.022), rot=(22, 0, 0), bevel=0.008, seg=3)
    # Основной сглаженный индустриальный корпус (крупные фаски + мягкие скругления).
    body.box((0.0, 0.008, 0.030), (0.090, 0.098, 0.215), bevel=0.026, seg=5)
    body.box((0.0, 0.012, -0.070), (0.080, 0.086, 0.050), bevel=0.022, seg=4)
    body.box((0.0, -0.036, 0.075), (0.068, 0.030, 0.13), bevel=0.012, seg=3)
    # Стальные накладки, рама, задняя крышка с кольцом и винты.
    for sx in (-1, 1):
        trim.box((sx * 0.047, 0.008, 0.028), (0.012, 0.074, 0.155), bevel=0.008, seg=3)
        trim.box((sx * 0.040, 0.060, 0.020), (0.020, 0.012, 0.11), bevel=0.006, seg=2)
        for z in (-0.040, 0.036, 0.096):
            bolts.cyl((sx * 0.054, 0.010, z), 0.010, 0.010, axis='X', seg=12, bevel=0.003, bseg=2)
    trim.cyl((0.0, 0.008, -0.094), 0.034, 0.020, axis='Z', seg=24, bevel=0.008, bseg=3)
    trim.cyl((0.0, 0.008, -0.106), 0.022, 0.016, axis='Z', seg=20, bevel=0.006, bseg=2)
    trim.torus((0.0, 0.008, -0.116), 0.020, 0.006, axis='Z', major=24, minor=8)
    trim.box((0.0, -0.052, 0.030), (0.060, 0.014, 0.135), bevel=0.008, seg=3)
    # Радиаторные рёбра сверху и по бокам (тонкие стальные пластины с фаской).
    for k in range(8):
        z = -0.042 + k * 0.019
        fins.box((0.0, 0.071, z), (0.070, 0.026, 0.008), bevel=0.0035, seg=2)
    for sx in (-1, 1):
        for k in range(4):
            fins.box((sx * 0.054, 0.020, -0.020 + k * 0.026), (0.016, 0.048, 0.008), bevel=0.0035, seg=2)
    # Передний оранжевый кожух-обойма и ступенчатый излучатель.
    shroud.cyl((0.0, 0.008, 0.148), 0.047, 0.050, axis='Z', seg=28, bevel=0.012, bseg=3, radius2=0.041)
    shroud.torus((0.0, 0.008, 0.173), 0.039, 0.010, axis='Z', major=28, minor=10)
    emitter.cyl((0.0, 0.008, 0.188), 0.035, 0.060, axis='Z', seg=28, bevel=0.010, bseg=3, radius2=0.031)
    emitter.cyl((0.0, 0.008, 0.218), 0.028, 0.032, axis='Z', seg=28, bevel=0.008, bseg=2, radius2=0.024)
    for k in range(6):
        a = k * math.pi / 3.0
        emitter.box((math.cos(a) * 0.037, 0.008 + math.sin(a) * 0.037, 0.190), (0.012, 0.012, 0.036), rot=(0, 0, math.degrees(a)), bevel=0.004, seg=2)
    # Оптическая линза спереди: стальное кольцо-безeль, выпуклая светящаяся линза и внутренняя фокусирующая точка.
    ring.torus((0.0, 0.008, 0.228), 0.027, 0.0075, axis='Z', major=28, minor=10)
    ring.cyl((0.0, 0.008, 0.229), 0.033, 0.016, axis='Z', seg=28, bevel=0.006, bseg=2)
    lens.sphere((0.0, 0.008, 0.236), 0.026, (1.0, 1.0, 0.72), seg=28, rings=16)
    lens.cyl((0.0, 0.008, 0.247), 0.012, 0.010, axis='Z', seg=20, bevel=0.004, bseg=2)
    lens.sphere((0.0, 0.008, 0.252), 0.012, (1.0, 1.0, 0.5), seg=18, rings=10)
    # Индикатор заряда на верхней/задней панели: тёмный безель, 4 сегмента (3 свежих + 1 резервный) и янтарный огонёк.
    indicator.box((0.0, 0.088, -0.030), (0.060, 0.020, 0.072), rot=(-8, 0, 0), bevel=0.010, seg=3)
    indicator.box((0.0, 0.097, -0.030), (0.048, 0.008, 0.056), rot=(-8, 0, 0), bevel=0.006, seg=2)
    for k in range(4):
        bars.box((-0.016 + k * 0.011, 0.103, -0.030), (0.008, 0.006, 0.038), rot=(-8, 0, 0), bevel=0.0025, seg=2)
    bars.sphere((0.0, 0.071, -0.046), 0.008, (1.0, 0.8, 0.8), seg=12, rings=8)
    # Жёлтая полоса-акцент и боковая энергоячейка со светящимся поясом.
    stripe.box((0.0, 0.045, 0.040), (0.096, 0.010, 0.075), bevel=0.004, seg=2)
    stripe.box((0.0, 0.010, 0.128), (0.086, 0.014, 0.014), bevel=0.004, seg=2)
    cell.cyl((0.058, 0.006, -0.010), 0.026, 0.092, axis='Z', seg=24, bevel=0.008, bseg=3)
    cell.cyl((0.058, 0.006, 0.038), 0.020, 0.014, axis='Z', seg=20, bevel=0.005, bseg=2)
    cell.cyl((0.058, 0.006, -0.058), 0.020, 0.014, axis='Z', seg=20, bevel=0.005, bseg=2)
    cell_glow.cyl((0.058, 0.006, -0.010), 0.0275, 0.030, axis='Z', seg=24, bevel=0.004, bseg=2)
    bolts.cyl((0.058, 0.006, 0.048), 0.010, 0.010, axis='Z', seg=12, bevel=0.003, bseg=2)
    # Кабель питания от корпуса к энергоячейке/излучателю с хомутами.
    cable.tube([(0.040, -0.040, -0.040), (0.066, -0.046, -0.015), (0.076, -0.030, 0.022), (0.064, -0.006, 0.050)], 0.008, sides=10, per_seg=10, caps=True)
    cable.tube([(0.0, -0.045, 0.105), (0.024, -0.050, 0.135), (0.034, -0.032, 0.155), (0.030, -0.008, 0.162)], 0.006, sides=8, per_seg=8, caps=True)
    for (x, y, z) in [(0.071, -0.036, 0.006), (0.026, -0.048, 0.138)]:
        bolts.torus((x, y, z), 0.011, 0.004, axis='Z', major=14, minor=6)
    obs = []
    for p in (grip, body, trim, fins, shroud, emitter, ring, lens, indicator, bars, stripe, cell, cell_glow, cable, bolts, trigger):
        ob = p.finish()
        if ob is not None: obs.append(ob)
    # v0.80: маркер дула/линзы (точка вылета лазерного луча) для прицеливания из кода.
    rk.new_empty("MuzzlePoint", root, location=(0.0, 0.008, 0.258))
    path = os.path.join(OUT_DIR, "LaserCutter.fbx")
    rk.export_fbx(path)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    verts = sum(len(o.data.vertices) for o in meshes); tris = sum(sum(max(0, len(p.vertices) - 2) for p in o.data.polygons) for o in meshes)
    print("LUNAR_LASER_CUTTER_OK", path, "meshes=", len(meshes), "verts=", verts, "tris=", tris, "size=", os.path.getsize(path))

if __name__ == "__main__":
    build_laser_cutter()
