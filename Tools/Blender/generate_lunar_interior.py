# -*- coding: utf-8 -*-
# v0.61: Переработанные сглаженные ретро-индустриальные модули салона Lunar Board в стиле Pacific Drive (80-е):
# Workbench (верстак с тисками, лампой, инструментами, ретро-терминалом), CrystalReactor (цилиндрическая установка
# со сферическими торцами, Bezier-кабелями, медными катушками, манометром и стеклянной колбой),
# DynamoCrank (+ дочерняя рукоятка CrankHandle), CassetteDeck (+ дочерняя крышка CassetteDoor),
# FuseBox (щиток) и PilotSeat (мягкое анатомическое кресло 80-х с прострочкой, подголовником на стойках и ремнями).
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_interior.py
# Сохраняются имена корней, пивотов (CrankHandle, CassetteDoor), материалов Interior* и общие габариты/якоря,
# чтобы LunarInteriorAssetSetup / LunarInteriorBinder / LunarInteriorAnimator продолжили работать без изменений логики.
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

def new_empty(scene, name, parent=None, loc_u=(0.0, 0.0, 0.0)):
    ob = bpy.data.objects.new(name, None); ob.empty_display_size = 0.12; scene.collection.objects.link(ob); ob.location = B(loc_u)
    if parent is not None: ob.parent = parent
    return ob

def rot3(rot): return C @ Euler((math.radians(rot[0]), math.radians(rot[1]), math.radians(rot[2])), "XYZ").to_matrix() @ CINV

class Builder:
    def __init__(self, mats):
        self.mats = mats; self.scene = bpy.context.scene; self.groups = {}; self.root = None; self.objects = []
    def mb(self, name, mat):
        key = (name, mat)
        if key not in self.groups: self.groups[key] = MB(name, mat, self.mats[mat], self.scene, self.root)
        return self.groups[key]
    def empty(self, name, parent=None, loc=(0.0, 0.0, 0.0)):
        ob = new_empty(self.scene, name, parent, loc)
        if parent is None and self.root is None: self.root = ob
        self.objects.append(ob)
        return ob
    def finish_all(self):
        for mb in self.groups.values(): mb.finish()
    # Bezier-кабель: кривая с bevel_depth, конвертируется в сглаженный меш; точки задаются в локальных осях parent.
    def tube(self, name, mat_name, points, radius, parent=None, resolution=8, bres=3):
        cu = bpy.data.curves.new(name + "_curve", "CURVE"); cu.dimensions = "3D"; cu.resolution_u = int(resolution)
        cu.bevel_depth = float(radius); cu.bevel_resolution = int(bres); cu.use_fill_caps = True
        sp = cu.splines.new("BEZIER"); sp.bezier_points.add(len(points) - 1)
        for i, p in enumerate(points):
            bp = sp.bezier_points[i]; bp.co = B(p); bp.handle_left_type = "AUTO"; bp.handle_right_type = "AUTO"
        ob = bpy.data.objects.new(name, cu); self.scene.collection.objects.link(ob); ob.data.materials.append(self.mats[mat_name])
        bpy.ops.object.select_all(action="DESELECT"); bpy.context.view_layer.objects.active = ob; ob.select_set(True)
        bpy.ops.object.convert(target="MESH"); ob = bpy.context.view_layer.objects.active
        ob.name = name; ob.data.name = name + "_mesh"
        for poly in ob.data.polygons: poly.use_smooth = True
        p = parent if parent is not None else self.root
        if p is not None: ob.parent = p; ob.matrix_parent_inverse = Matrix.Identity(4); ob.location = (0.0, 0.0, 0.0)
        self.objects.append(ob); return ob

class MB:
    def __init__(self, name, mat_name, mat, scene, parent=None, loc_u=(0.0, 0.0, 0.0)):
        self.name = name; self.mat = mat; self.scene = scene; self.parent = parent; self.loc_u = loc_u; self.verts = []; self.faces = []
    def _append(self, bverts, faces):
        base = len(self.verts); self.verts.extend([(v.x, v.y, v.z) for v in bverts]); self.faces.extend([tuple(base + i for i in f) for f in faces])
    def _emit_bm(self, bm, c, rot=(0.0, 0.0, 0.0), scale=(1.0, 1.0, 1.0)):
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.verts.ensure_lookup_table(); bm.verts.index_update(); idx = {v: i for i, v in enumerate(bm.verts)}
        RB = rot3(rot); cB = B(c); vv = []
        for v in bm.verts:
            p = Vector((v.co.x * scale[0], v.co.y * scale[1], v.co.z * scale[2])); vv.append(RB @ p + cB)
        ff = [tuple(idx[v] for v in f.verts) for f in bm.faces]; bm.free(); self._append(vv, ff)
    def box(self, c, size, bevel=0.0, seg=2, rot=(0.0, 0.0, 0.0)): # Скруглённый параллелепипед (фаска + мягкие рёбра)
        tb = bmesh.new(); bmesh.ops.create_cube(tb, size=1.0)
        for v in tb.verts: v.co.x *= size[0]; v.co.y *= size[1]; v.co.z *= size[2]
        if bevel > 0.0:
            tb.edges.ensure_lookup_table(); tb.edges.index_update(); bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(min(bevel, min(size) * 0.45)), segments=max(1, int(seg)), affect="EDGES", clamp_overlap=True)
        self._emit_bm(tb, c, rot)
    def blob(self, c, size, power=3.2, su=24, sv=14, rot=(0.0, 0.0, 0.0)): # Суперэллипсоид (мягкая пухлая форма: подушки, литые корпуса, баллоны)
        tb = bmesh.new(); p = float(power); rings = max(4, int(sv)); segs = max(6, int(su)); ex = 2.0 / p
        def sp(x): return math.copysign(abs(x) ** ex, x) if abs(x) > 1e-9 else 0.0
        pole_lo = tb.verts.new((0.0, -0.5, 0.0)); pole_hi = tb.verts.new((0.0, 0.5, 0.0)); grid = [] # Полюса по Y.
        for r in range(1, rings):
            v = -math.pi * 0.5 + math.pi * r / rings; cv = math.cos(v); svv = math.sin(v); row = []
            for s in range(segs):
                u = 2.0 * math.pi * s / segs; cu = math.cos(u); suu = math.sin(u)
                row.append(tb.verts.new((sp(cv) * sp(cu) * 0.5, sp(svv) * 0.5, sp(cv) * sp(suu) * 0.5)))
            grid.append(row)
        for s in range(segs): # Нижний и верхний веера.
            s2 = (s + 1) % segs; tb.faces.new((pole_lo, grid[0][s], grid[0][s2])); tb.faces.new((pole_hi, grid[-1][s2], grid[-1][s]))
        for r in range(len(grid) - 1):
            for s in range(segs):
                s2 = (s + 1) % segs; tb.faces.new((grid[r][s], grid[r][s2], grid[r + 1][s2], grid[r + 1][s]))
        self._emit_bm(tb, c, rot, (size[0], size[1], size[2]))
    def sphere(self, c, radius, seg=16, rings=10, scale=(1.0, 1.0, 1.0), rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new(); bmesh.ops.create_uvsphere(tb, u_segments=int(seg), v_segments=int(rings), radius=float(radius)); self._emit_bm(tb, c, rot, scale)
    def cyl(self, c, radius, length, axis="Y", seg=20, cap=True, radius2=None, rot=(0.0, 0.0, 0.0), scale=(1.0, 1.0, 1.0)):
        tb = bmesh.new(); r2 = radius if radius2 is None else radius2
        bmesh.ops.create_cone(tb, cap_ends=bool(cap), cap_tris=False, segments=int(seg), radius1=float(radius), radius2=float(r2), depth=float(length))
        # Коническая ось по умолчанию Z; переводим в X/Y/Z (как в v0.44 — без изменения конвенции).
        axisB = {"X": Matrix.Rotation(math.radians(90.0), 3, "Y"), "Y": Matrix.Rotation(math.radians(-90.0), 3, "X"), "Z": None}[axis]
        if axisB is not None:
            for v in tb.verts: v.co = axisB @ v.co
        self._emit_bm(tb, c, rot, scale)
    def lathe(self, c, profile, axis="Y", seg=28, rot=(0.0, 0.0, 0.0), scale=(1.0, 1.0, 1.0)): # Тело вращения по профилю [(radius, height), ...] вокруг Y
        tb = bmesh.new(); rows = []
        for (r, h) in profile:
            row = []
            if r <= 1e-6:
                row.append(tb.verts.new((0.0, h, 0.0)))
            else:
                for s in range(seg):
                    a = 2.0 * math.pi * s / seg; row.append(tb.verts.new((math.cos(a) * r, h, math.sin(a) * r)))
            rows.append(row)
        for i in range(len(rows) - 1):
            a = rows[i]; b = rows[i + 1]
            for s in range(seg):
                s2 = (s + 1) % seg
                if len(a) == 1 and len(b) == 1: continue
                if len(a) == 1: tb.faces.new((a[0], b[s], b[s2]))
                elif len(b) == 1: tb.faces.new((a[s], a[s2], b[0]))
                else: tb.faces.new((a[s], a[s2], b[s2], b[s]))
        axisB = {"Y": None, "X": Matrix.Rotation(math.radians(90.0), 3, "Y"), "Z": Matrix.Rotation(math.radians(-90.0), 3, "X")}[axis]
        if axisB is not None:
            for v in tb.verts: v.co = axisB @ v.co
        self._emit_bm(tb, c, rot, scale)
    def torus(self, c, major_r, minor_r, axis="Y", major_seg=24, minor_seg=10, scale=(1.0, 1.0, 1.0), rot=(0.0, 0.0, 0.0), arc=1.0, start=0.0):
        verts = []; faces = []; seg = max(3, int(major_seg * arc)) if arc < 0.999 else major_seg
        for i in range(seg if arc < 0.999 else major_seg):
            a = 2.0 * math.pi * i / major_seg if arc >= 0.999 else (start + 2.0 * math.pi * arc * i / seg)
            for j in range(minor_seg):
                b = 2.0 * math.pi * j / minor_seg; rad = major_r + minor_r * math.cos(b)
                if axis == "X": p = (minor_r * math.sin(b) * scale[0], rad * math.cos(a) * scale[1], rad * math.sin(a) * scale[2])
                elif axis == "Y": p = (rad * math.cos(a) * scale[0], minor_r * math.sin(b) * scale[1], rad * math.sin(a) * scale[2])
                else: p = (rad * math.cos(a) * scale[0], rad * math.sin(a) * scale[1], minor_r * math.sin(b) * scale[2])
                verts.append((p[0] + c[0], p[1] + c[1], p[2] + c[2]))
        rings_n = minor_seg; cnt = major_seg if arc >= 0.999 else seg
        for i in range(cnt if arc >= 0.999 else cnt - 1):
            ni = (i + 1) % cnt
            for j in range(rings_n):
                a0 = i * rings_n + j; a1 = i * rings_n + (j + 1) % rings_n; b0 = ni * rings_n + j; b1 = ni * rings_n + (j + 1) % rings_n; faces.append((a0, b0, b1, a1))
        vv = [B(v) for v in verts]
        # Нормали тора: пересобираем через bmesh для корректной ориентации.
        tb = bmesh.new(); bv = [tb.verts.new(v) for v in vv]
        for f in faces:
            try: tb.faces.new([bv[i] for i in f])
            except Exception: pass
        bmesh.ops.recalc_face_normals(tb, faces=tb.faces); tb.verts.ensure_lookup_table(); idx = {v: i for i, v in enumerate(tb.verts)}
        self._append([v.co.copy() for v in tb.verts], [tuple(idx[v] for v in f.verts) for f in tb.faces]); tb.free()
    def capsule(self, a, b, radius, seg=14, rot=(0.0, 0.0, 0.0)): # Капсула между произвольными точками a и b (Unity-оси)
        a = Vector(a); b = Vector(b); d = b - a; ln = d.length; dn = d.normalized() if ln > 1e-6 else Vector((0.0, 1.0, 0.0))
        ref = Vector((0.0, 0.0, 1.0)) if abs(dn.z) < 0.9 else Vector((1.0, 0.0, 0.0)); u = dn.cross(ref).normalized(); v = dn.cross(u).normalized()
        tb = bmesh.new(); rings_n = max(6, int(seg)); verts = []
        for yy in (-ln * 0.5, ln * 0.5): # Два торца цилиндра.
            for s in range(rings_n):
                ang = 2.0 * math.pi * s / rings_n; p = a + dn * (yy + ln * 0.5) + u * (math.cos(ang) * radius) + v * (math.sin(ang) * radius); verts.append(tb.verts.new(B(p)))
        for s in range(rings_n):
            s2 = (s + 1) % rings_n; tb.faces.new((verts[s], verts[s2], verts[rings_n + s2], verts[rings_n + s]))
        try: tb.faces.new([verts[s] for s in reversed(range(rings_n))]); tb.faces.new([verts[rings_n + s] for s in range(rings_n)])
        except Exception: pass
        self._emit_bm(tb, (0.0, 0.0, 0.0), (0.0, 0.0, 0.0), (1.0, 1.0, 1.0)); self.sphere(a, radius, seg, max(6, seg // 2), rot=rot); self.sphere(b, radius, seg, max(6, seg // 2), rot=rot)
    def rivets(self, points, radius, seg=8, rings=5, mat=None): # Мелкие заклёпки/болты (шар срезанный)
        for p in points: self.sphere(p, radius, seg, rings, (1.0, 1.0, 0.55))
    def finish(self):
        if not self.verts: return None
        me = bpy.data.meshes.new(self.name + "_mesh"); me.from_pydata(self.verts, [], self.faces); me.update(); me.materials.append(self.mat)
        for p in me.polygons: p.use_smooth = True
        try: me.set_sharp_from_angle(angle=math.radians(46.0))
        except Exception: pass
        ob = bpy.data.objects.new(self.name, me); self.scene.collection.objects.link(ob)
        ob.location = B(self.loc_u)
        if self.parent is not None: ob.parent = self.parent
        return ob

def export_fbx(filepath):
    # Мягкие нормали: Weighted Normal modifier (применяется при экспорте use_mesh_modifiers=True).
    for ob in list(bpy.context.scene.objects):
        if ob.type == "MESH":
            for p in ob.data.polygons: p.use_smooth = True
            if not any(m.type == "WEIGHTED_NORMAL" for m in ob.modifiers):
                try:
                    mod = ob.modifiers.new("WeightedNormals", "WEIGHTED_NORMAL"); mod.keep_sharp = True; mod.weight = 60
                except Exception: pass
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(filepath=filepath, use_selection=False, object_types={"MESH", "EMPTY"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
        bake_space_transform=False, use_mesh_modifiers=True, mesh_smooth_type="FACE", add_leaf_bones=False,
        path_mode="AUTO", embed_textures=False)
    print("LUNAR_INTERIOR_FBX_OK", os.path.basename(filepath), "objects=", len([o for o in bpy.context.scene.objects if o.type in ("MESH", "EMPTY")]))

def bolt_ring(mb, cx, cy, cz, radius, count, bolt_r=0.012, plane="XZ", start=0.0, mat_scale=(1.0, 1.0, 0.55)):
    for i in range(count):
        a = start + 2.0 * math.pi * i / count
        if plane == "XZ": p = (cx + math.cos(a) * radius, cy, cz + math.sin(a) * radius)
        elif plane == "YZ": p = (cx, cy + math.cos(a) * radius, cz + math.sin(a) * radius)
        else: p = (cx + math.cos(a) * radius, cy + math.sin(a) * radius, cz)
        mb.sphere(p, bolt_r, 8, 5, mat_scale)

def knob(mb_body, mb_grip, mb_cap, c, radius, depth, axis="X", seg=18): # Круглая ручка с накаткой (80-е)
    mb_body.cyl(c, radius, depth, axis=axis, seg=seg)
    # Накатанный обод: 12 мелких рёбер по окружности.
    for k in range(12):
        a = 2.0 * math.pi * k / 12.0; dx = 0.0; dy = 0.0; dz = 0.0
        if axis == "X": dy = math.cos(a) * radius; dz = math.sin(a) * radius
        elif axis == "Y": dx = math.cos(a) * radius; dz = math.sin(a) * radius
        else: dx = math.cos(a) * radius; dy = math.sin(a) * radius
        off = 0.0
        if axis == "X": off = depth * 0.45; mb_grip.cyl((c[0] + (off if mg_sign(depth) > 0 else -off) * 1.0, c[1] + dy, c[2] + dz), 0.0045, depth * 0.9, axis="X", seg=6)
        elif axis == "Y": off = depth * 0.45; mb_grip.cyl((c[0] + dx, c[1] + (off if mg_sign(depth) > 0 else -off), c[2] + dz), 0.0045, depth * 0.9, axis="Y", seg=6)
        else: off = depth * 0.45; mb_grip.cyl((c[0] + dx, c[1] + dy, c[2] + (off if mg_sign(depth) > 0 else -off)), 0.0045, depth * 0.9, axis="Z", seg=6)
def mg_sign(v): return 1.0 if v >= 0 else -1.0

# =====================================================================================
# 1) WORKBENCH.fbx — верстак с тисками, шарнирной лампой, инструментами и ретро-терминалом
# =====================================================================================
def build_workbench():
    scene, mats = reset_scene(); b = Builder(mats); root = b.empty("Workbench")
    dark = b.mb("WB_MetalDark", "InteriorMetalDark"); mid = b.mb("WB_MetalMid", "InteriorMetalMid"); steel = b.mb("WB_Steel", "InteriorSteel")
    beige = b.mb("WB_PlasticBeige", "InteriorPlasticBeige"); olive = b.mb("WB_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("WB_Rubber", "InteriorRubber")
    screen = b.mb("WB_ScreenWarm", "InteriorScreenWarm"); amber = b.mb("WB_AmberGlow", "InteriorAmberGlow"); dim = b.mb("WB_AmberDim", "InteriorAmberDim")
    haz = b.mb("WB_Hazard", "InteriorHazardYellow"); copper = b.mb("WB_Copper", "InteriorCopper"); glass = b.mb("WB_Glass", "InteriorGlass"); red = b.mb("WB_Red", "InteriorRed")
    # --- Ножки-капсулы с резиновыми подушками и рама ---
    for sx in (-1, 1):
        for sz in (-1, 1):
            rubber.cyl((sx * 0.19, 0.02, sz * 0.54), 0.036, 0.04, axis="Y", seg=16)
            steel.cyl((sx * 0.19, 0.21, sz * 0.54), 0.028, 0.38, axis="Y", seg=14)
    steel.box((0.0, 0.10, -0.54), (0.40, 0.04, 0.04), 0.018, 2); steel.box((0.0, 0.10, 0.54), (0.40, 0.04, 0.04), 0.018, 2)
    steel.box((0.0, 0.16, 0.0), (0.38, 0.035, 1.04), 0.016, 2)
    # --- Тумба с ящиками слева (z -0.54…-0.02): скруглённый корпус, 3 пухлых бежевых ящика, ручки-скобы ---
    dark.box((0.0, 0.44, -0.29), (0.44, 0.62, 0.52), 0.045, 4)
    mid.box((-0.225, 0.44, -0.29), (0.02, 0.54, 0.44), 0.04, 3)
    for d in range(3):
        dy = 0.27 + d * 0.205
        beige.blob((-0.246, dy, -0.29), (0.045, 0.175, 0.44), 3.6, 18, 10) # Пухлый ящик.
        steel.cyl((-0.285, dy + 0.045, -0.44), 0.012, 0.10, axis="Z", seg=10); steel.cyl((-0.285, dy + 0.045, -0.14), 0.012, 0.10, axis="Z", seg=10); steel.capsule((-0.292, dy + 0.045, -0.45), (-0.292, dy + 0.045, -0.13), 0.014) # Скоба-ручка.
        haz.box((-0.272, dy + 0.005, -0.49), (0.014, 0.042, 0.055), 0.008, 2) # Жёлтая бирка.
        steel.rivets([(-0.246, dy + 0.065, -0.495), (-0.246, dy + 0.065, -0.085), (-0.246, dy - 0.065, -0.495), (-0.246, dy - 0.065, -0.085)], 0.009, 8, 5)
    # --- Открытая ниша справа: оливковая перегородка, пузатая канистра/термос, ящик для инструментов ---
    olive.box((0.0, 0.44, 0.175), (0.42, 0.62, 0.035), 0.03, 3)
    amber_body = b.mb("WB_Canister", "InteriorAmberDim"); amber_body.blob((-0.16, 0.42, 0.32), (0.24, 0.34, 0.22), 3.2, 20, 12); steel.cyl((-0.16, 0.60, 0.32), 0.045, 0.055, axis="Y", seg=14); rubber.cyl((-0.16, 0.64, 0.32), 0.020, 0.03, axis="Y", seg=10); haz.box((-0.272, 0.42, 0.32), (0.012, 0.12, 0.10), 0.02, 2)
    beige.blob((-0.13, 0.16, 0.47), (0.26, 0.11, 0.20), 3.8, 20, 10); steel.capsule((-0.13, 0.23, 0.38), (-0.13, 0.23, 0.56), 0.012); steel.box((-0.13, 0.20, 0.47), (0.06, 0.025, 0.03), 0.008, 2)
    # --- Столешница: толстая стальная плита с мягким скруглением и резиновым ковриком ---
    steel.blob((0.0, 0.805, 0.0), (0.56, 0.075, 1.26), 4.8, 32, 10) # Скруглённая плита.
    dark.box((0.0, 0.765, 0.0), (0.50, 0.03, 1.18), 0.025, 3)
    rubber.blob((0.0, 0.845, -0.05), (0.40, 0.012, 0.78), 5.0, 28, 6) # Антистатический коврик.
    for k in range(7): rubber.box((0.0, 0.852, -0.37 + k * 0.107), (0.36, 0.004, 0.012), 0.004, 2) # Разметка коврика.
    for k in range(8): # Жёлто-чёрная сигнальная окантовка передней кромки (-X).
        mat = haz if k % 2 == 0 else rubber; mat.box((-0.278, 0.822, -0.54 + k * 0.154), (0.016, 0.036, 0.14), 0.015, 2, rot=(0, 0, 24))
    steel.rivets([(-0.24, 0.842, -0.60), (-0.24, 0.842, 0.60), (0.24, 0.842, -0.60), (0.24, 0.842, 0.60)], 0.013, 10, 6)
    # --- Тиски справа на столешнице: поворотное основание, губки, винт с воротком ---
    steel.cyl((0.10, 0.885, 0.36), 0.075, 0.045, axis="Y", seg=20); dark.blob((0.10, 0.93, 0.36), (0.13, 0.075, 0.15), 4.0, 20, 10); steel.blob((0.02, 0.955, 0.36), (0.045, 0.095, 0.16), 4.2, 18, 10); steel.blob((0.18, 0.955, 0.36), (0.045, 0.095, 0.16), 4.2, 18, 10) # Губки.
    steel.cyl((0.18, 0.955, 0.36), 0.022, 0.26, axis="X", seg=14); copper.cyl((0.32, 0.955, 0.36), 0.026, 0.03, axis="X", seg=14); steel.capsule((0.32, 0.955, 0.26), (0.32, 0.955, 0.46), 0.012) # Винт и вороток.
    # --- Шарнирная лампа (слева сзади): основание, два колена, пружины, плафон, тёплая лампа ---
    dark.cyl((0.14, 0.87, -0.42), 0.075, 0.045, axis="Y", seg=20); steel.cyl((0.14, 0.92, -0.42), 0.025, 0.10, axis="Y", seg=12); steel.sphere((0.14, 0.97, -0.42), 0.035, 12, 8)
    a1 = (0.14, 0.97, -0.42); a2 = (0.08, 1.26, -0.28); a3 = (0.00, 1.12, 0.02) # Точки колен.
    steel.cyl(((a1[0] + a2[0]) * 0.5, (a1[1] + a2[1]) * 0.5, (a1[2] + a2[2]) * 0.5), 0.016, 0.33, axis="Y", seg=12, rot=(math.degrees(math.atan2(a2[2] - a1[2], a2[1] - a1[1])), 0, 0)) # Нижнее колено.
    steel.sphere(a2, 0.038, 12, 8); steel.cyl(((a2[0] + a3[0]) * 0.5, (a2[1] + a3[1]) * 0.5, (a2[2] + a3[2]) * 0.5), 0.015, 0.31, axis="Y", seg=12, rot=(math.degrees(math.atan2(a3[2] - a2[2], a3[1] - a2[1])), 0, 0)) # Верхнее колено.
    for k in range(6): steel.torus((a1[0] + (a2[0] - a1[0]) * 0.3, a1[1] + (a2[1] - a1[1]) * 0.3, a1[2] + (a2[2] - a1[2]) * 0.3 + k * 0.012), 0.020, 0.005, axis="X", major_seg=10, minor_seg=5) # Пружина.
    beige.cyl((0.00, 1.075, 0.07), 0.095, 0.11, axis="Y", seg=20, radius2=0.035); amber.sphere((0.00, 1.01, 0.075), 0.038, 12, 8); dark.cyl((0.00, 1.12, 0.04), 0.035, 0.07, axis="Y", seg=12)
    # --- Ретро-терминал на столешнице (z слева-сзади): пузатый корпус, выпуклый экран, клавиатура, вентиляция ---
    term_c = (0.06, 0.98, -0.10)
    beige.blob(term_c, (0.30, 0.29, 0.34), 3.4, 24, 14); dark.blob((term_c[0] - 0.135, term_c[1] + 0.015, term_c[2]), (0.035, 0.21, 0.26), 3.2, 20, 12) # Лицевая рамка.
    glass.blob((term_c[0] - 0.158, term_c[1] + 0.035, term_c[2]), (0.025, 0.145, 0.20), 2.8, 20, 12); screen.blob((term_c[0] - 0.150, term_c[1] + 0.035, term_c[2]), (0.022, 0.125, 0.175), 2.8, 20, 12)
    for k in range(3): amber.box((term_c[0] - 0.163, term_c[1] + 0.075 - k * 0.038, term_c[2] - 0.02 + k * 0.012), (0.006, 0.012, 0.10 - k * 0.02), 0.004, 2) # Строки на экране.
    for k in range(6): dark.box((term_c[0] + 0.02, term_c[1] + 0.14, term_c[2] - 0.11 + k * 0.044), (0.14, 0.012, 0.016), 0.005, 2) # Вентиляция сверху.
    beige.blob((-0.085, 0.875, -0.10), (0.24, 0.045, 0.32), 4.0, 22, 8) # Основание клавиатуры.
    for r in range(3):
        for c in range(7):
            mat = haz if (r == 1 and c == 6) else (steel if r == 2 else beige); mat.box((-0.085, 0.902, -0.225 + c * 0.041), (0.028, 0.016, 0.030), 0.009, 2); # Клавиши.
            if r < 2: mat.box((-0.125 + r * 0.04, 0.902, -0.225 + c * 0.041), (0.028, 0.016, 0.030), 0.009, 2)
    # --- Инструментальная панель на заднем борту (+X): рейка, гаечные ключи, отвёртки, молоток ---
    mid.box((0.245, 0.96, 0.02), (0.025, 0.20, 0.94), 0.02, 3)
    for k in range(5): # Отвёртки/ключи.
        zz = -0.34 + k * 0.16; steel.cyl((0.228, 1.02, zz), 0.012, 0.16, axis="Y", seg=10); beige.cyl((0.228, 0.93, zz), 0.022, 0.08, axis="Y", seg=12)
        steel.torus((0.228, 1.115, zz), 0.028, 0.008, axis="X", major_seg=14, minor_seg=6)
    haz.sphere((0.228, 0.90, 0.36), 0.032, 12, 8); dark.cyl((0.228, 1.0, 0.36), 0.018, 0.22, axis="Y", seg=12); steel.blob((0.228, 1.09, 0.36), (0.05, 0.085, 0.17), 3.6, 16, 8) # Молоток.
    # --- Кабели (Bezier): питание терминала к розетке, лампа, сетевой удлинитель ---
    b.tube("WB_CableTerminal", "InteriorRubber", [(0.16, 0.90, 0.02), (0.24, 0.96, 0.08), (0.27, 0.68, 0.14), (0.26, 0.25, 0.20)], 0.012)
    b.tube("WB_CableLamp", "InteriorRubber", [(0.14, 0.88, -0.42), (0.21, 0.78, -0.44), (0.25, 0.55, -0.34), (0.24, 0.30, -0.22)], 0.010)
    b.tube("WB_CableVise", "InteriorCopper", [(0.27, 0.95, 0.36), (0.30, 0.88, 0.32), (0.29, 0.80, 0.18), (0.26, 0.72, 0.10)], 0.008)
    dark.box((0.26, 0.86, 0.18), (0.03, 0.06, 0.16), 0.012, 2); haz.box((0.278, 0.86, 0.18), (0.008, 0.04, 0.12), 0.006, 2) # Розетка/удлинитель.
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "Workbench.fbx"))

# =====================================================================================
# 2) CRYSTALREACTOR.fbx — цилиндрическая установка со сферическими торцами, Bezier-кабелями, катушками, манометром и колбой
# =====================================================================================
def build_crystal_reactor():
    scene, mats = reset_scene(); b = Builder(mats); root = b.empty("CrystalReactor")
    dark = b.mb("CR_MetalDark", "InteriorMetalDark"); mid = b.mb("CR_MetalMid", "InteriorMetalMid"); steel = b.mb("CR_Steel", "InteriorSteel")
    beige = b.mb("CR_PlasticBeige", "InteriorPlasticBeige"); olive = b.mb("CR_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("CR_Rubber", "InteriorRubber")
    copper = b.mb("CR_Copper", "InteriorCopper"); glass = b.mb("CR_Glass", "InteriorGlass"); amber = b.mb("CR_AmberGlow", "InteriorAmberGlow")
    screen = b.mb("CR_ScreenWarm", "InteriorScreenWarm"); haz = b.mb("CR_Hazard", "InteriorHazardYellow"); dial = b.mb("CR_DialDark", "InteriorDialDark"); red = b.mb("CR_Red", "InteriorRed"); dim = b.mb("CR_AmberDim", "InteriorAmberDim")
    # --- Основание: округлый ступенчатый постамент с резиновыми подушками и сигнальным кантом ---
    rubber.blob((0.0, 0.02, 0.02), (0.46, 0.05, 0.60), 3.2, 24, 8)
    dark.lathe((0.0, 0.03, 0.06), [(0.0, 0.0), (0.29, 0.0), (0.31, 0.03), (0.31, 0.10), (0.29, 0.135), (0.0, 0.135)], axis="Y", seg=32, scale=(0.95, 1.0, 1.22))
    haz.lathe((0.0, 0.10, 0.06), [(0.30, 0.0), (0.312, 0.0), (0.312, 0.028), (0.30, 0.028)], axis="Y", seg=32, scale=(0.95, 1.0, 1.22))
    bolt_ring(steel, 0.0, 0.125, 0.06, 0.285, 12, 0.010, "XZ"); # Болты по кругу.
    # --- Главный цилиндрический корпус со сферическими/скруглёнными торцами ---
    hull = [(0.0, 0.16), (0.15, 0.16), (0.215, 0.205), (0.235, 0.30), (0.235, 0.68), (0.215, 0.775), (0.15, 0.83), (0.0, 0.845)] # Скруглённый цилиндр (сферические торцы).
    dark.lathe((0.0, 0.0, 0.07), hull, axis="Y", seg=36, scale=(1.0, 1.0, 0.92))
    # Опорные стальные обручи и рёбра охлаждения.
    for yy in (0.30, 0.49, 0.68):
        steel.torus((0.0, yy, 0.07), 0.236, 0.014, axis="Y", major_seg=32, minor_seg=7, scale=(1.0, 1.0, 0.92))
    for k in range(3): dark.torus((0.0, 0.39 + k * 0.085, 0.07), 0.242, 0.008, axis="Y", major_seg=32, minor_seg=6, scale=(1.0, 1.0, 0.92)) # Рёбра.
    # --- Передняя панель (z -0.16…-0.25): оливковая плита с тёплым мини-экраном, лампами и тумблерами ---
    olive.blob((0.0, 0.345, -0.175), (0.34, 0.26, 0.05), 4.0, 22, 10); mid.blob((0.0, 0.345, -0.195), (0.28, 0.20, 0.035), 4.0, 22, 10)
    dark.blob((0.055, 0.375, -0.208), (0.17, 0.13, 0.04), 3.8, 20, 10); screen.blob((0.055, 0.375, -0.222), (0.125, 0.088, 0.03), 3.0, 20, 10)
    amber.box((0.045, 0.398, -0.238), (0.070, 0.008, 0.006), 0.003, 2); amber.box((0.055, 0.375, -0.238), (0.095, 0.008, 0.006), 0.003, 2); dim.box((0.040, 0.352, -0.238), (0.060, 0.008, 0.006), 0.003, 2)
    for k in range(3): steel.cyl((-0.115 + k * 0.042, 0.405, -0.205), 0.018, 0.025, axis="Z", seg=14); (amber if k < 2 else red).sphere((-0.115 + k * 0.042, 0.405, -0.224), 0.013, 12, 8) # Индикаторы.
    steel.cyl((-0.125, 0.335, -0.205), 0.024, 0.03, axis="Z", seg=16); beige.cyl((-0.125, 0.335, -0.228), 0.018, 0.02, axis="Z", seg=16); steel.box((-0.125, 0.352, -0.225), (0.012, 0.03, 0.012), 0.005, 2) # Тумблер.
    knob(dark, beige, steel, (-0.08, 0.325, -0.205), 0.024, 0.035, "Z")
    # --- Боковые медные катушки на сердечниках (слева/справа) + верхний трансформатор ---
    for side in (-1.0, 1.0):
        steel.cyl((side * 0.232, 0.56, 0.07), 0.062, 0.34, axis="Y", seg=20); steel.cyl((side * 0.232, 0.735, 0.07), 0.082, 0.035, axis="Y", seg=20); steel.cyl((side * 0.232, 0.385, 0.07), 0.082, 0.035, axis="Y", seg=20)
        for k in range(6): copper.torus((side * 0.232, 0.435 + k * 0.050, 0.07), 0.074, 0.019, axis="Y", major_seg=22, minor_seg=8) # Обмотка.
        copper.blob((side * 0.262, 0.56, 0.07), (0.040, 0.24, 0.10), 4.0, 18, 8) # Шина (компактнее — проход свободен).
        b.tube(f"CR_CoilCable_{'L' if side < 0 else 'R'}", "InteriorCopper", [(side * 0.232, 0.74, 0.07), (side * 0.23, 0.84, 0.05), (side * 0.14, 0.88, 0.02), (side * 0.05, 0.86, -0.02)], 0.016) # Медный вывод к трансформатору.
    # Верхний трансформаторный блок.
    mid.blob((0.0, 0.875, 0.07), (0.34, 0.12, 0.30), 4.0, 22, 10)
    for sx in (-1, 1): copper.torus((sx * 0.095, 0.875, 0.07), 0.075, 0.021, axis="Y", major_seg=20, minor_seg=8); steel.cyl((sx * 0.095, 0.875, 0.07), 0.078, 0.04, axis="Y", seg=18) # Катушки.
    # --- Стеклянная колба (вокруг существующего CrystalCore в (0, 0.55, -0.35)): цилиндр + сферические торцы и зажимы ---
    chamber = (0.0, 0.55, -0.35)
    glass.cyl((chamber[0], chamber[1], chamber[2]), 0.134, 0.52, axis="Y", seg=28)
    glass.sphere((chamber[0], chamber[1] + 0.26, chamber[2]), 0.134, 24, 12, (1.0, 0.55, 1.0)); glass.sphere((chamber[0], chamber[1] - 0.26, chamber[2]), 0.134, 24, 12, (1.0, 0.55, 1.0)) # Сферические торцы колбы.
    steel.lathe((chamber[0], chamber[1] + 0.285, chamber[2]), [(0.0, 0.0), (0.13, 0.0), (0.155, 0.02), (0.158, 0.055), (0.140, 0.075), (0.0, 0.085)], axis="Y", seg=28) # Верхний сферический зажим.
    steel.lathe((chamber[0], chamber[1] - 0.30, chamber[2]), [(0.0, 0.0), (0.13, 0.0), (0.155, 0.02), (0.158, 0.055), (0.140, 0.075), (0.0, 0.085)], axis="Y", seg=28) # Нижний зажим.
    steel.torus((chamber[0], chamber[1] + 0.235, chamber[2]), 0.136, 0.018, axis="Y", major_seg=28, minor_seg=8); steel.torus((chamber[0], chamber[1] - 0.235, chamber[2]), 0.136, 0.018, axis="Y", major_seg=28, minor_seg=8)
    for k in range(3): # Три дугообразных защитных прутка вокруг колбы (спереди).
        ang = math.radians(-50 + k * 50); px = math.sin(ang) * 0.148; pz = chamber[2] - math.cos(ang) * 0.148
        steel.cyl((px, chamber[1], pz), 0.009, 0.52, axis="Y", seg=8)
    steel.box((0.0, chamber[1], chamber[2] - 0.152), (0.050, 0.44, 0.018), 0.009, 2); copper.cyl((0.0, chamber[1] + 0.28, chamber[2]), 0.022, 0.08, axis="Y", seg=12); amber.sphere((0.0, chamber[1] + 0.32, chamber[2]), 0.024, 14, 8)
    # --- Манометр (справа сверху на корпусе, лицом в салон -Z): хромированный безель, шкала, стрелка, стеклянная линза ---
    gp = (0.20, 0.775, -0.10)
    dark.cyl(gp, 0.088, 0.045, axis="Z", seg=26); steel.torus((gp[0], gp[1], gp[2] - 0.030), 0.080, 0.012, axis="Z", major_seg=28, minor_seg=8)
    dial.cyl((gp[0], gp[1], gp[2] - 0.028), 0.068, 0.01, axis="Z", seg=26); glass.sphere((gp[0], gp[1], gp[2] - 0.036), 0.066, 22, 10, (1.0, 1.0, 0.22))
    for k in range(9):
        ang = math.radians(-125 + k * 31.25); rr = 0.056 if k % 2 == 0 else 0.048
        amber.box((gp[0] + math.sin(ang) * rr, gp[1] + math.cos(ang) * rr, gp[2] - 0.036), (0.006, 0.014, 0.004), 0.002, 2, rot=(0, 0, math.degrees(ang)))
    beige.box((gp[0] + 0.014, gp[1] + 0.016, gp[2] - 0.040), (0.007, 0.058, 0.005), 0.002, 2, rot=(0, 0, -28)); steel.cyl((gp[0], gp[1], gp[2] - 0.044), 0.011, 0.012, axis="Z", seg=10)
    b.tube("CR_GaugePipe", "InteriorCopper", [(gp[0], gp[1] + 0.075, gp[2] + 0.01), (gp[0] + 0.02, gp[1] + 0.12, gp[2] + 0.03), (0.16, gp[1] + 0.10, 0.02), (0.12, 0.86, 0.04)], 0.011) # Трубка к корпусу.
    # --- Толстые гибкие кабели (Bezier Curves): от катушек/трансформатора к колбе, щитку и полу ---
    b.tube("CR_Cable_TopL", "InteriorRubber", [(-0.11, 0.90, -0.02), (-0.15, 0.89, -0.20), (-0.10, 0.86, -0.33), (-0.03, 0.84, -0.35)], 0.026)
    b.tube("CR_Cable_TopR", "InteriorRubber", [(0.11, 0.90, -0.02), (0.15, 0.89, -0.20), (0.10, 0.86, -0.33), (0.03, 0.84, -0.35)], 0.026)
    b.tube("CR_Cable_BaseL", "InteriorRubber", [(-0.16, 0.24, -0.19), (-0.22, 0.19, -0.24), (-0.24, 0.09, -0.28), (-0.20, 0.025, -0.30)], 0.024)
    b.tube("CR_Cable_BaseR", "InteriorRubber", [(0.16, 0.24, -0.19), (0.22, 0.19, -0.24), (0.24, 0.09, -0.28), (0.20, 0.025, -0.30)], 0.024)
    b.tube("CR_Cable_Wall", "InteriorRubber", [(0.235, 0.42, 0.12), (0.275, 0.46, 0.20), (0.285, 0.52, 0.26), (0.25, 0.58, 0.30)], 0.022)
    for cx in (-0.16, 0.16): rubber.torus((cx, 0.25, -0.19), 0.027, 0.009, axis="Z", major_seg=14, minor_seg=6) # Хомуты кабелей.
    # --- Задняя монтажная рама с фланцами и болтами ---
    mid.box((0.0, 0.50, 0.295), (0.42, 0.86, 0.04), 0.035, 4); dark.box((0.0, 0.50, 0.315), (0.34, 0.76, 0.03), 0.03, 3)
    steel.rivets([(-0.185, 0.13, 0.275), (0.185, 0.13, 0.275), (-0.185, 0.87, 0.275), (0.185, 0.87, 0.275), (0.0, 0.92, 0.275)], 0.015, 10, 6)
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "CrystalReactor.fbx"))

# =====================================================================================
# 3) DYNAMOCRANK.fbx — настенная динамо-машина 80-х + дочерняя рукоятка CrankHandle (пивот HUB)
# =====================================================================================
def build_dynamo_crank():
    scene, mats = reset_scene(); b = Builder(mats); root = b.empty("DynamoCrank")
    dark = b.mb("DC_MetalDark", "InteriorMetalDark"); mid = b.mb("DC_MetalMid", "InteriorMetalMid"); steel = b.mb("DC_Steel", "InteriorSteel")
    beige = b.mb("DC_PlasticBeige", "InteriorPlasticBeige"); olive = b.mb("DC_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("DC_Rubber", "InteriorRubber")
    copper = b.mb("DC_Copper", "InteriorCopper"); dial = b.mb("DC_DialDark", "InteriorDialDark"); amber = b.mb("DC_AmberGlow", "InteriorAmberGlow")
    haz = b.mb("DC_Hazard", "InteriorHazardYellow"); glass = b.mb("DC_Glass", "InteriorGlass")
    # Настенная плита с резиновой прокладкой и болтами (local X=0 у стены, front +X).
    rubber.box((0.012, 0.0, 0.0), (0.025, 0.42, 0.50), 0.02, 3); dark.blob((0.035, 0.0, 0.0), (0.055, 0.43, 0.51), 5.0, 26, 10)
    steel.rivets([(0.062, 0.175, 0.21), (0.062, -0.175, 0.21), (0.062, 0.175, -0.21), (0.062, -0.175, -0.21)], 0.014, 10, 6)
    # Литый бежевый корпус-«мыльница» с оливковой вставкой и стальной окантовкой.
    beige.blob((0.115, 0.0, 0.0), (0.16, 0.35, 0.43), 3.4, 26, 14); olive.blob((0.135, -0.02, 0.0), (0.12, 0.29, 0.36), 3.6, 24, 12)
    mid.blob((0.178, -0.02, 0.0), (0.035, 0.25, 0.31), 4.0, 22, 12)
    # Корпус редуктора с большой и малой шестернями на лицевой панели (плоскость YZ, ось X).
    dark.cyl((0.195, 0.012, 0.060), 0.105, 0.055, axis="X", seg=26); steel.torus((0.222, 0.012, 0.060), 0.088, 0.011, axis="X", major_seg=26, minor_seg=6)
    for k in range(14):
        ang = 2.0 * math.pi * k / 14.0; gear = steel if k % 2 == 0 else copper
        gear.blob((0.218, 0.012 + math.cos(ang) * 0.108, 0.060 + math.sin(ang) * 0.108), (0.036, 0.032, 0.026), 2.6, 10, 6, rot=(math.degrees(ang), 0, 0))
    beige.cyl((0.229, 0.012, 0.060), 0.052, 0.026, axis="X", seg=22); copper.cyl((0.246, 0.012, 0.060), 0.022, 0.030, axis="X", seg=14)
    dark.cyl((0.196, -0.105, 0.115), 0.060, 0.065, axis="X", seg=22)
    for k in range(10):
        ang = 2.0 * math.pi * k / 10.0; copper.blob((0.224, -0.105 + math.cos(ang) * 0.060, 0.115 + math.sin(ang) * 0.060), (0.030, 0.022, 0.020), 2.6, 8, 5, rot=(math.degrees(ang), 0, 0))
    steel.cyl((0.240, -0.105, 0.115), 0.017, 0.03, axis="X", seg=12)
    # Медный барабан-якорь и рёбра охлаждения сзади/сверху.
    dark.cyl((0.10, 0.125, -0.145), 0.055, 0.16, axis="Z", seg=22); copper.cyl((0.10, 0.125, -0.145), 0.060, 0.11, axis="Z", seg=22); steel.torus((0.10, 0.125, -0.225), 0.055, 0.012, axis="Z", major_seg=20, minor_seg=6)
    for k in range(4): dark.box((0.105, 0.165, -0.10 + k * 0.028), (0.10, 0.014, 0.018), 0.006, 2) # Вентиляционные ламели.
    # Вольтметр (слева сверху): безель, шкала, риски, стрелка, стекло.
    gp = (0.192, 0.105, -0.095)
    dark.cyl(gp, 0.080, 0.05, axis="X", seg=26); steel.torus((0.222, gp[1], gp[2]), 0.074, 0.010, axis="X", major_seg=26, minor_seg=6); dial.cyl((0.226, gp[1], gp[2]), 0.065, 0.012, axis="X", seg=24); glass.sphere((0.234, gp[1], gp[2]), 0.063, 22, 10, (0.22, 1.0, 1.0))
    for k in range(8):
        ang = math.radians(-120 + k * 34.28); rr = 0.052 if k % 2 == 0 else 0.044
        amber.box((0.233, gp[1] + math.cos(ang) * rr, gp[2] + math.sin(ang) * rr), (0.005, 0.014, 0.006), 0.002, 2, rot=(math.degrees(ang), 0, 0))
    haz.box((0.238, gp[1] + 0.015, gp[2] + 0.018), (0.005, 0.050, 0.007), 0.002, 2, rot=(0, -30, 0)); steel.cyl((0.240, gp[1], gp[2]), 0.012, 0.014, axis="X", seg=10)
    # Нижние клеммы, тумблер, индикатор и предохранитель.
    rubber.cyl((0.190, -0.130, -0.105), 0.030, 0.035, axis="X", seg=16); beige.cyl((0.212, -0.130, -0.105), 0.022, 0.022, axis="X", seg=16); copper.cyl((0.226, -0.130, -0.105), 0.012, 0.02, axis="X", seg=10)
    rubber.cyl((0.190, -0.130, -0.045), 0.030, 0.035, axis="X", seg=16); copper.cyl((0.213, -0.130, -0.045), 0.019, 0.035, axis="X", seg=16)
    steel.cyl((0.190, -0.105, -0.175), 0.040, 0.035, axis="X", seg=18); beige.cyl((0.214, -0.105, -0.175), 0.032, 0.022, axis="X", seg=18); haz.box((0.226, -0.09, -0.175), (0.008, 0.05, 0.014), 0.004, 2, rot=(0, -25, 0)) # Тумблер.
    amber.sphere((0.212, 0.100, 0.155), 0.020, 14, 8); steel.torus((0.212, 0.100, 0.155), 0.024, 0.006, axis="X", major_seg=16, minor_seg=5) # Лампа.
    # Кабели (Bezier): силовой вниз к полу и витая пара к щитку.
    b.tube("DC_Cable_Power", "InteriorRubber", [(0.105, -0.24, 0.10), (0.13, -0.31, 0.13), (0.12, -0.39, 0.13), (0.08, -0.45, 0.09)], 0.024)
    b.tube("DC_Cable_Signal", "InteriorCopper", [(0.11, 0.17, 0.16), (0.075, 0.205, 0.18), (0.06, 0.245, 0.14), (0.07, 0.27, 0.10)], 0.008)
    b.tube("DC_Cable_Coil", "InteriorCopper", [(0.10, 0.125, -0.225), (0.14, 0.08, -0.24), (0.17, -0.02, -0.22), (0.19, -0.06, -0.17)], 0.009)
    # --- Дочерний пивот рукоятки CrankHandle (HUB точно как раньше; вращается вокруг локального X) ---
    HUB = (0.245, -0.015, -0.015)
    handle = b.empty("CrankHandle", root, HUB)
    h_steel = MB("Crank_Steel", "InteriorSteel", mats["InteriorSteel"], scene, handle); h_dark = MB("Crank_Dark", "InteriorMetalDark", mats["InteriorMetalDark"], scene, handle); h_beige = MB("Crank_Grip", "InteriorPlasticBeige", mats["InteriorPlasticBeige"], scene, handle); h_cop = MB("Crank_Copper", "InteriorCopper", mats["InteriorCopper"], scene, handle)
    h_steel.cyl((0.0, 0.0, 0.0), 0.046, 0.085, axis="X", seg=22); h_cop.cyl((0.045, 0.0, 0.0), 0.030, 0.025, axis="X", seg=18) # Ступица.
    h_dark.blob((0.032, 0.070, 0.0), (0.045, 0.165, 0.055), 4.0, 18, 10) # Литое скруглённое коромысло вверх.
    h_steel.blob((0.058, 0.085, 0.0), (0.030, 0.115, 0.036), 4.0, 16, 8)
    h_steel.cyl((0.058, 0.152, 0.0), 0.024, 0.060, axis="X", seg=16); h_beige.cyl((0.095, 0.152, 0.0), 0.036, 0.095, axis="X", seg=22, radius2=0.032); h_beige.sphere((0.146, 0.152, 0.0), 0.024, 14, 8); h_beige.sphere((0.044, 0.152, 0.0), 0.026, 14, 8) # Грибок-рукоять с закруглениями.
    h_steel.sphere((0.0, 0.0, 0.055), 0.018, 12, 8); h_steel.sphere((0.0, 0.0, -0.055), 0.018, 12, 8) # Болты ступицы.
    b.finish_all()
    for hmb in (h_steel, h_dark, h_beige, h_cop): hmb.finish()
    export_fbx(os.path.join(OUT_DIR, "DynamoCrank.fbx"))

# =====================================================================================
# 4) CASSETTEDECK.fbx — кассетный плеер 80-х (скруглённый литой корпус) + CassetteDoor (пивот HINGE)
# =====================================================================================
def build_cassette_deck():
    scene, mats = reset_scene(); b = Builder(mats); root = b.empty("CassetteDeck")
    dark = b.mb("CD_MetalDark", "InteriorMetalDark"); mid = b.mb("CD_MetalMid", "InteriorMetalMid"); steel = b.mb("CD_Steel", "InteriorSteel")
    beige = b.mb("CD_PlasticBeige", "InteriorPlasticBeige"); olive = b.mb("CD_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("CD_Rubber", "InteriorRubber")
    screen = b.mb("CD_ScreenWarm", "InteriorScreenWarm"); amber = b.mb("CD_AmberGlow", "InteriorAmberGlow"); dim = b.mb("CD_AmberDim", "InteriorAmberDim")
    haz = b.mb("CD_Hazard", "InteriorHazardYellow"); copper = b.mb("CD_Copper", "InteriorCopper"); glass = b.mb("CD_Glass", "InteriorGlass"); red = b.mb("CD_Red", "InteriorRed")
    # Настенный кронштейн с резиновой прокладкой и болтами (local X=0 у стены, front +X).
    rubber.box((0.015, 0.0, 0.0), (0.03, 0.33, 0.47), 0.022, 3); dark.blob((0.040, 0.0, 0.0), (0.055, 0.34, 0.48), 5.0, 26, 10)
    steel.rivets([(0.066, 0.135, 0.20), (0.066, -0.135, 0.20), (0.066, 0.135, -0.20), (0.066, -0.135, -0.20)], 0.012, 10, 6)
    # Литый бежевый корпус-«мыльница», стальная окантовка и тёмная лицевая панель.
    beige.blob((0.095, 0.0, 0.0), (0.13, 0.31, 0.45), 3.4, 28, 14); mid.blob((0.155, 0.0, 0.0), (0.035, 0.275, 0.415), 4.2, 26, 12); olive.torus((0.168, 0.0, 0.0), 0.16, 0.012, axis="X", major_seg=28, minor_seg=7, scale=(1.0, 1.05, 1.18)) # Хром-кант.
    # Ручка-скоба сверху (как у портативных магнитол 80-х).
    steel.capsule((0.13, 0.168, -0.125), (0.13, 0.225, -0.095), 0.011); steel.capsule((0.13, 0.225, -0.095), (0.13, 0.225, 0.095), 0.011); steel.capsule((0.13, 0.225, 0.095), (0.13, 0.168, 0.125), 0.011) # Ручка-скоба ниже окон.
    # Верхняя шкала радиоприёмника с тёплой ламповой подсветкой, рисками и стрелкой (y 0.06…0.15, z -0.22…0.03).
    dark.blob((0.172, 0.108, -0.10), (0.028, 0.085, 0.26), 4.2, 22, 10); screen.blob((0.188, 0.108, -0.10), (0.016, 0.060, 0.225), 4.0, 22, 10)
    for k in range(9): amber.box((0.198, 0.106, -0.198 + k * 0.025), (0.006, 0.028 - (k % 2) * 0.010, 0.006), 0.002, 2)
    haz.box((0.202, 0.108, -0.145), (0.006, 0.040, 0.006), 0.002, 2); copper.cyl((0.206, 0.105, -0.145), 0.008, 0.012, axis="X", seg=8) # Ручка настройки.
    # Динамик (y 0.04…0.16, z 0.10…0.25): овальная хромированная рамка, тканевый гриль и ламели.
    dark.blob((0.174, 0.100, 0.178), (0.026, 0.125, 0.155), 3.0, 24, 12); rubber.blob((0.186, 0.100, 0.178), (0.016, 0.100, 0.128), 2.8, 22, 12)
    for k in range(6): steel.capsule((0.198, 0.050 + k * 0.020, 0.120), (0.198, 0.050 + k * 0.020, 0.236), 0.0045, 8) # Горизонтальные ламели.
    # Кассетный отсек: тёмная ниша, кассета с двумя катушками и этикеткой (окно z -0.16…+0.02, y -0.09…+0.02).
    rubber.blob((0.172, -0.030, -0.070), (0.032, 0.115, 0.195), 4.2, 22, 10); dark.blob((0.190, -0.030, -0.070), (0.022, 0.092, 0.165), 4.0, 22, 10)
    beige.blob((0.203, -0.030, -0.070), (0.018, 0.078, 0.140), 4.0, 20, 10) # Корпус кассеты.
    for zz in (-0.112, -0.028):
        rubber.cyl((0.213, -0.030, zz), 0.022, 0.014, axis="X", seg=18); copper.cyl((0.221, -0.030, zz), 0.011, 0.008, axis="X", seg=14); steel.cyl((0.207, -0.030, zz), 0.006, 0.022, axis="X", seg=8)
    steel.box((0.207, -0.030, -0.070), (0.012, 0.050, 0.028), 0.005, 2); haz.box((0.207, -0.060, -0.070), (0.008, 0.012, 0.125), 0.004, 2); glass.box((0.200, -0.030, -0.070), (0.012, 0.070, 0.140), 0.006, 2)
    # Механические клавиши-пианино внизу (5 клавиш, 3-я — запись, янтарная) + подписи-полоски.
    for i in range(5):
        zz = -0.170 + i * 0.055; mat = haz if i == 3 else (beige if i % 2 == 0 else steel)
        mat.blob((0.190, -0.135, zz), (0.045, 0.030, 0.052), 4.2, 16, 8); dark.box((0.214, -0.146, zz), (0.008, 0.010, 0.030), 0.004, 2)
    # Крупные ручки громкости/баланса/тембра с накаткой (снизу, y≈-0.14).
    for zz in (0.005, 0.095, 0.185):
        dark.cyl((0.186, -0.128, zz), 0.026, 0.035, axis="X", seg=20); knob(beige, steel, beige, (0.209, -0.128, zz), 0.028, 0.030, "X"); copper.cyl((0.226, -0.128, zz), 0.008, 0.012, axis="X", seg=10)
    red.sphere((0.190, 0.038, 0.055), 0.011, 12, 8); amber.sphere((0.190, 0.038, 0.082), 0.011, 12, 8) # Индикаторы.
    # Кабели (Bezier): питание вниз по стене + антенный провод.
    b.tube("CD_Cable_Power", "InteriorRubber", [(0.075, -0.30, 0.10), (0.09, -0.36, 0.12), (0.07, -0.44, 0.13), (0.04, -0.50, 0.10)], 0.018)
    b.tube("CD_Cable_Ant", "InteriorCopper", [(0.10, 0.20, 0.16), (0.08, 0.235, 0.22), (0.05, 0.255, 0.28), (0.03, 0.245, 0.34)], 0.007)
    copper.cyl((0.075, -0.275, 0.105), 0.014, 0.035, axis="Y", seg=10)
    b.finish_all()
    # --- Дочерний пивот крышки кассетного отсека CassetteDoor (HINGE точно как раньше; вращается вокруг локального Z) ---
    HINGE = (0.166, -0.080, -0.050)
    door = b.empty("CassetteDoor", root, HINGE)
    d_beige = MB("CassetteDoor_Beige", "InteriorPlasticBeige", mats["InteriorPlasticBeige"], scene, door); d_dark = MB("CassetteDoor_Dark", "InteriorMetalDark", mats["InteriorMetalDark"], scene, door)
    d_glass = MB("CassetteDoor_Glass", "InteriorGlass", mats["InteriorGlass"], scene, door); d_amber = MB("CassetteDoor_Amber", "InteriorAmberDim", mats["InteriorAmberDim"], scene, door); d_steel = MB("CassetteDoor_Steel", "InteriorSteel", mats["InteriorSteel"], scene, door)
    d_beige.blob((0.0, 0.052, 0.044), (0.020, 0.110, 0.030), 4.0, 16, 8); d_beige.blob((0.0, 0.052, -0.044), (0.020, 0.110, 0.030), 4.0, 16, 8) # Боковые стойки рамки.
    d_beige.blob((0.0, 0.102, 0.0), (0.020, 0.026, 0.118), 4.0, 18, 8); d_beige.blob((0.0, 0.006, 0.0), (0.020, 0.026, 0.118), 4.0, 18, 8) # Верх/низ рамки.
    d_dark.box((0.008, 0.054, 0.0), (0.008, 0.058, 0.068), 0.008, 3); d_glass.blob((0.012, 0.054, 0.0), (0.008, 0.050, 0.060), 3.0, 18, 8) # Стеклянное окошко.
    d_amber.blob((0.010, 0.010, 0.0), (0.012, 0.018, 0.078), 4.0, 16, 8); d_steel.cyl((0.0, 0.052, -0.062), 0.007, 0.030, axis="Z", seg=8); d_steel.cyl((0.0, 0.052, 0.062), 0.007, 0.030, axis="Z", seg=8) # Янтарная ручка-защёлка и петли.
    for dmb in (d_beige, d_dark, d_glass, d_amber, d_steel): dmb.finish()
    export_fbx(os.path.join(OUT_DIR, "CassetteDeck.fbx"))

# =====================================================================================
# 5) FUSEBOX.fbx — щиток предохранителей (front -X): литой корпус, решётка, тумблеры, экран, кабели
# =====================================================================================
def build_fuse_box():
    scene, mats = reset_scene(); b = Builder(mats); root = b.empty("FuseBox")
    dark = b.mb("FB_MetalDark", "InteriorMetalDark"); mid = b.mb("FB_MetalMid", "InteriorMetalMid"); steel = b.mb("FB_Steel", "InteriorSteel")
    beige = b.mb("FB_PlasticBeige", "InteriorPlasticBeige"); olive = b.mb("FB_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("FB_Rubber", "InteriorRubber")
    copper = b.mb("FB_Copper", "InteriorCopper"); screen = b.mb("FB_ScreenWarm", "InteriorScreenWarm"); amber = b.mb("FB_AmberGlow", "InteriorAmberGlow")
    dim = b.mb("FB_AmberDim", "InteriorAmberDim"); haz = b.mb("FB_Hazard", "InteriorHazardYellow"); red = b.mb("FB_Red", "InteriorRed"); dial = b.mb("FB_DialDark", "InteriorDialDark")
    # Мягкий литой металлический корпус на правой стене (front -X) + резиновая прокладка.
    rubber.box((0.010, 0.0, 0.0), (0.030, 0.50, 0.47), 0.03, 3); dark.blob((0.025, 0.0, 0.0), (0.105, 0.51, 0.48), 4.6, 30, 12)
    steel.rivets([(0.0, 0.21, 0.185), (0.0, -0.21, 0.185), (0.0, 0.21, -0.185), (0.0, -0.21, -0.185)], 0.015, 10, 6)
    # Внутренняя панель и бежевая плата с мягкими краями.
    mid.blob((-0.032, 0.0, 0.0), (0.048, 0.45, 0.42), 5.0, 28, 10); beige.blob((-0.056, 0.0, 0.0), (0.025, 0.41, 0.38), 5.5, 28, 10)
    # Откидная рамка-дверца со скруглёнными углами и прутьями решётки справа.
    for sy in (-0.215, 0.215): steel.blob((-0.076, sy, 0.0), (0.032, 0.034, 0.44), 4.5, 20, 8)
    for sz in (-0.195, 0.195): steel.blob((-0.076, 0.0, sz), (0.032, 0.41, 0.034), 4.5, 20, 8)
    for k in range(5): steel.capsule((-0.081, -0.150 + k * 0.075, 0.145), (-0.081, -0.150 + k * 0.075, 0.185), 0.008, 10) # Прутья.
    for k in range(2): steel.capsule((-0.083, -0.185 + k * 0.37, 0.0), (-0.083, -0.185 + k * 0.37, 0.185), 0.007, 10)
    steel.cyl((-0.070, -0.245, 0.0), 0.016, 0.44, axis="Z", seg=12); steel.cyl((-0.070, 0.245, 0.0), 0.016, 0.44, axis="Z", seg=12) # Петли.
    steel.blob((-0.088, -0.06, 0.205), (0.030, 0.09, 0.034), 4.2, 16, 8); copper.cyl((-0.098, -0.06, 0.205), 0.014, 0.03, axis="X", seg=10) # Рукоятка-защёлка.
    # Крупные предохранители-картриджи с хромированными колпачками и клипсами.
    for k in range(4):
        fy = 0.055 - k * 0.080; fz = -0.120
        beige.cyl((-0.076, fy, fz), 0.023, 0.095, axis="Y", seg=18); steel.sphere((-0.076, fy + 0.052, fz), 0.024, 14, 8, (1.0, 0.45, 1.0)); steel.sphere((-0.076, fy - 0.052, fz), 0.024, 14, 8, (1.0, 0.45, 1.0)); copper.cyl((-0.076, fy, fz), 0.0245, 0.012, axis="Y", seg=16)
        steel.box((-0.064, fy, fz), (0.020, 0.022, 0.060), 0.008, 2); steel.box((-0.064, fy, fz), (0.020, 0.022, 0.060), 0.008, 2)
    # Ряд тумблеров/автоматов (3 шт.) с бежевыми рычажками и жёлтыми подписями.
    for k in range(3):
        fz = 0.030 + k * 0.062; fy = -0.075
        dark.blob((-0.070, fy, fz), (0.028, 0.085, 0.044), 4.2, 18, 8); beige.blob((-0.088, fy + 0.012, fz), (0.026, 0.050, 0.028), 4.0, 16, 8); haz.box((-0.060, fy, fz + 0.032), (0.010, 0.045, 0.010), 0.004, 2)
    # Индикаторы с хромированными ободками и тёплый мини-экран диагностики.
    for k, mat in enumerate((amber, amber, red)):
        pos = (-0.076, 0.108, 0.038 + k * 0.052); steel.cyl(pos, 0.022, 0.025, axis="X", seg=16); mat.sphere((-0.092, pos[1], pos[2]), 0.016, 14, 8)
    dark.blob((-0.072, -0.125, 0.075), (0.030, 0.125, 0.155), 4.0, 20, 10); screen.blob((-0.086, -0.125, 0.075), (0.014, 0.095, 0.122), 3.4, 20, 10)
    for k in range(3): dial.box((-0.094, -0.100 - k * 0.022, 0.085 - k * 0.012), (0.004, 0.010, 0.085 - k * 0.018), 0.002, 2) # Строки диагностики.
    haz.blob((-0.058, 0.175, 0.08), (0.012, 0.026, 0.24), 4.0, 16, 8) # Жёлтая полоса-предупреждение.
    # Кабели (Bezier): два силовых ввода снизу через резиновые гермовводы + пучок к полу.
    rubber.cyl((-0.010, -0.245, 0.11), 0.028, 0.055, axis="Y", seg=16); rubber.cyl((0.0, -0.245, 0.02), 0.028, 0.055, axis="Y", seg=16)
    b.tube("FB_Cable_Main", "InteriorRubber", [(-0.010, -0.27, 0.11), (-0.03, -0.34, 0.13), (-0.05, -0.43, 0.10), (-0.03, -0.52, 0.05)], 0.026)
    b.tube("FB_Cable_Aux", "InteriorRubber", [(0.0, -0.27, 0.02), (-0.01, -0.36, -0.03), (-0.03, -0.46, -0.02), (-0.02, -0.54, 0.06)], 0.018)
    b.tube("FB_Cable_Braid", "InteriorCopper", [(-0.040, -0.155, 0.11), (-0.02, -0.19, 0.14), (0.01, -0.23, 0.14), (0.03, -0.29, 0.12)], 0.007) # Медная оплётка.
    b.tube("FB_Cable_Wall", "InteriorRubber", [(0.02, 0.12, -0.245), (0.005, 0.17, -0.27), (-0.005, 0.22, -0.26), (0.0, 0.27, -0.23)], 0.016)
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "FuseBox.fbx"))

# =====================================================================================
# 6) PILOTSEAT.fbx — мягкое анатомическое кресло 80-х (пухлая простроченная обивка, боковая поддержка,
#    подголовник на металлических стойках, ремни безопасности). Спинка/подголовник строго за и ниже глаз игрока.
# =====================================================================================
def build_pilot_seat():
    scene, mats = reset_scene(); b = Builder(mats); root = b.empty("PilotSeat")
    dark = b.mb("PS_MetalDark", "InteriorMetalDark"); mid = b.mb("PS_MetalMid", "InteriorMetalMid"); steel = b.mb("PS_Steel", "InteriorSteel")
    beige = b.mb("PS_PlasticBeige", "InteriorPlasticBeige"); olive = b.mb("PS_PlasticOlive", "InteriorPlasticOlive"); rubber = b.mb("PS_Rubber", "InteriorRubber")
    vinyl = b.mb("PS_Vinyl", "InteriorSeatVinyl"); rib = b.mb("PS_Rib", "InteriorSeatRib"); haz = b.mb("PS_Hazard", "InteriorHazardYellow"); red = b.mb("PS_Red", "InteriorRed"); copper = b.mb("PS_Copper", "InteriorCopper")
    # --- Основание: скруглённый металлический корпус подвески, резиновые гофры, полозья, рычаг регулировки ---
    dark.blob((0.0, -0.235, 0.0), (0.54, 0.25, 0.52), 4.2, 26, 12); mid.box((0.0, -0.30, 0.0), (0.46, 0.07, 0.44), 0.03, 3)
    for sz in (-0.20, 0.20):
        steel.blob((0.0, -0.345, sz), (0.58, 0.05, 0.075), 4.5, 22, 8); dark.box((0.0, -0.303, sz), (0.48, 0.03, 0.09), 0.012, 2) # Полозья.
        steel.cyl((-0.20, -0.34, sz), 0.028, 0.055, axis="Z", seg=14); steel.cyl((0.20, -0.34, sz), 0.028, 0.055, axis="Z", seg=14)
    for sx in (-1, 1): rubber.torus((sx * 0.22, -0.16, 0.0), 0.037, 0.014, axis="X", major_seg=16, minor_seg=6) # Резиновые амортизаторы.
    steel.blob((0.285, -0.205, 0.11), (0.035, 0.185, 0.045), 4.2, 18, 8); beige.blob((0.305, -0.095, 0.11), (0.055, 0.075, 0.075), 3.4, 16, 10) # Рычаг наклона.
    steel.cyl((-0.278, -0.13, 0.0), 0.048, 0.03, axis="X", seg=20); beige.cyl((-0.298, -0.13, 0.0), 0.032, 0.022, axis="X", seg=18) # Шайба-регулятор сбоку.
    # --- Подушка: пухлая анатомическая (superellipsoid) с валиками, прострочкой и валиком у спинки; верх local +0.12 сохранён ---
    vinyl.blob((0.0, -0.005, 0.045), (0.66, 0.245, 0.62), 3.0, 34, 16) # Основная пухлая подушка.
    vinyl.blob((0.0, 0.055, -0.250), (0.56, 0.185, 0.145), 2.8, 26, 12) # Задний валик у спинки.
    vinyl.blob((0.0, 0.050, 0.325), (0.58, 0.155, 0.10), 2.8, 26, 12) # Передний валик под колени.
    for sx in (-1, 1): # Боковые валики поддержки бедер (пухлые, слегка наклонены).
        vinyl.blob((sx * 0.295, 0.058, 0.055), (0.105, 0.185, 0.55), 2.8, 24, 12, rot=(0, 0, sx * -4.0))
        rib.capsule((sx * 0.298, 0.150, -0.20), (sx * 0.298, 0.150, 0.30), 0.011, 10) # Декоративный кант валика.
    for k in range(4): # Простроченные секции подушки (приподнятые валики + утопленные швы тёмного цвета).
        zz = -0.16 + k * 0.125
        rib.blob((0.0, 0.103, zz), (0.43, 0.022, 0.060), 3.0, 22, 8); rubber.capsule((-0.195, 0.092, zz + 0.062), (0.195, 0.092, zz + 0.062), 0.006, 8) # Строчка-шов.
    for sx in (-1, 1): haz.capsule((sx * 0.18, 0.108, -0.20), (sx * 0.18, 0.108, 0.27), 0.006, 8) if sx > 0 else None # Жёлтая декоративная строчка.
    # --- Спинка с наклоном -8°: анатомический профиль, боковая поддержка, поясничный валик, прострочка ---
    br = -8.0; bx = 0.0; by = 0.475; bz = -0.305
    vinyl.blob((bx, by, bz), (0.64, 0.76, 0.19), 3.0, 34, 18, rot=(br, 0, 0)) # Основная спинка.
    vinyl.blob((0.0, 0.405, -0.225), (0.42, 0.22, 0.105), 2.6, 24, 12, rot=(br, 0, 0)) # Поясничный валик.
    for sx in (-1, 1): # Боковые крылья спинки (анатомическая поддержка).
        vinyl.blob((sx * 0.300, 0.505, -0.285), (0.11, 0.66, 0.235), 2.8, 26, 14, rot=(br, sx * 5.0, sx * -4.0))
        rib.capsule((sx * 0.305, 0.215, -0.392), (sx * 0.305, 0.735, -0.320), 0.012, 10)
    for k in range(4): # Горизонтальные простроченные секции спинки.
        yy = 0.245 + k * 0.155; zz = bz - 0.088 - (yy - by) * math.tan(math.radians(8.0))
        rib.blob((0.0, yy, zz), (0.40, 0.060, 0.030), 3.0, 24, 8, rot=(br, 0, 0)); rubber.capsule((-0.185, yy - 0.018, zz - 0.012), (0.185, yy - 0.018, zz - 0.012), 0.006, 8, rot=(br, 0, 0))
    # Задняя жёсткая оболочка спинки (оливковый пластик) и шов по периметру.
    olive.blob((0.0, 0.47, -0.405), (0.58, 0.70, 0.085), 3.6, 28, 12, rot=(br, 0, 0))
    # --- Подголовник на двух металлических стойках (только за и ниже глаз сидящего: top y≈1.045, z≈-0.44) ---
    for sx in (-1, 1):
        steel.cyl((sx * 0.085, 0.885, -0.345), 0.014, 0.22, axis="Y", seg=14, rot=(br, 0, 0)); steel.torus((sx * 0.085, 0.805, -0.355), 0.019, 0.006, axis="Y", major_seg=14, minor_seg=6, rot=(br, 0, 0)); steel.torus((sx * 0.085, 0.975, -0.330), 0.019, 0.006, axis="Y", major_seg=14, minor_seg=6, rot=(br, 0, 0)) # Стойки с хромированными обоймами.
    vinyl.blob((0.0, 0.960, -0.368), (0.37, 0.185, 0.165), 2.8, 28, 14, rot=(br, 0, 0)) # Мягкий подголовник.
    rib.blob((0.0, 0.960, -0.452), (0.24, 0.115, 0.035), 3.0, 22, 8, rot=(br, 0, 0)) # Центральная вставка-прострочка.
    rubber.capsule((-0.11, 0.905, -0.452), (0.11, 0.905, -0.452), 0.006, 8, rot=(br, 0, 0)); rubber.capsule((-0.11, 1.015, -0.452), (0.11, 1.015, -0.452), 0.006, 8, rot=(br, 0, 0))
    # --- Трёхточечный ремень безопасности: плечевая и поясная лямки (мягкие скруглённые), пряжка с красной кнопкой, катушка ---
    belt = b.mb("PS_Belt", "InteriorRubber"); buckle = steel; button = red
    # Плечевая лямка от верхней внешней точки спинки (-X) через грудь к замку у бедра.
    belt.capsule((-0.245, 0.760, -0.332), (-0.155, 0.600, -0.300), 0.026, 12, rot=(br, 0, 0))
    belt.capsule((-0.155, 0.600, -0.300), (-0.035, 0.400, -0.270), 0.026, 12, rot=(br, 0, 0))
    belt.capsule((-0.035, 0.400, -0.270), (0.085, 0.235, -0.160), 0.026, 12, rot=(br, 0, 0))
    belt.capsule((0.085, 0.235, -0.160), (0.170, 0.135, -0.040), 0.024, 12) # К замку на подушке.
    belt.capsule((0.185, 0.125, 0.060), (-0.120, 0.125, 0.075), 0.026, 12) # Поясная лямка поперёк подушки.
    belt.capsule((-0.120, 0.125, 0.075), (-0.285, 0.105, 0.040), 0.024, 12); belt.capsule((0.185, 0.125, 0.060), (0.285, 0.105, 0.045), 0.024, 12) # Боковые ветви к замкам.
    mid.blob((0.195, 0.130, -0.012), (0.075, 0.055, 0.085), 3.4, 18, 8) # Корпус замка.
    steel.blob((0.205, 0.155, -0.012), (0.055, 0.022, 0.070), 4.0, 16, 8); button.blob((0.215, 0.165, -0.012), (0.032, 0.018, 0.042), 4.0, 16, 8) # Красная кнопка.
    mid.blob((-0.255, 0.640, -0.360), (0.075, 0.12, 0.085), 4.0, 18, 8, rot=(br, 0, 0)); steel.cyl((-0.255, 0.600, -0.385), 0.025, 0.02, axis="Z", seg=14, rot=(br, 0, 0)) # Катушка ремня на спинке.
    haz.blob((0.0, 0.700, -0.400), (0.085, 0.036, 0.020), 4.0, 16, 8, rot=(br, 0, 0)) # Жёлтая бирка на спинке.
    # Кабели (Bezier) под сиденьем: подогрев/датчики к полу.
    b.tube("PS_Cable_Heater", "InteriorRubber", [(0.22, -0.11, -0.15), (0.27, -0.20, -0.20), (0.25, -0.30, -0.18), (0.20, -0.37, -0.16)], 0.010)
    b.tube("PS_Cable_Sensor", "InteriorCopper", [(-0.23, -0.13, -0.16), (-0.27, -0.22, -0.19), (-0.24, -0.31, -0.17), (-0.19, -0.37, -0.15)], 0.006)
    b.finish_all(); export_fbx(os.path.join(OUT_DIR, "PilotSeat.fbx"))

build_workbench()
build_crystal_reactor()
build_dynamo_crank()
build_cassette_deck()
build_fuse_box()
build_pilot_seat()
print("LUNAR_INTERIOR_ALL_OK", OUT_DIR)
