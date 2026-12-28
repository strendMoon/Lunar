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
                    lp = Vector3.zero; // v1.17.2: предмет центрируется в кулаке (сокет = центр хвата на кости HandR), модель направлена вперёд по -Y кисти.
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
        // v1.18: смена предмета с пояса (правого бедра): фаза 1 — опускание к бедру 0.25 с, подмена в нижней точке, фаза 2 — подъём в стойку 0.30 с.
        public const float ReachSeconds = 0.25f; // Фаза 1 (HolsterToBelt/ReachBelt): рука опускается к правому бедру/поясу.
        public const float BringSeconds = 0.30f; // Фаза 2 (EquipFromBelt): подъём нового предмета с пояса в рабочую стойку.
        public const float ReturnSeconds = 0.20f; // Возврат пустой руки с пояса в Idle (ReturnFromBelt).
        public const float EquipDrawTotalSeconds = ReachSeconds + BringSeconds; // Полная смена предмета 0.55 с (0.45–0.60 с).
        public const float EquipPutAwayTotalSeconds = ReachSeconds + ReturnSeconds; // Уборка на пояс/в пустой слот 0.45 с.
        // v1.19: 4 типа хвата (ItemCatalog.HoldPoseFor / ItemStack.HoldPose) + жёсткий зазор от поверхности ладони/перчатки.
        public const float HoldPoseCrossFadeSeconds = 0.15f; // CrossFade Animator при EquipFromBelt к позе кисти/пальцев под HoldPoseType.
        public const float HandSurfaceGap = 0.005f; // Минимальный зазор между гранью предмета и поверхностью ладони/пальцев, м.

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
        public HoldPoseType HoldPose => _holdPoseType; // v1.19: текущий тип хвата в правой кисти (синхронизируется по сети).
        public bool IsRegripAllowed => _holdPoseType == HoldPoseType.PistolGrip || _holdPoseType == HoldPoseType.CylinderGrip; // v1.19: перехват раз в 28–32 с только для инструментов и цилиндров.
        public bool Stowed => _stowed; // Предмет убран тем же слотом (лежит «за спиной», слот остаётся выбранным).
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
        // ================= v1.17: дыхание кисти (micro-sway) и периодический перехват предмета (regrip) =================
        public const float MicroBreathPeriod = 4.0f; // Период спокойного дыхания, с.
        public const float MicroSwayPosAmplitude = 0.0018f; // Амплитуда едва заметного покачивания кисти/предмета в такт дыханию, м (≤ 2 мм).
        public const float MicroSwayRotAmplitudeDeg = 0.45f; // Амплитуда микродоворота кисти, градусы.
        public const float MicroFingerBreathDeg = 1.2f; // Микродыхание пальцев на рукояти, градусы.
        public const float RegripMinSeconds = 28f; // Минимальная пауза спокойного ношения до перехвата, с.
        public const float RegripMaxSeconds = 32f; // Максимальная пауза спокойного ношения до перехвата, с.
        public const float RegripDuration = 1.35f; // Длительность анимации перехвата (1.2–1.5 с).
        public const float RegripCancelSeconds = 0.05f; // Мгновенный сброс (CrossFade 0.05 с) при использовании/смене слота.
        public const float RegripLiftMeters = 0.012f; // Лёгкий «подброс» рукояти в ладони, м.
        public const float RegripWristPitchDeg = 3.0f; // Лёгкий доворот кисти при перехвате, градусы (X).
        public const float RegripWristRollDeg = 2.2f; // Лёгкий крен кисти при перехвате, градусы (Z).
        // Пресеты пальцев правой кисти [finger*3 + segment]: базовый хват инструмента (указательный — на спусковом крючке).
        static readonly float[] GripToolRightBase = { 8f, 10f, 8f, 12f, 10f, 8f, 30f, 36f, 28f, 32f, 38f, 30f, 32f, 38f, 30f }; // v1.17.2: PistolGrip — большой прижат к рукояти, указательный — на спусковом крючке.
        // v1.19: базовые пресеты пальцев для остальных 3 типов хвата (синхронно с AnimatorAssetSetup.FingerGripPalm/Cylinder/Flat).
        static readonly float[] GripPalmRightBase = { 10f, 12f, 10f, 18f, 22f, 16f, 20f, 24f, 18f, 22f, 26f, 20f, 24f, 28f, 22f }; // PalmHold: мягкая «чаша» из полусогнутых пальцев.
        static readonly float[] GripCylinderRightBase = { 16f, 20f, 14f, 26f, 30f, 24f, 30f, 34f, 26f, 32f, 36f, 28f, 32f, 36f, 28f }; // CylinderGrip: обхват корпуса снаружи.
        static readonly float[] GripFlatRightBase = { 16f, 20f, 14f, -6f, -8f, -6f, -8f, -10f, -8f, -8f, -10f, -8f, -10f, -12f, -8f }; // FlatHold: большой сверху, 4 пальца выпрямлены «полкой» снизу.
        static float[] FingerBaseFor(HoldPoseType t) => t == HoldPoseType.PalmHold ? GripPalmRightBase : t == HoldPoseType.CylinderGrip ? GripCylinderRightBase : t == HoldPoseType.FlatHold ? GripFlatRightBase : GripToolRightBase;
        static bool IsRegripType(HoldPoseType t) => t == HoldPoseType.PistolGrip || t == HoldPoseType.CylinderGrip;
        static readonly float[] RegripOpenRight = { 6f, 6f, 4f, 8f, 8f, 6f, 16f, 16f, 12f, 16f, 16f, 12f, 14f, 14f, 10f }; // Насколько пальцы разжимаются при перехвате.
        static readonly float[] RegripSqueezeRight = { 4f, 4f, 3f, 2f, 1f, 1f, 4f, 4f, 3f, 4f, 4f, 3f, 4f, 4f, 3f }; // Финальный лёгкий дожим рукояти.
        public bool IsRegripping => _regripT >= 0f; // Идёт ли сейчас анимация перехвата.
        public float RegripOpen01 { get; private set; } // 0 — плотный хват, 1 — пальцы максимально разжаты в фазе перехвата.
        public float RegripProgress01 => _regripT >= 0f ? Mathf.Clamp01(_regripT / RegripDuration) : 0f; // Прогресс перехвата 0..1.
        public float SecondsToNextRegrip => Mathf.Max(0f, _regripTimer); // Сколько осталось до следующего перехвата, с.
        public Vector3 MicroSwayOffset { get; private set; } // Текущее дыхательное микросмещение кисти/сокета, м.
        public Vector3 MicroSwayEuler { get; private set; } // Текущий дыхательный микродоворот кисти, градусы.
        public int RegripCount { get; private set; } // Сколько перехватов завершено.
        public int RegripCancelCount { get; private set; } // Сколько перехватов мгновенно сброшено использованием/сменой слота.
        public float FingerFlexRight(int finger, int segment) { return _heldFlex[Mathf.Clamp(finger, 0, 4) * 3 + Mathf.Clamp(segment, 0, 2)]; } // Текущий flex пальца правой кисти, градусы.

        static readonly int HashIdle = Animator.StringToHash("EquipIdle"); // Слой прозрачен, рука в Locomotion.
        // v1.18: состояния верхнего слоя тела UpperBodyEquip (правая рука/кисть/пальцы).
        static readonly int HashReachBelt = Animator.StringToHash("ReachBelt"); // Пустая рука → правый бедро/пояс.
        // v1.19: состояния удержания/убирания/доставания по 4 типам хвата (UpperBodyEquip, индекс 1).
        static readonly int HashHoldPistol = Animator.StringToHash("EquipHoldPistol");
        static readonly int HashHoldPalm = Animator.StringToHash("EquipHoldPalm");
        static readonly int HashHoldCylinder = Animator.StringToHash("EquipHoldCylinder");
        static readonly int HashHoldFlat = Animator.StringToHash("EquipHoldFlat");
        static readonly int HashHolsterPistol = Animator.StringToHash("HolsterToBeltPistol");
        static readonly int HashHolsterPalm = Animator.StringToHash("HolsterToBeltPalm");
        static readonly int HashHolsterCylinder = Animator.StringToHash("HolsterToBeltCylinder");
        static readonly int HashHolsterFlat = Animator.StringToHash("HolsterToBeltFlat");
        static readonly int HashDrawPistol = Animator.StringToHash("EquipFromBeltPistol");
        static readonly int HashDrawPalm = Animator.StringToHash("EquipFromBeltPalm");
        static readonly int HashDrawCylinder = Animator.StringToHash("EquipFromBeltCylinder");
        static readonly int HashDrawFlat = Animator.StringToHash("EquipFromBeltFlat");
        static int HoldStateHash(HoldPoseType t) => t == HoldPoseType.PalmHold ? HashHoldPalm : t == HoldPoseType.CylinderGrip ? HashHoldCylinder : t == HoldPoseType.FlatHold ? HashHoldFlat : HashHoldPistol;
        static int HolsterStateHash(HoldPoseType t) => t == HoldPoseType.PalmHold ? HashHolsterPalm : t == HoldPoseType.CylinderGrip ? HashHolsterCylinder : t == HoldPoseType.FlatHold ? HashHolsterFlat : HashHolsterPistol;
        static int DrawStateHash(HoldPoseType t) => t == HoldPoseType.PalmHold ? HashDrawPalm : t == HoldPoseType.CylinderGrip ? HashDrawCylinder : t == HoldPoseType.FlatHold ? HashDrawFlat : HashDrawPistol;
        static readonly int HashReturnFromBelt = Animator.StringToHash("ReturnFromBelt"); // Пустая рука: пояс → Idle-стойка.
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
        HoldPoseType _holdPoseType = HoldPoseType.PistolGrip; // v1.19: фактический тип хвата в кисти (для позы Animator и пальцев).
        HoldPoseType _desiredHoldPose = HoldPoseType.PistolGrip; // v1.19: целевой тип хвата (по сети/из ItemCatalog).
        bool _stowed; // Убран тем же слотом (рука пуста, слот активен).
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
        // v1.17: состояние дыхания кисти и перехвата предмета.
        float _breathPhase, _microBlend; // Фаза дыхания (рад) и плавность микродвижений 0..1.
        float _regripTimer = 30f, _regripT = -1f; // Таймер до перехвата и время текущего перехвата (<0 — не активен).
        float _regripOpen, _regripSqueeze, _regripLiftEase; // Разжатие пальцев 0..1, финальный дожим 0..1, подброс рукояти 0..1.
        float _regripCancelLeft, _regripCancelFrom; // Остаток быстрого сброса (0.05 с) и значение разжатия на момент отмены.
        readonly float[] _heldFlex = new float[15]; // Текущие углы сгибания 15 фаланг правой кисти при удержании предмета.
        // v1.19: облако вершин ладони (в осях RightHandSocket, rest-поза) для авто-смещения предмета по Bounds с зазором 0.005 м.
        bool _handCloudBuilt; Vector3[] _palmCloud;
        bool _vehicleWheelHidden; // v1.22: предмет временно скрыт, пока настоящие руки водителя держат руль.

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

        // v1.22: скрывает предмет в руке на время вождения (настоящие руки космонавта заняты рулём).
        public void SetVehicleWheelHidden(bool hidden)
        {
            _vehicleWheelHidden = hidden; // Флаг.
            if (_socketModelRef != null) _socketModelRef.SetActive(!hidden); // Модель в кисти видима только вне кресла водителя.
        }

        // v0.56: включает/выключает мягкую микровибрацию резака (вызывается PlayerRig каждый кадр добычи ЛКМ по жиле).
        // Смещение применяется к сокету кисти (≤ 0.0035 м), доворот — к плечу ArmR (≤ 0.85°); без Random и рывков.
        public void SetMiningVibration(bool active)
        {
            _miningVibe = active; MiningVibrationActive = active; // Цель; плавность обеспечивает _miningVibeBlend.
            if (!active) _lastUseNetTime = -99f; // Локальный стоп.
        }

        // v1.17: сброс таймера перехвата (новый предмет в руке / завершение перехвата). seconds < 0 — случайно 28–32 с.
        public void ResetRegripTimer(float seconds = -1f)
        {
            _regripTimer = !IsRegripType(_holdPoseType) ? 0f : (seconds >= 0f ? seconds : Random.Range(RegripMinSeconds, RegripMaxSeconds)); // v1.19: перехват только PistolGrip/CylinderGrip.
            _regripT = -1f; _regripOpen = 0f; _regripSqueeze = 0f; _regripLiftEase = 0f; _regripCancelLeft = 0f; RegripOpen01 = 0f;
        }

        // v1.17: немедленно запустить анимацию перехвата (демо/скриншоты/отладка); в игре срабатывает сама через 28–32 с.
        public void TriggerRegrip()
        {
            if (_socketModelRef == null || _equipRoutine != null || Phase != EquipPhase.Idle) return;
            if (!IsRegripType(_holdPoseType)) return; // v1.19: PalmHold/FlatHold не перехватываются — только плавное покачивание/дыхание.
            _regripTimer = 0f;
        }

        // v1.17: мгновенный сброс перехвата при использовании (ЛКМ/ПКМ), сканировании или смене слота.
        // CrossFade за RegripCancelSeconds = 0.05 с: пальцы за 50 мс возвращаются в плотный хват, выстрел не задерживается.
        public void CancelRegrip()
        {
            if (_regripCancelLeft > 0f && _regripT < 0f) return; // Уже в фазе быстрого сброса.
            if (_regripT < 0f && _regripOpen <= 0.0001f) return; // Перехват не активен.
            _regripCancelFrom = Mathf.Max(RegripOpen01, _regripOpen); _regripCancelLeft = RegripCancelSeconds; _regripT = -1f; _regripOpen = 0f; _regripSqueeze = 0f;
            RegripCancelCount++;
        }

        // Лазерный ли ключ модели (резак/усиленный резак) — для них используется микровибрация вместо замаха.
        static bool IsLaserKey(string key) => key == "laser_cutter" || key == "reinforced_cutter";

        // Публично: сброс/принудительное обновление предмета в руке по активному быстрому слоту.
        // force = true — мгновенно (старт, расход предмета); false — с анимацией доставания при смене слота.
        public void RefreshNow(bool force = false)
        {
            if (!IsLocalPlayer || _player == null || _player.Inventory == null) return; // Только локальный игрок.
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
            if (!IsLocalPlayer || _player == null || _player.Inventory == null) return false; // Только локальный и не во время анимации шлема.
            ItemStack sel = _player.Inventory.SelectedQuickItem(); if (sel == null) return false; // Слот пуст — убирать нечего.
            if (_stowed) { _stowed = false; BeginEquip(sel.Id, true); } // Достаём тот же предмет из-за спины.
            else { _stowed = true; BeginEquip("", true); } // Убираем предмет в рюкзак.
            return true; // Действие выполнено.
        }

        // Мгновенно выставляет предмет в руке локального игрока (без анимации) — старт, расход, принудительный сброс.
        void ApplyImmediateLocal(string itemId)
        {
            itemId = itemId ?? ""; // Нормализация.
            StopEquipRoutine(); // Любая текущая анимация отменяется.
            _desiredItemId = itemId; _desiredHoldPose = ItemCatalog.HoldPoseFor(itemId); VisualKey = HandItemModels.ResolveKey(itemId); // Запоминаем.
            ApplySocketItem(itemId, _desiredHoldPose); // Мгновенно строим/убираем модель в кисти (+ авто-смещение по Bounds).
            PlayEquipState(string.IsNullOrEmpty(itemId) ? HashIdle : HoldStateHash(_holdPoseType), 0f); // Рука в рабочей стойке под нужный HoldPoseType.
        }

        // Сетевая синхронизация (совместимость v0.22): мгновенно применяет предмет и счётчик использования без анимации.
        public void ApplyNetworkItem(string itemId, int useCounter = 0, int holdPoseType = -1)
        {
            itemId = itemId ?? ""; // Нормализация.
            StopEquipRoutine(); // Отменяем анимацию.
            HoldPoseType hp = holdPoseType >= 0 ? (HoldPoseType)holdPoseType : ItemCatalog.HoldPoseFor(itemId); // v1.19: тип хвата из сети (или из каталога).
            _desiredItemId = itemId; _desiredHoldPose = hp; VisualKey = HandItemModels.ResolveKey(itemId); // Запоминаем.
            ApplySocketItem(itemId, hp); // Мгновенная модель + посадка по Bounds.
            PlayEquipState(string.IsNullOrEmpty(itemId) ? HashIdle : HoldStateHash(_holdPoseType), 0f); // Стойка под HoldPoseType.
            ApplyUseCounter(useCounter); // Анимация использования.
        }

        // v0.35: сетевая синхронизация переключения слота/доставания. При новом EquipCounter у всех игроков
        // перезапускается та же анимация руки к рюкзаку с тем же целевым предметом и сменой модели в фазе 2.
        public void ApplyNetworkEquip(string targetItemId, int equipCounter, int useCounter = 0, int holdPoseType = -1)
        {
            targetItemId = targetItemId ?? ""; // Нормализация.
            HoldPoseType hp = holdPoseType >= 0 ? (HoldPoseType)holdPoseType : ItemCatalog.HoldPoseFor(targetItemId); // v1.19: HoldPoseType синхронизируется сетевым снимком.
            if (!_hasNetEquip) // Первое состояние (вход/позднее подключение) — сразу без анимации.
            {
                _hasNetEquip = true; _lastNetEquipCounter = equipCounter; EquipCounter = Mathf.Max(EquipCounter, equipCounter); // Запоминаем счётчик.
                ApplyNetworkItem(targetItemId, useCounter, (int)hp); // Мгновенно.
                return; // Готово.
            }
            if (equipCounter > _lastNetEquipCounter) // Новая смена слота/доставание у напарника.
            {
                _lastNetEquipCounter = equipCounter; EquipCounter = Mathf.Max(EquipCounter, equipCounter); // Синхронизируем счётчик.
                BeginEquip(targetItemId, false, hp); // Та же анимация с пояса и та же поза хвата (без изменения счётчика).
            }
            else if ((targetItemId != _desiredItemId || hp != _desiredHoldPose) && !IsEquipAnimating) // Коррекция без счётчика (совместимость).
            {
                _desiredItemId = targetItemId; _desiredHoldPose = hp; VisualKey = HandItemModels.ResolveKey(targetItemId); ApplySocketItem(targetItemId, hp); PlayEquipState(string.IsNullOrEmpty(targetItemId) ? HashIdle : HoldStateHash(_holdPoseType), 0f); // Мгновенно.
            }
            ApplyUseCounter(useCounter); // Счётчик использования (удар/работа).
        }

        // Применяет счётчик использования (анимация удара/работы) без перезапуска доставания.
        void ApplyUseCounter(int useCounter)
        {
            if (useCounter > UseCounter) // Новый тик использования.
            {
                CancelRegrip(); // v1.17: использование/выстрел мгновенно сбрасывает перехват.
                UseCounter = useCounter; _lastUseNetTime = Time.time; // Запоминаем время сетевого тика (для микровибрации у напарника).
                if (IsLaserKey(VisualKey)) { if (_useTimer <= 0f) _useTimer = UseDuration; } // v0.56: резак не перезапускает замах с нуля посреди импульса.
                else _useTimer = UseDuration; // Кирка/прочее — полный замах.
            }
            else UseCounter = useCounter; // Синхронизируем счётчик.
        }

        // Запускает анимацию доставания/убирания. local=true — переключение локального игрока (увеличивает EquipCounter).
        void BeginEquip(string targetItemId, bool local, HoldPoseType? holdPoseOverride = null)
        {
            CancelRegrip(); // v1.17: смена слота/переключение предмета мгновенно сбрасывает перехват (CrossFade 0.05 с).
            targetItemId = targetItemId ?? ""; // Нормализация.
            HoldPoseType targetHold = holdPoseOverride.HasValue ? holdPoseOverride.Value : ItemCatalog.HoldPoseFor(targetItemId); // v1.19: целевой тип хвата.
            // v1.18: быстрые нажатия 1→2→3, пока рука ещё опускается к поясу (фаза 1) — НЕ сбрасываем таймлайн и не ставим в очередь:
            // просто меняем конечный предмет и его HoldPoseType, подмена произойдёт в той же нижней точке у пояса.
            if (local && _equipRoutine != null && Phase == EquipPhase.ReachingBack)
            {
                EquipCounter++; _desiredItemId = targetItemId; _desiredHoldPose = targetHold; VisualKey = HandItemModels.ResolveKey(targetItemId);
                return;
            }
            bool wasBusy = _equipRoutine != null; // Уже шла анимация (спам клавиш/кликов в фазе подъёма).
            HoldPoseType holsterPose = _holdPoseType; // v1.19: из какой позы хвата убираем текущий предмет на пояс.
            StopEquipRoutine(); // Жёсткая отмена: StopCoroutine + ResetTrigger.
            if (wasBusy) { DestroySocketModel(); _socketItemId = ""; } // Спам: старый объект в руке мгновенно удаляется, дублей нет.
            bool holdingVisual = !string.IsNullOrEmpty(_socketItemId); // В руке визуально есть предмет → сначала убираем его на пояс.
            _desiredItemId = targetItemId; _desiredHoldPose = targetHold; VisualKey = HandItemModels.ResolveKey(targetItemId); // Новый целевой предмет и поза хвата.
            if (local) EquipCounter++; // Счётчик для сети (перезапуск анимации у всех).
            PlayEquipState(holdingVisual ? HolsterStateHash(holsterPose) : HashReachBelt, 0f); // Фаза 1: рука опускается к правому бедру/поясу (из текущей позы хвата).
            Phase = EquipPhase.ReachingBack; // Текущая фаза (совместимое имя enum — «движение к поясу вниз»).
            _equipRoutine = StartCoroutine(EquipRoutine()); // Фазы 2–3.
        }

        // v1.19: корутина смены предмета с пояса: 0.25 с вниз к бедру → подмена префаба + SFX защёлки → 0.30 с подъём с CrossFade 0.15 с
        // в позу кисти/пальцев под HoldPoseType (PistolGrip/PalmHold/CylinderGrip/FlatHold) или 0.20 с возврат пустой руки.
        System.Collections.IEnumerator EquipRoutine()
        {
            yield return new WaitForSeconds(ReachSeconds); // Фаза 1 (0.25 с): кисть в нижней точке у правого бедра/пояса, вне центра экрана.
            string targetItemId = _desiredItemId ?? ""; // Берём АКТУАЛЬНЫЙ конечный слот (быстрые 1→2→3 не «залипают»).
            HoldPoseType targetHold = _desiredHoldPose; // v1.19: актуальный HoldPoseType конечного предмета.
            ApplySocketItem(targetItemId, targetHold); // Момент подмены (~0.25 с): старый предмет скрыт, новый появляется в RightHandSocket у пояса (+ авто-смещение по Bounds).
            if (IsLocalPlayer) Sfx.PlayUi(SfxId.BeltLatch, 0.62f); // Короткий звук защёлки поясного крепления.
            if (!string.IsNullOrEmpty(targetItemId)) // Фаза 2 (0.30 с): подъём нового предмета с бедра вперёд в рабочую стойку.
            {
                Phase = EquipPhase.BringingForward;
                PlayEquipState(DrawStateHash(_holdPoseType), 0f, true, HoldPoseCrossFadeSeconds); // v1.19: Animator CrossFade 0.15 с выставляет кисть и пальцы под HoldPoseType.
                yield return new WaitForSeconds(BringSeconds); // Ждём завершения подъёма (пальцы обжимают рукоять/поддерживают предмет к концу клипа).
                PlayEquipState(HoldStateHash(_holdPoseType), 0f, true, 0.08f); // Фиксируем рабочую стойку выбранного типа хвата.
            }
            else // Пустой слот: рука без предмета возвращается с пояса в Idle-стойку (0.20 с).
            {
                Phase = EquipPhase.Returning;
                PlayEquipState(HashReturnFromBelt, 0f);
                yield return new WaitForSeconds(ReturnSeconds);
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
        void PlayEquipState(int stateHash, float normalizedTime, bool crossFade = false, float fadeSeconds = 0f)
        {
            if (_body == null) return; // Нет тела.
            if (_body.AnimatorReady) { _body.AnimatorComponent.ResetTrigger("EquipDraw"); _body.AnimatorComponent.ResetTrigger("EquipPutAway"); } // Чистим старые триггеры.
            if (stateHash == HashIdle) { _body.PlayEquipState(HashIdle, 0f); _body.SetEquipLayerWeight(0f); return; } // Покой: рука следует базовому слою.
            _body.SetEquipLayerWeight(1f); // Слой руки активен (перекрывает только правую руку поверх ходьбы/бега/прыжка).
            if (crossFade && fadeSeconds > 0.0001f) _body.CrossFadeEquipState(stateHash, fadeSeconds, normalizedTime); // v1.19: плавный CrossFade между позами хвата.
            else _body.PlayEquipState(stateHash, normalizedTime); // Запуск состояния (для спама — с кадра 0).
        }

        // Создаёт/убирает модель в единой точке крепления (RightHandSocket). Старая модель всегда уничтожается.
        // v1.19: посадка зависит от HoldPoseType (ItemCatalog/ItemStack.HoldPose) и всегда смещается по Bounds так, чтобы
        // ближайшая к ладони грань предмета лежала снаружи поверхности ладони/перчатки с зазором HandSurfaceGap = 0.005 м.
        void ApplySocketItem(string itemId, HoldPoseType? holdPoseOverride = null)
        {
            itemId = itemId ?? ""; // Нормализация.
            DestroySocketModel(); // Убираем старую модель (без дублей).
            _socketItemId = itemId; // Запоминаем фактический предмет в кисти.
            if (!MiningTools.IsLaser(itemId)) { _miningVibe = false; MiningVibrationActive = false; } // v0.56: вибрация только у лазерных резаков.
            if (string.IsNullOrEmpty(itemId)) return; // Пустые руки — модели нет.
            HoldPoseType type = holdPoseOverride.HasValue ? holdPoseOverride.Value : ItemCatalog.HoldPoseFor(itemId); // v1.19: тип хвата (из сети или каталога).
            _holdPoseType = type; _desiredHoldPose = type; // Текущий/целевой тип хвата.
            if (ThirdPersonSocket == null) return; // Нет сокета.
            _socketModelRef = HandItemModels.Build(itemId, ThirdPersonSocket, "HandItem"); // Строим модель в правой кисти.
            _gripLocal = IsPrefabTool(itemId, VisualKey) ? ToolGripLocal : Vector3.zero; // v0.92: у префабных инструментов рукоятка Grip смещена относительно начала координат модели.
            float sc = ModelScale(itemId, VisualKey); // Масштаб под руку (единый для 1-го и 3-го лица).
            _socketModelRef.transform.localPosition = Vector3.zero; _socketModelRef.transform.localRotation = Quaternion.identity; _socketModelRef.transform.localScale = Vector3.one * sc; // Базовая поза для обмера Bounds.
            Vector3 bp; Quaternion br; ComputeHoldPose(itemId, VisualKey, type, sc, out bp, out br); // v1.19: Bounds-посадка с авто-смещением от ладони + ориентация под тип хвата.
            BaseLocalPosition = bp; BaseLocalRotation = br; _hasBasePose = true;
            _socketModelRef.transform.localPosition = bp; _socketModelRef.transform.localRotation = br; // Модель в ладони; дуло смотрит вперёд/к центру, а не вверх в небо.
            _socketModelRef.transform.localScale = Vector3.one * sc; // Масштаб под руку.
            ConfigureHeldItemPhysics(_socketModelRef); // v1.47: у предмета в руке строго выключены коллайдеры, Rigidbody kinematic и игнорируется слой игрока.
            SetupMuzzlePoint(_socketModelRef, itemId, VisualKey); // v0.81: дочерняя точка MuzzlePoint на кончике ствола (из FBX или создаётся запасная).
            _hasAimTarget = false; AimPointWorld = Vector3.zero; _hasAimWorldRotation = false; _aimWorldRotation = br; // Точная цель/накопленный доворот сбрасываются при смене предмета.
            if (_vehicleWheelHidden) _socketModelRef.SetActive(false); // v1.22: за рулём предмет в руке скрыт (руки на руле).
            ResetRegripTimer(); // v1.17/v1.19: новый предмет в руке — отсчёт до первого перехвата (только PistolGrip/CylinderGrip).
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

        // v1.47: снятие любой физической коллизии у предмета в RightHandSocket.
        // Все Collider выключаются (enabled=false), Rigidbody переводятся в isKinematic=true без гравитации/детекта,
        // а для каждого коллайдера предмета включается Physics.IgnoreCollision со всеми коллайдерами игрока (CharacterController/кость/капсула).
        void ConfigureHeldItemPhysics(GameObject model)
        {
            if (model == null) return; // Нет модели.
            Rigidbody[] rbs = model.GetComponentsInChildren<Rigidbody>(true); // Все тела предмета (включая дочерние).
            for (int i = 0; i < rbs.Length; i++)
            {
                Rigidbody rb = rbs[i]; if (rb == null) continue; // Пропуск.
                rb.isKinematic = true; rb.useGravity = false; rb.detectCollisions = false; // Полностью отключаем динамику.
                rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; // Гасим возможные скорости.
            }
            Collider[] cols = model.GetComponentsInChildren<Collider>(true); // Все коллайдеры предмета.
            if (cols.Length == 0) return; // Нечего выключать.
            System.Collections.Generic.List<Collider> playerCols = new System.Collections.Generic.List<Collider>(); // Коллайдеры игрока (CharacterController и кости).
            Transform playerRoot = _player != null ? _player.transform : (_body != null ? _body.transform.root : null); // Корень игрока.
            if (playerRoot != null) { Collider[] pcs = playerRoot.GetComponentsInChildren<Collider>(true); for (int i = 0; i < pcs.Length; i++) if (pcs[i] != null) playerCols.Add(pcs[i]); } // Включая CharacterController.
            for (int i = 0; i < cols.Length; i++)
            {
                Collider c = cols[i]; if (c == null) continue; // Пропуск.
                c.enabled = false; c.isTrigger = false; // Строго выключен.
                for (int p = 0; p < playerCols.Count; p++) { Collider pc = playerCols[p]; if (pc == null || pc == c) continue; Physics.IgnoreCollision(c, pc, true); } // Никогда не цепляется за игрока/CharacterController.
            }
        }

        // v1.17.2: RightHandSocket — дочерний объект КОСТИ КИСТИ HandR (центр сжатого кулака). Оси сокета = оси кисти:
        //   X — к тыльной стороне кисти (+X) / ладонь смотрит в −X; Y — к запястью; Z — к указательному/большому пальцу.
        // Инструмент разворачивается так: рукоять (модельная +Y) идёт вдоль Z кисти (через кулак от мизинца к указательному),
        // ствол/линза (модельные +Z) — вдоль -Y кисти (из кулака вперёд). При повороте кисти в рабочей стойке (HandR) ствол смотрит вперёд по оси взгляда.
        static readonly Vector3 ToolGripLocal = new Vector3(0f, -0.078f, -0.058f); // Центр рукоятки Grip в осях префабов LaserCutter/GeoScanner (обмер по bounds).
        static readonly Quaternion ToolGripRotation = Quaternion.Euler(90f, 0f, 0f); // +Z модели → -Y кисти (ствол вперёд), +Y модели → +Z кисти (рукоять в кулаке).
        // v1.47: калибровка под обновлённые кости кисти HandR/пальцев (RightHandSocket = центр кулака, оси: +X — тыл кисти, -X — ладонь, +Y — запястье, +Z — большой/указательный палец).
        const float GripLoopY = -0.015f; // Центр рукояти/цилиндра в петле согнутых пальцев (обновлённая кисть: чуть ближе к центру кулака).
        static readonly Vector3 ToolFistPoint = new Vector3(-0.010f, GripLoopY, 0f); // Точка хвата инструмента (PistolGrip) в осях RightHandSocket — рукоять ровно в кулаке, не вынесена на ладонь.
        static readonly Vector3 MinidrillGripLocal = new Vector3(0f, -0.020f, 0.020f); // Рукоять мини-буровой/мультитула в осях модели.
        static readonly Vector3 PickaxeGripLocal = new Vector3(0f, 0.02f, -0.06f); // Обмотка рукояти кирки в осях модели.
        const float PalmPlaneX = -0.060f; // v1.47: плоскость ладони/пальцев по нормали -X (после правки костей кисти).
        const float PalmPlaneGap = 0.004f; // Зазор от плоскости ладони до ближайшей грани предмета, м.
        static bool IsPrefabTool(string itemId, string key)
        {
            return itemId == "scanner" || itemId == "multitool" || key == "laser_cutter" || key == "reinforced_cutter";
        }

        // v1.19: жёсткая защита от пересечения с ладонью/перчаткой. Строит облако вершин ладони в осях RightHandSocket
        // (rest-поза: кость HandR + RightPalmGripLocal; вершины ArmR_Hand уже в осях части, HandR.localPosition — запястье).
        void EnsureHandCloud()
        {
            if (_handCloudBuilt) return; _handCloudBuilt = true; // Считаем один раз на визуализатор.
            System.Collections.Generic.List<Vector3> pts = new System.Collections.Generic.List<Vector3>();
            if (_body != null && _body.RightElbow != null && _body.RightHandBone != null)
            {
                Transform part = _body.RightElbow.Find("ArmR_Hand"); // Часть-перчатка (SMR с костями пальцев).
                if (part == null) { SkinnedMeshRenderer[] all = _body.RightElbow.GetComponentsInChildren<SkinnedMeshRenderer>(true); for (int i = 0; i < all.Length; i++) if (all[i] != null && all[i].name == "ArmR_Hand") { part = all[i].transform; break; } }
                SkinnedMeshRenderer smr = part != null ? part.GetComponent<SkinnedMeshRenderer>() : null;
                if (smr != null && smr.sharedMesh != null && smr.bones != null && _body.RightHandBone.parent == part)
                {
                    Mesh mesh = smr.sharedMesh; Vector3[] verts = mesh.vertices; BoneWeight[] bw = mesh.boneWeights; int handIdx = -1;
                    for (int i = 0; i < smr.bones.Length; i++) if (smr.bones[i] != null && smr.bones[i].name == "HandR") { handIdx = i; break; }
                    if (handIdx >= 0 && verts != null && bw != null && bw.Length == verts.Length)
                    {
                        Vector3 off = _body.RightHandBone.localPosition + PlayerBody.RightPalmGripLocal; // Вершина ArmR_Hand → оси сокета (HandR.local + G).
                        for (int vi = 0; vi < verts.Length; vi++)
                        {
                            BoneWeight w = bw[vi]; float pw = 0f;
                            if (w.boneIndex0 == handIdx) pw += w.weight0; if (w.boneIndex1 == handIdx) pw += w.weight1; if (w.boneIndex2 == handIdx) pw += w.weight2; if (w.boneIndex3 == handIdx) pw += w.weight3;
                            if (pw >= 0.55f) pts.Add(verts[vi] - off); // Вершины ладони (не пальцев) — поверхность, на которую опирается предмет.
                        }
                    }
                }
            }
            if (pts.Count < 16) // Запасной калиброванный контакт ладони (по обмеру перчатки), если SMR ещё не готов.
            {
                for (int yi = -4; yi <= 4; yi++) for (int zi = -5; zi <= 5; zi++) pts.Add(new Vector3(-0.032f - 0.003f * Mathf.Abs(yi), yi * 0.012f, zi * 0.016f));
            }
            _palmCloud = pts.ToArray();
        }

        // v1.19: AABB каждого Renderer'а модели в локальных осях RightHandSocket. Используем Mesh.bounds (sharedMesh) и
        // актуальную матрицу Transform (Renderer.bounds может быть не пересчитан в том же кадре после смены localRotation/Scale):
        // 8 углов локального Mesh.bounds → мир → оси сокета.
        static Matrix4x4 MatrixRelativeToRoot(Transform t, Transform root)
        {
            Matrix4x4 m = Matrix4x4.identity; Transform cur = t; int guard = 0;
            while (cur != null && cur != root && guard++ < 64) { m = Matrix4x4.TRS(cur.localPosition, cur.localRotation, cur.localScale) * m; cur = cur.parent; } // Локальные TRS без кэша world-матриц.
            if (cur != root) return root.worldToLocalMatrix * t.localToWorldMatrix; // Запас, если иерархия нестандартная.
            return Matrix4x4.TRS(root.localPosition, root.localRotation, root.localScale) * m; // Корень модели в осях сокета.
        }

        static void RendererBoundsInSocket(GameObject model, Transform socket, System.Collections.Generic.List<Bounds> result)
        {
            result.Clear(); if (model == null) return; Transform root = model.transform;
            Renderer[] rs = model.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i]; if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Mesh mesh = null; MeshFilter mf = r.GetComponent<MeshFilter>(); if (mf != null) mesh = mf.sharedMesh; if (mesh == null && r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                if (mesh == null || mesh.vertexCount == 0 || mesh.bounds.size.sqrMagnitude < 1e-14f) continue;
                Bounds mb = mesh.bounds; Vector3 mn = mb.min, mx = mb.max; Matrix4x4 lm = MatrixRelativeToRoot(r.transform, root); Bounds lb = new Bounds(); bool first = true;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 lc = new Vector3((c & 1) == 0 ? mn.x : mx.x, (c & 2) == 0 ? mn.y : mx.y, (c & 4) == 0 ? mn.z : mx.z);
                    Vector3 lp = lm.MultiplyPoint3x4(lc);
                    if (first) { lb = new Bounds(lp, Vector3.zero); first = false; } else lb.Encapsulate(lp);
                }
                result.Add(lb);
            }
        }

        static Bounds CombineBounds(System.Collections.Generic.List<Bounds> list)
        {
            if (list == null || list.Count == 0) return new Bounds(Vector3.zero, Vector3.zero);
            Bounds b = list[0]; for (int i = 1; i < list.Count; i++) b.Encapsulate(list[i]); return b;
        }

        // v1.19: авто-ориентация для PalmHold/FlatHold по локальным габаритам: тонкая ось → нормаль ладони (X),
        // длинная ось → вдоль пальцев (−Y), средняя → поперёк ладони (Z). Гарантирует, что предмет лежит плашмя, а не ребром.
        static Quaternion AutoLayRotation(Bounds localBounds)
        {
            Vector3 e = localBounds.size; int thin = 0, longAxis = 0;
            for (int i = 1; i < 3; i++) { if (e[i] < e[thin]) thin = i; if (e[i] > e[longAxis]) longAxis = i; }
            if (longAxis == thin) longAxis = (thin + 1) % 3; int mid = 3 - thin - longAxis;
            Vector3[] d = new Vector3[3]; d[thin] = Vector3.right; d[longAxis] = Vector3.back; d[mid] = Vector3.forward; // Тонкая → +X (тыл/ладонь), длинная → −Y (пальцы вперёд).
            Matrix4x4 m = Matrix4x4.identity; m.SetColumn(0, d[0]); m.SetColumn(1, d[1]); m.SetColumn(2, d[2]);
            if (m.determinant < 0f) d[mid] = -d[mid]; // Только собственный поворот (det = +1).
            return Quaternion.LookRotation(d[2], d[1]); // Столбцы матрицы поворота: X→d[0], Y→d[1], Z→d[2].
        }

        // v1.19/v1.47: посадка предмета в сокете по HoldPoseType. Все 4 типа хвата имеют явные локальные смещения/повороты,
        // откалиброванные под обновлённые кости кисти и пальцев (без устаревшего облака ладони):
        //  • PistolGrip — рукоять инструмента ровно в кулаке (центр хвата ToolFistPoint);
        //  • PalmHold — предмет лежит сверху на ладони (ближайшая грань на PalmPlaneX - зазор), не проваливаясь сквозь пальцы;
        //  • CylinderGrip — цилиндр в обхвате пальцев, касается плоскости ладони;
        //  • FlatHold — плоский предмет на ладони/поддерживающих пальцах (ниже центра ладони, как на подносе).
        void ComputeHoldPose(string itemId, string key, HoldPoseType type, float sc, out Vector3 pos, out Quaternion rot)
        {
            Transform socket = ThirdPersonSocket; System.Collections.Generic.List<Bounds> rb = new System.Collections.Generic.List<Bounds>(); Bounds b;
            if (IsPrefabTool(itemId, key)) // Резак/сканер/мультитул (PistolGrip): рукоять Grip ровно в кулаке, ствол вперёд.
            {
                rot = ToolGripRotation; pos = ToolFistPoint - rot * (ToolGripLocal * sc); // Точка хвата = ToolFistPoint в осях сокета.
                _socketModelRef.transform.localPosition = pos; _socketModelRef.transform.localRotation = rot; _socketModelRef.transform.localScale = Vector3.one * sc;
                return; // Авто-сдвиг к ладони для инструментов не применяется (рукоять должна быть внутри кулака).
            }
            if (key == "minidrill") // Мини-буровая/мультитул (PistolGrip): рукоять в кулаке, бур вперёд.
            {
                rot = ToolGripRotation; pos = ToolFistPoint - rot * (MinidrillGripLocal * sc);
                _socketModelRef.transform.localPosition = pos; _socketModelRef.transform.localRotation = rot; _socketModelRef.transform.localScale = Vector3.one * sc;
                return;
            }
            if (key == "pickaxe") // Кирка (PistolGrip): обмотка рукояти в кулаке, головка вперёд.
            {
                rot = ToolGripRotation; pos = ToolFistPoint - rot * (PickaxeGripLocal * sc);
                _socketModelRef.transform.localPosition = pos; _socketModelRef.transform.localRotation = rot; _socketModelRef.transform.localScale = Vector3.one * sc;
                return;
            }
            if (type == HoldPoseType.PalmHold || type == HoldPoseType.FlatHold)
            {
                // Авто-ориентация по локальным габаритам: тонкая грань — к ладони (X), длинная — вдоль пальцев.
                _socketModelRef.transform.localPosition = Vector3.zero; _socketModelRef.transform.localRotation = Quaternion.identity; _socketModelRef.transform.localScale = Vector3.one * sc;
                RendererBoundsInSocket(_socketModelRef, socket, rb); b = CombineBounds(rb);
                rot = AutoLayRotation(b); _socketModelRef.transform.localRotation = rot;
                RendererBoundsInSocket(_socketModelRef, socket, rb); b = CombineBounds(rb);
                float cy = type == HoldPoseType.PalmHold ? -0.020f : -0.040f; // Центр предмета над ладонью / чуть ниже на поддерживающих пальцах.
                pos = new Vector3(0f, cy - b.center.y, -b.center.z); // Центрируем по Y/Z.
                pos.x = (PalmPlaneX - PalmPlaneGap) - b.max.x; // Ближайшая к ладони грань (max.x) ложится на плоскость ладони с зазором 4 мм.
            }
            else // CylinderGrip (энергоячейки/фильтры/баллоны): ось цилиндра вдоль Z кисти, корпус в обхвате подушечек пальцев.
            {
                rot = ToolGripRotation; _socketModelRef.transform.localRotation = rot; _socketModelRef.transform.localPosition = Vector3.zero;
                RendererBoundsInSocket(_socketModelRef, socket, rb); b = CombineBounds(rb);
                pos = new Vector3(0f, -0.020f - b.center.y, -b.center.z); // Центр по Y — чуть выше центра ладони, по Z — ровно по центру.
                pos.x = (PalmPlaneX - PalmPlaneGap) - b.max.x; // Касается плоскости ладони с зазором, не проваливаясь в кисть.
            }
            _socketModelRef.transform.localPosition = pos; _socketModelRef.transform.localRotation = rot; _socketModelRef.transform.localScale = Vector3.one * sc;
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

        // v1.17.2: v0.80-доворот инструмента в мировых осях УДАЛЁН: он перезаписывал position/rotation помимо кисти и отрывал предмет от ладони.
        // Теперь предмет жёстко закреплён в HandSocket (ребёнок HandR) и повторяет каждое движение кисти; здесь только обновляется AimPointWorld и луч добычи.
        void UpdateToolAim(float dt)
        {
            if (_socketModelRef == null) return;
            if (!IsLocalPlayer || !IsAimableTool) return;
            if (Phase != EquipPhase.Idle || IsEquipAnimating) return;
            Vector3 target;
            if (TryGetAimPoint(out target) && _player != null && _player.MiningHeld) _player.RefreshMiningBeamAfterAim(); // Луч пересчитывается из актуального (повёрнутого вместе с кистью) дула.
        }

        void DestroySocketModel()
        {
            if (_socketModelRef != null) { _socketModelRef.SetActive(false); Destroy(_socketModelRef); _socketModelRef = null; } // Скрываем и удаляем.
            _miningVibe = false; MiningVibrationActive = false; MiningVibrationOffset = Vector3.zero; MiningVibrationEuler = Vector3.zero; _miningVibeBlend = 0f; // v0.56: сброс микровибрации.
            _hasAimTarget = false; AimPointWorld = Vector3.zero; _hasBasePose = false; BaseLocalPosition = Vector3.zero; BaseLocalRotation = Quaternion.identity; _hasAimWorldRotation = false; _aimWorldRotation = Quaternion.identity; MuzzlePointTransform = null; _gripLocal = Vector3.zero; // v0.80/0.81/0.92: сброс прицеливания/позы/точки дула/рукоятки.
            // v1.17: сбрасываем дыхание кисти/перехват и возвращаем сокет и кость кисти в исходную позу.
            _regripTimer = Random.Range(RegripMinSeconds, RegripMaxSeconds); _regripT = -1f; _regripOpen = 0f; _regripSqueeze = 0f; _regripLiftEase = 0f; _regripCancelLeft = 0f; RegripOpen01 = 0f;
            _microBlend = 0f; MicroSwayOffset = Vector3.zero; MicroSwayEuler = Vector3.zero;
            if (ThirdPersonSocket != null) { ThirdPersonSocket.localPosition = Vector3.zero; ThirdPersonSocket.localRotation = Quaternion.identity; } // Сокет в исходной точке кисти.
            // Кость кисти HandR управляется Animator (базовый слой — identity, слой RightArmEquip — стойка удержания); здесь её не перезаписываем.
        }

        // v0.56: мягкая высокочастотная микровибрация (Mathf.PerlinNoise — без Random.insideUnitSphere и резких рывков).
        // Плавно входит/выходит (_miningVibeBlend), смещение ≤ 0.0035 м, доворот ≤ 0.85°.
        void UpdateMiningVibration(float dt, bool active)
        {
            _miningVibeBlend = Mathf.MoveTowards(_miningVibeBlend, active ? 1f : 0f, dt * 14f); // Плавный вход/выход за ~0.07 с.
            if (_miningVibeBlend <= 0.0001f) // Вибрация выключена.
            {
                _miningVibeBlend = 0f; MiningVibrationOffset = Vector3.zero; MiningVibrationEuler = Vector3.zero; // Строго ноль.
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
            // v1.17.2: сокет/предмет жёстко закреплены в кости кисти HandR — позиция сокета не перезаписывается; вибрация идёт через MiningVibrationEuler (плечо/локоть/кисть).
        }

        // Запускает анимацию удара/работы (резак/сканер/кирка/буровая) и увеличивает сетевой счётчик.
        // v0.56: для лазерных резаков импульс плавный и не перезапускается с нуля каждый тик (0.16 с) — без хаотичных рывков.
        public void PlayUseAnimation()
        {
            CancelRegrip(); // v1.17: ЛКМ/ПКМ/использование мгновенно прерывает перехват (CrossFade 0.05 с) — выстрел без задержки.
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
            if (_socketModelRef == null || _vehicleWheelHidden) return; // Нет предмета / за рулём руки заняты рулём (v1.22).
            float dt = Time.deltaTime;
            if (_body != null && _body.AnimatorReady && _body.RightArm != null && Phase == EquipPhase.Idle && !IsEquipAnimating)
            {
                // v1.17: к покачиванию/инерции/удару добавляем дыхательное микродвижение кисти и лёгкий доворот при перехвате.
                float regripPitch = -RegripWristPitchDeg * _regripLiftEase; // Лёгкий подъём кисти в фазе «подброса» рукояти.
                float regripRoll = RegripWristRollDeg * _regripOpen; // Крен кисти при разжимании/перехвате.
                float p = _armPitch + MicroSwayEuler.x + regripPitch, y = _armYaw + MicroSwayEuler.y, r = _armRoll + MicroSwayEuler.z + regripRoll;
                Quaternion offset = Quaternion.Euler(p, y, r); // Покачивание/инерция/удар/дыхание/перехват в градусах.
                _body.RightArm.localRotation = _body.RightArm.localRotation * offset; // Плечо ArmR → вся рука + кисть + предмет в RightHandSocket.
                if (_body.RightElbow != null) _body.RightElbow.localRotation = _body.RightElbow.localRotation * Quaternion.Euler(p * 0.25f, 0f, r * 0.2f); // Лёгкий доворот локтя.
                // v1.17.2: ДОБАВОЧНЫЙ микродоворот к кости кисти HandR (Animator уже выставил её позу из клипа): кисть, пальцы и предмет в HandSocket поворачиваются синхронно.
                if (_body.RightHandBone != null) _body.RightHandBone.localRotation = _body.RightHandBone.localRotation * Quaternion.Euler(MicroSwayEuler.x * 0.6f + regripPitch, MicroSwayEuler.y * 0.6f, MicroSwayEuler.z * 0.6f + regripRoll * 0.6f);
            }
            UpdateToolAim(dt); // v1.17.2: только обновляет точку прицела/луч добычи; трансформ предмета не перезаписывается — он жёстко в кости кисти.
            ApplyHeldFingers(); // v1.17: пальцы правой кисти — плотный хват + дыхание + перехват (поверх слоя RightArmEquip).
        }

        // v1.17: применяет к 15 фалангам правой кисти хват инструмента с учётом дыхания и перехвата.
        // Работает только в спокойном удержании (Phase == Idle): во время доставания пальцами управляют клипы Animator.
        void ApplyHeldFingers()
        {
            if (_body == null || !_body.FingerRigReady) return;
            if (_socketModelRef == null || _vehicleWheelHidden || _equipRoutine != null || IsEquipAnimating || Phase != EquipPhase.Idle) return;
            _body.SetFingerFlex(1, _heldFlex); // 1 — правая кисть.
        }

        // v1.17: постоянное деликатное дыхание кисти/пальцев и периодический перехват предмета раз в 28–32 с.
        // Вызывается каждый кадр из UpdateLocalVisual/UpdateRemoteVisual; при использовании/смене слота перехват сбрасывается за 0.05 с.
        void UpdateMicroMotion(float dt, bool laserKey)
        {
            bool holding = _socketModelRef != null && _equipRoutine == null && Phase == EquipPhase.Idle && !IsEquipAnimating && !_stowed;
            bool regripAllowed = IsRegripType(_holdPoseType); // v1.19: перехват только PistolGrip/CylinderGrip; PalmHold/FlatHold — только дыхание и покачивание.
            if (!regripAllowed && (_regripT >= 0f || _regripOpen > 0.0001f)) CancelRegrip(); // Сброс перехвата при смене типа хвата.
            bool freshNet = laserKey && _lastUseNetTime > 0f && (Time.time - _lastUseNetTime) < 0.28f; // Свежий сетевой тик использования (у напарника).
            bool busy = _useTimer > 0f || _miningVibe || freshNet; // Атака/сканирование/добыча — перехват не идёт и не запускается.
            _breathPhase += dt * (2f * Mathf.PI / MicroBreathPeriod); if (_breathPhase > 6283f) _breathPhase -= 6283f; // Фаза дыхания.
            _microBlend = Mathf.MoveTowards(_microBlend, holding && !busy ? 1f : 0f, dt * 2.5f); // Дыхание только в спокойном удержании без использования.
            if (_regripCancelLeft > 0f) // Быстрый сброс (CrossFade 0.05 с): разжатие линейно уходит в 0, подброс — в 0.
            {
                _regripCancelLeft = Mathf.Max(0f, _regripCancelLeft - dt);
                float k = RegripCancelSeconds > 0f ? _regripCancelLeft / RegripCancelSeconds : 0f;
                _regripOpen = _regripCancelFrom * k; _regripSqueeze = 0f; _regripLiftEase = Mathf.MoveTowards(_regripLiftEase, 0f, dt / Mathf.Max(0.001f, RegripCancelSeconds));
                if (_regripCancelLeft <= 0f) { _regripOpen = 0f; _regripLiftEase = 0f; }
            }
            else if (_regripT >= 0f) // Активная анимация перехвата (1.35 с).
            {
                if (!holding || busy) CancelRegrip(); // Использование/смена слота/атака — мгновенный сброс.
                else
                {
                    _regripT += dt; float u = _regripT / RegripDuration;
                    if (u >= 1f) { _regripT = -1f; _regripOpen = 0f; _regripSqueeze = 0f; _regripLiftEase = 0f; RegripCount++; ResetRegripTimer(); } // Перехват завершён — новый отсчёт 28–32 с.
                    else
                    {
                        // 0..0.20 — пальцы разжимаются; 0.20..0.42 — короткая пауза с «подбросом»; 0.42..0.72 — снова обжимают рукоять; 0.70..1.0 — лёгкий финальный дожим.
                        _regripOpen = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u / 0.20f)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.42f) / 0.30f)));
                        _regripSqueeze = Mathf.Sin(Mathf.Clamp01((u - 0.70f) / 0.30f) * Mathf.PI);
                        _regripLiftEase = Mathf.Sin(Mathf.PI * Mathf.Clamp01(u / 0.62f)); // Плавный подброс рукояти и возврат в ладонь.
                    }
                }
            }
            else if (holding && !busy && regripAllowed) // Спокойное ношение: тикает таймер до перехвата (только инструменты/цилиндры).
            {
                _regripTimer -= dt;
                if (_regripTimer <= 0f) { _regripT = 0f; _regripOpen = 0f; _regripSqueeze = 0f; _regripLiftEase = 0f; }
            }
            RegripOpen01 = Mathf.Clamp01(_regripOpen);
            // Дыхательное микросмещение/микродоворот кисти (буквально пара миллиметров и долей градуса).
            float b = _breathPhase;
            Vector3 swayPos = new Vector3(Mathf.Sin(b) * 0.0015f, Mathf.Sin(b * 2f + 0.6f) * 0.0005f, Mathf.Cos(b * 0.5f) * 0.0009f) * _microBlend;
            Vector3 swayEul = new Vector3(Mathf.Sin(b + 0.4f) * 0.30f, Mathf.Sin(b * 0.5f) * 0.12f, Mathf.Sin(b) * 0.22f) * _microBlend;
            MicroSwayOffset = swayPos; MicroSwayEuler = swayEul;
            // v1.17.2: сокет и предмет НЕ сдвигаются/не доворачиваются отдельно от кисти — дыхание и «подброс» при перехвате
            // выполняются поворотом плеча/локтя/кости кисти HandR в LateUpdate, поэтому предмет жёстко следует за ладонью.
            // Пальцы правой кисти: базовый хват инструмента (указательный на крючке) − разжатие при перехвате + дожим + дыхание.
            if (holding)
            {
                float breath = _microBlend * MicroFingerBreathDeg; float[] baseFlex = FingerBaseFor(_holdPoseType); // v1.19: базовый пресет под тип хвата.
                for (int i = 0; i < 15; i++)
                {
                    int f = i / 3;
                    float wave = Mathf.Sin(_breathPhase - 0.3f + f * 0.14f) * breath; // Лёгкая волна дыхания по пальцам (для всех 4 типов хвата).
                    float idx = f == 1 ? Mathf.Sin(_breathPhase * 2f + 0.9f) * breath * 0.45f : 0f; // Указательный на крючке «дышит» чуть иначе.
                    float open = regripAllowed ? RegripOpenRight[i] * RegripOpen01 : 0f; float squeeze = regripAllowed ? RegripSqueezeRight[i] * _regripSqueeze : 0f;
                    _heldFlex[i] = baseFlex[i] - open + squeeze + wave + idx; // v1.19: отрицательные углы FlatHold (выпрямленные пальцы) сохраняются.
                }
            }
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
            UpdateMicroMotion(dt, laserKey); // v1.17: дыхание кисти/пальцев и периодический перехват (28–32 с), сброс при использовании.
            // v0.40: покачивание при ходьбе/беге + инерция камеры + удар → к плечу ArmR; модель в кисти остаётся с нулевым локальным смещением.
            // v0.56: + микровибрация резака (≤ 0.85°) и микросмещение сокета (≤ 3.5 мм) — прицел/камера не трясутся.
            float bobPitch = Mathf.Sin(_bobPhase) * 1.8f * _moveBlend; // Вертикальный мах плеча (градусы).
            float bobRoll = Mathf.Abs(Mathf.Cos(_bobPhase)) * 1.2f * _moveBlend; // Лёгкий крен при шаге.
            _armPitch = bobPitch + SwayEuler.x + _usePitch + MiningVibrationEuler.x; // Итог по X.
            _armYaw = SwayEuler.y + _useYaw + MiningVibrationEuler.y; // Итог по Y.
            _armRoll = bobRoll + SwayEuler.z + _useRoll + MiningVibrationEuler.z; // Итог по Z.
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
            UpdateMicroMotion(dt, laserKey); // v1.17: у напарника — то же дыхание кисти/пальцев и перехват раз в 28–32 с.
            _armPitch = _usePitch + MiningVibrationEuler.x; _armYaw = _useYaw + MiningVibrationEuler.y; _armRoll = _useRoll + MiningVibrationEuler.z; // У удалённого нет камерного боба/sway — только удар и микровибрация.
        }
    }
}
