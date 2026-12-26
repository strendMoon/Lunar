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
            "Nozzle", "Exhaust", "OrbitalPack", "AntennaMast", "AntennaTip", "Tail"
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
            // --- Единственная боковая дверь: встраиваем в существующий _sideDoor (его двигает логика _doorOpen) ---
            if (sideDoor != null)
            {
                Transform door = FindDeep(inst.transform, "SideDoor"); // Узел двери из FBX.
                if (door != null)
                {
                    // Скрываем старые примитивы двери (DoorLower, DoorArmor, DoorGlass...), но сохраняем v0.49 шторку окна двери DoorArmorWindow.
                    for (int ci = sideDoor.childCount - 1; ci >= 0; ci--) { Transform c = sideDoor.GetChild(ci); if (c == null || c == door || c.name == "DoorArmorWindow") continue; if (c.gameObject.activeSelf) { c.gameObject.SetActive(false); b.HiddenLegacyVisuals++; } } // Скрытие старых детей двери.
                    door.SetParent(sideDoor, false); door.localPosition = Vector3.zero; door.localRotation = Quaternion.identity; door.localScale = Vector3.one; door.gameObject.SetActive(true); // В локальных осях двери.
                    RuntimeKit.SetLayer(door.gameObject, Layers.Van); // Слой броневика.
                    b.DoorModel = door; // Запоминаем.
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
            if (body != null) boundRoots.Add(body); for (int i = 0; i < 4; i++) if (b.WheelModels[i] != null) boundRoots.Add(b.WheelModels[i]); if (b.DoorModel != null) boundRoots.Add(b.DoorModel); for (int i = 0; i < 6; i++) if (b.ShutterModels[i] != null) boundRoots.Add(b.ShutterModels[i]); for (int i = 0; i < 3; i++) if (b.StepModels[i] != null) boundRoots.Add(b.StepModels[i]);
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

        static int CountBound(Transform[] arr) { int n = 0; for (int i = 0; i < arr.Length; i++) if (arr[i] != null) n++; return n; } // Сколько узлов привязано.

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
