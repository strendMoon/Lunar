# -*- coding: utf-8 -*-
# v1.17.3: чистка геометрии и чистая покраска скафандра по Material Slots (БЕЗ изменения скелета/костей/весов).
#  • НЕ трогает Armature, кости пальцев и существующие веса (все меши тела — жёсткие, 1 кость = вес 1.0; новые вершины полос
#    наследуют ту же единственную группу);
#  • сварка дублей вершин (remove_doubles 0.001) на GLB-деталях (шлем, визор, куртка, штаны, рюкзак), удаление вырожденных
#    и дублирующихся граней, пересчёт нормалей наружу, гладкое сглаживание с острыми рёбрами (Auto Smooth 36°);
#  • цветные полосы скафандра — аккуратные внешние оболочки-пояса (+0.003 м по нормали с бортиками) по рёбрам-кольцам
#    (плоскости реза z), без зубцов и z-fighting; визор вынесен наружу на +0.0025 м и получил единый материал стекла;
#  • чистые слоты материалов: Mat_Helmet_Body, Mat_Helmet_Visor, Mat_Suit_Jacket, Mat_Suit_Pants, Mat_Suit_Boots,
#    Mat_Suit_Accents (оранжевые вставки), Mat_Suit_Accents_Dark (тёмно-синие), Mat_Suit_Accents_Light (перчатки/рюкзак), Mat_Helmet_Lamp.
# Запуск: blender --background --python Tools/Blender/polish_crew_materials.py
import bpy, bmesh, math, os, sys, shutil
from mathutils import Vector, Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
FBX = os.path.join(ROOT, 'Assets', 'Models', 'Character', 'StylizedCrewMember.fbx')
PRE = os.path.join(ROOT, 'Logs', 'StylizedCrewMember_rigged_prepolish.fbx')  # исходник до полировки (с пальцами)

if not os.path.exists(PRE):
    os.makedirs(os.path.dirname(PRE), exist_ok=True); shutil.copy2(FBX, PRE); print('[Polish] saved pre-polish copy:', PRE)
else:
    shutil.copy2(PRE, FBX); print('[Polish] restored pre-polish source from:', PRE)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=FBX)
scene = bpy.context.scene
rig = next(o for o in scene.objects if o.type == 'ARMATURE')
bones_before = [(b.name, tuple(round(x, 5) for x in b.head_local), tuple(round(x, 5) for x in b.tail_local)) for b in rig.data.bones]
hand_groups_before = {n: [g.name for g in bpy.data.objects[n].vertex_groups] for n in ('ArmL_Hand', 'ArmR_Hand')}

# ---------------- Материалы (имена = слоты; цвета в Unity задаются PlayerBody/CharacterProfile) ----------------
PALETTE = {
    'Mat_Helmet_Body': ((0.87, 0.84, 0.77), 0.05, 0.44, None),
    'Mat_Helmet_Visor': ((0.035, 0.070, 0.095), 0.45, 0.14, (0.015, 0.035, 0.055)),
    'Mat_Helmet_Lamp': ((0.95, 0.88, 0.70), 0.0, 0.30, (0.90, 0.80, 0.55)),
    'Mat_Suit_Jacket': ((0.87, 0.84, 0.77), 0.05, 0.47, None),
    'Mat_Suit_Pants': ((0.85, 0.82, 0.75), 0.05, 0.47, None),
    'Mat_Suit_Boots': ((0.64, 0.64, 0.62), 0.06, 0.44, None),
    'Mat_Suit_Accents': ((0.86, 0.29, 0.055), 0.08, 0.42, None),
    'Mat_Suit_Accents_Dark': ((0.065, 0.105, 0.175), 0.20, 0.42, None),
    'Mat_Suit_Accents_Light': ((0.78, 0.79, 0.76), 0.10, 0.46, None),
}
MATS = {}
for name, (col, metal, rough, em) in PALETTE.items():
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True; bs = m.node_tree.nodes.get('Principled BSDF')
    if bs is not None:
        bs.inputs['Base Color'].default_value = (col[0], col[1], col[2], 1.0)
        bs.inputs['Metallic'].default_value = metal; bs.inputs['Roughness'].default_value = rough
        if em is not None:
            bs.inputs['Emission Color'].default_value = (em[0], em[1], em[2], 1.0); bs.inputs['Emission Strength'].default_value = 1.0
        elif 'Emission Strength' in bs.inputs: bs.inputs['Emission Strength'].default_value = 0.0
    m.diffuse_color = (col[0], col[1], col[2], 1.0)
    MATS[name] = m

def assign_single(obj, matname):
    """Одна материал-зона на весь объект: чистим слоты, все полигоны → Mat_* (геометрия/веса не трогаются)."""
    me = obj.data
    me.materials.clear(); me.materials.append(MATS[matname])
    for p in me.polygons: p.material_index = 0

# name -> (primary, bands [(z0,z1,accent_material)], mode)  mode: 'polish' (GLB: сварка+полосы+сглаживание), 'visor', 'hands', 'flat'
PARTS = {
    'JacketTorso': ('Mat_Suit_Jacket', [(1.045, 1.13, 'Mat_Suit_Accents_Dark')], 'polish'),
    # Верх рукавов — без поясов: у плеча рукав пересекается с торсом, любой пояс давал бы зубцы на стыке.
    'JacketArmL_Upper': ('Mat_Suit_Jacket', [], 'polish'),
    'JacketArmR_Upper': ('Mat_Suit_Jacket', [], 'polish'),
    'JacketArmL_Forearm': ('Mat_Suit_Jacket', [(0.955, 1.015, 'Mat_Suit_Accents')], 'polish'),
    'JacketArmR_Forearm': ('Mat_Suit_Jacket', [(0.955, 1.015, 'Mat_Suit_Accents')], 'polish'),
    'PantsThighL': ('Mat_Suit_Pants', [(0.55, 0.62, 'Mat_Suit_Accents')], 'polish'),
    'PantsThighR': ('Mat_Suit_Pants', [(0.55, 0.62, 'Mat_Suit_Accents')], 'polish'),
    'PantsShinL': ('Mat_Suit_Pants', [(0.245, 0.305, 'Mat_Suit_Accents'), (0.455, 0.52, 'Mat_Suit_Accents_Dark')], 'polish'),
    'PantsShinR': ('Mat_Suit_Pants', [(0.245, 0.305, 'Mat_Suit_Accents'), (0.455, 0.52, 'Mat_Suit_Accents_Dark')], 'polish'),
    'Helmet': ('Mat_Helmet_Body', [], 'helmet'),
    'HelmetAntennaL': ('Mat_Helmet_Body', [], 'polish'),
    'HelmetAntennaR': ('Mat_Helmet_Body', [], 'polish'),
    'LampL': ('Mat_Helmet_Lamp', [], 'polish'),
    'LampR': ('Mat_Helmet_Lamp', [], 'polish'),
    'Backpack': ('Mat_Suit_Accents_Light', [], 'polish'),
    'ArmL_Hand': ('Mat_Suit_Accents_Light', [], 'hands'),
    'ArmR_Hand': ('Mat_Suit_Accents_Light', [], 'hands'),
    'SuitBootL': ('Mat_Suit_Boots', [], 'flat'),
    'SuitBootR': ('Mat_Suit_Boots', [], 'flat'),
    # Скрытые под скафандром базовые части (видны в гражданском превью/при снятии экипировки) — тоже чистая палитра.
    'BaseTorso': ('Mat_Suit_Jacket', [], 'flat'),
    'ArmL_Upper': ('Mat_Suit_Jacket', [], 'flat'), 'ArmR_Upper': ('Mat_Suit_Jacket', [], 'flat'),
    'ArmL_Forearm': ('Mat_Suit_Jacket', [], 'flat'), 'ArmR_Forearm': ('Mat_Suit_Jacket', [], 'flat'),
    'LegL_Thigh': ('Mat_Suit_Pants', [], 'flat'), 'LegR_Thigh': ('Mat_Suit_Pants', [], 'flat'),
    'LegL_Shin': ('Mat_Suit_Pants', [], 'flat'), 'LegR_Shin': ('Mat_Suit_Pants', [], 'flat'),
    'LegL_Foot': ('Mat_Suit_Boots', [], 'flat'), 'LegR_Foot': ('Mat_Suit_Boots', [], 'flat'),
}
HELMET_JOIN = ['Helmet', 'HelmetCrest', 'HelmetJaw', 'HelmetEarL', 'HelmetEarR', 'HelmetVisorFrame', 'HelmetStripe', 'HelmetVentL', 'HelmetVentR', 'Visor']
# v1.17.3c: единый скафандр (торс+рукава+штаны) — сварка стыков в одну сетку, чтобы при анимации рук/ног не расходились зубцы.
SUIT_JOIN = ['JacketTorso', 'JacketArmL_Upper', 'JacketArmR_Upper', 'JacketArmL_Forearm', 'JacketArmR_Forearm', 'PantsThighL', 'PantsThighR', 'PantsShinL', 'PantsShinR']

BAND_OFFSET = 0.0032  # внешний отступ декоративных полос, м (исключает z-fighting)
# v1.17.3b: сферические «суставы»-заполнители в тех же мешах (та же кость, вес 1.0) — закрывают щели-зубцы на стыках
# рукав↔торс (плечо) и штаны↔куртка (бедро) при повороте рук/ног в анимациях.
FILL_SPHERES = {}  # не нужны: после объединения SuitBody стыки сварены в единую сетку
def polish_bmesh(obj, primary, bands, visor=False, fills=None):
    me = obj.data
    try:
        bpy.context.view_layer.objects.active = obj
        for o in bpy.context.selected_objects: o.select_set(False)
        obj.select_set(True)
        if getattr(me, 'has_custom_normals', False):
            bpy.ops.mesh.customdata_custom_splitnormals_clear()
    except Exception as e:
        print('[Polish] normals clear warn', obj.name, e)

    mw = obj.matrix_world.copy(); mwi = mw.inverted(); rot3 = mwi.to_3x3().transposed()
    bm = bmesh.new(); bm.from_mesh(me)
    v0, f0 = len(bm.verts), len(bm.faces)
    # 1) Сварка дублей (triangle-soup GLB → связная сетка) и чистка мусора.
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=0.001)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-5, edges=bm.edges[:])
    seen = set(); dup = []
    for f in bm.faces:
        key = frozenset(v for v in f.verts)
        if key in seen or f.calc_area() < 1e-10: dup.append(f)
        else: seen.add(key)
    if dup: bmesh.ops.delete(bm, geom=dup, context='FACES')
    # 2) Разрез плоскостями z на границах декоративных полос → ровные кольцевые Edge Loops.
    cut_zs = sorted(set(z for (z0, z1, _) in bands for z in (z0, z1)))
    for z in cut_zs:
        p_loc = mwi @ Vector((0.0, 0.0, z)); n_loc = (rot3 @ Vector((0.0, 0.0, 1.0))).normalized()
        bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5, plane_co=p_loc, plane_no=n_loc, clear_inner=False, clear_outer=False)
    # 3) Нормали наружу.
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.normal_update()
    if visor:
        for v in bm.verts: v.co += v.normal * 0.0025
    # 4) Базовый материал.
    mat_names = [primary] + [b[2] for b in bands]
    uniq = []
    for mn in mat_names:
        if mn not in uniq: uniq.append(mn)
    idx_of = {mn: i for i, mn in enumerate(uniq)}
    orig = bm.faces.layers.int.new('orig')
    for f in bm.faces: f.material_index = 0; f[orig] = 1
    # 5) Декоративные пояса: дублируем грани полосы, выносим по нормали на +BAND_OFFSET и закрываем бортиками к базе.
    for (z0, z1, accent) in bands:
        bm.normal_update()
        sel = [f for f in bm.faces if f[orig] == 1 and (z0 + 1e-3) < (mw @ f.calc_center_median()).z < (z1 - 1e-3)]
        if not sel: print('[Polish] WARN empty band', obj.name, z0, z1); continue
        vmap = {}; inv = {}
        for f in sel:
            for v in f.verts:
                if v not in vmap:
                    nv = bm.verts.new(v.co + v.normal * BAND_OFFSET); vmap[v] = nv; inv[nv] = v
        new_faces = []
        for f in sel:
            nf = bm.faces.new([vmap[v] for v in f.verts]); nf.material_index = idx_of[accent]; nf[orig] = 0; new_faces.append(nf)
        ecount = {}; edir = {}
        for nf in new_faces:
            vs = nf.verts[:]
            for i in range(len(vs)):
                a = vs[i]; b = vs[(i + 1) % len(vs)]; k = frozenset((a, b))
                ecount[k] = ecount.get(k, 0) + 1; edir[k] = (a, b)
        for k, c in ecount.items():
            if c == 1:
                a, b = edir[k]
                sf = bm.faces.new((a, inv[a], inv[b], b)); sf.material_index = idx_of[accent]; sf[orig] = 0
        print('[Polish] %s band z=[%.3f..%.3f] %s faces=%d' % (obj.name, z0, z1, accent, len(sel)))
    # 5b) Сферические заполнители суставов (плечо/бедро) в этом же меше — материал основы, та же группа/вес.
    for (wc, rad) in (fills or []):
        c_loc = mwi @ Vector(wc)
        ret = bmesh.ops.create_uvsphere(bm, u_segments=24, v_segments=12, radius=float(rad), matrix=Matrix.Translation(c_loc), calc_uvs=False)
        nv = set(ret['verts']); nf = [f for f in bm.faces if all(v in nv for v in f.verts)]
        for f in nf: f.material_index = 0; f[orig] = 0; f.smooth = True
        print('[Polish] %s joint filler sphere at %s r=%.3f faces=%d' % (obj.name, str(wc), rad, len(nf)))
    # 6) Слоты материалов ВАЖНО заполнить ДО bm.to_mesh (me.materials.clear() сбрасывает material_index полигонов).
    me.materials.clear()
    for mn in uniq: me.materials.append(MATS[mn])
    bm.to_mesh(me); bm.free()
    # Гладкое сглаживание с острыми рёбрами > 36°.
    for p in me.polygons: p.use_smooth = True
    try: me.set_sharp_from_angle(angle=math.radians(36.0))
    except Exception as e: print('[Polish] sharp warn', obj.name, e)
    me.update()
    # 7) Веса: все вершины (включая новые) — в единственную группу части с весом 1.0 (существующие веса не меняются).
    if obj.vertex_groups:
        gname = obj.vertex_groups[0].name
        for g in list(obj.vertex_groups)[1:]: pass  # не трогаем существующие группы
        obj.vertex_groups[0].add(list(range(len(me.vertices))), 1.0, 'REPLACE')
    print('[Polish] %s: verts %d→%d faces %d→%d mats=%s' % (obj.name, v0, len(me.vertices), f0, len(me.polygons), uniq))

def cut_plane_world(bm, mwi, rot3, p_world, n_world):
    p_loc = mwi @ Vector(p_world); n_loc = (rot3 @ Vector(n_world)).normalized()
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5, plane_co=p_loc, plane_no=n_loc, clear_inner=False, clear_outer=False)

def build_clean_helmet():
    """Собирает все части шлема/визора (триангулярные куски одного GLB-купола) в единый чистый меш:
    сварка дублей убирает зубчатые швы, визор — ровная зона по плоскости-окну (без наложения слоёв),
    сзади — аккуратный внешний пояс-полоса +0.0025 м. Кость/вес не меняются (HeadRoot = 1.0)."""
    objs = [bpy.data.objects[n] for n in HELMET_JOIN if n in bpy.data.objects]
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = bpy.data.objects['Helmet']
    bpy.ops.object.join()
    obj = bpy.data.objects['Helmet']; me = obj.data
    # Все вершины объединённого шлема имели вес 1.0 на HeadRoot — оставляем одну группу HeadRoot.
    for g in list(obj.vertex_groups):
        if g.name != 'HeadRoot': obj.vertex_groups.remove(g)
    if 'HeadRoot' not in [g.name for g in obj.vertex_groups]: obj.vertex_groups.new(name='HeadRoot')
    try:
        bpy.context.view_layer.objects.active = obj
        if getattr(me, 'has_custom_normals', False): bpy.ops.mesh.customdata_custom_splitnormals_clear()
    except Exception as e: print('[Polish] helmet normals clear warn', e)
    mw = obj.matrix_world.copy(); mwi = mw.inverted(); rot3 = mwi.to_3x3().transposed()
    bm = bmesh.new(); bm.from_mesh(me)
    v0, f0 = len(bm.verts), len(bm.faces)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=0.001)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-5, edges=bm.edges[:])
    seen = set(); dup = []
    for f in bm.faces:
        key = frozenset(v for v in f.verts)
        if key in seen or f.calc_area() < 1e-10: dup.append(f)
        else: seen.add(key)
    if dup: bmesh.ops.delete(bm, geom=dup, context='FACES')
    # Плоскости-окно визора: |x|=0.205, z=1.585/1.925, y=-0.02 (передняя часть купола).
    for px, nx in ((0.205, 1), (-0.205, 1), (0.0, 0)):
        if nx == 1: cut_plane_world(bm, mwi, rot3, (px, 0, 0), (1, 0, 0))
    for z in (1.585, 1.925): cut_plane_world(bm, mwi, rot3, (0, 0, z), (0, 0, 1))
    cut_plane_world(bm, mwi, rot3, (0, -0.02, 0), (0, 1, 0))
    # Полоса-акцент на затылке: |x|=0.10, y=0.13, z=1.755/1.925.
    for x in (0.10, -0.10): cut_plane_world(bm, mwi, rot3, (x, 0, 0), (1, 0, 0))
    for z in (1.755, 1.925): cut_plane_world(bm, mwi, rot3, (0, 0, z), (0, 0, 1))
    cut_plane_world(bm, mwi, rot3, (0, 0.13, 0), (0, 1, 0))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); bm.normal_update()
    mats = ['Mat_Helmet_Body', 'Mat_Helmet_Visor', 'Mat_Suit_Accents']
    idx = {mn: i for i, mn in enumerate(mats)}
    for f in bm.faces:
        c = mw @ f.calc_center_median()
        visor = (abs(c.x) < 0.205 and 1.585 < c.z < 1.925 and c.y < -0.02)
        f.material_index = idx['Mat_Helmet_Visor'] if visor else idx['Mat_Helmet_Body']
    # Внешний пояс-полоса на затылке.
    orig = bm.faces.layers.int.new('orig')
    for f in bm.faces: f[orig] = 1
    bm.normal_update()
    sel = []
    for f in bm.faces:
        c = mw @ f.calc_center_median()
        if abs(c.x) < 0.10 - 1e-3 and 1.755 + 1e-3 < c.z < 1.925 - 1e-3 and c.y > 0.13 + 1e-3 and f.material_index == idx['Mat_Helmet_Body']:
            sel.append(f)
    vmap = {}; inv = {}
    for f in sel:
        for v in f.verts:
            if v not in vmap:
                nv = bm.verts.new(v.co + v.normal * 0.0025); vmap[v] = nv; inv[nv] = v
    new_faces = []
    for f in sel:
        nf = bm.faces.new([vmap[v] for v in f.verts]); nf.material_index = idx['Mat_Suit_Accents']; nf[orig] = 0; new_faces.append(nf)
    ec = {}; ed = {}
    for nf in new_faces:
        vs = nf.verts[:]
        for i in range(len(vs)):
            a = vs[i]; b = vs[(i + 1) % len(vs)]; k = frozenset((a, b)); ec[k] = ec.get(k, 0) + 1; ed[k] = (a, b)
    for k, c in ec.items():
        if c == 1:
            a, b = ed[k]; sf = bm.faces.new((a, inv[a], inv[b], b)); sf.material_index = idx['Mat_Suit_Accents']; sf[orig] = 0
    me.materials.clear()
    for mn in mats: me.materials.append(MATS[mn])
    bm.to_mesh(me); bm.free()
    for p in me.polygons: p.use_smooth = True
    try: me.set_sharp_from_angle(angle=math.radians(38.0))
    except Exception as e: print('[Polish] sharp warn helmet', e)
    me.update()
    obj.vertex_groups['HeadRoot'].add(list(range(len(me.vertices))), 1.0, 'REPLACE')
    print('[Polish] HELMET merged/cleaned: verts %d→%d faces %d→%d mats=%s visorFaces=%d stripeFaces=%d' % (v0, len(me.vertices), f0, len(me.polygons), mats, sum(1 for p in me.polygons if p.material_index == 1), sum(1 for p in me.polygons if p.material_index == 2)))

def join_suit_parts():
    objs = [bpy.data.objects[n] for n in SUIT_JOIN if n in bpy.data.objects]
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = bpy.data.objects['JacketTorso']
    bpy.ops.object.join()
    obj = bpy.data.objects['JacketTorso']; obj.name = 'SuitBody'; obj.data.name = 'SuitBody_Mesh'; me = obj.data
    # Уникальные слоты материалов после join.
    old_mats = list(me.materials); uniq = []
    for m in old_mats:
        if m not in uniq: uniq.append(m)
    remap = {i: uniq.index(m) for i, m in enumerate(old_mats)}
    new_idx = [remap[p.material_index] for p in me.polygons]
    me.materials.clear()
    for m in uniq: me.materials.append(m)
    for p, ni in zip(me.polygons, new_idx): p.material_index = ni
    # Сварка стыков торс↔рукава↔штаны в единую сетку (веса на сваренных швах нормализуются).
    bm = bmesh.new(); bm.from_mesh(me); v0 = len(bm.verts)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=0.001)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-5, edges=bm.edges[:])
    seen = set(); dup = []
    for f in bm.faces:
        key = frozenset(v for v in f.verts)
        if key in seen or f.calc_area() < 1e-10: dup.append(f)
        else: seen.add(key)
    if dup: bmesh.ops.delete(bm, geom=dup, context='FACES')
    bm.to_mesh(me); bm.free()
    for p in me.polygons: p.use_smooth = True
    try: me.set_sharp_from_angle(angle=math.radians(36.0))
    except Exception as e: print('[Polish] sharp warn SuitBody', e)
    me.update()
    # Нормализация весов (только сваренные швы; у остальных вершин сумма уже 1.0).
    groups = obj.vertex_groups; fixed = 0; zero = 0
    for v in me.vertices:
        infl = [(g.group, g.weight) for g in v.groups]
        tot = sum(w for _, w in infl)
        if tot < 1e-6: zero += 1; continue
        if abs(tot - 1.0) > 1e-4:
            for gi, w in infl: groups[gi].add([v.index], w / tot, 'REPLACE')
            fixed += 1
    print('[Polish] SUITBODY joined: verts %d→%d faces=%d groups=%s mats=%s weightsFixed=%d zeroWeight=%d' % (v0, len(me.vertices), len(me.polygons), [g.name for g in groups], [m.name for m in uniq], fixed, zero))

stats = {'polished': 0, 'bands': 0}
for name, (primary, bands, mode) in PARTS.items():
    obj = bpy.data.objects.get(name)
    if obj is None: print('[Polish] WARN missing part', name); continue
    if mode == 'helmet':
        build_clean_helmet(); stats['polished'] += 1
    elif mode == 'hands':
        assign_single(obj, primary)  # только слоты материалов; геометрия/веса кистей не трогаются!
        print('[Polish] %s: material slots → %s (geometry/weights untouched)' % (name, primary)); stats['polished'] += 1
    elif mode == 'flat':
        assign_single(obj, primary); stats['polished'] += 1
    else:
        polish_bmesh(obj, primary, bands, visor=(mode == 'visor'), fills=FILL_SPHERES.get(name)); stats['polished'] += 1; stats['bands'] += len(bands)

join_suit_parts()  # v1.17.3c: единый скафандр (торс+рукава+штаны) — сварка швов

# ---------------- v1.17.4: сглаживание весов на сгибах (плечи/подмышки, локти, запястья) ----------------
def smooth_suit_weights():
    """bpy.ops.object.vertex_group_smooth(factor=0.5, repeat=3) строго в локальных зонах сгибов:
    плечо/подмышка (вокруг сустава ±0.33, z 1.42), локоть (z 1.11), срез рукава у запястья (z 0.90)."""
    obj = bpy.data.objects['SuitBody']; me = obj.data; mw = obj.matrix_world.copy()
    bpy.ops.object.select_all(action='DESELECT'); obj.select_set(True); bpy.context.view_layer.objects.active = obj
    sel = 0
    for v in me.vertices:
        p = mw @ v.co; ax = abs(p.x)
        shoulder = ((p - Vector((math.copysign(0.33, p.x), 0.0, 1.42))).length <= 0.12) if ax > 0.14 else False
        elbow = ((p - Vector((math.copysign(0.34, p.x), 0.0, 1.11))).length <= 0.070) if ax > 0.22 else False
        wrist = ((p - Vector((math.copysign(0.46, p.x), -0.04, 0.885))).length <= 0.065) if ax > 0.30 else False
        v.select = bool(shoulder or elbow or wrist)
        if v.select: sel += 1
    bpy.ops.object.mode_set(mode='EDIT')
    res = bpy.ops.object.vertex_group_smooth(group_select_mode='BONE_DEFORM', factor=0.5, repeat=3)
    bpy.ops.object.mode_set(mode='OBJECT')
    print('[Polish] WEIGHT SMOOTH (vertex_group_smooth factor=0.5 repeat=3): result=%s selectedVerts=%d (joint-local shoulders/elbows/wrists)' % (str(res), sel))

def add_wrist_gaskets():
    """Закрывает открытые торцы рукавов на запястьях: тёмная гофрированная вставка-гармошка (Mat_Suit_Accents_Dark)
    с глухой крышкой сверху (плотно в срезе рукава) и телескопическим хвостовиком на 5–6 см внутрь перчатки.
    100% вес на кости предплечья ArmLElbow/ArmRElbow (в составе SuitBody), кисти/пальцы не затрагиваются."""
    obj = bpy.data.objects['SuitBody']; me = obj.data; mw = obj.matrix_world.copy(); mwi = mw.inverted()
    mats = [m.name if m else '' for m in me.materials]
    if 'Mat_Suit_Accents_Dark' not in mats:
        print('[Polish] WARN no Mat_Suit_Accents_Dark slot for gasket'); return
    mi = mats.index('Mat_Suit_Accents_Dark')
    bm = bmesh.new(); bm.from_mesh(me); seg = 28
    # Габариты подобраны строго внутри среза рукава (rx≈0.085, ry≈0.103) и запястья перчатки (rx≈0.085, ry≈0.118):
    # в покое уплотнитель полностью скрыт, при сгибе запястья виден тёмный гофрированный сильфон, пустоты нет.
    rings = [(0.890, 0.074, 0.094), (0.884, 0.070, 0.090), (0.876, 0.060, 0.078), (0.868, 0.065, 0.083), (0.860, 0.058, 0.076),
             (0.852, 0.064, 0.082), (0.844, 0.057, 0.075), (0.836, 0.063, 0.081), (0.828, 0.056, 0.074), (0.818, 0.052, 0.070), (0.810, 0.046, 0.064)]
    side_verts = {}
    for side, cx, bone in ((1.0, 0.4475, 'ArmLElbow'), (-1.0, -0.4475, 'ArmRElbow')):
        cy = -0.0320; ring_verts = []; allv = []
        for (z, rx, ry) in rings:
            row = []
            for i in range(seg):
                a = 2.0 * math.pi * i / seg
                row.append(bm.verts.new(mwi @ Vector((cx + rx * math.cos(a), cy + ry * math.sin(a), z))))
            ring_verts.append(row); allv.extend(row)
        top_c = bm.verts.new(mwi @ Vector((cx, cy, 0.891))); bot_c = bm.verts.new(mwi @ Vector((cx, cy, 0.807))); allv.extend([top_c, bot_c])
        new_faces = []
        for r in range(len(rings) - 1):
            for i in range(seg):
                j = (i + 1) % seg
                new_faces.append(bm.faces.new((ring_verts[r][i], ring_verts[r][j], ring_verts[r + 1][j], ring_verts[r + 1][i])))
        for i in range(seg):
            j = (i + 1) % seg
            new_faces.append(bm.faces.new((top_c, ring_verts[0][j], ring_verts[0][i])))
            new_faces.append(bm.faces.new((bot_c, ring_verts[-1][i], ring_verts[-1][j])))
        bmesh.ops.recalc_face_normals(bm, faces=new_faces)
        for f in new_faces: f.material_index = mi; f.smooth = True
        side_verts[bone] = allv
    bm.verts.index_update()
    idx_by_bone = {bone: [v.index for v in vs] for bone, vs in side_verts.items()}
    bm.to_mesh(me); bm.free(); me.update()
    for bone, idxs in idx_by_bone.items():
        g = obj.vertex_groups.get(bone) or obj.vertex_groups.new(name=bone)
        g.add(idxs, 1.0, 'REPLACE')
        print('[Polish] WRIST GASKET %s: cuff plug + 3-rib bellows z=0.894..0.809 (telescopic into glove ~5-6 cm), verts=%d group=%s mat=Mat_Suit_Accents_Dark' % (bone, len(idxs), bone))

smooth_suit_weights()  # v1.17.4: плавные веса на плечах/локтях/запястьях (до добавления вставок)
add_wrist_gaskets()    # v1.17.4: закрытие торцов рукавов + гофрированный телескопический уплотнитель внутрь перчатки


# Контроль неизменности скелета и групп кистей.
bones_after = [(b.name, tuple(round(x, 5) for x in b.head_local), tuple(round(x, 5) for x in b.tail_local)) for b in rig.data.bones]
hand_groups_after = {n: [g.name for g in bpy.data.objects[n].vertex_groups] for n in ('ArmL_Hand', 'ArmR_Hand')}
print('[Polish] armature unchanged:', 'OK' if bones_before == bones_after else 'CHANGED', 'bones=', len(bones_after))
print('[Polish] hand weights groups unchanged:', 'OK' if hand_groups_before == hand_groups_after else 'CHANGED')

# ---------------- Экспорт FBX (настройки идентичны генератору) ----------------
bpy.ops.object.select_all(action='SELECT'); bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.fbx(
    filepath=FBX, use_selection=False, object_types={'MESH', 'ARMATURE', 'EMPTY'},
    apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    add_leaf_bones=False, bake_anim=False, bake_space_transform=False, mesh_smooth_type='FACE',
    use_mesh_modifiers=False, path_mode='AUTO', embed_textures=False
)
print('[Polish] POLISH_CREW_MATERIALS_OK parts=%d bands=%d bones=%d -> %s' % (stats['polished'], stats['bands'], len(bones_after), FBX))
