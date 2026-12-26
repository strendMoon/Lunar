# -*- coding: utf-8 -*-
# Генератор стилизованной ретро-индустриальной кабины Lunar Board (v0.43):
# массивная угловатая торпеда 80-х, наклонённые приборная и центральная консоли,
# защитный козырёк, крупные вентиляционные решётки, пузатый ЭЛТ-корпус радара/НВ,
# ретро-руль с массивной колонкой и выразительные рамки кнопок/тумблеров.
# Запуск: /Applications/Blender.app/Contents/MacOS/Blender --background --python Tools/Blender/generate_lunar_cockpit.py
# Все узлы FBX размещены в локальном нуле: рантайм-биндер LunarCockpitBinder прикрепляет их к существующим
# DashboardPanel / CenterConsolePanel / SteeringWheel / Visual, сохраняя все интерактивные элементы и коллайдеры.
import bpy, bmesh, math, os
from mathutils import Vector, Matrix, Euler

OUT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Models", "Vehicle", "LunarRover_Cockpit.fbx"))
os.makedirs(os.path.dirname(OUT), exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.scale_length = 1.0

# U(x,y,z) -> Blender (-x, y, z): после экспорта/импорта в Unity получаем Unity-оси (X вправо, Y вверх, Z вперёд).
def B(p): return Vector((-float(p[0]), float(p[1]), float(p[2])))
C = Matrix(((-1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0)))
CINV = C.inverted()

# ---------- Материалы: контрастный ретро-индустриальный набор ----------
def make_mat(name, color, metallic=0.0, roughness=0.6, emission=None):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        if emission is not None:
            for nm in ("Emission Color", "Emission"):
                if nm in bsdf.inputs:
                    try: bsdf.inputs[nm].default_value = (emission[0], emission[1], emission[2], 1.0)
                    except Exception: pass
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = 1.0
    m.diffuse_color = (color[0], color[1], color[2], 1.0)
    return m

MAT = {
    "CockpitMetalDark": make_mat("CockpitMetalDark", (0.050, 0.060, 0.065), 0.38, 0.56), # Матовый тёмно-серый металл торпедо/корпусов.
    "CockpitMetalMid": make_mat("CockpitMetalMid", (0.115, 0.130, 0.130), 0.34, 0.58), # Промежуточный серо-зелёный металл/накладки.
    "CockpitPlasticBeige": make_mat("CockpitPlasticBeige", (0.43, 0.40, 0.29), 0.06, 0.70), # Потёртый бежево-оливковый пластик 80-х.
    "CockpitPlasticOlive": make_mat("CockpitPlasticOlive", (0.25, 0.28, 0.20), 0.05, 0.74), # Тёмный оливковый пластик.
    "CockpitSteel": make_mat("CockpitSteel", (0.46, 0.47, 0.43), 0.82, 0.38), # Матовая сталь рамок/решёток.
    "CockpitRubber": make_mat("CockpitRubber", (0.022, 0.025, 0.027), 0.0, 0.92), # Резина руля/тёмные ниши.
    "CockpitAmberGlow": make_mat("CockpitAmberGlow", (1.0, 0.62, 0.22), 0.0, 0.30, emission=(1.9, 0.95, 0.28)), # Яркая тёплая ламповая подсветка шкал.
    "CockpitAmberDim": make_mat("CockpitAmberDim", (0.85, 0.42, 0.12), 0.05, 0.42, emission=(0.75, 0.32, 0.07)), # Мягкая янтарная подсветка кромок/вентелей.
}

# ---------- Построители геометрии ----------
class MB:
    def __init__(self, name, mat_name, parent):
        self.name = name; self.mat = mat_name; self.parent = parent; self.verts = []; self.faces = []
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
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
        RU = Euler((math.radians(rot[0]), math.radians(rot[1]), math.radians(rot[2])), "XYZ").to_matrix()
        RB = C @ RU @ CINV; cB = B(c)
        vv = [RB @ v.co + cB for v in tb.verts]
        ff = [tuple(idx[v] for v in f.verts) for f in tb.faces]
        tb.free(); self._append(vv, ff)
    def cyl(self, c, radius, length, axis="Y", seg=16, cap=True, radius2=None):
        tb = bmesh.new(); r2 = radius if radius2 is None else radius2
        bmesh.ops.create_cone(tb, cap_ends=bool(cap), cap_tris=False, segments=int(seg), radius1=float(radius), radius2=float(r2), depth=float(length))
        tb.verts.ensure_lookup_table(); tb.verts.index_update(); idx = {v: i for i, v in enumerate(tb.verts)}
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
    def torus(self, c, major_r, minor_r, axis="Z", major_seg=28, minor_seg=8, scale=(1.0, 1.0, 1.0)):
        verts = []; faces = []
        for i in range(major_seg):
            a = 2.0 * math.pi * i / major_seg
            for j in range(minor_seg):
                b = 2.0 * math.pi * j / minor_seg
                rad = major_r + minor_r * math.cos(b)
                if axis == "X": p = (minor_r * math.sin(b) * scale[0], rad * math.cos(a) * scale[1], rad * math.sin(a) * scale[2])
                elif axis == "Y": p = (rad * math.cos(a) * scale[0], minor_r * math.sin(b) * scale[1], rad * math.sin(a) * scale[2])
                else: p = (rad * math.cos(a) * scale[0], rad * math.sin(a) * scale[1], minor_r * math.sin(b) * scale[2])
                verts.append((p[0] + c[0], p[1] + c[1], p[2] + c[2]))
        for i in range(major_seg):
            ni = (i + 1) % major_seg
            for j in range(minor_seg):
                a0 = i * minor_seg + j; a1 = i * minor_seg + (j + 1) % minor_seg
                b0 = ni * minor_seg + j; b1 = ni * minor_seg + (j + 1) % minor_seg
                faces.append((a0, b0, b1, a1))
        self._append([B(v) for v in verts], faces)
    def finish(self):
        if not self.verts: return None
        me = bpy.data.meshes.new(self.name + "_mesh"); me.from_pydata(self.verts, [], self.faces)
        me.update(); me.materials.append(MAT[self.mat])
        ob = bpy.data.objects.new(self.name, me); scene.collection.objects.link(ob)
        if self.parent is not None: ob.parent = self.parent
        return ob

def new_empty(name, parent=None):
    ob = bpy.data.objects.new(name, None); ob.empty_display_size = 0.2
    scene.collection.objects.link(ob)
    if parent is not None: ob.parent = parent
    return ob

def frame_ring(mb, cx, cy, cz, inner_w, inner_h, bar, depth, bevel=0.015, rot_z=0.0):
    """Прямоугольная 3D-рамка вокруг отверстия (в плоскости XY, толщина по Z)."""
    ow = inner_w + bar * 2.0; oh = inner_h + bar * 2.0
    mb.box((cx, cy + inner_h * 0.5 + bar * 0.5, cz), (ow, bar, depth), bevel, 2, rot=(0, 0, rot_z))
    mb.box((cx, cy - inner_h * 0.5 - bar * 0.5, cz), (ow, bar, depth), bevel, 2, rot=(0, 0, rot_z))
    mb.box((cx - inner_w * 0.5 - bar * 0.5, cy, cz), (bar, inner_h, depth), bevel, 2, rot=(0, 0, rot_z))
    mb.box((cx + inner_w * 0.5 + bar * 0.5, cy, cz), (bar, inner_h, depth), bevel, 2, rot=(0, 0, rot_z))

# ---------- Корень и 5 узлов-контрактов с LunarCockpitBinder ----------
root = new_empty("LunarRover_Cockpit", None)
dash_body = new_empty("DashBody", root)            # Координаты Visual (локальные оси броневика).
dash_frame = new_empty("DashPanelFrame", root)      # Координаты DashboardPanel (наклон 50°).
console_frame = new_empty("ConsoleFrame", root)     # Координаты CenterConsolePanel (наклон 50°).
crt_housing = new_empty("CrtHousing", root)         # Координаты DashboardPanel (корпус ЭЛТ вокруг RadarMonitor).
steering = new_empty("SteeringWheel", root)         # Координаты пивота SteeringWheel (плоскость XY, ось Z).

# ================= 1. DASH BODY: торпеда, козырёк, вентиляция, колонка (VISUAL LOCAL) =================
d_metal = MB("DashBody_Metal", "CockpitMetalDark", dash_body)
d_mid = MB("DashBody_MetalMid", "CockpitMetalMid", dash_body)
d_beige = MB("DashBody_PlasticBeige", "CockpitPlasticBeige", dash_body)
d_olive = MB("DashBody_PlasticOlive", "CockpitPlasticOlive", dash_body)
d_steel = MB("DashBody_Steel", "CockpitSteel", dash_body)
d_rubber = MB("DashBody_Rubber", "CockpitRubber", dash_body)
d_glow = MB("DashBody_AmberGlow", "CockpitAmberGlow", dash_body)
d_dim = MB("DashBody_AmberDim", "CockpitAmberDim", dash_body)

# Массивная нижняя торпеда (тёмно-серый матовый металл) и мягкая верхняя накладка 80-х (потёртый бежево-оливковый пластик).
d_metal.box((0.00, 1.985, 2.985), (2.92, 0.38, 0.64), 0.095, 3)
d_beige.box((0.00, 2.172, 3.095), (2.88, 0.088, 0.62), 0.048, 3)
d_mid.box((0.00, 2.142, 2.790), (2.86, 0.036, 0.045), 0.016, 2) # Тёмный кант передней кромки торпедо.
d_dim.box((0.00, 2.124, 2.778), (2.26, 0.010, 0.018), 0.005, 2) # Тёплая янтарная подсветка под кромкой торпедо.
# Крупные боковые подиумы-панели под вентиляционные решётки.
for side in (-1.0, 1.0):
    vx = side * 1.24
    d_beige.box((vx, 2.02, 2.662), (0.40, 0.27, 0.045), 0.032, 3) # Пластиковая накладка.
    d_metal.box((vx, 2.02, 2.631), (0.325, 0.225, 0.035), 0.026, 3) # Внешняя рамка вентиляции.
    d_rubber.box((vx, 2.02, 2.610), (0.265, 0.165, 0.024), 0.014, 2) # Тёмная ниша воздуховода.
    for k in range(4):
        d_steel.box((vx, 2.02 - 0.054 + k * 0.036, 2.594), (0.252, 0.018, 0.030), 0.008, 2) # Горизонтальные ламели.
    d_dim.box((vx, 1.944, 2.606), (0.220, 0.010, 0.012), 0.004, 2) # Тёплый отблеск лампы в глубине решётки.
# Верхняя крупная решётка обдува лобового стекла (на накладке торпедо).
d_rubber.box((0.00, 2.222, 3.170), (0.88, 0.018, 0.16), 0.012, 2)
for k in (-1, 0, 1):
    d_steel.box((0.00, 2.233, 3.170 + k * 0.052), (0.86, 0.012, 0.022), 0.006, 2)
d_dim.box((0.00, 2.226, 3.085), (0.80, 0.008, 0.010), 0.003, 2)
# Центральная нижняя консоль-тумба под панелью кнопок (стилизованный трансмиссионный туннель 80-х).
d_metal.box((0.45, 1.640, 3.010), (0.76, 0.70, 0.44), 0.075, 3)
d_beige.box((0.45, 1.635, 2.784), (0.62, 0.56, 0.045), 0.042, 3)
d_rubber.box((0.45, 1.755, 2.756), (0.46, 0.075, 0.026), 0.014, 2) # Верхняя ниша-полка.
d_olive.box((0.45, 1.600, 2.764), (0.46, 0.150, 0.030), 0.020, 2) # Потёртая оливковая дверца ниши.
d_steel.box((0.45, 1.600, 2.746), (0.12, 0.030, 0.025), 0.010, 2) # Хром-ручка ниши.
d_dim.box((0.45, 1.386, 2.756), (0.42, 0.012, 0.018), 0.005, 2) # Янтарная подсветка нижней кромки консоли.
# Толстая рулевая колонка (наклон 20° как у руля) и кожух-колонка с поворотниками.
d_metal.box((-0.68, 1.900, 3.080), (0.185, 0.185, 0.86), 0.052, 3, rot=(20, 0, 0))
d_beige.box((-0.68, 2.032, 2.732), (0.250, 0.220, 0.140), 0.050, 3, rot=(20, 0, 0))
d_steel.box((-0.865, 2.045, 2.700), (0.200, 0.032, 0.032), 0.012, 2, rot=(0, 0, -10))
d_rubber.box((-0.985, 2.050, 2.712), (0.070, 0.050, 0.050), 0.020, 2)
d_steel.box((-0.495, 2.045, 2.700), (0.170, 0.032, 0.032), 0.012, 2, rot=(0, 0, 10))
d_rubber.box((-0.390, 2.050, 2.712), (0.060, 0.046, 0.046), 0.018, 2)
# Боковые торцевые накладки торпедо у дверей.
for side in (-1.0, 1.0):
    d_mid.box((side * 1.38, 1.93, 2.70), (0.14, 0.22, 0.12), 0.04, 3)

# ================= 2. DASH PANEL FRAME: ниша приборов, козырёк, рамки тумблеров и янтарные шкалы (DASHBOARD LOCAL) =================
# 2а. Опорная плита и объёмная бежево-оливковая рамка вокруг существующих приборов (отверстие 0.935×0.215 не перекрывает их).
p_metal = MB("DashFrame_Metal", "CockpitMetalDark", dash_frame)
p_mid = MB("DashFrame_MetalMid", "CockpitMetalMid", dash_frame)
p_beige = MB("DashFrame_PlasticBeige", "CockpitPlasticBeige", dash_frame)
p_olive = MB("DashFrame_PlasticOlive", "CockpitPlasticOlive", dash_frame)
p_steel = MB("DashFrame_Steel", "CockpitSteel", dash_frame)
p_glow = MB("DashFrame_AmberGlow", "CockpitAmberGlow", dash_frame)
p_dim = MB("DashFrame_AmberDim", "CockpitAmberDim", dash_frame)

p_metal.box((0.00, 0.00, 0.060), (1.10, 0.31, 0.060), 0.030, 3) # Задняя опорная плита.
frame_ring(p_beige, 0.00, 0.00, 0.012, 0.935, 0.215, 0.058, 0.075, 0.022) # Массивная пластиковая рамка-ниша.
# Боковые щёки и верхний защитный козырёк от бликов (угловатый ретро-козырёк над всей нишей приборов/монитором).
p_mid.box((-0.555, 0.23, -0.015), (0.050, 0.46, 0.24), 0.028, 3)
p_mid.box((0.555, 0.23, -0.015), (0.050, 0.46, 0.24), 0.028, 3)
p_beige.box((0.00, 0.430, -0.030), (1.18, 0.050, 0.29), 0.038, 3) # Козырёк-крыша.
p_metal.box((0.00, 0.400, -0.145), (1.12, 0.018, 0.055), 0.012, 2) # Тёмная кромка козырька.
p_dim.box((0.00, 0.394, -0.160), (0.88, 0.010, 0.014), 0.004, 2) # Тёплая ламповая подсветка из-под козырька.
# 2б. Выразительные 3D-рамки вокруг тумблеров фар (x=.205) и салона (x=.375).
for tx in (0.205, 0.375):
    p_metal.box((tx, 0.00, 0.020), (0.150, 0.165, 0.030), 0.018, 2) # Тёмный подиум-гнездо.
    frame_ring(p_steel, tx, 0.00, -0.002, 0.104, 0.124, 0.018, 0.036, 0.010) # Стальная окантовка с запасом под рычажок.
# 2в. Тёплые янтарные акценты на шкалах: обод детектора Гейгера и контур шкалы заряда.
p_steel.torus((-0.210, 0.00, 0.004), 0.088, 0.010, axis="Z", major_seg=28, minor_seg=8) # Внешний стальной безель Гейгера.
p_glow.torus((-0.210, 0.00, -0.004), 0.078, 0.0045, axis="Z", major_seg=28, minor_seg=6) # Янтарное светящееся кольцо шкалы.
p_dim.torus((-0.210, 0.00, 0.001), 0.073, 0.003, axis="Z", major_seg=26, minor_seg=6)
# Аккуратный янтарный контур вокруг прямоугольной шкалы заряда (x -0.145…0.105, y ±0.0375).
p_dim.box((-0.020, 0.052, 0.002), (0.286, 0.008, 0.012), 0.004, 2)
p_dim.box((-0.020, -0.052, 0.002), (0.286, 0.008, 0.012), 0.004, 2)
p_dim.box((-0.164, 0.000, 0.002), (0.008, 0.108, 0.012), 0.004, 2)
p_dim.box((0.124, 0.000, 0.002), (0.008, 0.108, 0.012), 0.004, 2)

# ================= 3. CONSOLE FRAME: объёмная панель кнопок, 5 pods с рамками, янтарная подсветка (CONSOLE LOCAL) =================
c_metal = MB("ConsoleFrame_Metal", "CockpitMetalDark", console_frame)
c_beige = MB("ConsoleFrame_PlasticBeige", "CockpitPlasticBeige", console_frame)
c_olive = MB("ConsoleFrame_PlasticOlive", "CockpitPlasticOlive", console_frame)
c_steel = MB("ConsoleFrame_Steel", "CockpitSteel", console_frame)
c_dim = MB("ConsoleFrame_AmberDim", "CockpitAmberDim", console_frame)
c_rubber = MB("ConsoleFrame_Rubber", "CockpitRubber", console_frame)

c_metal.box((0.00, 0.00, 0.060), (0.92, 0.31, 0.055), 0.030, 3) # Задняя плита.
frame_ring(c_beige, 0.00, 0.00, 0.012, 0.808, 0.209, 0.058, 0.075, 0.022) # Объёмная пластиковая рамка консоли.
# Пять выразительных 3D-гнёзд с рамками под механические кнопки (x -0.30…0.30, y 0.025).
for bx in (-0.30, -0.15, 0.00, 0.15, 0.30):
    c_olive.box((bx, 0.025, 0.023), (0.132, 0.118, 0.028), 0.018, 2) # Оливковая пластиковая подложка-подиум.
    frame_ring(c_steel, bx, 0.025, 0.000, 0.100, 0.100, 0.016, 0.034, 0.010) # Выразительная стальная рамка вокруг кнопки.
    c_dim.box((bx, 0.100, 0.004), (0.088, 0.008, 0.010), 0.003, 2) # Маленькая янтарная полоска подсветки над гнездом.
# Тёплая янтарная линия под рядом кнопок и декоративные тёмные прорези по краям консоли.
c_dim.box((0.00, -0.090, 0.002), (0.680, 0.010, 0.014), 0.004, 2)
c_rubber.box((-0.385, 0.020, 0.010), (0.022, 0.170, 0.018), 0.006, 2)
c_rubber.box((0.385, 0.020, 0.010), (0.022, 0.170, 0.018), 0.006, 2)

# ================= 4. CRT HOUSING: пузатый ретро-корпус ЭЛТ радара/НВ вокруг существующего экрана (DASHBOARD LOCAL) =================
# Экран существующего RadarMonitor в этих координатах: центр (0.025, 0.194, -0.1275), 0.253×0.19 м.
r_beige = MB("CrtHousing_PlasticBeige", "CockpitPlasticBeige", crt_housing)
r_metal = MB("CrtHousing_Metal", "CockpitMetalDark", crt_housing)
r_mid = MB("CrtHousing_MetalMid", "CockpitMetalMid", crt_housing)
r_steel = MB("CrtHousing_Steel", "CockpitSteel", crt_housing)
r_rubber = MB("CrtHousing_Rubber", "CockpitRubber", crt_housing)
r_dim = MB("CrtHousing_AmberDim", "CockpitAmberDim", crt_housing)

# Передняя объёмная пластиковая маска (рамка вокруг экрана, отверстие 0.280×0.220 больше экрана 0.253×0.190).
r_beige.box((0.025, 0.194, -0.074), (0.435, 0.335, 0.085), 0.048, 3) # Основной передний кожух-корпус.
frame_ring(r_metal, 0.025, 0.194, -0.112, 0.280, 0.220, 0.036, 0.028, 0.014) # Тёмный безель-рамка (статус-лейбл и кнопка остаются перед ним).
# Тонкая стальная окантовка лицевой рамки и тёплая янтарная линия снизу.
frame_ring(r_steel, 0.025, 0.194, -0.1235, 0.300, 0.240, 0.008, 0.010, 0.004)
r_dim.box((0.025, 0.050, -0.126), (0.230, 0.008, 0.010), 0.003, 2)
# Пузатая задняя часть ЭЛТ (ступенчатые скруглённые короба) и горловина.
r_beige.box((0.025, 0.194, 0.010), (0.400, 0.300, 0.180), 0.070, 3)
r_mid.box((0.025, 0.194, 0.105), (0.320, 0.240, 0.140), 0.062, 3)
r_metal.box((0.025, 0.194, 0.188), (0.230, 0.170, 0.115), 0.050, 3)
r_rubber.cyl((0.025, 0.194, 0.270), 0.070, 0.090, axis="Z", seg=18)
# Вентиляционные прорези на боку ЭЛТ-кожуха (для ретро-индустриального силуэта).
for k in range(4):
    r_rubber.box((0.225, 0.238 - k * 0.026, 0.060), (0.020, 0.010, 0.085), 0.004, 2)
# Козырёк-визор над экраном (выше статус-лейбла, не закрывает его).
r_metal.box((0.025, 0.370, -0.142), (0.390, 0.020, 0.135), 0.014, 2, rot=(8, 0, 0))
r_beige.box((0.025, 0.386, -0.108), (0.420, 0.028, 0.110), 0.016, 2, rot=(8, 0, 0))
r_dim.box((0.025, 0.354, -0.170), (0.270, 0.008, 0.012), 0.003, 2)
# Маленькие боковые «уши»-захваты крепления корпуса к панели.
r_mid.box((-0.170, 0.194, -0.030), (0.055, 0.130, 0.120), 0.024, 2)
r_mid.box((0.220, 0.194, -0.030), (0.055, 0.130, 0.120), 0.024, 2)

# ================= 5. STEERING WHEEL: опущенный ретро-руль в локальных осях пивота (XY, ось Z) =================
w_rubber = MB("Steering_Rubber", "CockpitRubber", steering)
w_metal = MB("Steering_Metal", "CockpitMetalDark", steering)
w_beige = MB("Steering_PlasticBeige", "CockpitPlasticBeige", steering)
w_steel = MB("Steering_Steel", "CockpitSteel", steering)
w_dim = MB("Steering_AmberDim", "CockpitAmberDim", steering)

# Толстый обод по центру радиуса 0.230 м (точно совпадает с точками хвата рук IK).
w_rubber.torus((0.0, 0.0, 0.0), 0.230, 0.034, axis="Z", major_seg=36, minor_seg=12)
w_metal.torus((0.0, 0.0, 0.034), 0.030, 0.006, axis="Z", major_seg=20, minor_seg=6) # Тонкое кольцо на ступице.
# Три массивных спицы ретро-руля (3 / 9 / 6 часов) с мягкими фасками.
w_metal.box((-0.118, 0.0, -0.010), (0.190, 0.054, 0.030), 0.022, 3)
w_metal.box((0.118, 0.0, -0.010), (0.190, 0.054, 0.030), 0.022, 3)
w_metal.box((0.0, -0.118, -0.010), (0.054, 0.190, 0.030), 0.022, 3)
# Массивная ступица с бежевой накладкой-сигналом и тёплым янтарным кольцом (лицом к водителю, −Z).
w_beige.cyl((0.0, 0.0, 0.000), 0.082, 0.085, axis="Z", seg=24)
w_metal.cyl((0.0, 0.0, -0.052), 0.058, 0.026, axis="Z", seg=20)
w_steel.cyl((0.0, 0.0, -0.068), 0.035, 0.012, axis="Z", seg=18)
w_dim.torus((0.0, 0.0, -0.062), 0.048, 0.006, axis="Z", major_seg=24, minor_seg=6)
# Хромированные накладки на спицах (лицом к водителю).
w_steel.box((-0.155, 0.0, -0.028), (0.090, 0.026, 0.010), 0.010, 2)
w_steel.box((0.155, 0.0, -0.028), (0.090, 0.026, 0.010), 0.010, 2)

for mb in (d_metal, d_mid, d_beige, d_olive, d_steel, d_rubber, d_glow, d_dim,
           p_metal, p_mid, p_beige, p_olive, p_steel, p_glow, p_dim,
           c_metal, c_beige, c_olive, c_steel, c_dim, c_rubber,
           r_beige, r_metal, r_mid, r_steel, r_rubber, r_dim,
           w_rubber, w_metal, w_beige, w_steel, w_dim):
    mb.finish()

# ---------- Сохранение и экспорт FBX ----------
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.dirname(__file__), "LunarRover_Cockpit.blend"))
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
print("LUNAR_COCKPIT_FBX_OK", OUT)
