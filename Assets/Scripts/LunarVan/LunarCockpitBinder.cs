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

        public bool Applied { get; private set; } // Кабина подключена.
        public GameObject ModelInstance { get; private set; } // Экземпляр визуальной модели.
        public Transform DashBody { get; private set; } // Торпедо/колонка в координатах Visual.
        public Transform DashPanelFrame { get; private set; } // Рамка/козырёк приборки в локальных осях DashboardPanel.
        public Transform ConsoleFrame { get; private set; } // Рамка/гнёзда кнопок в локальных осях CenterConsolePanel.
        public Transform CrtHousing { get; private set; } // Пузатый ЭЛТ-корпус в локальных осях DashboardPanel.
        public Transform SteeringWheelModel { get; private set; } // Руль в локальных осях пивота SteeringWheel.
        public int HiddenLegacyCount { get; private set; } // Сколько старых примитивов скрыто.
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
            b.SteeringWheelModel = Attach(FindDeep(inst.transform, "SteeringWheel"), wheelPivot); // Руль — в пивот вращения SteeringWheel.

            // Скрываем ТОЛЬКО старые визуальные примитивы; интерактивные объекты/коллайдеры/экраны остаются активными.
            b.HiddenLegacyCount += HideNamed(visual, VisualLegacyNames); // Старая торпеда, радио, бардачок, кронштейны, колонка.
            b.HiddenLegacyCount += HideNamed(dashboardRoot, DashboardLegacyNames); // Старая плоская подложка приборки.
            b.HiddenLegacyCount += HideNamed(consoleRoot, ConsoleLegacyNames); // Старая плоская подложка консоли.
            b.HiddenLegacyCount += HideNamed(wheelPivot, WheelLegacyNames); // Старый обод/спицы/ступица (пивот и IK сохранены).
            b.HiddenLegacyCount += HideNamed(monitorRoot, MonitorLegacyNames); // Старый короб ЭЛТ (Screen/CompassArrow/StatusLabel/PowerButton остаются).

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
            Debug.Log($"[LunarCockpit] Resources.Load('{ResourcePath}') -> {prefab.name} OK; ретро-кабина подключена: renderers={count}, hiddenLegacy={b.HiddenLegacyCount}, nodes={CountNodes(roots)}"); // Лог.
            return b; // Результат.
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
