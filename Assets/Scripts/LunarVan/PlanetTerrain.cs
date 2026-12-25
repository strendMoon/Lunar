using System.Collections.Generic; // Списки, словари, очереди.
using UnityEngine; // Unity API.
using UnityEngine.Rendering; // ShadowCastingMode, IndexFormat.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Большая плоская фантазийная Луна: протяжённый маршрут 1800 м, плато, каньоны, гребни, кратеры и потоковые чанки вокруг игрока.
    /// Класс не является MonoBehaviour: его создаёт и обновляет WorldBootstrap. Нормаль мира везде Vector3.up.
    /// </summary>
    public class PlanetTerrain
    {
        // --- Публичные настройки/данные ---
        public Vector3 Center = Vector3.zero; // Не используется в плоском мире, оставлен для совместимости.
        public float Radius = 2400f; // Справочный радиус Луны (в плоской геометрии не применяется).
        public int Seed = 1969; // Сид генерации: рельеф, кратеры и маршрут.
        public float RouteLength = 1800f; // Длина большого маршрута в метрах (шаг точек 4 м).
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
        class Chunk { public GameObject Go; public Mesh Mesh; public int Lod; public int Cx; public int Cz; } // Данные одного чанка.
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

        // Профиль высот дороги по расстоянию s: плавные подъёмы, спуски в каньоны и выходы на плато (уклоны до ~11%).
        static readonly float[] ProfileS = { 0f, 150f, 300f, 430f, 600f, 700f, 850f, 1020f, 1140f, 1280f, 1400f, 1550f, 1680f, 1800f };
        static readonly float[] ProfileY = { 12f, 11f, 3f, -8f, -10f, 1f, 15f, 17f, 4f, -6f, 1f, 11f, 12f, 12f };

        // Конструктор: строит маршрут, рельефные объекты, кратеры, высоты и контейнер чанков.
        public PlanetTerrain(Transform parent, int seed, float radius, Material terrainMaterial, Material roadMaterial, float routeLengthOverride = 0f)
        {
            Seed = seed; // Сид.
            Radius = radius; // Справочный радиус (не используется).
            if (routeLengthOverride > 0f) RouteLength = routeLengthOverride; // Длина маршрута из WorldBootstrap (по умолчанию 1800 м).
            TerrainMaterial = terrainMaterial; // Материал рельефа.
            RoadMaterial = roadMaterial; // Материал дороги.
            ChunksRoot = RuntimeKit.Empty("PlanetChunks", parent).transform; // Контейнер чанков.
            BuildRoutePath(); // 1) Трасса дороги в плане (X,Z).
            BuildRouteBuckets(); // 2) Сетка-ускоритель поиска дороги.
            GenerateTerrainFeatures(); // 3) Плато, каньоны и гребни вдоль трассы.
            GenerateCraters(); // 4) Кратеры разного размера.
            ComputeRouteHeights(); // 5) Высоты дороги по профилю.
        }

        // Строит длинную извилистую трассу в плане: 1800 м с двумя зонами серпантинов, старт в (0,0), общее направление +Z.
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
                float serp = 1f; // Множитель крутизны поворотов.
                if (s >= 360f && s <= 760f) serp = 2.2f; // Первый скалистый серпантин.
                else if (s >= 1020f && s <= 1400f) serp = 1.98f; // Второй серпантин.
                // Плавные S-повороты + усиление в зонах серпантинов.
                float yaw = (Mathf.Sin(s * 0.009f + Seed * 0.013f) * 0.020f + Mathf.Sin(s * 0.023f + 1.7f) * 0.010f + Mathf.Sin(s * 0.047f + 0.4f) * 0.0045f) * serp;
                heading = Mathf.Clamp(heading + yaw, -1.2f, 1.2f); // Ограничиваем курс ±69°, чтобы дорога всегда шла вперёд.
                heading *= 0.986f; // Мягкое возвращение к генеральному направлению +Z.
                x += Mathf.Sin(heading) * StepMeters; // Шаг вперёд по X.
                z += Mathf.Cos(heading) * StepMeters; // Шаг вперёд по Z.
            }
            RouteActualLength = RouteArc[count - 1]; // Фактическая длина = (count-1)*4 = 1800 м.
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
            best = 0; dist = 99999f; // Инициализация.
            int gx = Mathf.FloorToInt(x / BucketCell) - _bucketMinX; // Ячейка точки.
            int gz = Mathf.FloorToInt(z / BucketCell) - _bucketMinZ; // Ячейка точки.
            float bestSq = float.MaxValue; // Лучший квадрат расстояния.
            for (int dz = -1; dz <= 1; dz++) // Соседние ячейки по Z.
            {
                int zz = gz + dz; if (zz < 0 || zz >= _bucketH) continue; // За границей.
                for (int dx = -1; dx <= 1; dx++) // Соседние ячейки по X.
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

        // Строит крупные черты рельефа вдоль трассы: плато, каньоны и узкие гребни.
        void GenerateTerrainFeatures()
        {
            _plateaus.Clear(); _canyons.Clear(); _ridges.Clear(); // Чистим.
            // --- Открытые лунные плато (круглые столовые возвышенности с абсолютной высотой Top) ---
            AddPlateau(RoutePointXZ(75f, 6f), 150f, 10f); // Стартовое плато (дорога стартует на высоте 12).
            AddPlateau(RoutePointXZ(260f, 95f), 85f, 15f); // Боковое плато слева от первого спуска.
            AddPlateau(RoutePointXZ(555f, -125f), 82f, 10f); // Плато за каньоном.
            AddPlateau(RoutePointXZ(955f, 5f), 160f, 16.5f); // Высокое центральное плато (дорога на 15–17).
            AddPlateau(RoutePointXZ(1310f, -120f), 105f, 18f); // Дальнее плато за вторым каньоном.
            AddPlateau(RoutePointXZ(1695f, -8f), 185f, 12f); // Финишное плато.
            // --- Глубокие каньоны вдоль трассы (дорога идёт по узкому уступу над обрывом) ---
            AddCanyonAlong(385f, 765f, 27f, 13f, 23f, 180f, 4.5f, 0.012f); // Правый каньон вдоль первого серпантина.
            AddCanyonAlong(1035f, 1425f, -28f, 14f, 27f, 190f, 5f, 0.011f); // Левый каньон вдоль второго серпантина.
            // Поперечный каньон на s≈890 м: дорога проходит по естественному «мосту» шириной с полотно.
            Vector2[] crossing = new Vector2[9]; // Точки поперечного каньона.
            for (int i = 0; i < crossing.Length; i++) // От левого борта к правому.
            {
                float lat = Mathf.Lerp(-82f, 82f, i / (float)(crossing.Length - 1)); // Смещение поперёк дороги.
                Vector3 p = RoutePointXZ(890f + lat * 0.18f, lat); // Лёгкая диагональ.
                crossing[i] = new Vector2(p.x, p.z); // В плане.
            }
            _canyons.Add(new Canyon { Pts = crossing, HalfWidth = 11.5f, Depth = 19f }); // Поперечный каньон.
            // --- Узкие скалистые гребни (эффект «полки» между гребнем и обрывом) ---
            AddRidgeAlong(65f, 285f, -35f, 12f, 19f, 210f, 4f, 0.010f); // Гребень слева от старта.
            AddRidgeAlong(430f, 735f, -34f, 12f, 15f, 150f, 4f, 0.013f); // Гребень слева от дороги-полки (первый серпантин).
            AddRidgeAlong(1080f, 1395f, 34f, 13f, 17f, 160f, 5f, 0.012f); // Гребень справа от дороги-полки (второй серпантин).
            AddRidgeAlong(1460f, 1695f, -44f, 15f, 13f, 115f, 5f, 0.014f); // Гребень перед финишным плато.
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
                (1200f, -76f, 55f, 15f), (1340f, 50f, 30f, 8f), (1480f, -46f, 34f, 9f), (1640f, 62f, 42f, 11f)
            };
            foreach (var h in heroes) // Расставляем героев.
            {
                Vector3 c = RoutePointXZ(h.s, h.lat); // Центр в плане.
                _craters.Add(new Crater { Center = new Vector2(c.x, c.z), Radius = h.radius, Depth = h.depth }); // Добавляем.
            }
            uint state = (uint)(Seed * 2654435761u + 17u); if (state == 0) state = 1; // Детерминированный xorshift.
            int made = 0, tries = 0; // Счётчики.
            while (made < 34 && tries < 500) // До 34 случайных кратеров.
            {
                tries++; // Попытка.
                float s = LunarMath.Next01(ref state) * RouteActualLength; // Случайная точка вдоль трассы.
                float side = LunarMath.Next01(ref state) < 0.5f ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(26f, 150f, Mathf.Pow(LunarMath.Next01(ref state), 0.85f)); // Смещение от дороги.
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
                float w = 1f - LunarMath.Smooth(RoadHalfWidth, RoadHalfWidth + RoadShoulder, dist); // 1 на полотне, 0 на краю обочины.
                if (w > 0f) h = Mathf.Lerp(h, RouteRadii[best], w); // Выравниваем под профиль дороги.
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
            foreach (int key in remove) { if (_chunks.TryGetValue(key, out Chunk ch)) { _chunks.Remove(key); if (ch.Go != null) Object.Destroy(ch.Go); } } // Удаляем.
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
                    if (ch.Go != null) Object.Destroy(ch.Go); // Объект и коллайдер.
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
                if (old.Go != null) Object.Destroy(old.Go); // Уничтожаем объект.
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
            mr.sharedMaterial = TerrainMaterial; // Материал реголита.
            mr.shadowCastingMode = lod == 0 ? ShadowCastingMode.On : ((lod == 1 && _lod1Shadows) ? ShadowCastingMode.On : ShadowCastingMode.Off); // Тени: LOD0 всегда, LOD1 только на Ультра, LOD2 — нет.
            if (lod == 0) // Коллайдер только у LOD0.
            {
                MeshCollider mc = go.AddComponent<MeshCollider>(); // Коллайдер.
                mc.sharedMesh = mesh; // По тому же мешу.
            }
            _chunks[key] = new Chunk { Go = go, Mesh = mesh, Lod = lod, Cx = cx, Cz = cz }; // Запоминаем.
        }

        // Уничтожает все чанки (при перелёте на новую планету).
        public void Destroy()
        {
            if (ChunksRoot != null) Object.Destroy(ChunksRoot.gameObject); // Контейнер с детьми.
            _chunks.Clear(); // Чистим словарь.
            _queue.Clear(); // Очередь.
            _queued.Clear(); // Множество.
            _desired.Clear(); // Желаемый набор.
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
