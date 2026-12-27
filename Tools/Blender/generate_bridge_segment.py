# -*- coding: utf-8 -*-
# v1.13: генератор модуля экспедиционного моста BridgeSegment (8 м вдоль Z, ширина настила 10,8 м, верх настила y=0).
# Деревянный настил + стальные продольные/поперечные балки + лёгкие фермы/перила по бортам (x=±5,36 м).
# Координаты — Unity-оси (X вправо, Y вверх, Z вперёд). Unity-коллайдер (BoxCollider 10,8×0,5×len) добавляется в PlanetTerrain.
# Запуск: blender --background --python Tools/Blender/generate_bridge_segment.py
import bpy, math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retro_kit as rk

OUT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Resources", "Prototype", "Bridges"))
os.makedirs(OUT_DIR, exist_ok=True)


def build_bridge_segment():
    rk.setup_scene()
    mats = {
        "BridgeWoodDeck": rk.make_mat("BridgeWoodDeck", (0.34, 0.24, 0.16), 0.05, 0.58),
        "BridgeSteel": rk.make_mat("BridgeSteel", (0.42, 0.46, 0.52), 0.65, 0.38),
        "BridgeSteelDark": rk.make_mat("BridgeSteelDark", (0.14, 0.16, 0.20), 0.55, 0.44),
        "BridgeRail": rk.make_mat("BridgeRail", (0.88, 0.56, 0.16), 0.25, 0.36),
        "BridgeGlow": rk.make_mat("BridgeGlow", (0.95, 0.62, 0.25), 0.0, 0.30, (1.6, 0.78, 0.22)),
    }
    class PartWrap:  # Удобная обёртка: box(x, y, z, size) вместо box((x,y,z), size).
        def __init__(self, part): self.part = part
        def box(self, *args, **kw):
            if len(args) == 4: self.part.box((args[0], args[1], args[2]), args[3], **kw)
            else: self.part.box(args[0], args[1], **kw)
        def finish(self): return self.part.finish()
    root = bpy.data.objects.new("BridgeSegment", None); bpy.context.scene.collection.objects.link(root)
    wood = PartWrap(rk.Part("BridgeDeckPlanks", "BridgeWoodDeck", root))
    steel = PartWrap(rk.Part("BridgeSteelFrame", "BridgeSteel", root))
    dark = PartWrap(rk.Part("BridgeSteelUnder", "BridgeSteelDark", root))
    rail = PartWrap(rk.Part("BridgeRailings", "BridgeRail", root))
    glow = PartWrap(rk.Part("BridgeGlowLamps", "BridgeGlow", root))
    L = 8.0; W = 10.8; half = W * 0.5
    # --- Деревянный настил: 20 досок поперёк (X) с небольшими зазорами и лёгким разбросом высоты ---
    n = 20; pitch = L / n
    for i in range(n):
        z = -L * 0.5 + (i + 0.5) * pitch
        w = pitch - 0.035
        h = 0.15 + ((i * 7) % 3) * 0.012
        wood.box((((i * 5) % 3) - 1) * 0.04, -h * 0.5, z, (W - 0.20, h, w), bevel=0.025, seg=1)
    # --- Стальные кромки настила (жёлтая полоса — слот BridgeRail), верх на уровне 0 ---
    for side in (-1, 1):
        rail.box((side * (half - 0.11), -0.045, 0.0), (0.22, 0.09, L), bevel=0.02, seg=1)
    # --- Продольные двутавровые балки под настилом ---
    for x in (-4.55, -1.55, 1.55, 4.55):
        dark.box((x, -0.46, 0.0), (0.30, 0.52, L - 0.05), bevel=0.04, seg=1)  # стенка/балка
        dark.box((x, -0.73, 0.0), (0.72, 0.12, L - 0.05), bevel=0.03, seg=1)  # нижняя полка
        dark.box((x, -0.20, 0.0), (0.62, 0.10, L - 0.05), bevel=0.03, seg=1)  # верхняя полка
    # --- Поперечные связи под настилом ---
    for i in range(9):
        z = -4.0 + i * 1.0
        dark.box((0.0, -0.83, z), (W - 0.55, 0.18, 0.22), bevel=0.03, seg=1)
    # --- Диагональные связи под настилом (видны сбоку/снизу) ---
    for i in range(8):
        z0 = -4.0 + i * 1.0; z1 = z0 + 1.0
        sgn = 1 if i % 2 == 0 else -1
        dark.box((0.0, -0.62, (z0 + z1) * 0.5), (W - 1.2, 0.09, 0.10), rot=(math.degrees(math.atan2(0.32, 0.95)) * sgn, 0, 0))
    # --- Боковые фермы и перила (x = ±5,36): пояса, стойки, диагонали, поручни, маячки ---
    rx = half + 0.26
    for side in (-1, 1):
        x = side * rx
        steel.box((x, 0.22, 0.0), (0.20, 0.26, L), bevel=0.035, seg=1)          # нижний пояс фермы
        steel.box((x, 0.46, 0.0), (0.10, 0.12, L), bevel=0.02, seg=1)           # промежуточная перекладина
        rail.box((x, 1.16, 0.0), (0.12, 0.11, L + 0.04), bevel=0.03, seg=1)     # верхний поручень
        steel.box((x, 0.18, 0.0), (0.11, 0.24, L), bevel=0.02, seg=1)           # отбойный брусок у настила
        for j in range(5):                                                       # стойки каждые 2 м
            z = -4.0 + j * 2.0
            steel.box((x, 0.58, z), (0.15, 1.16, 0.15), bevel=0.03, seg=1)       # стойка
            dark.box((x + side * 0.085, 0.58, z), (0.05, 0.22, 0.32), bevel=0.02, seg=1)  # накладка-кронштейн
            if j in (1, 3):                                                      # маячки на стойках
                steel.box((x, 1.28, z), (0.22, 0.10, 0.22), bevel=0.02, seg=1)
                glow.box((x, 1.37, z), (0.16, 0.13, 0.16), bevel=0.04, seg=1)
        for j in range(4):                                                       # диагонали в панелях 2 м
            zc = -3.0 + j * 2.0; sgn = 1 if j % 2 == 0 else -1
            ang = math.degrees(math.atan2(0.74, 1.90)) * sgn
            steel.box((x, 0.69, zc), (0.075, 0.075, 2.04), rot=(ang, 0, 0), bevel=0.015, seg=1)
        # Уголковые накладки на стыках модуля (визуально читаемая сборность пролёта)
        for z in (-3.94, 3.94):
            steel.box((x, 0.30, z), (0.26, 0.42, 0.28), bevel=0.03, seg=1)
    parts = [wood, steel, dark, rail, glow]
    meshes = [p.finish() for p in parts]
    meshes = [m for m in meshes if m is not None]
    path = os.path.join(OUT_DIR, "BridgeSegment.fbx")
    rk.export_fbx(path)
    verts = sum(len(o.data.vertices) for o in meshes); tris = sum(len(o.data.polygons) for o in meshes)
    print("BRIDGE_SEGMENT_OK", path, "verts=", verts, "polys=", tris, "mats=", len(mats))


if __name__ == "__main__":
    build_bridge_segment()
