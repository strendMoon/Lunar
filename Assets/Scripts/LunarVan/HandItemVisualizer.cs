using UnityEngine; // MonoBehaviour, Transform, GameObject, Quaternion, Vector3, Mathf, Time, Resources.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// 3D-модели предметов в руках (v0.22). Все предметы строятся из примитивов в локальных осях +Z (вперёд),
    /// без коллайдеров; материалы кэшируются через RuntimeKit.Lit.
    /// </summary>
    public static class HandItemModels
    {
        // Сопоставляет id предмета инвентаря с ключом 3D-модели (резак/кирка/мини-буровая/кристалл/фильтр/ремкомплект и т.д.).
        public static string ResolveKey(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return ""; // Пустые руки.
            switch (itemId)
            {
                case "scanner": case "laser_cutter": return "laser_cutter"; // Ручной лазерный резак (сканер → резак).
                case "reinforced_cutter": return "reinforced_cutter"; // Усиленный лазерный резак (v0.23).
                case "multitool": case "minidrill": return "minidrill"; // Переносная мини-буровая установка.
                case "pickaxe": return "pickaxe"; // Кирка.
                case "crystal": return "crystal"; // Добытый кристалл.
                case "rad_filter": return "rad_filter"; // Фильтр от радиации.
                case "repair_kit": return "repair_kit"; // Ремкомплект.
                default: return itemId; // Остальные предметы (металлолом, лёд, доски, экипировка и т.д.).
            }
        }

        // Строит 3D-модель предмета как дочерний объект parent (в локальном нуле).
        public static GameObject Build(string itemId, Transform parent, string name = "HandItemModel")
        {
            string key = ResolveKey(itemId); // Ключ модели.
            GameObject root = new GameObject(name + "_" + (string.IsNullOrEmpty(key) ? "empty" : key)); // Корень модели.
            root.transform.SetParent(parent, false); // В сокет.
            root.transform.localPosition = Vector3.zero; root.transform.localRotation = Quaternion.identity; root.transform.localScale = Vector3.one; // Локальные оси.
            if (string.IsNullOrEmpty(key)) { root.SetActive(false); return root; } // Нет предмета — пустая модель.
            Material metal = RuntimeKit.Lit("HandMetal", new Color(0.52f, 0.55f, 0.60f), 0.55f, 0.38f); // Металл.
            Material dark = RuntimeKit.Lit("HandDark", new Color(0.11f, 0.13f, 0.17f), 0.35f, 0.30f); // Тёмный композит.
            Material yellow = RuntimeKit.Lit("HandYellow", new Color(0.95f, 0.72f, 0.22f), 0.25f, 0.35f, new Color(0.35f, 0.24f, 0.05f)); // Жёлтый акцент.
            Material cyan = RuntimeKit.Lit("HandCyan", new Color(0.25f, 0.82f, 0.96f), 0.2f, 0.4f, new Color(0.25f, 1.0f, 1.4f)); // Бирюзовое свечение.
            Material purple = RuntimeKit.Lit("HandCrystal", new Color(0.58f, 0.38f, 0.95f), 0.1f, 0.5f, new Color(0.8f, 0.38f, 1.7f)); // Кристалл.
            Material red = RuntimeKit.Lit("HandRed", new Color(0.78f, 0.12f, 0.10f), 0.2f, 0.4f, new Color(0.35f, 0.04f, 0.03f)); // Красный корпус.
            Material white = RuntimeKit.Lit("HandWhite", new Color(0.88f, 0.88f, 0.85f), 0.25f, 0.35f); // Светлый корпус.
            Material green = RuntimeKit.Lit("HandGreen", new Color(0.18f, 0.48f, 0.32f), 0.2f, 0.35f); // Плата/электроника.
            Material wood = RuntimeKit.Lit("HandWood", new Color(0.62f, 0.43f, 0.24f), 0.1f, 0.25f); // Доска/рукоять.
            Material ice = RuntimeKit.Lit("HandIce", new Color(0.55f, 0.85f, 0.95f), 0.1f, 0.5f, new Color(0.18f, 0.45f, 0.65f)); // Лёд.
            Material blue = RuntimeKit.Lit("HandBlue", new Color(0.22f, 0.34f, 0.72f), 0.2f, 0.4f); // Синий корпус.
            void B(string n, Vector3 p, Vector3 s, Material m, Vector3? e = null) => RuntimeKit.Primitive(PrimitiveType.Cube, n, root.transform, p, s, m, 0, false, 0.25f, e); // Куб.
            void C(string n, Vector3 p, Vector3 s, Material m, Vector3? e = null) => RuntimeKit.Primitive(PrimitiveType.Cylinder, n, root.transform, p, s, m, 0, false, 0.25f, e ?? new Vector3(90f, 0f, 0f)); // Цилиндр вдоль Z (цилиндр Unity по Y, повёрнут на 90° по X).
            void S(string n, Vector3 p, Vector3 s, Material m) => RuntimeKit.Primitive(PrimitiveType.Sphere, n, root.transform, p, s, m, 0, false); // Сфера.

            switch (key)
            {
                case "laser_cutter": // Ручной лазерный резак / сканер.
                    B("Grip", new Vector3(0f, -0.055f, -0.04f), new Vector3(0.045f, 0.11f, 0.05f), dark, new Vector3(-12f, 0f, 0f)); // Рукоять.
                    B("Body", new Vector3(0f, 0.005f, 0.03f), new Vector3(0.075f, 0.075f, 0.17f), metal); // Корпус.
                    B("Stripe", new Vector3(0f, 0.045f, 0.03f), new Vector3(0.078f, 0.012f, 0.12f), yellow); // Жёлтая полоса.
                    C("Emitter", new Vector3(0f, 0.005f, 0.16f), new Vector3(0.058f, 0.075f, 0.058f), dark); // Излучатель.
                    S("Lens", new Vector3(0f, 0.005f, 0.24f), new Vector3(0.038f, 0.038f, 0.038f), cyan); // Светящаяся линза.
                    C("Cell", new Vector3(0.052f, 0.0f, -0.02f), new Vector3(0.032f, 0.055f, 0.032f), cyan); // Энергоячейка сбоку.
                    break;
                case "reinforced_cutter": // Усиленный лазерный резак (v0.23): массивный корпус, twin-излучатель, оранжевый акцент.
                    B("Grip", new Vector3(0f, -0.06f, -0.04f), new Vector3(0.05f, 0.12f, 0.055f), dark, new Vector3(-12f, 0f, 0f)); // Рукоять.
                    B("Body", new Vector3(0f, 0.006f, 0.035f), new Vector3(0.09f, 0.085f, 0.20f), red); // Усиленный корпус.
                    B("ArmorTop", new Vector3(0f, 0.052f, 0.03f), new Vector3(0.095f, 0.02f, 0.15f), metal); // Броненакладка.
                    B("Stripe", new Vector3(0f, 0.045f, 0.03f), new Vector3(0.094f, 0.014f, 0.10f), yellow); // Жёлтая полоса.
                    C("EmitterTop", new Vector3(-0.022f, 0.012f, 0.19f), new Vector3(0.042f, 0.06f, 0.042f), dark); // Верхний излучатель.
                    C("EmitterBottom", new Vector3(0.022f, 0.012f, 0.19f), new Vector3(0.042f, 0.06f, 0.042f), dark); // Нижний излучатель.
                    S("LensTop", new Vector3(-0.022f, 0.012f, 0.26f), new Vector3(0.034f, 0.034f, 0.034f), cyan); // Линза 1.
                    S("LensBottom", new Vector3(0.022f, 0.012f, 0.26f), new Vector3(0.034f, 0.034f, 0.034f), cyan); // Линза 2.
                    C("Cell", new Vector3(0f, 0.085f, -0.02f), new Vector3(0.045f, 0.06f, 0.045f), cyan); // Доп. энергоячейка.
                    B("Core", new Vector3(0.052f, 0.0f, 0.0f), new Vector3(0.02f, 0.06f, 0.06f), yellow); // Оранжевый/жёлтый индикатор.
                    break;
                case "minidrill": // Переносная мини-буровая установка / мультитул.
                    B("Motor", new Vector3(0f, 0.01f, 0.01f), new Vector3(0.085f, 0.095f, 0.16f), yellow); // Моторный корпус.
                    B("GripL", new Vector3(-0.045f, -0.06f, -0.03f), new Vector3(0.035f, 0.10f, 0.04f), dark); // Рукоять.
                    B("GripRear", new Vector3(0f, -0.045f, -0.09f), new Vector3(0.04f, 0.09f, 0.045f), dark, new Vector3(-18f, 0f, 0f)); // Задняя рукоять.
                    C("Gearbox", new Vector3(0f, 0.01f, 0.12f), new Vector3(0.07f, 0.05f, 0.07f), metal); // Редуктор.
                    C("Chuck", new Vector3(0f, 0.01f, 0.18f), new Vector3(0.046f, 0.035f, 0.046f), dark); // Патрон.
                    C("Bit", new Vector3(0f, 0.01f, 0.27f), new Vector3(0.022f, 0.10f, 0.022f), metal); // Бур.
                    S("Led", new Vector3(0f, 0.06f, 0.07f), new Vector3(0.026f, 0.026f, 0.026f), cyan); // Светодиод.
                    break;
                case "pickaxe": // Кирка.
                    C("Shaft", new Vector3(0f, 0.02f, 0f), new Vector3(0.032f, 0.18f, 0.032f), wood, new Vector3(0f, 0f, 90f)); // Рукоять (вдоль Z).
                    B("Head", new Vector3(0f, 0.03f, 0.19f), new Vector3(0.07f, 0.20f, 0.07f), metal, new Vector3(0f, 0f, 0f)); // Головка.
                    B("TipL", new Vector3(-0.10f, 0.03f, 0.19f), new Vector3(0.15f, 0.045f, 0.045f), metal, new Vector3(0f, 0f, 18f)); // Левый клюв.
                    B("TipR", new Vector3(0.10f, 0.03f, 0.19f), new Vector3(0.15f, 0.045f, 0.045f), metal, new Vector3(0f, 0f, -18f)); // Правый клюв.
                    B("GripWrap", new Vector3(0f, 0.02f, -0.08f), new Vector3(0.04f, 0.10f, 0.04f), yellow); // Жёлтая обмотка.
                    break;
                case "crystal": // Добытый кристалл (друза).
                    B("Core", new Vector3(0f, 0.02f, 0.02f), new Vector3(0.075f, 0.15f, 0.075f), purple, new Vector3(0f, 25f, 45f)); // Центральный кристалл.
                    B("ShardL", new Vector3(-0.055f, -0.02f, 0.01f), new Vector3(0.045f, 0.10f, 0.045f), purple, new Vector3(8f, -20f, -24f)); // Боковой шард.
                    B("ShardR", new Vector3(0.055f, -0.03f, 0.0f), new Vector3(0.04f, 0.085f, 0.04f), cyan, new Vector3(-8f, 35f, 22f)); // Боковой шард.
                    S("Glow", new Vector3(0f, 0.01f, 0.03f), new Vector3(0.08f, 0.12f, 0.08f), purple); // Мягкое ядро свечения.
                    break;
                case "rad_filter": // Фильтр от радиации (сменный картридж).
                    C("Cartridge", new Vector3(0f, 0f, 0.02f), new Vector3(0.105f, 0.105f, 0.105f), white, Vector3.zero); // Белый цилиндр (вертикально).
                    C("CapTop", new Vector3(0f, 0.115f, 0.02f), new Vector3(0.09f, 0.025f, 0.09f), cyan, Vector3.zero); // Бирюзовая крышка.
                    C("CapBottom", new Vector3(0f, -0.115f, 0.02f), new Vector3(0.09f, 0.025f, 0.09f), dark, Vector3.zero); // Тёмный низ.
                    B("Vent", new Vector3(0f, 0.02f, 0.09f), new Vector3(0.11f, 0.10f, 0.025f), dark); // Вентиляционная решётка.
                    B("Band", new Vector3(0f, 0.02f, 0.04f), new Vector3(0.112f, 0.025f, 0.112f), yellow); // Жёлтый поясок.
                    break;
                case "repair_kit": // Ремкомплект (красный ящик).
                    B("Box", new Vector3(0f, 0f, 0.03f), new Vector3(0.20f, 0.13f, 0.11f), red); // Корпус ящика.
                    B("Handle", new Vector3(0f, 0.085f, 0.01f), new Vector3(0.10f, 0.035f, 0.035f), dark); // Ручка.
                    B("CrossH", new Vector3(0f, 0.005f, 0.088f), new Vector3(0.095f, 0.025f, 0.012f), yellow); // Крест горизонталь.
                    B("CrossV", new Vector3(0f, 0.005f, 0.088f), new Vector3(0.025f, 0.085f, 0.012f), yellow); // Крест вертикаль.
                    B("Latch", new Vector3(0f, -0.06f, 0.09f), new Vector3(0.055f, 0.025f, 0.02f), metal); // Замок.
                    break;
                case "metal_scrap": // Металлолом.
                    B("PlateA", new Vector3(-0.03f, 0f, 0.02f), new Vector3(0.13f, 0.03f, 0.09f), metal, new Vector3(12f, 20f, 8f)); // Пластина.
                    B("PlateB", new Vector3(0.035f, 0.03f, 0.0f), new Vector3(0.11f, 0.035f, 0.08f), dark, new Vector3(-8f, -25f, 14f)); // Вторая пластина.
                    C("Bolt", new Vector3(0f, -0.02f, 0.06f), new Vector3(0.035f, 0.055f, 0.035f), metal); // Болт.
                    break;
                case "ice": // Лёд.
                    B("IceA", new Vector3(0f, 0.01f, 0.02f), new Vector3(0.10f, 0.12f, 0.09f), ice, new Vector3(10f, 25f, 12f)); // Ледяной блок.
                    B("IceB", new Vector3(-0.055f, -0.02f, 0.0f), new Vector3(0.06f, 0.08f, 0.06f), ice, new Vector3(-15f, -20f, 20f)); // Осколок.
                    break;
                case "planks": // Доска.
                    B("Board", new Vector3(0f, 0f, 0.03f), new Vector3(0.085f, 0.045f, 0.34f), wood); // Доска вдоль Z.
                    B("Nail", new Vector3(0f, 0.028f, 0.16f), new Vector3(0.02f, 0.01f, 0.02f), metal); // Гвоздь.
                    break;
                case "electronics": // Электроника.
                    B("Board", new Vector3(0f, 0f, 0.03f), new Vector3(0.14f, 0.025f, 0.11f), green); // Плата.
                    B("ChipA", new Vector3(-0.03f, 0.03f, 0.03f), new Vector3(0.045f, 0.03f, 0.045f), dark); // Чип.
                    B("ChipB", new Vector3(0.035f, 0.025f, 0.05f), new Vector3(0.035f, 0.025f, 0.03f), metal); // Чип.
                    S("Led", new Vector3(0.045f, 0.03f, 0.01f), new Vector3(0.02f, 0.02f, 0.02f), cyan); // Светодиод.
                    break;
                case "polymer": // Полимеры.
                    C("Roll", new Vector3(0f, 0f, 0.02f), new Vector3(0.10f, 0.08f, 0.10f), blue, Vector3.zero); // Рулон.
                    C("Core", new Vector3(0f, 0.13f, 0.02f), new Vector3(0.05f, 0.04f, 0.05f), dark, Vector3.zero); // Сердцевина.
                    break;
                case "helmet": // Шлем скафандра.
                    S("Dome", new Vector3(0f, 0.02f, 0.03f), new Vector3(0.20f, 0.20f, 0.20f), white); // Купол.
                    S("Visor", new Vector3(0f, 0.02f, 0.13f), new Vector3(0.14f, 0.11f, 0.09f), dark); // Визор.
                    B("Stripe", new Vector3(0f, 0.12f, 0.03f), new Vector3(0.06f, 0.015f, 0.16f), yellow); // Полоса.
                    break;
                case "jacket": // Куртка скафандра.
                    B("Body", new Vector3(0f, 0f, 0.02f), new Vector3(0.20f, 0.20f, 0.11f), dark); // Корпус куртки.
                    B("Zip", new Vector3(0f, 0f, 0.08f), new Vector3(0.025f, 0.18f, 0.015f), yellow); // Молния.
                    B("Stripe", new Vector3(0f, 0.05f, 0.085f), new Vector3(0.14f, 0.035f, 0.015f), cyan); // Полоса.
                    break;
                case "pants": // Штаны скафандра.
                    B("LegL", new Vector3(-0.055f, 0f, 0.02f), new Vector3(0.08f, 0.20f, 0.10f), blue); // Левая штанина.
                    B("LegR", new Vector3(0.055f, 0f, 0.02f), new Vector3(0.08f, 0.20f, 0.10f), blue); // Правая штанина.
                    B("Belt", new Vector3(0f, 0.09f, 0.02f), new Vector3(0.19f, 0.035f, 0.11f), dark); // Пояс.
                    break;
                case "shoes": // Ботинки.
                    B("BootL", new Vector3(-0.06f, -0.02f, 0.03f), new Vector3(0.09f, 0.08f, 0.17f), dark); // Левый ботинок.
                    B("BootR", new Vector3(0.06f, -0.02f, 0.03f), new Vector3(0.09f, 0.08f, 0.17f), dark); // Правый ботинок.
                    B("ToeL", new Vector3(-0.06f, -0.04f, 0.115f), new Vector3(0.08f, 0.03f, 0.04f), yellow); // Носок.
                    B("ToeR", new Vector3(0.06f, -0.04f, 0.115f), new Vector3(0.08f, 0.03f, 0.04f), yellow); // Носок.
                    break;
                case "o2_pack": case "oxygen_tank": // Рюкзак/баллон кислорода.
                    C("Tank", new Vector3(0f, 0.02f, 0.02f), new Vector3(0.13f, 0.15f, 0.13f), cyan, Vector3.zero); // Баллон.
                    C("Cap", new Vector3(0f, 0.19f, 0.02f), new Vector3(0.08f, 0.035f, 0.08f), yellow, Vector3.zero); // Жёлтый колпачок.
                    B("Valve", new Vector3(0.045f, 0.17f, 0.02f), new Vector3(0.04f, 0.04f, 0.04f), metal); // Вентиль.
                    break;
                case "alloy": // Очищенный сплав (слиток).
                    B("Ingot", new Vector3(0f, 0f, 0.02f), new Vector3(0.14f, 0.055f, 0.20f), metal, new Vector3(0f, 0f, 0f)); // Слиток.
                    B("Stripe", new Vector3(0f, 0.035f, 0.02f), new Vector3(0.10f, 0.015f, 0.14f), cyan); // Полоса.
                    break;
                case "energy_cell": // Энергоячейка.
                    C("Cell", new Vector3(0f, 0.01f, 0.02f), new Vector3(0.075f, 0.10f, 0.075f), cyan, Vector3.zero); // Ячейка.
                    C("CapTop", new Vector3(0f, 0.13f, 0.02f), new Vector3(0.05f, 0.03f, 0.05f), yellow, Vector3.zero); // Верх.
                    C("CapBottom", new Vector3(0f, -0.10f, 0.02f), new Vector3(0.05f, 0.03f, 0.05f), dark, Vector3.zero); // Низ.
                    break;
                case "sealant": // Герметик.
                    C("Can", new Vector3(0f, 0f, 0.02f), new Vector3(0.09f, 0.11f, 0.09f), white, Vector3.zero); // Баллон.
                    B("Nozzle", new Vector3(0f, 0.14f, 0.02f), new Vector3(0.035f, 0.06f, 0.035f), yellow); // Носик.
                    B("Label", new Vector3(0f, 0.0f, 0.075f), new Vector3(0.09f, 0.08f, 0.02f), cyan); // Этикетка.
                    break;
                case "power_battery": // Усиленный аккумулятор.
                    B("Battery", new Vector3(0f, 0f, 0.03f), new Vector3(0.19f, 0.11f, 0.11f), blue); // Корпус.
                    B("Band", new Vector3(0f, 0f, 0.03f), new Vector3(0.035f, 0.115f, 0.115f), yellow); // Жёлтый пояс.
                    B("TerminalL", new Vector3(-0.055f, 0.075f, 0.03f), new Vector3(0.035f, 0.035f, 0.035f), metal); // Клемма.
                    B("TerminalR", new Vector3(0.055f, 0.075f, 0.03f), new Vector3(0.035f, 0.035f, 0.035f), metal); // Клемма.
                    break;
                case "beacon": // Сигнальный маячок.
                    B("Body", new Vector3(0f, 0f, 0.03f), new Vector3(0.11f, 0.08f, 0.11f), yellow); // Корпус.
                    C("Mast", new Vector3(0f, 0.10f, 0.03f), new Vector3(0.025f, 0.07f, 0.025f), metal, Vector3.zero); // Мачта.
                    S("Tip", new Vector3(0f, 0.19f, 0.03f), new Vector3(0.045f, 0.045f, 0.045f), red); // Красный маячок.
                    break;
                default: // Универсальная модель для прочих предметов.
                    B("Box", new Vector3(0f, 0f, 0.03f), new Vector3(0.12f, 0.10f, 0.10f), white); // Коробка.
                    B("Band", new Vector3(0f, 0.0f, 0.03f), new Vector3(0.125f, 0.025f, 0.105f), yellow); // Пояс.
                    S("Led", new Vector3(0f, 0.065f, 0.03f), new Vector3(0.025f, 0.025f, 0.025f), cyan); // Индикатор.
                    break;
            }
            return root; // Готова модель.
        }
    }

    /// <summary>
    /// Система отображения предметов в руках (v0.22):
    /// FirstPersonHandSocket (на камере, только локальный игрок, справа снизу, с покачиванием/инерцией/анимацией использования)
    /// и ThirdPersonHandSocket (на кости правой кисти PlayerBody.RightHandSocket; у локального игрока отключён, у удалённых — виден).
    /// Текущий предмет берётся из активного быстрого слота инвентаря; при пустых руках/расходе модель мгновенно исчезает.
    /// Сетевой API ApplyNetworkItem(itemId, useCounter) синхронизирует тип предмета и анимацию использования.
    /// </summary>
    public class HandItemVisualizer : MonoBehaviour
    {
        public const float UseDuration = 0.36f; // Длительность анимации удара/работы резака.

        // --- Публичное состояние (для тестов/сети) ---
        public bool IsLocalPlayer { get; private set; } // Локальный игрок или удалённая модель.
        public string CurrentItemId { get; private set; } = ""; // id активного предмета ("" — пустые руки).
        public string VisualKey { get; private set; } = ""; // Ключ 3D-модели (laser_cutter/minidrill/crystal/...).
        public Transform FirstPersonSocket { get; private set; } // Сокет от первого лица (на камере).
        public Transform ThirdPersonSocket { get; private set; } // Сокет от третьего лица (на правой кисти).
        public GameObject FirstPersonModel { get; private set; } // Модель в руке локального игрока.
        public GameObject ThirdPersonModel { get; private set; } // Модель в руке удалённого игрока.
        public bool FirstPersonVisible => FirstPersonModel != null && FirstPersonModel.activeInHierarchy; // Видна ли модель от первого лица.
        public bool ThirdPersonVisible => ThirdPersonModel != null && ThirdPersonModel.activeInHierarchy; // Видна ли модель от третьего лица.
        public int UseCounter { get; private set; } // Счётчик использований (синхронизируется по сети).
        public float Use01 { get; private set; } // Прогресс анимации использования 0..1.
        public Vector3 BobOffset { get; private set; } // Текущее покачивание при ходьбе/беге.
        public Vector3 SwayEuler { get; private set; } // Текущая инерция от поворота камеры.
        public float MoveBlend { get; private set; } // 0..1 — насколько выражено покачивание.
        public Vector3 FirstPersonBasePosition { get; private set; } // Базовая позиция сокета от 1-го лица.
        public Quaternion FirstPersonBaseRotation { get; private set; } // Базовый поворот сокета от 1-го лица.

        PlayerRig _player; // Локальный игрок.
        Camera _camera; // Камера локального игрока.
        PlayerBody _remoteBody; // Тело удалённого игрока.
        float _bobPhase, _useTimer; // Фаза покачивания и таймер использования.
        Vector3 _lastLook; bool _hasLastLook; // Предыдущее направление взгляда для инерции.
        Vector2 _sway; // Сглаженная инерция (yaw/pitch).
        float _moveBlend; // Сглаженная интенсивность движения.

        // Создаёт визуализатор для локального игрока: сокет от 1-го лица на камере, сокет от 3-го лица на правой кисти (выключен).
        public void InitializeLocal(PlayerRig player, Camera cam, PlayerBody body)
        {
            IsLocalPlayer = true; _player = player; _camera = cam; // Ссылки.
            FirstPersonBasePosition = new Vector3(0.34f, -0.27f, 0.52f); // Правый нижний угол экрана, не перекрывает прицел.
            FirstPersonBaseRotation = Quaternion.Euler(3f, -18f, 8f); // Лёгкий разворот к центру.
            FirstPersonSocket = RuntimeKit.Child("FirstPersonHandSocket", cam.transform, FirstPersonBasePosition); // Сокет на основной камере.
            FirstPersonSocket.localRotation = FirstPersonBaseRotation; FirstPersonSocket.localScale = Vector3.one; // Ориентация.
            if (body != null && body.RightHandSocket != null) // Сокет от 3-го лица на кости правой кисти.
            {
                ThirdPersonSocket = RuntimeKit.Child("ThirdPersonHandSocket", body.RightHandSocket, Vector3.zero); // Дочерний кости кисти.
                ThirdPersonSocket.localRotation = Quaternion.Euler(-10f, 0f, 0f); ThirdPersonSocket.localScale = Vector3.one; // Ориентация.
                ThirdPersonSocket.gameObject.SetActive(false); // У локального игрока 3-е лицо отключено, чтобы не мешать камере.
            }
            RefreshNow(true); // Сразу показываем предмет из активного слота (если есть).
        }

        // Создаёт визуализатор для удалённого игрока (кооп): только ThirdPersonHandSocket на правой кисти, виден всем.
        public static HandItemVisualizer CreateRemote(PlayerBody body, string itemId)
        {
            if (body == null) return null; // Нет тела.
            HandItemVisualizer v = body.gameObject.AddComponent<HandItemVisualizer>(); // Компонент на корне модели.
            v.InitializeRemote(body, itemId); // Настройка.
            return v; // Готово.
        }

        // Инициализация удалённого игрока: FirstPerson отключён, ThirdPerson виден в комнате.
        public void InitializeRemote(PlayerBody body, string itemId)
        {
            IsLocalPlayer = false; _remoteBody = body; _player = null; _camera = null; // Удалённый.
            if (body != null && body.RightHandSocket != null) // Кость правой кисти.
            {
                ThirdPersonSocket = RuntimeKit.Child("ThirdPersonHandSocket", body.RightHandSocket, Vector3.zero); // Сокет.
                ThirdPersonSocket.localRotation = Quaternion.Euler(-10f, 0f, 0f); ThirdPersonSocket.localScale = Vector3.one; // Ориентация.
                ThirdPersonSocket.gameObject.SetActive(true); // Виден всем остальным.
            }
            ApplyNetworkItem(itemId, 0); // Модель предмета (или пустые руки).
        }

        // Мгновенно синхронизирует предмет с активным быстрым слотом инвентаря (вызывается каждый кадр и после действий).
        public void RefreshNow(bool force = false)
        {
            if (!IsLocalPlayer || _player == null) return; // Только локальный игрок.
            string id = _player.Inventory != null && _player.Inventory.SelectedQuickItem() != null ? _player.Inventory.SelectedQuickItem().Id : ""; // Активный предмет.
            if (force || id != CurrentItemId) SetItem(id); // Изменился/принудительно — перестраиваем модель.
        }

        // Сетевая синхронизация активного предмета и счётчика использования (вызывается у удалённых/клиентов и в тестах).
        public void ApplyNetworkItem(string itemId, int useCounter = 0)
        {
            itemId = itemId ?? ""; // Нормализация.
            if (itemId != CurrentItemId) SetItem(itemId); // Мгновенно меняем модель (или убираем при пустых руках).
            if (useCounter > UseCounter) { UseCounter = useCounter; _useTimer = UseDuration; } // Новая анимация использования.
            else UseCounter = useCounter; // Синхронизируем счётчик.
        }

        // Меняет активный предмет: строит одну модель в нужном сокете (1-е или 3-е лицо) и мгновенно убирает старую.
        void SetItem(string itemId)
        {
            itemId = itemId ?? ""; CurrentItemId = itemId; VisualKey = HandItemModels.ResolveKey(itemId); // Запоминаем.
            DestroyModel(ref _fpModelRef, true); DestroyModel(ref _tpModelRef, false); // Убираем старые модели.
            FirstPersonModel = null; ThirdPersonModel = null; // Ссылки сброшены.
            if (string.IsNullOrEmpty(itemId)) return; // Пустые руки — моделей нет.
            if (IsLocalPlayer) // Локальный игрок — модель только от 1-го лица.
            {
                if (FirstPersonSocket != null) // Сокет есть.
                {
                    _fpModelRef = HandItemModels.Build(itemId, FirstPersonSocket, "FirstPersonItem"); // Строим.
                    _fpModelRef.transform.localPosition = Vector3.zero; _fpModelRef.transform.localRotation = Quaternion.identity; // В сокете.
                    _fpModelRef.transform.localScale = Vector3.one * (VisualKey == "pickaxe" ? 0.62f : (VisualKey == "minidrill" ? 0.76f : (VisualKey == "reinforced_cutter" ? 0.92f : 0.88f))); // Масштаб под руку.
                    FirstPersonModel = _fpModelRef; // Публичная ссылка.
                }
                if (ThirdPersonSocket != null) ThirdPersonSocket.gameObject.SetActive(false); // У локального 3-е лицо отключено.
            }
            else // Удалённый игрок — модель только от 3-го лица.
            {
                if (ThirdPersonSocket != null) // Сокет на кисти.
                {
                    _tpModelRef = HandItemModels.Build(itemId, ThirdPersonSocket, "ThirdPersonItem"); // Строим.
                    _tpModelRef.transform.localPosition = new Vector3(0f, -0.04f, 0.02f); _tpModelRef.transform.localRotation = Quaternion.identity; // В руке.
                    _tpModelRef.transform.localScale = Vector3.one * (VisualKey == "pickaxe" ? 0.72f : 0.95f); // Масштаб.
                    ThirdPersonModel = _tpModelRef; // Публичная ссылка.
                }
            }
        }
        GameObject _fpModelRef, _tpModelRef; // Внутренние ссылки на модели (для уничтожения).

        void DestroyModel(ref GameObject reference, bool firstPerson)
        {
            if (reference == null) return; // Нет модели.
            reference.SetActive(false); // Мгновенно скрываем.
            Destroy(reference); // Удаляем в конце кадра.
            reference = null; // Ссылка сброшена.
            if (firstPerson) FirstPersonModel = null; else ThirdPersonModel = null; // Публичная ссылка.
        }

        // Запускает анимацию удара/работы (резак/сканер/кирка/буровая) и увеличивает сетевой счётчик.
        public void PlayUseAnimation()
        {
            UseCounter++; // Счётчик для сети.
            _useTimer = UseDuration; // Запуск анимации.
        }

        void Update()
        {
            float dt = Time.deltaTime; if (dt <= 0f) return; // Пауза.
            if (IsLocalPlayer) // Локальный игрок: опрос активного слота + покачивание/инерция/использование.
            {
                RefreshNow(); // Активный слот/расход предмета → мгновенное обновление.
                UpdateFirstPerson(dt); // Анимация руки от 1-го лица.
            }
            else UpdateRemote(dt); // Удалённый игрок: только анимация использования на 3-м лице.
        }

        void UpdateFirstPerson(float dt)
        {
            if (_player == null || _camera == null || FirstPersonSocket == null) return; // Нет ссылок.
            bool visible = !string.IsNullOrEmpty(CurrentItemId) && _player.Mode == PlayerMode.OnFoot && !_player.IsRespawning; // В руках есть предмет и мы пешком от первого лица.
            if (_fpModelRef != null && _fpModelRef.activeSelf != visible) _fpModelRef.SetActive(visible); // Показ/скрытие модели.
            float speed = _player.MoveSpeed; // Скорость игрока.
            bool sprint = _player.IsSprinting; // Бег на Shift.
            float targetMove = _player.Mode == PlayerMode.OnFoot && _player.IsGrounded ? Mathf.Clamp01(speed / 4f) : 0f; // Интенсивность движения 0..1.
            _moveBlend = Mathf.MoveTowards(_moveBlend, targetMove, dt * 5f); MoveBlend = _moveBlend; // Плавно.
            if (_moveBlend > 0.01f && targetMove > 0.01f) _bobPhase += dt * (sprint ? 11.5f : 7.5f) * (0.65f + 0.35f * Mathf.Clamp01(speed / 5.6f)); // Частота шагов/бега.
            // Покачивание предмета при ходьбе/беге (вертикальная «восьмёрка»).
            BobOffset = new Vector3(Mathf.Sin(_bobPhase) * 0.014f, Mathf.Abs(Mathf.Cos(_bobPhase)) * 0.011f, 0f) * _moveBlend; // Смещение.
            // Инерция при поворотах камеры (Sway).
            Vector3 look = _camera.transform.forward; // Текущий взгляд.
            if (_hasLastLook) // Есть предыдущий кадр.
            {
                Vector3 delta = look - _lastLook; // Изменение направления.
                float yaw = Vector3.Dot(delta, _camera.transform.right) * 320f; // Влево-вправо.
                float pitch = Vector3.Dot(delta, _camera.transform.up) * 320f; // Вверх-вниз.
                _sway = Vector2.Lerp(_sway, new Vector2(Mathf.Clamp(yaw, -8f, 8f), Mathf.Clamp(pitch, -8f, 8f)), 1f - Mathf.Exp(-12f * dt)); // Сглаживание.
            }
            _lastLook = look; _hasLastLook = true; // Запоминаем.
            SwayEuler = new Vector3(-_sway.y, -_sway.x, _sway.x * 0.5f); // Итоговая инерция.
            // Анимация использования (удар/работа резака/инструмента).
            Vector3 usePos = Vector3.zero; Quaternion useRot = Quaternion.identity; // Смещение/поворот при использовании.
            if (_useTimer > 0f) // Анимация активна.
            {
                _useTimer = Mathf.Max(0f, _useTimer - dt); // Тикает.
                float p = 1f - _useTimer / UseDuration; // 0..1.
                float strike = Mathf.Sin(p * Mathf.PI); // Плавный удар/выпад.
                usePos = new Vector3(0.015f * strike, -0.025f * strike, 0.075f * strike); // Вперёд-вниз.
                useRot = Quaternion.Euler(-28f * strike, 10f * strike, 14f * strike); // Замах/удар.
                Use01 = 1f - _useTimer / UseDuration; // Прогресс 0..1.
            }
            else Use01 = 0f; // Покой.
            FirstPersonSocket.localPosition = FirstPersonBasePosition + BobOffset + usePos; // Позиция сокета.
            FirstPersonSocket.localRotation = FirstPersonBaseRotation * Quaternion.Euler(SwayEuler) * useRot; // Поворот сокета.
        }

        void UpdateRemote(float dt)
        {
            if (ThirdPersonSocket == null) return; // Нет сокета.
            Quaternion useRot = Quaternion.identity; // Анимация использования у удалённого.
            if (_useTimer > 0f) // Активна.
            {
                _useTimer = Mathf.Max(0f, _useTimer - dt); // Тикает.
                float p = 1f - _useTimer / UseDuration; float strike = Mathf.Sin(p * Mathf.PI); // 0..1.
                useRot = Quaternion.Euler(-30f * strike, 8f * strike, 10f * strike); // Виден замах/удар со стороны.
                Use01 = 1f - _useTimer / UseDuration;
            }
            else Use01 = 0f;
            ThirdPersonSocket.localRotation = Quaternion.Euler(-10f, 0f, 0f) * useRot; // Поворот модели в руке.
            ThirdPersonSocket.gameObject.SetActive(!string.IsNullOrEmpty(CurrentItemId)); // Пустые руки — сокет/модель скрыты.
        }
    }
}
