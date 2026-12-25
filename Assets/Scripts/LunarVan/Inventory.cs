using System.Collections.Generic; // List для слотов.
using UnityEngine; // Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Один стак предметов в ячейке инвентаря.</summary>
    public class ItemStack
    {
        public string Id; // Технический идентификатор («metal_scrap», «scanner»).
        public string DisplayName; // Название для игрока.
        public int Count; // Сколько предметов в стаке.
        public int MaxStack; // Максимум в ячейке: 60 для ресурсов, 1 для крупных/крафтовых предметов.
        public bool IsResource; // true — сырьё/материал, false — инструмент/крафтовый предмет.
        public ItemStack(string id, string displayName, int count, int maxStack, bool isResource)
        {
            Id = id; DisplayName = displayName; Count = count; MaxStack = maxStack; IsResource = isResource; // Сохраняем параметры.
        }
    }

    /// <summary>Личный инвентарь по ТЗ v0.2: 20 слотов + 5 быстрых слотов (6-й откроется навыком позже).</summary>
    public class Inventory
    {
        public const int SlotCount = 20; // Число основных ячеек.
        public const int QuickCount = 5; // Число быстрых слотов в прототипе.
        public readonly ItemStack[] Slots = new ItemStack[SlotCount]; // Основные ячейки (null = пусто).
        public readonly ItemStack[] Quick = new ItemStack[QuickCount]; // Быстрые слоты (null = пусто).
        public int SelectedQuick; // Индекс выбранного быстрого слота (0–4).

        public Inventory()
        {
            Quick[0] = new ItemStack("scanner", "Сканер", 1, 1, false); // В первом быстром слоте — сканер.
            Quick[1] = new ItemStack("multitool", "Мультитул", 1, 1, false); // Во втором — мультитул (пока без активного применения).
            Add("metal_scrap", "Металлолом", 4, 60, true); // Немного металлолома на старт.
            Add("ice", "Лёд", 2, 60, true); // Немного льда.
            Add("planks", "Доска", 2, 1, false); // Две доски — каждая занимает отдельную ячейку (maxStack = 1).
        }

        // Добавляет предметы в инвентарь; возвращает, сколько не поместилось.
        public int Add(string id, string displayName, int count, int maxStack, bool isResource)
        {
            int remaining = count; // Сколько ещё нужно положить.
            if (maxStack > 1) // Если предмет стакается.
            {
                for (int i = 0; i < Slots.Length && remaining > 0; i++) // Ищем существующие стаки с местом.
                {
                    ItemStack s = Slots[i]; // Текущая ячейка.
                    if (s == null || s.Id != id || s.Count >= s.MaxStack) continue; // Не тот предмет или стак полон.
                    int can = Mathf.Min(s.MaxStack - s.Count, remaining); // Сколько влезет в этот стак.
                    s.Count += can; remaining -= can; // Досыпаем.
                }
            }
            for (int i = 0; i < Slots.Length && remaining > 0; i++) // Ищем пустые ячейки.
            {
                if (Slots[i] != null) continue; // Занято.
                int can = Mathf.Min(maxStack, remaining); // Сколько влезет в новую ячейку.
                Slots[i] = new ItemStack(id, displayName, can, maxStack, isResource); // Создаём стак.
                remaining -= can; // Уменьшаем остаток.
            }
            return remaining; // Возвращаем остаток (0 — всё поместилось).
        }

        // Проверяет, есть ли место хотя бы для одного предмета (нужно для подсказки «Рюкзак полон»).
        public bool HasAnySpace()
        {
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] == null) return true; // Есть пустая ячейка.
            for (int i = 0; i < Slots.Length; i++) if (Slots[i].MaxStack > 1 && Slots[i].Count < Slots[i].MaxStack) return true; // Есть место в стаке.
            return false; // Места нет.
        }

        // Экипирует предмет из основной ячейки в быстрый слот (если там что-то было — меняет местами). Возвращает true при успехе.
        public bool EquipToQuick(int mainIndex, int quickIndex)
        {
            if (mainIndex < 0 || mainIndex >= Slots.Length || quickIndex < 0 || quickIndex >= Quick.Length) return false; // Индексы в пределах массива.
            ItemStack from = Slots[mainIndex]; // Что переносим.
            if (from == null) return false; // Пустую ячейку экипировать нельзя.
            ItemStack old = Quick[quickIndex]; // Что уже стоит в быстром слоте.
            Quick[quickIndex] = from; // Ставим выбранный предмет в быстрый слот.
            Slots[mainIndex] = old; // В основную ячейку кладём прежний предмет быстрого слота (или null).
            return true; // Успех.
        }

        // Снимает предмет из быстрого слота обратно в рюкзак (в пустую ячейку или в стак того же ресурса). Возвращает true, если поместилось.
        public bool UnequipQuick(int quickIndex)
        {
            if (quickIndex < 0 || quickIndex >= Quick.Length) return false; // Неверный индекс.
            ItemStack q = Quick[quickIndex]; // Что снимаем.
            if (q == null) return false; // Слот пуст.
            for (int i = 0; i < Slots.Length; i++) // Сначала ищем пустую ячейку.
            {
                if (Slots[i] != null) continue; // Занято.
                Slots[i] = q; Quick[quickIndex] = null; return true; // Переносим целиком.
            }
            if (q.MaxStack > 1) // Если предмет стакается — пробуем досыпать в существующий стак.
            {
                for (int i = 0; i < Slots.Length; i++) // По всем ячейкам.
                {
                    ItemStack s = Slots[i]; // Текущая ячейка.
                    if (s == null || s.Id != q.Id || s.Count >= s.MaxStack) continue; // Не тот предмет или полный стак.
                    int can = Mathf.Min(s.MaxStack - s.Count, q.Count); // Сколько влезет.
                    s.Count += can; q.Count -= can; // Пересыпаем.
                    if (q.Count <= 0) { Quick[quickIndex] = null; return true; } // Всё поместилось.
                }
            }
            return false; // Места нет — оставляем всё как было (если частично досыпали, остаток остался в слоте).
        }

        // Возвращает выбранный быстрый предмет или null.
        public ItemStack SelectedQuickItem()
        {
            return Quick[Mathf.Clamp(SelectedQuick, 0, QuickCount - 1)]; // Просто читаем массив.
        }
    }
}
