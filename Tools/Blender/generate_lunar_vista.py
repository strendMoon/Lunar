# -*- coding: utf-8 -*-
# Генератор ассетов v0.65 для Lunar Board: плотный ковёр флоры/камней/промышленного хлама,
# придорожная архитектура (арки, тоннели, ущелья, каменные мосты) и дальние ориентиры (шпили,
# упавший орбитальный модуль, кратерные кольца). Стилизованный реализм с фасками, Subdivision,
# Weighted Normal, Displace и PBR-текстурами (Unity: Env* / Normal Map / GPU Instancing).
# Координаты — Unity-оси (X вправо, Y вверх, Z вперёд), начало на грунте.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_vista.py
import bpy, math, os, sys
from mathutils import Vector
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Environment"))
os.makedirs(OUT_DIR, exist_ok=True)

MAT_SPECS = {
    "EnvTreeBark": ((0.13, 0.11, 0.17), 0.00, 0.78, None, 1.0),
    "EnvTreeCanopyA": ((0.10, 0.43, 0.48), 0.05, 0.58, (0.08, 0.48, 0.56), 1.0),
    "EnvTreeCanopyB": ((0.32, 0.20, 0.58), 0.05, 0.58, (0.38, 0.18, 0.78), 1.0),
    "EnvTreeGlowA": ((0.45, 0.92, 1.00), 0.00, 0.45, (0.45, 1.45, 1.85), 1.0),
    "EnvTreeGlowB": ((0.72, 0.50, 1.00), 0.00, 0.45, (0.90, 0.48, 1.75), 1.0),
    "EnvFoliageTeal": ((0.08, 0.52, 0.46), 0.05, 0.50, (0.05, 0.36, 0.32), 1.0),
    "EnvFoliageEmerald": ((0.10, 0.58, 0.28), 0.05, 0.50, (0.06, 0.42, 0.18), 1.0),
    "EnvFoliageAmber": ((0.72, 0.44, 0.12), 0.05, 0.48, (0.42, 0.22, 0.05), 1.0),
    "EnvCoralRose": ((0.78, 0.30, 0.42), 0.05, 0.46, (0.42, 0.12, 0.22), 1.0),
    "EnvGlowEmerald": ((0.35, 1.00, 0.62), 0.00, 0.40, (0.25, 1.20, 0.62), 1.0),
    "EnvGlowAmber": ((1.00, 0.72, 0.28), 0.00, 0.40, (1.40, 0.82, 0.24), 1.0),
    "EnvCrystalCyan": ((0.22, 0.85, 1.00), 0.10, 0.35, (0.25, 1.05, 1.38), 1.0),
    "EnvCrystalViolet": ((0.62, 0.32, 1.00), 0.10, 0.38, (0.55, 0.25, 1.20), 1.0),
    "EnvCrystalMagenta": ((1.00, 0.34, 0.72), 0.10, 0.38, (1.10, 0.25, 0.70), 1.0),
    "EnvCrystalAmber": ((1.00, 0.68, 0.22), 0.10, 0.38, (1.10, 0.65, 0.20), 1.0),
    "EnvCrystalGlass": ((0.35, 0.90, 1.00), 0.05, 0.12, (0.30, 1.10, 1.45), 0.32),
    "EnvRockDark": ((0.15, 0.13, 0.21), 0.12, 0.72, None, 1.0),
    "EnvRockMid": ((0.27, 0.24, 0.34), 0.10, 0.74, None, 1.0),
    "EnvRockWarm": ((0.40, 0.27, 0.21), 0.10, 0.72, None, 1.0),
    "EnvRockPale": ((0.46, 0.43, 0.55), 0.10, 0.70, None, 1.0),
    "EnvMetalRust": ((0.42, 0.24, 0.14), 0.35, 0.62, None, 1.0),
    "EnvMetalDark": ((0.10, 0.11, 0.14), 0.45, 0.46, None, 1.0),
    "EnvMetalSteel": ((0.42, 0.44, 0.47), 0.60, 0.34, None, 1.0),
    "EnvOrangeEnamel": ((0.86, 0.32, 0.08), 0.15, 0.38, None, 1.0),
    "EnvOrangeDark": ((0.55, 0.20, 0.06), 0.15, 0.44, None, 1.0),
    "EnvHazardYellow": ((0.80, 0.58, 0.18), 0.20, 0.42, None, 1.0),
    "EnvLampAmber": ((1.00, 0.62, 0.25), 0.00, 0.25, (2.20, 1.00, 0.25), 1.0),
    "EnvLampCyan": ((0.40, 0.92, 1.00), 0.00, 0.25, (0.45, 1.35, 1.80), 1.0),
    "EnvLampRed": ((1.00, 0.30, 0.20), 0.00, 0.28, (1.35, 0.28, 0.15), 1.0),
    "EnvPlasticBeige": ((0.55, 0.50, 0.38), 0.05, 0.42, None, 1.0),
    "EnvConcrete": ((0.40, 0.38, 0.36), 0.05, 0.72, None, 1.0),
    "EnvRubber": ((0.03, 0.03, 0.035), 0.00, 0.78, None, 1.0),
    "EnvScreenDark": ((0.02, 0.05, 0.06), 0.15, 0.22, None, 1.0),
}

def reset_scene():
    rk.setup_scene()
    for name, (col, metallic, rough, emission, alpha) in MAT_SPECS.items():
        rk.make_mat(name, col, metallic, rough, emission, 1.0, alpha)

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

def displace(ob, strength=0.04, size=0.35, name="Displace"):
    if ob is None: return
    tex = bpy.data.textures.new(ob.name + "_disp", type='CLOUDS')
    tex.noise_scale = float(size); tex.noise_depth = 2
    mod = ob.modifiers.new(name, 'DISPLACE')
    mod.texture = tex; mod.strength = float(strength); mod.mid_level = 0.5; mod.texture_coords = 'LOCAL'

def export(name):
    path = os.path.join(OUT_DIR, name + ".fbx")
    rk.export_fbx(path)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    verts = sum(len(o.data.vertices) for o in meshes)
    tris = sum(sum(max(0, len(p.vertices) - 2) for p in o.data.polygons) for o in meshes)
    print("LUNAR_VISTA_MODEL", name, "meshes=", len(meshes), "verts=", verts, "tris=", tris, "size=", os.path.getsize(path))

def rock_boulder(p, center, r, scale=(1, 1, 1), rot=(0, 0, 0), seg=12, rings=7):
    p.sphere(center, r, scale, seg=seg, rings=rings, rot=rot)

def crystal_prism(p, center, length, radius, rot=(0, 0, 0), seg=6, tip=0.32):
    prof = [(0.0, -length * 0.5), (radius * 0.82, -length * 0.5 + length * 0.06), (radius, -length * 0.18), (radius * 0.96, length * 0.5 - length * tip),
            (radius * 0.55, length * 0.5 - length * tip * 0.38), (0.0, length * 0.5)]
    p.lathe(prof, center=center, axis='Y', seg=seg, rot=rot, cap=True)

# =====================================================================================
# 1) ФЛОРА: гигантские биолюминесцентные деревья-грибы, инопланетные папоротники, кораллы, светящиеся кусты
# =====================================================================================
def build_mushroom_tree_01():
    reset_scene(); root = rk.new_empty("MushroomTree_01", None)
    stem = part("Stem", "EnvTreeBark", root); roots = part("Roots", "EnvTreeBark", root)
    cap_a = part("Cap_A", "EnvFoliageTeal", root, 1); cap_b = part("Cap_B", "EnvFoliageEmerald", root, 1)
    gills = part("Gills", "EnvGlowEmerald", root); glow_a = part("Glow_A", "EnvGlowAmber", root); glow_b = part("Glow_B", "EnvGlowEmerald", root)
    # Изогнутый ствол-ножка (трубка с плавным сужением) и корни-контрфорсы.
    stem.tube([(0, -0.6, 0), (0.15, 1.4, 0.1), (-0.15, 3.2, -0.05), (0.25, 5.0, 0.12), (0.1, 6.4, 0.0)], 0.62, sides=12, per_seg=5, caps=True,
              radius_fn=lambda t: 0.78 * (1.0 - t) + 0.30 * t + 0.06 * math.sin(t * 13.0))
    for k in range(5):
        a = math.radians(k * 72 + 20); ca, sa = math.cos(a), math.sin(a)
        roots.tube([(ca * 1.7, -0.1, sa * 1.7), (ca * 1.05, 0.16, sa * 1.05), (ca * 0.62, 0.55, sa * 0.62), (ca * 0.35, 1.15, sa * 0.35)], 0.20, sides=9, per_seg=5, caps=True,
                   radius_fn=lambda t: 0.11 + 0.10 * (1.0 - t) ** 1.4)
        roots.sphere((ca * 1.62, 0.02, sa * 1.62), 0.22, (1.25, 0.55, 1.15), seg=12, rings=7)
    # Крупная слоистая шляпка (мягкие сплюснутые купола) + ободок-юбочка.
    cap_a.sphere((0.1, 6.65, 0.0), 2.25, (1.15, 0.40, 1.10), seg=22, rings=11)
    cap_a.torus((0.1, 6.30, 0.0), 2.35, 0.24, axis='Y', major=26, minor=9, scale=(1.10, 1.0, 1.05))
    cap_a.sphere((0.95, 6.42, 0.35), 1.45, (1.05, 0.36, 1.0), seg=18, rings=10, rot=(0, 18, 6))
    cap_b.sphere((-0.85, 6.18, -0.42), 1.35, (1.05, 0.34, 1.0), seg=18, rings=10, rot=(6, -22, -4))
    cap_b.sphere((0.1, 7.28, 0.05), 1.15, (1.0, 0.34, 0.95), seg=18, rings=9, rot=(0, 30, 0))
    # Светящиеся пластинки под шляпками (тор-кольца) и пятна-споры сверху/снизу.
    gills.torus((0.1, 6.02, 0.0), 1.72, 0.10, axis='Y', major=24, minor=7, scale=(1.08, 1.0, 1.04))
    gills.torus((0.95, 5.92, 0.35), 1.02, 0.08, axis='Y', major=20, minor=6, scale=(1.0, 1.0, 0.95))
    for i in range(7):
        a = i * 0.9 + 0.4; rad = 0.7 + 0.75 * ((i * 3) % 4) / 3.0
        x = 0.1 + math.cos(a) * rad; z = math.sin(a) * rad
        glow_a.sphere((x, 7.05 - 0.08 * rad, z), 0.13 + 0.03 * (i % 3), (1.25, 0.75, 1.25), seg=12, rings=7)
    for i in range(5):
        a = i * 1.2 + 0.3; rad = 1.25 + 0.3 * (i % 2)
        x = 0.1 + math.cos(a) * rad; z = math.sin(a) * rad
        glow_b.sphere((x, 5.78 - 0.05 * (i % 2), z), 0.10, (0.8, 1.35, 0.8), seg=10, rings=7)
    for i in range(3):
        glow_b.sphere((0.25 + 0.15 * i, 1.1 + i * 1.35, 0.62), 0.075, (0.8, 1.4, 0.6), seg=10, rings=7)
    obs = finish([stem, roots, cap_a, cap_b, gills, glow_a, glow_b])
    displace(obs[0], 0.035, 0.28); displace(obs[1], 0.025, 0.22)
    export("MushroomTree_01")

def build_mushroom_tree_02():
    reset_scene(); root = rk.new_empty("MushroomTree_02", None)
    stem = part("Stem", "EnvTreeBark", root); roots = part("Roots", "EnvTreeBark", root)
    cap_a = part("Cap_A", "EnvFoliageAmber", root, 1); cap_b = part("Cap_B", "EnvFoliageTeal", root, 1)
    gills = part("Gills", "EnvGlowAmber", root); glow_a = part("Glow_A", "EnvGlowAmber", root); glow_b = part("Glow_B", "EnvGlowEmerald", root)
    stalks = [((0.0, 0.0, 0.0), (0.15, 2.4, 0.1), (0.0, 4.8, 0.0), 0.58, 0.30), ((0.75, 0.0, 0.35), (1.05, 1.6, 0.55), (0.95, 3.2, 0.45), 0.42, 0.22), ((-0.70, 0.0, -0.30), (-0.95, 1.3, -0.45), (-0.85, 2.6, -0.35), 0.38, 0.20)]
    for (p0, p1, p2, r0, r1) in stalks:
        stem.tube([p0, p1, p2], r0, sides=11, per_seg=5, caps=True, radius_fn=lambda t, r0=r0, r1=r1: r0 * (1 - t) + r1 * t + 0.05 * math.sin(t * 12.0))
    roots.sphere((0.0, 0.12, 0.0), 0.85, (1.45, 0.42, 1.25), seg=16, rings=8)
    for k in range(4):
        a = math.radians(k * 90 + 35); ca, sa = math.cos(a), math.sin(a)
        roots.tube([(ca * 1.3, 0.02, sa * 1.3), (ca * 0.9, 0.14, sa * 0.9), (ca * 0.55, 0.5, sa * 0.55)], 0.17, sides=8, per_seg=4, caps=True, radius_fn=lambda t: 0.17 * (1 - 0.45 * t))
    caps = [((0.0, 4.95, 0.0), 2.0, (1.10, 0.38, 1.05), cap_a), ((0.95, 3.32, 0.45), 1.30, (1.08, 0.38, 1.0), cap_b), ((-0.85, 2.72, -0.35), 1.18, (1.06, 0.36, 0.98), cap_a)]
    for (c, r, sc, cp) in caps:
        cp.sphere(c, r, sc, seg=20, rings=10)
        cp.torus((c[0], c[1] - r * 0.24, c[2]), r * 1.04, r * 0.10, axis='Y', major=24, minor=8, scale=(1.04, 1.0, 1.0))
        cp.sphere((c[0] + r * 0.45, c[1] - r * 0.05, c[2] + r * 0.15), r * 0.58, (1.02, 0.34, 0.98), seg=16, rings=8, rot=(0, 25, 0))
    for (c, r) in [((0.0, 4.72, 0.0), 1.55), ((0.95, 3.12, 0.45), 1.0), ((-0.85, 2.54, -0.35), 0.9)]:
        gills.torus((c[0], c[1], c[2]), r, 0.085, axis='Y', major=22, minor=7, scale=(1.04, 1.0, 1.0))
    for i in range(8):
        a = i * 0.85 + 0.2; rad = 0.55 + 0.55 * (i % 4) / 3.0
        if i < 5: glow_a.sphere((math.cos(a) * rad, 5.32 - 0.03 * rad, math.sin(a) * rad), 0.105, (1.25, 0.75, 1.25), seg=11, rings=6)
        else: glow_b.sphere((0.95 + math.cos(a) * rad * 0.72, 3.58, 0.45 + math.sin(a) * rad * 0.72), 0.085, (1.1, 0.8, 1.1), seg=10, rings=6)
    obs = finish([stem, roots, cap_a, cap_b, gills, glow_a, glow_b])
    displace(obs[0], 0.03, 0.25); displace(obs[1], 0.02, 0.2)
    export("MushroomTree_02")

def build_fern_01():
    reset_scene(); root = rk.new_empty("Fern_01", None)
    base = part("Base", "EnvTreeBark", root); fronds = part("Fronds", "EnvFoliageEmerald", root); blades = part("Blades", "EnvFoliageTeal", root)
    tips = part("GlowTips", "EnvGlowEmerald", root); detail = part("Detail", "EnvTreeBark", root)
    base.sphere((0, 0.16, 0), 0.32, (1.25, 0.55, 1.2), seg=14, rings=7)
    for k in range(8):
        a = math.radians(k * 45 + 15); ca, sa = math.cos(a), math.sin(a); length = 1.35 + 0.45 * ((k * 3) % 4) / 3.0
        pts = []
        for i in range(6):
            t = i / 5.0
            r = length * t
            y = 0.22 + math.sin(t * math.pi * 0.62) * length * 0.72 - (t ** 2) * length * 0.22
            pts.append((ca * r, y, sa * r))
        fronds.tube(pts, 0.065, sides=7, per_seg=3, caps=True, radius_fn=lambda t: 0.075 * (1 - 0.72 * t))
        # Плоские листовые пластины вдоль стебля.
        for j in range(1, 5):
            t = j / 5.0; px, py, pz = pts[j]
            side = 1 if (j % 2 == 0) else -1
            tx, tz = -sa * side, ca * side
            yaw = math.degrees(math.atan2(tz, tx))
            blades.box((px + tx * 0.20, py + 0.05, pz + tz * 0.20), (0.48 * (1 - 0.5 * t) + 0.10, 0.035, 0.16), rot=(math.degrees(0.42), yaw, -22 * (1 - t) - 8), bevel=0.02, seg=2)
        tips.sphere(pts[-1], 0.095, (1.0, 1.2, 1.0), seg=10, rings=6)
    for k in range(4):
        a = math.radians(k * 90 + 40); detail.sphere((math.cos(a) * 0.42, 0.05, math.sin(a) * 0.42), 0.14, (1.3, 0.5, 1.1), seg=10, rings=6)
    obs = finish([base, fronds, blades, tips, detail])
    displace(obs[0], 0.03, 0.15)
    export("Fern_01")

def build_fern_02():
    reset_scene(); root = rk.new_empty("Fern_02", None)
    base = part("Base", "EnvTreeBark", root); fronds = part("Fronds", "EnvFoliageTeal", root); blades = part("Blades", "EnvFoliageEmerald", root)
    tips = part("GlowTips", "EnvGlowAmber", root); detail = part("Detail", "EnvFoliageTeal", root)
    base.sphere((0, 0.12, 0), 0.30, (1.35, 0.5, 1.25), seg=14, rings=7)
    for k in range(6):
        a = math.radians(k * 60 + 10); ca, sa = math.cos(a), math.sin(a); length = 1.05 + 0.35 * ((k * 2) % 3) / 2.0
        pts = []
        for i in range(5):
            t = i / 4.0; r = length * t
            y = 0.18 + math.sin(t * math.pi * 0.5) * length * 0.52
            pts.append((ca * r, y, sa * r))
        fronds.tube(pts, 0.06, sides=7, per_seg=3, caps=True, radius_fn=lambda t: 0.07 * (1 - 0.7 * t))
        # Широкие округлые лопасти (Subdivision в отдельной детали).
        px, py, pz = pts[-1]
        blades.sphere((px, py + 0.10, pz), 0.52, (1.15, 0.16, 0.72), rot=(0, -math.degrees(a), 12), seg=14, rings=8)
        blades.sphere((ca * length * 0.62 - sa * 0.22, 0.18 + length * 0.28, sa * length * 0.62 + ca * 0.22), 0.34, (1.15, 0.14, 0.62), rot=(0, -math.degrees(a) + 28, 10), seg=12, rings=7)
        tips.sphere((px, py + 0.24, pz), 0.10, (1.0, 1.35, 1.0), seg=10, rings=6)
    for k in range(5):
        a = k * 2.2 + 0.5; detail.sphere((math.cos(a) * 0.40, 0.08, math.sin(a) * 0.40), 0.12, (1.4, 0.5, 1.0), seg=10, rings=6)
    obs = finish([base, fronds, blades, tips, detail])
    displace(obs[0], 0.03, 0.15)
    export("Fern_02")

def build_coral_growth_01():
    reset_scene(); root = rk.new_empty("CoralGrowth_01", None)
    base = part("Base", "EnvRockDark", root, 1); branches = part("Branches", "EnvCoralRose", root, 1); polyps = part("Polyps", "EnvGlowAmber", root); glow = part("Glow", "EnvGlowEmerald", root)
    base.sphere((0, 0.22, 0), 0.72, (1.35, 0.55, 1.2), seg=16, rings=8)
    for k in range(7):
        a = math.radians(k * 51 + 12); ca, sa = math.cos(a), math.sin(a); tilt = 0.35 + 0.35 * ((k * 5) % 4) / 3.0; h = 1.15 + 0.55 * ((k * 3) % 5) / 4.0
        pts = [(ca * 0.28, 0.28, sa * 0.28), (ca * (0.28 + 0.42 * tilt), 0.28 + h * 0.45, sa * (0.28 + 0.42 * tilt)), (ca * (0.42 + 0.55 * tilt), 0.28 + h * 0.8, sa * (0.42 + 0.55 * tilt)), (ca * (0.50 + 0.35 * tilt), 0.32 + h, sa * (0.50 + 0.35 * tilt))]
        branches.tube(pts, 0.15, sides=9, per_seg=4, caps=True, radius_fn=lambda t: 0.17 * (1 - 0.62 * t))
        # Боковые отростки.
        bx, by, bz = pts[2]
        branches.tube([(bx, by, bz), (bx + ca * 0.34, by + 0.25, bz + sa * 0.34), (bx + ca * 0.52, by + 0.62, bz + sa * 0.52)], 0.085, sides=8, per_seg=3, caps=True, radius_fn=lambda t: 0.09 * (1 - 0.55 * t))
        polyps.sphere(pts[-1], 0.17, (1.0, 1.28, 1.0), seg=12, rings=7)
        glow.sphere((bx + ca * 0.52, by + 0.68, bz + sa * 0.52), 0.115, (1.0, 1.25, 1.0), seg=10, rings=6)
        for j in range(2):
            aa = a + (j * 2 - 1) * 0.5
            glow.sphere((math.cos(aa) * 0.36, 0.38 + j * 0.16, math.sin(aa) * 0.36), 0.09, (1.0, 1.2, 1.0), seg=10, rings=6)
    obs = finish([base, branches, polyps, glow])
    displace(obs[0], 0.04, 0.2)
    export("CoralGrowth_01")

def build_coral_growth_02():
    reset_scene(); root = rk.new_empty("CoralGrowth_02", None)
    base = part("Base", "EnvRockDark", root, 1); fan_a = part("Fan_A", "EnvCoralRose", root, 1); fan_b = part("Fan_B", "EnvFoliageTeal", root, 1)
    glow = part("Glow", "EnvGlowEmerald", root); detail = part("Detail", "EnvCoralRose", root)
    base.sphere((0, 0.18, 0), 0.70, (1.4, 0.5, 1.15), seg=16, rings=8)
    # Веерные «ладони» из изогнутых трубок-рёбер.
    for f in range(2):
        yaw = 20 if f == 0 else -40
        fan = fan_a if f == 0 else fan_b
        for k in range(7):
            a = math.radians(yaw + (k - 3) * 23)
            ca, sa = math.cos(a), math.sin(a); h = 1.25 + 0.55 * math.cos((k - 3) * 0.55) + 0.12 * f
            pts = [(0.1 * ca, 0.28 + f * 0.08, 0.1 * sa), (0.55 * ca, 0.28 + h * 0.45, 0.55 * sa), (0.95 * ca, 0.28 + h * 0.88, 0.95 * sa), (1.10 * ca, 0.28 + h, 1.10 * sa)]
            fan.tube(pts, 0.085, sides=8, per_seg=3, caps=True, radius_fn=lambda t: 0.095 * (1 - 0.45 * t))
            glow.sphere(pts[-1], 0.105, (1.0, 1.25, 1.0), seg=10, rings=6)
            # Перемычки веера.
            if k > 0:
                a2 = math.radians(yaw + (k - 4) * 23)
                fan.tube([(0.72 * ca, 0.28 + h * 0.62, 0.72 * sa), (0.72 * math.cos(a2), 0.28 + h * 0.62, 0.72 * math.sin(a2))], 0.05, sides=7, per_seg=2, caps=True)
    for k in range(5):
        a = k * 1.35 + 0.2
        detail.sphere((math.cos(a) * 0.52, 0.28, math.sin(a) * 0.52), 0.18, (1.0, 1.55, 1.0), seg=10, rings=6, rot=(12, 0, 8))
    obs = finish([base, fan_a, fan_b, glow, detail])
    displace(obs[0], 0.04, 0.2)
    export("CoralGrowth_02")

def build_glow_bush_01():
    reset_scene(); root = rk.new_empty("GlowBush_01", None)
    bush_a = part("Bush_A", "EnvTreeCanopyB", root, 1); bush_b = part("Bush_B", "EnvFoliageTeal", root, 1)
    buds = part("Buds", "EnvGlowAmber", root); glow = part("Glow", "EnvGlowEmerald", root); detail = part("Detail", "EnvTreeBark", root)
    bush_a.sphere((0, 0.38, 0), 0.62, (1.35, 0.72, 1.25), seg=16, rings=9)
    bush_a.sphere((0.55, 0.30, 0.25), 0.44, (1.15, 0.65, 1.05), seg=14, rings=8, rot=(0, 20, 8))
    bush_a.sphere((-0.48, 0.28, -0.22), 0.42, (1.15, 0.62, 1.05), seg=14, rings=8, rot=(0, -25, -6))
    bush_b.sphere((0.12, 0.62, -0.28), 0.42, (1.10, 0.78, 1.05), seg=14, rings=8)
    bush_b.sphere((-0.28, 0.52, 0.42), 0.36, (1.08, 0.72, 1.0), seg=14, rings=8)
    for k in range(6):
        a = k * 1.05 + 0.3; rad = 0.25 + 0.35 * (k % 3) / 2.0
        x = math.cos(a) * rad; z = math.sin(a) * rad; y = 0.78 + 0.18 * ((k * 2) % 3)
        detail.tube([(x * 0.6, 0.10, z * 0.6), (x, y * 0.55, z), (x * 1.05, y, z * 1.05)], 0.035, sides=6, per_seg=3, caps=True, radius_fn=lambda t: 0.038 * (1 - 0.4 * t))
        if k % 2 == 0: buds.sphere((x * 1.05, y + 0.05, z * 1.05), 0.115, (1.0, 1.25, 1.0), seg=11, rings=6)
        else: glow.sphere((x * 1.05, y + 0.05, z * 1.05), 0.09, (1.0, 1.2, 1.0), seg=10, rings=6)
    for k in range(4):
        a = k * 1.5 + 0.8; detail.sphere((math.cos(a) * 0.42, 0.06, math.sin(a) * 0.42), 0.13, (1.3, 0.5, 1.1), seg=10, rings=6)
    obs = finish([bush_a, bush_b, buds, glow, detail])
    export("GlowBush_01")

# =====================================================================================
# 2) КАМНИ И МАЛЫЕ КРИСТАЛЛЫ: валуны, осколки породы, галька, светящиеся друзы
# =====================================================================================
def build_rock_boulder_01():
    reset_scene(); root = rk.new_empty("RockBoulder_01", None)
    main = part("Main", "EnvRockDark", root, 1); side = part("Side", "EnvRockMid", root, 1); detail = part("Detail", "EnvRockWarm", root); pale = part("Pale", "EnvRockPale", root)
    rock_boulder(main, (0, 0.55, 0), 1.05, (1.25, 0.80, 1.05), (8, 25, -6))
    rock_boulder(side, (0.95, 0.42, 0.35), 0.70, (1.2, 0.72, 1.0), (-10, 40, 8))
    rock_boulder(side, (-0.88, 0.38, -0.25), 0.62, (1.15, 0.68, 1.05), (12, -18, -8))
    detail.sphere((0.15, 0.22, 1.0), 0.32, (1.35, 0.6, 1.05), rot=(0, 30, 0), seg=11, rings=6)
    pale.box((0.08, 0.52, -0.82), (0.86, 0.52, 0.46), rot=(16, 22, 12), bevel=0.12, seg=2)
    obs = finish([main, side, detail, pale])
    displace(obs[0], 0.10, 0.42); displace(obs[1], 0.075, 0.32)
    export("RockBoulder_01")

def build_rock_shard_01():
    reset_scene(); root = rk.new_empty("RockShard_01", None)
    body = part("Body", "EnvRockDark", root, 1); shard_a = part("Shard_A", "EnvRockPale", root); shard_b = part("Shard_B", "EnvRockMid", root); detail = part("Detail", "EnvRockWarm", root)
    body.box((0, 1.05, 0), (0.72, 2.3, 0.55), rot=(6, 16, -7), bevel=0.14, seg=3, taper=(0.55, 0.35))
    shard_a.box((0.55, 0.80, 0.15), (0.42, 1.65, 0.38), rot=(-8, 32, 20), bevel=0.10, seg=3, taper=(0.65, 0.4))
    shard_b.box((-0.52, 0.66, -0.18), (0.40, 1.35, 0.36), rot=(12, -28, -24), bevel=0.10, seg=3, taper=(0.68, 0.42))
    rock_boulder(detail, (0.05, 0.16, 0.28), 0.42, (1.5, 0.44, 1.0), (0, 22, 0))
    rock_boulder(detail, (-0.3, 0.14, -0.42), 0.30, (1.3, 0.5, 1.0), (0, 0, 8))
    obs = finish([body, shard_a, shard_b, detail])
    displace(obs[0], 0.07, 0.4); displace(obs[1], 0.06, 0.32)
    export("RockShard_01")

def build_pebble_cluster_01():
    reset_scene(); root = rk.new_empty("PebbleCluster_01", None)
    main = part("Main", "EnvRockDark", root, 1); detail_a = part("Detail_A", "EnvRockMid", root); detail_b = part("Detail_B", "EnvRockPale", root)
    rock_boulder(main, (0, 0.18, 0), 0.34, (1.35, 0.72, 1.1), (0, 15, 4))
    rock_boulder(detail_a, (0.42, 0.12, 0.22), 0.22, (1.25, 0.7, 1.05), (8, 40, 0))
    rock_boulder(detail_a, (-0.36, 0.10, 0.30), 0.19, (1.3, 0.65, 1.0), (-6, 20, 0))
    rock_boulder(detail_b, (0.18, 0.10, -0.40), 0.20, (1.15, 0.72, 1.15), (0, 60, 0))
    rock_boulder(detail_b, (-0.42, 0.08, -0.22), 0.15, (1.25, 0.68, 1.0), (0, 10, 0))
    rock_boulder(detail_a, (0.62, 0.07, -0.18), 0.12, (1.2, 0.7, 1.05), (0, 35, 0))
    obs = finish([main, detail_a, detail_b])
    displace(obs[0], 0.035, 0.22)
    export("PebbleCluster_01")

def build_crystal_sprout_01():
    reset_scene(); root = rk.new_empty("CrystalSprout_01", None)
    base = part("RockBase", "EnvRockDark", root, 1); core = part("Core", "EnvCrystalCyan", root); shard_a = part("Shard_A", "EnvCrystalCyan", root)
    shard_b = part("Shard_B", "EnvCrystalCyan", root); glow = part("Glow", "EnvCrystalGlass", root); detail = part("Detail", "EnvRockMid", root)
    base.sphere((0, 0.16, 0), 0.52, (1.45, 0.45, 1.25), seg=16, rings=8)
    rock_boulder(detail, (0.45, 0.12, 0.2), 0.22, (1.2, 0.6, 1.0), (0, 30, 0))
    rock_boulder(detail, (-0.38, 0.10, -0.25), 0.18, (1.2, 0.62, 1.0), (0, 0, 0))
    crystal_prism(core, (0, 0.72, 0), 1.30, 0.18, rot=(4, 10, 3))
    crystal_prism(core, (0.22, 0.58, 0.12), 0.85, 0.13, rot=(-12, 25, 16))
    crystal_prism(shard_a, (-0.24, 0.52, -0.08), 0.75, 0.12, rot=(10, -28, -18))
    crystal_prism(shard_a, (0.06, 0.48, 0.28), 0.62, 0.10, rot=(16, 48, 8))
    crystal_prism(shard_b, (-0.10, 0.44, -0.30), 0.55, 0.09, rot=(-18, -50, -8))
    crystal_prism(glow, (0, 0.72, 0), 1.34, 0.195, rot=(4, 10, 3), tip=0.30)
    crystal_prism(glow, (0.22, 0.58, 0.12), 0.89, 0.145, rot=(-12, 25, 16), tip=0.30)
    obs = finish([base, core, shard_a, shard_b, glow, detail])
    displace(obs[0], 0.025, 0.18)
    export("CrystalSprout_01")

# =====================================================================================
# 3) ПРОМЫШЛЕННЫЙ ХЛАМ: ржавые трубы, упавшая вышка связи, бетонные плиты, старый контейнер, мигающий маячок
# =====================================================================================
def build_rust_pipe_01():
    reset_scene(); root = rk.new_empty("RustPipe_01", None)
    pipe_a = part("Pipe_A", "EnvMetalRust", root); pipe_b = part("Pipe_B", "EnvMetalDark", root); flange = part("Flange", "EnvMetalSteel", root)
    detail = part("Detail", "EnvMetalRust", root); hazard = part("Hazard", "EnvHazardYellow", root); rock = part("Base", "EnvConcrete", root)
    pipe_a.cyl((0.0, 0.42, 0.0), 0.34, 4.4, axis='Z', seg=16, bevel=0.035, bseg=2, rot=(4, 12, 6))
    pipe_b.cyl((0.62, 0.30, 0.35), 0.24, 3.4, axis='Z', seg=14, bevel=0.03, bseg=2, rot=(12, -22, -8))
    detail.cyl((-0.58, 0.26, -0.45), 0.20, 2.2, axis='Z', seg=12, bevel=0.025, bseg=2, rot=(8, 34, 4))
    for (x, y, z, r) in [(0.0, 0.42, 1.85, 0.48), (0.0, 0.36, -1.7, 0.48), (0.62, 0.30, 1.75, 0.34)]:
        flange.cyl((x, y, z), r, 0.12, axis='Z', seg=16, bevel=0.025, bseg=2, rot=(4, 12, 6) if x == 0 else (12, -22, -8))
    hazard.cyl((0.0, 0.42, 0.65), 0.36, 0.42, axis='Z', seg=16, bevel=0.02, bseg=2, rot=(4, 12, 6))
    rock.box((0.0, 0.14, -0.9), (1.15, 0.28, 0.8), bevel=0.05, seg=2)
    rock.box((0.4, 0.12, 1.0), (0.9, 0.24, 0.65), rot=(0, 14, 0), bevel=0.05, seg=2)
    # Вентиль-колесо.
    detail.torus((0.0, 0.86, -0.55), 0.26, 0.055, axis='X', major=18, minor=7, rot=(0, 0, 8))
    detail.cyl((0.0, 0.72, -0.55), 0.06, 0.34, axis='Y', seg=10, bevel=0.015, bseg=2)
    obs = finish([pipe_a, pipe_b, flange, detail, hazard, rock])
    export("RustPipe_01")

def build_fallen_tower_01():
    reset_scene(); root = rk.new_empty("FallenTower_01", None)
    mast = part("Mast", "EnvMetalRust", root); beams = part("CrossBeam", "EnvMetalDark", root); dish = part("Dish", "EnvMetalSteel", root)
    cables = part("Cables", "EnvRubber", root); lamp = part("Lamp", "EnvLampRed", root); detail = part("Detail", "EnvHazardYellow", root)
    base = part("Base", "EnvConcrete", root)
    # Наклонённая (упавшая) ферма вдоль Z с раскосами.
    tilt = (-14.0, 22.0, 8.0)
    mast.box((0.0, 1.8, 0.0), (0.26, 0.26, 8.8), rot=tilt, bevel=0.04, seg=2)
    mast.box((0.85, 1.3, 0.3), (0.22, 0.22, 8.2), rot=(tilt[0] + 4, tilt[1] - 6, tilt[2] - 10), bevel=0.04, seg=2)
    for k in range(4):
        z = -3.1 + k * 2.05
        t = (z + 4.4) / 8.8; y = 1.8 - (t - 0.5) * 2.2
        beams.box((0.40, y - 0.1, z), (1.25, 0.14, 0.14), rot=tilt, bevel=0.035, seg=2)
        beams.box((0.42, y + 0.15, z + 0.75), (1.15, 0.10, 0.10), rot=(tilt[0], tilt[1], tilt[2] + 26), bevel=0.03, seg=2)
    # Тарелка связи на обломке мачты.
    dish.sphere((-0.25, 2.65, -2.4), 0.95, (1.0, 0.22, 1.0), rot=(38, 15, -22), seg=18, rings=9)
    dish.torus((-0.25, 2.68, -2.42), 0.92, 0.065, axis='Y', major=22, minor=7, rot=(38, 15, -22))
    dish.cyl((-0.20, 2.25, -2.32), 0.10, 0.72, axis='Y', seg=10, bevel=0.02, bseg=2, rot=(38, 15, -22))
    # Провисающие кабели.
    cables.tube([(0.65, 0.10, -4.1), (1.15, 0.22, -2.4), (0.98, 0.12, -0.7), (1.62, 0.09, 0.6)], 0.045, sides=7, per_seg=5, caps=True)
    cables.tube([(-0.42, 0.10, -3.8), (-0.85, 0.18, -1.8), (-0.45, 0.08, 0.2)], 0.038, sides=7, per_seg=5, caps=True)
    # Аварийный огонь на уцелевшем конце и бетонное основание.
    lamp.sphere((0.05, 3.35, 3.85), 0.17, (1.0, 1.15, 1.0), seg=12, rings=7)
    lamp.cyl((0.05, 3.10, 3.85), 0.11, 0.34, axis='Y', seg=10, bevel=0.025, bseg=2)
    base.box((0.0, 0.16, 0.8), (3.2, 0.32, 1.5), rot=(0, 8, 4), bevel=0.06, seg=3)
    detail.box((0.42, 1.55, 0.8), (0.82, 0.28, 0.04), rot=(tilt[0], tilt[1], tilt[2] + 80), bevel=0.02, seg=2)
    detail.box((-0.35, 0.18, -3.4), (1.1, 0.2, 0.7), rot=(0, 22, -12), bevel=0.05, seg=2)
    obs = finish([mast, beams, dish, cables, lamp, detail, base])
    export("FallenTower_01")

def build_concrete_slab_01():
    reset_scene(); root = rk.new_empty("ConcreteSlab_01", None)
    slab_a = part("Slab_A", "EnvConcrete", root); slab_b = part("Slab_B", "EnvConcrete", root); rebar = part("Rebar", "EnvMetalRust", root)
    rubble = part("Rubble", "EnvRockDark", root); hazard = part("Hazard", "EnvHazardYellow", root)
    slab_a.box((0.0, 0.26, 0.0), (2.9, 0.22, 1.75), rot=(8, 14, -6), bevel=0.07, seg=3)
    slab_b.box((1.85, 0.20, 0.55), (1.35, 0.20, 1.55), rot=(-10, -26, 16), bevel=0.06, seg=3)
    slab_a.box((-1.5, 0.15, -0.7), (0.75, 0.26, 0.9), rot=(22, 35, 8), bevel=0.06, seg=2)
    for k in range(4):
        rebar.cyl((-0.7 + k * 0.42, 0.50 + (k % 2) * 0.08, 0.62), 0.028, 0.75, axis='Z', seg=8, bevel=0.006, bseg=1, rot=(-26 + k * 6, 8, 0))
    rebar.tube([(0.9, 0.22, -0.8), (1.4, 0.42, -0.4), (1.2, 0.58, 0.2), (1.75, 0.36, 0.65)], 0.028, sides=7, per_seg=4, caps=True)
    for k in range(5):
        a = k * 1.25 + 0.4
        rubble.sphere((math.cos(a) * 1.6, 0.10, math.sin(a) * 1.1), 0.22 + 0.05 * (k % 2), (1.3, 0.65, 1.05), seg=10, rings=6)
    hazard.box((0.1, 0.385, 0.25), (1.25, 0.012, 0.22), rot=(8, 14, -6), bevel=0.006, seg=1)
    hazard.box((0.1, 0.387, -0.18), (0.60, 0.012, 0.10), rot=(8, 14, -6), bevel=0.004, seg=1)
    obs = finish([slab_a, slab_b, rebar, rubble, hazard])
    export("ConcreteSlab_01")

def build_old_container_01():
    reset_scene(); root = rk.new_empty("OldContainer_01", None)
    body = part("Body", "EnvOrangeDark", root); door = part("Door", "EnvMetalSteel", root); ribs = part("Ribs", "EnvMetalRust", root)
    hazard = part("Hazard", "EnvHazardYellow", root); dark = part("Interior", "EnvMetalDark", root); detail = part("Detail", "EnvMetalSteel", root)
    # Гофрированный корпус 5.2×2.5×2.3 м.
    body.box((0.0, 1.32, 0.0), (2.45, 2.35, 5.2), bevel=0.07, seg=3)
    dark.box((0.0, 1.34, -2.62), (2.08, 1.95, 0.08), bevel=0.03, seg=2)
    for sx in (-1, 1):
        for k in range(7):
            ribs.box((sx * 1.245, 1.34, -2.15 + k * 0.72), (0.10, 2.10, 0.16), bevel=0.035, seg=2)
    for k in range(5):
        ribs.box((0.0, 2.51, -1.85 + k * 0.92), (2.25, 0.08, 0.16), bevel=0.03, seg=2)
    # Распахнутая створка и рама проёма.
    door.box((-1.25, 1.36, -2.85), (0.10, 2.05, 1.25), rot=(0, -28, 0), bevel=0.035, seg=2)
    door.box((-1.02, 2.44, -2.70), (2.30, 0.10, 0.14), bevel=0.03, seg=2)
    door.box((0.0, 0.12, -2.70), (2.42, 0.18, 0.16), bevel=0.035, seg=2)
    detail.cyl((-1.10, 1.36, -2.74), 0.06, 1.6, axis='Y', seg=10, bevel=0.015, bseg=2)
    # Жёлтые полосы и технологические лючки.
    hazard.box((1.262, 1.34, 0.6), (0.012, 0.34, 1.85), bevel=0.008, seg=2)
    hazard.box((0.0, 2.57, 1.2), (1.55, 0.012, 0.34), bevel=0.008, seg=2)
    for k in range(3):
        detail.box((1.27, 0.62 + k * 0.10, -1.85), (0.02, 0.05, 0.75), bevel=0.01, seg=1)
    detail.box((0.0, 0.42, 2.615), (0.75, 0.38, 0.03), rot=(0, 0, 0), bevel=0.02, seg=2)
    obs = finish([body, door, ribs, hazard, dark, detail])
    export("OldContainer_01")

def build_blink_beacon_01():
    reset_scene(); root = rk.new_empty("BlinkBeacon_01", None)
    base = part("Base", "EnvConcrete", root); post = part("Post", "EnvMetalRust", root); cage = part("Cage", "EnvMetalDark", root)
    lamp = part("Lamp", "EnvLampAmber", root); antenna = part("Antenna", "EnvMetalSteel", root); hazard = part("Hazard", "EnvHazardYellow", root); detail = part("Detail", "EnvMetalDark", root)
    base.box((0.0, 0.18, 0.0), (0.85, 0.36, 0.85), bevel=0.06, seg=3)
    post.cyl((0.0, 1.45, 0.0), 0.13, 2.25, axis='Y', seg=14, bevel=0.025, bseg=2, rot=(1.5, 0, -1.2))
    post.cyl((0.0, 2.68, 0.0), 0.25, 0.14, axis='Y', seg=16, bevel=0.03, bseg=2)
    hazard.cyl((0.0, 1.05, 0.0), 0.155, 0.38, axis='Y', seg=14, bevel=0.02, bseg=2)
    # Клетка фонаря и светящаяся линза (узел Lamp для PulseGlow).
    lamp.sphere((0.0, 2.92, 0.0), 0.23, (1.0, 1.15, 1.0), seg=16, rings=9)
    lamp.cyl((0.0, 3.14, 0.0), 0.11, 0.18, axis='Y', seg=14, bevel=0.03, bseg=2, radius2=0.05)
    cage.torus((0.0, 2.90, 0.0), 0.27, 0.028, axis='Y', major=20, minor=7)
    cage.torus((0.0, 3.12, 0.0), 0.20, 0.024, axis='Y', major=18, minor=6)
    for k in range(5):
        a = math.radians(k * 72 + 18); ca, sa = math.cos(a), math.sin(a)
        cage.tube([(ca * 0.27, 2.68, sa * 0.27), (ca * 0.29, 2.94, sa * 0.29), (ca * 0.16, 3.25, sa * 0.16)], 0.022, sides=7, per_seg=3, caps=True)
    antenna.cyl((0.26, 2.42, 0.12), 0.035, 1.25, axis='Y', seg=10, bevel=0.01, bseg=2, rot=(-12, 0, -10))
    antenna.box((0.42, 2.98, 0.18), (0.30, 0.06, 0.06), rot=(0, 12, 24), bevel=0.015, seg=2)
    detail.box((0.0, 1.85, -0.16), (0.36, 0.48, 0.14), bevel=0.035, seg=3)
    detail.box((0.0, 1.95, -0.24), (0.20, 0.16, 0.025), bevel=0.02, seg=2)
    for k in range(3):
        detail.cyl((0.0, 1.62 + k * 0.10, -0.24), 0.025, 0.025, axis='Z', seg=10, bevel=0.006, bseg=1)
    obs = finish([base, post, cage, lamp, antenna, hazard, detail])
    export("BlinkBeacon_01")

# =====================================================================================
# 4) АРХИТЕКТУРА ТРАССЫ: гигантские арки над дорогой, тоннель, стены ущелий с нависающими уступами, каменный мост
#    Локальные оси: X — поперёк дороги (вправо), Y — вверх, Z — вдоль дороги. Проём по центру свободен.
# =====================================================================================
def build_rock_arch_01():
    reset_scene(); root = rk.new_empty("RockArch_01", None)
    main = part("Arch_Main", "EnvRockMid", root, 1); buttress = part("Arch_Buttress", "EnvRockDark", root, 1)
    crest = part("Arch_Crest", "EnvRockPale", root); glow = part("Arch_Glow", "EnvCrystalCyan", root); detail = part("Arch_Detail", "EnvRockWarm", root)
    # Несущая дуга: опоры на x=±14.2 (внутренняя грань ~±10.6), свод на высоте 15.6 (просвет > 11 м).
    path = [(-14.6, -3.0, 0.0), (-14.8, 2.5, 0.2), (-13.9, 8.6, 0.0), (-10.6, 13.4, -0.2), (-5.2, 15.8, 0.1), (0.0, 16.5, 0.0),
            (5.2, 15.8, -0.1), (10.6, 13.4, 0.2), (13.9, 8.6, 0.0), (14.8, 2.5, -0.2), (14.6, -3.0, 0.0)]
    main.tube(path, 3.25, sides=12, per_seg=5, caps=True, radius_fn=lambda t: 3.55 - 0.55 * math.sin(t * math.pi) + 0.25 * math.sin(t * 21.0))
    # Опорные контрфорсы и «корни» скалы (вне проезжей части).
    for sx in (-1, 1):
        buttress.sphere((sx * 14.6, 2.0, 0.0), 4.0, (1.0, 1.35, 1.25), rot=(0, sx * 18, sx * 6), seg=16, rings=9)
        buttress.sphere((sx * 16.0, 5.2, 1.4), 2.8, (1.0, 1.3, 1.1), rot=(8, sx * 20, 0), seg=14, rings=8)
        buttress.sphere((sx * 16.2, 4.4, -1.7), 2.6, (1.0, 1.15, 1.05), rot=(-10, sx * 16, 0), seg=14, rings=8)
        detail.sphere((sx * 12.6, 0.35, 2.8), 1.25, (1.3, 0.8, 1.0), rot=(0, sx * 30, 0), seg=12, rings=7)
        detail.sphere((sx * 12.8, 0.30, -2.6), 1.10, (1.25, 0.75, 1.0), rot=(0, sx * 10, 0), seg=12, rings=7)
    # Верхний гребень и нависающие карнизы (высоко над дорогой, просвет сохраняется).
    for k in range(5):
        x = -6.4 + k * 3.2; y = 17.6 + 0.9 * math.sin(k * 1.7); z = 0.6 * math.sin(k * 2.1)
        crest.sphere((x, y, z), 2.15 + 0.45 * (k % 3), (1.25, 0.85, 1.5), rot=(0, k * 34, 8 * math.sin(k)), seg=14, rings=8)
    # Угловатые скальные пластины вдоль свода — ломают гладкий силуэт дуги (стилизованный слоистый камень).
    for (x, y, rz, sz) in [(-13.2, 10.4, 54, 3.6), (-10.6, 14.0, 38, 4.0), (-6.8, 17.0, 24, 4.2), (-2.2, 18.4, 8, 3.8),
                           (2.2, 18.4, -8, 3.8), (6.8, 17.0, -24, 4.2), (10.6, 14.0, -38, 4.0), (13.2, 10.4, -54, 3.6)]:
        (crest if abs(x) > 6.0 else detail).box((x, y, 0.5 * math.sin(x * 1.1)), (3.0, sz, 4.2 + 0.7 * math.sin(x)), rot=(8 * math.sin(x), x * 7, rz), bevel=0.45, seg=3, taper=(0.55, 0.38))
    for sx in (-1, 1):
        for k in range(3):
            crest.box((sx * (10.2 + k * 1.2), 11.8 - k * 2.0, 2.2 * (k - 1) + 0.6 * sx), (2.2, 3.4, 2.8), rot=(14 * math.sin(k + sx), sx * 24, sx * (18 - k * 8)), bevel=0.36, seg=2, taper=(0.62, 0.42))
    # Свисающие сталактиты по бокам свода (не ниже 10.5 м над дорогой).
    for sx in (-1, 1):
        for k in range(2):
            detail.box((sx * (6.6 + k * 2.0), 12.4 - k * 0.4, -0.8 + k * 1.4), (1.1, 3.0, 1.0), rot=(6 * k, sx * 18, sx * (8 + k * 5)), bevel=0.22, seg=2, taper=(0.7, 0.55))
    # Светящиеся кристаллы на обращённых к дороге опорах и по своду (контрастные ориентиры в тумане).
    for sx in (-1, 1):
        for k, (gy, gz, gl) in enumerate([(5.2, 1.5, 1.55), (8.4, -1.3, 1.85), (11.0, 1.0, 1.7)]):
            crystal_prism(glow, (sx * 10.55, gy, gz), gl, 0.34, rot=(10 * sx, sx * (26 + k * 8), sx * (-16 + k * 2)))
            crystal_prism(glow, (sx * 10.85, gy + 0.35, gz - 0.55 * sx), gl * 0.68, 0.24, rot=(-8 * sx, sx * 34, sx * (14 - k * 4)))
        crystal_prism(glow, (sx * 5.4, 13.7, 1.2), 1.85, 0.28, rot=(12, sx * 26, sx * 30))
        crystal_prism(glow, (sx * 8.2, 12.1, 1.4), 1.45, 0.24, rot=(-10, sx * 22, sx * 22))
    crystal_prism(glow, (0.0, 13.3, 1.2), 2.0, 0.30, rot=(8, 12, 0))
    crystal_prism(glow, (-0.5, 13.6, -1.3), 1.55, 0.25, rot=(-8, -10, 0))
    obs = finish([main, buttress, crest, glow, detail])
    displace(obs[0], 0.46, 1.6); displace(obs[1], 0.48, 1.8)
    export("RockArch_01")

def build_rock_arch_02():
    reset_scene(); root = rk.new_empty("RockArch_02", None)
    main = part("Arch_Main", "EnvRockWarm", root, 1); buttress = part("Arch_Buttress", "EnvRockDark", root, 1)
    crest = part("Arch_Crest", "EnvRockPale", root); glow = part("Arch_Glow", "EnvCrystalAmber", root); detail = part("Arch_Detail", "EnvRockMid", root)
    # Более узкая и высокая арка: опоры x=±13.8, свод 18.5 м, просвет > 12 м.
    path = [(-14.4, -3.2, 0.0), (-14.9, 3.2, -0.2), (-13.4, 9.6, 0.0), (-9.6, 15.2, 0.2), (-4.6, 18.2, 0.0), (0.0, 19.2, 0.0),
            (4.6, 18.2, 0.0), (9.6, 15.2, -0.2), (13.4, 9.6, 0.0), (14.9, 3.2, 0.2), (14.4, -3.2, 0.0)]
    main.tube(path, 3.1, sides=12, per_seg=5, caps=True, radius_fn=lambda t: 3.35 - 0.45 * math.sin(t * math.pi) + 0.22 * math.sin(t * 25.0 + 1.0))
    for sx in (-1, 1):
        buttress.sphere((sx * 14.9, 2.2, 0.0), 4.1, (1.0, 1.4, 1.25), rot=(0, sx * 15, sx * 8), seg=16, rings=9)
        buttress.box((sx * 12.9, 7.0, 0.5), (2.7, 8.5, 4.2), rot=(0, sx * 8, sx * -11), bevel=0.55, seg=3, taper=(0.72, 0.5))
        detail.sphere((sx * 12.5, 0.40, -2.5), 1.35, (1.25, 0.8, 1.05), rot=(0, sx * 22, 0), seg=12, rings=7)
        detail.sphere((sx * 13.1, 0.30, 2.7), 1.15, (1.2, 0.7, 1.0), rot=(0, sx * 40, 0), seg=12, rings=7)
    # Наклонные каменные «перья» на гребне.
    for k in range(4):
        x = -5.4 + k * 3.6; y = 19.8 + 0.8 * math.sin(k * 1.4)
        crest.box((x, y, 0.2 * math.sin(k)), (2.4, 5.4, 2.2), rot=(10 * math.sin(k), k * 22 - 30, 18 * math.cos(k * 1.3)), bevel=0.5, seg=3, taper=(0.75, 0.55))
    for sx in (-1, 1):
        for k, (gy, gz, gl) in enumerate([(5.8, -1.4, 1.5), (9.2, 1.3, 1.8), (12.2, -1.0, 1.7)]):
            crystal_prism(glow, (sx * 10.25, gy, gz), gl, 0.32, rot=(8 * sx, sx * (24 + k * 6), sx * (14 - k * 6)))
            crystal_prism(glow, (sx * 10.6, gy + 0.3, gz + 0.6 * sx), gl * 0.65, 0.23, rot=(-8 * sx, sx * 32, sx * (-12 + k * 4)))
        crystal_prism(glow, (sx * 6.6, 17.4, 1.2), 1.7, 0.27, rot=(10, sx * 24, sx * 28))
    crystal_prism(glow, (-0.4, 15.9, 1.3), 1.9, 0.29, rot=(6, 20, 26))
    crystal_prism(glow, (0.5, 15.4, -1.2), 1.65, 0.26, rot=(-8, -18, -24))
    crystal_prism(glow, (0.1, 16.0, 0.1), 2.1, 0.30, rot=(0, 14, 0))
    obs = finish([main, buttress, crest, glow, detail])
    displace(obs[0], 0.26, 2.4); displace(obs[1], 0.30, 2.2)
    export("RockArch_02")

def build_rock_tunnel_01():
    reset_scene(); root = rk.new_empty("RockTunnel_01", None)
    left = part("Tunnel_L", "EnvRockDark", root, 1); right = part("Tunnel_R", "EnvRockMid", root, 1)
    top = part("Tunnel_Top", "EnvRockDark", root, 1); detail = part("Tunnel_Detail", "EnvRockWarm", root)
    glow = part("Tunnel_Glow", "EnvCrystalViolet", root); crest = part("Tunnel_Crest", "EnvRockPale", root)
    # Четыре сводчатых ребра-кольца вдоль Z; внутренний проём ~8×8.5 м (безопасно для броневика).
    for zi in (-8.4, -2.8, 2.8, 8.4):
        path = [(-11.5, -2.6, zi), (-11.8, 2.6, zi), (-10.5, 6.9, zi), (-7.5, 10.3, zi), (-3.0, 12.0, zi), (0.0, 12.4, zi),
                (3.0, 12.0, zi), (7.5, 10.3, zi), (10.5, 6.9, zi), (11.8, 2.6, zi), (11.5, -2.6, zi)]
        (left if zi < 0 else right).tube(path, 2.45, sides=9, per_seg=4, caps=True, radius_fn=lambda t: 2.45 + 0.22 * math.sin(t * 13.0 + zi))
    # Наружные стены и кровля, закрывающие промежутки между рёбрами (снаружи проёма).
    for k in range(4):
        z = -7.1 + k * 4.75
        left.sphere((-11.2, 2.6, z), 3.9, (0.95, 1.55, 1.05), rot=(0, 12, 8), seg=14, rings=8)
        right.sphere((11.2, 2.6, z), 3.9, (0.95, 1.55, 1.05), rot=(0, -12, -8), seg=14, rings=8)
        top.sphere((0.0, 13.8, z), 3.8, (2.9, 0.85, 1.05), rot=(0, k * 9, 0), seg=16, rings=8)
    for k in range(5):
        crest.sphere((-6.5 + k * 3.25, 15.8 + 0.7 * math.sin(k * 1.6), 0.4 * math.sin(k * 2.3)), 2.1, (1.25, 0.8, 1.45), rot=(0, k * 28, 6), seg=12, rings=7)
    # Угловатые скальные плиты и зубцы снаружи — тоннель выглядит сложенным из породы, а не гладким кольцом.
    for k in range(7):
        z = -9.2 + k * 3.05; sx = 1 if k % 2 == 0 else -1
        crest.box((sx * 6.2, 14.3 + 0.7 * math.sin(k * 1.4), z), (4.2, 3.4, 3.6), rot=(12 * math.sin(k), sx * 22, sx * (24 - k * 5)), bevel=0.42, seg=3, taper=(0.6, 0.42))
        crest.box((sx * 0.8, 16.0 + 0.5 * math.cos(k * 1.7), z + 0.8), (3.4, 3.2, 3.2), rot=(10 * math.cos(k), -sx * 16, sx * 8), bevel=0.4, seg=3, taper=(0.62, 0.4))
        detail.box((sx * (12.4 + 0.6 * math.sin(k)), 3.6 + 1.1 * (k % 3), z), (2.6, 4.2, 3.4), rot=(10 * math.sin(k), sx * 18, sx * 20), bevel=0.4, seg=2, taper=(0.62, 0.42))
    # Светящиеся кристаллы вдоль стен внутри (у краёв проёма, не мешают проезду).
    for z in (-7.0, -2.4, 2.2, 6.8):
        sx = 1 if int(abs(z) * 10) % 2 == 0 else -1
        crystal_prism(glow, (-8.05 if sx < 0 else 8.05, 4.6 + 0.8 * math.sin(z), z), 1.35, 0.24, rot=(10, 35 * (1 if sx < 0 else -1), -20 * sx))
        crystal_prism(glow, (-8.35 if sx < 0 else 8.35, 3.6 + 0.5 * math.cos(z), z + 1.1), 1.1, 0.20, rot=(-8, 30 * (1 if sx < 0 else -1), 22 * sx))
    for k in range(5):
        detail.sphere((13.6 if k % 2 == 0 else -13.6, 0.4, -7.0 + k * 3.3), 1.15, (1.2, 0.75, 1.0), rot=(0, k * 32, 0), seg=11, rings=6)
    obs = finish([left, right, top, detail, glow, crest])
    displace(obs[0], 0.42, 1.5); displace(obs[1], 0.42, 1.5); displace(obs[2], 0.42, 1.7)
    export("RockTunnel_01")

def build_cliff_wall_01():
    reset_scene(); root = rk.new_empty("CliffWall_01", None)
    main = part("Wall_Main", "EnvRockDark", root, 1); ledge = part("Wall_Ledge", "EnvRockMid", root, 1); crest = part("Wall_Crest", "EnvRockPale", root)
    glow = part("Wall_Glow", "EnvCrystalViolet", root); detail = part("Wall_Detail", "EnvRockWarm", root)
    # Локально: внутренняя грань у x≈0 (дорога со стороны -X), стена уходит в +X; длина по Z ~30 м; нависание на y>10.5 (до x≈-2.3).
    main.box((6.2, 10.0, 0.0), (11.2, 22.0, 29.0), bevel=1.4, seg=3, taper=(0.10, 0.20))
    main.box((2.6, 14.8, -4.5), (7.4, 10.5, 12.5), rot=(0, 0, 8), bevel=1.1, seg=3)
    main.box((2.4, 15.2, 6.0), (7.0, 10.0, 12.0), rot=(0, 0, 10), bevel=1.1, seg=3)
    # Нависающие уступы (только выше 11 м).
    ledge.box((-0.7, 13.2, -6.5), (6.2, 4.4, 10.5), rot=(0, 8, -6), bevel=0.85, seg=3)
    ledge.box((-0.5, 14.0, 5.0), (5.8, 4.0, 11.0), rot=(0, -6, -8), bevel=0.85, seg=3)
    ledge.box((3.2, 6.0, -9.0), (4.2, 8.0, 7.0), rot=(0, 14, 14), bevel=0.7, seg=3)
    ledge.box((3.0, 5.5, 9.5), (4.0, 7.5, 7.0), rot=(0, -14, 12), bevel=0.7, seg=3)
    # Зубчатый гребень разной высоты.
    for k in range(6):
        z = -12.5 + k * 5.0; h = 23.0 + 4.5 * math.sin(k * 1.7 + 0.4) + 1.2 * (k % 2)
        crest.sphere((6.8 + 1.2 * math.sin(k * 2.2), h, z), 2.8, (1.25, 1.55 + 0.3 * (k % 2), 1.2), rot=(0, k * 37, 9 * math.cos(k)), seg=13, rings=8)
        detail.sphere((2.8 + 1.0 * (k % 3), 19.0 + 1.6 * math.sin(k * 1.3), z + 1.2), 1.9, (1.25, 0.9, 1.2), rot=(0, k * 24, 12), seg=11, rings=6)
    # Угловатые скальные пластины и рёбра на обращённой к дороге грани (слоистый базальт).
    for (y, z, sx, sy) in [(6.0, -9.0, 2.2, 5.4), (8.5, -1.2, 2.4, 6.0), (5.4, 7.2, 2.0, 5.0), (10.6, 3.6, 2.4, 5.6), (12.8, -10.2, 2.6, 4.8), (13.8, 9.6, 2.6, 4.6), (17.2, -3.0, 3.4, 5.8)]:
        crest.box((0.35, y, z), (sx, sy, 4.8), rot=(0, 0, 7 + 4 * math.sin(z)), bevel=0.36, seg=3, taper=(0.42, 0.30))
    # Светящиеся кристаллические жилы на внутренней грани стены и на козырьке (видны с дороги).
    for (x, y, z, s) in [(0.15, 4.0, -8.6, 2.0), (0.15, 6.0, 4.2, 2.2), (0.15, 3.2, 0.6, 1.7), (0.15, 7.2, -3.0, 2.1), (0.15, 5.0, 9.8, 1.9), (-1.25, 12.2, -4.6, 2.0), (-1.05, 13.4, 5.8, 2.1), (-1.10, 11.6, 0.4, 1.8)]:
        crystal_prism(glow, (x, y, z), s, 0.32, rot=(12, 26, 22))
        crystal_prism(glow, (x - 0.12, y - 0.30, z + 0.85), s * 0.70, 0.23, rot=(-10, -24, -18))
    for k in range(5):
        detail.sphere((0.9 + 0.6 * (k % 2), 0.5, -11.0 + k * 5.4), 1.25, (0.95, 0.8, 1.0), rot=(0, k * 30, 0), seg=11, rings=6)
    obs = finish([main, ledge, crest, glow, detail])
    displace(obs[0], 0.65, 2.2); displace(obs[1], 0.55, 2.0)
    export("CliffWall_01")

def build_cliff_wall_02():
    reset_scene(); root = rk.new_empty("CliffWall_02", None)
    main = part("Wall_Main", "EnvRockMid", root, 1); ledge = part("Wall_Ledge", "EnvRockWarm", root, 1); crest = part("Wall_Crest", "EnvRockPale", root)
    glow = part("Wall_Glow", "EnvCrystalAmber", root); detail = part("Wall_Detail", "EnvRockDark", root)
    main.box((5.8, 8.2, 0.0), (10.4, 18.0, 27.0), bevel=1.3, seg=3, taper=(0.12, 0.22))
    main.box((2.4, 10.8, -5.0), (6.8, 8.0, 10.5), rot=(0, 0, 9), bevel=1.0, seg=3)
    main.box((2.2, 11.4, 5.8), (6.4, 8.5, 11.5), rot=(0, 0, 11), bevel=1.0, seg=3)
    ledge.box((-0.9, 10.8, -7.0), (5.4, 3.6, 9.0), rot=(0, 9, -8), bevel=0.8, seg=3)
    ledge.box((-0.7, 11.4, 4.2), (5.2, 3.4, 10.0), rot=(0, -7, -9), bevel=0.8, seg=3)
    ledge.box((3.0, 4.8, 9.0), (3.8, 7.0, 6.5), rot=(0, -12, 13), bevel=0.65, seg=3)
    for k in range(5):
        z = -10.5 + k * 5.4; h = 19.2 + 3.4 * math.sin(k * 1.8 + 1.1) + 1.0 * (k % 2)
        crest.sphere((6.3 + 1.1 * math.sin(k * 2.0), h, z), 2.6, (1.25, 1.4 + 0.3 * (k % 2), 1.2), rot=(0, k * 29, 10 * math.cos(k)), seg=12, rings=7)
        detail.sphere((2.6 + 0.8 * (k % 2), 15.2 + 1.5 * math.sin(k * 1.2), z + 1.0), 1.7, (1.2, 0.9, 1.15), rot=(0, k * 22, 10), seg=11, rings=6)
    for (y, z, sx, sy) in [(5.4, -8.0, 2.1, 5.0), (7.4, 1.0, 2.3, 5.6), (4.8, 7.6, 1.9, 4.6), (9.6, 5.2, 2.2, 5.2), (11.2, -9.0, 2.4, 4.4), (12.0, 8.4, 2.4, 4.4)]:
        crest.box((0.30, y, z), (sx, sy, 4.6), rot=(0, 0, 7 + 4 * math.sin(z + 1.0)), bevel=0.34, seg=3, taper=(0.42, 0.30))
    for (x, y, z, s) in [(0.12, 3.6, -7.2, 1.9), (0.12, 5.8, 4.8, 2.1), (0.12, 2.9, 1.2, 1.65), (0.12, 6.8, -2.4, 2.0), (-1.35, 9.6, 5.6, 1.9), (-1.15, 10.4, -4.2, 1.85)]:
        crystal_prism(glow, (x, y, z), s, 0.30, rot=(-10, 24, 18))
        crystal_prism(glow, (x - 0.12, y - 0.32, z - 0.75), s * 0.68, 0.22, rot=(12, -20, -18))
    for k in range(5):
        detail.sphere((0.8 + 0.6 * (k % 2), 0.45, -10.0 + k * 5.0), 1.15, (0.95, 0.75, 1.0), rot=(0, k * 26, 0), seg=11, rings=6)
    obs = finish([main, ledge, crest, glow, detail])
    displace(obs[0], 0.58, 2.0); displace(obs[1], 0.48, 1.8)
    export("CliffWall_02")

def build_rock_bridge_01():
    reset_scene(); root = rk.new_empty("RockBridge_01", None)
    main = part("Bridge_Main", "EnvRockDark", root, 1); top = part("Bridge_Top", "EnvRockMid", root, 1); crest = part("Bridge_Crest", "EnvRockPale", root)
    glow = part("Bridge_Glow", "EnvCrystalCyan", root); detail = part("Bridge_Detail", "EnvRockWarm", root)
    # Природный мост через дорогу: опоры x≈±17, просвет в центре > 11 м, толщина вдоль Z ~8 м.
    path = [(-18.0, -4.0, 0.0), (-18.4, 2.0, 0.3), (-17.2, 8.0, 0.0), (-12.8, 13.4, -0.2), (-7.0, 15.8, 0.1), (0.0, 16.8, 0.0),
            (7.0, 15.8, -0.1), (12.8, 13.4, 0.2), (17.2, 8.0, 0.0), (18.4, 2.0, -0.3), (18.0, -4.0, 0.0)]
    main.tube(path, 2.95, sides=12, per_seg=5, caps=True, radius_fn=lambda t: 3.15 - 0.35 * math.sin(t * math.pi) + 0.2 * math.sin(t * 25.0))
    # Плоская верхняя площадка-настил из сросшихся глыб и зубчатые выступы.
    for k in range(6):
        x = -12.2 + k * 4.9; y = 16.6 + 0.45 * math.sin(k * 1.6)
        top.sphere((x, y, 0.5 * math.sin(k * 2.1)), 2.15, (1.55, 0.55, 1.45), rot=(6 * math.sin(k), k * 31, 0), seg=13, rings=7)
    for k in range(5):
        x = -9.6 + k * 4.8; y = 18.5 + 0.9 * math.sin(k * 1.9 + 0.6)
        crest.box((x, y, 1.6 * math.sin(k * 1.7)), (2.0, 3.6, 2.2), rot=(8 * math.sin(k), k * 26, 14 * math.cos(k)), bevel=0.42, seg=2, taper=(0.72, 0.58))
    for sx in (-1, 1):
        detail.sphere((sx * 15.2, 1.2, 2.2), 3.0, (1.0, 1.15, 1.1), rot=(0, sx * 18, sx * 5), seg=13, rings=8)
        detail.sphere((sx * 15.6, 0.8, -2.6), 2.6, (1.0, 1.05, 1.05), rot=(0, sx * 30, -sx * 5), seg=12, rings=7)
        for k in range(3):
            crystal_prism(glow, (sx * (4.6 + k * 2.4), 13.4 - k * 0.35, 3.15), 1.35 + 0.2 * k, 0.24, rot=(14, sx * 26, -sx * 20))
            crystal_prism(glow, (sx * (5.6 + k * 2.3), 13.8 - k * 0.3, -3.15), 1.25 + 0.15 * k, 0.22, rot=(-14, sx * 24, sx * 18))
    crystal_prism(glow, (0.0, 14.2, 3.35), 1.65, 0.27, rot=(16, 14, 0))
    crystal_prism(glow, (0.0, 14.4, -3.35), 1.5, 0.25, rot=(-16, -12, 0))
    for sx in (-1, 1):
        crystal_prism(glow, (sx * 9.0, 11.9, 0.0), 1.5, 0.24, rot=(0, sx * 20, sx * 38))
    obs = finish([main, top, crest, glow, detail])
    displace(obs[0], 0.42, 1.8); displace(obs[1], 0.35, 1.6)
    export("RockBridge_01")

# =====================================================================================
# 5) ДАЛЬНИЕ ОРИЕНТИРЫ: гигантские шпили, упавший орбитальный модуль, огромное кратерное кольцо
# =====================================================================================
def build_vista_spire_01():
    reset_scene(); root = rk.new_empty("VistaSpire_01", None)
    main = part("Spire_Main", "EnvRockDark", root, 1); ledge = part("Spire_Ledge", "EnvRockMid", root, 1); blades = part("Spire_Blades", "EnvRockPale", root)
    glow = part("Spire_Glow", "EnvCrystalCyan", root); detail = part("Spire_Detail", "EnvRockWarm", root)
    # Витой шпиль высотой ~56 м с расширяющимся основанием.
    pts = [(0.0, -4.0, 0.0), (1.5, 6.0, 0.8), (-1.0, 16.0, -1.2), (2.2, 27.0, 1.5), (-0.8, 38.0, -0.6), (1.2, 48.0, 0.4), (0.2, 57.0, 0.0)]
    main.tube(pts, 5.0, sides=12, per_seg=5, caps=True, radius_fn=lambda t: 6.4 * (1.0 - t) ** 0.85 + 0.55 + 0.35 * math.sin(t * 19.0))
    # Основание-скала с контрфорсами.
    for k in range(6):
        a = k * 1.05 + 0.2; r = 7.2 + 1.2 * (k % 2); hgt = 7.5 + 2.5 * (k % 3)
        main.sphere((math.cos(a) * r, hgt * 0.45 - 2.0, math.sin(a) * r), 4.0, (1.0, hgt / 6.5, 1.05), rot=(0, k * 30, 8 * math.sin(k)), seg=14, rings=8)
    # Асимметричные торчащие скальные «пластины» вдоль ствола.
    for k in range(7):
        t = 0.18 + k * 0.115; y = -2.0 + t * 58.0; ang = k * 1.25 + 0.4; r = 3.0 * (1 - t) + 1.4
        blades.box((math.cos(ang) * r, y, math.sin(ang) * r), (2.2 * (1 - 0.4 * t), 9.0 - 3.5 * t, 5.6 * (1 - 0.5 * t)), rot=(12 * math.sin(k), -math.degrees(ang) + 25, 14 * math.cos(k)), bevel=0.55, seg=3, taper=(0.55, 0.35))
        if k % 2 == 0:
            ledge.sphere((math.cos(ang + 1.5) * (r + 1.2), y + 1.5, math.sin(ang + 1.5) * (r + 1.2)), 2.4, (1.25, 0.65, 1.05), rot=(0, k * 41, 10), seg=12, rings=7)
    # Светящиеся кристальные жилы на стволе (видны в тумане).
    for k in range(8):
        t = 0.16 + k * 0.095; y = -1.0 + t * 55.0; ang = k * 1.9 + 0.5; r = 2.6 * (1 - t) + 1.6
        crystal_prism(glow, (math.cos(ang) * r, y, math.sin(ang) * r), 2.2 - 0.8 * t, 0.42, rot=(14, -math.degrees(ang), 16))
    for k in range(5):
        a = k * 1.25 + 0.5; detail.sphere((math.cos(a) * 8.4, 0.8, math.sin(a) * 8.4), 2.1, (1.25, 0.8, 1.05), rot=(0, k * 37, 0), seg=11, rings=6)
    # Сквозное кольцо-просвет в верхней части (узнаваемый силуэт).
    main.torus((0.2, 42.0, 0.1), 4.3, 1.35, axis='Y', major=24, minor=9, scale=(1.0, 1.0, 1.25), rot=(8, 0, 6))
    obs = finish([main, ledge, blades, glow, detail])
    displace(obs[0], 0.55, 4.0)
    export("VistaSpire_01")

def build_vista_spire_02():
    reset_scene(); root = rk.new_empty("VistaSpire_02", None)
    main = part("Spire_Main", "EnvRockWarm", root, 1); ledge = part("Spire_Ledge", "EnvRockDark", root, 1); blades = part("Spire_Blades", "EnvRockPale", root)
    glow = part("Spire_Glow", "EnvCrystalViolet", root); crystal = part("Spire_Crystals", "EnvCrystalAmber", root); detail = part("Spire_Detail", "EnvRockMid", root)
    # Два изогнутых рога-шпиля, растущих из общего основания (высоты ~48 и ~62 м).
    for (sx, h, bend) in [(-1, 50.0, -5.0), (1, 64.0, 6.5)]:
        pts = [(sx * 5.0, -4.0, 0.0), (sx * 7.0, h * 0.15, 1.0), (sx * (7.0 + bend * 0.35), h * 0.38, -0.8), (sx * (6.0 + bend * 0.7), h * 0.64, 0.8), (sx * (5.0 + bend), h * 0.86, -0.4), (sx * (4.6 + bend * 1.15), h, 0.0)]
        main.tube(pts, 4.2, sides=12, per_seg=5, caps=True, radius_fn=lambda t, h=h: 5.2 * (1.0 - t) ** 0.8 + 0.45 + 0.3 * math.sin(t * 17.0 + h))
        for k in range(3):
            t = 0.3 + k * 0.22; y = t * h; x = sx * (6.0 + bend * t * 0.9); r = 2.2 * (1 - t) + 1.2; ang = k * 1.7 + sx
            blades.box((x + math.cos(ang) * r, y, math.sin(ang) * r), (1.8 * (1 - 0.3 * t), 7.5 - 2.5 * t, 4.4 * (1 - 0.35 * t)), rot=(10 * math.sin(k), -math.degrees(ang), 14 * math.cos(k)), bevel=0.5, seg=3, taper=(0.55, 0.35))
        for k in range(4):
            t = 0.22 + k * 0.17; y = t * h; x = sx * (6.2 + bend * t * 0.8); ang = k * 2.1 + sx * 0.5
            crystal_prism(glow, (x + math.cos(ang) * 2.0, y, math.sin(ang) * 2.0), 1.9 - 0.5 * t, 0.36, rot=(12, -math.degrees(ang), 16))
    # Крупное основание и кристальная друза у подножия.
    for k in range(5):
        a = k * 1.26 + 0.3; r = 8.5 + 1.5 * (k % 2)
        main.sphere((math.cos(a) * r * 0.75, 2.6 + 1.2 * (k % 2), math.sin(a) * r * 0.75), 4.6, (1.0, 1.15, 1.0), rot=(0, k * 31, 6), seg=14, rings=8)
        detail.sphere((math.cos(a + 0.6) * 10.5, 0.8, math.sin(a + 0.6) * 10.5), 2.2, (1.2, 0.8, 1.05), rot=(0, k * 29, 0), seg=11, rings=6)
    for k in range(6):
        a = k * 1.05 + 0.1; r = 2.2 + 0.8 * (k % 3)
        crystal_prism(crystal, (math.cos(a) * r, 3.2 + 1.1 * (k % 2), math.sin(a) * r), 5.2 + 1.8 * (k % 3), 0.72, rot=(12, -math.degrees(a), 14))
    ledge.torus((0.0, 11.5, 0.0), 7.2, 1.5, axis='Y', major=26, minor=9, scale=(1.15, 1.0, 1.05))
    obs = finish([main, ledge, blades, glow, crystal, detail])
    displace(obs[0], 0.5, 3.8); displace(obs[1], 0.35, 2.6)
    export("VistaSpire_02")

def build_fallen_orbital_module():
    reset_scene(); root = rk.new_empty("FallenOrbitalModule", None)
    hull = part("Hull", "EnvMetalRust", root, 1); hull_dark = part("Hull_Dark", "EnvMetalDark", root); panels = part("SolarPanels", "EnvOrangeEnamel", root)
    frame = part("Frame", "EnvMetalSteel", root); glass = part("Windows", "EnvScreenDark", root); lights = part("Lights", "EnvLampAmber", root)
    hazard = part("Hazard", "EnvHazardYellow", root); detail = part("Detail", "EnvMetalRust", root); glow = part("ReactorGlow", "EnvGlowEmerald", root)
    # Огромный рухнувший орбитальный модуль (~95 м в длину, ~45 м в размахе): корпус лежит под углом, нос зарыв в грунт.
    tilt = (10.0, 14.0, -13.0)
    hull.cyl((-12.0, 8.0, 0.0), 7.2, 46.0, axis='X', seg=20, bevel=1.2, bseg=3, rot=tilt)
    hull_dark.cyl((-38.0, 5.2, 2.0), 5.6, 18.0, axis='X', seg=18, bevel=1.0, bseg=3, rot=(10, 18, -16), radius2=4.4)
    hull.cyl((8.5, 10.2, -1.0), 6.4, 22.0, axis='X', seg=20, bevel=1.1, bseg=3, rot=(10, 10, -11), radius2=5.2)
    hull_dark.cyl((22.0, 12.2, -2.0), 4.6, 12.0, axis='X', seg=18, bevel=0.9, bseg=3, rot=(10, 8, -10), radius2=3.4)
    # Силовые шпангоуты и разломанная обшивка.
    for x in (-28.0, -16.0, -4.0, 8.0, 18.0):
        t = (x + 28.0) / 56.0; y = 7.0 + t * 5.2; z = -t * 1.5
        frame.torus((x, y, z), 7.1 - 2.2 * t, 0.55, axis='X', major=24, minor=8, scale=(1.0, 1.0, 0.96), rot=(10, 12, -12))
    for k in range(6):
        a = k * 1.05 + 0.3; x = -26.0 + k * 8.4; y = 8.4 + (x + 28.0) / 56.0 * 4.2
        hull_dark.box((x, y + math.cos(a) * 5.4, math.sin(a) * 6.5), (4.8, 1.5, 7.6), rot=(10, 12, -12 + 18 * math.sin(k)), bevel=0.35, seg=2)
    # Оторванное крыло с солнечными панелями (парит/лежит рядом).
    wing = Runtime_part = part("Wing", "EnvMetalDark", root, 0)
    wing.box((6.0, 13.0, 21.0), (26.0, 1.1, 9.5), rot=(18, 12, -24), bevel=0.35, seg=2)
    wing.box((-9.0, 10.5, 27.0), (20.0, 0.9, 8.0), rot=(26, 22, -18), bevel=0.35, seg=2)
    for k in range(4):
        panels.box((-4.0 + k * 6.2, 13.8 + k * 0.2, 22.5 + k * 0.6), (5.4, 0.22, 8.8), rot=(18, 12, -24), bevel=0.12, seg=2)
    panels.box((-16.0, 12.4, 28.6), (10.8, 0.24, 7.6), rot=(26, 22, -18), bevel=0.12, seg=2)
    # Сопла двигателей, антенны и обломки.
    for k in range(3):
        a = (k - 1) * 1.15; y = 10.2 + math.sin(a) * 3.0; z = -2.0 + math.cos(a) * 5.0
        hull_dark.cyl((28.5, y, z), 2.2, 6.0, axis='X', seg=16, bevel=0.4, bseg=2, rot=(10, 10, -10), radius2=1.6)
        detail.torus((31.4, y, z), 1.75, 0.35, axis='X', major=18, minor=7, rot=(10, 10, -10))
    frame.tube([(14.0, 15.5, -2.0), (16.0, 23.0, -1.5), (19.0, 30.0, -0.5)], 0.35, sides=9, per_seg=4, caps=True, radius_fn=lambda t: 0.4 - 0.25 * t)
    detail.sphere((19.0, 30.5, -0.5), 1.1, (1.0, 0.85, 1.0), seg=14, rings=8)
    glow.torus((22.0, 12.2, -2.0), 3.4, 0.38, axis='X', major=22, minor=8, rot=(10, 8, -10))
    for k in range(7):
        x = -34.0 + k * 9.2; t = (x + 34.0) / 62.0; y = 5.0 + t * 7.0
        if k % 2 == 0: lights.box((x, y + 1.2, -6.4), (1.3, 0.55, 0.25), rot=(10, 12, -12), bevel=0.1, seg=2)
        glass.box((x + 2.4, y + 0.3, -5.9), (3.1, 1.2, 0.25), rot=(10, 12, -12), bevel=0.12, seg=2)
    hazard.box((-8.0, 13.6, -4.8), (14.0, 0.5, 2.0), rot=(10, 12, -12), bevel=0.12, seg=2)
    hazard.box((18.0, 15.6, -4.0), (7.0, 0.45, 1.6), rot=(10, 12, -12), bevel=0.12, seg=2)
    for k in range(10):
        a = k * 1.15; r = 15.0 + 7.0 * (k % 3) / 2.0
        detail.sphere((math.cos(a) * r + 2.0, 1.0 + 0.8 * (k % 3), math.sin(a) * r * 0.8), 1.3 + 0.5 * (k % 2), (1.3, 0.75, 1.05), rot=(0, k * 33, 8), seg=11, rings=6)
    obs = finish([hull, hull_dark, panels, frame, glass, lights, hazard, detail, glow, wing])
    displace(obs[0], 0.45, 4.5); displace(obs[1], 0.35, 3.0)
    export("FallenOrbitalModule")

def build_crater_ring_01():
    reset_scene(); root = rk.new_empty("CraterRing_01", None)
    stones = part("Ring_Stones", "EnvRockDark", root, 1); spikes = part("Ring_Spikes", "EnvRockPale", root, 1)
    crystals = part("Ring_Crystals", "EnvCrystalCyan", root); rubble = part("Ring_Rubble", "EnvRockMid", root)
    glow = part("Ring_Glow", "EnvCrystalGlass", root); detail = part("Ring_Detail", "EnvRockWarm", root)
    # Огромное кратерное кольцо (радиус ~42 м, 16 мегалитов по кругу, 4 шпиля-стража и кристаллы).
    n = 16; R = 42.0
    for k in range(n):
        a = k * 2.0 * math.pi / n + 0.08 * math.sin(k * 2.3)
        x, z = math.cos(a) * R, math.sin(a) * R
        tall = 12.0 + 6.0 * math.sin(k * 1.9) ** 2 + (4.0 if k % 4 == 0 else 0.0)
        # Мегалит, наклонённый внутрь к центру кратера.
        inward = 10.0 + 4.0 * (k % 3)
        stones.box((x * 0.97, tall * 0.42, z * 0.97), (6.2 + 1.0 * (k % 2), tall, 5.4 + 0.8 * (k % 2)), rot=(8 * math.sin(k * 1.3), -math.degrees(a) + 90, inward * math.cos(k * 1.1)), bevel=0.9, seg=3, taper=(0.45, 0.35))
        stones.sphere((x, 1.6, z), 5.0 + 0.8 * (k % 3), (1.25, 0.85, 1.1), rot=(0, k * 37, 0), seg=13, rings=7)
        if k % 4 == 0:
            spikes.box((x * 0.91, tall + 6.0, z * 0.91), (4.4, 13.0, 4.0), rot=(6 * math.sin(k), -math.degrees(a) + 90, inward * 0.45), bevel=0.7, seg=3, taper=(0.7, 0.45))
            for j in range(3):
                aa = a + (j - 1) * 0.08
                crystal_prism(crystals, (math.cos(aa) * R * 0.88, 9.5 + j * 2.5, math.sin(aa) * R * 0.88), 6.8 + 1.9 * (j % 2), 0.95, rot=(12, -math.degrees(aa), 16))
                crystal_prism(glow, (math.cos(aa) * R * 0.88, 9.5 + j * 2.5, math.sin(aa) * R * 0.88), 7.05 + 1.9 * (j % 2), 1.02, rot=(12, -math.degrees(aa), 16))
            rubble.sphere((x * 0.86, 2.2, z * 0.86), 4.6, (1.4, 0.55, 1.2), rot=(0, k * 27, 0), seg=13, rings=7)
        else:
            sponge_a = (k % 3) - 1
            detail.sphere((math.cos(a + 0.12) * R * 1.05, 1.2, math.sin(a + 0.12) * R * 1.05), 3.2, (1.2, 0.8, 1.05), rot=(0, k * 43, 0), seg=11, rings=6)
    for k in range(24):
        a = k * 1.33 + 0.2; r = R * (0.78 + 0.15 * ((k * 5) % 4) / 3.0)
        rubble.sphere((math.cos(a) * r, 0.8 + 0.4 * (k % 2), math.sin(a) * r), 2.2 + 1.0 * (k % 3) / 2.0, (1.25, 0.7, 1.05), rot=(0, k * 31, 6), seg=10, rings=6)
    obs = finish([stones, spikes, crystals, rubble, glow, detail])
    displace(obs[0], 0.55, 3.8); displace(obs[1], 0.45, 3.0)
    export("CraterRing_01")

if __name__ == "__main__":
    builders = [
        build_mushroom_tree_01, build_mushroom_tree_02, build_fern_01, build_fern_02, build_coral_growth_01, build_coral_growth_02, build_glow_bush_01,
        build_rock_boulder_01, build_rock_shard_01, build_pebble_cluster_01, build_crystal_sprout_01,
        build_rust_pipe_01, build_fallen_tower_01, build_concrete_slab_01, build_old_container_01, build_blink_beacon_01,
        build_rock_arch_01, build_rock_arch_02, build_rock_tunnel_01, build_cliff_wall_01, build_cliff_wall_02, build_rock_bridge_01,
        build_vista_spire_01, build_vista_spire_02, build_fallen_orbital_module, build_crater_ring_01,
    ]
    for b in builders:
        b()
    print("LUNAR_VISTA_ALL_OK", OUT_DIR, "models=", len(builders))
