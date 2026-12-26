# -*- coding: utf-8 -*-
# Генератор детализированной внешней 3D-модели тяжёлого лунного броневика Lunar Board (v0.37).
# Запуск: blender --background --python generate_lunar_rover.py
# Модель строится в локальных осях Unity (X вправо, Y вверх, Z вперёд) и экспортируется в FBX для Unity.
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix, Euler

OUT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Vehicle", "LunarRover_Exterior.fbx"))
os.makedirs(os.path.dirname(OUT), exist_ok=True)

# ---------- Очистка сцены ----------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.scale_length = 1.0

# U(x,y,z) -> Blender (-x, y, z): после экспорта FBX (-Z forward / Y up) и импорта Unity получаем ровно Unity-оси (X вправо, Y вверх, Z вперёд).
def B(p):
    return Vector((-float(p[0]), float(p[1]), float(p[2])))

C = Matrix(((-1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0)))  # U -> B
CINV = C.inverted()

# ---------- Материалы ----------
def make_mat(name, color, metallic=0.0, roughness=0.6, emission=None, alpha=1.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        if alpha < 1.0:
            bsdf.inputs["Alpha"].default_value = alpha
            try: m.blend_method = "BLEND"
            except Exception: pass
        if emission is not None:
            for nm in ("Emission Color", "Emission"):
                if nm in bsdf.inputs:
                    try: bsdf.inputs[nm].default_value = (emission[0], emission[1], emission[2], 1.0)
                    except Exception: pass
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = 1.0
    m.diffuse_color = (color[0], color[1], color[2], alpha)
    return m

MAT = {
    "RoverArmor": make_mat("RoverArmor", (0.42, 0.48, 0.52), 0.28, 0.66),
    "RoverArmorDark": make_mat("RoverArmorDark", (0.12, 0.15, 0.18), 0.38, 0.58),
    "RoverArmorLight": make_mat("RoverArmorLight", (0.62, 0.67, 0.70), 0.30, 0.52),
    "RoverSteel": make_mat("RoverSteel", (0.52, 0.56, 0.60), 0.85, 0.32),
    "RoverBolt": make_mat("RoverBolt", (0.68, 0.71, 0.74), 0.88, 0.28),
    "RoverChassisDark": make_mat("RoverChassisDark", (0.06, 0.07, 0.085), 0.55, 0.55),
    "RoverRubber": make_mat("RoverRubber", (0.030, 0.034, 0.040), 0.0, 0.94),
    "RoverGlass": make_mat("RoverGlass", (0.30, 0.52, 0.70), 0.0, 0.08, alpha=0.28),
    "RoverHeadlight": make_mat("RoverHeadlight", (1.0, 0.92, 0.78), 0.0, 0.2, emission=(1.8, 1.3, 0.8)),
    "RoverAccent": make_mat("RoverAccent", (0.08, 0.58, 0.74), 0.2, 0.4, emission=(0.06, 0.35, 0.5)),
    "RoverHazard": make_mat("RoverHazard", (0.96, 0.72, 0.16), 0.1, 0.36, emission=(0.28, 0.18, 0.03)),
    "RoverTail": make_mat("RoverTail", (0.85, 0.10, 0.08), 0.0, 0.3, emission=(0.9, 0.05, 0.03)),
}

# ---------- Построители геометрии ----------
class MB:
    """Аккумулятор геометрии одного дочернего объекта (один материал)."""
    def __init__(self, name, mat_name, parent, loc_u=(0.0, 0.0, 0.0)):
        self.name = name; self.mat = mat_name; self.parent = parent; self.loc_u = loc_u
        self.verts = []; self.faces = []
    def _append(self, bverts, faces):
        base = len(self.verts)
        self.verts.extend([(v.x, v.y, v.z) for v in bverts])
        self.faces.extend([tuple(base + i for i in f) for f in faces])
    def box(self, c, size, bevel=0.0, seg=2, rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new(); bmesh.ops.create_cube(tb, size=1.0)
        for v in tb.verts: v.co.x *= size[0]; v.co.y *= size[1]; v.co.z *= size[2]
        if bevel > 0.0:
            tb.edges.ensure_lookup_table(); tb.edges.index_update()
            bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(bevel), segments=int(seg), affect="EDGES", clamp_overlap=True)
        tb.verts.ensure_lookup_table(); tb.verts.index_update()
        idx = {v: i for i, v in enumerate(tb.verts)}
        RU = Euler((math.radians(rot[0]), math.radians(rot[1]), math.radians(rot[2])), "XYZ").to_matrix()
        RB = C @ RU @ CINV
        cB = B(c)
        vv = [RB @ v.co + cB for v in tb.verts]
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]
        tb.free(); self._append(vv, ff)
    def cyl(self, c, radius, length, axis="Y", seg=16, cap=True, rot=None, radius2=None):
        tb = bmesh.new()
        r2 = radius if radius2 is None else radius2
        bmesh.ops.create_cone(tb, cap_ends=bool(cap), cap_tris=False, segments=int(seg), radius1=float(radius), radius2=float(r2), depth=float(length))
        tb.verts.ensure_lookup_table(); tb.verts.index_update()
        idx = {v: i for i, v in enumerate(tb.verts)}
        # Blender: конус вдоль Z (это Unity Y)
        axisB = {"X": Matrix.Rotation(math.radians(90.0), 3, "Y"), "Y": Matrix.Rotation(math.radians(-90.0), 3, "X"), "Z": None}[axis]
        vv = []
        for v in tb.verts:
            p = v.co
            if axisB is not None: p = axisB @ p
            vv.append(p + B(c))
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]
        tb.free(); self._append(vv, ff)
    def sphere(self, c, radius, seg=12, rings=8):
        tb = bmesh.new(); bmesh.ops.create_uvsphere(tb, u_segments=int(seg), v_segments=int(rings), radius=float(radius))
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        vv = [v.co + B(c) for v in tb.verts]; ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]
        tb.free(); self._append(vv, ff)
    def torus(self, c, major_r, minor_r, axis="X", major_seg=28, minor_seg=8, scale=(1.0, 1.0, 1.0)):
        verts = []; faces = []
        for i in range(major_seg):
            a = 2.0 * math.pi * i / major_seg
            for j in range(minor_seg):
                b = 2.0 * math.pi * j / minor_seg
                rad = major_r + minor_r * math.cos(b)
                if axis == "X": p = (minor_r * math.sin(b) * scale[0], rad * math.cos(a) * scale[1], rad * math.sin(a) * scale[2])
                elif axis == "Y": p = (rad * math.cos(a) * scale[0], minor_r * math.sin(b) * scale[1], rad * math.sin(a) * scale[2])
                else: p = (rad * math.cos(a) * scale[0], rad * math.sin(a) * scale[1], minor_r * math.sin(b) * scale[2])
                verts.append((p[0] + c[0], p[1] + c[1], p[2] + c[2]))
        for i in range(major_seg):
            for j in range(minor_seg):
                a0 = i * minor_seg + j; a1 = i * minor_seg + (j + 1) % minor_seg
                b0 = ((i + 1) % major_seg) * minor_seg + j; b1 = ((i + 1) % major_seg) * minor_seg + (j + 1) % minor_seg
                faces.append((a0, b0, b1, a1))
        self._append([B(v) for v in verts], faces)
    def finish(self):
        if not self.verts: return None
        me = bpy.data.meshes.new(self.name + "_mesh")
        me.from_pydata(self.verts, [], self.faces)
        me.update(); me.materials.append(MAT[self.mat])
        ob = bpy.data.objects.new(self.name, me)
        scene.collection.objects.link(ob)
        ob.location = B(self.loc_u)
        if self.parent is not None: ob.parent = self.parent
        return ob

def new_empty(name, loc_u=(0.0, 0.0, 0.0), parent=None):
    ob = bpy.data.objects.new(name, None); ob.empty_display_size = 0.25
    scene.collection.objects.link(ob); ob.location = B(loc_u)
    if parent is not None: ob.parent = parent
    return ob

def bolt(mb, pos, axis="X", r=0.036, h=0.028):
    mb.cyl(pos, r, h, axis=axis, seg=8)

# ---------- Корень и узлы ----------
root = new_empty("LunarRover_Exterior", (0, 0, 0))
body = new_empty("Body", (0, 0, 0), root)

# ================= КУЗОВ (статичные детали в локальных осях броневика) =================
hull = MB("Hull_Armor", "RoverArmor", body)
hull_d = MB("Hull_ArmorDark", "RoverArmorDark", body)
hull_l = MB("Hull_ArmorLight", "RoverArmorLight", body)
steel = MB("Hull_Steel", "RoverSteel", body)
dark = MB("Hull_ChassisDark", "RoverChassisDark", body)
bolts = MB("Hull_Bolts", "RoverBolt", body)
accent = MB("Hull_Accent", "RoverAccent", body)
hazard = MB("Hull_Hazard", "RoverHazard", body)
glass = MB("Hull_Glass", "RoverGlass", body)
head = MB("Hull_Headlights", "RoverHeadlight", body)
tail = MB("Hull_TailLights", "RoverTail", body)

# --- Несущий корпус: пол, крыша, борта ниже окон (дверной проём z 0.17..1.83 свободен) ---
hull_d.box((0, 0.885, -0.35), (3.02, 0.11, 7.46), 0.03)
hull.box((0, 3.31, -0.25), (3.22, 0.12, 7.70), 0.04, 3)
hull_d.box((0, 3.385, -0.25), (3.06, 0.04, 7.40), 0.02, 2)
hull.box((-1.585, 1.40, -0.25), (0.09, 0.90, 7.60), 0.025)
hull.box((1.585, 1.40, 2.69), (0.09, 0.90, 1.72), 0.025)
hull.box((1.585, 1.40, -1.94), (0.09, 0.90, 4.22), 0.025)
# Нижняя броня, акцентные полосы и светлые жилки по бортам (как в исходной компоновке)
hull_d.box((-1.635, 1.10, -0.25), (0.035, 0.28, 7.50), 0.012)
hull_d.box((1.635, 1.10, 2.69), (0.035, 0.28, 1.72), 0.012)
hull_d.box((1.635, 1.10, -1.94), (0.035, 0.28, 4.22), 0.012)
accent.box((-1.647, 1.36, -0.25), (0.022, 0.075, 7.42), 0.008)
accent.box((1.647, 1.36, 2.69), (0.022, 0.075, 1.72), 0.008)
accent.box((1.647, 1.36, -1.94), (0.022, 0.075, 4.22), 0.008)
hull_l.box((-1.655, 1.46, -0.25), (0.015, 0.028, 7.30), 0.006)
hull_l.box((1.655, 1.46, 2.69), (0.015, 0.028, 1.72), 0.006)
hull_l.box((1.655, 1.46, -1.94), (0.015, 0.028, 4.22), 0.006)
# Подоконные и надоконные бронепояса (окна y 1.98..2.76 остаются открытыми под ArmorWindow)
for side in (-1.0, 1.0):
    if side < 0:
        hull_l.box((side * 1.58, 1.915, -0.25), (0.10, 0.13, 7.6), 0.028)
        hull_l.box((side * 1.58, 2.90, -0.25), (0.10, 0.28, 7.6), 0.03)
    else:
        hull_l.box((side * 1.58, 1.915, 2.74), (0.10, 0.13, 1.62), 0.028)
        hull_l.box((side * 1.58, 1.915, -1.99), (0.10, 0.13, 4.12), 0.028)
        hull_l.box((side * 1.58, 2.90, 2.74), (0.10, 0.28, 1.62), 0.03)
        hull_l.box((side * 1.58, 2.90, -1.99), (0.10, 0.28, 4.12), 0.03)
    # Балки крыши и стойки каркаса (позиции совпадают с логикой окон/двери)
    hull.box((side * 1.58, 3.12, -0.25), (0.10, 0.16, 7.6), 0.025)
    for z in (3.52, -1.25, -3.97):
        hull_l.box((side * 1.58, 2.52, z), (0.10, 1.36, 0.16 if z != -1.25 else 0.12), 0.025)
    if side < 0: hull_l.box((side * 1.58, 2.52, 1.50), (0.10, 1.36, 0.12), 0.025)
    else:
        hull_l.box((side * 1.58, 2.52, 1.88), (0.10, 1.36, 0.10), 0.022)
        hull_l.box((side * 1.58, 2.52, 0.12), (0.10, 1.36, 0.10), 0.022)
# Рельефные бронелисты со швами/болтами на нижних бортах и корме
panel_z = [-3.30, -1.10, 1.10, 3.05]
for pz in panel_z:
    if pz > 0.05 and pz < 3.05:
        hull_d.box((1.662, 1.62, pz), (0.028, 0.42, 1.28), 0.012)
    else:
        hull_d.box((-1.662, 1.62, pz), (0.028, 0.42, 1.28), 0.012)
for side in (-1.0, 1.0):
    for z in (-3.72, -2.20, -0.68, 0.08, 1.86, 3.30):
        hull_d.box((side * 1.648, 1.40, z), (0.028, 0.82, 0.035), 0.008)
    for z in (-3.60, -2.10, -0.60, 0.95, 1.80, 3.75):
        if side > 0 and 0.10 < z < 1.90: continue
        for y in (1.06, 1.48, 1.78):
            bolt(bolts, (side * 1.672, y, z), "X", 0.032, 0.022)
# --- Корма: бронеплиты, дверь-плита, жалюзи, фонари, буфер и сцепка ---
hull_l.box((0, 2.54, -4.02), (3.16, 1.36, 0.10), 0.035)
hull_d.box((0, 1.36, -4.02), (3.16, 1.00, 0.10), 0.035)
hull.box((0, 1.93, -4.085), (1.92, 1.98, 0.075), 0.04)
steel.box((0, 2.94, -4.125), (2.04, 0.07, 0.07), 0.015)
steel.box((0, 0.92, -4.125), (2.04, 0.07, 0.07), 0.015)
steel.box((-0.98, 1.93, -4.125), (0.07, 2.02, 0.07), 0.015)
steel.box((0.98, 1.93, -4.125), (0.07, 2.02, 0.07), 0.015)
for k in range(2):
    hull_d.box((-1.05, 1.30 + k * 1.15, -4.14), (0.13, 0.30, 0.09), 0.025)
for k in range(4):
    for sx in (-0.85, 0.85):
        bolt(bolts, (sx, 1.12 + k * 0.55, -4.14), "Z", 0.038, 0.03)
glass.box((0, 2.62, -4.135), (1.42, 0.16, 0.025), 0.01)
hull_d.box((0, 2.725, -4.145), (1.54, 0.055, 0.075), 0.015)
hull_d.box((0, 2.515, -4.145), (1.54, 0.055, 0.075), 0.015)
for k in range(5):
    dark.box((0, 1.22 + k * 0.095, -4.15), (1.48, 0.045, 0.055), 0.012, rot=(22, 0, 0))
hazard.box((-1.23, 1.20, -4.09), (0.30, 0.11, 0.025), 0.01)
hazard.box((1.23, 1.20, -4.09), (0.30, 0.11, 0.025), 0.01)
tail.box((-1.43, 1.62, -4.10), (0.12, 0.56, 0.05), 0.02)
tail.box((1.43, 1.62, -4.10), (0.12, 0.56, 0.05), 0.02)
hull_d.box((-1.43, 1.62, -4.135), (0.035, 0.64, 0.035), 0.01)
hull_d.box((1.43, 1.62, -4.135), (0.035, 0.64, 0.035), 0.01)
hazard.box((-1.43, 2.02, -4.09), (0.12, 0.07, 0.035), 0.01)
hazard.box((1.43, 2.02, -4.09), (0.12, 0.07, 0.035), 0.01)
hull_d.box((0, 3.03, -4.065), (2.30, 0.22, 0.10), 0.03)
for k in range(3):
    steel.box((0, 2.98 + k * 0.06, -4.135), (2.12, 0.028, 0.04), 0.008)
hull_d.box((0, 0.94, -4.26), (3.30, 0.30, 0.22), 0.05)
hull_l.box((0, 0.74, -4.42), (0.28, 0.22, 0.26), 0.035)
steel.cyl((0, 0.74, -4.50), 0.06, 0.34, axis="X", seg=12)
hazard.box((-1.03, 0.94, -4.385), (0.42, 0.07, 0.025), 0.012)
hazard.box((1.03, 0.94, -4.385), (0.42, 0.07, 0.025), 0.012)
# --- Передняя часть: нос, бампер, лебёдка, решётка, фары, козырёк и лобовое стекло ---
hull_d.box((0, 1.30, 3.94), (3.14, 0.76, 0.88), 0.055, 3)
hull.box((0, 1.82, 3.84), (3.06, 0.44, 0.74), 0.045, 3)
hull_l.box((0, 2.085, 3.86), (3.02, 0.07, 0.72), 0.025, rot=(-9, 0, 0))
hull_d.box((0, 0.92, 4.42), (3.32, 0.34, 0.30), 0.055, 3)
hull_l.box((0, 0.72, 4.40), (3.20, 0.10, 0.34), 0.02, rot=(12, 0, 0))
hazard.box((-1.23, 0.92, 4.585), (0.18, 0.12, 0.08), 0.02)
hazard.box((1.23, 0.92, 4.585), (0.18, 0.12, 0.08), 0.02)
hazard.box((-0.77, 0.80, 4.58), (0.34, 0.07, 0.02), 0.008)
hazard.box((0.77, 0.80, 4.58), (0.34, 0.07, 0.02), 0.008)
# лебёдка: барабан, трос, кронштейны, направляющие
steel.cyl((0, 1.18, 4.48), 0.13, 0.80, axis="X", seg=18)
dark.cyl((0, 1.18, 4.48), 0.10, 0.84, axis="X", seg=16)
for sx in (-0.44, 0.44):
    hull_d.box((sx, 1.18, 4.48), (0.08, 0.30, 0.26), 0.03)
    steel.cyl((sx * 1.18, 1.18, 4.48), 0.045, 0.08, axis="X", seg=10)
hull_d.box((0, 1.56, 4.52), (1.12, 0.06, 0.12), 0.02)
hull_d.box((0, 0.77, 4.52), (1.12, 0.06, 0.12), 0.02)
# решётка радиатора
dark.box((0, 1.74, 4.40), (1.40, 0.36, 0.08), 0.03)
for k in range(4):
    steel.box((0, 1.63 + k * 0.075, 4.445), (1.28, 0.028, 0.04), 0.008)
# фары с бронекольцами и защитными прутами
for side in (-1.0, 1.0):
    sx = side * 1.25
    hull_d.cyl((sx, 1.74, 4.36), 0.19, 0.12, axis="Z", seg=20)
    head.cyl((sx, 1.74, 4.425), 0.16, 0.035, axis="Z", seg=20)
    accent.torus((sx, 1.74, 4.46), 0.185, 0.022, axis="Z", major_seg=24, minor_seg=8)
    dark.box((sx - 0.09, 1.74, 4.487), (0.035, 0.36, 0.035), 0.008)
    dark.box((sx + 0.09, 1.74, 4.487), (0.035, 0.36, 0.035), 0.008)
    dark.box((sx, 1.74, 4.495), (0.38, 0.035, 0.035), 0.008)
    hazard.box((side * 1.44, 2.02, 3.60), (0.14, 0.06, 0.05), 0.012)
# лобовая рама, центральная стойка, козырёк, стёкла, болты
hull_d.box((0, 3.14, 3.53), (3.18, 0.16, 0.16), 0.03)
hull_d.box((0, 2.10, 3.50), (3.08, 0.10, 0.14), 0.03)
hull_d.box((0, 2.62, 3.50), (0.10, 1.02, 0.12), 0.025)
hull_d.box((0, 3.075, 3.62), (2.92, 0.055, 0.20), 0.02, rot=(-12, 0, 0))
glass.box((-0.905, 2.62, 3.52), (1.41, 0.94, 0.022), 0.006)
glass.box((0.905, 2.62, 3.52), (1.41, 0.94, 0.022), 0.006)
for k in range(-3, 4):
    bolt(bolts, (k * 0.42, 2.10, 3.578), "Z", 0.033, 0.028)
# кожух лобовых шторок (в него убираются створки)
hull_d.box((0, 3.355, 3.44), (3.16, 0.45, 0.34), 0.05, 3)
hull_l.box((0, 3.59, 3.42), (3.22, 0.055, 0.38), 0.02)
hazard.box((0, 3.185, 3.275), (2.56, 0.028, 0.016), 0.008)
for k in range(-2, 3):
    bolt(bolts, (k * 0.62, 3.44, 3.265), "Z", 0.036, 0.03)
# --- Крыша: бронепалуба, рёбра, орбитальный блок, сопла, выхлоп, маяк, антенны, рейлинги (без турелей) ---
hull_d.box((0, 3.45, -0.75), (2.46, 0.14, 4.70), 0.04, 3)
for k in range(5):
    hull_l.box((0, 3.46, -2.55 + k * 0.92), (2.60, 0.075, 0.11), 0.02)
hull_l.box((0, 3.63, -2.45), (2.25, 0.42, 1.35), 0.055, 3)
hull_d.box((0, 3.86, -2.45), (2.00, 0.06, 1.10), 0.025)
hazard.box((-1.145, 3.63, -2.45), (0.02, 0.12, 1.20), 0.008)
hazard.box((1.145, 3.63, -2.45), (0.02, 0.12, 1.20), 0.008)
for side in (-1.0, 1.0):
    nx = side * 0.62
    hull_d.cyl((nx, 3.62, -3.32), 0.26, 0.60, axis="Z", seg=20)
    dark.cyl((nx, 3.62, -3.47), 0.19, 0.44, axis="Z", seg=20)
    accent.torus((nx, 3.62, -3.64), 0.20, 0.028, axis="Z", major_seg=24, minor_seg=8)
    shx = side * 1.17
    hull_d.cyl((shx, 3.64, 1.75), 0.12, 0.64, axis="Y", seg=16)
    hull_l.cyl((shx, 3.885, 1.75), 0.155, 0.08, axis="Y", seg=16)
# багажные рейлинги на крыше (продольные направляющие + поперечины + стойки)
for sx in (-0.92, 0.92):
    steel.cyl((sx, 3.72, -0.25), 0.035, 5.30, axis="Z", seg=12)
    for pz in (-2.70, -1.35, 0.0, 1.35, 2.70):
        steel.cyl((sx, 3.55, pz), 0.028, 0.36, axis="Y", seg=10)
for pz in (-2.70, -1.35, 0.0, 1.35, 2.70):
    steel.cyl((0, 3.72, pz), 0.028, 1.88, axis="X", seg=10)
# маяк и антенны
hull_d.cyl((1.07, 3.50, 2.65), 0.12, 0.10, axis="Y", seg=14)
hazard.sphere((1.07, 3.64, 2.65), 0.085)
steel.cyl((-1.17, 3.72, 2.55), 0.018, 0.84, axis="Y", seg=10)
tail.sphere((-1.17, 4.15, 2.55), 0.038)
steel.cyl((-1.30, 3.66, 1.55), 0.014, 0.62, axis="Y", seg=8)
tail.sphere((-1.30, 3.98, 1.55), 0.028)
# зеркала заднего вида (крупные боковые + кронштейны; экраны MirrorScreen остаются отдельными объектами)
for side in (-1.0, 1.0):
    hull_d.box((side * 2.07, 2.62, 3.44), (0.50, 0.32, 0.075), 0.035, 3)
    hull_l.box((side * 2.07, 2.62, 3.395), (0.44, 0.26, 0.012), 0.008)
    hull_d.box((side * 1.81, 2.62, 3.44), (0.52, 0.08, 0.08), 0.025)
    hull_d.box((side * 1.78, 2.42, 3.44), (0.36, 0.055, 0.055), 0.02, rot=(0, 0, side * -24.0))
    bolt(bolts, (side * 2.30, 2.62, 3.44), "X", 0.035, 0.025)
# --- Колёсные арки (расширенные, v0.33): 7 сегментов, болты, верхняя накладка, сварные швы ---
WheelRadius = 0.72; WheelCenterX = 2.12; FenderCenterY = 0.74; FenderArcRadius = 0.94; FenderWidthX = 1.08
for side, wz, tag in ((-1.0, 2.70, "FL"), (1.0, 2.70, "FR"), (-1.0, -2.55, "RL"), (1.0, -2.55, "RR")):
    cx = side * (WheelCenterX + 0.02)
    cy = FenderCenterY; radius = FenderArcRadius
    outer_bolt_x = cx + side * (FenderWidthX * 0.5 - 0.015)
    for k in range(-3, 4):
        deg = k * 25.0; rad = math.radians(deg)
        pos = (cx, cy + math.cos(rad) * radius, wz + math.sin(rad) * radius)
        hull_d.box(pos, (FenderWidthX, 0.085, 0.45), 0.03, 3, rot=(deg, 0, 0))
        for dz in (-0.11, 0.11):
            bolt(bolts, (outer_bolt_x, pos[1], pos[2] + dz), "X", 0.04, 0.026)
    hull_l.box((cx, cy + radius + 0.06, wz), (FenderWidthX - 0.14, 0.035, 1.08), 0.015)
    hazard.box((cx + side * 0.07, cy + radius + 0.083, wz), (0.58, 0.018, 0.16), 0.008)
    steel.box((cx, cy + radius + 0.043, wz - 0.56), (FenderWidthX - 0.22, 0.03, 0.035), 0.008)
    steel.box((cx, cy + radius + 0.043, wz + 0.56), (FenderWidthX - 0.22, 0.03, 0.035), 0.008)
    # внутренний брызговик арки
    hull_d.box((cx - side * 0.32, cy + 0.34, wz), (0.05, 0.62, 0.98), 0.02)

for mb in (hull, hull_d, hull_l, steel, dark, bolts, accent, hazard, glass, head, tail):
    mb.finish()

# ================= 4 ДЕТАЛИЗИРОВАННЫХ КОЛЕСА =================
wheel_defs = [("Wheel_FL", -1.0, 2.70), ("Wheel_FR", 1.0, 2.70), ("Wheel_RL", -1.0, -2.55), ("Wheel_RR", 1.0, -2.55)]
for wname, side, wz in wheel_defs:
    wroot = new_empty(wname, (side * 2.12, 0.72, wz), root)
    wr = MB(wname + "_Tire", "RoverRubber", wroot)
    wd = MB(wname + "_Tread", "RoverChassisDark", wroot)
    wm = MB(wname + "_Rim", "RoverSteel", wroot)
    wb = MB(wname + "_Bolts", "RoverBolt", wroot)
    wy = MB(wname + "_Hub", "RoverHazard", wroot)
    wc = MB(wname + "_Accent", "RoverAccent", wroot)
    # Баллонная шина: основной тор + боковины + внутренний барабан
    wr.torus((0, 0, 0), 0.54, 0.18, axis="X", major_seg=36, minor_seg=12)
    wr.cyl((0, 0, 0), 0.55, 0.44, axis="X", seg=28)
    for sx in (-0.225, 0.225):
        wr.torus((sx, 0, 0), 0.545, 0.062, axis="X", major_seg=32, minor_seg=8)
    # Глубокий рельефный протектор: 24 грунтозацепа в шахматном порядке + боковые грунтозацепы
    for k in range(24):
        a = k * math.pi * 2.0 / 24.0
        xoff = -0.105 if k % 2 == 0 else 0.105
        lp = (xoff, math.cos(a) * (WheelRadius - 0.004), math.sin(a) * (WheelRadius - 0.004))
        wd.box(lp, (0.235, 0.095, 0.155), 0.018, 2, rot=(math.degrees(a), 0, 0))
        # дополнительный боковой зацеп на плече шины
        if k % 2 == 0:
            for sxx in (-0.255, 0.255):
                wd.box((sxx, math.cos(a) * 0.60, math.sin(a) * 0.60), (0.055, 0.11, 0.13), 0.014, 2, rot=(math.degrees(a), 0, 0))
    # Диски с обеих сторон, рёбра жёсткости и ступица
    for sxx in (-0.27, 0.27):
        wm.cyl((sxx, 0, 0), 0.42, 0.07, axis="X", seg=24)
        wm.torus((sxx + (0.02 if sxx > 0 else -0.02), 0, 0), 0.36, 0.028, axis="X", major_seg=24, minor_seg=6)
        for k in range(6):
            a = k * math.pi * 2.0 / 6.0
            wm.box((sxx + (0.04 if sxx > 0 else -0.04), math.cos(a) * 0.22, math.sin(a) * 0.22), (0.035, 0.10, 0.07), 0.012, 2, rot=(math.degrees(a), 0, 0))
    wy.cyl((0, 0, 0), 0.17, 0.72, axis="X", seg=20)
    for k in range(6):
        a = k * math.pi * 2.0 / 6.0
        bolt(wb, (side * 0.31, math.cos(a) * 0.255, math.sin(a) * 0.255), "X", 0.034, 0.03)
        bolt(wb, (-side * 0.31, math.cos(a) * 0.255, math.sin(a) * 0.255), "X", 0.034, 0.03)
    for sxx in (-0.312, 0.312):
        wc.torus((sxx, 0, 0), 0.385, 0.024, axis="X", major_seg=32, minor_seg=8)
    for mb in (wr, wd, wm, wb, wy, wc): mb.finish()

# ================= ЕДИНСТВЕННАЯ БОКОВАЯ ДВЕРЬ (pivot в центре проёма) =================
door = new_empty("SideDoor", (1.595, 2.03, 1.0), root)
dh = MB("SideDoor_Armor", "RoverArmor", door)
dd = MB("SideDoor_Dark", "RoverArmorDark", door)
dl = MB("SideDoor_Light", "RoverArmorLight", door)
dg = MB("SideDoor_Glass", "RoverGlass", door)
da = MB("SideDoor_Accent", "RoverAccent", door)
dy = MB("SideDoor_Hazard", "RoverHazard", door)
db = MB("SideDoor_Bolts", "RoverBolt", door)
# нижняя бронеплита, верх, каркас окна
dh.box((0, -0.72, 0), (0.085, 0.60, 1.66), 0.03, 3)
dh.box((0, 0.93, 0), (0.085, 0.24, 1.66), 0.028, 3)
for sz in (-0.80, 0.80):
    dh.box((0, 0.12, sz), (0.085, 1.18, 0.075), 0.02, 2)
dd.box((0.052, -0.84, 0), (0.028, 0.26, 1.64), 0.012)
ah = dd.box((0.056, 0.55, 0), (0.03, 0.06, 1.62), 0.01)
dd.box((0.056, -0.40, 0), (0.03, 0.06, 1.62), 0.01)
da.box((0.060, -0.69, 0), (0.022, 0.075, 1.60), 0.008)
dl.box((0.060, -0.58, 0), (0.016, 0.028, 1.50), 0.006)
da.box((0.060, 0.86, 0), (0.022, 0.05, 1.58), 0.008)
dg.box((0.022, 0.10, 0), (0.028, 0.88, 1.42), 0.006)
da.box((0.055, -0.37, 0), (0.018, 0.02, 1.36), 0.006)
dy.box((0.075, -0.22, -0.58), (0.05, 0.075, 0.30), 0.018, 3)
dy.box((0.068, -0.56, 0.64), (0.03, 0.10, 0.18), 0.01)
dd.box((0.072, -0.15, 0.66), (0.045, 0.22, 0.08), 0.018)
for k in range(6):
    for y in (-0.95, -0.60, 0.90):
        bolt(db, (0.06, y, -0.72 + k * 0.288), "X", 0.026, 0.02)
for mb in (dh, dd, dl, dg, da, dy, db): mb.finish()

# ================= 6 БОКОВЫХ БРОНЕШТОРОК =================
shutter_defs = [("Shutter_0", -1.0, 1.88), ("Shutter_1", -1.0, 2.63), ("Shutter_2", -1.0, 2.58), ("Shutter_3", 1.0, 1.51), ("Shutter_4", 1.0, 1.26), ("Shutter_5", 1.0, 2.58)]
win_z = [2.50, 0.125, -2.60, 2.685, -0.56, -2.60]
for i, (sname, side, width) in enumerate(shutter_defs):
    sroot = new_empty(sname, (side * 1.61 + side * 0.062, 2.37, win_z[i]), root)
    sd = MB(sname + "_Armor", "RoverArmorDark", sroot)
    sl = MB(sname + "_Light", "RoverArmorLight", sroot)
    sy = MB(sname + "_Hazard", "RoverHazard", sroot)
    sb = MB(sname + "_Bolts", "RoverBolt", sroot)
    sd.box((0, 0, 0), (0.05, 0.86, width + 0.02), 0.02, 3)
    sd.box((side * 0.034, 0.25, 0), (0.024, 0.06, width * 0.92), 0.01)
    sd.box((side * 0.034, -0.25, 0), (0.024, 0.06, width * 0.92), 0.01)
    sd.box((side * 0.036, 0, 0), (0.028, 0.80, 0.07), 0.01)
    sd.box((side * 0.036, 0, width * 0.20), (0.024, 0.76, 0.05), 0.008, rot=(0, 0, 0))
    sd.box((side * 0.036, 0, -width * 0.20), (0.024, 0.76, 0.05), 0.008)
    sy.box((side * 0.036, 0, -width * 0.31), (0.02, 0.72, 0.07), 0.008)
    sy.box((side * 0.036, 0, width * 0.31), (0.02, 0.72, 0.07), 0.008)
    sy.box((side * 0.05, -0.29, width * 0.37), (0.045, 0.14, 0.12), 0.02, 3)
    sl.box((side * 0.052, -0.36, -width * 0.10), (0.04, 0.05, 0.34), 0.014)
    for k in range(4):
        by = 0.35 if k < 2 else -0.35; bz = -width * 0.41 if k % 2 == 0 else width * 0.41
        bolt(sb, (side * 0.045, by, bz), "X", 0.038, 0.03)
    for mb in (sd, sl, sy, sb): mb.finish()

# ================= 3 СЕКЦИИ ТЕЛЕСКОПИЧЕСКОЙ ЛЕСТНИЦЫ =================
step_defs = [("Step1", 1.71 + 0.34, 0.68 - 0.0225, 1.26), ("Step2", 1.71 + 0.68, 0.41 - 0.0225, 1.22), ("Step3", 1.71 + 1.02, 0.14 - 0.0225, 1.18)]
for sname, sx, sy0, wz in step_defs:
    stroot = new_empty(sname, (sx, sy0, 1.0), root)
    sa = MB(sname + "_Plate", "RoverSteel", stroot)
    sg = MB(sname + "_Grip", "RoverRubber", stroot)
    sh = MB(sname + "_Nose", "RoverHazard", stroot)
    sd = MB(sname + "_Frame", "RoverChassisDark", stroot)
    sa.box((0, 0, 0), (0.32, 0.045, wz), 0.012, 2)
    for i in (-2, -1, 0, 1, 2):
        sg.box((i * 0.058, 0.029, 0), (0.028, 0.012, wz * 0.84), 0.004)
    sh.box((0.135, 0.030, 0), (0.05, 0.016, wz), 0.005)
    for sz in (-wz * 0.5 + 0.016, wz * 0.5 - 0.016):
        sd.box((0, 0.0, sz), (0.32, 0.062, 0.032), 0.01)
    for i in (-1, 0, 1):
        sd.box((i * 0.10, -0.032, 0), (0.022, 0.022, wz * 0.90), 0.006)
    for mb in (sa, sg, sh, sd): mb.finish()

# ================= ЭЛЕМЕНТЫ ОТКРЫТОЙ ПОДВЕСКИ (статические детали для FBX; в рантайме работают родные динамические рычаги) =================
for tag, side, wz in (("FL", -1.0, 2.70), ("FR", 1.0, 2.70), ("RL", -1.0, -2.55), ("RR", 1.0, -2.55)):
    sroot = new_empty("Suspension_" + tag, (0, 0, 0), root)
    sa = MB("Suspension_" + tag + "_Arms", "RoverArmorDark", sroot)
    sy = MB("Suspension_" + tag + "_Shock", "RoverHazard", sroot)
    ss = MB("Suspension_" + tag + "_Steel", "RoverSteel", sroot)
    trail = -1.0 if wz > 0 else 1.0
    hub = (side * 2.12, 0.78, wz)
    arm_pivot = (side * 1.65, 0.88, wz + trail * 0.74)
    lower_pivot = (side * 1.67, 0.60, wz + trail * 0.84)
    upper_shock = (side * 1.65, 1.60, wz + trail * 0.86)
    lower_shock = (side * 1.90, 0.74, wz + trail * 0.55)
    def seg_c(a, b): return ((a[0] + b[0]) * 0.5, (a[1] + b[1]) * 0.5, (a[2] + b[2]) * 0.5)
    def seg_len(a, b): return math.sqrt(sum((a[i] - b[i]) ** 2 for i in range(3)))
    # рычаги (боксы, ориентированные приблизительно вдоль оси X к колесу)
    sa.box(seg_c(arm_pivot, hub), (0.11, 0.10, seg_len(arm_pivot, hub)), 0.02, 2)
    sa.box(seg_c(lower_pivot, (hub[0], hub[1] - 0.18, hub[2])), (0.075, 0.08, seg_len(lower_pivot, (hub[0], hub[1] - 0.18, hub[2]))), 0.018, 2)
    # амортизатор: жёлтый корпус, шток, 3 кольца пружины
    mid = tuple(upper_shock[i] * 0.44 + lower_shock[i] * 0.56 for i in range(3))
    sy.cyl(seg_c(upper_shock, mid), 0.058, seg_len(upper_shock, mid), axis="Y", seg=12)
    ss.cyl(seg_c(mid, lower_shock), 0.028, seg_len(mid, lower_shock), axis="Y", seg=10)
    for k in range(3):
        pos = tuple(upper_shock[i] * (1.0 - (0.18 + k * 0.30) * 0.56) + mid[i] * ((0.18 + k * 0.30) * 0.56) for i in range(3))
        sy.torus(pos, 0.075, 0.022, axis="Y", major_seg=18, minor_seg=6)
    for mb in (sa, sy, ss): mb.finish()

# ---------- Сохранение и экспорт FBX ----------
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.dirname(__file__), "LunarRover_Exterior.blend"))
bpy.ops.object.select_all(action="SELECT")
bpy.ops.export_scene.fbx(
    filepath=OUT,
    use_selection=False,
    object_types={"MESH", "EMPTY"},
    apply_unit_scale=True,
    apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=False,
    use_mesh_modifiers=True,
    mesh_smooth_type="FACE",
    add_leaf_bones=False,
    path_mode="AUTO",
    embed_textures=False,
)
print("LUNAR_ROVER_FBX_OK", OUT)
