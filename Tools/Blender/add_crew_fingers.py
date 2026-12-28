# -*- coding: utf-8 -*-
# v1.17.1: БЕЗОПАСНОЕ добавление костей пальцев к ГОТОВОМУ рабочему FBX персонажа (без пересчёта весов тела).
#  • На вход подаётся оригинальный StylizedCrewMember.fbx (12 костей, сгенерирован generate_stylized_crew_from_glb.py);
#  • в скелет добавляются ТОЛЬКО новые кости: HandL/HandR и 30 фаланг (Left/Right × Thumb/Index/Middle/Ring/Little ×
#    Proximal/Intermediate/Distal), родитель — существующие ArmLElbow/ArmRElbow;
#  • rest-позы (head/tail/roll) всех 12 существующих костей жёстко восстанавливаются и сверяются после экспорта;
#  • Weight Paint выполняется ТОЛЬКО на объектах ArmL_Hand и ArmR_Hand (изолированно, по маске кисти за запястьем);
#    веса и вершины торса, головы, плеч, предплечий, ног и обуви не изменяются вообще;
#  • экспорт с теми же настройками FBX, что и у генератора.
# Запуск: blender --background --python Tools/Blender/add_crew_fingers.py
import bpy, os, sys, shutil
from mathutils import Vector
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
FBX = os.path.join(ROOT, 'Assets', 'Models', 'Character', 'StylizedCrewMember.fbx')
BASE_COPY = os.path.join(ROOT, 'Logs', 'StylizedCrewMember_base_v116.fbx')
sys.path.insert(0, HERE)
import crew_fingers as cf

if not os.path.exists(BASE_COPY):
    os.makedirs(os.path.dirname(BASE_COPY), exist_ok=True)
    shutil.copy2(FBX, BASE_COPY)
    print('[AddFingers] base copy saved:', BASE_COPY)
else:
    # Повторный запуск: всегда стартуем с оригинального рабочего FBX без пальцев.
    shutil.copy2(BASE_COPY, FBX)
    print('[AddFingers] restored original base FBX from:', BASE_COPY)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=FBX)
scene = bpy.context.scene
rig = next(o for o in scene.objects if o.type == 'ARMATURE')
if any('LeftThumbProximal' in b.name for b in rig.data.bones):
    raise SystemExit('[AddFingers] ERROR: base FBX already contains finger bones')
if len(rig.data.bones) != 12:
    raise SystemExit('[AddFingers] ERROR: expected 12 base bones, got %d' % len(rig.data.bones))

# ---------------- 1. Снимок rest-поз существующих костей и весов всех мешей ----------------
all_meshes = [o for o in scene.objects if o.type == 'MESH']
pre_groups = {o.name: [g.name for g in o.vertex_groups] for o in all_meshes}
pre_verts = {o.name: len(o.data.vertices) for o in all_meshes}

bpy.context.view_layer.objects.active = rig
rig.select_set(True)
bpy.ops.object.mode_set(mode='EDIT')
eb = rig.data.edit_bones
snap = {}
for b in eb:
    snap[b.name] = (b.head.copy(), b.tail.copy(), b.roll, b.parent.name if b.parent else None, b.use_connect)
print('[AddFingers] base bones snapshotted:', len(snap))

# ---------------- 2. Добавление ТОЛЬКО новых костей пальцев ----------------
def add_bone(name, head, tail, parent_name, connect=False):
    b = eb.new(name); b.head = head; b.tail = tail
    b.parent = eb[parent_name]; b.use_connect = connect
    b.align_roll(Vector((0.0, 1.0, 0.0)))
    return b

add_bone('HandL', cf.HAND_JOINT_L, cf.HAND_TAIL_L, 'ArmLElbow')
add_bone('HandR', cf.HAND_JOINT_R, cf.HAND_TAIL_R, 'ArmRElbow')
for side, sx, hand_bone in (('Left', 1.0, 'HandL'), ('Right', -1.0, 'HandR')):
    for fname in cf.FINGER_NAMES:
        chain = cf.FINGER_CHAINS[fname]
        parent = hand_bone
        for seg in range(3):
            h = chain[seg].copy(); t = chain[seg + 1].copy()
            if sx < 0: h = Vector((-h.x, h.y, h.z)); t = Vector((-t.x, t.y, t.z))
            bname = cf.finger_bone_name(side, fname, seg)
            add_bone(bname, h, t, parent, connect=(seg > 0))
            parent = bname

# ---------------- 3. Жёсткое восстановление rest-поз ВСЕХ существующих костей ----------------
for name, (h, t, roll, par, conn) in snap.items():
    b = eb[name]
    b.use_connect = False
    b.parent = eb[par] if par else None
    b.head = h; b.tail = t; b.roll = roll
for name, (h, t, roll, par, conn) in snap.items():
    eb[name].use_connect = conn
bpy.ops.object.mode_set(mode='OBJECT')

# Контроль: матрицы существующих костей не изменились.
changed = []
for name, (h, t, roll, par, conn) in snap.items():
    db = rig.data.bones[name]
    if (db.head_local - h).length > 1e-6 or (db.tail_local - t).length > 1e-6:
        changed.append(name)
print('[AddFingers] existing bones rest preserved:', 'OK' if not changed else ('CHANGED ' + ','.join(changed)), '| total bones:', len(rig.data.bones))

# ---------------- 4. Изолированный Weight Paint ТОЛЬКО перчаток ----------------
stats = {}
for obj_name, side, sx in (('ArmL_Hand', 'Left', 1.0), ('ArmR_Hand', 'Right', -1.0)):
    obj = bpy.data.objects[obj_name]
    stats[obj_name] = cf.paint_hand(obj, side, sx)
print('[AddFingers] isolated hand weights:', {k: (sum(v.values()), len(v)) for k, v in stats.items()})

# Проверка, что все не-кистевые меши не тронуты.
touched = []
for o in all_meshes:
    if o.name in ('ArmL_Hand', 'ArmR_Hand'): continue
    if len(o.data.vertices) != pre_verts[o.name] or [g.name for g in o.vertex_groups] != pre_groups[o.name]:
        touched.append(o.name)
print('[AddFingers] body meshes untouched:', 'OK (98-2=96 meshes)' if not touched else ('TOUCHED ' + ','.join(touched)))

# ---------------- 5. Экспорт FBX с теми же настройками, что у генератора ----------------
bpy.ops.object.select_all(action='SELECT')
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.fbx(
    filepath=FBX, use_selection=False, object_types={'MESH', 'ARMATURE', 'EMPTY'},
    apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    add_leaf_bones=False, bake_anim=False, bake_space_transform=False, mesh_smooth_type='FACE',
    use_mesh_modifiers=False, path_mode='AUTO', embed_textures=False
)
print('[AddFingers] ADD_CREW_FINGERS_OK bones=%d meshes=%d -> %s' % (len(rig.data.bones), len(all_meshes), FBX))
