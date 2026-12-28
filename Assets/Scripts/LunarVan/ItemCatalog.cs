using System.Collections.Generic; // Dictionary для каталога предметов.
using UnityEngine; // Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>v1.19: 4 типа хвата предмета в правой кисти (RightHandSocket → слой UpperBodyEquip).</summary>
    public enum HoldPoseType
    {
        PistolGrip = 0, // Инструменты (резак/мультитул/сканер): обхват рукояти, указательный палец на курке.
        PalmHold = 1, // Кристаллы/лёд/электроника/полимеры/кассеты: лежит сверху на открытой ладони «чашей».
        CylinderGrip = 2, // Энергоячейки/фильтры/баллоны: ладонь внутрь, пальцы обхватывают корпус снаружи.
        FlatHold = 3 // Доски/металлолом/плоские материалы: большой палец сверху, 4 пальца поддерживают снизу.
    }

    /// <summary>Единое описание предмета: канонический id, название, лимит стака, признак ресурса и тип хвата (v1.19).</summary>
    public struct ItemDef
    {
        public string Id; // Строгий канонический itemId (нижний регистр).
        public string DisplayName; // Единое отображаемое название.
        public int MaxStack; // Лимит стака: 50 для ресурсов/расходников, 1 для инструментов/экипировки.
        public bool IsResource; // Ресурс/материал (для цвета ячейки и логики).
        public HoldPoseType HoldPose; // v1.19: тип хвата/позы удержания в правой кисти (синхронизируется по сети).
    }

    /// <summary>
    /// v0.83: единый каталог itemId → (название, maxStack, isResource). Все экземпляры одного ресурса/расходника
    /// (кристалл, доска, металлолом, лёд, электроника, полимеры, фильтр и т.д.) получают строго одинаковый id и
    /// лимит стака 50; инструменты и экипировка — 1. Убирает «уникальные» не-стакающиеся стаки (maxStack = 1).
    /// </summary>
    public static class ItemCatalog
    {
        public const int ResourceMaxStack = 50; // Единый лимит стака ресурсов и расходников (v0.83).
        public const int EquipmentMaxStack = 1; // Инструменты и экипировка не стакаются.

        static readonly Dictionary<string, ItemDef> Defs = Build(); // Таблица определений.

        static Dictionary<string, ItemDef> Build()
        {
            Dictionary<string, ItemDef> d = new Dictionary<string, ItemDef>(); // Результат.
            void Stack(string id, string name, bool resource) // Стакающийся предмет (лимит 50).
            {
                d[id] = new ItemDef { Id = id, DisplayName = name, MaxStack = ResourceMaxStack, IsResource = resource, HoldPose = HoldPoseFor(id) };
            }
            void Unique(string id, string name) // Инструмент/экипировка (лимит 1).
            {
                d[id] = new ItemDef { Id = id, DisplayName = name, MaxStack = EquipmentMaxStack, IsResource = false, HoldPose = HoldPoseFor(id) };
            }
            // --- Ресурсы и материалы (maxStack = 50) ---
            Stack("metal_scrap", "Металлолом", true); Stack("ice", "Лёд", true); Stack("planks", "Доска", true);
            Stack("electronics", "Электроника", true); Stack("crystal", "Кристалл", true); Stack("polymer", "Полимеры", true);
            Stack("alloy", "Очищенный сплав", true); Stack("energy_cell", "Энергоячейка", true); Stack("sealant", "Герметик", true);
            Stack("wiring", "Проводка", true); Stack("crystal_dust", "Кристальная пыль", true);
            // --- Расходники и переносные устройства, которые должны стакаться (maxStack = 50) ---
            Stack("rad_filter", "Фильтр от радиации", false); Stack("repair_kit", "Ремкомплект для броневика", false);
            Stack("power_battery", "Усиленный аккумулятор", false); Stack("beacon", "Сигнальный маячок", false);
            Stack("cassette", "Кассета данных", false); Stack("tape", "Кассета данных", false);
            // --- Инструменты (не стакаются, 1 шт.) ---
            Unique("scanner", "Сканер"); Unique("multitool", "Мультитул"); Unique("laser_cutter", "Ручной лазерный резак");
            Unique("reinforced_cutter", "Усиленный лазерный резак"); Unique("pickaxe", "Кирка-перфоратор"); Unique("minidrill", "Переносная мини-буровая установка");
            // --- Экипировка (не стакается, 1 шт.) ---
            Unique("helmet", "Шлем скафандра"); Unique("jacket", "Куртка скафандра"); Unique("pants", "Штаны скафандра");
            Unique("shoes", "Ботинки скафандра"); Unique("o2_pack", "Рюкзак с баллоном кислорода"); Unique("oxygen_tank", "Улучшенный баллон кислорода");
            return d;
        }

        // v1.19: тип хвата по категории предмета. PistolGrip — инструменты; PalmHold — кристаллы/лёд/электроника/
        // полимеры/кассеты; CylinderGrip — энергоячейки/фильтры/баллоны; FlatHold — доски/металлолом/плоские материалы.
        public static HoldPoseType HoldPoseFor(string id)
        {
            string k = NormalizeId(id);
            switch (k)
            {
                case "scanner": case "multitool": case "laser_cutter": case "reinforced_cutter": case "pickaxe": case "minidrill":
                    return HoldPoseType.PistolGrip;
                case "energy_cell": case "power_battery": case "rad_filter": case "air_filter": case "oxygen_tank": case "o2_pack": case "sealant":
                    return HoldPoseType.CylinderGrip;
                case "planks": case "metal_scrap": case "alloy": case "repair_kit": case "helmet": case "jacket": case "pants": case "shoes":
                    return HoldPoseType.FlatHold;
                case "crystal": case "ice": case "electronics": case "polymer": case "cassette": case "tape": case "beacon": case "wiring": case "crystal_dust":
                default:
                    return HoldPoseType.PalmHold;
            }
        }

        // Канонический itemId: обрезка пробелов, нижний регистр, старые псевдонимы → единый id.
        public static string NormalizeId(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return "";
            string k = id.Trim().ToLowerInvariant();
            switch (k)
            {
                case "board": return "planks"; // Старое имя досок.
                case "filter": case "air_filter": return "rad_filter"; // Старое имя фильтра.
                case "o2pack": return "o2_pack";
                default: return k;
            }
        }

        // Определение предмета по id: известные — из каталога, неизвестные — стакающийся ресурс с лимитом 50 (никогда не maxStack=1 случайно).
        public static ItemDef Get(string id, string fallbackName = null, int fallbackMaxStack = 0, bool? fallbackResource = null)
        {
            string k = NormalizeId(id);
            if (Defs.TryGetValue(k, out ItemDef def)) return def;
            string name = !string.IsNullOrEmpty(fallbackName) ? fallbackName : k;
            return new ItemDef { Id = k, DisplayName = name, MaxStack = ResourceMaxStack, IsResource = fallbackResource ?? true, HoldPose = HoldPoseFor(k) };
        }

        public static int MaxStack(string id) => Get(id).MaxStack; // Лимит стака по каноническому id.
        public static bool IsStackable(string id) => Get(id).MaxStack > 1; // Стакается ли предмет.

        // Приводит стак к каноническому itemId/названию/лимиту/признаку ресурса из каталога (v0.83).
        public static void Apply(ItemStack s, string fallbackName = null, int fallbackMaxStack = 0, bool? fallbackResource = null)
        {
            if (s == null) return;
            string name = !string.IsNullOrEmpty(s.DisplayName) ? s.DisplayName : fallbackName;
            ItemDef def = Get(s.Id, name, fallbackMaxStack > 0 ? fallbackMaxStack : s.MaxStack, fallbackResource ?? s.IsResource);
            s.Id = def.Id;
            s.DisplayName = !string.IsNullOrEmpty(def.DisplayName) ? def.DisplayName : s.Id;
            s.MaxStack = def.MaxStack;
            s.IsResource = def.IsResource;
            s.HoldPose = def.HoldPose; // v1.19: тип хвата всегда из каталога (синхронизируется по сети).
        }

        // Совместимы ли два стака для объединения (один и тот же стакающийся itemId).
        public static bool CanMerge(ItemStack a, ItemStack b)
        {
            if (a == null || b == null) return false;
            Apply(a); Apply(b);
            return a.MaxStack > 1 && b.MaxStack > 1 && a.Id == b.Id;
        }

        // Переливает до maxStack из source в target. Возвращает, сколько перелито; source.Count уменьшается.
        public static int MergeStacks(ItemStack source, ItemStack target)
        {
            if (!CanMerge(source, target)) return 0;
            int can = Mathf.Min(target.MaxStack - target.Count, source.Count);
            if (can <= 0) return 0;
            target.Count += can; source.Count -= can;
            return can;
        }
    }
}
