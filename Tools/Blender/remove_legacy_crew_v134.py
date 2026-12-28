# -*- coding: utf-8 -*-
# v1.34: удаление старой (legacy) модели персонажа из StylizedCrewMember.fbx.
# Остаётся только новая модель: SuitBody, ArmL_Hand, ArmR_Hand, SuitBootL/R, Backpack, Helmet, HelmetAntennaL/R, LampL/R.
# Armature CrewRig и все кости/веса новых частей сохраняются без изменений.
# Запуск: blender --background --python Tools/Blender/remove_legacy_crew_v134.py
import bpy, os, shutil
HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
FBX = os.path.join(ROOT, 'Assets', 'Models', 'Character', 'StylizedCrewMember.fbx')
BAK = os.path.join(ROOT, 'Logs', 'StylizedCrewMember_before_legacy_cleanup_v134.fbx')
if not os.path.exists(BAK): shutil.copy2(FBX, BAK); print('[CleanV134] backup:', BAK)

KEEP = {'SuitBody', 'ArmL_Hand', 'ArmR_Hand', 'SuitBootL', 'SuitBootR', 'Backpack', 'Helmet', 'HelmetAntennaL', 'HelmetAntennaR', 'LampL', 'LampR'}

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=FBX)
scene = bpy.context.scene
removed = []
for obj in list(scene.objects):
    if obj.type == 'MESH' and obj.name not in KEEP:
        removed.append(obj.name); bpy.data.objects.remove(obj, do_unlink=True)
print('[CleanV134] removed %d legacy meshes: %s' % (len(removed), ','.join(sorted(removed))))
kept = sorted(o.name for o in scene.objects if o.type == 'MESH')
print('[CleanV134] kept meshes: %s' % ','.join(kept))
arm = next(o for o in scene.objects if o.type == 'ARMATURE')
print('[CleanV134] bones=%d armature=%s' % (len(arm.data.bones), arm.name))

bpy.ops.object.select_all(action='SELECT'); bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.fbx(
    filepath=FBX, use_selection=False, object_types={'MESH', 'ARMATURE', 'EMPTY'},
    apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    add_leaf_bones=False, use_armature_deform_only=True, bake_anim=False, bake_space_transform=False, mesh_smooth_type='FACE',
    use_mesh_modifiers=False, path_mode='AUTO', embed_textures=False
)
print('[CleanV134] OK -> %s' % FBX)
