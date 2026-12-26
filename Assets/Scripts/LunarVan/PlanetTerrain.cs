using System.Collections.Generic; // Списки, словари, очереди.
using UnityEngine; // Unity API.
using UnityEngine.Rendering; // ShadowCastingMode, IndexFormat.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Большая плоская фантазийная Луна: протяжённый маршрут 8000 м (8 биом-секций по 4 биомам), плато, каньоны, гребни, кратеры и потоковые чанки вокруг игрока.
    /// Класс не является MonoBehaviour: его создаёт и обновляет WorldBootstrap. Нормаль мира везде Vector3.up.
    /// </summary>
    public class PlanetTerrain
    {
        // --- Публичные настройки/данные ---
        public Vector3 Center = Vector3.zero; // Не используется в плоском мире, оставлен для совместимости.
        public float Radius = 2400f; // Справочный радиус Луны (в плоской геометрии не применяется).
        public int Seed = 1969; // Сид генерации: рельеф, кратеры и маршрут.
        public float RouteLength = 8000f; // Длина большого маршрута в метрах (8 км, шаг точек 4 м).
        public Transform ChunksRoot; // Родитель всех чанков.
        public Material TerrainMaterial; // Материал поверхности (фантазийный реголит с процедурной текстурой).
        public Material RoadMaterial; // Материал дороги.

        // --- Данные маршрута (заполняются BuildRoute) ---
        public Vector3[] RouteDirs; // Нормаль плоскости в каждой точке (всегда Vector3.up) — совместимость.
        public Vector3[] RoutePoints; // Точки маршрута в плане (X, 0, Z).
        public float[] RouteRadii; // Высота дороги (Y) в каждой точке.
        public float[] RouteArc; // Пройденное расстояние вдоль маршрута.
        public float RouteActualLength; // Фактическая длина маршрута.

        // --- Настройки Unity Terrain (v0.27, шаг 1 пересборки карты): единый масштабный рельеф 2000×8000 м ---
        public const float TerrainXMin = -1000f; // Левый край карты (X).
        public const float TerrainZMin = -500f; // Задний край карты (Z).
        public const float TerrainSizeX = 2000f; // Ширина карты (X).
        public const float TerrainSizeZ = 8000f; // Длина карты (Z) — под маршрут ~8000 м и экспедицию ~1,5 часа.
        public const float TerrainTileSize = 1000f; // Сторона одного тайла Terrain (м).
        public const int TerrainTilesX = 2; // Тайлов по X.
        public const int TerrainTilesZ = 8; // Тайлов по Z (всего 16 тайлов 1000×1000 м).
        public const int TerrainHeightmapRes = 513; // Разрешение карты высот тайла (шаг ~1,95 м).
        public const int TerrainAlphamapRes = 512; // Разрешение альфамапы слоёв тайла (шаг ~1,95 м — плавные края колеи без «ребристости»).
        public const float TerrainBaseY = -150f; // Нижняя граница высот Terrain.
        public const float TerrainHeightRange = 525f; // Диапазон высот Terrain (−150..+375 м с запасом под горные хребты периметра).
        public int TerrainTileCount => _terrains != null ? _terrains.Length : 0; // Число тайлов Terrain (для тестов/отладки).
        public Terrain[] Terrains => _terrains; // Тайлы Unity Terrain.
        public TerrainData[] TerrainDatas => _terrainDatas; // Данные тайлов Terrain.
        public TerrainLayer[] TerrainLayers => _layerSet != null ? _layerSet.Layers : null; // Слои реголита.
        public Transform TerrainRoot => _terrainRoot != null ? _terrainRoot.transform : null; // Контейнер тайлов Terrain.
        // Совместимость с прежним API качества окружения (визуальные радиусы; сам Terrain виден целиком на всех пресетах).
        float _lod1Radius = 320f; // Средняя зона (для совместимости).
        float _activeRadius = 640f; // Дальняя зона (для совместимости).
        int _lod1Res = 16; // Разрешение LOD1 (совместимость).
        int _lod2Res = 8; // Разрешение LOD2 (совместимость).
        bool _lod1Shadows; // Тени LOD1 (совместимость).
        public float ActiveRadiusNow => _activeRadius; // Текущая дальность рельефа (для тестов/отладки).
        public float Lod1RadiusNow => _lod1Radius; // Текущий радиус LOD1.
        public int Lod1ResNow => _lod1Res; // Текущее разрешение LOD1.
        public int Lod2ResNow => _lod2Res; // Текущее разрешение LOD2.
        const float StepMeters = 4f; // Шаг точек маршрута.
        public const float RoadShelfHalfWidth = 9.0f; // Полуширина плоской полки дороги: 18 м (широкая трасса под габариты броневика ~4,2 м + запас на разъезд и обочины).
        public const float RoadShoulderWidth = 14.0f; // Ширина плавного гауссова откоса обочин в каждую сторону (в 2,3 раза шире прежних 6 м — без «бортиков» и ступеней).
        public const float SafePadHalfWidth = 14.0f; // Полуширина безопасной площадки у чекпоинтов/почтоматов (плоская, на высоте дороги).
        const float SafePadCore = 8f; // Продольное ядро площадки: |s − s_чекпоинта| ≤ 8 м — плоско на всю ширину площадки.
        const float SafePadFade = 18f; // Плавный переход безопасной площадки вдоль трассы (8…18 м).
        const float RiftOpenHalf = 18f; // Полуширина раскрытия разлома вдоль трассы: внутри полку не выравниваем — под мостом зияет пропасть.
        const float TextureTile = 32f; // (совместимость) через сколько метров повторялась старая текстура реголита.
        const int RouteLayoutSeed = 1969; // Фиксированный сид планировки трассы/рельефа: запечённый Terrain (16 тайлов) всегда совпадает с маршрутом любой экспедиции.
        public const string TerrainResourcePath = "Prototype/Terrain"; // Папка Resources с запечёнными TerrainData/слоями (Assets/Resources/Prototype/Terrain).

        // --- Внутреннее состояние ---
        struct Crater { public Vector2 Center; public float Radius; public float Depth; } // Кратер в плане (X,Z).
        struct Plateau { public Vector2 Center; public float Radius; public float Top; } // Открытое плато: круг с абсолютной высотой вершины.
        struct Canyon { public Vector2[] Pts; public float HalfWidth; public float Depth; } // Каньон вдоль ломаной линии.
        struct Ridge { public Vector2[] Pts; public float HalfWidth; public float Height; } // Узкий скалистый гребень вдоль ломаной.

        // --- Биомы маршрута (плавные переходы каждые ~1000 м, 8 секций по 4 типам) ---
        public enum BiomeType { CrystalForest = 0, IndustrialCanyon = 1, RiftBridges = 2, GeyserPlateau = 3 } // Типы биомов.
        public const float SectionLength = 1000f; // Длина одной биом-секции (8 секций = 8000 м).
        static readonly BiomeType[] SectionBiomes = { BiomeType.CrystalForest, BiomeType.IndustrialCanyon, BiomeType.RiftBridges, BiomeType.GeyserPlateau, BiomeType.CrystalForest, BiomeType.IndustrialCanyon, BiomeType.RiftBridges, BiomeType.GeyserPlateau }; // Порядок биомов.
        static readonly Color[] BiomeTintByType = { new Color(0.88f, 1.02f, 1.06f), new Color(1.08f, 0.93f, 0.86f), new Color(0.78f, 0.82f, 1.10f), new Color(1.06f, 1.02f, 0.80f) }; // Цветовые множители биомов (лес/каньон/разлом/гейзеры).
        static readonly Color[] BiomeAccentByType = { new Color(0.25f, 0.95f, 0.82f), new Color(1.0f, 0.62f, 0.25f), new Color(0.45f, 0.55f, 1.0f), new Color(0.35f, 0.95f, 0.90f) }; // Акцентные прожилки/минералы биомов.
        public const float BiomeBlendHalfWidth = 90f; // Полуширина плавного перехода между биомами (180 м).

        // --- Боковые точки интереса (лут-зоны) в 55–135 м от колеи ---
        public class SidePoi
        {
            public float S; // Позиция вдоль маршрута.
            public float Lateral; // Боковое смещение (знак — сторона).
            public int Kind; // 0 — обломки зонда, 1 — буровая вышка, 2 — кристальный грот, 3 — грузовые контейнеры.
            public Vector2 XZ; // Центр в плане.
            public Vector3 Pos; // Центр на выровненной площадке.
            public float Radius = 14f; // Радиус ровной площадки.
        }
        readonly List<SidePoi> _sidePois = new List<SidePoi>(); // Список лут-зон.
        public IReadOnlyList<SidePoi> SidePois => _sidePois; // Публичный доступ (WorldBootstrap/тесты).

        // --- Мосты через глубокие разломы (проезд по металлическим пролётам) ---
        struct BridgeSpan { public float S0, S1; } // Участок маршрута, где полка земли не выравнивается (едем по мосту).
        readonly List<BridgeSpan> _bridges = new List<BridgeSpan>(); // Все мосты.
        static readonly float[] BridgeCenters = { 2320f, 2720f, 6320f, 6720f }; // Центры мостов (4 разлома в двух рифтовых секциях).
        const float BridgeHalf = 26f; // Полудлина пролёта (52 м).
        public int BridgeCount => _bridges.Count; // Число мостов.

        // --- Слои/альфамапа Terrain (аналог прежней альфамапы чанков, теперь настоящий Unity Terrain) ---
        public const float RoadDustCore = 2.6f; // Полуширина уплотнённой колеи (мягкое смешивание).
        public const float RoadDustFade = 13f; // Внешняя граница мягкого затухания пыльной колеи (плавный градиент без резких полос).
        readonly List<Crater> _craters = new List<Crater>(); // Кратеры (все: герои у трассы, случайные и по всей карте).
        readonly List<Plateau> _plateaus = new List<Plateau>(); // Плато (открытые проходимые столовые возвышенности).
        readonly List<Canyon> _canyons = new List<Canyon>(); // Каньоны.
        readonly List<Ridge> _ridges = new List<Ridge>(); // Гребни.
        Terrain[] _terrains; // Тайлы Unity Terrain.
        TerrainData[] _terrainDatas; // Данные тайлов.
        float[][,] _tileHeights; // Мировые высоты тайлов [tile][z,x] для быстрой выборки и альфамап.
        LunarTerrainBuilder.LayerSet _layerSet; // Слои и текстуры реголита.
        GameObject _terrainRoot; // Контейнер тайлов Terrain.
        bool _terrainReady; // true — SurfaceHeight читает сетку Terrain (совпадает с TerrainCollider).
        Color _layerTint = Color.white; // Оттенок планеты для слоёв реголита.
        Vector2 _routeMin, _routeMax; // Границы маршрута в плане.
        // Сетка-ускоритель кратеров (ячейки 128×128 м) для быстрой выборки высоты.
        const float CraterCell = 128f; // Размер ячейки.
        int _craterMinX, _craterMinZ, _craterW, _craterH; // Границы сетки в ячейках.
        List<int>[] _craterGrid; // В ячейке — индексы кратеров, чьи области влияния её задевают.
        // Сетка-ускоритель поиска ближайшей точки маршрута (ячейки 24×24 м).
        const float BucketCell = 24f; // Размер ячейки (больше зоны влияния дороги 14,5 м).
        int _bucketMinX, _bucketMinZ, _bucketW, _bucketH; // Границы сетки в ячейках.
        List<int>[] _buckets; // В каждой ячейке — индексы точек маршрута.
        // Ленивый кэш цвета биома по клеткам 16×16 м.
        const float BiomeCell = 16f; // Размер клетки кэша.
        int _biomeOriginX, _biomeOriginZ, _biomeW, _biomeH; // Границы кэша (в клетках).
        Color[] _biomeTintCache, _biomeAccentCache; // Цвета биомов по клеткам.
        bool[] _biomeReady; // Готова ли клетка.
        float _craterRimCacheX = 1e9f, _craterRimCacheZ = 1e9f, _craterRimCacheValue; // Кэш последнего запроса маски вала (высоты/альфамапа).

        // Профиль высот дороги по расстоянию s: плавные подъёмы, спуски в каньоны и выходы на плато (уклоны до ~11%).
        static readonly float[] ProfileS = { 0f, 150f, 300f, 430f, 600f, 700f, 850f, 1020f, 1140f, 1280f, 1400f, 1550f, 1680f, 1800f, 2200f, 2600f, 3000f, 3400f, 3800f, 4200f, 4600f, 5000f, 5400f, 5800f, 6200f, 6600f, 7000f, 7400f, 7700f, 8000f };
        static readonly float[] ProfileY = { 12f, 11f, 3f, -8f, -10f, 1f, 15f, 17f, 4f, -6f, 1f, 11f, 12f, 12f, 8f, 16f, 10f, 2f, -6f, 2f, 12f, 14f, 6f, -4f, 4f, 12f, 16f, 8f, 12f, 12f };

        static string _bakeOutputDir; // (Editor) если задан — Terrain сохраняется как ассеты, а не строится в сцене.
        bool _ownsTerrainAssets = true; // true — TerrainData/слои созданы в рантайме и уничтожаются в Destroy; false — загружены из Resources.

        // Конструктор: строит маршрут, рельефные объекты, кратеры, высоты, Unity Terrain (тайлы + TerrainCollider) и мосты.
        public PlanetTerrain(Transform parent, int seed, float radius, Material terrainMaterial, Material roadMaterial, float routeLengthOverride = 0f, Color? layerTint = null)
        {
            Seed = seed; // Сид.
            Radius = radius; // Справочный радиус (не используется).
            if (routeLengthOverride > 0f) RouteLength = routeLengthOverride; // Длина маршрута из WorldBootstrap (по умолчанию 8000 м).
            TerrainMaterial = terrainMaterial; // Материал рельефа (совместимость; Terrain использует свои слои).
            RoadMaterial = roadMaterial; // Материал дороги (совместимость; меша дороги нет).
            _layerTint = layerTint ?? Color.white; // Оттенок слоёв реголита.
            _terrainRoot = RuntimeKit.Empty("PlanetTerrain", parent).gameObject; // Контейнер тайлов Unity Terrain.
            ChunksRoot = _terrainRoot.transform; // Совместимость со старым именем.
            System.Diagnostics.Stopwatch __sw = System.Diagnostics.Stopwatch.StartNew(); // Замер времени сборки рельефа (для отладки/тестов).
            BuildRoutePath(); // 1) Трасса дороги в плане (X,Z).
            BuildRouteBuckets(); // 2) Сетка-ускоритель поиска дороги.
            InitBiomeCache(); // 2б) Ленивый кэш биомных оттенков.
            GenerateTerrainFeatures(); // 3) Плато, каньоны, разломы и гребни вдоль трассы + открытые плато по всей карте.
            GenerateCraters(); // 4) Кратера разного размера (у трассы и по всей карте) + сетка-ускоритель.
            GenerateSidePois(); // 5) Боковые лут-зоны (выровненные площадки в 55–135 м от колеи).
            ComputeRouteHeights(); // 6) Высоты дороги по профилю.
#if UNITY_EDITOR
            bool bake = !string.IsNullOrEmpty(_bakeOutputDir); // Режим запекания ассетов Terrain в редакторе.
#else
            bool bake = false; // В сборке только загрузка/рантайм.
#endif
            if (bake) { _ownsTerrainAssets = true; BuildUnityTerrain(); } // Editor: сохраняем TerrainData/слои/текстуры как ассеты.
            else if (TryBuildTerrainFromAssets()) { _ownsTerrainAssets = false; } // Мгновенная загрузка запечённого Terrain из Resources.
            else { _ownsTerrainAssets = true; BuildUnityTerrain(); } // Фолбэк: генерация Terrain в рантайме (если ассетов нет).
            if (!bake) BuildBridges(parent); // 8) Мосты через глубокие разломы (примитивные коллайдеры, Static).
            Debug.Log($"[LunarVan] PlanetTerrain built in {__sw.ElapsedMilliseconds} ms ({(bake ? "bake" : (_ownsTerrainAssets ? "runtime" : "assets"))}): tiles={TerrainTilesX * TerrainTilesZ}, res={TerrainHeightmapRes}, layers={LunarTerrainBuilder.LayerCount}, craters={_craters.Count}, plateaus={_plateaus.Count}"); // Лог времени.
        }

        // Загружает запечённый Terrain из Resources (Assets/Resources/Prototype/Terrain/Tiles): TerrainData с высотами, альфамапами и слоями.
        // Возвращает false, если ассетов нет (тогда используется рантайм-генерация).
        bool TryBuildTerrainFromAssets()
        {
            int count = TerrainTilesX * TerrainTilesZ; // Всего тайлов.
            TerrainData[] datas = new TerrainData[count]; // Данные тайлов.
            for (int cz = 0; cz < TerrainTilesZ; cz++) for (int cx = 0; cx < TerrainTilesX; cx++) // По сетке.
            {
                TerrainData td = Resources.Load<TerrainData>($"{TerrainResourcePath}/Tiles/TerrainTile_{cx}_{cz}"); // Ассет тайла.
                if (td == null) return false; // Нет запечённого тайла — рантайм-фолбэк.
                datas[cz * TerrainTilesX + cx] = td; // Запоминаем.
            }
            _terrainDatas = datas; _terrains = new Terrain[count]; _tileHeights = new float[count][,]; // Массивы.
            const int res = TerrainHeightmapRes; // Ожидаемое разрешение.
            for (int cz = 0; cz < TerrainTilesZ; cz++) for (int cx = 0; cx < TerrainTilesX; cx++) // По сетке.
            {
                int idx = cz * TerrainTilesX + cx; // Индекс.
                TerrainData td = datas[idx]; // Данные.
                float baseX = TerrainXMin + cx * TerrainTileSize, baseZ = TerrainZMin + cz * TerrainTileSize; // Угол тайла.
                GameObject go = new GameObject($"TerrainTile_{cx}_{cz}"); // Объект тайла.
                go.transform.SetParent(_terrainRoot.transform, false); // В контейнер.
                go.transform.position = new Vector3(baseX, TerrainBaseY, baseZ); // Мировая позиция.
                go.layer = Layers.Terrain; go.isStatic = true; // Слой земли, Static.
                Terrain t = go.AddComponent<Terrain>(); // Компонент Terrain.
                t.terrainData = td; // Данные (высоты, альфамапы, слои).
                t.materialTemplate = LunarTerrainBuilder.TerrainTemplate(); // URP TerrainLit материал (иначе розовый).
                t.heightmapPixelError = 5f; t.basemapDistance = 1600f; t.drawTreesAndFoliage = false; // Параметры отрисовки.
                t.shadowCastingMode = ShadowCastingMode.On; t.allowAutoConnect = true; // Тени и автосшивание.
                TerrainCollider tc = go.GetComponent<TerrainCollider>(); if (tc == null) tc = go.AddComponent<TerrainCollider>(); // Стандартный TerrainCollider.
                tc.terrainData = td; tc.enabled = true; // Привязка.
                _terrains[idx] = t; // Запоминаем.
                int hres = td.heightmapResolution; // Разрешение тайла.
                float[,] hnorm = td.GetHeights(0, 0, hres, hres); // Нормированные высоты 0..1.
                float[,] world = new float[hres, hres]; // Мировые высоты [z,x].
                float hscale = td.size.y; // Диапазон высот.
                for (int j = 0; j < hres; j++) for (int i = 0; i < hres; i++) world[j, i] = TerrainBaseY + hnorm[j, i] * hscale; // В мировые метры.
                _tileHeights[idx] = world; // Кэш высот (быстрая выборка SurfaceHeight).
            }
            for (int cz = 0; cz < TerrainTilesZ; cz++) for (int cx = 0; cx < TerrainTilesX; cx++) // Сшиваем соседей.
            {
                int idx = cz * TerrainTilesX + cx; // Индекс.
                Terrain left = cx > 0 ? _terrains[idx - 1] : null, right = cx < TerrainTilesX - 1 ? _terrains[idx + 1] : null; // Соседи по X.
                Terrain bottom = cz > 0 ? _terrains[idx - TerrainTilesX] : null, top = cz < TerrainTilesZ - 1 ? _terrains[idx + TerrainTilesX] : null; // Соседи по Z.
                _terrains[idx].SetNeighbors(left, top, right, bottom); // SetNeighbors.
            }
            _layerSet = new LunarTerrainBuilder.LayerSet { Layers = datas[0].terrainLayers, Textures = null }; // Слои из ассета (не владеем).
            _lowH = -30f; _highH = 30f; // Диапазон масок (для отладки).
            _terrainReady = true; // SurfaceHeight читает сетку Terrain (совпадает с TerrainCollider).
            return true; // Загружено.
        }

#if UNITY_EDITOR
        // Editor: запекает Terrain (16 тайлов 2000×8000 м) + слои/текстуры в Assets/Resources/Prototype/Terrain.
        public static void BakeTerrainToAssets(string terrainDir, int seed, Color tint)
        {
            string prev = _bakeOutputDir; _bakeOutputDir = terrainDir; // Включаем режим запекания.
            if (!UnityEditor.AssetDatabase.IsValidFolder(terrainDir)) UnityEditor.AssetDatabase.CreateFolder(System.IO.Path.GetDirectoryName(terrainDir).Replace('\\', '/'), System.IO.Path.GetFileName(terrainDir)); // Папка Terrain.
            if (!UnityEditor.AssetDatabase.IsValidFolder(terrainDir + "/Tiles")) UnityEditor.AssetDatabase.CreateFolder(terrainDir, "Tiles"); // Папка тайлов.
            GameObject temp = new GameObject("TerrainBakeTemp"); // Временный корень для расчётов.
            try { new PlanetTerrain(temp.transform, seed, 2400f, null, null, 8000f, tint); } // Строим и сохраняем ассеты.
            finally { _bakeOutputDir = prev; Object.DestroyImmediate(temp); } // Выключаем режим и убираем временный корень.
            UnityEditor.AssetDatabase.SaveAssets(); UnityEditor.AssetDatabase.Refresh(); // На диск.
        }
#endif

        // Строит протяжённую извилистую трассу в плане: 8000 м (8 биом-секций по 1000 м) с серпантинами, подъёмами и спусками; старт в (0,0), общее направление +Z.
        void BuildRoutePath()
        {
            int count = Mathf.CeilToInt(RouteLength / StepMeters) + 1; // Число точек.
            RoutePoints = new Vector3[count]; // Точки в плане.
            RouteDirs = new Vector3[count]; // Нормали (up).
            RouteRadii = new float[count]; // Высоты (заполним позже).
            RouteArc = new float[count]; // Дуги.
            float x = 0f, z = 0f; // Старт маршрута.
            float heading = 0.02f; // Небольшой начальный доворот.
            for (int i = 0; i < count; i++) // По точкам трассы.
            {
                RoutePoints[i] = new Vector3(x, 0f, z); // Запоминаем точку.
                RouteDirs[i] = Vector3.up; // Плоская нормаль.
                RouteArc[i] = i * StepMeters; // Пройденный путь.
                float s = i * StepMeters; // Расстояние от старта.
                float serp = 1f; // Множитель крутизны поворотов по секциям биомов.
                if (s >= 360f && s <= 760f) serp = 2.2f; // Первый скалистый серпантин (кристальный лес).
                else if (s >= 1020f && s <= 1400f) serp = 1.98f; // Второй серпантин (индустриальный каньон).
                else if (s >= 2050f && s <= 2900f) serp = 1.55f; // Подъезды к разломам и мостам (1).
                else if (s >= 3150f && s <= 3900f) serp = 1.25f; // Гейзерное плато (1).
                else if (s >= 4350f && s <= 4950f) serp = 2.0f; // Глубокий кристальный лес (2).
                else if (s >= 5050f && s <= 5950f) serp = 1.5f; // Индустриальные руины (2).
                else if (s >= 6050f && s <= 6900f) serp = 1.65f; // Разломы и мосты (2).
                else if (s >= 7150f && s <= 7900f) serp = 1.3f; // Гейзерное плато (2).
                // Плавные S-повороты + усиление в зонах серпантинов.
                float yaw = (Mathf.Sin(s * 0.009f + RouteLayoutSeed * 0.013f) * 0.020f + Mathf.Sin(s * 0.023f + 1.7f) * 0.010f + Mathf.Sin(s * 0.047f + 0.4f) * 0.0045f) * serp; // Планировка трассы фиксирована (совпадает с запечённым Terrain).
                heading = Mathf.Clamp(heading + yaw, -1.2f, 1.2f); // Ограничиваем курс ±69°, чтобы дорога всегда шла вперёд.
                heading *= 0.986f; // Мягкое возвращение к генеральному направлению +Z.
                x += Mathf.Sin(heading) * StepMeters; // Шаг вперёд по X.
                z += Mathf.Cos(heading) * StepMeters; // Шаг вперёд по Z.
            }
            RouteActualLength = RouteArc[count - 1]; // Фактическая длина = (count-1)*4 = 8000 м.
            _routeMin = new Vector2(float.MaxValue, float.MaxValue); _routeMax = new Vector2(float.MinValue, float.MinValue); // Границы.
            for (int i = 0; i < count; i++) // Габариты трассы.
            {
                _routeMin = Vector2.Min(_routeMin, new Vector2(RoutePoints[i].x, RoutePoints[i].z)); // Минимум.
                _routeMax = Vector2.Max(_routeMax, new Vector2(RoutePoints[i].x, RoutePoints[i].z)); // Максимум.
            }
        }

        // Строит сетку ячеек 24×24 м с индексами точек маршрута — быстрый поиск ближайшей дороги для высот рельефа.
        void BuildRouteBuckets()
        {
            _bucketMinX = Mathf.FloorToInt(_routeMin.x / BucketCell) - 1; // Левая граница сетки с запасом.
            _bucketMinZ = Mathf.FloorToInt(_routeMin.y / BucketCell) - 1; // Нижняя граница.
            _bucketW = Mathf.FloorToInt(_routeMax.x / BucketCell) - _bucketMinX + 2; // Ширина.
            _bucketH = Mathf.FloorToInt(_routeMax.y / BucketCell) - _bucketMinZ + 2; // Высота.
            _buckets = new List<int>[_bucketW * _bucketH]; // Массив списков.
            for (int i = 0; i < _buckets.Length; i++) _buckets[i] = new List<int>(); // Инициализация.
            for (int i = 0; i < RoutePoints.Length; i++) // Раскладываем точки по ячейкам.
            {
                int gx = Mathf.Clamp(Mathf.FloorToInt(RoutePoints[i].x / BucketCell) - _bucketMinX, 0, _bucketW - 1); // Ячейка X.
                int gz = Mathf.Clamp(Mathf.FloorToInt(RoutePoints[i].z / BucketCell) - _bucketMinZ, 0, _bucketH - 1); // Ячейка Z.
                _buckets[gz * _bucketW + gx].Add(i); // Добавляем индекс.
            }
        }

        // Быстрый поиск ближайшей точки маршрута в пределах maxDist (проверяет 3×3 соседние ячейки). Возвращает true, если нашли.
        bool NearestRouteFast(float x, float z, float maxDist, out int best, out float dist)
        {
            return NearestRouteFastEx(x, z, maxDist, 1, out best, out dist); // Стандартный радиус поиска — 1 ячейка (24 м).
        }

        // Поиск ближайшей точки маршрута в квадрате cellRadius×cellRadius ячеек (для биомных оттенков вдали от дороги).
        bool NearestRouteFastEx(float x, float z, float maxDist, int cellRadius, out int best, out float dist)
        {
            best = 0; dist = 99999f; // Инициализация.
            int gx = Mathf.FloorToInt(x / BucketCell) - _bucketMinX; // Ячейка точки.
            int gz = Mathf.FloorToInt(z / BucketCell) - _bucketMinZ; // Ячейка точки.
            float bestSq = float.MaxValue; // Лучший квадрат расстояния.
            for (int dz = -cellRadius; dz <= cellRadius; dz++) // Соседние ячейки по Z.
            {
                int zz = gz + dz; if (zz < 0 || zz >= _bucketH) continue; // За границей.
                for (int dx = -cellRadius; dx <= cellRadius; dx++) // Соседние ячейки по X.
                {
                    int xx = gx + dx; if (xx < 0 || xx >= _bucketW) continue; // За границей.
                    List<int> list = _buckets[zz * _bucketW + xx]; // Список индексов.
                    for (int n = 0; n < list.Count; n++) // По точкам ячейки.
                    {
                        int i = list[n]; // Индекс точки маршрута.
                        float ddx = x - RoutePoints[i].x, ddz = z - RoutePoints[i].z; // Смещение.
                        float sq = ddx * ddx + ddz * ddz; // Квадрат расстояния.
                        if (sq < bestSq) { bestSq = sq; best = i; } // Запоминаем минимум.
                    }
                }
            }
            if (bestSq > maxDist * maxDist) return false; // Ближе maxDist ничего нет.
            dist = Mathf.Sqrt(bestSq); // Расстояние.
            return true; // Нашли в пределах радиуса.
        }

        // Инициализирует ленивый кэш биомных оттенков (клетки 16 м вокруг маршрута с запасом 240 м).
        void InitBiomeCache()
        {
            _biomeOriginX = Mathf.FloorToInt((_routeMin.x - 240f) / BiomeCell) * Mathf.CeilToInt(BiomeCell); // Левая граница (выровнена по клетке).
            _biomeOriginZ = Mathf.FloorToInt((_routeMin.y - 240f) / BiomeCell) * Mathf.CeilToInt(BiomeCell); // Нижняя граница.
            _biomeW = Mathf.CeilToInt((_routeMax.x + 240f - _biomeOriginX) / BiomeCell) + 1; // Ширина.
            _biomeH = Mathf.CeilToInt((_routeMax.y + 240f - _biomeOriginZ) / BiomeCell) + 1; // Высота.
            int n = Mathf.Max(1, _biomeW * _biomeH); // Число клеток.
            _biomeTintCache = new Color[n]; _biomeAccentCache = new Color[n]; _biomeReady = new bool[n]; // Массивы.
        }

        // Возвращает плавные цвета биома для точки (лениво вычисляет клетку кэша по ближайшей точке маршрута).
        void GetBiomeColors(float x, float z, out Color tint, out Color accent)
        {
            int gx = Mathf.Clamp(Mathf.FloorToInt((x - _biomeOriginX) / BiomeCell), 0, _biomeW - 1); // Клетка X.
            int gz = Mathf.Clamp(Mathf.FloorToInt((z - _biomeOriginZ) / BiomeCell), 0, _biomeH - 1); // Клетка Z.
            int idx = gz * _biomeW + gx; // Индекс.
            if (!_biomeReady[idx]) // Ещё не считали.
            {
                float cx = _biomeOriginX + (gx + 0.5f) * BiomeCell, cz = _biomeOriginZ + (gz + 0.5f) * BiomeCell; // Центр клетки.
                int best; float dist; // Результат поиска.
                if (NearestRouteFastEx(cx, cz, 900f, 20, out best, out dist)) // Ищем маршрут в радиусе ~480 м.
                {
                    float s = best * StepMeters; // Расстояние вдоль трассы.
                    _biomeTintCache[idx] = BiomeTintAt(s); _biomeAccentCache[idx] = BiomeAccentAt(s); // Цвета биома.
                }
                else { _biomeTintCache[idx] = BiomeTintByType[(int)BiomeTypeAt(z)]; _biomeAccentCache[idx] = BiomeAccentByType[(int)BiomeTypeAt(z)]; } // Запасной вариант по Z.
                _biomeReady[idx] = true; // Готово.
            }
            tint = _biomeTintCache[idx]; accent = _biomeAccentCache[idx]; // Возвращаем.
        }

        // Строит крупные черты рельефа вдоль 8000-метровой трассы: плато, каньоны, разломы под мостами и узкие гребни.
        void GenerateTerrainFeatures()
        {
            _plateaus.Clear(); _canyons.Clear(); _ridges.Clear(); _bridges.Clear(); // Чистим.
            for (int i = 0; i < BridgeCenters.Length; i++) _bridges.Add(new BridgeSpan { S0 = BridgeCenters[i] - BridgeHalf, S1 = BridgeCenters[i] + BridgeHalf }); // Участки мостов.
            // --- Открытые плато (столовые возвышенности; дорога идёт по полкам и перевалам) ---
            AddPlateau(RoutePointXZ(75f, 6f), 150f, 10f); // Стартовое плато.
            AddPlateau(RoutePointXZ(260f, 95f), 85f, 15f); // Боковое плато у первого спуска.
            AddPlateau(RoutePointXZ(555f, -125f), 82f, 10f); // Плато за каньоном.
            AddPlateau(RoutePointXZ(955f, 5f), 160f, 16.5f); // Центральное плато первой секции.
            AddPlateau(RoutePointXZ(1310f, -120f), 105f, 18f); // Дальнее плато.
            AddPlateau(RoutePointXZ(1695f, -8f), 185f, 12f); // Плато перед индустриальной зоной.
            AddPlateau(RoutePointXZ(2360f, 126f), 92f, 20f); // Плато над первым разломом.
            AddPlateau(RoutePointXZ(3030f, -134f), 112f, 22f); // Плато гейзеров (1).
            AddPlateau(RoutePointXZ(3520f, 116f), 88f, 24f); // Гейзерное плато (1).
            AddPlateau(RoutePointXZ(4680f, 142f), 120f, 22f); // Плато глубокого леса.
            AddPlateau(RoutePointXZ(5360f, -132f), 98f, 18f); // Плато у индустриальных руин (2).
            AddPlateau(RoutePointXZ(6300f, 130f), 100f, 22f); // Плато над вторым разломом.
            AddPlateau(RoutePointXZ(7420f, -140f), 118f, 20f); // Плато гейзеров (2).
            AddPlateau(RoutePointXZ(7960f, 0f), 230f, 12f); // Финишное плато.
            // --- Каньоны вдоль трассы (полка между стеной каньона и дорогой) ---
            AddCanyonAlong(385f, 765f, 27f, 13f, 23f, 180f, 4.5f, 0.012f); // Правый каньон первого серпантина.
            AddCanyonAlong(1035f, 1425f, -28f, 14f, 27f, 190f, 5f, 0.011f); // Левый каньон индустриальной зоны (1).
            AddCanyonAlong(5060f, 5920f, 30f, 15f, 25f, 200f, 5f, 0.010f); // Правый каньон индустриальных руин (2).
            AddCanyonAlong(2130f, 2890f, 40f, 12f, 30f, 170f, 4f, 0.013f); // Боковой разлом вдоль рифтовой секции (1).
            AddCanyonAlong(6130f, 6890f, -40f, 12f, 30f, 170f, 4f, 0.013f); // Боковой разлом рифтовой секции (2).
            // Поперечный каньон на s≈890 м: дорога проходит по естественному «мосту» шириной с полотно.
            Vector2[] crossing = new Vector2[9]; // Точки поперечного каньона.
            for (int i = 0; i < crossing.Length; i++) // От левого борта к правому.
            {
                float lat = Mathf.Lerp(-82f, 82f, i / (float)(crossing.Length - 1)); // Смещение поперёк дороги.
                Vector3 p = RoutePointXZ(890f + lat * 0.18f, lat); // Лёгкая диагональ.
                crossing[i] = new Vector2(p.x, p.z); // В плане.
            }
            _canyons.Add(new Canyon { Pts = crossing, HalfWidth = 12.5f, Depth = 27f }); // Поперечный каньон (углублён).
            // --- Глубокие разломы под мостами (4 шт.): темные трещины с крутыми стенами; полка дороги внутри пролёта не выравнивается ---
            for (int b = 0; b < BridgeCenters.Length; b++) // По мостам.
            {
                float c = BridgeCenters[b]; // Центр разлома.
                Vector2[] rift = new Vector2[11]; // Ломаная поперёк дороги.
                for (int i = 0; i < rift.Length; i++) // От левого борта к правому.
                {
                    float lat = Mathf.Lerp(-78f, 78f, i / (float)(rift.Length - 1)); // Смещение поперёк.
                    Vector3 p = RoutePointXZ(c + lat * 0.10f + Mathf.Sin(lat * 0.07f + b) * 4f, lat); // Слегка извилистая трещина.
                    rift[i] = new Vector2(p.x, p.z); // В плане.
                }
                _canyons.Add(new Canyon { Pts = rift, HalfWidth = 16f, Depth = 48f + (b % 2) * 9f }); // Глубокий разлом (48–57 м): под мостом зияет пропасть.
            }
            // --- Узкие скалистые гребни (эффект «полки» между гребнем и обрывом) ---
            AddRidgeAlong(65f, 285f, -35f, 12f, 19f, 210f, 4f, 0.010f); // Гребень слева от старта.
            AddRidgeAlong(430f, 735f, -34f, 12f, 15f, 150f, 4f, 0.013f); // Гребень слева от дороги-полки (первый серпантин).
            AddRidgeAlong(1080f, 1395f, 34f, 13f, 17f, 160f, 5f, 0.012f); // Гребень справа от дороги-полки (индустриальная зона 1).
            AddRidgeAlong(1460f, 1695f, -44f, 15f, 13f, 115f, 5f, 0.014f); // Гребень перед плато.
            AddRidgeAlong(2050f, 2250f, -34f, 14f, 18f, 140f, 4f, 0.012f); // Гребень перед первым мостом.
            AddRidgeAlong(2450f, 2860f, -36f, 14f, 19f, 150f, 5f, 0.011f); // Гребень вдоль второго разлома.
            AddRidgeAlong(3080f, 3480f, 36f, 14f, 18f, 150f, 5f, 0.012f); // Гребень на гейзерном плато (1).
            AddRidgeAlong(4380f, 4950f, -36f, 14f, 20f, 160f, 5f, 0.010f); // Гребень в глубоком кристальном лесу.
            AddRidgeAlong(5100f, 5520f, -36f, 14f, 18f, 140f, 4f, 0.012f); // Гребень у индустриальных руин (2).
            AddRidgeAlong(6060f, 6240f, -34f, 14f, 18f, 120f, 4f, 0.012f); // Гребень перед вторым разломом.
            AddRidgeAlong(6920f, 7200f, 36f, 14f, 18f, 140f, 4f, 0.011f); // Гребень перед гейзерным плато (2).
            // --- Открытые проходимые плато по всей карте (вне трассы): столовые возвышенности с ровной вершиной и крутыми уступами ---
            uint ps = (uint)(Seed * 2246822519u + 91u); if (ps == 0) ps = 1; // Детерминированный генератор.
            int extraPlateaus = 0, tries = 0; // Счётчики.
            while (extraPlateaus < 12 && tries < 240) // До 12 дополнительных плато.
            {
                tries++; // Попытка.
                float px = Mathf.Lerp(TerrainXMin + 170f, TerrainXMin + TerrainSizeX - 170f, LunarMath.Next01(ref ps)); // X в пределах карты.
                float pz = Mathf.Lerp(TerrainZMin + 170f, TerrainZMin + TerrainSizeZ - 170f, LunarMath.Next01(ref ps)); // Z в пределах карты.
                float rad = Mathf.Lerp(95f, 165f, LunarMath.Next01(ref ps)); // Радиус плато.
                if (NearestRouteDistance(px, pz) < rad + 85f) continue; // Не наезжаем на трассу и её полку.
                bool overlap = false; // Проверка пересечения с другими плато.
                for (int i = 0; i < _plateaus.Count; i++) if (Vector2.Distance(_plateaus[i].Center, new Vector2(px, pz)) < (_plateaus[i].Radius + rad) * 0.85f) { overlap = true; break; }
                if (overlap) continue; // Слишком близко.
                float top = Mathf.Clamp(RawRelief(px, pz) + Mathf.Lerp(10f, 19f, LunarMath.Next01(ref ps)), -5f, 82f); // Вершина выше окружающего рельефа.
                _plateaus.Add(new Plateau { Center = new Vector2(px, pz), Radius = rad, Top = top }); // Добавляем.
                extraPlateaus++; // Готово.
            }
        }

        // Находится ли расстояние s внутри пролёта моста (полка рельефа там не выравнивается — едем по металлическому мосту).
        public bool IsBridgeAt(float s)
        {
            for (int i = 0; i < _bridges.Count; i++) if (s >= _bridges[i].S0 && s <= _bridges[i].S1) return true; // Внутри пролёта.
            return false; // Обычная дорога.
        }

        // Близко ли s к центру одного из мостов (для размещения POI/декора вне разломов).
        public bool NearBridgeCenter(float s, float margin)
        {
            for (int i = 0; i < BridgeCenters.Length; i++) if (Mathf.Abs(s - BridgeCenters[i]) < margin) return true; // Рядом с мостом.
            return false; // Нет.
        }

        // Индекс биом-секции по расстоянию s (0..7).
        public int SectionIndexAt(float s) => Mathf.Clamp(Mathf.FloorToInt(s / SectionLength), 0, SectionBiomes.Length - 1); // Секция.

        // Доминирующий тип биома на расстоянии s.
        public BiomeType BiomeTypeAt(float s) => SectionBiomes[SectionIndexAt(s)]; // Тип секции.

        // Плавный цветовой оттенок биома на расстоянии s (переход шириной 180 м вокруг границ секций).
        public Color BiomeTintAt(float s) => BlendBiomeColor(s, BiomeTintByType); // Множитель реголита.

        // Плавный акцентный цвет биома (минеральные прожилки/свечение).
        public Color BiomeAccentAt(float s) => BlendBiomeColor(s, BiomeAccentByType); // Акцент.

        // Смешивает цвет биома по s с плавными переходами на границах секций (по 90 м в каждую сторону).
        static Color BlendBiomeColor(float s, Color[] byType)
        {
            float boundary = Mathf.Round(s / SectionLength) * SectionLength; // Ближайшая граница секций.
            int sec = Mathf.Clamp(Mathf.FloorToInt(s / SectionLength), 0, SectionBiomes.Length - 1); // Текущая секция.
            if (boundary > 0f && boundary < SectionBiomes.Length * SectionLength - 1f && Mathf.Abs(s - boundary) < BiomeBlendHalfWidth) // В зоне перехода.
            {
                int before = Mathf.Clamp(Mathf.RoundToInt(boundary / SectionLength) - 1, 0, SectionBiomes.Length - 1); // Секция до границы.
                int after = Mathf.Clamp(before + 1, 0, SectionBiomes.Length - 1); // Секция после границы.
                float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-BiomeBlendHalfWidth, BiomeBlendHalfWidth, s - boundary)); // Плавный вес перехода.
                return Color.Lerp(byType[(int)SectionBiomes[before]], byType[(int)SectionBiomes[after]], w); // Смесь.
            }
            return byType[(int)SectionBiomes[sec]]; // Однородный цвет секции.
        }

        // Добавляет круглое плато с центром в плане, радиусом и абсолютной высотой вершины.
        void AddPlateau(Vector3 center, float radius, float top)
        {
            _plateaus.Add(new Plateau { Center = new Vector2(center.x, center.z), Radius = radius, Top = top }); // В список.
        }

        // Добавляет извилистый каньон вдоль трассы на отрезке s0..s1 со смещением lateral, полушириной, глубиной и изгибом.
        void AddCanyonAlong(float s0, float s1, float lateral, float halfWidth, float depth, float wiggle, float wiggleAmp, float wiggleFreq)
        {
            int n = Mathf.Max(3, Mathf.CeilToInt((s1 - s0) / 26f) + 1); // Число точек полилинии.
            Vector2[] pts = new Vector2[n]; // Точки в плане.
            for (int i = 0; i < n; i++) // По длине.
            {
                float s = Mathf.Lerp(s0, s1, i / (float)(n - 1)); // Расстояние вдоль трассы.
                float lat = lateral + Mathf.Sin(s * wiggleFreq + wiggle) * wiggleAmp; // Изгиб каньона.
                Vector3 p = RoutePointXZ(s, lat); // Плановая точка.
                pts[i] = new Vector2(p.x, p.z); // Запоминаем.
            }
            _canyons.Add(new Canyon { Pts = pts, HalfWidth = halfWidth, Depth = depth * 1.35f }); // В список (глубокие каньоны: +35% к глубине).
        }

        // Добавляет извилистый узкий гребень вдоль трассы на отрезке s0..s1.
        void AddRidgeAlong(float s0, float s1, float lateral, float halfWidth, float height, float wiggle, float wiggleAmp, float wiggleFreq)
        {
            int n = Mathf.Max(3, Mathf.CeilToInt((s1 - s0) / 28f) + 1); // Число точек.
            Vector2[] pts = new Vector2[n]; // Точки в плане.
            for (int i = 0; i < n; i++) // По длине.
            {
                float s = Mathf.Lerp(s0, s1, i / (float)(n - 1)); // Расстояние.
                float lat = lateral + Mathf.Sin(s * wiggleFreq + wiggle) * wiggleAmp; // Изгиб гребня.
                Vector3 p = RoutePointXZ(s, lat); // Плановая точка.
                pts[i] = new Vector2(p.x, p.z); // Запоминаем.
            }
            _ridges.Add(new Ridge { Pts = pts, HalfWidth = halfWidth, Height = height }); // В список.
        }

        // Генерирует кратеры разных размеров: 28 крупных «героев» вдоль трассы + 58 случайных вокруг + ~95 по всей карте (итого ~180).
        void GenerateCraters()
        {
            _craters.Clear(); // Чистим (при повторной генерации).
            // Крупные кратеры по сторонам маршрута: (s вдоль дороги, боковое смещение, радиус, глубина).
            (float s, float lat, float radius, float depth)[] heroes =
            {
                (120f, -52f, 34f, 8f), (235f, 58f, 26f, 6f), (385f, -64f, 44f, 12f), (520f, 46f, 22f, 5f),
                (655f, -58f, 36f, 9f), (790f, 74f, 50f, 13f), (930f, -48f, 28f, 7f), (1060f, 58f, 40f, 11f),
                (1200f, -76f, 55f, 15f), (1340f, 50f, 30f, 8f), (1480f, -46f, 34f, 9f), (1640f, 62f, 42f, 11f),
                (1880f, -64f, 38f, 10f), (2160f, 64f, 30f, 8f), (2440f, -62f, 42f, 11f), (2880f, 70f, 46f, 12f),
                (3220f, -68f, 36f, 9f), (3580f, 74f, 52f, 14f), (3920f, -58f, 30f, 8f), (4320f, 66f, 44f, 11f),
                (4760f, -74f, 40f, 10f), (5180f, 62f, 36f, 9f), (5620f, -70f, 48f, 13f), (5980f, 66f, 34f, 9f),
                (6480f, -64f, 42f, 11f), (6880f, 72f, 50f, 13f), (7260f, -68f, 38f, 10f), (7620f, 60f, 44f, 12f)
            };
            foreach (var h in heroes) // Расставляем героев.
            {
                Vector3 c = RoutePointXZ(h.s, h.lat); // Центр в плане.
                _craters.Add(new Crater { Center = new Vector2(c.x, c.z), Radius = h.radius, Depth = h.depth }); // Добавляем.
            }
            uint state = (uint)(Seed * 2654435761u + 17u); if (state == 0) state = 1; // Детерминированный xorshift.
            int made = 0, tries = 0; // Счётчики.
            while (made < 58 && tries < 1200) // До 58 случайных кратеров (всего ~86 кратеров на 8 км).
            {
                tries++; // Попытка.
                float s = LunarMath.Next01(ref state) * RouteActualLength; // Случайная точка вдоль трассы.
                float side = LunarMath.Next01(ref state) < 0.5f ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(26f, 165f, Mathf.Pow(LunarMath.Next01(ref state), 0.85f)); // Смещение от дороги.
                float r = Mathf.Lerp(8f, 30f, Mathf.Pow(LunarMath.Next01(ref state), 1.7f)); // Радиус.
                Vector3 c = RoutePointXZ(s, lat); // Центр.
                float dStart = Vector2.Distance(new Vector2(c.x, c.z), new Vector2(RoutePoints[0].x, RoutePoints[0].z)); // До старта.
                float dEnd = Vector2.Distance(new Vector2(c.x, c.z), new Vector2(RoutePoints[RoutePoints.Length - 1].x, RoutePoints[RoutePoints.Length - 1].z)); // До финиша.
                if (dStart < 45f + r || dEnd < 50f + r) continue; // Не трогаем площадки.
                if (NearestRouteDistance(c.x, c.z) < r * 0.55f + 16f) continue; // Не наезжаем на дорогу.
                bool overlap = false; // Проверка пересечений.
                for (int i = 0; i < _craters.Count; i++) // По существующим кратерам.
                {
                    if (Vector2.Distance(_craters[i].Center, new Vector2(c.x, c.z)) < (_craters[i].Radius + r) * 0.72f) { overlap = true; break; } // Пересекается.
                }
                if (overlap) continue; // Пропускаем.
                float depth = r * Mathf.Lerp(0.18f, 0.30f, LunarMath.Next01(ref state)); // Глубина.
                _craters.Add(new Crater { Center = new Vector2(c.x, c.z), Radius = r, Depth = depth }); // Добавляем.
                made++; // Ещё один готов.
            }
            // --- Кратеры по всей карте (вдали от трассы): выразительные ударные воронки разных размеров ---
            int farMade = 0, farTries = 0; // Счётчики дальних кратеров.
            while (farMade < 95 && farTries < 6000) // До 95 кратеров по всей карте.
            {
                farTries++; // Попытка.
                float px = Mathf.Lerp(TerrainXMin + 80f, TerrainXMin + TerrainSizeX - 80f, LunarMath.Next01(ref state)); // X.
                float pz = Mathf.Lerp(TerrainZMin + 80f, TerrainZMin + TerrainSizeZ - 80f, LunarMath.Next01(ref state)); // Z.
                float r = Mathf.Lerp(10f, 64f, Mathf.Pow(LunarMath.Next01(ref state), 1.55f)); // Радиус 10–64 м (много мелких, мало гигантов).
                if (NearestRouteDistance(px, pz) < r * 0.60f + 18f) continue; // Не наезжаем на трассу.
                bool overlap = false; // Проверка пересечений с валами соседей.
                for (int i = 0; i < _craters.Count; i++) if (Vector2.Distance(_craters[i].Center, new Vector2(px, pz)) < (_craters[i].Radius + r) * 0.64f) { overlap = true; break; }
                if (overlap) continue; // Пересекается — пропускаем.
                float depth = r * Mathf.Lerp(0.20f, 0.34f, LunarMath.Next01(ref state)); // Глубина 20–34% радиуса.
                _craters.Add(new Crater { Center = new Vector2(px, pz), Radius = r, Depth = depth }); // Добавляем.
                farMade++; // Готово.
            }
            BuildCraterGrid(); // Сетка-ускоритель выборки кратеров.
        }

        // Строит сетку ячеек 128×128 м: в каждой — индексы кратеров, чья зона влияния (до 1,6 R) её задевает.
        void BuildCraterGrid()
        {
            _craterMinX = Mathf.FloorToInt((TerrainXMin - 160f) / CraterCell); // Левая граница.
            _craterMinZ = Mathf.FloorToInt((TerrainZMin - 160f) / CraterCell); // Нижняя граница.
            _craterW = Mathf.CeilToInt((TerrainSizeX + 320f) / CraterCell) + 1; // Ширина сетки.
            _craterH = Mathf.CeilToInt((TerrainSizeZ + 320f) / CraterCell) + 1; // Высота сетки.
            _craterGrid = new List<int>[_craterW * _craterH]; // Массив списков.
            for (int i = 0; i < _craterGrid.Length; i++) _craterGrid[i] = new List<int>(); // Инициализация.
            for (int c = 0; c < _craters.Count; c++) // По кратерам.
            {
                Crater cr = _craters[c]; // Кратер.
                float ext = cr.Radius * 1.62f; // Зона влияния (чаша + вал + выбросы).
                int gx0 = Mathf.Clamp(Mathf.FloorToInt((cr.Center.x - ext) / CraterCell) - _craterMinX, 0, _craterW - 1); // Ячейки по X.
                int gx1 = Mathf.Clamp(Mathf.FloorToInt((cr.Center.x + ext) / CraterCell) - _craterMinX, 0, _craterW - 1);
                int gz0 = Mathf.Clamp(Mathf.FloorToInt((cr.Center.y - ext) / CraterCell) - _craterMinZ, 0, _craterH - 1); // По Z.
                int gz1 = Mathf.Clamp(Mathf.FloorToInt((cr.Center.y + ext) / CraterCell) - _craterMinZ, 0, _craterH - 1);
                for (int gz = gz0; gz <= gz1; gz++) for (int gx = gx0; gx <= gx1; gx++) _craterGrid[gz * _craterW + gx].Add(c); // Регистрируем во всех задетых ячейках.
            }
        }

        // Генерирует боковые точки интереса (лут-зоны) в 55–135 м от колеи: 14 площадок с выровненным основанием.
        // Тип чередуется: 0 — обломки зонда, 1 — буровая вышка, 2 — кристальный грот, 3 — грузовые контейнеры.
        void GenerateSidePois()
        {
            _sidePois.Clear(); // Чистим.
            int count = 14; // Число лут-зон.
            float L = RouteActualLength; // Длина маршрута.
            for (int i = 0; i < count; i++) // По зонам.
            {
                float s = 650f + i * 540f; // Базовое расстояние вдоль трассы.
                if (DistToCheckpointS(s) < 130f) s += 170f; // Не садимся на чекпоинт/почтомат.
                if (NearBridgeCenter(s, 95f)) s += 110f; // Не садимся на разлом/мост.
                s = Mathf.Clamp(s, 260f, L - 260f); // В пределах маршрута.
                float side = (i % 2 == 0) ? 1f : -1f; // Чередуем стороны.
                float[] lats = { 88f, 72f, 106f, 122f }; // Кандидаты бокового смещения (50–150 м).
                SidePoi best = null; float bestVar = float.MaxValue; // Лучший кандидат (самая ровная площадка).
                for (int c = 0; c < lats.Length; c++) // По кандидатам.
                {
                    Vector3 p = RoutePointXZ(s, side * lats[c]); // Точка в плане.
                    float h0 = BaseHeight(p.x, p.z); // Высоты вокруг центра.
                    float h1 = BaseHeight(p.x + 8f, p.z), h2 = BaseHeight(p.x - 8f, p.z), h3 = BaseHeight(p.x, p.z + 8f), h4 = BaseHeight(p.x, p.z - 8f); // Крест на радиусе 8 м.
                    float hi = Mathf.Max(h0, Mathf.Max(h1, Mathf.Max(h2, Mathf.Max(h3, h4)))); // Максимум.
                    float lo = Mathf.Min(h0, Mathf.Min(h1, Mathf.Min(h2, Mathf.Min(h3, h4)))); // Минимум.
                    float var = hi - lo; // Перепад высот.
                    if (var < bestVar) { bestVar = var; best = new SidePoi { S = s, Lateral = side * lats[c], Kind = i % 4, XZ = new Vector2(p.x, p.z), Pos = new Vector3(p.x, (h0 + h1 + h2 + h3 + h4) / 5f, p.z), Radius = 14f }; } // Запоминаем лучший.
                    if (var < 1.6f) break; // Достаточно ровно.
                }
                if (best != null) _sidePois.Add(best); // Добавляем зону.
            }
        }

        // Минимальное расстояние от s до чекпоинтов (каждые 1/8 маршрута).
        float DistToCheckpointS(float s)
        {
            float best = 99999f; // Минимум.
            for (int i = 0; i <= 8; i++) // 9 чекпоинтов.
            {
                float cs = i == 8 ? RouteActualLength - 1f : (i / 8f) * (RouteActualLength - 2f); // Позиция чекпоинта.
                best = Mathf.Min(best, Mathf.Abs(cs - s)); // Расстояние.
            }
            return best; // Результат.
        }

        // Мосты шага 2: ширина настила 8,8 м и коллайдера 9,0 м — с запасом под расширенный броневик (~4,2 м по колёсам):
        // по 2,4 м свободного места с каждой стороны; фермы и перила вынесены за габарит настила (x = ±4,45 м).
        public const float BridgeDeckWidth = 8.8f; // Ширина металлического настила (визуал).
        public const float BridgeColliderWidth = 9.0f; // Ширина BoxCollider настила (физика/проезд).
        const float BridgeRailX = 4.45f; // Координата ферм/перил (вне настила, за габаритом фургона).

        // Строит металлические 3D-мосты через глубокие разломы: сегментные пролёты с простым BoxCollider на слое Terrain
        // (физика/ван не зависят от качества). Визуал слегка приподнят над полкой (без Z-fighting), колея на пролётах не рисуется.
        void BuildBridges(Transform parent)
        {
            if (_bridges.Count == 0) return; // Нет мостов.
            Transform root = RuntimeKit.Empty("Bridges", parent).transform; // Контейнер мостов (в сцене, не в потоковых чанках).
            Material deckMat = RuntimeKit.Lit("BridgeDeck", new Color(0.17f, 0.19f, 0.24f), 0.55f, 0.42f); // Тёмный металл настила.
            Material frameMat = RuntimeKit.Lit("BridgeFrame", new Color(0.42f, 0.46f, 0.52f), 0.65f, 0.38f); // Рама/фермы.
            Material railMat = RuntimeKit.Lit("BridgeRail", new Color(0.88f, 0.56f, 0.16f), 0.25f, 0.36f, new Color(0.25f, 0.14f, 0.03f)); // Жёлтые перила.
            Material lampMat = RuntimeKit.Lit("BridgeLamp", new Color(0.95f, 0.62f, 0.25f), 0f, 0.3f, new Color(1.1f, 0.55f, 0.18f)); // Тусклые аварийные огни моста.
            Material stripeMat = RuntimeKit.Lit("BridgeStripe", new Color(0.82f, 0.68f, 0.20f), 0.25f, 0.34f, new Color(0.18f, 0.12f, 0.03f)); // Стёртая жёлтая кромка настила.
            float halfDeck = BridgeDeckWidth * 0.5f; // Половина настила (4,4 м).
            for (int b = 0; b < _bridges.Count; b++) // По мостам.
            {
                float s0 = _bridges[b].S0 - 1.5f, s1 = _bridges[b].S1 + 1.5f; // Пролёт с небольшим заходом на берег.
                int segs = 6; // Сегментов на мост (огибают плавный изгиб трассы).
                float segLen = (s1 - s0) / segs; // Длина сегмента.
                for (int k = 0; k < segs; k++) // По сегментам.
                {
                    float sa = s0 + k * segLen, sb = sa + segLen; // Границы сегмента.
                    Vector3 pa = RouteWorldAt(sa, 0.19f), pb = RouteWorldAt(sb, 0.19f); // Верх настила у берегов (на 0.19 м выше полки — без Z-fighting).
                    Vector3 mid = (pa + pb) * 0.5f; Vector3 dir = pb - pa; dir.y = 0f; // Центр и направление.
                    if (dir.sqrMagnitude < 0.001f) dir = RouteForwardAt(sa); // Защита.
                    dir.Normalize(); // Единичное.
                    float len = Vector3.Distance(pa, pb); // Длина сегмента.
                    GameObject seg = new GameObject($"Bridge_{b + 1}_Seg{k}"); // Сегмент.
                    seg.transform.SetParent(root, false); // В контейнер мостов.
                    seg.transform.position = mid; // Центр на высоте настила.
                    seg.transform.rotation = Quaternion.LookRotation(dir, Vector3.up); // Вдоль трассы.
                    seg.layer = Layers.Terrain; // Слой поверхности (ван/игрок ездят по нему).
                    seg.isStatic = true; // Static.
                    BoxCollider col = seg.AddComponent<BoxCollider>(); // Простой примитивный коллайдер (BoxCollider) вместо MeshCollider.
                    col.size = new Vector3(BridgeColliderWidth, 0.5f, len + 1.2f); col.center = new Vector3(0f, -0.25f, 0f); // Верх коллайдера = y=0 (настил), ширина 9 м; перекрытие сегментов 0,6 м — без щелей на стыках.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Deck", seg.transform, new Vector3(0f, -0.09f, 0f), new Vector3(BridgeDeckWidth, 0.16f, len + 0.1f), deckMat, Layers.Terrain, false); // Металлический настил 8,8 м (чуть ниже коллайдера).
                    for (int side = -1; side <= 1; side += 2) // Кромки настила, фермы и перила.
                    {
                        float x = side * BridgeRailX; // Боковая координата ферм/перил (за габаритом настила).
                        RuntimeKit.Primitive(PrimitiveType.Cube, "DeckEdge", seg.transform, new Vector3(side * (halfDeck - 0.22f), 0.015f, 0f), new Vector3(0.44f, 0.035f, len + 0.08f), stripeMat, Layers.Terrain, false); // Стёртая жёлтая кромка настила (в пределах коллайдера).
                        RuntimeKit.Primitive(PrimitiveType.Cube, "TrussBeam", seg.transform, new Vector3(x, 0.42f, 0f), new Vector3(0.18f, 0.22f, len + 0.1f), frameMat, Layers.Prop, false); // Верхний пояс фермы.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "TrussLow", seg.transform, new Vector3(x, -0.28f, 0f), new Vector3(0.16f, 0.24f, len + 0.1f), frameMat, Layers.Prop, false); // Нижний пояс.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "Rail", seg.transform, new Vector3(x, 0.95f, 0f), new Vector3(0.09f, 0.09f, len + 0.1f), railMat, Layers.Prop, false); // Поручень.
                        for (int p = 0; p <= 3; p++) // Стойки/диагонали.
                        {
                            float z = Mathf.Lerp(-len * 0.45f, len * 0.45f, p / 3f); // Позиция по длине.
                            RuntimeKit.Primitive(PrimitiveType.Cube, "Post", seg.transform, new Vector3(x, 0.38f, z), new Vector3(0.10f, 1.05f, 0.10f), frameMat, Layers.Prop, false); // Стойка перил.
                            if (p < 3) RuntimeKit.Primitive(PrimitiveType.Cube, "Brace", seg.transform, new Vector3(x, 0.06f, z + len * 0.15f), new Vector3(0.07f, 0.07f, len * 0.32f), frameMat, Layers.Prop, false, 0.3f, new Vector3(28f * side, 0f, 0f)); // Диагональная связь (визуал).
                        }
                    }
                    if (k == 0 || k == segs - 1) // Тусклые аварийные огни на въезде/выезде.
                    {
                        for (int side = -1; side <= 1; side += 2) RuntimeKit.Primitive(PrimitiveType.Cube, "BridgeLamp", seg.transform, new Vector3(side * BridgeRailX, 1.06f, k == 0 ? -len * 0.35f : len * 0.35f), new Vector3(0.12f, 0.12f, 0.12f), lampMat, Layers.Prop, false, 0.25f, new Vector3(45f, 45f, 0f)); // Огонёк.
                    }
                }
            }
        }

        // Высоты дороги по спроектированному профилю (крутые подъёмы/спуски, но без резких уступов).
        // Шаг 2: высоты маршрута адаптируются к рельефу шага 1. Берём дикий рельеф вдоль трассы, закрываем узкие долины
        // (поперечный каньон) и разломы под мостами (линейно между берегами), сглаживаем широким фильтром и ограничиваем
        // продольный уклон 10% — дорога идёт по рельефу с минимальными срезками/насыпями, а откосы обочин остаются плавными.
        public float MaxRouteCutFill { get; private set; } // Макс. |высота дороги − дикий рельеф| вдоль трассы (диагностика).
        public float MeanRouteCutFill { get; private set; } // Средн. |высота дороги − дикий рельеф| вдоль трассы (диагностика).
        public const float RouteMaxGrade = 0.10f; // Максимальный продольный уклон дороги (10 %).
        void ComputeRouteHeights()
        {
            int n = RoutePoints.Length; // Число точек трассы.
            float[] raw = new float[n]; // Дикий рельеф вдоль оси трассы.
            for (int i = 0; i < n; i++) raw[i] = BaseHeight(RoutePoints[i].x, RoutePoints[i].z); // Шаг 1: Perlin, кратеры, плато, гребни.
            // 1) Разломы под мостами: высоту на пролёте задаём линейно между берегами (под мостом остаётся пропасть).
            float[] a = (float[])raw.Clone(); // Рабочий массив.
            for (int b = 0; b < _bridges.Count; b++) // По мостам.
            {
                int i0 = RouteIndex(_bridges[b].S0 - 8f), i1 = RouteIndex(_bridges[b].S1 + 8f); // Берега пролёта ±8 м.
                i0 = Mathf.Clamp(i0, 1, n - 2); i1 = Mathf.Clamp(i1, i0 + 1, n - 2); // Границы.
                float y0 = raw[i0 - 1], y1 = raw[i1 + 1]; // Высоты берегов.
                for (int i = i0; i <= i1; i++) a[i] = Mathf.Lerp(y0, y1, (i - i0 + 1f) / (i1 - i0 + 2f)); // Линейная вставка между берегами.
            }
            // 2) Поперечный каньон на s≈890 пересекает трассу: задаём высоту на участке [860, 920] линейно между берегами
            //    (естественный сухопутный мост, как и раньше; сам каньон по сторонам остаётся глубоким).
            int c0 = RouteIndex(890f - 30f), c1 = RouteIndex(890f + 30f); c0 = Mathf.Clamp(c0, 1, n - 2); c1 = Mathf.Clamp(c1, c0 + 1, n - 2); // Берега каньона.
            float cy0 = raw[c0 - 1], cy1 = raw[c1 + 1]; // Высоты берегов.
            for (int i = c0; i <= c1; i++) a[i] = Mathf.Lerp(cy0, cy1, (i - c0 + 1f) / (c1 - c0 + 2f)); // Линейная вставка над каньоном.
            // 3) Широкое сглаживание (box-фильтр ×2, радиус 16 точек = 64 м) — плавные подъёмы и спуски без ступенек.
            float[] s1 = new float[n]; // После первого прохода.
            BoxBlur1D(a, s1, 16); BoxBlur1D(s1, s1, 16); // Два прохода сглаживания.
            // 3б) Плавные длинные подъёмы и спуски (волны ~1,5 км и ~0,7 км, амплитуда ±4 м, уклон ~2–3%) — выразительный профиль без крутых стен.
            for (int i = 0; i < n; i++) { float s = i * StepMeters; s1[i] += 2.6f * Mathf.Sin(s * 0.0042f + 0.6f) + 1.4f * Mathf.Sin(s * 0.0093f + 2.1f); } // Длинные волны.
            // 4) Ограничение продольного уклона 10% (5 итераций вперёд/назад) — фургон гарантированно заезжает на любой подъём.
            float maxStep = RouteMaxGrade * StepMeters; // 0.4 м на точку (4 м).
            for (int iter = 0; iter < 5; iter++) // Итерации релаксации уклона.
            {
                for (int i = 1; i < n; i++) s1[i] = Mathf.Clamp(s1[i], s1[i - 1] - maxStep, s1[i - 1] + maxStep); // Вперёд.
                for (int i = n - 2; i >= 0; i--) s1[i] = Mathf.Clamp(s1[i], s1[i + 1] - maxStep, s1[i + 1] + maxStep); // Назад.
            }
            BoxBlur1D(s1, s1, 3); // Лёгкое финальное сглаживание изломов ограничителя уклона (склон остаётся ≤ ~10,5%).
            // 5) Записываем профиль и диагностику срезок/насыпей (вне пролётов мостов).
            float sum = 0f, maxD = 0f; int cnt = 0; // Накопители.
            for (int i = 0; i < n; i++) // По точкам.
            {
                RouteRadii[i] = Mathf.Clamp(s1[i], TerrainBaseY + 30f, TerrainBaseY + TerrainHeightRange - 50f); // В допустимый диапазон высот Terrain.
                float s = i * StepMeters; if (IsBridgeAt(s)) continue; // Под мостом не считаем (там пропасть).
                float d = Mathf.Abs(RouteRadii[i] - raw[i]); sum += d; if (d > maxD) maxD = d; cnt++; // Срезка/насыпь.
            }
            MeanRouteCutFill = cnt > 0 ? sum / cnt : 0f; MaxRouteCutFill = maxD; // Диагностика.
            Debug.Log($"[LunarVan] Route profile (step 2): y={MinMax(RouteRadii):0.0} m, mean cut/fill={MeanRouteCutFill:0.00} m, max cut/fill={MaxRouteCutFill:0.00} m, max grade={RouteMaxGrade * 100f:0}%"); // Лог.
        }

        // Линейное сглаживание 1D-массива скользящим окном (радиус radius точек), результат можно писать в тот же массив.
        static void BoxBlur1D(float[] src, float[] dst, int radius)
        {
            int n = src.Length; float[] copy = src == dst ? (float[])src.Clone() : null; float[] s = copy ?? src; // Защита от алиасинга.
            float[] prefix = new float[n + 1]; for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + s[i]; // Префиксные суммы.
            for (int i = 0; i < n; i++) { int lo = Mathf.Max(0, i - radius), hi = Mathf.Min(n - 1, i + radius); dst[i] = (prefix[hi + 1] - prefix[lo]) / (hi - lo + 1); } // Среднее окна.
        }

        // Строка min..max для лога.
        static string MinMax(float[] arr)
        {
            float mn = float.MaxValue, mx = float.MinValue; for (int i = 0; i < arr.Length; i++) { if (arr[i] < mn) mn = arr[i]; if (arr[i] > mx) mx = arr[i]; }
            return $"{mn:0.0}..{mx:0.0}";
        }

        // Высота дороги в точке s по опорным точкам профиля (плавная интерполяция SmoothStep).
        public static float ProfileHeight(float s)
        {
            s = Mathf.Clamp(s, ProfileS[0], ProfileS[ProfileS.Length - 1]); // Ограничиваем диапазон.
            for (int i = 0; i < ProfileS.Length - 1; i++) // Ищем сегмент.
            {
                if (s > ProfileS[i + 1]) continue; // Ещё не дошли.
                float t = Mathf.InverseLerp(ProfileS[i], ProfileS[i + 1], s); // Локальный прогресс.
                float k = Mathf.SmoothStep(0f, 1f, t); // Плавная кривая подъёма/спуска.
                return Mathf.Lerp(ProfileY[i], ProfileY[i + 1], k); // Интерполяция высоты.
            }
            return ProfileY[ProfileY.Length - 1]; // Конец.
        }

        // Расстояние от точки до отрезка в плане.
        static float DistancePointSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a; // Вектор отрезка.
            float lenSq = ab.sqrMagnitude; // Квадрат длины.
            if (lenSq < 1e-6f) return Vector2.Distance(p, a); // Вырожденный отрезок.
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq); // Проекция.
            return Vector2.Distance(p, a + ab * t); // Расстояние до ближайшей точки.
        }

        // Расстояние от точки до ломаной линии в плане.
        static float DistanceToPolyline(Vector2[] pts, float x, float z)
        {
            Vector2 p = new Vector2(x, z); // Точка.
            float best = float.MaxValue; // Минимум.
            for (int i = 0; i < pts.Length - 1; i++) // По сегментам.
            {
                float d = DistancePointSegment(p, pts[i], pts[i + 1]); // Расстояние до сегмента.
                if (d < best) best = d; // Запоминаем минимум.
            }
            return best; // Результат.
        }

        // Базовый многооктавный Perlin-рельеф без кратеров/каньонов/плато: доменное искажение + макро (6 октав) +
        // средние холмы (5 октав) + ridged-гряды (4 октавы) + мелкая фактура (3 октавы). Убрана унылая плоская равнина.
        float RawRelief(float x, float z)
        {
            float wx = (PerlinNoise.Fbm(x * 0.00085f + 11.3f, z * 0.00085f + 4.1f, 3, 2.03f, 0.5f, Seed + 17) - 0.5f) * 210f; // Доменное искажение X (извилистые массивы).
            float wz = (PerlinNoise.Fbm(x * 0.00085f + 31.7f, z * 0.00085f + 9.4f, 3, 2.03f, 0.5f, Seed + 29) - 0.5f) * 210f; // Доменное искажение Z.
            float px = x + wx, pz = z + wz; // Искажённые координаты.
            float macro = PerlinNoise.Fbm(px * 0.00112f + 3.7f, pz * 0.00112f + 8.2f, 6, 2.04f, 0.52f, Seed + 101); // Крупные массивы и низины (6 октав Перлина).
            float mid = PerlinNoise.Fbm(x * 0.0039f + 7.3f, z * 0.0039f + 1.9f, 5, 2.05f, 0.5f, Seed + 211); // Средние холмы и долины (5 октав).
            float ridged = PerlinNoise.RidgedFbm(x * 0.0066f + 2.1f, z * 0.0066f + 5.5f, 4, 2.1f, 0.5f, Seed + 307); // Скалистые гряды (4 октавы).
            float detail = PerlinNoise.Fbm(x * 0.031f + 1.7f, z * 0.031f + 3.3f, 3, 2.1f, 0.5f, Seed + 401); // Мелкая фактура (3 октавы).
            return (macro - 0.5f) * 36f + (mid - 0.5f) * 13f + (ridged - 0.52f) * 16f + (detail - 0.5f) * 2.4f; // Выраженный рельеф (±25 м).
        }

        // Дикое основание рельефа без дороги и площадок: Perlin-массивы + скалистые уступы + кратеры (чаша, вал, выбросы) +
        // открытые плато + глубокие каньоны + гребни + горный бортик по краям карты.
        public float BaseHeight(float x, float z)
        {
            float h = RawRelief(x, z); // Многооктавный Перлин.
            // --- Скалистые уступы/террасы: ступенчатое квантование высоты в каменистых зонах (полки + крутые подступенки) ---
            float terraceMask = LunarMath.Smooth(0.46f, 0.72f, PerlinNoise.Fbm(x * 0.0022f + 19.1f, z * 0.0022f + 7.6f, 3, 2f, 0.5f, Seed + 503)); // Где есть уступы.
            if (terraceMask > 0.01f) // В каменистых массивах.
            {
                const float step = 6f, phase = 1.7f; // Высота уступа 6 м.
                float q = (h - phase) / step, qi = Mathf.Floor(q), f = q - qi; // Номер полки и доля подступенка.
                float stepped = (qi + LunarMath.Smooth(0.28f, 0.72f, f)) * step + phase; // Ровная полка → крутой подступенок → следующая полка.
                h = Mathf.Lerp(h, stepped, terraceMask * 0.78f); // Смешиваем с природным рельефом.
            }
            // --- Кратеры (сетка-ускоритель): вдавленная чаша, выраженный вал по краям, выбросы и центральная горка ---
            int gx = Mathf.FloorToInt(x / CraterCell) - _craterMinX, gz = Mathf.FloorToInt(z / CraterCell) - _craterMinZ; // Ячейка сетки кратеров.
            if (_craterGrid != null && gx >= 0 && gz >= 0 && gx < _craterW && gz < _craterH) // В пределах сетки.
            {
                List<int> cell = _craterGrid[gz * _craterW + gx]; // Кандидаты.
                for (int k = 0; k < cell.Count; k++) // По кратерам ячейки.
                {
                    Crater c = _craters[cell[k]]; // Кратер.
                    float dx = x - c.Center.x, dz = z - c.Center.y; // Смещение.
                    float dist = Mathf.Sqrt(dx * dx + dz * dz); // Расстояние до центра.
                    if (dist > c.Radius * 1.62f) continue; // Вне зоны влияния.
                    float t = dist / c.Radius; // Нормированное расстояние (1 — кромка).
                    float bowl = 1f - LunarMath.Smooth(0.10f, 1f, t); // Плоское дно и вогнутые стены чаши.
                    h -= c.Depth * bowl; // Вдавливаем чашу.
                    float rimT = (t - 0.97f) / 0.17f; // Гауссов вал на кромке.
                    h += c.Depth * 0.46f * Mathf.Exp(-rimT * rimT); // Выраженный вал по краям кратера.
                    if (t > 1.0f) h += c.Depth * 0.18f * (1f - LunarMath.Smooth(1.0f, 1.62f, t)); // Выбросы (эжекта) за валом.
                    if (c.Radius > 30f && t < 0.36f) h += c.Depth * 0.48f * (1f - LunarMath.Smooth(0f, 0.36f, t)); // Центральная горка крупных кратеров.
                }
            }
            Vector2 pt = new Vector2(x, z); // Точка в плане.
            for (int i = 0; i < _plateaus.Count; i++) // Открытые проходимые плато (ровная столовая вершина + крутой уступ).
            {
                Plateau pl = _plateaus[i]; // Плато.
                float d = Vector2.Distance(pt, pl.Center); // Расстояние до центра.
                if (d >= pl.Radius) continue; // Вне плато.
                float w = 1f - LunarMath.Smooth(pl.Radius * 0.60f, pl.Radius, d); // Ровная вершина (60% радиуса) и крутой уступ.
                h = Mathf.Lerp(h, pl.Top + (h - RawRelief(x, z)) * 0.06f, w); // Выравниваем к высоте плато с лёгкой фактурой.
            }
            for (int i = 0; i < _canyons.Count; i++) // Глубокие каньоны и разломы.
            {
                Canyon c = _canyons[i]; // Каньон.
                float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue; // Быстрый отсев по габаритам.
                for (int k = 0; k < c.Pts.Length; k++) { Vector2 p = c.Pts[k]; if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x; if (p.y < minZ) minZ = p.y; if (p.y > maxZ) maxZ = p.y; }
                if (x < minX - c.HalfWidth || x > maxX + c.HalfWidth || z < minZ - c.HalfWidth || z > maxZ + c.HalfWidth) continue; // Вне габаритов каньона.
                float d = DistanceToPolyline(c.Pts, x, z); // Расстояние до оси каньона.
                if (d >= c.HalfWidth) continue; // Вне каньона.
                float w = 1f - LunarMath.Smooth(c.HalfWidth * 0.48f, c.HalfWidth, d); // Крутые стены и широкое плоское дно.
                h -= c.Depth * w; // Прорезаем каньон.
            }
            for (int i = 0; i < _ridges.Count; i++) // Узкие скалистые гребни.
            {
                Ridge r = _ridges[i]; // Гребень.
                float d = DistanceToPolyline(r.Pts, x, z); // Расстояние до оси.
                if (d >= r.HalfWidth) continue; // Вне гребня.
                float w = 1f - LunarMath.Smooth(r.HalfWidth * 0.20f, r.HalfWidth, d); // Острый гребень.
                h += r.Height * w; // Поднимаем.
            }
            // --- Периметр карты: высокие многослойные горные хребты (полоса 100–210 м от края) — скрывают обрубленные границы Terrain ---
            float edge = Mathf.Min(Mathf.Min(x - TerrainXMin, TerrainXMin + TerrainSizeX - x), Mathf.Min(z - TerrainZMin, TerrainZMin + TerrainSizeZ - z)); // Расстояние до края карты.
            const float rimBand = 210f; // Ширина горной полосы от края карты.
            if (edge < rimBand) // У края карты.
            {
                float band = 1f - LunarMath.Smooth(100f, rimBand, edge); // 1 у самой кромки (0–100 м), плавный сход к 210 м.
                float r1 = PerlinNoise.RidgedFbm(x * 0.0052f + 3.1f, z * 0.0052f + 7.7f, 4, 2.1f, 0.5f, Seed + 811); // Главный хребет (острые пики, 4 октавы).
                float r2 = PerlinNoise.RidgedFbm(x * 0.0125f + 17.3f, z * 0.0125f + 5.9f, 3, 2.05f, 0.5f, Seed + 823); // Второй ярус скал.
                float n3 = PerlinNoise.Fbm(x * 0.0031f + 9.4f, z * 0.0031f + 2.6f, 3, 2.02f, 0.5f, Seed + 839); // Крупные массивы.
                float wall = 130f + 90f * r1 + 40f * r2 + 30f * n3; // Высота горной стены 130…290 м над диким рельефом.
                float front = Mathf.Pow(band, 1.35f); // Плавный подъём от предгорий (100–210 м от края).
                float crest = LunarMath.Smooth(0f, 80f, 80f - Mathf.Max(0f, edge)); // У самой кромки — максимальная высота (перекрывает обзор пустоты).
                h += front * wall * (0.70f + 0.30f * crest); // Горный массив.
                // Многослойные скалы: террасы-ярусы (≈26 м) на склонах хребта (только приподнимают, не срезают пики).
                float q = h / 26f, qi = Mathf.Floor(q), fq = q - qi; float stepped = (qi + LunarMath.Smooth(0.24f, 0.76f, fq)) * 26f;
                h = Mathf.Lerp(h, Mathf.Max(h, stepped), Mathf.Clamp01(band) * 0.30f);
            }
            return h; // Итоговая высота дикого рельефа.
        }

        // Маска вала/выбросов кратера в точке (0..1) — для покраски слоя CraterRim (светлый лунный камень).
        public float CraterRimWeight(float x, float z)
        {
            if (_craterGrid == null) return 0f; // Нет кратеров.
            int gx = Mathf.FloorToInt(x / CraterCell) - _craterMinX, gz = Mathf.FloorToInt(z / CraterCell) - _craterMinZ; // Ячейка.
            if (gx < 0 || gz < 0 || gx >= _craterW || gz >= _craterH) return 0f; // Вне сетки.
            List<int> cell = _craterGrid[gz * _craterW + gx]; // Кандидаты.
            float best = 0f; // Максимум по кратерам.
            for (int k = 0; k < cell.Count; k++) // По кратерам ячейки.
            {
                Crater c = _craters[cell[k]]; // Кратер.
                float dx = x - c.Center.x, dz = z - c.Center.y; // Смещение.
                float t = Mathf.Sqrt(dx * dx + dz * dz) / c.Radius; // Нормированное расстояние.
                if (t > 1.55f) continue; // Вне влияния.
                float rimT = (t - 0.97f) / 0.20f; // Вал.
                float rim = Mathf.Exp(-rimT * rimT); // Гауссов профиль вала.
                float ejecta = t > 0.98f ? (1f - LunarMath.Smooth(0.98f, 1.55f, t)) * 0.62f : 0f; // Выбросы за валом.
                float w = Mathf.Max(rim, ejecta); // Итог кратера.
                if (w > best) best = w; // Максимум.
            }
            return best; // 0..1.
        }

        // Дикая высота поверхности без полки дороги: Perlin-рельеф (шаг 1) + ровные старт/финиш + площадки боковых лут-зон.
        // Полка дороги и откосы обочин накладываются отдельным проходом шага 2 (SetHeights/ApplyRoadCorridorPass).
        public float WildSurfaceHeight(float x, float z)
        {
            float h = BaseHeight(x, z); // Дикий рельеф шага 1 (Perlin, кратеры, каньоны, уступы, плато).
            int last = RoutePoints.Length - 1; // Последняя точка.
            float dStart = Vector2.Distance(new Vector2(x, z), new Vector2(RoutePoints[0].x, RoutePoints[0].z)); // До старта.
            float wStart = 1f - LunarMath.Smooth(16f, 42f, dStart); // Стартовая площадка (широкое ровное плато у старта: фургон, трап и подход к нему).
            if (wStart > 0f) h = Mathf.Lerp(h, RouteRadii[0], wStart); // Приплюснуть старт.
            float dEnd = Vector2.Distance(new Vector2(x, z), new Vector2(RoutePoints[last].x, RoutePoints[last].z)); // До финиша.
            float wEnd = 1f - LunarMath.Smooth(20f, 52f, dEnd); // Финальная площадка (широкое ровное плато под взлёт).
            if (wEnd > 0f) h = Mathf.Lerp(h, RouteRadii[last], wEnd); // Приплюснуть финиш.
            for (int i = 0; i < _sidePois.Count; i++) // Боковые лут-зоны: мягко выравниваем площадку под точку интереса.
            {
                SidePoi poi = _sidePois[i]; // Зона.
                float dx = x - poi.XZ.x, dz = z - poi.XZ.y; // Смещение в плане.
                float d = Mathf.Sqrt(dx * dx + dz * dz); // Расстояние до центра.
                if (d >= poi.Radius * 1.5f) continue; // Далеко.
                float w = 1f - LunarMath.Smooth(poi.Radius * 0.72f, poi.Radius * 1.45f, d); // Ровная середина и плавный съезд.
                h = Mathf.Lerp(h, poi.Pos.y, w); // Выравниваем к высоте площадки.
            }
            return h; // Готово.
        }

        // Множитель безопасной площадки у чекпоинтов/почтоматов вдоль трассы s (0..1): 1 — середина стоянки, 0 — обычная дорога.
        // Те же 9 чекпоинтов, что и в WorldBootstrap.BuildCheckpoints (старт, 7 промежуточных на границах биомов, финиш).
        public float CheckpointPadFactor(float s)
        {
            float L = RouteActualLength; // Длина маршрута.
            float best = 0f; // Максимум по чекпоинтам.
            for (int i = 0; i < 9; i++) // 9 стоянок.
            {
                float c = i == 8 ? L - 1f : (i / 8f) * (L - 2f); // Дуга чекпоинта (как в BuildCheckpoints).
                float d = Mathf.Abs(s - c); // Расстояние вдоль трассы до стоянки.
                if (d >= SafePadFade) continue; // Вне площадки.
                float w = 1f - LunarMath.Smooth(SafePadCore, SafePadFade, d); // 1 в ядре стоянки, 0 на краю перехода.
                if (w > best) best = w; // Максимум.
            }
            return best; // 0..1.
        }

        // Раскрыт ли разлом под мостом в точке s (внутри — полку дороги не выравниваем, там пропасть и 3D-мост).
        public bool IsRiftOpenAt(float s)
        {
            for (int i = 0; i < BridgeCenters.Length; i++) if (Mathf.Abs(s - BridgeCenters[i]) < RiftOpenHalf) return true; // Внутри раскрытия разлома.
            return false; // Обычная земля/подход к мосту.
        }

        // Выравнивание полки дороги в точке: возвращает вес выравнивания (1 — плоско на высоте дороги, 0 — вне зоны влияния)
        // и высоту дороги roadY. Ширина: полка 18 м (RoadShelfHalfWidth=9), широкие плавные откосы обочин 14 м (RoadShoulderWidth), у чекпоинтов —
        // безопасные площадки полушириной 14 м. На раскрытии разломов (IsRiftOpenAt) полка не выравнивается.
        public bool TryRoadFlatten(float x, float z, out float roadY, out float weight, float wildHeight = float.NaN)
        {
            roadY = 0f; weight = 0f; // По умолчанию — без влияния.
            int best; float dist; // Ближайшая точка трассы.
            if (!NearestRouteFast(x, z, SafePadHalfWidth + RoadShoulderWidth, out best, out dist)) return false; // Вне зоны дороги/площадок.
            float sBest = best * StepMeters; // Расстояние вдоль трассы.
            float pad = CheckpointPadFactor(sBest); // Безопасная площадка у чекпоинта/почтомата.
            float half = Mathf.Lerp(RoadShelfHalfWidth, SafePadHalfWidth, pad); // Плоская полуширина: 9 м на трассе, 14 м на стоянках.
            float w = 1f - LunarMath.Smooth(half, half + RoadShoulderWidth, dist); // 1 на полке, плавный откос 14 м, 0 на краю обочины.
            if (w <= 0f) return false; // Вне откоса.
            float ry = RouteRadii[best]; // Высота дороги в ближайшей точке.
            if (IsBridgeAt(sBest)) // На пролёте моста: берега/подходы выравниваем под настил, а само раскрытие разлома оставляем пропастью.
            {
                float wh = float.IsNaN(wildHeight) ? WildSurfaceHeight(x, z) : wildHeight; // Дикая высота до выравнивания.
                float depth = ry - wh; // Насколько грунт ниже полотна (глубина разлома).
                if (depth > 0f) w *= 1f - LunarMath.Smooth(2.5f, 6f, depth); // Глубже 6 м — не выравниваем (под мостом зияет пропасть); у берегов плавный сход.
                if (w <= 0f) return false; // Открытый разлом под мостом.
            }
            roadY = ry; weight = w; // Высота дороги и вес выравнивания.
            return true; // Точка в зоне выравнивания.
        }

        // Аналитическая высота поверхности: дикий рельеф шага 1 + полка дороги/откосы/безопасные площадки шага 2.
        public float AnalyticSurfaceHeight(float x, float z)
        {
            float h = WildSurfaceHeight(x, z); // Дикий рельеф без дороги.
            if (TryRoadFlatten(x, z, out float roadY, out float w, h)) h = Mathf.Lerp(h, roadY, w); // Выравниваем полку дороги и откосы обочин (на мосту глубина разлома сохраняется).
            return h; // Готово.
        }

        // Проход шага 2 по высотам TerrainData: сглаживает/выравнивает сетку высот всех тайлов строго под полкой дороги,
        // широкими откосами обочин (14 м) и безопасными площадками чекпоинтов (14 м). Результат записывается в TerrainData через SetHeights
        // при создании тайлов (CreateTile/CreateTileAsset). Возвращает число изменённых узлов (диагностика/тесты).
        public int ApplyRoadCorridorPass()
        {
            if (_tileHeights == null) return 0; // Сетка ещё не готова.
            const int res = TerrainHeightmapRes; // Разрешение карты высот.
            int changed = 0; // Счётчик изменённых узлов.
            for (int cz = 0; cz < TerrainTilesZ; cz++) // По тайлам Z.
            {
                for (int cx = 0; cx < TerrainTilesX; cx++) // По тайлам X.
                {
                    int idx = cz * TerrainTilesX + cx; float[,] hs = _tileHeights[idx]; // Высоты тайла [z,x].
                    float baseX = TerrainXMin + cx * TerrainTileSize, baseZ = TerrainZMin + cz * TerrainTileSize; // Угол тайла.
                    for (int j = 0; j < res; j++) // Строки по Z.
                    {
                        float z = baseZ + j / (float)(res - 1) * TerrainTileSize; // Мировая Z.
                        for (int i = 0; i < res; i++) // Столбцы по X.
                        {
                            float x = baseX + i / (float)(res - 1) * TerrainTileSize; // Мировая X.
                            float wild = hs[j, i]; // Дикая высота узла до выравнивания (для сохранения глубины разлома под мостом).
                            if (!TryRoadFlatten(x, z, out float roadY, out float w, wild)) continue; // Вне коридора дороги/площадок.
                            float nh = Mathf.Clamp(Mathf.Lerp(wild, roadY, w), TerrainBaseY + 1.5f, TerrainBaseY + TerrainHeightRange - 1.5f); // Плавное выравнивание к высоте дороги.
                            if (Mathf.Abs(nh - hs[j, i]) > 0.0005f) { hs[j, i] = nh; changed++; } // Пишем только при заметном изменении.
                        }
                    }
                }
            }
            return changed; // Число изменённых узлов.
        }

        // Итоговая высота поверхности: после сборки Terrain читается из сетки высот (совпадает с TerrainCollider),
        // до сборки — аналитическая формула.
        public float SurfaceHeight(float x, float z)
        {
            if (_terrainReady && _tileHeights != null) return SampleTerrainHeight(x, z); // Из Terrain (билинейно по сетке высот).
            return AnalyticSurfaceHeight(x, z); // Аналитика на этапе генерации.
        }

        // Билинейная выборка мировой высоты из сетки высот Terrain (та же интерполяция, что у TerrainCollider).
        public float SampleTerrainHeight(float x, float z)
        {
            if (_tileHeights == null) return AnalyticSurfaceHeight(x, z); // Сетка ещё не готова.
            int cx = Mathf.Clamp(Mathf.FloorToInt((x - TerrainXMin) / TerrainTileSize), 0, TerrainTilesX - 1); // Тайл X.
            int cz = Mathf.Clamp(Mathf.FloorToInt((z - TerrainZMin) / TerrainTileSize), 0, TerrainTilesZ - 1); // Тайл Z.
            return SampleTileHeight(cz * TerrainTilesX + cx, x, z); // Выборка из тайла.
        }

        // Билинейная выборка высоты из конкретного тайла (координаты клампятся к границам тайла).
        float SampleTileHeight(int tile, float x, float z)
        {
            float[,] hs = _tileHeights[tile]; // Высоты тайла [z,x].
            int res = hs.GetLength(0); // Разрешение.
            int cx = tile % TerrainTilesX, cz = tile / TerrainTilesX; // Координаты тайла.
            float lx = Mathf.Clamp01((x - (TerrainXMin + cx * TerrainTileSize)) / TerrainTileSize) * (res - 1); // Локальный X в индексах.
            float lz = Mathf.Clamp01((z - (TerrainZMin + cz * TerrainTileSize)) / TerrainTileSize) * (res - 1); // Локальный Z в индексах.
            int x0 = Mathf.Min(res - 2, Mathf.FloorToInt(lx)), z0 = Mathf.Min(res - 2, Mathf.FloorToInt(lz)); // Левый нижний узел.
            float tx = lx - x0, tz = lz - z0; // Веса.
            float h00 = hs[z0, x0], h10 = hs[z0, x0 + 1], h01 = hs[z0 + 1, x0], h11 = hs[z0 + 1, x0 + 1]; // Четыре узла.
            return Mathf.Lerp(Mathf.Lerp(h00, h10, tx), Mathf.Lerp(h01, h11, tx), tz); // Билинейная интерполяция.
        }

        // Строит Unity Terrain: 16 тайлов 1000×1000 м (сетка 2×8, 2000×8000 м) с картой высот 513×513 и TerrainCollider.
        // Высоты — многооктавный Перлин + каньоны + кратеры с валами + уступы + плато; слои реголита — процедурные TerrainLayer.
        void BuildUnityTerrain()
        {
            _terrainReady = false; // На время генерации используем аналитические высоты.
            System.Diagnostics.Stopwatch __t = System.Diagnostics.Stopwatch.StartNew(); // Тайминг этапов.
#if UNITY_EDITOR
            bool bake = !string.IsNullOrEmpty(_bakeOutputDir); // Режим запекания ассетов.
            if (bake) _layerSet = LunarTerrainBuilder.CreateLayersAssets(_bakeOutputDir, Seed, _layerTint); else // Слои-ассеты.
#endif
            _layerSet = LunarTerrainBuilder.CreateLayers(Seed, _layerTint); // 6 слоёв реголита с бесшовными текстурами (рантайм).
            long __tLayers = __t.ElapsedMilliseconds;
            int count = TerrainTilesX * TerrainTilesZ; // Всего тайлов.
            const int res = TerrainHeightmapRes; // Разрешение карты высот.
            _terrains = new Terrain[count]; _terrainDatas = new TerrainData[count]; _tileHeights = new float[count][,]; // Массивы.
            // --- Проход 1: мировые высоты всех тайлов (по аналитической формуле) ---
            for (int cz = 0; cz < TerrainTilesZ; cz++) // По Z.
            {
                for (int cx = 0; cx < TerrainTilesX; cx++) // По X.
                {
                    int idx = cz * TerrainTilesX + cx; // Индекс тайла.
                    float baseX = TerrainXMin + cx * TerrainTileSize, baseZ = TerrainZMin + cz * TerrainTileSize; // Угол тайла.
                    float[,] world = new float[res, res]; // Мировые высоты.
                    for (int j = 0; j < res; j++) // Строки по Z.
                    {
                        float z = baseZ + j / (float)(res - 1) * TerrainTileSize; // Мировая Z.
                        for (int i = 0; i < res; i++) // Столбцы по X.
                        {
                            float x = baseX + i / (float)(res - 1) * TerrainTileSize; // Мировая X.
                            world[j, i] = Mathf.Clamp(WildSurfaceHeight(x, z), TerrainBaseY + 1.5f, TerrainBaseY + TerrainHeightRange - 1.5f); // Дикий рельеф шага 1 (без дороги).
                        }
                    }
                    _tileHeights[idx] = world; // Запоминаем для выборки/альфамап.
                }
            }
            long __tHeights = __t.ElapsedMilliseconds; // Конец прохода диких высот.
            int roadNodes = ApplyRoadCorridorPass(); // Шаг 2: выравнивание TerrainData под широкой полкой дороги (18 м), плавными откосами 14 м и площадками чекпоинтов.
            Debug.Log($"[LunarVan] Road corridor pass: {roadNodes} heightmap nodes flattened/blended (shelf {RoadShelfHalfWidth * 2f:0} m + shoulders {RoadShoulderWidth:0} m)"); // Лог прохода.
            EstimateHeightRange(); // Пороги низин/возвышенностей по фактическому распределению высот.
            // --- Проход 2: нормированные высоты, альфамапы слоёв и создание тайлов Terrain ---
            for (int cz = 0; cz < TerrainTilesZ; cz++) // По Z.
            {
                for (int cx = 0; cx < TerrainTilesX; cx++) // По X.
                {
                    int idx = cz * TerrainTilesX + cx; // Индекс тайла.
                    float baseX = TerrainXMin + cx * TerrainTileSize, baseZ = TerrainZMin + cz * TerrainTileSize; // Угол тайла.
                    float[,] world = _tileHeights[idx]; // Мировые высоты.
                    float[,] norm = new float[res, res]; // Нормированные высоты.
                    for (int j = 0; j < res; j++) for (int i = 0; i < res; i++) norm[j, i] = (world[j, i] - TerrainBaseY) / TerrainHeightRange; // В 0..1.
                    float[,,] alpha = BuildTileAlphamaps(idx, baseX, baseZ); // Веса 6 слоёв реголита.
#if UNITY_EDITOR
                    if (bake) { LunarTerrainBuilder.CreateTileAsset($"{_bakeOutputDir}/Tiles/TerrainTile_{cx}_{cz}.asset", TerrainTileSize, TerrainHeightRange, res, TerrainAlphamapRes, norm, alpha, _layerSet); continue; } // Editor: сохраняем TerrainData как ассет.
#endif
                    TerrainData td; // Данные тайла.
                    Terrain t = LunarTerrainBuilder.CreateTile($"TerrainTile_{cx}_{cz}", _terrainRoot.transform, new Vector3(baseX, TerrainBaseY, baseZ), TerrainTileSize, TerrainHeightRange, res, TerrainAlphamapRes, norm, alpha, _layerSet, out td); // Тайл + TerrainCollider.
                    _terrains[idx] = t; _terrainDatas[idx] = td; // Запоминаем.
                }
            }
            long __tTiles = __t.ElapsedMilliseconds; // Конец прохода альфамап/тайлов.
#if UNITY_EDITOR
            if (bake) { UnityEditor.AssetDatabase.SaveAssets(); UnityEditor.AssetDatabase.Refresh(); Debug.Log($"[LunarVan] Terrain baked to {_bakeOutputDir}: layers={__tLayers} ms, heights={__tHeights - __tLayers} ms, alpha+tiles={__tTiles - __tHeights} ms"); return; } // Editor: ассеты сохранены.
#endif
            // --- Сшиваем соседей (SetNeighbors): без щелей на стыках тайлов ---
            for (int cz = 0; cz < TerrainTilesZ; cz++) // По Z.
            {
                for (int cx = 0; cx < TerrainTilesX; cx++) // По X.
                {
                    int idx = cz * TerrainTilesX + cx; // Индекс.
                    Terrain left = cx > 0 ? _terrains[idx - 1] : null; // Слева (−X).
                    Terrain right = cx < TerrainTilesX - 1 ? _terrains[idx + 1] : null; // Справа (+X).
                    Terrain bottom = cz > 0 ? _terrains[idx - TerrainTilesX] : null; // Сзади (−Z).
                    Terrain top = cz < TerrainTilesZ - 1 ? _terrains[idx + TerrainTilesX] : null; // Спереди (+Z).
                    _terrains[idx].SetNeighbors(left, top, right, bottom); // Соседи.
                }
            }
            _terrainReady = true; // Теперь SurfaceHeight читает сетку Terrain (совпадает с TerrainCollider).
            Debug.Log($"[LunarVan] Terrain phases: layers={__tLayers} ms, heights={__tHeights - __tLayers} ms, alpha+tiles={__tTiles - __tHeights} ms");
        }

        // Оценивает пороги высот для покраски (низины/возвышенности) по выборке из всех тайлов.
        float _lowH = -30f, _highH = 30f; // Границы масок (15-й и 80-й перцентили высот).
        void EstimateHeightRange()
        {
            const int step = 8; // Каждый 8-й узел (≈15 м).
            int res = TerrainHeightmapRes; // Разрешение.
            int per = (res + step - 1) / step; // Отсчётов на сторону тайла.
            int tiles = TerrainTilesX * TerrainTilesZ; // Число тайлов.
            float[] samples = new float[per * per * tiles]; // Выборка высот.
            int n = 0; // Счётчик.
            for (int t = 0; t < tiles; t++) // По тайлам.
            {
                float[,] hs = _tileHeights[t]; // Высоты.
                int tcx = t % TerrainTilesX, tcz = t / TerrainTilesX; float baseX = TerrainXMin + tcx * TerrainTileSize, baseZ = TerrainZMin + tcz * TerrainTileSize; // Угол тайла.
                for (int j = 0; j < res; j += step) for (int i = 0; i < res; i += step) // По узлам выборки.
                {
                    float x = baseX + i / (float)(res - 1) * TerrainTileSize, z = baseZ + j / (float)(res - 1) * TerrainTileSize; // Координаты.
                    float edge = Mathf.Min(Mathf.Min(x - TerrainXMin, TerrainXMin + TerrainSizeX - x), Mathf.Min(z - TerrainZMin, TerrainZMin + TerrainSizeZ - z)); // До края карты.
                    if (edge < 240f) continue; // Горные хребты периметра не искажают пороги покраски внутреннего рельефа.
                    samples[n++] = hs[j, i]; // Копим высоты внутренней части карты.
                }
            }
            System.Array.Sort(samples, 0, n); // Сортируем.
            _lowH = samples[Mathf.Clamp(Mathf.RoundToInt((n - 1) * 0.14f), 0, n - 1)]; // Нижние 14% — низины.
            _highH = samples[Mathf.Clamp(Mathf.RoundToInt((n - 1) * 0.80f), 0, n - 1)]; // Верхние 20% — возвышенности.
            if (_highH - _lowH < 8f) _highH = _lowH + 8f; // Защита от вырождения.
        }

        // Строит альфамапу тайла: контрастные слои — тёмные низины/каньоны, светлые плато, тёмные скалистые склоны,
        // светлые валы кратеров и уплотнённая грунтовая колея (впечена в Terrain, без плоских мешей дороги).
        float[,,] BuildTileAlphamaps(int tile, float baseX, float baseZ)
        {
            const int ares = TerrainAlphamapRes; // Разрешение альфамапы.
            const int L = LunarTerrainBuilder.LayerCount; // Число слоёв.
            float[,,] map = new float[ares, ares, L]; // Результат [z,x,слой].
            float step = TerrainTileSize / ares; // Шаг текселя (~3,9 м).
            float eps = TerrainTileSize / (TerrainHeightmapRes - 1) * 1.5f; // База для градиента склона (~2,9 м).
            float invRange = 1f / Mathf.Max(1f, _highH - _lowH); // Нормировка высоты.
            for (int j = 0; j < ares; j++) // По Z.
            {
                float z = baseZ + (j + 0.5f) * step; // Мировая Z.
                for (int i = 0; i < ares; i++) // По X.
                {
                    float x = baseX + (i + 0.5f) * step; // Мировая X.
                    float h = SampleTerrainHeight(x, z); // Высота (по сетке Terrain).
                    float hL = SampleTerrainHeight(x - eps, z), hR = SampleTerrainHeight(x + eps, z), hD = SampleTerrainHeight(x, z - eps), hU = SampleTerrainHeight(x, z + eps); // Соседи для склона.
                    float slope = Mathf.Sqrt((hR - hL) * (hR - hL) + (hU - hD) * (hU - hD)) / (2f * eps); // Крутизна (м/м).
                    float e01 = Mathf.Clamp01((h - _lowH) * invRange); // 0 — низины, 1 — возвышенности.
                    float low = 1f - LunarMath.Smooth(0.06f, 0.40f, e01); // Тёмные низины/днища каньонов и кратеров.
                    float high = LunarMath.Smooth(0.58f, 0.92f, e01); // Светлые плато и вершины.
                    // Плато: вершина всегда светлый слой (даже если глобальная высота невелика).
                    for (int p = 0; p < _plateaus.Count; p++) // По плато.
                    {
                        Plateau pl = _plateaus[p]; // Плато.
                        float dx = x - pl.Center.x, dz = z - pl.Center.y; // Смещение.
                        if (dx > pl.Radius || dx < -pl.Radius || dz > pl.Radius || dz < -pl.Radius) continue; // Быстрый отсев.
                        float d = Mathf.Sqrt(dx * dx + dz * dz); // Расстояние.
                        if (d < pl.Radius) { float pw = 1f - LunarMath.Smooth(pl.Radius * 0.55f, pl.Radius * 0.95f, d); high = Mathf.Max(high, pw * 0.92f); low *= 1f - pw * 0.8f; } // Плато — светлая ровная вершина.
                    }
                    float steep = LunarMath.Smooth(0.50f, 1.05f, slope); // Крутые скалистые склоны и уступы.
                    float rim = CraterRimWeight(x, z) * (0.78f + 0.22f * PerlinNoise.Fbm(x * 0.02f + 3.3f, z * 0.02f + 8.1f, 2, 2f, 0.5f, Seed + 607)); // Валы и выбросы кратеров.
                    // Уплотнённая грунтовая колея вдоль трассы (впечена в альфамапу SetAlphamaps; на пролётах мостов не рисуется).
                    // Как старая полузанесённая пылью колея от прошлых экспедиций: мягкий тёмный след с лёгкой двухколейной
                    // неоднородностью по ширине и светлым ветровым налётом пыли поверх.
                    float track = 0f, dust = 0f; int best; float dist; // Вес колеи и пыльного налёта.
                    if (NearestRouteFast(x, z, RoadDustFade + 2f, out best, out dist)) // Рядом с трассой.
                    {
                        if (!IsBridgeAt(best * StepMeters)) // Не на мосту.
                        {
                            float w = Mathf.Pow(1f - LunarMath.Smooth(2.5f, RoadDustFade, dist), 1.25f); // Очень мягкий градиент к обочине (до 13 м) — без резких полос и «ребристости».
                            float lat = Mathf.Abs(SignedLateral(x, z, best)); // Боковое смещение от оси.
                            float rutBand = Mathf.Exp(-Mathf.Pow((lat - 1.6f) / 2.4f, 2f)); // Мягкая двухколейная неоднородность (широкая пара рутсов ≈ ±1,6 м).
                            float crown = 0.80f + 0.20f * rutBand; // Между колеями — пыльный гребень.
                            float patch = PerlinNoise.Fbm(x * 0.027f + 5.7f, z * 0.027f + 2.3f, 3, 2.02f, 0.5f, Seed + 701); // Крупные пятна пыли, заносящие колею.
                            track = w * Mathf.Clamp01(0.38f + patch * 0.80f) * crown * 0.72f; // Мягкая полузанесённая старая колея (не глухая заливка).
                            float drift = PerlinNoise.Fbm(x * 0.019f + 7.1f, z * 0.019f + 3.7f, 3, 2.02f, 0.5f, Seed + 733); // Ветровые сугробы пыли.
                            dust = w * LunarMath.Smooth(0.42f, 0.74f, drift) * 0.45f; // Светлый налёт пыли поверх колеи (слой HighlandDust).
                        }
                    }
                    // Последовательное смешивание с приоритетами (сумма весов = 1).
                    float rem = 1f; // Остаток веса.
                    float wTrack = Mathf.Clamp01(track); rem -= wTrack; // Колея.
                    float wRim = Mathf.Clamp01(rim) * 0.88f * rem; rem -= wRim; // Вал кратера.
                    float wScarp = Mathf.Clamp01(steep) * 0.94f * rem; rem -= wScarp; // Крутые склоны/уступы.
                    float wLow = Mathf.Clamp01(low) * 0.90f * rem; rem -= wLow; // Низины.
                    float wHigh = Mathf.Clamp01(high * 0.90f + dust) * 0.90f * rem; rem -= wHigh; // Плато/возвышенности + ветровая пыль на колее.
                    map[j, i, LunarTerrainBuilder.LayerTrack] = wTrack; // Слой 5 — колея.
                    map[j, i, LunarTerrainBuilder.LayerCraterRim] = wRim; // Слой 4 — вал кратера.
                    map[j, i, LunarTerrainBuilder.LayerScarp] = wScarp; // Слой 3 — скалистые склоны.
                    map[j, i, LunarTerrainBuilder.LayerLowland] = wLow; // Слой 2 — низины.
                    map[j, i, LunarTerrainBuilder.LayerHighland] = wHigh; // Слой 1 — плато.
                    map[j, i, LunarTerrainBuilder.LayerBase] = Mathf.Max(0f, rem); // Слой 0 — базовый реголит.
                }
            }
            return map; // Готово.
        }

        // Высота поверхности по мировой точке (используются X и Z).
        public float HeightAt(Vector3 world) => SurfaceHeight(world.x, world.z); // Удобная перегрузка.

        // Мировая точка на поверхности в плане (x,z) с подъёмом lift по вертикали.
        public Vector3 PointOnSurface(float x, float z, float lift = 0f) => new Vector3(x, SurfaceHeight(x, z) + lift, z); // Точка на рельефе.

        // Проекция произвольной мировой точки на поверхность (берём X,Z).
        public Vector3 WorldPoint(Vector3 world) => PointOnSurface(world.x, world.z); // Вниз.

        // То же для совместимости со старым именем.
        public Vector3 WorldPointFromWorld(Vector3 world) => PointOnSurface(world.x, world.z); // Вниз.

        // Индекс точки маршрута по расстоянию s.
        public int RouteIndex(float s) => Mathf.Clamp(Mathf.RoundToInt(s / StepMeters), 0, RoutePoints.Length - 1); // Ограниченный индекс.

        // Точка трассы в плане (X,0,Z) на расстоянии s метров и смещении lateral вправо от направления движения.
        Vector3 RoutePointXZ(float s, float lateral)
        {
            int i = RouteIndex(s); // Индекс.
            Vector3 f = RouteForwardAt(s); // Вперёд.
            Vector3 r = Vector3.Cross(Vector3.up, f).normalized; // Вправо.
            return RoutePoints[i] + r * lateral; // Плановая точка.
        }

        // Мировая точка на поверхности со смещением lateral метров вправо от дороги в точке s (с высотой рельефа).
        public Vector3 RoutePointAt(float s, float lateralMeters, float lift = 0f)
        {
            Vector3 c = RoutePointXZ(s, lateralMeters); // Плановая точка.
            return PointOnSurface(c.x, c.z, lift); // На рельефе.
        }

        // Единичное направление «вперёд» вдоль дороги в точке s (в плоскости XZ).
        public Vector3 RouteForwardAt(float s)
        {
            int i = RouteIndex(s); // Индекс.
            int a = Mathf.Max(i - 2, 0), b = Mathf.Min(i + 2, RoutePoints.Length - 1); // Соседи для сглаженного направления.
            Vector3 d = RoutePoints[b] - RoutePoints[a]; // Разность точек.
            d.y = 0f; // Горизонтально.
            if (d.sqrMagnitude < 1e-5f) return Vector3.forward; // Защита.
            return d.normalized; // Единичный вектор.
        }

        // Единичное направление «вправо» вдоль дороги в точке s.
        public Vector3 RouteRightAt(float s) => Vector3.Cross(Vector3.up, RouteForwardAt(s)).normalized; // Up × Forward = Right.

        // Нормаль плоскости (совместимость).
        public Vector3 RouteDirAt(float s) => Vector3.up; // Всегда вверх.

        // Высота дороги в точке s.
        public float RouteRadiusAt(float s) => RouteRadii[RouteIndex(s)]; // Y дороги.

        // Мировая точка на осевой линии дороги на расстоянии s с подъёмом lift.
        public Vector3 RouteWorldAt(float s, float lift = 0f)
        {
            int i = RouteIndex(s); // Индекс.
            Vector3 p = RoutePoints[i]; // Плановая точка.
            return new Vector3(p.x, RouteRadii[i] + lift, p.z); // Высота дороги + подъём.
        }

        // Ближайшая точка маршрута в плане (полный перебор, для генерации кратеров/тестов).
        void NearestRoute(float x, float z, out int best, out float dist)
        {
            best = 0; float bestSq = float.MaxValue; // Лучший результат.
            for (int i = 0; i < RoutePoints.Length; i++) // По всем точкам трассы.
            {
                float dx = x - RoutePoints[i].x, dz = z - RoutePoints[i].z; // Смещение.
                float sq = dx * dx + dz * dz; // Квадрат расстояния.
                if (sq < bestSq) { bestSq = sq; best = i; } // Минимум.
            }
            dist = Mathf.Sqrt(bestSq); // Расстояние в метрах.
        }

        // Публичное расстояние от мировой точки до ближайшей точки дороги в плане (для правил спавна ресурсов и тестов).
        public float DistanceToRoute(Vector3 worldPos)
        {
            int best; float dist; // Результат.
            NearestRoute(worldPos.x, worldPos.z, out best, out dist); // Ищем.
            return dist; // Расстояние до оси дороги.
        }

        // Быстрая проверка «точка ближе maxDist к оси трассы» по сетке-ускорителю (для расстановки декора шага 3).
        public bool IsNearRoute(float x, float z, float maxDist)
        {
            int best; float dist; int cells = Mathf.Clamp(Mathf.CeilToInt(maxDist / BucketCell), 1, 64); // Радиус ячеек.
            return NearestRouteFastEx(x, z, maxDist, cells, out best, out dist); // Нашли точку трассы ближе maxDist.
        }

        // Публичные описания кратеров и каньонов для наполнения карты 3D-объектами (шаг 3: скалы вокруг кратеров, вдоль каньонов).
        public struct CraterSite { public Vector3 Center; public float Radius; public float Depth; }
        public struct CanyonSite { public Vector2[] Pts; public float HalfWidth; public float Depth; }
        public List<CraterSite> CraterSites()
        {
            List<CraterSite> list = new List<CraterSite>(_craters.Count); // Результат.
            for (int i = 0; i < _craters.Count; i++) list.Add(new CraterSite { Center = new Vector3(_craters[i].Center.x, 0f, _craters[i].Center.y), Radius = _craters[i].Radius, Depth = _craters[i].Depth }); // Копии.
            return list; // Готово.
        }
        public List<CanyonSite> CanyonSites()
        {
            List<CanyonSite> list = new List<CanyonSite>(_canyons.Count); // Результат.
            for (int i = 0; i < _canyons.Count; i++) list.Add(new CanyonSite { Pts = (Vector2[])_canyons[i].Pts.Clone(), HalfWidth = _canyons[i].HalfWidth, Depth = _canyons[i].Depth }); // Копии.
            return list; // Готово.
        }

        // Расстояние от точки (x,z) до ближайшей точки трассы.
        float NearestRouteDistance(float x, float z)
        {
            int best; float dist; // Результат.
            NearestRoute(x, z, out best, out dist); // Ищем.
            return dist; // Расстояние.
        }

        // Применяет пресет качества окружения. Terrain всегда отрисован целиком (16 тайлов 1000×1000 м, TerrainCollider на всех
        // пресетах — физика идентична); радиусы сохраняются для совместимости с HUD/тестами качества.
        public void SetQuality(EnvQualityProfile q)
        {
            _lod1Radius = q.TerrainLod1Radius; _activeRadius = q.TerrainActiveRadius; _lod1Res = q.TerrainLod1Res; _lod2Res = q.TerrainLod2Res; _lod1Shadows = q.Tier >= 3; // Запоминаем профиль.
            // Шаг 4: дистанции/плотность деталей и деревьев Terrain (Detail Distance / Tree Distance) — только визуал, рельеф и коллайдеры те же.
            if (_terrains != null) for (int i = 0; i < _terrains.Length; i++) { Terrain t = _terrains[i]; if (t == null || t.terrainData == null) continue; t.detailObjectDistance = q.DetailObjectDistance; t.detailObjectDensity = q.DetailObjectDensity; t.treeDistance = q.TreeDistance; t.treeBillboardDistance = q.TreeBillboardDistance; }
        }

        // Совместимость: потоковая генерация чанков больше не нужна — весь Terrain построен сразу.
        public void Refresh(Vector3 focus) { /* Terrain статичен */ }

        // Совместимость: каждый кадр ничего не перестраиваем (Terrain уже готов).
        public void UpdateStreaming(Vector3 focus) { /* Terrain статичен */ }

        // Совместимость: очереди чанков больше нет.
        public void ProcessQueue(int maxPerFrame = 4) { /* Terrain статичен */ }

        // Уничтожает Terrain-мир (при перелёте на новую планету): тайлы, TerrainData, TerrainLayer и текстуры слоёв.
        public void Destroy()
        {
            _terrainReady = false; // Высоты больше не читаем.
            if (_ownsTerrainAssets) // Ассеты созданы в рантайме — их нужно освободить (запечённые Resources-ассеты общие, их не трогаем).
            {
                if (_terrainDatas != null) { for (int i = 0; i < _terrainDatas.Length; i++) if (_terrainDatas[i] != null) DestroySafe(_terrainDatas[i]); } // Данные тайлов.
                LunarTerrainBuilder.DestroyLayers(_layerSet); // Слои и текстуры.
            }
            _terrainDatas = null; // Сброс.
            if (_terrainRoot != null) DestroySafe(_terrainRoot); // Тайлы и TerrainCollider.
            _terrainRoot = null; ChunksRoot = null; // Сброс ссылок.
            _layerSet = null; // Сброс.
            _terrains = null; _tileHeights = null; // Массивы.
            _craterGrid = null; _buckets = null; // Сетки-ускорители.
        }

        // Безопасное уничтожение объекта: Destroy в игре, DestroyImmediate в редакторе (самотест).
        static void DestroySafe(Object o)
        {
            if (o == null) return; // Уже нет.
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o); // По режиму.
        }

        // Смешивает слои старой альфамапы (совместимость/тесты): базовый реголит, пыльная колея, акцент и рутсы.
        public static Color BlendAlphamap(Color regolith, Color roadDust, Color accent, Color alpha)
        {
            float wBase = Mathf.Clamp01(alpha.r), wRoad = Mathf.Clamp01(alpha.g), wAccent = Mathf.Clamp01(alpha.b), wRut = Mathf.Clamp01(alpha.a); // Веса слоёв.
            float sum = Mathf.Max(0.0001f, wBase + wRoad + wAccent + wRut); // Нормировка.
            Color c = (regolith * wBase + roadDust * wRoad + accent * wAccent) / sum; // Смешиваем цвета слоёв.
            c *= 1f - wRut * 0.14f; // Вдавленные колеи — лёгкое затемнение (мягко, без резких границ).
            c.a = 1f; // Непрозрачно.
            return c; // Итоговый цвет текселя.
        }

        // Цвет реголита в точке (X,Z) с учётом оттенка биома (используется для мини-превью/совместимости).
        Color RegolithColor(float x, float z, Color tint)
        {
            float sp1 = LunarMath.Fbm(new Vector3(x * 0.022f + 3.1f, z * 0.022f + 7.7f, Seed * 0.017f), Seed + 5, 3, 1f, 2.03f, 0.5f); // Крупные пятна.
            float sp2 = LunarMath.Fbm(new Vector3(x * 0.075f, z * 0.075f, Seed * 0.031f), Seed + 77, 2, 1f, 2.05f, 0.5f); // Средние.
            float grain = LunarMath.Fbm(new Vector3(x * 0.42f, z * 0.42f, Seed * 0.011f), Seed + 191, 1, 1f, 2f, 0.5f); // Зернистость.
            float k = Mathf.Clamp01(sp1 * 0.55f + sp2 * 0.30f + grain * 0.15f + 0.04f); // Смешиваем.
            Color dark = new Color(0.20f, 0.18f, 0.36f) * tint; // Тёмные индиговые «моря».
            Color mid = new Color(0.43f, 0.42f, 0.62f) * tint; // Основной реголит.
            Color light = new Color(0.80f, 0.74f, 0.91f) * tint; // Светлые возвышенности.
            Color c = k < 0.46f ? Color.Lerp(dark, mid, k / 0.46f) : Color.Lerp(mid, light, (k - 0.46f) / 0.54f); // Градиент.
            uint hs = (uint)(Mathf.FloorToInt(x * 6.3f) * 73856093) ^ (uint)(Mathf.FloorToInt(z * 6.3f) * 19349663) ^ (uint)(Seed * 83492791); // Хэш крупинки.
            float rnd = ((hs * 1664525u + 1013904223u) >> 9 & 0xFFFF) / 65535f; // 0..1.
            if (rnd < 0.0008f) c = Color.Lerp(c, new Color(0.55f, 0.95f, 1f) * tint, 0.65f); // Редкий бирюзовый минерал.
            else if (rnd > 0.9993f) c = Color.Lerp(c, new Color(1f, 0.78f, 0.45f) * tint, 0.42f); // Золотистая крупинка.
            return c; // Готово.
        }

        // Боковое смещение точки от оси дороги (знак: + вправо) для ближайшей точки маршрута best (совместимость).
        float SignedLateral(float x, float z, int best)
        {
            Vector3 f = RouteForwardAt(best * StepMeters); // Направление вдоль дороги.
            float rx = f.z, rz = -f.x; // Вектор «вправо» (Up × Forward) = (f.z, -f.x) в плане.
            return (x - RoutePoints[best].x) * rx + (z - RoutePoints[best].z) * rz; // Проекция на «вправо».
        }

        // Создаёт процедурную бесшовную текстуру фантазийного реголита (лавандово-индиговые моря, светлые возвышенности, крапинки) и назначает её материалу.
        public static void ApplyRegolithTexture(Material mat, int seed, Color tint)
        {
            if (mat == null) return; // Нет материала.
            const int size = 256; // Размер.
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGB24, true) { name = $"Regolith_{seed}", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 4 }; // Текстура.
            Color dark = new Color(0.20f, 0.18f, 0.36f) * tint; // Тёмные индиговые «моря».
            Color mid = new Color(0.43f, 0.42f, 0.62f) * tint; // Основной лавандово-серый реголит.
            Color light = new Color(0.80f, 0.74f, 0.91f) * tint; // Светлые сиреневые возвышенности.
            Color[] px = new Color[size * size]; // Пиксели.
            uint grainState = (uint)(seed * 7919 + 31); if (grainState == 0) grainState = 1; // Состояние для крапинок.
            float Tile(float u, float v, float freq, float zOff, int off, int oct) // Бесшовный шум на торе.
            {
                float a = LunarMath.Fbm(new Vector3(u * freq, v * freq, zOff), off, oct, 1f, 2.05f, 0.5f);
                float b = LunarMath.Fbm(new Vector3((u - 1f) * freq, v * freq, zOff), off, oct, 1f, 2.05f, 0.5f);
                float c = LunarMath.Fbm(new Vector3(u * freq, (v - 1f) * freq, zOff), off, oct, 1f, 2.05f, 0.5f);
                float d = LunarMath.Fbm(new Vector3((u - 1f) * freq, (v - 1f) * freq, zOff), off, oct, 1f, 2.05f, 0.5f);
                return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
            }
            for (int y = 0; y < size; y++) // По Y.
            {
                for (int x = 0; x < size; x++) // По X.
                {
                    float u = x / (float)size, v = y / (float)size; // Координаты.
                    float n = Tile(u, v, 4.2f, seed * 0.017f, seed + 5, 3); // Крупные пятна.
                    float n2 = Tile(u, v, 9.5f, seed * 0.031f, seed + 77, 2); // Средние.
                    float grain = Tile(u, v, 27f, seed * 0.011f, seed + 191, 1); // Зернистость.
                    float k = Mathf.Clamp01(n * 0.55f + n2 * 0.30f + grain * 0.15f + 0.04f); // Смешиваем.
                    Color c = k < 0.46f ? Color.Lerp(dark, mid, k / 0.46f) : Color.Lerp(mid, light, (k - 0.46f) / 0.54f); // Градиент.
                    float sp = LunarMath.Next01(ref grainState); // Случайное число.
                    if (sp > 0.9978f) c = Color.Lerp(c, dark * 0.6f, 0.6f); // Тёмная точка-кратер.
                    else if (sp < 0.0022f) c = Color.Lerp(c, new Color(0.55f, 0.95f, 1f) * tint, 0.7f); // Редкий бирюзовый минерал.
                    else if (sp > 0.9970f && sp <= 0.9978f) c = Color.Lerp(c, new Color(1f, 0.78f, 0.45f) * tint, 0.45f); // Золотистая крупинка.
                    px[y * size + x] = c; // Пишем.
                }
            }
            tex.SetPixels(px); // Применяем.
            tex.Apply(true); // С мип-уровнями.
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex); // URP Lit.
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex); // Запасное.
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white); // Цвет уже в текстуре.
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.10f); // Лёгкий лунный блеск.
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f); // Без металличности.
        }
    }
}
