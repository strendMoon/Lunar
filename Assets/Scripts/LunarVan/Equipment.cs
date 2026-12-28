using UnityEngine; // Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>v1.38: два рабочих слота экипировки (шлем и рюкзак с баллоном O₂); слоты одежды удалены вместе с кастомизацией тела.</summary>
    public enum EquipmentSlot
    {
        Head = 0, // Голова: несъёмный шлем скафандра (+ фильтр радиации).
        Backpack = 1, // Рюкзак с баллоном кислорода (базовый или улучшенный).
        // Устаревшие имена слотов одежды: оставлены только для совместимости старых тестов/сохранений, в логике и UI не используются.
        Jacket = 1,
        Pants = 1,
        Shoes = 1
    }

    /// <summary>Правила экипировки: какие предметы в какой слот надеваются, названия слотов и стартовый комплект.</summary>
    public static class EquipmentRules
    {
        public const int SlotCount = 2; // Всего рабочих слотов экипировки (шлем, рюкзак).

        // Стартовые предметы экипировки: id, название, слот. Скафандр/ботинки — постоянные части модели (не предметы рюкзака).
        public static readonly string[] StarterIds = { "helmet", "o2_pack" }; // Стартовый комплект (надевается при старте).
        public static readonly string[] StarterNames = { "Шлем скафандра", "Рюкзак с баллоном кислорода" }; // Названия стартовых предметов.

        // Устаревшие предметы одежды, удалённые из инвентаря вместе с кастомизацией тела.
        public static bool IsLegacyClothing(string id)
        {
            return id == "jacket" || id == "pants" || id == "shoes";
        }

        // Возвращает слот экипировки для предмета по id или -1, если предмет не надевается.
        public static int SlotForItem(string id)
        {
            switch (id) // По техническому id.
            {
                case "helmet": return (int)EquipmentSlot.Head; // Шлем.
                case "o2_pack": case "oxygen_tank": return (int)EquipmentSlot.Backpack; // Рюкзак с баллоном (базовый или улучшенный).
                default: return -1; // Не экипируется (в т.ч. устаревшие jacket/pants/shoes).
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
                case 1: return "o2_pack"; // Рюкзак с баллоном.
                default: return ""; // Нет.
            }
        }

        // Подпись слота для окна инвентаря.
        public static string SlotLabel(int slot)
        {
            switch (slot) // По слоту.
            {
                case 0: return "1 · ГОЛОВА"; // Голова.
                case 1: return "2 · РЮКЗАК + O₂"; // Рюкзак с баллоном.
                default: return "СЛОТ"; // Запас.
            }
        }

        // Название слота без номера (для подсказок).
        public static string SlotName(int slot)
        {
            switch (slot) // По слоту.
            {
                case 0: return "шлем"; // Голова.
                case 1: return "рюкзак с баллоном"; // Рюкзак.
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
