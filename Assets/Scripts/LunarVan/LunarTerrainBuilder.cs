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
            public Texture2D[] Normals; // v0.59: Normal Map слоёв (PBR-рельеф).
            public Texture2D[] Masks; // v0.59: Metallic/Smoothness/AO маски слоёв.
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

        // Создаёт 6 слоёв Terrain с PBR-текстурами (v0.59: бесшовные Albedo + Normal + Mask, 512×512 в рантайм-фолбэке; 1024×1024 в Editor-ассетах).
        public static LayerSet CreateLayers(int seed, Color tint)
        {
            LayerSpec[] specs = LayerSpecs(); // Спецификации слоёв.
            LayerSet set = new LayerSet { Layers = new TerrainLayer[LayerCount], Textures = new Texture2D[LayerCount], Normals = new Texture2D[LayerCount], Masks = new Texture2D[LayerCount] }; // Результат.
            for (int i = 0; i < LayerCount; i++) // По слоям.
            {
                LayerSpec sp = specs[i]; // Описание.
                Texture2D tex, nrm, msk; MakeLayerPbr(seed, i, sp, tint, 512, out tex, out nrm, out msk); // PBR-набор слоя.
                TerrainLayer layer = new TerrainLayer { name = "Lunar_" + sp.Name, diffuseTexture = tex, normalMapTexture = nrm, tileSize = new Vector2(sp.TileSize, sp.TileSize), tileOffset = Vector2.zero, metallic = 0f, smoothness = sp.Smoothness, normalScale = 1.25f }; // Слой.
                if (layer.maskMapTexture != null) layer.maskMapTexture = msk; // Маска (если свойство доступно).
                layer.diffuseRemapMin = Vector4.zero; layer.diffuseRemapMax = Vector4.one; // Без дополнительного ремапа цвета.
                set.Layers[i] = layer; set.Textures[i] = tex; set.Normals[i] = nrm; set.Masks[i] = msk; // Запоминаем.
            }
            return set; // Готово.
        }

        // v0.63: тайлящееся поле гальки/гравия (клеточный Воронои-подобный шум): возвращает высоту купола 0..1 и тон камня.
        static float TilePebble(float u, float v, int cells, int seed, out float tone)
        {
            float fx = u * cells, fy = v * cells; // Координаты в клетках.
            int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy); // Текущая клетка.
            float best = 0f; float bt = 0.5f; // Лучший камень в окрестности 3×3.
            for (int oy = -1; oy <= 1; oy++) for (int ox = -1; ox <= 1; ox++) // Соседние клетки — бесшовно через заворот хэша.
            {
                int gx = ix + ox, gy = iy + oy; // Координаты клетки-соседа.
                int wx = ((gx % cells) + cells) % cells, wy = ((gy % cells) + cells) % cells; // Заворот.
                float h1 = PerlinNoise.Hash01(wx, wy, seed), h2 = PerlinNoise.Hash01(wx, wy, seed + 17); // Смещение центра камня.
                float h3 = PerlinNoise.Hash01(wx, wy, seed + 43), h4 = PerlinNoise.Hash01(wx, wy, seed + 71); // Размер и плотность.
                if (h4 < 0.26f) continue; // Часть клеток пустая — разреженная россыпь.
                float px = gx + 0.16f + 0.68f * h1, py = gy + 0.16f + 0.68f * h2; // Центр камня.
                float dx = fx - px, dy = fy - py; float d2 = dx * dx + dy * dy; // Смещение.
                float rad = 0.11f + 0.27f * h3; // Радиус камня в клетках.
                if (d2 >= rad * rad) continue; // Вне камня.
                float t = Mathf.Sqrt(d2) / rad; float dome = 1f - t * t; // Округлый купол с чёткой кромкой.
                if (dome > best) { best = dome; bt = PerlinNoise.Hash01(wx, wy, seed + 97); } // Лучший камень.
            }
            tone = bt; return best; // Готово.
        }

        // v0.63: тайлящееся клеточное поле трещиноватой породы: возвращает расстояние до границы между блоками (мало = трещина) и тон блока.
        static float TileCellEdge(float u, float v, int cells, int seed, out float tone)
        {
            float fx = u * cells, fy = v * cells; // Координаты в клетках.
            int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy); // Текущая клетка.
            float f1 = 1e9f, f2 = 1e9f; float bt = 0.5f; // Две ближайшие точки-центра блоков.
            for (int oy = -1; oy <= 1; oy++) for (int ox = -1; ox <= 1; ox++)
            {
                int gx = ix + ox, gy = iy + oy; // Клетка-сосед.
                int wx = ((gx % cells) + cells) % cells, wy = ((gy % cells) + cells) % cells; // Заворот для бесшовности.
                float h1 = PerlinNoise.Hash01(wx, wy, seed), h2 = PerlinNoise.Hash01(wx, wy, seed + 29); // Джиттер центра.
                float px = gx + 0.12f + 0.76f * h1, py = gy + 0.12f + 0.76f * h2; // Центр блока.
                float dx = fx - px, dy = fy - py; float d = Mathf.Sqrt(dx * dx + dy * dy); // Расстояние до центра.
                if (d < f1) { f2 = f1; f1 = d; bt = PerlinNoise.Hash01(wx, wy, seed + 53); } else if (d < f2) f2 = d; // Ближайшие два.
            }
            tone = bt; return f2 - f1; // F2−F1: 0 на границе трещины, растёт к центру блока.
        }

        // v0.59 / v0.63: бесшовная PBR-генерация слоя реголита (1024×1024): Albedo (живая палитра), Normal Map (рельеф гальки/трещин/колей),
        // Mask Map (R=metallic, G=AO, A=smoothness). Слои: реголит с галькой, светлая пыль плато, тёмная пыль низин, трещиноватый базальт,
        // грубые выбросы кратеров и укатанная колёсная грунтовка с двойной колеёй и протектором.
        static void MakeLayerPbr(int seed, int index, LayerSpec sp, Color tint, int N, out Texture2D albedo, out Texture2D normal, out Texture2D mask)
        {
            int s = seed * 7919 + index * 104729 + 31; // Сид слоя.
            Color dark = sp.Dark * tint, light = sp.Light * tint, accent = sp.Accent * tint; dark.a = 1f; light.a = 1f; accent.a = 1f; // Палитра с оттенком планеты.
            Color warm = new Color(0.44f, 0.27f, 0.18f) * tint; warm.a = 1f; // Тёплые ржавые прожилки скал.
            float[] H = new float[N * N]; Color[] px = new Color[N * N]; float[] metal = new float[N * N]; float[] smooth = new float[N * N]; float[] ao = new float[N * N]; // Буферы карт.
            int pebbleCells = index == LayerTrack ? 24 : (index == LayerScarp ? 22 : 38); // Ячейки крупной гальки.
            int gravelCells = index == LayerScarp ? 64 : 96; // Ячейки мелкого гравия.
            float pebbleAmt = index == LayerCraterRim ? 0.72f : (index == LayerScarp ? 0.60f : (index == LayerBase ? 0.52f : (index == LayerTrack ? 0.30f : (index == LayerLowland ? 0.20f : 0.28f)))); // Плотность каменной крошки (умеренная, без «соли-перца» вдали).
            for (int y = 0; y < N; y++) // По Y.
            {
                float v = (y + 0.5f) / N; // 0..1.
                for (int x = 0; x < N; x++) // По X.
                {
                    float u = (x + 0.5f) / N; int idx = y * N + x; // Координаты/индекс.
                    float n1 = PerlinNoise.TileableFbm(u, v, 4, 4, 0.5f, s); // Крупные пятна.
                    float n2 = PerlinNoise.TileableFbm(u, v, 12, 3, 0.5f, s + 333); // Средняя фактура.
                    float n3 = PerlinNoise.TileableFbm(u, v, 40, 2, 0.5f, s + 777); // Мелкая крошка.
                    float n4 = PerlinNoise.TileableFbm(u, v, 96, 2, 0.5f, s + 1777); // Микрозерно.
                    float k = Mathf.Clamp01((n1 * 0.36f + n2 * 0.28f + n3 * 0.22f + n4 * 0.14f - 0.5f) * 1.65f + 0.5f); // Контраст.
                    Color c = Color.Lerp(dark, light, k); // Базовый градиент.
                    float h = n1 * 0.30f + n2 * 0.26f + n3 * 0.24f + n4 * 0.20f; // Высота для Normal/AO.
                    if (n2 < 0.35f) { c *= 0.82f; h -= 0.045f; } // Тёмные микровпадины.
                    else if (n2 > 0.68f) c = Color.Lerp(c, light, 0.26f); // Светлые пыльные пятна.
                    float smoothMod = 0f; float rutMask = 0f; // Локальные поправки гладкости/колеи.
                    if (index == LayerScarp) // Трещиноватая скальная порода: блоки, слоистая слоистость, тёмные трещины, ржавые прожилки.
                    {
                        float toneC; float edge = TileCellEdge(u, v, 9, s + 1201, out toneC); // Блочная сетка трещин.
                        float frac = 1f - LunarMath.Smooth(0.012f, 0.065f, edge); // Трещины по границам блоков.
                        float blocks = LunarMath.Smooth(0.02f, 0.11f, edge); // Тело блока.
                        float strata = 0.5f + 0.5f * Mathf.Sin((v * 7f + (n1 - 0.5f) * 0.85f) * Mathf.PI * 2f); // Слои породы.
                        float strata2 = 0.5f + 0.5f * Mathf.Sin((v * 19f + (n2 - 0.5f) * 0.45f) * Mathf.PI * 2f); // Тонкая слоистость.
                        c = Color.Lerp(c, Color.Lerp(dark * 0.72f, light * 1.08f, 0.65f * strata + 0.35f * strata2), 0.42f); // Полосы.
                        c *= 0.80f + 0.28f * blocks; // Объём блоков.
                        c = Color.Lerp(c, dark * 0.30f, frac * 0.88f); // Тёмные трещины.
                        float vein = LunarMath.Smooth(0.60f, 0.78f, PerlinNoise.TileableFbm(u, v, 5, 2, 0.5f, s + 911)); // Ржавые прожилки.
                        c = Color.Lerp(c, warm, vein * 0.62f);
                        h = h * 0.54f + 0.28f + 0.24f * blocks + 0.10f * strata + 0.04f * strata2 - 0.24f * frac; // Рельеф: блоки, слои, трещины.
                        smoothMod = -0.035f * frac - 0.02f * (1f - blocks);
                    }
                    else if (index == LayerLowland) // Тёмная пыль низин: мягкие волны-дюны и редкие усохшие трещинки.
                    {
                        float ripple = 0.5f + 0.5f * Mathf.Sin((v * 9f + (n1 - 0.5f) * 0.5f) * Mathf.PI * 2f); // Пыльные волны (целая частота — бесшовно).
                        h += (ripple - 0.5f) * 0.045f; c = Color.Lerp(c, light * 0.88f, ripple * 0.14f);
                        float toneC; float edge = TileCellEdge(u, v, 6, s + 1301, out toneC); // Редкие трещинки усохшего грунта.
                        float dry = (1f - LunarMath.Smooth(0.006f, 0.04f, edge)) * (0.30f + 0.70f * LunarMath.Smooth(0.42f, 0.64f, n1));
                        c = Color.Lerp(c, dark * 0.45f, dry * 0.55f); h -= dry * 0.05f;
                    }
                    else if (index == LayerTrack) // Укатанная колейная грунтовка: две продавленные колеи, гребень между ними, протектор и сухая пыль по краям.
                    {
                        float ru = Mathf.Abs(((u * 2f) % 1f) - 0.5f); // Периодическое расстояние до оси колеи (0 — колея, 0.5 — гребень между колеями).
                        float rut = Mathf.Exp(-(ru / 0.050f) * (ru / 0.050f)); // Продавленная колея.
                        float crown = Mathf.Exp(-((ru - 0.5f) / 0.14f) * ((ru - 0.5f) / 0.14f)); // Пыльный гребень между колеями.
                        float tread = Mathf.Sin((v * 24f + ru * 2.2f) * Mathf.PI * 2f); // Чёткий протектор/рёбра в колее (целая частота — бесшовно).
                        h = 0.28f + h * 0.38f + 0.10f * crown - 0.26f * rut + 0.055f * tread * rut; // Рельеф колеи.
                        c = Color.Lerp(c, dark * 0.64f, rut * 0.80f); // Уплотнённая тёмная колея.
                        c = Color.Lerp(c, light * 1.04f, LunarMath.Smooth(0.17f, 0.36f, ru) * 0.30f); // Сухая светлая пыль по краям/гребню.
                        smoothMod = -0.025f * rut + 0.015f * (1f - rut); rutMask = rut;
                    }
                    if (sp.WarmPatches) { float wp = LunarMath.Smooth(0.62f, 0.80f, n1); c = Color.Lerp(c, warm, wp * 0.30f); } // Тёплые пятна скал.
                    // --- Галька и гравий (живая зернистая фактура вблизи под колёсами и ногами) ---
                    float pebAmt = pebbleAmt * (1f - 0.78f * rutMask); // В колее камни вдавлены/занесены.
                    float toneP; float peb = TilePebble(u, v, pebbleCells, s + 2001, out toneP);
                    if (peb > 0f) { c = Color.Lerp(c, Color.Lerp(dark * 0.86f, light * 1.08f, 0.35f + 0.55f * toneP), Mathf.Clamp01(peb * pebAmt * 0.50f)); h += peb * 0.12f * (0.45f + 0.55f * pebAmt); }
                    float toneG; float grav = TilePebble(u, v, gravelCells, s + 2501, out toneG);
                    if (grav > 0f) { c = Color.Lerp(c, Color.Lerp(dark * 0.92f, light * 1.06f, toneG), Mathf.Clamp01(grav * pebAmt * 0.22f)); h += grav * 0.045f * (0.45f + 0.55f * pebAmt); }
                    float grain = PerlinNoise.Hash01(x, y, s + 99); // Зерно/крупинка.
                    float mVal = 0f; // Металличность (реголит — диэлектрик; редкие минеральные крупинки чуть металлические).
                    if (grain > 1f - sp.AccentChance) { c = Color.Lerp(c, accent, 0.82f); mVal = 0.25f; h += 0.04f; } // Редкая яркая крупинка (минерал/лёд).
                    else if (grain < sp.AccentChance * 0.8f) { c *= 0.72f; h -= 0.05f; } // Тёмная пора.
                    else c *= 0.92f + grain * 0.16f; // Лёгкая зернистость.
                    c *= 0.88f + n4 * 0.24f; // Микро-вариация альбедо (пыль/крупа).
                    c.a = 1f; px[idx] = c; H[idx] = h; metal[idx] = mVal; smooth[idx] = Mathf.Clamp01(sp.Smoothness + (n3 - 0.5f) * 0.06f + smoothMod); // Пишем.
                }
            }
            // --- Normal Map из карты высот (центральные разности с заворачиванием — бесшовно) и AO из впадин ---
            Color[] npx = new Color[N * N]; Color[] mpx = new Color[N * N]; float strength = (index == LayerScarp || index == LayerTrack) ? 8.4f : 6.6f; // Сила нормалей (рельеф гальки/трещин/колей; мягче на дальних планах).
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                int xm = (x + N - 1) % N, xp = (x + 1) % N, ym = (y + N - 1) % N, yp = (y + 1) % N; // Соседи с обёрткой.
                float dx = (H[y * N + xp] - H[y * N + xm]) * strength, dy = (H[yp * N + x] - H[ym * N + x]) * strength; // Градиенты.
                Vector3 n = new Vector3(-dx, -dy, 1f).normalized; npx[y * N + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f); // Кодируем нормаль.
                // AO: насколько точка ниже среднего окружения (впадины/трещины/границы гальки темнее).
                float avg = (H[y * N + xp] + H[y * N + xm] + H[yp * N + x] + H[ym * N + x] + H[(ym) * N + xm] + H[(yp) * N + xp] + H[ym * N + xp] + H[yp * N + xm]) * 0.125f; // Среднее 8 соседей.
                float occ = Mathf.Clamp01(0.88f + (H[y * N + x] - avg) * 5.0f + (H[y * N + x] - 0.32f) * 0.18f); // AO 0..1.
                mpx[y * N + x] = new Color(metal[y * N + x], occ, 0f, smooth[y * N + x]); // R=metallic, G=AO, A=smoothness.
            }
            albedo = new Texture2D(N, N, TextureFormat.RGB24, true) { name = "LunarLayer_" + sp.Name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 }; // Альбедо.
            albedo.SetPixels(px); albedo.Apply(true); // Применяем.
            normal = new Texture2D(N, N, TextureFormat.RGB24, true, true) { name = "LunarLayer_" + sp.Name + "_Normal", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 }; // Нормаль (линейная).
            normal.SetPixels(npx); normal.Apply(true); // Применяем.
            mask = new Texture2D(N, N, TextureFormat.RGBA32, true, true) { name = "LunarLayer_" + sp.Name + "_Mask", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 4 }; // Маска (линейная).
            mask.SetPixels(mpx); mask.Apply(true); // Применяем.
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
            if (set.Normals != null) for (int i = 0; i < set.Normals.Length; i++) if (set.Normals[i] != null) { if (play) Object.Destroy(set.Normals[i]); else Object.DestroyImmediate(set.Normals[i]); } // v0.59: нормали.
            if (set.Masks != null) for (int i = 0; i < set.Masks.Length; i++) if (set.Masks[i] != null) { if (play) Object.Destroy(set.Masks[i]); else Object.DestroyImmediate(set.Masks[i]); } // v0.59: маски.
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
            LayerSet set = new LayerSet { Layers = new TerrainLayer[LayerCount], Textures = new Texture2D[LayerCount], Normals = new Texture2D[LayerCount], Masks = new Texture2D[LayerCount] }; // Результат.
            const int N = 1024; // v0.59: полноценные PBR-текстуры слоёв 1024×1024 (Albedo + Normal + Mask).
            for (int i = 0; i < LayerCount; i++) // По слоям.
            {
                LayerSpec sp = specs[i]; // Описание.
                Texture2D tex, nrm, msk; MakeLayerPbr(seed, i, sp, tint, N, out tex, out nrm, out msk); // Бесшовные PBR-карты слоя.
                tex.name = "LunarTex_" + sp.Name; nrm.name = "LunarTex_" + sp.Name + "_Normal"; msk.name = "LunarTex_" + sp.Name + "_Mask"; // Имена ассетов.
                string texPath = texDir + "/LunarTex_" + sp.Name + ".asset", nrmPath = texDir + "/LunarTex_" + sp.Name + "_Normal.asset", mskPath = texDir + "/LunarTex_" + sp.Name + "_Mask.asset"; // Пути.
                UnityEditor.AssetDatabase.DeleteAsset(texPath); UnityEditor.AssetDatabase.DeleteAsset(nrmPath); UnityEditor.AssetDatabase.DeleteAsset(mskPath); // Перезапись.
                UnityEditor.AssetDatabase.CreateAsset(tex, texPath); UnityEditor.AssetDatabase.CreateAsset(nrm, nrmPath); UnityEditor.AssetDatabase.CreateAsset(msk, mskPath); // Сохраняем текстуры.
                TerrainLayer layer = new TerrainLayer { name = "Lunar_" + sp.Name, diffuseTexture = tex, normalMapTexture = nrm, tileSize = new Vector2(sp.TileSize, sp.TileSize), tileOffset = Vector2.zero, metallic = 0f, smoothness = sp.Smoothness, normalScale = 1.25f }; // Слой с Normal Map.
                if (layer.maskMapTexture != null) layer.maskMapTexture = msk; // Маска Metallic/Smoothness/AO.
                layer.diffuseRemapMin = Vector4.zero; layer.diffuseRemapMax = Vector4.one; // Без ремапа.
                string layerPath = layerDir + "/Lunar_" + sp.Name + ".terrainlayer"; // Путь слоя.
                UnityEditor.AssetDatabase.DeleteAsset(layerPath); // Перезапись.
                UnityEditor.AssetDatabase.CreateAsset(layer, layerPath); // Сохраняем слой.
                set.Layers[i] = layer; set.Textures[i] = tex; set.Normals[i] = nrm; set.Masks[i] = msk; // Запоминаем.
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
                // v0.63: палитра ближе к стилизованно-реалистичному лунному реголиту (серо-лавандовый с тёплыми/холодными вариациями), матовые поверхности.
                new LayerSpec { Name = "RegolithBase", TileSize = 12f, Smoothness = 0.04f, Dark = new Color(0.30f, 0.29f, 0.36f), Light = new Color(0.52f, 0.50f, 0.58f), Accent = new Color(0.72f, 0.78f, 0.84f), AccentChance = 0.003f, Cracks = false, WarmPatches = false }, // 0 База: зернистый реголит с галькой.
                new LayerSpec { Name = "HighlandDust", TileSize = 16f, Smoothness = 0.04f, Dark = new Color(0.60f, 0.59f, 0.64f), Light = new Color(0.87f, 0.85f, 0.88f), Accent = Color.white, AccentChance = 0.003f, Cracks = false, WarmPatches = false }, // 1 Плато/светлая пыль.
                new LayerSpec { Name = "LowlandMaria", TileSize = 14f, Smoothness = 0.07f, Dark = new Color(0.050f, 0.058f, 0.085f), Light = new Color(0.115f, 0.130f, 0.175f), Accent = new Color(0.25f, 0.55f, 0.68f), AccentChance = 0.0035f, Cracks = false, WarmPatches = false }, // 2 Низины: тёмная пыль.
                new LayerSpec { Name = "ScarpBasalt", TileSize = 10f, Smoothness = 0.08f, Dark = new Color(0.085f, 0.080f, 0.095f), Light = new Color(0.27f, 0.235f, 0.22f), Accent = new Color(0.45f, 0.29f, 0.20f), AccentChance = 0.004f, Cracks = true, WarmPatches = true }, // 3 Скалы: трещиноватый базальт.
                new LayerSpec { Name = "CraterEjecta", TileSize = 11f, Smoothness = 0.05f, Dark = new Color(0.62f, 0.60f, 0.56f), Light = new Color(0.93f, 0.90f, 0.83f), Accent = new Color(0.60f, 0.86f, 0.95f), AccentChance = 0.004f, Cracks = false, WarmPatches = false }, // 4 Валы кратеров: грубые выбросы.
                new LayerSpec { Name = "CompactedTrack", TileSize = 8f, Smoothness = 0.03f, Dark = new Color(0.17f, 0.165f, 0.19f), Light = new Color(0.31f, 0.295f, 0.32f), Accent = new Color(0.55f, 0.50f, 0.45f), AccentChance = 0.0025f, Cracks = false, WarmPatches = false } // 5 Колея: укатанная грунтовка с двойной колеёй и протектором.
            };
        }
    }
}
