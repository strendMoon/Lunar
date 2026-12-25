using UnityEngine; // Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Пять слотов экипировки персонажа (напротив превью в окне рюкзака).</summary>
    public enum EquipmentSlot
    {
        Head = 0, // Голова: шлем/головной убор.
        Jacket = 1, // Куртка: скафандр/броня.
        Pants = 2, // Штаны.
        Shoes = 3, // Обувь.
        Backpack = 4 // Рюкзак с баллоном кислорода.
    }

    /// <summary>Правила экипировки: какие предметы в какой слот надеваются, названия слотов и стартовый комплект.</summary>
    public static class EquipmentRules
    {
        public const int SlotCount = 5; // Всего слотов экипировки.

        // Стартовые предметы экипировки: id, название, слот.
        public static readonly string[] StarterIds = { "helmet", "jacket", "pants", "shoes", "o2_pack" }; // Стартовый комплект (надевается при старте).
        public static readonly string[] StarterNames = { "Шлем скафандра", "Куртка скафандра", "Штаны скафандра", "Ботинки скафандра", "Рюкзак с баллоном кислорода" }; // Названия стартовых предметов.

        // Возвращает слот экипировки для предмета по id или -1, если предмет не надевается.
        public static int SlotForItem(string id)
        {
            switch (id) // По техническому id.
            {
                case "helmet": return (int)EquipmentSlot.Head; // Шлем.
                case "jacket": return (int)EquipmentSlot.Jacket; // Куртка/скафандр.
                case "pants": return (int)EquipmentSlot.Pants; // Штаны.
                case "shoes": return (int)EquipmentSlot.Shoes; // Обувь.
                case "o2_pack": case "oxygen_tank": return (int)EquipmentSlot.Backpack; // Рюкзак с баллоном (базовый или улучшенный).
                default: return -1; // Не экипируется.
            }
        }

        // Подходит ли предмет для указанного слота.
        public static bool Accepts(int slot, string id)
        {
            return slot >= 0 && slot < SlotCount && SlotForItem(id) == slot; // Слот совпадает с типом предмета.
        }

        // Технический id предмета, который ожидается в слоте (для подсказок).
        public static string ExpectedId(int slot)
        {
            switch (slot) // По слоту.
            {
                case 0: return "helmet"; // Голова.
                case 1: return "jacket"; // Куртка.
                case 2: return "pants"; // Штаны.
                case 3: return "shoes"; // Обувь.
                case 4: return "o2_pack"; // Рюкзак с баллоном.
                default: return ""; // Нет.
            }
        }

        // Подпись слота для окна инвентаря.
        public static string SlotLabel(int slot)
        {
            switch (slot) // По слоту.
            {
                case 0: return "1 · ГОЛОВА"; // Голова.
                case 1: return "2 · КУРТКА"; // Куртка.
                case 2: return "3 · ШТАНЫ"; // Штаны.
                case 3: return "4 · ОБУВЬ"; // Обувь.
                case 4: return "5 · РЮКЗАК + O₂"; // Рюкзак с баллоном.
                default: return "СЛОТ"; // Запас.
            }
        }

        // Название слота без номера (для подсказок).
        public static string SlotName(int slot)
        {
            switch (slot) // По слоту.
            {
                case 0: return "шлем"; // Голова.
                case 1: return "куртка"; // Куртка.
                case 2: return "штаны"; // Штаны.
                case 3: return "обувь"; // Обувь.
                case 4: return "рюкзак с баллоном"; // Рюкзак.
                default: return "слот"; // Запас.
            }
        }

        // Является ли предмет рюкзаком с баллоном кислорода (базовым или улучшенным).
        public static bool IsBackpack(string id)
        {
            return id == "o2_pack" || id == "oxygen_tank"; // Оба варианта дают кислород.
        }
    }
}
