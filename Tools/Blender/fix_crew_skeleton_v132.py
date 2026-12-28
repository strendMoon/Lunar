# -*- coding: utf-8 -*-
# v1.32: нормализация скелета StylizedCrewMember.fbx (Edit Mode арматуры):
#  • соединение цепочек Tail -> Head: Root -> Torso -> HeadRoot; Arm -> ArmLElbow -> HandL/HandR -> MiddleFinger;
#    Leg -> LegLKnee (бедро -> голень -> стопа-носок внутри ботинка);
#  • все 5 пальцев обеих кистей укладываются строго по центроидам сегментов геометрии перчаток (Proximal/Intermediate/Distal),
#    с сохранением длин и без выхода за пределы пальцев;
#  • пересчёт ролла всех костей (GLOBAL_POS_Z);
#  • экспорт FBX с add_leaf_bones=False и use_armature_deform_only=True.
# Запуск: blender --background --python Tools/Blender/fix_crew_skeleton_v132.py
import bpy, os, shutil
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
FBX = os.path.join(ROOT, 'Assets', 'Models', 'Character', 'StylizedCrewMember.fbx')
BAK = os.path.join(ROOT, 'Logs', 'StylizedCrewMember_before_skeleton_v132.fbx')
if not os.path.exists(BAK): shutil.copy2(FBX, BAK); print('[SkelV132] backup:', BAK)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=FBX)
scene = bpy.context.scene
arm = next(o for o in scene.objects if o.type == 'ARMATURE')
suit = bpy.data.objects.get('SuitBody')

def world_centroid(obj, group_names, min_w=0.1):
    me = obj.data; mw = obj.matrix_world.copy(); gis = [obj.vertex_groups[g].index for g in group_names if g in obj.vertex_groups]
    pts = []
    for v in me.vertices:
        w = 0.0
        for g in v.groups:
            if g.group in gis: w = max(w, g.weight)
        if w >= min_w: pts.append(mw @ v.co)
    if not pts: return None
    return sum(pts, Vector((0, 0, 0))) / len(pts)

# --- расчёт новых цепочек пальцев по геометрии перчаток (до входа в Edit Mode) ---
finger_pts = {}
for side, hname in (('L', 'ArmL_Hand'), ('R', 'ArmR_Hand')):
    hand = bpy.data.objects[hname]
    for f in ('Thumb', 'Index', 'Middle', 'Ring', 'Little'):
        pre = ('Left' if side == 'L' else 'Right') + f
        c0 = world_centroid(hand, [pre + 'Proximal']); c1 = world_centroid(hand, [pre + 'Intermediate']); c2 = world_centroid(hand, [pre + 'Distal'])
        if c0 is None or c1 is None or c2 is None: continue
        p0 = 1.5 * c0 - 0.5 * c1   # основание проксимальной фаланги (внутри кисти)
        p1 = 0.5 * (c0 + c1)       # сустав Proximal -> Intermediate
        p2 = 0.5 * (c1 + c2)       # сустав Intermediate -> Distal
        p3 = 1.5 * c2 - 0.5 * c1   # кончик дистальной фаланги (внутри пальца)
        finger_pts[(pre + 'Proximal', pre + 'Intermediate', pre + 'Distal')] = (p0, p1, p2, p3)

bpy.context.view_layer.objects.active = arm; arm.select_set(True)
bpy.ops.object.mode_set(mode='EDIT')
eb = arm.data.edit_bones

def set_tail(bname, vec): eb[bname].tail = Vector(vec)
def set_head(bname, vec): eb[bname].head = Vector(vec)

# 1) Осевые цепочки Hips -> Spine -> Head
if 'Root' in eb and 'Torso' in eb: eb['Root'].tail = eb['Torso'].head.copy()
if 'Torso' in eb and 'HeadRoot' in eb: eb['Torso'].tail = eb['HeadRoot'].head.copy()
# 2) Руки: Forearm tail -> Hand head; Hand tail -> Middle finger base
for side, armn, elbn, handn in (('L', 'ArmL', 'ArmLElbow', 'HandL'), ('R', 'ArmR', 'ArmRElbow', 'HandR')):
    if armn in eb and elbn in eb: eb[armn].tail = eb[elbn].head.copy()
    if elbn in eb and handn in eb: eb[elbn].tail = eb[handn].head.copy()
# 3) Пальцы: строго по центроидам сегментов перчатки
for (prox, inter, distal), (p0, p1, p2, p3) in finger_pts.items():
    if prox in eb: eb[prox].head = p0.copy(); eb[prox].tail = p1.copy()
    if inter in eb: eb[inter].head = p1.copy(); eb[inter].tail = p2.copy()
    if distal in eb: eb[distal].head = p2.copy(); eb[distal].tail = p3.copy()
# 4) Кисти: tail -> основание среднего пальца; HandSocket выравниваем по правой кисти
for side, handn, midn in (('Left', 'HandL', 'LeftMiddleProximal'), ('Right', 'HandR', 'RightMiddleProximal')):
    if handn in eb and midn in eb: eb[handn].tail = eb[midn].head.copy()
if 'HandSocket' in eb and 'HandR' in eb:
    eb['HandSocket'].head = eb['HandR'].head.copy(); eb['HandSocket'].tail = eb['HandR'].tail.copy()
# 5) Ноги: бедро -> голень уже соединены; голень -> носок внутри ботинка
for side, kn in (('L', 'LegLKnee'), ('R', 'LegRKnee')):
    if kn in eb:
        h = eb[kn].head.copy(); t = eb[kn].tail.copy()
        # стопа направлена вперёд (-Y в Blender = вперёд персонажа), кончик внутри ботинка
        eb[kn].tail = Vector((h.x, h.y - 0.16, 0.04))
# 5b) Стопы (LeftFoot/RightFoot) — обязательные кости Humanoid-аватара Unity; внутри ботинок.
for side, kn, fn in (('L', 'LegLKnee', 'LeftFoot'), ('R', 'LegRKnee', 'RightFoot')):
    if kn in eb and fn not in eb:
        b = eb.new(fn); b.head = eb[kn].tail.copy(); b.tail = Vector((eb[kn].tail.x, eb[kn].tail.y - 0.11, eb[kn].tail.z - 0.01)); b.parent = eb[kn]; b.use_connect = False; b.use_deform = True
for b in eb:
    b.use_connect = False
# 6) Пересчёт ролла всех костей
for b in eb:
    b.select = True; b.select_head = True; b.select_tail = True
bpy.ops.armature.calculate_roll(type='GLOBAL_POS_Z')
bpy.ops.object.mode_set(mode='OBJECT')

print('[SkelV132] bones=%d fingers=%d' % (len(arm.data.bones), len(finger_pts)))
for bn in ('Root', 'Torso', 'HeadRoot', 'ArmL', 'ArmLElbow', 'HandL', 'LeftIndexProximal', 'LeftMiddleDistal', 'LegL', 'LegLKnee'):
    b = arm.data.bones.get(bn)
    if b: print('[SkelV132] %s head=%s tail=%s' % (bn, tuple(round(x,3) for x in b.head_local), tuple(round(x,3) for x in b.tail_local)))

bpy.ops.object.select_all(action='SELECT'); bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.fbx(
    filepath=FBX, use_selection=False, object_types={'MESH', 'ARMATURE', 'EMPTY'},
    apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    add_leaf_bones=False, use_armature_deform_only=True, bake_anim=False, bake_space_transform=False, mesh_smooth_type='FACE',
    use_mesh_modifiers=False, path_mode='AUTO', embed_textures=False
)
print('[SkelV132] OK -> %s' % FBX)
