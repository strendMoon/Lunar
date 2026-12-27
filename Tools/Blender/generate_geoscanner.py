# -*- coding: utf-8 -*-
# v0.82: отдельная узнаваемая 3D-модель ручного Гео-сканера Lunar Board (Assets/Models/Tools/GeoScanner.fbx):
# компактный прибор с округлым корпусом, откидной антенной-локатором с чашей на шарнире, светящимся
# экраном-радаром на корпусе (кольца/развёртка/блипы) и эргономичной рукоятью.
# Оси: +Z вперёд (сканирующая линза), Y вверх; origin у рукояти. Материалы Env* (PBR + GPU Instancing).
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_geoscanner.py
import bpy, math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Tools"))
os.makedirs(OUT_DIR, exist_ok=True)

MAT_SPECS = {
    "EnvMetalDark": ((0.10, 0.11, 0.14), 0.45, 0.46, None, 1.0),
    "EnvMetalSteel": ((0.42, 0.44, 0.47), 0.60, 0.34, None, 1.0),
    "EnvRubber": ((0.03, 0.03, 0.035), 0.00, 0.78, None, 1.0),
    "EnvOrangeEnamel": ((0.86, 0.32, 0.08), 0.15, 0.38, None, 1.0),
    "EnvHazardYellow": ((0.80, 0.58, 0.18), 0.20, 0.42, None, 1.0),
    "EnvLampCyan": ((0.40, 0.92, 1.00), 0.00, 0.25, (0.45, 1.35, 1.80), 1.0),
    "EnvLampAmber": ((1.00, 0.62, 0.25), 0.00, 0.25, (2.20, 1.00, 0.25), 1.0),
    "EnvScreenDark": ((0.02, 0.05, 0.06), 0.15, 0.22, None, 1.0),
    "EnvPlasticBeige": ((0.55, 0.50, 0.38), 0.05, 0.42, None, 1.0),
}

def make_mats():
    for name, (col, metallic, rough, emission, alpha) in MAT_SPECS.items():
        rk.make_mat(name, col, metallic, rough, emission, 1.0, alpha)

def part(name, mat, parent):
    return rk.Part(name, mat, parent)

def build_geoscanner():
    rk.setup_scene(); make_mats()
    root = rk.new_empty("GeoScanner", None)
    grip = part("Grip", "EnvRubber", root); body = part("ScannerBody", "EnvPlasticBeige", root); trim = part("BodyTrim", "EnvMetalDark", root)
    accent = part("Accent", "EnvOrangeEnamel", root); trigger = part("Trigger", "EnvHazardYellow", root); bezel = part("RadarBezel", "EnvMetalSteel", root)
    glass = part("RadarScreen", "EnvScreenDark", root); ui = part("Screen", "EnvLampCyan", root); emitter = part("ScanEmitter", "EnvMetalSteel", root)
    lens = part("ScanLens", "EnvLampCyan", root); antenna = part("Antenna", "EnvMetalSteel", root); dish = part("LocatorDish", "EnvOrangeEnamel", root)
    loc_ring = part("LocatorRing", "EnvMetalSteel", root); amber = part("LocatorBeacon", "EnvLampAmber", root); cell = part("Cell", "EnvMetalSteel", root)
    cell_glow = part("CellGlow", "EnvLampCyan", root)

    # --- Эргономичная резиновая рукоять с пальцевыми выемками, пяткой и спусковой скобой ---
    grip.box((0.0, -0.072, -0.038), (0.050, 0.136, 0.060), rot=(-14, 0, 0), bevel=0.022, seg=4)
    grip.sphere((0.0, -0.146, -0.058), 0.036, (1.0, 0.62, 1.05), rot=(-14, 0, 0), seg=20, rings=11)
    for k in range(3):
        grip.torus((0.0, -0.056 - k * 0.029, -0.064 - k * 0.008), 0.030, 0.008, axis='X', major=22, minor=9, scale=(0.62, 0.95, 0.95))
    grip.tube([(0.0, 0.006, -0.008), (0.0, -0.010, -0.078), (0.0, -0.048, -0.112), (0.0, -0.092, -0.088)], 0.0075, sides=10, per_seg=8, caps=True)
    trigger.box((0.0, -0.032, -0.048), (0.016, 0.050, 0.020), rot=(24, 0, 0), bevel=0.007, seg=3)

    # --- Компактный округлый корпус гео-сканера ---
    body.box((0.0, 0.034, 0.018), (0.112, 0.112, 0.150), bevel=0.032, seg=5)
    body.box((0.0, 0.000, -0.062), (0.082, 0.074, 0.058), bevel=0.022, seg=4)
    body.box((0.0, 0.088, 0.006), (0.100, 0.030, 0.112), rot=(-24, 0, 0), bevel=0.014, seg=3)  # наклонная панель под радар
    trim.box((0.0, 0.032, -0.052), (0.096, 0.096, 0.026), bevel=0.014, seg=3)  # задняя крышка
    trim.box((0.0, -0.022, 0.020), (0.070, 0.022, 0.122), bevel=0.008, seg=2)  # нижняя направляющая
    for sx in (-1, 1):
        trim.box((sx * 0.056, 0.032, 0.026), (0.010, 0.062, 0.108), bevel=0.006, seg=2)  # боковые бамперы
        accent.box((sx * 0.061, 0.044, 0.012), (0.006, 0.020, 0.064), bevel=0.003, seg=2)  # оранжевые вставки
    accent.box((0.0, 0.086, 0.060), (0.094, 0.014, 0.022), rot=(6, 0, 0), bevel=0.005, seg=2)  # оранжевый носовой акцент

    # --- Светящийся экран-радар на наклонной верхней панели (кольца, развёртка, перекрестие, блипы) ---
    TILT = -24.0; a = math.radians(TILT); ca, sa = math.cos(a), math.sin(a); C = (0.0, 0.105, -0.003)
    def sp(u, v, w):  # локальные координаты плоскости экрана (u — вправо, v — вперёд по экрану, w — нормаль наружу) -> Unity XYZ
        return (u, C[1] + w * ca - v * sa, C[2] + w * sa + v * ca)
    bezel.cyl(sp(0, 0, -0.004), 0.054, 0.016, axis='Y', seg=36, bevel=0.006, bseg=3, rot=(TILT, 0, 0))
    bezel.torus(sp(0, 0, 0.005), 0.051, 0.0075, axis='Y', major=40, minor=10, rot=(TILT, 0, 0))
    glass.cyl(sp(0, 0, 0.002), 0.047, 0.008, axis='Y', seg=36, bevel=0.002, bseg=2, rot=(TILT, 0, 0))
    for rr, minor in ((0.018, 0.0022), (0.032, 0.0024), (0.044, 0.0024)):
        ui.torus(sp(0, 0, 0.007), rr, minor, axis='Y', major=36, minor=6, rot=(TILT, 0, 0))  # концентрические кольца радара
    ui.box(sp(0.0185, 0.0, 0.007), (0.037, 0.003, 0.003), rot=(TILT, 0, 0), bevel=0.001, seg=2)  # линия развёртки
    ui.box(sp(0, 0, 0.007), (0.082, 0.0026, 0.0026), rot=(TILT, 0, 0), bevel=0.0008, seg=2)  # горизонталь прицела
    ui.box(sp(0, 0, 0.007), (0.0026, 0.0026, 0.082), rot=(TILT, 0, 0), bevel=0.0008, seg=2)  # вертикаль прицела
    for (bu, bv, br) in ((0.022, 0.012, 0.0058), (-0.026, -0.014, 0.0050), (0.006, 0.032, 0.0044)):
        ui.sphere(sp(bu, bv, 0.008), br, (1.0, 0.45, 1.0), seg=12, rings=8, rot=(TILT, 0, 0))  # отметки целей на радаре
    amber.sphere(sp(-0.010, 0.006, 0.009), 0.0065, (1.0, 0.45, 1.0), seg=12, rings=8, rot=(TILT, 0, 0))  # янтарная центральная метка

    # --- Широкая сканирующая линза в переднем излучателе ---
    emitter.cyl((0.0, 0.034, 0.108), 0.048, 0.046, axis='Z', seg=28, bevel=0.012, bseg=3, radius2=0.042)
    emitter.cyl((0.0, 0.034, 0.140), 0.043, 0.028, axis='Z', seg=28, bevel=0.010, bseg=3, radius2=0.047)
    emitter.torus((0.0, 0.034, 0.153), 0.045, 0.008, axis='Z', major=30, minor=10)
    lens.sphere((0.0, 0.034, 0.158), 0.039, (1.0, 1.0, 0.55), seg=28, rings=14)
    lens.cyl((0.0, 0.034, 0.172), 0.018, 0.012, axis='Z', seg=20, bevel=0.005, bseg=2)
    lens.sphere((0.0, 0.034, 0.180), 0.014, (1.0, 1.0, 0.5), seg=18, rings=10)

    # --- Боковая энергоячейка со светящимся поясом ---
    cell.cyl((0.064, 0.034, 0.002), 0.024, 0.080, axis='Z', seg=24, bevel=0.008, bseg=3)
    cell.cyl((0.064, 0.034, 0.048), 0.019, 0.014, axis='Z', seg=20, bevel=0.005, bseg=2)
    cell.cyl((0.064, 0.034, -0.044), 0.019, 0.014, axis='Z', seg=20, bevel=0.005, bseg=2)
    cell_glow.cyl((0.064, 0.034, 0.002), 0.0255, 0.026, axis='Z', seg=24, bevel=0.004, bseg=2)

    # --- Откидная антенна-локатор: шарнир на верхней кромке, раскладная штанга и чаша-локатор с кольцом и маячком ---
    hinge = (-0.050, 0.086, -0.046); tip_pos = (-0.086, 0.262, -0.040)
    trim.cyl(hinge, 0.017, 0.040, axis='X', seg=20, bevel=0.006, bseg=3)  # шарнирная ось
    trim.box((-0.050, 0.078, -0.046), (0.036, 0.022, 0.040), bevel=0.007, seg=2)  # кронштейн шарнира
    antenna.tube([hinge, (-0.060, 0.128, -0.058), (-0.072, 0.184, -0.066), (-0.082, 0.228, -0.054), tip_pos], 0.008, sides=10, per_seg=8, caps=True)
    antenna.torus((-0.050, 0.090, -0.046), 0.020, 0.006, axis='X', major=20, minor=8)  # втулка шарнира
    antenna.torus((-0.068, 0.164, -0.062), 0.012, 0.0045, axis='Y', major=18, minor=7, rot=(20, 0, 12))  # телескопический хомут
    # Чаша локатора на конце штанги, повёрнутая вверх-вперёд-наружу.
    d_center = (-0.086, 0.266, -0.036); d_rot = (-42, 0, -18)
    dish.sphere(d_center, 0.040, (1.0, 0.36, 1.0), seg=24, rings=12, rot=d_rot)  # неглубокая чаша-отражатель
    loc_ring.torus((-0.087, 0.271, -0.031), 0.040, 0.0055, axis='Y', major=28, minor=8, rot=d_rot)  # кольцо-обод чаши
    amber.sphere((-0.087, 0.276, -0.027), 0.011, (1.0, 0.8, 1.0), seg=16, rings=9)  # маячок в фокусе чаши
    antenna.tube([(-0.070, 0.228, -0.052), (-0.082, 0.244, -0.040), d_center], 0.0045, sides=8, per_seg=6, caps=True)  # держатель чаши

    # Маркер дула/линзы MuzzlePoint (точка вылета сканирующего импульса/прицеливания из кода).
    rk.new_empty("MuzzlePoint", root, location=(0.0, 0.034, 0.192))
    for p in (grip, body, trim, accent, trigger, bezel, glass, ui, emitter, lens, antenna, dish, loc_ring, amber, cell, cell_glow):
        p.finish()
    path = os.path.join(OUT_DIR, "GeoScanner.fbx")
    rk.export_fbx(path)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    verts = sum(len(o.data.vertices) for o in meshes); tris = sum(sum(max(0, len(p.vertices) - 2) for p in o.data.polygons) for o in meshes)
    print("LUNAR_GEOSCANNER_MODEL_OK", path, "meshes=", len(meshes), "verts=", verts, "tris=", tris, "size=", os.path.getsize(path))

if __name__ == "__main__":
    build_geoscanner()
