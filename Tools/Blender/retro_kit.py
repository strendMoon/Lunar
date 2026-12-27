# -*- coding: utf-8 -*-
# Общий конструктор детализированных ретро-индустриальных моделей (v0.60):
# сглаженные фаски (Bevel), Subdivision Surface для мягких форм, Weighted Normal,
# трубки-провода, литые рамки со скруглениями, тела вращения (lathe), шкалы и пиктограммы.
# Все координаты задаются в Unity-осях (X вправо, Y вверх, Z вперёд) и при сборке меша
# зеркалируются по X (Unity -> Blender: (-x, y, z)) — как в прежних генераторах кабины.
import bpy, bmesh, math
from mathutils import Vector, Matrix, Euler

# ---------------------------------------------------------------------------
# Материалы
# ---------------------------------------------------------------------------
def make_mat(name, color, metallic=0.0, roughness=0.55, emission=None, emission_strength=1.0, alpha=1.0, coat=0.0):
    """Создаёт (или возвращает) материал Principled BSDF с необязательным свечением и альфой."""
    m = bpy.data.materials.get(name)
    if m is not None: return m
    m = bpy.data.materials.new(name); m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], 1.0)
        bsdf.inputs["Metallic"].default_value = float(metallic)
        bsdf.inputs["Roughness"].default_value = float(roughness)
        if alpha < 0.999:
            bsdf.inputs["Alpha"].default_value = float(alpha)
            try: m.surface_render_method = 'BLENDED'
            except Exception: pass
        if coat > 0.0 and "Coat Weight" in bsdf.inputs:
            bsdf.inputs["Coat Weight"].default_value = float(coat)
        if emission is not None:
            for nm in ("Emission Color", "Emission"):
                if nm in bsdf.inputs:
                    try: bsdf.inputs[nm].default_value = (emission[0], emission[1], emission[2], 1.0)
                    except Exception: pass
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = float(emission_strength)
    m.diffuse_color = (color[0], color[1], color[2], 1.0)
    return m

# ---------------------------------------------------------------------------
# Вспомогательные матрицы/2D-контуры
# ---------------------------------------------------------------------------
def rot_matrix(rot):
    return Euler((math.radians(rot[0]), math.radians(rot[1]), math.radians(rot[2])), 'XYZ').to_matrix()

def axis_matrix(axis):
    if axis == 'X': return Matrix.Rotation(math.radians(90.0), 3, 'Y')
    if axis == 'Y': return Matrix.Rotation(math.radians(-90.0), 3, 'X')
    return Matrix.Identity(3)

def rounded_rect(w, h, r, seg=6):
    """Точки скруглённого прямоугольника (CCW, без самопересечений: низ-право → верх-право → верх-лево → низ-лево)."""
    r = max(0.0001, min(r, w * 0.499, h * 0.499))
    pts = []
    # v0.63: исправлен порядок обхода углов — раньше дуги шли «крест-накрест» (bow-tie),
    # из-за чего n-gon крышки отбраковывались Unity как self-intersecting и оставались рваные кромки.
    corners = [
        (w * 0.5 - r, -(h * 0.5 - r), -90.0),
        (w * 0.5 - r, h * 0.5 - r, 0.0),
        (-(w * 0.5 - r), h * 0.5 - r, 90.0),
        (-(w * 0.5 - r), -(h * 0.5 - r), 180.0),
    ]
    for (cx, cy, a0) in corners:
        for i in range(seg + 1):
            a = math.radians(a0 + 90.0 * i / seg)
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts

def catmull(points, per_seg=8):
    """Сглаживание ломаной Катмуллом-Ромом (для проводов, поручней, трубок)."""
    pts = [Vector(p) for p in points]
    if len(pts) < 2: return pts
    out = []
    for i in range(len(pts) - 1):
        p0 = pts[max(0, i - 1)]; p1 = pts[i]; p2 = pts[i + 1]; p3 = pts[min(len(pts) - 1, i + 2)]
        for k in range(per_seg):
            t = k / float(per_seg); t2 = t * t; t3 = t2 * t
            out.append(0.5 * ((2.0 * p1) + (-p0 + p2) * t + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2 + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3))
    out.append(pts[-1])
    return out

# ---------------------------------------------------------------------------
# Часть модели: накапливает геометрию одного материала, затем собирает объект
# ---------------------------------------------------------------------------
class Part:
    def __init__(self, name, material, parent):
        self.name = name; self.material = material; self.parent = parent
        self.verts = []; self.faces = []
        self.subsurf = 0          # Уровень Subdivision Surface (0 — без модификатора).
        self.crease = False       # Подготовка к мягким/подушечным формам.

    # --- низкоуровневое добавление bmesh ---
    def add_bm(self, bm, center=(0.0, 0.0, 0.0), rot=(0.0, 0.0, 0.0), pre=None):
        R = rot_matrix(rot); c = Vector(center)
        base = len(self.verts)
        bm.verts.ensure_lookup_table(); bm.verts.index_update()
        idx = {v: i for i, v in enumerate(bm.verts)}
        for v in bm.verts:
            p = R @ v.co + c
            self.verts.append((p.x, p.y, p.z))
        for f in bm.faces:
            self.faces.append(tuple(base + idx[v] for v in f.verts))
        bm.free()

    # --- скруглённый параллелепипед (Bevel в bmesh) ---
    def box(self, center, size, rot=(0.0, 0.0, 0.0), bevel=0.0, seg=2, profile=0.5, taper=None):
        tb = bmesh.new(); bmesh.ops.create_cube(tb, size=1.0)
        for v in tb.verts:
            sx, sy, sz = size
            if taper is not None:
                # taper=(kx, ky): сужение к +Z / -Z (для клиновидных деталей).
                tz = (v.co.z + 0.5)
                sx *= (1.0 - taper[0] * tz); sy *= (1.0 - taper[1] * tz)
            v.co.x *= sx; v.co.y *= sy; v.co.z *= sz
        if bevel > 0.0 and seg > 0:
            b = min(float(bevel), min(size) * 0.48)
            bmesh.ops.bevel(tb, geom=list(tb.edges), offset=b, segments=int(seg), affect='EDGES', clamp_overlap=True, profile=float(profile))
        bmesh.ops.recalc_face_normals(tb, faces=list(tb.faces))
        self.add_bm(tb, center, rot)

    # --- цилиндр/конус с мягкой фаской по ободу ---
    def cyl(self, center, radius, length, axis='Z', seg=32, bevel=0.0, bseg=3, radius2=None, rot=(0.0, 0.0, 0.0), cap=True):
        tb = bmesh.new(); r2 = radius if radius2 is None else radius2
        bmesh.ops.create_cone(tb, cap_ends=bool(cap), cap_tris=False, segments=int(seg), radius1=float(radius), radius2=float(r2), depth=float(length))
        if bevel > 0.0 and cap:
            rim = [e for e in tb.edges if len(e.link_faces) == 2 and e.calc_face_angle(0.0) > 0.5]
            if rim:
                bmesh.ops.bevel(tb, geom=rim, offset=float(bevel), segments=int(bseg), affect='EDGES', clamp_overlap=True, profile=0.5)
        A = axis_matrix(axis)
        for v in tb.verts: v.co = A @ v.co
        bmesh.ops.recalc_face_normals(tb, faces=list(tb.faces))
        self.add_bm(tb, center, rot)

    def sphere(self, center, radius, scale=(1.0, 1.0, 1.0), seg=24, rings=14, rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new(); bmesh.ops.create_uvsphere(tb, u_segments=int(seg), v_segments=int(rings), radius=float(radius))
        for v in tb.verts: v.co.x *= scale[0]; v.co.y *= scale[1]; v.co.z *= scale[2]
        bmesh.ops.recalc_face_normals(tb, faces=list(tb.faces))
        self.add_bm(tb, center, rot)

    # --- тор (гладкое кольцо) ---
    def torus(self, center, major_r, minor_r, axis='Z', major=48, minor=14, scale=(1.0, 1.0, 1.0), rot=(0.0, 0.0, 0.0), arc_start=0.0, arc=6.283185307, tube_scale=None):
        full = abs(arc - 6.283185307) < 1e-4
        nm = major if full else major + 1
        A = axis_matrix(axis)
        base = len(self.verts)
        for i in range(nm):
            a = arc_start + arc * (i / float(major))
            for j in range(minor):
                b = 2.0 * math.pi * j / minor
                rad = major_r + minor_r * math.cos(b)
                p = Vector((rad * math.cos(a) * scale[0], rad * math.sin(a) * scale[1], minor_r * math.sin(b) * scale[2]))
                if tube_scale is not None:
                    # Сплющивание сечения трубки в локальной системе кольца.
                    p = Vector((rad * math.cos(a), rad * math.sin(a), 0.0)) * 1.0 + Vector((math.cos(a) * (-minor_r * math.cos(b) * (1.0 - tube_scale[0])), math.sin(a) * (-minor_r * math.cos(b) * (1.0 - tube_scale[0])), minor_r * math.sin(b) * tube_scale[1]))
                q = A @ p
                self.verts.append((q.x + center[0], q.y + center[1], q.z + center[2]))
        for i in range(major):
            ni = (i + 1) % major if full else min(i + 1, major)
            for j in range(minor):
                a0 = base + i * minor + j; a1 = base + i * minor + (j + 1) % minor
                b0 = base + ni * minor + j; b1 = base + ni * minor + (j + 1) % minor
                self.faces.append((a0, b0, b1, a1))

    # --- трубка по гладкой траектории (провода, поручни, рычаги) ---
    def tube(self, points, radius, sides=10, per_seg=8, closed=False, caps=True, radius_fn=None, scale_xy=None):
        pts = [Vector(p) for p in points]
        if per_seg > 1 and len(pts) > 2 and not closed: pts = catmull(pts, per_seg)
        if closed:
            # Замыкаем гладкой кривой.
            ext = [pts[-1]] + pts + [pts[0], pts[1]]
            sm = catmull(ext, per_seg)
            pts = sm[per_seg:len(sm) - 2 * per_seg + 1]
        n = len(pts)
        if n < 2: return
        tangents = []
        for i in range(n):
            if closed: t = pts[(i + 1) % n] - pts[(i - 1) % n]
            else: t = pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)]
            if t.length < 1e-9: t = Vector((0, 0, 1))
            tangents.append(t.normalized())
        t0 = tangents[0]
        ref = Vector((0, 0, 1)) if abs(t0.dot(Vector((0, 0, 1)))) < 0.9 else Vector((0, 1, 0))
        nrm = (ref - t0 * ref.dot(t0)).normalized()
        base = len(self.verts)
        cur_n = nrm
        for i in range(n):
            t = tangents[i]
            if i > 0:
                # Параллельный перенос нормали.
                axis = tangents[i - 1].cross(t)
                if axis.length > 1e-7:
                    axis.normalize(); ang = tangents[i - 1].angle(t)
                    cur_n = Matrix.Rotation(ang, 3, axis) @ cur_n
                cur_n = (cur_n - t * cur_n.dot(t)).normalized()
            b = t.cross(cur_n).normalized()
            rr = radius_fn(i / float(max(1, n - 1))) if radius_fn is not None else radius
            sx, sy = scale_xy if scale_xy is not None else (1.0, 1.0)
            for j in range(sides):
                a = 2.0 * math.pi * j / sides
                p = pts[i] + cur_n * (rr * math.cos(a) * sx) + b * (rr * math.sin(a) * sy)
                self.verts.append((p.x, p.y, p.z))
        segs = n if closed else n - 1
        for i in range(segs):
            ni = (i + 1) % n
            for j in range(sides):
                a0 = base + i * sides + j; a1 = base + i * sides + (j + 1) % sides
                b0 = base + ni * sides + j; b1 = base + ni * sides + (j + 1) % sides
                self.faces.append((a0, b0, b1, a1))
        if caps and not closed:
            c0 = len(self.verts); self.verts.append((pts[0].x, pts[0].y, pts[0].z))
            c1 = len(self.verts); self.verts.append((pts[-1].x, pts[-1].y, pts[-1].z))
            for j in range(sides):
                self.faces.append((c0, base + (j + 1) % sides, base + j))
                last = base + (n - 1) * sides
                self.faces.append((c1, last + j, last + (j + 1) % sides))

    # --- тело вращения вокруг локальной оси Z (профиль [(r, z), ...]) ---
    def lathe(self, profile, center=(0.0, 0.0, 0.0), axis='Z', seg=36, rot=(0.0, 0.0, 0.0), cap=True):
        A = axis_matrix(axis)
        R = rot_matrix(rot); c = Vector(center)
        base = len(self.verts)
        rings = []
        for (r, z) in profile:
            if r <= 1e-6:
                p = R @ (A @ Vector((0.0, 0.0, z))) + c
                rings.append([len(self.verts)])
                self.verts.append((p.x, p.y, p.z))
            else:
                idxs = []
                for j in range(seg):
                    a = 2.0 * math.pi * j / seg
                    p = R @ (A @ Vector((r * math.cos(a), r * math.sin(a), z))) + c
                    idxs.append(len(self.verts)); self.verts.append((p.x, p.y, p.z))
                rings.append(idxs)
        for k in range(len(rings) - 1):
            r0 = rings[k]; r1 = rings[k + 1]
            if len(r0) == 1 and len(r1) == 1: continue
            if len(r0) == 1:
                for j in range(seg): self.faces.append((r0[0], r1[(j + 1) % seg], r1[j]))
            elif len(r1) == 1:
                for j in range(seg): self.faces.append((r0[j], r0[(j + 1) % seg], r1[0]))
            else:
                for j in range(seg):
                    self.faces.append((r0[j], r0[(j + 1) % seg], r1[(j + 1) % seg], r1[j]))
        if cap:
            if len(rings[0]) > 1:
                self.faces.append(tuple(reversed(rings[0])))
            if len(rings[-1]) > 1:
                self.faces.append(tuple(rings[-1]))

    # --- скруглённая рамка (rounded picture frame) в плоскости XY, толщина по Z ---
    def frame_ring(self, cx, cy, cz, outer_w, outer_h, inner_w, inner_h, depth, r_out=None, r_in=None, seg=6, bevel=0.0, bseg=2, rot=(0.0, 0.0, 0.0)):
        if r_out is None: r_out = min(outer_w, outer_h) * 0.12
        if r_in is None: r_in = min(inner_w, inner_h) * 0.12
        outer = rounded_rect(outer_w, outer_h, r_out, seg)
        inner = rounded_rect(inner_w, inner_h, r_in, seg)
        n = len(outer)
        tb = bmesh.new()
        vf_o = []; vf_i = []; vb_o = []; vb_i = []
        zf = -depth * 0.5; zb = depth * 0.5
        for (x, y) in outer:
            vf_o.append(tb.verts.new((x, y, zf))); vb_o.append(tb.verts.new((x, y, zb)))
        for (x, y) in inner:
            vf_i.append(tb.verts.new((x, y, zf))); vb_i.append(tb.verts.new((x, y, zb)))
        for i in range(n):
            ni = (i + 1) % n
            tb.faces.new((vf_o[i], vf_o[ni], vf_i[ni], vf_i[i]))      # передняя плоскость
            tb.faces.new((vb_o[ni], vb_o[i], vb_i[i], vb_i[ni]))      # задняя плоскость
            tb.faces.new((vf_o[ni], vf_o[i], vb_o[i], vb_o[ni]))      # внешняя боковина
            tb.faces.new((vf_i[i], vf_i[ni], vb_i[ni], vb_i[i]))      # внутренняя боковина
        bmesh.ops.remove_doubles(tb, verts=list(tb.verts), dist=1e-6)
        bmesh.ops.recalc_face_normals(tb, faces=list(tb.faces))
        if bevel > 0.0 and bseg > 0:
            bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(bevel), segments=int(bseg), affect='EDGES', clamp_overlap=True, profile=0.5)
        self.add_bm(tb, (cx, cy, cz), rot)

    # --- скруглённая пластина/панель (extruded rounded rect) ---
    def rounded_plate(self, cx, cy, cz, w, h, depth, r=None, bevel=0.0, bseg=2, seg=6, rot=(0.0, 0.0, 0.0)):
        if r is None: r = min(w, h) * 0.12
        pts = rounded_rect(w, h, r, seg)
        tb = bmesh.new(); vf = []; vb = []
        zf = -depth * 0.5; zb = depth * 0.5
        for (x, y) in pts:
            vf.append(tb.verts.new((x, y, zf))); vb.append(tb.verts.new((x, y, zb)))
        n = len(pts)
        for i in range(n):
            ni = (i + 1) % n
            tb.faces.new((vf[i], vf[ni], vb[ni], vb[i]))
        tb.faces.new(tuple(vf)); tb.faces.new(tuple(reversed(vb)))
        bmesh.ops.recalc_face_normals(tb, faces=list(tb.faces))
        if bevel > 0.0 and bseg > 0:
            bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(bevel), segments=int(bseg), affect='EDGES', clamp_overlap=True, profile=0.5)
        self.add_bm(tb, (cx, cy, cz), rot)

    # --- экструзия плоского 2D-полигона (иконки/пиктограммы) ---
    def poly2d(self, pts, cx, cy, z_front, depth=0.006, rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new()
        zf = z_front - depth * 0.0; zb = z_front + depth
        vf = [tb.verts.new((x, y, zf)) for (x, y) in pts]
        vb = [tb.verts.new((x, y, zb)) for (x, y) in pts]
        try:
            tb.faces.new(vf)
        except Exception:
            pass
        tb.faces.new(tuple(reversed(vb)))
        n = len(pts)
        for i in range(n):
            ni = (i + 1) % n
            tb.faces.new((vf[ni], vf[i], vb[i], vb[ni]))
        bmesh.ops.recalc_face_normals(tb, faces=list(tb.faces))
        self.add_bm(tb, (cx, cy, 0.0), rot)

    # --- плоская полоска-иконка (bar) в плоскости XY ---
    def icon_bar(self, cx, cy, z_front, angle_deg, length, thick, depth=0.004, off=(0.0, 0.0), bevel=0.0012):
        a = math.radians(angle_deg)
        ox = math.cos(a) * off[0] - math.sin(a) * off[1]
        oy = math.sin(a) * off[0] + math.cos(a) * off[1]
        self.box((cx + ox, cy + oy, z_front - depth * 0.5), (length, thick, depth), rot=(0.0, 0.0, angle_deg), bevel=bevel, seg=2)

    def icon_dot(self, cx, cy, z_front, r, depth=0.004, seg=16):
        self.cyl((cx, cy, z_front - depth * 0.5), r, depth, axis='Z', seg=seg, bevel=min(r * 0.35, depth * 0.4), bseg=2)

    def icon_ring(self, cx, cy, z_front, major_r, minor_r, depth=0.004):
        self.torus((cx, cy, z_front - depth * 0.5), major_r, minor_r, axis='Z', major=32, minor=8, scale=(1.0, 1.0, 0.9))

    # --- сборка объекта ---
    def finish(self):
        if not self.verts: return None
        me = bpy.data.meshes.new(self.name + "_mesh")
        bverts = [(-v[0], v[1], v[2]) for v in self.verts]  # Unity -> Blender.
        me.from_pydata(bverts, [], self.faces)
        me.validate(clean_customdata=False); me.update()
        # Согласованность нормалей: все замкнутые детали разворачиваем наружу (после зеркалирования Unity→Blender обход граней
        # мог инвертироваться — без этого в Unity односторонние URP-материалы показывали бы изнанку/пропадали).
        try:
            nb = bmesh.new(); nb.from_mesh(me)
            bmesh.ops.recalc_face_normals(nb, faces=list(nb.faces))
            nb.faces.ensure_lookup_table(); nb.faces.index_update()
            # Разбиваем на связные компоненты и разворачиваем каждую наружу по знаку ориентированного объёма.
            parent = list(range(len(nb.faces)))
            def _find(a):
                while parent[a] != a:
                    parent[a] = parent[parent[a]]; a = parent[a]
                return a
            def _union(a, b):
                ra, rb = _find(a), _find(b)
                if ra != rb: parent[rb] = ra
            for e in nb.edges:
                lf = e.link_faces
                for i in range(1, len(lf)):
                    _union(lf[0].index, lf[i].index)
            comps = {}
            for f in nb.faces:
                comps.setdefault(_find(f.index), []).append(f)
            for root_i, faces_c in comps.items():
                vol = 0.0
                for f in faces_c:
                    vs = [v.co for v in f.verts]; n = len(vs)
                    if n < 3: continue
                    v0 = vs[0]
                    for i in range(1, n - 1):
                        vol += v0.dot(vs[i].cross(vs[i + 1]))
                if vol < -1e-12:
                    bmesh.ops.reverse_faces(nb, faces=faces_c)
            nb.normal_update()
            nb.to_mesh(me); nb.free(); me.update()
        except Exception as e:
            print("WARN recalc normals", self.name, e)
        mat = bpy.data.materials.get(self.material)
        if mat is not None: me.materials.append(mat)
        for p in me.polygons: p.use_smooth = True
        ob = bpy.data.objects.new(self.name, me); bpy.context.scene.collection.objects.link(ob)
        if self.parent is not None: ob.parent = self.parent
        # Контекст для модификаторов.
        for o in bpy.context.selected_objects: o.select_set(False)
        bpy.context.view_layer.objects.active = ob; ob.select_set(True)
        if self.subsurf > 0:
            sub = ob.modifiers.new("Subdivision", 'SUBSURF'); sub.levels = int(self.subsurf); sub.render_levels = int(self.subsurf)
            try: bpy.ops.object.modifier_apply(modifier=sub.name)
            except Exception as e: print("WARN subsurf apply", self.name, e)
            for p in ob.data.polygons: p.use_smooth = True
        wn = ob.modifiers.new("WeightedNormal", 'WEIGHTED_NORMAL'); wn.keep_sharp = True; wn.weight = 50; wn.mode = 'FACE_AREA'
        try: bpy.ops.object.modifier_apply(modifier=wn.name)
        except Exception as e: print("WARN wn apply", self.name, e)
        ob.select_set(False)
        return ob


def new_empty(name, parent=None, location=(0.0, 0.0, 0.0)):
    ob = bpy.data.objects.new(name, None); ob.empty_display_size = 0.15
    ob.location = Vector((-location[0], location[1], location[2]))
    bpy.context.scene.collection.objects.link(ob)
    if parent is not None: ob.parent = parent
    return ob


def export_fbx(path, save_blend=None):
    """Экспорт всей сцены в FBX (как в прежних генераторах кабины: оси Unity, единицы метры)."""
    if save_blend is not None:
        bpy.ops.wm.save_as_mainfile(filepath=save_blend)
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=False, object_types={"MESH", "EMPTY"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z", axis_up="Y", bake_space_transform=False,
        use_mesh_modifiers=True, mesh_smooth_type="FACE",
        add_leaf_bones=False, path_mode="AUTO", embed_textures=False,
    )
    print("RETRO_FBX_OK", path)


def setup_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.unit_settings.system = "METRIC"; sc.unit_settings.scale_length = 1.0
    return sc


def reset_materials():
    # Удаляем старые материалы с теми же именами, чтобы обновить параметры.
    return
