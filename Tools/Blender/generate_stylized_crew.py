# -*- coding: utf-8 -*-
# v0.55: Генератор стилизованного члена экипажа Lunar Board (Astroneer / Lethal Company / stylized sci-fi).
# Запуск: BLENDER_SYSTEM_SCRIPTS=... BLENDER_SYSTEM_PYTHON=... /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_stylized_crew.py
# Модель строится в локальных осях Unity (X вправо, Y вверх, Z вперёд; корень у ног), затем экспортируется в FBX.
# Части — отдельные объекты с чистой Armature (кости совпадают с Animator-путями PlayerBody: ArmL/ArmLElbow/ArmR/ArmRElbow/
# HandSocket/LegL/LegLKnee/LegR/LegRKnee/HeadRoot/Torso) и весами 1.0 в соответствующих vertex groups.
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Models", "Character", "StylizedCrewMember.fbx")
os.makedirs(os.path.dirname(OUT), exist_ok=True)

def B(p): return Vector((-float(p[0]), -float(p[2]), float(p[1])))  # Unity (x,y,z) -> Blender Z-up: (-x,-z,y); экспорт FBX -> Unity (x,y,z)
def V(x, y, z): return Vector((float(x), float(y), float(z)))

# ---------------- Очистка сцены ----------------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"; scene.unit_settings.scale_length = 1.0

# ---------------- Материалы ----------------
MAT_COLORS = {
    "CharSkin": ((0.86, 0.68, 0.56), 0.0, 0.42),
    "CharHair": ((0.16, 0.12, 0.10), 0.0, 0.30),
    "CharClothTop": ((0.62, 0.68, 0.72), 0.05, 0.42),
    "CharClothLegs": ((0.17, 0.23, 0.34), 0.05, 0.42),
    "CharGlove": ((0.20, 0.23, 0.27), 0.10, 0.38),
    "CharBoot": ((0.13, 0.15, 0.19), 0.08, 0.34),
    "CharSuitDark": ((0.13, 0.16, 0.20), 0.30, 0.36),
    "CharAccent": ((0.08, 0.58, 0.74), 0.25, 0.46),
    "CharHazard": ((0.96, 0.72, 0.16), 0.10, 0.38),
    "CharDark": ((0.04, 0.05, 0.07), 0.20, 0.34),
    "CharEyeWhite": ((0.95, 0.95, 0.92), 0.0, 0.55),
    "CharVisor": ((0.02, 0.06, 0.12), 0.65, 0.90),
    "CharTacticalVisor": ((0.05, 0.25, 0.38), 0.55, 0.88),
    "CharJacket": ((0.20, 0.31, 0.40), 0.25, 0.38),
    "CharJacketTrim": ((0.94, 0.52, 0.22), 0.10, 0.40),
    "CharPants": ((0.17, 0.23, 0.34), 0.10, 0.38),
    "CharPack": ((0.33, 0.38, 0.43), 0.30, 0.42),
    "CharLed": ((0.40, 0.92, 1.0), 0.0, 0.35),
    "CharSuit": ((0.62, 0.68, 0.72), 0.12, 0.38),
    "CharCivilAccent": ((0.08, 0.58, 0.74), 0.20, 0.42),
}
MATS = {}
for name, (col, metal, rough) in MAT_COLORS.items():
    m = bpy.data.materials.new(name); m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (col[0], col[1], col[2], 1.0)
        bsdf.inputs["Metallic"].default_value = metal; bsdf.inputs["Roughness"].default_value = rough
    m.diffuse_color = (col[0], col[1], col[2], 1.0)
    MATS[name] = m

# ---------------- Геометрический аккумулятор части ----------------
def rot_x(a):
    c, s = math.cos(a), math.sin(a); return Matrix(((1,0,0),(0,c,-s),(0,s,c)))
def rot_y(a):
    c, s = math.cos(a), math.sin(a); return Matrix(((c,0,s),(0,1,0),(-s,0,c)))
def rot_z(a):
    c, s = math.cos(a), math.sin(a); return Matrix(((c,-s,0),(s,c,0),(0,0,1)))
def euler(rx=0.0, ry=0.0, rz=0.0):
    return rot_z(rz) @ rot_y(ry) @ rot_x(rx)

class Part:
    def __init__(self, name, pivot, bone):
        self.name = name; self.pivot = Vector(pivot); self.bone = bone
        self.verts = []; self.faces = []; self.face_mats = []; self.mats = []
    def mi(self, mat):
        if mat not in self.mats: self.mats.append(mat)
        return self.mats.index(mat)
    def add(self, verts, faces, mat, mat4=None, offset=(0,0,0)):
        base = len(self.verts); mi = self.mi(mat); off = Vector(offset)
        for v in verts:
            p = Vector(v)
            if mat4 is not None: p = mat4 @ p
            p = p + off; self.verts.append(p)
        for f in faces:
            self.faces.append(tuple(base + i for i in f)); self.face_mats.append(mi)
    # эллипсоид
    def ellipsoid(self, center, radii, mat, seg=14, rings=8, rot=None):
        vs = []; fs = []
        cx, cy, cz = center; rx, ry, rz = radii
        vs.append(V(0, ry, 0))  # top
        for j in range(1, rings):
            phi = math.pi * j / rings; sy = math.cos(phi); sr = math.sin(phi)
            for i in range(seg):
                th = 2 * math.pi * i / seg
                vs.append(V(rx * sr * math.cos(th), ry * sy, rz * sr * math.sin(th)))
        vs.append(V(0, -ry, 0))  # bottom
        for i in range(seg):
            fs.append((0, 1 + i, 1 + (i + 1) % seg))
        for j in range(rings - 2):
            a0 = 1 + j * seg; a1 = a0 + seg
            for i in range(seg):
                i2 = (i + 1) % seg
                fs.append((a0 + i, a1 + i, a1 + i2, a0 + i2))
        bot = 1 + (rings - 1) * seg; last = bot - seg
        for i in range(seg):
            fs.append((bot, last + (i + 1) % seg, last + i))
        self.add(vs, fs, mat, rot, center)
    # лофт по Y (кольца: (y, rx, rz[, cx, cz]))
    def loft(self, rings, mat, seg=12, rot=None, offset=(0,0,0), caps=True):
        vs = []; fs = []; n = len(rings)
        for r in rings:
            y, rx, rz = r[0], r[1], r[2]; cx = r[3] if len(r) > 3 else 0.0; cz = r[4] if len(r) > 4 else 0.0
            for i in range(seg):
                th = 2 * math.pi * i / seg
                vs.append(V(cx + rx * math.cos(th), y, cz + rz * math.sin(th)))
        for k in range(n - 1):
            a0 = k * seg; a1 = a0 + seg
            for i in range(seg):
                i2 = (i + 1) % seg
                fs.append((a0 + i, a1 + i, a1 + i2, a0 + i2))
        if caps:
            c0 = len(vs); r0 = rings[0]; vs.append(V(r0[3] if len(r0)>3 else 0, r0[0], r0[4] if len(r0)>4 else 0))
            c1 = len(vs); r1 = rings[-1]; vs.append(V(r1[3] if len(r1)>3 else 0, r1[0], r1[4] if len(r1)>4 else 0))
            for i in range(seg):
                i2 = (i + 1) % seg; fs.append((c0, i2, i)); fs.append((c1, (n-1)*seg + i, (n-1)*seg + i2))
        self.add(vs, fs, mat, rot, offset)
    # скруглённый параллелепипед через bmesh bevel
    def box(self, center, size, mat, bevel=0.0, seg=2, rot=None):
        bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1.0)
        sx, sy, sz = size
        for v in bm.verts: v.co.x *= sx; v.co.y *= sy; v.co.z *= sz
        if bevel > 0.0 and seg > 0:
            bm.edges.ensure_lookup_table(); bm.edges.index_update()
            bmesh.ops.bevel(bm, geom=list(bm.edges), offset=float(bevel), segments=int(seg), affect='EDGES', clamp_overlap=True)
        vs = [V(v.co.x, v.co.y, v.co.z) for v in bm.verts]
        bm.verts.index_update(); fs = [tuple(v.index for v in f.verts) for f in bm.faces]; bm.free()
        self.add(vs, fs, mat, rot, center)
    # капсула/труба между точками p0->p1
    def capsule(self, p0, p1, r0, r1, mat, seg=8, round_ends=True):
        a = Vector(p0); b = Vector(p1); d = b - a; L = d.length
        if L < 1e-5: return
        up = Vector((0, 1, 0)); q = up.rotation_difference(d.normalized()).to_matrix()
        rings = []
        if round_ends:
            rings.append((0.0, r0 * 0.35, r0 * 0.35)); rings.append((r0 * 0.45, r0 * 0.82, r0 * 0.82)); rings.append((r0 * 0.85, r0, r0))
        else:
            rings.append((0.0, r0, r0))
        steps = max(1, int(L / 0.14))
        for k in range(1, steps):
            t = k / steps; rr = r0 * (1 - t) + r1 * t
            rings.append((L * t, rr, rr))
        if round_ends:
            rings.append((L - r1 * 0.85, r1, r1)); rings.append((L - r1 * 0.45, r1 * 0.82, r1 * 0.82)); rings.append((L, r1 * 0.35, r1 * 0.35))
        else:
            rings.append((L, r1, r1))
        self.loft(rings, mat, seg=seg, rot=q, offset=a)
    # кольцо/пояс (тор вокруг Y)
    def torus(self, center, major_x, major_z, tube, mat, seg=18, tube_seg=7, rot=None):
        vs = []; fs = []
        for i in range(seg):
            a = 2 * math.pi * i / seg; cx = major_x * math.cos(a); cz = major_z * math.sin(a)
            nx, nz = math.cos(a), math.sin(a)
            for j in range(tube_seg):
                b = 2 * math.pi * j / tube_seg
                vs.append(V(cx + nx * tube * math.cos(b), tube * math.sin(b), cz + nz * tube * math.cos(b)))
        for i in range(seg):
            i2 = (i + 1) % seg
            for j in range(tube_seg):
                j2 = (j + 1) % tube_seg
                fs.append((i * tube_seg + j, i2 * tube_seg + j, i2 * tube_seg + j2, i * tube_seg + j2))
        self.add(vs, fs, mat, rot, center)

PARTS = {}
def part(name, pivot, bone):
    p = Part(name, pivot, bone); PARTS[name] = p; return p

# ---------------- Базовое тело: торс/таз/пояс (pivot Torso 0,1.30,0) ----------------
P = Vector((0, 1.30, 0))
p = part("BaseTorso", P, "Torso")
# таз и торс единым плавным силуэтом (в локальных координатах относительно 1.30)
p.loft([(-0.44, 0.135, 0.115), (-0.39, 0.175, 0.135), (-0.30, 0.185, 0.14), (-0.22, 0.165, 0.125), (-0.18, 0.16, 0.118)], "CharClothLegs", seg=14)  # таз/бёдра
p.loft([(-0.20, 0.16, 0.118), (-0.12, 0.172, 0.123), (-0.02, 0.205, 0.14), (0.10, 0.235, 0.148), (0.18, 0.24, 0.142), (0.235, 0.20, 0.122), (0.27, 0.135, 0.098), (0.295, 0.075, 0.075)], "CharClothTop", seg=16)  # торс/плечи/шея
p.torus((0, -0.21, 0), 0.168, 0.121, 0.026, "CharSuitDark", seg=20, tube_seg=6)  # ремень
p.loft([(-0.232, 0.171, 0.124), (-0.19, 0.169, 0.122)], "CharSuitDark", seg=16)  # пояс-лента
p.box((0, -0.21, 0.128), (0.075, 0.052, 0.028), "CharHazard", bevel=0.012, seg=2)  # пряжка
p.box((-0.06, -0.205, 0.135), (0.045, 0.036, 0.022), "CharAccent", bevel=0.008, seg=1)
p.box((0.06, -0.205, 0.135), (0.045, 0.036, 0.022), "CharAccent", bevel=0.008, seg=1)
# мягкий воротник-стойка у шеи
p.torus((0, 0.272, 0), 0.092, 0.078, 0.024, "CharSuitDark", seg=16, tube_seg=6)
# боковые карманы-намёки на базовом комбинезоне
for sx in (-1, 1):
    p.box((sx * 0.155, -0.05, 0.115), (0.08, 0.09, 0.022), "CharSuitDark", bevel=0.012, seg=1, rot=rot_y(sx * 0.32))
# молния базового комбинезона
p.box((0, 0.01, 0.146), (0.022, 0.36, 0.018), "CharSuitDark", bevel=0.006, seg=1)
p.box((0, 0.13, 0.149), (0.10, 0.028, 0.014), "CharAccent", bevel=0.006, seg=1)

# ---------------- Руки (pivots ArmL/R = ±0.35,1.45,0; elbows local 0,-0.34,0) ----------------
for side, sx, key in ((-1, -1, "L"), (1, 1, "R")):
    armN = "Arm" + key; elbN = armN + "Elbow"
    pv = (sx * 0.35, 1.45, 0)
    p = part(armN + "_Upper", pv, armN)
    p.loft([(0.03, 0.062, 0.065), (-0.01, 0.088, 0.09), (-0.07, 0.094, 0.095), (-0.16, 0.083, 0.086), (-0.27, 0.074, 0.077), (-0.34, 0.068, 0.071), (-0.355, 0.062, 0.065)], "CharClothTop", seg=12)
    p.ellipsoid((0, 0.0, 0), (0.098, 0.085, 0.098), "CharClothTop", seg=12, rings=7)  # мягкое плечо (не шар-сустав, а округлая дельта)
    p2 = part(armN + "_Forearm", (sx * 0.35, 1.11, 0), elbN)
    p2.loft([(0.035, 0.063, 0.066), (-0.01, 0.070, 0.074), (-0.08, 0.074, 0.078), (-0.18, 0.066, 0.070), (-0.27, 0.056, 0.060), (-0.315, 0.052, 0.056), (-0.335, 0.048, 0.052)], "CharClothTop", seg=12)
    p2.torus((0, -0.295, 0.01), 0.060, 0.061, 0.012, "CharSuitDark", seg=12, tube_seg=5)  # манжета
    # Кисть с пятью пальцами: мягкая ладонь + 4 пальца + большой палец
    ph = part(armN + "_Hand", (sx * 0.35, 1.11, 0), elbN)
    palm_c = V(0, -0.365, 0.042)
    ph.ellipsoid(palm_c, (0.036, 0.052, 0.052), "CharGlove", seg=12, rings=7)
    # 4 пальца веером вниз
    for fi in range(4):
        z = -0.012 + fi * 0.034; x = sx * 0.004 * (fi - 1.5) * 0.4
        a = palm_c + V(x, -0.036, z); b = a + V(x * 0.35, -0.062 - (0.006 if fi == 2 else 0.0), 0.004 * (fi - 1.5))
        ph.capsule(a, b, 0.0145, 0.0125, "CharGlove", seg=7, round_ends=True)
    # большой палец сбоку/спереди
    ph.capsule(palm_c + V(-sx * 0.028, -0.010, 0.030), palm_c + V(-sx * 0.045, -0.044, 0.058), 0.017, 0.014, "CharGlove", seg=7, round_ends=True)
    # тыльная накладка перчатки
    ph.box(palm_c + V(sx * 0.028, 0.005, 0.0), (0.016, 0.055, 0.070), "CharSuitDark", bevel=0.010, seg=1)

# ---------------- Ноги (pivots LegL/R = ±0.14,0.95,0; knees local 0,-0.45,0) ----------------
for side, sx, key in ((-1, -1, "L"), (1, 1, "R")):
    legN = "Leg" + key; kneeN = legN + "Knee"
    pv = (sx * 0.14, 0.95, 0)
    p = part(legN + "_Thigh", pv, legN)
    p.loft([(0.03, 0.070, 0.078), (-0.01, 0.092, 0.098), (-0.07, 0.098, 0.104), (-0.18, 0.091, 0.098), (-0.30, 0.084, 0.090), (-0.40, 0.078, 0.083), (-0.445, 0.074, 0.079)], "CharClothLegs", seg=12)
    p.ellipsoid((0, 0.0, 0), (0.102, 0.088, 0.108), "CharClothLegs", seg=12, rings=7)
    p2 = part(legN + "_Shin", (sx * 0.14, 0.50, 0), kneeN)
    p2.loft([(0.035, 0.070, 0.076), (0.0, 0.076, 0.082), (-0.07, 0.080, 0.088, 0, -0.008), (-0.18, 0.073, 0.080, 0, -0.006), (-0.30, 0.064, 0.068), (-0.385, 0.058, 0.062), (-0.425, 0.054, 0.058)], "CharClothLegs", seg=12)
    # базовый гражданский ботинок
    pf = part(legN + "_Foot", (sx * 0.14, 0.50, 0), kneeN)
    pf.ellipsoid((0, -0.455, 0.045), (0.070, 0.065, 0.140), "CharBoot", seg=14, rings=8)
    pf.box((0, -0.488, 0.080), (0.132, 0.040, 0.220), "CharSuitDark", bevel=0.022, seg=2)
    pf.box((0, -0.433, 0.175), (0.118, 0.035, 0.075), "CharHazard", bevel=0.014, seg=1)
    pf.torus((0, -0.405, -0.01), 0.070, 0.076, 0.014, "CharSuitDark", seg=12, tube_seg=5)

# ---------------- Голова и лицо (pivot HeadRoot 0,1.55,0) ----------------
HP = Vector((0, 1.55, 0))
p = part("HeadSkin", HP, "HeadRoot")
# шея
p.loft([(-0.075, 0.070, 0.070), (-0.03, 0.062, 0.062), (0.03, 0.060, 0.060), (0.075, 0.066, 0.066)], "CharSkin", seg=12)
# округлённая голова с мягкой челюстью/подбородком
p.loft([(0.045, 0.045, 0.050, 0, 0.012), (0.075, 0.078, 0.080, 0, 0.012), (0.115, 0.104, 0.102, 0, 0.010), (0.165, 0.116, 0.112, 0, 0.006), (0.220, 0.114, 0.110, 0, 0.002), (0.270, 0.102, 0.100, 0, -0.002), (0.315, 0.070, 0.072, 0, -0.004), (0.338, 0.030, 0.032, 0, -0.004)], "CharSkin", seg=18)
# уши
for sx in (-1, 1):
    p.ellipsoid((sx * 0.114, 0.185, 0.008), (0.024, 0.044, 0.022), "CharSkin", seg=10, rings=6, rot=rot_z(sx * 0.15))
    p.ellipsoid((sx * 0.119, 0.185, 0.018), (0.011, 0.026, 0.012), "CharClothLegs", seg=8, rings=5)
# нос
p.ellipsoid((0, 0.168, 0.120), (0.023, 0.035, 0.030), "CharSkin", seg=10, rings=6)
p.ellipsoid((0, 0.154, 0.139), (0.027, 0.022, 0.024), "CharSkin", seg=10, rings=6)
# щёки/скулы для выразительности
for sx in (-1, 1):
    p.ellipsoid((sx * 0.060, 0.140, 0.093), (0.048, 0.040, 0.040), "CharSkin", seg=10, rings=6)

# глаза: белки + радужка/зрачок
p = part("EyeWhiteL", HP, "HeadRoot"); p.ellipsoid((-0.048, 0.215, 0.101), (0.034, 0.031, 0.024), "CharEyeWhite", seg=12, rings=7)
p = part("EyeWhiteR", HP, "HeadRoot"); p.ellipsoid((0.048, 0.215, 0.101), (0.034, 0.031, 0.024), "CharEyeWhite", seg=12, rings=7)
p = part("EyeL", HP, "HeadRoot"); p.ellipsoid((-0.050, 0.213, 0.118), (0.017, 0.019, 0.012), "CharDark", seg=10, rings=6); p.ellipsoid((-0.044, 0.219, 0.127), (0.006, 0.006, 0.004), "CharEyeWhite", seg=8, rings=4)
p = part("EyeR", HP, "HeadRoot"); p.ellipsoid((0.050, 0.213, 0.118), (0.017, 0.019, 0.012), "CharDark", seg=10, rings=6); p.ellipsoid((0.044, 0.219, 0.127), (0.006, 0.006, 0.004), "CharEyeWhite", seg=8, rings=4)
p = part("BrowL", HP, "HeadRoot"); p.box((-0.050, 0.256, 0.111), (0.083, 0.018, 0.024), "CharHair", bevel=0.008, seg=2, rot=rot_z(-0.12))
p = part("BrowR", HP, "HeadRoot"); p.box((0.050, 0.256, 0.111), (0.083, 0.018, 0.024), "CharHair", bevel=0.008, seg=2, rot=rot_z(0.12))

# ---------------- Причёски (5 вариантов, pivot HeadRoot) ----------------
# 0 Короткая: объёмная шапка + чёлка + виски
p = part("Hair0_Cap", HP, "HeadRoot")
p.es = None
p.ellipsoid((0, 0.300, -0.024), (0.116, 0.092, 0.116), "CharHair", seg=16, rings=9)
p.box((0, 0.302, 0.074), (0.190, 0.050, 0.080), "CharHair", bevel=0.022, seg=2, rot=rot_x(-0.12))
p = part("Hair0_Fringe", HP, "HeadRoot"); p.ellipsoid((-0.028, 0.322, 0.084), (0.062, 0.035, 0.040), "CharHair", seg=10, rings=6, rot=rot_z(-0.25)); p.ellipsoid((0.050, 0.318, 0.078), (0.048, 0.030, 0.036), "CharHair", seg=10, rings=6, rot=rot_z(0.22))
p = part("Hair0_SideL", HP, "HeadRoot"); p.box((-0.108, 0.238, -0.002), (0.030, 0.110, 0.095), "CharHair", bevel=0.014, seg=2, rot=rot_y(0.08))
p = part("Hair0_SideR", HP, "HeadRoot"); p.box((0.108, 0.238, -0.002), (0.030, 0.110, 0.095), "CharHair", bevel=0.014, seg=2, rot=rot_y(-0.08))

# 1 Ирокез: короткая база + гребень из 3 объёмных прядей
p = part("Hair1_Base", HP, "HeadRoot"); p.ellipsoid((0, 0.286, -0.018), (0.113, 0.080, 0.113), "CharHair", seg=14, rings=8)
p = part("Hair1_CrestBack", HP, "HeadRoot"); p.ellipsoid((0, 0.350, -0.075), (0.032, 0.078, 0.052), "CharHair", seg=12, rings=7, rot=rot_x(0.38))
p = part("Hair1_CrestMid", HP, "HeadRoot"); p.ellipsoid((0, 0.380, 0.000), (0.034, 0.088, 0.060), "CharHair", seg=12, rings=7)
p = part("Hair1_CrestFront", HP, "HeadRoot"); p.ellipsoid((0, 0.352, 0.078), (0.030, 0.072, 0.052), "CharHair", seg=12, rings=7, rot=rot_x(-0.32))

# 2 Пучок: гладкая шапка + пучок сзади + чёлка
p = part("Hair2_Cap", HP, "HeadRoot"); p.ellipsoid((0, 0.294, -0.018), (0.117, 0.090, 0.117), "CharHair", seg=16, rings=9)
p = part("Hair2_Bun", HP, "HeadRoot"); p.ellipsoid((0, 0.286, -0.142), (0.066, 0.068, 0.060), "CharHair", seg=12, rings=8); p.torus((0, 0.286, -0.108), 0.045, 0.045, 0.016, "CharSuitDark", seg=12, tube_seg=5, rot=rot_x(math.pi/2))
p = part("Hair2_Fringe", HP, "HeadRoot"); p.ellipsoid((0.022, 0.318, 0.080), (0.074, 0.032, 0.040), "CharHair", seg=12, rings=6, rot=rot_z(0.18))

# 3 Длинные волосы: шапка, длинная спина, боковые пряди, чёлка
p = part("Hair3_Cap", HP, "HeadRoot"); p.ellipsoid((0, 0.298, -0.020), (0.118, 0.094, 0.118), "CharHair", seg=16, rings=9)
p = part("Hair3_Back", HP, "HeadRoot"); p.loft([(0.275, 0.105, 0.042, 0, -0.105), (0.20, 0.115, 0.046, 0, -0.112), (0.10, 0.112, 0.042, 0, -0.108), (0.02, 0.090, 0.034, 0, -0.095), (-0.03, 0.055, 0.022, 0, -0.085)], "CharHair", seg=14)
p = part("Hair3_LockL", HP, "HeadRoot"); p.capsule((-0.104, 0.245, 0.012), (-0.112, 0.025, 0.032), 0.028, 0.020, "CharHair", seg=9)
p = part("Hair3_LockR", HP, "HeadRoot"); p.capsule((0.104, 0.245, 0.012), (0.112, 0.025, 0.032), 0.028, 0.020, "CharHair", seg=9)
p = part("Hair3_Fringe", HP, "HeadRoot"); p.ellipsoid((-0.020, 0.320, 0.082), (0.082, 0.034, 0.042), "CharHair", seg=12, rings=6, rot=rot_z(-0.20)); p.ellipsoid((0.052, 0.312, 0.072), (0.044, 0.030, 0.036), "CharHair", seg=10, rings=5, rot=rot_z(0.26))

# 4 Бритый/щетина: тонкий слой по бокам/сзади + короткая линия роста
p = part("Hair4_Stubble", HP, "HeadRoot"); p.ellipsoid((0, 0.283, -0.030), (0.114, 0.072, 0.108), "CharHair", seg=14, rings=8)
p = part("Hair4_Front", HP, "HeadRoot"); p.box((0, 0.307, 0.062), (0.148, 0.020, 0.050), "CharHair", bevel=0.008, seg=1, rot=rot_x(-0.18))

# ---------------- Борода/усы и тактический визор (pivot HeadRoot) ----------------
p = part("Beard", HP, "HeadRoot")
p.loft([(0.060, 0.046, 0.050, 0, 0.070), (0.085, 0.082, 0.062, 0, 0.060), (0.118, 0.100, 0.058, 0, 0.042), (0.150, 0.102, 0.044, 0, 0.028), (0.176, 0.090, 0.030, 0, 0.020)], "CharHair", seg=14)
p = part("Mustache", HP, "HeadRoot"); p.ellipsoid((-0.030, 0.140, 0.118), (0.036, 0.014, 0.016), "CharHair", seg=10, rings=5, rot=rot_z(-0.15)); p.ellipsoid((0.030, 0.140, 0.118), (0.036, 0.014, 0.016), "CharHair", seg=10, rings=5, rot=rot_z(0.15))
p = part("BeardSideL", HP, "HeadRoot"); p.box((-0.096, 0.155, 0.040), (0.030, 0.105, 0.060), "CharHair", bevel=0.014, seg=2, rot=rot_y(0.10))
p = part("BeardSideR", HP, "HeadRoot"); p.box((0.096, 0.155, 0.040), (0.030, 0.105, 0.060), "CharHair", bevel=0.014, seg=2, rot=rot_y(-0.10))

p = part("TacticalVisor", HP, "HeadRoot"); p.ellipsoid((0, 0.215, 0.114), (0.116, 0.047, 0.040), "CharTacticalVisor", seg=16, rings=7)
p = part("VisorFrameTop", HP, "HeadRoot"); p.box((0, 0.262, 0.105), (0.232, 0.018, 0.060), "CharDark", bevel=0.010, seg=2)
p = part("VisorFrameBottom", HP, "HeadRoot"); p.box((0, 0.170, 0.105), (0.232, 0.018, 0.060), "CharDark", bevel=0.010, seg=2)
p = part("VisorStrapL", HP, "HeadRoot"); p.box((-0.114, 0.215, 0.022), (0.022, 0.042, 0.160), "CharDark", bevel=0.008, seg=1)
p = part("VisorStrapR", HP, "HeadRoot"); p.box((0.114, 0.215, 0.022), (0.022, 0.042, 0.160), "CharDark", bevel=0.008, seg=1)

# ---------------- Гражданская одежда (4 комплекта, pivot root 0,0,0) ----------------
OP = Vector((0, 0, 0))
def civ_item(name, bone="Torso"):
    return part(name, OP, bone)
p = civ_item("Civ0_Hem"); p.torus((0, 1.075, 0), 0.205, 0.145, 0.027, "CharCivilAccent", seg=20, tube_seg=6)
p = civ_item("Civ0_Collar"); p.torus((0, 1.535, 0), 0.155, 0.118, 0.026, "CharCivilAccent", seg=18, tube_seg=6)
p = civ_item("Civ0_Zip"); p.box((0, 1.30, 0.151), (0.026, 0.38, 0.018), "CharCivilAccent", bevel=0.006, seg=1)
p = civ_item("Civ0_PocketL"); p.box((-0.145, 1.20, 0.148), (0.115, 0.088, 0.026), "CharClothTop", bevel=0.016, seg=2, rot=rot_y(-0.28))
p = civ_item("Civ0_PocketR"); p.box((0.145, 1.20, 0.148), (0.115, 0.088, 0.026), "CharClothTop", bevel=0.016, seg=2, rot=rot_y(0.28))
p = civ_item("Civ0_SleevePatchL"); p.box((-0.205, 1.39, 0.120), (0.075, 0.055, 0.026), "CharCivilAccent", bevel=0.012, seg=2, rot=rot_y(-0.35))

p = civ_item("Civ1_Collar"); p.torus((0, 1.532, 0), 0.150, 0.114, 0.024, "CharCivilAccent", seg=18, tube_seg=6)
p = civ_item("Civ1_Zip"); p.box((0, 1.30, 0.151), (0.024, 0.40, 0.018), "CharCivilAccent", bevel=0.006, seg=1)
p = civ_item("Civ1_Badge"); p.box((0.105, 1.405, 0.154), (0.105, 0.070, 0.022), "CharCivilAccent", bevel=0.014, seg=2, rot=rot_y(0.15))
p = civ_item("Civ1_StrapL"); p.box((-0.075, 1.31, 0.150), (0.040, 0.39, 0.022), "CharSuitDark", bevel=0.010, seg=1, rot=rot_z(0.34))
p = civ_item("Civ1_StrapR"); p.box((0.075, 1.31, 0.151), (0.040, 0.39, 0.022), "CharSuitDark", bevel=0.010, seg=1, rot=rot_z(-0.34))
p = civ_item("Civ1_PouchL"); p.box((-0.165, 1.085, 0.135), (0.10, 0.09, 0.070), "CharSuitDark", bevel=0.022, seg=2, rot=rot_y(-0.18))
p = civ_item("Civ1_PouchR"); p.box((0.165, 1.085, 0.135), (0.10, 0.09, 0.070), "CharSuitDark", bevel=0.022, seg=2, rot=rot_y(0.18))

p = civ_item("Civ2_VestL"); p.box((-0.118, 1.315, 0.142), (0.150, 0.36, 0.045), "CharCivilAccent", bevel=0.028, seg=2, rot=rot_y(-0.22))
p = civ_item("Civ2_VestR"); p.box((0.118, 1.315, 0.142), (0.150, 0.36, 0.045), "CharCivilAccent", bevel=0.028, seg=2, rot=rot_y(0.22))
p = civ_item("Civ2_VestBack"); p.box((0, 1.315, -0.132), (0.330, 0.35, 0.045), "CharCivilAccent", bevel=0.028, seg=2)
p = civ_item("Civ2_Collar"); p.torus((0, 1.532, 0), 0.150, 0.114, 0.024, "CharCivilAccent", seg=18, tube_seg=6)
p = civ_item("Civ2_ToolLoop"); p.torus((-0.215, 1.17, 0.085), 0.040, 0.040, 0.013, "CharHazard", seg=12, tube_seg=5, rot=rot_x(math.pi/2))
p = civ_item("Civ2_PocketL"); p.box((-0.175, 1.165, 0.105), (0.095, 0.080, 0.032), "CharClothTop", bevel=0.016, seg=2, rot=rot_y(-0.30))
p = civ_item("Civ2_PocketR"); p.box((0.175, 1.165, 0.105), (0.095, 0.080, 0.032), "CharClothTop", bevel=0.016, seg=2, rot=rot_y(0.30))

p = civ_item("Civ3_Hood"); p.loft([(1.435, 0.155, 0.105, 0, -0.078), (1.495, 0.175, 0.115, 0, -0.095), (1.555, 0.140, 0.095, 0, -0.090), (1.590, 0.085, 0.060, 0, -0.080)], "CharCivilAccent", seg=14)
p = civ_item("Civ3_Pocket"); p.box((0, 1.165, 0.146), (0.245, 0.115, 0.032), "CharCivilAccent", bevel=0.022, seg=2, rot=rot_x(-0.08))
p = civ_item("Civ3_DrawL"); p.capsule((-0.050, 1.455, 0.128), (-0.058, 1.345, 0.148), 0.012, 0.010, "CharHazard", seg=7)
p = civ_item("Civ3_DrawR"); p.capsule((0.050, 1.455, 0.128), (0.058, 1.345, 0.148), 0.012, 0.010, "CharHazard", seg=7)
p = civ_item("Civ3_CuffHem"); p.torus((0, 1.078, 0), 0.200, 0.142, 0.024, "CharCivilAccent", seg=18, tube_seg=6)

# ---------------- Шлем (pivot HeadRoot, под HelmetGroup) ----------------
p = part("Helmet", HP, "HeadRoot")
p.loft([(0.005, 0.135, 0.130), (0.040, 0.178, 0.166), (0.105, 0.202, 0.184, 0, -0.004), (0.190, 0.210, 0.192, 0, -0.006), (0.275, 0.192, 0.178, 0, -0.004), (0.345, 0.145, 0.138), (0.392, 0.078, 0.078), (0.414, 0.030, 0.030)], "CharSuit", seg=20)
p.box((0, 0.060, 0.118), (0.190, 0.090, 0.105), "CharSuitDark", bevel=0.030, seg=2)  # подбородочная/челюстная броня
p = part("HelmetCrest", HP, "HeadRoot"); p.loft([(0.350, 0.036, 0.150, 0, 0.000), (0.390, 0.032, 0.135, 0, 0.000), (0.418, 0.022, 0.095, 0, 0.000), (0.428, 0.010, 0.045, 0, 0.000)], "CharSuitDark", seg=12)
p = part("HelmetJaw", HP, "HeadRoot"); p.torus((0, 0.050, 0), 0.160, 0.145, 0.028, "CharSuitDark", seg=18, tube_seg=7)
p = part("HelmetEarL", HP, "HeadRoot"); p.box((-0.188, 0.190, 0.000), (0.052, 0.105, 0.105), "CharSuitDark", bevel=0.022, seg=2); p.ellipsoid((-0.216, 0.190, 0.0), (0.022, 0.040, 0.040), "CharAccent", seg=10, rings=5)
p = part("HelmetEarR", HP, "HeadRoot"); p.box((0.188, 0.190, 0.000), (0.052, 0.105, 0.105), "CharSuitDark", bevel=0.022, seg=2); p.ellipsoid((0.216, 0.190, 0.0), (0.022, 0.040, 0.040), "CharAccent", seg=10, rings=5)
p = part("HelmetVisorFrame", HP, "HeadRoot"); p.ellipsoid((0, 0.215, 0.116), (0.152, 0.108, 0.085), "CharSuitDark", seg=18, rings=9)
p = part("Visor", HP, "HeadRoot"); p.ellipsoid((0, 0.215, 0.127), (0.138, 0.092, 0.084), "CharVisor", seg=18, rings=9)
p = part("HelmetStripe", HP, "HeadRoot"); p.box((0, 0.405, -0.006), (0.070, 0.024, 0.185), "CharHazard", bevel=0.010, seg=2)
p = part("LampL", HP, "HeadRoot"); p.ellipsoid((-0.110, 0.366, 0.095), (0.042, 0.040, 0.038), "CharLed", seg=12, rings=6)
p = part("LampR", HP, "HeadRoot"); p.ellipsoid((0.110, 0.366, 0.095), (0.042, 0.040, 0.038), "CharLed", seg=12, rings=6)
p = part("HelmetVentL", HP, "HeadRoot"); p.box((-0.115, 0.320, 0.142), (0.075, 0.055, 0.024), "CharDark", bevel=0.010, seg=1, rot=rot_x(-0.25))
p = part("HelmetVentR", HP, "HeadRoot"); p.box((0.115, 0.320, 0.142), (0.075, 0.055, 0.024), "CharDark", bevel=0.010, seg=1, rot=rot_x(-0.25))
p = part("HelmetAntennaL", HP, "HeadRoot"); p.capsule((-0.150, 0.315, -0.090), (-0.170, 0.470, -0.110), 0.012, 0.006, "CharSuitDark", seg=7)
p = part("HelmetAntennaR", HP, "HeadRoot"); p.capsule((0.150, 0.315, -0.090), (0.165, 0.445, -0.105), 0.012, 0.007, "CharSuitDark", seg=7)

# ---------------- Скафандр: куртка (Torso pivot 0,1.30,0; рукава — локально к плечам/локтям) ----------------
p = part("JacketTorso", P, "Torso")
p.loft([(-0.265, 0.235, 0.165), (-0.225, 0.270, 0.188), (-0.12, 0.275, 0.188), (-0.02, 0.292, 0.196), (0.10, 0.302, 0.190), (0.18, 0.300, 0.176), (0.235, 0.245, 0.150), (0.275, 0.165, 0.118)], "CharJacket", seg=18)
p.torus((0, -0.245, 0), 0.270, 0.184, 0.030, "CharSuitDark", seg=20, tube_seg=6)  # нижний пояс куртки
p.torus((0, 0.252, 0), 0.175, 0.122, 0.034, "CharSuitDark", seg=18, tube_seg=6)  # воротник
p.box((0, 0.035, 0.190), (0.300, 0.230, 0.060), "CharSuitDark", bevel=0.026, seg=2)  # нагрудная панель
p.box((0, 0.060, 0.226), (0.185, 0.045, 0.020), "CharAccent", bevel=0.010, seg=2)  # бирюзовая полоса
p.box((0, 0.020, 0.231), (0.028, 0.350, 0.016), "CharJacketTrim", bevel=0.008, seg=1)  # оранжевая молния
for sx in (-1, 1):
    p.box((sx * 0.148, -0.115, 0.145), (0.110, 0.105, 0.045), "CharJacketTrim", bevel=0.022, seg=2, rot=rot_y(sx * 0.30))  # карманы
    p.box((sx * 0.255, 0.120, 0.020), (0.090, 0.050, 0.110), "CharJacket", bevel=0.024, seg=2, rot=rot_z(sx * 0.10))  # боковые рёбра
    p.box((sx * 0.265, -0.060, 0.025), (0.060, 0.025, 0.095), "CharAccent", bevel=0.010, seg=1)  # бирюзовые вставки
for sx in (-1, 1):
    p.box((sx * 0.190, 0.105, 0.155), (0.055, 0.045, 0.024), "CharHazard", bevel=0.010, seg=1, rot=rot_y(sx * 0.25))  # жёлтые метки
p.box((0, 0.100, -0.180), (0.330, 0.220, 0.038), "CharSuitDark", bevel=0.022, seg=2)  # спинная пластина
p.torus((0, -0.02, 0), 0.285, 0.198, 0.018, "CharJacketTrim", seg=20, tube_seg=5)  # тонкий оранжевый кант

for side, sx, key in ((-1, -1, "L"), (1, 1, "R")):
    armN = "Arm" + key; elbN = armN + "Elbow"
    p = part("Jacket" + armN + "_Upper", (sx * 0.35, 1.45, 0), armN)
    p.loft([(0.045, 0.070, 0.074), (0.005, 0.100, 0.105), (-0.06, 0.108, 0.112), (-0.16, 0.098, 0.102), (-0.27, 0.090, 0.094), (-0.34, 0.084, 0.087), (-0.36, 0.076, 0.079)], "CharJacket", seg=14)
    p.ellipsoid((0, 0.005, 0), (0.118, 0.100, 0.118), "CharJacket", seg=14, rings=8)  # мягкий наплечник
    p.ellipsoid((sx * 0.090, 0.030, 0), (0.050, 0.042, 0.075), "CharSuitDark", seg=10, rings=5)  # тёмная вставка плеча
    p = part("Jacket" + armN + "_Forearm", (sx * 0.35, 1.11, 0), elbN)
    p.loft([(0.035, 0.074, 0.078), (-0.01, 0.082, 0.086), (-0.08, 0.085, 0.089), (-0.18, 0.075, 0.079), (-0.27, 0.064, 0.068), (-0.32, 0.060, 0.064), (-0.345, 0.054, 0.058)], "CharJacket", seg=14)
    p.torus((0, -0.285, 0.012), 0.062, 0.068, 0.022, "CharAccent", seg=14, tube_seg=6)  # бирюзовая манжета

# ---------------- Скафандр: штаны и ботинки ----------------
for side, sx, key in ((-1, -1, "L"), (1, 1, "R")):
    legN = "Leg" + key; kneeN = legN + "Knee"
    p = part("PantsThigh" + key, (sx * 0.14, 0.95, 0), legN)
    p.loft([(0.045, 0.080, 0.088), (0.0, 0.102, 0.108), (-0.07, 0.110, 0.114), (-0.18, 0.102, 0.108), (-0.30, 0.094, 0.100), (-0.40, 0.086, 0.092), (-0.445, 0.080, 0.086)], "CharPants", seg=14)
    p.ellipsoid((0, 0.0, 0), (0.110, 0.092, 0.116), "CharPants", seg=12, rings=7)
    p.box((0, -0.20, 0.070), (0.030, 0.340, 0.030), "CharJacketTrim", bevel=0.010, seg=1)
    p = part("PantsShin" + key, (sx * 0.14, 0.50, 0), kneeN)
    p.loft([(0.035, 0.078, 0.084), (0.0, 0.086, 0.092), (-0.07, 0.090, 0.098, 0, -0.010), (-0.18, 0.082, 0.088, 0, -0.008), (-0.30, 0.072, 0.076), (-0.385, 0.066, 0.070), (-0.430, 0.060, 0.064)], "CharPants", seg=14)
    p.ellipsoid((0, 0.005, 0.078), (0.075, 0.085, 0.040), "CharAccent", seg=10, rings=6)  # наколенник
    p.box((0, 0.005, 0.100), (0.090, 0.070, 0.024), "CharJacketTrim", bevel=0.012, seg=1)  # оранжевая вставка наколенника
    pb = part("SuitBoot" + key, (sx * 0.14, 0.50, 0), kneeN)
    pb.ellipsoid((0, -0.445, 0.038), (0.086, 0.068, 0.130), "CharSuitDark", seg=14, rings=8)
    pb.box((0, -0.482, 0.075), (0.150, 0.052, 0.255), "CharSuitDark", bevel=0.026, seg=2)
    pb.box((0, -0.485, 0.170), (0.142, 0.060, 0.088), "CharSuitDark", bevel=0.024, seg=2)
    pb.box((0, -0.425, 0.190), (0.126, 0.032, 0.070), "CharHazard", bevel=0.014, seg=2)
    pb.torus((0, -0.405, -0.005), 0.078, 0.084, 0.020, "CharAccent", seg=14, tube_seg=6)  # бирюзовый манжет ботинка
    pb.box((0, -0.512, 0.060), (0.160, 0.026, 0.270), "CharDark", bevel=0.012, seg=2)  # подошва

# ---------------- Рюкзак жизнеобеспечения (pivot root, в осях персонажа) ----------------
p = part("Backpack", OP, "Torso")
p.box((0, 1.33, -0.255), (0.410, 0.455, 0.210), "CharPack", bevel=0.075, seg=3)  # мягкий корпус
p.box((0, 1.365, -0.345), (0.310, 0.180, 0.085), "CharSuitDark", bevel=0.040, seg=2)  # задняя панель
p.box((0, 1.480, -0.380), (0.245, 0.030, 0.018), "CharLed", bevel=0.010, seg=1)  # LED-полоса
p.box((0, 1.320, -0.395), (0.170, 0.026, 0.014), "CharAccent", bevel=0.007, seg=1)
for sx in (-1, 1):
    p.capsule((sx * 0.150, 1.115, -0.340), (sx * 0.150, 1.505, -0.340), 0.060, 0.060, "CharSuitDark", seg=12, round_ends=True)  # баллоны
    p.capsule((sx * 0.150, 1.535, -0.340), (sx * 0.150, 1.590, -0.340), 0.036, 0.030, "CharHazard", seg=10, round_ends=True)  # колпачки
    p.torus((sx * 0.150, 1.425, -0.340), 0.060, 0.060, 0.014, "CharAccent", seg=12, tube_seg=5)  # кольца крепления
    p.box((sx * 0.185, 1.300, 0.090), (0.050, 0.360, 0.035), "CharSuitDark", bevel=0.014, seg=2, rot=rot_z(sx * 0.08))  # лямки спереди
    p.box((sx * 0.115, 1.505, 0.000), (0.055, 0.040, 0.300), "CharSuitDark", bevel=0.014, seg=2)  # плечевые лямки
p.box((0, 1.105, -0.250), (0.300, 0.070, 0.150), "CharSuitDark", bevel=0.030, seg=2)  # нижний карман

# ---------------- Финализация: создать меши, материалы, Armature, веса ----------------
def make_object(p):
    mesh = bpy.data.meshes.new(p.name + "_Mesh")
    bverts = [B(v) for v in p.verts]
    mesh.from_pydata(bverts, [], p.faces)
    mesh.update()
    for mname in p.mats: mesh.materials.append(MATS[mname])
    for i, poly in enumerate(mesh.polygons):
        poly.material_index = p.face_mats[i]; poly.use_smooth = True
    # корректные наружные нормали после зеркалирования X
    bm = bmesh.new(); bm.from_mesh(mesh); bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces)); bm.to_mesh(mesh); bm.free()
    mesh.update()
    ob = bpy.data.objects.new(p.name, mesh); scene.collection.objects.link(ob)
    ob.location = B(p.pivot)
    return ob

objects = [make_object(p) for p in PARTS.values()]

# Armature: кости совпадают с путями Animator Controller (PlayerBody).
arm_data = bpy.data.armatures.new("CrewRig"); rig = bpy.data.objects.new("CrewRig", arm_data); scene.collection.objects.link(rig)
bpy.context.view_layer.objects.active = rig; bpy.ops.object.mode_set(mode='EDIT')
BONES = [
    ("Root", None, (0, 0, 0), (0, 0.20, 0)),
    ("Torso", "Root", (0, 1.15, 0), (0, 1.55, 0)),
    ("HeadRoot", "Torso", (0, 1.55, 0), (0, 1.90, 0)),
    ("ArmL", "Torso", (-0.35, 1.45, 0), (-0.35, 1.11, 0)),
    ("ArmLElbow", "ArmL", (-0.35, 1.11, 0), (-0.35, 0.77, 0.04)),
    ("ArmR", "Torso", (0.35, 1.45, 0), (0.35, 1.11, 0)),
    ("ArmRElbow", "ArmR", (0.35, 1.11, 0), (0.35, 0.73, 0.04)),
    ("HandSocket", "ArmRElbow", (0.35, 0.73, 0.07), (0.35, 0.65, 0.12)),
    ("LegL", "Root", (-0.14, 0.95, 0), (-0.14, 0.50, 0)),
    ("LegLKnee", "LegL", (-0.14, 0.50, 0), (-0.14, 0.05, 0.05)),
    ("LegR", "Root", (0.14, 0.95, 0), (0.14, 0.50, 0)),
    ("LegRKnee", "LegR", (0.14, 0.50, 0), (0.14, 0.05, 0.05)),
]
for name, parent, head, tail in BONES:
    eb = arm_data.edit_bones.new(name); eb.head = B(head); eb.tail = B(tail); eb.roll = 0.0
    if parent: eb.parent = arm_data.edit_bones[parent]; eb.use_connect = False
bpy.ops.object.mode_set(mode='OBJECT')

# Привязка: каждая часть получает vertex group (weight 1.0) + Armature modifier (чистый риг для Animator).
for p in PARTS.values():
    ob = bpy.data.objects[p.name]
    vg = ob.vertex_groups.new(name=p.bone); vg.add(list(range(len(ob.data.vertices))), 1.0, 'REPLACE')
    mod = ob.modifiers.new("Armature", 'ARMATURE'); mod.object = rig; mod.use_vertex_groups = True
    ob.parent = rig

# Экспорт FBX.
bpy.ops.object.select_all(action='SELECT')
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.fbx(
    filepath=OUT, use_selection=False, object_types={"MESH", "ARMATURE", "EMPTY"},
    apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
    add_leaf_bones=False, bake_anim=False, bake_space_transform=False, mesh_smooth_type="FACE",
    use_mesh_modifiers=False, path_mode="AUTO", embed_textures=False
)
# Диагностика.
tri = sum(len(poly.vertices) - 2 for ob in objects for poly in ob.data.polygons)
print(f"[Crew] STYLIZED_CREW_FBX_OK objects={len(objects)} verts={sum(len(o.data.vertices) for o in objects)} tris={tri} bones={len(arm_data.bones)} mats={len(MATS)} -> {OUT}")
