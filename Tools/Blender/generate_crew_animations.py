# -*- coding: utf-8 -*-
# v0.95: генерация базовых анимаций персонажа Lunar Board в Blender (blender --background --python).
#  • Idle (4.0 с, loop): дыхание грудной клетки/плеч (цикл 4 с), плавный перенос веса, расслабленные руки/локти.
#  • WalkForward/Backward/Left/Right (1.0 с, loop): перекат стопы с пятки на носок, вертикальный боб таза, противофаза рук и ног.
#  • RunForward/Backward/Left/Right (0.60 с, loop): широкий шаг, наклон корпуса 12–13°, согнутые в локтях руки, боб с фазами полёта.
#  • Jump (0.65 с): толчок/присед → вынос вверх → полёт с поджатыми ногами → подготовка к приземлению.
#  • Land (0.38 с): мягкая амортизация коленями и возврат в стойку.
#  • Seated (4.0 с, loop): ровная сидячая поза в кресле (без переваливания), ноги на полу, руки на бёдрах/коленях.
#  • v1.17: анимация всех 30 фаланг пальцев (5 пальцев × 3 фаланги × 2 руки): в Idle/Walk/Run пальцы естественно
#    полусогнуты и чуть «дышат», в Driving — плотный обхват обода руля, в ToolHold — обжим рукояти с указательным
#    пальцем на спусковом крючке, при снятии шлема (HelmetRemove/Wear в AnimatorAssetSetup) — раскрытая кисть.
# В Blender создаются Actions с F-кривыми BEZIER (auto-clamped handles) + CYCLES для зацикленных клипов;
# для Unity экспортируются те же Bezier-ключи в Assets/Resources/Prototype/Anim/CrewBaseAnimations.json (локальные оси CharacterBody).
import bpy, math, json, os
from mathutils import Vector, Quaternion

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
OUT_JSON = os.path.join(ROOT, 'Assets', 'Resources', 'Prototype', 'Anim', 'CrewBaseAnimations.json')
OUT_BLEND = os.path.join(ROOT, 'Tools', 'Blender', 'CrewAnimations_review.blend')

# ---------------- Кватернионы в соглашениях Unity (x,y,z,w); порядок Euler как Quaternion.Euler (Y * X * Z) ----------------
def q_axis(ax, deg):
    h = math.radians(deg) * 0.5; s = math.sin(h); c = math.cos(h)
    return (ax[0] * s, ax[1] * s, ax[2] * s, c)

def q_mul(a, b):
    ax, ay, az, aw = a; bx, by, bz, bw = b
    return (aw*bx + ax*bw + ay*bz - az*by,
            aw*by - ax*bz + ay*bw + az*bx,
            aw*bz + ax*by - ay*bx + az*bw,
            aw*bw - ax*bx - ay*by - az*bz)

def q_norm(q):
    l = math.sqrt(sum(c*c for c in q))
    return tuple(c / l for c in q) if l > 1e-9 else (0.0, 0.0, 0.0, 1.0)

def euler_q(x, y, z):
    return q_norm(q_mul(q_mul(q_axis((0, 1, 0), y), q_axis((1, 0, 0), x)), q_axis((0, 0, 1), z)))

def q_rot(q, v):
    x, y, z, w = q; vx, vy, vz = v
    tx = 2.0 * (y*vz - z*vy); ty = 2.0 * (z*vx - x*vz); tz = 2.0 * (x*vy - y*vx)
    return (vx + w*tx + (y*tz - z*ty), vy + w*ty + (z*tx - x*tz), vz + w*tz + (x*ty - y*tx))

def limb_q(base_z, x, y=0.0, z=0.0):
    return q_norm(q_mul(q_axis((0, 0, 1), base_z), euler_q(x, y, z)))

def clamp01(v): return 0.0 if v < 0.0 else (1.0 if v > 1.0 else v)
def smoothstep(a, b, x):
    t = clamp01((x - a) / (b - a)); return t * t * (3.0 - 2.0 * t)
def lerp(a, b, t): return a + (b - a) * t

def periodic_curve(p, pts):
    # v1.38: периодическая кубическая интерполяция Catmull-Rom (C1 на стыке цикла).
    # pts: [(phase, value), ...], phase 0..1; замыкающая точка (1.0, value0) отбрасывается — соседи берутся по кругу.
    p = p % 1.0
    keys = list(pts)
    if len(keys) > 1 and abs(keys[-1][0] - 1.0) < 1e-6: keys = keys[:-1]
    # Уникальные фазы по возрастанию (если есть дубликаты — оставляем последний).
    uniq = []
    for t, v in sorted(keys, key=lambda kv: kv[0]):
        if uniq and abs(uniq[-1][0] - t) < 1e-6: uniq[-1] = (t, v)
        else: uniq.append((t, v))
    n = len(uniq)
    if n == 0: return 0.0
    if n == 1: return uniq[0][1]
    # Сегмент i: uniq[i].t <= p < uniq[i+1].t (последний сегмент замыкается на uniq[0].t + 1.0).
    i = n - 1
    for k in range(n - 1):
        if uniq[k][0] <= p < uniq[k + 1][0]: i = k; break
    if p < uniq[0][0]: i = n - 1
    def key(idx):
        q, r = divmod(idx, n)
        return uniq[r][0] + q * 1.0, uniq[r][1]
    t1, v1 = key(i); t2, v2 = key(i + 1)
    t0, v0 = key(i - 1); t3, v3 = key(i + 2)
    # Для p < uniq[0].t сдвигаем сегмент в отрицательную область.
    if p < uniq[0][0]: t1 -= 1.0; t2 -= 1.0; t0 -= 1.0; t3 -= 1.0
    h = max(1e-6, t2 - t1); s = clamp01((p - t1) / h)
    # Неравномерные касательные Катмулла-Рома (по соседним точкам, с учётом периода).
    m1 = ((v2 - v0) / max(1e-6, t2 - t0)) * h
    m2 = ((v3 - v1) / max(1e-6, t3 - t1)) * h
    s2 = s * s; s3 = s2 * s
    return (2*s3 - 3*s2 + 1)*v1 + (s3 - 2*s2 + s)*m1 + (-2*s3 + 3*s2)*v2 + (s3 - s2)*m2

def smooth_pos(x):
    # v1.38: гладкая положительная часть (C∞): убирает излом скорости подъёма колена в стрейфах на s=0.
    return 0.5 * (x + math.sqrt(x * x + 0.0004))

def curve_at(t, keys):
    # keys: [(time, value), ...] гладкая интерполяция (Catmull-Rom с фиксированными концами).
    if t <= keys[0][0]: return keys[0][1]
    if t >= keys[-1][0]: return keys[-1][1]
    n = len(keys) - 1; i = 0
    while i < n - 1 and t > keys[i + 1][0]: i += 1
    t0, v0 = keys[i]; t1, v1 = keys[i + 1]
    vm = keys[max(0, i - 1)][1]; vp = keys[min(n, i + 2)][1]
    span = max(1e-6, t1 - t0); u = clamp01((t - t0) / span); u2 = u*u; u3 = u2*u
    m1 = (v1 - vm) / max(1e-6, t1 - keys[max(0, i - 1)][0]) * span
    m2 = (vp - v0) / max(1e-6, keys[min(n, i + 2)][0] - t0) * span
    return (2*u3 - 3*u2 + 1)*v0 + (u3 - 2*u2 + u)*m1 + (-2*u3 + 3*u2)*v1 + (u3 - u2)*m2

# ---------------- Сборка позы в локальных осях CharacterBody (Unity: X вправо, Y вверх, Z вперёд) ----------------
P_TORSO = Vector((0.0, 1.30, 0.0)); P_HEAD = Vector((0.0, 1.55, 0.0))
P_ARML = Vector((-0.35, 1.45, 0.0)); P_ARMR = Vector((0.35, 1.45, 0.0))
P_LEGL = Vector((-0.14, 0.95, 0.0)); P_LEGR = Vector((0.14, 0.95, 0.0))

# ---------------- v1.17: пальцы (30 фаланг) — пресеты сжатия в градусах [prox, inter, dist] ----------------
HAND_FINGERS = ['Thumb', 'Index', 'Middle', 'Ring', 'Little']
HAND_SEGS = ['Proximal', 'Intermediate', 'Distal']
HAND_SIDE = [('Left', 'L', -1.0, '%s'), ('Right', 'R', 1.0, '%s')]  # (префикс кости, буква кисти, знак flex вокруг Z, шаблон)

def finger_path(side_left, fname, seg):
    # Путь Transform относительно CharacterBody: кисть ArmL_Hand прикреплена к ArmLElbow, HandL — её дочерняя кость.
    arm = 'ArmL' if side_left else 'ArmR'; elbow = 'ArmLElbow' if side_left else 'ArmRElbow'
    hand = 'HandL' if side_left else 'HandR'
    pre = 'Left' if side_left else 'Right'
    path = f"{arm}/{elbow}/{arm + '_Hand'}/{hand}/{pre}{fname}Proximal"
    if seg >= 1: path += f"/{pre}{fname}Intermediate"
    if seg >= 2: path += f"/{pre}{fname}Distal"
    return path

FINGER_TRACKS = [finger_path(sl, fn, seg) for sl in (True, False) for fn in HAND_FINGERS for seg in range(3)]
# v1.17.2: кости кистей HandL/HandR — Animator сбрасывает их в identity каждый кадр базового слоя (предмет в HandSocket следует за кистью).
HAND_WRIST_TRACKS = ['ArmL/ArmLElbow/ArmL_Hand/HandL', 'ArmR/ArmRElbow/ArmR_Hand/HandR']

def fset(thumb, index, middle, ring, little):
    return {'Thumb': tuple(thumb), 'Index': tuple(index), 'Middle': tuple(middle), 'Ring': tuple(ring), 'Little': tuple(little)}

def fscale(f, k):
    return {fn: tuple(v * k for v in ang) for fn, ang in f.items()}

def fbreath(f, deg):
    # Дыхательная микроподвижность пальцев: плавно добавляет deg градусов к proximal/intermediate.
    return {fn: (ang[0] + deg * (1.0 if fn != 'Thumb' else 0.6), ang[1] + deg * (1.0 if fn != 'Thumb' else 0.6), ang[2] + deg * 0.4) for fn, ang in f.items()}

F_RELAXED = fset((5.0, 7.0, 5.0), (7.0, 10.0, 8.0), (9.0, 12.0, 9.0), (11.0, 14.0, 10.0), (13.0, 16.0, 12.0))   # Idle/Walk: естественно полусогнуты
F_RUN = fscale(F_RELAXED, 1.25)        # Run: чуть плотнее сжаты в такт бегу
F_JUMP = fscale(F_RELAXED, 0.55)       # Jump: пальцы чуть раскрыты в полёте
F_LAND = fscale(F_RELAXED, 1.25)       # Land: амортизирующий обжим
F_DRIVING = fset((22.0, 26.0, 18.0), (30.0, 36.0, 28.0), (32.0, 38.0, 30.0), (32.0, 38.0, 30.0), (32.0, 38.0, 30.0))  # Driving: плотный обхват обода руля
F_TOOL = fset((8.0, 10.0, 8.0), (12.0, 10.0, 8.0), (30.0, 36.0, 28.0), (32.0, 38.0, 30.0), (32.0, 38.0, 30.0))         # v1.17.2 ToolHold: обжим рукояти (большой прижат), указательный на спусковом крючке

def build_finger_tracks(fingerL=None, fingerR=None):
    out = {}
    for sl, flex in ((True, fingerL or F_RELAXED), (False, fingerR or F_RELAXED)):
        sign = 1.0 if sl else -1.0  # Unity: левая кисть сжимается +Z, правая (зеркало) −Z.
        for fn in HAND_FINGERS:
            ang = flex.get(fn, (0.0, 0.0, 0.0))
            for seg in range(3):
                out[finger_path(sl, fn, seg)] = {'rot': q_axis((0, 0, 1), sign * ang[seg]), 'pos': None}
    return out

def build_pose(pelvis=(0,0,0), torso_lift=0.0, torso_euler=(0,0,0), head_euler=(0,0,0),
               armL_swing=(0,0,0), armR_swing=(0,0,0), armL_base=-6.0, armR_base=6.0,
               elbowL_x=0.0, elbowR_x=0.0, legL_swing=(0,0,0), legR_swing=(0,0,0),
               kneeL_x=0.0, kneeR_x=0.0,
               armL_extra=(0,0,0), armR_extra=(0,0,0), head_extra=(0,0,0), fingerL=None, fingerR=None):
    pel = Vector(pelvis); Qt = euler_q(*torso_euler); d = pel + Vector((0.0, torso_lift, 0.0))
    def upper(rest, extra):
        r = q_rot(Qt, (rest[0]-P_TORSO.x, rest[1]-P_TORSO.y, rest[2]-P_TORSO.z))
        return (P_TORSO.x + d.x + r[0] + extra[0], P_TORSO.y + d.y + r[1] + extra[1], P_TORSO.z + d.z + r[2] + extra[2])
    torso_pos = (P_TORSO.x + d.x, P_TORSO.y + d.y, P_TORSO.z + d.z)
    head_pos = upper(P_HEAD, head_extra); armL_pos = upper(P_ARML, armL_extra); armR_pos = upper(P_ARMR, armR_extra)
    # Рюкзак привязан к корню (пивот в ступнях) — при наклоне/посадке компенсируем поворотом вокруг пивота торса.
    qtp = q_rot(Qt, (-P_TORSO.x, -P_TORSO.y, -P_TORSO.z))
    back_pos = (P_TORSO.x + d.x + qtp[0], P_TORSO.y + d.y + qtp[1], P_TORSO.z + d.z + qtp[2])
    legL_pos = (P_LEGL.x + pel.x, P_LEGL.y + pel.y, P_LEGL.z + pel.z)
    legR_pos = (P_LEGR.x + pel.x, P_LEGR.y + pel.y, P_LEGR.z + pel.z)
    armL_rot = q_norm(q_mul(Qt, limb_q(armL_base, armL_swing[0], armL_swing[1], armL_swing[2])))
    armR_rot = q_norm(q_mul(Qt, limb_q(armR_base, armR_swing[0], armR_swing[1], armR_swing[2])))
    return {
        'Torso': {'rot': Qt, 'pos': torso_pos},
        'HeadRoot': {'rot': q_norm(q_mul(Qt, euler_q(*head_euler))), 'pos': head_pos},
        'ArmL': {'rot': armL_rot, 'pos': armL_pos},
        'ArmLElbow': {'rot': q_norm(q_axis((1, 0, 0), elbowL_x)), 'pos': None},
        'ArmR': {'rot': armR_rot, 'pos': armR_pos},
        'ArmRElbow': {'rot': q_norm(q_axis((1, 0, 0), elbowR_x)), 'pos': None},
        'LegL': {'rot': limb_q(-2.0, legL_swing[0], legL_swing[1], legL_swing[2]), 'pos': legL_pos},
        'LegLKnee': {'rot': q_norm(q_axis((1, 0, 0), kneeL_x)), 'pos': None},
        'LegR': {'rot': limb_q(2.0, legR_swing[0], legR_swing[1], legR_swing[2]), 'pos': legR_pos},
        'LegRKnee': {'rot': q_norm(q_axis((1, 0, 0), kneeR_x)), 'pos': None},
        'Backpack': {'rot': Qt, 'pos': back_pos},
        **{wt: {'rot': (0.0, 0.0, 0.0, 1.0), 'pos': None} for wt in HAND_WRIST_TRACKS},
        **build_finger_tracks(fingerL, fingerR),
    }

# ---------------- IDLE (4.0 с): дыхание + перенос веса + расслабленные руки ----------------
def pose_idle(t):
    dur = 4.0; p = (t / dur) % 1.0; a = 2.0 * math.pi * p
    breath = math.sin(a)                 # вдох на p=0.25, выдох на 0.75
    breath_lag = math.sin(a - 0.45)
    weight = math.sin(a - 0.85)          # плавный перенос веса влево/вправо
    sway_x = -0.014 * weight             # pelvis к опорной ноге (влево при weight>0)
    torso_lift = 0.006 * breath          # подъём грудной клетки на вдохе
    torso = (-0.9 * breath, 0.9 * weight, 1.2 * weight)   # лёгкое разгибание/скрутка/наклон
    head = (0.6 * breath + 0.5 * math.sin(a * 2.0 + 0.4), -1.4 * weight, -0.7 * weight)
    arm_sw = (1.8 * breath_lag - 1.0, 0.0, 1.2 * weight)
    elbowL = -(9.0 + 2.2 * breath_lag); elbowR = -(10.0 + 2.2 * math.sin(a - 0.65))
    legL = (-0.6 * weight, 0.0, 0.75 * weight)   # ноги компенсируют сдвиг таза — стопы стоят на месте
    legR = (0.5 * weight, 0.0, 0.75 * weight)
    kneeL = 2.2 - 1.3 * weight; kneeR = 2.2 + 1.3 * weight
    return build_pose(pelvis=(sway_x, 0.0, 0.0), torso_lift=torso_lift, torso_euler=torso, head_euler=head,
                      armL_swing=arm_sw, armR_swing=(arm_sw[0] * 0.9, 0.0, arm_sw[2]),
                      armL_base=-6.0 + 1.2 * weight, armR_base=6.0 + 1.2 * weight,
                      elbowL_x=elbowL, elbowR_x=elbowR,
                      legL_swing=legL, legR_swing=legR, kneeL_x=kneeL, kneeR_x=kneeR,
                      armL_extra=(0, 0.0045 * breath, 0), armR_extra=(0, 0.0045 * breath, 0), head_extra=(0, 0.0025 * breath, 0),
                      fingerL=fbreath(F_RELAXED, 1.4 * breath_lag), fingerR=fbreath(F_RELAXED, 1.4 * breath_lag))

# ---------------- WALK (1.0 с) / RUN (0.60 с) вперёд-назад и стрейфы ----------------
KNEE_WALK = [(0.00, 4.0), (0.08, 15.0), (0.22, 7.0), (0.40, 11.0), (0.50, 27.0), (0.62, 50.0), (0.78, 35.0), (0.90, 10.0), (1.00, 4.0)]
KNEE_RUN = [(0.00, 16.0), (0.07, 36.0), (0.20, 26.0), (0.34, 44.0), (0.48, 84.0), (0.62, 96.0), (0.78, 62.0), (0.90, 26.0), (1.00, 16.0)]

def pose_walk(t, dir=1.0, run=False):
    dur = 0.60 if run else 1.0; p = (t / dur) % 1.0; a = 2.0 * math.pi * p
    c = math.cos(a); s = math.sin(a)
    hip_amp = 44.0 if run else 26.0
    hip_bias = -4.0 if run else 0.0
    legL_x = -dir * hip_amp * c + hip_bias
    legR_x = +dir * hip_amp * c + hip_bias
    knee_tbl = KNEE_RUN if run else KNEE_WALK
    kneeL = periodic_curve(p, knee_tbl)
    kneeR = periodic_curve((p + 0.5) % 1.0, knee_tbl)
    bob_amp = 0.032 if run else 0.018
    sway_amp = 0.010 if run else 0.014
    bob_y = -bob_amp * math.cos(2.0 * a)   # минимум на двойной опоре (p=0,0.5), максимум в середине шага/полёте
    sway_x = -sway_amp * s                  # вес над опорной ногой (левая на p=0.25)
    torso_lean = 12.5 + 1.2 * math.cos(2.0 * a) if run else 3.0 + 0.8 * math.cos(2.0 * a)
    torso_yaw = -dir * (8.0 if run else 5.0) * c
    torso_roll = (2.2 if run else 1.6) * s
    head = (-(6.5 if run else 1.5) - 0.5 * math.cos(2.0 * a), dir * (3.0 if run else 2.2) * c, -(1.4 if run else 1.0) * s)
    # Руки: противофаза ногам (левая нога вперёд → правая рука вперёд, левая назад). Правая чуть меньше (с инструментом).
    armL_amp = 38.0 if run else 22.0
    armR_amp = 30.0 if run else 16.0
    armL_x = +dir * armL_amp * c
    armR_x = -dir * armR_amp * c
    elbow_base = 72.0 if run else 14.0
    elbowL = -(elbow_base + (12.0 if run else 10.0) * max(0.0, -armL_x / armL_amp))
    elbowR = -(elbow_base + 5.0 + (10.0 if run else 8.0) * max(0.0, -armR_x / armR_amp))
    return build_pose(pelvis=(sway_x, bob_y, 0.0), torso_euler=(torso_lean, torso_yaw, torso_roll), head_euler=head,
                      armL_swing=(armL_x, 0.0, 1.5 * s), armR_swing=(armR_x, 0.0, -1.5 * s),
                      armL_base=-6.0 - (3.0 if run else 0.0), armR_base=6.0 + (3.0 if run else 0.0),
                      elbowL_x=elbowL, elbowR_x=elbowR,
                      legL_swing=(legL_x, 0.0, 0.6 * s), legR_swing=(legR_x, 0.0, 0.6 * s),
                      kneeL_x=kneeL, kneeR_x=kneeR,
                      fingerL=fbreath(F_RUN if run else F_RELAXED, 1.0 * math.sin(a - 0.8)), fingerR=fbreath(F_RUN if run else F_RELAXED, 1.0 * math.sin(a - 0.8)))

def pose_strafe(t, side=1.0, run=False):
    dur = 0.60 if run else 1.0; p = (t / dur) % 1.0; a = 2.0 * math.pi * p
    c = math.cos(a); s = math.sin(a)
    abduct = (24.0 if run else 15.0) * side * c
    legL_z = -abduct; legR_z = +abduct
    kneeL = (8.0 if run else 3.0) + ((66.0 if run else 26.0) * smooth_pos(-s))   # левая нога поднимается при s<0 (гладко, без излома)
    kneeR = (8.0 if run else 3.0) + ((66.0 if run else 26.0) * smooth_pos(+s))
    bob_y = -(0.030 if run else 0.015) * math.cos(2.0 * a)
    torso_lean = (9.0 if run else 3.0)
    torso_side = -side * ((5.0 if run else 2.8) + (1.5 if run else 0.8) * math.sin(2.0 * a))  # лёгкий наклон в сторону движения
    torso_yaw = side * ((5.0 if run else 3.0) * c)
    head = (-(4.5 if run else 1.0), -side * (2.0 if run else 1.2) * c, side * (3.0 if run else 1.6))
    armL_x = +s * (26.0 if run else 12.0) * side; armR_x = -s * (22.0 if run else 10.0) * side
    elbowL = -((66.0 if run else 16.0) + 8.0 * abs(s)); elbowR = -((70.0 if run else 18.0) + 8.0 * abs(s))
    return build_pose(pelvis=(side * 0.012 * s, bob_y, 0.0), torso_euler=(torso_lean, torso_yaw, torso_side), head_euler=head,
                      armL_swing=(armL_x, 0.0, 0.0), armR_swing=(armR_x, 0.0, 0.0),
                      armL_base=-6.0 - side * 2.0 * s, armR_base=6.0 - side * 2.0 * s,
                      elbowL_x=elbowL, elbowR_x=elbowR,
                      legL_swing=(4.0 * s * side if run else 2.0 * s * side, 0.0, legL_z),
                      legR_swing=(-4.0 * s * side if run else -2.0 * s * side, 0.0, legR_z),
                      kneeL_x=kneeL, kneeR_x=kneeR,
                      fingerL=fbreath(F_RUN if run else F_RELAXED, 0.8 * s), fingerR=fbreath(F_RUN if run else F_RELAXED, 0.8 * s))

# ---------------- JUMP (0.65 с, не loop): толчок → вынос → полёт → подготовка к посадке ----------------
def pose_jump(t):
    dur = 0.65
    # Фаза приседа/толчка
    if t < 0.10:
        u = smoothstep(0.0, 0.10, t)
        pel_y = lerp(0.0, -0.105, u); torso = lerp(0.0, 18.0, u); head = lerp(0.0, -8.0, u)
        hip = lerp(0.0, -36.0, u); knee = lerp(2.2, 52.0, u); arm = lerp(0.0, 32.0, u); elbow = lerp(-9.0, -18.0, u)
    elif t < 0.20:
        u = smoothstep(0.10, 0.20, t)
        pel_y = lerp(-0.105, 0.025, u); torso = lerp(18.0, 3.0, u); head = lerp(-8.0, -1.0, u)
        hip = lerp(-36.0, 4.0, u); knee = lerp(52.0, 4.0, u); arm = lerp(32.0, -105.0, u); elbow = lerp(-18.0, -12.0, u)
    elif t < 0.46:
        u = smoothstep(0.20, 0.46, t)
        pel_y = lerp(0.025, 0.010, u); torso = lerp(3.0, 7.0, u); head = lerp(-1.0, -4.0, u)
        hip = lerp(4.0, -34.0, u); knee = lerp(4.0, 66.0, u); arm = lerp(-105.0, -72.0, u); elbow = lerp(-12.0, -32.0, u)
    else:
        u = smoothstep(0.46, 0.65, t)
        pel_y = lerp(0.010, -0.035, u); torso = lerp(7.0, 11.0, u); head = lerp(-4.0, -5.0, u)
        hip = lerp(-34.0, -22.0, u); knee = lerp(66.0, 30.0, u); arm = lerp(-72.0, -34.0, u); elbow = lerp(-32.0, -22.0, u)
    return build_pose(pelvis=(0.0, pel_y, 0.0), torso_euler=(torso, 0.0, 0.0), head_euler=(head, 0.0, 0.0),
                      armL_swing=(arm, 0.0, 2.0), armR_swing=(arm * 0.92, 0.0, -2.0),
                      armL_base=-7.0, armR_base=7.0, elbowL_x=elbow, elbowR_x=elbow - 2.0,
                      legL_swing=(hip, 0.0, -2.0), legR_swing=(hip, 0.0, 2.0), kneeL_x=knee, kneeR_x=knee,
                      fingerL=F_JUMP, fingerR=F_JUMP)

# ---------------- LAND (0.38 с, не loop): мягкая амортизация коленями и выпрямление ----------------
def pose_land(t):
    keys_y = [(0.0, -0.035), (0.10, -0.145), (0.24, -0.040), (0.38, 0.0)]
    keys_torso = [(0.0, 11.0), (0.10, 21.0), (0.24, 6.0), (0.38, 0.0)]
    keys_hip = [(0.0, -24.0), (0.10, -42.0), (0.24, -10.0), (0.38, 0.0)]
    keys_knee = [(0.0, 34.0), (0.10, 64.0), (0.24, 16.0), (0.38, 2.2)]
    keys_arm = [(0.0, -30.0), (0.10, -42.0), (0.24, -14.0), (0.38, 0.0)]
    pel_y = curve_at(t, keys_y); torso = curve_at(t, keys_torso); hip = curve_at(t, keys_hip); knee = curve_at(t, keys_knee); arm = curve_at(t, keys_arm)
    return build_pose(pelvis=(0.0, pel_y, 0.0), torso_euler=(torso, 0.0, 0.0), head_euler=(-torso * 0.45, 0.0, 0.0),
                      armL_swing=(arm, 0.0, 3.0), armR_swing=(arm * 0.92, 0.0, -3.0),
                      armL_base=-7.0, armR_base=7.0, elbowL_x=-14.0 - abs(arm) * 0.22, elbowR_x=-16.0 - abs(arm) * 0.22,
                      legL_swing=(hip, 0.0, -3.0), legR_swing=(hip, 0.0, 3.0), kneeL_x=knee, kneeR_x=knee,
                      fingerL=fscale(F_LAND, 1.0 - 0.5 * clamp01(t / 0.38)), fingerR=fscale(F_LAND, 1.0 - 0.5 * clamp01(t / 0.38)))

# ---------------- SEATED (4.0 с, loop): ровная сидячая поза в кресле, без переваливания корпуса ----------------
SEAT_DROP = -0.55
def pose_seated(t):
    dur = 4.0; p = (t / dur) % 1.0; breath = math.sin(2.0 * math.pi * p)
    # Очень лёгкое дыхание (1.5 мм), без бокового переноса веса и раскачивания.
    torso = (-4.0 - 0.25 * breath, 0.0, 0.0)
    head = (3.0 + 0.2 * breath, 0.0, 0.0)
    return build_pose(pelvis=(0.0, SEAT_DROP, 0.0), torso_lift=0.0015 * breath, torso_euler=torso, head_euler=head,
                      armL_swing=(-18.0, 0.0, 0.0), armR_swing=(-18.0, 0.0, 0.0), armL_base=4.0, armR_base=-4.0,
                      elbowL_x=-48.0, elbowR_x=-48.0,
                      legL_swing=(-82.0, 0.0, -3.0), legR_swing=(-82.0, 0.0, 3.0),
                      kneeL_x=82.0, kneeR_x=82.0,
                      armL_extra=(0, 0.0012 * breath, 0), armR_extra=(0, 0.0012 * breath, 0), head_extra=(0, 0.001 * breath, 0),
                      fingerL=fbreath(F_RELAXED, 1.0 * breath), fingerR=fbreath(F_RELAXED, 1.0 * breath))

# ---------------- v1.17: DRIVING (4.0 с, loop): за рулём — все 5 пальцев плотно обхватывают обод руля ----------------
def pose_driving(t):
    dur = 4.0; p = (t / dur) % 1.0; breath = math.sin(2.0 * math.pi * p)
    # Корпус слегка наклонён к рулю, руки вынесены вперёд и согнуты в локтях, кисти на ободе; пальцы — плотный обхват.
    return build_pose(pelvis=(0.0, SEAT_DROP, 0.0), torso_lift=0.0015 * breath, torso_euler=(-7.0 - 0.25 * breath, 0.0, 0.0), head_euler=(5.0 + 0.2 * breath, 0.0, 0.0),
                      armL_swing=(-34.0 + 0.5 * breath, 0.0, -3.0), armR_swing=(-34.0 + 0.5 * breath, 0.0, 3.0), armL_base=5.0, armR_base=-5.0,
                      elbowL_x=-58.0 - 0.4 * breath, elbowR_x=-58.0 - 0.4 * breath,
                      legL_swing=(-82.0, 0.0, -3.0), legR_swing=(-82.0, 0.0, 3.0),
                      kneeL_x=82.0, kneeR_x=82.0,
                      armL_extra=(0, 0.0012 * breath, 0), armR_extra=(0, 0.0012 * breath, 0), head_extra=(0, 0.001 * breath, 0),
                      fingerL=fbreath(F_DRIVING, 0.7 * breath), fingerR=fbreath(F_DRIVING, 0.7 * breath))

# ---------------- v1.17: TOOLHOLD (2.0 с, loop): инструмент в правой руке — обжим рукояти, указательный на крючке ----------------
def pose_tool_hold(t):
    dur = 2.0; p = (t / dur) % 1.0; a = 2.0 * math.pi * p; breath = math.sin(a)
    # Правая рука вынесена вперёд с инструментом; пальцы плотно обжимают рукоять, указательный лежит на спусковом крючке.
    # Левая рука свободна и расслаблена. Микро-дыхание кисти/пальцев — доли градуса.
    return build_pose(pelvis=(0.0, 0.0, 0.0), torso_lift=0.003 * breath, torso_euler=(-1.2 - 0.3 * breath, 1.2 * math.sin(a - 0.6), 0.0), head_euler=(0.4 * breath, -1.0 * math.sin(a - 0.6), 0.0),
                      armL_swing=(1.2 * breath - 1.0, 0.0, 0.0), armR_swing=(-24.0 + 0.5 * breath, 5.0, 0.0),
                      armL_base=-6.0, armR_base=6.0, elbowL_x=-10.0 - 1.4 * breath, elbowR_x=-68.0 - 0.6 * breath,
                      legL_swing=(-0.3 * math.sin(a - 0.85), 0.0, 0.5 * math.sin(a - 0.85)), legR_swing=(0.3 * math.sin(a - 0.85), 0.0, 0.5 * math.sin(a - 0.85)),
                      kneeL_x=2.2, kneeR_x=2.2,
                      armL_extra=(0, 0.002 * breath, 0), armR_extra=(0, 0.0022 * breath, 0), head_extra=(0, 0.0015 * breath, 0),
                      fingerL=fbreath(F_RELAXED, 1.0 * math.sin(a - 0.4)),
                      fingerR=fbreath(F_TOOL, 1.2 * math.sin(a - 0.2) if True else 0.0))

# ---------------- Дискретизация клипов и экспорт ключей ----------------
CLIP_SPECS = [
    ('Idle', pose_idle, 4.0, 24, True),
    ('WalkForward', lambda t: pose_walk(t, +1.0, False), 1.0, 32, True),
    ('WalkBackward', lambda t: pose_walk(t, -1.0, False), 1.0, 32, True),
    ('WalkLeft', lambda t: pose_strafe(t, -1.0, False), 1.0, 32, True),
    ('WalkRight', lambda t: pose_strafe(t, +1.0, False), 1.0, 32, True),
    ('RunForward', lambda t: pose_walk(t, +1.0, True), 0.60, 32, True),
    ('RunBackward', lambda t: pose_walk(t, -1.0, True), 0.60, 32, True),
    ('RunLeft', lambda t: pose_strafe(t, -1.0, True), 0.60, 32, True),
    ('RunRight', lambda t: pose_strafe(t, +1.0, True), 0.60, 32, True),
    ('Jump', pose_jump, 0.65, 13, False),
    ('Land', pose_land, 0.38, 10, False),
    ('Seated', pose_seated, 4.0, 9, True),
    ('Driving', pose_driving, 4.0, 17, True),
    ('ToolHold', pose_tool_hold, 2.0, 17, True),
]
TRACK_ORDER = ['Torso', 'HeadRoot', 'ArmL', 'ArmLElbow', 'ArmR', 'ArmRElbow', 'LegL', 'LegLKnee', 'LegR', 'LegRKnee', 'Backpack'] + HAND_WRIST_TRACKS + FINGER_TRACKS
PATH_MAP = {'ArmLElbow': 'ArmL/ArmLElbow', 'ArmRElbow': 'ArmR/ArmRElbow', 'LegLKnee': 'LegL/LegLKnee', 'LegRKnee': 'LegR/LegRKnee'}  # Полные пути Transform относительно CharacterBody (как в PlayerBody/Animator).
PATH_REV = {v: k for k, v in PATH_MAP.items()}

def sample_clip(name, fn, dur, n, loop):
    times = [dur * k / n for k in range(n + 1)] if loop else [dur * k / n for k in range(n + 1)]
    poses = [fn(t if not loop else (dur * k / n) % (dur + 1e-9)) for k, t in enumerate(times)]
    if loop:
        poses[-1] = poses[0]  # точное замыкание цикла
    tracks = []
    for path in TRACK_ORDER:
        rot_keys = []; pos_keys = []; prevq = None
        for k, t in enumerate(times):
            j = poses[k][path]
            q = q_norm(j['rot'])
            if prevq is not None and (q[0]*prevq[0] + q[1]*prevq[1] + q[2]*prevq[2] + q[3]*prevq[3]) < 0.0:
                q = tuple(-c for c in q)
            prevq = q
            rot_keys.append({'t': round(t, 5), 'x': round(q[0], 6), 'y': round(q[1], 6), 'z': round(q[2], 6), 'w': round(q[3], 6)})
            p = j['pos']
            if p is not None:
                pos_keys.append({'t': round(t, 5), 'x': round(p[0], 6), 'y': round(p[1], 6), 'z': round(p[2], 6)})
        tr = {'path': PATH_MAP.get(path, path), 'rot': rot_keys}
        if pos_keys: tr['pos'] = pos_keys
        tracks.append(tr)
    return {'name': name, 'loop': loop, 'duration': dur, 'tracks': tracks}

clips = [sample_clip(n, f, d, k, lp) for (n, f, d, k, lp) in CLIP_SPECS]
os.makedirs(os.path.dirname(OUT_JSON), exist_ok=True)
with open(OUT_JSON, 'w', encoding='utf-8') as f:
    json.dump({'version': 138, 'clips': clips}, f, ensure_ascii=False)
print('[CrewAnim] JSON written:', OUT_JSON, 'clips=', len(clips), 'keys_per_track=', [len(c['tracks'][0]['rot']) for c in clips])

# ---------------- Blender: Actions с BEZIER + CYCLES для предпросмотра/хранения (review .blend) ----------------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene; scene.render.fps = 30
B_AXIS = lambda p: Vector((-p[0], -p[2], p[1]))  # Unity (x,y,z) -> Blender (-x,-z,y)
def q_unity_to_blender(q):
    # Матрица перехода осей R = [[-1,0,0],[0,0,1],[0,-1,0]] (столбцы — оси Unity в Blender): переводим кватернион подобием.
    def mat_from_q(qq):
        x, y, z, w = qq
        return [[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)],
                [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)],
                [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]]
    def q_from_mat(m):
        tr = m[0][0]+m[1][1]+m[2][2]
        if tr > 0:
            s = math.sqrt(tr+1.0)*2.0; w = 0.25*s; x = (m[2][1]-m[1][2])/s; y = (m[0][2]-m[2][0])/s; z = (m[1][0]-m[0][1])/s
        elif m[0][0] > m[1][1] and m[0][0] > m[2][2]:
            s = math.sqrt(1.0+m[0][0]-m[1][1]-m[2][2])*2.0; w = (m[2][1]-m[1][2])/s; x = 0.25*s; y = (m[0][1]+m[1][0])/s; z = (m[0][2]+m[2][0])/s
        elif m[1][1] > m[2][2]:
            s = math.sqrt(1.0+m[1][1]-m[0][0]-m[2][2])*2.0; w = (m[0][2]-m[2][0])/s; x = (m[0][1]+m[1][0])/s; y = 0.25*s; z = (m[1][2]+m[2][1])/s
        else:
            s = math.sqrt(1.0+m[2][2]-m[0][0]-m[1][1])*2.0; w = (m[1][0]-m[0][1])/s; x = (m[0][2]+m[2][0])/s; y = (m[1][2]+m[2][1])/s; z = 0.25*s
        return Quaternion((w, x, y, z)).normalized()
    R = [[-1,0,0],[0,0,1],[0,-1,0]]
    def mm(A,B): return [[sum(A[i][k]*B[k][j] for k in range(3)) for j in range(3)] for i in range(3)]
    RT = [[R[j][i] for j in range(3)] for i in range(3)]
    return q_from_mat(mm(mm(R, mat_from_q(q)), RT))

REST_POS_U = {'Torso': (0,1.30,0), 'HeadRoot': (0,1.55,0), 'ArmL': (-0.35,1.45,0), 'ArmLElbow': (-0.35,1.11,0),
              'ArmR': (0.35,1.45,0), 'ArmRElbow': (0.35,1.11,0), 'LegL': (-0.14,0.95,0), 'LegLKnee': (-0.14,0.50,0),
              'LegR': (0.14,0.95,0), 'LegRKnee': (0.14,0.50,0), 'Backpack': (0,0,0)}
PARENT = {'Torso': None, 'HeadRoot': 'Torso', 'ArmL': 'Torso', 'ArmLElbow': 'ArmL', 'ArmR': 'Torso', 'ArmRElbow': 'ArmR',
          'LegL': None, 'LegLKnee': 'LegL', 'LegR': None, 'LegRKnee': 'LegR', 'Backpack': 'Torso'}
# Пустой превью-риг: эмпти в позициях логических пивотов + простые капсулы-конечности для наглядного контроля кривых.
objs = {}
PREVIEW_TRACKS = [n for n in TRACK_ORDER if n not in FINGER_TRACKS and n not in HAND_WRIST_TRACKS]  # v1.17: эмпти превью-рига только для базовых костей (кисти/пальцы — в JSON/клипах).
for name in PREVIEW_TRACKS:
    e = bpy.data.objects.new('Rig_' + name, None); scene.collection.objects.link(e); e.empty_display_size = 0.06
    par = PARENT[name]
    if par is None:
        e.location = Vector((0, 0, 0)) if name not in ('Torso',) else Vector((0, 0, 0))
    objs[name] = e

def add_proxy(name, parent, local_pos, radius, length, axis='Y'):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=radius, location=(0, 0, 0), segments=10, ring_count=6)
    ob = bpy.context.object; ob.name = 'Proxy_' + name
    ob.scale = (1.0, 1.0, max(1.0, length / max(radius, 0.01))) if axis == 'Y' else (1.0, 1.0, 1.0)
    if axis == 'Y': ob.rotation_euler = (math.radians(90), 0, 0)  # вытягиваем вдоль локальной -Y (вниз)
    # Проще: используем куб-капсулу, вытянутый по -Y (вниз) от пивота
    ob.scale = (radius, length, radius); ob.location = (0, -length * 0.5, 0)
    ob.parent = objs[parent]; ob.matrix_parent_inverse.identity()
    return ob

# Прокси-части в локальных осях логических пивотов (Unity -> Blender через B_AXIS)
def attach_mesh(name, parent, size, offset_u):
    bpy.ops.mesh.primitive_cube_add(size=1.0)
    ob = bpy.context.object; ob.name = 'Mesh_' + name
    # Локальные размеры и смещение в осях Unity-пивота -> Blender локальные (масштаб B_AXIS)
    ob.scale = (abs(size[0]), abs(size[2]), abs(size[1]))
    ob.location = B_AXIS(offset_u)
    ob.parent = objs[parent]; ob.matrix_parent_inverse.identity()
    return ob

attach_mesh('Torso', 'Torso', (0.46, 0.52, 0.28), (0, 0.0, 0.0))
attach_mesh('Head', 'HeadRoot', (0.30, 0.34, 0.32), (0, 0.16, 0.02))
for s, side in (('L', -1.0), ('R', 1.0)):
    attach_mesh('UpperArm' + s, 'Arm' + s, (0.13, 0.34, 0.13), (0, -0.17, 0))
    attach_mesh('Forearm' + s, 'Arm' + s + 'Elbow', (0.11, 0.38, 0.11), (0, -0.19, 0))
    attach_mesh('Thigh' + s, 'Leg' + s, (0.16, 0.45, 0.16), (0, -0.225, 0))
    attach_mesh('Shin' + s, 'Leg' + s + 'Knee', (0.13, 0.45, 0.13), (0, -0.225, 0))
attach_mesh('Backpack', 'Backpack', (0.40, 0.50, 0.20), (0, 1.35, -0.28))

# Привязка эмпти друг к другу в соответствии с логической иерархией Unity (пивоты — мировые позиции из build_pose).
# В preview-риге удобнее держать все эмпти независимыми (как в PlayerBody): parent=None, координаты локальные от CharacterBody.
for name in PREVIEW_TRACKS: objs[name].parent = None

def ensure_fcurve(act, ob, data_path, index, group):
    # Blender 4.4+/5.x: layered actions (fcurve_ensure_for_datablock), с откатом на legacy API.
    if hasattr(act, 'fcurve_ensure_for_datablock'):
        return act.fcurve_ensure_for_datablock(ob, data_path, index=index, group_name=group)
    fc = act.fcurves.find(data_path, index=index)
    if fc is None: fc = act.fcurves.new(data_path=data_path, index=index, action_group=group)
    return fc

for clip in clips:
    act = bpy.data.actions.new(clip['name'] + '_Action')
    act.use_fake_user = True
    for tr in clip['tracks']:
        path = PATH_REV.get(tr['path'], tr['path']); ob = objs.get(path)
        if ob is None: continue
        ob.animation_data_create(); ob.animation_data.action = act
        for idx in range(4):
            fc = ensure_fcurve(act, ob, 'rotation_quaternion', idx, path)
            for key in tr['rot']:
                t = key['t']; qb = q_unity_to_blender((key['x'], key['y'], key['z'], key['w'])); val = (qb.w, qb.x, qb.y, qb.z)[idx]
                kp = fc.keyframe_points.insert(t * scene.render.fps, val); kp.interpolation = 'BEZIER'
                kp.handle_left_type = 'AUTO_CLAMPED'; kp.handle_right_type = 'AUTO_CLAMPED'
            if clip['loop']: fc.modifiers.new('CYCLES')
        if 'pos' in tr:
            for idx in range(3):
                fc = ensure_fcurve(act, ob, 'location', idx, path)
                for key in tr['pos']:
                    t = key['t']; pb = B_AXIS((key['x'], key['y'], key['z'])); val = pb[idx]
                    kp = fc.keyframe_points.insert(t * scene.render.fps, val); kp.interpolation = 'BEZIER'
                    kp.handle_left_type = 'AUTO_CLAMPED'; kp.handle_right_type = 'AUTO_CLAMPED'
                if clip['loop']: fc.modifiers.new('CYCLES')
    # Для удобства просмотра в Blender оставляем на объектах последнее действие (все действия сохранены с fake user).
    scene.frame_start = 0; scene.frame_end = max(1, int(round(clip['duration'] * scene.render.fps)))

os.makedirs(os.path.dirname(OUT_BLEND), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
print('[CrewAnim] Blender review saved:', OUT_BLEND, 'actions=', len(bpy.data.actions))
