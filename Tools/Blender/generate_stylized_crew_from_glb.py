# -*- coding: utf-8 -*-
# v0.89: сборка финального персонажа из GLB-референса (Tripo) + базовых частей кастомизации.
#  • импорт Tools/Blender/StylizedCrewSource.glb, удаление подиума и повреждённых фрагментов обуви;
#  • раскрой по плоскостям и покраска по референсу (кремовый / orange / navy / бронзово-золотой визор / серые перчатки);
#  • разбиение на 28 сменных частей скафандра (остальные 70 частей кастомизации — из StylizedCrewBase.fbx);
#  • чистые ботинки SuitBootL/R берутся из базовой модели и подгоняются под стойку GLB;
#  • экспорт FBX с тем же скелетом (12 костей), 98 частями и весами 1.0.
import bpy, bmesh, math, os
from mathutils import Vector, Matrix
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
SRC_GLB = os.path.join(ROOT, 'Tools', 'Blender', 'StylizedCrewSource.glb')
SRC_BASE = os.path.join(ROOT, 'Tools', 'Blender', 'StylizedCrewBase.fbx')
OUT = os.path.join(ROOT, 'Assets', 'Models', 'Character', 'StylizedCrewMember.fbx')
TARGET_H = 2.02
CUT_Z = 0.21
# v0.91: линия отреза кисти по запястью — наклонная (как на референсе пользователя): z = WRIST_Z0 + WRIST_SLOPE * y.
WRIST_Z0 = 0.8848
WRIST_SLOPE = 0.22
HAND_AXIS_Y = -0.04  # Ось предплечья по Y (вокруг неё кисть разворачивается на 180°).

PALETTE = {
    'CharSkin': ((0.86, 0.68, 0.56), 0.0, 0.42, None),
    'CharHair': ((0.16, 0.12, 0.10), 0.0, 0.30, None),
    'CharClothTop': ((0.82, 0.79, 0.72), 0.05, 0.55, None),
    'CharClothLegs': ((0.78, 0.76, 0.70), 0.05, 0.55, None),
    'CharGlove': ((0.80, 0.79, 0.74), 0.02, 0.50, None),
    'CharBoot': ((0.70, 0.70, 0.67), 0.05, 0.48, None),
    'CharSuitDark': ((0.065, 0.105, 0.175), 0.20, 0.44, None),
    'CharAccent': ((0.095, 0.165, 0.285), 0.25, 0.42, None),
    'CharHazard': ((0.84, 0.66, 0.24), 0.35, 0.40, (0.10, 0.07, 0.02)),
    'CharDark': ((0.045, 0.050, 0.060), 0.20, 0.40, None),
    'CharEyeWhite': ((0.95, 0.95, 0.92), 0.0, 0.55, None),
    'CharVisor': ((0.105, 0.085, 0.035), 0.55, 0.22, (0.05, 0.035, 0.01)),
    'CharTacticalVisor': ((0.05, 0.25, 0.38), 0.55, 0.88, (0.08, 0.55, 0.9)),
    'CharJacket': ((0.87, 0.84, 0.77), 0.05, 0.55, None),
    'CharJacketTrim': ((0.86, 0.29, 0.055), 0.08, 0.42, None),
    'CharPants': ((0.85, 0.82, 0.75), 0.05, 0.52, None),
    'CharPack': ((0.78, 0.79, 0.76), 0.10, 0.46, None),
    'CharLed': ((0.86, 0.62, 0.24), 0.0, 0.35, (0.55, 0.32, 0.08)),
    'CharSuit': ((0.87, 0.84, 0.77), 0.05, 0.52, None),
    'CharCivilAccent': ((0.095, 0.165, 0.285), 0.20, 0.42, None),
}

def base_mat_name(n):
    if not n: return ''
    return n.split('.')[0]

def make_palette_materials():
    mats = {}
    for name, (col, metal, rough, em) in PALETTE.items():
        m = bpy.data.materials.get(name)
        if m is None:
            m = bpy.data.materials.new(name); m.use_nodes = True
        m.use_nodes = True
        bs = m.node_tree.nodes.get('Principled BSDF')
        if bs is not None:
            bs.inputs['Base Color'].default_value = (col[0], col[1], col[2], 1.0)
            bs.inputs['Metallic'].default_value = metal
            bs.inputs['Roughness'].default_value = rough
            if em is not None:
                bs.inputs['Emission Color'].default_value = (em[0], em[1], em[2], 1.0)
                bs.inputs['Emission Strength'].default_value = 1.0
            else:
                if 'Emission Strength' in bs.inputs: bs.inputs['Emission Strength'].default_value = 0.0
        m.diffuse_color = (col[0], col[1], col[2], 1.0)
        mats[name] = m
    return mats

def dist_seg(p, a, b):
    ab = b - a; t = max(0.0, min(1.0, (p - a).dot(ab) / max(1e-9, ab.length_squared)))
    return (p - (a + ab * t)).length

# ---------------- 1. Импорт GLB, удаление подиума, ориентация/масштаб ----------------
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=SRC_GLB)
glb = [x for x in bpy.context.scene.objects if x.type == 'MESH'][0]
me = glb.data
# Связные компоненты (сырые координаты GLB) — 8 нижних компонентов = подиум + обломки, их удаляем.
bm = bmesh.new(); bm.from_mesh(me); bm.verts.ensure_lookup_table()
visited = set(); comps = []
for v in bm.verts:
    if v.index in visited: continue
    st = [v]; visited.add(v.index); vs = []
    while st:
        cur = st.pop(); vs.append(cur.index)
        for e in cur.link_edges:
            ov = e.other_vert(cur)
            if ov.index not in visited: visited.add(ov.index); st.append(ov)
    comps.append(vs)
bm.free()
comps.sort(key=lambda vs: min(me.vertices[i].co.z for i in vs))
ped = set(i for vs in comps[:8] for i in vs)
bm = bmesh.new(); bm.from_mesh(me); bm.verts.ensure_lookup_table()
bmesh.ops.delete(bm, geom=[bm.verts[i] for i in ped], context='VERTS')
# rotate +90° вокруг Z: фронт GLB (-X) -> -Y (как в наших FBX-осях)
bmesh.ops.transform(bm, matrix=Matrix.Rotation(math.radians(90), 4, 'Z'), verts=bm.verts)
zs = [v.co.z for v in bm.verts]; zmin, zmax = min(zs), max(zs); S = TARGET_H / (zmax - zmin)
T = Matrix.Translation((0, 0, -zmin * S)) @ Matrix.Scale(S, 4)
bmesh.ops.transform(bm, matrix=T, verts=bm.verts)
bm.to_mesh(me); bm.free(); me.update()
print(f'[CrewGLB] clean transform: scale={S:.4f} height={zmax-zmin:.4f}')

# Раскрой сетки по границам цветовых полос/блоков: благодаря этому края окраски ровные (по рёбрам),
# а не «рваные» по случайным треугольникам Tripo.
CUT_Z_PLANES = [0.245, 0.305, 0.455, 0.52, 0.55, 0.62, 0.76, 0.775, 0.86, 0.94, 0.955, 0.995,
                1.015, 1.045, 1.13, 1.14, 1.17, 1.225, 1.25, 1.27, 1.30, 1.38, 1.385, 1.425, 1.50, 1.60]
CUT_X_PLANES = [-0.20, 0.02, 0.075]
CUT_Y_PLANES = [-0.10]
bm = bmesh.new(); bm.from_mesh(me)
geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
for zp in CUT_Z_PLANES:
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5, plane_co=(0.0, 0.0, zp), plane_no=(0.0, 0.0, 1.0), clear_inner=False, clear_outer=False)
for xp in CUT_X_PLANES:
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5, plane_co=(xp, 0.0, 0.0), plane_no=(1.0, 0.0, 0.0), clear_inner=False, clear_outer=False)
for yp in CUT_Y_PLANES:
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5, plane_co=(0.0, yp, 0.0), plane_no=(0.0, 1.0, 0.0), clear_inner=False, clear_outer=False)
# v0.91: косой раскрой по линии запястья (между манжетой рукава и перчаткой) — кисти отделяются ровно по шву.
bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5, plane_co=(0.0, 0.0, WRIST_Z0), plane_no=Vector((0.0, -WRIST_SLOPE, 1.0)).normalized(), clear_inner=False, clear_outer=False)
bm.to_mesh(me); bm.free(); me.update()
print(f'[CrewGLB] bisect done: planes z={len(CUT_Z_PLANES)} x={len(CUT_X_PLANES)} y={len(CUT_Y_PLANES)} verts={len(me.vertices)} tris={sum(len(poly.vertices)-2 for poly in me.polygons)}')

# Компоненты уже в финальных координатах для определения рюкзака/головы
bm = bmesh.new(); bm.from_mesh(me); bm.verts.ensure_lookup_table()
visited = set(); comp_id = [-1] * len(bm.verts); comp_meta = []
for v in bm.verts:
    if v.index in visited: continue
    cid = len(comp_meta); st = [v]; visited.add(v.index); co = []
    while st:
        cur = st.pop(); comp_id[cur.index] = cid; co.append(cur.co.copy())
        for e in cur.link_edges:
            ov = e.other_vert(cur)
            if ov.index not in visited: visited.add(ov.index); st.append(ov)
    xs = [p.x for p in co]; ys = [p.y for p in co]; zz = [p.z for p in co]
    comp_meta.append({'nverts': len(co), 'min_y': min(ys), 'max_y': max(ys), 'cen_z': sum(zz)/len(zz), 'min_z': min(zz), 'max_z': max(zz),
                      'cen_x': sum(xs)/len(xs), 'cen_y': sum(ys)/len(ys)})
bm.free()
for c in comp_meta:
    c['backpack'] = (c['min_y'] > 0.115 and c['cen_z'] > 0.80)
    c['head'] = (not c['backpack']) and (c['max_z'] > 1.70)
    c['center'] = Vector((c['cen_x'], c['cen_y'], c['cen_z']))
print('[CrewGLB] comps', len(comp_meta), 'backpack', sum(1 for c in comp_meta if c['backpack']), 'head', sum(1 for c in comp_meta if c['head']))

# ---------------- 2. Классификация и покраска фасетов GLB ----------------
def visor_gold(c, n):
    # Референс: тёмный бронзово-оливковый визор с золотыми фасетами в верхней центральной дуге и по нижней кромке.
    x, y, z = c
    if z > 1.805 and abs(x) < 0.16 and n.z > 0.02: return True
    if n.z > 0.55 and abs(x) < 0.20: return True
    if 1.585 < z < 1.645 and abs(x) < 0.20 and n.z < 0.18: return True
    return False

def backpack_material(comp):
    ctr = comp['center']; x, z = ctr.x, ctr.z
    # Референс: светло-серый рюкзак, серые боковые панели и тёмно-синий порт-индикатор на верхней части бока.
    if x < -0.255 and 1.24 < z < 1.44: return 'CharSuitDark'   # тёмно-синий блок-порт на видимой стороне
    if z > 1.55: return 'CharPack'                             # верхние колпаки
    if z < 1.00: return 'CharBoot'                             # нижняя секция — серый
    if abs(x) > 0.255 and 1.02 < z < 1.50: return 'CharBoot'   # боковые панели/баллоны
    return 'CharPack'                                          # основной корпус

def head_face(c, n):
    x, y, z = c; ax = abs(x)
    # Визор — крупная линза спереди (эллипс).
    if y < -0.065 and 1.52 < z < 2.02 and (x / 0.245) ** 2 + ((z - 1.765) / 0.255) ** 2 < 1.03:
        return 'Visor', ('CharHazard' if visor_gold(c, n) else 'CharVisor')
    # Ушные диски (кремовые с серой серединой) и маленький серый индикатор.
    if ax > 0.215 and 1.60 < z < 1.86 and -0.10 < y < 0.13:
        if ax > 0.255 and abs(y + 0.02) < 0.035 and 1.63 < z < 1.75:
            return ('LampL' if x > 0 else 'LampR'), 'CharBoot'
        if ((y - 0.015) ** 2 + (z - 1.72) ** 2) < 0.058 ** 2:
            return ('HelmetEarL' if x > 0 else 'HelmetEarR'), 'CharBoot'
        return ('HelmetEarL' if x > 0 else 'HelmetEarR'), 'CharSuit'
    if z < 1.615 and y < -0.10:
        return 'HelmetJaw', 'CharBoot'                           # серое шейное кольцо
    if y < -0.075 and 1.58 < z < 2.02 and ax < 0.31:
        return 'HelmetVisorFrame', 'CharBoot'                    # серая окантовка визора
    if z > 1.945 and ax < 0.10:
        return 'HelmetCrest', 'CharSuit'
    if y > 0.12 and z > 1.73 and ax < 0.12:
        return 'HelmetStripe', 'CharSuit'
    if y > 0.07 and 1.63 < z < 1.72 and ax > 0.12:
        return ('HelmetVentL' if x > 0 else 'HelmetVentR'), 'CharBoot'
    if ax > 0.19 and z > 1.84 and y < 0.05:
        return ('HelmetAntennaL' if x > 0 else 'HelmetAntennaR'), 'CharSuit'
    return 'Helmet', 'CharSuit'

def body_part(c):
    x, y, z = c; ax = abs(x); side = 'L' if x >= 0 else 'R'
    # Ноги (ниже пояса, вне зоны рук)
    if z < 0.995 and 0.045 < ax < 0.335:
        if z >= 0.52: return 'PantsThigh' + side
        return 'PantsShin' + side
    # Руки
    arm_th = 0.325 if z < 1.10 else (0.31 if z < 1.30 else (0.28 if z < 1.44 else 0.25))
    if z >= 0.60 and ax > arm_th and -0.23 <= y < 0.14 and z < 1.60:
        if z >= 1.13: return 'JacketArm' + side + '_Upper'
        if z >= WRIST_Z0 + WRIST_SLOPE * y: return 'JacketArm' + side + '_Forearm'
        return 'Arm' + side + '_Hand'
    return 'JacketTorso'

def is_source_hand(c):
    # Кисть в исходных координатах GLB: ниже косой линии запястья, в зоне предплечья.
    return c.z < WRIST_Z0 + WRIST_SLOPE * c.y and c.z >= 0.60 and abs(c.x) > 0.32 and -0.23 <= c.y < 0.14

def fix_hand_point(p):
    # v0.91: перенос на противоположную сторону + разворот на 180° вокруг оси предплечья (Z через y = HAND_AXIS_Y).
    # В исходнике кисти перепутаны (справа стояла левая перчатка и наоборот), большие пальцы смотрели назад/наружу.
    return Vector((-p.x, 2.0 * HAND_AXIS_Y - p.y, p.z))

def body_material(part, c, comp):
    # v0.89b: раскраска по референсу — кремовый скафандр, оранжевые и тёмно-синие полосы/блоки,
    # серые перчатки с тёмными пальцами, серый воротник и нагрудный блок с золотой защёлкой.
    x, y, z = c; ax = abs(x); ctr = comp['center']
    if part.startswith('Arm') and part.endswith('_Hand'):
        return 'CharBoot' if z < 0.775 else 'CharGlove'          # серые пальцы / светлая кисть
    if part == 'JacketTorso':
        # Нагрудный блок управления: светло-серая коробка, тёмные кнопки, золотая защёлка справа.
        if comp['nverts'] >= 110 and ctr.y < -0.22 and 1.03 < ctr.z < 1.45 and abs(ctr.x) < 0.18:
            return 'CharPack'
        if comp['nverts'] < 40 and ctr.y < -0.24 and 1.28 < ctr.z < 1.50:
            return 'CharSuitDark'
        if 40 <= comp['nverts'] < 110 and ctr.y < -0.24 and 1.28 < ctr.z < 1.50:
            return ('CharHazard' if z < 1.385 and x > 0.075 else 'CharPack')  # корпус блока + золотая защёлка справа
        if 90 <= comp['nverts'] <= 240 and ctr.y < -0.20 and 1.00 < ctr.z < 1.15:
            return 'CharBoot'                                     # серые шланги/крепления
        if z >= 1.50: return 'CharBoot'                           # серый воротник-обжим
        if 1.30 <= z < 1.38: return 'CharSuitDark'                # тёмно-синяя лента на груди
        if 1.14 <= z < 1.27 and x > 0.02 and y < -0.10: return 'CharJacketTrim'   # оранжевая накладка на ребрах
        if 1.12 <= z < 1.225 and -0.20 <= x <= 0.02 and y < -0.10: return 'CharJacketTrim'  # оранжевый блок на животе
        if 1.045 <= z < 1.12: return 'CharSuitDark'               # тёмно-синий пояс
        if z < 1.045: return ('CharJacketTrim' if x < 0.02 else 'CharPants')      # оранжевый сегмент на бедре
        return 'CharJacket'
    if '_Upper' in part:  # рукав
        if z >= 1.425: return 'CharJacketTrim'                    # оранжевый наплечник
        if 1.17 <= z < 1.25: return 'CharSuitDark'                # тёмно-синяя лента локтя
        return 'CharJacket'
    if '_Forearm' in part:
        if 0.955 <= z < 1.015: return 'CharJacketTrim'            # оранжевая манжета запястья
        return 'CharJacket'
    if part.startswith('PantsThigh'):
        if 0.86 <= z < 0.94: return 'CharJacketTrim'              # оранжевая полоса бедра
        if 0.76 <= z < 0.86: return 'CharSuitDark'                # тёмно-синяя полоса под ней
        if 0.55 <= z < 0.62: return 'CharJacketTrim'              # оранжевая полоса у колена
        return 'CharPants'
    if part.startswith('PantsShin'):
        if 0.455 <= z < 0.52: return 'CharSuitDark'               # тёмно-синяя полоса под коленом
        if 0.245 <= z < 0.305: return 'CharJacketTrim'            # оранжевая полоса над ботинком
        return 'CharPants'
    return 'CharJacket'

# Собираем треугольники GLB по частям
part_faces = {}  # name -> list of (world verts tuple, matname)
hand_swap_count = [0]  # v0.91: сколько треугольников кистей перенесено/развёрнуто
mat = glb.matrix_world
for poly in me.polygons:
    vs = [mat @ me.vertices[i].co for i in poly.vertices]
    if len(vs) < 3: continue
    c = sum(vs, Vector()) / len(vs)
    if c.z < CUT_Z: continue
    n = (vs[1] - vs[0]).cross(vs[2] - vs[0])
    if n.length > 1e-9: n.normalize()
    cid = comp_id[poly.vertices[0]]; comp = comp_meta[cid]; cc = comp['center']
    for k in range(1, len(vs) - 1):
        tri = (vs[0], vs[k], vs[k + 1])
        if comp['backpack']:
            pname = 'Backpack'; mname = backpack_material(comp)
        elif comp['head']:
            pname, mname = head_face(c, n)
        elif is_source_hand((tri[0] + tri[1] + tri[2]) / 3.0):
            # v0.91: обмен кистей местами + разворот на 180° вокруг оси предплечья (большие пальцы вперёд-внутрь, ладони к бёдрам).
            tri = (fix_hand_point(tri[0]), fix_hand_point(tri[1]), fix_hand_point(tri[2]))
            tc = (tri[0] + tri[1] + tri[2]) / 3.0
            pname = 'ArmL_Hand' if tc.x >= 0 else 'ArmR_Hand'
            mname = body_material(pname, tc, comp)
            hand_swap_count[0] += 1
        else:
            pname = body_part(c)
            mname = body_material(pname, c, comp)
        part_faces.setdefault(pname, []).append((tri, mname))

print(f'[CrewGLB] v0.91 hands swapped+rotated 180°: tris={hand_swap_count[0]} (wrist cut z={WRIST_Z0:.3f}+{WRIST_SLOPE:.2f}*y)')
# ---------------- 3. Импорт базового FBX (кастомизация, голова, базовое тело, ботинки, скелет) ----------------
# Удаляем GLB-объект из сцены, он больше не нужен
bpy.data.objects.remove(glb, do_unlink=True)
bpy.ops.import_scene.fbx(filepath=SRC_BASE)
scene = bpy.context.scene
mats = make_palette_materials()
# Переназначаем материалы всех базовых частей на палитру v0.89
for o in scene.objects:
    if o.type != 'MESH': continue
    for i, slot in enumerate(o.material_slots):
        bn = base_mat_name(slot.material.name if slot.material else '')
        if bn in mats: slot.material = mats[bn]

# ---------------- 4. Замена мешей GLB-частей ----------------
TARGETS = [
    'JacketTorso', 'Backpack',
    'JacketArmL_Upper', 'JacketArmL_Forearm', 'JacketArmR_Upper', 'JacketArmR_Forearm',
    'ArmL_Hand', 'ArmR_Hand',
    'PantsThighL', 'PantsThighR', 'PantsShinL', 'PantsShinR',
    'Helmet', 'HelmetCrest', 'HelmetJaw', 'HelmetEarL', 'HelmetEarR', 'HelmetVisorFrame', 'Visor',
    'HelmetStripe', 'LampL', 'LampR', 'HelmetVentL', 'HelmetVentR', 'HelmetAntennaL', 'HelmetAntennaR',
]
BONE_OF = {
    'JacketTorso': 'Torso', 'Backpack': 'Torso',
    'JacketArmL_Upper': 'ArmL', 'JacketArmR_Upper': 'ArmR',
    'JacketArmL_Forearm': 'ArmLElbow', 'JacketArmR_Forearm': 'ArmRElbow',
    'ArmL_Hand': 'ArmLElbow', 'ArmR_Hand': 'ArmRElbow',
    'PantsThighL': 'LegL', 'PantsThighR': 'LegR', 'PantsShinL': 'LegLKnee', 'PantsShinR': 'LegRKnee',
    'Helmet': 'HeadRoot', 'HelmetCrest': 'HeadRoot', 'HelmetJaw': 'HeadRoot', 'HelmetEarL': 'HeadRoot', 'HelmetEarR': 'HeadRoot',
    'HelmetVisorFrame': 'HeadRoot', 'Visor': 'HeadRoot', 'HelmetStripe': 'HeadRoot', 'LampL': 'HeadRoot', 'LampR': 'HeadRoot',
    'HelmetVentL': 'HeadRoot', 'HelmetVentR': 'HeadRoot', 'HelmetAntennaL': 'HeadRoot', 'HelmetAntennaR': 'HeadRoot',
}

def build_mesh(name, faces, pivot):
    m = bpy.data.meshes.new(name + '_Mesh')
    verts = []; fs = []; fm = []; mat_names = []
    for tri, mname in faces:
        base = len(verts)
        for p in tri: verts.append(p - pivot)
        fs.append((base, base + 1, base + 2))
        if mname not in mat_names: mat_names.append(mname)
        fm.append(mat_names.index(mname))
    m.from_pydata(verts, [], fs); m.update()
    for mn in mat_names: m.materials.append(mats[mn])
    for i, poly in enumerate(m.polygons):
        poly.material_index = fm[i]; poly.use_smooth = False
    # box UV 2 UV/м (как в процедурном генераторе) — чтобы PBR-карты работали
    uv = m.uv_layers.new(name='UVMap')
    for poly in m.polygons:
        n = poly.normal; ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            co = m.vertices[m.loops[li].vertex_index].co
            if az >= ax and az >= ay: u, v = co.x, co.y
            elif ax >= ay: u, v = co.y, co.z
            else: u, v = co.x, co.z
            uv.data[li].uv = (u * 2.0, v * 2.0)
    return m

for tname in TARGETS:
    obj = bpy.data.objects.get(tname)
    if obj is None:
        print('[CrewGLB] WARN missing base object', tname); continue
    faces = part_faces.get(tname, [])
    if not faces:
        print('[CrewGLB] WARN empty GLB part', tname); continue
    pivot = obj.matrix_world.translation.copy()
    newm = build_mesh(tname, faces, pivot)
    oldm = obj.data
    obj.data = newm
    if oldm.users == 0: bpy.data.meshes.remove(oldm)
    # веса 1.0 на одну кость
    obj.vertex_groups.clear()
    vg = obj.vertex_groups.new(name=BONE_OF[tname])
    vg.add(list(range(len(newm.vertices))), 1.0, 'REPLACE')
    # уверенный Armature modifier
    arm_mod = None
    for md in obj.modifiers:
        if md.type == 'ARMATURE': arm_mod = md
    if arm_mod is None:
        arm_mod = obj.modifiers.new('Armature', 'ARMATURE')
    arm_data = bpy.data.armatures.get('CrewRig') or next((o.data for o in scene.objects if o.type == 'ARMATURE'), None)
    arm_obj = next((o for o in scene.objects if o.type == 'ARMATURE'), None)
    if arm_obj: arm_mod.object = arm_obj
    print(f'[CrewGLB] replaced {tname}: tris={len(faces)} mats={[mm.name for mm in newm.materials]}')

# ---------------- 5. Ботинки: используем чистые SuitBootL/R из базовой модели, подгоняем под стойку GLB ----------------
for side, sx in (('L', 1.0), ('R', -1.0)):
    bn = 'SuitBoot' + side
    obj = bpy.data.objects.get(bn)
    if obj is None: print('[CrewGLB] WARN no boot', bn); continue
    # пивот ботинка в мире — колено; вершины в локальных координатах вокруг пивота
    piv = obj.matrix_world.translation.copy()
    me2 = obj.data
    for v in me2.vertices:
        w = piv + v.co  # локальные координаты = мировые - пивот (базовый объект без поворота)
        # исходные мировые: центр стопы ±0.14 по X, низ z≈0, верх z≈0.165, y[-0.275..0.165]
        wx = sx * 0.20 + (w.x - sx * 0.14) * 1.18
        wy = (w.y + 0.02)
        wz = (w.z + 0.015) * 1.55
        v.co = Vector((wx, wy, wz)) - piv
    me2.update()
    for p in me2.polygons: p.use_smooth = False
    # материалы ботинок уже переназначены на палитру
    print(f'[CrewGLB] patched boot {bn} verts={len(me2.vertices)}')

# ---------------- 6. Диагностика/фолбэк пустых частей ----------------
all_mesh = [o for o in scene.objects if o.type == 'MESH']
print('[CrewGLB] mesh objects total', len(all_mesh))
for tname in TARGETS:
    o = bpy.data.objects.get(tname)
    if o is None or o.data is None or len(o.data.vertices) == 0:
        print('[CrewGLB] EMPTY_PART', tname)

# ---------------- 7. Экспорт FBX (те же настройки, что у процедурного генератора) ----------------
rig = next((o for o in scene.objects if o.type == 'ARMATURE'), None)
bpy.ops.object.select_all(action='SELECT')
if rig: bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.fbx(
    filepath=OUT, use_selection=False, object_types={'MESH', 'ARMATURE', 'EMPTY'},
    apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    add_leaf_bones=False, bake_anim=False, bake_space_transform=False, mesh_smooth_type='FACE',
    use_mesh_modifiers=False, path_mode='AUTO', embed_textures=False
)
tri_total = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in all_mesh)
print(f'[CrewGLB] STYLIZED_CREW_FROM_GLB_OK objects={len(all_mesh)} verts={sum(len(o.data.vertices) for o in all_mesh)} tris={tri_total} bones={len(rig.data.bones) if rig else 0} mats={len(mats)} -> {OUT}')
for part_name in sorted(part_faces.keys()):
    print(f'[CrewGLB] part {part_name}: {len(part_faces[part_name])} tris')
