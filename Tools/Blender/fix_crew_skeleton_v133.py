# -*- coding: utf-8 -*-
# v1.33: стандартизация скелета под Unity Humanoid (Edit Mode арматуры):
#  • имена костей и групп → стандартные Humanoid (Hips, Spine, Chest, Neck, Head, LeftUpperArm, LeftLowerArm,
#    LeftHand, LeftUpperLeg, LeftLowerLeg, LeftFoot; пальцы уже стандартные LeftThumbProximal/...);
#  • цепочки соединены Tail -> Head: Hips→Spine→Chest→Neck→Head, UpperArm→LowerArm→Hand→MiddleFinger,
#    UpperLeg→LowerLeg→Foot→Toe; кости строго внутри геометрии;
#  • пальцы уложены по центроидам сегментов перчаток; ролл всех костей GLOBAL_POS_Z;
#  • экспорт FBX: add_leaf_bones=False, use_armature_deform_only=True.
# Запуск: blender --background --python Tools/Blender/fix_crew_skeleton_v133.py
import bpy, os, shutil
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
FBX = os.path.join(ROOT, 'Assets', 'Models', 'Character', 'StylizedCrewMember.fbx')

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=FBX)
scene = bpy.context.scene
arm = next(o for o in scene.objects if o.type == 'ARMATURE')

RENAME = {
    'Root': 'Hips', 'Torso': 'Spine', 'HeadRoot': 'Head',
    'ArmL': 'LeftUpperArm', 'ArmLElbow': 'LeftLowerArm', 'HandL': 'LeftHand',
    'ArmR': 'RightUpperArm', 'ArmRElbow': 'RightLowerArm', 'HandR': 'RightHand',
    'LegL': 'LeftUpperLeg', 'LegLKnee': 'LeftLowerLeg',
    'LegR': 'RightUpperLeg', 'LegRKnee': 'RightLowerLeg',
}
# 1) переименование костей и одноимённых vertex groups на всех мешах
for old, new in RENAME.items():
    b = arm.data.bones.get(old)
    if b is not None: b.name = new
for obj in scene.objects:
    if obj.type != 'MESH': continue
    for old, new in RENAME.items():
        g = obj.vertex_groups.get(old)
        if g is not None: g.name = new

def world_centroid(obj, group_name, min_w=0.1):
    me = obj.data; mw = obj.matrix_world.copy(); g = obj.vertex_groups.get(group_name)
    if g is None: return None
    gi = g.index; pts = []
    for v in me.vertices:
        w = 0.0
        for gg in v.groups:
            if gg.group == gi: w = gg.weight
        if w >= min_w: pts.append(mw @ v.co)
    if not pts: return None
    return sum(pts, Vector((0, 0, 0))) / len(pts)

finger_pts = {}
for side, hname in (('L', 'ArmL_Hand'), ('R', 'ArmR_Hand')):
    hand = bpy.data.objects[hname]
    for f in ('Thumb', 'Index', 'Middle', 'Ring', 'Little'):
        pre = ('Left' if side == 'L' else 'Right') + f
        c0 = world_centroid(hand, pre + 'Proximal'); c1 = world_centroid(hand, pre + 'Intermediate'); c2 = world_centroid(hand, pre + 'Distal')
        if c0 is None or c1 is None or c2 is None: continue
        p0 = 1.5 * c0 - 0.5 * c1; p1 = 0.5 * (c0 + c1); p2 = 0.5 * (c1 + c2); p3 = 1.5 * c2 - 0.5 * c1
        finger_pts[(pre + 'Proximal', pre + 'Intermediate', pre + 'Distal')] = (p0, p1, p2, p3)

bpy.context.view_layer.objects.active = arm; arm.select_set(True)
bpy.ops.object.mode_set(mode='EDIT')
eb = arm.data.edit_bones

# 2) осевая цепочка Hips → Spine → Chest → Neck → Head
eb['Hips'].head = Vector((0, 0, 0.95)); eb['Hips'].tail = Vector((0, 0, 1.15))
eb['Spine'].parent = eb['Hips']; eb['Spine'].head = Vector((0, 0, 1.15)); eb['Spine'].tail = Vector((0, 0, 1.35))
def ensure_bone(name, head, tail, parent, deform=True):
    b = eb.get(name)
    if b is None: b = eb.new(name)
    b.head = head; b.tail = tail; b.parent = parent; b.use_deform = deform; b.use_connect = False
    return b
chest = ensure_bone('Chest', Vector((0, 0, 1.35)), Vector((0, 0, 1.55)), eb['Spine'])
neck = ensure_bone('Neck', Vector((0, 0, 1.55)), Vector((0, 0, 1.62)), chest)
head = eb['Head']; head.parent = neck; head.head = Vector((0, 0, 1.62)); head.tail = Vector((0, 0, 1.99))
# 3) руки: UpperArm → LowerArm → Hand → MiddleFinger
for side, up, lo, hd in (('L', 'LeftUpperArm', 'LeftLowerArm', 'LeftHand'), ('R', 'RightUpperArm', 'RightLowerArm', 'RightHand')):
    eb[up].parent = eb['Spine']; eb[up].tail = eb[lo].head.copy(); eb[lo].parent = eb[up]; eb[lo].tail = eb[hd].head.copy(); eb[hd].parent = eb[lo]
# 4) пальцы строго по геометрии перчаток
for (prox, inter, distal), (p0, p1, p2, p3) in finger_pts.items():
    if prox in eb: eb[prox].head = p0.copy(); eb[prox].tail = p1.copy()
    if inter in eb: eb[inter].head = p1.copy(); eb[inter].tail = p2.copy()
    if distal in eb: eb[distal].head = p2.copy(); eb[distal].tail = p3.copy()
# 5) кисти: tail → основание среднего пальца
for hd, mid in (('LeftHand', 'LeftMiddleProximal'), ('RightHand', 'RightMiddleProximal')):
    if mid in eb: eb[hd].tail = eb[mid].head.copy()
# 6) ноги: UpperLeg → LowerLeg → Foot → Toe
for side, up, lo, ft, toe in (('L', 'LeftUpperLeg', 'LeftLowerLeg', 'LeftFoot', 'LeftToes'), ('R', 'RightUpperLeg', 'RightLowerLeg', 'RightFoot', 'RightToes')):
    eb[up].parent = eb['Hips']; eb[lo].parent = eb[up]; eb[lo].head = eb[up].tail.copy()
    fb = ensure_bone(ft, eb[lo].tail.copy(), eb[lo].tail + Vector((0, -0.11, -0.01)), eb[lo])
    ensure_bone(toe, fb.tail.copy(), fb.tail + Vector((0, -0.07, 0.0)), fb)
if 'HandSocket' in eb:
    eb['HandSocket'].parent = eb['RightHand']; eb['HandSocket'].use_deform = False
# 7) Ролл всех костей
for b in eb: b.use_connect = False; b.select = True; b.select_head = True; b.select_tail = True
bpy.ops.armature.calculate_roll(type='GLOBAL_POS_Z')
bpy.ops.object.mode_set(mode='OBJECT')
print('[SkelV133] bones=%d fingers=%d' % (len(arm.data.bones), len(finger_pts)))
for bn in ('Hips','Spine','Chest','Neck','Head','LeftUpperArm','LeftLowerArm','LeftHand','LeftFoot','LeftToes'):
    b = arm.data.bones.get(bn)
    if b: print('[SkelV133] %s head=%s tail=%s' % (bn, tuple(round(x,3) for x in b.head_local), tuple(round(x,3) for x in b.tail_local)))

bpy.ops.object.select_all(action='SELECT'); bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.fbx(
    filepath=FBX, use_selection=False, object_types={'MESH', 'ARMATURE', 'EMPTY'},
    apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    add_leaf_bones=False, use_armature_deform_only=True, bake_anim=False, bake_space_transform=False, mesh_smooth_type='FACE',
    use_mesh_modifiers=False, path_mode='AUTO', embed_textures=False
)
print('[SkelV133] OK -> %s' % FBX)
