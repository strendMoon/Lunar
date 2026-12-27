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

        // v0.69: ключ модели в руке → префаб детализированного ресурса Resources/Prototype/Resources/* (Blender, GPU Instancing).
        public static string ResourcePrefabForHand(string key)
        {
            switch (key)
            {
                case "crystal": return "CrystalShard";
                case "metal_scrap": case "electronics": return "TechScrap";
                case "energy_cell": case "power_battery": return "EnergyCell";
                case "rad_filter": case "air_filter": return "AirFilter";
                case "cassette": case "tape": return "Cassette";
                case "ice": return "IceChunk";
                case "planks": return "PlankBundle";
                case "polymer": return "PolymerRoll";
                default: return "";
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
            // v0.82: отдельные Blender-модели: Сканер → GeoScanner.prefab (гео-сканер с радаром и антенной-локатором); Мультитул/Резак → LaserCutter.prefab.
            if (itemId == "scanner")
            {
                GameObject prefab = Resources.Load<GameObject>("Prototype/HandItems/GeoScanner"); // Отдельная модель Гео-сканера.
                if (prefab != null)
                {
                    GameObject inst = Object.Instantiate(prefab, root.transform, false); inst.name = "GeoScannerModel"; // Экземпляр модели.
                    inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
                    RuntimeKit.SetLayer(inst, 0); return root; // Готово.
                }
            }
            if (key == "laser_cutter" || key == "reinforced_cutter" || itemId == "multitool")
            {
                GameObject prefab = Resources.Load<GameObject>("Prototype/HandItems/LaserCutter"); // Префаб из Resources (PBR + GPU Instancing).
                if (prefab != null)
                {
                    GameObject inst = Object.Instantiate(prefab, root.transform, false); inst.name = itemId == "multitool" ? "MultitoolCutterModel" : "LaserCutterModel"; // Экземпляр модели.
                    inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; // Локальные оси +Z вперёд (дуло/линза).
                    inst.transform.localScale = Vector3.one * (key == "reinforced_cutter" ? 1.06f : 1f); // Усиленный резак чуть массивнее.
                    RuntimeKit.SetLayer(inst, 0); // Слой рук/предмета по умолчанию.
                    return root; // Готово — детализированная FBX-модель.
                }
            }
            // v0.69: детализированные ресурсы/предметы из Blender (Resources/Prototype/Resources/*) в руке и при выбросе.
            string resName = ResourcePrefabForHand(key);
            if (!string.IsNullOrEmpty(resName))
            {
                GameObject prefab = Resources.Load<GameObject>("Prototype/Resources/" + resName);
                if (prefab != null)
                {
                    GameObject inst = Object.Instantiate(prefab, root.transform, false); inst.name = resName + "Model";
                    Vector3 lp = new Vector3(0f, -0.02f, 0.045f); Vector3 le = new Vector3(-8f, 0f, 0f); float sc = 0.80f;
                    switch (key)
                    {
                        case "crystal": lp = new Vector3(0f, -0.10f, 0.055f); le = new Vector3(-12f, 20f, 6f); sc = 0.23f; break;
                        case "metal_scrap": case "electronics": lp = new Vector3(0f, -0.12f, 0.045f); le = new Vector3(0f, 25f, 0f); sc = 0.25f; break;
                        case "energy_cell": case "power_battery": lp = new Vector3(0f, -0.03f, 0.055f); le = new Vector3(-6f, 0f, -8f); sc = 0.66f; break;
                        case "rad_filter": case "air_filter": lp = new Vector3(0f, -0.03f, 0.055f); le = new Vector3(-4f, 0f, 9f); sc = 0.62f; break;
                        case "cassette": case "tape": lp = new Vector3(0f, -0.015f, 0.058f); le = new Vector3(-6f, 0f, 0f); sc = 0.86f; break;
                        case "ice": lp = new Vector3(0f, -0.10f, 0.055f); le = new Vector3(-8f, 28f, 5f); sc = 0.23f; break;
                        case "planks": lp = new Vector3(0f, -0.04f, 0.02f); le = new Vector3(0f, 0f, 8f); sc = 0.28f; break;
                        case "polymer": lp = new Vector3(0f, -0.07f, 0.04f); le = new Vector3(0f, 0f, -8f); sc = 0.27f; break;
                    }
                    inst.transform.localPosition = lp; inst.transform.localRotation = Quaternion.Euler(le); inst.transform.localScale = Vector3.one * sc;
                    RuntimeKit.SetLayer(inst, 0);
                    return root;
                }
            }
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
                case "cassette": case "tape": // Кассета данных (компакт-кассета).
                    B("Shell", new Vector3(0f, 0f, 0.03f), new Vector3(0.14f, 0.09f, 0.025f), dark); // Корпус кассеты.
                    B("Label", new Vector3(0f, 0.012f, 0.045f), new Vector3(0.11f, 0.05f, 0.008f), yellow); // Этикетка.
                    C("ReelL", new Vector3(-0.032f, 0.005f, 0.05f), new Vector3(0.032f, 0.012f, 0.032f), white, Vector3.zero); // Катушка слева.
                    C("ReelR", new Vector3(0.032f, 0.005f, 0.05f), new Vector3(0.032f, 0.012f, 0.032f), white, Vector3.zero); // Катушка справа.
                    B("Window", new Vector3(0f, 0.005f, 0.052f), new Vector3(0.05f, 0.02f, 0.01f), cyan); // Окошко с лентой.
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

    /// <summary>Фаза анимации доставания/убирания предмета (v0.35).</summary>
    public enum EquipPhase { Idle = 0, ReachingBack = 1, BringingForward = 2, Returning = 3 }

    /// <summary>
    /// Система предметов в руках (v0.35): ОДНА родная правая рука персонажа (PlayerBody.RightHandSocket → HandSocket),
    /// без «фейковой» руки на камере. Модель предмета крепится к кисти и видна одновременно локальному игроку от первого лица
    /// (тело и руки родные, скрыта только голова) и друзьям в мультиплеере. При смене слота 1–5 / клике в слоте / повторном
    /// нажатии играет анимация слоя RightArmEquip (Avatar Mask на правую руку): замах за спину к рюкзаку (0.22 с), смена
    /// модели в кисти за спиной, вынос в рабочую стойку (0.25 с); повторное нажатие убирает предмет тем же путём обратно.
    /// Спам жёстко отменяет корутину (StopCoroutine), сбрасывает триггеры (ResetTrigger) и перезапускает состояние слоя
    /// с нулевого кадра через Animator.Play, мгновенно убирая старый объект — дублей и наложений нет.
    /// Сеть (Radmin VPN/NGO): EquipCounter + целевой id (CurrentItemId) + UseCounter синхронизируются снимком состояния;
    /// удалённые игроки видят ту же анимацию руки к рюкзаку и предмет в правой кисти.
    /// </summary>
    public class HandItemVisualizer : MonoBehaviour
    {
        public const float UseDuration = 0.36f; // Длительность анимации удара/работы резака.
        // v0.56: едва заметная микровибрация резака при добыче (вместо сильной хаотичной тряски −28°/10°/14°).
        public const float MiningVibrationPosAmplitude = 0.0035f; // Максимум смещения кисти/сокета, м (0.002–0.005 м).
        public const float MiningVibrationRotAmplitude = 0.85f; // Максимум доворота руки, градусы (0.5–1.0°).
        public const float MiningVibrationFrequency = 26f; // Частота плавного шума Перлина (высокочастотная мягкая вибрация).
        public const float LaserUsePitch = -0.9f, LaserUseYaw = 0.3f, LaserUseRoll = 0.45f; // Импульс резака/сканера: ~1° вместо −28°/10°/14° (в 10+ раз тише).
        public const float ReachSeconds = 0.22f; // Фаза 1: замах за спину к рюкзаку (0.2–0.25 с).
        public const float BringSeconds = 0.25f; // Фаза 3: вынос предмета в рабочую стойку.
        public const float ReturnSeconds = 0.20f; // Возврат пустой руки в Idle.
        public const float EquipDrawTotalSeconds = ReachSeconds + BringSeconds; // Полное доставание.
        public const float EquipPutAwayTotalSeconds = ReachSeconds + ReturnSeconds; // Полное убирание.

        // --- Публичное состояние (для тестов/сети) ---
        public bool IsLocalPlayer { get; private set; } // Локальный игрок или удалённая модель.
        public string CurrentItemId => _desiredItemId; // Целевой/актуальный предмет ("" — пустые руки/убран); синхронизируется по сети.
        public string SocketItemId => _socketItemId; // Предмет, реально созданный в кисти (меняется в фазе 2 за спиной).
        public string VisualKey { get; private set; } = ""; // Ключ 3D-модели (laser_cutter/minidrill/crystal/...).
        public Transform HandSocket => ThirdPersonSocket; // Единая точка крепления в правой кисти (дочерняя к PlayerBody.RightHandSocket).
        public Transform ThirdPersonSocket { get; private set; } // Сокет в правой кисти (общий для 1-го и 3-го лица; имя сохранено для совместимости).
        public Transform FirstPersonSocket => null; // v0.35: отдельного сокета на камере больше нет.
        public GameObject HeldModel => _socketModelRef; // Единственная 3D-модель предмета в руке.
        public GameObject ThirdPersonModel => _socketModelRef; // Совместимый алиас.
        public GameObject FirstPersonModel => null; // v0.35: отдельной модели от 1-го лица больше нет.
        public bool HeldVisible => _socketModelRef != null && _socketModelRef.activeInHierarchy; // Видна ли модель в руке.
        public bool ThirdPersonVisible => HeldVisible; // Та же модель видна всем.
        public bool FirstPersonVisible => HeldVisible; // Та же модель видна локальному игроку через камеру первого лица.
        public int UseCounter { get; private set; } // Счётчик использований (синхронизируется по сети).
        public int EquipCounter { get; private set; } // Счётчик переключений/доставания (синхронизируется по сети; перезапуск анимации у всех).
        public bool IsEquipAnimating => _equipRoutine != null; // Идёт ли сейчас анимация доставания/убирания.
        public EquipPhase Phase { get; private set; } = EquipPhase.Idle; // Текущая фаза (для тестов).
        public bool Stowed => _stowed; // Предмет убран тем же слотом (лежит «за спиной», слот остаётся выбранным).
        public bool HelmetSuspended => _helmetSuspended; // v0.36: предмет временно скрыт на время анимации шлема (обе руки свободны).
        public string HelmetSuspendedItemId => _helmetSuspendedItemId; // Какой предмет был скрыт и вернётся после анимации шлема.
        public float Use01 { get; private set; } // Прогресс анимации использования 0..1.
        public Vector3 BobOffset { get; private set; } // v0.40: покачивание при ходьбе/беге (применяется к плечу/руке персонажа, не к модели в кисти).
        public Vector3 SwayEuler { get; private set; } // Текущая инерция от поворота камеры.
        public float MoveBlend { get; private set; } // 0..1 — насколько выражено покачивание.
        public Vector3 FirstPersonBasePosition { get; private set; } // Совместимость: базовая позиция модели в кисти.
        public Quaternion FirstPersonBaseRotation { get; private set; } // Совместимость: базовый поворот модели в кисти.
        // v0.56: публичное состояние микровибрации (для тестов/отладки).
        public bool MiningVibrationActive { get; private set; } // Идёт ли непрерывная микровибрация резака при добыче (ЛКМ по жиле).
        public Vector3 MiningVibrationOffset { get; private set; } // Текущее микросмещение сокета кисти (м, ≤ 0.005).
        public Vector3 MiningVibrationEuler { get; private set; } // Текущий микродоворот руки (град, ≤ 1.0).

        static readonly int HashIdle = Animator.StringToHash("EquipIdle"); // Слой прозрачен, рука в Locomotion.
        static readonly int HashReachBack = Animator.StringToHash("EquipReachBack"); // Пустая рука → за спину.
        static readonly int HashPutToBack = Animator.StringToHash("EquipPutToBack"); // С предметом → за спину.
        static readonly int HashBringForward = Animator.StringToHash("EquipBringForward"); // Из-за спины → рабочая стойка.
        static readonly int HashHold = Animator.StringToHash("EquipHold"); // Удержание предмета.
        static readonly int HashReturn = Animator.StringToHash("EquipReturn"); // Из-за спины → пустая стойка.
        static readonly Vector3 ModelBasePosition = Vector3.zero; // Совместимость: базовая точка сокета (смещения инструментов задаются HoldPose ниже).
        // v0.80: прицеливание инструментов в правой руке от первого лица.
        public const float AimConvergenceDistance = 12f; // Дистанция точки сведения в покое вдоль центрального луча камеры, м.
        public const float AimSlerpSharpness = 18f; // Скорость плавного доворота (Quaternion.Slerp) при активной резке, 1/с.
        public const float AimSlerpSharpnessIdle = 10f; // Скорость сведения к прицелу в покое, 1/с.
        public const float AimSnapAngle = 0.25f; // Порог точного доведения на цель при активной резке, градусы.
        public Vector3 BaseLocalPosition { get; private set; } // v0.80: локальное смещение инструмента в RightHandSocket (в ладони).
        public Quaternion BaseLocalRotation { get; private set; } = Quaternion.identity; // v0.80: локальный поворот инструмента в RightHandSocket (компенсирует подъём кисти Animator'ом).
        public Transform MuzzlePointTransform { get; private set; } // v0.81: дочерняя точка MuzzlePoint на кончике ствола/линзы инструмента.
        public Vector3 MuzzlePointPosition => MuzzlePointTransform != null ? MuzzlePointTransform.position : MuzzleWorldPosition; // v0.81: строгая мировая позиция MuzzlePoint.position для начала луча.
        public Vector3 MuzzleLocalPosition => _muzzleLocal; // Локальная точка дула/линзы в осях модели.
        public Vector3 MuzzleWorldPosition => MuzzlePointTransform != null ? MuzzlePointTransform.position : (_socketModelRef != null ? _socketModelRef.transform.TransformPoint(_muzzleLocal) : (ThirdPersonSocket != null ? ThirdPersonSocket.position : Vector3.zero)); // Мировая точка вылета луча/импульса.
        public bool HasPreciseAimTarget => _hasAimTarget && _socketModelRef != null; // Активна ли точная наводка на мировую точку попадания Raycast.
        public Vector3 AimPointWorld { get; private set; } // Текущая точка прицеливания (цель Raycast или точка сведения).
        public Vector3 ToolForwardWorld => _socketModelRef != null ? _socketModelRef.transform.forward : Vector3.forward; // Текущее направление дула/линзы в мире.
        public bool IsAimableTool => _socketItemId == "scanner" || _socketItemId == "multitool" || IsLaserKey(VisualKey); // Инструменты с дулом/линзой (Сканер, Мультитул-резак, Резак).

        PlayerRig _player; // Локальный игрок.
        Camera _camera; // Камера локального игрока.
        PlayerBody _body; // Родное тело персонажа (Animator + RightHandSocket) — и для локального, и для удалённого.
        GameObject _socketModelRef; // Единственная модель предмета в кисти.
        string _desiredItemId = ""; // Целевой предмет (логическое состояние, синхронизируется).
        string _socketItemId = ""; // Предмет, реально созданный в кисти.
        bool _stowed; // Убран тем же слотом (рука пуста, слот активен).
        bool _helmetSuspended; string _helmetSuspendedItemId = ""; // v0.36: предмет временно скрыт на время двухручной анимации шлема.
        int _lastSlot = -1; // Последний выбранный быстрый слот (для сброса stowed при смене слота).
        Coroutine _equipRoutine; // Текущая корутина доставания/убирания.
        bool _hasNetEquip; int _lastNetEquipCounter; // Первое сетевое состояние и последний применённый счётчик.
        float _bobPhase, _useTimer; // Фаза покачивания и таймер использования.
        float _usePitch, _useYaw, _useRoll; // v0.40: смещение удара/использования — применяется к руке/плечу, не к модели.
        float _armPitch, _armYaw, _armRoll; // v0.40: итоговое покачивание/инерция/удар для плеча ArmR (модель жёстко следует за рукой).
        Vector3 _lastLook; bool _hasLastLook; // Предыдущее направление взгляда для инерции.
        Vector2 _sway; // Сглаженная инерция (yaw/pitch).
        float _moveBlend; // Сглаженная интенсивность движения.
        bool _miningVibe; // v0.56: цель микровибрации (включает PlayerRig на время лазерной добычи).
        float _miningVibeBlend, _vibeTime, _lastUseNetTime = -99f; // v0.56: плавный вход/выход вибрации, фаза Перлина, время последнего сетевого тика.
        Vector3 _muzzleLocal = new Vector3(0f, 0f, 0.20f); // v0.80: локальная позиция дула/линзы в осях модели.
        Vector3 _gripLocal = Vector3.zero; // v0.92: центр рукоятки/хвата в осях модели (вокруг него инструмент доворачивается в ладони).
        Vector3 _aimTargetWorld; bool _hasAimTarget; // v0.80: точная мировая цель Raycast из центра камеры (на время активной резки).
        bool _hasBasePose; // v0.80: задана ли базовая поза модели в сокете.
        Quaternion _aimWorldRotation = Quaternion.identity; bool _hasAimWorldRotation; // v0.80: накопленный мировой поворот инструмента для плавного Slerp между кадрами.

        // Создаёт визуализатор локального игрока: единый сокет в правой кисти родного тела, без руки на камере.
        public void InitializeLocal(PlayerRig player, Camera cam, PlayerBody body)
        {
            IsLocalPlayer = true; _player = player; _camera = cam; _body = body; // Ссылки.
            FirstPersonBasePosition = ModelBasePosition; FirstPersonBaseRotation = Quaternion.identity; // Совместимость.
            CreateHandSocket(body); // Сокет в правой кисти (тот же, что видят друзья).
            RefreshNow(true); // На старте сразу показываем предмет активного слота (без анимации).
        }

        // Создаёт визуализатор удалённого игрока (кооп): тот же сокет в правой кисти, виден всем.
        public static HandItemVisualizer CreateRemote(PlayerBody body, string itemId)
        {
            if (body == null) return null; // Нет тела.
            HandItemVisualizer v = body.gameObject.AddComponent<HandItemVisualizer>(); // Компонент на корне модели.
            v.InitializeRemote(body, itemId); // Настройка.
            return v; // Готово.
        }

        // Инициализация удалённого игрока: без камеры, сокет в правой кисти, стартовый предмет сразу.
        public void InitializeRemote(PlayerBody body, string itemId)
        {
            IsLocalPlayer = false; _body = body; _player = null; _camera = null; // Удалённый.
            FirstPersonBasePosition = ModelBasePosition; FirstPersonBaseRotation = Quaternion.identity; // Совместимость.
            CreateHandSocket(body); // Единый сокет в правой кисти.
            ApplyNetworkItem(itemId, 0); // Стартовая модель (или пустые руки).
            _hasNetEquip = false; // Первое сетевое состояние применится сразу, без анимации.
        }

        // Создаёт дочерний сокет на кости правой кисти (RightHandSocket) — единую точку крепления для всех предметов.
        void CreateHandSocket(PlayerBody body)
        {
            if (body == null || body.RightHandSocket == null) return; // Нет родной кисти.
            ThirdPersonSocket = RuntimeKit.Child("ThirdPersonHandSocket", body.RightHandSocket, Vector3.zero); // Дочерний кости кисти.
            ThirdPersonSocket.localRotation = Quaternion.identity; ThirdPersonSocket.localScale = Vector3.one; // v0.80: сокет — чистый трансформ кисти (ориентацию задаёт HandSocket Animator'а и HoldPose модели, без двойного поворота −12°/−8°).
            ThirdPersonSocket.gameObject.SetActive(true); // Сокет всегда активен; видимость определяет наличие модели.
        }

        // v0.56: включает/выключает мягкую микровибрацию резака (вызывается PlayerRig каждый кадр добычи ЛКМ по жиле).
        // Смещение применяется к сокету кисти (≤ 0.0035 м), доворот — к плечу ArmR (≤ 0.85°); без Random и рывков.
        public void SetMiningVibration(bool active)
        {
            _miningVibe = active; MiningVibrationActive = active; // Цель; плавность обеспечивает _miningVibeBlend.
            if (!active) _lastUseNetTime = -99f; // Локальный стоп.
        }

        // Лазерный ли ключ модели (резак/усиленный резак) — для них используется микровибрация вместо замаха.
        static bool IsLaserKey(string key) => key == "laser_cutter" || key == "reinforced_cutter";

        // Публично: сброс/принудительное обновление предмета в руке по активному быстрому слоту.
        // force = true — мгновенно (старт, расход предмета); false — с анимацией доставания при смене слота.
        public void RefreshNow(bool force = false)
        {
            if (!IsLocalPlayer || _player == null || _player.Inventory == null) return; // Только локальный игрок.
            if (_helmetSuspended) return; // v0.36: на время анимации шлема предмет временно скрыт и не пересоздаётся.
            Inventory inv = _player.Inventory; // Инвентарь.
            ItemStack sel = inv.SelectedQuickItem(); string selId = sel != null ? sel.Id : ""; // Активный предмет.
            int slot = inv.SelectedQuick; // Активный слот.
            if (force) // Мгновенная синхронизация (старт/расход/установка бура).
            {
                _lastSlot = slot; _stowed = false; // Слот запоминаем, «убран» сбрасываем.
                if (selId != _socketItemId || selId != _desiredItemId || _equipRoutine != null) ApplyImmediateLocal(selId); // Мгновенно приводим к целевому предмету.
                return; // Готово.
            }
            if (slot != _lastSlot) { _lastSlot = slot; _stowed = false; } // Сменился слот — предмет снова «в руках».
            string target = _stowed ? "" : selId; // Целевой предмет в руке (или пусто, если убран).
            if (target != _desiredItemId) BeginEquip(target, true); // Смена предмета/слота → анимация доставания из-за спины.
        }

        // Повторное нажатие той же цифры/слота: убрать предмет за спину или снова достать его из-за спины.
        public bool ToggleStow()
        {
            if (!IsLocalPlayer || _player == null || _player.Inventory == null || _helmetSuspended) return false; // Только локальный и не во время анимации шлема.
            ItemStack sel = _player.Inventory.SelectedQuickItem(); if (sel == null) return false; // Слот пуст — убирать нечего.
            if (_stowed) { _stowed = false; BeginEquip(sel.Id, true); } // Достаём тот же предмет из-за спины.
            else { _stowed = true; BeginEquip("", true); } // Убираем предмет в рюкзак.
            return true; // Действие выполнено.
        }

        // v0.36: временно скрывает активный предмет в правой руке перед анимацией шлема (обе руки свободны).
        // Запоминает, какой предмет был в руке, чтобы вернуть его строго после завершения анимации.
        public bool SuspendForHelmet()
        {
            if (!IsLocalPlayer || _player == null) return false; // Только локальный игрок.
            string saved = !string.IsNullOrEmpty(_desiredItemId) ? _desiredItemId : _socketItemId; // Активный предмет в руке (целевой/фактический).
            StopEquipRoutine(); // Любая незавершённая анимация доставания отменяется.
            DestroySocketModel(); // Мгновенно скрываем/удаляем модель из кисти.
            _socketItemId = ""; _desiredItemId = ""; VisualKey = ""; _stowed = false; // Руки свободны.
            _helmetSuspendedItemId = saved ?? ""; _helmetSuspended = !string.IsNullOrEmpty(_helmetSuspendedItemId); // Запоминаем предмет для возврата.
            PlayEquipState(HashIdle, 0f); // Слой правой руки выключен (вес 0) — работают обе руки шлема.
            return _helmetSuspended; // true — предмет был и будет возвращён.
        }

        // v0.36: возвращает запомненный предмет обратно в RightHandSocket сразу после завершения анимации шлема.
        // Счётчик EquipCounter не меняется: сеть синхронизирует возврат по смене handItemId (снапшот 20 Гц).
        public bool RestoreAfterHelmet()
        {
            if (!IsLocalPlayer || _player == null) return false; // Только локальный.
            string item = _helmetSuspendedItemId ?? ""; // Что вернуть.
            _helmetSuspended = false; _helmetSuspendedItemId = ""; // Снимаем временное скрытие.
            if (string.IsNullOrEmpty(item)) return false; // В руках ничего не было (пустой слот/предмет был убран) — возвращать нечего.
            StopEquipRoutine(); // На всякий случай.
            _desiredItemId = item; VisualKey = HandItemModels.ResolveKey(item); // Тот же предмет снова активен.
            ApplySocketItem(item); // Модель строго в RightHandSocket (единый сокет).
            PlayEquipState(HashHold, 0f); // Рабочая стойка с предметом (слой правой руки снова активен).
            _lastSlot = _player.Inventory != null ? _player.Inventory.SelectedQuick : _lastSlot; // Слот не считаем «сменившимся».
            _stowed = false; // Предмет снова в руках.
            return true; // Возвращён.
        }

        // v0.36: у удалённого игрока при старте анимации шлема предмет временно скрывается без анимации убирания.
        public void ApplyNetworkHelmetStart()
        {
            StopEquipRoutine(); // Отменяем старую анимацию руки.
            DestroySocketModel(); // Прячем модель.
            _socketItemId = ""; _desiredItemId = ""; VisualKey = ""; _stowed = false; // Руки свободны для шлема.
            PlayEquipState(HashIdle, 0f); // Слой правой руки выключен.
        }

        // Мгновенно выставляет предмет в руке локального игрока (без анимации) — старт, расход, принудительный сброс.
        void ApplyImmediateLocal(string itemId)
        {
            itemId = itemId ?? ""; // Нормализация.
            StopEquipRoutine(); // Любая текущая анимация отменяется.
            _desiredItemId = itemId; VisualKey = HandItemModels.ResolveKey(itemId); // Запоминаем.
            ApplySocketItem(itemId); // Мгновенно строим/убираем модель в кисти.
            PlayEquipState(string.IsNullOrEmpty(itemId) ? HashIdle : HashHold, 0f); // Рука в рабочей стойке (или слой выключен).
        }

        // Сетевая синхронизация (совместимость v0.22): мгновенно применяет предмет и счётчик использования без анимации.
        public void ApplyNetworkItem(string itemId, int useCounter = 0)
        {
            itemId = itemId ?? ""; // Нормализация.
            StopEquipRoutine(); // Отменяем анимацию.
            _desiredItemId = itemId; VisualKey = HandItemModels.ResolveKey(itemId); // Запоминаем.
            ApplySocketItem(itemId); // Мгновенная модель.
            PlayEquipState(string.IsNullOrEmpty(itemId) ? HashIdle : HashHold, 0f); // Стойка.
            ApplyUseCounter(useCounter); // Анимация использования.
        }

        // v0.35: сетевая синхронизация переключения слота/доставания. При новом EquipCounter у всех игроков
        // перезапускается та же анимация руки к рюкзаку с тем же целевым предметом и сменой модели в фазе 2.
        public void ApplyNetworkEquip(string targetItemId, int equipCounter, int useCounter = 0)
        {
            targetItemId = targetItemId ?? ""; // Нормализация.
            if (!_hasNetEquip) // Первое состояние (вход/позднее подключение) — сразу без анимации.
            {
                _hasNetEquip = true; _lastNetEquipCounter = equipCounter; EquipCounter = Mathf.Max(EquipCounter, equipCounter); // Запоминаем счётчик.
                ApplyNetworkItem(targetItemId, useCounter); // Мгновенно.
                return; // Готово.
            }
            if (equipCounter > _lastNetEquipCounter) // Новая смена слота/доставание у напарника.
            {
                _lastNetEquipCounter = equipCounter; EquipCounter = Mathf.Max(EquipCounter, equipCounter); // Синхронизируем счётчик.
                BeginEquip(targetItemId, false); // Та же анимация доставания/убирания (без изменения счётчика).
            }
            else if (targetItemId != _desiredItemId && !IsEquipAnimating) // Коррекция без счётчика (совместимость).
            {
                _desiredItemId = targetItemId; VisualKey = HandItemModels.ResolveKey(targetItemId); ApplySocketItem(targetItemId); PlayEquipState(string.IsNullOrEmpty(targetItemId) ? HashIdle : HashHold, 0f); // Мгновенно.
            }
            ApplyUseCounter(useCounter); // Счётчик использования (удар/работа).
        }

        // Применяет счётчик использования (анимация удара/работы) без перезапуска доставания.
        void ApplyUseCounter(int useCounter)
        {
            if (useCounter > UseCounter) // Новый тик использования.
            {
                UseCounter = useCounter; _lastUseNetTime = Time.time; // Запоминаем время сетевого тика (для микровибрации у напарника).
                if (IsLaserKey(VisualKey)) { if (_useTimer <= 0f) _useTimer = UseDuration; } // v0.56: резак не перезапускает замах с нуля посреди импульса.
                else _useTimer = UseDuration; // Кирка/прочее — полный замах.
            }
            else UseCounter = useCounter; // Синхронизируем счётчик.
        }

        // Запускает анимацию доставания/убирания. local=true — переключение локального игрока (увеличивает EquipCounter).
        void BeginEquip(string targetItemId, bool local)
        {
            targetItemId = targetItemId ?? ""; // Нормализация.
            bool wasBusy = _equipRoutine != null; // Уже шла анимация (спам клавиш/кликов).
            StopEquipRoutine(); // Жёсткая отмена: StopCoroutine + ResetTrigger.
            if (wasBusy) { DestroySocketModel(); _socketItemId = ""; } // Спам: старый объект в руке мгновенно удаляется, дублей нет.
            bool holdingVisual = !string.IsNullOrEmpty(_socketItemId); // В руке визуально есть предмет → сначала уводим его за спину.
            _desiredItemId = targetItemId; VisualKey = HandItemModels.ResolveKey(targetItemId); // Новый целевой предмет.
            if (local) EquipCounter++; // Счётчик для сети (перезапуск анимации у всех).
            PlayEquipState(holdingVisual ? HashPutToBack : HashReachBack, 0f); // Фаза 1: замах за спину с нулевого кадра.
            Phase = EquipPhase.ReachingBack; // Текущая фаза.
            _equipRoutine = StartCoroutine(EquipRoutine(targetItemId)); // Фазы 2–3.
        }

        // Корутина фаз: 1) рука за спиной → 2) смена объекта в кисти → 3) вынос в рабочую стойку / возврат пустой руки.
        System.Collections.IEnumerator EquipRoutine(string targetItemId)
        {
            yield return new WaitForSeconds(ReachSeconds); // Фаза 1: кисть дошла до рюкзака за спиной.
            ApplySocketItem(targetItemId); // Фаза 2: в кисти появляется выбранный предмет (или старый скрыт/удалён).
            if (!string.IsNullOrEmpty(targetItemId)) // Фаза 3а: вынос предмета вперёд.
            {
                Phase = EquipPhase.BringingForward; // Фаза выноса.
                PlayEquipState(HashBringForward, 0f); // Анимация из-за спины в рабочую стойку.
                yield return new WaitForSeconds(BringSeconds); // Ждём завершения выноса.
                PlayEquipState(HashHold, 0f); // Фиксируем рабочую стойку.
            }
            else // Фаза 3б: возврат пустой руки в Idle.
            {
                Phase = EquipPhase.Returning; // Фаза возврата.
                PlayEquipState(HashReturn, 0f); // Анимация возврата.
                yield return new WaitForSeconds(ReturnSeconds); // Ждём завершения.
                PlayEquipState(HashIdle, 0f); // Слой выключается — рука снова в Locomotion/Idle.
            }
            _equipRoutine = null; Phase = EquipPhase.Idle; // Анимация завершена.
        }

        // Останавливает текущую корутину и сбрасывает триггеры Animator (жёсткая отмена при спаме).
        void StopEquipRoutine()
        {
            if (_equipRoutine != null) { StopCoroutine(_equipRoutine); _equipRoutine = null; } // StopCoroutine.
            Phase = EquipPhase.Idle; // Сброс фазы.
            if (_body != null && _body.AnimatorReady) { _body.AnimatorComponent.ResetTrigger("EquipDraw"); _body.AnimatorComponent.ResetTrigger("EquipPutAway"); } // ResetTrigger старых триггеров.
        }

        // Запускает состояние слоя RightArmEquip с сбросом триггеров (мгновенный перезапуск с нулевого кадра).
        void PlayEquipState(int stateHash, float normalizedTime)
        {
            if (_body == null) return; // Нет тела.
            if (_body.AnimatorReady) { _body.AnimatorComponent.ResetTrigger("EquipDraw"); _body.AnimatorComponent.ResetTrigger("EquipPutAway"); } // Чистим старые триггеры.
            if (stateHash == HashIdle) { _body.PlayEquipState(HashIdle, 0f); _body.SetEquipLayerWeight(0f); return; } // Покой: рука следует базовому слою.
            _body.SetEquipLayerWeight(1f); // Слой руки активен (перекрывает только правую руку поверх ходьбы/бега/прыжка).
            _body.PlayEquipState(stateHash, normalizedTime); // Запуск состояния (для спама — с кадра 0).
        }

        // Создаёт/убирает модель в единой точке крепления (RightHandSocket). Старая модель всегда уничтожается.
        void ApplySocketItem(string itemId)
        {
            itemId = itemId ?? ""; // Нормализация.
            DestroySocketModel(); // Убираем старую модель (без дублей).
            _socketItemId = itemId; // Запоминаем фактический предмет в кисти.
            if (!MiningTools.IsLaser(itemId)) { _miningVibe = false; MiningVibrationActive = false; } // v0.56: вибрация только у лазерных резаков.
            if (string.IsNullOrEmpty(itemId)) return; // Пустые руки — модели нет.
            if (ThirdPersonSocket == null) return; // Нет сокета.
            _socketModelRef = HandItemModels.Build(itemId, ThirdPersonSocket, "HandItem"); // Строим модель в правой кисти.
            _gripLocal = IsPrefabTool(itemId, VisualKey) ? ToolGripLocal : Vector3.zero; // v0.92: у префабных инструментов рукоятка Grip смещена относительно начала координат модели.
            Vector3 bp; Quaternion br; HoldPose(itemId, VisualKey, out bp, out br); // v0.92: локальные смещение/поворот так, чтобы рукоятка Grip была точно в ладони правой кисти.
            BaseLocalPosition = bp; BaseLocalRotation = br; _hasBasePose = true;
            _socketModelRef.transform.localPosition = bp; _socketModelRef.transform.localRotation = br; // Модель в ладони; дуло смотрит вперёд/к центру, а не вверх в небо.
            _socketModelRef.transform.localScale = Vector3.one * ModelScale(itemId, VisualKey); // Масштаб под руку.
            SetupMuzzlePoint(_socketModelRef, itemId, VisualKey); // v0.81: дочерняя точка MuzzlePoint на кончике ствола (из FBX или создаётся запасная).
            _hasAimTarget = false; AimPointWorld = Vector3.zero; _hasAimWorldRotation = false; _aimWorldRotation = br; // Точная цель/накопленный доворот сбрасываются при смене предмета.
        }

        // Масштаб модели под размер кисти/кадра (единый для 1-го и 3-го лица).
        static float ModelScale(string itemId, string key)
        {
            if (itemId == "scanner") return 0.82f; // Сканер.
            if (itemId == "multitool") return 0.84f; // Мультитул-резак.
            if (key == "pickaxe") return 0.68f; // Кирка.
            if (key == "minidrill") return 0.78f; // Мини-буровая.
            if (key == "reinforced_cutter") return 0.86f; // Усиленный резак.
            if (key == "cassette" || key == "tape") return 1.10f; // Кассета.
            return 0.82f; // Резак/кристалл/фильтр и остальные (крупнее не перекрывает обзор от 1-го лица).
        }

        // v0.80: базовая поза инструмента в RightHandSocket. Animator в стойке EquipHold поднимает кисть (HoldItemDirection ≈ +11.5° вверх,
        // yaw ≈ −4° к центру), поэтому локальный поворот компенсирует подъём, а смещение сажает рукоять в ладонь.
        // Дуло/линза (+Z модели) смотрит вперёд с лёгким сведением к центру экрана, а не вверх в небо.
        // v0.92: геометрия рукоятки префабов LaserCutter/GeoScanner (центр объекта Grip в осях модели, метры).
        static readonly Vector3 ToolGripLocal = new Vector3(0f, -0.078f, -0.058f);
        // v0.92: центр хвата правой перчатки (ArmR_Hand) в локальных осях RightHandSocket (после исправления кистей v0.91).
        // Ладонь новой правой кисти смещена наружу/вверх относительно старого сокета; рукоятка должна проходить через сжатые пальцы.
        static readonly Vector3 HandGripPointSocket = new Vector3(0.049f, 0.0445f, -0.036f);
        static bool IsPrefabTool(string itemId, string key)
        {
            return itemId == "scanner" || itemId == "multitool" || key == "laser_cutter" || key == "reinforced_cutter";
        }

        // v1.02: лёгкий угол схождения ствола/линзы к центру экрана в локальном повороте инструмента (отрицательный yaw — влево, к прицелу).
        public const float ScannerConvergenceYaw = -2.5f; // GeoScanner: лёгкое сведение к центру.
        public const float CutterConvergenceYaw = -3.5f; // LaserCutter / Мультитул: лёгкое сведение к центру.
        public const float ToolCompensationPitch = -11.5f; // Компенсация подъёма кисти в стойке EquipHold.

        static void HoldPose(string itemId, string key, out Vector3 pos, out Quaternion rot)
        {
            if (IsPrefabTool(itemId, key))
            {
                // v1.02: рукоятка Grip сажается точно в центр хвата ладони; инструмент смотрит вперёд с лёгким углом схождения к центру экрана.
                // Никакого смещения руки в центр: позицию руки задаёт правая кисть у правого края (ArmR/HoldArmPose), а здесь только localRotation инструмента.
                float sc = ModelScale(itemId, key);
                rot = itemId == "scanner" ? Quaternion.Euler(ToolCompensationPitch, ScannerConvergenceYaw, 1.5f) : Quaternion.Euler(ToolCompensationPitch, CutterConvergenceYaw, 0f);
                pos = HandGripPointSocket - rot * (ToolGripLocal * sc);
                return;
            }
            if (key == "minidrill") { pos = new Vector3(0f, -0.018f, 0.030f); rot = Quaternion.Euler(-8f, 0f, 0f); return; }
            pos = Vector3.zero; rot = Quaternion.identity;
        }

        // v0.81: локальная точка дула/линзы в осях модели: дочерняя точка MuzzlePoint из FBX (совместимость: Muzzle), иначе запасные координаты.
        static Vector3 ResolveMuzzleLocal(GameObject model, string itemId, string key)
        {
            if (model != null)
            {
                Transform[] all = model.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < all.Length; i++) if (all[i] != null && (all[i].name == "MuzzlePoint" || all[i].name == "Muzzle")) return model.transform.InverseTransformPoint(all[i].position);
            }
            if (itemId == "scanner") return new Vector3(0f, 0.030f, 0.192f);
            if (itemId == "multitool" || key == "laser_cutter" || key == "reinforced_cutter") return new Vector3(0f, 0.008f, 0.258f);
            if (key == "minidrill") return new Vector3(0f, 0.010f, 0.310f);
            return new Vector3(0f, 0f, 0.200f);
        }

        // v0.81: находит дочернюю точку MuzzlePoint на кончике ствола/линзы; если её нет в префабе — создаёт её как дочернюю к модели.
        void SetupMuzzlePoint(GameObject model, string itemId, string key)
        {
            MuzzlePointTransform = null; _muzzleLocal = ResolveMuzzleLocal(model, itemId, key);
            if (model == null) return;
            Transform[] all = model.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++) if (all[i] != null && (all[i].name == "MuzzlePoint" || all[i].name == "Muzzle")) { MuzzlePointTransform = all[i]; break; }
            if (MuzzlePointTransform == null)
            {
                GameObject go = new GameObject("MuzzlePoint"); go.transform.SetParent(model.transform, false); // Дочерняя точка на кончике ствола.
                go.transform.localPosition = _muzzleLocal; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
                MuzzlePointTransform = go.transform;
            }
            _muzzleLocal = model.transform.InverseTransformPoint(MuzzlePointTransform.position); // Локальная позиция относительно модели (для точного прицеливания при Slerp).
        }

        // v0.80: точная мировая цель для доворота инструмента (вызывается PlayerRig при активной резке лучом из центра камеры).
        public void SetAimTarget(Vector3 worldPoint) { _aimTargetWorld = worldPoint; _hasAimTarget = true; AimPointWorld = worldPoint; }
        public void ClearAimTarget() { _hasAimTarget = false; }

        // v0.80: цель прицеливания: при активной резке — точная точка попадания Raycast; в покое — точка на центральном луче камеры (сведение к прицелу).
        bool TryGetAimPoint(out Vector3 target)
        {
            if (_hasAimTarget) { target = _aimTargetWorld; return true; }
            Camera cam = _camera != null ? _camera : Camera.main;
            if (cam == null) { target = Vector3.zero; return false; }
            Ray ray = _player != null ? _player.CenterAimRay() : cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)); // v0.98: луч строго из базовой позы камеры (Head Bobbing не сбивает прицел резака).
            int mask = (1 << Layers.Terrain) | (1 << Layers.Prop) | (1 << Layers.Van) | (1 << Layers.Interactable);
            if (Physics.Raycast(ray, out RaycastHit hit, AimConvergenceDistance, mask, QueryTriggerInteraction.Ignore)) { target = hit.point; AimPointWorld = target; return true; }
            target = ray.GetPoint(AimConvergenceDistance); AimPointWorld = target; return true;
        }

        // v0.80: плавный доворот инструмента (Quaternion.Slerp) вокруг точки хвата: дуло/линза (+Z) точно на точку прицела/попадания.
        void UpdateToolAim(float dt)
        {
            if (_socketModelRef == null) return;
            Transform tr = _socketModelRef.transform;
            if (!IsLocalPlayer || !IsAimableTool) // Удалённые игроки/неприцельные предметы — базовая поза относительно кисти.
            {
                _hasAimWorldRotation = false;
                if (_hasBasePose) { tr.localPosition = BaseLocalPosition; tr.localRotation = BaseLocalRotation; }
                return;
            }
            if (Phase != EquipPhase.Idle || IsEquipAnimating || _helmetSuspended) { _hasAimWorldRotation = false; return; } // Во время доставания/шлема модель в базовой позе в сокете.
            Vector3 target;
            if (!TryGetAimPoint(out target)) return;
            float sc = Mathf.Abs(tr.localScale.x) > 1e-5f ? tr.localScale.x : 1f; // Модель масштабируется единообразно (ModelScale).
            Vector3 gripLocal = _gripLocal; // v0.92: доворот строго вокруг центра рукоятки Grip, зажатой в ладони.
            Vector3 gripWorld = tr.position + tr.rotation * (gripLocal * sc); // Текущая мировая точка хвата.
            Vector3 muzzleRelGrip = (_muzzleLocal - gripLocal) * sc; // Дуло относительно точки хвата.
            Quaternion cur = _hasAimWorldRotation ? _aimWorldRotation : tr.rotation; Quaternion desired = cur;
            for (int i = 0; i < 2; i++) // Два прохода: дуло с учётом его локального смещения точно ложится на цель.
            {
                Vector3 muzzle = gripWorld + desired * muzzleRelGrip;
                Vector3 dir = target - muzzle;
                if (dir.sqrMagnitude < 1e-8f) break;
                desired = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
            float sharp = _hasAimTarget ? AimSlerpSharpness : AimSlerpSharpnessIdle;
            float t = 1f - Mathf.Exp(-sharp * Mathf.Max(0f, dt));
            Quaternion next = Quaternion.Slerp(cur, desired, t);
            if (_hasAimTarget && Quaternion.Angle(next, desired) < AimSnapAngle) next = desired; // При активной резке — точно на точке попадания.
            _aimWorldRotation = next; _hasAimWorldRotation = true; tr.rotation = next;
            tr.position = gripWorld - next * (gripLocal * sc); // Точка хвата остаётся на месте в ладони при любом довороте.
            if (_player != null && _player.MiningHeld) _player.RefreshMiningBeamAfterAim(); // Луч пересчитывается из актуального дула после доворота.
        }

        void DestroySocketModel()
        {
            if (_socketModelRef != null) { _socketModelRef.SetActive(false); Destroy(_socketModelRef); _socketModelRef = null; } // Скрываем и удаляем.
            _miningVibe = false; MiningVibrationActive = false; MiningVibrationOffset = Vector3.zero; MiningVibrationEuler = Vector3.zero; _miningVibeBlend = 0f; // v0.56: сброс микровибрации.
            _hasAimTarget = false; AimPointWorld = Vector3.zero; _hasBasePose = false; BaseLocalPosition = Vector3.zero; BaseLocalRotation = Quaternion.identity; _hasAimWorldRotation = false; _aimWorldRotation = Quaternion.identity; MuzzlePointTransform = null; _gripLocal = Vector3.zero; // v0.80/0.81/0.92: сброс прицеливания/позы/точки дула/рукоятки.
            if (ThirdPersonSocket != null) ThirdPersonSocket.localPosition = Vector3.zero; // Возвращаем сокет в исходную точку кисти.
        }

        // v0.56: мягкая высокочастотная микровибрация (Mathf.PerlinNoise — без Random.insideUnitSphere и резких рывков).
        // Плавно входит/выходит (_miningVibeBlend), смещение ≤ 0.0035 м, доворот ≤ 0.85°.
        void UpdateMiningVibration(float dt, bool active)
        {
            _miningVibeBlend = Mathf.MoveTowards(_miningVibeBlend, active ? 1f : 0f, dt * 14f); // Плавный вход/выход за ~0.07 с.
            if (_miningVibeBlend <= 0.0001f) // Вибрация выключена.
            {
                _miningVibeBlend = 0f; MiningVibrationOffset = Vector3.zero; MiningVibrationEuler = Vector3.zero; // Строго ноль.
                if (ThirdPersonSocket != null) ThirdPersonSocket.localPosition = Vector3.zero; // Сокет в базовой точке.
                return; // Готово.
            }
            // Шаг фазы ограничен (~1/90 с): на просевшем кадре вибрация не «прыгает» рывком >3 мм, а лишь чуть замедляется.
            float vibeDt = Mathf.Min(Mathf.Max(0f, dt), 1f / 90f); // Ограниченный шаг времени для фазы.
            _vibeTime += vibeDt * MiningVibrationFrequency; // Фаза плавного шума (высокая частота, но непрерывные производные).
            float nx = Mathf.PerlinNoise(_vibeTime, 3.17f) * 2f - 1f; // -1..1.
            float ny = Mathf.PerlinNoise(11.3f, _vibeTime) * 2f - 1f; // -1..1.
            float nz = Mathf.PerlinNoise(_vibeTime * 0.7f + 5.7f, _vibeTime * 0.9f + 1.9f) * 2f - 1f; // -1..1.
            Vector3 pos = new Vector3(nx, ny, nz * 0.4f); if (pos.sqrMagnitude > 1f) pos.Normalize(); // Ограничиваем длину вектора единицей.
            MiningVibrationOffset = pos * (MiningVibrationPosAmplitude * _miningVibeBlend); // ≤ 3.5 мм по позиции.
            float rx = Mathf.PerlinNoise(_vibeTime * 0.85f + 17.1f, 4.3f) * 2f - 1f; // -1..1.
            float ry = Mathf.PerlinNoise(23.7f, _vibeTime * 0.85f + 9.2f) * 2f - 1f; // -1..1.
            float rz = Mathf.PerlinNoise(_vibeTime * 0.7f + 31.4f, _vibeTime * 0.8f + 14.6f) * 2f - 1f; // -1..1.
            Vector3 rot = new Vector3(rx, ry, rz); if (rot.sqrMagnitude > 1f) rot.Normalize(); // Ограничиваем длину вектора единицей.
            MiningVibrationEuler = rot * (MiningVibrationRotAmplitude * _miningVibeBlend); // ≤ 0.85° по углу.
            if (ThirdPersonSocket != null) ThirdPersonSocket.localPosition = MiningVibrationOffset; // Микросмещение привязано к сокету кисти (кость правой руки).
        }

        // Запускает анимацию удара/работы (резак/сканер/кирка/буровая) и увеличивает сетевой счётчик.
        // v0.56: для лазерных резаков импульс плавный и не перезапускается с нуля каждый тик (0.16 с) — без хаотичных рывков.
        public void PlayUseAnimation()
        {
            UseCounter++; // Счётчик для сети.
            if (IsLaserKey(VisualKey)) { if (_useTimer <= 0f) _useTimer = UseDuration; } // Резак: только мягкий микроимпульс, если предыдущий завершён.
            else _useTimer = UseDuration; // Кирка/сканер/прочее — полный замах.
        }

        void Update()
        {
            float dt = Time.deltaTime; if (dt <= 0f) return; // Пауза.
            if (IsLocalPlayer) // Локальный игрок: опрос активного слота + покачивание/инерция/использование.
            {
                RefreshNow(); // Смена слота/расход/клик в рюкзаке → анимация или обновление.
                UpdateLocalVisual(dt); // Покачивание/инерция/использование → смещение плеча ArmR (модель жёстко в кисти).
            }
            else UpdateRemoteVisual(dt); // Удалённый игрок: только анимация использования на 3-м лице.
        }

        // v0.40: покачивание/инерция/удар применяются к самому плечу/руке после обновления Animator (LateUpdate),
        // поэтому родная рука и зажатый в RightHandSocket предмет двигаются как единое целое (модель не «плавает»).
        void LateUpdate()
        {
            if (_socketModelRef == null) return; // Нет предмета.
            float dt = Time.deltaTime;
            if (_body != null && _body.AnimatorReady && _body.RightArm != null && Phase == EquipPhase.Idle && !IsEquipAnimating && !_helmetSuspended)
            {
                Quaternion offset = Quaternion.Euler(_armPitch, _armYaw, _armRoll); // Покачивание/инерция/удар в градусах.
                _body.RightArm.localRotation = _body.RightArm.localRotation * offset; // Плечо ArmR → вся рука + кисть + предмет в RightHandSocket.
                if (_body.RightElbow != null) _body.RightElbow.localRotation = _body.RightElbow.localRotation * Quaternion.Euler(_armPitch * 0.25f, 0f, _armRoll * 0.2f); // Лёгкий доворот локтя.
            }
            UpdateToolAim(dt); // v0.80: после Animator доворачиваем инструмент (Slerp) точно в точку прицела/попадания Raycast.
        }

        void UpdateLocalVisual(float dt)
        {
            if (_player == null || _camera == null) return; // Нет ссылок.
            float speed = _player.MoveSpeed; // Скорость игрока.
            bool sprint = _player.IsSprinting; // Бег на Shift.
            float targetMove = _player.Mode == PlayerMode.OnFoot && _player.IsGrounded ? Mathf.Clamp01(speed / 4f) : 0f; // Интенсивность движения 0..1.
            _moveBlend = Mathf.MoveTowards(_moveBlend, targetMove, dt * 5f); MoveBlend = _moveBlend; // Плавно.
            if (_moveBlend > 0.01f && targetMove > 0.01f) _bobPhase += dt * (sprint ? 11.5f : 7.5f) * (0.65f + 0.35f * Mathf.Clamp01(speed / 5.6f)); // Частота шагов/бега.
            // Покачивание предмета при ходьбе/беге (лёгкая «восьмёрка» поверх родной руки).
            BobOffset = new Vector3(Mathf.Sin(_bobPhase) * 0.012f, Mathf.Abs(Mathf.Cos(_bobPhase)) * 0.009f, 0f) * _moveBlend; // Смещение.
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
            // Анимация использования (удар/работа резака/инструмента) — v0.40: смещает руку/плечо, модель жёстко в кисти.
            _usePitch = 0f; _useYaw = 0f; _useRoll = 0f; // Покой по умолчанию.
            bool laserKey = IsLaserKey(VisualKey); // v0.56: лазерный резак — только едва заметный плавный импульс.
            bool vibeActive = _miningVibe || (laserKey && _useTimer > 0f && _lastUseNetTime > 0f && Time.time - _lastUseNetTime < 0.28f); // Микровибрация: удержание ЛКМ (локально) или свежие сетевые тики.
            UpdateMiningVibration(dt, vibeActive); // v0.56: мягкая высокочастотная вибрация (Перлин), плавный вход/выход.
            if (_useTimer > 0f) // Анимация активна.
            {
                _useTimer = Mathf.Max(0f, _useTimer - dt); // Тикает.
                float p = 1f - _useTimer / UseDuration; // 0..1.
                float strike = Mathf.Sin(p * Mathf.PI); // Плавный удар/выпад.
                if (laserKey) { _usePitch = LaserUsePitch * strike; _useYaw = LaserUseYaw * strike; _useRoll = LaserUseRoll * strike; } // v0.56: резак/сканер — ~0.9° вместо 28° (в 10+ раз меньше).
                else { _usePitch = -28f * strike; _useYaw = 10f * strike; _useRoll = 14f * strike; } // Кирка/прочее — полный замах.
                Use01 = 1f - _useTimer / UseDuration; // Прогресс 0..1.
            }
            else Use01 = 0f; // Покой.
            // v0.40: покачивание при ходьбе/беге + инерция камеры + удар → к плечу ArmR; модель в кисти остаётся с нулевым локальным смещением.
            // v0.56: + микровибрация резака (≤ 0.85°) и микросмещение сокета (≤ 3.5 мм) — прицел/камера не трясутся.
            float bobPitch = Mathf.Sin(_bobPhase) * 1.8f * _moveBlend; // Вертикальный мах плеча (градусы).
            float bobRoll = Mathf.Abs(Mathf.Cos(_bobPhase)) * 1.2f * _moveBlend; // Лёгкий крен при шаге.
            _armPitch = bobPitch + SwayEuler.x + _usePitch + MiningVibrationEuler.x; // Итог по X.
            _armYaw = SwayEuler.y + _useYaw + MiningVibrationEuler.y; // Итог по Y.
            _armRoll = bobRoll + SwayEuler.z + _useRoll + MiningVibrationEuler.z; // Итог по Z.
            if (_socketModelRef != null && _hasBasePose) { _socketModelRef.transform.localPosition = BaseLocalPosition; _socketModelRef.transform.localRotation = BaseLocalRotation; } // v0.80: базовая поза в сокете; прицельный доворот — в LateUpdate.
        }

        void UpdateRemoteVisual(float dt)
        {
            _usePitch = 0f; _useYaw = 0f; _useRoll = 0f; // Покой.
            bool laserKey = IsLaserKey(VisualKey); // v0.56: у напарника резак тоже вибрирует едва заметно.
            bool vibeActive = laserKey && (Time.time - _lastUseNetTime) < 0.28f; // Свежие сетевые тики использования резака.
            UpdateMiningVibration(dt, vibeActive); // Микровибрация (Перлин, ≤ 3.5 мм / 0.85°).
            if (_useTimer > 0f) // Анимация использования у удалённого.
            {
                _useTimer = Mathf.Max(0f, _useTimer - dt); // Тикает.
                float p = 1f - _useTimer / UseDuration; float strike = Mathf.Sin(p * Mathf.PI); // 0..1.
                if (laserKey) { _usePitch = LaserUsePitch * strike; _useYaw = LaserUseYaw * strike; _useRoll = LaserUseRoll * strike; } // v0.56: резак — едва заметный импульс.
                else { _usePitch = -30f * strike; _useYaw = 8f * strike; _useRoll = 10f * strike; } // Кирка/прочее — виден замах/удар со стороны.
                Use01 = 1f - _useTimer / UseDuration;
            }
            else Use01 = 0f;
            _armPitch = _usePitch + MiningVibrationEuler.x; _armYaw = _useYaw + MiningVibrationEuler.y; _armRoll = _useRoll + MiningVibrationEuler.z; // У удалённого нет камерного боба/sway — только удар и микровибрация.
            if (_socketModelRef != null && _hasBasePose) { _socketModelRef.transform.localPosition = BaseLocalPosition; _socketModelRef.transform.localRotation = BaseLocalRotation; } // v0.80: базовая поза в кисти (позу руки ведёт Animator + LateUpdate).
        }
    }
}
