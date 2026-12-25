using System.Collections.Generic; // Списки, словари, очереди.
using UnityEngine; // Unity API.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Сферическая мини-планета: детерминированный рельеф, дорога экспедиции и потоковая генерация чанков.
    /// Класс не является MonoBehaviour: его создаёт и обновляет WorldBootstrap.
    /// </summary>
    public class PlanetTerrain
    {
        // --- Публичные настройки планеты ---
        public Vector3 Center = Vector3.zero; // Центр планеты в мировых координатах (для прототипа — 0,0,0).
        public float Radius = 2400f; // Средний радиус Луны из ТЗ v0.2.
        public int Seed = 1969; // Сид генерации: рельеф, кратеры и маршрут.
        public float RouteLength = 650f; // Длина демо-маршрута (в продакшене 1200–4000 м; здесь короче для быстрых тестов).
        public Transform ChunksRoot; // Родитель всех чанков (создаётся в конструкторе).
        public Material TerrainMaterial; // Материал поверхности (серый реголит).
        public Material RoadMaterial; // Материал дороги (тёмный укатанный реголит).

        // --- Данные маршрута (заполняются BuildRoute) ---
        public Vector3[] RouteDirs; // Направления из центра планеты к точкам маршрута (единичные векторы).
        public float[] RouteRadii; // Высота (радиус от центра) дороги в каждой точке маршрута.
        public float[] RouteArc; // Пройденное расстояние вдоль маршрута в метрах.
        public float RouteActualLength; // Фактическая длина маршрута после округления шага.

        const int ChunksPerFace = 24; // Сколько чанков вдоль ребра каждой грани куба.
        const int BaseResolution = 32; // Число квадов вдоль стороны чанка для LOD0 (самый подробный).
        const float StepMeters = 4f; // Шаг точек маршрута в метрах.
        const float RoadHalfWidth = 4.5f; // Половина ширины дорожного полотна.
        const float RoadShoulder = 8f; // Ширина плавного перехода от дороги к дикому рельефу.
        const float Lod0Radius = 230f; // До этого расстояния чанк строится в LOD0 и получает коллайдер.
        const float Lod1Radius = 390f; // До этого — LOD1.
        const float ActiveRadius = 580f; // Дальше чанки не создаются.

        // --- Внутреннее состояние ---
        struct Crater { public Vector3 Dir; public float Radius; public float Depth; } // Описание кратера на сфере.
        readonly List<Crater> _craters = new List<Crater>(); // Список кратеров планеты.
        class Chunk { public GameObject Go; public Mesh Mesh; public int Lod; public Vector3 CenterDir; } // Данные одного чанка.
        readonly Dictionary<int, Chunk> _chunks = new Dictionary<int, Chunk>(); // Ключ чанка → данные.
        readonly Dictionary<int, int> _desired = new Dictionary<int, int>(); // Какие чанки и в каком LOD нужны сейчас.
        readonly Queue<int> _queue = new Queue<int>(); // Очередь асинхронной сборки (LOD1/2).
        readonly HashSet<int> _queued = new HashSet<int>(); // Защита от дублей в очереди.
        Vector3 _lastFocus = new Vector3(999999f, 999999f, 999999f); // Где мы строили чанки в прошлый раз.

        // Базисы шести граней куба: нормаль, касательная U, касательная V.
        static readonly Vector3[] FaceN = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        static readonly Vector3[] FaceT = { Vector3.forward, Vector3.back, Vector3.right, Vector3.right, Vector3.left, Vector3.right };
        static readonly Vector3[] FaceB = { Vector3.up, Vector3.up, Vector3.forward, Vector3.back, Vector3.up, Vector3.up };

        public PlanetTerrain(Transform parent, int seed, float radius, Material terrainMaterial, Material roadMaterial)
        {
            Seed = seed; // Запоминаем сид.
            Radius = radius; // Запоминаем радиус.
            TerrainMaterial = terrainMaterial; // Материал рельефа.
            RoadMaterial = roadMaterial; // Материал дороги.
            ChunksRoot = RuntimeKit.Empty("PlanetChunks", parent).transform; // Создаём контейнер чанков.
            GenerateCraters(); // Генерируем кратеры до расчёта высот.
            BuildRoute(); // Строим маршрут экспедиции и высоты дороги.
        }

        // Генерация кратеров по сфере: 28 случайных чаш разного размера.
        void GenerateCraters()
        {
            uint state = (uint)(Seed * 2654435761u + 17u); // Инициализируем xorshift сидом планеты.
            if (state == 0) state = 1; // Ноль — плохое состояние для xorshift.
            for (int i = 0; i < 28; i++) // Создаём 28 кратеров.
            {
                Vector3 dir = LunarMath.RandomDirection(ref state); // Случайное направление на сфере.
                float r = Mathf.Lerp(18f, 90f, Mathf.Pow(LunarMath.Next01(ref state), 2.2f)); // Радиус: маленьких больше, больших меньше.
                float depth = r * Mathf.Lerp(0.12f, 0.24f, LunarMath.Next01(ref state)); // Глубина пропорциональна радиусу.
                _craters.Add(new Crater { Dir = dir, Radius = r, Depth = depth }); // Добавляем кратер в список.
            }
        }

        // Базовый рельеф без учёта дороги и площадок: шум + кратеры.
        public float BaseRadius(Vector3 dir)
        {
            dir.Normalize(); // Гарантируем единичную длину.
            Vector3 p = dir * 2.1f + new Vector3(13.1f, 7.7f, 3.3f); // Смещение, чтобы шум не был симметричным.
            float macro = LunarMath.Fbm(p, Seed, 5, 1f, 2.03f, 0.5f); // Крупный рельеф: 5 октав.
            float ridge = 1f - Mathf.Abs(LunarMath.Fbm(p * 2.6f + Vector3.one * 5f, Seed + 911, 3, 1f, 2.1f, 0.5f) * 2f - 1f); // «Хребты» из модуля шума.
            float detail = LunarMath.Fbm(p * 7.5f, Seed + 333, 3, 1f, 2f, 0.5f); // Мелкая рябь.
            float height = (macro - 0.5f) * 150f + (ridge - 0.5f) * 42f + (detail - 0.5f) * 10f; // Собираем высоту в метрах (до ±100 м).
            foreach (Crater c in _craters) // Проходим по всем кратерам.
            {
                float dot = Vector3.Dot(dir, c.Dir); // Косинус угла между направлением вершины и центром кратера.
                if (dot < 0.9f) continue; // Если кратер далеко (угол > ~25°), быстро пропускаем.
                float angle = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f)); // Угловое расстояние в радианах.
                float arc = angle * Radius; // Переводим угол в метры по поверхности.
                if (arc > c.Radius * 1.35f) continue; // За пределами чаши и вала кратера ничего не меняем.
                float x = arc / c.Radius; // Нормированное расстояние от центра кратера (0 — центр, 1 — кромка).
                float bowl = 1f - LunarMath.Smooth(0.05f, 1f, x); // Чаша: в центре 1, к кромке 0.
                height -= c.Depth * bowl; // Вычитаем глубину чаши.
                float rim = Mathf.Exp(-Mathf.Pow((x - 0.95f) / 0.12f, 2f)); // Гауссов вал чуть снаружи кромки.
                height += c.Depth * 0.22f * rim; // Приподнимаем вал.
            }
            return Radius + height; // Возвращаем радиус от центра планеты.
        }

        // Строит маршрут по сфере: интегрируем движение по геодезической с плавными поворотами.
        void BuildRoute()
        {
            Vector3 p = new Vector3(0.45f, 0.22f, 0.86f).normalized; // Стартовая точка «Море Тишины» на сфере.
            Vector3 axis = Vector3.Cross(p, Vector3.up); // Горизонтальная ось, перпендикулярная радиусу старта.
            if (axis.sqrMagnitude < 0.001f) axis = Vector3.Cross(p, Vector3.right); // Защита от вырожденного случая.
            axis.Normalize(); // Нормируем ось.
            Vector3 t = Vector3.Cross(axis, p).normalized; // Начальное направление движения — касательная к сфере.
            int count = Mathf.CeilToInt(RouteLength / StepMeters) + 1; // Число точек маршрута.
            RouteDirs = new Vector3[count]; // Выделяем массивы.
            RouteRadii = new float[count];
            RouteArc = new float[count];
            for (int i = 0; i < count; i++) // Проходим по точкам.
            {
                RouteDirs[i] = p; // Сохраняем направление.
                RouteRadii[i] = BaseRadius(p); // Пока без сглаживания — базовый рельеф под дорогой.
                RouteArc[i] = i * StepMeters; // Пройденный путь.
                float s = i * StepMeters; // Текущая длина для формул поворотов.
                float yaw = Mathf.Sin(s * 0.0105f + Seed * 0.013f) * 0.016f + Mathf.Sin(s * 0.027f + 1.7f) * 0.006f; // Плавные S-образные повороты (рад на шаг).
                float a = StepMeters / Radius; // Угол шага по сфере.
                Vector3 pNext = (p * Mathf.Cos(a) + t * Mathf.Sin(a)).normalized; // Переносим точку вдоль геодезической.
                Vector3 tNext = (-p * Mathf.Sin(a) + t * Mathf.Cos(a)).normalized; // Параллельно переносим касательную.
                tNext = Quaternion.AngleAxis(yaw * Mathf.Rad2Deg, pNext) * tNext; // Поворачиваем касательную вокруг нормали — получаем изгиб маршрута.
                pNext = pNext.normalized; // Ещё раз нормируем на всякий случай.
                tNext = LunarMath.Tangent(tNext, pNext).normalized; // Убеждаемся, что касательная перпендикулярна радиусу.
                p = pNext; // Переходим к следующей точке.
                t = tNext;
            }
            // Сглаживаем высоты дороги: усредняем по 7 соседним точкам, чтобы полотно не «прыгало» по шуму.
            float[] smooth = new float[count]; // Массив сглаженных высот.
            for (int i = 0; i < count; i++) // Для каждой точки.
            {
                float sum = 0f; int n = 0; // Сумма и количество соседей.
                for (int k = -3; k <= 3; k++) // Окно ±3 точки.
                {
                    int j = Mathf.Clamp(i + k, 0, count - 1); // Не выходим за границы массива.
                    sum += BaseRadius(RouteDirs[j]); n++; // Копим базовую высоту соседа.
                }
                smooth[i] = sum / n; // Среднее.
            }
            RouteRadii = smooth; // Заменяем высоты дороги сглаженными.
            RouteActualLength = RouteArc[count - 1]; // Фактическая длина.
        }

        // Возвращает индекс ближайшей к направлению dir точки маршрута (по максимальному скалярному произведению).
        public int NearestRouteIndex(Vector3 dir)
        {
            int best = 0; float bestDot = -2f; // Лучший индекс и косинус.
            for (int i = 0; i < RouteDirs.Length; i++) // Перебираем все точки.
            {
                float d = Vector3.Dot(dir, RouteDirs[i]); // Косинус угла.
                if (d > bestDot) { bestDot = d; best = i; } // Запоминаем максимум.
            }
            return best; // Возвращаем индекс.
        }

        // Вектор направления к точке маршрута на расстоянии s метров от старта.
        public Vector3 RouteDirAt(float s)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(s / StepMeters), 0, RouteDirs.Length - 1); // Переводим метры в индекс.
            return RouteDirs[i]; // Направление из центра.
        }

        // Мировой радиус (высоту) дороги в точке s метров от старта.
        public float RouteRadiusAt(float s)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(s / StepMeters), 0, RouteDirs.Length - 1); // Индекс точки.
            return RouteRadii[i]; // Сглаженная высота.
        }

        // Мировая точка на дороге на расстоянии s метров от старта (по направлению из центра).
        public Vector3 RouteWorldAt(float s, float lift = 0f)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(s / StepMeters), 0, RouteDirs.Length - 1); // Индекс.
            return Center + RouteDirs[i] * (RouteRadii[i] + lift); // Центр + направление × (высота + подъём).
        }

        // Сила «приплюснуть» рельеф к высоте площадки: возвращает w в [0..1].
        float PadWeight(Vector3 dir, int routeIndex, float inner, float outer)
        {
            float dot = Mathf.Clamp(Vector3.Dot(dir, RouteDirs[routeIndex]), -1f, 1f); // Косинус угла до центра площадки.
            float dist = Mathf.Acos(dot) * Radius; // Расстояние по поверхности в метрах.
            return 1f - LunarMath.Smooth(inner, outer, dist); // Внутри inner — 1, снаружи outer — 0.
        }

        // Итоговая высота поверхности в направлении dir: рельеф + плоские площадки + дорожная полка.
        public float SurfaceHeight(Vector3 dir)
        {
            dir.Normalize(); // Единичное направление.
            float r = BaseRadius(dir); // Начинаем с дикого рельефа.
            int last = RouteDirs.Length - 1; // Индекс финальной точки.
            float wStart = PadWeight(dir, 0, 10f, 22f); // Вес стартовой площадки (радиус 10 м, плавный переход до 22 м).
            if (wStart > 0f) r = Mathf.Lerp(r, RouteRadii[0], wStart); // Приплюснуть к высоте старта.
            float wEnd = PadWeight(dir, last, 14f, 26f); // Вес финальной площадки (радиус 14 м, переход до 26 м).
            if (wEnd > 0f) r = Mathf.Lerp(r, RouteRadii[last], wEnd); // Приплюснуть к высоте финиша.
            // Дорожная полка: ищем ближайшую точку маршрута и плавно выравниваем полосу вдоль неё.
            float bestDot = -2f; int best = 0; // Лучший косинус и индекс.
            for (int i = 0; i < RouteDirs.Length; i++) // Перебираем точки маршрута.
            {
                float d = Vector3.Dot(dir, RouteDirs[i]); // Косинус угла.
                if (d > bestDot) { bestDot = d; best = i; } // Запоминаем максимум.
            }
            if (bestDot > 0.955f) // Если направление достаточно близко к маршруту (≈17° на R=2400).
            {
                float arc = Mathf.Acos(Mathf.Clamp(bestDot, -1f, 1f)) * Radius; // Расстояние до ближайшей точки дороги.
                float w = 1f - LunarMath.Smooth(RoadHalfWidth, RoadHalfWidth + RoadShoulder, arc); // 1 на полотне, 0 за плечом.
                if (w > 0f) r = Mathf.Lerp(r, RouteRadii[best], w); // Поднимаем/опускаем рельеф к высоте дороги.
            }
            return r; // Итоговый радиус от центра планеты.
        }

        // Мировая точка на поверхности (с учётом дороги) по направлению dir.
        public Vector3 WorldPoint(Vector3 dir)
        {
            dir.Normalize(); // На всякий случай.
            return Center + dir * SurfaceHeight(dir); // Центр + направление × высота.
        }

        // Мировая точка на поверхности для произвольной мировой точки (берём её направление от центра).
        public Vector3 WorldPointFromWorld(Vector3 world)
        {
            return WorldPoint((world - Center).normalized); // Направление = (точка − центр).
        }

        // Перевод кубических координат грани в точку на сфере (cube-to-sphere, более равномерное распределение).
        static Vector3 CubeToSphere(Vector3 c)
        {
            float x2 = c.x * c.x, y2 = c.y * c.y, z2 = c.z * c.z; // Квадраты координат.
            float sx = c.x * Mathf.Sqrt(Mathf.Max(0f, 1f - y2 * 0.5f - z2 * 0.5f + y2 * z2 / 3f)); // Формула для X.
            float sy = c.y * Mathf.Sqrt(Mathf.Max(0f, 1f - z2 * 0.5f - x2 * 0.5f + z2 * x2 / 3f)); // Для Y.
            float sz = c.z * Mathf.Sqrt(Mathf.Max(0f, 1f - x2 * 0.5f - y2 * 0.5f + x2 * y2 / 3f)); // Для Z.
            return new Vector3(sx, sy, sz).normalized; // Нормируем результат.
        }

        // Ключ чанка из индекса грани и координат внутри грани.
        public static int ChunkKey(int face, int cx, int cy) => (face * ChunksPerFace + cy) * ChunksPerFace + cx; // Упаковываем три числа в одно.

        // Центральное направление чанка (для расчёта расстояний и пивота).
        Vector3 ChunkCenterDir(int face, int cx, int cy)
        {
            float u = -1f + 2f * (cx + 0.5f) / ChunksPerFace; // Центр чанка по U в диапазоне [-1..1].
            float v = -1f + 2f * (cy + 0.5f) / ChunksPerFace; // Центр по V.
            Vector3 cube = FaceN[face] + FaceT[face] * u + FaceB[face] * v; // Точка на грани куба.
            return CubeToSphere(cube); // Направление на сфере.
        }

        // Выбирает LOD по расстоянию от фокуса; −1 означает «чанк не нужен».
        static int LodForDistance(float dist)
        {
            if (dist <= Lod0Radius) return 0; // Близко — самый подробный LOD с коллайдером.
            if (dist <= Lod1Radius) return 1; // Средняя зона — 16 квадов.
            if (dist <= ActiveRadius) return 2; // Дальняя зона — 8 квадов.
            return -1; // Дальше — не строим.
        }

        // Полное обновление набора чанков вокруг точки focus (вызывается при старте и при перемещении > 6 м).
        public void Refresh(Vector3 focus)
        {
            _lastFocus = focus; // Запоминаем фокус.
            _desired.Clear(); // Сбрасываем желаемый набор.
            for (int face = 0; face < 6; face++) // По всем граням куба.
            {
                for (int cy = 0; cy < ChunksPerFace; cy++) // По V.
                {
                    for (int cx = 0; cx < ChunksPerFace; cx++) // По U.
                    {
                        int key = ChunkKey(face, cx, cy); // Ключ чанка.
                        Vector3 dir = ChunkCenterDir(face, cx, cy); // Центр чанка на сфере.
                        Vector3 world = Center + dir * Radius; // Приблизительная мировая позиция (по среднему радиусу).
                        float dist = Vector3.Distance(world, focus); // Расстояние до фокуса.
                        if (dist > ActiveRadius + 100f) continue; // Быстрый отсев заведомо далёких чанков.
                        int lod = LodForDistance(dist); // Нужный LOD.
                        if (lod >= 0) _desired[key] = lod; // Запоминаем.
                    }
                }
            }
            // Удаляем чанки, которых нет в желаемом наборе или у которых изменился LOD.
            List<int> remove = new List<int>(); // Список на удаление.
            foreach (KeyValuePair<int, Chunk> kv in _chunks) // Проходим по построенным.
            {
                if (!_desired.TryGetValue(kv.Key, out int lod) || lod != kv.Value.Lod) remove.Add(kv.Key); // Помечаем на удаление.
            }
            foreach (int key in remove) // Удаляем помеченные.
            {
                if (_chunks.TryGetValue(key, out Chunk ch)) // Если есть.
                {
                    _chunks.Remove(key); // Убираем из словаря.
                    if (ch.Go != null) Object.Destroy(ch.Go); // Уничтожаем GameObject (и его коллайдер).
                }
            }
            // Строим отсутствующие: LOD0 — сразу (чтобы под игроком всегда была земля), остальные — в очередь.
            List<KeyValuePair<int, int>> missing = new List<KeyValuePair<int, int>>(); // Список недостающих.
            foreach (KeyValuePair<int, int> kv in _desired) // По желаемому набору.
            {
                if (!_chunks.ContainsKey(kv.Key)) missing.Add(kv); // Если ещё не построен.
            }
            missing.Sort((a, b) => ChunkDistance(a.Key, focus).CompareTo(ChunkDistance(b.Key, focus))); // Сортируем по близости.
            foreach (KeyValuePair<int, int> kv in missing) // В порядке близости.
            {
                if (kv.Value == 0) // LOD0 нужен срочно.
                {
                    BuildChunk(kv.Key, kv.Value); // Строим синхронно.
                }
                else if (_queued.Add(kv.Key)) // Иначе — в очередь, если ещё не там.
                {
                    _queue.Enqueue(kv.Key); // Добавляем ключ в очередь.
                }
            }
        }

        // Вызывается каждый кадр: при смещении фокуса больше 6 м пересобирает набор чанков и строит очередь по 2 чанка за кадр.
        public void UpdateStreaming(Vector3 focus)
        {
            if ((focus - _lastFocus).sqrMagnitude > 36f) Refresh(focus); // 6² = 36: игрок/фургон сдвинулись на 6 метров.
            ProcessQueue(2); // Два фоновых чанка за кадр (LOD1/2).
        }

        // Расстояние от центра чанка до фокуса (для сортировки очереди).
        float ChunkDistance(int key, Vector3 focus)
        {
            int cx = key % ChunksPerFace; // Восстанавливаем cx.
            int rest = key / ChunksPerFace; // Остаток.
            int cy = rest % ChunksPerFace; // Восстанавливаем cy.
            int face = rest / ChunksPerFace; // Восстанавливаем грань.
            Vector3 dir = ChunkCenterDir(face, cx, cy); // Направление центра.
            return Vector3.Distance(Center + dir * Radius, focus); // Расстояние до фокуса.
        }

        // Асинхронная часть: строит по несколько чанков из очереди за кадр.
        public void ProcessQueue(int maxPerFrame = 2)
        {
            int built = 0; // Сколько построили за этот вызов.
            while (_queue.Count > 0 && built < maxPerFrame) // Пока есть очередь и не исчерпан лимит.
            {
                int key = _queue.Dequeue(); // Берём следующий ключ.
                _queued.Remove(key); // Снимаем пометку очереди.
                if (_chunks.ContainsKey(key)) continue; // Уже построен другим путём.
                if (!_desired.TryGetValue(key, out int lod)) continue; // Может быть, уже не нужен.
                if (_chunks.TryGetValue(key, out Chunk existing) && existing.Lod == lod) continue; // Уже с нужным LOD.
                BuildChunk(key, lod); // Строим.
                built++; // Увеличиваем счётчик.
            }
        }

        // Строит один чанк: меш с плоскими нормалями, при LOD0 — ещё и MeshCollider.
        void BuildChunk(int key, int lod)
        {
            if (_chunks.TryGetValue(key, out Chunk old)) // Если на этом месте уже есть чанк.
            {
                _chunks.Remove(key); // Удаляем старую запись.
                if (old.Go != null) Object.Destroy(old.Go); // Уничтожаем старый объект.
            }
            int cx = key % ChunksPerFace; // Восстанавливаем координаты.
            int rest = key / ChunksPerFace;
            int cy = rest % ChunksPerFace;
            int face = rest / ChunksPerFace;
            Vector3 centerDir = ChunkCenterDir(face, cx, cy); // Центр чанка.
            float pivotRadius = SurfaceHeight(centerDir); // Высота в центре чанка.
            Vector3 pivot = Center + centerDir * pivotRadius; // Мировая точка пивота.
            int res = BaseResolution >> lod; // Разрешение сетки: 32 / 16 / 8.
            int side = res + 1; // Число вершин вдоль стороны.
            Vector3[] gridDir = new Vector3[side * side]; // Направления для каждой вершины сетки.
            float[] gridHeight = new float[side * side]; // Высоты для каждой вершины.
            float u0 = -1f + 2f * cx / ChunksPerFace; // Левый край чанка по U.
            float u1 = -1f + 2f * (cx + 1) / ChunksPerFace; // Правый край.
            float v0 = -1f + 2f * cy / ChunksPerFace; // Нижний край по V.
            float v1 = -1f + 2f * (cy + 1) / ChunksPerFace; // Верхний край.
            for (int j = 0; j < side; j++) // Строки сетки.
            {
                for (int i = 0; i < side; i++) // Столбцы.
                {
                    float u = Mathf.Lerp(u0, u1, (float)i / res); // U вершины.
                    float v = Mathf.Lerp(v0, v1, (float)j / res); // V вершины.
                    Vector3 cube = FaceN[face] + FaceT[face] * u + FaceB[face] * v; // Точка на грани куба.
                    Vector3 dir = CubeToSphere(cube); // Направление на сфере.
                    gridDir[j * side + i] = dir; // Запоминаем направление.
                    gridHeight[j * side + i] = SurfaceHeight(dir); // Считаем высоту с учётом дороги.
                }
            }
            int triCount = res * res * 2; // Два треугольника на каждый квад.
            Vector3[] verts = new Vector3[triCount * 3]; // Плоская заливка: 3 уникальные вершины на треугольник.
            Vector3[] normals = new Vector3[triCount * 3]; // Нормали (по одной на треугольник).
            int[] tris = new int[triCount * 3]; // Индексы (просто 0,1,2,3...).
            int w = 0; // Пишущий курсор.
            for (int j = 0; j < res; j++) // Квады по строкам.
            {
                for (int i = 0; i < res; i++) // Квады по столбцам.
                {
                    int a = j * side + i, b = a + 1, c = a + side, d = c + 1; // Четыре угла квада.
                    AddTriangle(gridDir[a], gridHeight[a], gridDir[b], gridHeight[b], gridDir[c], gridHeight[c], pivot, verts, normals, tris, ref w, centerDir); // Первый треугольник.
                    AddTriangle(gridDir[b], gridHeight[b], gridDir[d], gridHeight[d], gridDir[c], gridHeight[c], pivot, verts, normals, tris, ref w, centerDir); // Второй треугольник.
                    // Координаты внутри AddTriangle добавляют Center, чтобы меш работал и при центре планеты не в нуле.
                }
            }
            Mesh mesh = new Mesh { name = $"Chunk_{face}_{cx}_{cy}_L{lod}" }; // Создаём меш.
            mesh.indexFormat = IndexFormat.UInt16; // Вершин меньше 65535 — хватит 16-битных индексов.
            mesh.vertices = verts; // Записываем вершины.
            mesh.normals = normals; // Записываем нормали.
            mesh.triangles = tris; // Записываем треугольники.
            mesh.RecalculateBounds(); // Пересчитываем границы для отсечения.
            GameObject go = new GameObject($"Chunk_f{face}_{cx}_{cy}_L{lod}"); // Создаём GameObject чанка.
            go.transform.SetParent(ChunksRoot, false); // В контейнер чанков.
            go.transform.position = pivot; // Пивот — центр чанка на поверхности.
            go.layer = Layers.Terrain; // Слой земли.
            go.AddComponent<MeshFilter>().sharedMesh = mesh; // Меш.
            MeshRenderer mr = go.AddComponent<MeshRenderer>(); // Рендерер.
            mr.sharedMaterial = TerrainMaterial; // Серый реголит.
            mr.shadowCastingMode = ShadowCastingMode.On; // Тени от рельефа.
            if (lod == 0) // Только ближайшие чанки получают физический коллайдер.
            {
                MeshCollider mc = go.AddComponent<MeshCollider>(); // Коллайдер по мешу.
                mc.sharedMesh = mesh; // Тот же меш.
            }
            _chunks[key] = new Chunk { Go = go, Mesh = mesh, Lod = lod, CenterDir = centerDir }; // Запоминаем чанк.
        }

        // Добавляет один плоский треугольник: вычисляет мировые позиции, нормаль и при необходимости разворачивает обход.
        void AddTriangle(Vector3 da, float ha, Vector3 db, float hb, Vector3 dc, float hc, Vector3 pivot,
            Vector3[] verts, Vector3[] normals, int[] tris, ref int w, Vector3 centerDir)
        {
            Vector3 wa = Center + da * ha, wb = Center + db * hb, wc = Center + dc * hc; // Мировые позиции (с учётом центра планеты).
            Vector3 n = Vector3.Cross(wb - wa, wc - wa); // Нормаль по правилу правой руки.
            if (n.sqrMagnitude > 1e-8f) n.Normalize(); else n = centerDir; // У вырожденного треугольника берём радиальную нормаль, чтобы не сбить индексацию.
            if (Vector3.Dot(n, centerDir) < 0f) // Если нормаль смотрит внутрь планеты.
            {
                (wb, wc) = (wc, wb); // Меняем местами две вершины.
                n = -n; // Разворачиваем нормаль наружу.
            }
            int baseIndex = w; // Индекс первой вершины в массиве.
            verts[w] = wa - pivot; normals[w] = n; tris[w] = baseIndex; w++; // Первая вершина (локально относительно пивота).
            verts[w] = wb - pivot; normals[w] = n; tris[w] = baseIndex + 1; w++; // Вторая.
            verts[w] = wc - pivot; normals[w] = n; tris[w] = baseIndex + 2; w++; // Третья.
        }

        // Уничтожает все чанки (используется при перелёте на новую планету).
        public void Destroy()
        {
            if (ChunksRoot != null) Object.Destroy(ChunksRoot.gameObject); // Уничтожаем контейнер вместе с детьми.
            _chunks.Clear(); // Чистим словарь.
            _queue.Clear(); // Чистим очередь.
            _queued.Clear(); // Чистим множество.
            _desired.Clear(); // Чистим желаемый набор.
        }
    }
}
