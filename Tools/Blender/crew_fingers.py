# -*- coding: utf-8 -*-
# v1.17: полноценный скелет кистей StylizedCrewMember — по 3 фаланги на каждый из 5 пальцев (30 костей)
# + Weight Paint перчаток скафандра (ArmL_Hand / ArmR_Hand) и совместимые с Unity Humanoid имена костей.
#  • LeftThumbProximal/Intermediate/Distal ... LeftLittleDistal, Right* (стандартные имена Unity Humanoid);
#  • родители: HandL → ArmLElbow, HandR → ArmRElbow (в FBX также сохраняется HandSocket для игрового сокета);
#  • вершины перчаток распределяются по ближайшей цепи «палец → фаланга» с плавными переходами у суставов;
#  • кисть в rest-позе уже естественно полусогнута (скульпт Tripo), поэтому положительный Flex = сжатие в кулак.
# Координаты даны в мировых осях Blender (X — влево персонажа, -Y — вперёд, Z — вверх) ДЛЯ ЛЕВОЙ КИСТИ;
# правая кисть получается зеркалом по X.
import bpy, math
from mathutils import Vector

FINGER_NAMES = ['Thumb', 'Index', 'Middle', 'Ring', 'Little']
SEGMENTS = ['Proximal', 'Intermediate', 'Distal']

# Цепочки суставов левой кисти в мировых координатах Blender: [MCP, PIP, DIP, TIP] = 3 фаланги.
FINGER_CHAINS = {
    'Thumb': [Vector((0.448, -0.072, 0.850)), Vector((0.412, -0.090, 0.803)), Vector((0.382, -0.098, 0.762)), Vector((0.366, -0.098, 0.722))],
    'Index': [Vector((0.505, -0.075, 0.775)), Vector((0.500, -0.076, 0.722)), Vector((0.474, -0.078, 0.685)), Vector((0.438, -0.077, 0.655))],
    'Middle': [Vector((0.512, -0.028, 0.780)), Vector((0.508, -0.028, 0.724)), Vector((0.482, -0.028, 0.682)), Vector((0.440, -0.026, 0.648))],
    'Ring': [Vector((0.505, 0.020, 0.778)), Vector((0.498, 0.020, 0.726)), Vector((0.474, 0.020, 0.688)), Vector((0.440, 0.022, 0.658))],
    'Little': [Vector((0.492, 0.066, 0.772)), Vector((0.485, 0.066, 0.728)), Vector((0.464, 0.066, 0.695)), Vector((0.438, 0.066, 0.670))],
}
HAND_JOINT_L = Vector((0.462, -0.030, 0.868))   # запястье/основание ладони (кость HandL)
HAND_JOINT_R = Vector((-0.462, -0.030, 0.868))  # зеркало для HandR
HAND_TAIL_L = Vector((0.492, -0.016, 0.780))
HAND_TAIL_R = Vector((-0.492, -0.016, 0.780))

FINGER_RADIUS = {'Thumb': 0.070, 'Index': 0.050, 'Middle': 0.052, 'Ring': 0.050, 'Little': 0.047}


def _smoothstep(a, b, x):
    if b <= a: return 1.0 if x >= b else 0.0
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)


def _closest_on_chain(p, chain):
    """Возвращает (s, d): s — нормированная длина вдоль цепи 0..1 (3 равных сегмента), d — расстояние до цепи."""
    best_d = 1e9; best_s = 0.0
    for i in range(3):
        a = chain[i]; b = chain[i + 1]
        ab = b - a; l2 = max(1e-12, ab.length_squared)
        t = (p - a).dot(ab) / l2
        tc = max(0.0, min(1.0, t))
        # Для выхода за пределы сегмента сохраняем знак t только на самых концах цепи.
        if i == 0 and t < 0.0: tt = t
        elif i == 2 and t > 1.0: tt = t
        else: tt = tc
        c = a + ab * tc
        d = (p - c).length
        if d < best_d:
            best_d = d
            best_s = (i + (tt if tt > 1.0 else (tt if tt < 0.0 else tc))) / 3.0
    return best_s, best_d


def compute_hand_weights(p_world_left):
    """Веса вершины (в координатах левой кисти) → dict {bone_key: weight}, bone_key = ('Hand',None,None) | (finger, seg_idx, None)."""
    total_f = 0.0; finger_w = {}
    for fname, chain in FINGER_CHAINS.items():
        s, d = _closest_on_chain(p_world_left, chain)
        r = FINGER_RADIUS[fname]
        a_d = 1.0 - _smoothstep(r * 0.50, r, d)          # поперечная близость к цепи пальца
        a_s = _smoothstep(-0.14, 0.05, s)                # плавный вход в палец от ладони (MCP)
        if fname == 'Thumb':
            a_s = _smoothstep(-0.22, 0.02, s) * 0.95     # основание большого пальца глубже в ладони
        a = a_d * a_s
        if a <= 1e-4: continue
        b = 0.085
        w0 = _smoothstep(-b, b, s) * (1.0 - _smoothstep(1.0 / 3.0 - b, 1.0 / 3.0 + b, s))
        w1 = _smoothstep(1.0 / 3.0 - b, 1.0 / 3.0 + b, s) * (1.0 - _smoothstep(2.0 / 3.0 - b, 2.0 / 3.0 + b, s))
        w2 = _smoothstep(2.0 / 3.0 - b, 2.0 / 3.0 + b, s)
        for seg, w in enumerate((w0, w1, w2)):
            if w > 1e-5: finger_w[(fname, seg)] = finger_w.get((fname, seg), 0.0) + a * w
    for k, v in finger_w.items(): total_f += v
    if total_f > 1.0:
        k = 1.0 / total_f
        for key in finger_w: finger_w[key] *= k
        total_f = 1.0
    out = dict(finger_w)
    out[('Hand', 0)] = max(0.0, 1.0 - total_f)
    return out


def finger_bone_name(side, finger, seg_idx):
    return f"{side}{finger}{SEGMENTS[seg_idx]}"


def _mirror(p):
    return Vector((-p.x, p.y, p.z))


def ensure_armature_bones(rig):
    """Добавляет в Armature CrewRig кости HandL/HandR, 30 фаланг пальцев и ступни FootL/FootR (для Humanoid Avatar)."""
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='EDIT')
    eb = rig.data.edit_bones
    added = []

    def add_bone(name, head, tail, parent_name, connect=False, roll_vec=Vector((0.0, 1.0, 0.0))):
        if name in eb: return eb[name]
        b = eb.new(name); b.head = head; b.tail = tail
        if parent_name and parent_name in eb:
            b.parent = eb[parent_name]; b.use_connect = connect
        b.align_roll(roll_vec)
        added.append(name)
        return b

    # Кисти: HandL под ArmLElbow, HandR под ArmRElbow (HandSocket остаётся дочерней костью ArmRElbow для сокета).
    add_bone('HandL', HAND_JOINT_L, HAND_TAIL_L, 'ArmLElbow')
    add_bone('HandR', HAND_JOINT_R, HAND_TAIL_R, 'ArmRElbow')
    for side, sx, hand_bone in (('Left', 1.0, 'HandL'), ('Right', -1.0, 'HandR')):
        for fname in FINGER_NAMES:
            chain = FINGER_CHAINS[fname]
            parent = hand_bone
            for seg in range(3):
                h = chain[seg].copy(); t = chain[seg + 1].copy()
                if sx < 0: h = _mirror(h); t = _mirror(t)
                bname = finger_bone_name(side, fname, seg)
                add_bone(bname, h, t, parent, connect=(seg > 0))
                parent = bname
    # Ступни (для валидного Humanoid Avatar: LowerLeg → Foot).
    if 'FootL' not in eb:
        add_bone('FootL', Vector((0.14, -0.02, 0.11)), Vector((0.14, -0.24, 0.04)), 'LegLKnee')
    if 'FootR' not in eb:
        add_bone('FootR', Vector((-0.14, -0.02, 0.11)), Vector((-0.14, -0.24, 0.04)), 'LegRKnee')
    bpy.ops.object.mode_set(mode='OBJECT')
    return added


def paint_hand(obj, side, sx):
    """Weight Paint перчатки: HandL/HandR + 15 фингер-костей на кисть (по 3 фаланги × 5 пальцев)."""
    me = obj.data
    mw = obj.matrix_world
    # Очищаем старые группы (раньше вся кисть была жёстко на ArmLElbow/ArmRElbow).
    for g in list(obj.vertex_groups): obj.vertex_groups.remove(g)
    groups = {}
    def vg(name):
        if name not in groups: groups[name] = obj.vertex_groups.new(name=name)
        return groups[name]
    hand_name = 'HandL' if sx > 0 else 'HandR'
    vg(hand_name)
    for fn in FINGER_NAMES:
        for seg in range(3): vg(finger_bone_name(side, fn, seg))
    # Накопители весов по костям.
    acc = {name: ([], []) for name in groups}
    for vi, v in enumerate(me.vertices):
        p = mw @ v.co
        pm = Vector((p.x * sx, p.y, p.z))  # в пространство левой кисти
        w = compute_hand_weights(pm)
        # Оставляем не более 4 влияний на вершину (лимит Unity skinning): топ-4 по весу.
        items = sorted(w.items(), key=lambda kv: kv[1], reverse=True)[:4]
        s = sum(val for _, val in items)
        if s <= 1e-9: items = [(('Hand', 0), 1.0)]; s = 1.0
        for (key, val) in items:
            val /= s
            if val < 0.004: continue
            if key[0] == 'Hand': bname = hand_name
            else: bname = finger_bone_name(side, key[0], key[1])
            acc[bname][0].append(vi); acc[bname][1].append(val)
    for bname, (ids, ws) in acc.items():
        g = groups[bname]
        # Группируем по одинаковому весу для скорости (add принимает список).
        buckets = {}
        for i, wv in zip(ids, ws):
            q = round(wv, 4)
            buckets.setdefault(q, []).append(i)
        for q, lst in buckets.items(): g.add(lst, q, 'REPLACE')
    # Гарантируем Armature-модификатор на риг.
    rig = next((o for o in bpy.context.scene.objects if o.type == 'ARMATURE'), None)
    if rig is not None:
        mod = next((m for m in obj.modifiers if m.type == 'ARMATURE'), None)
        if mod is None: mod = obj.modifiers.new('Armature', 'ARMATURE')
        mod.object = rig
    return {k: len(v[0]) for k, v in acc.items() if v[0]}


def rig_crew_hands(rig=None):
    """Полный проход: кости + Weight Paint обеих перчаток. Возвращает статистику."""
    if rig is None:
        rig = next((o for o in bpy.context.scene.objects if o.type == 'ARMATURE'), None)
    if rig is None: raise RuntimeError('CrewRig armature not found')
    added = ensure_armature_bones(rig)
    stats = {}
    for obj_name, side, sx in (('ArmL_Hand', 'Left', 1.0), ('ArmR_Hand', 'Right', -1.0)):
        obj = bpy.data.objects.get(obj_name)
        if obj is None: print('[CrewFingers] WARN missing', obj_name); continue
        stats[obj_name] = paint_hand(obj, side, sx)
    print(f'[CrewFingers] bones added={len(added)} hand groups: ' + '; '.join(f'{k}={sum(v.values())}w/{len(v)}g' for k, v in stats.items()))
    return stats


# ---------------- Превью-позы пальцев в Blender (для рендеров/проверки; в JSON-анимации те же углы) ----------------
def set_finger_flex(rig, side_sign, flex_deg):
    """flex_deg: dict finger -> (prox, inter, dist) в градусах; положительное = сжатие.
    side_sign: +1 для левой кисти (+X), -1 для правой. Вращение вокруг локальной Z (align_roll → мировое +Y)."""
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='POSE')
    fside = 'Left' if side_sign > 0 else 'Right'
    for fn in FINGER_NAMES:
        ang = flex_deg.get(fn, (0, 0, 0))
        for seg in range(3):
            pb = rig.pose.bones.get(finger_bone_name(fside, fn, seg))
            if pb is None: continue
            pb.rotation_mode = 'XYZ'
            pb.rotation_euler = (0.0, 0.0, 0.0)
    bpy.ops.object.mode_set(mode='OBJECT')
