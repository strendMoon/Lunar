# -*- coding: utf-8 -*-
# Генератор детализированных 3D-ассетов окружения Lunar Board (v0.64): высокий уровень детализации
# (Bevel, Subdivision Surface, Weighted Normal, Displace для коры/скал, PBR Normal Map в Unity).
# Модели: AlienTree_01/02, AlienBush_01 (споровые кусты), CrystalVein_Cluster (RockBase/Core/Shard_0..3),
# RoadBeacon, PostTerminal, LootCrate. Координаты — Unity-оси (X вправо, Y вверх, Z вперёд), начало на грунте.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_environment.py
import bpy, math, os, sys
from mathutils import Vector, Matrix, Euler
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Environment"))
os.makedirs(OUT_DIR, exist_ok=True)

# Единая ретро-sci-fi палитра (имя материала = имя ассета Env* в Unity).
MAT_SPECS = {
    "EnvTreeBark": ((0.13, 0.11, 0.17), 0.00, 0.78, None, 1.0),
    "EnvTreeCanopyA": ((0.10, 0.43, 0.48), 0.05, 0.58, (0.08, 0.48, 0.56), 1.0),
    "EnvTreeCanopyB": ((0.32, 0.20, 0.58), 0.05, 0.58, (0.38, 0.18, 0.78), 1.0),
    "EnvTreeGlowA": ((0.45, 0.92, 1.00), 0.00, 0.45, (0.45, 1.45, 1.85), 1.0),
    "EnvTreeGlowB": ((0.72, 0.50, 1.00), 0.00, 0.45, (0.90, 0.48, 1.75), 1.0),
    "EnvCrystalCyan": ((0.22, 0.85, 1.00), 0.10, 0.35, (0.25, 1.05, 1.38), 1.0),
    "EnvCrystalViolet": ((0.62, 0.32, 1.00), 0.10, 0.38, (0.55, 0.25, 1.20), 1.0),
    "EnvCrystalMagenta": ((1.00, 0.34, 0.72), 0.10, 0.38, (1.10, 0.25, 0.70), 1.0),
    "EnvCrystalAmber": ((1.00, 0.68, 0.22), 0.10, 0.38, (1.10, 0.65, 0.20), 1.0),
    "EnvCrystalGlass": ((0.35, 0.90, 1.00), 0.05, 0.12, (0.30, 1.10, 1.45), 0.32),
    "EnvRockDark": ((0.15, 0.13, 0.21), 0.12, 0.72, None, 1.0),
    "EnvRockMid": ((0.27, 0.24, 0.34), 0.10, 0.74, None, 1.0),
    "EnvMetalRust": ((0.42, 0.24, 0.14), 0.35, 0.62, None, 1.0),
    "EnvMetalDark": ((0.10, 0.11, 0.14), 0.45, 0.46, None, 1.0),
    "EnvMetalSteel": ((0.42, 0.44, 0.47), 0.60, 0.34, None, 1.0),
    "EnvOrangeEnamel": ((0.86, 0.32, 0.08), 0.15, 0.38, None, 1.0),
    "EnvOrangeDark": ((0.55, 0.20, 0.06), 0.15, 0.44, None, 1.0),
    "EnvHazardYellow": ((0.80, 0.58, 0.18), 0.20, 0.42, None, 1.0),
    "EnvLampAmber": ((1.00, 0.62, 0.25), 0.00, 0.25, (2.20, 1.00, 0.25), 1.0),
    "EnvLampCyan": ((0.40, 0.92, 1.00), 0.00, 0.25, (0.45, 1.35, 1.80), 1.0),
    "EnvLampRed": ((1.00, 0.30, 0.20), 0.00, 0.28, (1.35, 0.28, 0.14), 1.0),
    "EnvPlasticBeige": ((0.55, 0.50, 0.38), 0.05, 0.42, None, 1.0),
    "EnvConcrete": ((0.40, 0.38, 0.36), 0.05, 0.72, None, 1.0),
    "EnvRubber": ((0.03, 0.03, 0.035), 0.00, 0.78, None, 1.0),
    "EnvScreenDark": ((0.02, 0.05, 0.06), 0.15, 0.22, None, 1.0),
}

def reset_scene():
    sc = rk.setup_scene()
    for name, (col, metallic, rough, emission, alpha) in MAT_SPECS.items():
        rk.make_mat(name, col, metallic, rough, emission, 1.0 if emission is not None else 1.0, alpha)
    return sc

def part(name, mat, parent, subsurf=0):
    p = rk.Part(name, mat, parent)
    if subsurf > 0: p.subsurf = int(subsurf)
    return p

def finish(parts):
    obs = []
    for p in parts:
        ob = p.finish()
        if ob is not None: obs.append(ob)
    return obs

def add_displace(ob, strength=0.025, size=0.18, seed=1, name="DisplaceDetail"):
    """Добавляет Blender Displace (Clouds) — фактурная кора/обточенный камень (применяется при экспорте FBX)."""
    if ob is None: return
    tex = bpy.data.textures.new(ob.name + "_DispTex", type='CLOUDS')
    tex.noise_scale = float(size); tex.noise_depth = 2
    mod = ob.modifiers.new(name, 'DISPLACE')
    mod.texture = tex; mod.strength = float(strength); mod.mid_level = 0.5; mod.texture_coords = 'GLOBAL'
    try: mod.texture_coords = 'LOCAL'
    except Exception: pass

def export_fbx(name):
    path = os.path.join(OUT_DIR, name + ".fbx")
    rk.export_fbx(path)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    verts = sum(len(o.data.vertices) for o in meshes)
    tris = sum(sum(max(0, len(p.vertices) - 2) for p in o.data.polygons) for o in meshes)
    print("LUNAR_ENV_MODEL", name, "meshes=", len(meshes), "verts=", verts, "tris=", tris, "size=", os.path.getsize(path))
    return path

def taper(p0, p1, r0, r1, steps=8, bulge=0.0, side=0.0):
    """Плавная кривая ствола/ветви с лёгким изгибом (точки для Part.tube)."""
    pts = []
    for i in range(steps + 1):
        t = i / float(steps)
        p = Vector(p0).lerp(Vector(p1), t)
        p.x += math.sin(t * math.pi) * side * 0.5
        p.z += math.sin(t * math.pi * 1.0) * side * 0.3
        pts.append(p)
    return pts

def radial_tube(part_, center, r, length, sides=10, bevel=0.01):
    part_.cyl(center, r, length, axis='Y', seg=sides, bevel=bevel, bseg=2)

# =====================================================================================
# 1) ALIEN TREE 01 — мощный изогнутый ствол с корнями-контрфорсами, ветвями и многослойной светящейся кроной
# =====================================================================================
def build_alien_tree_01():
    reset_scene(); root = rk.new_empty("AlienTree_01", None)
    trunk = part("Trunk", "EnvTreeBark", root); br_a = part("Branch_A", "EnvTreeBark", root); br_b = part("Branch_B", "EnvTreeBark", root); br_c = part("Branch_C", "EnvTreeBark", root)
    can_a = part("Canopy_A", "EnvTreeCanopyA", root); can_b = part("Canopy_B", "EnvTreeCanopyB", root)
    glow_a = part("Glow_A", "EnvTreeGlowA", root); glow_b = part("Glow_B", "EnvTreeGlowB", root)
    # Комель и корни-контрфорсы (плавные трубки с утолщением у основания).
    trunk.cyl((0.0, 0.22, 0.0), 0.62, 0.44, axis='Y', seg=24, bevel=0.08, bseg=3, radius2=0.46)
    for k in range(5):
        a = math.radians(14 + k * 72); ca, sa = math.cos(a), math.sin(a)
        pts = [(ca * 1.05, 0.04, sa * 1.05), (ca * 0.74, 0.10, sa * 0.74), (ca * 0.42, 0.34, sa * 0.42), (ca * 0.20, 0.72, sa * 0.20)]
        trunk.tube(pts, 0.14, sides=12, per_seg=8, caps=True, radius_fn=lambda t: 0.075 + 0.075 * (1.0 - t) ** 1.7)
        trunk.sphere((ca * 0.98, 0.07, sa * 0.98), 0.11, (1.1, 0.55, 1.1), seg=14, rings=8)
    # S-образный ствол с плавным сужением и лёгкими вздутиями.
    pts = [(0.0, 0.20, 0.0), (0.05, 0.95, 0.03), (0.20, 1.80, 0.10), (0.42, 2.65, 0.08), (0.44, 3.45, -0.08), (0.30, 4.15, -0.20), (0.16, 4.70, -0.26)]
    trunk.tube(pts, 0.42, sides=14, per_seg=10, caps=True, radius_fn=lambda t: (0.44 * (1.0 - t) + 0.13 * t) * (1.0 + 0.06 * math.sin(t * 17.0)))
    # Продольные волокнистые рёбра коры (эффект фактурной коры + Displace ниже).
    for k in range(5):
        ang = k * 1.2566 + 0.3
        rp = []
        for i in range(11):
            t = i / 10.0; y = 0.35 + t * 4.2
            rr = 0.42 * (1.0 - t * 0.72) * 0.92
            rp.append((math.cos(ang + t * 0.8) * rr + 0.08 * math.sin(t * 2.4) + t * 0.1, y, math.sin(ang + t * 0.8) * rr * 0.9 - t * 0.1))
        trunk.tube(rp, 0.045, sides=8, per_seg=6, caps=True, radius_fn=lambda t: 0.058 * (1.0 - t * 0.55))
    # Основные ветви с разветвлениями.
    br_a.tube([(0.34, 2.95, 0.02), (0.75, 3.28, 0.10), (1.15, 3.62, 0.20), (1.48, 3.90, 0.28)], 0.12, sides=10, per_seg=8, caps=True, radius_fn=lambda t: 0.125 * (1.0 - 0.72 * t))
    br_a.tube([(1.08, 3.54, 0.19), (1.32, 3.44, 0.42), (1.52, 3.54, 0.62)], 0.07, sides=8, per_seg=6, caps=True, radius_fn=lambda t: 0.075 * (1.0 - 0.7 * t))
    br_a.tube([(1.20, 3.66, 0.22), (1.42, 3.84, 0.0), (1.62, 4.04, -0.12)], 0.06, sides=8, per_seg=6, caps=True, radius_fn=lambda t: 0.065 * (1.0 - 0.72 * t))
    br_b.tube([(0.42, 3.30, -0.08), (0.05, 3.62, -0.28), (-0.36, 3.92, -0.46), (-0.70, 4.14, -0.52)], 0.11, sides=10, per_seg=8, caps=True, radius_fn=lambda t: 0.115 * (1.0 - 0.72 * t))
    br_b.tube([(-0.30, 3.86, -0.43), (-0.52, 3.66, -0.18), (-0.82, 3.58, -0.02)], 0.06, sides=8, per_seg=6, caps=True, radius_fn=lambda t: 0.062 * (1.0 - 0.7 * t))
    br_c.tube([(0.20, 4.25, -0.18), (0.26, 4.62, -0.08), (0.32, 4.98, 0.02)], 0.09, sides=10, per_seg=8, caps=True, radius_fn=lambda t: 0.095 * (1.0 - 0.68 * t))
    br_c.tube([(0.24, 4.58, -0.10), (-0.08, 4.80, -0.24), (-0.28, 4.96, -0.30)], 0.055, sides=8, per_seg=6, caps=True, radius_fn=lambda t: 0.06 * (1.0 - 0.7 * t))
    # Многослойная крона A: крупные мягкие подушковые лопасти (Subdivision Surface) + гребни-складки.
    lobes = [((0.18, 4.88, -0.20), 1.10, (1.25, 0.82, 1.12), (8, 12, -6)), ((0.68, 4.52, 0.10), 0.78, (1.05, 0.72, 0.92), (12, 28, 8)),
             ((-0.22, 4.60, -0.36), 0.72, (1.02, 0.68, 0.90), (-8, 14, 12)), ((0.10, 5.24, -0.12), 0.62, (1.00, 0.60, 0.92), (4, 40, -6)),
             ((0.34, 4.18, -0.24), 0.55, (1.0, 0.58, 0.95), (6, -8, 4)), ((1.34, 4.02, 0.24), 0.62, (1.05, 0.64, 0.95), (10, -18, 14))]
    for (c, r, sc, rot) in lobes: can_a.sphere(c, r, sc, seg=24, rings=14, rot=rot)
    can_a.subsurf = 1
    # Второй ярус (тёмно-фиолетовые): боковые и нижние кроны.
    lobes_b = [((1.46, 3.86, 0.32), 0.56, (1.05, 0.62, 0.92), (10, -20, 18)), ((1.18, 3.56, -0.18), 0.46, (1.0, 0.62, 0.9), (20, 12, -10)),
               ((-0.68, 4.08, -0.48), 0.52, (1.02, 0.64, 0.92), (-12, 26, 10)), ((-0.44, 3.74, 0.06), 0.42, (1.0, 0.58, 0.9), (8, -12, 6)),
               ((0.36, 5.04, 0.04), 0.44, (1.0, 0.58, 0.90), (0, 50, -8))]
    for (c, r, sc, rot) in lobes_b: can_b.sphere(c, r, sc, seg=20, rings=12, rot=rot)
    can_b.subsurf = 1
    # Светящиеся споровые капсулы/фонарики под кронами и на стволе (Emission).
    pods_a = [(0.92, 4.72, 0.42, 0.15, 0.27), (-0.38, 4.62, 0.28, 0.14, 0.24), (0.34, 5.16, 0.36, 0.12, 0.21), (1.02, 4.08, 0.46, 0.12, 0.20), (-0.08, 4.24, 0.34, 0.11, 0.18)]
    for (x, y, z, r, h) in pods_a:
        glow_a.sphere((x, y, z), r, (1.0, h / r, 1.0), seg=16, rings=10)
        glow_a.cyl((x, y + h * 0.9, z), 0.028, 0.16, axis='Y', seg=10, bevel=0.008, bseg=2)
    pods_b = [(1.58, 3.92, 0.54, 0.12, 0.20), (-0.92, 4.14, -0.54, 0.12, 0.19), (1.34, 3.52, -0.36, 0.10, 0.16), (-0.54, 3.72, 0.14, 0.10, 0.16), (0.28, 2.24, 0.36, 0.09, 0.20)]
    for (x, y, z, r, h) in pods_b:
        glow_b.sphere((x, y, z), r, (1.0, h / r, 1.0), seg=16, rings=10)
        glow_b.cyl((x, y + h * 0.9, z), 0.022, 0.14, axis='Y', seg=10, bevel=0.006, bseg=2)
    # Светящиеся прожилки-полосы на стволе.
    for y in (1.55, 2.25, 2.92):
        glow_b.box((0.16 + (y - 2.0) * 0.11, y, 0.34), (0.075, 0.34, 0.035), rot=(0, 0, -8), bevel=0.015, seg=2)
    obs = finish([trunk, br_a, br_b, br_c, can_a, can_b, glow_a, glow_b])
    for ob in obs:
        if ob.name in ("Trunk", "Branch_A", "Branch_B", "Branch_C"): add_displace(ob, 0.018, 0.14, name="BarkDisplace")
    export_fbx("AlienTree_01")

# =====================================================================================
# 2) ALIEN TREE 02 — скрученный ствол, зонтичные многослойные кроны, свисающие светящиеся почки
# =====================================================================================
def build_alien_tree_02():
    reset_scene(); root = rk.new_empty("AlienTree_02", None)
    trunk = part("Trunk", "EnvTreeBark", root); br_a = part("Branch_A", "EnvTreeBark", root); br_b = part("Branch_B", "EnvTreeBark", root); br_c = part("Branch_C", "EnvTreeBark", root)
    can_a = part("Canopy_A", "EnvTreeCanopyA", root); can_b = part("Canopy_B", "EnvTreeCanopyB", root)
    glow_a = part("Glow_A", "EnvTreeGlowA", root); glow_b = part("Glow_B", "EnvTreeGlowB", root)
    trunk.cyl((0.0, 0.20, 0.0), 0.58, 0.40, axis='Y', seg=24, bevel=0.075, bseg=3, radius2=0.44)
    for k in range(4):
        a = math.radians(40 + k * 90); ca, sa = math.cos(a), math.sin(a)
        trunk.tube([(ca * 0.98, 0.04, sa * 0.98), (ca * 0.66, 0.10, sa * 0.66), (ca * 0.36, 0.36, sa * 0.36), (ca * 0.16, 0.70, sa * 0.16)], 0.13, sides=12, per_seg=8, caps=True, radius_fn=lambda t: 0.07 + 0.07 * (1.0 - t) ** 1.7)
        trunk.sphere((ca * 0.90, 0.065, sa * 0.90), 0.10, (1.1, 0.55, 1.1), seg=14, rings=8)
    pts = [(0.0, 0.18, 0.0), (-0.20, 0.88, 0.10), (-0.46, 1.62, 0.08), (-0.42, 2.38, -0.10), (-0.12, 3.08, -0.22), (0.12, 3.68, -0.16), (0.20, 4.10, -0.10)]
    trunk.tube(pts, 0.40, sides=14, per_seg=10, caps=True, radius_fn=lambda t: (0.42 * (1.0 - t) + 0.12 * t) * (1.0 + 0.07 * math.sin(t * 19.0)))
    for k in range(5):
        ang = k * 1.2566 + 1.1; rp = []
        for i in range(11):
            t = i / 10.0; y = 0.32 + t * 3.65; rr = 0.40 * (1.0 - t * 0.72) * 0.92
            rp.append((math.cos(ang + t * 1.15) * rr - 0.10 * t * 1.6 + 0.06 * math.sin(t * 2.0), y, math.sin(ang + t * 1.15) * rr * 0.9 - 0.08 * t))
        trunk.tube(rp, 0.042, sides=8, per_seg=6, caps=True, radius_fn=lambda t: 0.055 * (1.0 - t * 0.55))
    br_a.tube([(-0.10, 2.86, -0.20), (0.38, 3.22, -0.28), (0.86, 3.48, -0.34), (1.18, 3.62, -0.30)], 0.115, sides=10, per_seg=8, caps=True, radius_fn=lambda t: 0.12 * (1.0 - 0.72 * t))
    br_a.tube([(0.82, 3.46, -0.34), (0.98, 3.24, -0.10), (1.22, 3.16, 0.08)], 0.06, sides=8, per_seg=6, caps=True, radius_fn=lambda t: 0.065 * (1.0 - 0.72 * t))
    br_b.tube([(-0.32, 2.92, -0.06), (-0.72, 3.32, 0.02), (-1.02, 3.58, 0.08), (-1.24, 3.74, 0.10)], 0.11, sides=10, per_seg=8, caps=True, radius_fn=lambda t: 0.115 * (1.0 - 0.72 * t))
    br_b.tube([(-0.98, 3.55, 0.08), (-1.12, 3.26, -0.18), (-1.32, 3.12, -0.30)], 0.055, sides=8, per_seg=6, caps=True, radius_fn=lambda t: 0.06 * (1.0 - 0.72 * t))
    br_c.tube([(0.12, 3.72, -0.16), (0.12, 4.10, -0.10), (0.16, 4.42, 0.0)], 0.085, sides=10, per_seg=8, caps=True, radius_fn=lambda t: 0.09 * (1.0 - 0.68 * t))
    # Зонтичные многослойные кроны (плоские мягкие линзы с подвернутым краем).
    caps_a = [((0.16, 4.36, -0.10), 1.42, (1.08, 0.34, 1.0), (0, 12, 0)), ((0.82, 3.98, -0.24), 0.82, (1.06, 0.34, 0.96), (8, 28, 6)),
              ((-0.56, 4.04, 0.02), 0.80, (1.05, 0.32, 0.95), (-6, 8, -8)), ((0.34, 4.64, -0.04), 0.60, (1.02, 0.30, 0.94), (0, 35, 0))]
    for (c, r, sc, rot) in caps_a:
        can_a.sphere(c, r, sc, seg=28, rings=14, rot=rot)
        can_a.torus((c[0], c[1] - r * sc[1] * 0.45, c[2]), r * 0.82, r * 0.09, axis='Y', major=36, minor=10, scale=(1.0, 1.0, 1.0), rot=rot)
    can_a.subsurf = 1
    caps_b = [((1.04, 3.14, -0.38), 0.52, (1.0, 0.42, 0.95), (12, 22, 8)), ((-0.98, 3.34, 0.10), 0.48, (1.0, 0.40, 0.95), (-10, 36, -6)),
              ((1.36, 3.28, 0.04), 0.42, (1.0, 0.38, 0.95), (8, -12, 12)), ((-1.22, 3.16, -0.26), 0.40, (1.0, 0.38, 0.94), (-8, 18, -10)),
              ((0.10, 3.92, 0.42), 0.36, (1.0, 0.36, 0.92), (4, 50, 0))]
    for (c, r, sc, rot) in caps_b:
        can_b.sphere(c, r, sc, seg=22, rings=12, rot=rot)
        can_b.torus((c[0], c[1] - r * sc[1] * 0.45, c[2]), r * 0.82, r * 0.08, axis='Y', major=28, minor=8, rot=rot)
    can_b.subsurf = 1
    for (x, y, z, r, h) in [(0.54, 3.88, 0.52, 0.13, 0.25), (-0.36, 3.82, 0.58, 0.12, 0.23), (0.44, 3.96, -0.92, 0.12, 0.24), (1.10, 3.86, -0.18, 0.10, 0.20), (-0.86, 3.82, -0.14, 0.10, 0.20)]:
        glow_a.sphere((x, y, z), r, (1.0, h / r, 1.0), seg=16, rings=10); glow_a.cyl((x, y + h * 0.9, z), 0.026, 0.15, axis='Y', seg=10, bevel=0.007, bseg=2)
    for (x, y, z, r, h) in [(1.24, 3.04, -0.58, 0.11, 0.18), (-1.20, 3.24, 0.14, 0.11, 0.18), (1.46, 3.20, 0.02, 0.09, 0.15), (-1.36, 3.06, -0.34, 0.09, 0.15), (-0.48, 1.92, -0.20, 0.085, 0.19)]:
        glow_b.sphere((x, y, z), r, (1.0, h / r, 1.0), seg=16, rings=10); glow_b.cyl((x, y + h * 0.9, z), 0.022, 0.13, axis='Y', seg=10, bevel=0.006, bseg=2)
    for y in (1.35, 2.05, 2.72):
        glow_b.box((-0.36 + (y - 2.0) * -0.20, y, 0.10 + (y - 2.0) * 0.02), (0.07, 0.32, 0.035), rot=(0, 0, 10), bevel=0.014, seg=2)
    obs = finish([trunk, br_a, br_b, br_c, can_a, can_b, glow_a, glow_b])
    for ob in obs:
        if ob.name in ("Trunk", "Branch_A", "Branch_B", "Branch_C"): add_displace(ob, 0.018, 0.14, name="BarkDisplace")
    export_fbx("AlienTree_02")

# =====================================================================================
# 3) ALIEN SPORE BUSH 01 — споровый куст: изогнутые стебли-ризомы, слоистые шляпки-грибы, светящиеся споры
# =====================================================================================
def build_alien_bush_01():
    reset_scene(); root = rk.new_empty("AlienBush_01", None)
    stem = part("Stem", "EnvTreeBark", root); cap_a = part("Cap_A", "EnvTreeCanopyA", root); cap_b = part("Cap_B", "EnvTreeCanopyB", root)
    sp_a = part("Spore_Glow_A", "EnvTreeGlowA", root); sp_b = part("Spore_Glow_B", "EnvTreeGlowB", root); tendrils = part("Tendrils", "EnvTreeBark", root)
    # Корневище и несколько изогнутых стеблей разной высоты.
    stem.sphere((0.0, 0.12, 0.0), 0.36, (1.25, 0.42, 1.05), seg=20, rings=10)
    stalks = [((0.0, 0.14, 0.0), (0.05, 0.72, 0.04), (0.12, 1.30, 0.02), 0.12, 0.055),
              ((-0.12, 0.12, 0.08), (-0.46, 0.62, 0.22), (-0.72, 1.02, 0.30), 0.095, 0.045),
              ((0.16, 0.12, -0.06), (0.52, 0.58, -0.18), (0.74, 0.92, -0.26), 0.09, 0.042),
              ((0.02, 0.12, 0.16), (0.16, 0.46, 0.48), (0.24, 0.72, 0.70), 0.07, 0.032),
              ((-0.06, 0.12, -0.14), (-0.14, 0.44, -0.48), (-0.18, 0.68, -0.66), 0.065, 0.03)]
    for (p0, p1, p2, r0, r1) in stalks:
        stem.tube([p0, p1, p2], r0, sides=10, per_seg=8, caps=True, radius_fn=lambda t, r0=r0, r1=r1: r0 * (1 - t) + r1 * t + 0.015 * math.sin(t * math.pi))
    # Шляпки-грибы: мягкие купола с пластинчатым краем (Subdivision Surface) и нижними юбочками.
    caps_a_data = [((0.12, 1.31, 0.02), 0.40, (1.0, 0.44, 1.0)), ((-0.72, 1.03, 0.30), 0.31, (1.0, 0.42, 0.96)), ((0.72, 0.93, -0.26), 0.28, (1.0, 0.42, 0.96))]
    for (c, r, sc) in caps_a_data:
        cap_a.sphere(c, r, sc, seg=24, rings=12)
        cap_a.torus((c[0], c[1] - r * sc[1] * 0.50, c[2]), r * 0.88, r * 0.075, axis='Y', major=32, minor=10)
        for k in range(6):
            a = k * math.pi / 3.0
            cap_a.box((c[0] + math.cos(a) * r * 0.42, c[1] - r * sc[1] * 0.62, c[2] + math.sin(a) * r * 0.42), (r * 0.30, 0.018, r * 0.05), rot=(0, -math.degrees(a), 0), bevel=0.008, seg=2)
    cap_a.subsurf = 1
    caps_b_data = [((0.24, 0.73, 0.70), 0.22, (1.0, 0.44, 0.96)), ((-0.18, 0.69, -0.66), 0.20, (1.0, 0.42, 0.96))]
    for (c, r, sc) in caps_b_data:
        cap_b.sphere(c, r, sc, seg=22, rings=12)
        cap_b.torus((c[0], c[1] - r * sc[1] * 0.50, c[2]), r * 0.88, r * 0.075, axis='Y', major=28, minor=9)
    cap_b.subsurf = 1
    # Светящиеся споры на тонких ножках и «пыльца» вокруг шляпок.
    spores_a = [(0.42, 1.18, 0.34), (-0.28, 1.23, 0.30), (0.44, 0.96, -0.34), (-0.62, 0.86, 0.52), (0.82, 0.88, -0.06), (-0.04, 1.42, -0.10)]
    for (x, y, z) in spores_a:
        sp_a.cyl((x, y - 0.10, z), 0.014, 0.22, axis='Y', seg=8, bevel=0.004, bseg=2)
        sp_a.sphere((x, y + 0.03, z), 0.055, (0.9, 1.25, 0.9), seg=14, rings=8)
    spores_b = [(0.32, 0.74, 0.86), (-0.26, 0.70, -0.82), (0.04, 0.56, 0.30), (-0.48, 0.52, -0.30), (0.62, 0.56, 0.18), (-0.78, 0.52, 0.10)]
    for (x, y, z) in spores_b:
        sp_b.cyl((x, y - 0.08, z), 0.012, 0.18, axis='Y', seg=8, bevel=0.003, bseg=2)
        sp_b.sphere((x, y + 0.03, z), 0.045, (0.9, 1.2, 0.9), seg=12, rings=8)
    # Свисающие усики-щупальца под шляпками (доп. детализация куста).
    for k in range(7):
        a = k * 0.8976 + 0.3; rad = 0.22 + 0.07 * (k % 3); px, pz = math.cos(a) * rad, math.sin(a) * rad
        tendrils.tube([(px, 1.12 - 0.02 * (k % 2), pz), (px * 1.15, 0.98, pz * 1.15), (px * 0.95, 0.84, pz * 0.95), (px * 1.10, 0.72, pz * 1.10)], 0.026, sides=8, per_seg=7, caps=True, radius_fn=lambda t: 0.028 - 0.016 * t)
    obs = finish([stem, cap_a, cap_b, sp_a, sp_b, tendrils])
    add_displace(obs[0], 0.014, 0.10, name="BarkDisplace")
    export_fbx("AlienBush_01")

# =====================================================================================
# 4) CRYSTAL VEIN CLUSTER — каменное основание, гранёные кристаллы с полупрозрачной оболочкой и осколки Shard_0..3
# =====================================================================================
def crystal_prism(part_, length, radius, tip_frac=0.30, seg=6, rot=(0.0, 0.0, 0.0)):
    """Гранёная призма-кристалл вдоль локальной Y (центр в нуле): ровные грани, скос-острие, лёгкая фаска."""
    y0 = -length * 0.5; y1 = length * 0.5; ys = y1 - length * tip_frac
    profile = [(0.0, y0), (radius * 0.86, y0 + 0.02), (radius, y0 + length * 0.08), (radius * 1.02, ys), (radius * 0.62, ys + length * tip_frac * 0.55), (0.0, y1)]
    part_.lathe(profile, center=(0.0, 0.0, 0.0), axis='Y', seg=seg, rot=rot, cap=True)

def build_crystal_vein_cluster():
    reset_scene(); root = rk.new_empty("CrystalVein_Cluster", None)
    rock = part("RockBase", "EnvRockDark", root); strata = part("RockStrata", "EnvRockMid", root)
    # Органическое основание: обточенные ветром валуны (Subdivision Surface + Displace), без угловатых многогранников.
    boulders = [((0.0, 0.24, 0.0), 0.86, (1.42, 0.62, 1.28), (0, 12, 0)), ((0.86, 0.24, 0.36), 0.55, (1.28, 0.72, 1.15), (6, 30, 4)),
                ((-0.82, 0.22, -0.30), 0.58, (1.35, 0.68, 1.18), (-5, 18, -6)), ((0.10, 0.21, -0.86), 0.52, (1.28, 0.68, 1.10), (8, 48, 3)),
                ((-0.36, 0.20, 0.82), 0.48, (1.22, 0.66, 1.10), (3, 64, 8)), ((1.10, 0.16, -0.42), 0.34, (1.2, 0.75, 1.1), (4, 20, 0)),
                ((-1.05, 0.15, 0.50), 0.31, (1.2, 0.72, 1.05), (-4, 52, 0)), ((0.44, 0.13, 1.00), 0.27, (1.2, 0.7, 1.1), (6, -20, 0))]
    for (c, r, sc, rot) in boulders: rock.sphere(c, r, sc, seg=22, rings=12, rot=rot)
    rock.subsurf = 1
    # Слоистые каменные плиты и мелкая галька вокруг (EnvRockMid).
    for (c, r, sc, rot) in [((0.02, 0.55, 0.08), 0.55, (1.45, 0.16, 1.25), (0, 8, 2)), ((0.15, 0.80, -0.05), 0.42, (1.35, 0.14, 1.18), (0, 24, -4)), ((-0.08, 0.28, 0.15), 0.40, (1.35, 0.12, 1.25), (0, -12, 3))]:
        strata.sphere(c, r, sc, seg=20, rings=10, rot=rot)
    strata.subsurf = 1
    for k in range(14):
        a = k * 2.399 + 0.4; rad = 1.05 + 0.35 * ((k * 7) % 5) / 5.0
        strata.sphere((math.cos(a) * rad, 0.07, math.sin(a) * rad), 0.10 + 0.05 * (k % 3), (1.3, 0.75, 1.1), seg=12, rings=8, rot=(0, k * 37, 0))
    # Центральный кристалл (Core) — собственное начало в центре для откола/фейда.
    core = part("Core", "EnvCrystalCyan", root)
    crystal_prism(core, 4.0, 0.46, tip_frac=0.22, seg=6)
    crystal_prism(core, 2.25, 0.24, tip_frac=0.30, seg=6, rot=(0.0, 0.0, 14.0))
    crystal_prism(core, 1.75, 0.20, tip_frac=0.32, seg=6, rot=(8.0, 0.0, -18.0))
    core_ob = core.finish()
    core_ob.location = Vector((0.0, 2.35, 0.0))
    # Полупрозрачная светящаяся оболочка-грань (чуть крупнее) — дочерняя к Core, чтобы двигаться вместе с ним.
    shell = part("CoreShell", "EnvCrystalGlass", core_ob)
    crystal_prism(shell, 4.08, 0.49, tip_frac=0.22, seg=6)
    crystal_prism(shell, 2.32, 0.265, tip_frac=0.30, seg=6, rot=(0.0, 0.0, 14.0))
    shell_ob = shell.finish()
    # Гранёные сколы-трещины внутри (тёмные прожилки у основания) — отдельная дочерняя деталь.
    cracks = part("CoreFractures", "EnvRockMid", core_ob)
    for k in range(5):
        a = k * 1.2566 + 0.5; rr = 0.36
        cracks.box((math.cos(a) * rr, -0.65 + k * 0.30, math.sin(a) * rr), (0.05, 0.42, 0.035), rot=(8.0 * math.sin(a), -math.degrees(a), 6.0), bevel=0.012, seg=2)
    cracks.finish()
    # Дочерние осколки: собственное начало в центре (для откола Rigidbody/BoxCollider), основания утоплены в породу.
    shards = [("Shard_0", 2.25, 0.29, (10, 20, 16), (0.96, 1.92, 0.36)), ("Shard_1", 1.95, 0.25, (-12, 80, -18), (-0.92, 1.85, 0.78)),
              ("Shard_2", 1.65, 0.22, (14, 140, 14), (-0.58, 1.78, -0.96)), ("Shard_3", 1.15, 0.18, (-16, 240, -12), (0.84, 1.72, -0.86))]
    for (nm, h, r, rot, loc) in shards:
        sh = part(nm, "EnvCrystalCyan", root); crystal_prism(sh, h, r, tip_frac=0.34, seg=6, rot=rot)
        ob = sh.finish(); ob.location = Vector((-loc[0], loc[1] + 0.45 * h * 0.4, loc[2]))
        # Полупрозрачная грань-оболочка вокруг осколка.
        sh_shell = part(nm + "Shell", "EnvCrystalGlass", ob); crystal_prism(sh_shell, h * 1.04, r * 1.07, tip_frac=0.34, seg=6, rot=rot); sh_shell.finish()
    obs = finish([rock, strata])
    add_displace(obs[0], 0.055, 0.28, name="RockDisplace")
    export_fbx("CrystalVein_Cluster")

# =====================================================================================
# 5) ROAD BEACON — ретро-индустриальный маячок 80-х: литой бак, рёбра, решётки, кабели, фонарь в клетке
# =====================================================================================
def build_road_beacon():
    reset_scene(); root = rk.new_empty("RoadBeacon", None)
    base = part("Base", "EnvConcrete", root); tripod = part("Tripod", "EnvMetalSteel", root); foot = part("FootPads", "EnvMetalDark", root)
    haz = part("Hazard", "EnvHazardYellow", root); body = part("Body", "EnvOrangeEnamel", root); trim = part("BodyTrim", "EnvMetalDark", root)
    panel = part("Panel", "EnvPlasticBeige", root); gauge = part("Gauge", "EnvScreenDark", root)
    lamp = part("Lamp", "EnvLampAmber", root); cage = part("LampCage", "EnvMetalDark", root); antenna = part("Antenna", "EnvMetalSteel", root); tip = part("AntennaTip", "EnvLampRed", root)
    handle = part("Handle", "EnvMetalDark", root); cable = part("Cable", "EnvRubber", root); grille = part("Grille", "EnvMetalDark", root); bolts = part("Bolts", "EnvMetalSteel", root)
    # Бетонная подушка с фаской и металлическим воротником.
    base.cyl((0.0, 0.075, 0.0), 0.56, 0.15, axis='Y', seg=24, bevel=0.035, bseg=3, radius2=0.52)
    base.cyl((0.0, 0.155, 0.0), 0.38, 0.05, axis='Y', seg=24, bevel=0.018, bseg=2, radius2=0.34)
    for k in range(6):
        a = k * math.pi / 3.0; bolts.cyl((math.cos(a) * 0.43, 0.165, math.sin(a) * 0.43), 0.032, 0.035, axis='Y', seg=6, bevel=0.008, bseg=2)
    # Тренога: три ноги с шарнирами, раскосы, башмаки, стяжной хомут.
    for k in range(3):
        a = math.radians(90 + k * 120); ca, sa = math.cos(a), math.sin(a)
        fx, fz = ca * 0.68, sa * 0.68; tx, tz = ca * 0.18, sa * 0.18
        tripod.tube([(fx, 0.10, fz), (tx, 1.06, tz)], 0.055, sides=12, per_seg=4, caps=True, radius_fn=lambda t: 0.058 - 0.012 * t)
        foot.cyl((fx, 0.075, fz), 0.115, 0.075, axis='Y', seg=18, bevel=0.02, bseg=2)
        bolts.sphere((fx, 0.13, fz), 0.06, (1.1, 0.65, 1.1), seg=16, rings=10)
        tripod.torus((tx, 0.70, tz), 0.070, 0.022, axis='Y', major=20, minor=8)
        # Раскос к соседней ноге.
        a2 = math.radians(90 + ((k + 1) % 3) * 120); x2, z2 = math.cos(a2) * 0.44, math.sin(a2) * 0.44
        tripod.tube([(ca * 0.44, 0.52, sa * 0.44), (x2, 0.52, z2)], 0.024, sides=8, per_seg=4, caps=True)
    trim.cyl((0.0, 1.06, 0.0), 0.25, 0.12, axis='Y', seg=24, bevel=0.025, bseg=3)
    trim.cyl((0.0, 1.13, 0.0), 0.31, 0.05, axis='Y', seg=24, bevel=0.016, bseg=2)
    # Оранжевый бак (тело вращения с мягкими фасками) и жёлтый пояс.
    body.cyl((0.0, 1.52, 0.0), 0.35, 0.68, axis='Y', seg=28, bevel=0.04, bseg=3, radius2=0.325)
    body.cyl((0.0, 1.88, 0.0), 0.325, 0.07, axis='Y', seg=28, bevel=0.022, bseg=2, radius2=0.25)
    haz.cyl((0.0, 1.24, 0.0), 0.366, 0.11, axis='Y', seg=28, bevel=0.014, bseg=2, radius2=0.36)
    for y in (1.17, 1.31): haz.torus((0.0, y, 0.0), 0.366, 0.012, axis='Y', major=36, minor=8)
    # Верхний бурт, шейка, рёбра охлаждения, ручка-скоба.
    trim.cyl((0.0, 2.02, 0.0), 0.29, 0.085, axis='Y', seg=24, bevel=0.022, bseg=2, radius2=0.24)
    trim.cyl((0.0, 2.12, 0.0), 0.24, 0.105, axis='Y', seg=24, bevel=0.02, bseg=2, radius2=0.18)
    for k in range(8):
        a = k * math.pi / 4.0; trim.box((math.cos(a) * 0.33, 1.68, math.sin(a) * 0.33), (0.035, 0.34, 0.06), rot=(0, -math.degrees(a), 0), bevel=0.012, seg=2)
    handle.tube([(-0.33, 1.80, 0.0), (-0.34, 1.96, 0.0), (-0.22, 2.02, 0.0), (0.22, 2.02, 0.0), (0.34, 1.96, 0.0), (0.33, 1.80, 0.0)], 0.032, sides=12, per_seg=8, caps=True)
    handle.torus((0.0, 1.94, 0.0), 0.30, 0.042, axis='X', major=28, minor=10, scale=(0.15, 1.0, 1.0))
    # Передняя панель -Z: бежевая вставка с фаской, тёмный экран, шкала, кнопки и решётка.
    trim.box((0.0, 1.57, -0.355), (0.33, 0.38, 0.035), bevel=0.018, seg=3)
    panel.box((0.0, 1.57, -0.372), (0.28, 0.33, 0.030), bevel=0.018, seg=3)
    gauge.box((0.0, 1.63, -0.389), (0.175, 0.105, 0.014), bevel=0.012, seg=2)
    gauge.box((0.0, 1.46, -0.389), (0.128, 0.034, 0.014), bevel=0.010, seg=2)
    grille.box((-0.085, 1.52, -0.390), (0.04, 0.11, 0.012), bevel=0.006, seg=2)
    grille.box((0.085, 1.52, -0.390), (0.04, 0.11, 0.012), bevel=0.006, seg=2)
    panel.cyl((0.0, 1.76, -0.372), 0.035, 0.02, axis='Z', seg=16, bevel=0.006, bseg=2)
    bolts.cyl((0.0, 1.76, -0.385), 0.022, 0.014, axis='Z', seg=12, bevel=0.004, bseg=2)
    # Фонарь: многослойная линза + светящееся ядро, массивная защитная клетка и кольцо.
    lamp.cyl((0.0, 2.38, 0.0), 0.205, 0.30, axis='Y', seg=24, bevel=0.04, bseg=3, radius2=0.18)
    lamp.sphere((0.0, 2.44, 0.0), 0.205, (1.0, 0.85, 1.0), seg=24, rings=12)
    lamp.cyl((0.0, 2.59, 0.0), 0.17, 0.10, axis='Y', seg=24, bevel=0.03, bseg=2, radius2=0.10)
    cage.torus((0.0, 2.38, 0.0), 0.215, 0.016, axis='Y', major=28, minor=8)
    cage.torus((0.0, 2.54, 0.0), 0.19, 0.014, axis='Y', major=24, minor=8)
    for k in range(6):
        a = k * math.pi / 3.0; cage.tube([(math.cos(a) * 0.225, 2.22, math.sin(a) * 0.225), (math.cos(a) * 0.225, 2.48, math.sin(a) * 0.225), (math.cos(a) * 0.16, 2.69, math.sin(a) * 0.16)], 0.016, sides=8, per_seg=4, caps=True)
    cage.cyl((0.0, 2.70, 0.0), 0.12, 0.045, axis='Y', seg=24, bevel=0.018, bseg=2, radius2=0.07)
    # Антенна, противовес, кабели и разъёмы.
    antenna.tube([(0.16, 2.05, 0.12), (0.22, 2.55, 0.16), (0.30, 3.16, 0.20)], 0.024, sides=10, per_seg=8, caps=True, radius_fn=lambda t: 0.026 - 0.014 * t)
    antenna.tube([(-0.16, 2.05, -0.10), (-0.26, 2.45, -0.14), (-0.36, 2.86, -0.18)], 0.020, sides=10, per_seg=8, caps=True, radius_fn=lambda t: 0.022 - 0.012 * t)
    trim.cyl((0.16, 2.06, 0.12), 0.048, 0.08, axis='Y', seg=16, bevel=0.012, bseg=2)
    trim.cyl((-0.16, 2.06, -0.10), 0.042, 0.07, axis='Y', seg=16, bevel=0.01, bseg=2)
    tip.sphere((0.30, 3.20, 0.20), 0.06, (1.0, 0.9, 1.0), seg=16, rings=10)
    # Изогнутые кабели от панели к баку/фонарю и хомуты.
    cable.tube([(0.0, 1.38, -0.39), (0.20, 1.34, -0.40), (0.32, 1.42, -0.30), (0.33, 1.62, -0.10)], 0.018, sides=10, per_seg=10, caps=True)
    cable.tube([(-0.12, 1.36, -0.39), (-0.27, 1.30, -0.37), (-0.36, 1.44, -0.24), (-0.34, 1.72, -0.08)], 0.015, sides=10, per_seg=10, caps=True)
    cable.tube([(0.18, 1.15, 0.08), (0.24, 1.02, 0.14), (0.29, 1.04, 0.22)], 0.02, sides=10, per_seg=8, caps=True)
    for (x, y, z) in [(0.21, 1.34, -0.39), (-0.25, 1.30, -0.36)]: bolts.sphere((x, y, z), 0.03, (1.2, 0.8, 1.0), seg=12, rings=8)
    obs = finish([base, tripod, foot, haz, body, trim, panel, gauge, lamp, cage, antenna, tip, handle, cable, grille, bolts])
    export_fbx("RoadBeacon")

# =====================================================================================
# 6) POST TERMINAL — ретро-почтомат 80-х: литой корпус, экран, щель с губкой, кнопки, вентиляция, кабели, антенна
# =====================================================================================
def build_post_terminal():
    reset_scene(); root = rk.new_empty("PostTerminal", None)
    base = part("Base", "EnvMetalDark", root); bolts = part("Bolts", "EnvMetalSteel", root); pedestal = part("Pedestal", "EnvMetalSteel", root)
    body = part("Body", "EnvOrangeEnamel", root); trim = part("BodyTrim", "EnvMetalDark", root); roof = part("Roof", "EnvMetalDark", root)
    panel = part("FrontPanel", "EnvPlasticBeige", root); disp = part("Display", "EnvLampCyan", root); lines = part("DisplayLines", "EnvScreenDark", root)
    slot = part("Slot", "EnvMetalDark", root); led = part("SlotLed", "EnvLampAmber", root); stamp = part("Stamp", "EnvConcrete", root)
    buttons = part("Buttons", "EnvHazardYellow", root); antenna = part("Antenna", "EnvMetalSteel", root); tip = part("AntennaTip", "EnvLampCyan", root)
    vent = part("SideVent", "EnvMetalDark", root); cable = part("Cable", "EnvRubber", root); glass = part("DisplayGlass", "EnvScreenDark", root)
    # Основание со скруглённой плитой и болтами.
    base.box((0.0, 0.14, 0.0), (1.06, 0.28, 1.06), bevel=0.06, seg=4)
    base.box((0.0, 0.30, 0.0), (0.86, 0.07, 0.86), bevel=0.04, seg=3)
    for sx in (-1, 1):
        for sz in (-1, 1):
            bolts.cyl((sx * 0.41, 0.30, sz * 0.41), 0.055, 0.05, axis='Y', seg=16, bevel=0.012, bseg=2)
            bolts.sphere((sx * 0.41, 0.335, sz * 0.41), 0.028, (1, 0.6, 1), seg=12, rings=8)
    # Тумба с мягкими фасками, поясок и передняя служебная дверца.
    pedestal.box((0.0, 0.60, 0.0), (0.66, 0.64, 0.60), bevel=0.045, seg=4)
    trim.box((0.0, 0.94, 0.0), (0.76, 0.075, 0.68), bevel=0.026, seg=3)
    pedestal.box((0.0, 0.62, 0.292), (0.50, 0.44, 0.035), bevel=0.022, seg=3)
    for sy in (0.50, 0.74): bolts.box((0.0, sy, 0.316), (0.11, 0.022, 0.018), bevel=0.008, seg=2)
    bolts.cyl((0.19, 0.62, 0.318), 0.028, 0.03, axis='Z', seg=12, bevel=0.006, bseg=2)
    bolts.cyl((0.19, 0.62, 0.345), 0.014, 0.03, axis='Z', seg=10, bevel=0.004, bseg=2)
    # Оранжевый литой корпус с объёмными фасками и угловыми накладками.
    body.box((0.0, 1.30, 0.0), (0.78, 0.72, 0.68), bevel=0.085, seg=5)
    for sx in (-1, 1):
        for sz in (-1, 1):
            trim.box((sx * 0.372, 1.30, sz * 0.322), (0.055, 0.64, 0.055), bevel=0.02, seg=3)
            bolts.cyl((sx * 0.372, 1.58, sz * 0.350), 0.022, 0.025, axis='Y', seg=12, bevel=0.006, bseg=2)
    # Крыша с козырьком, рёбрами и дождевым сливом.
    roof.box((0.0, 1.715, 0.0), (0.94, 0.12, 0.82), bevel=0.055, seg=4)
    roof.box((0.0, 1.80, 0.0), (0.74, 0.055, 0.64), bevel=0.025, seg=3)
    roof.box((-0.45, 1.68, 0.0), (0.11, 0.06, 0.74), bevel=0.028, seg=3)
    roof.box((-0.50, 1.64, 0.0), (0.04, 0.04, 0.78), bevel=0.015, seg=2)
    for sz in (-1, 1): roof.tube([(-0.46, 1.70, sz * 0.36), (-0.40, 1.60, sz * 0.39), (-0.34, 1.52, sz * 0.39)], 0.02, sides=10, per_seg=6, caps=True)
    # Передняя панель (лицом в -X): бежевая вставка со скруглением, экран под стеклом, строки, щель, кнопки.
    panel.box((-0.398, 1.30, 0.0), (0.042, 0.57, 0.55), bevel=0.022, seg=4)
    trim.box((-0.420, 1.46, 0.0), (0.034, 0.255, 0.46), bevel=0.018, seg=3)
    disp.box((-0.436, 1.46, 0.0), (0.018, 0.19, 0.38), bevel=0.010, seg=3)
    lines.box((-0.446, 1.515, -0.055), (0.006, 0.020, 0.20), bevel=0.004, seg=2)
    lines.box((-0.446, 1.458, 0.02), (0.006, 0.020, 0.24), bevel=0.004, seg=2)
    lines.box((-0.446, 1.402, -0.03), (0.006, 0.020, 0.16), bevel=0.004, seg=2)
    glass.box((-0.448, 1.46, 0.0), (0.006, 0.20, 0.39), bevel=0.010, seg=2)
    # Щель для писем с объёмной губкой, козырьком и янтарным индикатором.
    slot.box((-0.420, 1.145, 0.0), (0.058, 0.10, 0.39), bevel=0.022, seg=3)
    slot.box((-0.452, 1.145, 0.0), (0.016, 0.048, 0.31), bevel=0.010, seg=2)
    slot.box((-0.456, 1.185, 0.0), (0.045, 0.018, 0.34), rot=(0, 12, 0), bevel=0.008, seg=2)
    led.box((-0.436, 1.238, 0.0), (0.014, 0.024, 0.11), bevel=0.006, seg=2)
    # Три тактильные кнопки вызова в металлических рамках.
    for k in range(3):
        z = -0.12 + k * 0.12
        trim.box((-0.422, 1.035, z), (0.025, 0.07, 0.095), bevel=0.012, seg=2)
        buttons.box((-0.438, 1.035, z), (0.018, 0.050, 0.072), bevel=0.012, seg=3)
    # Эмблема-конверт на тумбе (штамп с объёмной V-складкой).
    stamp.box((-0.338, 0.62, 0.0), (0.026, 0.21, 0.35), bevel=0.012, seg=3)
    stamp.box((-0.354, 0.655, -0.058), (0.012, 0.035, 0.165), rot=(18, 0, 0), bevel=0.005, seg=2)
    stamp.box((-0.354, 0.655, 0.058), (0.012, 0.035, 0.165), rot=(-18, 0, 0), bevel=0.005, seg=2)
    # Боковые жалюзи и служебная панель.
    for y in (1.13, 1.25, 1.37, 1.49): vent.box((0.398, y, 0.0), (0.024, 0.040, 0.44), bevel=0.014, seg=3)
    vent.box((0.400, 1.05, 0.0), (0.022, 0.26, 0.50), bevel=0.028, seg=3)
    for k in range(4): vent.box((0.414, 0.98 + k * 0.055, 0.0), (0.012, 0.024, 0.36), bevel=0.006, seg=2)
    # Антенна, разъёмы и толстый кабель питания с хомутами.
    antenna.tube([(0.24, 1.76, 0.22), (0.26, 1.98, 0.24), (0.29, 2.20, 0.26)], 0.028, sides=12, per_seg=8, caps=True, radius_fn=lambda t: 0.030 - 0.014 * t)
    trim.cyl((0.24, 1.77, 0.22), 0.052, 0.095, axis='Y', seg=16, bevel=0.014, bseg=2)
    tip.sphere((0.29, 2.24, 0.26), 0.06, (1, 1.1, 1), seg=16, rings=10)
    cable.tube([(0.30, 0.48, 0.30), (0.36, 0.38, 0.34), (0.46, 0.30, 0.26), (0.52, 0.14, 0.20)], 0.026, sides=12, per_seg=10, caps=True)
    cable.tube([(0.24, 1.78, 0.22), (0.30, 1.72, 0.26), (0.40, 1.62, 0.26), (0.395, 1.54, 0.20)], 0.016, sides=10, per_seg=8, caps=True)
    for (x, y, z) in [(0.36, 0.38, 0.34), (0.46, 0.30, 0.26)]: bolts.torus((x, y, z), 0.036, 0.011, axis='Z', major=16, minor=6)
    obs = finish([base, bolts, pedestal, body, trim, roof, panel, disp, lines, slot, led, stamp, buttons, antenna, tip, vent, cable, glass])
    export_fbx("PostTerminal")

# =====================================================================================
# 7) LOOT CRATE — ретро-контейнер 80-х: литой корпус с фасками, крышка, каркас, замки, ручки, рёбра, кабели
# =====================================================================================
def build_loot_crate():
    reset_scene(); root = rk.new_empty("LootCrate", None)
    body = part("Body", "EnvOrangeEnamel", root); lid = part("Lid", "EnvPlasticBeige", root); trim = part("Trim", "EnvMetalDark", root)
    latch = part("Latch", "EnvMetalSteel", root); haz = part("Hazard", "EnvHazardYellow", root); glow = part("Glow", "EnvLampAmber", root)
    label = part("Label", "EnvScreenDark", root); hinge = part("Hinge", "EnvMetalDark", root); handle = part("Handle", "EnvMetalSteel", root); cable = part("Cable", "EnvRubber", root); bolts = part("Bolts", "EnvMetalSteel", root)
    # Корпус и крышка со скруглёнными гранями (Bevel + мягкие рёбра).
    body.box((0.0, 0.31, 0.0), (0.92, 0.46, 0.68), bevel=0.075, seg=4)
    lid.box((0.0, 0.605, 0.0), (0.98, 0.14, 0.74), bevel=0.06, seg=4)
    lid.box((0.0, 0.67, 0.0), (0.86, 0.035, 0.62), bevel=0.022, seg=3)
    # Тёмный каркас: салазки, угловые стойки со скруглением, верхние стяжки, рёбра жёсткости.
    trim.box((0.0, 0.055, 0.0), (0.96, 0.09, 0.72), bevel=0.03, seg=3)
    for sx in (-1, 1):
        for sz in (-1, 1):
            trim.box((sx * 0.435, 0.34, sz * 0.315), (0.062, 0.52, 0.062), bevel=0.024, seg=3)
            bolts.cyl((sx * 0.435, 0.585, sz * 0.315), 0.025, 0.03, axis='Y', seg=12, bevel=0.006, bseg=2)
        trim.box((sx * 0.485, 0.42, 0.0), (0.04, 0.075, 0.28), bevel=0.02, seg=3)
        for sz in (-1, 1): trim.box((sx * 0.36, 0.30, sz * 0.343), (0.055, 0.36, 0.022), bevel=0.014, seg=2)
    for sz in (-1, 1):
        trim.box((0.0, 0.605, sz * 0.372), (1.00, 0.058, 0.036), bevel=0.018, seg=3)
        for sx in (-1, 1): trim.box((sx * 0.26, 0.53, sz * 0.345), (0.045, 0.16, 0.03), bevel=0.014, seg=2)
    # Передние замки-защёлки со скобами, штифтами и ручкой.
    latch.box((0.0, 0.52, -0.362), (0.15, 0.18, 0.045), bevel=0.022, seg=3)
    latch.box((0.0, 0.455, -0.386), (0.24, 0.038, 0.032), bevel=0.014, seg=3)
    latch.box((0.0, 0.565, -0.386), (0.075, 0.030, 0.025), bevel=0.010, seg=2)
    bolts.sphere((0.0, 0.52, -0.392), 0.030, (1.0, 1.0, 0.6), seg=14, rings=8)
    for sx in (-1, 1):
        latch.box((sx * 0.27, 0.52, -0.360), (0.078, 0.135, 0.035), bevel=0.018, seg=3)
        bolts.cyl((sx * 0.27, 0.54, -0.382), 0.019, 0.024, axis='Z', seg=12, bevel=0.005, bseg=2)
    # Задние петли и скоба для переноски.
    for sx in (-1, 1):
        hinge.box((sx * 0.27, 0.52, 0.355), (0.13, 0.055, 0.045), bevel=0.016, seg=3)
        hinge.cyl((sx * 0.27, 0.522, 0.378), 0.028, 0.16, axis='X', seg=16, bevel=0.007, bseg=2)
    handle.tube([(-0.20, 0.56, 0.39), (-0.20, 0.66, 0.42), (0.0, 0.70, 0.43), (0.20, 0.66, 0.42), (0.20, 0.56, 0.39)], 0.028, sides=12, per_seg=8, caps=True)
    handle.cyl((-0.20, 0.56, 0.39), 0.038, 0.06, axis='Y', seg=14, bevel=0.008, bseg=2)
    handle.cyl((0.20, 0.56, 0.39), 0.038, 0.06, axis='Y', seg=14, bevel=0.008, bseg=2)
    # Жёлтая маркировка, служебная табличка, индикатор заряда/состояния.
    haz.box((0.0, 0.28, -0.348), (0.46, 0.078, 0.018), bevel=0.010, seg=2)
    haz.box((-0.466, 0.31, 0.0), (0.018, 0.078, 0.34), bevel=0.010, seg=2)
    for k in range(3): haz.box((-0.12 + k * 0.12, 0.28, -0.359), (0.05, 0.10, 0.010), rot=(0, 0, 0), bevel=0.006, seg=2)
    label.box((0.31, 0.30, -0.349), (0.18, 0.115, 0.016), bevel=0.012, seg=2)
    trim.box((0.31, 0.30, -0.358), (0.16, 0.095, 0.006), bevel=0.008, seg=2)
    glow.box((0.0, 0.625, -0.380), (0.25, 0.044, 0.020), bevel=0.012, seg=3)
    glow.sphere((-0.10, 0.625, -0.393), 0.022, (1, 1, 0.6), seg=12, rings=8)
    glow.sphere((0.0, 0.625, -0.393), 0.022, (1, 1, 0.6), seg=12, rings=8)
    glow.sphere((0.10, 0.625, -0.393), 0.022, (1, 1, 0.6), seg=12, rings=8)
    # Боковые вентиляционные решётки и кабель питания.
    for sx in (-1, 1):
        for k in range(4): trim.box((sx * 0.466, 0.19 + k * 0.055, 0.14), (0.018, 0.026, 0.20), bevel=0.008, seg=2)
    cable.tube([(0.36, 0.12, -0.33), (0.42, 0.09, -0.38), (0.48, 0.06, -0.30), (0.50, 0.04, -0.18)], 0.018, sides=10, per_seg=10, caps=True)
    bolts.cyl((0.36, 0.12, -0.34), 0.026, 0.04, axis='Z', seg=12, bevel=0.006, bseg=2)
    obs = finish([body, lid, trim, latch, haz, glow, label, hinge, handle, cable, bolts])
    export_fbx("LootCrate")

if __name__ == "__main__":
    build_alien_tree_01()
    build_alien_tree_02()
    build_alien_bush_01()
    build_crystal_vein_cluster()
    build_road_beacon()
    build_post_terminal()
    build_loot_crate()
    print("LUNAR_ENV_ALL_OK", OUT_DIR)
