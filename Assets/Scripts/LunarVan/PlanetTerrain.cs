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
        public float RouteLength = RouteLengthDefault; // Длина большого маршрута в метрах (v1.13: 12,94 км, шаг точек 4 м).
        public Transform ChunksRoot; // Родитель всех чанков.
        public Material TerrainMaterial; // Материал поверхности (фантазийный реголит с процедурной текстурой).
        public Material RoadMaterial; // Материал дороги.

        // --- Данные маршрута (заполняются BuildRoute) ---
        public Vector3[] RouteDirs; // Нормаль плоскости в каждой точке (всегда Vector3.up) — совместимость.
        public Vector3[] RoutePoints; // Точки маршрута в плане (X, 0, Z).
        public float[] RouteRadii; // Высота дороги (Y) в каждой точке.
        public float[] RouteArc; // Пройденное расстояние вдоль маршрута.
        public float RouteActualLength; // Фактическая длина маршрута.

        // --- v1.13: маршрут «Долина → колоссальный горный массив 2500 м с серпантином и мостами» ---
        public static readonly Vector2 MountainCenter = new Vector2(0f, 4800f); // Центр колоссальной горы в плане (X,Z).
        public const float MountainBaseRadius = 2000f; // Радиус подножия горы (м): долина на юге, гигантский массив занимает всю северную половину карты.
        public const float MountainTopHeight = 2500f; // v1.13: высота плоской вершины (2500 м над долиной; Terrain до +3350 м, range 3500 м).
        public const float SummitFlatRadius = 95f; // Радиус плоской площадки на вершине (м) вокруг финальной станции эвакуации.
        public const float RouteLengthDefault = 12940f; // v1.13: полная длина маршрута: 3120 м долины + 9820 м затяжного серпантина (≈14°).
        public float ClimbStartArc { get; private set; } = 3120f; // Дуга подножия горы (начало серпантина), м.
        public int ClimbStartIndex { get; private set; } = 780; // Индекс маршрута у подножия.
        public bool IsClimbArc(float s) => s >= ClimbStartArc; // Точка на серпантине подъёма.
        // v1.13: 10 чекпоинтов: старт, 3 в долине, подножие, 4 перевала-площадки на серпантине и финишная станция на вершине.
        public static readonly float[] CheckpointFractions = { 0f, 0.0680167f, 0.135415f, 0.221054f, 0.241150f, 0.446128f, 0.635956f, 0.802906f, 0.924409f, 1f };
        public float CheckpointArc(int i) { float L = RouteActualLength; int last = CheckpointFractions.Length - 1; if (i >= last) return L - 1f; return CheckpointFractions[Mathf.Clamp(i, 0, last)] * (L - 2f); } // Дуга чекпоинта i.
        // v1.13: радиальный профиль колоссального массива (u = расстояние от центра / MountainBaseRadius): плоская вершина 2500 м (r ≤ 80 м),
        // террасы-полки под виражи серпантина и крутые скальные стены между ними (до 76°), плавное подножие у долины.
        static readonly float[] MountainProfileU = { 0f, 0.02f, 0.04f, 0.05f, 0.06f, 0.07f, 0.08f, 0.10f, 0.12f, 0.14f, 0.16f, 0.18f, 0.20f, 0.22f, 0.24f, 0.26f, 0.28f, 0.30f, 0.32f, 0.35f, 0.38f, 0.42f, 0.46f, 0.50f, 0.54f, 0.58f, 0.62f, 0.66f, 0.70f, 0.74f, 0.78f, 0.82f, 0.86f, 0.90f, 0.94f, 0.97f, 1.00f };
        static readonly float[] MountainProfileH = { 2500f, 2500f, 2500f, 2473f, 2468f, 2463f, 2457f, 2440f, 2415f, 2387f, 2364f, 2349f, 2339f, 2328f, 2307f, 2265f, 2204f, 2140f, 2092f, 2062f, 2043f, 1934f, 1752f, 1663f, 1635f, 1476f, 1216f, 1108f, 1076f, 867f, 544f, 417f, 390f, 254f, 53f, 10f, 0f };
        public static float MountainProfileHeight(float u)
        {
            if (u <= MountainProfileU[0]) return MountainProfileH[0]; // Вершина.
            if (u >= MountainProfileU[MountainProfileU.Length - 1]) return 0f; // Подножие/вне горы.
            for (int i = 0; i < MountainProfileU.Length - 1; i++)
            {
                if (u > MountainProfileU[i + 1]) continue; // Ищем сегмент.
                float t = Mathf.InverseLerp(MountainProfileU[i], MountainProfileU[i + 1], u); // Локальный прогресс.
                return Mathf.Lerp(MountainProfileH[i], MountainProfileH[i + 1], Mathf.SmoothStep(0f, 1f, t)); // Плавная интерполяция.
            }
            return 0f; // Запас.
        }

        // --- Настройки Unity Terrain (v1.16): остров 6000×10000 м в бескрайнем океане; высота до 3350 м (TerrainData.size.y = 3500 м) ---
        public const float TerrainXMin = -3000f; // Левый край карты (X): запас суши и океанского шельфа вокруг Горного массива.
        public const float TerrainZMin = -1500f; // Задний край карты (Z): южный океанский шельф перед стартом (старт маршрута на z=0).
        public const float TerrainSizeX = 6000f; // Ширина карты (X): 6 тайлов по 1000 м.
        public const float TerrainSizeZ = 10000f; // Длина карты (Z): 10 тайлов (шельфы + долина + массив).
        public const float TerrainTileSize = 1000f; // Сторона одного тайла Terrain (м).
        public const int TerrainTilesX = 6; // Тайлов по X.
        public const int TerrainTilesZ = 10; // Тайлов по Z (всего 60 тайлов 1000×1000 м).
        public const int TerrainHeightmapRes = 513; // Разрешение карты высот тайла (шаг ~1,95 м).
        public const int TerrainAlphamapRes = 512; // Разрешение альфамапы слоёв тайла (шаг ~1,95 м — плавные края колеи без «ребристости»).
        public const float TerrainBaseY = -150f; // Нижняя граница высот Terrain.
        public const float TerrainHeightRange = 3500f; // v1.13: TerrainData.size.y = 3500 м (−150..+3350 м): вершина 2500 м + рельеф.
        public const float WaterLevel = -20f; // v1.16: уровень океана (−20 м): все края острова плавно уходят под воду, маршрут (мин −4,2 м) остаётся на суше.
        public const float CoastBandWidth = 700f; // v1.16: ширина берегового склона от линии побережья до полной высоты суши (плавный спуск в воду со всех 4 сторон).
        public const float SeaFloorY = -55f; // Глубина океанского дна у края Terrain (ниже уровня воды на 35 м; без скальных «заборов»).
        public const float KillY = -70f; // v1.13: аварийная граница смерти ниже океанского дна (−55 м) и стартовой долины (−50 м).
        public const float MinCameraFarClip = 6000f; // v1.13: минимальная дальняя плоскость обзора (фактически 16000 м — видна вся долина и планеты).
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
        public const float RoadShelfHalfWidth = 5.4f; // v1.13: полуширина плоской полки дороги = 10,8 м (ширина полотна 9–11 м; броневик ~4,2 м + запас на разъезд).
        public const float RoadShoulderWidth = 9.0f; // Ширина плавного откоса обочин 9 м в каждую сторону (на крутом склоне — выразительный скальный откос).
        public const float SafePadHalfWidth = 14.0f; // Полуширина безопасной площадки у чекпоинтов/почтоматов (плоская, на высоте дороги).
        const float SafePadCore = 8f; // Продольное ядро площадки: |s − s_чекпоинта| ≤ 8 м — плоско на всю ширину площадки.
        const float SafePadFade = 18f; // Плавный переход безопасной площадки вдоль трассы (8…18 м).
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

        public static BiomeType BiomeOrderAt(int section) => SectionBiomes[Mathf.Clamp(section, 0, SectionBiomes.Length - 1)]; // v0.65: тип биома секции по индексу (для атмосферы/тестов).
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

        // --- Мосты через глубокие разломы и ущелья (v1.13: 2 разлома в долине + 4 моста на серпантине) ---
        public enum BridgeKind { ValleyRift = 0, FootCanyon = 1, MidBeam = 2, LongSuspension = 3, FinalSteel = 4 } // Тип/стиль моста.
        struct BridgeSpan { public float S0, S1, Center, Half; public BridgeKind Kind; } // Участок маршрута, где полка земли не выравнивается (едем по мосту).
        readonly List<BridgeSpan> _bridges = new List<BridgeSpan>(); // Все мосты.
        readonly List<Canyon> _bridgeGorges = new List<Canyon>(); // Ущелья под мостами (отдельно от декоративных каньонов).
        public int BridgeCount => _bridges.Count; // Число мостов (6).
        public float BridgeCenterAt(int i) => _bridges[Mathf.Clamp(i, 0, _bridges.Count - 1)].Center; // Дуга центра моста.
        public float BridgeHalfAt(int i) => _bridges[Mathf.Clamp(i, 0, _bridges.Count - 1)].Half; // Полудлина пролёта.
        public BridgeKind BridgeKindAt(int i) => _bridges[Mathf.Clamp(i, 0, _bridges.Count - 1)].Kind; // Стиль моста.
        public string BridgeNameAt(int i) { switch (BridgeKindAt(i)) { case BridgeKind.FootCanyon: return "Каньонный мост у подножия"; case BridgeKind.MidBeam: return "Балочный мост"; case BridgeKind.LongSuspension: return "Длинный подвесной мост"; case BridgeKind.FinalSteel: return "Финальный стальной мост"; default: return "Мост через разлом"; } } // Название для UI/лога.
        public float BridgeGorgeDepthAt(int i) => i >= 0 && i < _bridgeGorges.Count ? _bridgeGorges[i].Depth : 0f; // Глубина ущелья под мостом (м).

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
            try { new PlanetTerrain(temp.transform, seed, 2400f, null, null, RouteLengthDefault, tint); } // Строим и сохраняем ассеты (маршрут 12,94 км, 32 тайла).
            finally { _bakeOutputDir = prev; Object.DestroyImmediate(temp); } // Выключаем режим и убираем временный корень.
            UnityEditor.AssetDatabase.SaveAssets(); UnityEditor.AssetDatabase.Refresh(); // На диск.
        }
#endif

        // v1.13: строит маршрут 12,94 км: долина 3120 м (S-образные повороты, 2 разлома) → подножие (0, 2820) →
        // колоссальный серпантин из 6 затяжных виражей вокруг горы (радиус 1980 → 80 м, ±50°, циклическая плавность без острых углов,
        // минимальный радиус поворота ~29 м) → плоская вершина (0, 4800) на высоте 2500 м. Планировка фиксирована и совпадает с запечённым Terrain.
        void BuildRoutePath()
        {
            int count = Mathf.CeilToInt(RouteLength / StepMeters) + 1; // Число точек (3236 для 12,94 км).
            RoutePoints = new Vector3[count]; RouteDirs = new Vector3[count]; RouteRadii = new float[count]; RouteArc = new float[count]; // Массивы.
            // Опорные точки долины (до подножия): последние две задают прямой заход на серпантин с севера.
            Vector2[] valley =
            {
                new Vector2(0f, 0f), new Vector2(120f, 420f), new Vector2(-40f, 850f), new Vector2(-300f, 1200f), new Vector2(-420f, 1600f),
                new Vector2(-330f, 2050f), new Vector2(-80f, 2400f), new Vector2(40f, 2600f), new Vector2(0f, 2720f), new Vector2(0f, 2820f)
            };
            // Опорные точки серпантина: 6 виражей (радиус 1980→80 м, угол ±50° от южного направления), затем плавный доворот к центру вершины.
            List<Vector2> wp = new List<Vector2>(valley.Length + 180); for (int vi = 0; vi < valley.Length - 1; vi++) wp.Add(valley[vi]); // Последняя точка долины (0,2820) совпадает с первой точкой серпантина — не дублируем.
            const int legs = 6; const float phi = 50f * Mathf.Deg2Rad; const float r0 = 1980f, r1 = 80f; const int nSeg = 24; // Параметры серпантина.
            float dr = (r0 - r1) / legs; // Шаг радиуса на вираж.
            for (int k = 0; k < legs; k++) // По виражам.
            {
                float a0, a1; // Углы начала/конца виража.
                if (k == 0) { a0 = 0f; a1 = phi; } else if ((k & 1) == 1) { a0 = phi; a1 = -phi; } else { a0 = -phi; a1 = phi; } // Чередование сторон.
                for (int j = 0; j <= nSeg; j++) // По точкам виража.
                {
                    if (k > 0 && j == 0) continue; // Первая точка уже добавлена концом предыдущего виража.
                    float t = j / (float)nSeg; float s = CycloidEase(t); float a = Mathf.Lerp(a0, a1, s); float r = (r0 - dr * k) - dr * t; // Плавный угол (нулевая угловая скорость на концах) и линейный радиус.
                    wp.Add(ClimbPolar(a, r)); // Точка в плане.
                }
            }
            float lastA = ((legs - 1) & 1) == 0 ? phi : -phi; // Угол последней точки серпантина.
            for (int j = 1; j <= 12; j++) // Финальный доворот к центру вершины (0, 4800).
            {
                float t = j / 12f; float s = CycloidEase(t); float a = lastA * (1f - s); float r = r1 * (1f - t); // Угол гаснет к 0, радиус к 0.
                wp.Add(ClimbPolar(a, r)); // Точка.
            }
            // Плотная выборка Catmull-Rom (32 подсегмента) и накопление длины дуги.
            const int sub = 32; // Точек на сегмент сплайна (та же константа, что в эталонном расчёте v1.13).
            int wn = wp.Count; Vector2[] dense = new Vector2[(wn - 1) * sub + 1]; int dn = 0; // Плотная полилиния.
            for (int i = 0; i < wn - 1; i++) // По сегментам сплайна.
            {
                Vector2 p0 = i > 0 ? wp[i - 1] : 2f * wp[0] - wp[1]; // Сосед слева.
                Vector2 p1 = wp[i], p2 = wp[i + 1]; // Опорные точки сегмента.
                Vector2 p3 = i + 2 < wn ? wp[i + 2] : 2f * wp[wn - 1] - wp[wn - 2]; // Сосед справа.
                for (int k = 0; k < sub; k++) { float t = k / (float)sub; float t2 = t * t, t3 = t2 * t; dense[dn++] = 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3); } // Catmull-Rom.
            }
            dense[dn++] = wp[wn - 1]; // Последняя точка — точно центр вершины.
            float[] denseArc = new float[dn]; for (int i = 1; i < dn; i++) denseArc[i] = denseArc[i - 1] + Vector2.Distance(dense[i], dense[i - 1]); // Длины дуг.
            float totalDense = denseArc[dn - 1]; // Полная длина сплайна.
            int seg = 0; // Указатель по плотной полилинии.
            for (int i = 0; i < count; i++) // Равномерная привязка к шагу 4 м.
            {
                float target = totalDense * (i / (float)(count - 1)); // Целевая дуга.
                while (seg < dn - 2 && denseArc[seg + 1] < target) seg++; // Ищем сегмент.
                float span = Mathf.Max(1e-5f, denseArc[seg + 1] - denseArc[seg]); float f = Mathf.Clamp01((target - denseArc[seg]) / span); Vector2 p = Vector2.Lerp(dense[seg], dense[seg + 1], f); // Интерполяция.
                RoutePoints[i] = new Vector3(p.x, 0f, p.y); RouteDirs[i] = Vector3.up; RouteArc[i] = i * StepMeters; // Точка/нормаль/дуга.
            }
            RouteActualLength = RouteArc[count - 1]; // 12,94 км.
            // Индекс подножия — ближайшая точка к (0, CZ − r0) = (0, 2820): начало первого виража серпантина.
            Vector2 footPt = ClimbPolar(0f, r0); int foot = 0; float bestD = float.MaxValue;
            for (int i = 0; i < count; i++) { float d = (RoutePoints[i].x - footPt.x) * (RoutePoints[i].x - footPt.x) + (RoutePoints[i].z - footPt.y) * (RoutePoints[i].z - footPt.y); if (d < bestD) { bestD = d; foot = i; } }
            ClimbStartIndex = foot; ClimbStartArc = foot * StepMeters; // Начало серпантина (~3120 м).
            _routeMin = new Vector2(float.MaxValue, float.MaxValue); _routeMax = new Vector2(float.MinValue, float.MinValue); // Границы.
            for (int i = 0; i < count; i++) { _routeMin = Vector2.Min(_routeMin, new Vector2(RoutePoints[i].x, RoutePoints[i].z)); _routeMax = Vector2.Max(_routeMax, new Vector2(RoutePoints[i].x, RoutePoints[i].z)); }
        }

        // v1.13: полиномиально-циклическая плавность S(t) = t − sin(2πt)/(2π): S'(0)=S'(1)=0, S''(0)=S''(1)=0 —
        // нулевая угловая скорость и нулевая кривизна на концах виража, поэтому серпантин получается без острых углов (R ≥ 29 м).
        static float CycloidEase(float t) => t - Mathf.Sin(2f * Mathf.PI * t) / (2f * Mathf.PI); // Плавная S-кривая.

        // Точка серпантина в полярных координатах относительно центра горы: r — расстояние от центра, angleRad — угол от южного направления.
        static Vector2 ClimbPolar(float angleRad, float r) => new Vector2(MountainCenter.x + Mathf.Sin(angleRad) * r, MountainCenter.y - Mathf.Cos(angleRad) * r); // Плановая точка.

        // Совместимость: точка виража в полярных координатах (r, angleDeg).
        static Vector2 PolarApex(float r, float angleDeg) { float a = angleDeg * Mathf.Deg2Rad; return new Vector2(MountainCenter.x + Mathf.Sin(a) * r, MountainCenter.y - Mathf.Cos(a) * r); } // Плановая точка.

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

        // Строит крупные черты рельефа вдоль 12,94-километровой трассы: плато, каньоны, разломы/ущелья под мостами и узкие гребни.
        void GenerateTerrainFeatures()
        {
            _plateaus.Clear(); _canyons.Clear(); _ridges.Clear(); _bridges.Clear(); _bridgeGorges.Clear(); // Чистим.
            float L = RouteActualLength; float climb = ClimbStartArc; float climbLen = L - climb; // Дуги долины и серпантина.
            // --- v1.13: 6 мостов: 2 разлома в долине + 4 моста через глубокие ущелья на серпантине ---
            // 1) Каньонный мост у подножия (узкое ущелье, 48 м); 2) балочный мост (64 м); 3) длинный подвесной мост (130 м) сразу за перевалом №6;
            // 4) финальный стальной мост (90 м) перед самой вершиной.
            float bFoot = climb + 330f; // 3450 м — первый каньон у подножия.
            float bBeam = climb + climbLen * 0.34f; // ≈6459 м — средний балочный мост.
            float halfSusp = 65f; float bSusp = CheckpointArc(6) + SafePadFade + 6f + halfSusp; // ≈8317 м — длинный подвесной сразу за чекпоинтом 6.
            float bSteel = climb + climbLen * 0.885f; // ≈11811 м — финальный стальной перед вершиной.
            AddBridge(2320f, 26f, BridgeKind.ValleyRift); // Разлом в долине (v1.08).
            AddBridge(2720f, 26f, BridgeKind.ValleyRift); // Второй разлом в долине (v1.08).
            AddBridge(bFoot, 24f, BridgeKind.FootCanyon); // Узкий каньон у подножия.
            AddBridge(bBeam, 32f, BridgeKind.MidBeam); // Балочный мост на нижней трети подъёма.
            AddBridge(bSusp, halfSusp, BridgeKind.LongSuspension); // Длинный подвесной/балочный мост над пропастью в середине подъёма.
            AddBridge(bSteel, 45f, BridgeKind.FinalSteel); // Финальный стальной мост перед вершиной.
            // --- Открытые плато (столовые возвышенности; дорога идёт по полкам и перевалам) ---
            AddPlateau(RoutePointXZ(75f, 6f), 150f, 10f); // Стартовое плато.
            AddPlateau(RoutePointXZ(260f, 95f), 85f, 15f); // Боковое плато у первого спуска.
            AddPlateau(RoutePointXZ(555f, -125f), 82f, 10f); // Плато за каньоном.
            AddPlateau(RoutePointXZ(955f, 5f), 160f, 16.5f); // Центральное плато первой секции.
            AddPlateau(RoutePointXZ(1310f, -120f), 105f, 18f); // Дальнее плато.
            AddPlateau(RoutePointXZ(1695f, -8f), 185f, 12f); // Плато перед индустриальной зоной.
            AddPlateau(RoutePointXZ(2360f, 126f), 92f, 20f); // Плато над первым разломом.
            AddPlateau(RoutePointXZ(2980f, -130f), 82f, 16f); // Плато у подножия (перед серпантином).
            // --- Каньоны вдоль трассы (полка между стеной каньона и дорогой) ---
            AddCanyonAlong(385f, 765f, 27f, 20f, 16f, 180f, 4.5f, 0.012f); // v0.63: широкий пологий каньон первого серпантина.
            AddCanyonAlong(1035f, 1425f, -28f, 21f, 18f, 190f, 5f, 0.011f); // Широкий каньон индустриальной зоны (1).
            AddCanyonAlong(2130f, 2890f, 40f, 17f, 18f, 170f, 4f, 0.013f); // Боковой разлом вдоль рифтовой секции (1).
            // Поперечный каньон на s≈890 м: дорога проходит по естественному «мосту» шириной с полотно.
            Vector2[] crossing = new Vector2[9]; // Точки поперечного каньона.
            for (int i = 0; i < crossing.Length; i++) // От левого борта к правому.
            {
                float lat = Mathf.Lerp(-82f, 82f, i / (float)(crossing.Length - 1)); // Смещение поперёк дороги.
                Vector3 p = RoutePointXZ(890f + lat * 0.18f, lat); // Лёгкая диагональ.
                crossing[i] = new Vector2(p.x, p.z); // В плане.
            }
            _canyons.Add(new Canyon { Pts = crossing, HalfWidth = 17f, Depth = 24f }); // v0.63: поперечный каньон шире и мягче (сухопутный мост сохранён).
            // --- v1.13: глубокие ущелья/пропасти под мостами (полка дороги внутри пролёта не выравнивается — под мостом зияет пропасть) ---
            for (int b = 0; b < _bridges.Count; b++) // По мостам.
            {
                BridgeSpan br = _bridges[b]; float c = br.Center; // Центр разлома/ущелья.
                float halfW, depth, extent, diag, wig; // Индивидуальные параметры ущелья.
                switch (br.Kind) // Стиль и масштаб пропасти.
                {
                    case BridgeKind.FootCanyon: halfW = 12f; depth = 90f; extent = 64f; diag = 0.06f; wig = 2.5f; break; // Узкий каньон у подножия.
                    case BridgeKind.MidBeam: halfW = 17f; depth = 170f; extent = 68f; diag = 0.07f; wig = 3.2f; break; // Глубокое ущелье нижней трети.
                    case BridgeKind.LongSuspension: halfW = 23f; depth = 270f; extent = 74f; diag = 0.08f; wig = 4.0f; break; // Огромная пропасть под длинным мостом.
                    case BridgeKind.FinalSteel: halfW = 19f; depth = 215f; extent = 70f; diag = 0.07f; wig = 3.5f; break; // Пропасть перед вершиной.
                    default: halfW = 19f; depth = 42f + (b % 2) * 6f; extent = 80f; diag = 0.10f; wig = 4.0f; break; // Разломы в долине (v1.08).
                }
                Vector2[] rift = new Vector2[15]; // Ломаная поперёк дороги.
                for (int i = 0; i < rift.Length; i++) // От левого борта к правому.
                {
                    float lat = Mathf.Lerp(-extent, extent, i / (float)(rift.Length - 1)); // Смещение поперёк.
                    Vector3 p = RoutePointXZ(c + lat * diag + Mathf.Sin(lat * 0.07f + b) * wig, lat); // Слегка извилистая трещина/ущелье.
                    rift[i] = new Vector2(p.x, p.z); // В плане.
                }
                Canyon gorge = new Canyon { Pts = rift, HalfWidth = halfW, Depth = depth }; // Ущелье.
                _canyons.Add(gorge); _bridgeGorges.Add(gorge); // В общий список каньонов и в список глубин мостов (порядок совпадает с _bridges).
            }
            // --- Узкие скалистые гребни (эффект «полки» между гребнем и обрывом) ---
            AddRidgeAlong(65f, 285f, -35f, 12f, 19f, 210f, 4f, 0.010f); // Гребень слева от старта.
            AddRidgeAlong(430f, 735f, -34f, 12f, 15f, 150f, 4f, 0.013f); // Гребень слева от дороги-полки (первый серпантин).
            AddRidgeAlong(1080f, 1395f, 34f, 13f, 17f, 160f, 5f, 0.012f); // Гребень справа от дороги-полки (индустриальная зона 1).
            AddRidgeAlong(1460f, 1695f, -44f, 15f, 13f, 115f, 5f, 0.014f); // Гребень перед плато.
            AddRidgeAlong(2050f, 2250f, -34f, 14f, 18f, 140f, 4f, 0.012f); // Гребень перед первым мостом.
            AddRidgeAlong(2450f, 2860f, -36f, 14f, 19f, 150f, 5f, 0.011f); // Гребень вдоль второго разлома.
            AddRidgeAlong(2900f, 3080f, 44f, 14f, 18f, 150f, 5f, 0.012f); // Гребень у подножия горы (перед серпантином).
            // --- Открытые проходимые плато по всей карте (вне трассы): столовые возвышенности с ровной вершиной и крутыми уступами ---
            uint ps = (uint)(Seed * 2246822519u + 91u); if (ps == 0) ps = 1; // Детерминированный генератор.
            int extraPlateaus = 0, tries = 0; // Счётчики.
            while (extraPlateaus < 12 && tries < 240) // До 12 дополнительных плато.
            {
                tries++; // Попытка.
                float px = Mathf.Lerp(TerrainXMin + 170f, TerrainXMin + TerrainSizeX - 170f, LunarMath.Next01(ref ps)); // X в пределах карты.
                float pz = Mathf.Lerp(TerrainZMin + 170f, TerrainZMin + TerrainSizeZ - 170f, LunarMath.Next01(ref ps)); // Z в пределах карты.
                float rad = Mathf.Lerp(105f, 185f, LunarMath.Next01(ref ps)); // v0.63: более протяжённые плато.
                if (NearestRouteDistance(px, pz) < rad + 85f) continue; // Не наезжаем на трассу и её полку.
                if (Vector2.Distance(new Vector2(px, pz), MountainCenter) < MountainBaseRadius * 1.08f + rad) continue; // v1.08: не трогаем колоссальную гору.
                bool overlap = false; // Проверка пересечения с другими плато.
                for (int i = 0; i < _plateaus.Count; i++) if (Vector2.Distance(_plateaus[i].Center, new Vector2(px, pz)) < (_plateaus[i].Radius + rad) * 0.85f) { overlap = true; break; }
                if (overlap) continue; // Слишком близко.
                float top = Mathf.Clamp(RawRelief(px, pz) + Mathf.Lerp(6f, 11f, LunarMath.Next01(ref ps)), -8f, 38f); // v0.63: умеренное превышение (пологие проходимые плато).
                _plateaus.Add(new Plateau { Center = new Vector2(px, pz), Radius = rad, Top = top }); // Добавляем.
                extraPlateaus++; // Готово.
            }
        }

        // Находится ли расстояние s внутри пролёта моста (полка рельефа там не выравнивается — едем по мосту).
        public bool IsBridgeAt(float s)
        {
            for (int i = 0; i < _bridges.Count; i++) if (s >= _bridges[i].S0 && s <= _bridges[i].S1) return true; // Внутри пролёта.
            return false; // Обычная дорога.
        }

        // Номер моста по дуге s (−1, если не на мосту/вне пролёта).
        public int BridgeIndexAt(float s)
        {
            for (int i = 0; i < _bridges.Count; i++) if (s >= _bridges[i].S0 && s <= _bridges[i].S1) return i; // Внутри пролёта.
            return -1; // Обычная дорога.
        }

        // Близко ли s к центру одного из мостов (для размещения POI/декора вне разломов).
        public bool NearBridgeCenter(float s, float margin)
        {
            for (int i = 0; i < _bridges.Count; i++) if (Mathf.Abs(s - _bridges[i].Center) < margin) return true; // Рядом с мостом.
            return false; // Нет.
        }

        // v1.13: мост под колёсами/ногами в мировой точке (для тряски и скрипа при проезде, а также тестов).
        public bool TryGetBridgeAtWorld(Vector3 worldPos, out int bridgeIndex, out float s, out float lateral)
        {
            bridgeIndex = -1; s = 0f; lateral = 0f; // По умолчанию не на мосту.
            int best; float dist; // Ближайшая точка трассы.
            if (!NearestRouteFastEx(worldPos.x, worldPos.z, RoadShelfHalfWidth + 1.5f, 2, out best, out dist)) return false; // Вне полотна.
            float sb = best * StepMeters; // Дуга.
            int bi = BridgeIndexAt(sb); if (bi < 0) return false; // Не на пролёте.
            if (dist > RoadShelfHalfWidth + 0.7f) return false; // Сбоку от настила.
            if (Mathf.Abs(worldPos.y - RouteRadii[best]) > 4.0f) return false; // Не на уровне настила (под мостом/над мостом).
            bridgeIndex = bi; s = sb; lateral = SignedLateral(worldPos.x, worldPos.z, best); return true; // На мосту.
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

        // v1.13: регистрирует мост-пролёт [center−half, center+half] с типом/стилем.
        void AddBridge(float center, float half, BridgeKind kind)
        {
            _bridges.Add(new BridgeSpan { Center = center, Half = half, S0 = center - half, S1 = center + half, Kind = kind }); // В список.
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
            _ridges.Add(new Ridge { Pts = pts, HalfWidth = halfWidth * 1.65f, Height = height * 0.68f }); // v0.63: ниже и шире — мягкие протяжённые гряды вместо острых пиков.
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
                if (h.s > ClimbStartArc - 220f) continue; // v1.08: кратеры только в долине (не на серпантине/горе).
                Vector3 c = RoutePointXZ(h.s, h.lat); // Центр в плане.
                if (Vector2.Distance(new Vector2(c.x, c.z), MountainCenter) < MountainBaseRadius * 1.04f) continue; // Вне горы.
                _craters.Add(new Crater { Center = new Vector2(c.x, c.z), Radius = h.radius, Depth = h.s == 120f ? h.depth : h.depth * 0.80f }); // v0.63: пологие кратеры (−20%); герой-кратер у старта сохраняет читаемую чашу.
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
                if (s > ClimbStartArc - 180f) continue; // v1.08: случайные кратеры у трассы только в долине.
                if (Vector2.Distance(new Vector2(c.x, c.z), MountainCenter) < MountainBaseRadius * 1.04f) continue; // Вне горы.
                if (dStart < 45f + r || dEnd < 50f + r) continue; // Не трогаем площадки.
                if (NearestRouteDistance(c.x, c.z) < r * 0.55f + 16f) continue; // Не наезжаем на дорогу.
                bool overlap = false; // Проверка пересечений.
                for (int i = 0; i < _craters.Count; i++) // По существующим кратерам.
                {
                    if (Vector2.Distance(_craters[i].Center, new Vector2(c.x, c.z)) < (_craters[i].Radius + r) * 0.72f) { overlap = true; break; } // Пересекается.
                }
                if (overlap) continue; // Пропускаем.
                float depth = r * Mathf.Lerp(0.15f, 0.24f, LunarMath.Next01(ref state)); // v0.63: пологие кратеры (15–24% радиуса).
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
                if (Vector2.Distance(new Vector2(px, pz), MountainCenter) < MountainBaseRadius * 1.05f + r) continue; // v1.08: вне горы.
                bool overlap = false; // Проверка пересечений с валами соседей.
                for (int i = 0; i < _craters.Count; i++) if (Vector2.Distance(_craters[i].Center, new Vector2(px, pz)) < (_craters[i].Radius + r) * 0.64f) { overlap = true; break; }
                if (overlap) continue; // Пересекается — пропускаем.
                float depth = r * Mathf.Lerp(0.16f, 0.26f, LunarMath.Next01(ref state)); // v0.63: пологие кратеры 16–26% радиуса.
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
            float valleyMax = Mathf.Min(L - 260f, ClimbStartArc - 260f); // v1.08: лут-зоны только в долине (первая половина маршрута).
            for (int i = 0; i < count; i++) // По зонам.
            {
                float s = Mathf.Lerp(420f, valleyMax, i / (float)(count - 1)); // Равномерно по долине до подножия горы.
                if (DistToCheckpointS(s) < 130f) s += 150f; // Не садимся на чекпоинт/почтомат.
                if (NearBridgeCenter(s, 95f)) s += 100f; // Не садимся на разлом/мост.
                s = Mathf.Clamp(s, 260f, valleyMax); // В пределах долины.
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
            for (int i = 0; i < CheckpointFractions.Length; i++) // 9 чекпоинтов.
            {
                float cs = CheckpointArc(i); // Позиция чекпоинта.
                best = Mathf.Min(best, Mathf.Abs(cs - s)); // Расстояние.
            }
            return best; // Результат.
        }

        // v1.13: мосты шириной 10,8 м (в пределах 9–11 м): настил из Blender-модуля BridgeSegment (8 м) с твёрдым BoxCollider под колёса
        // на слое Terrain; фермы/перила вынесены за габарит (x = ±5,42 м). Для каждого стиля — свои материалы, порталы, подвесные башни/тросы.
        public const float BridgeDeckWidth = 10.8f; // Ширина настила (визуал).
        public const float BridgeColliderWidth = 10.8f; // Ширина BoxCollider настила (физика/проезд).
        const float BridgeRailX = 5.42f; // Координата ферм/перил (вне настила, за габаритом фургона).
        const float BridgeLift = 0.06f; // Превышение настила над полкой дороги (без Z-fighting на берегах).
        const float BridgeModelLength = 8f; // Длина Blender-модуля BridgeSegment вдоль Z.
        public int BridgeVisualSegmentCount { get; private set; } // Сколько сегментов-моделей/фолбэков построено (диагностика).
        public bool BridgeModelUsed { get; private set; } // true — использован Blender-модуль BridgeSegment.fbx.

        // Строит 3D-мосты через глубокие разломы/ущелья: сегментные пролёты с BoxCollider на слое Terrain (огибают уклон и изгиб трассы).
        void BuildBridges(Transform parent)
        {
            if (_bridges.Count == 0) return; // Нет мостов.
            Transform root = RuntimeKit.Empty("Bridges", parent).transform; // Контейнер мостов (в сцене, не в потоковых чанках).
            Material steelDark = RuntimeKit.Lit("BridgeDeckSteel", new Color(0.17f, 0.19f, 0.24f), 0.55f, 0.42f); // Тёмный металл настила.
            Material frameSteel = RuntimeKit.Lit("BridgeFrameSteel", new Color(0.42f, 0.46f, 0.52f), 0.65f, 0.38f); // Рама/фермы (сталь).
            Material frameOrange = RuntimeKit.Lit("BridgeFrameOrange", new Color(0.62f, 0.30f, 0.12f), 0.35f, 0.42f); // Ржаво-оранжевая сталь.
            Material railYellow = RuntimeKit.Lit("BridgeRailYellow", new Color(0.88f, 0.56f, 0.16f), 0.25f, 0.36f, new Color(0.25f, 0.14f, 0.03f)); // Жёлтые перила.
            Material railHazard = RuntimeKit.Lit("BridgeRailHazard", new Color(0.92f, 0.72f, 0.18f), 0.2f, 0.34f, new Color(0.32f, 0.2f, 0.04f)); // Жёлто-чёрные перила.
            Material wood = RuntimeKit.Lit("BridgeWood", new Color(0.34f, 0.24f, 0.16f), 0.05f, 0.55f); // Выцветшие доски настила.
            Material woodDark = RuntimeKit.Lit("BridgeWoodDark", new Color(0.20f, 0.14f, 0.10f), 0.05f, 0.60f); // Тёмный брус.
            Material lampAmber = RuntimeKit.Lit("BridgeLamp", new Color(0.95f, 0.62f, 0.25f), 0f, 0.3f, new Color(1.6f, 0.78f, 0.22f)); // Янтарные огни моста.
            Material lampCyan = RuntimeKit.Lit("BridgeLampCyan", new Color(0.45f, 0.86f, 1f), 0f, 0.3f, new Color(0.5f, 1.5f, 2.0f)); // Холодные огни финального моста.
            Material lampRed = RuntimeKit.Lit("BridgeLampRed", new Color(1f, 0.28f, 0.18f), 0f, 0.3f, new Color(1.8f, 0.35f, 0.2f)); // Красные огни.
            Material stripe = RuntimeKit.Lit("BridgeStripe", new Color(0.82f, 0.68f, 0.20f), 0.25f, 0.34f, new Color(0.18f, 0.12f, 0.03f)); // Стёртая жёлтая кромка настила.
            Material concrete = RuntimeKit.Lit("BridgeConcrete", new Color(0.42f, 0.41f, 0.39f), 0.05f, 0.35f); // Бетон устоев.
            GameObject model = Resources.Load<GameObject>("Prototype/Bridges/BridgeSegment"); // Blender-модуль (8 м, настил y=0).
            BridgeModelUsed = model != null; BridgeVisualSegmentCount = 0; // Диагностика.
            float halfDeck = BridgeDeckWidth * 0.5f; // Половина настила (5,4 м).
            for (int b = 0; b < _bridges.Count; b++) // По мостам.
            {
                BridgeSpan br = _bridges[b]; BridgeKind kind = br.Kind; // Параметры моста.
                bool wooden = kind == BridgeKind.FootCanyon || kind == BridgeKind.LongSuspension; // Деревянно-металлические стили.
                Material frameMat = kind == BridgeKind.MidBeam || kind == BridgeKind.FootCanyon ? frameOrange : (kind == BridgeKind.FinalSteel ? frameSteel : frameSteel); // Каркас.
                Material railMat = kind == BridgeKind.FinalSteel || kind == BridgeKind.MidBeam ? railHazard : railYellow; // Перила.
                Material deckTopMat = wooden ? wood : steelDark; // Материал настила (в модели — слот BridgeWoodDeck).
                Material lampMat = kind == BridgeKind.FinalSteel ? lampCyan : lampAmber; // Огни.
                float s0 = br.S0 - 1.2f, s1 = br.S1 + 1.2f; // Пролёт с небольшим заходом на берег.
                float spanLen = s1 - s0; int segs = Mathf.Max(1, Mathf.CeilToInt(spanLen / 7.6f)); // Сегментов на мост (≈8 м, огибают уклон и изгиб).
                float segLen = spanLen / segs; // Длина сегмента по дуге.
                for (int k = 0; k < segs; k++) // По сегментам.
                {
                    float sa = s0 + k * segLen, sb = sa + segLen; // Границы сегмента.
                    Vector3 pa = RouteWorldAt(sa, BridgeLift), pb = RouteWorldAt(sb, BridgeLift); // Верх настила у концов сегмента.
                    Vector3 mid = (pa + pb) * 0.5f; Vector3 chord = pb - pa; float len = chord.magnitude; // Центр, вектор и длина.
                    if (len < 0.01f) { chord = RouteForwardAt(sa); len = 0.1f; } // Защита.
                    Quaternion rot = Quaternion.LookRotation(chord.normalized, Vector3.up); // Наклон вдоль уклона дороги (15° на серпантине).
                    GameObject seg = new GameObject($"Bridge_{b + 1}_{kind}_Seg{k}"); // Сегмент.
                    seg.transform.SetParent(root, false); // В контейнер мостов.
                    seg.transform.position = mid; // Центр на высоте настила.
                    seg.transform.rotation = rot; // Вдоль трассы с учётом уклона.
                    seg.layer = Layers.Terrain; seg.isStatic = true; // Слой поверхности и Static.
                    BoxCollider col = seg.AddComponent<BoxCollider>(); // Твёрдый простой коллайдер под колёса (без MeshCollider).
                    col.size = new Vector3(BridgeColliderWidth, 0.5f, len + 0.9f); col.center = new Vector3(0f, -0.25f, 0f); // Верх коллайдера = y=0 (настил), перекрытие сегментов 0,45 м.
                    if (model != null) // Blender-модуль BridgeSegment: масштабируем по длине сегмента, материалы подменяем на стиль моста.
                    {
                        GameObject vis = Object.Instantiate(model, seg.transform); vis.name = "BridgeSegment"; vis.transform.localPosition = Vector3.zero; vis.transform.localRotation = Quaternion.identity; vis.transform.localScale = new Vector3(1f, 1f, len / BridgeModelLength); // Модуль 8 м → len.
                        ApplyBridgeLook(vis, deckTopMat, frameMat, wooden ? woodDark : frameMat, railMat, lampMat); // Стилевые материалы.
                    }
                    else // Фолбэк без FBX: настил, кромки, фермы и перила из примитивов.
                    {
                        RuntimeKit.Primitive(PrimitiveType.Cube, "Deck", seg.transform, new Vector3(0f, -0.09f, 0f), new Vector3(BridgeDeckWidth, 0.16f, len + 0.12f), deckTopMat, Layers.Prop, false); // Настил.
                        for (int side = -1; side <= 1; side += 2) // Кромки, фермы, перила.
                        {
                            float x = side * BridgeRailX; // Боковая координата.
                            RuntimeKit.Primitive(PrimitiveType.Cube, "DeckEdge", seg.transform, new Vector3(side * (halfDeck - 0.26f), 0.012f, 0f), new Vector3(0.44f, 0.03f, len + 0.08f), stripe, Layers.Prop, false); // Жёлтая кромка.
                            RuntimeKit.Primitive(PrimitiveType.Cube, "TrussBeam", seg.transform, new Vector3(x, 0.40f, 0f), new Vector3(0.18f, 0.22f, len + 0.1f), frameMat, Layers.Prop, false); // Верхний пояс фермы.
                            RuntimeKit.Primitive(PrimitiveType.Cube, "TrussLow", seg.transform, new Vector3(x, -0.34f, 0f), new Vector3(0.16f, 0.28f, len + 0.1f), frameMat, Layers.Prop, false); // Нижний пояс.
                            RuntimeKit.Primitive(PrimitiveType.Cube, "Rail", seg.transform, new Vector3(x, 1.02f, 0f), new Vector3(0.09f, 0.09f, len + 0.1f), railMat, Layers.Prop, false); // Поручень.
                            RuntimeKit.Primitive(PrimitiveType.Cube, "RailMid", seg.transform, new Vector3(x, 0.58f, 0f), new Vector3(0.06f, 0.06f, len + 0.1f), railMat, Layers.Prop, false); // Средняя перекладина.
                            for (int p = 0; p <= 3; p++) // Стойки.
                            {
                                float z = Mathf.Lerp(-len * 0.45f, len * 0.45f, p / 3f); // Позиция по длине.
                                RuntimeKit.Primitive(PrimitiveType.Cube, "Post", seg.transform, new Vector3(x, 0.42f, z), new Vector3(0.10f, 1.20f, 0.10f), frameMat, Layers.Prop, false); // Стойка.
                            }
                        }
                    }
                    BridgeVisualSegmentCount++; // Учтён сегмент.
                }
                // --- Стилевые надстройки моста (порталы/башни/тросы/фермы) ---
                if (kind == BridgeKind.FootCanyon) { BuildBridgeTimberGate(root, s0, woodDark, frameMat, railMat, lampMat); BuildBridgeTimberGate(root, s1, woodDark, frameMat, railMat, lampMat); } // Деревянные ворота каньона.
                else if (kind == BridgeKind.MidBeam) { BuildBridgePortal(root, s0, frameMat, concrete, stripe, lampMat, 6.4f); BuildBridgePortal(root, s1, frameMat, concrete, stripe, lampMat, 6.4f); } // Портал балочного моста.
                else if (kind == BridgeKind.LongSuspension) BuildSuspensionBridgeExtras(root, s0, s1, frameMat, concrete, woodDark, railMat, lampMat); // Башни, тросы и подвесы.
                else if (kind == BridgeKind.FinalSteel) { BuildSteelTrussSides(root, s0, s1, frameSteel, railHazard, stripe, lampCyan); BuildBridgePortal(root, s0, frameSteel, concrete, stripe, lampCyan, 9.2f); BuildBridgePortal(root, s1, frameSteel, concrete, stripe, lampCyan, 9.2f); } // Стальные фермы и высокие порталы.
                // --- Тусклые аварийные огни на въезде/выезде (все мосты) ---
                for (int e = 0; e < 2; e++) // Въезд/выезд.
                {
                    float se = e == 0 ? s0 + 0.4f : s1 - 0.4f; Vector3 p = RouteWorldAt(se, BridgeLift); Vector3 right = RouteRightAt(se); Vector3 fwd = RouteForwardAt(se); // Точка/оси.
                    for (int side = -1; side <= 1; side += 2) // Два борта.
                    {
                        Vector3 lp = p + right * (side * BridgeRailX) + Vector3.up * 1.22f; // Над перилами.
                        CubeWorld(root, "BridgeEntryLamp", lp, new Vector3(0.16f, 0.16f, 0.16f), lampMat, Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(45f, 0f, 45f)); // Ромб-огонёк.
                    }
                }
            }
            string klist = ""; for (int bi = 0; bi < _bridges.Count; bi++) klist += (bi > 0 ? "," : "") + _bridges[bi].Kind; // Список типов.
            Debug.Log($"[LunarVan] Bridges v1.13: count={_bridges.Count}, segments={BridgeVisualSegmentCount}, blenderModel={BridgeModelUsed}, width={BridgeDeckWidth:0.0} m, kinds=[{klist}]"); // Лог.
        }

        // Назначает материалы Blender-модулю BridgeSegment по именам слотов (Wood/Steel/Rail/Glow) и слой Prop.
        static void ApplyBridgeLook(GameObject vis, Material woodOrDeck, Material frame, Material darkWood, Material rail, Material lamp)
        {
            Renderer[] rs = vis.GetComponentsInChildren<Renderer>(true); // Все рендереры модели.
            for (int i = 0; i < rs.Length; i++)
            {
                Transform t = rs[i].transform; SetLayerTree(t.gameObject, Layers.Prop); // Слой декора (визуал не на слое Terrain — коллайдер отдельно).
                rs[i].shadowCastingMode = ShadowCastingMode.On; rs[i].receiveShadows = true; // Тени.
                Material[] mats = rs[i].sharedMaterials; // Слоты материалов.
                for (int m = 0; m < mats.Length; m++)
                {
                    string nm = mats[m] != null ? mats[m].name.ToLowerInvariant() : ""; // Имя слота.
                    if (nm.Contains("rail")) mats[m] = rail; // Перила.
                    else if (nm.Contains("glow") || nm.Contains("lamp")) mats[m] = lamp; // Огни.
                    else if (nm.Contains("dark") || nm.Contains("woodframe")) mats[m] = darkWood; // Тёмный брус/рама.
                    else if (nm.Contains("wood")) mats[m] = woodOrDeck; // Настил/доски.
                    else if (nm.Contains("steel")) mats[m] = frame; // Сталь каркаса.
                    else mats[m] = frame; // Прочее — сталь.
                }
                rs[i].sharedMaterials = mats; // Применяем.
            }
        }

        // Рекурсивно выставляет слой объекту и его детям.
        static void SetLayerTree(GameObject go, int layer)
        {
            go.layer = layer; Transform t = go.transform; for (int i = 0; i < t.childCount; i++) SetLayerTree(t.GetChild(i).gameObject, layer); // Дети.
        }

        // Мировой куб в контейнере мостов (без коллайдера, слой Prop).
        static GameObject CubeWorld(Transform root, string name, Vector3 pos, Vector3 size, Material mat, Quaternion rot)
        {
            return RuntimeKit.Primitive(PrimitiveType.Cube, name, root, pos, size, mat, Layers.Prop, false, 0.25f, rot.eulerAngles); // Через RuntimeKit (URP Lit).
        }

        // Брус/трос между двумя мировыми точками (куб, ориентированный по вектору).
        static GameObject BeamWorld(Transform root, string name, Vector3 a, Vector3 b, float thickness, Material mat)
        {
            Vector3 d = b - a; float len = d.magnitude; if (len < 0.02f) return null; // Защита.
            return CubeWorld(root, name, (a + b) * 0.5f, new Vector3(thickness, thickness, len), mat, Quaternion.LookRotation(d / len, Vector3.up)); // Ориентированный куб.
        }

        // Деревянно-металлические ворота на входе/выходе каньонного моста у подножия.
        void BuildBridgeTimberGate(Transform root, float s, Material wood, Material steel, Material rail, Material lamp)
        {
            Vector3 p = RouteWorldAt(s, BridgeLift); Vector3 right = RouteRightAt(s); Vector3 fwd = RouteForwardAt(s); Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up); // Базис.
            float xw = BridgeRailX + 0.18f; // Стойки чуть снаружи фермы.
            for (int side = -1; side <= 1; side += 2) // Две стойки.
            {
                Vector3 col = p + right * (side * xw) + Vector3.up * 2.45f; // Центр стойки.
                CubeWorld(root, "TimberGatePost", col, new Vector3(0.42f, 5.0f, 0.42f), wood, rot); // Брус.
                CubeWorld(root, "TimberGateFoot", p + right * (side * xw) + Vector3.up * 0.25f, new Vector3(0.90f, 0.5f, 0.90f), steel, rot); // Стальной башмак.
                CubeWorld(root, "TimberGateBand", p + right * (side * xw) + Vector3.up * 3.9f, new Vector3(0.47f, 0.16f, 0.47f), steel, rot); // Стальная стяжка.
                CubeWorld(root, "TimberGateLamp", p + right * (side * xw) + Vector3.up * 5.05f, new Vector3(0.22f, 0.22f, 0.22f), lamp, rot * Quaternion.Euler(45f, 0f, 45f)); // Огонёк.
                Vector3 braceA = p + right * (side * xw) + Vector3.up * 4.15f; Vector3 braceB = p + right * (side * 1.0f) + Vector3.up * 5.7f; BeamWorld(root, "TimberGateBrace", braceA, braceB, 0.16f, wood); // Подкос.
            }
            CubeWorld(root, "TimberGateTop", p + Vector3.up * 5.35f, new Vector3(xw * 2f + 1.2f, 0.36f, 0.44f), wood, rot); // Верхняя перекладина.
            CubeWorld(root, "TimberGateTie", p + Vector3.up * 4.55f, new Vector3(xw * 2f - 0.4f, 0.14f, 0.20f), steel, rot); // Стальная затяжка.
            for (int k = -2; k <= 2; k++) // Жёлтые маркеры на перекладине.
                CubeWorld(root, "TimberGateMarker", p + right * (k * 2.2f) + Vector3.up * 5.56f, new Vector3(0.9f, 0.10f, 0.46f), rail, rot); // Полоса.
        }

        // Промышленный портал (две колонны + ригель + предупреждающие полосы + огни) над въездом/выездом моста.
        void BuildBridgePortal(Transform root, float s, Material frame, Material concrete, Material stripe, Material lamp, float height)
        {
            Vector3 p = RouteWorldAt(s, BridgeLift); Vector3 right = RouteRightAt(s); Vector3 fwd = RouteForwardAt(s); Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up); // Базис.
            float xw = BridgeRailX + 0.32f; // Полуширина портала.
            for (int side = -1; side <= 1; side += 2) // Колонны.
            {
                Vector3 bp = p + right * (side * xw); // Низ колонны.
                CubeWorld(root, "PortalBase", bp - Vector3.up * 0.9f + Vector3.up * 1.1f, new Vector3(1.25f, 2.2f, 1.25f), concrete, rot); // Бетонный устой (уходит в склон).
                CubeWorld(root, "PortalColumn", bp + Vector3.up * (height * 0.5f + 0.4f), new Vector3(0.48f, height, 0.48f), frame, rot); // Стальная колонна.
                for (int st = 0; st < 3; st++) // Предупреждающие полосы на колонне.
                    CubeWorld(root, "PortalHazard", bp + Vector3.up * (1.4f + st * 0.55f) + fwd * -0.255f, new Vector3(0.50f, 0.22f, 0.03f), st % 2 == 0 ? stripe : frame, rot); // Полоса.
                CubeWorld(root, "PortalLamp", bp + Vector3.up * (height + 0.75f), new Vector3(0.26f, 0.26f, 0.26f), lamp, rot * Quaternion.Euler(45f, 0f, 45f)); // Огонь.
                Vector3 braceA = bp + Vector3.up * (height - 1.6f) + right * (-side * 0.25f); Vector3 braceB = bp + right * (-side * 2.0f) + Vector3.up * (height + 0.2f); BeamWorld(root, "PortalBrace", braceA, braceB, 0.20f, frame); // Подкос.
            }
            CubeWorld(root, "PortalHeader", p + Vector3.up * (height + 0.55f), new Vector3(xw * 2f + 1.4f, 0.46f, 0.56f), frame, rot); // Ригель.
            CubeWorld(root, "PortalHeaderStripe", p + Vector3.up * (height + 0.55f) + fwd * -0.30f, new Vector3(xw * 2f - 0.6f, 0.20f, 0.03f), stripe, rot); // Жёлтая полоса ригеля.
            for (int k = -1; k <= 1; k += 2) // Два дополнительных огня на ригеле.
                CubeWorld(root, "PortalHeaderLamp", p + right * (k * 2.4f) + Vector3.up * (height + 0.92f), new Vector3(0.20f, 0.20f, 0.20f), lamp, rot * Quaternion.Euler(45f, 0f, 45f)); // Огонь.
        }

        // Длинный подвесной мост: две H-образные башни 16 м, главные тросы с провисом 6,5 м и вертикальные подвесы к настилу.
        void BuildSuspensionBridgeExtras(Transform root, float s0, float s1, Material frame, Material concrete, Material darkWood, Material rail, Material lamp)
        {
            const float towerH = 16f, sag = 6.5f, cableSide = BridgeDeckWidth * 0.5f + 0.18f; // Высота башен, провис, вынос тросов.
            float[] towers = { s0, s1 }; // Башни на обоих берегах.
            for (int ti = 0; ti < 2; ti++) // По башням.
            {
                float s = towers[ti]; Vector3 p = RouteWorldAt(s, BridgeLift); Vector3 right = RouteRightAt(s); Vector3 fwd = RouteForwardAt(s); Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up); // Базис башни.
                float legX = BridgeRailX + 0.35f; // Полуширина башни.
                for (int side = -1; side <= 1; side += 2) // Две стойки башни.
                {
                    Vector3 bp = p + right * (side * legX); // Низ стойки.
                    CubeWorld(root, "SuspensionFoot", bp - Vector3.up * 1.6f + Vector3.up * 1.8f, new Vector3(1.5f, 3.6f, 1.5f), concrete, rot); // Бетонный фундамент.
                    CubeWorld(root, "SuspensionLeg", bp + Vector3.up * (towerH * 0.5f - 1.2f), new Vector3(0.62f, towerH + 2.4f, 0.62f), frame, rot); // Стальная стойка (от -3.6 м ниже настила до +16 м).
                    CubeWorld(root, "SuspensionSaddle", bp + Vector3.up * (towerH + 0.2f), new Vector3(0.95f, 0.45f, 0.95f), rail, rot); // Седло троса.
                    CubeWorld(root, "SuspensionTowerLamp", bp + Vector3.up * (towerH + 0.75f), new Vector3(0.30f, 0.30f, 0.30f), lamp, rot * Quaternion.Euler(45f, 0f, 45f)); // Огонь башни.
                }
                for (int c = 0; c < 2; c++) // Две горизонтальные связи H-рамы.
                {
                    float hy = c == 0 ? towerH - 0.6f : towerH * 0.52f; // Высота связи.
                    CubeWorld(root, "SuspensionCross", p + Vector3.up * hy, new Vector3(legX * 2f + 0.8f, 0.42f, 0.50f), c == 0 ? rail : frame, rot); // Ригель.
                }
                Vector3 dA = p + right * (-legX) + Vector3.up * 1.2f, dB = p + right * (legX) + Vector3.up * (towerH - 1.4f); BeamWorld(root, "SuspensionX1", dA, dB, 0.22f, frame); // Диагональ 1.
                Vector3 dC = p + right * (legX) + Vector3.up * 1.2f, dD = p + right * (-legX) + Vector3.up * (towerH - 1.4f); BeamWorld(root, "SuspensionX2", dC, dD, 0.22f, frame); // Диагональ 2.
                CubeWorld(root, "SuspensionHazard", p + Vector3.up * 2.2f + right * (-legX) + fwd * -0.32f, new Vector3(0.64f, 0.36f, 0.03f), rail, rot); // Маркер на стойке.
                CubeWorld(root, "SuspensionHazard", p + Vector3.up * 2.2f + right * legX + fwd * -0.32f, new Vector3(0.64f, 0.36f, 0.03f), rail, rot); // Маркер на стойке.
            }
            // Главные тросы и вертикальные подвесы по всей длине пролёта (следуют изгибу и уклону трассы).
            for (int side = -1; side <= 1; side += 2) // Два борта.
            {
                int n = 26; Vector3 prev = Vector3.zero; bool hasPrev = false; // Предыдущая точка троса.
                for (int i = 0; i <= n; i++) // По точкам вдоль пролёта.
                {
                    float u = i / (float)n; float su = Mathf.Lerp(s0, s1, u); // Дуга и прогресс.
                    Vector3 deckP = RouteWorldAt(su, BridgeLift); Vector3 r = RouteRightAt(su); // Точка настила и «вправо».
                    Vector3 top = RouteWorldAt(towers[0], BridgeLift) + Vector3.up * (towerH + 0.15f) + RouteRightAt(towers[0]) * (side * cableSide); // Верх первой башни.
                    Vector3 topB = RouteWorldAt(towers[1], BridgeLift) + Vector3.up * (towerH + 0.15f) + RouteRightAt(towers[1]) * (side * cableSide); // Верх второй башни.
                    Vector3 cp = Vector3.Lerp(top, topB, u) - Vector3.up * (sag * (1f - Mathf.Pow(2f * u - 1f, 2f))); // Трос с провисом (парабола).
                    cp += r * 0f; // (борт уже учтён в top/topB).
                    if (hasPrev) BeamWorld(root, "SuspensionCable", prev, cp, 0.16f, frame); // Сегмент троса.
                    Vector3 deckEdge = deckP + r * (side * (BridgeDeckWidth * 0.5f + 0.16f)) + Vector3.up * 1.08f; // Верх перил.
                    if (i > 0 && i < n && (i % 2 == 0 || i == 1 || i == n - 1)) BeamWorld(root, "SuspensionHanger", deckEdge, cp, 0.065f, darkWood); // Подвес.
                    prev = cp; hasPrev = true; // Запоминаем.
                }
            }
            // Продольные балки жёсткости под настилом (видны сбоку/снизу).
            for (int side = -1; side <= 1; side += 2) // Два борта.
            {
                for (int k = 0; k < 8; k++) // 8 секций балки вдоль пролёта.
                {
                    float sa = Mathf.Lerp(s0, s1, k / 8f), sb = Mathf.Lerp(s0, s1, (k + 1) / 8f); // Границы.
                    Vector3 a = RouteWorldAt(sa, BridgeLift) + RouteRightAt(sa) * (side * (BridgeDeckWidth * 0.5f - 0.3f)) - Vector3.up * 0.42f; // Низ балки A.
                    Vector3 b = RouteWorldAt(sb, BridgeLift) + RouteRightAt(sb) * (side * (BridgeDeckWidth * 0.5f - 0.3f)) - Vector3.up * 0.42f; // Низ балки B.
                    BeamWorld(root, "SuspensionStringer", a, b, 0.26f, frame); // Балка.
                }
            }
        }

        // Финальный стальной мост: высокие боковые фермы (верхний пояс, стойки, диагонали) и жёлтые полосы.
        void BuildSteelTrussSides(Transform root, float s0, float s1, Material frame, Material rail, Material stripe, Material lamp)
        {
            const float trussH = 2.9f; int panels = Mathf.Max(4, Mathf.CeilToInt((s1 - s0) / 5.5f)); // Панели фермы.
            for (int side = -1; side <= 1; side += 2) // Два борта.
            {
                float lat = side * (BridgeRailX + 0.28f); // Боковая координата фермы.
                Vector3 prevBase = Vector3.zero, prevTop = Vector3.zero; // Предыдущие узлы.
                for (int k = 0; k <= panels; k++) // По узлам панелей.
                {
                    float s = Mathf.Lerp(s0, s1, k / (float)panels); Vector3 p = RouteWorldAt(s, BridgeLift); Vector3 right = RouteRightAt(s); // Точка трассы.
                    Vector3 bottom = p + right * lat + Vector3.up * 0.25f; Vector3 top = p + right * lat + Vector3.up * (0.25f + trussH + 0.15f); // Низ/верх фермы.
                    CubeWorld(root, "SteelTrussPost", (bottom + top) * 0.5f, new Vector3(0.24f, trussH + 0.2f, 0.24f), k == 0 || k == panels ? rail : frame, Quaternion.LookRotation(RouteForwardAt(s), Vector3.up)); // Стойка.
                    if (k > 0) // Связи к предыдущему узлу.
                    {
                        BeamWorld(root, "SteelTrussTop", prevTop, top, 0.26f, rail); // Верхний пояс (жёлтый/стальной).
                        BeamWorld(root, "SteelTrussBottom", prevBase, bottom, 0.22f, frame); // Нижний пояс.
                        if ((k & 1) == 1) BeamWorld(root, "SteelTrussDiag", prevBase, top, 0.16f, frame); else BeamWorld(root, "SteelTrussDiag", prevTop, bottom, 0.16f, frame); // Диагональ.
                    }
                    if (k == 0 || k == panels) // Маячок на торцевой стойке.
                        CubeWorld(root, "SteelTrussLamp", top + Vector3.up * 0.35f, new Vector3(0.24f, 0.24f, 0.24f), lamp, Quaternion.Euler(45f, 0f, 45f)); // Огонь.
                    prevBase = bottom; prevTop = top; // Запоминаем.
                }
            }
        }

        // Высоты дороги по спроектированному профилю (крутые подъёмы/спуски, но без резких уступов).
        // Шаг 2 (v1.13): долина — как прежде (рельеф + сглаживание + уклон ≤10%); серпантин горы — инженерный профиль подъёма:
        // 0 → 2500 м за 9820 м (средний уклон ≈14,4°, рабочий диапазон 13,7–15,2° после плавного въезда на первые ~280 м),
        // без буксования и резких перегибов; высоты мостов идут по тому же профилю, под ними зияют ущелья.
        public float MaxRouteCutFill { get; private set; } // Макс. |высота дороги − дикий рельеф| вдоль трассы (диагностика).
        public float MeanRouteCutFill { get; private set; } // Средн. |высота дороги − дикий рельеф| вдоль трассы (диагностика).
        public const float RouteMaxGrade = 0.10f; // Максимальный продольный уклон дороги в долине (10 %).
        public const float FootElevation = 10f; // Высота дороги у подножия горы (начало серпантина), м.
        public const float ClimbRampFraction = 0.03f; // Плавный въезд в подъём (первые 3% серпантина, ≈295 м): уклон 0° → 14,5°.
        public float ClimbGradeMinDeg { get; private set; } // Мин. уклон серпантина после въезда (градусы, диагностика/тесты).
        public float ClimbGradeMaxDeg { get; private set; } // Макс. уклон серпантина (градусы).
        public float ClimbGradeMeanDeg { get; private set; } // Средний уклон серпантина (градусы).
        void ComputeRouteHeights()
        {
            int n = RoutePoints.Length; // Число точек трассы.
            int ci = Mathf.Clamp(ClimbStartIndex, 1, n - 2); // Индекс подножия горы.
            float[] raw = new float[n]; // Дикий рельеф вдоль оси трассы.
            for (int i = 0; i < n; i++) raw[i] = BaseHeight(RoutePoints[i].x, RoutePoints[i].z); // Шаг 1: Perlin, кратеры, плато, гребни, гора.
            // 1) Разломы под мостами долины: высоту на пролёте задаём линейно между берегами (под мостом остаётся пропасть).
            float[] a = (float[])raw.Clone(); // Рабочий массив (только долина).
            for (int b = 0; b < _bridges.Count; b++) // По мостам.
            {
                if (_bridges[b].Center >= ClimbStartArc) continue; // Мосты серпантина идут по инженерному профилю подъёма.
                int i0 = RouteIndex(_bridges[b].S0 - 8f), i1 = RouteIndex(_bridges[b].S1 + 8f); // Берега пролёта ±8 м.
                i0 = Mathf.Clamp(i0, 1, ci - 1); i1 = Mathf.Clamp(i1, i0 + 1, ci - 1); // Границы (в пределах долины).
                float y0 = raw[Mathf.Max(0, i0 - 1)], y1 = raw[Mathf.Min(n - 1, i1 + 1)]; // Высоты берегов.
                for (int i = i0; i <= i1; i++) a[i] = Mathf.Lerp(y0, y1, (i - i0 + 1f) / (i1 - i0 + 2f)); // Линейная вставка между берегами.
            }
            // 2) Поперечный каньон на s≈890 пересекает трассу: задаём высоту на участке [860, 920] линейно между берегами
            //    (естественный сухопутный мост; сам каньон по сторонам остаётся глубоким).
            int c0 = RouteIndex(890f - 30f), c1 = RouteIndex(890f + 30f); c0 = Mathf.Clamp(c0, 1, ci - 1); c1 = Mathf.Clamp(c1, c0 + 1, ci - 1); // Берега каньона.
            float cy0 = raw[c0 - 1], cy1 = raw[c1 + 1]; // Высоты берегов.
            for (int i = c0; i <= c1; i++) a[i] = Mathf.Lerp(cy0, cy1, (i - c0 + 1f) / (c1 - c0 + 2f)); // Линейная вставка над каньоном.
            // 3) Широкое сглаживание долины (box-фильтр ×2, радиус 16 точек = 64 м) — плавные подъёмы и спуски без ступенек.
            float[] s1 = new float[n]; // После первого прохода.
            BoxBlur1D(a, s1, 16); BoxBlur1D(s1, s1, 16); // Два прохода сглаживания.
            // 3б) Плавные длинные подъёмы и спуски долины (волны ~1,5 км и ~0,7 км, амплитуда ±4 м) — выразительный профиль.
            for (int i = 0; i < n; i++) { float s = i * StepMeters; if (s < ClimbStartArc - 120f) { float wm = 1f - LunarMath.Smooth(ClimbStartArc - 420f, ClimbStartArc - 120f, s); s1[i] += (2.6f * Mathf.Sin(s * 0.0042f + 0.6f) + 1.4f * Mathf.Sin(s * 0.0093f + 2.1f)) * wm; } } // Волны только в долине.
            // 4) Ограничение продольного уклона 10% в долине (5 итераций вперёд/назад).
            float maxStep = RouteMaxGrade * StepMeters; // 0.4 м на точку (4 м).
            for (int iter = 0; iter < 5; iter++) // Итерации релаксации уклона.
            {
                for (int i = 1; i < ci; i++) s1[i] = Mathf.Clamp(s1[i], s1[i - 1] - maxStep, s1[i - 1] + maxStep); // Вперёд.
                for (int i = ci - 1; i >= 0; i--) s1[i] = Mathf.Clamp(s1[i], s1[i + 1] - maxStep, s1[i + 1] + maxStep); // Назад.
            }
            BoxBlur1D(s1, s1, 3); // Лёгкое финальное сглаживание изломов ограничителя уклона.
            // 4б) Плавный вывод дороги на высоту подножия FootElevation (10 м) за последние ~400 м долины.
            int blendStart = Mathf.Max(1, ci - 100); // ≈400 м до подножия.
            for (int i = blendStart; i <= ci; i++) { float w = Mathf.SmoothStep(0f, 1f, (i - blendStart) / (float)(ci - blendStart)); s1[i] = Mathf.Lerp(s1[i], FootElevation, w); } // Плавная стыковка с серпантином.
            for (int i = 0; i < ci; i++) RouteRadii[i] = Mathf.Clamp(s1[i], TerrainBaseY + 2f, TerrainBaseY + TerrainHeightRange - 2f); // Высоты долины.
            // 5) v1.13: инженерный профиль серпантина 0 → 2500 м за 9820 м. Уклон g(t) = W(t)·(base + A·sin(8πt − 0.7)) + c·W(t),
            //    где W(t) = SmoothStep(0..1, t/0.03) — плавный въезд с нулевого уклона; c подобран так, чтобы интеграл уклона точно дал 2500 − 10 м.
            float climbLen = (n - 1 - ci) * StepMeters; // Длина подъёма (≈9820 м).
            float delta = MountainTopHeight - FootElevation; // Подъём высоты (2490 м).
            float baseG = delta / climbLen; // Средний уклон (≈0.2536, 14.2–14.4°).
            const int GN = 2048; // Сэмплов профиля уклона.
            float[] rawG = new float[GN + 1], W = new float[GN + 1], grade = new float[GN + 1], cum = new float[GN + 1]; // Массивы профиля.
            float meanRaw = 0f, meanW = 0f; // Средние для нормировки.
            for (int g = 0; g <= GN; g++) // Уклон по прогрессу t.
            {
                float t = g / (float)GN; float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / ClimbRampFraction)); // Плавный въезд.
                float wave = 0.014f * Mathf.Sin(2f * Mathf.PI * 4f * t - 0.7f) * w; // 4 пологие волны уклона ±0.8° (несколько минут подъёма «дышат»).
                rawG[g] = w * (baseG + wave); W[g] = w; // Сырой уклон и вес въезда.
                if (g < GN) { meanRaw += rawG[g]; meanW += W[g]; } // Средние.
            }
            meanRaw /= GN; meanW /= GN; // Средние значения.
            float cAdj = meanW > 1e-5f ? (baseG - meanRaw) / meanW : 0f; // Поправка к уклону после въезда.
            float gMin = float.MaxValue, gMax = float.MinValue, gSum = 0f; int gCnt = 0; // Диагностика уклона после въезда.
            for (int g = 0; g <= GN; g++)
            {
                float t = g / (float)GN; grade[g] = rawG[g] + cAdj * W[g]; // Итоговый уклон.
                if (g > 0) cum[g] = cum[g - 1] + 0.5f * (grade[g - 1] + grade[g]) * (climbLen / GN); // Интеграл уклона (высота).
                if (t > ClimbRampFraction * 1.05f) { if (grade[g] < gMin) gMin = grade[g]; if (grade[g] > gMax) gMax = grade[g]; gSum += grade[g]; gCnt++; } // Рабочий диапазон.
            }
            float cumTotal = Mathf.Max(1e-4f, cum[GN]); // Полный интеграл (= delta).
            for (int i = ci; i < n; i++) // Высоты серпантина по интегралу уклона, точно 10 → 2500 м.
            {
                float t = (i - ci) / (float)(n - 1 - ci); float gf = t * GN; int g0 = Mathf.Clamp((int)gf, 0, GN - 1); float f = gf - g0; // Позиция в профиле.
                float y = FootElevation + delta * Mathf.Lerp(cum[g0], cum[g0 + 1], f) / cumTotal; // Высота дороги.
                RouteRadii[i] = Mathf.Clamp(y, TerrainBaseY + 2f, TerrainBaseY + TerrainHeightRange - 2f); // В допустимый диапазон Terrain.
            }
            RouteRadii[ci] = FootElevation; RouteRadii[n - 1] = MountainTopHeight; // Точные опорные высоты подножия и вершины.
            ClimbGradeMinDeg = gCnt > 0 ? Mathf.Atan(gMin) * Mathf.Rad2Deg : 0f; ClimbGradeMaxDeg = gCnt > 0 ? Mathf.Atan(gMax) * Mathf.Rad2Deg : 0f; ClimbGradeMeanDeg = gCnt > 0 ? Mathf.Atan(gSum / gCnt) * Mathf.Rad2Deg : 0f; // Запоминаем.
            // 6) Диагностика срезок/насыпей (вне пролётов мостов).
            float sum = 0f, maxD = 0f; int cnt = 0; // Накопители.
            for (int i = 0; i < n; i++) // По точкам.
            {
                float s = i * StepMeters; if (IsBridgeAt(s)) continue; // Под мостом не считаем (там пропасть).
                float d = Mathf.Abs(RouteRadii[i] - raw[i]); sum += d; if (d > maxD) maxD = d; cnt++; // Срезка/насыпь.
            }
            MeanRouteCutFill = cnt > 0 ? sum / cnt : 0f; MaxRouteCutFill = maxD; // Диагностика.
            Debug.Log($"[LunarVan] Route profile v1.13: y={MinMax(RouteRadii)} m, foot={ClimbStartArc:0} m, climb={(n - 1 - ci) * StepMeters:0} m, climb grade={ClimbGradeMinDeg:0.0}..{ClimbGradeMaxDeg:0.0}° (mean {ClimbGradeMeanDeg:0.0}°), valley max {RouteMaxGrade * 100f:0}%, cut/fill mean={MeanRouteCutFill:0.00} max={MaxRouteCutFill:0.00} m"); // Лог.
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
            float wx = (PerlinNoise.Fbm(x * 0.00072f + 11.3f, z * 0.00072f + 4.1f, 3, 2.02f, 0.5f, Seed + 17) - 0.5f) * 180f; // Плавное доменное искажение X (широкие массивы).
            float wz = (PerlinNoise.Fbm(x * 0.00072f + 31.7f, z * 0.00072f + 9.4f, 3, 2.02f, 0.5f, Seed + 29) - 0.5f) * 180f; // Плавное доменное искажение Z.
            float px = x + wx, pz = z + wz; // Искажённые координаты.
            float macro = PerlinNoise.Fbm(px * 0.00092f + 3.7f, pz * 0.00092f + 8.2f, 5, 2.02f, 0.5f, Seed + 101); // Широкие массивы и низины (5 октав).
            float mid = PerlinNoise.Fbm(x * 0.0031f + 7.3f, z * 0.0031f + 1.9f, 4, 2.03f, 0.48f, Seed + 211); // Пологие холмы и долины.
            float rolling = PerlinNoise.Fbm(x * 0.0058f + 2.1f, z * 0.0058f + 5.5f, 3, 2.05f, 0.45f, Seed + 307); // Мягкие протяжённые гряды (без острых пиков).
            float detail = PerlinNoise.Fbm(x * 0.027f + 1.7f, z * 0.027f + 3.3f, 3, 2.1f, 0.5f, Seed + 401); // Мелкая фактура.
            // v1.08: в долине (южнее горы) холмы и овраги чуть выразительнее — живописная первая половина маршрута.
            float valleyBoost = 1f + 0.42f * (1f - LunarMath.Smooth(MountainCenter.y - 1900f, MountainCenter.y - 1300f, z));
            return (macro - 0.5f) * 27f + (mid - 0.5f) * 9f * valleyBoost + (rolling - 0.5f) * 7f * valleyBoost + (detail - 0.5f) * 1.8f; // Мягкий рельеф долины/предгорий.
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
                const float step = 7f, phase = 1.7f; // v0.63: пологие террасы с шагом 7 м и мягким подступенком.
                float q = (h - phase) / step, qi = Mathf.Floor(q), f = q - qi; // Номер полки и доля подступенка.
                float stepped = (qi + LunarMath.Smooth(0.22f, 0.78f, f)) * step + phase; // Широкая полка → плавный подступенок → следующая полка.
                h = Mathf.Lerp(h, stepped, terraceMask * 0.46f); // Деликатно смешиваем с природным рельефом.
            }
            // --- Кратеры (сетка-ускоритель): вдавленная чаша, выраженный вал по краям, выбросы и центральная горка ---
            float hBeforeCraters = h; // v0.64: кратеры накладываем ПОВЕРХ плато (иначе плато стирало рельеф кратеров на своих склонах).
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
                    float bowl = 1f - LunarMath.Smooth(0.16f, 1f, t); // v0.63: пологая воронка с мягким переходом к валу.
                    h -= c.Depth * bowl; // Вдавливаем чашу.
                    float rimT = (t - 0.96f) / 0.26f; // Широкий плавный вал на кромке.
                    h += c.Depth * 0.30f * Mathf.Exp(-rimT * rimT); // Мягкий вал по краям кратера.
                    if (t > 1.0f) h += c.Depth * 0.12f * (1f - LunarMath.Smooth(1.0f, 1.62f, t)); // Пологие выбросы (эжекта) за валом.
                    if (c.Radius > 34f && t < 0.32f) h += c.Depth * 0.16f * (1f - LunarMath.Smooth(0f, 0.32f, t)); // Едва заметная центральная горка только у крупных кратеров.
                }
            }
            float craterDelta = h - hBeforeCraters; // Вклад кратеров (чаша/вал/выбросы).
            h = hBeforeCraters; // Сначала применяем плато к базовому рельефу.
            Vector2 pt = new Vector2(x, z); // Точка в плане.
            for (int i = 0; i < _plateaus.Count; i++) // Открытые проходимые плато (ровная столовая вершина + пологий склон).
            {
                Plateau pl = _plateaus[i]; // Плато.
                float d = Vector2.Distance(pt, pl.Center); // Расстояние до центра.
                if (d >= pl.Radius * 1.12f) continue; // Вне плато и его пологого склона.
                float w = 1f - LunarMath.Smooth(pl.Radius * 0.42f, pl.Radius * 1.12f, d); // v0.63: ровная вершина и протяжённый пологий склон (без обрывистых стен).
                h = Mathf.Lerp(h, pl.Top + (h - RawRelief(x, z)) * 0.05f, w * 0.95f); // Мягко выравниваем к высоте плато с лёгкой фактурой.
            }
            h += craterDelta; // v0.64: возвращаем читаемые кратеры поверх плато/склонов (пологая чаша + мягкий вал).
            // --- v1.13: колоссальный массив в северной половине карты: плоская вершина 2500 м, скальные стены и террасы-полки серпантина ---
            float mdx = x - MountainCenter.x, mdz = z - MountainCenter.y; float mu = Mathf.Sqrt(mdx * mdx + mdz * mdz) / MountainBaseRadius; // Нормированный радиус от центра горы.
            if (mu < 1f) { float mh = MountainProfileHeight(mu); float mb = 1f - LunarMath.Smooth(0.86f, 1f, mu); h = Mathf.Lerp(h, Mathf.Max(h, mh), mb); } // Гора доминирует над диким рельефом.
            // --- v1.13: каньоны/ущелья и гребни прорезают уже готовый массив (иначе гора перекрывала бы пропасти под мостами серпантина) ---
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
                float w = 1f - LunarMath.Smooth(r.HalfWidth * 0.12f, r.HalfWidth, d); // v0.63: плавный округлый гребень.
                h += r.Height * w; // Поднимаем.
            }
            // --- v1.16: остров в бескрайнем океане. НИКАКИХ искусственных скальных стен/«заборов» и невидимых барьеров по периметру:
            // волнистая линия побережья (≈250–650 м от края Terrain) и плавный береговой склон 700 м опускают сушу под воду со всех 4 сторон;
            // у самой кромки Terrain — ровное морское дно SeaFloorY (−55 м), скрытое под водой (уровень океана −20 м). ---
            float edge = Mathf.Min(Mathf.Min(x - TerrainXMin, TerrainXMin + TerrainSizeX - x), Mathf.Min(z - TerrainZMin, TerrainZMin + TerrainSizeZ - z)); // Расстояние до края карты.
            float coastNoise = PerlinNoise.Fbm(x * 0.00115f + 23.7f, z * 0.00115f + 11.3f, 4, 2.0f, 0.5f, Seed + 907); // Крупные бухты и мысы (0..1).
            float coastNoise2 = PerlinNoise.Fbm(x * 0.0042f + 5.1f, z * 0.0042f + 9.8f, 3, 2.0f, 0.5f, Seed + 919); // Небольшие изгибы береговой линии.
            float coastBase = 280f + 380f * LunarMath.Smooth(0.20f, 0.80f, coastNoise) + 70f * (coastNoise2 - 0.5f); // Линия побережья: ≈210–700 м от края.
            float inland = edge - coastBase; // > 0 — суша, < 0 — море.
            float landW = LunarMath.Smooth(0f, CoastBandWidth, inland); // 0 — морское дно, 1 — полная высота суши (плавный спуск в воду).
            float seabed = SeaFloorY + 8f * (PerlinNoise.Fbm(x * 0.0031f + 3.3f, z * 0.0031f + 7.2f, 3, 2.02f, 0.5f, Seed + 941) - 0.5f); // Пологие дюны морского дна (±4 м).
            float coastWave = 0.55f * Mathf.Sin(edge * 0.085f + coastNoise * 6.283f) * (1f - landW) * landW * 4f; // Лёгкая ребристость прибойной полосы (не влияет на глубину).
            h = Mathf.Lerp(seabed, h, landW) + coastWave; // Суша плавно опускается под воду; у края карты h ≈ −55 м (под водой).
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
                float rimT = (t - 0.96f) / 0.26f; // Вал (v0.63: шире и мягче).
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
            float wEnd = 1f - LunarMath.Smooth(SummitFlatRadius, SummitFlatRadius + 42f, dEnd); // v1.08: плоская площадка на вершине горы (радиус ~78 м) под финальный чекпоинт/взлётную площадку.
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
            for (int i = 0; i < CheckpointFractions.Length; i++) // 9 стоянок (те же дуги, что в WorldBootstrap.BuildCheckpoints).
            {
                float c = CheckpointArc(i); // Дуга чекпоинта.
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
            for (int i = 0; i < _bridges.Count; i++) if (Mathf.Abs(s - _bridges[i].Center) < _bridges[i].Half - 4f) return true; // Внутри раскрытия разлома.
            return false; // Обычная земля/подход к мосту.
        }

        // Выравнивание полки дороги в точке: возвращает вес выравнивания (1 — плоско на высоте дороги, 0 — вне зоны влияния)
        // и высоту дороги roadY. Ширина: полка 10,8 м (RoadShelfHalfWidth=5,4), откосы обочин 9 м (RoadShoulderWidth), у чекпоинтов —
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

        // v0.65: ближайшая дуга маршрута (s, м) для мировой точки — для атмосферы биомов и ориентиров.
        public float NearestRouteArc(Vector3 worldPos)
        {
            int best = 0; float bestSq = float.MaxValue; // Лучший индекс.
            for (int i = 0; i < RoutePoints.Length; i += 2) { float dx = worldPos.x - RoutePoints[i].x, dz = worldPos.z - RoutePoints[i].z; float sq = dx * dx + dz * dz; if (sq < bestSq) { bestSq = sq; best = i; } } // Грубый проход с шагом 2 точки (8 м).
            int lo = Mathf.Max(0, best - 2), hi = Mathf.Min(RoutePoints.Length - 1, best + 2); for (int i = lo; i <= hi; i++) { float dx = worldPos.x - RoutePoints[i].x, dz = worldPos.z - RoutePoints[i].z; float sq = dx * dx + dz * dz; if (sq < bestSq) { bestSq = sq; best = i; } } // Уточнение вокруг лучшей точки.
            return RouteArc[Mathf.Clamp(best, 0, RouteArc.Length - 1)]; // Пройденный путь вдоль трассы.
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
