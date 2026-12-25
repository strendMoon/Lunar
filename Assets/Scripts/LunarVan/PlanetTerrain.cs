using System.Collections.Generic; // Списки, словари, очереди.
using UnityEngine; // Unity API.
using UnityEngine.Rendering; // ShadowCastingMode, IndexFormat.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Плоская Луна: детерминированный рельеф (XZ-плоскость, высота — Y), кратеры, дорога экспедиции и потоковые чанки вокруг игрока.
    /// Класс не является MonoBehaviour: его создаёт и обновляет WorldBootstrap. Нормаль мира везде Vector3.up.
    /// </summary>
    public class PlanetTerrain
    {
        // --- Публичные настройки/данные ---
        public Vector3 Center = Vector3.zero; // Не используется в плоском мире, оставлен для совместимости.
        public float Radius = 2400f; // Справочный радиус Луны (в плоской геометрии не применяется).
        public int Seed = 1969; // Сид генерации: рельеф, кратеры и маршрут.
        public float RouteLength = 660f; // Длина маршрута в метрах (шаг точек 4 м).
        public Transform ChunksRoot; // Родитель всех чанков.
        public Material TerrainMaterial; // Материал поверхности (реголит с процедурной текстурой).
        public Material RoadMaterial; // Материал дороги.

        // --- Данные маршрута (заполняются BuildRoute) ---
        public Vector3[] RouteDirs; // Нормаль плоскости в каждой точке (всегда Vector3.up) — совместимость со старым кодом.
        public Vector3[] RoutePoints; // Точки маршрута в плане (X, 0, Z).
        public float[] RouteRadii; // Высота дороги (Y) в каждой точке.
        public float[] RouteArc; // Пройденное расстояние вдоль маршрута.
        public float RouteActualLength; // Фактическая длина маршрута.

        // --- Настройки чанков (плоская сетка 64×64 м вокруг игрока) ---
        const float ChunkSize = 64f; // Сторона квадратного чанка в метрах.
        const int Lod0Res = 32; // LOD0: 32×32 квада (шаг 2 м), с коллайдером.
        const int Lod1Res = 16; // LOD1: 16×16 квадов (шаг 4 м).
        const int Lod2Res = 8; // LOD2: 8×8 квадов (шаг 8 м).
        const float Lod0Radius = 128f; // Ближняя зона подробного рельефа с коллайдером.
        const float Lod1Radius = 288f; // Средняя зона.
        const float ActiveRadius = 576f; // Дальняя зона (горизонт вокруг игрока).
        const float StepMeters = 4f; // Шаг точек маршрута.
        const float RoadHalfWidth = 4.5f; // Половина ширины дорожного полотна.
        const float RoadShoulder = 8f; // Ширина плавного перехода от дороги к дикому рельефу.
        const float TextureTile = 32f; // Через сколько метров повторяется текстура реголита.

        // --- Внутреннее состояние ---
        struct Crater { public Vector2 Center; public float Radius; public float Depth; } // Кратер в плане (X,Z).
        class Chunk { public GameObject Go; public Mesh Mesh; public int Lod; public int Cx; public int Cz; } // Данные одного чанка.
        readonly List<Crater> _craters = new List<Crater>(); // Список кратеров.
        readonly Dictionary<int, Chunk> _chunks = new Dictionary<int, Chunk>(); // Ключ чанка → данные.
        readonly Dictionary<int, int> _desired = new Dictionary<int, int>(); // Какие чанки и в каком LOD нужны сейчас.
        readonly Queue<int> _queue = new Queue<int>(); // Очередь асинхронной сборки (LOD1/2).
        readonly HashSet<int> _queued = new HashSet<int>(); // Защита от дублей в очереди.
        Vector3 _lastFocus = new Vector3(999999f, 0f, 999999f); // Где строили чанки в прошлый раз.
        Vector2 _routeMin, _routeMax; // Границы маршрута в плане (для расстановки кратеров).

        // Конструктор: строит маршрут, кратеры, высоты и контейнер чанков.
        public PlanetTerrain(Transform parent, int seed, float radius, Material terrainMaterial, Material roadMaterial)
        {
            Seed = seed; // Сид.
            Radius = radius; // Справочный радиус (не используется в плоской геометрии).
            TerrainMaterial = terrainMaterial; // Материал рельефа.
            RoadMaterial = roadMaterial; // Материал дороги.
            ChunksRoot = RuntimeKit.Empty("PlanetChunks", parent).transform; // Контейнер чанков.
            BuildRoutePath(); // 1) Трасса дороги в плане (X,Z).
            GenerateCraters(); // 2) Кратеры вокруг маршрута.
            ComputeRouteHeights(); // 3) Высоты дороги с учётом рельефа и кратеров.
        }

        // Строит трассу в плане: интегрируем курс с плавными поворотами; старт в (0,0), общее направление — +Z.
        void BuildRoutePath()
        {
            int count = Mathf.CeilToInt(RouteLength / StepMeters) + 1; // Число точек.
            RoutePoints = new Vector3[count]; // Точки в плане.
            RouteDirs = new Vector3[count]; // Нормали (up).
            RouteRadii = new float[count]; // Высоты (пока нули, заполним позже).
            RouteArc = new float[count]; // Дуги.
            float x = 0f, z = 0f; // Старт маршрута.
            float heading = 0.02f; // Небольшой начальный доворот, чтобы дорога уходила вправо.
            for (int i = 0; i < count; i++) // По точкам.
            {
                RoutePoints[i] = new Vector3(x, 0f, z); // Запоминаем точку.
                RouteDirs[i] = Vector3.up; // Плоская нормаль.
                RouteArc[i] = i * StepMeters; // Пройденный путь.
                float s = i * StepMeters; // Расстояние от старта.
                // Курс: несколько плавных S-образных поворотов, как грунтовая дорога через кратерное поле.
                float yaw = Mathf.Sin(s * 0.0115f + Seed * 0.013f) * 0.022f + Mathf.Sin(s * 0.026f + 1.7f) * 0.010f + Mathf.Sin(s * 0.051f + 0.4f) * 0.004f;
                heading += yaw * (StepMeters / 4f); // Меняем курс (на шаг 4 м — как раньше).
                heading = Mathf.Clamp(heading, -1.15f, 1.15f); // Не даём дороге развернуться назад (±66°).
                x += Mathf.Sin(heading) * StepMeters; // Шаг вперёд по X.
                z += Mathf.Cos(heading) * StepMeters; // Шаг вперёд по Z.
            }
            RouteActualLength = RouteArc[count - 1]; // Фактическая длина = (count-1)*4.
            _routeMin = new Vector2(float.MaxValue, float.MaxValue); _routeMax = new Vector2(float.MinValue, float.MinValue); // Границы.
            for (int i = 0; i < count; i++) // Считаем габариты трассы.
            {
                _routeMin = Vector2.Min(_routeMin, new Vector2(RoutePoints[i].x, RoutePoints[i].z)); // Минимум.
                _routeMax = Vector2.Max(_routeMax, new Vector2(RoutePoints[i].x, RoutePoints[i].z)); // Максимум.
            }
        }

        // Генерирует кратеры: несколько крупных «героев» у трассы + случайные кратеры вокруг, не перекрывающие дорогу и площадки.
        void GenerateCraters()
        {
            // Крупные кратеры по сторонам маршрута: (s вдоль дороги, боковое смещение, радиус, глубина).
            (float s, float lat, float radius, float depth)[] heroes =
            {
                (95f, -48f, 34f, 7.5f), (150f, 52f, 22f, 4.8f), (245f, 62f, 46f, 10.5f),
                (330f, -56f, 28f, 6.2f), (430f, 58f, 38f, 8.8f), (515f, -64f, 50f, 11.5f),
                (600f, 50f, 24f, 5.2f), (70f, 46f, 18f, 3.8f)
            };
            foreach (var h in heroes) // Расставляем героев.
            {
                Vector3 c = RoutePointXZ(h.s, h.lat); // Точка в плане со смещением от дороги.
                _craters.Add(new Crater { Center = new Vector2(c.x, c.z), Radius = h.radius, Depth = h.depth }); // Добавляем кратер.
            }
            uint state = (uint)(Seed * 2654435761u + 17u); // Детерминированный xorshift.
            if (state == 0) state = 1; // Ноль — плохое состояние.
            int made = 0, tries = 0; // Счётчики.
            while (made < 26 && tries < 400) // До 26 случайных кратеров.
            {
                tries++; // Попытка.
                float s = LunarMath.Next01(ref state) * RouteActualLength; // Случайная точка вдоль трассы.
                float side = LunarMath.Next01(ref state) < 0.5f ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(22f, 150f, Mathf.Pow(LunarMath.Next01(ref state), 0.8f)); // Смещение от дороги.
                float r = Mathf.Lerp(7f, 26f, Mathf.Pow(LunarMath.Next01(ref state), 1.8f)); // Радиус.
                Vector3 c = RoutePointXZ(s, lat); // Центр в плане.
                float dStart = Vector2.Distance(new Vector2(c.x, c.z), new Vector2(RoutePoints[0].x, RoutePoints[0].z)); // До старта.
                float dEnd = Vector2.Distance(new Vector2(c.x, c.z), new Vector2(RoutePoints[RoutePoints.Length - 1].x, RoutePoints[RoutePoints.Length - 1].z)); // До финиша.
                if (dStart < 45f + r || dEnd < 50f + r) continue; // Не трогаем стартовую и финишную площадки.
                if (NearestRouteDistance(c.x, c.z) < r * 0.55f + 18f) continue; // Не наезжаем на дорогу.
                bool overlap = false; // Проверка пересечения с уже созданными.
                for (int i = 0; i < _craters.Count; i++) // По существующим кратерам.
                {
                    if (Vector2.Distance(_craters[i].Center, new Vector2(c.x, c.z)) < (_craters[i].Radius + r) * 0.75f) { overlap = true; break; } // Пересекается.
                }
                if (overlap) continue; // Пропускаем.
                float depth = r * Mathf.Lerp(0.14f, 0.26f, LunarMath.Next01(ref state)); // Глубина.
                _craters.Add(new Crater { Center = new Vector2(c.x, c.z), Radius = r, Depth = depth }); // Добавляем.
                made++; // Ещё один готов.
            }
        }

        // Высоты дороги: базовый рельеф в точках трассы, сглаженный по 9 соседям, чтобы полотно не «прыгало».
        void ComputeRouteHeights()
        {
            int count = RoutePoints.Length; // Число точек.
            float[] raw = new float[count]; // Сырые высоты.
            for (int i = 0; i < count; i++) raw[i] = BaseHeight(RoutePoints[i].x, RoutePoints[i].z); // Считаем базовый рельеф.
            for (int i = 0; i < count; i++) // Сглаживаем.
            {
                float sum = 0f; int n = 0; // Сумма и количество.
                for (int k = -4; k <= 4; k++) // Окно ±4 точки (32 м).
                {
                    int j = Mathf.Clamp(i + k, 0, count - 1); // Не выходим за границы.
                    sum += raw[j]; n++; // Копим.
                }
                RouteRadii[i] = sum / n; // Среднее — высота дороги.
            }
        }

        // Базовый рельеф без дороги и площадок: пологие холмы + кратеры (координаты в метрах, высота — Y).
        public float BaseHeight(float x, float z)
        {
            Vector3 p = new Vector3(x * 0.0042f + 13.1f, z * 0.0042f + 7.7f, 3.3f); // Масштабированные координаты для крупного шума.
            float macro = LunarMath.Fbm(p, Seed, 5, 1f, 2.03f, 0.5f); // Крупные «моря» и поднятия.
            float ridge = 1f - Mathf.Abs(LunarMath.Fbm(new Vector3(x * 0.011f, z * 0.011f, 5f), Seed + 911, 3, 1f, 2.1f, 0.5f) * 2f - 1f); // Гряды.
            float detail = LunarMath.Fbm(new Vector3(x * 0.045f, z * 0.045f, 0.7f), Seed + 333, 3, 1f, 2f, 0.5f); // Мелкая рябь.
            float h = (macro - 0.5f) * 22f + (ridge - 0.5f) * 9f + (detail - 0.5f) * 1.4f; // Высота в метрах (примерно ±16 м).
            for (int i = 0; i < _craters.Count; i++) // Кратеры.
            {
                Crater c = _craters[i]; // Текущий кратер.
                float dx = x - c.Center.x, dz = z - c.Center.y; // Смещение от центра.
                float dist = Mathf.Sqrt(dx * dx + dz * dz); // Расстояние в плане.
                float maxR = c.Radius * 1.4f; // Внешний радиус вала.
                if (dist > maxR) continue; // Далеко — пропускаем.
                float t = dist / c.Radius; // Нормированное расстояние (0 — центр, 1 — кромка).
                float bowl = 1f - LunarMath.Smooth(0.08f, 1f, t); // Чаша.
                h -= c.Depth * bowl; // Углубляем чашу.
                float rim = Mathf.Exp(-Mathf.Pow((t - 0.96f) / 0.13f, 2f)); // Гауссов вал у кромки.
                h += c.Depth * 0.24f * rim; // Приподнимаем вал.
                if (c.Radius > 30f && t < 0.3f) h += c.Depth * 0.35f * (1f - LunarMath.Smooth(0f, 0.3f, t)); // Центральная горка у больших кратеров.
            }
            return h; // Итоговая высота Y.
        }

        // Итоговая высота поверхности в точке (x,z): рельеф + плоские площадки + дорожная полка.
        public float SurfaceHeight(float x, float z)
        {
            float h = BaseHeight(x, z); // Дикий рельеф.
            int last = RoutePoints.Length - 1; // Последняя точка.
            float dStart = Vector2.Distance(new Vector2(x, z), new Vector2(RoutePoints[0].x, RoutePoints[0].z)); // До старта.
            float wStart = 1f - LunarMath.Smooth(10f, 24f, dStart); // Вес стартовой площадки (ровная зона радиус 10, переход до 24).
            if (wStart > 0f) h = Mathf.Lerp(h, RouteRadii[0], wStart); // Приплюснуть старт.
            float dEnd = Vector2.Distance(new Vector2(x, z), new Vector2(RoutePoints[last].x, RoutePoints[last].z)); // До финиша.
            float wEnd = 1f - LunarMath.Smooth(14f, 32f, dEnd); // Вес финальной площадки.
            if (wEnd > 0f) h = Mathf.Lerp(h, RouteRadii[last], wEnd); // Приплюснуть финиш.
            int best; float dist; // Ближайшая точка трассы и расстояние до неё.
            NearestRoute(x, z, out best, out dist); // Ищем.
            if (dist < RoadHalfWidth + RoadShoulder) // Если точка в зоне влияния дороги.
            {
                float w = 1f - LunarMath.Smooth(RoadHalfWidth, RoadHalfWidth + RoadShoulder, dist); // 1 на полотне, 0 за плечом.
                if (w > 0f) h = Mathf.Lerp(h, RouteRadii[best], w); // Выравниваем рельеф под дорогу.
            }
            return h; // Высота Y.
        }

        // Высота поверхности по мировой точке (используются только X и Z).
        public float HeightAt(Vector3 world) => SurfaceHeight(world.x, world.z); // Удобная перегрузка.

        // Мировая точка на поверхности в плане (x,z) с подъёмом lift по вертикали.
        public Vector3 PointOnSurface(float x, float z, float lift = 0f) => new Vector3(x, SurfaceHeight(x, z) + lift, z); // Точка на рельефе.

        // Мировая точка на поверхности под произвольной мировой точкой (берём её X,Z).
        public Vector3 WorldPoint(Vector3 world) => PointOnSurface(world.x, world.z); // Проекция вниз.

        // То же для произвольной мировой точки (совместимость со старым именем).
        public Vector3 WorldPointFromWorld(Vector3 world) => PointOnSurface(world.x, world.z); // Проекция вниз.

        // Индекс точки маршрута по расстоянию s.
        public int RouteIndex(float s) => Mathf.Clamp(Mathf.RoundToInt(s / StepMeters), 0, RoutePoints.Length - 1); // Ограниченный индекс.

        // Точка трассы в плане (X,0,Z) на расстоянии s метров и смещении lateral вправо от направления движения.
        Vector3 RoutePointXZ(float s, float lateral)
        {
            int i = RouteIndex(s); // Индекс.
            Vector3 f = RouteForwardAt(s); // Вперёд.
            Vector3 r = Vector3.Cross(Vector3.up, f).normalized; // Вправо.
            return RoutePoints[i] + r * lateral; // Точка в плане (Y=0).
        }

        // Мировая точка на поверхности со смещением lateral метров вправо от дороги в точке s (с высотой рельефа).
        public Vector3 RoutePointAt(float s, float lateralMeters, float lift = 0f)
        {
            Vector3 c = RoutePointXZ(s, lateralMeters); // Плановая точка.
            return PointOnSurface(c.x, c.z, lift); // Поднимаем на рельеф.
        }

        // Единичное направление «вперёд» вдоль дороги в точке s (в плоскости XZ).
        public Vector3 RouteForwardAt(float s)
        {
            int i = RouteIndex(s); // Индекс.
            int a = Mathf.Max(i - 2, 0), b = Mathf.Min(i + 2, RoutePoints.Length - 1); // Соседи для сглаженного направления.
            Vector3 d = RoutePoints[b] - RoutePoints[a]; // Разность точек.
            d.y = 0f; // Строго горизонтально.
            if (d.sqrMagnitude < 1e-5f) return Vector3.forward; // Защита от вырождения.
            return d.normalized; // Единичный вектор.
        }

        // Единичное направление «вправо» вдоль дороги в точке s.
        public Vector3 RouteRightAt(float s) => Vector3.Cross(Vector3.up, RouteForwardAt(s)).normalized; // Up × Forward = Right (проверено: +Z → +X).

        // Направление-заглушка (в плоском мире всегда Vector3.up) — совместимость.
        public Vector3 RouteDirAt(float s) => Vector3.up; // Нормаль плоскости.

        // Высота дороги в точке s.
        public float RouteRadiusAt(float s) => RouteRadii[RouteIndex(s)]; // Y дороги.

        // Мировая точка на осевой линии дороги на расстоянии s с подъёмом lift.
        public Vector3 RouteWorldAt(float s, float lift = 0f)
        {
            int i = RouteIndex(s); // Индекс.
            Vector3 p = RoutePoints[i]; // Плановая точка.
            return new Vector3(p.x, RouteRadii[i] + lift, p.z); // Высота дороги + подъём.
        }

        // Ближайшая точка маршрута в плане: возвращает индекс и расстояние.
        void NearestRoute(float x, float z, out int best, out float dist)
        {
            best = 0; float bestSq = float.MaxValue; // Лучший результат.
            for (int i = 0; i < RoutePoints.Length; i++) // По всем точкам трассы.
            {
                float dx = x - RoutePoints[i].x, dz = z - RoutePoints[i].z; // Смещение.
                float sq = dx * dx + dz * dz; // Квадрат расстояния.
                if (sq < bestSq) { bestSq = sq; best = i; } // Запоминаем минимум.
            }
            dist = Mathf.Sqrt(bestSq); // Расстояние в метрах.
        }

        // Расстояние от точки (x,z) до ближайшей точки трассы.
        float NearestRouteDistance(float x, float z)
        {
            int best; float dist; // Результат.
            NearestRoute(x, z, out best, out dist); // Ищем.
            return dist; // Расстояние.
        }

        // Kлюч чанка по координатам сетки (cx, cz) — упаковка двух 16-битных чисел.
        static int ChunkKey(int cx, int cz) => ((cx + 32768) & 0xFFFF) | (((cz + 32768) & 0xFFFF) << 16); // Уникальный ключ.

        // Выбирает LOD по расстоянию от фокуса; −1 означает «чанк не нужен».
        static int LodForDistance(float dist)
        {
            if (dist <= Lod0Radius) return 0; // Близко — подробный LOD с коллайдером.
            if (dist <= Lod1Radius) return 1; // Средняя зона.
            if (dist <= ActiveRadius) return 2; // Дальняя зона.
            return -1; // Дальше — не строим.
        }

        // Полное обновление набора чанков вокруг точки focus (вызывается при старте и при перемещении > 6 м).
        public void Refresh(Vector3 focus)
        {
            _lastFocus = focus; // Запоминаем фокус.
            _desired.Clear(); // Сбрасываем желаемый набор.
            int minCx = Mathf.FloorToInt((focus.x - ActiveRadius) / ChunkSize); // Левый нижний индекс по X.
            int maxCx = Mathf.FloorToInt((focus.x + ActiveRadius) / ChunkSize); // Правый верхний по X.
            int minCz = Mathf.FloorToInt((focus.z - ActiveRadius) / ChunkSize); // По Z.
            int maxCz = Mathf.FloorToInt((focus.z + ActiveRadius) / ChunkSize); // По Z.
            for (int cz = minCz; cz <= maxCz; cz++) // По Z.
            {
                for (int cx = minCx; cx <= maxCx; cx++) // По X.
                {
                    float wx = (cx + 0.5f) * ChunkSize, wz = (cz + 0.5f) * ChunkSize; // Центр чанка в плане.
                    float dx = wx - focus.x, dz = wz - focus.z; // Смещение от фокуса.
                    float dist = Mathf.Sqrt(dx * dx + dz * dz); // Расстояние по горизонтали.
                    int lod = LodForDistance(dist); // Нужный LOD.
                    if (lod >= 0) _desired[ChunkKey(cx, cz)] = lod; // Запоминаем.
                }
            }
            // Удаляем чанки, которых нет в желаемом наборе или у которых изменился LOD.
            List<int> remove = new List<int>(); // Список на удаление.
            foreach (KeyValuePair<int, Chunk> kv in _chunks) // По построенным.
            {
                if (!_desired.TryGetValue(kv.Key, out int lod) || lod != kv.Value.Lod) remove.Add(kv.Key); // Помечаем.
            }
            foreach (int key in remove) // Удаляем.
            {
                if (_chunks.TryGetValue(key, out Chunk ch)) // Если есть.
                {
                    _chunks.Remove(key); // Убираем из словаря.
                    if (ch.Go != null) Object.Destroy(ch.Go); // Уничтожаем объект и коллайдер.
                }
            }
            // Строим отсутствующие: LOD0 — сразу (под игроком всегда есть земля), остальные — в очередь.
            List<KeyValuePair<int, int>> missing = new List<KeyValuePair<int, int>>(); // Недостающие.
            foreach (KeyValuePair<int, int> kv in _desired) if (!_chunks.ContainsKey(kv.Key)) missing.Add(kv); // Собираем.
            missing.Sort((a, b) => ChunkDistance(a.Key, focus).CompareTo(ChunkDistance(b.Key, focus))); // Сортируем по близости.
            foreach (KeyValuePair<int, int> kv in missing) // В порядке близости.
            {
                if (kv.Value == 0) BuildChunk(kv.Key, kv.Value); // LOD0 — срочно и синхронно.
                else if (_queued.Add(kv.Key)) _queue.Enqueue(kv.Key); // Остальные — в очередь.
            }
        }

        // Каждый кадр: при смещении фокуса больше 6 м пересобирает набор чанков; строит очередь по несколько чанков за кадр.
        public void UpdateStreaming(Vector3 focus)
        {
            float dx = focus.x - _lastFocus.x, dz = focus.z - _lastFocus.z; // Смещение в плане.
            if (dx * dx + dz * dz > 36f) Refresh(focus); // 6² = 36: сдвинулись больше чем на 6 м.
            ProcessQueue(4); // До четырёх фоновых чанков за кадр.
        }

        // Расстояние от центра чанка до фокуса в плане (для сортировки очереди).
        float ChunkDistance(int key, Vector3 focus)
        {
            int cx = (key & 0xFFFF) - 32768; // Восстанавливаем cx (без знакового расширения).
            int cz = ((key >> 16) & 0xFFFF) - 32768; // Восстанавливаем cz.
            float dx = (cx + 0.5f) * ChunkSize - focus.x, dz = (cz + 0.5f) * ChunkSize - focus.z; // Смещение.
            return Mathf.Sqrt(dx * dx + dz * dz); // Расстояние.
        }

        // Асинхронная часть: строит по несколько чанков из очереди за кадр.
        public void ProcessQueue(int maxPerFrame = 4)
        {
            int built = 0; // Сколько построили.
            while (_queue.Count > 0 && built < maxPerFrame) // Пока есть очередь и не исчерпан лимит.
            {
                int key = _queue.Dequeue(); // Берём следующий ключ.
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
            if (_chunks.TryGetValue(key, out Chunk old)) // Если на этом месте уже есть чанк.
            {
                _chunks.Remove(key); // Убираем старую запись.
                if (old.Go != null) Object.Destroy(old.Go); // Уничтожаем старый объект.
            }
            int cx = (key & 0xFFFF) - 32768; // Координата чанка по X.
            int cz = ((key >> 16) & 0xFFFF) - 32768; // Координата чанка по Z.
            float baseX = cx * ChunkSize, baseZ = cz * ChunkSize; // Мировой левый-нижний угол чанка.
            float pivotY = SurfaceHeight(baseX + ChunkSize * 0.5f, baseZ + ChunkSize * 0.5f); // Высота в центре — пивот по Y.
            int res = lod == 0 ? Lod0Res : (lod == 1 ? Lod1Res : Lod2Res); // Разрешение сетки.
            int side = res + 1; // Вершин вдоль стороны.
            Vector3[] verts = new Vector3[side * side]; // Вершины.
            Vector2[] uvs = new Vector2[side * side]; // UV (мировые X,Z / размер тайла).
            for (int j = 0; j < side; j++) // Строки по Z.
            {
                float z = baseZ + ChunkSize * j / res; // Мировая Z.
                for (int i = 0; i < side; i++) // Столбцы по X.
                {
                    float x = baseX + ChunkSize * i / res; // Мировая X.
                    int vi = j * side + i; // Индекс вершины.
                    verts[vi] = new Vector3(x - baseX, SurfaceHeight(x, z) - pivotY, z - baseZ); // Локальные координаты (пивот — угол чанка на высоте центра).
                    uvs[vi] = new Vector2(x / TextureTile, z / TextureTile); // UV в мировых метрах / тайл.
                }
            }
            int[] tris = new int[res * res * 6]; // Треугольники.
            int ti = 0; // Курсор.
            for (int j = 0; j < res; j++) // Квады по Z.
            {
                for (int i = 0; i < res; i++) // Квады по X.
                {
                    int a = j * side + i, b = a + 1, c = a + side, d = c + 1; // Четыре угла.
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b; // Первый треугольник (нормаль вверх).
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d; // Второй треугольник.
                }
            }
            Mesh mesh = new Mesh { name = $"Chunk_{cx}_{cz}_L{lod}" }; // Создаём меш.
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
            go.AddComponent<MeshFilter>().sharedMesh = mesh; // Меш.
            MeshRenderer mr = go.AddComponent<MeshRenderer>(); // Рендерер.
            mr.sharedMaterial = TerrainMaterial; // Материал реголита.
            mr.shadowCastingMode = ShadowCastingMode.On; // Тени.
            if (lod == 0) // Коллайдер только у ближайших подробных чанков.
            {
                MeshCollider mc = go.AddComponent<MeshCollider>(); // Коллайдер.
                mc.sharedMesh = mesh; // По тому же мешу.
            }
            _chunks[key] = new Chunk { Go = go, Mesh = mesh, Lod = lod, Cx = cx, Cz = cz }; // Запоминаем.
        }

        // Уничтожает все чанки (используется при перелёте на новую планету).
        public void Destroy()
        {
            if (ChunksRoot != null) Object.Destroy(ChunksRoot.gameObject); // Уничтожаем контейнер с детьми.
            _chunks.Clear(); // Чистим словарь.
            _queue.Clear(); // Чистим очередь.
            _queued.Clear(); // Чистим множество.
            _desired.Clear(); // Чистим желаемый набор.
        }

        // Создаёт процедурную текстуру лунного реголита (мраморные пятна, крапинки, мелкие кратеры) и назначает её материалу.
        public static void ApplyRegolithTexture(Material mat, int seed, Color tint)
        {
            if (mat == null) return; // Нет материала.
            const int size = 256; // Размер текстуры.
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGB24, true) { name = $"Regolith_{seed}", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 4 }; // Текстура.
            Color dark = new Color(0.30f, 0.32f, 0.37f) * tint; // Тёмные «моря» (холодный серо-синий).
            Color mid = new Color(0.52f, 0.54f, 0.59f) * tint; // Основной реголит.
            Color light = new Color(0.76f, 0.77f, 0.80f) * tint; // Светлые возвышенности и выбросы.
            Color[] px = new Color[size * size]; // Пиксели.
            uint grainState = (uint)(seed * 7919 + 31); if (grainState == 0) grainState = 1; // Отдельное состояние для крапинок.
            // Бесшовный шум на торе: смешиваем 4 сдвинутые копии (u,v), (u-1,v), (u,v-1), (u-1,v-1), поэтому края текстуры совпадают.
            float Tile(float u, float v, float freq, float zOff, int off, int oct)
            {
                float a = LunarMath.Fbm(new Vector3(u * freq, v * freq, zOff), off, oct, 1f, 2.05f, 0.5f); // Основная копия.
                float b = LunarMath.Fbm(new Vector3((u - 1f) * freq, v * freq, zOff), off, oct, 1f, 2.05f, 0.5f); // Сдвиг по U.
                float c = LunarMath.Fbm(new Vector3(u * freq, (v - 1f) * freq, zOff), off, oct, 1f, 2.05f, 0.5f); // Сдвиг по V.
                float d = LunarMath.Fbm(new Vector3((u - 1f) * freq, (v - 1f) * freq, zOff), off, oct, 1f, 2.05f, 0.5f); // Сдвиг по обоим.
                return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v); // Билинейное смешивание копий.
            }
            for (int y = 0; y < size; y++) // По Y.
            {
                for (int x = 0; x < size; x++) // По X.
                {
                    float u = x / (float)size, v = y / (float)size; // Нормированные координаты.
                    float n = Tile(u, v, 4.2f, seed * 0.017f, seed + 5, 3); // Крупные «моря» и пятна.
                    float n2 = Tile(u, v, 9.5f, seed * 0.031f, seed + 77, 2); // Средние пятна.
                    float grain = Tile(u, v, 27f, seed * 0.011f, seed + 191, 1); // Мелкая зернистость.
                    float k = Mathf.Clamp01(n * 0.55f + n2 * 0.30f + grain * 0.15f + 0.04f); // Смешиваем слои.
                    Color c = k < 0.46f ? Color.Lerp(dark, mid, k / 0.46f) : Color.Lerp(mid, light, (k - 0.46f) / 0.54f); // Градиент тёмные моря → светлые возвышенности.
                    float sp = LunarMath.Next01(ref grainState); // Псевдослучайное число для мелких кратеров-точек.
                    if (sp > 0.9982f) c = Color.Lerp(c, dark * 0.62f, 0.6f); // Редкая тёмная точка-кратер.
                    else if (sp < 0.0012f) c = Color.Lerp(c, light * 1.12f, 0.5f); // Редкая светлая крупинка.
                    px[y * size + x] = c; // Записываем пиксель.
                }
            }
            tex.SetPixels(px); // Применяем пиксели.
            tex.Apply(true); // С мип-уровнями.
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex); // URP Lit.
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex); // Запасное свойство.
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white); // Цвет уже в текстуре.
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.08f); // Реголит почти матовый.
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f); // Без металличности.
        }
    }
}
