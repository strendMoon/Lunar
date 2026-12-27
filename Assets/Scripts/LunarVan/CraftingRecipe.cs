using System; // Serializable.
using UnityEngine; // ScriptableObject, CreateAssetMenu.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Уровень ( tier ) рецепта: компоненты из сырья или снаряжение экспедиции из сырья и компонентов.</summary>
    public enum RecipeTier
    {
        Component = 0, // Уровень 1: переработка базовых ресурсов в промежуточные детали.
        Equipment = 1 // Уровень 2: сборка полезного снаряжения для экспедиции.
    }

    /// <summary>Один ингредиент рецепта: id предмета в инвентаре и требуемое количество.</summary>
    [Serializable]
    public struct CraftIngredient
    {
        public string id; // Технический id ресурса/компонента (например, "metal_scrap", "alloy").
        public string displayName; // Название для подсказок и списка требований.
        public int count; // Сколько нужно.
    }

    /// <summary>
    /// ScriptableObject-рецепт крафта. Создаётся в инспекторе: ПКМ → Create → Lunar Board → Рецепт крафта,
    /// либо редакторным методом PrototypeSetup.CreateRecipeAssets (готовый набор из 8 рецептов).
    /// Файлы лежат в Resources/Prototype/Recipes и автоматически подхватываются верстаком.
    /// </summary>
    [CreateAssetMenu(menuName = "Lunar Board/Рецепт крафта", fileName = "Recipe_New", order = 10)]
    public class CraftingRecipe : ScriptableObject
    {
        [Header("Основное")]
        public string recipeId = "new_recipe"; // Стабильный технический id рецепта.
        public string displayName = "Новый рецепт"; // Название предмета.
        [TextArea(2, 4)] public string description = "Краткое описание пользы предмета."; // Зачем нужен предмет.
        public RecipeTier tier = RecipeTier.Component; // Уровень цепочки крафта.
        public string iconId = "unknown"; // id иконки из Resources/Prototype/Icons (без расширения).
        public int sortOrder = 0; // Порядок в каталоге внутри своего уровня (меньше — раньше).
        [Header("Результат")]
        public int resultCount = 1; // Сколько предметов получится.
        public int resultMaxStack = 1; // Максимум в стаке результата (1 — не стакается).
        public bool resultIsResource = false; // Считать ли результат ресурсом/материалом (для оттенка ячейки).
        [Header("Требуемые ресурсы и компоненты")]
        public CraftIngredient[] ingredients = new CraftIngredient[0]; // Список ингредиентов.

        // Удобный конструктор для редакторного генератора ассетов.
        public void Configure(string id, string name, string desc, RecipeTier recipeTier, string icon, int count, int maxStack, bool isResource, params CraftIngredient[] need)
        {
            recipeId = id; displayName = name; description = desc; tier = recipeTier; iconId = icon; // Основные поля.
            resultCount = Mathf.Max(1, count); resultMaxStack = Mathf.Max(1, maxStack); resultIsResource = isResource; // Результат.
            ingredients = need ?? new CraftIngredient[0]; // Ингредиенты.
        }
    }
}
