# -*- coding: utf-8 -*-
# Генератор детализированных 3D-моделей ресурсов и лута Lunar Board (v0.69):
#   CrystalVein, CrystalShard, TechScrap, EnergyCell, AirFilter, Cassette, LootCrate, ProbeWreck
#   (+ IceChunk, PlankBundle, PolymerRoll — чтобы у всех придорожных ресурсов не осталось примитивов).
# Координаты — Unity-оси (X вправо, Y вверх, Z вперёд), метры. Ground-based ассеты (жила, осколок,
# техно-хлам, ящик, обломок зонда, лёд, доски, полимеры) имеют начало на грунте y=0; ручные
# приборы (EnergyCell, AirFilter, Cassette) — по центру для крепления в RightHandSocket.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_resources.py
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix, Euler
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Resources"))
os.makedirs(OUT_DIR, exist_ok=True)

# Материалы Res* создаются/настраиваются в LunarResourcesAssetSetup (PBR + GPU Instancing).
MAT_SPECS = {
    "ResCrystalTeal": ((0.12, 0.78, 0.88), 0.05, 0.28, (0.20, 1.25, 1.45), 1.0),
    "ResCrystalViolet": ((0.50, 0.24, 0.92), 0.05, 0.30, (0.85, 0.32, 1.55), 1.0),
    "ResCrystalGlass": ((0.35, 0.90, 1.00), 0.05, 0.12, (0.28, 0.95, 1.25), 0.34),
    "ResCrystalFracture": ((0.05, 0.17, 0.20), 0.20, 0.35, (0.05, 0.42, 0.50), 1.0),
    "ResCrystalDeep": ((0.08, 0.28, 0.36), 0.10, 0.32, (0.06, 0.55, 0.68), 1.0),
    "ResIceBlue": ((0.45, 0.78, 0.92), 0.05, 0.24, (0.10, 0.34, 0.52), 1.0),
    "ResIceGlass": ((0.60, 0.88, 1.00), 0.03, 0.10, (0.14, 0.42, 0.66), 0.38),
    "ResRockDark": ((0.15, 0.13, 0.21), 0.12, 0.72, None, 1.0),
    "ResRockMid": ((0.27, 0.24, 0.34), 0.10, 0.74, None, 1.0),
    "ResMetalRust": ((0.42, 0.24, 0.14), 0.35, 0.62, None, 1.0),
    "ResMetalDark": ((0.10, 0.11, 0.14), 0.45, 0.46, None, 1.0),
    "ResMetalSteel": ((0.42, 0.44, 0.47), 0.60, 0.34, None, 1.0),
    "ResCopper": ((0.78, 0.36, 0.16), 0.85, 0.30, None, 1.0),
    "ResGoldFoil": ((0.76, 0.56, 0.18), 0.75, 0.28, None, 1.0),
    "ResCircuitGreen": ((0.04, 0.22, 0.14), 0.20, 0.42, None, 1.0),
    "ResCircuitGold": ((0.85, 0.65, 0.22), 0.80, 0.35, None, 1.0),
    "ResRubber": ((0.03, 0.03, 0.035), 0.00, 0.78, None, 1.0),
    "ResPlasticBeige": ((0.62, 0.58, 0.48), 0.05, 0.42, None, 1.0),
    "ResPlasticDark": ((0.07, 0.08, 0.10), 0.10, 0.42, None, 1.0),
    "ResOrangeEnamel": ((0.88, 0.34, 0.08), 0.15, 0.38, None, 1.0),
    "ResOrangeDark": ((0.55, 0.20, 0.06), 0.15, 0.44, None, 1.0),
    "ResHazardYellow": ((0.82, 0.60, 0.18), 0.20, 0.42, None, 1.0),
    "ResLampAmber": ((1.00, 0.62, 0.25), 0.00, 0.25, (2.20, 1.00, 0.25), 1.0),
    "ResLampCyan": ((0.40, 0.92, 1.00), 0.00, 0.25, (0.45, 1.35, 1.80), 1.0),
    "ResLampRed": ((1.00, 0.30, 0.20), 0.00, 0.28, (1.35, 0.28, 0.14), 1.0),
    "ResLampGreen": ((0.30, 1.00, 0.50), 0.00, 0.25, (0.25, 1.40, 0.55), 1.0),
    "ResScreenDark": ((0.02, 0.05, 0.06), 0.15, 0.22, None, 1.0),
    "ResSolarBlue": ((0.04, 0.12, 0.36), 0.45, 0.25, None, 1.0),
    "ResBatteryTeal": ((0.08, 0.42, 0.48), 0.35, 0.38, None, 1.0),
    "ResBatteryDark": ((0.08, 0.10, 0.13), 0.30, 0.32, None, 1.0),
    "ResTapeBrown": ((0.20, 0.11, 0.06), 0.00, 0.35, None, 1.0),
    "ResLabelCream": ((0.85, 0.80, 0.65), 0.00, 0.50, None, 1.0),
    "ResGlassDark": ((0.03, 0.06, 0.08), 0.10, 0.70, None, 1.0),
    "ResWood": ((0.48, 0.30, 0.14), 0.00, 0.70, None, 1.0),
    "ResPolymerBlue": ((0.12, 0.42, 0.68), 0.05, 0.36, None, 1.0),
}


def reset_scene():
    rk.setup_scene()
    for name, (col, metallic, rough, emission, alpha) in MAT_SPECS.items():
        rk.make_mat(name, col, metallic, rough, emission, 1.0 if emission is not None else 1.0, alpha)


def part(name, mat, parent, subsurf=0):
    p = rk.Part(name, mat, parent)
    if subsurf > 0:
        p.subsurf = int(subsurf)
    return p


def finish_parts(parts):
    obs = []
    for p in parts:
        ob = p.finish()
        if ob is not None:
            obs.append(ob)
    return obs


def export_fbx(name):
    path = os.path.join(OUT_DIR, name + ".fbx")
    rk.export_fbx(path)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    verts = sum(len(o.data.vertices) for o in meshes)
    tris = sum(sum(max(0, len(p.vertices) - 2) for p in o.data.polygons) for o in meshes)
    print("LUNAR_RESOURCE_MODEL", name, "meshes=", len(meshes), "verts=", verts, "tris=", tris, "size=", os.path.getsize(path))
    return path


def add_displace(ob, strength=0.04, size=0.28, name="RockDisplace"):
    if ob is None:
        return
    tex = bpy.data.textures.new(ob.name + "_DispTex", type='CLOUDS')
    tex.noise_scale = float(size)
    tex.noise_depth = 2
    mod = ob.modifiers.new(name, 'DISPLACE')
    mod.texture = tex
    mod.strength = float(strength)
    mod.mid_level = 0.5
    try:
        mod.texture_coords = 'LOCAL'
    except Exception:
        pass


def move_obj(ob, x, y, z):
    if ob is not None:
        ob.location = Vector((-x, y, z))  # Unity -> Blender зеркалирование X (как в Part.finish).


# =====================================================================================
# Кристаллы: гранёные призмы с фаской, оболочкой, внутренними трещинами и каменным основанием
# =====================================================================================
def crystal_prism(part_, length, radius, tip_frac=0.28, seg=6, rot=(0.0, 0.0, 0.0), waist=1.0):
    y0 = -length * 0.5
    y1 = length * 0.5
    ys = y1 - length * tip_frac
    profile = [
        (0.0, y0),
        (radius * 0.74, y0 + length * 0.025),
        (radius * 0.96, y0 + length * 0.085),
        (radius * 1.00 * waist, y0 + length * 0.30),
        (radius * 1.02, ys - length * 0.06),
        (radius * 0.94, ys),
        (radius * 0.60, ys + length * tip_frac * 0.52),
        (radius * 0.26, ys + length * tip_frac * 0.82),
        (0.0, y1),
    ]
    part_.lathe(profile, center=(0.0, 0.0, 0.0), axis='Y', seg=seg, rot=rot, cap=True)


def crystal_facets(part_, length, radius, seg=6, rot=(0.0, 0.0, 0.0), offset_angle=0.0):
    """Тонкие гранёные прожилки/сколы вдоль боковых граней (внутренние трещины, ловят свет)."""
    for k in range(seg):
        a = (k * 2.0 * math.pi / seg) + offset_angle
        ang = math.degrees(a)
        rr = radius * 0.80
        part_.box((math.sin(a) * rr, 0.0, math.cos(a) * rr), (radius * 0.10, length * 0.46, radius * 0.07),
                  rot=(rot[0], ang + rot[1], rot[2] + 6.0), bevel=radius * 0.025, seg=2)


def crystal_shell(part_, length, radius, tip_frac=0.28, seg=6, rot=(0.0, 0.0, 0.0), scale=1.055):
    crystal_prism(part_, length * 1.015, radius * scale, tip_frac=tip_frac, seg=seg, rot=rot)


def rock_base(root, radius=1.0, low=True, rock_mat="ResRockDark", strata_mat="ResRockMid"):
    rock = part("RockBase", rock_mat, root)
    strata = part("RockStrata", strata_mat, root)
    # Обточенные ветром валуны (Subdivision + Displace) — тяжёлое основание под друзой.
    for (c, r, sc, rot) in [
        ((0.0, 0.24, 0.0), 0.86, (1.42, 0.62, 1.28), (0, 12, 0)),
        ((0.86, 0.24, 0.36), 0.55, (1.28, 0.72, 1.15), (6, 30, 4)),
        ((-0.82, 0.22, -0.30), 0.58, (1.35, 0.68, 1.18), (-5, 18, -6)),
        ((0.10, 0.21, -0.86), 0.52, (1.28, 0.68, 1.10), (8, 48, 3)),
        ((-0.36, 0.20, 0.82), 0.48, (1.22, 0.66, 1.10), (3, 64, 8)),
        ((1.05, 0.16, -0.42), 0.34, (1.2, 0.75, 1.1), (4, 20, 0)),
        ((-1.02, 0.15, 0.50), 0.31, (1.2, 0.72, 1.05), (-4, 52, 0)),
    ]:
        rock.sphere((c[0] * radius, c[1] * (0.9 if low else 1.0) * radius, c[2] * radius), r * radius, sc, seg=22, rings=12, rot=rot)
    rock.subsurf = 1
    for (c, r, sc, rot) in [
        ((0.02, 0.52, 0.08), 0.55, (1.45, 0.16, 1.25), (0, 8, 2)),
        ((0.15, 0.76, -0.05), 0.42, (1.35, 0.14, 1.18), (0, 24, -4)),
        ((-0.08, 0.27, 0.15), 0.40, (1.35, 0.12, 1.25), (0, -12, 3)),
    ]:
        strata.sphere((c[0] * radius, c[1] * radius, c[2] * radius), r * radius, sc, seg=20, rings=10, rot=rot)
    strata.subsurf = 1
    for k in range(14):
        a = k * 2.399 + 0.4
        rad = (1.03 + 0.35 * ((k * 7) % 5) / 5.0) * radius
        strata.sphere((math.cos(a) * rad, 0.07 * radius + 0.015, math.sin(a) * rad), (0.09 + 0.05 * (k % 3)) * radius,
                      (1.3, 0.75, 1.1), seg=12, rings=8, rot=(0, k * 37, 0))
    return rock, strata


def build_crystal_vein():
    reset_scene()
    root = rk.new_empty("CrystalVein", None)
    rock, strata = rock_base(root, radius=1.0)

    # Центральный кристалл: основной ствол + два сросшихся более мелких ствола.
    core = part("Core", "ResCrystalTeal", root)
    crystal_prism(core, 2.35, 0.34, tip_frac=0.24, seg=6, rot=(0.0, 15.0, 0.0))
    crystal_prism(core, 1.35, 0.19, tip_frac=0.30, seg=6, rot=(0.0, 32.0, 12.0), waist=0.92)
    core_ob = core.finish()
    move_obj(core_ob, 0.0, 1.55, 0.0)

    # Полупрозрачная оболочка и внутренние светящиеся сколы/трещины — дочерние к Core.
    shell = part("CoreShell", "ResCrystalGlass", core_ob)
    crystal_shell(shell, 2.35, 0.34, tip_frac=0.24, seg=6, rot=(0.0, 15.0, 0.0))
    shell.finish()
    cracks = part("CoreFractures", "ResCrystalFracture", core_ob)
    crystal_facets(cracks, 2.35, 0.34, seg=6, rot=(0.0, 15.0, 0.0), offset_angle=0.3)
    cracks.finish()
    veins = part("CoreGlowVeins", "ResCrystalDeep", core_ob)
    for k in range(5):
        a = k * 1.2566 + 0.45
        veins.box((math.cos(a) * 0.275, -0.55 + k * 0.30, math.sin(a) * 0.275), (0.035, 0.34, 0.028),
                  rot=(10.0 * math.sin(a), -math.degrees(a), 8.0), bevel=0.010, seg=2)
    veins.finish()

    # Боковые отростки Shard_0..3 (прямые дочерние узлы модели — для откола CrystalVein).
    shard_specs = [
        ("Shard_0", "ResCrystalViolet", 1.55, 0.23, (10, 25, 14), (0.86, 1.22, 0.38)),
        ("Shard_1", "ResCrystalTeal", 1.32, 0.20, (-12, 85, -16), (-0.88, 1.12, 0.68)),
        ("Shard_2", "ResCrystalViolet", 1.08, 0.18, (14, 145, 12), (-0.50, 1.00, -0.82)),
        ("Shard_3", "ResCrystalTeal", 0.82, 0.15, (-16, 235, -10), (0.78, 0.92, -0.72)),
    ]
    for (nm, mat, length, radius, rot, loc) in shard_specs:
        sh = part(nm, mat, root)
        crystal_prism(sh, length, radius, tip_frac=0.34, seg=6, rot=rot)
        ob = sh.finish()
        move_obj(ob, loc[0], loc[1], loc[2])
        sh_shell = part(nm + "Shell", "ResCrystalGlass", ob)
        crystal_shell(sh_shell, length, radius, tip_frac=0.34, seg=6, rot=rot, scale=1.065)
        sh_shell.finish()
        sh_crack = part(nm + "Fractures", "ResCrystalFracture", ob)
        crystal_facets(sh_crack, length, radius, seg=6, rot=rot, offset_angle=0.2)
        sh_crack.finish()

    # Мелкие кристаллические друзы у самого основания (без отдельных коллайдеров/логики откола).
    spr2 = part("CrystalSprouts", "ResCrystalDeep", root)
    for k in range(7):
        a = k * 0.9 + 0.25
        rad = 1.05 + 0.10 * (k % 3)
        h = 0.35 + 0.14 * (k % 4)
        # Строим призму в локальном нуле, затем добавляем в общий Part через add_bm-совместимый трюк:
        # проще использовать box-палочку-грань для мелких друз (кристаллический обломок).
        spr2.box((math.cos(a) * rad, 0.10 + h * 0.32, math.sin(a) * rad),
                 (0.10, h, 0.10), rot=(18.0 * math.sin(a), k * 47.0, 16.0 * math.cos(a)),
                 bevel=0.028, seg=2, taper=(0.55, 0.55))
    spr2.finish()

    obs = finish_parts([rock, strata])
    add_displace(obs[0], 0.05, 0.26)
    export_fbx("CrystalVein")


def build_crystal_shard():
    reset_scene()
    root = rk.new_empty("CrystalShard", None)
    rock, strata = rock_base(root, radius=0.34)

    core = part("Core", "ResCrystalTeal", root)
    crystal_prism(core, 0.72, 0.15, tip_frac=0.28, seg=6, rot=(0.0, 12.0, 0.0))
    crystal_prism(core, 0.42, 0.085, tip_frac=0.30, seg=6, rot=(6.0, 34.0, 10.0))
    core_ob = core.finish()
    move_obj(core_ob, 0.0, 0.58, 0.0)

    shell = part("CoreShell", "ResCrystalGlass", core_ob)
    crystal_shell(shell, 0.72, 0.15, tip_frac=0.28, seg=6, rot=(0.0, 12.0, 0.0), scale=1.06)
    shell.finish()
    cracks = part("CoreFractures", "ResCrystalFracture", core_ob)
    crystal_facets(cracks, 0.72, 0.15, seg=6, rot=(0.0, 12.0, 0.0), offset_angle=0.4)
    cracks.finish()

    specs = [
        ("Shard_A", "ResCrystalViolet", 0.42, 0.085, (10, 90, 14), (0.20, 0.40, 0.08)),
        ("Shard_B", "ResCrystalTeal", 0.34, 0.072, (-12, 200, -16), (-0.17, 0.36, 0.12)),
        ("Shard_C", "ResCrystalViolet", 0.28, 0.060, (16, 290, 10), (-0.02, 0.32, -0.19)),
    ]
    for (nm, mat, length, radius, rot, loc) in specs:
        sh = part(nm, mat, root)
        crystal_prism(sh, length, radius, tip_frac=0.34, seg=6, rot=rot)
        ob = sh.finish()
        move_obj(ob, loc[0], loc[1], loc[2])
        sh_shell = part(nm + "Shell", "ResCrystalGlass", ob)
        crystal_shell(sh_shell, length, radius, tip_frac=0.34, seg=6, rot=rot, scale=1.07)
        sh_shell.finish()
        sh_crack = part(nm + "Fractures", "ResCrystalFracture", ob)
        crystal_facets(sh_crack, length, radius, seg=6, rot=rot, offset_angle=0.3)
        sh_crack.finish()

    # Мелкие кристальные зубцы на камне.
    small = part("CrystalBits", "ResCrystalDeep", root)
    for k in range(5):
        a = 1.1 + k * 1.25
        r = 0.36
        small.box((math.cos(a) * r, 0.16, math.sin(a) * r), (0.075, 0.22 + 0.05 * (k % 2), 0.075),
                  rot=(18 * math.sin(a), k * 61, 14 * math.cos(a)), bevel=0.022, seg=2, taper=(0.55, 0.55))
    small.finish()

    obs = finish_parts([rock, strata])
    add_displace(obs[0], 0.030, 0.16)
    export_fbx("CrystalShard")


# =====================================================================================
# TechScrap — обломки обшивки, шестерни, катушка с медной обмоткой, плата, провода
# =====================================================================================
def build_gear(part_, center, radius, thickness, teeth=10, axis='Y', rot=(0.0, 0.0, 0.0), bore=0.0):
    part_.cyl(center, radius, thickness, axis=axis, seg=24, bevel=thickness * 0.22, bseg=2, rot=rot)
    for k in range(teeth):
        a = 2.0 * math.pi * k / teeth
        off = radius * 0.98
        pos = (center[0] + math.cos(a) * off, center[1] + math.sin(a) * off, center[2]) if axis == 'Z' else \
              ((center[0] + math.cos(a) * off, center[1], center[2] + math.sin(a) * off) if axis == 'Y' else
               (center[0], center[1] + math.sin(a) * off, center[2] + math.cos(a) * off))
        if axis == 'Z':
            part_.box(pos, (radius * 0.26, radius * 0.28, thickness * 0.86), rot=(0, 0, math.degrees(a) + 90), bevel=thickness * 0.12, seg=2)
        elif axis == 'Y':
            part_.box(pos, (radius * 0.26, thickness * 0.86, radius * 0.28), rot=(0, -math.degrees(a) + 90, 0), bevel=thickness * 0.12, seg=2)
        else:
            part_.box(pos, (thickness * 0.86, radius * 0.28, radius * 0.26), rot=(math.degrees(a) + 90, 0, 0), bevel=thickness * 0.12, seg=2)


def build_tech_scrap():
    reset_scene()
    root = rk.new_empty("TechScrap", None)
    hull = part("HullPlates", "ResMetalRust", root)
    plates = part("HullPlatesDark", "ResMetalDark", root)
    steel = part("Gears", "ResMetalSteel", root)
    copper = part("CopperCoil", "ResCopper", root)
    dark = part("CoilFrame", "ResMetalDark", root)
    board = part("CircuitBoard", "ResCircuitGreen", root)
    chips = part("CircuitChips", "ResPlasticDark", root)
    gold = part("Traces", "ResCircuitGold", root)
    wires = part("Wires", "ResRubber", root)
    glow = part("Glow", "ResLampCyan", root)
    bolts = part("Bolts", "ResMetalSteel", root)
    hazard = part("Hazard", "ResHazardYellow", root)

    # Погнутые листы обшивки с рваными краями и рёбрами жёсткости.
    hull.box((-0.14, 0.065, 0.05), (0.62, 0.065, 0.42), rot=(6, 20, 8), bevel=0.022, seg=3)
    hull.box((0.20, 0.13, -0.06), (0.46, 0.055, 0.34), rot=(-24, -28, 16), bevel=0.020, seg=3)
    hull.box((0.02, 0.10, -0.24), (0.40, 0.045, 0.22), rot=(34, 12, -10), bevel=0.017, seg=3)
    plates.box((0.10, 0.18, 0.06), (0.30, 0.12, 0.22), rot=(8, -18, -8), bevel=0.024, seg=3)
    plates.box((-0.34, 0.12, -0.12), (0.16, 0.20, 0.26), rot=(0, 26, 12), bevel=0.020, seg=3)
    hazard.box((-0.40, 0.105, 0.10), (0.10, 0.014, 0.22), rot=(4, 24, 8), bevel=0.006, seg=2)
    for k in range(4):
        plates.box((-0.40 + k * 0.07, 0.108, 0.10), (0.032, 0.016, 0.17), rot=(4, 24, 8), bevel=0.006, seg=2)

    # Шестерни: большая лежит под углом, малая сцеплена сверху; ступицы и зубья.
    build_gear(steel, (-0.22, 0.16, 0.16), 0.15, 0.055, teeth=11, axis='Y', rot=(12, 0, 8))
    steel.cyl((-0.22, 0.16, 0.16), 0.040, 0.075, axis='Y', seg=18, bevel=0.012, bseg=2)
    bolts.cyl((-0.22, 0.205, 0.16), 0.022, 0.020, axis='Y', seg=12, bevel=0.005, bseg=2)
    build_gear(steel, (-0.04, 0.25, 0.24), 0.095, 0.045, teeth=9, axis='Y', rot=(24, 0, 14))
    steel.cyl((-0.04, 0.25, 0.24), 0.028, 0.060, axis='Y', seg=16, bevel=0.008, bseg=2)

    # Катушка с медной обмоткой: стальной сердечник, фланцы, витки меди.
    coil_c = (0.24, 0.17, 0.15)
    dark.cyl(coil_c, 0.062, 0.27, axis='X', seg=24, bevel=0.012, bseg=2)
    for sx in (-0.145, 0.145):
        dark.cyl((coil_c[0] + sx, coil_c[1], coil_c[2]), 0.125, 0.022, axis='X', seg=28, bevel=0.008, bseg=2)
    for k in range(7):
        copper.torus((coil_c[0] - 0.105 + k * 0.035, coil_c[1], coil_c[2]), 0.094, 0.018, axis='X', major=26, minor=8)
    dark.cyl((coil_c[0] + 0.17, coil_c[1], coil_c[2]), 0.026, 0.08, axis='X', seg=16, bevel=0.006, bseg=2)
    copper.box((coil_c[0] + 0.22, coil_c[1] + 0.02, coil_c[2] - 0.01), (0.11, 0.018, 0.035), rot=(20, 12, 0), bevel=0.006, seg=2)

    # Плата микросхемы с дорожками, конденсаторами, разъёмом и светодиодом.
    board.rounded_plate(0.06, 0.145, -0.12, 0.34, 0.25, 0.020, r=0.022, bevel=0.006, bseg=2, seg=4, rot=(76, 8, 18))
    for (bx, by, bw, bh) in [(-0.08, 0.03, 0.10, 0.06), (0.05, 0.05, 0.07, 0.09), (0.09, -0.05, 0.11, 0.045), (-0.02, -0.07, 0.08, 0.035)]:
        # Локальные координаты платы (плоскость XY) -> поворот как у платы.
        R = rk.rot_matrix((76, 8, 18))
        p = R @ Vector((bx, by, 0.0)) + Vector((0.06, 0.145, -0.12))
        p2 = R @ Vector((bx, by, 0.02)) + Vector((0.06, 0.145, -0.12))
        chips.box((p2.x, p2.y, p2.z), (bw, bh, 0.025), rot=(76, 8, 18), bevel=0.006, seg=2)
    R = rk.rot_matrix((76, 8, 18))
    for k in range(5):
        p = R @ Vector((-0.13 + k * 0.06, 0.075, 0.014)) + Vector((0.06, 0.145, -0.12))
        gold.box((p.x, p.y, p.z), (0.012, 0.13, 0.008), rot=(76, 8, 18), bevel=0.002, seg=2)
    for (cx, cy) in [(-0.11, -0.05), (-0.03, -0.035), (0.13, 0.03)]:
        p = R @ Vector((cx, cy, 0.022)) + Vector((0.06, 0.145, -0.12))
        chips.cyl((p.x, p.y, p.z), 0.018, 0.045, axis='Y', seg=14, bevel=0.005, bseg=2, rot=(76, 8, 18))
    p = R @ Vector((0.12, -0.085, 0.024)) + Vector((0.06, 0.145, -0.12))
    glow.sphere((p.x, p.y, p.z), 0.013, (1, 1, 0.7), seg=12, rings=8)
    # Разъём-гребёнка по краю платы.
    for k in range(4):
        p = R @ Vector((-0.13 + k * 0.035, -0.115, 0.02)) + Vector((0.06, 0.145, -0.12))
        gold.box((p.x, p.y, p.z), (0.012, 0.035, 0.018), rot=(76, 8, 18), bevel=0.003, seg=2)

    # Кабели и жгуты проводов, перекинутые через обломки.
    wires.tube([(-0.16, 0.12, 0.02), (-0.05, 0.20, -0.02), (0.10, 0.20, 0.02), (0.20, 0.14, 0.12)], 0.014, sides=10, per_seg=9, caps=True)
    wires.tube([(0.05, 0.13, -0.05), (0.13, 0.16, -0.12), (0.24, 0.15, -0.08), (0.28, 0.11, 0.02)], 0.011, sides=8, per_seg=8, caps=True)
    wires.tube([(-0.24, 0.12, 0.18), (-0.33, 0.16, 0.08), (-0.42, 0.11, 0.02)], 0.010, sides=8, per_seg=8, caps=True)
    for k in range(3):
        bolts.cyl((0.02 + k * 0.035, 0.085, 0.02), 0.012, 0.014, axis='Y', seg=10, bevel=0.003, bseg=2)
    for (bx, by, bz) in [(-0.42, 0.12, -0.05), (-0.30, 0.11, -0.25), (0.36, 0.10, 0.02), (-0.02, 0.14, 0.18)]:
        bolts.cyl((bx, by, bz), 0.022, 0.03, axis='Y', seg=12, bevel=0.006, bseg=2)

    finish_parts([hull, plates, steel, copper, dark, board, chips, gold, wires, glow, bolts, hazard])
    export_fbx("TechScrap")


# =====================================================================================
# EnergyCell — ретро-батарея 80-х: цилиндр, рёбра охлаждения, решётка, индикатор заряда
# =====================================================================================
def build_energy_cell():
    reset_scene()
    root = rk.new_empty("EnergyCell", None)
    body = part("Body", "ResBatteryTeal", root)
    caps = part("EndCaps", "ResBatteryDark", root)
    steel = part("CoolingGrille", "ResMetalSteel", root)
    dark = part("GrilleFrame", "ResMetalDark", root)
    contacts = part("Contacts", "ResCopper", root)
    amber = part("Hazard", "ResHazardYellow", root)
    bezel = part("IndicatorBezel", "ResPlasticDark", root)
    bars_on = part("ChargeBars", "ResLampGreen", root)
    bars_cyan = part("ChargeGlow", "ResLampCyan", root)
    label = part("Label", "ResLabelCream", root)
    bolts = part("Bolts", "ResMetalSteel", root)

    # Центральный корпус и торцевые крышки со скруглениями.
    body.cyl((0.0, 0.0, 0.0), 0.076, 0.23, axis='Y', seg=32, bevel=0.022, bseg=3)
    caps.cyl((0.0, 0.142, 0.0), 0.083, 0.050, axis='Y', seg=32, bevel=0.018, bseg=3, radius2=0.078)
    caps.cyl((0.0, -0.142, 0.0), 0.083, 0.050, axis='Y', seg=32, bevel=0.018, bseg=3, radius2=0.078)
    dark.cyl((0.0, 0.168, 0.0), 0.056, 0.022, axis='Y', seg=24, bevel=0.008, bseg=2)
    contacts.cyl((0.0, 0.186, 0.0), 0.030, 0.026, axis='Y', seg=20, bevel=0.006, bseg=2)
    contacts.cyl((0.0, -0.170, 0.0), 0.042, 0.016, axis='Y', seg=20, bevel=0.005, bseg=2)

    # Кольцевые рёбра охлаждения и защитная решётка по корпусу.
    for k in range(6):
        y = -0.088 + k * 0.035
        steel.torus((0.0, y, 0.0), 0.079, 0.010, axis='Y', major=32, minor=8)
    for k in range(10):
        a = k * 2.0 * math.pi / 10.0
        steel.box((math.cos(a) * 0.078, 0.002, math.sin(a) * 0.078), (0.014, 0.205, 0.018),
                  rot=(0, -math.degrees(a) + 90, 0), bevel=0.004, seg=2)
    for y in (-0.100, 0.100):
        dark.torus((0.0, y, 0.0), 0.083, 0.013, axis='Y', major=32, minor=8)
    amber.torus((0.0, -0.098, 0.0), 0.086, 0.008, axis='Y', major=32, minor=8)

    # Передняя панель индикатора заряда (на +Z): безель, 4 сегмента, светодиод, подпись-полоска.
    bezel.box((0.0, 0.012, 0.079), (0.092, 0.175, 0.026), bevel=0.012, seg=3)
    bezel.box((0.0, 0.012, 0.093), (0.068, 0.145, 0.010), bevel=0.006, seg=2)
    for k in range(4):
        bars_on.box((0.0, 0.058 - k * 0.033, 0.100), (0.050, 0.020, 0.008), bevel=0.004, seg=2)
    bars_cyan.sphere((0.0, -0.060, 0.100), 0.013, (1.0, 1.0, 0.6), seg=14, rings=8)
    label.rounded_plate(0.0, -0.112, 0.084, 0.085, 0.030, 0.008, r=0.008, bevel=0.002, bseg=2, seg=4)
    for k in range(3):
        bolts.cyl((-0.030 + k * 0.030, -0.112, 0.090), 0.006, 0.006, axis='Z', seg=10, bevel=0.0015, bseg=2)
    # Боковые винты и контактная планка.
    for sy in (-0.065, 0.065):
        for sx in (-1, 1):
            bolts.cyl((sx * 0.084, sy, 0.0), 0.012, 0.014, axis='X', seg=12, bevel=0.003, bseg=2)
    dark.box((0.0, -0.168, 0.060), (0.060, 0.030, 0.024), bevel=0.008, seg=2)
    steel.tube([(0.050, 0.140, 0.045), (0.082, 0.105, 0.052), (0.084, 0.050, 0.050)], 0.008, sides=8, per_seg=8, caps=True)

    finish_parts([body, caps, steel, dark, contacts, amber, bezel, bars_on, bars_cyan, label, bolts])
    export_fbx("EnergyCell")


# =====================================================================================
# AirFilter — ребристый фильтрующий картридж с торцевыми крышками, решёткой и индикатором
# =====================================================================================
def build_air_filter():
    reset_scene()
    root = rk.new_empty("AirFilter", None)
    body = part("Body", "ResPlasticBeige", root)
    pleats = part("Pleats", "ResPlasticDark", root)
    ribs = part("Ribs", "ResMetalSteel", root)
    caps = part("EndCaps", "ResMetalDark", root)
    grille = part("Grille", "ResMetalSteel", root)
    hazard = part("Hazard", "ResHazardYellow", root)
    bezel = part("Label", "ResPlasticDark", root)
    indicator = part("Indicator", "ResLampCyan", root)
    handle = part("Handle", "ResMetalDark", root)
    bolts = part("Bolts", "ResMetalSteel", root)

    body.cyl((0.0, 0.0, 0.0), 0.086, 0.235, axis='Y', seg=32, bevel=0.020, bseg=3)
    caps.cyl((0.0, 0.146, 0.0), 0.098, 0.052, axis='Y', seg=32, bevel=0.020, bseg=3, radius2=0.092)
    caps.cyl((0.0, -0.146, 0.0), 0.098, 0.052, axis='Y', seg=32, bevel=0.020, bseg=3, radius2=0.092)
    dark_ring = part("InnerRings", "ResMetalDark", root)
    for k in range(5):
        y = -0.086 + k * 0.043
        ribs.torus((0.0, y, 0.0), 0.091, 0.009, axis='Y', major=32, minor=8)
    for k in range(18):
        a = k * 2.0 * math.pi / 18.0
        pleats.box((math.cos(a) * 0.088, 0.0, math.sin(a) * 0.088), (0.022, 0.165, 0.020),
                   rot=(0, -math.degrees(a) + 90, 0), bevel=0.006, seg=2)
    for y in (-0.098, 0.098):
        dark_ring.torus((0.0, y, 0.0), 0.093, 0.012, axis='Y', major=32, minor=8)
    hazard.torus((0.0, 0.075, 0.0), 0.090, 0.007, axis='Y', major=32, minor=8)
    # Торцевая решётка сверху: концентрические кольца и радиальные спицы.
    for r in (0.030, 0.056, 0.080):
        grille.torus((0.0, 0.174, 0.0), r, 0.0065, axis='Y', major=28, minor=6)
    for k in range(6):
        a = k * math.pi / 3.0
        grille.box((math.cos(a) * 0.038, 0.174, math.sin(a) * 0.038), (0.076, 0.008, 0.011),
                   rot=(0, -math.degrees(a), 0), bevel=0.003, seg=2)
    grille.cyl((0.0, 0.176, 0.0), 0.022, 0.014, axis='Y', seg=16, bevel=0.004, bseg=2)
    # Передняя панель-этикетка с индикаторной полосой.
    bezel.box((0.0, 0.0, 0.092), (0.090, 0.130, 0.025), bevel=0.012, seg=3)
    bezel.box((0.0, 0.010, 0.106), (0.060, 0.070, 0.008), bevel=0.005, seg=2)
    for k in range(3):
        indicator.box((-0.018 + k * 0.018, 0.020, 0.112), (0.010, 0.036, 0.006), bevel=0.003, seg=2)
    indicator.box((0.0, -0.035, 0.112), (0.048, 0.010, 0.006), bevel=0.003, seg=2)
    # Скоба-ручка сбоку и винты крепления крышек.
    handle.tube([(-0.100, 0.085, 0.0), (-0.135, 0.070, 0.0), (-0.135, -0.070, 0.0), (-0.100, -0.085, 0.0)], 0.011, sides=10, per_seg=8, caps=True)
    for sy in (-0.146, 0.146):
        for k in range(4):
            a = k * math.pi / 2.0 + 0.785
            bolts.cyl((math.cos(a) * 0.072, sy + (0.028 if sy > 0 else -0.028), math.sin(a) * 0.072), 0.010, 0.012, axis='Y', seg=10, bevel=0.003, bseg=2)
    finish_parts([body, pleats, ribs, caps, grille, hazard, bezel, indicator, handle, bolts, dark_ring])
    export_fbx("AirFilter")


# =====================================================================================
# Cassette — ретро-аудиокассета с плёнкой, катушками, окошком и этикеткой
# =====================================================================================
def build_cassette():
    reset_scene()
    root = rk.new_empty("Cassette", None)
    shell = part("Shell", "ResPlasticDark", root)
    label = part("Label", "ResLabelCream", root)
    reels = part("Reels", "ResLabelCream", root)
    tape = part("Tape", "ResTapeBrown", root)
    window = part("Window", "ResGlassDark", root)
    accent = part("Accent", "ResOrangeEnamel", root)
    steel = part("Screws", "ResMetalSteel", root)
    ink = part("LabelInk", "ResPlasticDark", root)

    # Корпус кассеты в плоскости XY, толщина по Z (лицевая сторона +Z).
    shell.rounded_plate(0.0, 0.0, 0.0, 0.145, 0.095, 0.024, r=0.012, bevel=0.004, bseg=2, seg=5)
    # Верхняя этикетка и цветная полоса-акцент.
    label.rounded_plate(0.0, 0.020, 0.0145, 0.118, 0.038, 0.004, r=0.006, bevel=0.0015, bseg=2, seg=4)
    accent.box((0.0, 0.041, 0.016), (0.100, 0.008, 0.003), bevel=0.002, seg=2)
    for k in range(3):
        ink.box((-0.012 + k * 0.022, 0.022, 0.017), (0.015, 0.004, 0.002), bevel=0.001, seg=2)
    ink.box((0.0, 0.012, 0.017), (0.072, 0.003, 0.002), bevel=0.001, seg=2)
    # Нижнее окошко с плёнкой и двумя катушками.
    window.rounded_plate(0.0, -0.022, 0.0150, 0.082, 0.032, 0.004, r=0.006, bevel=0.0015, bseg=2, seg=4)
    tape.box((0.0, -0.022, 0.0172), (0.056, 0.007, 0.002), bevel=0.001, seg=2)
    for sx in (-0.026, 0.026):
        tape.cyl((sx, -0.022, 0.0170), 0.018, 0.003, axis='Z', seg=22, bevel=0.001, bseg=2)
        reels.torus((sx, -0.022, 0.0192), 0.0125, 0.0035, axis='Z', major=20, minor=6)
        reels.cyl((sx, -0.022, 0.0196), 0.0065, 0.004, axis='Z', seg=14, bevel=0.001, bseg=2)
        for k in range(6):
            a = k * math.pi / 3.0
            reels.box((sx + math.cos(a) * 0.0065, -0.022 + math.sin(a) * 0.0065, 0.0206),
                      (0.0035, 0.0075, 0.0018), rot=(0, 0, math.degrees(a) - 90), bevel=0.0008, seg=2)
    # Нижняя грань с отверстиями для головки/вала и защитными выступами.
    shell.box((0.0, -0.047, 0.0), (0.118, 0.018, 0.022), bevel=0.005, seg=3)
    for sx in (-0.036, 0.036):
        shell.cyl((sx, -0.040, 0.0), 0.012, 0.030, axis='Z', seg=18, bevel=0.004, bseg=2)
        steel.torus((sx, -0.040, 0.013), 0.0115, 0.0035, axis='Z', major=18, minor=6)
    shell.box((0.0, -0.033, 0.0), (0.026, 0.018, 0.030), bevel=0.006, seg=2)
    # Боковые рёбра и винты по углам.
    for sx in (-1, 1):
        for k in range(3):
            shell.box((sx * 0.0705, -0.020 + k * 0.018, 0.0), (0.008, 0.012, 0.020), bevel=0.003, seg=2)
    for sx in (-1, 1):
        for sy in (-1, 1):
            steel.cyl((sx * 0.061, sy * 0.038, 0.0145), 0.006, 0.008, axis='Z', seg=12, bevel=0.0015, bseg=2)
            steel.box((sx * 0.061, sy * 0.038, 0.019), (0.008, 0.0018, 0.0015), rot=(0, 0, 45 * sx * sy), bevel=0.0004, seg=2)
    # Защитные язычки-табы и задняя этикетка-полоса.
    for sx in (-1, 1):
        shell.box((sx * 0.052, 0.047, 0.0), (0.028, 0.010, 0.024), bevel=0.003, seg=2)
    label.box((0.0, 0.0, -0.0145), (0.090, 0.040, 0.002), bevel=0.001, seg=2)

    finish_parts([shell, label, reels, tape, window, accent, steel, ink])
    export_fbx("Cassette")


# =====================================================================================
# LootCrate — скруглённый экспедиционный кофр с защёлками, ручками и оранжевыми полосами
# =====================================================================================
def build_loot_crate():
    reset_scene()
    root = rk.new_empty("LootCrate", None)
    body = part("Body", "ResOrangeEnamel", root)
    lid = part("Lid", "ResPlasticBeige", root)
    trim = part("Trim", "ResMetalDark", root)
    latch = part("Latch", "ResMetalSteel", root)
    hazard = part("Hazard", "ResHazardYellow", root)
    glow = part("Glow", "ResLampAmber", root)
    label = part("Label", "ResScreenDark", root)
    hinge = part("Hinge", "ResMetalDark", root)
    handle = part("Handle", "ResMetalSteel", root)
    grip = part("HandleGrip", "ResRubber", root)
    cable = part("Cable", "ResRubber", root)
    bolts = part("Bolts", "ResMetalSteel", root)
    stripe = part("OrangeStripe", "ResOrangeEnamel", root)

    # Основной корпус и крышка со скруглёнными гранями.
    body.box((0.0, 0.31, 0.0), (0.92, 0.48, 0.68), bevel=0.085, seg=5)
    lid.box((0.0, 0.605, 0.0), (0.98, 0.15, 0.74), bevel=0.065, seg=5)
    lid.box((0.0, 0.682, 0.0), (0.84, 0.030, 0.60), bevel=0.022, seg=3)
    body.box((0.0, 0.075, 0.0), (0.88, 0.055, 0.64), bevel=0.030, seg=3)
    # Тёмный каркас: салазки, угловые бамперы, рёбра жёсткости.
    trim.box((0.0, 0.040, 0.0), (0.98, 0.080, 0.74), bevel=0.028, seg=3)
    for sx in (-1, 1):
        for sz in (-1, 1):
            trim.box((sx * 0.432, 0.32, sz * 0.312), (0.065, 0.54, 0.065), bevel=0.026, seg=3)
            bolts.cyl((sx * 0.432, 0.66, sz * 0.312), 0.026, 0.032, axis='Y', seg=12, bevel=0.006, bseg=2)
        trim.box((sx * 0.486, 0.35, 0.0), (0.036, 0.075, 0.30), bevel=0.020, seg=3)
        for sz in (-1, 1):
            trim.box((sx * 0.355, 0.29, sz * 0.342), (0.052, 0.38, 0.024), bevel=0.015, seg=2)
            trim.box((sx * 0.355, 0.62, sz * 0.370), (0.052, 0.085, 0.024), bevel=0.015, seg=2)
    for sz in (-1, 1):
        trim.box((0.0, 0.62, sz * 0.372), (0.99, 0.060, 0.036), bevel=0.018, seg=3)
        # Оранжевые полосы на корпусе/крышке.
        stripe.box((0.0, 0.235, sz * 0.346), (0.68, 0.080, 0.018), bevel=0.014, seg=3)
        stripe.box((0.0, 0.56, sz * 0.376), (0.42, 0.046, 0.018), bevel=0.010, seg=2)
        hazard.box((0.0, 0.34, sz * 0.350), (0.48, 0.042, 0.012), bevel=0.008, seg=2)
        # Передние защёлки с язычками и штифтами.
        latch.box((0.0, 0.535, sz * 0.374), (0.15, 0.17, 0.046), bevel=0.022, seg=3)
        latch.box((0.0, 0.470, sz * 0.400), (0.24, 0.038, 0.030), bevel=0.014, seg=3)
        latch.box((0.0, 0.585, sz * 0.400), (0.075, 0.030, 0.025), bevel=0.010, seg=2)
        bolts.sphere((0.0, 0.535, sz * 0.404), 0.030, (1.0, 1.0, 0.6), seg=14, rings=8)
        for sx in (-1, 1):
            latch.box((sx * 0.27, 0.535, sz * 0.370), (0.080, 0.14, 0.036), bevel=0.018, seg=3)
            bolts.cyl((sx * 0.27, 0.56, sz * 0.394), 0.019, 0.024, axis='Z', seg=12, bevel=0.005, bseg=2)
        # Индикаторная полоса и служебная табличка.
        glow.box((0.0, 0.66, sz * 0.374), (0.26, 0.040, 0.022), bevel=0.012, seg=3)
        for gx in (-0.085, 0.0, 0.085):
            glow.sphere((gx, 0.66, sz * 0.390), 0.020, (1, 1, 0.6), seg=12, rings=8)
        label.box((0.31, 0.30, sz * 0.346), (0.18, 0.115, 0.016), bevel=0.012, seg=2)
        trim.box((0.31, 0.30, sz * 0.356), (0.16, 0.095, 0.006), bevel=0.008, seg=2)
    # Этикетка: тёмный фон + светлые/оранжевые строки (отдельная деталь).
    bars = part("LabelBars", "ResOrangeEnamel", root)
    for sz in (-1, 1):
        for k in range(3):
            bars.box((0.25 + k * 0.055, 0.30, sz * 0.362), (0.035, 0.060 + (k % 2) * 0.018, 0.008), bevel=0.004, seg=2)

    # Задние/передние ручки: стальные скобы с резиновыми накладками.
    for sx in (-1, 1):
        handle.tube([(sx * 0.48, 0.50, -0.20), (sx * 0.54, 0.56, -0.18), (sx * 0.55, 0.56, 0.18), (sx * 0.48, 0.50, 0.20)], 0.022, sides=12, per_seg=8, caps=True)
        grip.tube([(sx * 0.548, 0.56, -0.12), (sx * 0.552, 0.56, 0.0), (sx * 0.548, 0.56, 0.12)], 0.029, sides=12, per_seg=6, caps=True)
        for sz in (-1, 1):
            handle.cyl((sx * 0.48, 0.50, sz * 0.20), 0.034, 0.055, axis='X', seg=14, bevel=0.008, bseg=2)
            hinge.box((sx * 0.27, 0.56, sz * 0.36), (0.13, 0.055, 0.045), bevel=0.016, seg=3)
            hinge.cyl((sx * 0.27, 0.562, sz * 0.384), 0.028, 0.16, axis='X', seg=16, bevel=0.007, bseg=2)
    # Верхняя ручка-дуга (складная) и боковые вентиляционные решётки.
    handle.tube([(-0.18, 0.70, 0.0), (-0.18, 0.77, 0.0), (0.0, 0.80, 0.0), (0.18, 0.77, 0.0), (0.18, 0.70, 0.0)], 0.024, sides=12, per_seg=8, caps=True)
    for sx in (-1, 1):
        for k in range(4):
            trim.box((sx * 0.474, 0.18 + k * 0.055, 0.16), (0.018, 0.026, 0.20), bevel=0.008, seg=2)
    # Кабель питания в coiled-скобе сбоку.
    cable.tube([(0.35, 0.12, -0.33), (0.42, 0.09, -0.38), (0.48, 0.06, -0.30), (0.51, 0.10, -0.18), (0.47, 0.15, -0.12)], 0.018, sides=10, per_seg=10, caps=True)
    bolts.cyl((0.35, 0.12, -0.34), 0.026, 0.04, axis='Z', seg=12, bevel=0.006, bseg=2)
    finish_parts([body, lid, trim, latch, hazard, glow, label, hinge, handle, grip, cable, bolts, stripe, bars])
    export_fbx("LootCrate")


# =====================================================================================
# ProbeWreck — обломки упавшего лунного зонда: смятый корпус, ноги, тарелка, антенна, солнечные панели
# =====================================================================================
def build_probe_wreck():
    reset_scene()
    root = rk.new_empty("ProbeWreck", None)
    hull = part("Hull", "ResMetalSteel", root)
    plates = part("Plates", "ResPlasticBeige", root)
    frame = part("Frame", "ResMetalDark", root)
    rib = part("Rib", "ResMetalRust", root)
    foil = part("Foil", "ResGoldFoil", root)
    wingL = part("WingL", "ResMetalDark", root)
    wingR = part("WingR", "ResMetalDark", root)
    solarL = part("SolarPanel_L", "ResSolarBlue", root)
    solarR = part("SolarPanel_R", "ResSolarBlue", root)
    grid = part("SolarGrid", "ResMetalSteel", root)
    dish = part("Dish", "ResMetalSteel", root)
    dishDark = part("DishDark", "ResMetalDark", root)
    mast = part("Mast", "ResMetalSteel", root)
    antenna = part("Antenna", "ResMetalSteel", root)
    lamp = part("Lamp", "ResLampAmber", root)
    hazard = part("Hazard", "ResOrangeEnamel", root)
    cable = part("Cable", "ResRubber", root)
    bolts = part("Bolts", "ResMetalSteel", root)
    glass = part("SensorGlass", "ResLampCyan", root)

    # Смятый приборный отсек: цилиндрический корпус лёг на бок, сверху погнутые панели и рёбра.
    hull.cyl((-0.25, 0.66, -0.05), 0.58, 1.55, axis='Z', seg=24, bevel=0.13, bseg=3, radius2=0.50, rot=(0, 10, 14))
    frame.cyl((-0.25, 0.66, -0.88), 0.50, 0.16, axis='Z', seg=24, bevel=0.04, bseg=2, rot=(0, 10, 14))
    frame.cyl((-0.25, 0.66, 0.78), 0.44, 0.18, axis='Z', seg=24, bevel=0.05, bseg=2, rot=(0, 10, 14))
    plates.box((0.05, 1.18, 0.08), (0.78, 0.55, 0.92), rot=(20, -16, 12), bevel=0.09, seg=4)
    plates.box((-0.50, 0.94, 0.42), (0.50, 0.42, 0.56), rot=(-18, 22, -10), bevel=0.07, seg=3)
    frame.box((0.58, 0.70, 0.75), (0.46, 0.42, 0.34), rot=(8, -28, 18), bevel=0.055, seg=3)
    # Золотая теплоизоляционная фольга (MLI).
    for k in range(4):
        foil.box((-0.32 + k * 0.05, 0.92 + 0.02 * (k % 2), -0.32 + k * 0.16), (0.26, 0.10, 0.34),
                 rot=(12 + k * 4, 8 + k * 3, 6 - k * 5), bevel=0.03, seg=3)
    # Силовые рёбра каркаса и фермы.
    for k in range(4):
        a = k * math.pi / 2.0 + 0.35
        rib.box((math.cos(a) * 0.42, 0.88, -0.05 + math.sin(a) * 0.42), (0.10, 0.085, 1.55),
                rot=(0, 14, math.degrees(a)), bevel=0.025, seg=2)
    rib.tube([(-0.55, 1.20, 0.30), (-0.10, 1.38, 0.15), (0.38, 1.22, 0.08), (0.68, 0.96, 0.25)], 0.045, sides=10, per_seg=8, caps=True)
    rib.tube([(-0.62, 0.84, -0.48), (-0.2, 1.00, 0.12), (0.38, 0.92, 0.76)], 0.040, sides=10, per_seg=8, caps=True)

    # Посадочные ноги с тарелками-опорами: две сломаны/подогнуты.
    for (p0, p1, foot, pad) in [
        ((-0.55, 0.55, 0.35), (-1.18, 0.08, 0.95), (-1.22, 0.06, 0.98), (0.30, 0.06, 0.30)),
        ((0.20, 0.52, -0.30), (0.78, 0.08, -1.05), (0.82, 0.05, -1.08), (0.28, 0.05, 0.28)),
        ((0.42, 0.62, 0.48), (1.26, 0.26, 0.78), (1.32, 0.20, 0.80), (0.26, 0.05, 0.26)),
    ]:
        frame.tube([p0, ((p0[0] + p1[0]) * 0.5, (p0[1] + p1[1]) * 0.6 + 0.12, (p0[2] + p1[2]) * 0.5), p1], 0.045, sides=10, per_seg=8, caps=True)
        frame.cyl(foot, pad[0] * 0.5, 0.055, axis='Y', seg=18, bevel=0.02, bseg=2, rot=(8, 12, 0))
        hull.cyl((p1[0], p1[1] + 0.08, p1[2]), 0.085, 0.11, axis='Y', seg=16, bevel=0.02, bseg=2, rot=(8, 12, 0))
        bolts.cyl((p1[0], p1[1] + 0.15, p1[2]), 0.032, 0.025, axis='Y', seg=12, bevel=0.006, bseg=2)

    # Левая солнечная панель на раскосе (поднята), правая — отломлена и лежит на грунте.
    wingL.box((-1.62, 1.06, 0.0), (1.95, 0.065, 1.14), rot=(0, 8, 15), bevel=0.030, seg=3)
    solarL.box((-1.62, 1.085, 0.0), (1.84, 0.030, 1.02), rot=(0, 8, 15), bevel=0.014, seg=2)
    frame.tube([(-0.68, 0.80, -0.05), (-1.02, 0.96, 0.0), (-1.20, 1.02, 0.0)], 0.042, sides=10, per_seg=8, caps=True)
    # Сетка солнечных элементов на левой панели.
    for k in range(4):
        z = -0.42 + k * 0.28
        grid.box((-1.62, 1.108, z), (1.78, 0.015, 0.014), rot=(0, 8, 15), bevel=0.004, seg=2)
    for k in range(5):
        x = -2.34 + k * 0.36
        grid.box((x, 1.108, 0.0), (0.014, 0.015, 0.94), rot=(0, 8, 15), bevel=0.004, seg=2)
    # Отломленная правая панель лежит перед зондом.
    wingR.box((1.28, 0.075, 0.92), (1.85, 0.060, 1.04), rot=(4, 26, -8), bevel=0.028, seg=3)
    solarR.box((1.28, 0.112, 0.92), (1.74, 0.030, 0.93), rot=(4, 26, -8), bevel=0.014, seg=2)
    for k in range(4):
        z = 0.54 + k * 0.25
        grid.box((1.28, 0.130, z), (1.70, 0.014, 0.014), rot=(4, 26, -8), bevel=0.004, seg=2)
    for k in range(5):
        x = 0.52 + k * 0.37
        grid.box((x, 0.130, 0.92), (0.014, 0.014, 0.85), rot=(4, 26, -8), bevel=0.004, seg=2)
    frame.tube([(0.60, 0.35, 0.46), (0.86, 0.20, 0.52), (1.02, 0.14, 0.62)], 0.036, sides=10, per_seg=8, caps=True)

    # Параболическая антенна на штанге над корпусом (чаша + обод + облучатель на трёх спицах).
    dish_c = (-0.72, 1.72, -0.28)
    dish_rot = (-38, -18, 8)
    # Чаша: тело вращения с вогнутым профилем по оси Z, потом наклон.
    dish.lathe([(0.0, -0.10), (0.16, -0.11), (0.38, -0.06), (0.60, 0.03), (0.74, 0.12), (0.77, 0.16),
                (0.73, 0.17), (0.58, 0.06), (0.36, -0.03), (0.14, -0.08), (0.0, -0.085)],
               center=dish_c, axis='Z', seg=28, rot=dish_rot, cap=False)
    dishDark.torus(dish_c, 0.755, 0.028, axis='Z', major=32, minor=8, rot=dish_rot)
    dishDark.cyl(dish_c, 0.11, 0.12, axis='Z', seg=18, bevel=0.025, bseg=2, rot=dish_rot)
    # Три спицы к облучателю.
    for k in range(3):
        a = math.radians(90 + k * 120)
        p0 = Vector((math.cos(a) * 0.55, math.sin(a) * 0.55, 0.12))
        p1 = Vector((0.0, 0.0, 0.46))
        R = rk.rot_matrix(dish_rot)
        w0 = R @ p0 + Vector(dish_c); w1 = R @ p1 + Vector(dish_c)
        dishDark.tube([tuple(w0), tuple(w1)], 0.014, sides=8, per_seg=4, caps=True)
    R = rk.rot_matrix(dish_rot)
    feed = R @ Vector((0.0, 0.0, 0.46)) + Vector(dish_c)
    dishDark.cyl((feed.x, feed.y, feed.z), 0.075, 0.12, axis='Z', seg=18, bevel=0.02, bseg=2, rot=dish_rot)
    glass.sphere((feed.x, feed.y, feed.z), 0.036, (1, 1, 0.6), seg=14, rings=8)
    frame.tube([(-0.55, 1.10, -0.20), (-0.66, 1.42, -0.25), (-0.72, 1.62, -0.27)], 0.045, sides=10, per_seg=8, caps=True)

    # Мачта дальней связи с антенным штырём и аварийным маяком Lamp (PulseGlow в рантайме).
    mast.tube([(-0.35, 1.10, -0.58), (-0.42, 1.65, -0.68), (-0.48, 2.28, -0.76)], 0.040, sides=10, per_seg=8, caps=True)
    antenna.tube([(-0.48, 2.24, -0.76), (-0.60, 2.60, -0.90)], 0.018, sides=8, per_seg=4, caps=True)
    antenna.tube([(-0.46, 2.24, -0.76), (-0.26, 2.52, -0.64)], 0.014, sides=8, per_seg=4, caps=True)
    antenna.tube([(-0.48, 2.24, -0.78), (-0.54, 2.48, -1.02)], 0.014, sides=8, per_seg=4, caps=True)
    antenna.sphere((-0.60, 2.60, -0.90), 0.028, seg=12, rings=8)
    lamp.sphere((-0.485, 2.34, -0.765), 0.070, (1.0, 1.0, 1.0), seg=18, rings=12)
    lamp.cyl((-0.485, 2.34, -0.765), 0.052, 0.14, axis='Y', seg=16, bevel=0.02, bseg=2)
    mast.torus((-0.485, 2.34, -0.765), 0.085, 0.018, axis='Y', major=20, minor=8)

    # Разломанные обломки и кабели вокруг.
    frame.box((0.30, 0.10, -0.95), (0.52, 0.16, 0.34), rot=(8, 32, -6), bevel=0.04, seg=3)
    hull.box((0.84, 0.16, 0.22), (0.44, 0.24, 0.30), rot=(-16, -20, 14), bevel=0.05, seg=3)
    hazard.box((0.55, 0.26, 1.36), (0.24, 0.05, 0.16), rot=(0, 26, 0), bevel=0.02, seg=2)
    hazard.box((-1.28, 0.24, 0.70), (0.18, 0.05, 0.26), rot=(0, -22, 8), bevel=0.02, seg=2)
    cable.tube([(-0.50, 0.28, 0.70), (0.05, 0.16, 0.86), (0.52, 0.14, 0.62), (0.88, 0.16, 0.90)], 0.025, sides=10, per_seg=10, caps=True)
    cable.tube([(0.45, 0.94, 0.22), (0.72, 0.80, 0.52), (0.52, 0.62, 0.82), (0.20, 0.48, 0.72)], 0.022, sides=10, per_seg=10, caps=True)
    for (bx, by, bz) in [(-0.2, 0.45, 0.84), (0.7, 0.2, -0.6), (-0.9, 0.25, 0.5), (-0.45, 1.5, -0.62), (0.44, 0.55, 0.92)]:
        bolts.cyl((bx, by, bz), 0.045, 0.045, axis='Y', seg=14, bevel=0.012, bseg=2, rot=(10, 20, 0))
    finish_parts([hull, plates, frame, rib, foil, wingL, wingR, solarL, solarR, grid, dish, dishDark, mast, antenna, lamp, hazard, cable, bolts, glass])
    export_fbx("ProbeWreck")


# =====================================================================================
# Бонусные придорожные ресурсы: IceChunk, PlankBundle, PolymerRoll (заменяют кубы/цилиндры)
# =====================================================================================
def build_ice_chunk():
    reset_scene()
    root = rk.new_empty("IceChunk", None)
    rock, strata = rock_base(root, radius=0.30)
    ice = part("Ice", "ResIceBlue", root)
    shell = part("IceGlass", "ResIceGlass", root)
    cracks = part("IceCracks", "ResCrystalFracture", root)
    specs = [("Core", 0.74, 0.19, (0, 20, 0), (0.0, 0.55, 0.0)),
             ("Shard_A", 0.52, 0.13, (10, 95, 12), (0.20, 0.42, 0.08)),
             ("Shard_B", 0.46, 0.12, (-12, 190, -10), (-0.18, 0.38, 0.10)),
             ("Shard_C", 0.36, 0.10, (14, 280, 10), (-0.02, 0.34, -0.18))]
    for (nm, length, radius, rot, loc) in specs:
        p = part(nm, "ResIceBlue", root)
        crystal_prism(p, length, radius, tip_frac=0.32, seg=6, rot=rot)
        ob = p.finish()
        move_obj(ob, loc[0], loc[1], loc[2])
        shell_p = part(nm + "Shell", "ResIceGlass", ob)
        crystal_shell(shell_p, length, radius, tip_frac=0.32, seg=6, rot=rot, scale=1.065)
        shell_p.finish()
        crack_p = part(nm + "Cracks", "ResCrystalFracture", ob)
        crystal_facets(crack_p, length, radius * 0.9, seg=6, rot=rot, offset_angle=0.2)
        crack_p.finish()
    obs = finish_parts([rock, strata])
    add_displace(obs[0], 0.028, 0.16)
    export_fbx("IceChunk")


def build_plank_bundle():
    reset_scene()
    root = rk.new_empty("PlankBundle", None)
    wood = part("Planks", "ResWood", root)
    dark = part("PlankEnds", "ResWood", root)
    metal = part("Straps", "ResMetalRust", root)
    steel = part("Bolts", "ResMetalSteel", root)
    # Штабель из четырёх досок с фасками, расколотыми концами и металлическими стяжками.
    for k in range(4):
        x = -0.16 + (k % 2) * 0.24
        y = 0.055 + k * 0.070
        z = -0.08 + (k // 2) * 0.12
        wood.box((x, y, z), (0.23, 0.060, 1.42 + (0.05 if k % 2 else 0.0)),
                 rot=(0, (k - 1.5) * 4.0, 0), bevel=0.018, seg=3)
        # Скол на торце.
        dark.box((x + 0.06, y + 0.02, z + 0.72), (0.08, 0.05, 0.12), rot=(12, 18, 8), bevel=0.015, seg=2)
    for z in (-0.36, 0.36):
        metal.box((0.0, 0.17, z), (0.58, 0.020, 0.045), bevel=0.006, seg=2)
        for sx in (-0.26, 0.26):
            metal.box((sx, 0.12, z), (0.020, 0.18, 0.045), bevel=0.006, seg=2)
            steel.cyl((sx, 0.205, z), 0.018, 0.022, axis='Y', seg=12, bevel=0.004, bseg=2)
    for (x, y, z) in [(-0.20, 0.095, 0.64), (0.20, 0.165, 0.58), (-0.18, 0.22, -0.54)]:
        steel.cyl((x, y, z), 0.015, 0.030, axis='Y', seg=10, bevel=0.004, bseg=2)
    finish_parts([wood, dark, metal, steel])
    export_fbx("PlankBundle")


def build_polymer_roll():
    reset_scene()
    root = rk.new_empty("PolymerRoll", None)
    roll = part("PolymerRoll", "ResPolymerBlue", root)
    caps = part("EndCaps", "ResPlasticDark", root)
    steel = part("Flanges", "ResMetalSteel", root)
    strap = part("Straps", "ResRubber", root)
    label = part("Label", "ResLabelCream", root)
    # Рулон полимера лежит на боку: ось X, тёмные торцевые крышки и стальные фланцы.
    roll.cyl((0.0, 0.24, 0.0), 0.22, 0.62, axis='X', seg=28, bevel=0.045, bseg=3)
    for sx in (-0.33, 0.33):
        caps.cyl((sx, 0.24, 0.0), 0.235, 0.035, axis='X', seg=28, bevel=0.025, bseg=3)
        steel.cyl((sx, 0.24, 0.0), 0.105, 0.050, axis='X', seg=20, bevel=0.015, bseg=2)
        steel.cyl((sx, 0.24, 0.0), 0.050, 0.061, axis='X', seg=16, bevel=0.008, bseg=2)
    for x in (-0.18, 0.0, 0.18):
        strap.torus((x, 0.24, 0.0), 0.224, 0.020, axis='X', major=28, minor=8)
    label.rounded_plate(0.02, 0.27, 0.223, 0.20, 0.11, 0.008, r=0.018, bevel=0.003, bseg=2, seg=4, rot=(90, 0, 0))
    finish_parts([roll, caps, steel, strap, label])
    export_fbx("PolymerRoll")


def main():
    build_crystal_vein()
    build_crystal_shard()
    build_tech_scrap()
    build_energy_cell()
    build_air_filter()
    build_cassette()
    build_loot_crate()
    build_probe_wreck()
    build_ice_chunk()
    build_plank_bundle()
    build_polymer_roll()
    print("LUNAR_RESOURCES_ALL_OK")


if __name__ == "__main__":
    main()
