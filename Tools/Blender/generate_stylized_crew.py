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
    # v0.88: low-poly faceted astronaut по референсу — тёплый молочно-белый, safety orange, тёмно-синий, графит, золотой визор.
    "CharSkin": ((0.86, 0.68, 0.56), 0.0, 0.42),
    "CharHair": ((0.16, 0.12, 0.10), 0.0, 0.30),
    "CharClothTop": ((0.82, 0.79, 0.72), 0.05, 0.55),
    "CharClothLegs": ((0.78, 0.76, 0.70), 0.05, 0.55),
    "CharGlove": ((0.23, 0.25, 0.27), 0.12, 0.42),
    "CharBoot": ((0.70, 0.70, 0.67), 0.05, 0.48),
    "CharSuitDark": ((0.065, 0.105, 0.175), 0.20, 0.44),
    "CharAccent": ((0.095, 0.165, 0.285), 0.25, 0.42),
    "CharHazard": ((0.84, 0.66, 0.24), 0.35, 0.40),
    "CharDark": ((0.045, 0.050, 0.060), 0.20, 0.40),
    "CharEyeWhite": ((0.95, 0.95, 0.92), 0.0, 0.55),
    "CharVisor": ((0.055, 0.055, 0.035), 0.82, 0.16),
    "CharTacticalVisor": ((0.05, 0.25, 0.38), 0.55, 0.88),
    "CharJacket": ((0.87, 0.84, 0.77), 0.05, 0.55),
    "CharJacketTrim": ((0.86, 0.29, 0.055), 0.08, 0.42),
    "CharPants": ((0.85, 0.82, 0.75), 0.05, 0.52),
    "CharPack": ((0.78, 0.79, 0.76), 0.10, 0.46),
    "CharLed": ((0.86, 0.62, 0.24), 0.0, 0.35),
    "CharSuit": ((0.87, 0.84, 0.77), 0.05, 0.52),
    "CharCivilAccent": ((0.10, 0.17, 0.29), 0.20, 0.42),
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
        self.subsurf = 0  # v0.66: уровень Subdivision Surface (применяется в make_object).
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
    # v0.88: много-материальная геометрия (полосы костюма, грани визора) в одном вызове.
    def add_multi(self, verts, faces, face_mats, mat4=None, offset=(0,0,0)):
        base = len(self.verts); off = Vector(offset)
        for v in verts:
            p = Vector(v)
            if mat4 is not None: p = mat4 @ p
            p = p + off; self.verts.append(p)
        for f, mat in zip(faces, face_mats):
            self.faces.append(tuple(base + i for i in f)); self.face_mats.append(self.mi(mat))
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
    # v0.88: лофт с разными материалами по поясам (цветные блоки костюма без z-fighting).
    def loft_multi(self, rings, strip_mats, seg=16, rot=None, offset=(0,0,0), cap_start_mat=None, cap_end_mat=None):
        vs = []; faces = []; fms = []; n = len(rings)
        assert len(strip_mats) == n - 1, f"loft_multi: {len(strip_mats)} mats for {n} rings"
        for r in rings:
            y, rx, rz = r[0], r[1], r[2]; cx = r[3] if len(r) > 3 else 0.0; cz = r[4] if len(r) > 4 else 0.0
            for i in range(seg):
                th = 2 * math.pi * i / seg
                vs.append(V(cx + rx * math.cos(th), y, cz + rz * math.sin(th)))
        for k in range(n - 1):
            a0 = k * seg; a1 = a0 + seg
            for i in range(seg):
                i2 = (i + 1) % seg
                faces.append((a0 + i, a1 + i, a1 + i2, a0 + i2)); fms.append(strip_mats[k])
        if cap_start_mat is not None:
            c0 = len(vs); r0 = rings[0]; vs.append(V(r0[3] if len(r0) > 3 else 0, r0[0], r0[4] if len(r0) > 4 else 0))
            for i in range(seg):
                i2 = (i + 1) % seg; faces.append((c0, i2, i)); fms.append(cap_start_mat)
        if cap_end_mat is not None:
            c1 = len(vs); r1 = rings[-1]; vs.append(V(r1[3] if len(r1) > 3 else 0, r1[0], r1[4] if len(r1) > 4 else 0))
            for i in range(seg):
                i2 = (i + 1) % seg; faces.append((c1, (n - 1) * seg + i, (n - 1) * seg + i2)); fms.append(cap_end_mat)
        self.add_multi(vs, faces, fms, rot, offset)
    # скруглённый параллелепипед через bmesh bevel
    def box(self, center, size, mat, bevel=0.0, seg=2, rot=None):
        bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1.0)
        sx, sy, sz = size
        for v in bm.verts: v.co.x *= sx; v.co.y *= sy; v.co.z *= sz
        if bevel > 0.0 and seg > 0:
            bm.edges.ensure_lookup_table(); bm.edges.index_update()
            bv = min(float(bevel), 0.45 * min(sx, sy, sz))  # v0.78: не даём bevel превысить половину толщины (без clamp_overlap-артефактов).
            bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bv, segments=int(seg), affect='EDGES', clamp_overlap=False)
        vs = [V(v.co.x, v.co.y, v.co.z) for v in bm.verts]
        bm.verts.index_update(); fs = [tuple(v.index for v in f.verts) for f in bm.faces]; bm.free()
        self.add(vs, fs, mat, rot, center)
    # v0.79: скульптурная плита/подушка/подсумок — суперэллипс в плане (X,Y) с плавным скруглением кромок по толщине Z.
    def slab(self, center, size, mat, power=2.8, rim=0.65, seg=28, rot=None):
        w, h, d = float(size[0]), float(size[1]), float(size[2]); a = w * 0.5; b = h * 0.5; hd = d * 0.5
        sec = [(-1.0, rim), (-0.93, rim + (1.0 - rim) * 0.55), (-0.72, rim + (1.0 - rim) * 0.88), (-0.30, 1.0),
               (0.30, 1.0), (0.72, rim + (1.0 - rim) * 0.88), (0.93, rim + (1.0 - rim) * 0.55), (1.0, rim)]
        vs = []; fs = []; ep = 2.0 / float(power)
        for zf, sc in sec:
            z = hd * zf
            for i in range(seg):
                th = 2.0 * math.pi * i / seg; ct = math.cos(th); st = math.sin(th)
                x = a * sc * (1.0 if ct >= 0 else -1.0) * (abs(ct) ** ep)
                y = b * sc * (1.0 if st >= 0 else -1.0) * (abs(st) ** ep)
                vs.append(V(x, y, z))
        n = len(sec)
        for k in range(n - 1):
            a0 = k * seg; a1 = a0 + seg
            for i in range(seg):
                i2 = (i + 1) % seg; fs.append((a0 + i, a0 + i2, a1 + i2, a1 + i))
        c0 = len(vs); vs.append(V(0, 0, -hd)); c1 = len(vs); vs.append(V(0, 0, hd))
        for i in range(seg):
            i2 = (i + 1) % seg; fs.append((c0, i2, i)); fs.append((c1, (n - 1) * seg + i, (n - 1) * seg + i2))
        self.add(vs, fs, mat, rot, center)

    # v0.79: скульптурная пластина по произвольному выпуклому 2D-контуру (X,Y) с фаской/скруглением по толщине Z.
    def outline_slab(self, center, pts, depth, mat, rim=0.80, rot=None, scales=None):
        pts = [(float(x), float(y)) for x, y in pts]; mx = sum(p[0] for p in pts) / len(pts); my = sum(p[1] for p in pts) / len(pts)
        hd = float(depth) * 0.5; m = len(pts)
        sec = scales if scales is not None else [(-1.0, rim), (-0.92, rim + (1.0 - rim) * 0.60), (-0.68, rim + (1.0 - rim) * 0.90),
                                                 (-0.25, 1.0), (0.25, 1.0), (0.68, rim + (1.0 - rim) * 0.90), (0.92, rim + (1.0 - rim) * 0.60), (1.0, rim)]
        vs = []; fs = []
        for zf, sc in sec:
            z = hd * zf
            for (x, y) in pts: vs.append(V(mx + (x - mx) * sc, my + (y - my) * sc, z))
        n = len(sec)
        for k in range(n - 1):
            a0 = k * m; a1 = a0 + m
            for i in range(m):
                i2 = (i + 1) % m; fs.append((a0 + i, a0 + i2, a1 + i2, a1 + i))
        c0 = len(vs); vs.append(V(mx, my, -hd)); c1 = len(vs); vs.append(V(mx, my, hd))
        for i in range(m):
            i2 = (i + 1) % m; fs.append((c0, i2, i)); fs.append((c1, (n - 1) * m + i, (n - 1) * m + i2))
        self.add(vs, fs, mat, rot, center)

    # v0.79: лофт вдоль Z (кольца: (z, rx, ry[, cx, cy]) — эллипсы в плоскости XY), для обуви/подошв/вытянутых форм.
    def loft_z(self, rings, mat, seg=24, rot=None, offset=(0, 0, 0), caps=True):
        vs = []; fs = []; n = len(rings)
        for r in rings:
            z, rx, ry = r[0], r[1], r[2]; cx = r[3] if len(r) > 3 else 0.0; cy = r[4] if len(r) > 4 else 0.0
            for i in range(seg):
                th = 2.0 * math.pi * i / seg
                vs.append(V(cx + rx * math.cos(th), cy + ry * math.sin(th), z))
        for k in range(n - 1):
            a0 = k * seg; a1 = a0 + seg
            for i in range(seg):
                i2 = (i + 1) % seg; fs.append((a0 + i, a0 + i2, a1 + i2, a1 + i))
        if caps:
            c0 = len(vs); r0 = rings[0]; vs.append(V(r0[3] if len(r0) > 3 else 0.0, r0[4] if len(r0) > 4 else 0.0, r0[0]))
            c1 = len(vs); r1 = rings[-1]; vs.append(V(r1[3] if len(r1) > 3 else 0.0, r1[4] if len(r1) > 4 else 0.0, r1[0]))
            for i in range(seg):
                i2 = (i + 1) % seg; fs.append((c0, i2, i)); fs.append((c1, (n - 1) * seg + i, (n - 1) * seg + i2))
        self.add(vs, fs, mat, rot, offset)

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

    # v0.66: плавная трубка по произвольной траектории с переменным радиусом (пальцы/анатомические конечности; без шаров-шарниров).
    def tube_path(self, pts, radii, mat, seg=12, cap=True, scale_xy=None):
        P = [Vector(p) for p in pts]; n = len(P)
        if n < 2: return
        tang = []
        for i in range(n):
            t = P[min(i + 1, n - 1)] - P[max(i - 1, 0)]
            if t.length < 1e-9: t = Vector((0, -1, 0))
            tang.append(t.normalized())
        ref = Vector((1, 0, 0)) if abs(tang[0].dot(Vector((1, 0, 0)))) < 0.9 else Vector((0, 0, 1))
        nrm = (ref - tang[0] * ref.dot(tang[0])).normalized()
        vs = []; fs = []; cur_n = nrm
        for i in range(n):
            t = tang[i]
            if i > 0:
                axis = tang[i - 1].cross(t)
                if axis.length > 1e-7:
                    axis.normalize(); ang = tang[i - 1].angle(t); cur_n = Matrix.Rotation(ang, 3, axis) @ cur_n
                cur_n = (cur_n - t * cur_n.dot(t)).normalized()
            b = t.cross(cur_n).normalized()
            rr = radii[i]; sxr, syr = scale_xy if scale_xy is not None else (1.0, 1.0)
            for j in range(seg):
                a = 2 * math.pi * j / seg
                vs.append(P[i] + cur_n * (rr * math.cos(a) * sxr) + b * (rr * math.sin(a) * syr))
        for i in range(n - 1):
            a0 = i * seg; a1 = (i + 1) * seg
            for j in range(seg):
                j2 = (j + 1) % seg
                fs.append((a0 + j, a0 + j2, a1 + j2, a1 + j))
        if cap:
            c0 = len(vs); vs.append(P[0]); c1 = len(vs); vs.append(P[-1])
            for j in range(seg):
                j2 = (j + 1) % seg
                fs.append((c0, j2, j)); fs.append((c1, (n - 1) * seg + j, (n - 1) * seg + j2))
        self.add(vs, fs, mat)

PARTS = {}
def part(name, pivot, bone):
    p = Part(name, pivot, bone); PARTS[name] = p; return p

def add_hose(ob, pts, r, mat="CharDark", seg=10):
    """v0.79: гофрированный шланг (чередование радиусов) по траектории."""
    rr = [r * (1.20 if i % 2 else 0.95) for i in range(len(pts))]
    ob.tube_path([V(*pt) for pt in pts], rr, mat, seg=seg)

def add_dome(ob, center, radii, mat, seg=16, rings=8, rot=None):
    """v0.79: округлая накладка/кнопка/заклёпка-полусфера (эллипсоид)."""
    ob.ellipsoid(center, radii, mat, seg=seg, rings=rings, rot=rot)

def add_pouch(ob, sx, ang, y, size, rx=0.282, rz=0.195, mat="CharSuitDark", flap_mat="CharJacketTrim", btn_mat="CharHazard", seg=28):
    """v0.79: округлый подсумок на поясе-эллипсе (rx,rz): мягкий корпус, клапан-язычок и круглая кнопка."""
    nx, nz = math.sin(ang), math.cos(ang); px, pz = rx * nx, rz * nz
    nnx, nnz = nz / rx, nx / rz; ln = math.hypot(nnx, nnz); nnx /= ln; nnz /= ln
    rot = rot_y(sx * math.atan2(nnx, nnz))
    w, h, d = size; embed = 0.012; co = d * 0.5 - embed
    ob.slab((sx * (px + nnx * co), y, pz + nnz * co), (w, h, d), mat, power=2.5, rim=0.52, rot=rot, seg=seg)
    fd = max(0.022, d * 0.46); fh = h * 0.34; fo = co + d * 0.5 + fd * 0.5 - 0.010; fy = y + h * 0.29
    ob.slab((sx * (px + nnx * fo), fy, pz + nnz * fo), (w * 0.96, fh, fd), flap_mat, power=2.3, rim=0.55, rot=rot, seg=24)
    bo = fo + fd * 0.5 + 0.001
    ob.ellipsoid((sx * (px + nnx * bo), fy - fh * 0.06, pz + nnz * bo), (0.016, 0.015, 0.010), btn_mat, seg=14, rings=7, rot=rot)

def add_carabiner(ob, sx, ang, y, rx=0.282, rz=0.195, ring=True, tag=False, mat="CharJacketTrim"):
    """v0.79: карабин на поясе (вертикальное кольцо + стропа + защёлка + бирка)."""
    nx, nz = math.sin(ang), math.cos(ang); px, pz = rx * nx, rz * nz
    nnx, nnz = nz / rx, nx / rz; ln = math.hypot(nnx, nnz); nnx /= ln; nnz /= ln
    ox, oz = px + nnx * 0.030, pz + nnz * 0.030
    ob.ellipsoid((sx * (px + nnx * 0.020), y - 0.006, pz + nnz * 0.020), (0.020, 0.018, 0.020), "CharSuitDark", seg=14, rings=7)
    ob.torus((sx * ox, y - 0.050, oz), 0.030, 0.040, 0.0065, mat, seg=20, tube_seg=7, rot=rot_z(math.pi * 0.5))
    ob.ellipsoid((sx * ox, y - 0.012, oz + 0.024), (0.013, 0.014, 0.011), "CharDark", seg=12, rings=6)
    if tag:
        ob.slab((sx * ox, y - 0.092, oz + 0.012), (0.020, 0.032, 0.018), "CharAccent", power=2.2, rim=0.55, seg=18)

# ---------------- v0.88: низкополигональные faceted-хелперы (референс: гранёный астронавт) ----------------
def striped_loft(p, rings, bands, seg=16, rot=None, offset=(0, 0, 0)):
    """Лофт с цветными поясами: bands = [(i0, i1, mat), ...] по индексам колец (включительно)."""
    strips = []
    for i0, i1, mat in bands:
        for _ in range(i0, i1): strips.append(mat)
    assert len(strips) == len(rings) - 1, f"{p.name}: stripes {len(strips)} != {len(rings)-1}"
    p.loft_multi(rings, strips, seg=seg, rot=rot, offset=offset, cap_start_mat=bands[0][2], cap_end_mat=bands[-1][2])

def hex_pts(w, h):
    import math as _m
    return [(w * 0.5 * _m.cos(_m.radians(a)), h * 0.5 * _m.sin(_m.radians(a))) for a in (0, 60, 120, 180, 240, 300)]

def faceted_visor(p, center, radii, seg=10, rings=5, dark="CharVisor", gold="CharHazard"):
    """Гранёный визор: низкополигональный эллипсоид с плоскими треугольными фасетками; часть граней — золотые блики."""
    cx, cy, cz = center; rx, ry, rz = radii
    vs = []; rings_idx = []
    vs.append(V(cx, cy + ry, cz)); top_i = 0
    for j in range(1, rings):
        phi = math.pi * j / rings; sy = math.cos(phi); sr = math.sin(phi)
        ring = []
        for i in range(seg):
            th = 2 * math.pi * i / seg
            ring.append(len(vs)); vs.append(V(cx + rx * sr * math.cos(th), cy + ry * sy, cz + rz * sr * math.sin(th)))
        rings_idx.append(ring)
    vs.append(V(cx, cy - ry, cz)); bot_i = len(vs) - 1
    faces = []; fms = []
    def tri(a, b, c, seed):
        cxx = (vs[a].x + vs[b].x + vs[c].x) / 3.0; cyy = (vs[a].y + vs[b].y + vs[c].y) / 3.0; czz = (vs[a].z + vs[b].z + vs[c].z) / 3.0
        nx = (cxx - cx) / rx; ny = (cyy - cy) / ry; nz = (czz - cz) / rz
        use_gold = False
        if nz > 0.02:
            if ny > 0.22 and nx < 0.55 and ((seed * 5 + 2) % 5 != 0): use_gold = True
            elif ny > 0.48: use_gold = True
            elif ny < -0.38 and nx < -0.28 and seed % 3 == 0: use_gold = True
        faces.append((a, b, c)); fms.append(gold if use_gold else dark)
    # top cap
    for i in range(seg):
        i2 = (i + 1) % seg
        tri(top_i, rings_idx[0][i2], rings_idx[0][i], i)
    # bands
    seed = 0
    for j in range(len(rings_idx) - 1):
        a = rings_idx[j]; b = rings_idx[j + 1]
        for i in range(seg):
            i2 = (i + 1) % seg; seed += 1
            tri(a[i], b[i], b[i2], seed)
            tri(a[i], b[i2], a[i2], seed + 17)
    # bottom cap
    last = rings_idx[-1]
    for i in range(seg):
        i2 = (i + 1) % seg
        tri(bot_i, last[i], last[i2], i + 40)
    p.add_multi(vs, faces, fms)

# ---------------- Базовое тело v0.88: faceted-астронавт под скафандром (pivot Torso 0,1.30,0) ----------------
P = Vector((0, 1.30, 0))
p = part("BaseTorso", P, "Torso")
base_pelvis = [(-0.462, 0.115, 0.100), (-0.420, 0.168, 0.132), (-0.340, 0.186, 0.142), (-0.250, 0.178, 0.132), (-0.185, 0.168, 0.122)]
p.loft_multi(base_pelvis, ["CharClothLegs"] * 4, seg=14, cap_start_mat="CharClothLegs", cap_end_mat="CharClothLegs")
base_torso = [(-0.200, 0.160, 0.118), (-0.130, 0.176, 0.126), (-0.030, 0.206, 0.140), (0.085, 0.234, 0.146), (0.175, 0.236, 0.140), (0.238, 0.200, 0.118), (0.280, 0.135, 0.096), (0.312, 0.082, 0.078)]
p.loft_multi(base_torso, ["CharSuitDark", "CharJacketTrim", "CharClothTop", "CharClothTop", "CharClothTop", "CharClothTop", "CharClothTop"], seg=16, cap_start_mat="CharClothTop", cap_end_mat="CharClothTop")
p.slab((0, -0.205, 0.132), (0.088, 0.056, 0.026), "CharJacketTrim", power=2.4, rim=0.62, seg=10)
p.slab((0, -0.205, 0.146), (0.048, 0.030, 0.016), "CharSuitDark", power=2.2, rim=0.58, seg=10)
for sx in (-1, 1):
    p.slab((sx * 0.155, -0.165, 0.082), (0.092, 0.118, 0.050), "CharSuitDark", power=2.4, rim=0.55, seg=12, rot=rot_y(sx * 0.68))
    p.slab((sx * 0.176, -0.112, 0.082), (0.094, 0.040, 0.026), "CharSuitDark", power=2.2, rim=0.55, seg=10, rot=rot_y(sx * 0.68))
    p.ellipsoid((sx * 0.192, -0.108, 0.084), (0.014, 0.014, 0.010), "CharHazard", seg=8, rings=4)
p.loft_multi([(-0.080, 0.068, 0.068), (-0.035, 0.062, 0.062), (0.030, 0.060, 0.060), (0.075, 0.066, 0.066)], ["CharSkin"] * 3, seg=12, cap_start_mat="CharSkin", cap_end_mat="CharSkin")

# ---------------- Руки v0.80: чистый «астронавт» — мягкие пышные рукава, один наплечник/налокотник, без лишнего мелкого шума ----------------
# Локальные оси: плечо/локоть в нуле, рука свисает вниз (-Y), ладонь обращена внутрь (-sx*X), большой палец спереди (+Z).
# Скелет/пивоты/имена ArmL/R_Upper,Forearm,Hand сохранены (98 частей); WristRing — герметичная манжета ВНУТРИ меша предплечья.
WRIST_Y = -0.326  # Единая плоскость стыка рукава и перчатки в локальных осях локтя.
WRIST_CZ = 0.016  # Лёгкое смещение центра запястья вперёд.

def build_gloved_hand(ph, sx):
    """v0.80: тактическая перчатка — запястье уходит внутрь WristRing, ладонь, 4 пальца с фалангами и большой палец."""
    zc = 0.040; inward = -sx; dorsal = sx
    # v0.81: единый плавный лофт — верхний торец запястья совпадает по радиусу с торцом рукава (0.043/0.049 @ WRIST_CZ),
    # без ступеньки и щели; дальше мягко расширяется в ладонь и сужается к пальцам.
    ph.loft([(WRIST_Y - 0.005, 0.0445, 0.0505, 0.0, WRIST_CZ),
             (WRIST_Y - 0.015, 0.0470, 0.0535, 0.0, WRIST_CZ + 0.003),
             (WRIST_Y - 0.028, 0.0500, 0.0575, 0.0, WRIST_CZ + 0.008),
             (-0.352, 0.0510, 0.0595, 0.0, 0.032),
             (-0.370, 0.0490, 0.0610, 0.0, 0.040),
             (-0.390, 0.0450, 0.0600, 0.0, 0.042),
             (-0.408, 0.0395, 0.0555, 0.0, 0.042),
             (-0.422, 0.0320, 0.0480, 0.0, 0.042)], "CharGlove", seg=28)
    # Ладонная подушка и тыльная защитная пластина (скульптурные, минимум деталей).
    ph.slab((inward * 0.044, -0.372, zc + 0.002), (0.068, 0.074, 0.020), "CharSuitDark", power=2.5, rim=0.55, seg=20, rot=rot_y(-sx * math.pi * 0.5))
    ph.slab((dorsal * 0.047, -0.374, zc + 0.002), (0.084, 0.084, 0.024), "CharSuitDark", power=2.6, rim=0.58, seg=22, rot=rot_y(sx * math.pi * 0.5))
    ph.slab((dorsal * 0.060, -0.360, zc + 0.002), (0.050, 0.028, 0.012), "CharAccent", power=2.2, rim=0.55, seg=18, rot=rot_y(sx * math.pi * 0.5))
    # Четыре пальца с суставами и кольцами-уплотнителями.
    fingers = [(-0.038, 0.82, 0.0168), (-0.013, 0.94, 0.0180), (0.013, 1.00, 0.0184), (0.039, 0.90, 0.0172)]
    for fi, (zoff, lf, r0) in enumerate(fingers):
        z = zc + zoff; bx = inward * 0.004
        p0 = V(bx, -0.402, z)
        p1 = p0 + V(inward * 0.007, -0.040 * lf, 0.0)
        p2 = p1 + V(inward * 0.023, -0.032 * lf, 0.0)
        p3 = p2 + V(inward * 0.021, -0.017 * lf, -0.002)
        pts = [p0, p0.lerp(p1, 0.55), p1, p1.lerp(p2, 0.55), p2, p2.lerp(p3, 0.55), p3]
        radii = [r0 * 1.05, r0 * 1.00, r0 * 1.10, r0 * 0.96, r0 * 1.02, r0 * 0.86, r0 * 0.58]
        ph.tube_path(pts, radii, "CharGlove", seg=14)
        for jp in (p1, p2, p3):
            ph.ellipsoid(jp + V(dorsal * 0.0075, 0.002, 0.0), (0.0065, 0.0135, 0.0160), "CharSuitDark", seg=12, rings=7)
        for jm in (p0.lerp(p1, 0.52), p1.lerp(p2, 0.52)):
            ph.torus((jm.x, jm.y, jm.z), r0 * 1.06, r0 * 1.06, 0.0026, "CharSuitDark", seg=14, tube_seg=6)
    # Большой палец.
    tz = zc + 0.044; tx = inward * 0.010
    t0 = V(tx, -0.348, tz)
    t1 = t0 + V(inward * 0.020, -0.022, 0.020)
    t2 = t1 + V(inward * 0.014, -0.030, 0.006)
    t3 = t2 + V(inward * 0.004, -0.024, -0.004)
    tpts = [t0, t0.lerp(t1, 0.55), t1, t1.lerp(t2, 0.55), t2, t2.lerp(t3, 0.55), t3]
    trad = [0.0218, 0.0208, 0.0218, 0.0200, 0.0195, 0.0162, 0.0105]
    ph.tube_path(tpts, trad, "CharGlove", seg=14)
    for jp in (t1, t2, t3):
        ph.ellipsoid(jp + V(dorsal * 0.0070, 0.002, 0.004), (0.0068, 0.0120, 0.0125), "CharSuitDark", seg=12, rings=7)
    ph.torus((t1.x, t1.y, t1.z), 0.0204, 0.0204, 0.0028, "CharSuitDark", seg=14, tube_seg=6)
    ph.subsurf = 0

def build_wrist_ring(part_obj, sx):
    """v0.81: плотная герметичная манжета WristRing ПОВЕРХ плавного перехода рукав→перчатка (облегает запястье, без зазоров и вылезающих полигонов)."""
    y0 = WRIST_Y; cz = WRIST_CZ
    # Корпус манжеты вплотную к запястью: чуть шире торца рукава, облегает единый переход.
    part_obj.loft([(y0 + 0.048, 0.0445, 0.0510, 0.0, cz),
                   (y0 + 0.030, 0.0460, 0.0525, 0.0, cz),
                   (y0 + 0.010, 0.0470, 0.0535, 0.0, cz),
                   (y0 - 0.012, 0.0465, 0.0530, 0.0, cz),
                   (y0 - 0.032, 0.0450, 0.0515, 0.0, cz)], "CharSuitDark", seg=36)
    # Тонкий акцентный кант по центру манжеты (строго по поверхности).
    part_obj.torus((0.0, y0 + 0.000, cz), 0.0472, 0.0538, 0.0034, "CharJacketTrim", seg=24, tube_seg=5)

def build_arm_sleeves(sx, key, suit):
    """v0.88: гранёные рукава-астронавт с оранжево-синими цветовыми блоками; WristRing и пивоты сохранены."""
    armN = "Arm" + key; elbN = armN + "Elbow"; pv = (sx * 0.35, 1.45, 0); epv = (sx * 0.35, 1.11, 0)
    top_mat = "CharJacket" if suit else "CharClothTop"
    up_name = ("Jacket" if suit else "") + armN + "_Upper"
    fo_name = ("Jacket" if suit else "") + armN + "_Forearm"
    p = part(up_name, pv, armN)
    if suit:
        r = [(0.078, 0.074, 0.079), (0.045, 0.094, 0.099), (-0.005, 0.110, 0.116), (-0.055, 0.116, 0.122),
             (-0.095, 0.112, 0.118), (-0.135, 0.106, 0.111), (-0.170, 0.102, 0.107), (-0.205, 0.099, 0.104),
             (-0.240, 0.097, 0.102), (-0.285, 0.091, 0.096), (-0.330, 0.084, 0.089), (-0.365, 0.075, 0.080)]
        bands = [(0, 2, "CharJacketTrim"), (2, 4, top_mat), (4, 6, "CharSuitDark"), (6, 7, "CharSuitDark"), (7, 9, top_mat), (9, 11, "CharJacketTrim")]
        striped_loft(p, r, bands, seg=32)
        # Округлый оранжевый наплечник-купол (как на референсе) + золотой/синий шеврон на одном плече.
        p.ellipsoid((sx * 0.032, 0.040, 0.0), (0.088, 0.078, 0.104), "CharJacketTrim", seg=12, rings=6)
        if sx > 0:
            p.outline_slab((sx * 0.113, -0.065, 0.010), hex_pts(0.098, 0.110), 0.022, "CharHazard", rim=0.80, rot=rot_y(sx * math.pi * 0.5))
            p.outline_slab((sx * 0.126, -0.065, 0.010), hex_pts(0.066, 0.076), 0.016, "CharSuitDark", rim=0.80, rot=rot_y(sx * math.pi * 0.5))
    else:
        r = [(0.065, 0.060, 0.064), (0.030, 0.078, 0.082), (-0.005, 0.090, 0.094), (-0.045, 0.094, 0.098),
             (-0.085, 0.091, 0.095), (-0.125, 0.088, 0.092), (-0.165, 0.086, 0.090), (-0.205, 0.084, 0.088),
             (-0.245, 0.080, 0.084), (-0.285, 0.074, 0.078), (-0.325, 0.068, 0.072), (-0.360, 0.058, 0.062), (-0.378, 0.050, 0.054)]
        bands = [(0, 2, top_mat), (2, 5, top_mat), (5, 8, "CharSuitDark"), (8, 10, top_mat), (10, 12, top_mat)]
        # 12 strips required; split first/last ranges explicitly
        bands = [(0, 3, top_mat), (3, 6, top_mat), (6, 9, "CharSuitDark"), (9, 12, top_mat)]
        striped_loft(p, r, bands, seg=28)
    p2 = part(fo_name, epv, elbN)
    if suit:
        r2 = [(0.050, 0.068, 0.075), (0.020, 0.084, 0.090), (-0.020, 0.094, 0.099), (-0.060, 0.094, 0.099),
              (-0.095, 0.090, 0.095), (-0.130, 0.088, 0.093), (-0.160, 0.087, 0.092), (-0.195, 0.084, 0.089),
              (-0.230, 0.080, 0.085), (-0.260, 0.075, 0.080), (-0.288, 0.066, 0.071), (-0.310, 0.056, 0.061, 0, 0.010), (WRIST_Y, 0.044, 0.050, 0, WRIST_CZ)]
        bands2 = [(0, 3, top_mat), (3, 5, "CharSuitDark"), (5, 7, top_mat), (7, 9, "CharJacketTrim"), (9, 10, top_mat), (10, 12, "CharJacketTrim")]
        striped_loft(p2, r2, bands2, seg=28)
        # Фасеточный налокотник с внешней/задней стороны.
        p2.ellipsoid((sx * 0.010, -0.006, -0.084), (0.052, 0.070, 0.032), "CharSuitDark", seg=10, rings=5)
    else:
        r2 = [(0.040, 0.060, 0.066), (0.015, 0.072, 0.078), (-0.020, 0.080, 0.086), (-0.060, 0.082, 0.088),
              (-0.100, 0.078, 0.084), (-0.140, 0.076, 0.082), (-0.180, 0.074, 0.080), (-0.220, 0.070, 0.076),
              (-0.260, 0.064, 0.070), (-0.295, 0.056, 0.062, 0, 0.010), (-0.315, 0.049, 0.055, 0, 0.013), (WRIST_Y, 0.043, 0.049, 0, WRIST_CZ)]
        bands2 = [(0, 3, top_mat), (3, 5, top_mat), (5, 7, "CharSuitDark"), (7, 9, top_mat), (9, 11, top_mat)]
        striped_loft(p2, r2, bands2, seg=28)
    build_wrist_ring(p2, sx)

for side, sx, key in ((-1, -1, "L"), (1, 1, "R")):
    build_arm_sleeves(sx, key, False)
    build_arm_sleeves(sx, key, True)
    ph = part("Arm" + key + "_Hand", (sx * 0.35, 1.11, 0), "Arm" + key + "Elbow")
    build_gloved_hand(ph, sx)

# ---------------- Ноги v0.88: гранёные пышные штаны и массивные белые ботинки с оранжево-синими полосами ----------------
def build_legs(sx, key, suit):
    legN = "Leg" + key; kneeN = legN + "Knee"; pv = (sx * 0.14, 0.95, 0); kpv = (sx * 0.14, 0.50, 0)
    th_name = (("PantsThigh" + key) if suit else legN + "_Thigh"); sh_name = (("PantsShin" + key) if suit else legN + "_Shin"); ft_name = (("SuitBoot" + key) if suit else legN + "_Foot")
    p = part(th_name, pv, legN)
    if suit:
        r = [(0.085, 0.094, 0.104), (0.040, 0.112, 0.122), (-0.020, 0.122, 0.130), (-0.085, 0.119, 0.127),
             (-0.135, 0.116, 0.124), (-0.185, 0.111, 0.119), (-0.235, 0.105, 0.113), (-0.295, 0.098, 0.106),
             (-0.355, 0.092, 0.100), (-0.410, 0.086, 0.094), (-0.455, 0.082, 0.089)]
        bands = [(0, 2, "CharPants"), (2, 4, "CharJacketTrim"), (4, 6, "CharSuitDark"), (6, 8, "CharPants"), (8, 10, "CharJacketTrim")]
        striped_loft(p, r, bands, seg=20)
        # Лёгкая гранёная боковая панель бедра (без выступающего кармана).
        p.slab((sx * 0.108, -0.165, 0.018), (0.150, 0.190, 0.038), "CharPants", power=2.7, rim=0.62, seg=12, rot=rot_y(sx * math.pi * 0.5))
    else:
        r = [(0.060, 0.078, 0.086), (0.025, 0.094, 0.102), (-0.015, 0.102, 0.110), (-0.060, 0.104, 0.112),
             (-0.105, 0.099, 0.107), (-0.150, 0.097, 0.105), (-0.195, 0.093, 0.101), (-0.245, 0.088, 0.096),
             (-0.300, 0.082, 0.090), (-0.355, 0.078, 0.086), (-0.405, 0.074, 0.082), (-0.442, 0.068, 0.076)]
        bands = [(0, 3, "CharClothLegs"), (3, 6, "CharClothLegs"), (6, 9, "CharSuitDark"), (9, 11, "CharClothLegs")]
        striped_loft(p, r, bands, seg=20)
    p2 = part(sh_name, kpv, kneeN)
    if suit:
        r = [(0.050, 0.080, 0.086), (0.020, 0.094, 0.100), (-0.020, 0.099, 0.105), (-0.060, 0.096, 0.102),
             (-0.105, 0.091, 0.097), (-0.150, 0.089, 0.095), (-0.195, 0.087, 0.093), (-0.245, 0.084, 0.090),
             (-0.295, 0.080, 0.086), (-0.350, 0.078, 0.084), (-0.400, 0.076, 0.082), (-0.445, 0.074, 0.080)]
        bands = [(0, 2, "CharPants"), (2, 4, "CharJacketTrim"), (4, 6, "CharPants"), (6, 8, "CharSuitDark"), (8, 10, "CharPants"), (10, 11, "CharSuitDark")]
        striped_loft(p2, r, bands, seg=20)
        # Фасеточный наколенник-объём спереди.
        p2.ellipsoid((0.0, -0.006, 0.076), (0.090, 0.106, 0.066), "CharPants", seg=12, rings=6)
        p2.slab((0.0, -0.012, 0.122), (0.098, 0.108, 0.030), "CharBoot", power=2.5, rim=0.62, seg=10)
    else:
        r = [(0.045, 0.070, 0.076), (0.015, 0.082, 0.088), (-0.020, 0.086, 0.092), (-0.060, 0.083, 0.089),
             (-0.100, 0.080, 0.086), (-0.145, 0.078, 0.084), (-0.190, 0.075, 0.081), (-0.240, 0.071, 0.077),
             (-0.295, 0.067, 0.073), (-0.355, 0.063, 0.069), (-0.405, 0.059, 0.065), (-0.444, 0.055, 0.061)]
        bands = [(0, 3, "CharClothLegs"), (3, 6, "CharClothLegs"), (6, 9, "CharClothLegs"), (9, 11, "CharSuitDark")]
        striped_loft(p2, r, bands, seg=20)
        p2.ellipsoid((0.0, -0.010, 0.070), (0.066, 0.086, 0.040), "CharSuitDark", seg=10, rings=5)
    pb = part(ft_name, kpv, kneeN)
    if suit:
        # Гранёное голенище ботинка с оранжевым кантом.
        sh = [(-0.335, 0.070, 0.076), (-0.375, 0.086, 0.092, 0, 0.004), (-0.415, 0.094, 0.100, 0, 0.010),
              (-0.450, 0.092, 0.102, 0, 0.014), (-0.475, 0.084, 0.096, 0, 0.016)]
        striped_loft(pb, sh, [(0, 1, "CharJacketTrim"), (1, 3, "CharSuit"), (3, 4, "CharSuitDark")], seg=16)
        # Пышный гранёный корпус ботинка (лофт вдоль Z: пятка -> носок).
        foot = [(-0.145, 0.052, 0.044, 0, -0.438), (-0.105, 0.078, 0.060, 0, -0.432), (-0.050, 0.094, 0.072, 0, -0.426),
                (0.025, 0.100, 0.074, 0, -0.424), (0.105, 0.098, 0.066, 0, -0.432), (0.175, 0.092, 0.056, 0, -0.440),
                (0.235, 0.078, 0.044, 0, -0.450), (0.275, 0.056, 0.030, 0, -0.458)]
        pb.loft_z(foot, "CharSuit", seg=16)
        # Гранёный серый носок-накладка и тёмная массивная подошва с каблуком.
        pb.slab((0.0, -0.430, 0.225), (0.172, 0.100, 0.090), "CharBoot", power=2.5, rim=0.62, seg=12)
        sole = [(-0.165, 0.062, 0.016, 0, -0.482), (-0.120, 0.086, 0.019, 0, -0.482), (-0.040, 0.102, 0.020, 0, -0.482),
                (0.045, 0.105, 0.020, 0, -0.482), (0.130, 0.100, 0.019, 0, -0.482), (0.210, 0.088, 0.018, 0, -0.482), (0.275, 0.066, 0.015, 0, -0.482)]
        pb.loft_z(sole, "CharBoot", seg=16)
        under = [(-0.155, 0.058, 0.010, 0, -0.500), (-0.085, 0.090, 0.012, 0, -0.500), (0.020, 0.101, 0.012, 0, -0.500),
                 (0.130, 0.098, 0.012, 0, -0.500), (0.215, 0.084, 0.011, 0, -0.500), (0.270, 0.060, 0.009, 0, -0.500)]
        pb.loft_z(under, "CharDark", seg=16)
        pb.box((0.0, -0.502, -0.088), (0.160, 0.026, 0.070), "CharDark", bevel=0.008, seg=1)
        # Оранжевый язычок/полоса на подъёме.
        pb.slab((0.0, -0.392, 0.095), (0.110, 0.028, 0.076), "CharJacketTrim", power=2.2, rim=0.58, seg=10, rot=rot_x(-0.35))
    else:
        sh = [(-0.392, 0.052, 0.056), (-0.420, 0.060, 0.064, 0, 0.002), (-0.445, 0.062, 0.068, 0, 0.004), (-0.472, 0.058, 0.066, 0, 0.006)]
        pb.loft_multi(sh, ["CharBoot", "CharBoot", "CharSuitDark"], seg=14, cap_start_mat="CharBoot", cap_end_mat="CharSuitDark")
        foot = [(-0.095, 0.040, 0.034, 0, -0.452), (-0.060, 0.058, 0.046, 0, -0.450), (-0.010, 0.066, 0.050, 0, -0.448),
                (0.045, 0.066, 0.044, 0, -0.452), (0.110, 0.060, 0.036, 0, -0.458), (0.165, 0.050, 0.028, 0, -0.464), (0.198, 0.030, 0.016, 0, -0.470)]
        pb.loft_z(foot, "CharBoot", seg=12)
        sole = [(-0.105, 0.046, 0.012, 0, -0.482), (-0.055, 0.064, 0.014, 0, -0.482), (0.030, 0.070, 0.014, 0, -0.482),
                (0.120, 0.062, 0.013, 0, -0.482), (0.185, 0.044, 0.011, 0, -0.482)]
        pb.loft_z(sole, "CharDark", seg=12)

for side, sx, key in ((-1, -1, "L"), (1, 1, "R")):
    build_legs(sx, key, False)
    build_legs(sx, key, True)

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
# v0.83: нос плавный — тонкая переносица + мягкий кончик (без шаров)
p.ellipsoid((0, 0.170, 0.108), (0.016, 0.032, 0.020), "CharSkin", seg=12, rings=7)
p.ellipsoid((0, 0.152, 0.128), (0.020, 0.020, 0.016), "CharSkin", seg=12, rings=6)
# v0.83: лёгкие губы (рот) — придают лицу человечность
p.ellipsoid((0, 0.108, 0.114), (0.024, 0.006, 0.007), "CharSkin", seg=12, rings=5)
p.ellipsoid((0, 0.100, 0.116), (0.020, 0.006, 0.008), "CharSkin", seg=12, rings=5)

# v0.83: глаза миндалевидные (без «мультяшного» белого блика) + тонкие брови
p = part("EyeWhiteL", HP, "HeadRoot"); p.ellipsoid((-0.046, 0.216, 0.101), (0.024, 0.017, 0.012), "CharEyeWhite", seg=14, rings=8)
p = part("EyeWhiteR", HP, "HeadRoot"); p.ellipsoid((0.046, 0.216, 0.101), (0.024, 0.017, 0.012), "CharEyeWhite", seg=14, rings=8)
p = part("EyeL", HP, "HeadRoot"); p.ellipsoid((-0.047, 0.215, 0.112), (0.011, 0.012, 0.007), "CharDark", seg=12, rings=7)
p = part("EyeR", HP, "HeadRoot"); p.ellipsoid((0.047, 0.215, 0.112), (0.011, 0.012, 0.007), "CharDark", seg=12, rings=7)
p = part("BrowL", HP, "HeadRoot"); p.box((-0.046, 0.242, 0.107), (0.062, 0.012, 0.018), "CharHair", bevel=0.005, seg=2, rot=rot_z(-0.10))
p = part("BrowR", HP, "HeadRoot"); p.box((0.046, 0.242, 0.107), (0.062, 0.012, 0.018), "CharHair", bevel=0.005, seg=2, rot=rot_z(0.10))

# ---------------- Причёски (5 вариантов, pivot HeadRoot) ----------------
# 0 Короткая: объёмная шапка + чёлка + виски
p = part("Hair0_Cap", HP, "HeadRoot")
p.es = None
p.ellipsoid((0, 0.300, -0.024), (0.116, 0.092, 0.116), "CharHair", seg=16, rings=9)
p.box((0, 0.302, 0.074), (0.190, 0.050, 0.080), "CharHair", bevel=0.022, seg=2, rot=rot_x(-0.12))
# v0.83: пряди-клоки поверх шапки (убирают «пластелин»), минимальный поликаунт
for _i in range(14):
    _a = 2.0 * math.pi * _i / 14.0
    _cx = 0.088 * math.cos(_a)
    _cz = 0.088 * math.sin(_a) - 0.022
    _root = Vector((_cx, 0.318, _cz))
    _d = Vector((_cx * 1.15, -0.60, _cz * 1.15))
    _d.normalize()
    p.tube_path([_root, _root + _d * 0.040, _root + _d * 0.085], [0.019, 0.013, 0.004], "CharHair", seg=6)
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

# ---------------- Шлем v0.88: крупный гранёный белый купол, тёмный воротник и большой золото-чёрный фасеточный визор ----------------
p = part("Helmet", HP, "HeadRoot")
shell = [
    (0.010, 0.150, 0.145), (0.045, 0.200, 0.190), (0.095, 0.228, 0.216), (0.155, 0.241, 0.228),
    (0.225, 0.246, 0.233), (0.295, 0.236, 0.222), (0.355, 0.205, 0.193), (0.405, 0.156, 0.148),
    (0.445, 0.098, 0.094), (0.468, 0.040, 0.040)
]
p.loft_multi(shell, ["CharSuit"] * (len(shell) - 1), seg=14, cap_start_mat="CharSuit", cap_end_mat="CharSuit")
# Нижний подбородочный/челюстной объём (белый, гранёный).
p.loft_multi([(0.000, 0.125, 0.118), (0.030, 0.168, 0.154), (0.070, 0.188, 0.172)], ["CharSuit", "CharSuit"], seg=14, cap_start_mat="CharSuit", cap_end_mat="CharSuit")

p = part("HelmetCrest", HP, "HeadRoot")
# Тонкий дугообразный шов-гребень по куполу (как на референсе): от верхней части лба к затылку.
seam_pts = [(0.000, 0.452, 0.112), (0.016, 0.466, 0.052), (0.030, 0.471, -0.018),
            (0.048, 0.456, -0.088), (0.072, 0.424, -0.150), (0.100, 0.378, -0.198)]
p.tube_path([V(*q) for q in seam_pts], [0.0075, 0.0080, 0.0080, 0.0075, 0.0070, 0.0055], "CharBoot", seg=8)

p = part("HelmetJaw", HP, "HeadRoot")
p.loft_multi([(-0.020, 0.150, 0.140), (0.008, 0.168, 0.156), (0.036, 0.164, 0.152), (0.058, 0.142, 0.132)], ["CharSuitDark", "CharSuitDark", "CharSuitDark"], seg=14, cap_start_mat="CharSuitDark", cap_end_mat="CharSuitDark")
p.torus((0.0, 0.035, 0.0), 0.166, 0.154, 0.022, "CharBoot", seg=14, tube_seg=5)

p = part("HelmetEarL", HP, "HeadRoot")
p.outline_slab((-0.226, 0.235, -0.004), hex_pts(0.170, 0.170), 0.046, "CharSuit", rim=0.80, rot=rot_y(-math.pi * 0.5))
p.outline_slab((-0.253, 0.235, -0.004), hex_pts(0.118, 0.118), 0.024, "CharBoot", rim=0.84, rot=rot_y(-math.pi * 0.5))
p.outline_slab((-0.267, 0.235, -0.004), hex_pts(0.058, 0.058), 0.012, "CharSuit", rim=0.84, rot=rot_y(-math.pi * 0.5))
p = part("HelmetEarR", HP, "HeadRoot")
p.outline_slab((0.226, 0.235, -0.004), hex_pts(0.170, 0.170), 0.046, "CharSuit", rim=0.80, rot=rot_y(math.pi * 0.5))
p.outline_slab((0.253, 0.235, -0.004), hex_pts(0.118, 0.118), 0.024, "CharBoot", rim=0.84, rot=rot_y(math.pi * 0.5))
p.outline_slab((0.267, 0.235, -0.004), hex_pts(0.058, 0.058), 0.012, "CharSuit", rim=0.84, rot=rot_y(math.pi * 0.5))

p = part("HelmetVisorFrame", HP, "HeadRoot")
p.loft_multi([(0.095, 0.145, 0.126, 0, 0.072), (0.155, 0.185, 0.153, 0, 0.088), (0.238, 0.198, 0.160, 0, 0.093),
              (0.320, 0.182, 0.146, 0, 0.088), (0.382, 0.136, 0.110, 0, 0.073)], ["CharSuit"] * 4, seg=12, cap_start_mat="CharSuit", cap_end_mat="CharSuit")

p = part("Visor", HP, "HeadRoot")
faceted_visor(p, (0.0, 0.238, 0.182), (0.178, 0.148, 0.086), seg=10, rings=5, dark="CharVisor", gold="CharHazard")

p = part("HelmetStripe", HP, "HeadRoot")
p.slab((0.0, 0.408, -0.132), (0.052, 0.016, 0.090), "CharBoot", power=2.6, rim=0.66, seg=10, rot=rot_x(-0.42))

p = part("LampL", HP, "HeadRoot")
p.ellipsoid((-0.268, 0.235, -0.004), (0.006, 0.014, 0.014), "CharLed", seg=8, rings=4)
p = part("LampR", HP, "HeadRoot")
p.ellipsoid((0.268, 0.235, -0.004), (0.006, 0.014, 0.014), "CharLed", seg=8, rings=4)

# Небольшие нижние боковые вентиляционные накладки (не нарушают чистый силуэт купола).
p = part("HelmetVentL", HP, "HeadRoot")
p.box((-0.222, 0.120, -0.090), (0.036, 0.050, 0.070), "CharBoot", bevel=0.012, seg=1, rot=rot_y(-0.30))
p = part("HelmetVentR", HP, "HeadRoot")
p.box((0.222, 0.120, -0.090), (0.036, 0.050, 0.070), "CharBoot", bevel=0.012, seg=1, rot=rot_y(0.30))

# Лёгкие боковые рёбра-накладки у нижней кромки шлема (вместо антенн).
p = part("HelmetAntennaL", HP, "HeadRoot")
p.box((-0.205, 0.085, 0.020), (0.030, 0.045, 0.072), "CharSuit", bevel=0.014, seg=1, rot=rot_y(-0.15))
p = part("HelmetAntennaR", HP, "HeadRoot")
p.box((0.205, 0.085, 0.020), (0.030, 0.045, 0.072), "CharSuit", bevel=0.014, seg=1, rot=rot_y(0.15))

# ---------------- Скафандр v0.88: гранёная белая куртка с оранжево-синими блоками, белым нагрудным модулем и рюкзаком-коробом ----------------
p = part("JacketTorso", P, "Torso")
tr = [
    (-0.305, 0.205, 0.150), (-0.252, 0.238, 0.172), (-0.202, 0.251, 0.181), (-0.152, 0.257, 0.185),
    (-0.102, 0.264, 0.189), (-0.045, 0.279, 0.191), (0.025, 0.292, 0.191), (0.095, 0.300, 0.185),
    (0.160, 0.299, 0.173), (0.215, 0.276, 0.157), (0.260, 0.228, 0.135), (0.300, 0.160, 0.108), (0.320, 0.104, 0.088)
]
striped_loft(p, tr, [(0, 1, "CharSuitDark"), (1, 2, "CharJacketTrim"), (2, 4, "CharJacket"), (4, 5, "CharSuitDark"),
                     (5, 9, "CharJacket"), (9, 11, "CharJacket"), (11, 12, "CharJacket")], seg=20)
# Диагональные цветовые блоки на груди/рёбрах (как на референсе).
p.slab((-0.125, 0.128, 0.166), (0.215, 0.070, 0.016), "CharJacketTrim", power=2.8, rim=0.62, seg=14, rot=rot_z(-0.55))
p.slab((0.095, -0.015, 0.182), (0.215, 0.058, 0.014), "CharSuitDark", power=2.8, rim=0.62, seg=14, rot=rot_z(-0.36))
p.slab((-0.085, -0.082, 0.183), (0.175, 0.052, 0.014), "CharJacketTrim", power=2.8, rim=0.62, seg=12, rot=rot_z(0.38))
# Воротник-стойка и герметичное кольцо шеи.
p.torus((0.0, 0.284, 0.0), 0.170, 0.120, 0.028, "CharSuitDark", seg=16, tube_seg=5)
p.torus((0.0, 0.302, 0.0), 0.150, 0.106, 0.018, "CharJacket", seg=14, tube_seg=5)
# Нагрудный белый модуль жизнеобеспечения с тёмно-серой вставкой (референс).
p.box((0.012, 0.112, 0.236), (0.208, 0.204, 0.076), "CharJacket", bevel=0.020, seg=1)
p.box((0.012, 0.104, 0.278), (0.090, 0.112, 0.024), "CharSuitDark", bevel=0.008, seg=1)
p.box((0.012, 0.194, 0.274), (0.124, 0.028, 0.018), "CharBoot", bevel=0.007, seg=1)
p.box((0.090, 0.148, 0.276), (0.020, 0.050, 0.014), "CharHazard", bevel=0.005, seg=1)
p.box((-0.084, 0.148, 0.276), (0.018, 0.044, 0.014), "CharSuitDark", bevel=0.005, seg=1)
# Горизонтальный ремень страховочной системы под нагрудным модулем (светлый, в тон скафандру).
p.loft_multi([(0.015, 0.292, 0.192), (0.038, 0.300, 0.196), (0.072, 0.302, 0.195), (0.098, 0.301, 0.191)],
             ["CharPack", "CharBoot", "CharPack"], seg=20)
for sx in (-1, 1):
    # Светлые плечевые ремни страховочной системы (как на референсе).
    p.box((sx * 0.188, 0.148, 0.166), (0.054, 0.276, 0.036), "CharPack", bevel=0.015, seg=1, rot=rot_z(sx * -0.08))
    p.box((sx * 0.205, 0.080, 0.190), (0.062, 0.056, 0.028), "CharBoot", bevel=0.012, seg=1, rot=rot_z(sx * -0.12))
    p.box((sx * 0.207, 0.080, 0.206), (0.030, 0.030, 0.012), "CharSuitDark", bevel=0.006, seg=1, rot=rot_z(sx * -0.12))
    # Аккуратный подсумок на поясе (в тон костюму, с тёмным клапаном).
    p.slab((sx * 0.205, -0.182, 0.088), (0.078, 0.092, 0.048), "CharJacket", power=2.5, rim=0.60, seg=12, rot=rot_y(sx * 0.66))
    p.slab((sx * 0.224, -0.144, 0.090), (0.078, 0.032, 0.022), "CharSuitDark", power=2.2, rim=0.55, seg=10, rot=rot_y(sx * 0.66))
    p.ellipsoid((sx * 0.238, -0.140, 0.092), (0.010, 0.010, 0.008), "CharHazard", seg=8, rings=4)
# Пряжка пояса.
p.slab((0.0, -0.203, 0.194), (0.092, 0.060, 0.032), "CharJacketTrim", power=2.4, rim=0.62, seg=10)
p.slab((0.0, -0.203, 0.210), (0.050, 0.032, 0.018), "CharSuitDark", power=2.2, rim=0.58, seg=10)

# ---------------- Рюкзак жизнеобеспечения v0.88 (pivot root, кости Torso) — белый гранёный короб с серой панелью и боковым модулем ----------------
p = part("Backpack", OP, "Torso")
# Основной высокий короб с мягкими гранёными кромками (как на референсе).
p.slab((0.0, 1.385, -0.272), (0.420, 0.520, 0.225), "CharPack", power=3.0, rim=0.74, seg=14)
p.slab((0.0, 1.620, -0.272), (0.340, 0.070, 0.200), "CharPack", power=2.8, rim=0.72, seg=12)
# Задняя выступающая панель (обращена наружу, -Z).
p.slab((0.0, 1.360, -0.394), (0.292, 0.332, 0.048), "CharBoot", power=2.8, rim=0.74, seg=14)
p.slab((0.0, 1.495, -0.422), (0.220, 0.046, 0.018), "CharPack", power=2.4, rim=0.64, seg=10)
p.box((0.0, 1.235, -0.422), (0.210, 0.036, 0.016), "CharSuitDark", bevel=0.007, seg=1)
# Боковые панели с выступающим вертикальным щитком и квадратной кнопкой (как на боковых ракурсах референса).
for sx in (-1, 1):
    p.slab((sx * 0.222, 1.355, -0.272), (0.190, 0.320, 0.062), "CharPack", power=2.8, rim=0.72, seg=12, rot=rot_y(sx * math.pi * 0.5))
    p.slab((sx * 0.243, 1.325, -0.272), (0.122, 0.200, 0.032), "CharBoot", power=2.6, rim=0.72, seg=12, rot=rot_y(sx * math.pi * 0.5))
    p.box((sx * 0.247, 1.505, -0.205), (0.034, 0.064, 0.064), "CharSuitDark", bevel=0.010, seg=1)
    p.box((sx * 0.256, 1.505, -0.205), (0.016, 0.042, 0.042), "CharPack", bevel=0.006, seg=1)
# Тонкий золотой акцент и LED на задней панели.
p.box((-0.112, 1.555, -0.398), (0.058, 0.020, 0.014), "CharHazard", bevel=0.005, seg=1)
p.ellipsoid((0.115, 1.535, -0.400), (0.013, 0.013, 0.011), "CharLed", seg=8, rings=4)

# ---------------- Финализация: создать меши, материалы, Armature, веса ----------------
def make_object(p):
    mesh = bpy.data.meshes.new(p.name + "_Mesh")
    bverts = [B(v) for v in p.verts]
    mesh.from_pydata(bverts, [], p.faces)
    mesh.update()
    for mname in p.mats: mesh.materials.append(MATS[mname])
    for i, poly in enumerate(mesh.polygons):
        poly.material_index = p.face_mats[i]; poly.use_smooth = False
    # корректные наружные нормали после зеркалирования X
    bm = bmesh.new(); bm.from_mesh(mesh); bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces)); bm.to_mesh(mesh); bm.free()
    mesh.update()
    # v0.78: трипланарная box-UV развёртка (2 UV/м) — PBR-ткань/резина/нормали реально ложатся на скафандр (а не в одну точку).
    uv = mesh.uv_layers.new(name="UVMap"); UV_SCALE = 2.0
    for poly in mesh.polygons:
        n = poly.normal; ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            co = mesh.vertices[mesh.loops[li].vertex_index].co
            if az >= ax and az >= ay: u, v = co.x, co.y
            elif ax >= ay: u, v = co.y, co.z
            else: u, v = co.x, co.z
            uv.data[li].uv = (u * UV_SCALE, v * UV_SCALE)
    mesh.update()
    ob = bpy.data.objects.new(p.name, mesh); scene.collection.objects.link(ob)
    ob.location = B(p.pivot)
    # v0.78: EdgeSplit по углу 55° — жёсткие канты броневых пластин/подошв читаются чётко (без «оплывших» граней).
    for o in bpy.context.selected_objects: o.select_set(False)
    bpy.context.view_layer.objects.active = ob; ob.select_set(True)
    es = ob.modifiers.new("EdgeSplit", 'EDGE_SPLIT'); es.use_edge_angle = True; es.use_edge_sharp = False; es.split_angle = math.radians(55.0)
    try: bpy.ops.object.modifier_apply(modifier=es.name)
    except Exception as e: print("WARN edgesplit apply", p.name, e)
    for poly in ob.data.polygons: poly.use_smooth = False
    ob.select_set(False)
    if p.subsurf > 0: # v0.66: Subdivision Surface (плавные руки/рукава) с применением в меш до экспорта FBX.
        for o in bpy.context.selected_objects: o.select_set(False)
        bpy.context.view_layer.objects.active = ob; ob.select_set(True)
        mod = ob.modifiers.new("Subdivision", 'SUBSURF'); mod.levels = int(p.subsurf); mod.render_levels = int(p.subsurf)
        try: bpy.ops.object.modifier_apply(modifier=mod.name)
        except Exception as e: print("WARN subsurf apply", p.name, e)
        for poly in ob.data.polygons: poly.use_smooth = False
        ob.select_set(False)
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
