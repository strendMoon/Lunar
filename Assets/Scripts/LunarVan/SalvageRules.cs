using System.Collections.Generic; // List, Dictionary, HashSet.
using UnityEngine; // Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Один материал, который игрок получит после разбора предмета на верстаке.</summary>
    public class SalvageOutput
    {
        public string Id; // Технический id материала (metal_scrap, crystal, alloy, wiring, crystal_dust…).
        public string Name; // Название для UI/тоста.
        public int Count; // Сколько единиц вернётся.
    }

    /// <summary>Строка списка разбора: предмет из инвентаря, доступность и материалы, которые вернутся после «Разобрать».</summary>
    public class SalvageEntry
    {
        public string Id; // id предмета в инвентаре.
        public string Name; // Название предмета.
        public int Available; // Сколько сейчас в рюкзаке/быстрых слотах.
        public bool Blocked; // Разбор запрещён (критически важный/стартовый предмет).
        public string BlockReason; // Причина запрета.
        public string Note; // Короткая пометка категории (крафт/техно-хлам/цикл).
        public int Order; // Порядок в списке (меньше — выше).
        public List<SalvageOutput> Outputs = new List<SalvageOutput>(); // Возврат за 1 предмет.
    }

    /// <summary>
    /// v0.48: правила вкладки «Разбор» верстака.
    /// 1) Скрафченные предметы и расходники разбираются с возвратом 50–70% базовых ресурсов, затраченных на крафт
    ///    (рецепт рекурсивно раскладывается на базовые ресурсы: металлолом, кристалл, электроника, лёд, полимеры).
    ///    Возврат детерминированный: 60% от суммарного количества базовых единиц, распределённые пропорционально
    ///    (метод наибольших остатков) — итоговая доля всегда в диапазоне 50–70%.
    /// 2) Техно-хлам из точек лута: металлолом циклично перерабатывается в Очищенный сплав → Проводку → Кристальную пыль,
    ///    электроника — в Проводку.
    /// 3) Критически важные/стартовые предметы (лазерный резак, скафандр, сканер, мультитул, рюкзак) разбирать нельзя.
    /// </summary>
    public static class SalvageRules
    {
        public const float YieldFactor = 0.6f; // Возврат 60% базовых ресурсов (в пределах 50–70%).
        public const string BlockReasonCritical = "Критически важный предмет — разбор запрещён"; // Причина блокировки.

        // Техно-хлам (металлолом): детерминированный цикл переработки.
        public static readonly string[] ScrapCycle = { "alloy", "wiring", "crystal_dust" };
        public const string ScrapCycleNote = "Техно-хлам · цикл: Очищенный сплав → Проводка → Кристальная пыль";

        // Базовые ресурсы (дальше не раскладываются) и порядок их показа в UI.
        static readonly string[] BaseOrder = { "metal_scrap", "crystal", "electronics", "ice", "polymer", "planks" };

        // Критически важные/стартовые предметы — разбор запрещён (чтобы не заблокировать прохождение).
        static readonly HashSet<string> BlockedIds = new HashSet<string>
        {
            "laser_cutter", // Базовый стартовый резак добычи.
            "scanner", // Стартовый сканер (быстрый слот 1).
            "multitool", // Стартовый мультитул (быстрый слот 2).
            "helmet", "jacket", "pants", "shoes", "o2_pack" // Элементы скафандра/баллона.
        };

        public static bool IsBase(string id) => System.Array.IndexOf(BaseOrder, id) >= 0; // Базовый ли ресурс.
        public static bool IsBlocked(string id) => !string.IsNullOrEmpty(id) && BlockedIds.Contains(id); // Запрещён ли разбор.

        // Максимальный стак материала-выхода (у сплава — 20 из рецепта, у остальных — 60).
        public static int MaxStackOf(string id, Dictionary<string, CraftingRecipe> recipes)
        {
            if (recipes != null && recipes.TryGetValue(id, out CraftingRecipe r) && r != null) return Mathf.Max(1, r.resultMaxStack); // Из рецепта.
            return 60; // Обычный ресурс/материал.
        }

        // Строит правило разбора для предмета id (или null, если предмет не подлежит разбору и не показывается в списке).
        // scrapIndex — счётчик уже переработанного металлолома (для детерминированного цикла).
        public static SalvageEntry Build(string id, string displayName, int available, Dictionary<string, CraftingRecipe> recipes, int scrapIndex)
        {
            if (string.IsNullOrEmpty(id) || available <= 0) return null; // Нет предмета.
            string name = !string.IsNullOrEmpty(displayName) ? displayName : ItemTooltipDatabase.Get(id).Name; // Название.
            SalvageEntry e = new SalvageEntry { Id = id, Name = name, Available = available }; // Запись.
            if (BlockedIds.Contains(id)) // Критически важный/стартовый предмет.
            {
                e.Blocked = true; e.BlockReason = BlockReasonCritical; e.Note = "Стартовый/критически важный предмет"; e.Order = 900; // Запрет.
                return e; // Показываем в списке, но разобрать нельзя.
            }
            if (id == "metal_scrap") // Техно-хлам: металлолом из точек лута.
            {
                int idx = ((scrapIndex % ScrapCycle.Length) + ScrapCycle.Length) % ScrapCycle.Length; // Детерминированный индекс цикла.
                string outId = ScrapCycle[idx]; // Следующий материал цикла.
                e.Outputs.Add(new SalvageOutput { Id = outId, Name = ItemTooltipDatabase.Get(outId).Name, Count = 1 }); // 1 материал за 1 лом.
                e.Note = ScrapCycleNote; e.Order = 2; // Первым в списке техно-хлама.
                return e;
            }
            if (id == "electronics") // Техно-хлам: электроника.
            {
                e.Outputs.Add(new SalvageOutput { Id = "wiring", Name = ItemTooltipDatabase.Get("wiring").Name, Count = 1 }); // Извлекаем проводку.
                e.Note = "Техно-хлам · извлечение проводки"; e.Order = 3;
                return e;
            }
            if (recipes != null && recipes.TryGetValue(id, out CraftingRecipe recipe) && recipe != null) // Скрафченный предмет/расходник.
            {
                Dictionary<string, int> baseCost = ComputeBaseCost(recipe, recipes); // Рекурсивно раскладываем на базовые ресурсы.
                List<SalvageOutput> yields = AllocateYield(baseCost, YieldFactor); // 50–70% возврата.
                if (yields.Count == 0) return null; // Нечего возвращать.
                e.Outputs.AddRange(yields); // Выходы.
                e.Note = "Скрафченный предмет · возврат ~60% базовых материалов"; e.Order = 10 + Mathf.Max(0, recipe.sortOrder); // После техно-хлама.
                return e;
            }
            return null; // Сырьё (лёд, кристалл, полимеры, доски…) не разбирается.
        }

        // Суммарное количество базовых ресурсов, затраченных на крафт предмета (компоненты раскладываются рекурсивно).
        public static Dictionary<string, int> ComputeBaseCost(CraftingRecipe recipe, Dictionary<string, CraftingRecipe> recipes)
        {
            Dictionary<string, int> cost = new Dictionary<string, int>(); // Результат: базовый id → количество.
            if (recipe == null || recipe.ingredients == null) return cost; // Пусто.
            HashSet<string> visiting = new HashSet<string>(); visiting.Add(recipe.recipeId); // Защита от циклов.
            for (int i = 0; i < recipe.ingredients.Length; i++) Expand(recipe.ingredients[i].id, recipe.ingredients[i].count, recipes, cost, visiting, 0); // По ингредиентам.
            return cost;
        }

        static void Expand(string id, int count, Dictionary<string, CraftingRecipe> recipes, Dictionary<string, int> cost, HashSet<string> visiting, int depth)
        {
            if (string.IsNullOrEmpty(id) || count <= 0 || depth > 8) return; // Защита.
            if (!IsBase(id) && recipes != null && recipes.TryGetValue(id, out CraftingRecipe r) && r != null && r.ingredients != null && r.ingredients.Length > 0 && !visiting.Contains(id)) // Составной компонент.
            {
                visiting.Add(id); // Помечаем.
                for (int i = 0; i < r.ingredients.Length; i++) Expand(r.ingredients[i].id, count * Mathf.Max(1, r.ingredients[i].count), recipes, cost, visiting, depth + 1); // Рекурсия по составу.
                visiting.Remove(id); // Снимаем.
                return;
            }
            cost[id] = (cost.TryGetValue(id, out int c) ? c : 0) + count; // Базовый ресурс (или неизвестный ингредиент) — копим.
        }

        // Детерминированное распределение возврата: target = round(total * factor), пропорционально стоимости (метод наибольших остатков).
        public static List<SalvageOutput> AllocateYield(Dictionary<string, int> baseCost, float factor)
        {
            List<SalvageOutput> res = new List<SalvageOutput>(); // Результат.
            if (baseCost == null || baseCost.Count == 0) return res; // Пусто.
            List<string> ids = new List<string>(); foreach (string k in baseCost.Keys) if (baseCost[k] > 0) ids.Add(k); // Только ненулевые.
            ids.Sort(CompareBaseOrder); // Канонический порядок (стабильный UI).
            int n = ids.Count; if (n == 0) return res; // Пусто.
            int total = 0; for (int i = 0; i < n; i++) total += baseCost[ids[i]]; if (total <= 0) return res; // Всего единиц.
            int target = Mathf.Clamp(Mathf.RoundToInt(total * factor), 1, total); // Цель возврата (60% с округлением).
            int[] alloc = new int[n]; long[] rem = new long[n]; int assigned = 0; // Доли и остатки.
            for (int i = 0; i < n; i++) { long num = (long)baseCost[ids[i]] * target; alloc[i] = (int)(num / total); rem[i] = num % total; assigned += alloc[i]; } // Пропорциональные доли.
            while (assigned < target) // Добираем единицы по наибольшим остаткам (при равенстве — по порядку).
            {
                int best = -1; for (int i = 0; i < n; i++) { if (rem[i] < 0) continue; if (best < 0 || rem[i] > rem[best]) best = i; } // Лучший остаток.
                if (best < 0) break; // Защита.
                alloc[best]++; rem[best] = -1; assigned++; // Выдаём единицу.
            }
            for (int i = 0; i < n; i++) // Формируем выходы.
            {
                int c = Mathf.Clamp(alloc[i], 0, baseCost[ids[i]]); if (c <= 0) continue; // Не больше, чем было затрачено.
                res.Add(new SalvageOutput { Id = ids[i], Name = ItemTooltipDatabase.Get(ids[i]).Name, Count = c }); // Запись.
            }
            return res;
        }

        static int CompareBaseOrder(string a, string b)
        {
            int ia = System.Array.IndexOf(BaseOrder, a), ib = System.Array.IndexOf(BaseOrder, b); // Позиции в каноническом порядке.
            if (ia < 0) ia = 1000; if (ib < 0) ib = 1000; // Неизвестные — в конце.
            if (ia != ib) return ia.CompareTo(ib); // По порядку.
            return string.CompareOrdinal(a, b); // Детерминированно.
        }
    }
}
