# -*- coding: utf-8 -*-
# Генератор внешней 3D-модели лунного экспедиционного универсала Lunar Board (v0.42).
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python generate_lunar_rover.py
# Модель строится в локальных осях Unity (X вправо, Y вверх, Z вперёд) и экспортируется в FBX для Unity.
# Внешний вид: ретро-универсал / экспедиционный внедорожник 80-х — длинный капот, скошенное лобовое стекло,
# плавный скат крыши и задней стойки, широкие округлые внедорожные шины, чистые крупные панели с фасками,
# приглушённый бирюзово-серый кузов с тёплой янтарно-оранжевой полосой, 4 круглые фары и багажник-корзина на крыше.
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix, Euler

OUT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Vehicle", "LunarRover_Exterior.fbx"))
os.makedirs(os.path.dirname(OUT), exist_ok=True)

# ---------- Очистка сцены ----------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.scale_length = 1.0

# U(x,y,z) -> Blender (-x, y, z): после экспорта FBX (-Z forward / Y up) и импорта Unity получаем Unity-оси (X вправо, Y вверх, Z вперёд).
def B(p):
    return Vector((-float(p[0]), float(p[1]), float(p[2])))

C = Matrix(((-1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0)))  # U -> B
CINV = C.inverted()

# ---------- Материалы (палитра ретро-универсала: матовый выцветший бирюзово-серый + тёплый янтарь) ----------
def make_mat(name, color, metallic=0.0, roughness=0.6, emission=None, alpha=1.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        if alpha < 1.0:
            bsdf.inputs["Alpha"].default_value = alpha
            try: m.blend_method = "BLEND"
            except Exception: pass
        if emission is not None:
            for nm in ("Emission Color", "Emission"):
                if nm in bsdf.inputs:
                    try: bsdf.inputs[nm].default_value = (emission[0], emission[1], emission[2], 1.0)
                    except Exception: pass
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = 1.0
    m.diffuse_color = (color[0], color[1], color[2], alpha)
    return m

MAT = {
    "RoverArmor": make_mat("RoverArmor", (0.30, 0.43, 0.41), 0.16, 0.74), # Выцветший матовый бирюзово-серый кузов.
    "RoverArmorDark": make_mat("RoverArmorDark", (0.055, 0.080, 0.080), 0.24, 0.66), # Тёмный графитово-зелёный низ/решётка.
    "RoverArmorLight": make_mat("RoverArmorLight", (0.62, 0.64, 0.56), 0.12, 0.60), # Тёплый кремово-оливковый верх/крыша/ящики.
    "RoverSteel": make_mat("RoverSteel", (0.55, 0.57, 0.56), 0.82, 0.36), # Матовый хром/сталь бампера, решётки, дисков.
    "RoverBolt": make_mat("RoverBolt", (0.64, 0.66, 0.64), 0.80, 0.34), # Светлая сталь для тонких молдингов (без точек-болтов).
    "RoverChassisDark": make_mat("RoverChassisDark", (0.025, 0.032, 0.036), 0.22, 0.78), # Шасси, протектор, колёсные ниши.
    "RoverRubber": make_mat("RoverRubber", (0.022, 0.025, 0.028), 0.0, 0.94), # Мягкая матовая резина шин.
    "RoverGlass": make_mat("RoverGlass", (0.24, 0.38, 0.43), 0.0, 0.10, alpha=0.30), # Тёплое ретро-стекло.
    "RoverHeadlight": make_mat("RoverHeadlight", (1.0, 0.86, 0.62), 0.0, 0.18, emission=(1.9, 1.22, 0.62)), # Тёплые круглые фары.
    "RoverAccent": make_mat("RoverAccent", (0.90, 0.40, 0.09), 0.12, 0.48, emission=(0.05, 0.018, 0.0)), # Янтарно-оранжевая полоса вдоль борта.
    "RoverHazard": make_mat("RoverHazard", (0.97, 0.66, 0.16), 0.08, 0.36, emission=(0.32, 0.18, 0.02)), # Тёплые янтарные маркеры/ступица.
    "RoverTail": make_mat("RoverTail", (0.82, 0.09, 0.07), 0.0, 0.30, emission=(0.85, 0.05, 0.03)), # Задние фонари.
}

# ---------- Построители геометрии ----------
class MB:
    """Аккумулятор геометрии одного дочернего объекта (один материал)."""
    def __init__(self, name, mat_name, parent, loc_u=(0.0, 0.0, 0.0)):
        self.name = name; self.mat = mat_name; self.parent = parent; self.loc_u = loc_u
        self.verts = []; self.faces = []
    def _append(self, bverts, faces):
        base = len(self.verts)
        self.verts.extend([(v.x, v.y, v.z) for v in bverts])
        self.faces.extend([tuple(base + i for i in f) for f in faces])
    def box(self, c, size, bevel=0.0, seg=2, rot=(0.0, 0.0, 0.0)):
        tb = bmesh.new(); bmesh.ops.create_cube(tb, size=1.0)
        for v in tb.verts: v.co.x *= size[0]; v.co.y *= size[1]; v.co.z *= size[2]
        if bevel > 0.0:
            tb.edges.ensure_lookup_table(); tb.edges.index_update()
            bmesh.ops.bevel(tb, geom=list(tb.edges), offset=float(bevel), segments=int(seg), affect="EDGES", clamp_overlap=True)
        tb.verts.ensure_lookup_table(); tb.verts.index_update()
        idx = {v: i for i, v in enumerate(tb.verts)}
        RU = Euler((math.radians(rot[0]), math.radians(rot[1]), math.radians(rot[2])), "XYZ").to_matrix()
        RB = C @ RU @ CINV
        cB = B(c)
        vv = [RB @ v.co + cB for v in tb.verts]
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]
        tb.free(); self._append(vv, ff)
    def cyl(self, c, radius, length, axis="Y", seg=16, cap=True, rot=None, radius2=None):
        tb = bmesh.new()
        r2 = radius if radius2 is None else radius2
        bmesh.ops.create_cone(tb, cap_ends=bool(cap), cap_tris=False, segments=int(seg), radius1=float(radius), radius2=float(r2), depth=float(length))
        tb.verts.ensure_lookup_table(); tb.verts.index_update()
        idx = {v: i for i, v in enumerate(tb.verts)}
        # Blender: конус вдоль Z (это Unity Y)
        axisB = {"X": Matrix.Rotation(math.radians(90.0), 3, "Y"), "Y": Matrix.Rotation(math.radians(-90.0), 3, "X"), "Z": None}[axis]
        vv = []
        for v in tb.verts:
            p = v.co
            if axisB is not None: p = axisB @ p
            vv.append(p + B(c))
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]
        tb.free(); self._append(vv, ff)
    def sphere(self, c, radius, seg=12, rings=8):
        tb = bmesh.new(); bmesh.ops.create_uvsphere(tb, u_segments=int(seg), v_segments=int(rings), radius=float(radius))
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        vv = [v.co + B(c) for v in tb.verts]; ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]
        tb.free(); self._append(vv, ff)
    def torus(self, c, major_r, minor_r, axis="X", major_seg=28, minor_seg=8, scale=(1.0, 1.0, 1.0), arc_start=None, arc_end=None):
        verts = []; faces = []
        full = arc_start is None or arc_end is None
        if full: angles = [2.0 * math.pi * i / major_seg for i in range(major_seg)]
        else: angles = [math.radians(arc_start + (arc_end - arc_start) * i / major_seg) for i in range(major_seg + 1)]
        n_rings = len(angles)
        for a in angles:
            for j in range(minor_seg):
                b = 2.0 * math.pi * j / minor_seg
                rad = major_r + minor_r * math.cos(b)
                if axis == "X": p = (minor_r * math.sin(b) * scale[0], rad * math.cos(a) * scale[1], rad * math.sin(a) * scale[2])
                elif axis == "Y": p = (rad * math.cos(a) * scale[0], minor_r * math.sin(b) * scale[1], rad * math.sin(a) * scale[2])
                else: p = (rad * math.cos(a) * scale[0], rad * math.sin(a) * scale[1], minor_r * math.sin(b) * scale[2])
                verts.append((p[0] + c[0], p[1] + c[1], p[2] + c[2]))
        seg_count = major_seg if full else major_seg
        for i in range(seg_count):
            ni = (i + 1) % n_rings if full else i + 1
            for j in range(minor_seg):
                a0 = i * minor_seg + j; a1 = i * minor_seg + (j + 1) % minor_seg
                b0 = ni * minor_seg + j; b1 = ni * minor_seg + (j + 1) % minor_seg
                faces.append((a0, b0, b1, a1))
        if not full: # Закрываем торцы дуги (чтобы не было просветов у арок).
            faces.append(tuple(range(minor_seg - 1, -1, -1)))
            last = (n_rings - 1) * minor_seg
            faces.append(tuple(last + j for j in range(minor_seg)))
        self._append([B(v) for v in verts], faces)
    def finish(self):
        if not self.verts: return None
        me = bpy.data.meshes.new(self.name + "_mesh")
        me.from_pydata(self.verts, [], self.faces)
        me.update(); me.materials.append(MAT[self.mat])
        ob = bpy.data.objects.new(self.name, me)
        scene.collection.objects.link(ob)
        ob.location = B(self.loc_u)
        if self.parent is not None: ob.parent = self.parent
        return ob

def new_empty(name, loc_u=(0.0, 0.0, 0.0), parent=None):
    ob = bpy.data.objects.new(name, None); ob.empty_display_size = 0.25
    scene.collection.objects.link(ob); ob.location = B(loc_u)
    if parent is not None: ob.parent = parent
    return ob

# ---------- Корень и узлы (контракт имён с LunarRoverExteriorBinder сохраняется) ----------
root = new_empty("LunarRover_Exterior", (0, 0, 0))
body = new_empty("Body", (0, 0, 0), root)

# ================= КУЗОВ (статичные детали в локальных осях броневика) =================
hull = MB("Hull_Armor", "RoverArmor", body) # Основной матовый бирюзово-серый кузов.
hull_d = MB("Hull_ArmorDark", "RoverArmorDark", body) # Тёмный низ/рамки/решётка.
hull_l = MB("Hull_ArmorLight", "RoverArmorLight", body) # Тёплая кремово-оливковая крыша/капотные акценты/ящики.
steel = MB("Hull_Steel", "RoverSteel", body) # Бамперы, решётка, багажник, зеркала, диски.
trim = MB("Hull_Trim", "RoverBolt", body) # Тонкие светлые молдинги/полосы (без болтов-точек).
chassis = MB("Hull_Chassis", "RoverChassisDark", body) # Шасси, ниши арок, подвеска/выхлоп.
accent = MB("Hull_Accent", "RoverAccent", body) # Янтарно-оранжевая ретро-полоса вдоль борта.
hazard = MB("Hull_Hazard", "RoverHazard", body) # Янтарные маркеры/фонарики.
glass = MB("Hull_Glass", "RoverGlass", body) # Скошенное лобовое и заднее стекло.
head = MB("Hull_Headlights", "RoverHeadlight", body) # 4 круглые тёплые фары.
tail = MB("Hull_TailLights", "RoverTail", body) # Задние фонари и стоп-сигналы.

# Геометрия-константы (общая длина ~9.40 м: зад -4.42 … перед +4.98; высота с антенной ~4.19).
AXLE_F, AXLE_R = 2.70, -2.55
WHEEL_X = 2.12
ARCH_CY = 0.74
REAR_Z, COWL_Z = -4.12, 3.38
NOSE_Z = 4.78
WS_ROT = -29.9 # Наклон лобового стекла ~30° от вертикали.
WS_CY, WS_CZ = 2.66, 3.00 # Центр плоскости лобового стекла.

# --- Несущее шасси и пол (скрыты под кузовом, но закрывают просветы) ---
chassis.box((0, 0.88, -0.35), (2.96, 0.12, 7.50), 0.03, 2) # Пол/рама салона.
chassis.box((0, 0.98, 4.02), (2.48, 0.18, 1.78), 0.05, 2) # Передняя рама под длинным капотом.
chassis.box((0, 0.96, -3.72), (2.50, 0.16, 0.72), 0.04, 2) # Задняя часть рамы.
chassis.box((0, 0.96, 4.80), (2.72, 0.18, 0.12), 0.04, 2) # Передний нижний фартук.

# --- Боковины салона ниже окон (окна y 1.98…2.80 и дверной проём справа z 0.17…1.83 свободны) ---
hull.box((-1.60, 1.43, -0.38), (0.12, 0.96, 7.50), 0.055, 3) # Левый борт: z -4.13…3.37.
hull.box((1.60, 1.43, 2.625), (0.12, 0.96, 1.50), 0.055, 3) # Правый борт впереди двери: z 1.875…3.375.
hull.box((1.60, 1.43, -1.99), (0.12, 0.96, 4.25), 0.055, 3) # Правый борт позади двери: z -4.115…0.135.
# Тёмный нижний молдинг/порог вдоль всего борта (двухцветный ретро-низ).
hull_d.box((-1.655, 0.99, -0.38), (0.035, 0.22, 7.42), 0.015, 2)
hull_d.box((1.655, 0.99, 2.625), (0.035, 0.22, 1.44), 0.015, 2)
hull_d.box((1.655, 0.99, -1.99), (0.035, 0.22, 4.18), 0.015, 2)
# Янтарно-оранжевая полоса вдоль борта + тонкий светлый кант над ней.
accent.box((-1.668, 1.42, -0.38), (0.026, 0.115, 7.28), 0.010, 2)
accent.box((1.668, 1.42, 2.625), (0.026, 0.115, 1.42), 0.010, 2)
accent.box((1.668, 1.42, -1.99), (0.026, 0.115, 4.14), 0.010, 2)
trim.box((-1.668, 1.525, -0.38), (0.022, 0.026, 7.28), 0.008, 2)
trim.box((1.668, 1.525, 2.625), (0.022, 0.026, 1.42), 0.008, 2)
trim.box((1.668, 1.525, -1.99), (0.022, 0.026, 4.14), 0.008, 2)
# Подоконные пояса (закрывают стык панели и рамок окон) — без болтов.
hull.box((-1.615, 1.915, -0.38), (0.13, 0.13, 7.48), 0.035, 2)
hull.box((1.615, 1.915, 2.625), (0.13, 0.13, 1.48), 0.035, 2)
hull.box((1.615, 1.915, -1.99), (0.13, 0.13, 4.22), 0.035, 2)
hull_d.box((-1.672, 1.965, -0.38), (0.028, 0.032, 7.40), 0.008, 2) # Тёмный уплотнитель окна слева.
hull_d.box((1.672, 1.965, 2.625), (0.028, 0.032, 1.40), 0.008, 2)
hull_d.box((1.672, 1.965, -1.99), (0.028, 0.032, 4.12), 0.008, 2)

# --- Стойки кузова вокруг фиксированных интерактивных окон (окна 0/3 сужены под скошенную стойку A) ---
# Задние и средние стойки (позиции совпадают с промежутками между бронеокнами).
for side in (-1.0, 1.0):
    for pz, pw in ((1.50, 0.11), (-1.25, 0.12), (-3.96, 0.18)):
        if side > 0 and pz > 0.5: continue # Спереди справа стойка у двери/окна своя.
        hull.box((side * 1.58, 2.39, pz), (0.13, 0.88, pw), 0.03, 2)
    # Стойки у правой двери: между дверью (0.17…1.83) и окнами.
hull.box((1.58, 2.39, 1.885), (0.13, 0.88, 0.10), 0.03, 2)
hull.box((1.58, 2.39, 0.12), (0.13, 0.88, 0.10), 0.03, 2)
# Наклонные передние стойки A (от капота к крыше, ~30° от вертикали).
hull.box((-1.56, 2.66, 3.00), (0.14, 1.50, 0.17), 0.045, 3, rot=(WS_ROT, 0, 0))
hull.box((1.56, 2.66, 3.00), (0.14, 1.50, 0.17), 0.045, 3, rot=(WS_ROT, 0, 0))
# Верхние боковые балки крыши (над окнами), с лёгким наклоном крыши к корме.
hull.box((-1.57, 3.00, -0.48), (0.16, 0.34, 7.05), 0.055, 3, rot=(-2.6, 0, 0))
hull.box((1.57, 3.00, -0.48), (0.16, 0.34, 7.05), 0.055, 3, rot=(-2.6, 0, 0))

# --- Крыша: тёплый кремово-оливковый верх, плавный скат к корме ---
hull_l.box((0, 3.30, -0.55), (2.94, 0.15, 6.85), 0.085, 3, rot=(-2.6, 0, 0)) # Основная панель крыши.
hull_l.box((0, 3.395, -0.45), (2.50, 0.06, 6.45), 0.05, 3, rot=(-2.6, 0, 0)) # Мягкая выпуклая центральная часть.
# Водостоки/молдинги по краям крыши.
trim.box((-1.43, 3.275, -0.45), (0.045, 0.035, 6.70), 0.012, 2, rot=(-2.6, 0, 0))
trim.box((1.43, 3.275, -0.45), (0.045, 0.035, 6.70), 0.012, 2, rot=(-2.6, 0, 0))
# Козырёк над лобовым стеклом (аккуратный, без массивного короба).
hull.box((0, 3.325, 2.62), (2.86, 0.09, 0.24), 0.04, 2, rot=(-12, 0, 0))

# --- Лобовое стекло (скошено ~30° от вертикали) и рама ---
glass.box((-0.70, WS_CY, WS_CZ), (1.40, 1.32, 0.025), 0.012, 2, rot=(WS_ROT, 0, 0))
glass.box((0.70, WS_CY, WS_CZ), (1.40, 1.32, 0.025), 0.012, 2, rot=(WS_ROT, 0, 0))
hull.box((0, WS_CY, WS_CZ - 0.015), (0.09, 1.44, 0.11), 0.035, 2, rot=(WS_ROT, 0, 0)) # Тонкая центральная перемычка.
# Панель капота/ковша под лобовым стеклом.
hull.box((0, 1.985, 3.36), (2.86, 0.12, 0.32), 0.05, 3) # Ковш/жабо у основания стекла.

# --- Длинный капот (передняя часть от стойки A до носа ~2.3 м = ~25% длины) ---
hull.box((0, 1.90, 4.08), (2.34, 0.14, 1.52), 0.07, 3, rot=(7.0, 0, 0)) # Капот с мягкими фасками.
hull_l.box((0, 1.90, 4.08), (0.030, 0.155, 1.44), 0.01, 2, rot=(7.0, 0, 0)) # Тонкая светлая осевая полоса капота (ретро).
hull.box((-1.43, 1.83, 4.10), (0.52, 0.17, 1.50), 0.075, 3, rot=(7.0, 0, 0)) # Верхний брызговик/крыло слева.
hull.box((1.43, 1.83, 4.10), (0.52, 0.17, 1.50), 0.075, 3, rot=(7.0, 0, 0)) # Верхний брызговик/крыло справа.
hull.box((-1.62, 1.42, 4.10), (0.12, 0.92, 1.44), 0.055, 3) # Переднее левое крыло (боковина).
hull.box((1.62, 1.42, 4.10), (0.12, 0.92, 1.44), 0.055, 3) # Переднее правое крыло.
hull_d.box((-1.675, 0.99, 4.10), (0.035, 0.22, 1.38), 0.015, 2) # Низ переднего крыла слева.
hull_d.box((1.675, 0.99, 4.10), (0.035, 0.22, 1.38), 0.015, 2)
accent.box((-1.688, 1.42, 4.10), (0.026, 0.115, 1.36), 0.01, 2) # Продолжение янтарной полосы на передних крыльях.
accent.box((1.688, 1.42, 4.10), (0.026, 0.115, 1.36), 0.01, 2)

# --- Передняя панель: широкая горизонтальная решётка, 4 круглые фары, аккуратный бампер ---
hull.box((0, 1.46, 4.79), (2.62, 0.68, 0.14), 0.07, 3) # Носовая панель.
# Решётка радиатора: светлая рамка + тёмная вставка + 5 горизонтальных ламелей.
steel.box((0, 1.50, 4.862), (1.28, 0.46, 0.045), 0.022, 2)
hull_d.box((0, 1.50, 4.885), (1.14, 0.33, 0.045), 0.015, 2)
for k in range(5):
    steel.box((0, 1.365 + k * 0.067, 4.905), (1.07, 0.024, 0.028), 0.008, 2)
# 4 круглые фары тёплого света: внешняя и внутренняя пара слева/справа.
for side in (-1.0, 1.0):
    for hx, hr in ((side * 1.245, 0.175), (side * 0.845, 0.145)):
        hull_d.cyl((hx, 1.50, 4.858), hr + 0.042, 0.09, axis="Z", seg=24) # Тёмное гнездо/обод.
        head.cyl((hx, 1.50, 4.905), hr, 0.045, axis="Z", seg=24) # Тёплая линза.
        steel.torus((hx, 1.50, 4.902), hr + 0.012, 0.020, axis="Z", major_seg=24, minor_seg=8) # Тонкое хром-кольцо.
    hazard.cyl((side * 1.30, 1.18, 4.862), 0.062, 0.045, axis="Z", seg=16) # Янтарный поворотник под фарой.
# Аккуратный передний бампер (матовый хром) + тёмная накладка и янтарные отражатели.
steel.box((0, 1.075, 4.88), (3.06, 0.15, 0.20), 0.06, 3)
hull_d.box((0, 1.075, 4.992), (2.10, 0.06, 0.03), 0.015, 2)
hazard.box((-1.18, 1.075, 4.972), (0.22, 0.055, 0.03), 0.012, 2)
hazard.box((1.18, 1.075, 4.972), (0.22, 0.055, 0.03), 0.012, 2)
steel.box((0, 0.965, 4.905), (2.40, 0.07, 0.10), 0.03, 2) # Нижняя хром-кромка бампера.

# --- Корма: плавный скат задней стойки, багажная дверь, стекло, фонари, бампер ---
hull.box((0, 2.55, -4.08), (2.86, 1.24, 0.13), 0.06, 3, rot=(10, 0, 0)) # Верхняя часть багажной двери (наклонена вперёд к крыше).
hull.box((0, 1.47, -4.145), (2.94, 0.96, 0.12), 0.055, 3) # Нижняя часть кормы.
hull_l.box((0, 3.115, -3.87), (2.62, 0.09, 0.46), 0.045, 2, rot=(-2.6, 0, 0)) # Плавный переход крыши к задней стойке.
hull_d.box((0, 2.61, -4.132), (1.76, 0.50, 0.055), 0.025, 2, rot=(10, 0, 0)) # Рамка заднего стекла.
glass.box((0, 2.61, -4.158), (1.62, 0.38, 0.025), 0.012, 2, rot=(10, 0, 0)) # Заднее стекло.
steel.box((0, 1.96, -4.225), (1.94, 0.035, 0.04), 0.012, 2) # Хром-молдинг багажной двери.
trim.box((0, 1.31, -4.212), (1.86, 0.035, 0.035), 0.012, 2)
hull_d.box((0, 1.52, -4.112), (1.10, 0.20, 0.05), 0.02, 2) # Углубление под номер.
trim.box((0, 1.52, -4.142), (0.66, 0.13, 0.02), 0.008, 2) # Светлая табличка-номер.
# Задние фонари: вертикальные красные с янтарным сегментом, по краям кормы.
for side in (-1.0, 1.0):
    tail.box((side * 1.30, 1.52, -4.205), (0.16, 0.44, 0.06), 0.035, 3)
    hazard.box((side * 1.30, 1.80, -4.198), (0.14, 0.11, 0.055), 0.03, 2)
    steel.box((side * 1.30, 1.52, -4.178), (0.20, 0.56, 0.035), 0.02, 2) # Хром-ободок фонаря.
# Аккуратный задний бампер (хром) + тягово-сцепное устройство (минимально).
steel.box((0, 1.075, -4.285), (3.00, 0.15, 0.20), 0.06, 3)
hull_d.box((0, 1.075, -4.392), (1.90, 0.06, 0.03), 0.015, 2)
hazard.box((-1.14, 1.075, -4.376), (0.22, 0.055, 0.03), 0.012, 2)
hazard.box((1.14, 1.075, -4.376), (0.22, 0.055, 0.03), 0.012, 2)
hull_d.box((0, 0.88, -4.30), (0.22, 0.16, 0.18), 0.03, 2) # Кронштейн фаркопа.
steel.cyl((0, 0.88, -4.395), 0.065, 0.12, axis="Z", seg=12) # Шар фаркопа (скрыт в дымке).

# --- Боковые зеркала (аккуратные, классические) ---
for side in (-1.0, 1.0):
    steel.box((side * 1.80, 2.19, 3.02), (0.34, 0.045, 0.05), 0.015, 2) # Тонкий кронштейн.
    hull_d.box((side * 2.04, 2.21, 3.02), (0.17, 0.23, 0.13), 0.055, 3) # Компактный корпус зеркала.
    steel.box((side * 2.04, 2.21, 2.948), (0.135, 0.185, 0.02), 0.01, 2) # Рамка зеркала.
    glass.box((side * 2.04, 2.21, 2.936), (0.115, 0.16, 0.015), 0.008, 2) # Зеркальное стекло.

# --- Выпуклая крыша: багажник-корзина и пара плоских ящиков (минимализм, ретро-экспедиция) ---
RACK_Y = 3.62; RACK_TOP = 3.84; RACK_Z0 = -3.28; RACK_Z1 = 0.18; RACK_HALF_X = 0.90
for sx in (-RACK_HALF_X, RACK_HALF_X):
    steel.box((sx, RACK_Y, (RACK_Z0 + RACK_Z1) * 0.5), (0.045, 0.045, RACK_Z1 - RACK_Z0), 0.015, 2) # Нижняя продольная дуга.
    steel.box((sx, RACK_TOP, (RACK_Z0 + RACK_Z1) * 0.5), (0.045, 0.045, RACK_Z1 - RACK_Z0), 0.015, 2) # Верхние перила.
    for pz in (RACK_Z0, -1.05, RACK_Z1):
        steel.box((sx, (RACK_Y + RACK_TOP) * 0.5, pz), (0.04, RACK_TOP - RACK_Y, 0.04), 0.012, 2) # Стойки.
        chassis.box((sx * 0.93, 3.43, pz), (0.06, 0.44, 0.06), 0.015, 2) # Опоры к крыше (скрыты за перилами).
for pz in (RACK_Z0, RACK_Z1):
    steel.box((0, RACK_Y, pz), (RACK_HALF_X * 2.0, 0.045, 0.045), 0.015, 2) # Торцевые дуги.
    steel.box((0, RACK_TOP, pz), (RACK_HALF_X * 2.0, 0.045, 0.045), 0.015, 2)
for k in range(7):
    chassis.box((0, RACK_Y + 0.012, RACK_Z0 + 0.28 + k * 0.50), (RACK_HALF_X * 1.86, 0.022, 0.055), 0.008, 2) # Ламели пола корзины.
# Два плоских ящика на корзине (тёплый кремово-оливковый + тёмные ремни и янтарные замки).
hull_l.box((-0.40, 3.715, -2.42), (0.78, 0.17, 1.10), 0.045, 3)
hull_l.box((0.42, 3.71, -0.92), (0.74, 0.16, 0.94), 0.04, 3)
for cz, half in ((-2.42, 0.55), (-0.92, 0.47)):
    for dz in (-0.30, 0.30):
        hull_d.box((0.01, 3.807, cz + dz), (0.80 if cz < -1.5 else 0.76, 0.025, 0.07), 0.01, 2) # Тёмный ремень сверху.
    hull_d.box((0.01, 3.725, cz), (0.82 if cz < -1.5 else 0.78, 0.035, 0.06), 0.012, 2) # Ремень поперёк крышки.
    accent.box((0.42 if cz > -1.5 else -0.40, 3.73, cz + half * 0.72), (0.10, 0.055, 0.035), 0.012, 2) # Янтарный замок.
# Антенна на задней стойке (высота ~4.18).
steel.cyl((-1.12, 3.68, -3.52), 0.016, 0.98, axis="Y", seg=10)
tail.sphere((-1.12, 4.19, -3.52), 0.032)
hull_d.cyl((-1.12, 3.22, -3.52), 0.06, 0.08, axis="Y", seg=12)

# --- Колёсные арки: заниженные округлые накладки-полутороиды, плотно охватывающие шины (без болтов) ---
for side, wz, tag in ((-1.0, AXLE_F, "FL"), (1.0, AXLE_F, "FR"), (-1.0, AXLE_R, "RL"), (1.0, AXLE_R, "RR")):
    cx = side * 2.14
    hull.torus((cx, ARCH_CY, wz), 0.88, 0.060, axis="X", major_seg=26, minor_seg=8, scale=(7.5, 1.0, 1.0), arc_start=-100, arc_end=100) # Широкая, но тонкая округлая арка в цвет кузова (плотно по шине).
    trim.torus((side * 2.585, ARCH_CY, wz), 0.88, 0.018, axis="X", major_seg=26, minor_seg=6, scale=(1.0, 1.0, 1.0), arc_start=-40, arc_end=40) # Тонкий светлый кант по внешней кромке (только верх).
    chassis.torus((side * 1.77, ARCH_CY, wz), 0.815, 0.070, axis="X", major_seg=24, minor_seg=6, scale=(2.1, 1.0, 1.0), arc_start=-95, arc_end=95) # Тёмная внутренняя ниша колеса.

for mb in (hull, hull_d, hull_l, steel, trim, chassis, accent, hazard, glass, head, tail):
    mb.finish()

# ================= 4 КОЛЕСА: ШИРОКИЕ ОКРУГЛЫЕ ВНЕДОРОЖНЫЕ ШИНЫ (без «шестерёнок») =================
wheel_defs = [("Wheel_FL", -1.0, AXLE_F), ("Wheel_FR", 1.0, AXLE_F), ("Wheel_RL", -1.0, AXLE_R), ("Wheel_RR", 1.0, AXLE_R)]
for wname, side, wz in wheel_defs:
    wroot = new_empty(wname, (side * WHEEL_X, 0.72, wz), root)
    wr = MB(wname + "_Tire", "RoverRubber", wroot)
    wd = MB(wname + "_Tread", "RoverChassisDark", wroot)
    wm = MB(wname + "_Rim", "RoverSteel", wroot)
    wy = MB(wname + "_Hub", "RoverHazard", wroot)
    wc = MB(wname + "_Accent", "RoverAccent", wroot)
    # Массивная округлая покрышка: основной тор + широкие боковины-плечи + заполнение (без дыр).
    wr.torus((0, 0, 0), 0.57, 0.22, axis="X", major_seg=32, minor_seg=14) # Внешний радиус ~0.79.
    for sx in (-0.175, 0.175):
        wr.torus((sx, 0, 0), 0.60, 0.10, axis="X", major_seg=32, minor_seg=10) # Широкие скруглённые плечи (ширина ~0.56).
    wr.cyl((0, 0, 0), 0.68, 0.36, axis="X", seg=24) # Плотное тело покрышки.
    # Неглубокий аккуратный протектор: 28 мягких скруглённых ламелей, почти заподлицо с покрышкой (выступ ~2–4 мм, без «зубьев»).
    for k in range(28):
        a = k * math.pi * 2.0 / 28.0
        xoff = -0.045 if k % 2 == 0 else 0.045
        lp = (xoff, math.cos(a) * 0.752, math.sin(a) * 0.752)
        wd.box(lp, (0.095, 0.036, 0.150), 0.018, 3, rot=(math.degrees(a), 0, 0))
    # Глубокий стальной диск ретро-внедорожника: обод, тарелка, ступица и тонкое янтарное кольцо.
    wm.cyl((0, 0, 0), 0.405, 0.32, axis="X", seg=24)
    for sx in (-0.185, 0.185):
        wm.cyl((sx, 0, 0), 0.385, 0.065, axis="X", seg=24)
        wm.torus((sx + (0.030 if sx > 0 else -0.030), 0, 0), 0.335, 0.028, axis="X", major_seg=24, minor_seg=6)
    wy.cyl((0, 0, 0), 0.155, 0.46, axis="X", seg=20) # Ступица/центральный колпак.
    for sx in (-0.245, 0.245):
        wc.torus((sx, 0, 0), 0.345, 0.020, axis="X", major_seg=28, minor_seg=6) # Тонкое янтарное кольцо диска.
    for mb in (wr, wd, wm, wy, wc): mb.finish()

# ================= ЕДИНСТВЕННАЯ БОКОВАЯ ДВЕРЬ (pivot в центре проёма, локальные координаты как прежде) =================
door = new_empty("SideDoor", (1.595, 2.03, 1.0), root)
dh = MB("SideDoor_Armor", "RoverArmor", door)
dd = MB("SideDoor_Dark", "RoverArmorDark", door)
dl = MB("SideDoor_Light", "RoverArmorLight", door)
dg = MB("SideDoor_Glass", "RoverGlass", door)
da = MB("SideDoor_Accent", "RoverAccent", door)
ds = MB("SideDoor_Steel", "RoverSteel", door)
# Чистая нижняя панель двери с мягкими фасками, верхняя рама и окно.
dh.box((0.020, -0.73, 0), (0.075, 0.60, 1.62), 0.04, 3) # Нижняя панель (world y 1.00…1.60).
dh.box((0.020, 0.93, 0), (0.075, 0.24, 1.62), 0.04, 3) # Верхняя панель под крышей.
dh.box((0.020, 0.14, -0.79), (0.075, 1.18, 0.08), 0.03, 2) # Задняя стойка двери.
dh.box((0.020, 0.14, 0.79), (0.075, 1.18, 0.08), 0.03, 2) # Передняя стойка двери.
dd.box((0.060, -0.40, 0), (0.028, 0.06, 1.52), 0.012, 2) # Тёмный молдинг под окном.
dd.box((0.060, 0.66, 0), (0.028, 0.06, 1.52), 0.012, 2) # Тёмный молдинг над окном.
dg.box((0.026, 0.13, 0), (0.028, 0.88, 1.42), 0.012, 2) # Стекло двери.
dl.box((0.062, -0.55, 0), (0.018, 0.026, 1.48), 0.008, 2) # Тонкий светлый кант над полосой.
da.box((0.062, -0.64, 0), (0.026, 0.115, 1.56), 0.01, 2) # Янтарная полоса вдоль двери.
ds.box((0.075, -0.27, 0.52), (0.045, 0.045, 0.26), 0.02, 3) # Аккуратная хром-ручка двери.
dd.box((0.067, -0.30, 0.36), (0.03, 0.05, 0.16), 0.012, 2) # Тёмное основание ручки.
for mb in (dh, dd, dl, dg, da, ds): mb.finish()

# ================= 6 БОКОВЫХ БРОНЕШТОРОК (ширины соответствуют окнам, без болтов-точек) =================
shutter_defs = [("Shutter_0", -1.0, 1.30), ("Shutter_1", -1.0, 2.65), ("Shutter_2", -1.0, 2.60), ("Shutter_3", 1.0, 0.86), ("Shutter_4", 1.0, 1.28), ("Shutter_5", 1.0, 2.60)]
win_z = [2.20, 0.125, -2.60, 2.38, -0.56, -2.60]
for i, (sname, side, width) in enumerate(shutter_defs):
    sroot = new_empty(sname, (side * 1.61 + side * 0.062, 2.37, win_z[i]), root)
    sd = MB(sname + "_Armor", "RoverArmorDark", sroot)
    sl = MB(sname + "_Light", "RoverArmorLight", sroot)
    sy = MB(sname + "_Hazard", "RoverHazard", sroot)
    sb = MB(sname + "_Trim", "RoverSteel", sroot)
    sd.box((0, 0, 0), (0.05, 0.86, width + 0.02), 0.025, 3) # Чистая плита шторки.
    sd.box((side * 0.032, 0.25, 0), (0.022, 0.05, width * 0.88), 0.01, 2) # Верхнее ребро.
    sd.box((side * 0.032, -0.25, 0), (0.022, 0.05, width * 0.88), 0.01, 2) # Нижнее ребро.
    sl.box((side * 0.038, 0.12, 0), (0.022, 0.035, width * 0.76), 0.01, 2) # Светлая горизонтальная накладка.
    sy.box((side * 0.040, 0.0, -width * 0.36), (0.020, 0.66, 0.055), 0.01, 2) # Янтарный маркер-полоса.
    sb.box((side * 0.042, -0.29, -width * 0.14), (0.026, 0.035, width * 0.30), 0.012, 2) # Хром-скоба-ручка.
    for mb in (sd, sl, sy, sb): mb.finish()

# ================= 3 СЕКЦИИ ТЕЛЕСКОПИЧЕСКОЙ ЛЕСТНИЦЫ (без изменений геометрии/коллайдеров) =================
step_defs = [("Step1", 1.71 + 0.34, 0.68 - 0.0225, 1.26), ("Step2", 1.71 + 0.68, 0.41 - 0.0225, 1.22), ("Step3", 1.71 + 1.02, 0.14 - 0.0225, 1.18)]
for sname, sx, sy0, wz in step_defs:
    stroot = new_empty(sname, (sx, sy0, 1.0), root)
    sa = MB(sname + "_Plate", "RoverSteel", stroot)
    sg = MB(sname + "_Grip", "RoverRubber", stroot)
    sh = MB(sname + "_Nose", "RoverHazard", stroot)
    sd = MB(sname + "_Frame", "RoverChassisDark", stroot)
    sa.box((0, 0, 0), (0.32, 0.045, wz), 0.012, 2)
    for i in (-2, -1, 0, 1, 2):
        sg.box((i * 0.058, 0.029, 0), (0.028, 0.012, wz * 0.84), 0.004, 2)
    sh.box((0.135, 0.030, 0), (0.05, 0.016, wz), 0.005, 2)
    for sz in (-wz * 0.5 + 0.016, wz * 0.5 - 0.016):
        sd.box((0, 0.0, sz), (0.32, 0.062, 0.032), 0.01, 2)
    for i in (-1, 0, 1):
        sd.box((i * 0.10, -0.032, 0), (0.022, 0.022, wz * 0.90), 0.006, 2)
    for mb in (sa, sg, sh, sd): mb.finish()

# ================= ЭЛЕМЕНТЫ ОТКРЫТОЙ ПОДВЕСКИ (статические копии для FBX; в рантайме отключаются) =================
for tag, side, wz in (("FL", -1.0, AXLE_F), ("FR", 1.0, AXLE_F), ("RL", -1.0, AXLE_R), ("RR", 1.0, AXLE_R)):
    sroot = new_empty("Suspension_" + tag, (0, 0, 0), root)
    sa = MB("Suspension_" + tag + "_Arms", "RoverArmorDark", sroot)
    sy = MB("Suspension_" + tag + "_Shock", "RoverHazard", sroot)
    ss = MB("Suspension_" + tag + "_Steel", "RoverSteel", sroot)
    trail = -1.0 if wz > 0 else 1.0
    hub = (side * WHEEL_X, 0.78, wz)
    arm_pivot = (side * 1.65, 0.88, wz + trail * 0.74)
    lower_pivot = (side * 1.67, 0.60, wz + trail * 0.84)
    upper_shock = (side * 1.65, 1.60, wz + trail * 0.86)
    lower_shock = (side * 1.90, 0.74, wz + trail * 0.55)
    def seg_c(a, b): return ((a[0] + b[0]) * 0.5, (a[1] + b[1]) * 0.5, (a[2] + b[2]) * 0.5)
    def seg_len(a, b): return math.sqrt(sum((a[i] - b[i]) ** 2 for i in range(3)))
    sa.box(seg_c(arm_pivot, hub), (0.11, 0.10, seg_len(arm_pivot, hub)), 0.02, 2)
    sa.box(seg_c(lower_pivot, (hub[0], hub[1] - 0.18, hub[2])), (0.075, 0.08, seg_len(lower_pivot, (hub[0], hub[1] - 0.18, hub[2]))), 0.018, 2)
    mid = tuple(upper_shock[i] * 0.44 + lower_shock[i] * 0.56 for i in range(3))
    sy.cyl(seg_c(upper_shock, mid), 0.058, seg_len(upper_shock, mid), axis="Y", seg=12)
    ss.cyl(seg_c(mid, lower_shock), 0.028, seg_len(mid, lower_shock), axis="Y", seg=10)
    for k in range(3):
        pos = tuple(upper_shock[i] * (1.0 - (0.18 + k * 0.30) * 0.56) + mid[i] * ((0.18 + k * 0.30) * 0.56) for i in range(3))
        sy.torus(pos, 0.075, 0.022, axis="Y", major_seg=18, minor_seg=6)
    for mb in (sa, sy, ss): mb.finish()

# ---------- Сохранение и экспорт FBX ----------
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.dirname(__file__), "LunarRover_Exterior.blend"))
bpy.ops.object.select_all(action="SELECT")
bpy.ops.export_scene.fbx(
    filepath=OUT,
    use_selection=False,
    object_types={"MESH", "EMPTY"},
    apply_unit_scale=True,
    apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=False,
    use_mesh_modifiers=True,
    mesh_smooth_type="FACE",
    add_leaf_bones=False,
    path_mode="AUTO",
    embed_textures=False,
)
print("LUNAR_ROVER_FBX_OK", OUT)
