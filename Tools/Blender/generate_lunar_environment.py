# -*- coding: utf-8 -*-
# Генератор 6 стилизованных ретро-sci-fi ассетов окружения лунной карты Lunar Board (v0.45):
# AlienTree_01, AlienTree_02, CrystalVein_Cluster (RockBase/Core/Shard_0..3), RoadBeacon, PostTerminal, LootCrate.
# Запуск установленным Blender в фоне:
# /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_environment.py
# Все модели строятся в метрах, начало координат — на грунте (y=0), XZ по центру.
# PostTerminal и LootCrate «лицом» смотрят в локальную -X / -Z (как старые почтомат и ящик).
import bpy, bmesh, math, os
from mathutils import Vector, Matrix, Euler

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Environment"))
os.makedirs(OUT_DIR, exist_ok=True)

def B(p): return Vector((-float(p[0]), float(p[1]), float(p[2])))
C = Matrix(((-1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0)))
CINV = C.inverted()

# Единая ретро-sci-fi палитра (имя материала = имя ассета в Unity).
MAT_SPECS = {
    "EnvTreeBark": ((0.10, 0.09, 0.15), 0.00, 0.80, None),
    "EnvTreeCanopyA": ((0.12, 0.48, 0.54), 0.05, 0.65, (0.10, 0.55, 0.65)),
    "EnvTreeCanopyB": ((0.34, 0.22, 0.62), 0.05, 0.65, (0.42, 0.20, 0.85)),
    "EnvTreeGlowA": ((0.45, 0.92, 1.00), 0.00, 0.60, (0.45, 1.45, 1.85)),
    "EnvTreeGlowB": ((0.72, 0.50, 1.00), 0.00, 0.60, (0.90, 0.48, 1.75)),
    "EnvCrystalCyan": ((0.22, 0.85, 1.00), 0.10, 0.45, (0.25, 1.00, 1.30)),
    "EnvCrystalViolet": ((0.62, 0.32, 1.00), 0.10, 0.50, (0.55, 0.25, 1.20)),
    "EnvCrystalMagenta": ((1.00, 0.34, 0.72), 0.10, 0.50, (1.10, 0.25, 0.70)),
    "EnvCrystalAmber": ((1.00, 0.68, 0.22), 0.10, 0.50, (1.10, 0.65, 0.20)),
    "EnvRockDark": ((0.15, 0.13, 0.22), 0.15, 0.76, None),
    "EnvRockMid": ((0.27, 0.23, 0.35), 0.12, 0.78, None),
    "EnvMetalRust": ((0.42, 0.24, 0.14), 0.35, 0.76, None),
    "EnvMetalDark": ((0.10, 0.11, 0.14), 0.45, 0.70, None),
    "EnvMetalSteel": ((0.42, 0.44, 0.47), 0.60, 0.64, None),
    "EnvOrangeEnamel": ((0.86, 0.32, 0.08), 0.15, 0.55, None),
    "EnvOrangeDark": ((0.55, 0.20, 0.06), 0.15, 0.60, None),
    "EnvHazardYellow": ((0.80, 0.58, 0.18), 0.20, 0.70, None),
    "EnvLampAmber": ((1.00, 0.62, 0.25), 0.00, 0.70, (2.00, 0.95, 0.25)),
    "EnvLampCyan": ((0.40, 0.92, 1.00), 0.00, 0.65, (0.45, 1.30, 1.70)),
    "EnvLampRed": ((1.00, 0.30, 0.20), 0.00, 0.70, (1.30, 0.28, 0.14)),
    "EnvPlasticBeige": ((0.55, 0.50, 0.38), 0.05, 0.70, None),
    "EnvConcrete": ((0.40, 0.38, 0.36), 0.05, 0.78, None),
    "EnvRubber": ((0.03, 0.03, 0.035), 0.00, 0.92, None),
    "EnvScreenDark": ((0.02, 0.05, 0.06), 0.15, 0.40, None),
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
            if emission is not None:
                for nm in ("Emission Color", "Emission"):
                    if nm in bsdf.inputs:
                        try: bsdf.inputs[nm].default_value = (emission[0], emission[1], emission[2], 1.0)
                        except Exception: pass
                if "Emission Strength" in bsdf.inputs: bsdf.inputs["Emission Strength"].default_value = 1.0
        m.diffuse_color = (col[0], col[1], col[2], 1.0)
        mats[name] = m
    return scene, mats

class MB:
    """Меш-группа из одного материала (один объект FBX = один материал)."""
    def __init__(self, name, mat_name, mat, scene, parent=None, loc_u=(0.0, 0.0, 0.0)):
        self.name = name; self.mat = mat; self.scene = scene; self.parent = parent; self.loc_u = loc_u; self.verts = []; self.faces = []
    def _append(self, bverts, faces):
        base = len(self.verts); self.verts.extend([(v.x, v.y, v.z) for v in bverts])
        self.faces.extend([tuple(base + i for i in f) for f in faces])
    def _rot(self, rot):
        RU = Euler((math.radians(rot[0]), math.radians(rot[1]), math.radians(rot[2])), "XYZ").to_matrix()
        return C @ RU @ CINV
    def box(self, c, size, bevel=0.0, seg=2, rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new(); bmesh.ops.create_cube(tb, size=1.0)
        for v in tb.verts: v.co.x *= size[0]; v.co.y *= size[1]; v.co.z *= size[2]
        if bevel > 0.0:
            tb.edges.ensure_lookup_table(); tb.edges.index_update()
            bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(bevel), segments=int(seg), affect="EDGES", clamp_overlap=True)
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        RB = self._rot(rot); cB = B(c); vv = [RB @ v.co + cB for v in tb.verts]
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]; tb.free(); self._append(vv, ff)
    def cyl(self, c, radius, length, axis="Y", seg=12, cap=True, radius2=None, rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new(); r2 = radius if radius2 is None else radius2
        bmesh.ops.create_cone(tb, cap_ends=bool(cap), cap_tris=False, segments=int(seg), radius1=float(radius), radius2=float(r2), depth=float(length))
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        axisB = {"X": Matrix.Rotation(math.radians(90.0), 3, "Y"), "Y": Matrix.Rotation(math.radians(-90.0), 3, "X"), "Z": None}[axis]
        RB = self._rot(rot); cB = B(c); vv = []
        for v in tb.verts:
            p = v.co
            if axisB is not None: p = axisB @ p
            vv.append(RB @ p + cB)
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]; tb.free(); self._append(vv, ff)
    def gem(self, c, radii, seg=7, rings=4, rot=(0.0, 0.0, 0.0)):
        """Гранёный низкополигональный «кристалл/крона» — эллипсоид с плоскими фасетками."""
        tb = bmesh.new(); bmesh.ops.create_uvsphere(tb, u_segments=int(seg), v_segments=int(rings), radius=1.0)
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        RB = self._rot(rot); cB = B(c); vv = []
        for v in tb.verts:
            p = Vector((v.co.x * radii[0], v.co.y * radii[1], v.co.z * radii[2])); vv.append(RB @ p + cB)
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]; tb.free(); self._append(vv, ff)
    def octa(self, c, radii, rot=(0.0, 0.0, 0.0)):
        """Октаэдр-вставка (биолюминесцентные почки/индикаторы)."""
        base = [Vector((1, 0, 0)), Vector((-1, 0, 0)), Vector((0, 1, 0)), Vector((0, -1, 0)), Vector((0, 0, 1)), Vector((0, 0, -1))]
        RB = self._rot(rot); cB = B(c); vv = [RB @ Vector((p.x * radii[0], p.y * radii[1], p.z * radii[2])) + cB for p in base]
        ff = [(0, 2, 4), (2, 1, 4), (1, 3, 4), (3, 0, 4), (2, 0, 5), (1, 2, 5), (3, 1, 5), (0, 3, 5)]
        self._append(vv, ff)
    def tube(self, p0, p1, r0, r1=None, seg=6, cap=False, extend=0.0):
        """Усечённый конус/призма между двумя точками в координатах Unity (p0→p1), с правильной внешней намоткой."""
        if r1 is None: r1 = r0
        a = B(p0); b = B(p1); d = b - a; L = d.length
        if L < 1e-6: return
        dn = d / L
        if extend > 0.0: a = a - dn * extend; b = b + dn * extend
        ref = Vector((0.0, 0.0, 1.0)) if abs(dn.z) < 0.9 else Vector((1.0, 0.0, 0.0))
        u = ref.cross(dn); u.normalize(); v = dn.cross(u); v.normalize()
        verts = []
        for (p, r) in ((a, r0), (b, r1)):
            for i in range(seg):
                ang = 2.0 * math.pi * i / seg
                verts.append(p + (u * math.cos(ang) + v * math.sin(ang)) * r)
        faces = []
        for i in range(seg):
            ni = (i + 1) % seg
            faces.append((i, ni, seg + ni, seg + i))
        if cap:
            faces.append(tuple(reversed(range(seg))))
            faces.append(tuple(range(seg, seg * 2)))
        self._append(verts, faces)
    def rot_all(self, rot):
        """Поворачивает всю уже собранную геометрию вокруг локального начала (для наклонных осколков)."""
        RB = self._rot(rot)
        self.verts = [tuple(RB @ Vector(v)) for v in self.verts]
    def finish(self):
        if not self.verts: return None
        me = bpy.data.meshes.new(self.name + "_mesh"); me.from_pydata(self.verts, [], self.faces); me.update(); me.materials.append(self.mat)
        ob = bpy.data.objects.new(self.name, me); self.scene.collection.objects.link(ob)
        ob.location = B(self.loc_u)
        if self.parent is not None: ob.parent = self.parent
        return ob

class Builder:
    def __init__(self, mats):
        self.mats = mats; self.scene = bpy.context.scene; self.groups = {}; self.root = None
    def mb(self, name, mat, loc_u=(0.0, 0.0, 0.0)):
        mb = MB(name, mat, self.mats[mat], self.scene, self.root, loc_u); self.groups[name] = mb; return mb
    def empty(self, name, parent=None, loc_u=(0.0, 0.0, 0.0)):
        ob = bpy.data.objects.new(name, None); ob.empty_display_size = 0.15; self.scene.collection.objects.link(ob); ob.location = B(loc_u)
        if parent is not None: ob.parent = parent
        if parent is None and self.root is None: self.root = ob
        return ob
    def finish_all(self):
        for mb in self.groups.values(): mb.finish()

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
    print("LUNAR_ENV_FBX_OK", filepath)

def stats():
    verts = sum(len(o.data.vertices) for o in bpy.context.scene.objects if o.type == "MESH")
    tris = sum(sum(max(0, len(p.vertices) - 2) for p in o.data.polygons) for o in bpy.context.scene.objects if o.type == "MESH")
    meshes = sum(1 for o in bpy.context.scene.objects if o.type == "MESH")
    return meshes, verts, tris

# =====================================================================================
# 1) ALIEN TREE 01 — изогнутый ствол, гранёные кроны, биолюминесцентные вставки (h ≈ 5.6 м)
# =====================================================================================
def build_alien_tree_01():
    scene, mats = reset_scene(); b = Builder(mats); b.empty("AlienTree_01")
    trunk = b.mb("Trunk", "EnvTreeBark"); branch = b.mb("Branch_A", "EnvTreeBark"); branch2 = b.mb("Branch_B", "EnvTreeBark")
    can_a = b.mb("Canopy_A", "EnvTreeCanopyA"); can_b = b.mb("Canopy_B", "EnvTreeCanopyB")
    glow_a = b.mb("Glow_A", "EnvTreeGlowA"); glow_b = b.mb("Glow_B", "EnvTreeGlowB")
    # Комель с расширением и корнями-контрфорсами.
    trunk.cyl((0.0, 0.20, 0.0), 0.64, 0.40, axis="Y", seg=7, radius2=0.48)
    for k in range(3):
        a = math.radians(18 + k * 120); ca, sa = math.cos(a), math.sin(a)
        trunk.tube((ca * 0.80, 0.02, sa * 0.80), (ca * 0.22, 0.62, sa * 0.22), 0.10, 0.07, seg=5, cap=True)
    # Изогнутый S-образный ствол из сужающихся гранёных сегментов.
    pts = [(0.0, 0.0, 0.0), (0.06, 0.95, 0.03), (0.24, 1.90, 0.10), (0.42, 2.85, 0.05), (0.38, 3.75, -0.10), (0.22, 4.45, -0.22)]
    rad = [0.44, 0.38, 0.32, 0.26, 0.20, 0.13]
    for i in range(len(pts) - 1): trunk.tube(pts[i], pts[i + 1], rad[i], rad[i + 1], seg=6, extend=0.05)
    for i in range(1, len(pts) - 1): trunk.gem(pts[i], (rad[i] * 1.04, rad[i] * 0.9, rad[i] * 1.04), seg=6, rings=3)
    # Ветви к боковым кронам.
    branch.tube((0.36, 3.00, 0.04), (1.32, 3.72, 0.26), 0.13, 0.06, seg=5, cap=True, extend=0.06)
    branch2.tube((0.40, 3.42, -0.06), (-0.56, 4.00, -0.46), 0.11, 0.05, seg=5, cap=True, extend=0.06)
    # Гранёная крона A: крупные фасетчатые «кристаллы-облака».
    can_a.gem((0.22, 4.76, -0.20), (1.26, 0.96, 1.20), seg=8, rings=4, rot=(8, 20, -6))
    can_a.gem((0.64, 4.36, 0.16), (0.86, 0.70, 0.80), seg=7, rings=4, rot=(15, 40, 10))
    can_a.gem((-0.26, 4.48, -0.38), (0.76, 0.62, 0.72), seg=7, rings=4, rot=(-12, 10, 14))
    can_a.gem((0.05, 5.16, -0.10), (0.64, 0.48, 0.58), seg=7, rings=3, rot=(5, 60, -8))
    # Боковые кроны B.
    can_b.gem((1.28, 3.90, 0.30), (0.72, 0.56, 0.66), seg=7, rings=4, rot=(10, -20, 18))
    can_b.gem((1.06, 3.58, -0.24), (0.55, 0.46, 0.52), seg=6, rings=3, rot=(25, 15, -12))
    can_b.gem((-0.56, 4.06, -0.50), (0.56, 0.43, 0.52), seg=6, rings=3, rot=(-15, 30, 10))
    # Светящиеся почки-вставки (Emission).
    glow_a.octa((0.96, 4.96, 0.44), (0.15, 0.24, 0.15), rot=(0, 0, 18))
    glow_a.octa((-0.56, 4.76, 0.34), (0.13, 0.20, 0.13), rot=(0, 30, -12))
    glow_a.octa((0.30, 5.28, 0.44), (0.11, 0.18, 0.11))
    glow_b.octa((1.58, 4.02, 0.56), (0.12, 0.17, 0.12), rot=(0, 20, 10))
    glow_b.octa((-0.88, 4.16, -0.56), (0.11, 0.15, 0.11))
    glow_b.box((0.27, 2.22, 0.35), (0.10, 0.52, 0.05), 0.014, 2, rot=(0, 0, -8))
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "AlienTree_01.fbx")); print("ALIEN_TREE_01", stats())

# =====================================================================================
# 2) ALIEN TREE 02 — скрученный ствол, зонтичные гранёные кроны, свисающие почки (h ≈ 4.9 м)
# =====================================================================================
def build_alien_tree_02():
    scene, mats = reset_scene(); b = Builder(mats); b.empty("AlienTree_02")
    trunk = b.mb("Trunk", "EnvTreeBark"); branch = b.mb("Branch_A", "EnvTreeBark"); branch2 = b.mb("Branch_B", "EnvTreeBark")
    can_a = b.mb("Canopy_A", "EnvTreeCanopyA"); can_b = b.mb("Canopy_B", "EnvTreeCanopyB")
    glow_a = b.mb("Glow_A", "EnvTreeGlowA"); glow_b = b.mb("Glow_B", "EnvTreeGlowB")
    trunk.cyl((0.0, 0.18, 0.0), 0.60, 0.36, axis="Y", seg=7, radius2=0.46)
    for k in range(4):
        a = math.radians(40 + k * 90); ca, sa = math.cos(a), math.sin(a)
        trunk.tube((ca * 0.76, 0.02, sa * 0.76), (ca * 0.20, 0.56, sa * 0.20), 0.095, 0.065, seg=5, cap=True)
    pts = [(0.0, 0.0, 0.0), (-0.22, 0.85, 0.10), (-0.48, 1.70, 0.05), (-0.35, 2.55, -0.15), (0.05, 3.35, -0.22), (0.18, 4.00, -0.10)]
    rad = [0.42, 0.36, 0.30, 0.25, 0.19, 0.12]
    for i in range(len(pts) - 1): trunk.tube(pts[i], pts[i + 1], rad[i], rad[i + 1], seg=6, extend=0.05)
    for i in range(1, len(pts) - 1): trunk.gem(pts[i], (rad[i] * 1.04, rad[i] * 0.9, rad[i] * 1.04), seg=6, rings=3)
    branch.tube((0.02, 2.75, -0.16), (1.00, 3.48, -0.34), 0.12, 0.055, seg=5, cap=True, extend=0.06)
    branch2.tube((-0.36, 2.95, -0.06), (-0.88, 3.52, 0.10), 0.11, 0.05, seg=5, cap=True, extend=0.06)
    # Зонтичные плоские кроны (линзы-парасоли).
    can_a.gem((0.18, 4.26, -0.10), (1.58, 0.46, 1.48), seg=9, rings=3, rot=(0, 15, 0))
    can_a.gem((0.78, 3.96, -0.36), (0.88, 0.36, 0.84), seg=8, rings=3, rot=(8, 35, 6))
    can_a.gem((-0.56, 4.02, 0.05), (0.82, 0.33, 0.80), seg=8, rings=3, rot=(-6, 10, -8))
    can_b.gem((0.98, 3.18, -0.46), (0.56, 0.50, 0.56), seg=6, rings=3, rot=(15, 25, 10))
    can_b.gem((-0.96, 3.36, 0.10), (0.52, 0.46, 0.54), seg=6, rings=3, rot=(-12, 40, -8))
    glow_a.octa((0.56, 3.86, 0.56), (0.13, 0.24, 0.13), rot=(8, 0, 10))
    glow_a.octa((-0.36, 3.80, 0.64), (0.12, 0.22, 0.12))
    glow_a.octa((0.46, 3.96, -0.96), (0.12, 0.22, 0.12))
    glow_b.octa((1.22, 3.04, -0.62), (0.11, 0.17, 0.11), rot=(0, 15, -8))
    glow_b.octa((-1.20, 3.24, 0.16), (0.11, 0.16, 0.11))
    glow_b.box((-0.48, 1.96, -0.22), (0.09, 0.50, 0.05), 0.014, 2, rot=(6, 0, 6))
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "AlienTree_02.fbx")); print("ALIEN_TREE_02", stats())

# =====================================================================================
# 3) CRYSTAL VEIN CLUSTER — каменное основание RockBase + Core + осколки Shard_0..3
#    Иерархия плоская (дети корня): RockBase, Core, Shard_0..3 — контракт CrystalVein.Initialize/откола.
# =====================================================================================
def crystal_prism(mb, length, radius, tip_frac=0.34, seg=6):
    """Гранёная призма-кристалл вдоль локальной оси Y: низ -h/2, острие +h/2."""
    y_bot = -length * 0.5; y_sh = length * 0.5 - length * tip_frac; y_top = length * 0.5
    mb.tube((0, y_bot, 0), (0, y_sh, 0), radius, radius * 1.06, seg=seg, cap=True)
    mb.tube((0, y_sh, 0), (0, y_top, 0), radius * 1.06, 0.04, seg=seg, cap=True)

def build_crystal_vein_cluster():
    scene, mats = reset_scene(); b = Builder(mats); b.empty("CrystalVein_Cluster")
    rock = b.mb("RockBase", "EnvRockDark")
    core = b.mb("Core", "EnvCrystalCyan", loc_u=(0.0, 2.35, 0.0))
    # Каменное основание: сросшиеся гранёные валуны (остаётся после выработки жилы).
    rock.gem((0.0, 0.26, 0.0), (1.55, 0.64, 1.42), seg=9, rings=3, rot=(0, 12, 0))
    rock.gem((0.86, 0.28, 0.36), (0.76, 0.46, 0.68), seg=7, rings=3, rot=(8, 30, 6))
    rock.gem((-0.82, 0.25, -0.30), (0.82, 0.44, 0.72), seg=7, rings=3, rot=(-6, 20, -8))
    rock.gem((0.10, 0.23, -0.86), (0.72, 0.40, 0.62), seg=7, rings=3, rot=(10, 50, 4))
    rock.gem((-0.36, 0.21, 0.82), (0.66, 0.37, 0.58), seg=7, rings=3, rot=(4, 70, 10))
    # Центральный кристалл (локальное начало — центр, мировая высота 0.5…4.2).
    crystal_prism(core, 3.70, 0.46, tip_frac=0.20, seg=6)
    core.gem((0.0, 0.92, 0.0), (0.47, 0.22, 0.47), seg=6, rings=3)
    # Дочерние осколки: собственное начало в центре (для откола с Rigidbody/BoxCollider), основания утоплены в породу.
    shards = [
        ("Shard_0", 2.15, 0.28, (10, 20, 16), (0.96, 1.02, 0.36)),
        ("Shard_1", 1.85, 0.25, (-12, 80, -18), (-0.92, 0.92, 0.78)),
        ("Shard_2", 1.55, 0.22, (14, 140, 14), (-0.58, 0.82, -0.96)),
        ("Shard_3", 1.05, 0.17, (-16, 240, -12), (0.84, 0.62, -0.86)),
    ]
    for (nm, h, r, rot, loc) in shards:
        sh = b.mb(nm, "EnvCrystalCyan", loc_u=loc); crystal_prism(sh, h, r, tip_frac=0.36, seg=6); sh.rot_all(rot)
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "CrystalVein_Cluster.fbx")); print("CRYSTAL_VEIN_CLUSTER", stats())

# =====================================================================================
# 4) ROAD BEACON — ретро-индустриальный дорожный маячок 80-х: тренога, оранжевый корпус,
#    антенна, светящийся фонарь (прямой дочерний узел Lamp), h ≈ 3.3 м.
# =====================================================================================
def build_road_beacon():
    scene, mats = reset_scene(); b = Builder(mats); b.empty("RoadBeacon")
    base = b.mb("Base", "EnvConcrete"); tripod = b.mb("Tripod", "EnvMetalSteel"); foot = b.mb("FootPads", "EnvMetalDark")
    haz = b.mb("Hazard", "EnvHazardYellow"); body = b.mb("Body", "EnvOrangeEnamel"); trim = b.mb("BodyTrim", "EnvMetalDark")
    panel = b.mb("Panel", "EnvPlasticBeige"); gauge = b.mb("Gauge", "EnvScreenDark")
    lamp = b.mb("Lamp", "EnvLampAmber"); cage = b.mb("LampCage", "EnvMetalDark")
    antenna = b.mb("Antenna", "EnvMetalSteel"); tip = b.mb("AntennaTip", "EnvLampRed"); handle = b.mb("Handle", "EnvMetalDark")
    # Бетонная подушка-восьмигранник.
    base.cyl((0.0, 0.08, 0.0), 0.54, 0.16, axis="Y", seg=8, radius2=0.47)
    base.cyl((0.0, 0.17, 0.0), 0.32, 0.05, axis="Y", seg=8)
    # Металлическая тренога: три ноги + раскосы + башмаки.
    tops = []
    for k in range(3):
        a = math.radians(90 + k * 120); ca, sa = math.cos(a), math.sin(a)
        fx, fz = ca * 0.68, sa * 0.68; tx, tz = ca * 0.17, sa * 0.17
        tripod.tube((fx, 0.08, fz), (tx, 1.06, tz), 0.052, 0.045, seg=5, cap=True)
        foot.box((fx, 0.055, fz), (0.17, 0.07, 0.17), 0.022, 2, rot=(0, -math.degrees(a), 0))
        tops.append((ca * 0.45, sa * 0.45))
    for k in range(3):
        x0, z0 = tops[k]; x1, z1 = tops[(k + 1) % 3]
        tripod.tube((x0, 0.52, z0), (x1, 0.52, z1), 0.024, 0.024, seg=4)
    # Опорный воротник и оранжевый корпус-бак.
    trim.cyl((0.0, 1.05, 0.0), 0.25, 0.13, axis="Y", seg=10)
    trim.cyl((0.0, 1.13, 0.0), 0.31, 0.05, axis="Y", seg=10)
    body.cyl((0.0, 1.52, 0.0), 0.36, 0.70, axis="Y", seg=10, radius2=0.33)
    body.cyl((0.0, 1.89, 0.0), 0.325, 0.08, axis="Y", seg=10, radius2=0.25)
    haz.cyl((0.0, 1.25, 0.0), 0.368, 0.11, axis="Y", seg=10, radius2=0.362)
    # Верхний бурт, сужающаяся шейка под фонарь, ручка для переноски.
    trim.cyl((0.0, 2.02, 0.0), 0.29, 0.09, axis="Y", seg=10, radius2=0.24)
    trim.cyl((0.0, 2.12, 0.0), 0.24, 0.12, axis="Y", seg=10, radius2=0.17)
    handle.box((0.0, 1.86, 0.0), (0.62, 0.05, 0.06), 0.016, 2)
    for sx in (-1, 1): handle.box((sx * 0.33, 1.80, 0.0), (0.05, 0.14, 0.06), 0.014, 2)
    # Передняя панель (лицом в -Z): бежевая вставка, тёмный экран-индикатор, рамка.
    trim.box((0.0, 1.57, -0.360), (0.32, 0.36, 0.022), 0.010, 2)
    panel.box((0.0, 1.57, -0.372), (0.27, 0.31, 0.028), 0.012, 2)
    gauge.box((0.0, 1.64, -0.390), (0.17, 0.10, 0.012), 0.004, 2)
    gauge.box((0.0, 1.45, -0.390), (0.12, 0.030, 0.012), 0.004, 2)
    # Светящийся фонарь (Emission) под защитной клеткой.
    lamp.cyl((0.0, 2.43, 0.0), 0.20, 0.32, axis="Y", seg=8, radius2=0.17)
    lamp.cyl((0.0, 2.61, 0.0), 0.17, 0.10, axis="Y", seg=8, radius2=0.10)
    for k in range(4):
        a = math.radians(45 + k * 90); ca, sa = math.cos(a), math.sin(a)
        cage.box((ca * 0.222, 2.44, sa * 0.222), (0.036, 0.42, 0.036), 0.008, 2, rot=(0, -math.degrees(a), 0))
    cage.cyl((0.0, 2.64, 0.0), 0.155, 0.045, axis="Y", seg=8, radius2=0.09)
    cage.cyl((0.0, 2.70, 0.0), 0.11, 0.05, axis="Y", seg=8, radius2=0.055)
    # Антенна с противовесом и красным огоньком на конце.
    antenna.tube((0.16, 2.06, 0.12), (0.30, 3.14, 0.20), 0.024, 0.012, seg=5, cap=True)
    antenna.tube((-0.16, 2.06, -0.10), (-0.35, 2.84, -0.18), 0.020, 0.010, seg=5, cap=True)
    trim.cyl((0.16, 2.07, 0.12), 0.05, 0.08, axis="Y", seg=6)
    trim.cyl((-0.16, 2.07, -0.10), 0.045, 0.07, axis="Y", seg=6)
    tip.octa((0.30, 3.18, 0.20), (0.055, 0.10, 0.055))
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "RoadBeacon.fbx")); print("ROAD_BEACON", stats())

# =====================================================================================
# 5) POST TERMINAL — ретро-почтомат: основание, тумба, оранжевый корпус, экран, щель,
#    эмблема-конверт, антенна. Лицо — локальная -X (как старый Postbox). h ≈ 2.3 м.
# =====================================================================================
def build_post_terminal():
    scene, mats = reset_scene(); b = Builder(mats); b.empty("PostTerminal")
    base = b.mb("Base", "EnvMetalDark"); bolts = b.mb("Bolts", "EnvMetalSteel"); pedestal = b.mb("Pedestal", "EnvMetalSteel")
    body = b.mb("Body", "EnvOrangeEnamel"); trim = b.mb("BodyTrim", "EnvMetalDark"); roof = b.mb("Roof", "EnvMetalDark")
    panel = b.mb("FrontPanel", "EnvPlasticBeige"); disp = b.mb("Display", "EnvLampCyan"); lines = b.mb("DisplayLines", "EnvScreenDark")
    slot = b.mb("Slot", "EnvMetalDark"); led = b.mb("SlotLed", "EnvLampAmber"); stamp = b.mb("Stamp", "EnvConcrete")
    buttons = b.mb("Buttons", "EnvHazardYellow"); antenna = b.mb("Antenna", "EnvMetalSteel"); tip = b.mb("AntennaTip", "EnvLampCyan")
    vent = b.mb("SideVent", "EnvMetalDark")
    # Основание и болты.
    base.box((0.0, 0.14, 0.0), (1.06, 0.28, 1.06), 0.035, 3)
    for sx in (-1, 1):
        for sz in (-1, 1): bolts.cyl((sx * 0.41, 0.30, sz * 0.41), 0.055, 0.045, axis="Y", seg=8)
    # Тумба и поясок.
    pedestal.box((0.0, 0.60, 0.0), (0.66, 0.64, 0.60), 0.028, 2)
    trim.box((0.0, 0.94, 0.0), (0.74, 0.07, 0.66), 0.016, 2)
    # Оранжевый ретро-корпус с фасками и угловыми накладками.
    body.box((0.0, 1.30, 0.0), (0.78, 0.72, 0.68), 0.055, 3)
    for sx in (-1, 1):
        for sz in (-1, 1): trim.box((sx * 0.372, 1.30, sz * 0.322), (0.05, 0.62, 0.05), 0.014, 2)
    # Крыша с козырьком.
    roof.box((0.0, 1.715, 0.0), (0.94, 0.12, 0.82), 0.036, 3)
    roof.box((0.0, 1.80, 0.0), (0.74, 0.05, 0.64), 0.02, 2)
    roof.box((-0.45, 1.68, 0.0), (0.11, 0.055, 0.74), 0.022, 2)
    # Передняя панель (x ≈ -0.40, лицом в -X): бежевая вставка.
    panel.box((-0.398, 1.30, 0.0), (0.030, 0.56, 0.54), 0.012, 2)
    # Экран: тёмная рамка + бирюзовый дисплей + строки-глифы.
    trim.box((-0.412, 1.46, 0.0), (0.022, 0.25, 0.45), 0.008, 2)
    disp.box((-0.424, 1.46, 0.0), (0.012, 0.185, 0.375), 0.004, 2)
    lines.box((-0.432, 1.515, -0.055), (0.006, 0.020, 0.20), 0.002, 1)
    lines.box((-0.432, 1.458, 0.02), (0.006, 0.020, 0.24), 0.002, 1)
    lines.box((-0.432, 1.402, -0.03), (0.006, 0.020, 0.16), 0.002, 1)
    # Щель для писем с губкой и янтарным индикатором.
    slot.box((-0.420, 1.145, 0.0), (0.052, 0.095, 0.37), 0.015, 2)
    slot.box((-0.449, 1.145, 0.0), (0.012, 0.045, 0.30), 0.004, 2)
    led.box((-0.432, 1.232, 0.0), (0.012, 0.022, 0.10), 0.004, 2)
    # Три кнопки вызова.
    for k in range(3): buttons.box((-0.418, 1.035, -0.12 + k * 0.12), (0.024, 0.046, 0.07), 0.008, 2)
    # Эмблема-конверт на тумбе.
    stamp.box((-0.338, 0.62, 0.0), (0.022, 0.20, 0.34), 0.008, 2)
    stamp.box((-0.351, 0.655, 0.0), (0.010, 0.04, 0.20), 0.004, 1, rot=(0, 0, 0))
    # Боковые вентиляционные рёбра (справа) и служебная панель (сзади).
    for y in (1.15, 1.27, 1.39): vent.box((0.397, y, 0.0), (0.018, 0.035, 0.42), 0.006, 2)
    vent.box((0.399, 1.05, 0.0), (0.016, 0.26, 0.50), 0.022, 2)
    # Антенна с огоньком.
    antenna.tube((0.24, 1.76, 0.22), (0.28, 2.17, 0.25), 0.028, 0.016, seg=6, cap=True)
    trim.cyl((0.24, 1.77, 0.22), 0.05, 0.09, axis="Y", seg=6)
    tip.octa((0.28, 2.22, 0.25), (0.06, 0.09, 0.06))
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "PostTerminal.fbx")); print("POST_TERMINAL", stats())

# =====================================================================================
# 6) LOOT CRATE — ретро-контейнер для боковых точек лута: оранжевый корпус, бежевая
#    крышка, тёмный каркас, стальные замки, жёлтая маркировка, янтарный индикатор. h ≈ 0.7 м.
# =====================================================================================
def build_loot_crate():
    scene, mats = reset_scene(); b = Builder(mats); b.empty("LootCrate")
    body = b.mb("Body", "EnvOrangeEnamel"); lid = b.mb("Lid", "EnvPlasticBeige"); trim = b.mb("Trim", "EnvMetalDark")
    latch = b.mb("Latch", "EnvMetalSteel"); haz = b.mb("Hazard", "EnvHazardYellow"); glow = b.mb("Glow", "EnvLampAmber")
    label = b.mb("Label", "EnvScreenDark")
    # Корпус и крышка (лицом в -Z).
    body.box((0.0, 0.31, 0.0), (0.92, 0.46, 0.68), 0.040, 3)
    lid.box((0.0, 0.605, 0.0), (0.98, 0.14, 0.74), 0.040, 3)
    # Тёмный каркас: салазки, угловые стойки, верхние стяжки, боковые ручки.
    trim.box((0.0, 0.055, 0.0), (0.96, 0.09, 0.72), 0.020, 2)
    for sx in (-1, 1):
        for sz in (-1, 1): trim.box((sx * 0.435, 0.34, sz * 0.315), (0.06, 0.52, 0.06), 0.014, 2)
        trim.box((sx * 0.485, 0.42, 0.0), (0.035, 0.07, 0.26), 0.012, 2)
    for sz in (-1, 1): trim.box((0.0, 0.605, sz * 0.372), (1.0, 0.055, 0.032), 0.010, 2)
    # Передние замки-защёлки и ручка.
    latch.box((0.0, 0.52, -0.362), (0.14, 0.17, 0.038), 0.012, 2)
    latch.box((0.0, 0.455, -0.384), (0.23, 0.036, 0.026), 0.008, 2)
    for sx in (-1, 1): latch.box((sx * 0.27, 0.52, -0.360), (0.075, 0.13, 0.030), 0.010, 2)
    # Жёлтая маркировка спереди и сбоку, тёмная служебная табличка.
    haz.box((0.0, 0.28, -0.348), (0.46, 0.075, 0.014), 0.004, 2)
    haz.box((-0.466, 0.31, 0.0), (0.014, 0.075, 0.34), 0.004, 2)
    label.box((0.31, 0.30, -0.349), (0.17, 0.11, 0.012), 0.004, 2)
    # Янтарный индикатор на крышке спереди.
    glow.box((0.0, 0.625, -0.378), (0.24, 0.040, 0.014), 0.004, 2)
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "LootCrate.fbx")); print("LOOT_CRATE", stats())

build_alien_tree_01()
build_alien_tree_02()
build_crystal_vein_cluster()
build_road_beacon()
build_post_terminal()
build_loot_crate()
print("LUNAR_ENV_ALL_OK", OUT_DIR)
