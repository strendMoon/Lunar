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
        public int MaxStack; // Максимум в ячейке: 50 для ресурсов/расходников, 1 для инструментов/экипировки (v0.83: единый каталог ItemCatalog).
        public bool IsResource; // true — сырьё/материал, false — инструмент/расходник/экипировка.
        public HoldPoseType HoldPose; // v1.19: тип хвата в правой кисти (ItemData/ItemCatalog: PistolGrip/PalmHold/CylinderGrip/FlatHold).
        public ItemStack(string id, string displayName, int count, int maxStack, bool isResource)
        {
            Id = id; DisplayName = displayName; Count = count; MaxStack = maxStack; IsResource = isResource; // Сохраняем параметры.
            ItemCatalog.Apply(this, displayName, maxStack, isResource); // v0.83: канонический itemId, название и лимит стака из единого каталога (ресурсы — 50, инструменты — 1).
        }
    }

    /// <summary>Личный инвентарь по ТЗ v0.2: 20 слотов + 5 быстрых слотов (6-й откроется навыком позже).</summary>
    public class Inventory
    {
        public const int SlotCount = 20; // Число основных ячеек.
        public const int QuickCount = 5; // Число быстрых слотов в прототипе.
        public readonly ItemStack[] Slots = new ItemStack[SlotCount]; // Основные ячейки (null = пусто).
        public readonly ItemStack[] Quick = new ItemStack[QuickCount]; // Быстрые слоты (null = пусто).
        public readonly ItemStack[] Equipment = new ItemStack[EquipmentRules.SlotCount]; // v1.38: 2 слота экипировки — голова (шлем) и рюкзак с баллоном O₂.
        public int SelectedQuick; // Индекс выбранного быстрого слота (0–4).

        public Inventory()
        {
            Quick[0] = new ItemStack("scanner", "Сканер", 1, 1, false); // В первом быстром слоте — сканер.
            Quick[1] = new ItemStack("multitool", "Мультитул", 1, 1, false); // Во втором — мультитул (пока без активного применения).
            Add("metal_scrap", "Металлолом", 4, ItemCatalog.ResourceMaxStack, true); // Немного металлолома на старт (стак 50).
            Add("ice", "Лёд", 2, ItemCatalog.ResourceMaxStack, true); // Немного льда (стак 50).
            Add("planks", "Доска", 2, ItemCatalog.ResourceMaxStack, true); // v0.83: доски стакаются в один стак (2/50), а не занимают две ячейки.
            // Стартовый комплект экипировки кладём в рюкзак; шлем (v1.20) — неотъемлемая часть скафандра и всегда в слоте «Голова».
            for (int i = 0; i < EquipmentRules.StarterIds.Length; i++) { if (EquipmentRules.StarterIds[i] == "helmet") continue; Add(EquipmentRules.StarterIds[i], EquipmentRules.StarterNames[i], 1, 1, false); }
            EquipPermanentHelmet();
        }

        // v1.12: сбрасывает инвентарь к чистому стартовому набору (первый вход друга в кооп-комнату — выдаёт сервер).
        public void ResetToStarter()
        {
            for (int i = 0; i < Slots.Length; i++) Slots[i] = null; // Чистый рюкзак.
            for (int i = 0; i < Quick.Length; i++) Quick[i] = null; // Чистые быстрые слоты.
            for (int i = 0; i < Equipment.Length; i++) Equipment[i] = null; // Чистая экипировка.
            SelectedQuick = 0; // Первый слот.
            Quick[0] = new ItemStack("scanner", "Сканер", 1, 1, false); // Сканер.
            Quick[1] = new ItemStack("multitool", "Мультитул", 1, 1, false); // Мультитул.
            Add("metal_scrap", "Металлолом", 4, ItemCatalog.ResourceMaxStack, true); // Стартовые ресурсы.
            Add("ice", "Лёд", 2, ItemCatalog.ResourceMaxStack, true);
            Add("planks", "Доска", 2, ItemCatalog.ResourceMaxStack, true);
            for (int i = 0; i < EquipmentRules.StarterIds.Length; i++) { if (EquipmentRules.StarterIds[i] == "helmet") continue; Add(EquipmentRules.StarterIds[i], EquipmentRules.StarterNames[i], 1, 1, false); } // Стартовый комплект в рюкзак (без шлема).
            EquipStarterGear(); // И сразу надеваем его (шлем — постоянный).
        }

        // Надевает стартовый комплект из рюкзака в слоты экипировки (вызывается при старте новой игры).
        public void EquipStarterGear()
        {
            EquipPermanentHelmet(); // v1.20: шлем всегда надет (визуальный слот «Голова», не предмет рюкзака).
            for (int i = 0; i < EquipmentRules.StarterIds.Length; i++) // По стартовым предметам.
            {
                string id = EquipmentRules.StarterIds[i]; if (id == "helmet") continue; // Шлем не берём из рюкзака.
                int slot = EquipmentRules.SlotForItem(id); // Нужный слот.
                if (slot < 0 || Equipment[slot] != null) continue; // Уже надето.
                int idx = FindSlot(id); // Где лежит в рюкзаке.
                if (idx >= 0) TryEquipFromSlot(idx, slot); // Надеваем.
            }
        }

        // v1.20: шлем — неотъемлемая часть скафандра. Слот «Голова» всегда содержит шлем; любые копии шлема в рюкзаке/быстрых слотах удаляются.
        // v1.38: заодно вычищаются устаревшие предметы одежды (jacket/pants/shoes), удалённые вместе с кастомизацией тела.
        public void EquipPermanentHelmet()
        {
            if (Equipment.Length > 0 && (Equipment[0] == null || Equipment[0].Id != "helmet" || Equipment[0].Count <= 0))
                Equipment[0] = new ItemStack("helmet", "Шлем скафандра", 1, 1, false);
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] != null && (ItemCatalog.NormalizeId(Slots[i].Id) == "helmet" || EquipmentRules.IsLegacyClothing(ItemCatalog.NormalizeId(Slots[i].Id)))) Slots[i] = null;
            for (int i = 0; i < Quick.Length; i++) if (Quick[i] != null && (ItemCatalog.NormalizeId(Quick[i].Id) == "helmet" || EquipmentRules.IsLegacyClothing(ItemCatalog.NormalizeId(Quick[i].Id)))) Quick[i] = null;
            for (int i = 1; i < Equipment.Length; i++) if (Equipment[i] != null && EquipmentRules.IsLegacyClothing(ItemCatalog.NormalizeId(Equipment[i].Id))) Equipment[i] = null;
        }

        // Ищет первую основную ячейку с предметом id (или -1).
        public int FindSlot(string id)
        {
            string cid = ItemCatalog.NormalizeId(id); // v0.83: единый канонический itemId.
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] != null && ItemCatalog.NormalizeId(Slots[i].Id) == cid) return i; // Нашли.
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
            if (equipSlot == (int)EquipmentSlot.Head) return false; // v1.20: шлем постоянно надет, слот «Голова» не надевается из рюкзака.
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
            if (equipSlot == (int)EquipmentSlot.Head) return false; // v1.20: шлем нельзя снять.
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
            if (equipSlot == (int)EquipmentSlot.Head) { EquipPermanentHelmet(); return; } // v1.20: слот «Голова» всегда шлем.
            if (item == null) { Equipment[equipSlot] = null; return; } // Пусто.
            if (!EquipmentRules.Accepts(equipSlot, item.Id)) return; // Не подходит.
            Equipment[equipSlot] = item; // Ставим.
        }

        // v0.83: единая нормализация инвентаря — канонические itemId/лимиты стака и схлопывание разорванных неполных стаков.
        // Вызывается при загрузке сохранения, открытии рюкзака и перед каждым добавлением предмета.
        public void Normalize()
        {
            EquipPermanentHelmet(); // v1.20: слот «Голова» всегда шлем; копии шлема в рюкзаке/быстрых слотах удаляются.
            // 1) Канонизируем метаданные всех слотов по единому каталогу (Id, DisplayName, MaxStack=50/1, IsResource).
            for (int i = 0; i < Slots.Length; i++)
            {
                ItemStack s = Slots[i]; if (s == null) continue; // Пусто.
                if (s.Count <= 0) { Slots[i] = null; continue; } // Нулевые стаки убираем.
                ItemCatalog.Apply(s); // Единый id/лимит стака.
                if (s.MaxStack <= 1 && s.Count > 1) s.Count = 1; // Нестакающиеся предметы — строго 1 шт.
            }
            for (int i = 0; i < Quick.Length; i++)
            {
                ItemStack s = Quick[i]; if (s == null) continue; // Пусто.
                if (s.Count <= 0) { Quick[i] = null; continue; } // Нулевые убираем.
                ItemCatalog.Apply(s); // Канонический id/лимит.
                if (s.MaxStack <= 1 && s.Count > 1) s.Count = 1; // Инструмент/экипировка — 1 шт.
            }
            for (int i = 0; i < Equipment.Length; i++)
            {
                ItemStack s = Equipment[i]; if (s == null) continue; // Пусто.
                if (s.Count <= 0) { Equipment[i] = null; continue; } // Нулевые убираем.
                ItemCatalog.Apply(s); // Канонический id/лимит.
                if (!EquipmentRules.Accepts(i, s.Id)) { Equipment[i] = null; continue; } // v1.38: устаревший/неподходящий предмет в слоте удаляем.
                if (s.Count > 1) s.Count = 1; // В слоте экипировки всегда 1 предмет.
            }
            // 2) Быстрые слоты: схлопываем одинаковые стакающиеся ресурсы, если они там оказались.
            for (int i = 0; i < Quick.Length; i++)
            {
                ItemStack a = Quick[i]; if (a == null || a.MaxStack <= 1) continue; // Только стакающиеся.
                for (int j = i + 1; j < Quick.Length && a.Count < a.MaxStack; j++)
                {
                    ItemStack b = Quick[j]; if (b == null || !ItemCatalog.CanMerge(a, b)) continue; // Не тот предмет.
                    ItemCatalog.MergeStacks(b, a); if (b.Count <= 0) Quick[j] = null; // Переливаем в более ранний слот.
                }
            }
            // 3) Основные слоты: собираем все стакающиеся стаки по itemId в порядке первого появления,
            //    затем раскладываем суммарное количество полными стаками (до maxStack) в первые свободные ячейки.
            List<string> order = new List<string>(); // Порядок первого появления itemId.
            Dictionary<string, int> totals = new Dictionary<string, int>(); // Суммарное количество по itemId.
            for (int i = 0; i < Slots.Length; i++)
            {
                ItemStack s = Slots[i]; if (s == null || s.MaxStack <= 1) continue; // Нестакающиеся остаются на своих местах.
                if (!totals.ContainsKey(s.Id)) { totals[s.Id] = 0; order.Add(s.Id); } // Первое появление.
                totals[s.Id] += s.Count; Slots[i] = null; // Извлекаем для схлопывания.
            }
            int cursor = 0; // Указатель на первую свободную ячейку.
            for (int k = 0; k < order.Count; k++)
            {
                string id = order[k]; ItemDef def = ItemCatalog.Get(id); int remaining = totals[id]; // Сколько всего предметов этого id.
                while (remaining > 0)
                {
                    while (cursor < Slots.Length && Slots[cursor] != null) cursor++; // Пропускаем занятые (нестакающиеся) ячейки.
                    if (cursor >= Slots.Length) break; // Мест нет (не должно случаться при корректных данных).
                    int put = Mathf.Min(def.MaxStack, remaining); // Полный стак (или остаток).
                    Slots[cursor] = new ItemStack(def.Id, def.DisplayName, put, def.MaxStack, def.IsResource); // Кладём стак.
                    remaining -= put; cursor++; // Следующий слот.
                }
            }
        }

        // Добавляет предметы в инвентарь (AddItem): сначала досыпает в существующие неполные стаки с тем же itemId (до maxStack),
        // и только остаток кладёт в первую свободную ячейку. Возвращает, сколько не поместилось. v0.83: itemId и maxStack — из ItemCatalog.
        public int Add(string id, string displayName, int count, int maxStack, bool isResource)
        {
            if (count <= 0) return 0; // Нечего добавлять.
            string cid = ItemCatalog.NormalizeId(id); if (string.IsNullOrEmpty(cid)) return count; // Нет id — ничего не кладём.
            if (cid == "helmet") { EquipPermanentHelmet(); return 0; } // v1.20: шлем нельзя положить в рюкзак — он всегда надет.
            if (EquipmentRules.IsLegacyClothing(cid)) return 0; // v1.38: устаревшая одежда (куртка/штаны/обувь) больше не существует как предмет.
            ItemDef def = ItemCatalog.Get(cid, displayName, maxStack, isResource); // Единый itemId/название/лимит стака (ресурсы — 50).
            Normalize(); // v0.83: сначала чиним/схлопываем разорванные стаки (например, старые сохранения с maxStack=1).
            int remaining = count; // Сколько ещё нужно положить.
            for (int i = 0; i < Slots.Length && remaining > 0; i++) // 1) Досыпаем в уже занятые неполные стаки с тем же itemId.
            {
                ItemStack s = Slots[i]; if (s == null) continue; // Пусто.
                ItemCatalog.Apply(s); // Канонизируем метаданные.
                if (s.Id != def.Id || def.MaxStack <= 1 || s.Count >= def.MaxStack) continue; // Не тот предмет, не стакается или стак полон.
                int can = Mathf.Min(def.MaxStack - s.Count, remaining); // Сколько влезет в этот стак.
                s.Count += can; remaining -= can; // Досыпаем.
            }
            for (int i = 0; i < Slots.Length && remaining > 0; i++) // 2) Остаток — в первую свободную пустую ячейку (полный стак).
            {
                if (Slots[i] != null) continue; // Занято.
                int can = Mathf.Min(def.MaxStack, remaining); // Сколько влезет в новую ячейку.
                Slots[i] = new ItemStack(def.Id, def.DisplayName, can, def.MaxStack, def.IsResource); // Создаём стак.
                remaining -= can; // Уменьшаем остаток.
            }
            return remaining; // Возвращаем остаток (0 — всё поместилось).
        }

        // v1.50: подбор выброшенного предмета с возвратом в слот хотбара.
        // 1) Сначала пробуем preferredQuickSlot (исходный слот, откуда предмет выбросили): пуст или тот же стакаемый предмет.
        // 2) Если слот занят другим/не поместилось — первый свободный слот хотбара.
        // 3) Только если весь хотбар забит — общий рюкзак (как Add).
        // Возвращает сколько не поместилось (0 — всё легло).
        public int AddWithHotbarPreference(string id, string displayName, int count, int maxStack, bool isResource, int preferredQuickSlot = -1)
        {
            if (count <= 0) return 0; // Нечего добавлять.
            string cid = ItemCatalog.NormalizeId(id); if (string.IsNullOrEmpty(cid)) return count; // Нет id.
            if (cid == "helmet") { EquipPermanentHelmet(); return 0; } // Шлем всегда надет.
            if (EquipmentRules.IsLegacyClothing(cid)) return 0; // Устаревшая одежда.
            ItemDef def = ItemCatalog.Get(cid, displayName, maxStack, isResource); // Канонический itemId/лимит стака.
            Normalize(); // Схлопываем разорванные стаки.
            int remaining = count;
            if (preferredQuickSlot >= 0 && preferredQuickSlot < QuickCount) remaining = PutIntoQuickSlot(preferredQuickSlot, def, remaining); // 1) Исходный слот хотбара.
            for (int i = 0; i < QuickCount && remaining > 0; i++) // 2) Любой первый свободный слот хотбара.
            {
                if (i == preferredQuickSlot || Quick[i] != null) continue; // Только пустые.
                remaining = PutIntoQuickSlot(i, def, remaining);
            }
            if (remaining > 0) remaining = Add(def.Id, def.DisplayName, remaining, def.MaxStack, def.IsResource); // 3) Весь хотбар забит — в рюкзак.
            return remaining;
        }

        // Кладёт до MaxStack предмета в конкретный быстрый слот, если он пуст или содержит тот же стакаемый предмет.
        int PutIntoQuickSlot(int slot, ItemDef def, int remaining)
        {
            if (slot < 0 || slot >= QuickCount || remaining <= 0) return remaining; // Границы.
            ItemStack q = Quick[slot]; // Текущее содержимое слота.
            if (q == null) // Пустой слот — кладём стак.
            {
                int put = Mathf.Min(def.MaxStack, remaining); Quick[slot] = new ItemStack(def.Id, def.DisplayName, put, def.MaxStack, def.IsResource); return remaining - put;
            }
            ItemCatalog.Apply(q); // Канонизируем существующий стак.
            if (def.MaxStack > 1 && q.Id == def.Id && q.Count < def.MaxStack) // Тот же стакаемый предмет — досыпаем.
            {
                int put = Mathf.Min(def.MaxStack - q.Count, remaining); q.Count += put; return remaining - put;
            }
            return remaining; // Слот занят другим/нестакаемым — не трогаем.
        }

        // v1.50: есть ли место для подбора предмета с учётом слотов хотбара (и приоритетного слота).
        public bool HasSpaceForPickup(string id, int count, int maxStack, int preferredQuickSlot = -1)
        {
            if (count <= 0) return true; // Нечего класть.
            ItemDef def = ItemCatalog.Get(id, null, maxStack, null); // Канонический itemId/лимит.
            Normalize(); int free = 0;
            for (int i = 0; i < QuickCount; i++) // Слоты хотбара.
            {
                ItemStack q = Quick[i]; if (q == null) { free += def.MaxStack; continue; }
                ItemCatalog.Apply(q); if (def.MaxStack > 1 && q.Id == def.Id && q.Count < def.MaxStack) free += def.MaxStack - q.Count;
            }
            for (int i = 0; i < Slots.Length; i++) // Рюкзак.
            {
                ItemStack s = Slots[i]; if (s == null) { free += def.MaxStack; continue; }
                if (def.MaxStack > 1 && ItemCatalog.NormalizeId(s.Id) == def.Id && s.Count < def.MaxStack) free += def.MaxStack - s.Count;
            }
            return free >= count;
        }

        // Проверяет, есть ли место хотя бы для одного предмета (нужно для подсказки «Рюкзак полон»).
        public bool HasAnySpace()
        {
            Normalize(); // v0.83: учитываем схлопнутые стаки.
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] == null) return true; // Есть пустая ячейка.
            for (int i = 0; i < Slots.Length; i++) if (Slots[i].MaxStack > 1 && Slots[i].Count < Slots[i].MaxStack) return true; // Есть место в стаке.
            return false; // Места нет.
        }

        // v0.41/v0.83: обмен двух основных ячеек рюкзака (Drag & Drop). Если itemId одинаковый и предмет стакается — объединяет стаки (до maxStack), а не меняет местами.
        public bool SwapMainSlots(int a, int b)
        {
            if (a < 0 || a >= SlotCount || b < 0 || b >= SlotCount || a == b) return false; // Проверка границ.
            ItemStack sa = Slots[a], sb = Slots[b]; // Источник (a) и цель (b).
            if (sa == null && sb == null) return false; // Обе пустые — менять нечего.
            if (ItemCatalog.CanMerge(sa, sb)) // Одинаковый стакающийся itemId — сливаем в целевой слот b.
            {
                ItemCatalog.MergeStacks(sa, sb); // Переливаем из a в b до maxStack.
                if (sa.Count <= 0) Slots[a] = null; // Источник опустел.
                return true; // Объединение выполнено (или цель уже полна — без обмена местами).
            }
            ItemStack tmp = sa; Slots[a] = sb; Slots[b] = tmp; return true; // Разные предметы — обмен.
        }

        // v0.41/v0.83: обмен двух быстрых слотов (Drag & Drop). Одинаковые стакающиеся предметы объединяются в целевой слот b.
        public bool SwapQuickSlots(int a, int b)
        {
            if (a < 0 || a >= QuickCount || b < 0 || b >= QuickCount || a == b) return false; // Проверка границ.
            ItemStack qa = Quick[a], qb = Quick[b]; // Источник и цель.
            if (qa == null && qb == null) return false; // Обе пустые.
            if (ItemCatalog.CanMerge(qa, qb))
            {
                ItemCatalog.MergeStacks(qa, qb); if (qa.Count <= 0) Quick[a] = null; return true; // Объединили.
            }
            ItemStack tmp = qa; Quick[a] = qb; Quick[b] = tmp; return true; // Обмен.
        }

        // v0.41/v0.83: обмен предмета из быстрого слота с основной ячейкой рюкзака (Drag & Drop). Одинаковые стакающиеся — объединяются в основную ячейку.
        public bool SwapQuickWithMain(int quickIndex, int mainIndex)
        {
            if (quickIndex < 0 || quickIndex >= QuickCount || mainIndex < 0 || mainIndex >= SlotCount) return false; // Границы.
            ItemStack q = Quick[quickIndex], m = Slots[mainIndex]; // Источник (quick) и цель (main).
            if (q == null && m == null) return false; // Обе пустые.
            if (ItemCatalog.CanMerge(q, m))
            {
                ItemCatalog.MergeStacks(q, m); if (q.Count <= 0) Quick[quickIndex] = null; return true; // Объединили в рюкзак.
            }
            ItemStack tmp = q; Quick[quickIndex] = m; Slots[mainIndex] = tmp; return true; // Обмен.
        }

        // Экипирует предмет из основной ячейки в быстрый слот. v0.83: если в быстром слоте тот же стакающийся itemId — объединяет стаки, иначе меняет местами/переносит.
        public bool EquipToQuick(int mainIndex, int quickIndex)
        {
            if (mainIndex < 0 || mainIndex >= Slots.Length || quickIndex < 0 || quickIndex >= Quick.Length) return false; // Индексы в пределах массива.
            ItemStack from = Slots[mainIndex]; // Что переносим.
            if (from == null) return false; // Пустую ячейку экипировать нельзя.
            ItemStack old = Quick[quickIndex]; // Что уже стоит в быстром слоте.
            if (ItemCatalog.CanMerge(from, old)) // Одинаковый стакающийся предмет — сливаем в быстрый слот.
            {
                ItemCatalog.MergeStacks(from, old); if (from.Count <= 0) Slots[mainIndex] = null; return true; // Объединили (остаток остался в рюкзаке).
            }
            Quick[quickIndex] = from; // Ставим выбранный предмет в быстрый слот.
            Slots[mainIndex] = old; // В основную ячейку кладём прежний предмет быстрого слота (или null).
            return true; // Успех.
        }

        // Снимает предмет из быстрого слота обратно в рюкзак. v0.83: сначала досыпает в существующие неполные стаки того же itemId, затем — в пустую ячейку.
        public bool UnequipQuick(int quickIndex)
        {
            if (quickIndex < 0 || quickIndex >= Quick.Length) return false; // Неверный индекс.
            ItemStack q = Quick[quickIndex]; // Что снимаем.
            if (q == null) return false; // Слот пуст.
            ItemCatalog.Apply(q); // Канонический id/лимит.
            if (q.MaxStack > 1) // Стакающийся предмет — сначала досыпаем в существующие неполные стаки.
            {
                for (int i = 0; i < Slots.Length && q.Count > 0; i++) // По всем ячейкам.
                {
                    ItemStack s = Slots[i]; if (s == null || !ItemCatalog.CanMerge(q, s)) continue; // Не тот предмет.
                    ItemCatalog.MergeStacks(q, s); // Переливаем в рюкзак.
                }
                if (q.Count <= 0) { Quick[quickIndex] = null; return true; } // Всё поместилось в стаки.
            }
            for (int i = 0; i < Slots.Length; i++) // Остаток — в первую свободную ячейку.
            {
                if (Slots[i] != null) continue; // Занято.
                Slots[i] = q; Quick[quickIndex] = null; return true; // Переносим целиком.
            }
            return false; // Свободного места нет — остаток остался в быстром слоте (частично досыпанное уже в рюкзаке).
        }

        // v0.86: делит стак пополам (для стака >= 2 шт.) и кладёт половину в ближайший свободный слот рюкзака.
        public bool TrySplitStack(bool quick, int index, out int newMainIndex)
        {
            newMainIndex = -1; // Новая ячейка.
            ItemStack s = quick ? ((index >= 0 && index < Quick.Length) ? Quick[index] : null) : ((index >= 0 && index < Slots.Length) ? Slots[index] : null); // Исходный стак.
            if (s == null) return false; // Пусто.
            ItemCatalog.Apply(s); // Канонический id/лимит стака.
            if (s.Count < 2 || s.MaxStack <= 1) return false; // Делить можно только стакающийся стак из 2+ предметов.
            int anchor = quick ? 0 : Mathf.Clamp(index, 0, Slots.Length - 1); // От какого слота ищем ближайший свободный.
            int best = -1, bestDist = int.MaxValue; // Ближайший свободный слот рюкзака.
            for (int i = 0; i < Slots.Length; i++) { if (Slots[i] != null) continue; int d = Mathf.Abs(i - anchor); if (d < bestDist) { bestDist = d; best = i; } }
            if (best < 0) return false; // Свободного слота нет.
            int half = s.Count / 2; // Половина стака (меньшая часть) — в новый слот.
            if (half <= 0) return false;
            Slots[best] = new ItemStack(s.Id, s.DisplayName, half, s.MaxStack, s.IsResource); // Новый стак.
            s.Count -= half; // В исходном остаётся вторая половина (большая при нечётном количестве).
            newMainIndex = best; // Индекс нового стака (для UI/тестов).
            return true; // Успех.
        }

        // Возвращает выбранный быстрый предмет или null.
        public ItemStack SelectedQuickItem()
        {
            return Quick[Mathf.Clamp(SelectedQuick, 0, QuickCount - 1)]; // Просто читаем массив.
        }

        // Сколько предметов с данным id в инвентаре (основные ячейки + быстрые слоты).
        public int Count(string id)
        {
            string cid = ItemCatalog.NormalizeId(id); if (string.IsNullOrEmpty(cid)) return 0; // v0.83: канонический itemId.
            int n = 0; // Счётчик.
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] != null && ItemCatalog.NormalizeId(Slots[i].Id) == cid) n += Slots[i].Count; // Рюкзак.
            for (int i = 0; i < Quick.Length; i++) if (Quick[i] != null && ItemCatalog.NormalizeId(Quick[i].Id) == cid) n += Quick[i].Count; // Быстрые слоты.
            return n; // Итого.
        }

        // Списывает count предметов с данным id (сначала из рюкзака, затем из быстрых слотов). Возвращает false, если не хватает.
        public bool Remove(string id, int count)
        {
            if (count <= 0) return true; // Нечего списывать.
            string cid = ItemCatalog.NormalizeId(id); // v0.83: единый канонический itemId.
            if (Count(cid) < count) return false; // Недостаточно — ничего не меняем.
            int left = count; // Сколько ещё списать.
            for (int i = 0; i < Slots.Length && left > 0; i++) // Основные ячейки.
            {
                ItemStack s = Slots[i]; // Текущий стак.
                if (s == null || ItemCatalog.NormalizeId(s.Id) != cid) continue; // Не тот предмет.
                int take = Mathf.Min(s.Count, left); s.Count -= take; left -= take; // Списываем.
                if (s.Count <= 0) Slots[i] = null; // Стак опустел.
            }
            for (int i = 0; i < Quick.Length && left > 0; i++) // Быстрые слоты.
            {
                ItemStack s = Quick[i]; // Текущий стак.
                if (s == null || ItemCatalog.NormalizeId(s.Id) != cid) continue; // Не тот предмет.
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
            ItemDef def = ItemCatalog.Get(id, null, maxStack, null); // v0.83: канонический itemId и лимит стака (ресурсы — 50).
            Normalize(); // Схлопываем разорванные стаки, чтобы расчёт совпадал с Add.
            int free = 0; // Сколько предметов влезет в существующие стаки и пустые ячейки.
            for (int i = 0; i < Slots.Length; i++) // По основным ячейкам.
            {
                ItemStack s = Slots[i]; // Ячейка.
                if (s == null) free += def.MaxStack; // Пустая ячейка вмещает целый стак.
                else if (def.MaxStack > 1 && ItemCatalog.NormalizeId(s.Id) == def.Id && s.Count < def.MaxStack) free += def.MaxStack - s.Count; // Место в стаке того же itemId.
            }
            return free >= count; // Хватает ли места.
        }
    }
}
