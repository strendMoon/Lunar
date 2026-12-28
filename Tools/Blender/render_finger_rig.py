# -*- coding: utf-8 -*-
# v1.17: контрольные рендеры скелета пальцев и поз хвата (Blender Workbench, без внешних зависимостей).
# Запуск: blender --background --python Tools/Blender/render_finger_rig.py
# Импортирует готовый Assets/Models/Character/StylizedCrewMember.fbx (46 костей, 30 фаланг) и рендерит:
#   docs/screenshots/v117_rig_hand_xray.png       — рентген кисти: 5 пальцев × 3 фаланги (цветные кости) + HandL;
#   docs/screenshots/v117_blender_idle_relaxed.png — Idle/Walk: пальцы естественно полусогнуты;
#   docs/screenshots/v117_blender_toolhold_trigger.png — ToolHold: обжим рукояти, указательный на спусковом крючке;
#   docs/screenshots/v117_blender_driving_grip.png — Driving: плотный обхват обода всеми 5 пальцами;
#   docs/screenshots/v117_blender_regrip_open.png  — фаза перехвата: пальцы разжаты, рукоять слегка приподнята;
#   docs/screenshots/v117_blender_helmet_grab.png  — снятие шлема: пальцы охватывают кромку.
import bpy, math, os, sys
from mathutils import Vector
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
FBX = os.path.join(ROOT, 'Assets', 'Models', 'Character', 'StylizedCrewMember.fbx')
SHOTS = os.path.join(ROOT, 'docs', 'screenshots')
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import crew_fingers as cf

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=FBX)
rig = next(o for o in bpy.context.scene.objects if o.type == 'ARMATURE')
for o in list(bpy.data.objects):
    if o.type == 'MESH' and not (o.name in ('ArmL_Hand', 'ArmR_Hand', 'ArmL_Forearm', 'ArmR_Forearm', 'JacketArmL_Forearm', 'JacketArmR_Forearm')):
        bpy.data.objects.remove(o, do_unlink=True)
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sh = sc.display.shading
sh.light = 'STUDIO'; sh.color_type = 'OBJECT'; sh.show_cavity = True; sh.cavity_type = 'BOTH'
sc.render.resolution_x = 900; sc.render.resolution_y = 900; sc.render.film_transparent = False
sc.world = bpy.data.worlds.new('w'); sc.world.color = (0.035, 0.045, 0.060)
for o in list(bpy.data.objects):
    if o.type == 'MESH': o.color = (0.86, 0.83, 0.76, 1.0) if 'Hand' in o.name else (0.22, 0.30, 0.42, 1.0)
cam_d = bpy.data.cameras.new('cam'); cam_d.type = 'ORTHO'; cam = bpy.data.objects.new('cam', cam_d); sc.collection.objects.link(cam); sc.camera = cam

PRESETS = {
    'idle': {'Thumb': (5, 7, 5), 'Index': (7, 10, 8), 'Middle': (9, 12, 9), 'Ring': (11, 14, 10), 'Little': (13, 16, 12)},
    'tool': {'Thumb': (16, 20, 14), 'Index': (9, 7, 5), 'Middle': (30, 36, 28), 'Ring': (32, 38, 30), 'Little': (32, 38, 30)},
    'driving': {'Thumb': (22, 26, 18), 'Index': (30, 36, 28), 'Middle': (32, 38, 30), 'Ring': (32, 38, 30), 'Little': (32, 38, 30)},
    'regrip': {'Thumb': (8, 12, 8), 'Index': (0.5, 0.5, 0.5), 'Middle': (14, 20, 16), 'Ring': (16, 22, 18), 'Little': (18, 24, 20)},
    'helmet': {'Thumb': (12, 16, 10), 'Index': (20, 24, 16), 'Middle': (22, 26, 18), 'Ring': (24, 28, 18), 'Little': (26, 30, 20)},
}

def set_pose(flexL, flexR):
    for pb in rig.pose.bones:
        pb.rotation_mode = 'XYZ'; pb.rotation_euler = (0, 0, 0)
    for fn in cf.FINGER_NAMES:
        for seg in range(3):
            rig.pose.bones[cf.finger_bone_name('Left', fn, seg)].rotation_euler = (0, 0, math.radians(flexL.get(fn, (0, 0, 0))[seg]))
            rig.pose.bones[cf.finger_bone_name('Right', fn, seg)].rotation_euler = (0, 0, math.radians(-flexR.get(fn, (0, 0, 0))[seg]))
    bpy.context.view_layer.update()

def render(name, side='L', scale=0.40, center=(0.46, -0.03, 0.78), res=(900, 900), xray=False):
    # side='L' — левая кисть (ладонь смотрит в -X, камера на -X); side='R' — правая (камера на +X).
    sh.show_xray = xray; sh.xray_alpha = 0.26
    sh.show_cavity = not xray
    cam_d.ortho_scale = scale
    if side == 'L':
        cam.location = (center[0] - 3.0, center[1], center[2]); cam.rotation_euler = (math.radians(90), 0, math.radians(-90))
    else:
        cam.location = (center[0] + 3.0, center[1], center[2]); cam.rotation_euler = (math.radians(90), 0, math.radians(90))
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.filepath = os.path.join(SHOTS, name)
    bpy.ops.render.render(write_still=True)
    print('[FingerRigRender] saved', name)

# 1) Рентген-схема скелета левой кисти: кости HandL + 15 фаланг (3 на палец) поверх полупрозрачной перчатки.
set_pose({}, {})
overlay = []
bone_colors = {'Thumb': (1.0, 0.45, 0.10, 1), 'Index': (0.20, 0.85, 1.0, 1), 'Middle': (0.35, 1.0, 0.45, 1), 'Ring': (1.0, 0.90, 0.25, 1), 'Little': (1.0, 0.45, 0.80, 1)}
for fn in cf.FINGER_NAMES:
    chain = cf.FINGER_CHAINS[fn]
    for seg in range(3):
        a = chain[seg]; b = chain[seg + 1]; d = b - a; mid = (a + b) * 0.5
        bpy.ops.mesh.primitive_cylinder_add(radius=0.0085, depth=d.length, location=mid, vertices=12)
        ob = bpy.context.object; ob.name = 'Bone_%s_%d' % (fn, seg); ob.rotation_mode = 'QUATERNION'; ob.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(d.normalized()); ob.color = bone_colors[fn]; overlay.append(ob)
    for pt in chain:
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.0135, segments=16, ring_count=10, location=pt)
        ob = bpy.context.object; ob.color = bone_colors[fn]; overlay.append(ob)
# Кость запястья HandL.
a = cf.HAND_JOINT_L; b = cf.HAND_TAIL_L
bpy.ops.mesh.primitive_cylinder_add(radius=0.008, depth=(b - a).length, location=(a + b) * 0.5, vertices=10)
ob = bpy.context.object; ob.rotation_mode = 'QUATERNION'; ob.rotation_quaternion = Vector((0, 0, 1)).rotation_difference((b - a).normalized()); ob.color = (1, 1, 1, 1); overlay.append(ob)
# Рентген: прячем рукава, чтобы не перекрывали запястье и HandL.
hidden = []
for o in bpy.data.objects:
    if o.type == 'MESH' and 'Forearm' in o.name: o.hide_render = True; hidden.append(o)
render('v117_rig_hand_xray.png', 'L', scale=0.38, center=(0.455, -0.03, 0.775), xray=True)
for ob in overlay: bpy.data.objects.remove(ob, do_unlink=True)
for o in hidden: o.hide_render = False

# 2) Позы пальцев (левая кисть, вид с ладони; для ToolHold/Regrip — правая кисть, вид с ладони).
set_pose(PRESETS['idle'], PRESETS['idle']); render('v117_blender_idle_relaxed.png', 'L')
set_pose(PRESETS['idle'], PRESETS['tool']); render('v117_blender_toolhold_trigger.png', 'R', center=(0.46, -0.03, 0.78))
set_pose(PRESETS['driving'], PRESETS['driving']); render('v117_blender_driving_grip.png', 'L')
set_pose(PRESETS['idle'], PRESETS['regrip']); render('v117_blender_regrip_open.png', 'R', center=(0.46, -0.03, 0.78))
# Снятие шлема: обе кисти раскрыты и охватывают кромку — показываем правую кисть (пальцы плотнее, указательный сверху).
set_pose(PRESETS['helmet'], PRESETS['helmet']); render('v117_blender_helmet_grab.png', 'R', center=(0.46, -0.03, 0.78))
print('[FingerRigRender] DONE')
