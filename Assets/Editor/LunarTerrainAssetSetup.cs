using UnityEditor; // AssetDatabase, MenuItem.
using UnityEngine; // Color, Debug.

namespace LunarVan.EditorTools // Редакторные утилиты настройки проекта.
{
    /// <summary>
    /// Шаг 1 пересборки карты (v0.27): запекает масштабный Unity Terrain (16 тайлов 1000×1000 м = 2000×8000 м, карта высот 513×513,
    /// альфамапы 6 слоёв реголита) в Assets/Resources/Prototype/Terrain, чтобы игра загружала рельеф мгновенно.
    /// </summary>
    public static class LunarTerrainAssetSetup
    {
        public const string TerrainDir = "Assets/Resources/Prototype/Terrain"; // Папка ассетов Terrain в Resources.
        public const string TileDir = TerrainDir + "/Tiles"; // Тайлы TerrainData (16 шт.).
        public const string LayerDir = TerrainDir + "/Layers"; // TerrainLayer (6 шт.).
        public const string TextureDir = TerrainDir + "/Textures"; // Процедурные текстуры слоёв (6 шт.).
        public const string TemplateMaterialPath = TerrainDir + "/TerrainLitTemplate.mat"; // Материал-шаблон URP TerrainLit в Resources (гарантирует включение шейдера в билд).

        // Все ли 16 тайлов Terrain на месте (и корректны ли ссылки на слои).
        public static bool HasAllAssets()
        {
            for (int cz = 0; cz < PlanetTerrain.TerrainTilesZ; cz++) // По Z.
            {
                for (int cx = 0; cx < PlanetTerrain.TerrainTilesX; cx++) // По X.
                {
                    TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>($"{TileDir}/TerrainTile_{cx}_{cz}.asset"); // Тайл.
                    if (td == null || td.heightmapResolution != PlanetTerrain.TerrainHeightmapRes || td.terrainLayers == null || td.terrainLayers.Length != LunarTerrainBuilder.LayerCount) return false; // Нет/битый.
                }
            }
            return true; // Все на месте.
        }

        // Гарантирует наличие запечённого Terrain (если ассетов нет — запекает; при наличии — ничего не делает).
        public static void EnsureAssets()
        {
            EnsureFolders(); // Папки.
            EnsureTemplateMaterial(); // Материал-шаблон URP TerrainLit в Resources + шейдер в Always Included Shaders (для билда).
            if (HasAllAssets()) return; // Уже запечено (быстрый путь, ~10 мс).
            Debug.Log("[LunarVan] Terrain assets missing — baking 16 tiles of Unity Terrain (2000×8000 м, 513×513, 6 layers)..."); // Лог.
            PlanetTerrain.BakeTerrainToAssets(TerrainDir, 1969, Color.white); // Запекаем эталонный рельеф (сид 1969, Луна).
        }

        // Принудительное перезапекание Terrain (меню Unity: Lunar Board → Пересобрать ассеты Terrain).
        [MenuItem("Lunar Board/Пересобрать ассеты Terrain (Шаг 1)")]
        public static void ForceBake()
        {
            EnsureFolders(); // Папки.
            EnsureTemplateMaterial(); // Материал-шаблон + шейдер в Always Included Shaders.
            PlanetTerrain.BakeTerrainToAssets(TerrainDir, 1969, Color.white); // Запекаем заново.
        }

        // Создаёт/обновляет материал-шаблон URP TerrainLit в Resources и добавляет шейдер в Always Included Shaders
        // (иначе в Windows-билде Shader.Find("Universal Render Pipeline/Terrain/Lit") вернул бы null и Terrain был бы розовым).
        static void EnsureTemplateMaterial()
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Terrain/Lit"); // URP TerrainLit.
            if (sh == null) sh = Shader.Find("Nature/Terrain/Standard"); // Запасной встроенный.
            if (sh == null) { Debug.LogWarning("[LunarVan] TerrainLit shader not found — Terrain template material skipped"); return; } // Нет шейдера.
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(TemplateMaterialPath); // Существующий материал.
            if (mat == null) { mat = new Material(sh) { name = "TerrainLitTemplate" }; AssetDatabase.CreateAsset(mat, TemplateMaterialPath); Debug.Log("[LunarVan] TerrainLitTemplate.mat создан: " + TemplateMaterialPath); } // Создаём.
            else if (mat.shader != sh) { mat.shader = sh; EditorUtility.SetDirty(mat); } // Обновляем шейдер.
            EnsureAlwaysIncluded(sh); // Шейдер в Always Included Shaders.
            AssetDatabase.SaveAssets(); // На диск.
        }

        // Добавляет шейдер (и его зависимости) в GraphicsSettings → Always Included Shaders.
        static void EnsureAlwaysIncluded(Shader sh)
        {
            UnityEngine.Object gs = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>("ProjectSettings/GraphicsSettings.asset"); // Ассет настроек графики.
            if (gs == null) return; // Нет доступа.
            SerializedObject so = new SerializedObject(gs); // Сериализованное представление.
            SerializedProperty list = so.FindProperty("m_AlwaysIncludedShaders"); // Список.
            if (list == null || !list.isArray) return; // Нестандартный формат.
            for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == sh) return; // Уже включён.
            list.InsertArrayElementAtIndex(list.arraySize); // Добавляем в конец.
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = sh; // Ссылка на шейдер.
            so.ApplyModifiedPropertiesWithoutUndo(); // Применяем.
        }

        // Создаёт папки Terrain/Tiles, Terrain/Layers, Terrain/Textures.
        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources"); // Resources.
            if (!AssetDatabase.IsValidFolder("Assets/Resources/Prototype")) AssetDatabase.CreateFolder("Assets/Resources", "Prototype"); // Prototype.
            if (!AssetDatabase.IsValidFolder(TerrainDir)) AssetDatabase.CreateFolder("Assets/Resources/Prototype", "Terrain"); // Terrain.
            if (!AssetDatabase.IsValidFolder(TileDir)) AssetDatabase.CreateFolder(TerrainDir, "Tiles"); // Тайлы.
            if (!AssetDatabase.IsValidFolder(LayerDir)) AssetDatabase.CreateFolder(TerrainDir, "Layers"); // Слои.
            if (!AssetDatabase.IsValidFolder(TextureDir)) AssetDatabase.CreateFolder(TerrainDir, "Textures"); // Текстуры.
        }
    }
}
