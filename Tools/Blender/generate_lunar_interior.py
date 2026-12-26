# -*- coding: utf-8 -*-
# Генератор 6 стилизованных ретро-индустриальных модулей салона Lunar Board (v0.44):
# Workbench, CrystalReactor, DynamoCrank (+ дочерняя рукоятка CrankHandle), CassetteDeck (+ CassetteDoor),
# FuseBox, PilotSeat. Запуск установленным Blender в фоне:
# /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_interior.py
# Геометрия каждого модуля строится в локальных осях существующего корня VanRig (или нового настенного корня),
# чтобы рантайм-биндер LunarInteriorBinder мог заменить старые примитивы без сдвига коллайдеров и логики.
import bpy, bmesh, math, os
from mathutils import Vector, Matrix, Euler

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Vehicle", "Interior"))
os.makedirs(OUT_DIR, exist_ok=True)

def B(p): return Vector((-float(p[0]), float(p[1]), float(p[2])))
C = Matrix(((-1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0)))
CINV = C.inverted()

MAT_SPECS = {
    "InteriorMetalDark": ((0.055, 0.060, 0.065), 0.40, 0.56, None),
    "InteriorMetalMid": ((0.115, 0.135, 0.135), 0.34, 0.56, None),
    "InteriorSteel": ((0.50, 0.52, 0.50), 0.82, 0.36, None),
    "InteriorPlasticBeige": ((0.42, 0.39, 0.28), 0.06, 0.70, None),
    "InteriorPlasticOlive": ((0.24, 0.28, 0.19), 0.05, 0.74, None),
    "InteriorRubber": ((0.022, 0.025, 0.027), 0.0, 0.92, None),
    "InteriorCopper": ((0.74, 0.34, 0.12), 0.85, 0.30, None),
    "InteriorGlass": ((0.35, 0.56, 0.62), 0.0, 0.10, None),
    "InteriorScreenWarm": ((0.95, 0.55, 0.20), 0.0, 0.32, (2.0, 0.95, 0.28)),
    "InteriorAmberGlow": ((1.0, 0.66, 0.22), 0.0, 0.30, (1.8, 0.85, 0.22)),
    "InteriorAmberDim": ((0.78, 0.38, 0.10), 0.05, 0.42, (0.65, 0.25, 0.05)),
    "InteriorHazardYellow": ((0.95, 0.70, 0.16), 0.12, 0.38, (0.18, 0.10, 0.02)),
    "InteriorSeatVinyl": ((0.10, 0.25, 0.26), 0.05, 0.78, None),
    "InteriorSeatRib": ((0.15, 0.34, 0.34), 0.05, 0.72, None),
    "InteriorDialDark": ((0.025, 0.035, 0.040), 0.15, 0.55, None),
    "InteriorRed": ((0.75, 0.10, 0.08), 0.05, 0.35, (0.35, 0.04, 0.02)),
}

def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"; scene.unit_settings.scale_length = 1.0
    mats = {}
    for name, (col, metallic, rough, emission) in MAT_SPECS.items():
        m = bpy.data.materials.new(name); m.use_nodes = True
        bsdf = m.node_tree.nodes.get("Principled BSDF")
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = (col[0], col[1], col[2], 1.0)
            bsdf.inputs["Metallic"].default_value = metallic; bsdf.inputs["Roughness"].default_value = rough
            if name == "InteriorGlass":
                bsdf.inputs["Alpha"].default_value = 0.28; bsdf.inputs["Roughness"].default_value = 0.08
                try: m.blend_method = "BLEND"
                except Exception: pass
            if emission is not None:
                for nm in ("Emission Color", "Emission"):
                    if nm in bsdf.inputs:
                        try: bsdf.inputs[nm].default_value = (emission[0], emission[1], emission[2], 1.0)
                        except Exception: pass
                if "Emission Strength" in bsdf.inputs: bsdf.inputs["Emission Strength"].default_value = 1.0
        m.diffuse_color = (col[0], col[1], col[2], 1.0)
        mats[name] = m
    return scene, mats

class Builder:
    def __init__(self, mats):
        self.mats = mats; self.scene = bpy.context.scene; self.groups = {}; self.root = None
    def mb(self, name, mat):
        key = (name, mat)
        if key not in self.groups: self.groups[key] = MB(name, mat, self.mats[mat], self.scene, self.root)
        return self.groups[key]
    def empty(self, name, parent=None, loc=(0.0, 0.0, 0.0)):
        ob = new_empty(self.scene, name, parent, loc)
        if parent is None and self.root is None: self.root = ob
        return ob
    def finish_all(self):
        for mb in self.groups.values(): mb.finish()

class MB:
    def __init__(self, name, mat_name, mat, scene, parent=None, loc_u=(0.0, 0.0, 0.0)):
        self.name = name; self.mat = mat; self.scene = scene; self.parent = parent; self.loc_u = loc_u; self.verts = []; self.faces = []
    def set_parent(self, parent, loc_u=(0.0, 0.0, 0.0)):
        self.parent = parent; self.loc_u = loc_u
    def _append(self, bverts, faces):
        base = len(self.verts); self.verts.extend([(v.x, v.y, v.z) for v in bverts])
        self.faces.extend([tuple(base + i for i in f) for f in faces])
    def box(self, c, size, bevel=0.0, seg=2, rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new(); bmesh.ops.create_cube(tb, size=1.0)
        for v in tb.verts: v.co.x *= size[0]; v.co.y *= size[1]; v.co.z *= size[2]
        if bevel > 0.0:
            tb.edges.ensure_lookup_table(); tb.edges.index_update()
            bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(bevel), segments=int(seg), affect="EDGES", clamp_overlap=True)
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        RU = Euler((math.radians(rot[0]), math.radians(rot[1]), math.radians(rot[2])), "XYZ").to_matrix()
        RB = C @ RU @ CINV; cB = B(c); vv = [RB @ v.co + cB for v in tb.verts]
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]; tb.free(); self._append(vv, ff)
    def cyl(self, c, radius, length, axis="Y", seg=16, cap=True, radius2=None):
        tb = bmesh.new(); r2 = radius if radius2 is None else radius2
        bmesh.ops.create_cone(tb, cap_ends=bool(cap), cap_tris=False, segments=int(seg), radius1=float(radius), radius2=float(r2), depth=float(length))
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        axisB = {"X": Matrix.Rotation(math.radians(90.0), 3, "Y"), "Y": Matrix.Rotation(math.radians(-90.0), 3, "X"), "Z": None}[axis]
        vv = []
        for v in tb.verts:
            p = v.co
            if axisB is not None: p = axisB @ p
            vv.append(p + B(c))
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]; tb.free(); self._append(vv, ff)
    def sphere(self, c, radius, seg=12, rings=8):
        tb = bmesh.new(); bmesh.ops.create_uvsphere(tb, u_segments=int(seg), v_segments=int(rings), radius=float(radius))
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        vv = [v.co + B(c) for v in tb.verts]; ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]; tb.free(); self._append(vv, ff)
    def torus(self, c, major_r, minor_r, axis="Z", major_seg=24, minor_seg=8, scale=(1.0, 1.0, 1.0)):
        verts = []; faces = []
        for i in range(major_seg):
            a = 2.0 * math.pi * i / major_seg
            for j in range(minor_seg):
                b = 2.0 * math.pi * j / minor_seg; rad = major_r + minor_r * math.cos(b)
                if axis == "X": p = (minor_r * math.sin(b) * scale[0], rad * math.cos(a) * scale[1], rad * math.sin(a) * scale[2])
                elif axis == "Y": p = (rad * math.cos(a) * scale[0], minor_r * math.sin(b) * scale[1], rad * math.sin(a) * scale[2])
                else: p = (rad * math.cos(a) * scale[0], rad * math.sin(a) * scale[1], minor_r * math.sin(b) * scale[2])
                verts.append((p[0] + c[0], p[1] + c[1], p[2] + c[2]))
        for i in range(major_seg):
            ni = (i + 1) % major_seg
            for j in range(minor_seg):
                a0 = i * minor_seg + j; a1 = i * minor_seg + (j + 1) % minor_seg
                b0 = ni * minor_seg + j; b1 = ni * minor_seg + (j + 1) % minor_seg; faces.append((a0, b0, b1, a1))
        self._append([B(v) for v in verts], faces)
    def finish(self):
        if not self.verts: return None
        me = bpy.data.meshes.new(self.name + "_mesh"); me.from_pydata(self.verts, [], self.faces); me.update(); me.materials.append(self.mat)
        ob = bpy.data.objects.new(self.name, me); self.scene.collection.objects.link(ob)
        ob.location = B(self.loc_u)
        if self.parent is not None: ob.parent = self.parent
        return ob

def new_empty(scene, name, parent=None, loc_u=(0.0, 0.0, 0.0)):
    ob = bpy.data.objects.new(name, None); ob.empty_display_size = 0.15; scene.collection.objects.link(ob); ob.location = B(loc_u)
    if parent is not None: ob.parent = parent
    return ob

def export_fbx(filepath):
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(filepath=filepath, use_selection=False, object_types={"MESH", "EMPTY"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
        bake_space_transform=False, use_mesh_modifiers=True, mesh_smooth_type="FACE", add_leaf_bones=False,
        path_mode="AUTO", embed_textures=False)
    print("LUNAR_INTERIOR_FBX_OK", filepath)

def frame_ring(mb, cx, cy, cz, inner_w, inner_h, bar, depth, bevel=0.012, rot=(0, 0, 0)):
    ow = inner_w + bar * 2.0; oh = inner_h + bar * 2.0
    mb.box((cx, cy + inner_h * 0.5 + bar * 0.5, cz), (ow, bar, depth), bevel, 2, rot)
    mb.box((cx, cy - inner_h * 0.5 - bar * 0.5, cz), (ow, bar, depth), bevel, 2, rot)
    mb.box((cx - inner_w * 0.5 - bar * 0.5, cy, cz), (bar, inner_h, depth), bevel, 2, rot)
    mb.box((cx + inner_w * 0.5 + bar * 0.5, cy, cz), (bar, inner_h, depth), bevel, 2, rot)

# =====================================================================================
# 1) WORKBENCH.fbx — верстак/крафт-стол (локальные оси существующего корня Workbench)
# =====================================================================================
def build_workbench():
    scene, mats = reset_scene(); b = Builder(mats)
    root = b.empty("Workbench")
    metal = b.mb("WB_MetalDark", "InteriorMetalDark"); mid = b.mb("WB_MetalMid", "InteriorMetalMid")
    steel = b.mb("WB_Steel", "InteriorSteel"); beige = b.mb("WB_PlasticBeige", "InteriorPlasticBeige")
    olive = b.mb("WB_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("WB_Rubber", "InteriorRubber")
    screen = b.mb("WB_ScreenWarm", "InteriorScreenWarm"); amber = b.mb("WB_AmberGlow", "InteriorAmberGlow")
    haz = b.mb("WB_Hazard", "InteriorHazardYellow"); copper = b.mb("WB_Copper", "InteriorCopper")
    # Ножки и металлическая тумба с ящиками (лицом в салон, local -X).
    for sx in (-1, 1):
        for sz in (-1, 1): metal.box((sx * 0.19, 0.055, sz * 0.54), (0.075, 0.11, 0.075), 0.022, 2)
    metal.box((0.0, 0.44, 0.0), (0.46, 0.64, 1.16), 0.035, 3)
    mid.box((0.0, 0.75, 0.0), (0.49, 0.07, 1.20), 0.020, 2)
    for d in range(3):
        dy = 0.27 + d * 0.21
        beige.box((-0.244, dy, -0.24), (0.032, 0.175, 0.54), 0.022, 2)
        steel.box((-0.272, dy + 0.02, -0.24), (0.030, 0.032, 0.25), 0.012, 2)
        haz.box((-0.263, dy - 0.045, -0.44), (0.014, 0.048, 0.075), 0.008, 2)
    olive.box((-0.238, 0.47, 0.31), (0.024, 0.34, 0.40), 0.015, 2)
    amber.box((-0.248, 0.38, 0.33), (0.104, 0.19, 0.135), 0.022, 2) # Янтарная канистра в нише.
    amber.box((-0.262, 0.67, 0.30), (0.012, 0.018, 0.30), 0.005, 2)
    # Металлическая столешница с жёлто-чёрной сигнальной окантовкой по передней кромке.
    steel.box((0.0, 0.805, 0.0), (0.54, 0.070, 1.24), 0.024, 3)
    metal.box((0.0, 0.760, 0.0), (0.50, 0.028, 1.18), 0.012, 2)
    for i in range(8):
        zz = -0.54 + i * 0.154
        (haz if i % 2 == 0 else rubber).box((-0.276, 0.805, zz), (0.018, 0.052, 0.150), 0.008, 2)
    rubber.box((-0.286, 0.805, 0.0), (0.012, 0.028, 1.20), 0.005, 2)
    metal.box((-0.264, 0.752, 0.30), (0.018, 0.022, 0.34), 0.006, 2) # Тёплый/тёмный акцент под столешницей.
    # Задний щит у стены (local +X) и ретро-терминал с тёплым светящимся экраном.
    mid.box((0.232, 1.00, 0.0), (0.042, 0.38, 1.20), 0.022, 2)
    beige.box((0.190, 1.02, -0.23), (0.115, 0.37, 0.55), 0.040, 3) # Пузатый корпус терминала.
    metal.box((0.138, 1.02, -0.23), (0.035, 0.31, 0.49), 0.024, 3) # Тёмный безель.
    for sy in (-0.135, 0.135):
        steel.box((0.126, 1.02 + sy, -0.23), (0.030, 0.020, 0.455), 0.008, 2) # Хром-рамка (верх/низ) в плоскости YZ.
    for sz in (-0.210, 0.210):
        steel.box((0.126, 1.02, -0.23 + sz), (0.030, 0.270, 0.020), 0.008, 2) # Хром-рамка (бока).
    # Плоскость экрана в плоскости YZ (тонкий бокс по X), тёплый ламповый экран и строки.
    screen.box((0.119, 1.02, -0.23), (0.012, 0.235, 0.385), 0.006, 2)
    amber.box((0.112, 1.115, -0.22), (0.008, 0.016, 0.25), 0.004, 2)
    amber.box((0.112, 1.055, -0.27), (0.008, 0.014, 0.18), 0.004, 2)
    amber.box((0.112, 0.995, -0.20), (0.008, 0.014, 0.25), 0.004, 2)
    amber.box((0.112, 0.935, -0.28), (0.008, 0.014, 0.12), 0.004, 2)
    metal.box((0.190, 0.862, -0.23), (0.085, 0.060, 0.19), 0.018, 2) # Стойка терминала.
    olive.box((0.155, 0.842, -0.23), (0.19, 0.018, 0.30), 0.012, 2) # Клавиатура на столешнице.
    for row in range(3):
        for col in range(6):
            (beige if (row + col) % 3 else haz).box((-0.04 + row * 0.048, 0.862, -0.34 + col * 0.047), (0.032, 0.014, 0.035), 0.006, 2)
    # Инструменты на щите (минималистично): ключ, молоток, отвёртка, кабели.
    steel.box((0.208, 1.03, 0.13), (0.025, 0.25, 0.045), 0.012, 2)
    steel.box((0.208, 1.17, 0.13), (0.030, 0.070, 0.105), 0.015, 2)
    steel.box((0.208, 0.90, 0.13), (0.030, 0.060, 0.090), 0.015, 2)
    beige.box((0.208, 1.00, 0.29), (0.030, 0.30, 0.045), 0.014, 2)
    steel.box((0.200, 1.17, 0.29), (0.060, 0.080, 0.16), 0.020, 2)
    rubber.sphere((0.202, 1.10, 0.43), 0.035, 10, 6)
    steel.box((0.202, 0.97, 0.43), (0.018, 0.17, 0.018), 0.006, 2)
    rubber.box((0.19, 0.93, 0.42), (0.035, 0.10, 0.10), 0.02, 2)
    # Кабель питания терминала вниз к столешнице.
    rubber.box((0.185, 0.885, -0.48), (0.035, 0.12, 0.04), 0.014, 2, rot=(0, 0, 12))
    copper.cyl((0.185, 0.83, -0.47), 0.022, 0.05, axis="Z", seg=10)
    # Тиски на столешнице (слева/спереди): основание, неподвижная и подвижная губки, винт, рукоять.
    metal.box((-0.08, 0.870, 0.40), (0.18, 0.058, 0.20), 0.020, 2)
    metal.box((-0.08, 0.925, 0.475), (0.17, 0.085, 0.055), 0.016, 2)
    metal.box((-0.08, 0.925, 0.335), (0.17, 0.085, 0.055), 0.016, 2)
    steel.cyl((-0.08, 0.925, 0.405), 0.020, 0.20, axis="Z", seg=12)
    steel.cyl((-0.08, 0.925, 0.225), 0.013, 0.24, axis="X", seg=10)
    beige.cyl((0.00, 0.925, 0.225), 0.026, 0.055, axis="X", seg=12)
    # Лампа на шарнире с тёплым плафоном.
    metal.cyl((0.135, 0.855, -0.47), 0.085, 0.035, axis="Y", seg=16)
    steel.cyl((0.135, 0.935, -0.47), 0.018, 0.16, axis="Y", seg=10)
    steel.sphere((0.135, 1.018, -0.47), 0.034, 12, 8)
    steel.box((0.075, 1.075, -0.40), (0.040, 0.040, 0.28), 0.015, 2, rot=(28, 0, -22))
    steel.sphere((0.015, 1.135, -0.27), 0.034, 12, 8)
    beige.cyl((0.000, 1.105, -0.20), 0.060, 0.085, axis="Y", seg=18, radius2=0.115)
    steel.cyl((0.000, 1.060, -0.20), 0.105, 0.030, axis="Y", seg=18)
    amber.cyl((0.000, 1.043, -0.20), 0.082, 0.016, axis="Y", seg=18)
    rubber.box((0.14, 1.05, -0.47), (0.030, 0.10, 0.035), 0.012, 2, rot=(30, 0, 20))
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "Workbench.fbx"))

# =====================================================================================
# 2) CRYSTALREACTOR.fbx — кристальный энергоприёмник (локальные оси CrystalEnergyReceiver, front -Z)
# =====================================================================================
def build_crystal_reactor():
    scene, mats = reset_scene(); b = Builder(mats)
    root = b.empty("CrystalReactor")
    metal = b.mb("CR_MetalDark", "InteriorMetalDark"); mid = b.mb("CR_MetalMid", "InteriorMetalMid")
    steel = b.mb("CR_Steel", "InteriorSteel"); beige = b.mb("CR_PlasticBeige", "InteriorPlasticBeige")
    olive = b.mb("CR_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("CR_Rubber", "InteriorRubber")
    copper = b.mb("CR_Copper", "InteriorCopper"); glass = b.mb("CR_Glass", "InteriorGlass")
    amber = b.mb("CR_AmberGlow", "InteriorAmberGlow"); screen = b.mb("CR_ScreenWarm", "InteriorScreenWarm")
    haz = b.mb("CR_Hazard", "InteriorHazardYellow"); dial = b.mb("CR_DialDark", "InteriorDialDark")
    # Цоколь на полу и массивный корпус генератора.
    metal.box((0.0, 0.075, 0.0), (0.52, 0.15, 0.66), 0.035, 3)
    for sz in (-1, 1):
        for sx in (-1, 1): rubber.box((sx * 0.20, 0.02, sz * 0.24), (0.10, 0.04, 0.10), 0.012, 2)
    metal.box((0.0, 0.52, 0.08), (0.48, 0.72, 0.46), 0.045, 3)
    mid.box((0.0, 0.53, 0.085), (0.36, 0.56, 0.415), 0.030, 3) # Вставная панель.
    olive.box((0.0, 0.30, -0.145), (0.34, 0.22, 0.045), 0.022, 2) # Нижняя оливковая панель.
    haz.box((0.0, 0.39, -0.172), (0.30, 0.022, 0.012), 0.005, 2)
    # Боковые медные катушки (тор-секции на сердечниках).
    for side in (-1.0, 1.0):
        steel.cyl((side * 0.275, 0.58, 0.06), 0.075, 0.26, axis="Y", seg=16)
        for k in range(5):
            copper.torus((side * 0.275, 0.48 + k * 0.050, 0.06), 0.082, 0.020, axis="Y", major_seg=18, minor_seg=8)
        copper.box((side * 0.38, 0.58, 0.06), (0.055, 0.22, 0.12), 0.02, 2) # Выводная шина.
    # Верхний трансформаторный блок и толстые кабели к капсуле.
    metal.box((0.0, 0.845, 0.095), (0.40, 0.12, 0.34), 0.030, 3)
    for sx in (-1, 1):
        copper.torus((sx * 0.105, 0.845, 0.095), 0.085, 0.022, axis="Y", major_seg=16, minor_seg=8)
    rubber.box((-0.17, 0.72, -0.16), (0.045, 0.30, 0.055), 0.016, 2, rot=(18, -18, 0))
    rubber.box((0.17, 0.72, -0.16), (0.045, 0.30, 0.055), 0.016, 2, rot=(18, 18, 0))
    rubber.box((-0.14, 0.22, -0.24), (0.045, 0.24, 0.055), 0.016, 2, rot=(-24, -30, 0))
    rubber.box((0.14, 0.22, -0.24), (0.045, 0.24, 0.055), 0.016, 2, rot=(-24, 30, 0))
    steel.cyl((0.0, 0.845, -0.30), 0.040, 0.10, axis="Y", seg=12)
    # Стеклянная капсула с кристаллом (вокруг существующего CrystalCore в (0,0.52,-0.365)).
    glass.cyl((0.0, 0.55, -0.350), 0.135, 0.55, axis="Y", seg=24) # Прозрачная колба.
    metal.cyl((0.0, 0.855, -0.350), 0.158, 0.070, axis="Y", seg=22) # Верхняя крышка-зажим.
    metal.cyl((0.0, 0.245, -0.350), 0.158, 0.070, axis="Y", seg=22) # Нижняя крышка-зажим.
    steel.torus((0.0, 0.800, -0.350), 0.142, 0.024, axis="Y", major_seg=22, minor_seg=8)
    steel.torus((0.0, 0.300, -0.350), 0.142, 0.024, axis="Y", major_seg=22, minor_seg=8)
    for sz in (-0.125, 0.125):
        steel.box((0.0, 0.55, -0.350 + sz), (0.040, 0.50, 0.030), 0.012, 2) # Вертикальные зажимы-стойки.
        for sy in (0.34, 0.76): steel.box((0.0, sy, -0.350 + sz), (0.075, 0.040, 0.045), 0.012, 2)
    steel.cyl((0.0, 0.90, -0.350), 0.050, 0.055, axis="Y", seg=12)
    # Аналоговый стрелочный манометр (справа сверху на корпусе, лицом в салон -Z).
    metal.cyl((0.185, 0.775, -0.165), 0.078, 0.050, axis="Z", seg=22)
    steel.torus((0.185, 0.775, -0.194), 0.072, 0.008, axis="Z", major_seg=22, minor_seg=6)
    dial.cyl((0.185, 0.775, -0.192), 0.064, 0.010, axis="Z", seg=22)
    for k in range(7):
        ang = math.radians(-120 + k * 40)
        amber.box((0.185 + math.sin(ang) * 0.050, 0.775 + math.cos(ang) * 0.050, -0.199), (0.007, 0.016, 0.006), 0.002, 2, rot=(0, 0, math.degrees(ang)))
    beige.box((0.185 + 0.014, 0.775 + 0.018, -0.203), (0.008, 0.058, 0.006), 0.003, 2, rot=(0, 0, -28)) # Стрелка.
    steel.cyl((0.185, 0.775, -0.206), 0.012, 0.014, axis="Z", seg=10)
    # Тёплый мини-экран состояния и янтарные индикаторы на нижней панели.
    metal.box((0.065, 0.415, -0.160), (0.16, 0.115, 0.035), 0.014, 2)
    screen.box((0.065, 0.415, -0.184), (0.125, 0.080, 0.012), 0.005, 2)
    amber.box((0.035, 0.438, -0.192), (0.055, 0.008, 0.006), 0.002, 2)
    amber.box((0.050, 0.410, -0.192), (0.085, 0.008, 0.006), 0.002, 2)
    for k in range(3):
        amber.sphere((-0.115 + k * 0.040, 0.440, -0.176), 0.014, 10, 6)
    steel.cyl((-0.135, 0.395, -0.175), 0.028, 0.035, axis="Z", seg=12)
    beige.cyl((-0.135, 0.395, -0.192), 0.018, 0.020, axis="Z", seg=12)
    # Задняя монтажная рама к стене.
    metal.box((0.0, 0.50, 0.295), (0.40, 0.86, 0.035), 0.020, 2)
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "CrystalReactor.fbx"))

# =====================================================================================
# 3) DYNAMOCRANK.fbx — настенная ручная динамо-машина + дочерняя рукоятка CrankHandle
# =====================================================================================
def build_dynamo_crank():
    scene, mats = reset_scene(); b = Builder(mats)
    root = b.empty("DynamoCrank")
    metal = b.mb("DC_MetalDark", "InteriorMetalDark"); mid = b.mb("DC_MetalMid", "InteriorMetalMid")
    steel = b.mb("DC_Steel", "InteriorSteel"); beige = b.mb("DC_PlasticBeige", "InteriorPlasticBeige")
    olive = b.mb("DC_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("DC_Rubber", "InteriorRubber")
    copper = b.mb("DC_Copper", "InteriorCopper"); dial = b.mb("DC_DialDark", "InteriorDialDark")
    amber = b.mb("DC_AmberGlow", "InteriorAmberGlow"); haz = b.mb("DC_Hazard", "InteriorHazardYellow")
    # Настенная монтажная плита (local X=0 у стены, front +X) и ретро-корпус.
    metal.box((0.020, 0.0, 0.0), (0.040, 0.42, 0.50), 0.022, 3)
    beige.box((0.085, 0.0, 0.0), (0.115, 0.34, 0.42), 0.035, 3)
    mid.box((0.150, 0.0, 0.0), (0.035, 0.28, 0.36), 0.022, 3)
    haz.box((0.172, 0.150, 0.0), (0.012, 0.022, 0.32), 0.005, 2)
    # Корпус редуктора с двумя шестерёнками на лицевой панели (плоскость YZ, ось X).
    metal.cyl((0.185, 0.010, 0.055), 0.105, 0.055, axis="X", seg=22)
    for k in range(12):
        ang = 2.0 * math.pi * k / 12.0
        gear = (steel if k % 2 == 0 else copper)
        gear.box((0.208, 0.010 + math.cos(ang) * 0.112, 0.055 + math.sin(ang) * 0.112), (0.036, 0.034, 0.030), 0.010, 2, rot=(math.degrees(ang), 0, 0))
    beige.cyl((0.219, 0.010, 0.055), 0.050, 0.024, axis="X", seg=18)
    steel.cyl((0.235, 0.010, 0.055), 0.022, 0.030, axis="X", seg=12)
    # Малая шестерня.
    metal.cyl((0.190, -0.095, 0.115), 0.060, 0.060, axis="X", seg=18)
    for k in range(9):
        ang = 2.0 * math.pi * k / 9.0
        copper.box((0.213, -0.095 + math.cos(ang) * 0.066, 0.115 + math.sin(ang) * 0.066), (0.030, 0.022, 0.020), 0.007, 2, rot=(math.degrees(ang), 0, 0))
    steel.cyl((0.232, -0.095, 0.115), 0.016, 0.026, axis="X", seg=10)
    # Вольтметр (слева сверху): тёмный безель, шкала, янтарные риски и стрелка.
    metal.cyl((0.174, 0.105, -0.095), 0.082, 0.050, axis="X", seg=22)
    steel.torus((0.202, 0.105, -0.095), 0.074, 0.009, axis="X", major_seg=22, minor_seg=6)
    dial.cyl((0.201, 0.105, -0.095), 0.064, 0.010, axis="X", seg=22)
    for k in range(6):
        ang = math.radians(-110 + k * 44)
        amber.box((0.208, 0.105 + math.cos(ang) * 0.048, -0.095 + math.sin(ang) * 0.048), (0.006, 0.014, 0.006), 0.002, 2, rot=(math.degrees(ang), 0, 0))
    haz.box((0.212, 0.105 + 0.016, -0.095 + 0.020), (0.006, 0.052, 0.008), 0.003, 2, rot=(0, -30, 0))
    steel.cyl((0.214, 0.105, -0.095), 0.012, 0.012, axis="X", seg=10)
    # Нижние клеммы, тумблер и янтарный индикатор.
    rubber.box((0.175, -0.130, -0.105), (0.035, 0.060, 0.050), 0.014, 2)
    beige.box((0.195, -0.130, -0.105), (0.035, 0.022, 0.020), 0.008, 2)
    rubber.box((0.175, -0.130, -0.045), (0.035, 0.060, 0.050), 0.014, 2)
    copper.cyl((0.198, -0.130, -0.045), 0.018, 0.035, axis="X", seg=12)
    amber.sphere((0.195, 0.115, 0.140), 0.018, 12, 8)
    metal.box((0.170, -0.095, -0.170), (0.030, 0.09, 0.12), 0.015, 2)
    copper.cyl((0.188, -0.095, -0.170), 0.022, 0.030, axis="X", seg=12)
    # Кабель к полу/стене.
    rubber.box((0.105, -0.21, 0.12), (0.045, 0.11, 0.05), 0.016, 2, rot=(0, 0, 18))
    # Отдельная дочерняя рукоятка CrankHandle: пустой пивот в hub, геометрия вокруг локального нуля (ось X).
    HUB = (0.245, -0.015, -0.015)
    handle = b.empty("CrankHandle", root, HUB)
    h_steel = MB("Crank_Steel", "InteriorSteel", mats["InteriorSteel"], scene, handle)
    h_dark = MB("Crank_Dark", "InteriorMetalDark", mats["InteriorMetalDark"], scene, handle)
    h_beige = MB("Crank_Grip", "InteriorPlasticBeige", mats["InteriorPlasticBeige"], scene, handle)
    h_steel.cyl((0.0, 0.0, 0.0), 0.042, 0.075, axis="X", seg=16) # Ступица-ось.
    h_dark.box((0.035, 0.055, 0.0), (0.036, 0.135, 0.048), 0.016, 2) # Рычаг вверх/наружу.
    h_steel.box((0.055, 0.055, 0.0), (0.026, 0.115, 0.030), 0.010, 2)
    h_beige.cyl((0.095, 0.115, 0.0), 0.032, 0.090, axis="X", seg=14) # Грибок-рукоять.
    h_steel.cyl((0.045, 0.115, 0.0), 0.020, 0.050, axis="X", seg=12)
    b.finish_all()
    for hmb in (h_steel, h_dark, h_beige): hmb.finish()
    export_fbx(os.path.join(OUT_DIR, "DynamoCrank.fbx"))

# =====================================================================================
# 4) CASSETTEDECK.fbx — бортовой кассетный плеер 80-х + CassetteDoor
# =====================================================================================
def build_cassette_deck():
    scene, mats = reset_scene(); b = Builder(mats)
    root = b.empty("CassetteDeck")
    metal = b.mb("CD_MetalDark", "InteriorMetalDark"); mid = b.mb("CD_MetalMid", "InteriorMetalMid")
    steel = b.mb("CD_Steel", "InteriorSteel"); beige = b.mb("CD_PlasticBeige", "InteriorPlasticBeige")
    olive = b.mb("CD_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("CD_Rubber", "InteriorRubber")
    screen = b.mb("CD_ScreenWarm", "InteriorScreenWarm"); amber = b.mb("CD_AmberGlow", "InteriorAmberGlow")
    haz = b.mb("CD_Hazard", "InteriorHazardYellow"); copper = b.mb("CD_Copper", "InteriorCopper"); glass = b.mb("CD_Glass", "InteriorGlass")
    # Корпус на левой стене (local X=0 у стены, front +X) и лицевая панель.
    metal.box((0.025, 0.0, 0.0), (0.045, 0.32, 0.46), 0.020, 3)
    beige.box((0.080, 0.0, 0.0), (0.095, 0.30, 0.44), 0.035, 3)
    metal.box((0.133, 0.0, 0.0), (0.022, 0.265, 0.405), 0.016, 3)
    # Верхняя шкала радиоприёмника с тёплой ламповой подсветкой и рисками.
    metal.box((0.148, 0.082, -0.055), (0.020, 0.070, 0.245), 0.012, 2)
    screen.box((0.158, 0.082, -0.055), (0.010, 0.046, 0.210), 0.004, 2)
    for k in range(7):
        amber.box((0.165, 0.078, -0.150 + k * 0.032), (0.006, 0.028, 0.007), 0.002, 2)
    haz.box((0.168, 0.082, -0.090), (0.006, 0.040, 0.006), 0.002, 2) # Стрелка настройки.
    # Динамик справа сверху: рамка и ламели.
    metal.box((0.145, 0.078, 0.135), (0.020, 0.090, 0.115), 0.014, 2)
    for k in range(4):
        steel.box((0.158, 0.046 + k * 0.021, 0.135), (0.010, 0.010, 0.085), 0.004, 2)
    # Отсек под кассету (y -0.078…+0.022, z -0.135…+0.035): тёмная ниша, кассета внутри.
    rubber.box((0.142, -0.028, -0.050), (0.024, 0.100, 0.170), 0.012, 2)
    metal.box((0.151, -0.028, -0.050), (0.012, 0.078, 0.140), 0.008, 2)
    beige.box((0.158, -0.028, -0.050), (0.006, 0.060, 0.110), 0.004, 2) # Корпус кассеты.
    for zz in (-0.082, -0.018):
        rubber.cyl((0.162, -0.025, zz), 0.018, 0.010, axis="X", seg=14)
        steel.cyl((0.166, -0.025, zz), 0.009, 0.006, axis="X", seg=12)
    olive.box((0.160, -0.045, -0.050), (0.007, 0.012, 0.120), 0.004, 2)
    # Ряд механических клавиш внизу (5 клавиш, одна янтарная запись).
    for i in range(5):
        zz = -0.150 + i * 0.060
        mat = haz if i == 3 else (beige if i % 2 == 0 else steel)
        mat.box((0.152, -0.118, zz), (0.026, 0.026, 0.045), 0.010, 2)
    # Ручки громкости/баланса и индикатор питания.
    for zz in (0.095, 0.155):
        metal.cyl((0.152, -0.110, zz), 0.026, 0.026, axis="X", seg=16)
        beige.cyl((0.167, -0.110, zz), 0.017, 0.016, axis="X", seg=14)
    amber.sphere((0.151, 0.036, -0.170), 0.012, 10, 6)
    # Кабель питания вниз по стене.
    rubber.box((0.060, -0.18, 0.12), (0.035, 0.06, 0.04), 0.012, 2, rot=(0, 0, 22))
    copper.cyl((0.062, -0.155, 0.135), 0.014, 0.030, axis="Y", seg=10)
    b.finish_all()
    # Дочерний пивот крышки кассетного отсека (local hinge у нижней кромки окна).
    HINGE = (0.166, -0.080, -0.050)
    door = b.empty("CassetteDoor", root, HINGE)
    d_beige = MB("CassetteDoor_Beige", "InteriorPlasticBeige", mats["InteriorPlasticBeige"], scene, door)
    d_dark = MB("CassetteDoor_Dark", "InteriorMetalDark", mats["InteriorMetalDark"], scene, door)
    d_glass = MB("CassetteDoor_Glass", "InteriorGlass", mats["InteriorGlass"], scene, door)
    d_amber = MB("CassetteDoor_Amber", "InteriorAmberDim", mats["InteriorAmberDim"], scene, door)
    d_beige.box((0.0, 0.052, 0.0), (0.014, 0.104, 0.175), 0.010, 2)
    d_dark.box((0.009, 0.056, 0.0), (0.006, 0.050, 0.115), 0.005, 2)
    d_glass.box((0.013, 0.056, 0.0), (0.004, 0.040, 0.095), 0.003, 2)
    d_amber.box((0.012, 0.006, 0.0), (0.008, 0.010, 0.130), 0.003, 2)
    for dmb in (d_beige, d_dark, d_glass, d_amber): dmb.finish()
    export_fbx(os.path.join(OUT_DIR, "CassetteDeck.fbx"))

# =====================================================================================
# 5) FUSEBOX.fbx — щиток предохранителей (локальные оси FuseDiagnosticsPanel; front -X)
# =====================================================================================
def build_fuse_box():
    scene, mats = reset_scene(); b = Builder(mats)
    root = b.empty("FuseBox")
    metal = b.mb("FB_MetalDark", "InteriorMetalDark"); mid = b.mb("FB_MetalMid", "InteriorMetalMid")
    steel = b.mb("FB_Steel", "InteriorSteel"); beige = b.mb("FB_PlasticBeige", "InteriorPlasticBeige")
    olive = b.mb("FB_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("FB_Rubber", "InteriorRubber")
    copper = b.mb("FB_Copper", "InteriorCopper"); screen = b.mb("FB_ScreenWarm", "InteriorScreenWarm")
    amber = b.mb("FB_AmberGlow", "InteriorAmberGlow"); haz = b.mb("FB_Hazard", "InteriorHazardYellow")
    red = b.mb("FB_Red", "InteriorRed"); dial = b.mb("FB_DialDark", "InteriorDialDark")
    # Металлический ящик на правой стене (front -X) и объёмная дверца-рамка.
    metal.box((0.010, 0.0, 0.0), (0.105, 0.50, 0.46), 0.028, 3) # Корпус.
    mid.box((-0.030, 0.0, 0.0), (0.045, 0.45, 0.41), 0.022, 3) # Внутренняя панель.
    beige.box((-0.054, 0.0, 0.0), (0.022, 0.42, 0.38), 0.018, 3) # Бежевая лицевая плата.
    # Решётчатая дверца: рамка + вертикальные/горизонтальные прутья по краям, не закрывающие индикаторы.
    for sy in (-0.225, 0.225):
        steel.box((-0.074, sy, 0.0), (0.026, 0.030, 0.44), 0.010, 2)
    for sz in (-0.205, 0.205):
        steel.box((-0.074, 0.0, sz), (0.026, 0.42, 0.030), 0.010, 2)
    for k in range(5):
        steel.box((-0.080, -0.17 + k * 0.085, 0.165), (0.014, 0.016, 0.070), 0.005, 2) # Прутья решётки справа.
    for k in range(2):
        steel.box((-0.082, -0.195 + k * 0.39, 0.0), (0.014, 0.014, 0.38), 0.005, 2)
    metal.box((-0.086, -0.25, 0.0), (0.030, 0.024, 0.46), 0.012, 2) # Верхняя петля.
    metal.box((-0.086, 0.25, 0.0), (0.030, 0.024, 0.46), 0.012, 2)
    steel.box((-0.088, -0.02, 0.205), (0.026, 0.095, 0.026), 0.010, 2) # Рукоятка-защёлка.
    haz.box((-0.062, 0.185, 0.095), (0.012, 0.020, 0.26), 0.005, 2) # Жёлтая предупреждающая полоса.
    # Крупные предохранители-картриджи со стальными клипсами (слева/в центре).
    for k in range(4):
        fy = 0.075 - k * 0.070; fz = -0.125
        beige.cyl((-0.072, fy, fz), 0.021, 0.105, axis="Y", seg=14) # Керамический корпус.
        steel.cyl((-0.072, fy + 0.055, fz), 0.023, 0.020, axis="Y", seg=12)
        steel.cyl((-0.072, fy - 0.055, fz), 0.023, 0.020, axis="Y", seg=12)
        steel.box((-0.063, fy, fz), (0.018, 0.020, 0.060), 0.006, 2)
    # Ряд тумблеров/автоматов и янтарный/красный индикаторы.
    for k in range(3):
        fz = 0.035 + k * 0.058; fy = -0.060
        metal.box((-0.070, fy, fz), (0.020, 0.095, 0.038), 0.010, 2)
        beige.box((-0.084, fy + 0.012, fz), (0.020, 0.045, 0.022), 0.008, 2)
    amber.sphere((-0.075, 0.110, 0.050), 0.016, 10, 6)
    amber.sphere((-0.075, 0.110, 0.095), 0.016, 10, 6)
    red.sphere((-0.075, 0.110, 0.140), 0.016, 10, 6)
    # Тёплый мини-экран диагностики с янтарными строками.
    metal.box((-0.070, -0.120, 0.075), (0.020, 0.115, 0.145), 0.010, 2)
    screen.box((-0.082, -0.120, 0.075), (0.008, 0.085, 0.115), 0.004, 2)
    dial.box((-0.087, -0.093, 0.070), (0.004, 0.008, 0.085), 0.002, 2)
    dial.box((-0.087, -0.120, 0.062), (0.004, 0.008, 0.070), 0.002, 2)
    dial.box((-0.087, -0.147, 0.075), (0.004, 0.008, 0.050), 0.002, 2)
    # Кабели снизу-сбоку и крепёж к стене.
    rubber.box((0.020, -0.28, 0.12), (0.045, 0.065, 0.16), 0.014, 2, rot=(0, 0, -18))
    copper.cyl((0.015, -0.262, 0.12), 0.018, 0.045, axis="Y", seg=10)
    rubber.box((-0.010, 0.0, -0.245), (0.040, 0.24, 0.035), 0.012, 2)
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "FuseBox.fbx"))

# =====================================================================================
# 6) PILOTSEAT.fbx — кресло экипажа (локальные оси существующего DriverSeat/PassengerSeat)
# =====================================================================================
def build_pilot_seat():
    scene, mats = reset_scene(); b = Builder(mats)
    root = b.empty("PilotSeat")
    metal = b.mb("PS_MetalDark", "InteriorMetalDark"); steel = b.mb("PS_Steel", "InteriorSteel")
    beige = b.mb("PS_PlasticBeige", "InteriorPlasticBeige"); olive = b.mb("PS_PlasticOlive", "InteriorPlasticOlive")
    vinyl = b.mb("PS_Vinyl", "InteriorSeatVinyl"); rib = b.mb("PS_Rib", "InteriorSeatRib"); rubber = b.mb("PS_Rubber", "InteriorRubber")
    haz = b.mb("PS_Hazard", "InteriorHazardYellow")
    # Основание-рама с полозьями и рычагом регулировки (ниже подушки, local y -0.37…-0.09).
    metal.box((0.0, -0.235, 0.0), (0.56, 0.26, 0.56), 0.030, 3)
    for sz in (-0.20, 0.20):
        steel.box((0.0, -0.34, sz), (0.60, 0.045, 0.075), 0.014, 2)
    steel.box((0.295, -0.20, 0.12), (0.025, 0.20, 0.035), 0.010, 2)
    beige.cyl((0.315, -0.095, 0.12), 0.026, 0.050, axis="X", seg=12)
    # Подушка: верх ровно на local +0.12 (мировая высота 1.40 сохранена), мягкие фаски и рёбра обивки.
    vinyl.box((0.0, 0.000, 0.045), (0.66, 0.235, 0.62), 0.060, 3)
    for k in range(4):
        rib.box((-0.225 + k * 0.150, 0.108, 0.055), (0.050, 0.024, 0.50), 0.018, 2)
    vinyl.box((0.0, 0.070, -0.285), (0.60, 0.20, 0.105), 0.040, 3) # Валик у спинки.
    for sx in (-1, 1): # Боковые валики поддержки.
        vinyl.box((sx * 0.305, 0.070, 0.045), (0.075, 0.17, 0.56), 0.035, 3)
    # Спинка с наклоном -8° и ребристой обшивкой.
    back_rot = -8.0
    vinyl.box((0.0, 0.475, -0.305), (0.66, 0.78, 0.165), 0.060, 3, rot=(back_rot, 0, 0))
    for k in range(4):
        rib.box((-0.225 + k * 0.150, 0.490, -0.392), (0.050, 0.64, 0.030), 0.018, 2, rot=(back_rot, 0, 0))
    for sx in (-1, 1): # Боковые валики спинки.
        vinyl.box((sx * 0.305, 0.490, -0.300), (0.075, 0.66, 0.20), 0.040, 3, rot=(back_rot, 0, 0))
    # Подголовник с направляющими и мягкой центральной вставкой.
    for sx in (-1, 1):
        steel.cyl((sx * 0.085, 0.850, -0.355), 0.014, 0.13, axis="Y", seg=10)
    vinyl.box((0.0, 0.945, -0.372), (0.34, 0.195, 0.145), 0.060, 3, rot=(back_rot, 0, 0))
    beige.box((0.0, 0.945, -0.448), (0.16, 0.085, 0.012), 0.015, 2, rot=(back_rot, 0, 0))
    # Боковая жёлтая бирка/шов и ремень безопасности с пряжкой (декор, не коллайдер).
    haz.box((0.0, 0.700, -0.398), (0.085, 0.030, 0.012), 0.006, 2, rot=(back_rot, 0, 0))
    rubber.box((-0.08, 0.520, -0.410), (0.045, 0.62, 0.016), 0.008, 2, rot=(back_rot, 0, 0))
    steel.box((-0.08, 0.240, -0.455), (0.060, 0.050, 0.025), 0.010, 2)
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "PilotSeat.fbx"))

build_workbench()
build_crystal_reactor()
build_dynamo_crank()
build_cassette_deck()
build_fuse_box()
build_pilot_seat()
print("LUNAR_INTERIOR_ALL_OK", OUT_DIR)
