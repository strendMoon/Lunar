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

        // --- Настройки чанков (плоская сетка 64×64 м вокруг игрока) ---
        const float ChunkSize = 64f; // Сторона квадратного чанка в метрах.
        const int Lod0Res = 32; // LOD0: 32×32 квада (шаг 2 м), с коллайдером.
        const int Lod1Res = 16; // LOD1: 16×16 квадов (шаг 4 м).
        const int Lod2Res = 8; // LOD2: 8×8 квадов (шаг 8 м).
        const float Lod0Radius = 128f; // Ближняя зона подробного рельефа с коллайдером (не зависит от качества — физика идентична на всех пресетах).
        float _lod1Radius = 320f; // Средняя зона LOD1 (зависит от пресета графики: 200 / 270 / 320 / 420).
        float _activeRadius = 640f; // Дальняя зона отрисовки рельефа (380 / 520 / 640 / 820).
        int _lod1Res = 16; // Разрешение сетки LOD1 (12 / 14 / 16 / 20).
        int _lod2Res = 8; // Разрешение сетки LOD2 (6 / 6 / 8 / 10).
        bool _lod1Shadows; // Тени от LOD1 (только Ультра).
        public float ActiveRadiusNow => _activeRadius; // Текущая дальность рельефа (для тестов/отладки).
        public float Lod1RadiusNow => _lod1Radius; // Текущий радиус LOD1.
        public int Lod1ResNow => _lod1Res; // Текущее разрешение LOD1.
        public int Lod2ResNow => _lod2Res; // Текущее разрешение LOD2.
        const float StepMeters = 4f; // Шаг точек маршрута.
        const float RoadHalfWidth = 4.5f; // Половина ширины выровненной полосы дороги (полотно 4,9 м + обочины).
        const float RoadShoulder = 6f; // Ширина плавного перехода от дороги к дикому рельефу (зона влияния 10,5 м).
        const float TextureTile = 32f; // Через сколько метров повторяется текстура реголита.

        // --- Внутреннее состояние ---
        struct Crater { public Vector2 Center; public float Radius; public float Depth; } // Кратер в плане (X,Z).
        struct Plateau { public Vector2 Center; public float Radius; public float Top; } // Открытое плато: круг с абсолютной высотой вершины.
        struct Canyon { public Vector2[] Pts; public float HalfWidth; public float Depth; } // Каньон вдоль ломаной линии.
        struct Ridge { public Vector2[] Pts; public float HalfWidth; public float Height; } // Узкий скалистый гребень вдоль ломаной.
        class Chunk { public GameObject Go; public Mesh Mesh; public Texture2D Tex; public int Lod; public int Cx; public int Cz; } // Данные одного чанка.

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

        // --- Текстура-альфамапа чанка (аналог TerrainData.SetAlphamaps для сеточного рельефа) ---
        const int Lod0TexRes = 96; // Текселей на чанк LOD0 (1,5 текселя/м).
        const int Lod1TexRes = 48; // LOD1.
        const int Lod2TexRes = 24; // LOD2.
        public const float RoadDustCore = 2.6f; // Полуширина уплотнённой колеи (мягкое смешивание).
        public const float RoadDustFade = 8.5f; // Внешняя граница затухания пыльной колеи.
        readonly List<Crater> _craters = new List<Crater>(); // Кратеры.
        readonly List<Plateau> _plateaus = new List<Plateau>(); // Плато.
        readonly List<Canyon> _canyons = new List<Canyon>(); // Каньоны.
        readonly List<Ridge> _ridges = new List<Ridge>(); // Гребни.
        readonly Dictionary<int, Chunk> _chunks = new Dictionary<int, Chunk>(); // Ключ чанка → данные.
        readonly Dictionary<int, int> _desired = new Dictionary<int, int>(); // Какие чанки и в каком LOD нужны сейчас.
        readonly Queue<int> _queue = new Queue<int>(); // Очередь асинхронной сборки (LOD1/2).
        readonly HashSet<int> _queued = new HashSet<int>(); // Защита от дублей в очереди.
        Vector3 _lastFocus = new Vector3(999999f, 0f, 999999f); // Где строили чанки в прошлый раз.
        Vector2 _routeMin, _routeMax; // Границы маршрута в плане.
        // Сетка-ускоритель поиска ближайшей точки маршрута (ячейки 24×24 м).
        const float BucketCell = 24f; // Размер ячейки (больше зоны влияния дороги 10,5 м).
        int _bucketMinX, _bucketMinZ, _bucketW, _bucketH; // Границы сетки в ячейках.
        List<int>[] _buckets; // В каждой ячейке — индексы точек маршрута.
        // Ленивый кэш цвета биома по клеткам 16×16 м (для текстур чанков вдали от дороги).
        const float BiomeCell = 16f; // Размер клетки кэша.
        int _biomeOriginX, _biomeOriginZ, _biomeW, _biomeH; // Границы кэша (в клетках).
        Color[] _biomeTintCache, _biomeAccentCache; // Цвета биомов по клеткам.
        bool[] _biomeReady; // Готова ли клетка.

        // Профиль высот дороги по расстоянию s: плавные подъёмы, спуски в каньоны и выходы на плато (уклоны до ~11%).
        static readonly float[] ProfileS = { 0f, 150f, 300f, 430f, 600f, 700f, 850f, 1020f, 1140f, 1280f, 1400f, 1550f, 1680f, 1800f, 2200f, 2600f, 3000f, 3400f, 3800f, 4200f, 4600f, 5000f, 5400f, 5800f, 6200f, 6600f, 7000f, 7400f, 7700f, 8000f };
        static readonly float[] ProfileY = { 12f, 11f, 3f, -8f, -10f, 1f, 15f, 17f, 4f, -6f, 1f, 11f, 12f, 12f, 8f, 16f, 10f, 2f, -6f, 2f, 12f, 14f, 6f, -4f, 4f, 12f, 16f, 8f, 12f, 12f };

        // Конструктор: строит маршрут, рельефные объекты, кратеры, высоты и контейнер чанков.
        public PlanetTerrain(Transform parent, int seed, float radius, Material terrainMaterial, Material roadMaterial, float routeLengthOverride = 0f)
        {
            Seed = seed; // Сид.
            Radius = radius; // Справочный радиус (не используется).
            if (routeLengthOverride > 0f) RouteLength = routeLengthOverride; // Длина маршрута из WorldBootstrap (по умолчанию 8000 м).
            TerrainMaterial = terrainMaterial; // Материал рельефа.
            RoadMaterial = roadMaterial; // Материал дороги.
            ChunksRoot = RuntimeKit.Empty("PlanetChunks", parent).transform; // Контейнер чанков.
            BuildRoutePath(); // 1) Трасса дороги в плане (X,Z).
            BuildRouteBuckets(); // 2) Сетка-ускоритель поиска дороги.
            InitBiomeCache(); // 2б) Ленивый кэш биомных оттенков для альфамап-текстур чанков.
            GenerateTerrainFeatures(); // 3) Плато, каньоны, разломы и гребни вдоль трассы.
            GenerateCraters(); // 4) Кратеры разного размера.
            GenerateSidePois(); // 5) Боковые лут-зоны (выровненные площадки в 55–135 м от колеи).
            ComputeRouteHeights(); // 6) Высоты дороги по профилю.
            BuildBridges(parent); // 7) Мосты через глубокие разломы (примитивные коллайдеры, Static).
        }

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
                float yaw = (Mathf.Sin(s * 0.009f + Seed * 0.013f) * 0.020f + Mathf.Sin(s * 0.023f + 1.7f) * 0.010f + Mathf.Sin(s * 0.047f + 0.4f) * 0.0045f) * serp;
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
            _canyons.Add(new Canyon { Pts = crossing, HalfWidth = 11.5f, Depth = 19f }); // Поперечный каньон.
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
                _canyons.Add(new Canyon { Pts = rift, HalfWidth = 15f, Depth = 40f + (b % 2) * 7f }); // Глубокий разлом (40–47 м).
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
            _canyons.Add(new Canyon { Pts = pts, HalfWidth = halfWidth, Depth = depth }); // В список.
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

        // Генерирует кратеры разных размеров: 12 крупных «героев» вдоль трассы + 34 случайных вокруг, не перекрывающих дорогу и площадки.
        void GenerateCraters()
        {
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
                float depth = r * Mathf.Lerp(0.14f, 0.26f, LunarMath.Next01(ref state)); // Глубина.
                _craters.Add(new Crater { Center = new Vector2(c.x, c.z), Radius = r, Depth = depth }); // Добавляем.
                made++; // Ещё один готов.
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

        // Строит металлические мосты через разломы: сегментные пролёты с BoxCollider на слое Terrain (физика/ван не зависят от качества).
        // Визуал слегка приподнят над выровненной полкой (без Z-fighting), дорожная лента на пролётах не рисуется.
        void BuildBridges(Transform parent)
        {
            if (_bridges.Count == 0) return; // Нет мостов.
            Transform root = RuntimeKit.Empty("Bridges", parent).transform; // Контейнер мостов (в сцене, не в потоковых чанках).
            Material deckMat = RuntimeKit.Lit("BridgeDeck", new Color(0.17f, 0.19f, 0.24f), 0.55f, 0.42f); // Тёмный металл настила.
            Material frameMat = RuntimeKit.Lit("BridgeFrame", new Color(0.42f, 0.46f, 0.52f), 0.65f, 0.38f); // Рама/фермы.
            Material railMat = RuntimeKit.Lit("BridgeRail", new Color(0.88f, 0.56f, 0.16f), 0.25f, 0.36f, new Color(0.25f, 0.14f, 0.03f)); // Жёлтые перила.
            Material lampMat = RuntimeKit.Lit("BridgeLamp", new Color(0.95f, 0.62f, 0.25f), 0f, 0.3f, new Color(1.1f, 0.55f, 0.18f)); // Тусклые аварийные огни моста.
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
                    col.size = new Vector3(7.4f, 0.5f, len + 0.25f); col.center = new Vector3(0f, -0.25f, 0f); // Верх коллайдера = y=0 (настил).
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Deck", seg.transform, new Vector3(0f, -0.09f, 0f), new Vector3(7.2f, 0.16f, len + 0.1f), deckMat, Layers.Terrain, false); // Металлический настил (чуть ниже коллайдера).
                    for (int side = -1; side <= 1; side += 2) // Боковые фермы и перила.
                    {
                        float x = side * 3.55f; // Боковая координата.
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
                        for (int side = -1; side <= 1; side += 2) RuntimeKit.Primitive(PrimitiveType.Cube, "BridgeLamp", seg.transform, new Vector3(side * 3.55f, 1.06f, k == 0 ? -len * 0.35f : len * 0.35f), new Vector3(0.12f, 0.12f, 0.12f), lampMat, Layers.Prop, false, 0.25f, new Vector3(45f, 45f, 0f)); // Огонёк.
                    }
                }
            }
        }

        // Высоты дороги по спроектированному профилю (крутые подъёмы/спуски, но без резких уступов).
        void ComputeRouteHeights()
        {
            for (int i = 0; i < RoutePoints.Length; i++) // По всем точкам маршрута.
                RouteRadii[i] = ProfileHeight(i * StepMeters); // Высота из профиля.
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

        // Дикое основание рельефа без дороги и площадок: холмы + плато + каньоны + гребни + кратеры.
        public float BaseHeight(float x, float z)
        {
            Vector3 p = new Vector3(x * 0.0042f + 13.1f, z * 0.0042f + 7.7f, 3.3f); // Крупный шум.
            float macro = LunarMath.Fbm(p, Seed, 5, 1f, 2.03f, 0.5f); // «Моря» и поднятия.
            float ridgeN = 1f - Mathf.Abs(LunarMath.Fbm(new Vector3(x * 0.011f, z * 0.011f, 5f), Seed + 911, 3, 1f, 2.1f, 0.5f) * 2f - 1f); // Гряды.
            float detail = LunarMath.Fbm(new Vector3(x * 0.045f, z * 0.045f, 0.7f), Seed + 333, 3, 1f, 2f, 0.5f); // Мелкая рябь.
            float h = (macro - 0.5f) * 12f + (ridgeN - 0.5f) * 5f + (detail - 0.5f) * 1.1f; // Базовые холмы (±8 м).
            Vector2 pt = new Vector2(x, z); // Точка в плане.
            for (int i = 0; i < _plateaus.Count; i++) // Открытые плато.
            {
                Plateau pl = _plateaus[i]; // Плато.
                float d = Vector2.Distance(pt, pl.Center); // Расстояние до центра.
                if (d >= pl.Radius) continue; // Вне плато.
                float w = 1f - LunarMath.Smooth(pl.Radius * 0.62f, pl.Radius, d); // Ровная вершина и крутой уступ.
                h = Mathf.Lerp(h, pl.Top, w); // Поднимаем/выравниваем к высоте плато.
            }
            for (int i = 0; i < _canyons.Count; i++) // Глубокие каньоны.
            {
                Canyon c = _canyons[i]; // Каньон.
                float d = DistanceToPolyline(c.Pts, x, z); // Расстояние до оси каньона.
                if (d >= c.HalfWidth) continue; // Вне каньона.
                float w = 1f - LunarMath.Smooth(c.HalfWidth * 0.55f, c.HalfWidth, d); // Крутые стены и плоское дно.
                h -= c.Depth * w; // Прорезаем каньон.
            }
            for (int i = 0; i < _ridges.Count; i++) // Узкие скалистые гребни.
            {
                Ridge r = _ridges[i]; // Гребень.
                float d = DistanceToPolyline(r.Pts, x, z); // Расстояние до оси.
                if (d >= r.HalfWidth) continue; // Вне гребня.
                float w = 1f - LunarMath.Smooth(r.HalfWidth * 0.22f, r.HalfWidth, d); // Острый гребень.
                h += r.Height * w; // Поднимаем.
            }
            for (int i = 0; i < _craters.Count; i++) // Кратеры.
            {
                Crater c = _craters[i]; // Кратер.
                float dx = x - c.Center.x, dz = z - c.Center.y; // Смещение.
                float dist = Mathf.Sqrt(dx * dx + dz * dz); // Расстояние.
                if (dist > c.Radius * 1.4f) continue; // Далеко.
                float t = dist / c.Radius; // Нормированное расстояние.
                float bowl = 1f - LunarMath.Smooth(0.08f, 1f, t); // Чаша.
                h -= c.Depth * bowl; // Углубляем.
                float rim = Mathf.Exp(-Mathf.Pow((t - 0.96f) / 0.13f, 2f)); // Вал.
                h += c.Depth * 0.24f * rim; // Приподнимаем вал.
                if (c.Radius > 32f && t < 0.3f) h += c.Depth * 0.35f * (1f - LunarMath.Smooth(0f, 0.3f, t)); // Центральная горка у больших кратеров.
            }
            return h; // Итоговая высота.
        }

        // Итоговая высота поверхности: дикий рельеф + ровные старт/финиш + полка дороги.
        public float SurfaceHeight(float x, float z)
        {
            float h = BaseHeight(x, z); // Дикий рельеф.
            int last = RoutePoints.Length - 1; // Последняя точка.
            float dStart = Vector2.Distance(new Vector2(x, z), new Vector2(RoutePoints[0].x, RoutePoints[0].z)); // До старта.
            float wStart = 1f - LunarMath.Smooth(10f, 26f, dStart); // Стартовая площадка.
            if (wStart > 0f) h = Mathf.Lerp(h, RouteRadii[0], wStart); // Приплюснуть старт.
            float dEnd = Vector2.Distance(new Vector2(x, z), new Vector2(RoutePoints[last].x, RoutePoints[last].z)); // До финиша.
            float wEnd = 1f - LunarMath.Smooth(15f, 35f, dEnd); // Финальная площадка.
            if (wEnd > 0f) h = Mathf.Lerp(h, RouteRadii[last], wEnd); // Приплюснуть финиш.
            int best; float dist; // Ближайшая точка трассы.
            if (NearestRouteFast(x, z, RoadHalfWidth + RoadShoulder, out best, out dist)) // Если точка в зоне влияния дороги.
            {
                float sBest = best * StepMeters; // Расстояние вдоль трассы у ближайшей точки.
                if (!IsBridgeAt(sBest)) // На пролётах мостов полку не выравниваем — под мостом зияет разлом.
                {
                    float w = 1f - LunarMath.Smooth(RoadHalfWidth, RoadHalfWidth + RoadShoulder, dist); // 1 на полотне, 0 на краю обочины.
                    if (w > 0f) h = Mathf.Lerp(h, RouteRadii[best], w); // Выравниваем под профиль дороги.
                }
            }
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

        // Расстояние от точки (x,z) до ближайшей точки трассы.
        float NearestRouteDistance(float x, float z)
        {
            int best; float dist; // Результат.
            NearestRoute(x, z, out best, out dist); // Ищем.
            return dist; // Расстояние.
        }

        // Ключ чанка по координатам сетки (cx, cz).
        static int ChunkKey(int cx, int cz) => ((cx + 32768) & 0xFFFF) | (((cz + 32768) & 0xFFFF) << 16); // Упаковка.

        // Выбор LOD по расстоянию от фокуса; −1 — чанк не нужен. Радиусы LOD1/дальней зоны зависят от пресета качества.
        int LodForDistance(float dist)
        {
            if (dist <= Lod0Radius) return 0; // Подробный LOD с коллайдером (всегда 128 м — коллизия не зависит от качества).
            if (dist <= _lod1Radius) return 1; // Средний.
            if (dist <= _activeRadius) return 2; // Дальний.
            return -1; // Не строим.
        }

        // Применяет пресет качества окружения: меняет только визуальные LOD1/2 и дальность отрисовки рельефа.
        // LOD0 (128 м, разрешение 32, MeshCollider) остаётся неизменным на всех пресетах — физика и коллизия идентичны.
        public void SetQuality(EnvQualityProfile q)
        {
            float newLod1 = q.TerrainLod1Radius, newActive = q.TerrainActiveRadius; int newR1 = q.TerrainLod1Res, newR2 = q.TerrainLod2Res; bool newSh = q.Tier >= 3; // Новые параметры.
            if (Mathf.Approximately(newLod1, _lod1Radius) && Mathf.Approximately(newActive, _activeRadius) && newR1 == _lod1Res && newR2 == _lod2Res && newSh == _lod1Shadows) return; // Ничего не изменилось.
            _lod1Radius = newLod1; _activeRadius = newActive; _lod1Res = newR1; _lod2Res = newR2; _lod1Shadows = newSh; // Запоминаем.
            // Удаляем только дальние/средние чанки (LOD1/2): LOD0 с коллайдерами не трогаем.
            List<int> remove = new List<int>(); // Ключи на удаление.
            foreach (KeyValuePair<int, Chunk> kv in _chunks) if (kv.Value.Lod >= 1) remove.Add(kv.Key); // Только LOD1/2.
            foreach (int key in remove) { if (_chunks.TryGetValue(key, out Chunk ch)) { _chunks.Remove(key); DestroyChunk(ch); } } // Удаляем (LOD0 с коллайдерами не трогаем).
            _queue.Clear(); _queued.Clear(); _desired.Clear(); // Очередь и желаемый набор пересоберутся.
            if (_lastFocus.x < 900000f) Refresh(_lastFocus); // Пересчитываем чанки вокруг последнего фокуса.
        }

        // Полное обновление набора чанков вокруг точки focus.
        public void Refresh(Vector3 focus)
        {
            _lastFocus = focus; // Запоминаем фокус.
            _desired.Clear(); // Сбрасываем желаемый набор.
            int minCx = Mathf.FloorToInt((focus.x - _activeRadius) / ChunkSize); // Индексы по X.
            int maxCx = Mathf.FloorToInt((focus.x + _activeRadius) / ChunkSize);
            int minCz = Mathf.FloorToInt((focus.z - _activeRadius) / ChunkSize); // Индексы по Z.
            int maxCz = Mathf.FloorToInt((focus.z + _activeRadius) / ChunkSize);
            for (int cz = minCz; cz <= maxCz; cz++) // По Z.
            {
                for (int cx = minCx; cx <= maxCx; cx++) // По X.
                {
                    float wx = (cx + 0.5f) * ChunkSize, wz = (cz + 0.5f) * ChunkSize; // Центр чанка.
                    float dx = wx - focus.x, dz = wz - focus.z; // Смещение.
                    float dist = Mathf.Sqrt(dx * dx + dz * dz); // Расстояние.
                    int lod = LodForDistance(dist); // LOD.
                    if (lod >= 0) _desired[ChunkKey(cx, cz)] = lod; // Запоминаем.
                }
            }
            List<int> remove = new List<int>(); // На удаление.
            foreach (KeyValuePair<int, Chunk> kv in _chunks) // По построенным.
            {
                if (!_desired.TryGetValue(kv.Key, out int lod) || lod != kv.Value.Lod) remove.Add(kv.Key); // Помечаем.
            }
            foreach (int key in remove) // Удаляем.
            {
                if (_chunks.TryGetValue(key, out Chunk ch)) // Если есть.
                {
                    _chunks.Remove(key); // Из словаря.
                    DestroyChunk(ch); // Объект, меш и текстура-альфамапа.
                }
            }
            List<KeyValuePair<int, int>> missing = new List<KeyValuePair<int, int>>(); // Недостающие.
            foreach (KeyValuePair<int, int> kv in _desired) if (!_chunks.ContainsKey(kv.Key)) missing.Add(kv); // Собираем.
            missing.Sort((a, b) => ChunkDistance(a.Key, focus).CompareTo(ChunkDistance(b.Key, focus))); // По близости.
            foreach (KeyValuePair<int, int> kv in missing) // В порядке близости.
            {
                if (kv.Value == 0) BuildChunk(kv.Key, kv.Value); // LOD0 — синхронно.
                else if (_queued.Add(kv.Key)) _queue.Enqueue(kv.Key); // Остальные — в очередь.
            }
        }

        // Каждый кадр: пересборка при сдвиге > 6 м и очередь по 4 чанка.
        public void UpdateStreaming(Vector3 focus)
        {
            float dx = focus.x - _lastFocus.x, dz = focus.z - _lastFocus.z; // Смещение в плане.
            if (dx * dx + dz * dz > 36f) Refresh(focus); // 6² = 36.
            ProcessQueue(4); // Фоновая очередь.
        }

        // Расстояние от центра чанка до фокуса в плане.
        float ChunkDistance(int key, Vector3 focus)
        {
            int cx = (key & 0xFFFF) - 32768; // Восстанавливаем cx.
            int cz = ((key >> 16) & 0xFFFF) - 32768; // Восстанавливаем cz.
            float dx = (cx + 0.5f) * ChunkSize - focus.x, dz = (cz + 0.5f) * ChunkSize - focus.z; // Смещение.
            return Mathf.Sqrt(dx * dx + dz * dz); // Расстояние.
        }

        // Асинхронная часть: строит до maxPerFrame чанков из очереди.
        public void ProcessQueue(int maxPerFrame = 4)
        {
            int built = 0; // Построено.
            while (_queue.Count > 0 && built < maxPerFrame) // Пока есть очередь.
            {
                int key = _queue.Dequeue(); // Ключ.
                _queued.Remove(key); // Снимаем пометку.
                if (_chunks.ContainsKey(key)) continue; // Уже построен.
                if (!_desired.TryGetValue(key, out int lod)) continue; // Уже не нужен.
                BuildChunk(key, lod); // Строим.
                built++; // Счётчик.
            }
        }

        // Строит один чанк: сетка высот (X,Z) → меш с плавными нормалями; LOD0 получает MeshCollider.
        void BuildChunk(int key, int lod)
        {
            if (_chunks.TryGetValue(key, out Chunk old)) // Старый чанк на этом месте.
            {
                _chunks.Remove(key); // Убираем запись.
                DestroyChunk(old); // Уничтожаем объект, меш и текстуру.
            }
            int cx = (key & 0xFFFF) - 32768; // Координата X.
            int cz = ((key >> 16) & 0xFFFF) - 32768; // Координата Z.
            float baseX = cx * ChunkSize, baseZ = cz * ChunkSize; // Мировой угол чанка.
            float pivotY = SurfaceHeight(baseX + ChunkSize * 0.5f, baseZ + ChunkSize * 0.5f); // Пивот по высоте центра.
            int res = lod == 0 ? Lod0Res : (lod == 1 ? _lod1Res : _lod2Res); // Разрешение (LOD0 константный — коллизия идентична на всех пресетах).
            int side = res + 1; // Вершин вдоль стороны.
            Vector3[] verts = new Vector3[side * side]; // Вершины.
            Vector2[] uvs = new Vector2[side * side]; // UV.
            for (int j = 0; j < side; j++) // Строки по Z.
            {
                float z = baseZ + ChunkSize * j / res; // Мировая Z.
                for (int i = 0; i < side; i++) // Столбцы по X.
                {
                    float x = baseX + ChunkSize * i / res; // Мировая X.
                    int vi = j * side + i; // Индекс вершины.
                    verts[vi] = new Vector3(x - baseX, SurfaceHeight(x, z) - pivotY, z - baseZ); // Локальные координаты.
                    uvs[vi] = new Vector2(x / TextureTile, z / TextureTile); // UV в метрах / тайл.
                }
            }
            int[] tris = new int[res * res * 6]; // Треугольники.
            int ti = 0; // Курсор.
            for (int j = 0; j < res; j++) // Квады по Z.
            {
                for (int i = 0; i < res; i++) // Квады по X.
                {
                    int a = j * side + i, b = a + 1, c = a + side, d = c + 1; // Углы квада.
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b; // Нормаль вверх.
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d; // Второй треугольник.
                }
            }
            Mesh mesh = new Mesh { name = $"Chunk_{cx}_{cz}_L{lod}" }; // Меш.
            mesh.indexFormat = IndexFormat.UInt16; // Вершин < 65535.
            mesh.vertices = verts; // Вершины.
            mesh.uv = uvs; // UV.
            mesh.triangles = tris; // Треугольники.
            mesh.RecalculateNormals(); // Плавные нормали.
            mesh.RecalculateBounds(); // Границы.
            GameObject go = new GameObject($"Chunk_{cx}_{cz}_L{lod}"); // Объект чанка.
            go.transform.SetParent(ChunksRoot, false); // В контейнер.
            go.transform.position = new Vector3(baseX, pivotY, baseZ); // Пивот — угол чанка на высоте центра.
            go.layer = Layers.Terrain; // Слой земли.
            go.isStatic = true; // Неподвижный рельеф — Static (батчировка/куллинг).
            go.AddComponent<MeshFilter>().sharedMesh = mesh; // Меш.
            MeshRenderer mr = go.AddComponent<MeshRenderer>(); // Рендерер.
            mr.sharedMaterial = TerrainMaterial; // Общий материал реголита (fallback).
            int texRes = lod == 0 ? Lod0TexRes : (lod == 1 ? Lod1TexRes : Lod2TexRes); // Разрешение альфамап-текстуры чанка.
            Texture2D tex = BuildChunkAlbedo(baseX, baseZ, texRes); // Мягкое смешивание грунта/пыльной колеи/биома/колеи (аналог SetAlphamaps).
            MaterialPropertyBlock mpb = new MaterialPropertyBlock(); // Свойства рендерера без копии материала (GPU Instancing сохраняется).
            mpb.SetTexture("_BaseMap", tex); mpb.SetTexture("_MainTex", tex); mr.SetPropertyBlock(mpb); // Своя текстура-альфамапа у чанка.
            mr.shadowCastingMode = lod == 0 ? ShadowCastingMode.On : ((lod == 1 && _lod1Shadows) ? ShadowCastingMode.On : ShadowCastingMode.Off); // Тени: LOD0 всегда, LOD1 только на Ультра, LOD2 — нет.
            if (lod == 0) // Коллайдер только у LOD0.
            {
                MeshCollider mc = go.AddComponent<MeshCollider>(); // Коллайдер.
                mc.sharedMesh = mesh; // По тому же мешу.
            }
            _chunks[key] = new Chunk { Go = go, Mesh = mesh, Tex = tex, Lod = lod, Cx = cx, Cz = cz }; // Запоминаем.
        }

        // Уничтожает объект чанка и его динамические ресурсы (меш, текстуру-альфамапу).
        static void DestroyChunk(Chunk ch)
        {
            if (ch == null) return; // Нет чанка.
            if (ch.Go != null) Object.Destroy(ch.Go); // Объект и коллайдер.
            if (ch.Mesh != null) Object.Destroy(ch.Mesh); // Меш.
            if (ch.Tex != null) Object.Destroy(ch.Tex); // Текстура-альфамапа.
        }

        // Уничтожает все чанки (при перелёте на новую планету).
        public void Destroy()
        {
            foreach (KeyValuePair<int, Chunk> kv in _chunks) { if (kv.Value != null) { if (kv.Value.Mesh != null) Object.Destroy(kv.Value.Mesh); if (kv.Value.Tex != null) Object.Destroy(kv.Value.Tex); } } // Освобождаем меши и текстуры.
            if (ChunksRoot != null) Object.Destroy(ChunksRoot.gameObject); // Контейнер с детьми.
            _chunks.Clear(); // Чистим словарь.
            _queue.Clear(); // Очередь.
            _queued.Clear(); // Множество.
            _desired.Clear(); // Желаемый набор.
        }

        // ——— Альфамапа чанка (аналог TerrainData.SetAlphamaps для сеточного рельефа) ———
        // Смешивает слои альфамапы: базовый реголит (вес 1-roadW-accentW), пыльная старая колея, акцент биома и колеи-рутсы.
        public static Color BlendAlphamap(Color regolith, Color roadDust, Color accent, Color alpha)
        {
            float wBase = Mathf.Clamp01(alpha.r), wRoad = Mathf.Clamp01(alpha.g), wAccent = Mathf.Clamp01(alpha.b), wRut = Mathf.Clamp01(alpha.a); // Веса слоёв.
            float sum = Mathf.Max(0.0001f, wBase + wRoad + wAccent + wRut); // Нормировка.
            Color c = (regolith * wBase + roadDust * wRoad + accent * wAccent) / sum; // Смешиваем цвета слоёв.
            c *= 1f - wRut * 0.14f; // Вдавленные колеи — лёгкое затемнение (мягко, без резких границ).
            c.a = 1f; // Непрозрачно.
            return c; // Итоговый цвет текселя.
        }

        // Цвет реголита в точке (X,Z) с учётом оттенка биома: тёмные «моря», сиреневый реголит, светлые возвышенности и редкие крупинки.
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

        // Боковое смещение точки от оси дороги (знак: + вправо) для ближайшей точки маршрута best.
        float SignedLateral(float x, float z, int best)
        {
            Vector3 f = RouteForwardAt(best * StepMeters); // Направление вдоль дороги.
            float rx = f.z, rz = -f.x; // Вектор «вправо» (Up × Forward) = (f.z, -f.x) в плане.
            return (x - RoutePoints[best].x) * rx + (z - RoutePoints[best].z) * rz; // Проекция на «вправо».
        }

        // Строит текстуру-альфамапу чанка: мягкое смешивание реголита, полузанесённой пыльной колеи, биома и колеи-рутсов.
        // Никаких ярких искусственных полос: колея — лишь слегка уплотнённая/затемнённая пыль с двумя мягкими рутсами.
        Texture2D BuildChunkAlbedo(float baseX, float baseZ, int res)
        {
            Color[] px = new Color[res * res]; // Пиксели текстуры.
            for (int j = 0; j < res; j++) // По Z.
            {
                float z = baseZ + (j + 0.5f) / res * ChunkSize; // Мировая Z текселя.
                for (int i = 0; i < res; i++) // По X.
                {
                    float x = baseX + (i + 0.5f) / res * ChunkSize; // Мировая X текселя.
                    int best; float dist; // Ближайшая точка маршрута.
                    bool nearRoad = NearestRouteFast(x, z, 28f, out best, out dist); // Быстрый поиск в 3×3 ячейках (влияние дороги до 8,5 м).
                    Color tint, accent; // Цвета биома.
                    if (nearRoad) { float sNear = best * StepMeters; tint = BiomeTintAt(sNear); accent = BiomeAccentAt(sNear); } // Точный биом у дороги.
                    else GetBiomeColors(x, z, out tint, out accent); // Ленивый кэш биома вдали от дороги.
                    Color reg = RegolithColor(x, z, tint); // Базовый реголит.
                    Color alpha = new Color(1f, 0f, 0f, 0f); // Альфамапа: R — реголит, G — пыльная колея, B — акцент биома, A — рутсы.
                    if (nearRoad) // В зоне влияния дороги.
                    {
                        float sNear = best * StepMeters; // Расстояние вдоль трассы.
                        if (!IsBridgeAt(sNear)) // На пролётах мостов дорожная колея не рисуется (там металл).
                        {
                            float smoothW = 1f - LunarMath.Smooth(RoadDustCore, RoadDustFade, dist); // Мягкое затухание к обочине (без резких границ).
                            float patch = LunarMath.Fbm(new Vector3(x * 0.032f, z * 0.032f, 5.7f), Seed + 701, 2, 1f, 2f, 0.5f); // Пыль местами заносит колею.
                            float roadW = smoothW * Mathf.Clamp01(0.50f + patch * 0.65f) * 0.78f; // Полузанесённая старая колея (не яркая).
                            float rutW = 0f; // Рутсы от колёс (две мягкие параллельные полосы).
                            if (dist < 4.2f) // Только в пределах полотна.
                            {
                                float lat = Mathf.Abs(SignedLateral(x, z, best)); // |боковое смещение|.
                                float rut1 = Mathf.Exp(-Mathf.Pow((lat - 1.22f) / 0.26f, 2f)); // Левая/правая колея (пара).
                                float rutGap = Mathf.Clamp01(0.70f + 0.30f * Mathf.Sin(sNear * 0.11f + patch * 4f)); // Прерывистость следов.
                                rutW = rut1 * rutGap * Mathf.Clamp01(1f - dist / 4.6f) * 0.55f; // Затухает к обочине.
                            }
                            float accentW = 0f; // Минеральные прожилки биома (только вне колеи).
                            float accN = LunarMath.Fbm(new Vector3(x * 0.085f, z * 0.085f, 11.3f), Seed + 913, 3, 1f, 2.1f, 0.5f); // Пятна акцента.
                            accentW = Mathf.Clamp01((accN - 0.58f) * 3.0f) * 0.20f * (1f - Mathf.Clamp01(roadW + rutW)); // Редкие пятна.
                            alpha = new Color(Mathf.Clamp01(1f - roadW - accentW), Mathf.Clamp01(roadW), Mathf.Clamp01(accentW), 0f); // Веса слоёв (база/колея/акцент).
                            Color roadDust = new Color(reg.r * 0.84f + 0.05f * tint.r, reg.g * 0.82f + 0.045f * tint.g, reg.b * 0.82f + 0.055f * tint.b, 1f); // Уплотнённая пыль (чуть темнее и теплее грунта).
                            Color c = BlendAlphamap(reg, roadDust, accent, new Color(alpha.r, alpha.g, alpha.b, 0f)); // Смешиваем базу/колею/акцент.
                            c *= 1f - rutW * 0.14f; // Вдавленные рутсы — мягкое затемнение.
                            c.a = 1f; px[j * res + i] = c; // Пишем тексель.
                            continue; // Готово.
                        }
                    }
                    // Вне дороги: реголит + редкие акцентные прожилки биома.
                    float acc = LunarMath.Fbm(new Vector3(x * 0.085f, z * 0.085f, 11.3f), Seed + 913, 3, 1f, 2.1f, 0.5f); // Акцентные пятна.
                    float aw = Mathf.Clamp01((acc - 0.58f) * 3.0f) * 0.22f; // Вес акцента.
                    px[j * res + i] = BlendAlphamap(reg, reg, accent, new Color(1f, 0f, aw, 0f)); // Мягкое смешивание с акцентом биома.
                }
            }
            Texture2D tex = new Texture2D(res, res, TextureFormat.RGB24, true) { name = $"ChunkAlphamap_{baseX:0}_{baseZ:0}", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, anisoLevel = 2 }; // Текстура.
            tex.SetPixels(px); tex.Apply(true); // Применяем (с мип-уровнями).
            return tex; // Готово.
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
