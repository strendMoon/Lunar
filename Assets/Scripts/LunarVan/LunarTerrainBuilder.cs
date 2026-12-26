using UnityEngine; // Terrain, TerrainData, TerrainLayer, Texture2D, Color, Mathf.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Строитель Unity Terrain для шага 1 пересборки карты (v0.27): создаёт слои TerrainLayer с процедурными бесшовными
    /// текстурами инопланетно-лунного реголита (база, плато, низины, крутые склоны, валы кратеров, уплотнённая колея)
    /// и тайлы Terrain + стандартный TerrainCollider. Никаких плоских мешей дороги и декора здесь не создаётся.
    /// </summary>
    public static class LunarTerrainBuilder
    {
        // Индексы слоёв (порядок совпадает с альфа-каналами TerrainData).
        public const int LayerBase = 0; // Базовый реголит (лавандово-серый).
        public const int LayerHighland = 1; // Светлые плато/возвышенности.
        public const int LayerLowland = 2; // Тёмные индиговые низины и дно каньонов.
        public const int LayerScarp = 3; // Крутые скалистые склоны/уступы (тёмный базальт с ржавыми прожилками).
        public const int LayerCraterRim = 4; // Валы и выбросы ударных кратеров (светлый лунный камень).
        public const int LayerTrack = 5; // Уплотнённая грунтовая колея (впечена в альфамапу, без меша).
        public const int LayerCount = 6; // Всего слоёв.

        /// <summary>Набор созданных слоёв и текстур (нужно уничтожать при пересборке планеты).</summary>
        public class LayerSet
        {
            public TerrainLayer[] Layers; // Слои Terrain.
            public Texture2D[] Textures; // Диффузные текстуры слоёв.
        }

        static Material _terrainTemplate; // Общий материал TerrainLit (URP) для всех тайлов.

        // Возвращает материал TerrainLit URP (иначе стандартный Terrain-шейдер): без него Terrain, созданный скриптом, рисуется розовым.
        public static Material TerrainTemplate()
        {
            if (_terrainTemplate != null) return _terrainTemplate; // Уже создан.
            _terrainTemplate = Resources.Load<Material>("Prototype/Terrain/TerrainLitTemplate"); // Материал-шаблон из Resources (шейдер гарантированно в билде).
            if (_terrainTemplate != null) return _terrainTemplate; // Нашли.
            Shader sh = Shader.Find("Universal Render Pipeline/Terrain/Lit"); // URP TerrainLit.
            if (sh == null) sh = Shader.Find("Nature/Terrain/Standard"); // Запасной встроенный (на случай Built-in RP).
            if (sh != null) _terrainTemplate = new Material(sh) { name = "LunarTerrainLitTemplate" }; // Материал-шаблон.
            return _terrainTemplate; // Результат.
        }

        struct LayerSpec
        {
            public string Name; // Имя слоя.
            public float TileSize; // Размер тайла в метрах.
            public float Smoothness; // Глянец (лунный реголит — матовый).
            public Color Dark, Light, Accent; // Палитра (тёмный, светлый, акцент).
            public float AccentChance; // Доля акцентных крупинок.
            public bool Cracks; // Трещины/прожилки.
            public bool WarmPatches; // Тёплые ржавые пятна (скалы).
        }

        // Создаёт 6 слоёв Terrain с текстурами 256×256 (бесшовный Перлин).
        public static LayerSet CreateLayers(int seed, Color tint)
        {
            LayerSpec[] specs = LayerSpecs(); // Спецификации слоёв.
            LayerSet set = new LayerSet { Layers = new TerrainLayer[LayerCount], Textures = new Texture2D[LayerCount] }; // Результат.
            for (int i = 0; i < LayerCount; i++) // По слоям.
            {
                LayerSpec sp = specs[i]; // Описание.
                Texture2D tex = MakeTexture(seed, i, sp, tint); // Процедурная текстура.
                TerrainLayer layer = new TerrainLayer { name = "Lunar_" + sp.Name, diffuseTexture = tex, normalMapTexture = null, tileSize = new Vector2(sp.TileSize, sp.TileSize), tileOffset = Vector2.zero, metallic = 0f, smoothness = sp.Smoothness, normalScale = 0f }; // Слой.
                layer.diffuseRemapMin = Vector4.zero; layer.diffuseRemapMax = Vector4.one; // Без дополнительного ремапа цвета.
                set.Layers[i] = layer; set.Textures[i] = tex; // Запоминаем.
            }
            return set; // Готово.
        }

        // Генерирует бесшовную текстуру слоя 256×256 на тайлящемся Перлине.
        static Texture2D MakeTexture(int seed, int index, LayerSpec sp, Color tint)
        {
            const int N = 256; // Размер текстуры.
            Color[] px = new Color[N * N]; // Пиксели.
            int s = seed * 7919 + index * 104729 + 31; // Сид слоя.
            Color dark = sp.Dark * tint, light = sp.Light * tint, accent = sp.Accent * tint; // Палитра с оттенком планеты.
            dark.a = 1f; light.a = 1f; accent.a = 1f; // Непрозрачность.
            Color warm = new Color(0.46f, 0.29f, 0.20f) * tint; warm.a = 1f; // Тёплые ржавые прожилки скал.
            for (int y = 0; y < N; y++) // По Y.
            {
                float v = (y + 0.5f) / N; // 0..1.
                for (int x = 0; x < N; x++) // По X.
                {
                    float u = (x + 0.5f) / N; // 0..1.
                    float n1 = PerlinNoise.TileableFbm(u, v, 4, 4, 0.5f, s); // Крупные пятна.
                    float n2 = PerlinNoise.TileableFbm(u, v, 12, 3, 0.5f, s + 333); // Средняя фактура.
                    float n3 = PerlinNoise.TileableFbm(u, v, 40, 2, 0.5f, s + 777); // Мелкая крошка.
                    float k = Mathf.Clamp01((n1 * 0.52f + n2 * 0.30f + n3 * 0.18f - 0.5f) * 1.55f + 0.5f); // Контраст.
                    Color c = Color.Lerp(dark, light, k); // Базовый градиент.
                    if (n2 < 0.35f) c *= 0.84f; // Тёмные микровпадины.
                    else if (n2 > 0.68f) c = Color.Lerp(c, light, 0.25f); // Светлые пыльные пятна.
                    if (sp.Cracks) // Трещины и прожилки скалы.
                    {
                        float crack = 1f - LunarMath.Smooth(0.0f, 0.055f, Mathf.Abs(n2 - 0.5f)); // Тонкие тёмные трещины по изолинии.
                        c = Color.Lerp(c, dark * 0.45f, crack * 0.75f); // Затемняем трещины.
                        float vein = LunarMath.Smooth(0.60f, 0.76f, PerlinNoise.TileableFbm(u, v, 7, 2, 0.5f, s + 911)); // Ржавые прожилки.
                        c = Color.Lerp(c, warm, vein * 0.55f); // Тёплый акцент.
                    }
                    if (sp.WarmPatches) // Крупные тёплые пятна (для скал).
                    {
                        float wp = LunarMath.Smooth(0.62f, 0.80f, n1); // Пятно.
                        c = Color.Lerp(c, warm, wp * 0.35f);
                    }
                    float grain = PerlinNoise.Hash01(x, y, s + 99); // Зерно/крупинка.
                    if (grain > 1f - sp.AccentChance) c = Color.Lerp(c, accent, 0.8f); // Редкая яркая крупинка (минерал/лёд).
                    else if (grain < sp.AccentChance * 0.8f) c *= 0.76f; // Тёмная пора.
                    else c *= 0.94f + grain * 0.12f; // Лёгкая зернистость.
                    c.a = 1f; // Непрозрачно.
                    px[y * N + x] = c; // Пишем.
                }
            }
            Texture2D tex = new Texture2D(N, N, TextureFormat.RGB24, true) { name = "LunarLayer_" + sp.Name + "_" + seed, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 }; // Текстура.
            tex.SetPixels(px); tex.Apply(true); // Применяем с мип-уровнями.
            return tex; // Готово.
        }

        // Создаёт один тайл Unity Terrain со стандартным TerrainCollider (Static, слой Terrain).
        public static Terrain CreateTile(string name, Transform parent, Vector3 origin, float tileSize, float heightRange, int heightRes, int alphaRes, float[,] normalizedHeights, float[,,] alphamaps, LayerSet set, out TerrainData td)
        {
            GameObject go = new GameObject(name); // Объект тайла.
            go.transform.SetParent(parent, false); // В контейнер рельефа.
            go.transform.position = origin; // Мировая позиция (низ левого угла).
            go.layer = Layers.Terrain; // Слой земли (для физики/шагов/сканера).
            go.isStatic = true; // Неподвижный рельеф.
            td = new TerrainData { name = name + "_Data" }; // Данные рельефа.
            td.heightmapResolution = heightRes; // Разрешение карты высот (2^n + 1).
            td.size = new Vector3(tileSize, heightRange, tileSize); // Размер тайла в метрах.
            td.terrainLayers = set.Layers; // Слои (до альфамап).
            td.alphamapResolution = alphaRes; // Разрешение альфамапы.
            td.SetHeights(0, 0, normalizedHeights); // Высоты (нормированные 0..1).
            td.SetAlphamaps(0, 0, alphamaps); // Веса слоёв.
            td.SetBaseMapDirty(); // Обновить базовую карту.
            Terrain t = go.AddComponent<Terrain>(); // Компонент Terrain.
            t.terrainData = td; // Привязка данных.
            t.materialTemplate = TerrainTemplate(); // URP TerrainLit материал (иначе розовый).
            t.heightmapPixelError = 5f; // Баланс детализации и производительности.
            t.basemapDistance = 1600f; // Дальность базовой текстуры.
            t.drawTreesAndFoliage = false; // Деревьев/деталей нет (шаг 1 — только рельеф).
            t.shadowCastingMode = ShadowCastingMode.On; // Отбрасывает тени (склоны/каньоны).
            t.allowAutoConnect = true; // Автосшивание соседей.
            TerrainCollider tc = go.GetComponent<TerrainCollider>(); // Стандартный оптимизированный коллайдер рельефа.
            if (tc == null) tc = go.AddComponent<TerrainCollider>(); // Добавляем, если не создался автоматически.
            tc.terrainData = td; tc.enabled = true; // Привязка данных коллайдера.
            return t; // Готово.
        }

        // Уничтожает слои и текстуры (при пересборке планеты).
        public static void DestroyLayers(LayerSet set)
        {
            if (set == null) return; // Нет набора.
            bool play = Application.isPlaying; // Режим.
            if (set.Layers != null) for (int i = 0; i < set.Layers.Length; i++) if (set.Layers[i] != null) { if (play) Object.Destroy(set.Layers[i]); else Object.DestroyImmediate(set.Layers[i]); } // Слои.
            if (set.Textures != null) for (int i = 0; i < set.Textures.Length; i++) if (set.Textures[i] != null) { if (play) Object.Destroy(set.Textures[i]); else Object.DestroyImmediate(set.Textures[i]); } // Текстуры.
        }

#if UNITY_EDITOR
        // --- Запекание ассетов Terrain в редакторе (Editor setup): текстуры слоёв, TerrainLayer и TerrainData сохраняются в проект,
        // чтобы в рантайме Terrain загружался мгновенно (без 90-секундной генерации 4 млн высот). ---
        public static LayerSet CreateLayersAssets(string terrainDir, int seed, Color tint)
        {
            string texDir = terrainDir + "/Textures", layerDir = terrainDir + "/Layers"; // Подпапки.
            if (!UnityEditor.AssetDatabase.IsValidFolder(terrainDir)) UnityEditor.AssetDatabase.CreateFolder(System.IO.Path.GetDirectoryName(terrainDir).Replace('\\', '/'), System.IO.Path.GetFileName(terrainDir)); // Папка Terrain.
            if (!UnityEditor.AssetDatabase.IsValidFolder(texDir)) UnityEditor.AssetDatabase.CreateFolder(terrainDir, "Textures"); // Текстуры.
            if (!UnityEditor.AssetDatabase.IsValidFolder(layerDir)) UnityEditor.AssetDatabase.CreateFolder(terrainDir, "Layers"); // Слои.
            LayerSpec[] specs = LayerSpecs(); // Те же 6 спецификаций, что и в рантайме.
            LayerSet set = new LayerSet { Layers = new TerrainLayer[LayerCount], Textures = new Texture2D[LayerCount] }; // Результат.
            for (int i = 0; i < LayerCount; i++) // По слоям.
            {
                LayerSpec sp = specs[i]; // Описание.
                Texture2D tex = MakeTexture(seed, i, sp, tint); // Процедурная текстура 256×256.
                tex.name = "LunarTex_" + sp.Name; // Имя ассета.
                string texPath = texDir + "/LunarTex_" + sp.Name + ".asset"; // Путь текстуры.
                UnityEditor.AssetDatabase.DeleteAsset(texPath); // Перезапись.
                UnityEditor.AssetDatabase.CreateAsset(tex, texPath); // Сохраняем текстуру.
                TerrainLayer layer = new TerrainLayer { name = "Lunar_" + sp.Name, diffuseTexture = tex, normalMapTexture = null, tileSize = new Vector2(sp.TileSize, sp.TileSize), tileOffset = Vector2.zero, metallic = 0f, smoothness = sp.Smoothness, normalScale = 0f }; // Слой.
                layer.diffuseRemapMin = Vector4.zero; layer.diffuseRemapMax = Vector4.one; // Без ремапа.
                string layerPath = layerDir + "/Lunar_" + sp.Name + ".terrainlayer"; // Путь слоя.
                UnityEditor.AssetDatabase.DeleteAsset(layerPath); // Перезапись.
                UnityEditor.AssetDatabase.CreateAsset(layer, layerPath); // Сохраняем слой.
                set.Layers[i] = layer; set.Textures[i] = tex; // Запоминаем.
            }
            UnityEditor.AssetDatabase.SaveAssets(); // На диск.
            return set; // Готово.
        }

        // Сохраняет TerrainData тайла как ассет (высоты/альфамапы/ссылки на слои) без создания GameObject.
        public static TerrainData CreateTileAsset(string assetPath, float tileSize, float heightRange, int heightRes, int alphaRes, float[,] normalizedHeights, float[,,] alphamaps, LayerSet set)
        {
            TerrainData td = new TerrainData(); // Данные рельефа.
            td.name = System.IO.Path.GetFileNameWithoutExtension(assetPath); // Имя.
            UnityEditor.AssetDatabase.DeleteAsset(assetPath); // Перезапись.
            UnityEditor.AssetDatabase.CreateAsset(td, assetPath); // Сначала сохраняем ассет, чтобы высоты/альфамапы записались в него.
            td.heightmapResolution = heightRes; // Разрешение высот.
            td.size = new Vector3(tileSize, heightRange, tileSize); // Размер.
            td.terrainLayers = set.Layers; // Слои.
            td.alphamapResolution = alphaRes; // Альфамапа.
            td.SetHeights(0, 0, normalizedHeights); // Высоты.
            td.SetAlphamaps(0, 0, alphamaps); // Веса слоёв.
            td.SetBaseMapDirty(); // Базовая карта.
            UnityEditor.EditorUtility.SetDirty(td); // Помечаем изменённым.
            return td; // Готово.
        }
#endif

        // Те же 6 спецификаций слоёв (общие для рантайма и запекания).
        static LayerSpec[] LayerSpecs()
        {
            return new[]
            {
                new LayerSpec { Name = "RegolithBase", TileSize = 14f, Smoothness = 0.08f, Dark = new Color(0.35f, 0.33f, 0.50f), Light = new Color(0.55f, 0.52f, 0.70f), Accent = new Color(0.62f, 0.95f, 1.0f), AccentChance = 0.0022f, Cracks = false, WarmPatches = false }, // 0 База.
                new LayerSpec { Name = "HighlandDust", TileSize = 18f, Smoothness = 0.06f, Dark = new Color(0.68f, 0.64f, 0.82f), Light = new Color(0.89f, 0.85f, 0.95f), Accent = Color.white, AccentChance = 0.003f, Cracks = false, WarmPatches = false }, // 1 Плато.
                new LayerSpec { Name = "LowlandMaria", TileSize = 16f, Smoothness = 0.10f, Dark = new Color(0.055f, 0.070f, 0.17f), Light = new Color(0.125f, 0.155f, 0.33f), Accent = new Color(0.30f, 0.80f, 0.92f), AccentChance = 0.005f, Cracks = false, WarmPatches = false }, // 2 Низины.
                new LayerSpec { Name = "ScarpBasalt", TileSize = 11f, Smoothness = 0.12f, Dark = new Color(0.12f, 0.095f, 0.21f), Light = new Color(0.30f, 0.21f, 0.29f), Accent = new Color(0.46f, 0.29f, 0.20f), AccentChance = 0.004f, Cracks = true, WarmPatches = true }, // 3 Скалы/уступы.
                new LayerSpec { Name = "CraterEjecta", TileSize = 13f, Smoothness = 0.07f, Dark = new Color(0.70f, 0.66f, 0.60f), Light = new Color(0.93f, 0.89f, 0.80f), Accent = new Color(0.55f, 0.88f, 1.0f), AccentChance = 0.004f, Cracks = false, WarmPatches = false }, // 4 Валы кратеров.
                new LayerSpec { Name = "CompactedTrack", TileSize = 9f, Smoothness = 0.05f, Dark = new Color(0.235f, 0.215f, 0.32f), Light = new Color(0.35f, 0.315f, 0.43f), Accent = new Color(0.52f, 0.48f, 0.66f), AccentChance = 0.003f, Cracks = false, WarmPatches = false } // 5 Колея.
            };
        }
    }
}
