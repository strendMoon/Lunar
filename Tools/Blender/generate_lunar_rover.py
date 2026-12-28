# -*- coding: utf-8 -*-
# v0.62: Переработанная внешняя модель экспедиционного броневика Lunar Board в сглаженном ретро-индустриальном стиле 80-х
# (Pacific Drive vibe): суперэллипсоидные обтекаемые панели, плавные фаски, Weighted Normal, плотная стыковка без щелей,
# решётка с объёмными ламелями, 4 фары с рефлекторами и защитными кольцами, силовой бампер с лебёдкой и проушинами,
# багажник-корзина с 4 прожекторами/канистрами/кофрами и гибкой антенной, запасное колесо на кронштейне, лесенка, камера,
# внедорожные колёса с округлым кордом и рельефным протектором, штампованные диски, тормоза и подвеска с пружинами.
# КРИТИЧЕСКИ ВАЖНО (контракт с LunarRoverExteriorBinder/VanRig/тестами): сохраняются внешние габариты (ширина ~5.3–5.6,
# высота ~4.2, длина ~9.4), колея |x|=2.12 (Wheel_FL..RR в (side*2.12, 0.72, AXLE)), дверной проём z 0.17…1.83 (SideDoor),
# 6 боковых окон/шторок Shutter_0..5, лобовое стекло ~30°, 3 секции трапа Step1..3, Suspension_* и имена материалов Rover*.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_rover.py
import bpy, bmesh, math, os
from mathutils import Vector, Matrix, Euler

OUT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Vehicle", "LunarRover_Exterior.fbx"))
os.makedirs(os.path.dirname(OUT), exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"; scene.unit_settings.scale_length = 1.0

def B(p): return Vector((-float(p[0]), float(p[1]), float(p[2])))
C = Matrix(((-1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0))); CINV = C.inverted()
def R3(rot): return C @ Euler((math.radians(rot[0]), math.radians(rot[1]), math.radians(rot[2])), "XYZ").to_matrix() @ CINV

# ---------- Материалы экстерьера (имена — контракт с LunarRoverAssetSetup; те же 12 Rover*) ----------
def make_mat(name, color, metallic=0.0, roughness=0.6, emission=None, alpha=1.0):
    m = bpy.data.materials.new(name); m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], 1.0)
        bsdf.inputs["Metallic"].default_value = metallic; bsdf.inputs["Roughness"].default_value = roughness
        if alpha < 1.0:
            bsdf.inputs["Alpha"].default_value = alpha
            try: m.blend_method = "BLEND"
            except Exception: pass
        if emission is not None:
            for nm in ("Emission Color", "Emission"):
                if nm in bsdf.inputs:
                    try: bsdf.inputs[nm].default_value = (emission[0], emission[1], emission[2], 1.0)
                    except Exception: pass
            if "Emission Strength" in bsdf.inputs: bsdf.inputs["Emission Strength"].default_value = 1.0
    m.diffuse_color = (color[0], color[1], color[2], alpha); return m

MAT = {
    "RoverArmor": make_mat("RoverArmor", (0.30, 0.43, 0.41), 0.16, 0.74), # Выцветший матовый бирюзово-оливковый кузов.
    "RoverArmorDark": make_mat("RoverArmorDark", (0.055, 0.080, 0.080), 0.24, 0.66), # Тёмный графитово-зелёный низ/решётка/уплотнители.
    "RoverArmorLight": make_mat("RoverArmorLight", (0.62, 0.64, 0.56), 0.12, 0.60), # Тёплый кремово-оливковый верх/крыша/ящики.
    "RoverSteel": make_mat("RoverSteel", (0.55, 0.57, 0.56), 0.82, 0.36), # Матовый хром/сталь бампера, решётки, дисков, лебёдки.
    "RoverBolt": make_mat("RoverBolt", (0.64, 0.66, 0.64), 0.80, 0.34), # Светлая сталь молдингов/кантов/заклёпок.
    "RoverChassisDark": make_mat("RoverChassisDark", (0.025, 0.032, 0.036), 0.22, 0.78), # Шасси, подкрылки, протектор, тормоза.
    "RoverRubber": make_mat("RoverRubber", (0.022, 0.025, 0.028), 0.0, 0.94), # Мягкая матовая резина шин/уплотнителей.
    "RoverGlass": make_mat("RoverGlass", (0.62, 0.78, 0.86), 0.0, 0.10, alpha=0.10), # v1.37: прозрачное стекло (alpha 0.10 вместо 0.30).
    "RoverHeadlight": make_mat("RoverHeadlight", (1.0, 0.86, 0.62), 0.0, 0.18, emission=(1.9, 1.22, 0.62)), # Тёплые круглые фары/прожекторы.
    "RoverAccent": make_mat("RoverAccent", (0.90, 0.40, 0.09), 0.12, 0.48, emission=(0.05, 0.018, 0.0)), # Янтарно-оранжевая полоса вдоль борта.
    "RoverHazard": make_mat("RoverHazard", (0.97, 0.66, 0.16), 0.08, 0.36, emission=(0.32, 0.18, 0.02)), # Янтарные маркеры/противотуманки/крюки.
    "RoverTail": make_mat("RoverTail", (0.82, 0.09, 0.07), 0.0, 0.30, emission=(0.85, 0.05, 0.03)), # Задние фонари/стоп-сигналы.
}

class MB:
    """Аккумулятор геометрии одного дочернего объекта (один материал): сглаженные примитивы + фаски/суперэллипсоиды."""
    def __init__(self, name, mat_name, parent, loc_u=(0.0, 0.0, 0.0)):
        self.name = name; self.mat = mat_name; self.parent = parent; self.loc_u = loc_u; self.verts = []; self.faces = []
    def _append(self, bverts, faces):
        base = len(self.verts); self.verts.extend([(v.x, v.y, v.z) for v in bverts]); self.faces.extend([tuple(base + i for i in f) for f in faces])
    def _emit_bm(self, bm, c, rot=(0.0, 0.0, 0.0), scale=(1.0, 1.0, 1.0)):
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.verts.ensure_lookup_table(); bm.verts.index_update(); idx = {v: i for i, v in enumerate(bm.verts)}
        RB = R3(rot); cB = B(c); vv = [RB @ Vector((v.co.x * scale[0], v.co.y * scale[1], v.co.z * scale[2])) + cB for v in bm.verts]
        ff = [tuple(idx[v] for v in f.verts) for f in bm.faces]; bm.free(); self._append(vv, ff)
    def box(self, c, size, bevel=0.0, seg=2, rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new(); bmesh.ops.create_cube(tb, size=1.0)
        for v in tb.verts: v.co.x *= size[0]; v.co.y *= size[1]; v.co.z *= size[2]
        if bevel > 0.0:
            tb.edges.ensure_lookup_table(); tb.edges.index_update(); bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(min(bevel, min(size) * 0.45)), segments=max(1, int(seg)), affect="EDGES", clamp_overlap=True)
        self._emit_bm(tb, c, rot)
    def prism_x(self, x_center, pts_zy, depth, bevel=0.0, seg=2): # Призма-панель по контуру (z,y), толщина вдоль X; малое скругление рёбер.
        tb = bmesh.new(); n = len(pts_zy); half = float(depth) * 0.5
        a = [tb.verts.new((-half, y, z)) for (z, y) in pts_zy]; b = [tb.verts.new((half, y, z)) for (z, y) in pts_zy]
        for i in range(n):
            j = (i + 1) % n; tb.faces.new((a[i], a[j], b[j], b[i]))
        tb.faces.new(list(reversed(a))); tb.faces.new(b)
        bmesh.ops.recalc_face_normals(tb, faces=tb.faces)
        if bevel > 0.0:
            tb.edges.ensure_lookup_table(); tb.edges.index_update(); bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(bevel), segments=max(1, int(seg)), affect="EDGES", clamp_overlap=True)
        self._emit_bm(tb, (x_center, 0.0, 0.0))
    def blob(self, c, size, power=3.4, su=24, sv=12, rot=(0.0, 0.0, 0.0)): # Суперэллипсоид — мягкие обтекаемые панели/формы.
        tb = bmesh.new(); p = float(power); rings = max(4, int(sv)); segs = max(6, int(su)); ex = 2.0 / p
        def sp(x): return math.copysign(abs(x) ** ex, x) if abs(x) > 1e-9 else 0.0
        plo = tb.verts.new((0.0, -0.5, 0.0)); phi = tb.verts.new((0.0, 0.5, 0.0)); grid = []
        for r in range(1, rings):
            v = -math.pi * 0.5 + math.pi * r / rings; cv = math.cos(v); svv = math.sin(v); row = []
            for s in range(segs):
                u = 2.0 * math.pi * s / segs; row.append(tb.verts.new((sp(cv) * sp(math.cos(u)) * 0.5, sp(svv) * 0.5, sp(cv) * sp(math.sin(u)) * 0.5)))
            grid.append(row)
        for s in range(segs):
            s2 = (s + 1) % segs; tb.faces.new((plo, grid[0][s], grid[0][s2])); tb.faces.new((phi, grid[-1][s2], grid[-1][s]))
        for r in range(len(grid) - 1):
            for s in range(segs):
                s2 = (s + 1) % segs; tb.faces.new((grid[r][s], grid[r][s2], grid[r + 1][s2], grid[r + 1][s]))
        self._emit_bm(tb, c, rot, (size[0], size[1], size[2]))
    def sphere(self, c, radius, seg=16, rings=10, scale=(1.0, 1.0, 1.0), rot=(0.0, 0.0, 0.0)):
        self.blob(c, (radius * 2 * scale[0], radius * 2 * scale[1], radius * 2 * scale[2]), 2.0, seg, rings, rot)
    def torus(self, c, major_r, minor_r, axis="X", major_seg=28, minor_seg=8, scale=(1.0, 1.0, 1.0), arc_start=None, arc_end=None, rot=(0.0, 0.0, 0.0)):
        verts = []; faces = []; full = arc_start is None or arc_end is None
        angles = [2.0 * math.pi * i / major_seg for i in range(major_seg)] if full else [math.radians(arc_start + (arc_end - arc_start) * i / major_seg) for i in range(major_seg + 1)]
        n_rings = len(angles)
        for a in angles:
            for j in range(minor_seg):
                b = 2.0 * math.pi * j / minor_seg; rad = major_r + minor_r * math.cos(b)
                if axis == "X": p = (minor_r * math.sin(b) * scale[0], rad * math.cos(a) * scale[1], rad * math.sin(a) * scale[2])
                elif axis == "Y": p = (rad * math.cos(a) * scale[0], minor_r * math.sin(b) * scale[1], rad * math.sin(a) * scale[2])
                else: p = (rad * math.cos(a) * scale[0], rad * math.sin(a) * scale[1], minor_r * math.sin(b) * scale[2])
                verts.append((p[0] + c[0], p[1] + c[1], p[2] + c[2]))
        for i in range(major_seg):
            ni = (i + 1) % n_rings if full else i + 1
            for j in range(minor_seg):
                a0 = i * minor_seg + j; a1 = i * minor_seg + (j + 1) % minor_seg; b0 = ni * minor_seg + j; b1 = ni * minor_seg + (j + 1) % minor_seg; faces.append((a0, b0, b1, a1))
        if not full: faces.append(tuple(range(minor_seg - 1, -1, -1))); last = (n_rings - 1) * minor_seg; faces.append(tuple(last + j for j in range(minor_seg)))
        tb = bmesh.new(); bv = [tb.verts.new(B(v)) for v in verts]
        for f in faces:
            try: tb.faces.new([bv[i] for i in f])
            except Exception: pass
        bmesh.ops.recalc_face_normals(tb, faces=tb.faces); tb.verts.ensure_lookup_table(); idx = {v: i for i, v in enumerate(tb.verts)}
        RB = R3(rot); cB = B(c); vv = []
        for v in tb.verts:
            lp = Vector((v.co.x - cB.x, v.co.y - cB.y, v.co.z - cB.z)); vv.append(RB @ lp + cB)
        self._append(vv, [tuple(idx[v] for v in f.verts) for f in tb.faces]); tb.free()
    def cyl(self, c, radius, length, axis="Y", seg=20, cap=True, rot=(0.0, 0.0, 0.0), radius2=None):
        tb = bmesh.new(); r2 = radius if radius2 is None else radius2
        bmesh.ops.create_cone(tb, cap_ends=bool(cap), cap_tris=False, segments=int(seg), radius1=float(radius), radius2=float(r2), depth=float(length))
        axisB = {"X": Matrix.Rotation(math.radians(90.0), 3, "Y"), "Y": Matrix.Rotation(math.radians(-90.0), 3, "X"), "Z": None}[axis]
        if axisB is not None:
            for v in tb.verts: v.co = axisB @ v.co
        self._emit_bm(tb, c, rot)
    def lathe(self, c, profile, axis="X", seg=32, rot=(0.0, 0.0, 0.0)): # Тело вращения: profile = [(радиус, осевая координата), ...]
        tb = bmesh.new(); rows = []
        for (r, h) in profile:
            row = []
            if r <= 1e-6: row.append(tb.verts.new((0.0, 0.0, 0.0) if axis == "Z" else (0.0, 0.0, 0.0)))
            else:
                for s in range(seg):
                    a = 2.0 * math.pi * s / seg; ca = math.cos(a) * r; sa = math.sin(a) * r
                    if axis == "X": p = (h, ca, sa)
                    elif axis == "Y": p = (ca, h, sa)
                    else: p = (ca, sa, h)
                    row.append(tb.verts.new(p))
            rows.append(row)
        for i in range(len(rows) - 1):
            a = rows[i]; b = rows[i + 1]
            if len(a) == 1 and len(b) == 1: continue
            for s in range(seg):
                s2 = (s + 1) % seg
                if len(a) == 1: tb.faces.new((a[0], b[s2], b[s]))
                elif len(b) == 1: tb.faces.new((a[s], a[s2], b[0]))
                else: tb.faces.new((a[s], a[s2], b[s2], b[s]))
        self._emit_bm(tb, c, rot)
    def capsule(self, a, b, radius, seg=12): # Капсула/округлый стержень между произвольными точками (Unity-оси).
        a = Vector(a); b = Vector(b); d = b - a; ln = d.length; dn = d.normalized() if ln > 1e-6 else Vector((0.0, 1.0, 0.0))
        ref = Vector((0.0, 0.0, 1.0)) if abs(dn.z) < 0.9 else Vector((1.0, 0.0, 0.0)); u = dn.cross(ref).normalized(); v = dn.cross(u).normalized()
        tb = bmesh.new(); n = max(6, int(seg)); verts = []
        for yy in (0.0, ln):
            for s in range(n):
                ang = 2.0 * math.pi * s / n; verts.append(tb.verts.new(B(a + dn * yy + u * (math.cos(ang) * radius) + v * (math.sin(ang) * radius))))
        for s in range(n):
            s2 = (s + 1) % n; tb.faces.new((verts[s], verts[s2], verts[n + s2], verts[n + s]))
        try: tb.faces.new([verts[s] for s in reversed(range(n))]); tb.faces.new([verts[n + s] for s in range(n)])
        except Exception: pass
        self._emit_bm(tb, (0.0, 0.0, 0.0)); self.sphere(a, radius, seg, max(6, seg // 2)); self.sphere(b, radius, seg, max(6, seg // 2))
    def ring_arc_tube(self, c, radius, tube, axis="X", a0=0.0, a1=180.0, seg=16, tseg=6, rot=(0.0, 0.0, 0.0)): # Дуга-труба (округлые арки/поручни/скобы)
        self.torus(c, radius, tube, axis=axis, major_seg=seg, minor_seg=tseg, arc_start=a0, arc_end=a1, rot=rot)
    def rivets(self, pts, r=0.012, seg=8, rings=5): # Заклёпки/болты (слегка утопленные сферы)
        for p in pts: self.sphere(p, r, seg, rings, (1.0, 1.0, 0.55))
    def finish(self):
        if not self.verts: return None
        me = bpy.data.meshes.new(self.name + "_mesh"); me.from_pydata(self.verts, [], self.faces); me.update(); me.materials.append(MAT[self.mat])
        for p in me.polygons: p.use_smooth = True
        try: me.set_sharp_from_angle(angle=math.radians(44.0))
        except Exception: pass
        ob = bpy.data.objects.new(self.name, me); scene.collection.objects.link(ob); ob.location = B(self.loc_u)
        if self.parent is not None: ob.parent = self.parent
        return ob

def new_empty(name, loc_u=(0.0, 0.0, 0.0), parent=None, rot_deg=None):
    ob = bpy.data.objects.new(name, None); ob.empty_display_size = 0.25; scene.collection.objects.link(ob); ob.location = B(loc_u)
    if rot_deg is not None:
        ob.rotation_mode = "XYZ"; ob.rotation_euler = (math.radians(rot_deg[0]), math.radians(rot_deg[1]), math.radians(rot_deg[2]))
    if parent is not None: ob.parent = parent
    return ob

def tube_curve(name, mat_name, pts, radius, parent=None): # Гибкий кабель/антенна/трубка через Bezier-кривую (конвертируется в меш)
    cu = bpy.data.curves.new(name + "_curve", "CURVE"); cu.dimensions = "3D"; cu.resolution_u = 10; cu.bevel_depth = float(radius); cu.bevel_resolution = 3; cu.use_fill_caps = True
    sp = cu.splines.new("BEZIER"); sp.bezier_points.add(len(pts) - 1)
    for i, p in enumerate(pts):
        bp = sp.bezier_points[i]; bp.co = B(p); bp.handle_left_type = "AUTO"; bp.handle_right_type = "AUTO"
    ob = bpy.data.objects.new(name, cu); scene.collection.objects.link(ob); ob.data.materials.append(MAT[mat_name])
    bpy.ops.object.select_all(action="DESELECT"); bpy.context.view_layer.objects.active = ob; ob.select_set(True); bpy.ops.object.convert(target="MESH"); ob = bpy.context.view_layer.objects.active
    ob.name = name; ob.data.name = name + "_mesh"
    for p in ob.data.polygons: p.use_smooth = True
    if parent is not None: ob.parent = parent; ob.matrix_parent_inverse = Matrix.Identity(4); ob.location = (0.0, 0.0, 0.0)
    return ob

# ---------- Корень и контрактные узлы ----------
root = new_empty("LunarRover_Exterior", (0, 0, 0))
body = new_empty("Body", (0, 0, 0), root)
hull = MB("Hull_Armor", "RoverArmor", body); hull_d = MB("Hull_ArmorDark", "RoverArmorDark", body); hull_l = MB("Hull_ArmorLight", "RoverArmorLight", body)
steel = MB("Hull_Steel", "RoverSteel", body); trim = MB("Hull_Trim", "RoverBolt", body); chassis = MB("Hull_Chassis", "RoverChassisDark", body)
accent = MB("Hull_Accent", "RoverAccent", body); hazard = MB("Hull_Hazard", "RoverHazard", body); glass = MB("Hull_Glass", "RoverGlass", body)
head = MB("Hull_Headlights", "RoverHeadlight", body); tail = MB("Hull_TailLights", "RoverTail", body); rubber = MB("Hull_Rubber", "RoverRubber", body)

# Геометрия-константы (внешние габариты/колея/проём сохранены).
AXLE_F, AXLE_R = 2.70, -2.55; WHEEL_X = 2.12; ARCH_CY = 0.74
REAR_Z, COWL_Z = -4.12, 3.38; NOSE_Z = 4.78; WS_ROT = -29.9; WS_CY, WS_CZ = 2.66, 3.00
SIDE_X = 1.60 # Борт кузова.

# ================= 1. НЕСУЩЕЕ ШАССИ, ГЛУБОКИЕ ПОДКРЫЛКИ И ГЕРМЕТИЧНЫЕ ПЕРЕГОРОДКИ =================
chassis.box((0, 0.89, 0.35), (3.32, 0.14, 9.00), 0.030, 2) # Цельный прямоугольный пол-плита x ±1.66, y 0.82…0.96, z -4.15…4.85; закругление рёбер ~1% (3 см) — герметично; верх на уровне интерьерных ковриков.
chassis.blob((0, 0.98, 4.02), (2.46, 0.20, 1.80), 4.6, 26, 8) # Передняя рама под капотом.
chassis.blob((0, 0.96, -3.70), (2.48, 0.18, 0.78), 4.6, 24, 8) # Задняя рама.
chassis.blob((0, 0.94, 4.82), (2.72, 0.20, 0.16), 4.0, 24, 8) # Передний нижний фартук/юбка.
chassis.blob((0, 0.92, -4.20), (2.70, 0.20, 0.16), 4.0, 24, 8) # Задняя нижняя юбка.
# Тёмная перегородка моторного отсека (закрывает просветы в салон возле фар/решётки) и брызговики арок.
chassis.blob((0, 1.35, 4.24), (2.52, 0.84, 0.10), 5.0, 28, 10) # Моторный щит (ниже капота — не прорезает его сверху).
chassis.blob((-1.30, 1.42, 4.28), (0.30, 0.94, 0.32), 4.5, 20, 8); chassis.blob((1.30, 1.42, 4.28), (0.30, 0.94, 0.32), 4.5, 20, 8) # Боковые щитки.
for side, wz in ((-1.0, AXLE_F), (1.0, AXLE_F), (-1.0, AXLE_R), (1.0, AXLE_R)):
    # Глубокий тёмный подкрылок: внутренняя стенка + дуга + задняя/передняя стенки ниши (без просветов насквозь).
    chassis.blob((side * 1.48, 1.30, wz), (0.32, 0.86, 1.66), 4.0, 24, 8)
    chassis.torus((side * 1.62, ARCH_CY, wz), 0.85, 0.075, axis="X", major_seg=28, minor_seg=8, scale=(3.4, 1.0, 1.0), arc_start=-100, arc_end=100)
    for dz in (-0.80, 0.80): chassis.blob((side * 1.44, 1.15, wz + dz), (0.36, 0.62, 0.10), 4.0, 18, 8) # Внутренние брызговики ниши (утоплены в кузов, наружу не торчат).
    chassis.blob((side * 1.55, ARCH_CY - 0.05, wz), (0.28, 0.20, 1.55), 4.0, 20, 8) # Нижняя кромка ниши (внутри борта).
# Кардан/мосты/выхлоп (скрыты под кузовом, придают массивность снизу).
chassis.cyl((0, 0.72, 0.05), 0.085, 4.9, axis="Z", seg=14); chassis.cyl((0, 0.72, AXLE_F), 0.075, 1.75, axis="X", seg=14); chassis.cyl((0, 0.72, AXLE_R), 0.075, 1.75, axis="X", seg=14)
chassis.blob((0.55, 0.68, -0.80), (0.55, 0.12, 0.55), 4.5, 20, 8) # v1.37: бак опущен под днище (верх 0.80 < пол 0.96) — раньше торчал в салон у кристаллоприёмника как «табуретка».
chassis.capsule((0.48, 0.82, 1.8), (0.48, 0.82, -2.4), 0.055, 12); steel.capsule((0.48, 0.84, -2.40), (0.65, 0.86, -3.9), 0.065, 12) # Выхлопная труба.
steel.cyl((0.65, 0.86, -3.92), 0.075, 0.22, axis="Z", seg=14) # Глушитель/насадок.

# ================= 2. БОРТА, ПОРОГИ, ЯНТАРНАЯ ПОЛОСА, ПОДОКОННЫЕ ПОЯСА =================
# Ровные плоские борта с малым скруглением рёбер (bevel 6 см); дверной проём справа z 0.17…1.83.
hull.box((-SIDE_X, 1.46, -0.34), (0.135, 1.16, 7.58), 0.060, 3) # Левый борт z -4.13…3.45, y 0.88…2.04.
hull.box((SIDE_X, 1.46, 2.64), (0.135, 1.16, 1.62), 0.060, 3) # Правый борт впереди двери z 1.83…3.45.
hull.box((SIDE_X, 1.46, -1.975), (0.135, 1.16, 4.29), 0.060, 3) # Правый борт позади двери z -4.12…0.17.
# Сплошной правый порог под дверью + ровные тёмные молдинги и хром по всему борту.
hull.box((SIDE_X, 0.94, -0.34), (0.135, 0.18, 7.58), 0.040, 2)
hull_d.box((-1.668, 0.99, 0.41), (0.034, 0.22, 8.90), 0.018, 2); hull_d.box((1.668, 0.99, -0.34), (0.034, 0.22, 7.58), 0.018, 2)
trim.box((-1.678, 0.885, 0.41), (0.026, 0.030, 8.76), 0.012, 2); trim.box((1.678, 0.885, -0.34), (0.026, 0.030, 7.44), 0.012, 2)
# Янтарная полоса и светлый кант — прямые, непрерывные (слева по всей длине борта и крыла, справа до/после двери + на крыле).
accent.box((-1.674, 1.42, 0.41), (0.026, 0.115, 8.84), 0.012, 2)
accent.box((1.674, 1.42, 2.64), (0.026, 0.115, 1.62), 0.012, 2); accent.box((1.674, 1.42, -1.975), (0.026, 0.115, 4.29), 0.012, 2)
trim.box((-1.674, 1.525, 0.41), (0.024, 0.026, 8.84), 0.010, 2)
trim.box((1.674, 1.525, 2.64), (0.024, 0.026, 1.62), 0.010, 2); trim.box((1.674, 1.525, -1.975), (0.024, 0.026, 4.29), 0.010, 2)
# Подоконный пояс (y 1.91…2.05) — прямой, с тонким тёмным уплотнителем.
hull.box((-1.60, 1.98, -0.34), (0.155, 0.14, 7.58), 0.045, 3); hull.box((1.60, 1.98, 2.64), (0.155, 0.14, 1.62), 0.045, 3); hull.box((1.60, 1.98, -1.975), (0.155, 0.14, 4.29), 0.045, 3)
hull_d.box((-1.677, 2.028, -0.34), (0.026, 0.032, 7.50), 0.012, 2); hull_d.box((1.677, 2.028, 2.64), (0.026, 0.032, 1.56), 0.012, 2); hull_d.box((1.677, 2.028, -1.975), (0.026, 0.032, 4.24), 0.012, 2)

# ================= 3. СТОЙКИ, РАМЫ ОКОН, СТЁКЛА И КРЫША =================
# Боковой карниз крыши — единый прямой брус (y 2.74…3.34), перекрывает крышу и стойки без щелей.
for side in (-1.0, 1.0):
    hull.box((side * 1.585, 3.04, -0.65), (0.16, 0.60, 6.94), 0.040, 3)
# Стойки окон — прямые бруски, внахлёст с карнизом и подоконным поясом.
pillars = [(-1.0, 1.50, 0.11), (-1.0, -1.25, 0.12), (-1.0, -3.96, 0.18),
           (1.0, 1.90, 0.12), (1.0, 0.12, 0.10), (1.0, -1.25, 0.12), (1.0, -3.96, 0.18)]
for side, pz, pw in pillars:
    hull.box((side * 1.585, 2.66, pz), (0.16, 1.28, pw), 0.040, 3)
    hull_d.box((side * 1.668, 2.66, pz), (0.020, 1.22, pw * 0.66), 0.010, 2) # Уплотнитель стойки.
# Стойки A — прямые наклонные бруски ~30° (малое скругление рёбер 5 см), перекрывают крышу и жабо.
for side in (-1.0, 1.0):
    hull.box((side * 1.583, 2.64, 3.00), (0.18, 1.56, 0.24), 0.050, 3, rot=(WS_ROT, 0, 0)) # Внешняя грань стойки A заподлицо с бортом (x≈1.673) — без пустоты у зеркала/капота.
# Крыша — строго горизонтальная прямая плита (без наклона) с минимальным скруглением рёбер ~1% (bevel 1.8 см).
hull_l.box((0, 3.36, -0.63), (3.34, 0.18, 6.98), 0.018, 2) # Ровная крыша z -4.12…2.86, верх y 3.45.
# Стёкла боковых окон: у водителя (слева) и пассажира (справа) — трапеция вплоть до наклонной стойки A,
# у остальных — прямоугольники. Углы не скругляем (bevel 5–6 мм), стёкла полностью за шторками/карнизом/поясом.
def front_win_pts(z_rear):
    def zf(y): return 3.389 - 0.5753 * (y - 1.964) + 0.02 # Линия вдоль стойки A (стекло прячется за стойку).
    return [(z_rear, 1.98), (zf(1.98), 1.98), (zf(2.80), 2.80), (z_rear, 2.80)]
glass.prism_x(-1.605, front_win_pts(1.50), 0.024, 0.005, 2) # Окно водителя (переднее левое) — до стойки A.
glass.prism_x(1.605, front_win_pts(1.86), 0.024, 0.005, 2)  # Окно пассажира (переднее правое, у двери) — до стойки A.
for side, zc, w in [(-1.0, 0.125, 2.65), (-1.0, -2.60, 2.60), (1.0, -0.56, 1.28), (1.0, -2.60, 2.60)]:
    glass.box((side * 1.605, 2.40, zc), (0.024, 0.74, w + 0.14), 0.006, 2) # Прямоугольные стёкла без скругления углов.

# ================= 4. ЛОБОВОЕ СТЕКЛО ~30° — ОДНО ЦЕЛЬНОЕ ПРЯМОУГОЛЬНОЕ СТЕКЛО =================
_WSA = math.radians(WS_ROT)
def ws_pt(x, ly, lz=0.0): # Точка в локальных осях плоскости стекла (ly — вдоль стекла вверх, lz — наружу) → мировые коорд.
    return (x, WS_CY + ly * math.cos(_WSA) - lz * math.sin(_WSA), WS_CZ + ly * math.sin(_WSA) + lz * math.cos(_WSA))
# Одно цельное прямоугольное стекло (тонкий параллелепипед с малым скруглением рёбер) — без центральной перемычки и без круглых вырезов в углах.
glass.box((0.0, WS_CY, WS_CZ), (3.04, 1.42, 0.028), 0.014, 3, rot=(WS_ROT, 0, 0))
# Резиновый уплотнитель по периметру: прямые бруски сверху, снизу и по бокам, внахлёст на стекло и стойки A.
hull_d.box(ws_pt(0.0, 0.695, 0.0), (3.10, 0.085, 0.085), 0.025, 2, rot=(WS_ROT, 0, 0)) # Верхний уплотнитель.
# Нижний уплотнитель не нужен: низ стекла уходит внахлёст в жабо (иначе тёмный брусок выглядел как щель на капоте).
for sx in (-1.505, 1.505): hull_d.box(ws_pt(sx, 0.0, 0.0), (0.090, 1.44, 0.090), 0.025, 2, rot=(WS_ROT, 0, 0)) # Боковые уплотнители (уходят под стойки A).
# Дворники: поворотные валы у основания стекла, поводки и резиновые щётки вдоль плоскости стекла.
for wx in (-0.95, -0.05):
    base = ws_pt(wx, -0.665, 0.045); arm_end = ws_pt(wx + 0.42, -0.635, 0.050); tip = ws_pt(wx + 0.52, -0.625, 0.054)
    steel.cyl((base[0], base[1] - 0.02, base[2] + 0.015), 0.028, 0.05, axis="Y", seg=12); hull_d.blob((base[0], base[1], base[2]), (0.06, 0.04, 0.06), 4.0, 12, 6)
    steel.capsule(base, arm_end, 0.012, 10) # Поводок.
    hull_d.capsule(arm_end, tip, 0.014, 10) # Щётка (резина) прилегает к стеклу.
# Жабо/ковш под стеклом с вентиляционными прорезями.
hull.box((0, 1.99, 3.40), (3.34, 0.16, 0.42), 0.050, 3) # Прямое жабо на всю ширину: перекрывает борта, крылья, стойки A и низ стекла.

# ================= 5. КАПОТ С ВЫШТАМПОВКАМИ И ПЕРЕДНИЕ КРЫЛЬЯ =================
# Капот — прямая наклонная плита с малым скруглением рёбер (bevel 5.5 см), на всю ширину передка.
hull.box((0, 1.885, 4.08), (3.30, 0.14, 1.58), 0.055, 3, rot=(6.0, 0, 0)) # Задняя кромка у жабо выше, передняя ниже; z 3.29…4.87.
for sx in (-1, 1): steel.box((sx * 0.78, 2.02, 3.44), (0.10, 0.040, 0.11), 0.020, 2) # Петли капота.
# Передний блок (крылья + нос) — прямой короб с малым скруглением рёбер, продолжает борта до носа.
hull.box((0, 1.35, 4.14), (3.34, 0.90, 1.46), 0.060, 3) # Нижний передний блок x ±1.67, y 0.90…1.80, z 3.41…4.87 (верх скрыт крыльями и капотом).
for side in (-1.0, 1.0):
    # Переднее крыло-плечо: поднято до уровня капота и идёт вдоль него скосом (rot 6° как капот), скрывает стык/ступеньку у капота.
    hull.box((side * 1.512, 1.75, 4.07), (0.32, 0.52, 1.60), 0.050, 3, rot=(6.0, 0, 0)) # Плечо крыла опущено вниз до полосы (перекрывает верх переднего блока без щели-паза): x 1.35…1.672, z 3.27…4.87.
    hull.box((side * 1.60, 1.40, 4.80), (0.18, 1.02, 0.18), 0.055, 3) # Скруглённый передний угол крыла/носа (перекрывает стык плеча и переднего блока, bevel 5.5 см).
    # Угловая стойка-заполнитель у основания A / возле капота: закрывает пустоту между крылом, жабо, бортом и капотом.
    hull.box((side * 1.59, 1.72, 3.40), (0.16, 0.74, 0.48), 0.045, 3) # x 1.51…1.67, y 1.35…2.09, z 3.16…3.64.
    hull_d.box((side * 1.674, 0.99, 4.14), (0.034, 0.22, 1.40), 0.018, 2) # Тёмный низ крыла.
    accent.box((side * 1.674, 1.42, 4.14), (0.026, 0.115, 1.40), 0.012, 2)
    trim.box((side * 1.674, 1.525, 4.14), (0.024, 0.026, 1.40), 0.010, 2)
    trim.cyl((side * 1.50, 1.895, 4.32), 0.042, 0.03, axis="Y", seg=12) # Хромированный колпачок крыла.

# ================= 6. ПЕРЕДНЯЯ ЧАСТЬ: РЕШЁТКА, 4 ФАРЫ С РЕФЛЕКТОРАМИ, СИЛОВОЙ БАМПЕР, ЛЕБЁДКА =================
# Носовая панель (скруглённая, обтекаемая).
# --- Широкая решётка радиатора: хромированная рамка, тёмная вставка, объёмные ламели и центр-эмблема ---
steel.blob((0, 1.50, 4.862), (1.34, 0.48, 0.055), 5.0, 26, 8) # Рамка.
hull_d.blob((0, 1.50, 4.892), (1.20, 0.36, 0.055), 5.0, 24, 8) # Тёмная вставка.
for k in range(6): # Объёмные закруглённые ламели.
    steel.blob((0, 1.326 + k * 0.070, 4.918), (1.13, 0.030, 0.038), 3.0, 22, 6)
for sx in (-0.42, -0.21, 0.0, 0.21, 0.42): hull_d.blob((sx, 1.50, 4.905), (0.022, 0.34, 0.03), 3.6, 10, 6) # Вертикальные рёбра.
steel.blob((0, 1.535, 4.938), (0.22, 0.085, 0.035), 4.0, 16, 6); accent.blob((0, 1.535, 4.958), (0.11, 0.035, 0.02), 3.6, 14, 6) # Эмблема.
# --- 4 круглые классические фары: хром-обод, рельефный рефлектор, линза, защитные кольца и крестовина ---
for side in (-1.0, 1.0):
    for hx, hr in ((side * 1.245, 0.180), (side * 0.845, 0.150)):
        hull_d.cyl((hx, 1.50, 4.845), hr + 0.048, 0.10, axis="Z", seg=32) # Тёмное гнездо/чаша.
        steel.torus((hx, 1.50, 4.898), hr + 0.022, 0.022, axis="Z", major_seg=32, minor_seg=8) # Хром-обод.
        # Рельефный отражатель: концентрические кольца и центральный колпачок в чаше.
        for rr, rmat, zz in ((hr * 0.92, steel, 4.868), (hr * 0.68, trim, 4.876), (hr * 0.42, steel, 4.882)):
            rmat.torus((hx, 1.50, zz), rr, 0.010 if rr > hr * 0.5 else 0.008, axis="Z", major_seg=26, minor_seg=6)
        head.cyl((hx, 1.50, 4.888), hr * 0.96, 0.028, axis="Z", seg=32) # Линза-рассеиватель.
        head.blob((hx, 1.50, 4.904), (hr * 1.5, hr * 1.5, 0.06), 2.4, 24, 8) # Выпуклая тёплая линза.
        steel.sphere((hx, 1.50, 4.914), hr * 0.16, 12, 8, (1.0, 1.0, 0.4)) # Центральный колпачок.
        # Защитное кольцо-гриль: внешнее кольцо + 2 перекладины (защита от камней).
        steel.torus((hx, 1.50, 4.935), hr + 0.012, 0.012, axis="Z", major_seg=26, minor_seg=6)
        steel.capsule((hx - hr * 0.86, 1.50, 4.938), (hx + hr * 0.86, 1.50, 4.938), 0.008, 8); steel.capsule((hx, 1.50 - hr * 0.86, 4.938), (hx, 1.50 + hr * 0.86, 4.938), 0.008, 8)
    hazard.cyl((side * 1.30, 1.185, 4.862), 0.064, 0.05, axis="Z", seg=20) # Янтарный поворотник под фарой.
    head.sphere((side * 1.30, 1.185, 4.892), 0.050, 16, 8, (1.0, 1.0, 0.5))
    steel.torus((side * 1.30, 1.185, 4.888), 0.060, 0.012, axis="Z", major_seg=20, minor_seg=6)
# --- Силовой передний бампер (матовый хром): скруглённая балка, угловые накладки, резиновые буферы ---
steel.blob((0, 1.075, 4.895), (3.02, 0.17, 0.22), 4.6, 32, 10)
for side in (-1.0, 1.0):
    steel.blob((side * 1.46, 1.085, 4.78), (0.24, 0.19, 0.36), 4.2, 20, 8) # Угловые обтекаемые накладки.
    hull_d.blob((side * 1.55, 1.075, 4.80), (0.10, 0.13, 0.28), 4.0, 16, 6) # Тёмные вставки.
    rubber.blob((side * 0.62, 1.155, 4.972), (0.56, 0.045, 0.065), 4.0, 18, 6) # Резиновые буферы.
    # Янтарные противотуманки в бампере с хром-ободками и защитной решёткой.
    fogp = (side * 0.92, 1.085, 4.94)
    hull_d.cyl(fogp, 0.092, 0.06, axis="Z", seg=24); hazard.sphere((side * 0.92, 1.085, 4.955), 0.078, 20, 10, (1.0, 1.0, 0.45)); steel.torus((side * 0.92, 1.085, 4.958), 0.088, 0.016, axis="Z", major_seg=24, minor_seg=6)
    steel.capsule((side * 0.92 - 0.07, 1.085, 4.978), (side * 0.92 + 0.07, 1.085, 4.978), 0.006, 8); steel.capsule((side * 0.92, 1.085 - 0.07, 4.978), (side * 0.92, 1.085 + 0.07, 4.978), 0.006, 8)
    # Буксировочные проушины (скруглённые скобы) под бампером.
    steel.torus((side * 1.02, 0.94, 4.97), 0.065, 0.020, axis="Y", major_seg=18, minor_seg=8, arc_start=0, arc_end=180, rot=(90, 0, 0))
    hazard.blob((side * 1.02, 0.985, 4.97), (0.035, 0.035, 0.035), 3.6, 12, 6)
# Центральная лебёдка: площадка, барабан с тросом, направляющие ролики, крюк.
hull_d.blob((0, 1.075, 4.89), (1.05, 0.22, 0.10), 4.6, 22, 8) # Монтажная площадка.
steel.blob((-0.18, 1.09, 4.93), (0.42, 0.16, 0.14), 4.4, 20, 8); steel.cyl((0.0, 1.09, 4.91), 0.075, 0.38, axis="X", seg=20) # Корпус и барабан лебёдки.
for k in range(5): steel.torus((0.0, 1.09, 4.91), 0.079, 0.008, axis="X", major_seg=18, minor_seg=6) # Витки троса.
steel.sphere((-0.24, 1.09, 4.91), 0.095, 16, 8, (0.7, 1.0, 1.0)); steel.sphere((0.24, 1.09, 4.91), 0.095, 16, 8, (0.7, 1.0, 1.0)) # Боковины.
steel.blob((0.0, 1.09, 4.968), (0.26, 0.10, 0.06), 4.0, 16, 6)
for sx in (-0.10, 0.10): steel.cyl((sx, 1.09, 4.96), 0.034, 0.06, axis="Y", seg=12) # Ролики клюза.
steel.capsule((0.0, 1.09, 4.965), (0.0, 1.015, 4.953), 0.012, 10); steel.torus((0.0, 1.005, 4.95), 0.035, 0.011, axis="X", major_seg=14, minor_seg=6, arc_start=20, arc_end=300) # Крюк.
hazard.blob((0.0, 1.075, 4.92), (0.18, 0.055, 0.05), 4.0, 14, 6) # Янтарная накладка лебёдки.
# Нижняя защита (skid plate) с рёбрами и хромированная юбка.
steel.blob((0, 0.935, 4.90), (2.32, 0.075, 0.16), 4.4, 24, 8); chassis.blob((0, 0.905, 4.72), (2.16, 0.065, 0.56), 4.2, 22, 8, rot=(14, 0, 0))
for sx in (-0.74, -0.37, 0.0, 0.37, 0.74): chassis.blob((sx, 0.895, 4.64), (0.05, 0.05, 0.44), 4.0, 12, 6, rot=(14, 0, 0)) # Рёбра защиты.

# ================= 7. КОРМА: ПЛАВНЫЙ СКАТ, БАГАЖНАЯ ДВЕРЬ, ФОНАРИ, БАМПЕР, ЗАПАСНОЕ КОЛЕСО, ЛЕСЕНКА, КАМЕРА =================
# Корма — единая прямая панель во всю ширину и высоту (x ±1.70, y 0.90…3.20), малое скругление рёбер.
hull.box((0, 2.09, -4.07), (3.40, 2.38, 0.16), 0.065, 3) # z -4.15…-3.99, y 0.90…3.28 (перекрывает ровную крышу).
# Задние угловые стойки — прямые бруски, перекрывают борт, корму, крышу и задний карниз.
for side in (-1.0, 1.0): hull.box((side * 1.60, 2.10, -4.04), (0.17, 2.46, 0.26), 0.050, 3) # y 0.87…3.33.
# Заднее стекло в резиновой рамке (наклон 10°).
hull_d.box((0, 2.61, -4.125), (1.82, 0.55, 0.075), 0.035, 3, rot=(10, 0, 0))
glass.box((0, 2.61, -4.166), (1.66, 0.40, 0.030), 0.012, 2, rot=(10, 0, 0))
trim.box((0, 2.895, -4.135), (1.70, 0.035, 0.035), 0.010, 2, rot=(10, 0, 0)) # Хром-кант/уплотнитель сверху.
steel.blob((0, 1.99, -4.225), (1.96, 0.045, 0.045), 4.0, 20, 6) # Хром-молдинг багажной двери.
trim.blob((0, 1.31, -4.218), (1.86, 0.04, 0.04), 4.0, 18, 6)
steel.blob((0.0, 1.52, -4.21), (0.72, 0.15, 0.025), 4.0, 16, 6); hull_d.blob((0.0, 1.52, -4.198), (0.78, 0.20, 0.035), 4.0, 16, 6) # Номерная табличка в рамке.
# Задние фонари по краям кормы: вертикальные скруглённые красные с янтарным сегментом, хром-обод и рёбра.
for side in (-1.0, 1.0):
    steel.blob((side * 1.385, 1.56, -4.178), (0.18, 0.62, 0.045), 4.4, 18, 8)
    tail.blob((side * 1.385, 1.48, -4.215), (0.135, 0.42, 0.07), 4.4, 18, 8)
    hazard.blob((side * 1.385, 1.765, -4.21), (0.125, 0.12, 0.065), 4.0, 14, 6)
    for yy in (1.36, 1.44, 1.52, 1.60): trim.blob((side * 1.385, yy, -4.245), (0.12, 0.016, 0.015), 3.8, 10, 5) # Ребристое стекло фонаря.
    tail.blob((side * 1.385, 1.18, -4.19), (0.16, 0.075, 0.055), 4.0, 14, 6) # Задний маркер/катафот.
# Задний бампер (матовый хром) с угловыми накладками, резиновыми буферами, фаркопом.
steel.blob((0, 1.075, -4.295), (2.98, 0.17, 0.20), 4.6, 30, 10)
for side in (-1.0, 1.0):
    steel.blob((side * 1.42, 1.08, -4.20), (0.24, 0.19, 0.34), 4.2, 20, 8)
    hull_d.blob((side * 1.52, 1.075, -4.22), (0.10, 0.13, 0.26), 4.0, 16, 6)
    rubber.blob((side * 0.62, 1.155, -4.372), (0.52, 0.045, 0.06), 4.0, 18, 6)
    hazard.blob((side * 1.02, 1.075, -4.392), (0.22, 0.06, 0.03), 4.0, 16, 6) # Катафоты.
hull_d.blob((0, 0.88, -4.30), (0.24, 0.18, 0.20), 4.2, 16, 8); steel.cyl((0, 0.88, -4.395), 0.062, 0.12, axis="Z", seg=14); steel.sphere((0, 0.88, -4.415), 0.045, 14, 8) # Фаркоп.
# --- Запасное колесо на откидном кронштейне слева на корме (компактное, округлое; не выходит за габарит) ---
SP = (-0.72, 1.95, -4.30) # Центр запаски (плоскость YZ, ось Z).
# Кронштейн: петля, рычаг, площадка и ремни.
steel.blob((-1.18, 2.02, -4.235), (0.14, 0.30, 0.10), 4.2, 16, 8); steel.cyl((-1.25, 2.02, -4.22), 0.032, 0.34, axis="Y", seg=12)
steel.blob((-0.95, 1.95, -4.228), (0.58, 0.16, 0.08), 4.2, 18, 8) # Площадка кронштейна.
# Запаска: округлая покрышка (тор + боковины) и штампованный диск (уменьшенный радиус 0.58).
sp_t = MB("Spare_Tire", "RoverRubber", body); sp_d = MB("Spare_Tread", "RoverChassisDark", body); sp_r = MB("Spare_Rim", "RoverSteel", body); sp_h = MB("Spare_Hub", "RoverHazard", body)
sp_t.torus((SP[0], SP[1], SP[2]), 0.45, 0.15, axis="Z", major_seg=30, minor_seg=12); sp_t.cyl((SP[0], SP[1], SP[2]), 0.52, 0.24, axis="Z", seg=28)
for sx in (-0.50, 0.50): # (не используется — заглушка совместимости)
    pass
for k in range(22):
    a = k * math.pi * 2.0 / 22.0; xoff = SP[0] + math.cos(a) * 0.552; yoff = SP[1] + math.sin(a) * 0.552
    sp_d.blob((xoff, yoff, SP[2]), (0.088, 0.082, 0.048), 2.6, 10, 6, rot=(0, 0, math.degrees(a))) # Мягкие округлые ламели протектора заподлицо с покрышкой.
sp_r.cyl((SP[0], SP[1], SP[2] - 0.06), 0.31, 0.14, axis="Z", seg=24); sp_r.torus((SP[0], SP[1], SP[2] - 0.115), 0.25, 0.025, axis="Z", major_seg=24, minor_seg=6)
sp_h.cyl((SP[0], SP[1], SP[2] - 0.065), 0.115, 0.12, axis="Z", seg=18)
for k in range(5):
    a = k * 2.0 * math.pi / 5.0; sp_d.cyl((SP[0] + math.cos(a) * 0.19, SP[1] + math.sin(a) * 0.19, SP[2] - 0.115), 0.028, 0.025, axis="Z", seg=8) # Вентиляция диска.
for mb in (sp_t, sp_d, sp_r, sp_h): mb.finish()
# --- Лесенка на правой половине задней двери (трубчатые перила и рифлёные ступени) ---
for lx in (0.86, 1.18):
    steel.capsule((lx, 1.22, -4.26), (lx, 3.05, -4.14), 0.020, 12) # Боковая труба лесенки.
for k in range(6):
    ry = 1.34 + k * 0.31; rz = -4.245 + (ry - 1.22) * 0.065
    steel.capsule((0.86, ry, rz), (1.18, ry, rz), 0.018, 12); chassis.blob((1.02, ry, rz - 0.012), (0.24, 0.055, 0.028), 4.0, 12, 6) # Ступенька с резиновой накладкой.
for k in range(4): steel.blob((1.02, 1.30 + k * 0.55, -4.255 + k * 0.036), (0.42, 0.045, 0.045), 4.0, 12, 6) # Крепления к двери.
# --- Камера заднего вида в аккуратном кожухе над стеклом ---
hull_d.blob((0.0, 2.93, -4.24), (0.20, 0.11, 0.11), 3.8, 16, 8); steel.torus((0.0, 2.925, -4.30), 0.050, 0.012, axis="Z", major_seg=18, minor_seg=6); glass.sphere((0.0, 2.925, -4.295), 0.045, 14, 8, (1.0, 1.0, 0.5)); hull_d.blob((0.0, 2.90, -4.20), (0.06, 0.06, 0.10), 4.0, 10, 6) # Кронштейн камеры.

# ================= 8. БОКОВЫЕ ЗЕРКАЛА (СКРУГЛЁННЫЕ, КЛАССИЧЕСКИЕ) =================
for side in (-1.0, 1.0):
    hull_d.blob((side * 1.79, 2.24, 3.04), (0.48, 0.055, 0.055), 4.0, 16, 6) # Кронштейн от стойки A до зеркала (без зазора).
    hull.blob((side * 2.06, 2.235, 3.00), (0.20, 0.27, 0.15), 3.2, 20, 12) # Обтекаемый корпус зеркала.
    steel.blob((side * 2.06, 2.235, 2.93), (0.16, 0.215, 0.03), 4.0, 16, 8); glass.blob((side * 2.06, 2.235, 2.915), (0.135, 0.185, 0.018), 3.6, 16, 8) # Рамка и зеркало.
    steel.blob((side * 1.86, 2.20, 3.03), (0.40, 0.045, 0.045), 4.0, 12, 6) # Второй кронштейн-укосина от стойки A.

# ================= 9. ЭКСПЕДИЦИОННЫЙ БАГАЖНИК-КОРЗИНА НА КРЫШЕ =================
RACK_Y = 3.62; RACK_TOP = 3.84; RACK_Z0 = -3.26; RACK_Z1 = 0.18; RACK_HALF_X = 0.92
# Трубчатые перила с округлыми углами (капсулы + сферы-углы) и стойки.
for sx in (-RACK_HALF_X, RACK_HALF_X):
    steel.capsule((sx, RACK_Y, RACK_Z0), (sx, RACK_Y, RACK_Z1), 0.026, 12) # Нижняя дуга.
    steel.capsule((sx, RACK_TOP, RACK_Z0), (sx, RACK_TOP, RACK_Z1), 0.026, 12) # Верхние перила.
    for pz in (RACK_Z0, -1.05, RACK_Z1):
        steel.capsule((sx, RACK_Y, pz), (sx, RACK_TOP, pz), 0.022, 10); chassis.blob((sx * 0.93, 3.43, pz), (0.075, 0.46, 0.075), 4.0, 12, 6) # Стойка/опора к крыше.
for pz in (RACK_Z0, RACK_Z1):
    steel.capsule((-RACK_HALF_X, RACK_Y, pz), (RACK_HALF_X, RACK_Y, pz), 0.026, 12); steel.capsule((-RACK_HALF_X, RACK_TOP, pz), (RACK_HALF_X, RACK_TOP, pz), 0.026, 12)
for k in range(8): chassis.blob((0, RACK_Y + 0.012, RACK_Z0 + 0.26 + k * 0.45), (RACK_HALF_X * 1.86, 0.026, 0.060), 4.0, 16, 6) # Ламели пола корзины.
for sx in (-RACK_HALF_X, RACK_HALF_X): # Продольные прутья пола.
    chassis.capsule((sx * 0.55, RACK_Y + 0.008, RACK_Z0), (sx * 0.55, RACK_Y + 0.008, RACK_Z1), 0.014, 8)
# 4 круглых верхних прожектора на передней перекладине (кожух, хром-обод, тёплая линза, защитная решётка).
for k, lx in enumerate((-0.66, -0.22, 0.22, 0.66)):
    lp = (lx, 3.925, RACK_Z1 + 0.03)
    hull_d.cyl((lx, 3.90, RACK_Z1 + 0.01), 0.085, 0.12, axis="Z", seg=22); hull_d.blob((lx, 3.845, RACK_Z1 + 0.01), (0.07, 0.10, 0.08), 4.0, 12, 6) # Корпус и кронштейн.
    steel.torus((lx, 3.915, RACK_Z1 + 0.075), 0.080, 0.016, axis="Z", major_seg=22, minor_seg=6); head.blob((lx, 3.915, RACK_Z1 + 0.073), (0.135, 0.135, 0.05), 2.4, 20, 8) # Обод и линза.
    steel.capsule((lx - 0.065, 3.915, RACK_Z1 + 0.098), (lx + 0.065, 3.915, RACK_Z1 + 0.098), 0.006, 8); steel.capsule((lx, 3.85, RACK_Z1 + 0.098), (lx, 3.98, RACK_Z1 + 0.098), 0.006, 8) # Решётка.
# Экспедиционные кофры (тёплый оливковый + тёмные рёбра/ремни/янтарные замки).
for cx, cz, cw, cl, ch in ((-0.42, -2.35, 0.74, 1.05, 0.25), (0.43, -0.92, 0.70, 0.92, 0.23)):
    hull_l.blob((cx, RACK_Y + 0.12 + ch * 0.5, cz), (cw, ch, cl), 4.6, 26, 10) # Кофр с мягкими рёбрами.
    hull_d.blob((cx, RACK_Y + 0.12 + ch + 0.015, cz), (cw * 0.86, 0.035, cl * 0.86), 4.4, 22, 8) # Крышка-кант.
    for dz in (-cl * 0.28, cl * 0.28):
        hull_d.blob((cx, RACK_Y + 0.12 + ch * 0.55, cz + dz), (cw + 0.04, 0.045, 0.065), 4.0, 16, 6) # Ремни.
    for sxr in (-cw * 0.36, cw * 0.36): chassis.blob((cx + sxr, RACK_Y + 0.12 + ch * 0.55, cz), (0.025, ch * 0.9, cl * 0.92), 4.0, 12, 6) # Рёбра жёсткости.
    accent.blob((cx, RACK_Y + 0.12 + ch * 0.62, cz + cl * 0.44), (0.11, 0.06, 0.035), 4.0, 12, 6) # Янтарный замок.
# Две канистры с ручками/пробками (тёплый янтарный пластик + тёмные ремни) у левого борта корзины.
for k, cz in enumerate((0.0, -0.52)):
    can = (-0.68, 3.76, cz); hull_l.blob(can, (0.28, 0.32, 0.36), 3.6, 20, 10) # Канистра (кремово-оливковая).
    accent.blob((can[0], can[1] + 0.095, can[2]), (0.29, 0.12, 0.30), 3.8, 16, 8) # Янтарная вставка-полоса.
    steel.cyl((can[0], can[1] + 0.175, can[2] + 0.11), 0.035, 0.05, axis="Y", seg=12); steel.cyl((can[0], can[1] + 0.175, can[2] - 0.11), 0.035, 0.05, axis="Y", seg=12) # Пробки.
    hull_d.blob((can[0] - 0.145, can[1] + 0.10, can[2]), (0.035, 0.24, 0.04), 4.0, 12, 6); hull_d.blob((can[0] + 0.145, can[1] + 0.10, can[2]), (0.035, 0.24, 0.04), 4.0, 12, 6); steel.capsule((can[0] - 0.145, can[1] + 0.225, can[2]), (can[0] + 0.145, can[1] + 0.225, can[2]), 0.014, 10) # Ремни и ручка.
# Гибкая антенна на задней стойке (Bezier-кривая, верх ~4.18 м) с пружинным основанием.
hull_d.cyl((-1.12, 3.44, -3.52), 0.06, 0.09, axis="Y", seg=14); steel.torus((-1.12, 3.485, -3.52), 0.052, 0.012, axis="Y", major_seg=14, minor_seg=6)
for k in range(4): steel.torus((-1.12, 3.505 + k * 0.022, -3.52), 0.030, 0.008, axis="Y", major_seg=12, minor_seg=5) # Пружина антенны.
tube_curve("Antenna_Whip", "RoverSteel", [(-1.12, 3.58, -3.52), (-1.12, 3.72, -3.52), (-1.10, 3.96, -3.49), (-1.05, 4.17, -3.44)], 0.013, body); tail.sphere((-1.05, 4.18, -3.44), 0.028, 12, 8)

# ================= 10. КОЛЁСНЫЕ АРКИ-ОБТЕКАТЕЛИ (УТОПЛЕНЫ В БОРТ, БЕЗ ЩЕЛЕЙ) =================
for side, wz in ((-1.0, AXLE_F), (1.0, AXLE_F), (-1.0, AXLE_R), (1.0, AXLE_R)):
    # Глубокая арка: внутренняя половина утоплена в борт (x от 1.45), наружная кромка x≈2.59 плотно по шине.
    hull.torus((side * 2.02, ARCH_CY, wz), 0.88, 0.075, axis="X", major_seg=34, minor_seg=12, scale=(7.6, 1.0, 1.0), arc_start=-100, arc_end=100)
    trim.torus((side * 2.575, ARCH_CY, wz), 0.88, 0.018, axis="X", major_seg=28, minor_seg=6, arc_start=-40, arc_end=40) # Светлый кант по внешней кромке.

for mb in (hull, hull_d, hull_l, steel, trim, chassis, accent, hazard, glass, head, tail, rubber): mb.finish()

# ================= 11. 4 ВНЕДОРОЖНЫХ КОЛЕСА (WHEEL_FL/FR/RL/RR, колея |x|=2.12) =================
wheel_defs = [("Wheel_FL", -1.0, AXLE_F), ("Wheel_FR", 1.0, AXLE_F), ("Wheel_RL", -1.0, AXLE_R), ("Wheel_RR", 1.0, AXLE_R)]
for wname, side, wz in wheel_defs:
    wroot = new_empty(wname, (side * WHEEL_X, 0.72, wz), root)
    wr = MB(wname + "_Tire", "RoverRubber", wroot); wd = MB(wname + "_Tread", "RoverChassisDark", wroot); wm = MB(wname + "_Rim", "RoverSteel", wroot)
    wy = MB(wname + "_Hub", "RoverHazard", wroot); wc = MB(wname + "_Accent", "RoverAccent", wroot); wb = MB(wname + "_Brake", "RoverChassisDark", wroot); wbolt = MB(wname + "_Bolts", "RoverBolt", wroot)
    # Покрышка: цельный сглаженный профиль вращения (плавный боковой корд, округлые плечи, широкая посадка) — без «дыр» и кубов.
    tire_profile = [(0.445, -0.24), (0.52, -0.30), (0.62, -0.335), (0.71, -0.33), (0.765, -0.285), (0.79, -0.20), (0.795, -0.08), (0.795, 0.08), (0.79, 0.20), (0.765, 0.285), (0.71, 0.33), (0.62, 0.335), (0.52, 0.30), (0.445, 0.24)]
    wr.lathe((0, 0, 0), tire_profile, axis="X", seg=44) # Покрышка (тело вращения вокруг X).
    for sx in (-0.30, 0.30): wr.torus((sx, 0, 0), 0.665, 0.035, axis="X", major_seg=40, minor_seg=8) # Объёмные рёбра боковины/корда.
    for sx in (-0.225, 0.225): wr.torus((sx, 0, 0), 0.53, 0.022, axis="X", major_seg=34, minor_seg=7) # Внутренние кольца боковины.
    # Рельефный протектор: два ряда плавных округлых ламелей-«шашек» со сдвигом + продольные рёбра (без квадратных зубьев).
    for row, xoff in enumerate((-0.105, 0.105)):
        ns = 28
        for k in range(ns):
            a = (k + (0.5 if row else 0.0)) * 2.0 * math.pi / ns; ca = math.cos(a); sa = math.sin(a)
            # Округлая шашка, слегка развёрнутая по касательной к окружности (chevron-подобная).
            wd.blob((xoff, ca * 0.782, sa * 0.782), (0.165, 0.060, 0.120), 3.0, 10, 6, rot=(math.degrees(a) + (12 if row else -12), 0, 0))
    for sxm in (-0.035, 0.035): wd.torus((sxm, 0, 0), 0.79, 0.018, axis="X", major_seg=40, minor_seg=6) # Центральные кольцевые рёбра протектора.
    # Штампованный ретро-диск: глубокий обод, тарелка, 5 широких скруглённых спиц, вентиляционные окна, ступица и болты.
    wm.lathe((0, 0, 0), [(0.445, -0.25), (0.47, -0.27), (0.49, -0.22), (0.49, 0.22), (0.47, 0.27), (0.445, 0.25), (0.40, 0.22), (0.40, -0.22)], axis="X", seg=34) # Обод.
    wm.lathe((0, 0, 0), [(0.0, -0.265), (0.14, -0.255), (0.28, -0.21), (0.39, -0.14), (0.40, -0.06), (0.40, 0.0)], axis="X", seg=30) # Выпуклая тарелка (снаружи +X? симметрично — см. ниже).
    wm.lathe((0, 0, 0), [(0.0, 0.265), (0.14, 0.255), (0.28, 0.21), (0.39, 0.14), (0.40, 0.06), (0.40, 0.0)], axis="X", seg=30)
    wm.torus((side * 0.26, 0, 0), 0.385, 0.030, axis="X", major_seg=34, minor_seg=8) # Наружный рант диска (сторона колеса).
    for k in range(5): # Широкие скруглённые спицы-лучи.
        a = k * 2.0 * math.pi / 5.0 + 0.3; ca = math.cos(a); sa = math.sin(a)
        wm.capsule((side * 0.25, ca * 0.11, sa * 0.11), (side * 0.24, ca * 0.375, sa * 0.375), 0.045, 10)
    for k in range(5): # Тёмные вентиляционные окна между спицами.
        a = (k + 0.5) * 2.0 * math.pi / 5.0 + 0.3; ca = math.cos(a); sa = math.sin(a)
        wb.blob((side * 0.265, ca * 0.255, sa * 0.255), (0.04, 0.095, 0.075), 3.4, 12, 6, rot=(math.degrees(a) + 90, 0, 0))
    wy.cyl((side * 0.29, 0, 0), 0.125, 0.10, axis="X", seg=24); wy.sphere((side * 0.345, 0, 0), 0.10, 18, 8, (0.45, 1.0, 1.0)) # Ступица с центральным колпаком.
    for k in range(6):
        a = k * math.pi / 3.0; wbolt.sphere((side * 0.335, math.cos(a) * 0.085, math.sin(a) * 0.085), 0.020, 10, 6, (0.6, 1.0, 1.0)) # Гайки/болты.
    wc.torus((side * 0.345, 0, 0), 0.235, 0.014, axis="X", major_seg=32, minor_seg=6) # Тонкое янтарное ретро-кольцо диска.
    wc.torus((side * 0.315, 0, 0), 0.135, 0.022, axis="X", major_seg=24, minor_seg=6) # Янтарное кольцо ступицы.
    # Тормозной диск и суппорт (видны за спицами).
    wb.cyl((side * 0.10, 0, 0), 0.285, 0.035, axis="X", seg=28) # Дисковый тормоз.
    wb.blob((side * 0.10, 0.25, 0.11), (0.11, 0.17, 0.09), 3.4, 14, 8, rot=(0, 0, -30)) # Суппорт.
    for mb in (wr, wd, wm, wy, wc, wb, wbolt): mb.finish()

# ================= 12. СКЛАДНАЯ БОКОВАЯ ДВЕРЬ (SideDoor — пивот (1.595, 2.03, 1.0), режется на Upper/Lower в рантайме) =================
door = new_empty("SideDoor", (1.595, 2.03, 1.0), root)
dh = MB("SideDoor_Armor", "RoverArmor", door); dd = MB("SideDoor_Dark", "RoverArmorDark", door); dl = MB("SideDoor_Light", "RoverArmorLight", door)
dg = MB("SideDoor_Glass", "RoverGlass", door); da = MB("SideDoor_Accent", "RoverAccent", door); ds = MB("SideDoor_Steel", "RoverSteel", door); dr = MB("SideDoor_Rubber", "RoverRubber", door)
# Локальные оси: x — наружу +x (накладка поверх борта), y — вверх, z — вдоль борта. Прямые панели с малым скруглением рёбер (bevel 3.5–4 см).
DX = 0.062 # Центр обшивки/стекла двери по X.
# Нижняя панель: world y 0.98…2.03 (local -1.05…0.0), z local ±0.86 (world 0.14…1.86 — перекрывает проём 0.17…1.83).
dh.box((DX, -0.525, 0.0), (0.064, 1.05, 1.72), 0.040, 3)
# Верхняя панель под крышей: local y 0.76…1.13 (world 2.79…3.16).
dh.box((DX, 0.945, 0.0), (0.064, 0.37, 1.72), 0.038, 3)
# Передняя/задняя стойки окна: local y 0.02…0.78, z ±0.80 — обе выше линии разреза 0.01 (стекло не разрезается пополам).
for zz in (-0.80, 0.80): dh.box((DX, 0.40, zz), (0.064, 0.76, 0.12), 0.030, 3)
# Стекло водителя — обычный прямоугольник с малым скруглением рёбер; целиком в верхней створке (local y 0.04…0.76, z ±0.78).
dg.box((DX, 0.40, 0.0), (0.022, 0.72, 1.56), 0.005, 2) # Прямоугольное стекло водителя/пассажира, углы не скругляются.
# Резиновый контур окна (без центральной перекладины): верх, низ и две боковые направляющие — прямые бруски.
dr.box((DX + 0.036, 0.735, 0.0), (0.020, 0.05, 1.62), 0.008, 2)
dr.box((DX + 0.036, 0.035, 0.0), (0.020, 0.06, 1.64), 0.008, 2)
for zz in (-0.795, 0.795): dr.box((DX + 0.036, 0.40, zz), (0.020, 0.76, 0.05), 0.008, 2)
# Тёмный молдинг по линии разреза, резиновые уплотнители кромок нижней панели, светлый кант и янтарная полоса.
dd.box((DX + 0.030, -0.035, 0.0), (0.022, 0.055, 1.70), 0.010, 2)
dd.box((DX - 0.010, -0.525, -0.855), (0.030, 1.02, 0.045), 0.012, 2); dd.box((DX - 0.010, -0.525, 0.855), (0.030, 1.02, 0.045), 0.012, 2)
dl.box((DX + 0.035, -0.505, 0.0), (0.020, 0.026, 1.56), 0.008, 2)
da.box((DX + 0.035, -0.61, 0.0), (0.024, 0.115, 1.60), 0.010, 2)
# Хромированная ручка с тёмным основанием и резиновая кромка внизу двери.
dd.box((DX + 0.036, -0.25, 0.50), (0.034, 0.065, 0.20), 0.015, 2)
ds.blob((DX + 0.050, -0.215, 0.55), (0.045, 0.048, 0.30), 4.4, 16, 8)
for zz in (0.43, 0.68): ds.cyl((DX + 0.050, -0.215, zz), 0.026, 0.05, axis="X", seg=12)
dr.box((DX + 0.032, -1.02, 0.0), (0.026, 0.05, 1.64), 0.010, 2)
for mb in (dh, dd, dl, dg, da, ds, dr): mb.finish()

# ================= 13. 6 КВАДРАТНЫХ БОКОВЫХ БРОНЕШТОРОК (Shutter_0..5 — позиции/ширины окон сохранены) =================
shutter_defs = [("Shutter_0", -1.0, 1.30), ("Shutter_1", -1.0, 2.65), ("Shutter_2", -1.0, 2.60), ("Shutter_3", 1.0, 0.86), ("Shutter_4", 1.0, 1.28), ("Shutter_5", 1.0, 2.60)]
win_z = [2.20, 0.125, -2.60, 2.38, -0.56, -2.60]
FRONT_SHUTTERS = {"Shutter_0", "Shutter_3"} # Шторки водителя и пассажира у стоек A — с диагональной передней кромкой по стойке.
def shutter_front_z(y_local, z_root): # Передняя кромка шторки вдоль задней грани стойки A (+2 см нахлёста).
    return 2.896 - 0.5744 * (2.37 + y_local - 2.5802) + 0.02 - z_root
for i, (sname, side, width) in enumerate(shutter_defs):
    sroot = new_empty(sname, (side * 1.61 + side * 0.062, 2.37, win_z[i]), root)
    sd = MB(sname + "_Armor", "RoverArmorDark", sroot); sl = MB(sname + "_Light", "RoverArmorLight", sroot); sy = MB(sname + "_Hazard", "RoverHazard", sroot); sb = MB(sname + "_Trim", "RoverSteel", sroot); sr = MB(sname + "_Rubber", "RoverRubber", sroot)
    if sname in FRONT_SHUTTERS:
        # Трапециевидная плита: прямая задняя кромка, прямые верх/низ, передняя кромка идёт вдоль наклонной стойки A.
        zr = -width * 0.5 - 0.02; yb, yt = -0.425, 0.425
        pts = [(zr, yb), (shutter_front_z(yb, win_z[i]), yb), (shutter_front_z(yt, win_z[i]), yt), (zr, yt)]
        sd.prism_x(0.0, pts, 0.055, 0.022, 2)
    else:
        sd.box((0, 0, 0), (0.055, 0.85, width + 0.03), 0.022, 2) # Квадратная плита с минимальным скруглением углов (2.2 см).
    for ry in (-0.30, -0.15, 0.0, 0.15, 0.30): sd.box((side * 0.032, ry, 0), (0.028, 0.045, width * 0.88), 0.014, 2) # Прямые горизонтальные рёбра.
    for rz in (-width * 0.38, width * 0.38): sd.box((side * 0.025, 0.0, rz), (0.026, 0.80, 0.05), 0.012, 2) # Боковые рёбра.
    sl.box((side * 0.045, 0.12, 0), (0.022, 0.035, width * 0.74), 0.010, 2) # Светлая накладка.
    sy.box((side * 0.047, 0.0, -width * 0.36), (0.020, 0.66, 0.055), 0.012, 2) # Янтарный маркер.
    sb.box((side * 0.050, -0.29, -width * 0.14), (0.030, 0.04, width * 0.32), 0.012, 2) # Хром-скоба-ручка.
    sr.box((side * 0.048, -0.41, 0), (0.024, 0.03, width * 0.92), 0.010, 2) # Нижний резиновый уплотнитель.
    for mb in (sd, sl, sy, sb, sr): mb.finish()

# ================= 13b. БРОНЕШТОРЫ: ОДНА НА ЛОБОВОЕ СТЕКЛО И ОДНА НА ОКНО ДВЕРИ =================
# Лобовая бронештора — ОДНА цельная квадратная плита в плоскости лобового стекла (закрыта, поверх стекла/уплотнителей).
# Узел FrontArmorShutter в нулевой точке стекла с поворотом WS_ROT; в рантайме биндер встраивает его в существующую логику FrontArmorShutter.
ws_front = new_empty("FrontArmorShutter", (0.0, WS_CY, WS_CZ), root, rot_deg=(WS_ROT, 0.0, 0.0))
fsh = MB("FrontShutter_Armor", "RoverArmorDark", ws_front); fshl = MB("FrontShutter_Light", "RoverArmorLight", ws_front); fshy = MB("FrontShutter_Hazard", "RoverHazard", ws_front); fshs = MB("FrontShutter_Steel", "RoverSteel", ws_front); fshr = MB("FrontShutter_Rubber", "RoverRubber", ws_front)
fsh.box((0.0, 0.0, 0.085), (3.12, 1.48, 0.055), 0.022, 2) # Цельная плита 3.12×1.48 м с минимальным скруглением (2.2 см).
for ry in (-0.50, -0.25, 0.0, 0.25, 0.50): fsh.box((0.0, ry, 0.117), (2.84, 0.050, 0.028), 0.014, 2) # Прямые горизонтальные рёбра.
for sxr in (-1.18, 1.18): fsh.box((sxr, 0.0, 0.116), (0.050, 1.38, 0.026), 0.012, 2) # Боковые рёбра.
fshl.box((0.0, 0.54, 0.132), (2.14, 0.035, 0.022), 0.010, 2) # Светлая накладка.
fshy.box((-1.32, 0.0, 0.128), (0.055, 1.26, 0.020), 0.012, 2) # Янтарный маркер слева.
fshs.box((0.42, -0.54, 0.138), (0.62, 0.040, 0.030), 0.012, 2) # Хромированная ручка-скоба.
fshr.box((0.0, -0.715, 0.132), (2.90, 0.030, 0.024), 0.010, 2) # Нижний резиновый уплотнитель.
for mb in (fsh, fshl, fshy, fshs, fshr): mb.finish()

# Бронештора окна входной двери — квадратная, в стиле боковых шторок; узел DoorArmorShutter (в рантайме встраивается в существующий ArmorWindow двери).
door_sh = new_empty("DoorArmorShutter", (1.695, 2.43, 1.0), root)
dsh = MB("DoorShutter_Armor", "RoverArmorDark", door_sh); dshl = MB("DoorShutter_Light", "RoverArmorLight", door_sh); dshy = MB("DoorShutter_Hazard", "RoverHazard", door_sh); dshs = MB("DoorShutter_Steel", "RoverSteel", door_sh); dshr = MB("DoorShutter_Rubber", "RoverRubber", door_sh)
dsh.box((0.0, 0.0, 0.0), (0.055, 0.86, 1.70), 0.022, 2) # Квадратная плита 0.86×1.70 м.
for ry in (-0.30, -0.15, 0.0, 0.15, 0.30): dsh.box((0.032, ry, 0.0), (0.028, 0.045, 1.496), 0.014, 2)
for rz in (-0.646, 0.646): dsh.box((0.025, 0.0, rz), (0.026, 0.80, 0.05), 0.012, 2)
dshl.box((0.045, 0.12, 0.0), (0.022, 0.035, 1.258), 0.010, 2)
dshy.box((0.047, 0.0, -0.612), (0.020, 0.66, 0.055), 0.012, 2)
dshs.box((0.050, -0.29, -0.238), (0.030, 0.040, 0.544), 0.012, 2)
dshr.box((0.048, -0.41, 0.0), (0.024, 0.030, 1.564), 0.010, 2)
for mb in (dsh, dshl, dshy, dshs, dshr): mb.finish()

# ================= 14. 3 СЕКЦИИ ТЕЛЕСКОПИЧЕСКОГО ТРАПА (Step1..3 — позиции прежние, рифлёные ступени) =================
step_defs = [("Step1", 1.71 + 0.34, 0.68 - 0.0225, 1.26), ("Step2", 1.71 + 0.68, 0.41 - 0.0225, 1.22), ("Step3", 1.71 + 1.02, 0.14 - 0.0225, 1.18)]
for sname, sx, sy0, wz in step_defs:
    stroot = new_empty(sname, (sx, sy0, 1.0), root)
    sa = MB(sname + "_Plate", "RoverSteel", stroot); sg = MB(sname + "_Grip", "RoverRubber", stroot); sh = MB(sname + "_Nose", "RoverHazard", stroot); sd = MB(sname + "_Frame", "RoverChassisDark", stroot)
    sa.blob((0, 0, 0), (0.32, 0.050, wz), 4.6, 24, 8) # Округлённая стальная ступень.
    for i in range(-3, 4): sg.blob((i * 0.040, 0.032, 0), (0.026, 0.018, wz * 0.82), 4.0, 14, 6) # Рифлёные резиновые полосы.
    sh.blob((0.135, 0.030, 0), (0.055, 0.022, wz * 0.96), 4.2, 16, 6) # Янтарная носовая кромка.
    for sz in (-wz * 0.5 + 0.016, wz * 0.5 - 0.016):
        sd.blob((0, -0.004, sz), (0.32, 0.068, 0.034), 4.2, 16, 6) # Боковые балки.
        sa.cyl((0, 0.0, sz), 0.020, 0.05, axis="Y", seg=10)
    for i in (-1, 0, 1): sd.blob((i * 0.10, -0.032, 0), (0.024, 0.024, wz * 0.90), 4.0, 12, 6) # Продольные рёбра снизу.
    for mb in (sa, sg, sh, sd): mb.finish()

# ================= 15. СТАТИЧЕСКИЕ УЗЛЫ ПОДВЕСКИ (только пустые узлы-контракты) =================
# В рантайме LunarRoverExteriorBinder отключает эти узлы, а видимую подвеску строит VanRig (динамические рычаги/пружины).
# Геометрию в FBX не кладём, чтобы статические копии не торчали наружу из арок и не выглядели как «дырки»/штырьки.
for tag in ("FL", "FR", "RL", "RR"):
    new_empty("Suspension_" + tag, (0, 0, 0), root)

# ================= ЭКСПОРТ =================
# Сглаживание: все полигоны smooth + Weighted Normal (применяется при экспорте use_mesh_modifiers=True).
for ob in list(scene.objects):
    if ob.type == "MESH":
        for p in ob.data.polygons: p.use_smooth = True
        if not any(m.type == "WEIGHTED_NORMAL" for m in ob.modifiers):
            try:
                mod = ob.modifiers.new("WeightedNormals", "WEIGHTED_NORMAL"); mod.keep_sharp = True; mod.weight = 60
            except Exception: pass
try: bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.dirname(__file__), "LunarRover_Exterior.blend"))
except Exception as e: print("BLEND_SAVE_WARN", e)
bpy.ops.object.select_all(action="SELECT")
bpy.ops.export_scene.fbx(
    filepath=OUT, use_selection=False, object_types={"MESH", "EMPTY"}, apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z", axis_up="Y", bake_space_transform=False, use_mesh_modifiers=True, mesh_smooth_type="FACE", add_leaf_bones=False, path_mode="AUTO", embed_textures=False)
meshes = [o for o in scene.objects if o.type == "MESH"]; tris = 0
for o in meshes: o.data.calc_loop_triangles(); tris += len(o.data.loop_triangles)
print("LUNAR_ROVER_FBX_OK", OUT, "meshes=", len(meshes), "tris=", tris)
