using System.Collections.Generic; // List.
using UnityEngine; // GameObject, Transform, Renderer, Bounds, Resources.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.43: подключает стилизованную ретро-кабину из FBX (Blender) к существующему броневику.
    /// Заменяет ТОЛЬКО внешние примитивы торпедо, приборной панели/консоли, ЭЛТ-корпуса и руля.
    /// Все интерактивные элементы (CockpitInteractiveButton, тумблеры, Hermetic/Geiger/Charge, RadarMonitor.Screen с RenderTexture,
    /// CompassArrow, StatusLabel, кнопка радара, коллайдеры и сетевая логика) остаются на своих местах и продолжают работать.
    /// </summary>
    public class LunarCockpitBinder : MonoBehaviour
    {
        public const string ResourcePath = "Prototype/Vehicle/LunarRover_Cockpit"; // Prefab в Resources (собирается Editor-скриптом из FBX).
        public const string FbxAssetPath = "Assets/Models/Vehicle/LunarRover_Cockpit.fbx"; // Исходный FBX.
        // v0.60: потолочная панель 4×4 с поручнем над лобовым стеклом.
        public const string OverheadResourcePath = "Prototype/Vehicle/OverheadShutterPanel";
        public const string OverheadFbxAssetPath = "Assets/Models/Vehicle/OverheadShutterPanel.fbx";
        // v0.87: потолочная консоль вынесена чуть вперёд на верхнюю перекладину над лобовым стеклом и наклонена вниз-назад под 45° к экипажу.
        public static readonly Vector3 OverheadLocalPosition = new Vector3(0f, 3.11f, 2.60f); // v1.37: поднята ближе к потолку (3.11 вместо 3.055), верх панели у кромки потолка 3.25 — не перекрывает верхний обзор лобового стекла..
        public static readonly Vector3 CrtLocalOffset = new Vector3(-0.74f, 0f, 0f); // Смещение ЭЛТ-корпуса радара/камеры бури влево на свободное место торпедо (оси DashboardPanel).
        // v0.63: дополнительный наклон камеры/ЭЛТ вниз-назад к торпедо (вокруг мировой X), чтобы её верхний край лёг в уровень с горизонтом приборной панели.
        public static readonly Vector3 CrtPivotLocal = new Vector3(-0.715f, 0f, 0.10f); // Ось наклона в осях DashboardPanel (центр основания ЭЛТ).
        public static readonly Vector3 RadarMonitorBaseLocal = new Vector3(-0.695f, 0.182f, -0.075f); // Базовое положение RadarMonitor в осях DashboardPanel (до наклона).
        public const float CrtFlattenDegrees = -22f; // v0.63: наклон камеры ВНИЗ к водителю (отрицательный угол вокруг X): экран разворачивается вниз/к салону, в уровень с горизонтом панели.
        public const float CrtShiftLocalZ = -0.05f; // Лёгкий сдвиг назад-вверх к водителю, чтобы не задеть стекло.
        public const float CrtDropWorldY = 0.185f; // v0.63: опустить всю камеру вниз (мировые оси), чтобы верх ушёл под линию горизонта панели, без доп. наклона.
        public static Quaternion CrtLocalRotation { get { Quaternion qd = Quaternion.Euler(VanRig.DashboardTiltDegrees, 0f, 0f); return Quaternion.Inverse(qd) * Quaternion.Euler(CrtFlattenDegrees, 0f, 0f) * qd; } }
        public static Vector3 CrtShiftedPivot { get { Quaternion qd = Quaternion.Euler(VanRig.DashboardTiltDegrees, 0f, 0f); return CrtPivotLocal + new Vector3(0f, 0f, CrtShiftLocalZ) + Quaternion.Inverse(qd) * new Vector3(0f, -CrtDropWorldY, 0f); } }
        public static Vector3 CrtHousingLocalPosition { get { return CrtShiftedPivot + CrtLocalRotation * (CrtLocalOffset - CrtPivotLocal); } }
        public static Vector3 RadarMonitorLocalPosition { get { return CrtShiftedPivot + CrtLocalRotation * (RadarMonitorBaseLocal - CrtPivotLocal); } }
        // Наклоняет ЭЛТ-корпус и RadarMonitor вокруг общей оси в осях DashboardPanel (горизонт камеры становится в уровень с панелью).
        public static void ApplyCrtTilt(Transform crtHousing, Transform radarMonitor)
        {
            Quaternion q = CrtLocalRotation; Vector3 p = CrtShiftedPivot;
            if (crtHousing != null) { crtHousing.localPosition = CrtHousingLocalPosition; crtHousing.localRotation = q; }
            if (radarMonitor != null) { radarMonitor.localPosition = RadarMonitorLocalPosition; radarMonitor.localRotation = q; }
        }
        public static readonly Vector3 OverheadLocalEuler = new Vector3(-45f, 0f, 0f); // Лицо панели наклонено вниз-назад ~45° к водителю и пассажиру (как верхняя авиационная консоль).

        public bool Applied { get; private set; } // Кабина подключена.
        public GameObject ModelInstance { get; private set; } // Экземпляр визуальной модели.
        public Transform DashBody { get; private set; } // Торпедо/колонка в координатах Visual.
        public Transform DashPanelFrame { get; private set; } // Рамка/козырёк приборки в локальных осях DashboardPanel.
        public Transform ConsoleFrame { get; private set; } // Рамка/гнёзда кнопок в локальных осях CenterConsolePanel.
        public Transform CrtHousing { get; private set; } // Пузатый ЭЛТ-корпус в локальных осях DashboardPanel.
        public Transform SteeringWheelModel { get; private set; } // Руль в локальных осях пивота SteeringWheel.
        public Transform OverheadPanel { get; private set; } // v0.60: корень потолочной панели 4×4 (в осях Visual).
        public GameObject OverheadInstance { get; private set; } // v0.60: экземпляр модели OverheadShutterPanel.
        public int OverheadRenderers { get; private set; } // v0.60: число рендереров потолочной панели.
        public bool OverheadApplied => OverheadPanel != null; // v0.60: потолочная панель подключена.
        public int HiddenLegacyCount { get; private set; } // Сколько старых примитивов скрыто.
        public int HiddenLegacyTextCount { get; private set; } // v0.60: сколько старых 3D-подписей TextMesh скрыто (заменены пиктограммами).
        public int BoundRenderers { get; private set; } // Сколько рендереров в новой модели.
        public Bounds ModelLocalBounds { get; private set; } // Габариты модели (в локальных осях броневика).

        static readonly string[] VisualLegacyNames = {
            "Dashboard", "DashTop", "DashAmbient", "DashPanelR", "RadioBox", "RadioDisplay", "GloveBox",
            "DashBracketL", "DashBracketR", "ConsoleBracketL", "ConsoleBracketR", "SteeringColumn"
        };
        static readonly string[] DashboardLegacyNames = { "PanelPlate", "PanelAccent" };
        static readonly string[] ConsoleLegacyNames = { "ConsolePlate", "ConsoleAccent" };
        static readonly string[] WheelLegacyNames = { "Rim", "Spoke0", "Spoke1", "Spoke2", "Hub" };
        static readonly string[] MonitorLegacyNames = {
            "Cabinet", "BackCover", "Bezel", "ScreenRecess", "Hood", "BracketL", "BracketR",
            "Vent0", "Vent1", "Vent2", "Vent3", "ChinLed"
        };

        // Подключает ретро-кабину. Вызывается из VanRig.Create после BuildVisuals/BindExteriorModel.
        public static LunarCockpitBinder Bind(VanRig van, Transform visual, Transform dashboardRoot, Transform consoleRoot, Transform wheelPivot, Transform monitorRoot)
        {
            LunarCockpitBinder b = van.gameObject.AddComponent<LunarCockpitBinder>(); // Компонент-привязка.
            GameObject prefab = Resources.Load<GameObject>(ResourcePath); // Префаб из FBX (собран Editor-скриптом).
            if (prefab == null || visual == null) { Debug.LogWarning("[LunarCockpit] Модель " + ResourcePath + " не найдена — остаётся исходная примитивная кабина."); return b; } // Безопасный откат.
            GameObject inst = Instantiate(prefab, visual, false); // Временный экземпляр (все узлы в нуле).
            inst.name = "LunarRoverCockpit"; inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
            b.ModelInstance = inst; // Запоминаем.

            b.DashBody = Attach(FindDeep(inst.transform, "DashBody"), visual); // Торпедо/колонка — в координатах Visual.
            b.DashPanelFrame = Attach(FindDeep(inst.transform, "DashPanelFrame"), dashboardRoot); // Рамка приборки — в осях DashboardPanel.
            b.ConsoleFrame = Attach(FindDeep(inst.transform, "ConsoleFrame"), consoleRoot); // Рамка консоли — в осях CenterConsolePanel.
            b.CrtHousing = Attach(FindDeep(inst.transform, "CrtHousing"), dashboardRoot); // ЭЛТ-корпус — в осях DashboardPanel (вокруг RadarMonitor).
            ApplyCrtTilt(b.CrtHousing, van.RadarMonitorRoot); // v0.63: корпус радара/камеры бури слева на торпедо + наклонён в уровень с горизонтом приборной панели (вместе с RadarMonitor).
            b.SteeringWheelModel = Attach(FindDeep(inst.transform, "SteeringWheel"), wheelPivot); // Руль — в пивот вращения SteeringWheel.

            // Скрываем ТОЛЬКО старые визуальные примитивы; интерактивные объекты/коллайдеры/экраны остаются активными.
            b.HiddenLegacyCount += HideNamed(visual, VisualLegacyNames); // Старая торпеда, радио, бардачок, кронштейны, колонка.
            b.HiddenLegacyCount += HideNamed(dashboardRoot, DashboardLegacyNames); // Старая плоская подложка приборки.
            b.HiddenLegacyCount += HideNamed(consoleRoot, ConsoleLegacyNames); // Старая плоская подложка консоли.
            b.HiddenLegacyCount += HideNamed(wheelPivot, WheelLegacyNames); // Старый обод/спицы/ступица (пивот и IK сохранены).
            b.HiddenLegacyCount += HideNamed(monitorRoot, MonitorLegacyNames); // Старый короб ЭЛТ (Screen/CompassArrow/StatusLabel/PowerButton остаются).
            Transform radarStatus = monitorRoot != null ? FindDeep(monitorRoot, "RadarStatus") : null; // v0.63: строка «РАДАР · N FPS» больше не висит над козырьком; объект оставляем активным (текст обновляется), скрываем только рендер.
            if (radarStatus != null) { Renderer rsr = radarStatus.GetComponent<Renderer>(); if (rsr != null) rsr.enabled = false; }
            b.HiddenLegacyTextCount = HideLegacyCockpitLabels(visual, dashboardRoot, consoleRoot); // v0.60: старые висящие 3D-подписи клавиш/тумблеров скрыты — функции показаны светящимися пиктограммами модели.
            b.BindOverhead(visual); // v0.60: потолочная панель 4×4 с поручнем над лобовым стеклом (только визуал, без коллайдеров).

            // Слои/учёт/габариты новой модели.
            Transform[] roots = { b.DashBody, b.DashPanelFrame, b.ConsoleFrame, b.CrtHousing, b.SteeringWheelModel };
            int count = 0; Bounds localBounds = new Bounds(Vector3.zero, Vector3.zero); bool has = false; // Рендереры/габариты.
            Matrix4x4 toModel = visual.worldToLocalMatrix; // Матрица в локальные оси броневика.
            for (int ri = 0; ri < roots.Length; ri++) // По всем привязанным узлам.
            {
                if (roots[ri] == null) continue; // Нет узла.
                RuntimeKit.SetLayer(roots[ri].gameObject, Layers.Van); // Слой броневика (без коллайдеров).
                foreach (Renderer r in roots[ri].GetComponentsInChildren<Renderer>(false)) // Активные рендереры.
                {
                    if (r == null) continue; count++; // Считаем.
                    // v0.63: мелкие накладки-пиктограммы и легенды не отбрасывают «двойные» чёрные контуры-тени на панель.
                    string rn = r.name; bool decal = rn.StartsWith("ConsoleFrame_"); // Все детали консоли: убираем самозатенение-«двойники» на панели.
                    if (!decal) decal = rn.EndsWith("_KeyGlow") || rn.EndsWith("_Stitch") || rn.EndsWith("_Ink") || rn.EndsWith("_AmberDim") || rn.EndsWith("_AmberGlow") || rn.EndsWith("_DialFace") || rn.EndsWith("_NeedleRed") || rn.EndsWith("_RedGlow") || rn.EndsWith("_GreenGlow") || rn.EndsWith("_KeyCap");
                    if (decal) { MeshRenderer dmr = r as MeshRenderer; if (dmr != null) dmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; } // Тени от плоских деталей выключаем.
                    MeshFilter mf = r.GetComponent<MeshFilter>(); Mesh src = (r is MeshRenderer && mf != null) ? mf.sharedMesh : null; // Меш.
                    if (src == null) continue; // Пропускаем без меша.
                    Matrix4x4 m = toModel * r.transform.localToWorldMatrix; // Матрица в оси броневика.
                    Vector3 min = src.bounds.min, max = src.bounds.max; // Углы.
                    for (int c = 0; c < 8; c++) // 8 углов габарита.
                    {
                        Vector3 lp = m.MultiplyPoint3x4(new Vector3((c & 1) == 0 ? min.x : max.x, (c & 2) == 0 ? min.y : max.y, (c & 4) == 0 ? min.z : max.z));
                        if (!has) { localBounds = new Bounds(lp, Vector3.zero); has = true; } else localBounds.Encapsulate(lp); // Расширяем.
                    }
                }
            }
            b.BoundRenderers = count; b.ModelLocalBounds = localBounds; b.Applied = true; // Готово.
            Debug.Log($"[LunarCockpit] Resources.Load('{ResourcePath}') -> {prefab.name} OK; ретро-кабина подключена: renderers={count}, hiddenLegacy={b.HiddenLegacyCount}, hiddenText={b.HiddenLegacyTextCount}, nodes={CountNodes(roots)}, overhead={(b.OverheadApplied ? b.OverheadRenderers : 0)}"); // Лог.
            return b; // Результат.
        }

        // v0.60: подключает потолочную панель 4×4 с поручнем (OverheadShutterPanel) под потолком над лобовым стеклом.
        void BindOverhead(Transform visual)
        {
            if (visual == null) return; // Нет визуала.
            GameObject prefab = Resources.Load<GameObject>(OverheadResourcePath); // Prefab из FBX (собирается Editor-скриптом).
            if (prefab == null) return; // Модель ещё не собрана — тихо остаёмся без панели.
            GameObject inst = Instantiate(prefab, visual, false); // Дочерний визуалу.
            inst.name = "OverheadShutterPanelModel"; // Имя экземпляра.
            inst.transform.localPosition = OverheadLocalPosition; inst.transform.localRotation = Quaternion.Euler(OverheadLocalEuler); inst.transform.localScale = Vector3.one; // Крепление под потолком над лобовым.
            Transform anchor = FindDeep(inst.transform, "OverheadShutterPanel"); // Корневой узел модели (если есть).
            OverheadInstance = inst; OverheadPanel = anchor != null ? anchor : inst.transform; // Запоминаем.
            RuntimeKit.SetLayer(inst, Layers.Van); // Слой броневика (без коллайдеров — Raycast кнопок не затрагивается).
            int n = 0; foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(false)) if (r != null) n++; // Считаем рендереры.
            OverheadRenderers = n; // Запоминаем.
            // Мягкая тёплая подсветка лицевой панели (как лампы приборки): делает клавиши/поручень читаемыми в тени потолка.
            GameObject lightGo = new GameObject("OverheadPanelLight"); lightGo.transform.SetParent(inst.transform, false); // Дочерний панели.
            lightGo.transform.localPosition = new Vector3(0f, -0.02f, -0.28f); // Перед лицевой панелью (локальная -Z — нормаль вниз-назад к экипажу).
            Light glow = lightGo.AddComponent<Light>(); glow.type = LightType.Point; glow.color = new Color(1f, 0.80f, 0.56f); glow.intensity = 0.95f; glow.range = 1.7f; glow.shadows = LightShadows.None; // Мягкий тёплый свет без теней.
        }

        // v0.60: скрывает старые TextMesh-подписи тумблеров/кнопок консоли (пиктограммы встроены в новую модель кабины).
        static int HideLegacyCockpitLabels(Transform visual, Transform dashboardRoot, Transform consoleRoot)
        {
            int hidden = 0; // Счётчик.
            string[] dashLabels = { "LabelHeadlights", "LabelInterior" }; // Подписи двух тумблеров приборки.
            if (dashboardRoot != null)
            {
                hidden += HideNamed(dashboardRoot, dashLabels);
                CockpitInteractiveButton[] dashButtons = dashboardRoot.GetComponentsInChildren<CockpitInteractiveButton>(true); // Кнопка питания радара и т.п.
                for (int i = 0; i < dashButtons.Length; i++) { if (dashButtons[i] == null) continue; Transform label = dashButtons[i].transform.Find("Label"); if (label != null && label.gameObject.activeSelf) { label.gameObject.SetActive(false); hidden++; } } // v0.63: убираем 3D-текст «РАДАР» с экрана/кнопки.
            }
            if (consoleRoot != null) // Заголовок консоли и подписи пяти кнопок.
            {
                hidden += HideNamed(consoleRoot, new[] { "ConsoleTitle" });
                CockpitInteractiveButton[] buttons = consoleRoot.GetComponentsInChildren<CockpitInteractiveButton>(true);
                for (int i = 0; i < buttons.Length; i++)
                {
                    if (buttons[i] == null) continue; // Нет кнопки.
                    Transform label = buttons[i].transform.Find("Label"); if (label != null && label.gameObject.activeSelf) { label.gameObject.SetActive(false); hidden++; } // Скрываем TextMesh-подпись.
                }
            }
            return hidden; // Сколько скрыто.
        }

        static Transform Attach(Transform node, Transform parent)
        {
            if (node == null || parent == null) return null; // Нет узла/родителя.
            node.SetParent(parent, false); node.localPosition = Vector3.zero; node.localRotation = Quaternion.identity; node.localScale = Vector3.one; node.gameObject.SetActive(true); // В локальный ноль родителя.
            return node; // Готово.
        }

        static int HideNamed(Transform parent, string[] names)
        {
            if (parent == null || names == null) return 0; // Нет родителя/списка.
            int hidden = 0; // Счётчик.
            for (int i = 0; i < names.Length; i++) // По именам.
            {
                Transform t = parent.Find(names[i]); if (t == null) continue; // Нет такого ребёнка.
                if (t.gameObject.activeSelf) { t.gameObject.SetActive(false); hidden++; } // Скрываем только визуал (Transform остаётся для тестов/совместимости).
            }
            return hidden; // Сколько скрыто.
        }

        static int CountNodes(Transform[] roots)
        {
            int n = 0; for (int i = 0; i < roots.Length; i++) if (roots[i] != null) n++; return n; // Сколько узлов привязано.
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
