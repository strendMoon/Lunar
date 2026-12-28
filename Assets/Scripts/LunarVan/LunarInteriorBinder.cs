using System.Collections.Generic; // List.
using UnityEngine; // GameObject, Transform, Renderer, Bounds, Resources.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.44: подключает 6 стилизованных ретро-индустриальных модулей салона из FBX (Blender):
    /// Workbench, CrystalReactor, DynamoCrank (+ CrankHandle), CassetteDeck (+ CassetteDoor), FuseBox, PilotSeat.
    /// Заменяет только старые визуальные примитивы; коллайдеры, VanInteriorInteractable, Workbench-маркер,
    /// LED/экранчики/кристалл/свет и вся логика E/ЛКМ и сети остаются нетронутыми.
    /// </summary>
    public class LunarInteriorBinder : MonoBehaviour
    {
        public const string ResourceDir = "Prototype/Interior/"; // Префабы модулей в Resources.
        public const string FbxDir = "Assets/Models/Vehicle/Interior/"; // Исходные FBX.
        public const float SmallCabinDetailScale = 1.05f; // v1.37: мелкие настенные модули салона чуть крупнее — читаются солиднее.

        public bool Applied { get; private set; } // Модули подключены.
        public int ModelsApplied { get; private set; } // Сколько моделей реально подключено.
        public int HiddenLegacyCount { get; private set; } // Сколько старых примитивов скрыто.
        public int BoundRenderers { get; private set; } // Сколько рендереров в новых моделях.
        public Transform WorkbenchModel { get; private set; } // Модель верстака (под Workbench).
        public Transform CrystalReactorModel { get; private set; } // Модель энергоприёмника (под CrystalEnergyReceiver).
        public Transform FuseBoxModel { get; private set; } // Модель щитка (под FuseDiagnosticsPanel).
        public Transform DriverSeatModel { get; private set; } // Кресло водителя (под DriverSeat).
        public Transform PassengerSeatModel { get; private set; } // Кресло пассажира (под PassengerSeat).
        public Transform CassetteDeckRoot { get; private set; } // Новый настенный кассетный плеер (под Visual).
        public Transform CassetteDoor { get; private set; } // Дочерний пивот крышки кассетного отсека.
        public Transform DynamoCrankRoot { get; private set; } // Новый настенный блок динамо (под Visual).
        public Transform CrankHandle { get; private set; } // Дочерний пивот 3D-рукоятки CrankHandle.
        public LunarInteriorAnimator Animator { get; private set; } // Аниматор крышки/рукоятки.

        // Подключает все 6 модулей. Вызывается из VanRig.Create после BuildVisuals/BindCockpitModel.
        public static LunarInteriorBinder Bind(VanRig van, Transform visual)
        {
            LunarInteriorBinder b = van.gameObject.AddComponent<LunarInteriorBinder>(); // Компонент-привязка.
            if (van == null || visual == null) return b; // Защита.

            // --- 1. Рабочие модули вдоль стен: верстак (левая стена), генератор и щиток (правая стена) ---
            Transform wbRoot = van.WorkbenchRoot; // Существующий корень верстака (с масштабом -1,.82,1 и коллайдером).
            if (wbRoot != null)
            {
                b.HiddenLegacyCount += HideAllExcept(wbRoot, "WorkbenchLight", "CraftSpark"); // Оставляем рабочий свет и искру сборки.
                Transform inst = InstantiateModel("Workbench", wbRoot); // Новая модель в локальный ноль корня.
                if (inst != null) { inst.name = "WorkbenchModel"; b.WorkbenchModel = inst; b.ModelsApplied++; }
            }
            Transform genRoot = van.GeneratorTransform; // Корень кристального энергоприёмника (rot Y=90°, коллайдер/Interactable).
            if (genRoot != null)
            {
                b.HiddenLegacyCount += HideAllExcept(genRoot, "CrystalCore", "GeneratorLight"); // Оставляем живой кристалл и свет.
                Transform inst = InstantiateModel("CrystalReactor", genRoot);
                if (inst != null) { inst.name = "CrystalReactorModel"; inst.localScale = Vector3.one * SmallCabinDetailScale; b.CrystalReactorModel = inst; b.ModelsApplied++; }
            }
            Transform fuseRoot = van.FusePanelTransform; // Корень щитка предохранителей (коллайдер/Interactable).
            if (fuseRoot != null)
            {
                b.HiddenLegacyCount += HideAllExcept(fuseRoot, "FuseLed"); // Оставляем функциональный светодиод состояния.
                Transform inst = InstantiateModel("FuseBox", fuseRoot);
                if (inst != null) { inst.name = "FuseBoxModel"; inst.localScale = Vector3.one * SmallCabinDetailScale; b.FuseBoxModel = inst; b.ModelsApplied++; }
            }

            // --- 2. Только два передних кресла: одна модель PilotSeat под каждым существующим корнем ---
            Transform driverSeat = visual.Find("DriverSeat"); Transform passengerSeat = visual.Find("PassengerSeat"); // Корни кресел.
            if (driverSeat != null)
            {
                b.HiddenLegacyCount += HideNamed(driverSeat, "Base", "Back", "Frame"); // Старые примитивы кресла.
                Transform inst = InstantiateModel("PilotSeat", driverSeat); // В локальный ноль кресла (высота подушки 1.40 сохранена).
                if (inst != null) { inst.name = "PilotChairModel"; b.DriverSeatModel = inst; b.ModelsApplied++; }
            }
            if (passengerSeat != null)
            {
                b.HiddenLegacyCount += HideNamed(passengerSeat, "Base", "Back", "Frame");
                Transform inst = InstantiateModel("PilotSeat", passengerSeat);
                if (inst != null) { inst.name = "PilotChairModel"; b.PassengerSeatModel = inst; b.ModelsApplied++; }
            }

            // --- 3. Новые настенные модули: кассетный плеер и ручная динамо-машина (левая стена между верстаком и кабиной) ---
            b.CassetteDeckRoot = PlaceWallModule(visual, "CassetteDeck", new Vector3(-1.520f, 1.700f, 0.550f)); // Плеер на левой стене, лицом в салон (+X).
            if (b.CassetteDeckRoot != null)
            {
                b.CassetteDeckRoot.localScale = Vector3.one * SmallCabinDetailScale; // v1.37: мелкий модуль чуть крупнее.
                b.CassetteDoor = FindDeep(b.CassetteDeckRoot, "CassetteDoor"); // Дочерний пивот крышки.
                b.ModelsApplied++; // Учтено.
            }
            b.DynamoCrankRoot = PlaceWallModule(visual, "DynamoCrank", new Vector3(-1.520f, 1.660f, 1.400f)); // Динамо на левой стене ближе к кабине.
            if (b.DynamoCrankRoot != null)
            {
                b.DynamoCrankRoot.localScale = Vector3.one * SmallCabinDetailScale; // v1.37: мелкий модуль чуть крупнее.
                b.CrankHandle = FindDeep(b.DynamoCrankRoot, "CrankHandle"); // Отдельная дочерняя рукоятка.
                b.ModelsApplied++; // Учтено.
            }

            // --- 4. Подсчёт рендереров, слои, аниматор ---
            Transform[] roots = { b.WorkbenchModel, b.CrystalReactorModel, b.FuseBoxModel, b.DriverSeatModel, b.PassengerSeatModel, b.CassetteDeckRoot, b.DynamoCrankRoot };
            int count = 0; // Рендереры.
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null) continue; // Нет узла.
                RuntimeKit.SetLayer(roots[i].gameObject, Layers.Van); // Слой броневика (коллайдеров у новых мешей нет).
                foreach (Renderer r in roots[i].GetComponentsInChildren<Renderer>(false)) if (r != null) count++; // Считаем.
            }
            if (b.CassetteDoor != null) RuntimeKit.SetLayer(b.CassetteDoor.gameObject, Layers.Van); // Слой крышке.
            if (b.CrankHandle != null) RuntimeKit.SetLayer(b.CrankHandle.gameObject, Layers.Van); // Слой рукоятке.
            b.BoundRenderers = count; b.Animator = van.gameObject.AddComponent<LunarInteriorAnimator>(); // Аниматор на корне броневика.
            b.Animator.Van = van; b.Animator.CassetteDoor = b.CassetteDoor; b.Animator.CrankHandle = b.CrankHandle; b.Animator.DynamoCrankRoot = b.DynamoCrankRoot; // Ссылки.
            b.Applied = b.ModelsApplied > 0; // Успех.
            Debug.Log($"[LunarInterior] модули салона подключены: models={b.ModelsApplied}/7 (Workbench+CrystalReactor+FuseBox+2×PilotSeat+CassetteDeck+DynamoCrank), renderers={count}, hiddenLegacy={b.HiddenLegacyCount}, crank={(b.CrankHandle != null)}, cassetteDoor={(b.CassetteDoor != null)}"); // Лог.
            return b; // Готово.
        }

        static Transform InstantiateModel(string model, Transform parent)
        {
            GameObject prefab = Resources.Load<GameObject>(ResourceDir + model); // Префаб из Resources.
            if (prefab == null) { Debug.LogWarning("[LunarInterior] Префаб не найден: " + ResourceDir + model + " — остаётся старый визуал."); return null; } // Откат.
            GameObject inst = Instantiate(prefab, parent, false); // Экземпляр в родителя.
            inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one; // В локальный ноль.
            return inst.transform; // Готово.
        }

        static Transform PlaceWallModule(Transform visual, string model, Vector3 localPos)
        {
            GameObject prefab = Resources.Load<GameObject>(ResourceDir + model); // Префаб.
            if (prefab == null) { Debug.LogWarning("[LunarInterior] Префаб не найден: " + ResourceDir + model); return null; } // Откат.
            GameObject holder = new GameObject(model); holder.transform.SetParent(visual, false); // Новый настенный корень.
            holder.transform.localPosition = localPos; holder.transform.localRotation = Quaternion.identity; holder.transform.localScale = Vector3.one; // Позиция вдоль стены.
            GameObject inst = Instantiate(prefab, holder.transform, false); // Модель внутри.
            inst.name = model + "Model"; inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one; // Локальный ноль (сохраняя CassetteDoor/CrankHandle).
            return holder.transform; // Корень.
        }

        static int HideAllExcept(Transform parent, params string[] keep)
        {
            if (parent == null) return 0; // Нет родителя.
            int hidden = 0; List<Transform> children = new List<Transform>(); // Снимок детей (чтобы не задеть новую модель).
            for (int i = 0; i < parent.childCount; i++) children.Add(parent.GetChild(i)); // Собираем.
            for (int i = 0; i < children.Count; i++)
            {
                Transform c = children[i]; if (c == null) continue; // Защита.
                bool skip = false; for (int k = 0; k < keep.Length; k++) if (c.name == keep[k]) { skip = true; break; } // Оставляем функциональные объекты.
                if (skip) continue; // Пропускаем.
                if (c.gameObject.activeSelf) { c.gameObject.SetActive(false); hidden++; } // Скрываем визуал.
            }
            return hidden; // Сколько скрыто.
        }

        static int HideNamed(Transform parent, params string[] names)
        {
            if (parent == null) return 0; int hidden = 0; // Нет родителя.
            for (int i = 0; i < names.Length; i++) { Transform t = parent.Find(names[i]); if (t != null && t.gameObject.activeSelf) { t.gameObject.SetActive(false); hidden++; } } // Скрываем.
            return hidden; // Итог.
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
