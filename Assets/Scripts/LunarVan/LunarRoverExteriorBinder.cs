using System.Collections.Generic; // List/IReadOnlyList.
using UnityEngine; // GameObject, Transform, Renderer, Bounds, Resources.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.37: подключает детализированную внешнюю модель броневика из FBX (Blender) к существующему рантайм-префабу LunarHauler.
    /// Заменяет ТОЛЬКО визуальные примитивы кузова, колёс, двери, ступеней и боковых бронешторок на детализированные меши из
    /// Resources/Prototype/Vehicle/LunarRover_Exterior (источник — Assets/Models/Vehicle/LunarRover_Exterior.fbx).
    /// Все Transform-пивоты, Rigidbody, BoxCollider-ы, триггеры гермозоны, логика двери/лестницы, ArmorWindow/FrontArmorShutter,
    /// открытая подвеска, фары, зеркала и сетевая синхронизация остаются нетронутыми: новые меши встраиваются в существующие узлы.
    /// </summary>
    public class LunarRoverExteriorBinder : MonoBehaviour
    {
        public const string ResourcePath = "Prototype/Vehicle/LunarRover_Exterior"; // Prefab в Resources (собирается Editor-скриптом из FBX).
        public const string FbxAssetPath = "Assets/Models/Vehicle/LunarRover_Exterior.fbx"; // Исходный FBX.

        public bool Applied { get; private set; } // Модель подключена.
        public GameObject ModelInstance { get; private set; } // Экземпляр визуальной модели.
        public Transform BodyModel { get; private set; } // Детализированный кузов.
        public readonly Transform[] WheelModels = new Transform[4]; // FL, FR, RL, RR — встроены в существующие пивоты _wheels.
        public Transform DoorModel { get; private set; } // Детализированная боковая дверь (встроена в _sideDoor).
        public readonly Transform[] ShutterModels = new Transform[6]; // 6 боковых бронешторок (встроены в ArmorWindow.Shutter).
        public readonly Transform[] StepModels = new Transform[3]; // 3 секции телескопической лестницы (встроены в _stepRoots).
        public Transform FrontShutterModel { get; private set; } // v0.63: единая FBX-штора лобового стекла (встроена в существующий FrontArmorShutter.Moving).
        public Transform DoorShutterModel { get; private set; } // v0.63: FBX-бронештора окна входной двери (встроена в существующий ArmorWindow двери).
        public int HiddenLegacyVisuals { get; private set; } // Сколько старых примитивных визуалов скрыто.
        public int BoundMeshRenderers { get; private set; } // Сколько рендереров в новой модели.
        public Bounds ModelLocalBounds { get; private set; } // Габариты новой модели в локальных осях броневика.

        static readonly string[] WheelNodeNames = { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR" }; // Соответствует порядку _mounts/_wheels: FL, FR, RL, RR.
        static readonly string[] StepNodeNames = { "Step1", "Step2", "Step3" }; // Секции лестницы.
        static readonly string[] SuspensionNodeNames = { "Suspension_FL", "Suspension_FR", "Suspension_RL", "Suspension_RR" }; // Статические копии в FBX — в рантайме их заменяет родная динамическая подвеска.
        // Старые внешние примитивы (скрываются; интерьер, приборка, стёкла окон, зеркальные экраны и интерактив остаются).
        static readonly string[] LegacyPrefixes = {
            "Roof", "LeftRoofRail", "RightRoofRail", "LeftLower", "RightLower", "ArmorL", "ArmorRFront", "ArmorRRear", "ArmorSeam",
            "AccentL", "AccentRFront", "AccentRRear", "TrimL", "TrimRFront", "TrimRRear", "SillL", "SillRFront", "SillRRear",
            "HeaderL", "HeaderRFront", "HeaderRRear", "Pillar", "SideWeld", "SeamV", "Rear", "Nose", "Bumper", "TowHook",
            "Winch", "Grille", "HeadlightL", "HeadlightR", "HeadlightRing", "HeadlightGuard", "FrontMarker", "Windshield",
            "MirrorLeftHousing", "MirrorRightHousing", "MirrorArm", "MirrorBrace", "ShutterHood", "Fender_",
            "Nozzle", "Exhaust", "OrbitalPack", "AntennaMast", "AntennaTip", "Tail", "BackupCameraPod", "BackupCameraLens"
        };

        // Подключает модель к существующему броневику. Вызывается из VanRig.Create после сборки визуала и ступеней.
        public static LunarRoverExteriorBinder Bind(VanRig van, Transform visual, Transform[] wheels, Transform sideDoor, Transform[] stepRoots, IReadOnlyList<ArmorWindow> windows)
        {
            LunarRoverExteriorBinder b = van.gameObject.AddComponent<LunarRoverExteriorBinder>(); // Компонент-привязка на корне броневика.
            GameObject prefab = Resources.Load<GameObject>(ResourcePath); // Префаб из FBX (собран Editor-скриптом).
            if (prefab == null || visual == null) { Debug.LogWarning("[LunarRover] Визуальная модель " + ResourcePath + " не найдена — остаётся исходная примитивная геометрия."); return b; } // Нет модели — безопасный откат.
            GameObject inst = Instantiate(prefab, visual, false); // Экземпляр модели в существующем контейнере Visual.
            inst.name = "LunarRoverExterior"; inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one; // В локальных осях броневика.
            b.ModelInstance = inst; // Запоминаем.
            // v0.65: 4 круглые линзы фар (Hull_Headlights / RoverHeadlight) обязательно светятся Emission — даже если импортёр
            // материала сбросил ключ _EMISSION при переимпорте. Даёт 4 чётких светящихся круга в темноте/тумане без объёмного столба.
            foreach (Renderer rr in inst.GetComponentsInChildren<Renderer>(true))
            {
                if (rr == null || rr.name != "Hull_Headlights") continue; // Только меш 4 круглых фар.
                Material hm = rr.sharedMaterial; if (hm == null) continue; // Материал линз.
                hm.EnableKeyword("_EMISSION"); // Включаем свечение.
                if (hm.HasProperty("_EmissionColor")) hm.SetColor("_EmissionColor", new Color(2.2f, 1.45f, 0.72f)); // Тёплый яркий emission для Bloom.
                if (hm.HasProperty("_BaseColor")) hm.SetColor("_BaseColor", new Color(1f, 0.92f, 0.74f)); // Тёплый янтарно-белый тон линз.
                hm.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; // GI.
            }
            // --- Кузов (остаётся под корнем модели, координаты уже локальные для броневика) ---
            Transform body = FindDeep(inst.transform, "Body"); b.BodyModel = body; // Детализированный кузов.
            // --- 4 колеса: встраиваем в существующие пивоты _wheels (их позицию/вращение/подвеску считает LateUpdate) ---
            if (wheels != null)
            {
                for (int i = 0; i < 4 && i < wheels.Length; i++)
                {
                    Transform node = FindDeep(inst.transform, WheelNodeNames[i]); if (node == null || wheels[i] == null) continue; // Нет узла/пивота.
                    b.HideExistingChildren(wheels[i]); // Скрываем старые примитивы (Tire, Tread, Rim, Hub...), пивот не трогаем.
                    node.SetParent(wheels[i], false); node.localPosition = Vector3.zero; node.localRotation = Quaternion.identity; node.localScale = Vector3.one; node.gameObject.SetActive(true); // Нулевые локальные координаты — геометрия колеса уже вокруг центра.
                    RuntimeKit.SetLayer(node.gameObject, Layers.Van); // Слой броневика.
                    b.WheelModels[i] = node; // Запоминаем.
                }
            }
            // --- v0.52: единственная боковая дверь — складная двухсекционная (гармошка). FBX-узел SideDoor режется по горизонтали
            // ровно пополам: верхняя половина встраивается в UpperDoorPanel (шарнир у потолка), нижняя — в LowerDoorPanel (дочерняя
            // верхней на центральной петле). Старый сдвиг двери вбок удалён; в закрытом состоянии створки образуют единую плоскость. ---
            if (sideDoor != null)
            {
                Transform door = FindDeep(inst.transform, "SideDoor"); // Единый FBX-узел двери (6 мешей материалов).
                Transform upper = van.UpperDoorPanel; Transform lower = van.LowerDoorPanel; // Створки, созданные в VanRig.BuildVisuals.
                if (door != null && upper != null && lower != null)
                {
                    int pieces = b.SplitDoorIntoPanels(door, upper, lower); // Разрезаем меши по Y = VanRig.DoorSplitLocalY на две равные половины.
                    b.DoorModel = upper; // Корень визуала складной двери (нижняя створка — дочерняя верхней, её рендереры входят в обход).
                    foreach (Transform t in sideDoor.GetComponentsInChildren<Transform>(true)) // Прячем fallback-заглушки створок.
                        if (t != null && t.name.StartsWith("DoorFallback") && t.gameObject.activeSelf) { t.gameObject.SetActive(false); b.HiddenLegacyVisuals++; } // Заглушки скрыты.
                    Debug.Log($"[LunarRover] v0.52 складная дверь-гармошка: FBX-мешей={pieces}, splitY={VanRig.DoorSplitLocalY}, створки UpperDoorPanel/LowerDoorPanel (верхний шарнир +{VanRig.DoorTopHingeLocalY}, ход +{VanRig.UpperDoorOpenAngle}°/{VanRig.LowerDoorFoldAngle}°)"); // Лог.
                }
            }
            // --- 6 индивидуальных боковых бронешторок: встраиваем в ArmorWindow.Shutter (его двигает ArmorWindow.Update) ---
            if (windows != null)
            {
                for (int i = 0; i < windows.Count && i < 6; i++)
                {
                    ArmorWindow aw = windows[i]; if (aw == null || aw.Shutter == null) continue; // Нет окна/шторки.
                    Transform node = FindDeep(inst.transform, "Shutter_" + i); if (node == null) continue; // Узел шторки из FBX.
                    b.HideExistingChildren(aw.Shutter); // Скрываем старые примитивы шторки; корень шторки с BoxCollider-триггером и скриптом ArmorWindow остаётся.
                    node.SetParent(aw.Shutter, false); node.localPosition = Vector3.zero; node.localRotation = Quaternion.identity; node.localScale = Vector3.one; node.gameObject.SetActive(true); // В локальных осях шторки (closedLocal применяет ArmorWindow).
                    RuntimeKit.SetLayer(node.gameObject, Layers.Window); // Слой интерактивных окон/шторок.
                    b.ShutterModels[i] = node; // Запоминаем.
                }
                // v1.37: убираем старые одиночные стёкла ArmorWindow — в FBX уже есть все боковые стёкла (Hull_Glass);
                // двойной слой стекла затемнял обзор из салона.
                for (int i = 0; i < windows.Count; i++)
                {
                    ArmorWindow aw = windows[i]; if (aw == null) continue;
                    Transform legacyGlass = aw.transform.Find("Glass");
                    if (legacyGlass != null && legacyGlass.gameObject.activeSelf) { legacyGlass.gameObject.SetActive(false); b.HiddenLegacyVisuals++; }
                }
            }
            // --- 3 секции телескопической лестницы: встраиваем в существующие _stepRoots (их двигает SyncStairs, BoxCollider на корне сохраняется) ---
            if (stepRoots != null)
            {
                for (int i = 0; i < 3 && i < stepRoots.Length; i++)
                {
                    Transform step = stepRoots[i]; if (step == null) continue; // Нет секции.
                    Transform node = FindDeep(inst.transform, StepNodeNames[i]); if (node == null) continue; // Узел из FBX.
                    b.HideExistingChildren(step); // Скрываем старые примитивы (Plate, Grip, Nose), корень с BoxCollider не трогаем.
                    node.SetParent(step, false); node.localPosition = Vector3.zero; node.localRotation = Quaternion.identity; node.localScale = Vector3.one; node.gameObject.SetActive(true); // В локальных осях ступени.
                    RuntimeKit.SetLayer(node.gameObject, Layers.Step); // Слой ступеней (по ним ходят).
                    b.StepModels[i] = node; // Запоминаем.
                }
            }
            // v0.42: наклоняем существующие лобовые бронешторки по скошенному лобовому стеклу новой модели (~30° от вертикали).
            // Логика/коллайдер/анимация FrontArmorShutter остаются прежними: корень поворачивается на месте, створки едут вдоль плоскости стекла.
            if (van.FrontShutter != null) // Компонент есть.
            {
                Transform fsT = van.FrontShutter.transform; // Корень лобовых шторок (не скрывается, слой Window).
                fsT.localPosition = new Vector3(0f, 2.66f, 3.00f); // Центр скошенной плоскости лобового стекла.
                fsT.localRotation = Quaternion.Euler(-29.9f, 0f, 0f); // Наклон ~30° от вертикали (верх к крыше).
                // v0.63: единая FBX-штора лобового стекла (одна плита) встаёт в подвижный контейнер вместо старых двух створок-примитивов.
                Transform fbxFront = FindDeep(inst.transform, "FrontArmorShutter"); // Узел из FBX (закрытое положение = плоскость стекла).
                if (fbxFront != null && van.FrontShutter.Moving != null)
                {
                    Transform moving = van.FrontShutter.Moving; // Подвижный контейнер (едет вверх/складывается по логике FrontArmorShutter).
                    HideLegacyRenderers(moving); // Старые LeafL/LeafR оставляем в иерархии (тесты/совместимость), но их рендереры выключаем.
                    fbxFront.SetParent(moving, false); fbxFront.localPosition = Vector3.zero; fbxFront.localRotation = Quaternion.identity; fbxFront.localScale = Vector3.one; fbxFront.gameObject.SetActive(true);
                    RuntimeKit.SetLayer(fbxFront.gameObject, Layers.Van); // Слой броневика (коллайдер/логика на старом корне не меняются).
                    b.FrontShutterModel = fbxFront; // Запоминаем.
                }
            }
            // v0.63: FBX-бронештора окна входной двери встраивается в существующий ArmorWindow двери (движется с дверью и поднимается по E).
            Transform fbxDoorShutter = FindDeep(inst.transform, "DoorArmorShutter"); // Узел из FBX (закрытое положение).
            if (fbxDoorShutter != null && van.DoorWindow != null && van.DoorWindow.Shutter != null)
            {
                Transform dsh = van.DoorWindow.Shutter; // Подвижная шторка окна двери (дочерняя UpperDoorPanel).
                HideLegacyRenderers(dsh); // Старые примитивы шторки двери скрываем визуально, трансформы/коллайдер/логика остаются.
                fbxDoorShutter.SetParent(dsh, false); fbxDoorShutter.localPosition = new Vector3(0.022f, 0.27f, 0f); fbxDoorShutter.localRotation = Quaternion.identity; fbxDoorShutter.localScale = Vector3.one; fbxDoorShutter.gameObject.SetActive(true); // Смещение от центра старой шторки к центру окна двери.
                RuntimeKit.SetLayer(fbxDoorShutter.gameObject, Layers.Van);
                b.DoorShutterModel = fbxDoorShutter; // Запоминаем.
            }
            // Статические копии подвески из FBX отключаем: в игре работают родные динамические рычаги/амортизаторы (_suspensionRoot).
            for (int i = 0; i < SuspensionNodeNames.Length; i++) { Transform s = FindDeep(inst.transform, SuspensionNodeNames[i]); if (s != null) s.gameObject.SetActive(false); }
            // --- Скрываем старые внешние примитивы кузова под Visual (интерьер, окна, зеркальные экраны, подвеска и интерактив не трогаем) ---
            for (int i = 0; i < visual.childCount; i++)
            {
                Transform ch = visual.GetChild(i); if (ch == null || ch == inst.transform) continue; // Не трогаем новую модель.
                if (IsLegacyExteriorName(ch.name)) { if (ch.gameObject.activeSelf) { ch.gameObject.SetActive(false); b.HiddenLegacyVisuals++; } } // Скрываем старый внешний примитив.
            }
            // Слои и учёт.
            if (body != null) RuntimeKit.SetLayer(body.gameObject, Layers.Van); // Кузов на слое броневика.
            int count = 0; Bounds localBounds = new Bounds(Vector3.zero, Vector3.zero); bool has = false; // Рендереры/габариты.
            Matrix4x4 toModel = visual.worldToLocalMatrix; // Матрица в локальные оси броневика (не зависят от поворота на рельефе).
            List<Transform> boundRoots = new List<Transform>(); // Все привязанные узлы (кузов + колёса + дверь + шторки + ступени).
            if (body != null) boundRoots.Add(body); for (int i = 0; i < 4; i++) if (b.WheelModels[i] != null) boundRoots.Add(b.WheelModels[i]); if (b.DoorModel != null) boundRoots.Add(b.DoorModel); for (int i = 0; i < 6; i++) if (b.ShutterModels[i] != null) boundRoots.Add(b.ShutterModels[i]); for (int i = 0; i < 3; i++) if (b.StepModels[i] != null) boundRoots.Add(b.StepModels[i]); if (b.FrontShutterModel != null) boundRoots.Add(b.FrontShutterModel); if (b.DoorShutterModel != null) boundRoots.Add(b.DoorShutterModel);
            for (int ri = 0; ri < boundRoots.Count; ri++) foreach (Renderer r in boundRoots[ri].GetComponentsInChildren<Renderer>(false)) // Только активные рендереры привязанных узлов.
            {
                if (r == null) continue; count++; Bounds src = (r is MeshRenderer && r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshFilter>().sharedMesh != null) ? r.GetComponent<MeshFilter>().sharedMesh.bounds : r.localBounds; // Локальные границы меша.
                Matrix4x4 m = toModel * r.transform.localToWorldMatrix; // Матрица меша в осях броневика.
                Vector3 min = src.min, max = src.max; // Углы.
                for (int c = 0; c < 8; c++) { Vector3 corner = new Vector3((c & 1) == 0 ? min.x : max.x, (c & 2) == 0 ? min.y : max.y, (c & 4) == 0 ? min.z : max.z); Vector3 lp = m.MultiplyPoint3x4(corner); if (!has) { localBounds = new Bounds(lp, Vector3.zero); has = true; } else localBounds.Encapsulate(lp); } // Накапливаем локальные габариты.
            }
            b.BoundMeshRenderers = count; b.ModelLocalBounds = localBounds; b.Applied = true; // Готово.
            Debug.Log($"[LunarRover] Resources.Load('{ResourcePath}') -> {prefab.name} OK; детализированная модель подключена: renderers={count}, bounds={localBounds.size}, wheels={b.WheelModels[0] != null}/{b.WheelModels[3] != null}, door={b.DoorModel != null}, shutters={CountBound(b.ShutterModels)}/6, steps={CountBound(b.StepModels)}/3, hiddenLegacy={b.HiddenLegacyVisuals}"); // Лог.
            return b; // Результат.
        }

        // v0.63: отключает рендереры старых примитивов-шторок, не удаляя объекты/трансформы (тесты и совместимость).
        static void HideLegacyRenderers(Transform root)
        {
            if (root == null) return;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (r.GetComponentInParent<PlayerBody>() != null || r.GetComponentInParent<CoopPlayerNetwork>() != null || r.GetComponentInParent<PlayerRig>() != null) continue; // v1.69: никогда не скрываем рендереры игроков, попавших в иерархию броневика.
                r.enabled = false; // Скрываем только legacy-примитивы броневика.
            }
        }

        static int CountBound(Transform[] arr) { int n = 0; for (int i = 0; i < arr.Length; i++) if (arr[i] != null) n++; return n; } // Сколько узлов привязано.

        // v0.52: режет FBX-дверь по горизонтальной плоскости Y = VanRig.DoorSplitLocalY на две половины и создаёт визуальные
        // меши под UpperDoorPanel (вершины смещены к верхнему шарниру) и LowerDoorPanel (к центральной петле).
        int SplitDoorIntoPanels(Transform doorNode, Transform upper, Transform lower)
        {
            int pieces = 0; // Сколько исходных мешей разрезано.
            foreach (MeshFilter mf in doorNode.GetComponentsInChildren<MeshFilter>(true)) // Все 6 мешей материалов двери.
            {
                if (mf == null || mf.sharedMesh == null) continue; // Нет меша.
                MeshRenderer mr = mf.GetComponent<MeshRenderer>(); if (mr == null) continue; // Нет рендерера.
                SplitDoorMesh(mf.sharedMesh, VanRig.DoorSplitLocalY, VanRig.DoorTopHingeLocalY, out Mesh upMesh, out Mesh loMesh); // Режем треугольники по плоскости.
                Material[] mats = mr.sharedMaterials; // Материалы исходного меша (по сабмешам).
                if (upMesh != null) CreateDoorPiece(upper, "DoorUpper_" + mf.name, upMesh, mats); // Верхняя половина → к верхнему шарниру.
                if (loMesh != null) CreateDoorPiece(lower, "DoorLower_" + mf.name, loMesh, mats); // Нижняя половина → к центральной петле.
                pieces++; // Учтён.
            }
            doorNode.gameObject.SetActive(false); // Исходный цельный FBX-меш двери скрыт (его заменили две створки).
            return pieces; // Готово.
        }

        // Создаёт дочерний визуальный меш створки с исходными материалами на слое броневика.
        static void CreateDoorPiece(Transform parent, string name, Mesh mesh, Material[] mats)
        {
            GameObject go = new GameObject(name); go.transform.SetParent(parent, false); go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one; // Локальный ноль створки.
            go.AddComponent<MeshFilter>().sharedMesh = mesh; // Меш.
            MeshRenderer mr = go.AddComponent<MeshRenderer>(); if (mats != null && mats.Length > 0) mr.sharedMaterials = mats; // Материалы.
            RuntimeKit.SetLayer(go, Layers.Van); // Слой броневика.
        }

        // Вспомогательная вершина разрезаемого треугольника (позиция/нормаль/UV/цвет).
        struct DoorVert { public Vector3 p; public Vector3 n; public Vector2 uv; public Color c; }

        // Буфер одной половины (верхней или нижней) с несколькими сабмешами.
        class DoorSideBuilder
        {
            public readonly List<Vector3> pos = new List<Vector3>(); public readonly List<Vector3> nrm = new List<Vector3>(); // Позиции/нормали.
            public readonly List<Vector2> uv = new List<Vector2>(); public readonly List<Color> col = new List<Color>(); // UV/цвета.
            public readonly List<int>[] tris; // Треугольники по сабмешам.
            public DoorSideBuilder(int subCount) { tris = new List<int>[subCount]; for (int i = 0; i < subCount; i++) tris[i] = new List<int>(); } // Инициализация.
            // Добавляет выпуклый полигон (3–4 вершины) в сабмеш sub со смещением по Y к пивоту створки (offsetY).
            public void AddPoly(List<DoorVert> poly, float offsetY, int sub)
            {
                if (poly == null || poly.Count < 3) return; // Пусто.
                int baseIdx = pos.Count; // Начало вершин полигона.
                for (int i = 0; i < poly.Count; i++) // Переносим вершины.
                {
                    DoorVert v = poly[i]; pos.Add(new Vector3(v.p.x, v.p.y - offsetY, v.p.z)); nrm.Add(v.n); uv.Add(v.uv); col.Add(v.c); // Со смещением к шарниру.
                }
                for (int i = 1; i < poly.Count - 1; i++) { tris[sub].Add(baseIdx); tris[sub].Add(baseIdx + i); tris[sub].Add(baseIdx + i + 1); } // Веер треугольников.
            }
        }

        // Отсечение треугольного полигона плоскостью Y=plane (keepAbove — оставить y>=plane, иначе y<=plane).
        static List<DoorVert> ClipDoorPoly(List<DoorVert> poly, bool keepAbove, float plane)
        {
            List<DoorVert> res = new List<DoorVert>(4); // Результат (до 4 вершин).
            for (int i = 0; i < poly.Count; i++) // По рёбрам.
            {
                DoorVert a = poly[i], b = poly[(i + 1) % poly.Count]; // Ребро a→b.
                bool inA = keepAbove ? a.p.y >= plane : a.p.y <= plane; bool inB = keepAbove ? b.p.y >= plane : b.p.y <= plane; // Внутри половины.
                if (inA) res.Add(a); // Вершина внутри.
                if (inA != inB) // Пересечение ребра с плоскостью.
                {
                    float dy = b.p.y - a.p.y; if (Mathf.Abs(dy) > 1e-8f) // Не параллельно.
                    {
                        float t = (plane - a.p.y) / dy; // Параметр пересечения.
                        if (t > 1e-5f && t < 1f - 1e-5f) // Не дублируем концы.
                        {
                            DoorVert q = new DoorVert(); q.p = Vector3.Lerp(a.p, b.p, t); q.p.y = plane; // Точка на плоскости среза.
                            q.n = Vector3.Lerp(a.n, b.n, t); if (q.n.sqrMagnitude > 1e-8f) q.n.Normalize(); q.uv = Vector2.Lerp(a.uv, b.uv, t); q.c = Color.Lerp(a.c, b.c, t); // Атрибуты.
                            res.Add(q); // Добавляем.
                        }
                    }
                }
            }
            return res; // Полигон половины.
        }

        // Режет один меш двери по горизонтальной плоскости splitY на верхнюю (пивот topHingeY) и нижнюю (пивот splitY) половины.
        static void SplitDoorMesh(Mesh src, float splitY, float topHingeY, out Mesh upper, out Mesh lower)
        {
            const float eps = 1e-5f; // Допуск плоскости.
            int subCount = Mathf.Max(1, src.subMeshCount); // Сабмеши (материалы).
            Vector3[] sv = src.vertices; Vector3[] sn = src.normals; Vector2[] su = src.uv; Color[] sc = src.colors; // Исходные атрибуты.
            bool hasN = sn != null && sn.Length == sv.Length, hasUv = su != null && su.Length == sv.Length, hasC = sc != null && sc.Length == sv.Length; // Какие атрибуты есть.
            DoorSideBuilder up = new DoorSideBuilder(subCount), lo = new DoorSideBuilder(subCount); // Буферы половин.
            DoorVert Make(int idx) { DoorVert v = new DoorVert(); v.p = sv[idx]; v.n = hasN ? sn[idx] : Vector3.up; v.uv = hasUv ? su[idx] : Vector2.zero; v.c = hasC ? sc[idx] : Color.white; return v; } // Вершина по индексу.
            for (int sub = 0; sub < subCount; sub++) // По сабмешам.
            {
                int[] tris = src.GetTriangles(sub); // Треугольники сабмеша.
                for (int t = 0; t + 2 < tris.Length; t += 3) // По треугольникам.
                {
                    DoorVert a = Make(tris[t]), b = Make(tris[t + 1]), c = Make(tris[t + 2]); // Вершины.
                    float minY = Mathf.Min(a.p.y, Mathf.Min(b.p.y, c.p.y)); float maxY = Mathf.Max(a.p.y, Mathf.Max(b.p.y, c.p.y)); // Диапазон по Y.
                    List<DoorVert> tri = new List<DoorVert>(3) { a, b, c }; // Полигон.
                    if (maxY > splitY + eps) { List<DoorVert> cl = ClipDoorPoly(tri, true, splitY); up.AddPoly(cl, topHingeY, sub); } // Верхняя часть.
                    if (minY < splitY - eps) { List<DoorVert> cl = ClipDoorPoly(tri, false, splitY); lo.AddPoly(cl, splitY, sub); } // Нижняя часть.
                    if (minY >= splitY - eps && maxY <= splitY + eps) up.AddPoly(tri, topHingeY, sub); // Треугольник точно на плоскости — в верхнюю.
                }
            }
            upper = BuildDoorSideMesh(src, up, subCount, hasN, hasUv, hasC, "Upper"); // Меш верхней створки.
            lower = BuildDoorSideMesh(src, lo, subCount, hasN, hasUv, hasC, "Lower"); // Меш нижней створки.
        }

        static Mesh BuildDoorSideMesh(Mesh src, DoorSideBuilder b, int subCount, bool hasN, bool hasUv, bool hasC, string suffix)
        {
            int totalTris = 0; for (int s = 0; s < subCount; s++) totalTris += b.tris[s].Count; if (totalTris == 0 || b.pos.Count == 0) return null; // Пустая половина.
            Mesh m = new Mesh { name = src.name + "_" + suffix }; // Новый меш.
            if (b.pos.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; // Большие меши.
            m.SetVertices(b.pos); // Позиции уже смещены к пивоту створки.
            if (hasN) m.SetNormals(b.nrm); // Нормали.
            if (hasUv) m.SetUVs(0, b.uv); // UV.
            if (hasC) m.SetColors(b.col); // Цвета.
            m.subMeshCount = subCount; // Материалы по сабмешам.
            for (int s = 0; s < subCount; s++) m.SetTriangles(b.tris[s], s, false); // Треугольники.
            if (!hasN) m.RecalculateNormals(); // Нормали при отсутствии.
            m.RecalculateBounds(); // Габариты.
            if (hasN && hasUv) m.RecalculateTangents(); // Тангенсы для Lit-материалов.
            return m; // Готово.
        }

        // Скрывает только дочерние примитивы узла, сохраняя сам узел, его Transform, коллайдеры и скрипты.
        void HideExistingChildren(Transform root)
        {
            if (root == null) return; // Нет узла.
            for (int i = 0; i < root.childCount; i++) { Transform c = root.GetChild(i); if (c == null || c == ModelInstance.transform) continue; if (c.gameObject.activeSelf) { c.gameObject.SetActive(false); HiddenLegacyVisuals++; } } // Выключаем старую визуальную геометрию.
        }

        // Список старых внешних примитивов кузова (см. VanRig.BuildVisuals / BuildFender / Roof / Rear / Nose).
        public static bool IsLegacyExteriorName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false; // Пусто.
            for (int i = 0; i < LegacyPrefixes.Length; i++) if (n.StartsWith(LegacyPrefixes[i])) return true; // Совпадение по префиксу.
            return false; // Не внешний примитив.
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null; // Нет корня.
            if (root.name == name) return root; // Совпадение.
            for (int i = 0; i < root.childCount; i++) { Transform r = FindDeep(root.GetChild(i), name); if (r != null) return r; } // Рекурсивно.
            return null; // Не найдено.
        }
    }
}
