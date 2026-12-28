# -*- coding: utf-8 -*-
# v1.31: аккуратное соединение рукава SuitBody и перчаток ArmL_Hand/ArmR_Hand в FBX:
#  • основание перчатки (манжета у запястья) выдвигается на ~2.8 см внутрь рукава (внахлёст) без сдвига ладони/пальцев;
#  • кольцо запястья на SuitBody (манжета + тёмный уплотнитель) получает общий светлый материал манжеты/перчатки
#    Mat_Suit_Accents_Light и сглаженные веса 50% ArmLElbow/ArmRElbow + 50% HandL/HandR;
#  • скелет, кости пальцев, веса кистей и позиции хвата не меняются.
# Запуск: blender --background --python Tools/Blender/fix_wrist_join_v131.py
import bpy, os, shutil, math
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
FBX = os.path.join(ROOT, 'Assets', 'Models', 'Character', 'StylizedCrewMember.fbx')
BAK = os.path.join(ROOT, 'Logs', 'StylizedCrewMember_before_wrist_v131.fbx')
if not os.path.exists(BAK): shutil.copy2(FBX, BAK); print('[WristV131] backup:', BAK)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=FBX)
scene = bpy.context.scene
arm = next(o for o in scene.objects if o.type == 'ARMATURE')
suit = bpy.data.objects['SuitBody']; mw = suit.matrix_world.copy(); mwi = mw.inverted()

def bone_world(name): return arm.matrix_world @ arm.data.bones[name].head_local

light = bpy.data.materials.get('Mat_Suit_Accents_Light')
if light is None:
    print('[WristV131] WARN Mat_Suit_Accents_Light not found; using first hand material'); light = bpy.data.objects['ArmL_Hand'].data.materials[0]

# --- 1. Выдвигаем манжету перчатки внутрь рукава на 2.8 см (только вершины у запястья, пальцы/ладонь не двигаем) ---
for hname, bname, ename in (('ArmL_Hand', 'HandL', 'ArmLElbow'), ('ArmR_Hand', 'HandR', 'ArmRElbow')):
    obj = bpy.data.objects[hname]; me = obj.data; omw = obj.matrix_world.copy(); omwi = omw.inverted()
    wrist = bone_world(bname); elbow = bone_world(ename); axis = (wrist - elbow).normalized()
    moved = 0; maxshift = 0.028
    for v in me.vertices:
        p = omw @ v.co; t = (p - wrist).dot(axis)
        if t >= 0.055: continue
        f = max(0.0, min(1.0, (0.055 - t) / 0.040)); f = f * f * (3.0 - 2.0 * f)
        if f <= 0.001: continue
        v.co = omwi @ (p - axis * (maxshift * f)); moved += 1
    me.update()
    print('[WristV131] %s: moved wrist lip verts=%d by up to %.3f m toward elbow' % (hname, moved, maxshift))

# --- 2. Кольцо запястья SuitBody: материал перчатки + веса 50/50 Forearm/Hand ---
if light.name not in [m.name for m in suit.data.materials if m]: suit.data.materials.append(light)
light_idx = [i for i, m in enumerate(suit.data.materials) if m and m.name == light.name][0]
me = suit.data
gi_elbow = None; gi_hand = None; ring_all = set()
for side, bname, ename, gname, xsign in (('L', 'HandL', 'ArmLElbow', 'ArmLElbow', 1.0), ('R', 'HandR', 'ArmRElbow', 'ArmRElbow', -1.0)):
    wrist = bone_world(bname); elbow = bone_world(ename); axis = (wrist - elbow).normalized()
    ge = suit.vertex_groups.get(gname); gh = suit.vertex_groups.get(bname)
    if gh is None: gh = suit.vertex_groups.new(name=bname)
    gei = ge.index if ge else -1
    ring = set()
    for v in me.vertices:
        p = mw @ v.co
        if p.x * xsign <= 0.25: continue
        w_el = 0.0
        for g in v.groups:
            if g.group == gei: w_el = g.weight; break
        if w_el < 0.5: continue
        t = (p - wrist).dot(axis); r = ((p - wrist) - axis * t).length
        if -0.075 <= t <= 0.075 and r <= 0.135: ring.add(v.index)
    if not ring:
        print('[WristV131] WARN %s: ring empty' % side); continue
    # очищаем старые группы у вершин кольца и назначаем 50/50
    lst = list(ring)
    for g in suit.vertex_groups: g.remove(lst)
    ge.add(lst, 0.5, 'REPLACE'); gh.add(lst, 0.5, 'REPLACE')
    ring_all |= ring
    # материал кольца: грани, у которых все вершины в кольце (и центр в области запястья)
    nf = 0
    for poly in me.polygons:
        if all(vi in ring for vi in poly.vertices):
            c = mw @ poly.center
            if c.x * xsign > 0.25:
                poly.material_index = light_idx; nf += 1
    print('[WristV131] SuitBody %s wrist ring: verts=%d faces_light=%d material=%s weights=0.5/0.5' % (side, len(ring), nf, light.name))

# Пересчёт нормалей на всякий случай не нужен (геометрия SuitBody не менялась)
me.update()

# --- 3. Экспорт FBX теми же настройками, что и полировка ---
bpy.ops.object.select_all(action='SELECT'); bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.fbx(
    filepath=FBX, use_selection=False, object_types={'MESH', 'ARMATURE', 'EMPTY'},
    apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    add_leaf_bones=False, bake_anim=False, bake_space_transform=False, mesh_smooth_type='FACE',
    use_mesh_modifiers=False, path_mode='AUTO', embed_textures=False
)
print('[WristV131] OK ringVerts=%d -> %s' % (len(ring_all), FBX))
