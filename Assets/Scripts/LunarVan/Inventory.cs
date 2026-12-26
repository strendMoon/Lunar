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
        public readonly ItemStack[] Equipment = new ItemStack[EquipmentRules.SlotCount]; // 5 слотов экипировки: голова, куртка, штаны, обувь, рюкзак с баллоном.
        public int SelectedQuick; // Индекс выбранного быстрого слота (0–4).

        public Inventory()
        {
            Quick[0] = new ItemStack("scanner", "Сканер", 1, 1, false); // В первом быстром слоте — сканер.
            Quick[1] = new ItemStack("multitool", "Мультитул", 1, 1, false); // Во втором — мультитул (пока без активного применения).
            Add("metal_scrap", "Металлолом", 4, 60, true); // Немного металлолома на старт.
            Add("ice", "Лёд", 2, 60, true); // Немного льда.
            Add("planks", "Доска", 2, 1, false); // Две доски — каждая занимает отдельную ячейку (maxStack = 1).
            // Стартовый комплект экипировки кладём в рюкзак; при старте игры он автоматически надевается в 5 слотов (EquipStarterGear).
            for (int i = 0; i < EquipmentRules.StarterIds.Length; i++) Add(EquipmentRules.StarterIds[i], EquipmentRules.StarterNames[i], 1, 1, false); // Шлем, куртка, штаны, ботинки, рюкзак с баллоном.
        }

        // Надевает стартовый комплект из рюкзака в слоты экипировки (вызывается при старте новой игры).
        public void EquipStarterGear()
        {
            for (int i = 0; i < EquipmentRules.StarterIds.Length; i++) // По стартовым предметам.
            {
                int slot = EquipmentRules.SlotForItem(EquipmentRules.StarterIds[i]); // Нужный слот.
                if (Equipment[slot] != null) continue; // Уже надето.
                int idx = FindSlot(EquipmentRules.StarterIds[i]); // Где лежит в рюкзаке.
                if (idx >= 0) TryEquipFromSlot(idx, slot); // Надеваем.
            }
        }

        // Ищет первую основную ячейку с предметом id (или -1).
        public int FindSlot(string id)
        {
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] != null && Slots[i].Id == id) return i; // Нашли.
            return -1; // Нет такого.
        }

        // id предмета в слоте экипировки (или null).
        public string EquippedId(int equipSlot)
        {
            if (equipSlot < 0 || equipSlot >= Equipment.Length) return null; // Неверный слот.
            ItemStack s = Equipment[equipSlot]; // Предмет.
            return s != null ? s.Id : null; // id или null.
        }

        // Надет ли предмет с данным id в указанном слоте.
        public bool HasEquipped(int equipSlot, string id)
        {
            return equipSlot >= 0 && equipSlot < Equipment.Length && Equipment[equipSlot] != null && Equipment[equipSlot].Id == id; // Сравниваем id.
        }

        // Надевает предмет из основной ячейки mainIndex в слот экипировки equipSlot (с обменом, если слот занят).
        // Возвращает false, если предмет не подходит к слоту или ячейка пуста. Правила «где можно снимать» проверяет PlayerRig.
        public bool TryEquipFromSlot(int mainIndex, int equipSlot)
        {
            if (mainIndex < 0 || mainIndex >= Slots.Length || equipSlot < 0 || equipSlot >= Equipment.Length) return false; // Индексы.
            ItemStack from = Slots[mainIndex]; // Что надеваем.
            if (from == null || from.Count <= 0) return false; // Пусто.
            if (!EquipmentRules.Accepts(equipSlot, from.Id)) return false; // Предмет не для этого слота.
            if (from.Count > 1) return false; // Экипировка не стакается (все предметы экипировки maxStack = 1).
            ItemStack old = Equipment[equipSlot]; // Что было надето.
            Equipment[equipSlot] = from; // Надеваем.
            Slots[mainIndex] = old; // Старый предмет — в освободившуюся ячейку (или null).
            return true; // Успех.
        }

        // Снимает предмет из слота экипировки в первую свободную основную ячейку. Возвращает false, если рюкзак полон.
        public bool TryUnequip(int equipSlot, out ItemStack removed)
        {
            removed = null; // По умолчанию ничего не сняли.
            if (equipSlot < 0 || equipSlot >= Equipment.Length) return false; // Неверный слот.
            ItemStack eq = Equipment[equipSlot]; // Что снимаем.
            if (eq == null) return false; // Слот пуст.
            for (int i = 0; i < Slots.Length; i++) // Ищем свободную ячейку.
            {
                if (Slots[i] != null) continue; // Занято.
                Slots[i] = eq; Equipment[equipSlot] = null; removed = eq; return true; // Переносим.
            }
            return false; // Места нет.
        }

        // Принудительно кладёт предмет в слот экипировки (используется при восстановлении сохранения).
        public void ForceEquip(int equipSlot, ItemStack item)
        {
            if (equipSlot < 0 || equipSlot >= Equipment.Length) return; // Неверный слот.
            if (item == null) { Equipment[equipSlot] = null; return; } // Пусто.
            if (!EquipmentRules.Accepts(equipSlot, item.Id)) return; // Не подходит.
            Equipment[equipSlot] = item; // Ставим.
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
        // v0.41: обмен двух основных ячеек рюкзака (Drag & Drop).
        public bool SwapMainSlots(int a, int b)
        {
            if (a < 0 || a >= SlotCount || b < 0 || b >= SlotCount || a == b) return false; // Проверка границ.
            if (Slots[a] == null && Slots[b] == null) return false; // Обе пустые — менять нечего.
            ItemStack tmp = Slots[a]; Slots[a] = Slots[b]; Slots[b] = tmp; return true; // Обмен.
        }

        // v0.41: обмен двух быстрых слотов (Drag & Drop).
        public bool SwapQuickSlots(int a, int b)
        {
            if (a < 0 || a >= QuickCount || b < 0 || b >= QuickCount || a == b) return false; // Проверка границ.
            if (Quick[a] == null && Quick[b] == null) return false; // Обе пустые.
            ItemStack tmp = Quick[a]; Quick[a] = Quick[b]; Quick[b] = tmp; return true; // Обмен.
        }

        // v0.41: обмен предмета из быстрого слота с основной ячейкой рюкзака (Drag & Drop).
        public bool SwapQuickWithMain(int quickIndex, int mainIndex)
        {
            if (quickIndex < 0 || quickIndex >= QuickCount || mainIndex < 0 || mainIndex >= SlotCount) return false; // Границы.
            if (Quick[quickIndex] == null && Slots[mainIndex] == null) return false; // Обе пустые.
            ItemStack tmp = Quick[quickIndex]; Quick[quickIndex] = Slots[mainIndex]; Slots[mainIndex] = tmp; return true; // Обмен.
        }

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

        // Сколько предметов с данным id в инвентаре (основные ячейки + быстрые слоты).
        public int Count(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0; // Нет id.
            int n = 0; // Счётчик.
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] != null && Slots[i].Id == id) n += Slots[i].Count; // Рюкзак.
            for (int i = 0; i < Quick.Length; i++) if (Quick[i] != null && Quick[i].Id == id) n += Quick[i].Count; // Быстрые слоты.
            return n; // Итого.
        }

        // Списывает count предметов с данным id (сначала из рюкзака, затем из быстрых слотов). Возвращает false, если не хватает.
        public bool Remove(string id, int count)
        {
            if (count <= 0) return true; // Нечего списывать.
            if (Count(id) < count) return false; // Недостаточно — ничего не меняем.
            int left = count; // Сколько ещё списать.
            for (int i = 0; i < Slots.Length && left > 0; i++) // Основные ячейки.
            {
                ItemStack s = Slots[i]; // Текущий стак.
                if (s == null || s.Id != id) continue; // Не тот предмет.
                int take = Mathf.Min(s.Count, left); s.Count -= take; left -= take; // Списываем.
                if (s.Count <= 0) Slots[i] = null; // Стак опустел.
            }
            for (int i = 0; i < Quick.Length && left > 0; i++) // Быстрые слоты.
            {
                ItemStack s = Quick[i]; // Текущий стак.
                if (s == null || s.Id != id) continue; // Не тот предмет.
                int take = Mathf.Min(s.Count, left); s.Count -= take; left -= take; // Списываем.
                if (s.Count <= 0) Quick[i] = null; // Стак опустел.
            }
            return left == 0; // Всё списано.
        }

        // Проверяет, хватает ли в инвентаре ингредиентов для рецепта.
        public bool CanAfford(CraftingRecipe recipe)
        {
            if (recipe == null || recipe.ingredients == null) return false; // Нет рецепта/ингредиентов.
            for (int i = 0; i < recipe.ingredients.Length; i++) // По ингредиентам.
            {
                CraftIngredient ing = recipe.ingredients[i]; // Ингредиент.
                if (Count(ing.id) < ing.count) return false; // Не хватает.
            }
            return true; // Всё есть.
        }

        // Проверяет, поместится ли результат крафта в основную часть рюкзака (пустая ячейка или место в стаке того же id).
        public bool HasSpaceFor(string id, int count, int maxStack)
        {
            if (count <= 0) return true; // Нечего класть.
            int free = 0; // Сколько предметов влезет в существующие стаки и пустые ячейки.
            for (int i = 0; i < Slots.Length; i++) // По основным ячейкам.
            {
                ItemStack s = Slots[i]; // Ячейка.
                if (s == null) free += Mathf.Max(1, maxStack); // Пустая ячейка.
                else if (maxStack > 1 && s.Id == id && s.Count < s.MaxStack) free += s.MaxStack - s.Count; // Место в стаке.
            }
            return free >= count; // Хватает ли места.
        }
    }
}
