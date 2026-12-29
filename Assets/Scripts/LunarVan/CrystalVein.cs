using System; // Serializable.
using System.Collections.Generic; // List.
using UnityEngine; // MonoBehaviour, Transform, Rigidbody, ParticleSystem.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Параметры ручных инструментов добычи кристаллических жил (v0.23).</summary>
    public static class MiningTools
    {
        public const string LaserCutter = "laser_cutter"; // Ручной лазерный резак (стартовый крафт из металлолома).
        public const string ReinforcedCutter = "reinforced_cutter"; // Усиленный лазерный резак (в 2 раза быстрее и больше осколков).
        public const string Pickaxe = "pickaxe"; // Кирка-перфоратор (поддерживается как ручной инструмент).
        public const string MiniDrill = "minidrill"; // Переносная мини-буровая установка (устанавливается по E).

        // Является ли предмет ручным инструментом добычи (ЛКМ по жиле).
        public static bool IsHandTool(string id) => id == LaserCutter || id == ReinforcedCutter || id == Pickaxe;
        // Лазерный ли это инструмент (визуальный луч + непрерывный звук).
        public static bool IsLaser(string id) => id == LaserCutter || id == ReinforcedCutter;
        // Интервал между тиками урона, сек.
        public static float TickInterval(string id) => id == Pickaxe ? 0.42f : 0.16f;
        // Урон жиле за один тик/удар.
        public static float Damage(string id) => id == ReinforcedCutter ? 10f : (id == Pickaxe ? 9f : 5f);
        // Даёт ли инструмент повышенный выход осколков (усиленный резак).
        public static bool BonusYield(string id) => id == ReinforcedCutter;
        // Человекочитаемое имя инструмента.
        public static string DisplayName(string id) => id == ReinforcedCutter ? "Усиленный лазерный резак" : (id == Pickaxe ? "Кирка-перфоратор" : (id == MiniDrill ? "Переносная мини-буровая установка" : "Ручной лазерный резак"));
    }

    /// <summary>Сетевой снимок состояния кристаллической жилы (v0.23): прочность, отколотые стадии/осколки, тряска.</summary>
    [Serializable]
    public struct CrystalVeinNetworkState
    {
        public int index; // Индекс жилы в мире.
        public float durability; // Текущая прочность.
        public float maxDurability; // Максимальная прочность.
        public int droppedStages; // Сколько порогов 25% пройдено (0..4).
        public int droppedShards; // Сколько осколков уже отколото (включая бонусные).
        public int shakeCounter; // Счётчик ударов/вздрагиваний (для синхронизации микро-тряски).
        public bool depleted; // Жила полностью выработана.
    }

    /// <summary>
    /// Кристаллическая жила (v0.23): месторождение с запасом прочности, центральным кристаллом и боковыми сегментами.
    /// Удары инструментов вызывают микро-тряску, искры в точке контакта, плавное уменьшение масштаба и затухание Emission.
    /// Каждые 25% прочности от жилы физически откалывается кусок (Rigidbody + импульс), который падает и становится
    /// подбираемым кристаллом; при нуле прочности остаётся только каменная порода у основания.
    /// </summary>
    [DisallowMultipleComponent]
    public class CrystalVein : MonoBehaviour
    {
        class Part
        {
            public Transform T; // Трансформ части.
            public Renderer R; // Рендерер.
            public Material Mat; // Уникальный экземпляр материала (для затухания Emission).
            public Vector3 BasePos; // Базовая локальная позиция.
            public Vector3 BaseScale; // Базовый локальный масштаб.
            public Color BaseEmission; // Базовое свечение.
            public Color BaseColor; // Базовый цвет.
            public bool Core; // Центральный кристалл.
            public bool Detached; // Уже отколота/скрыта.
        }

        // --- Публичное состояние (для игрока, UI, тестов и сети) ---
        public int VeinIndex { get; private set; } // Индекс жилы в мире.
        public WorldBootstrap World { get; private set; } // Мир-владелец.
        public float MaxDurability { get; private set; } = 100f; // Максимальная прочность.
        public float Durability { get; private set; } = 100f; // Текущая прочность.
        public float Durability01 => MaxDurability > 0.001f ? Mathf.Clamp01(Durability / MaxDurability) : 0f; // Доля прочности 0..1.
        public bool Depleted => Durability <= 0.001f; // Полностью выработана.
        public int ThresholdsCrossed { get; private set; } // Пройдено порогов 25%.
        public int DroppedShardCount { get; private set; } // Сколько осколков отколото.
        public int ShakeCount { get; private set; } // Счётчик вздрагиваний (ударов).
        public int HitCount { get; private set; } // Сколько раз по жиле попали.
        public int SparksEmitted { get; private set; } // Сколько искр выпущено.
        public float VisualScaleFactor { get; private set; } = 1f; // Текущий множитель масштаба кристаллов.
        public float EmissionFactor { get; private set; } = 1f; // Текущий множитель яркости свечения.
        public float LastShakeAmplitude { get; private set; } // Амплитуда последней тряски (для тестов/отладки).
        public Vector3 LastHitPoint { get; private set; } // Точка последнего контакта.
        public ParticleSystem Sparks { get; private set; } // Система частиц искр в точке контакта.
        public Transform RockBase { get; private set; } // Каменная порода у основания (остаётся после выработки).
        public Transform CorePart => _core != null ? _core.T : null; // Центральный кристалл.
        public Vector3 AimPoint => transform.position + Vector3.up * 1.35f; // Точка прицеливания/контакта по умолчанию.
        public IReadOnlyList<CrystalShardPickup> SpawnedShards => _spawnedShards; // Отколотые физические осколки.
        public int ActiveSegmentsCount { get { int n = 0; for (int i = 0; i < _parts.Count; i++) if (!_parts[i].Core && !_parts[i].Detached && _parts[i].T != null && _parts[i].T.gameObject.activeInHierarchy) n++; return n; } } // Активные боковые сегменты.

        readonly List<Part> _parts = new List<Part>(); // Все части кристалла (core + сегменты).
        readonly List<CrystalShardPickup> _spawnedShards = new List<CrystalShardPickup>(); // Отколотые осколки.
        Part _core; // Центральный элемент.
        Light[] _lights = new Light[0]; // Источники света жилы (гаснут при выработке).
        float[] _lightBase = new float[0]; // Базовая яркость источников.
        float _shakeTime, _shakeDuration = 0.22f, _shakeMax = 0.055f, _phase; // Параметры микро-тряски.
        bool _visualDirty = true; // Нужно пересчитать масштаб/Emission.
        bool _initialized; // Инициализирована ли жила.
        int _shardSerial; // v1.43: порядковый номер осколка для стабильного сетевого ключа.
        static Material _sparkMat; // Общий материал искр (Sprites/Default).

        // Инициализация жилы: клонирует материалы кристаллов (чтобы Emission гас только у этой жилы), создаёт систему искр.
        public void Initialize(WorldBootstrap world, int index, Transform rockBase, Transform core, IList<Transform> segments, float maxDurability = 100f)
        {
            World = world; VeinIndex = index; RockBase = rockBase; MaxDurability = Mathf.Max(1f, maxDurability); Durability = MaxDurability; // Базовые поля.
            StripPickupFromRockBase(); // v0.77: каменное основание жилы никогда не является подбираемым предметом (нет скрипта/триггера лута).
            _phase = index * 1.37f; // Индивидуальная фаза тряски.
            AddPart(core, true); // Центральный кристалл.
            if (segments != null) for (int i = 0; i < segments.Count; i++) AddPart(segments[i], false); // Боковые отростки/сегменты.
            // На всякий случай гарантируем минимум 3 боковых сегмента (для порогов 75/50/25%) — генерируем недостающие.
            while (CountParts(false) < 3) AddGeneratedSegment(CountParts(false));
            _lights = GetComponentsInChildren<Light>(true); // Свет жилы.
            _lightBase = new float[_lights.Length]; for (int i = 0; i < _lights.Length; i++) _lightBase[i] = _lights[i] != null ? _lights[i].intensity : 0f; // Запоминаем яркость.
            BuildSparks(); // Частицы искр.
            _initialized = true; // Готово.
            ApplyVisualImmediate(); // Фиксируем исходный вид.
        }

        int CountParts(bool sideOnly)
        {
            int n = 0; for (int i = 0; i < _parts.Count; i++) if (sideOnly || !_parts[i].Core) n++; return n; // Подсчёт.
        }

        void AddPart(Transform t, bool core)
        {
            if (t == null) return; // Нет части.
            Renderer r = t.GetComponent<Renderer>(); if (r == null) return; // Нет рендерера.
            Material src = r.sharedMaterial; Material inst = null; Color baseEmission = Color.black; Color baseColor = Color.white; // Материал.
            if (src != null) // Создаём уникальную копию материала этой жилы.
            {
                inst = new Material(src) { name = src.name + "_Vein" + VeinIndex }; inst.enableInstancing = true; // Копия с GPU Instancing.
                if (inst.HasProperty("_EmissionColor")) { inst.EnableKeyword("_EMISSION"); baseEmission = inst.GetColor("_EmissionColor"); } // Свечение.
                if (inst.HasProperty("_BaseColor")) baseColor = inst.GetColor("_BaseColor"); else if (inst.HasProperty("_Color")) baseColor = inst.GetColor("_Color"); // Цвет.
                r.sharedMaterial = inst; // Назначаем копию.
            }
            t.gameObject.isStatic = false; // Части жилы динамические (тряска/откол/масштаб).
            Part p = new Part { T = t, R = r, Mat = inst, BasePos = t.localPosition, BaseScale = t.localScale, BaseEmission = baseEmission, BaseColor = baseColor, Core = core }; // Запись.
            _parts.Add(p); if (core) _core = p; // Сохраняем.
        }

        void AddGeneratedSegment(int ordinal)
        {
            GameObject go = new GameObject("GeneratedSegment" + ordinal); go.layer = Layers.Prop; // v0.69: без куба-примитива; визуал — CrystalShard-модель.
            go.transform.SetParent(transform, false); // Дочерний жиле.
            float ang = (ordinal + 1) * 2.1f; // Угол.
            go.transform.localPosition = new Vector3(Mathf.Cos(ang) * 0.55f, 0.75f, Mathf.Sin(ang) * 0.55f); // Позиция.
            go.transform.localScale = new Vector3(0.55f, 0.75f, 0.55f); // Размер.
            go.transform.localEulerAngles = new Vector3(8f, ordinal * 47f, 12f); // Наклон.
            GameObject prefab = WorldBootstrap.LoadResourcePrefab("CrystalShard");
            if (prefab != null) { GameObject vis = Instantiate(prefab, go.transform, false); vis.name = "CrystalShardModel"; vis.transform.localPosition = new Vector3(0f, -0.35f, 0f); vis.transform.localRotation = Quaternion.identity; RuntimeKit.SetLayer(vis, Layers.Prop); }
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length > 0) { go.transform.localScale = Vector3.one; go.transform.localEulerAngles = Vector3.zero; AddPart(rs[0].transform, false); }
            else // Безопасный откат (без префаба): видимый рендерер для AddPart, чтобы жила всё равно получила 3 сегмента.
            {
                GameObject fb = GameObject.CreatePrimitive(PrimitiveType.Cube); fb.name = "GeneratedSegmentMesh"; fb.transform.SetParent(go.transform, false);
                fb.transform.localScale = new Vector3(0.34f, 0.9f, 0.34f); Collider c = fb.GetComponent<Collider>(); if (c != null) Destroy(c);
                fb.GetComponent<Renderer>().sharedMaterial = RuntimeKit.Lit("PickCrystal", new Color(0.58f, 0.38f, 0.95f), 0.1f, 0.5f, new Color(0.80f, 0.38f, 1.7f));
                AddPart(fb.transform, false);
            }
        }

        void BuildSparks()
        {
            if (Sparks != null) return; // Уже есть.
            GameObject fx = new GameObject("VeinSparks"); // Объект частиц.
            Transform parent = World != null && World.GeneratedRoot != null ? World.GeneratedRoot : transform; // В корень мира (не в DecorTag-иерархию жилы, чтобы искры не искажали её габариты LOD).
            fx.transform.SetParent(parent, false); fx.layer = 0; // Родитель.
            ParticleSystem ps = fx.AddComponent<ParticleSystem>(); // Компонент.
            ParticleSystem.MainModule main = ps.main; // Основные параметры.
            main.loop = true; main.playOnAwake = true; main.simulationSpace = ParticleSystemSimulationSpace.World; // Мировые частицы, система живёт для Emit.
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.55f); // Время жизни.
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.2f); // Начальная скорость (переопределяется Emit).
            main.startSize = new ParticleSystem.MinMaxCurve(MiningToolFx.SparkStartSize); // v0.82: Start Size искр в точке контакта = 0.02f.
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.86f, 0.68f, 1f, 1f), new Color(1f, 0.82f, 0.42f, 1f)); // Оттенки кристалла/искр.
            main.gravityModifier = 0.9f; main.maxParticles = 220; // Гравитация и лимит.
            ParticleSystem.EmissionModule em = ps.emission; em.enabled = true; em.rateOverTime = 0f; // Только по Emit.
            ParticleSystem.ShapeModule sh = ps.shape; sh.enabled = false; // Форма не нужна.
            ParticleSystemRenderer pr = fx.GetComponent<ParticleSystemRenderer>(); // Рендерер.
            pr.renderMode = ParticleSystemRenderMode.Billboard; pr.sharedMaterial = SparkMaterial(); // v0.82: материал принудительно с мягкой круглой текстурой искры.
            pr.shadowCastingMode = ShadowCastingMode.Off; pr.receiveShadows = false; // Без теней.
            SparkMaterial().enableInstancing = true; // Инстансинг.
            Sparks = ps; // Сохраняем.
        }

        static Material SparkMaterial()
        {
            if (_sparkMat != null) return _sparkMat; // Уже создан.
            _sparkMat = RuntimeKit.SoftSparkMaterial("VeinSparkMat"); // v0.82: мягкая круглая текстура искры (radial alpha) вместо квадрата.
            if (_sparkMat != null) _sparkMat.enableInstancing = true;
            return _sparkMat; // Готово.
        }

        // Выпускает светящиеся частицы/искры в точке контакта (Particle System).
        public void EmitSparks(Vector3 worldPoint, int count, float speed = 3.2f)
        {
            if (Sparks == null) BuildSparks(); // Система частиц.
            if (Sparks == null || count <= 0) return; // Нечего выпускать.
            count = Mathf.Min(count, 36); // Ограничение на кадр.
            Color c1 = _core != null ? _core.BaseEmission : new Color(0.8f, 0.4f, 1.7f); Color a = new Color(Mathf.Clamp01(c1.r * 0.7f + 0.2f), Mathf.Clamp01(c1.g * 0.7f + 0.2f), Mathf.Clamp01(c1.b * 0.5f + 0.3f), 1f); // Цвет кристалла.
            Color b = new Color(1f, 0.86f, 0.48f, 1f); // Янтарные искры.
            for (int i = 0; i < count; i++) // По частицам.
            {
                Vector3 dir = UnityEngine.Random.onUnitSphere; dir.y = Mathf.Abs(dir.y) * 0.75f + 0.12f; dir.Normalize(); // Вверх и в стороны.
                ParticleSystem.EmitParams ep = new ParticleSystem.EmitParams // Параметры одной частицы.
                {
                    position = worldPoint + dir * 0.04f, // Точка контакта.
                    velocity = dir * speed * UnityEngine.Random.Range(0.45f, 1.15f), // Разлёт.
                    startLifetime = UnityEngine.Random.Range(0.22f, 0.52f), // Жизнь.
                    startSize = MiningToolFx.SparkStartSize, // v0.82: строго 0.02 м — мягкие круглые искры в точке контакта.
                    startColor = Color.Lerp(a, b, UnityEngine.Random.Range(0f, 0.55f)) // Свечение.
                };
                Sparks.Emit(ep, 1); // Выпуск.
                SparksEmitted++; // Счётчик.
            }
        }

        // Главный удар по жиле: урон, вздрагивание, искры, пороги откола осколков.
        public void ApplyHit(float damage, Vector3 worldHitPoint, Vector3 hitDir, bool bonusYield = false, string toolId = "")
        {
            if (!_initialized || Depleted || damage <= 0f) return; // Защита.
            // v1.43: разрушение жилы и спавн осколков контролирует сервер — клиент только просит сервер применить удар.
            if (World != null && World.IsCoopClient && CoopNetwork.IsConnectedClient)
            {
                EmitSparks(worldHitPoint, bonusYield ? 12 : 8, bonusYield ? 3.4f : 2.8f); // Локальный визуальный отклик (без изменения прочности/осколков).
                CoopNetwork.NotifyLocalVeinHit(this, damage, worldHitPoint, hitDir, bonusYield, toolId); // ServerRpc: сервер применит урон и разошлёт осколки/состояние.
                return; // Локально жилу не меняем.
            }
            HitCount++; // Счётчик попаданий.
            LastHitPoint = worldHitPoint; // Точка контакта.
            float before01 = Durability01; // Было.
            Durability = Mathf.Max(0f, Durability - damage); // Урон.
            float after01 = Durability01; // Стало.
            _visualDirty = true; // Пересчитать масштаб/Emission.
            // Вздрагивание жилы.
            ShakeCount++; _shakeTime = _shakeDuration; _shakeMax = bonusYield ? 0.07f : 0.055f; LastShakeAmplitude = _shakeMax; // Тряска.
            EmitSparks(worldHitPoint, bonusYield ? 20 : 14, bonusYield ? 3.8f : 3.2f); // Искры в точке контакта.
            // Пороги 75%, 50%, 25% и 0% — откалываем сегменты/осколки.
            int targetStage = Durability <= 0.0001f ? 4 : Mathf.Clamp(Mathf.FloorToInt((1f - after01) * 4f + 0.0001f), 0, 4); // Сколько порогов пройдено.
            int perStage = 1 + (bonusYield ? 1 : 0); // Осколков за порог (усиленный резак — в 2 раза больше).
            while (ThresholdsCrossed < targetStage) // По новым порогам.
            {
                ThresholdsCrossed++; // Следующий порог.
                CrossStage(ThresholdsCrossed, perStage, worldHitPoint, hitDir, false); // Откол/финал.
            }
            if (before01 > 0f && after01 <= 0f && ThresholdsCrossed < 4) // Гарантированно финализируем при нуле.
            {
                ThresholdsCrossed = 4; CrossStage(4, perStage, worldHitPoint, hitDir, false); // Финал.
            }
            // v1.43: клиентский путь завершается ранним возвратом выше (сервер авторитетно применяет удар).
        }

        // v1.43: публичные обёртки для конструктора удалённых осколков (WorldBootstrap).
        public static void DisableRockPartsStatic(Transform root) { DisableRockParts(root); }
        public static void EnsureNeonShardMaterialsStatic(Transform root) { EnsureNeonShardMaterials(root); }

        // v1.59: подбираемые осколки спавнятся на 0.4–0.6 м выше центра каменного основания (0.5 м) и не застревают внутри подложки.
        public const float ShardSpawnHeightAboveBase = 0.5f; // Высота спавна осколков над центром основания, м (0.4–0.6).
        Vector3 BaseCenterWorld()
        {
            if (RockBase != null) // Каменная подложка жилы.
            {
                Renderer rr = RockBase.GetComponent<Renderer>(); if (rr == null) rr = RockBase.GetComponentInChildren<Renderer>(true); // Рендерер основания.
                if (rr != null) return rr.bounds.center; // Центр габаритов подложки.
                return RockBase.position; // Фолбэк — позиция узла RockBase.
            }
            return transform.position; // Нет подложки — центр жилы.
        }
        Vector3 ShardSpawnPoint(Vector3 desired)
        {
            Vector3 baseCenter = BaseCenterWorld(); // Центр основания.
            float minY = baseCenter.y + ShardSpawnHeightAboveBase; // Не ниже 0.5 м над центром основания.
            if (desired.y < minY) desired.y = minY; // Приподнимаем осколок над подложкой.
            return desired;
        }
        // v1.59: отключает все коллайдеры жилы/подложки в момент разрушения, чтобы осколки не застревали и не выталкивались камнем.
        void DisableVeinColliders()
        {
            Collider[] cols = GetComponentsInChildren<Collider>(true); // Все коллайдеры жилы, включая корневой и RockBase.
            for (int i = 0; i < cols.Length; i++) if (cols[i] != null) cols[i].enabled = false; // Выключаем физику жилы.
        }

        // Переход через порог: stage 1..3 — откалываем боковые сегменты; stage 4 — финал (жила полностью удаляется вместе с подложкой).
        void CrossStage(int stage, int dropCount, Vector3 hitPoint, Vector3 hitDir, bool fromNetwork)
        {
            dropCount = Mathf.Max(0, dropCount); // Нормализация.
            if (stage >= 4) // Финальный порог: жила выработана.
            {
                DisableVeinColliders(); // v1.59: коллайдер жилы выключен ДО спавна финальных осколков — они не застрянут в подложке.
                Vector3 baseCenter = BaseCenterWorld(); // Центр каменного основания.
                Vector3 center = new Vector3(baseCenter.x, baseCenter.y + ShardSpawnHeightAboveBase, baseCenter.z); // 0.5 м выше центра основания.
                for (int i = 0; i < dropCount; i++) // Финальные осколки над подложкой с небольшим разбросом по горизонтали.
                {
                    Vector3 spawn = center + new Vector3((i - (dropCount - 1) * 0.5f) * 0.16f, 0f, ((i & 1) == 0 ? 1f : -1f) * 0.09f); // Разносим по ширине основания.
                    SpawnDroppedShard(null, spawn, hitDir, i, fromNetwork); // Спавн осколка (SpawnDroppedShard дополнительно гарантирует высоту >= base+0.5).
                }
                DroppedShardCount += dropCount; // Счётчик.
                FinalizeDepleted(fromNetwork); // Скрываем/отключаем кристаллы, подложку и коллайдеры.
                return; // Готово.
            }
            for (int i = 0; i < dropCount; i++) // Осколки этого порога.
            {
                Part seg = TakeSegment(); // Берём боковой сегмент.
                if (seg != null) // Откалываем реальный сегмент жилы.
                {
                    Vector3 wp = seg.T.position; // Его позиция.
                    SpawnDroppedShard(seg, wp, hitDir, i, fromNetwork); // Отцепляем с Rigidbody и импульсом.
                }
                else // Сегментов не осталось — создаём процедурный осколок.
                {
                    Vector3 wp = transform.position + Vector3.up * (0.9f + 0.15f * i) + UnityEngine.Random.insideUnitSphere * 0.4f; wp.y = transform.position.y + 0.9f + 0.2f * i; // Точка.
                    SpawnDroppedShard(null, wp, hitDir, i, fromNetwork); // Создаём.
                }
            }
            DroppedShardCount += dropCount; // Учитываем.
        }

        Part TakeSegment()
        {
            for (int i = _parts.Count - 1; i >= 0; i--) // С конца списка (сначала малые/дальние сегменты).
            {
                Part p = _parts[i]; if (p.Core || p.Detached || p.T == null) continue; // Только активные боковые.
                p.Detached = true; return p; // Забираем.
            }
            return null; // Нет сегментов.
        }

        // v0.77: отключает каменные части (RockBase/RockStrata/CrystalBits), чтобы осколок был только светящимся кристаллом.
        static void DisableRockParts(Transform root)
        {
            if (root == null) return; // Нет корня.
            for (int i = root.childCount - 1; i >= 0; i--) // Прямые дочерние узлы модели CrystalShard/сегмента.
            {
                Transform c = root.GetChild(i); if (c == null) continue; // Защита.
                string n = c.name; // Имя узла.
                if (n.StartsWith("Rock") || n == "CrystalBits") c.gameObject.SetActive(false); // Каменное основание/мелкие зубцы на камне — скрываем и исключаем из bounds.
            }
        }

        // v0.77: каждый выпавший осколок получает яркое неоновое Emission-свечение (клонированные материалы, чтобы не менять ассеты мира).
        static void EnsureNeonShardMaterials(Transform root)
        {
            if (root == null) return; // Нет корня.
            Dictionary<Material, Material> cache = new Dictionary<Material, Material>(); // Один клон на исходный материал в пределах осколка.
            Renderer[] rs = root.GetComponentsInChildren<Renderer>(false); // Только активные рендереры.
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i]; if (r == null) continue; // Защита.
                Material[] mats = r.sharedMaterials; if (mats == null || mats.Length == 0) continue; // Нет материалов.
                bool changed = false; // Менялись ли материалы.
                for (int k = 0; k < mats.Length; k++)
                {
                    Material m = mats[k]; if (m == null || !m.HasProperty("_EmissionColor")) continue; // Только PBR-кристаллы с Emission.
                    Material neon; if (!cache.TryGetValue(m, out neon)) // Ещё не клонировали.
                    {
                        neon = new Material(m) { name = m.name + "_NeonShard" }; // Копия материала.
                        neon.EnableKeyword("_EMISSION"); // Гарантируем emission-вариант URP Lit.
                        Color e = neon.GetColor("_EmissionColor"); // Базовое свечение.
                        Color bc = neon.HasProperty("_BaseColor") ? neon.GetColor("_BaseColor") : Color.white; // Базовый цвет.
                        float er = Mathf.Max(e.r, bc.r * 1.1f), eg = Mathf.Max(e.g, bc.g * 1.1f), eb = Mathf.Max(e.b, bc.b * 1.1f); // Не даём свечению быть чёрным.
                        neon.SetColor("_EmissionColor", new Color(er * 1.65f + 0.25f, eg * 1.65f + 0.30f, eb * 1.65f + 0.35f, 1f)); // Яркое неоновое свечение для Bloom.
                        neon.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; // Реальное GI-свечение.
                        cache[m] = neon; // В кэш.
                    }
                    mats[k] = neon; changed = true; // Заменяем.
                }
                if (changed) r.sharedMaterials = mats; // Применяем.
            }
        }

        // v0.77: страховка — с каменного основания жилы удаляются любые скрипты подбора и триггеры лута.
        void StripPickupFromRockBase()
        {
            if (RockBase == null) return; // Нет породы.
            CrystalShardPickup[] pickups = RockBase.GetComponentsInChildren<CrystalShardPickup>(true); // Скрипты подбора.
            for (int i = 0; i < pickups.Length; i++) if (pickups[i] != null) Destroy(pickups[i]); // Удаляем.
            Collider[] cols = RockBase.GetComponentsInChildren<Collider>(true); // Коллайдеры породы.
            for (int i = 0; i < cols.Length; i++) if (cols[i] != null && cols[i].isTrigger) Destroy(cols[i]); // Триггеры лута удаляем; обычный коллайдер породы (если есть) не трогаем.
        }

        void SpawnDroppedShard(Part part, Vector3 worldPos, Vector3 hitDir, int ordinal, bool fromNetwork)
        {
            worldPos = ShardSpawnPoint(worldPos); // v1.59: осколок всегда появляется не ниже 0.5 м над центром основания (не внутри подложки).
            string shardKey = "shard_" + VeinIndex + "_" + (_shardSerial++); // v1.43: стабильный сетевой ключ осколка.
            Transform root = World != null && World.GeneratedRoot != null ? World.GeneratedRoot : transform.parent; // Куда класть осколок.
            GameObject go; // Объект осколка.
            Transform visRoot = null; // v0.77: корень визуала-осколка для центрирования по грунту.
            if (part != null && part.T != null) // Отцепляем существующий сегмент кристалла (без каменного основания).
            {
                go = part.T.gameObject; // Объект сегмента.
                Vector3 scale = part.T.lossyScale; // Сохраняем мировой масштаб.
                part.T.SetParent(root, true); // Отцепляем от жилы (в мир).
                part.T.localScale = scale; // Фиксируем масштаб.
                part.T.position = worldPos; // Позиция откола (мировая).
                go.layer = Layers.Interactable; // v1.48: слой взаимодействия/подбора (E).
                go.SetActive(true); // Активен.
                DisableRockParts(go.transform); // v0.77: на всякий случай никакого камня в подбираемом осколке.
                part.T = null; // v1.38: сегмент больше не часть жилы — FinalizeDepleted не должен его скрывать/выключать.
            }
            else // v0.77: финальный осколок — ярко светящаяся модель CrystalShard БЕЗ каменного основания (только кристаллы).
            {
                go = new GameObject("CrystalShard_" + VeinIndex + "_" + DroppedShardCount + "_" + ordinal); // Корень осколка.
                go.transform.SetParent(root, false); // В мир.
                if (root != null) go.transform.position = worldPos; else go.transform.localPosition = worldPos; // Позиция.
                float s = UnityEngine.Random.Range(0.82f, 1.12f); // Масштаб осколка.
                go.transform.localScale = new Vector3(s, s * UnityEngine.Random.Range(0.92f, 1.15f), s); // Слегка вытянутый.
                go.transform.localRotation = UnityEngine.Random.rotation; // Случайный наклон при отколе.
                go.layer = Layers.Interactable; // v1.48: слой взаимодействия/подбора (E).
                GameObject prefab = WorldBootstrap.LoadResourcePrefab("CrystalShard"); // Префаб осколка (Resources/Prototype/Resources).
                if (prefab != null)
                {
                    GameObject vis = UnityEngine.Object.Instantiate(prefab, go.transform, false); // Детализированная друза-осколок.
                    vis.name = "CrystalShardModel"; vis.transform.localPosition = Vector3.zero; vis.transform.localRotation = Quaternion.identity; vis.transform.localScale = Vector3.one; // В локальный ноль, затем центрируем по грунту.
                    RuntimeKit.SetLayer(vis, Layers.Prop); // Слой мира/предмета.
                    DisableRockParts(vis.transform); // v0.77: удаляем RockBase/RockStrata/CrystalBits — тёмная каменная масса не попадает в подбираемый осколок.
                    visRoot = vis.transform; // Запоминаем.
                }
                else // Безопасный откат, если префаб ещё не собран.
                {
                    GameObject fallback = GameObject.CreatePrimitive(PrimitiveType.Cube); fallback.name = "CrystalShardFallback"; fallback.transform.SetParent(go.transform, false);
                    fallback.transform.localScale = new Vector3(0.28f, 0.65f, 0.28f); fallback.transform.localRotation = Quaternion.Euler(18f, 35f, 12f);
                    Collider fc = fallback.GetComponent<Collider>(); if (fc != null) UnityEngine.Object.Destroy(fc);
                    fallback.GetComponent<Renderer>().sharedMaterial = RuntimeKit.Lit("PickCrystal", new Color(0.58f, 0.38f, 0.95f), 0.1f, 0.5f, new Color(0.80f, 0.38f, 1.7f));
                    RuntimeKit.SetLayer(fallback, Layers.Prop);
                }
            }
            if (go.transform.parent == null && root != null) go.transform.SetParent(root, true); // На всякий случай.
            DisableRockParts(go.transform); // v0.77: страховка для любого варианта осколка.
            if (visRoot != null) // v0.77: ставим низ кристаллов ровно в pivot корня (на грунт при падении).
            {
                if (WorldBootstrap.TryVisualLocalBounds(go.transform, out Bounds vb0)) visRoot.localPosition = new Vector3(-vb0.center.x, -vb0.min.y, -vb0.center.z); // Центр по X/Z, низ на y=0.
            }
            EnsureNeonShardMaterials(go.transform); // v0.77: яркое неоновое Emission-свечение каждого осколка.
            // v0.77: точный BoxCollider строго под реальные габариты 3D-модели осколка (не единичный куб «на глаз»).
            BoxCollider bc = go.GetComponent<BoxCollider>(); if (bc == null) bc = go.AddComponent<BoxCollider>(); // Коробка.
            bc.isTrigger = false; bc.enabled = true; WorldBootstrap.FitBoxColliderToVisual(bc, go.transform); // v1.48: активный НЕ-триггер коллайдер по габаритам визуала.
            go.layer = Layers.Interactable; // v1.48: слой Interactable для подбора по E.
            Collider[] shardCols = go.GetComponentsInChildren<Collider>(true); for (int ci = 0; ci < shardCols.Length; ci++) { if (shardCols[ci] != null) { shardCols[ci].enabled = true; shardCols[ci].isTrigger = false; } } // Все коллайдеры осколка активны.
            // Импульс в сторону от жилы + вверх + немного по направлению удара.
            Vector3 outward = LunarMath.Tangent(worldPos - transform.position, Vector3.up); if (outward.sqrMagnitude < 0.001f) outward = UnityEngine.Random.insideUnitSphere; outward.y = 0f; outward.Normalize(); // Наружу.
            Vector3 strike = LunarMath.Tangent(hitDir, Vector3.up); if (strike.sqrMagnitude > 0.001f) strike.Normalize(); // Направление удара.
            Vector3 impulseDir = (outward * 0.85f + strike * 0.45f + Vector3.up * 0.55f + UnityEngine.Random.insideUnitSphere * 0.18f).normalized; // Итог.
            float speed = UnityEngine.Random.Range(2.6f, 3.8f); // Скорость откола.
            Rigidbody rb = go.GetComponent<Rigidbody>(); if (rb == null) rb = go.AddComponent<Rigidbody>(); // v1.48: физика (не дублируем компонент).
            rb.mass = 1.4f; rb.useGravity = true; rb.isKinematic = false; rb.detectCollisions = true; // v1.48: принудительно включаем физику и гравитацию.
            rb.linearDamping = 0.08f; rb.angularDamping = 0.35f; // Затухание.
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; rb.interpolation = RigidbodyInterpolation.Interpolate; // Без проскоков.
            rb.linearVelocity = impulseDir * speed; rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 6f; rb.WakeUp(); // Импульс, вращение, пробуждение физики.
            CrystalShardPickup shard = go.GetComponent<CrystalShardPickup>(); if (shard == null) shard = go.AddComponent<CrystalShardPickup>(); // Компонент превращения в подбираемый осколок.
            shard.Init(World, 1, shardKey, false); // Инициализация (мир, количество, стабильный сетевой ключ).
            if (Application.isPlaying && go.GetComponent<Unity.Netcode.NetworkObject>() == null) go.AddComponent<Unity.Netcode.NetworkObject>(); // v1.48: сетевой NetworkObject-маркер осколка.
            PickupItem pickup = go.GetComponent<PickupItem>(); if (pickup == null) pickup = go.AddComponent<PickupItem>(); pickup.World = World; pickup.NetKey = shardKey; // v1.48: компонент подбора по E.
            if (World != null) World.RegisterShardObject(shardKey, shard); // Реестр осколков по ключу.
            _spawnedShards.Add(shard); // В список.
            if (!fromNetwork) Sfx.PlaySpatial(SfxId.CrystalBreak, worldPos, 0.72f, UnityEngine.Random.Range(0.92f, 1.1f), 1.2f, 22f, null, 0.04f); // Звук откола (SFX-группа).
            // v1.43: сервер рассылает стартовое состояние осколка всем клиентам (единая позиция/поворот/масштаб/импульс).
            if (World != null && !fromNetwork) World.NotifyShardSpawned(shardKey, go.transform.position, go.transform.rotation, go.transform.lossyScale, rb.linearVelocity, rb.angularVelocity, 1);
        }

        void FinalizeDepleted(bool fromNetwork)
        {
            StripPickupFromRockBase(); // v0.77: каменное основание жилы никогда не становится подбираемым предметом.
            Durability = 0f; // Ноль.
            ThresholdsCrossed = Mathf.Max(ThresholdsCrossed, 4); // Все пороги.
            for (int i = 0; i < _parts.Count; i++) // Скрываем оставшиеся кристаллы.
            {
                Part p = _parts[i]; if (p.T == null || p.Detached) continue; // v1.38: отколотые ранее сегменты стали осколками на земле — их не трогаем!
                p.Detached = true; p.T.gameObject.SetActive(false); // Скрыт.
            }
            for (int i = 0; i < _lights.Length; i++) if (_lights[i] != null) { _lights[i].intensity = 0f; _lights[i].enabled = false; } // Гасим свет жилы.
            if (Sparks != null) Sparks.gameObject.SetActive(false); // v1.57: искры выработанной жилы больше не нужны.
            // v1.57: после полного выпиливания и спавна осколков убираем ВСЮ жилу — каменную подложку (RockBase/FBX-основание),
            // её коллайдеры и корень — чтобы на земле не оставалось пустого камня-препятствия. Компонент остаётся на выключенном
            // объекте, поэтому сетевой снимок (CaptureMiningNetworkState → ApplyMiningNetworkState) продолжает передавать depleted=true
            // и клиенты так же отключают корень (аналог Despawn/ClientRpc в текущей архитектуре синхронизации жил).
            if (RockBase != null) RockBase.gameObject.SetActive(false); // Каменное основание FBX-модели.
            DisableVeinColliders(); // v1.59: все коллайдеры жилы/подложки, включая корневой, выключены (повторно/idempotent).
            _visualDirty = true; // Обновить Emission/масштаб.
            if (!fromNetwork && World != null && World.UI != null) World.UI.Toast($"Жила выработана: светящиеся осколки остались на земле. Осколков: {DroppedShardCount}", 2.6f); // Сообщение.
            if (gameObject.activeSelf) gameObject.SetActive(false); // Корневой GameObject всей жилы (без подложки/коллайдера/рендереров).
        }

        void ApplyVisualImmediate()
        {
            float target = Depleted ? 0f : Mathf.Lerp(0.38f, 1f, Durability01); // Целевой масштаб.
            float em = Mathf.Lerp(0.10f, 1f, Durability01); // Целевое свечение.
            VisualScaleFactor = target; EmissionFactor = em; _visualDirty = false; // Фиксируем.
            for (int i = 0; i < _parts.Count; i++) // По частям.
            {
                Part p = _parts[i]; if (p.T == null) continue; // Нет части.
                if (p.Detached) continue; // Отколотые не трогаем.
                p.T.localPosition = p.BasePos; p.T.localScale = p.BaseScale * target; // Позиция/масштаб.
                if (p.Mat != null && p.Mat.HasProperty("_EmissionColor")) p.Mat.SetColor("_EmissionColor", p.BaseEmission * em); // Emission.
            }
        }

        void Update()
        {
            if (!_initialized) return; // Не готова.
            float dt = Time.deltaTime; if (dt <= 0f) return; // Пауза.
            float targetScale = Depleted ? 0f : Mathf.Lerp(0.38f, 1f, Durability01); // Целевой масштаб (плавное уменьшение Vector3.Lerp).
            float targetEmission = Mathf.Lerp(0.10f, 1f, Durability01); // Целевая яркость свечения.
            bool animating = Mathf.Abs(VisualScaleFactor - targetScale) > 0.0005f || Mathf.Abs(EmissionFactor - targetEmission) > 0.002f; // Идёт ли анимация.
            bool shaking = _shakeTime > 0f; // Идёт ли тряска.
            if (!animating && !shaking && !_visualDirty) return; // Спим, пока жилу не трогают (экономия кадров).
            float smooth = 1f - Mathf.Exp(-7f * dt); // Плавность.
            VisualScaleFactor = Mathf.Lerp(VisualScaleFactor, targetScale, smooth); // Масштаб.
            EmissionFactor = Mathf.Lerp(EmissionFactor, targetEmission, smooth); // Свечение.
            if (Mathf.Abs(VisualScaleFactor - targetScale) < 0.0005f) VisualScaleFactor = targetScale; // Досчёт.
            if (Mathf.Abs(EmissionFactor - targetEmission) < 0.002f) EmissionFactor = targetEmission; // Досчёт.
            float amp = 0f; // Амплитуда тряски.
            if (_shakeTime > 0f) { _shakeTime = Mathf.Max(0f, _shakeTime - dt); amp = _shakeMax * (_shakeTime / _shakeDuration); } // Затухание.
            LastShakeAmplitude = amp; // Публично.
            Vector3 jitter = new Vector3(Mathf.Sin(Time.time * 93f + _phase) * amp, Mathf.Sin(Time.time * 117f + _phase * 1.7f) * amp * 0.55f, Mathf.Cos(Time.time * 81f + _phase * 0.6f) * amp); // Микро-тряска.
            for (int i = 0; i < _parts.Count; i++) // Применяем к частям.
            {
                Part p = _parts[i]; if (p.T == null || p.Detached) continue; // Пропускаем отколотые.
                p.T.localPosition = p.BasePos + jitter; // Позиция с тряской.
                p.T.localScale = p.BaseScale * VisualScaleFactor; // Плавное уменьшение масштаба.
                if (p.Mat != null && p.Mat.HasProperty("_EmissionColor")) p.Mat.SetColor("_EmissionColor", p.BaseEmission * EmissionFactor); // Затухание Emission.
            }
            _visualDirty = animating || shaking; // Продолжать, пока не успокоится.
        }

        // Сетевой снимок состояния жилы.
        public CrystalVeinNetworkState CaptureNetworkState()
        {
            return new CrystalVeinNetworkState // Снимок.
            {
                index = VeinIndex, durability = Durability, maxDurability = MaxDurability, // Прочность.
                droppedStages = ThresholdsCrossed, droppedShards = DroppedShardCount, // Отколотые стадии/осколки.
                shakeCounter = ShakeCount, depleted = Depleted // Тряска/выработка.
            };
        }

        // Применение сетевого снимка (удалённые клиенты/кооп): прочность, стадии откола, тряска, без начисления в инвентарь.
        public void ApplyNetworkState(CrystalVeinNetworkState s)
        {
            if (!_initialized) return; // Защита.
            if (s.maxDurability > 0.01f) MaxDurability = s.maxDurability; // Максимум.
            float prevDur = Durability; bool wasDepleted = Depleted; // Было.
            Durability = Mathf.Clamp(s.durability, 0f, MaxDurability); // Новая прочность.
            if (Durability < prevDur - 0.001f || Mathf.Abs(Durability - prevDur) > 0.5f) _visualDirty = true; // Пересчитать визуал.
            int targetStage = Mathf.Clamp(s.depleted ? 4 : s.droppedStages, 0, 4); // Целевая стадия.
            int targetShards = Mathf.Max(0, s.droppedShards); // Сколько осколков уже отколото.
            if (targetStage > ThresholdsCrossed) // Новые стадии — откалываем недостающие осколки физически.
            {
                bool netClient = World != null && World.IsCoopClient && CoopNetwork.IsConnectedClient; // v1.43: клиент не спавнит осколки сам — их создаёт серверный RPC.
                int stagesLeft = targetStage - ThresholdsCrossed; // Сколько стадий пройти.
                int toDrop = Mathf.Max(0, targetShards - DroppedShardCount); // Сколько осколков не хватает.
                while (ThresholdsCrossed < targetStage) // По стадиям.
                {
                    int drop = stagesLeft > 0 ? Mathf.Max(1, toDrop / stagesLeft) : toDrop; // Распределяем осколки по стадиям.
                    toDrop -= drop; stagesLeft--; // Учитываем.
                    ThresholdsCrossed++; // Стадия.
                    if (netClient) // Только визуально скрываем отколотые сегменты; осколки придут сетевыми RPC от сервера.
                    {
                        for (int k = 0; k < drop; k++) { Part seg = TakeSegment(); if (seg != null && seg.T != null) seg.T.gameObject.SetActive(false); }
                    }
                    else // Соло/хост-фолбэк: локальный откол.
                    {
                        Vector3 hp = LastHitPoint != Vector3.zero ? LastHitPoint : AimPoint; // Точка удара.
                        CrossStage(ThresholdsCrossed, drop, hp, Vector3.down, true); // Откол (без звука/тоста — они локальные).
                    }
                }
                if (netClient) DroppedShardCount = Mathf.Max(DroppedShardCount, targetShards); else targetShards = Mathf.Max(targetShards, DroppedShardCount); // Синхронизируем счётчик.
            }
            if (s.depleted && !wasDepleted) { Durability = 0f; FinalizeDepleted(true); } // Выработана (фиксируем/скрываем остатки один раз).
            if (s.shakeCounter > ShakeCount) // Новая тряска по сети.
            {
                ShakeCount = s.shakeCounter; _shakeTime = _shakeDuration; _shakeMax = 0.055f; LastShakeAmplitude = _shakeMax; _visualDirty = true; // Запуск.
                EmitSparks(AimPoint, 10, 2.5f); // Искры у удалённой жилы.
            }
            else ShakeCount = Mathf.Max(ShakeCount, s.shakeCounter); // Счётчик.
            _visualDirty = true; // Обновить вид.
        }
    }

    /// <summary>
    /// Физический осколок кристаллической жилы (v0.23): после откола получает Rigidbody и импульс, падает со звоном
    /// на грунт и превращается в подбираемый по E предмет «Кристалл» (WorldPickup).
    /// </summary>
    public class CrystalShardPickup : MonoBehaviour
    {
        public WorldBootstrap World; // Мир.
        public int Count = 1; // Количество кристаллов при подборе.
        public string NetKey; // v1.43: стабильный сетевой ключ осколка (сервер → клиенты).
        public bool Landed { get; private set; } // Уже упал и стал подбираемым.
        public float Life { get; private set; } // Время полёта.
        Rigidbody _rb; // Физика.
        float _minFlight = 0.16f; // Минимальное время полёта до засчитывания касания.
        bool _remote; // v1.43: удалённая копия у клиента — приземление/фиксацию присылает сервер.

        public void Init(WorldBootstrap world, int count, string netKey = null, bool remote = false)
        {
            World = world; Count = Mathf.Max(1, count); NetKey = netKey ?? ""; _remote = remote; _rb = GetComponent<Rigidbody>(); Life = 0f; Landed = false; // Запоминаем.
        }

        void Update()
        {
            if (Landed || _remote) return; // Уже приземлился / удалённая копия ждёт серверного RPC приземления.
            Life += Time.deltaTime; // Время полёта.
            if (Life > 2.4f) Land(); // Страховка: через 2.4 с считаем упавшим (если физика не задела грунт).
        }

        void OnCollisionEnter(Collision collision)
        {
            if (Landed || _remote || Life < _minFlight) return; // Ещё рано/уже приземлился/удалённая копия.
            if (collision != null && collision.collider != null && collision.collider.gameObject.layer == Layers.Player) return; // Игрока игнорируем.
            Land(); // Приземлился — превращаем в подбираемый осколок.
        }

        // Превращает осколок в подбираемый предмет (клавиша E) и проигрывает звон падения (SFX-группа).
        public void Land()
        {
            if (Landed || _remote) return; // Однократно / только серверная/локальная симуляция.
            Vector3 p = transform.position; // Точка падения.
            float groundY = p.y; bool hasGround = false;
            int groundMask = (1 << Layers.Terrain) | (1 << Layers.Step) | (1 << Layers.Van) | (1 << Layers.Prop); // v1.48: твёрдые поверхности (грунт/ступени/фургон/декор), без собственного коллайдера.
            if (Physics.Raycast(p + Vector3.up * 2.5f, Vector3.down, out RaycastHit groundHit, 14f, groundMask, QueryTriggerInteraction.Ignore)) { groundY = groundHit.point.y; hasGround = true; }
            else if (World != null && World.Planet != null) { groundY = World.Planet.SurfaceHeight(p.x, p.z); hasGround = true; }
            if (hasGround && (p.y < groundY - 0.02f || p.y > groundY + 0.45f)) p = new Vector3(p.x, groundY + 0.03f, p.z);
            LandInternal(p, true); // Фиксируем и регистрируем предмет.
            if (World != null) World.NotifyShardLanded(NetKey, p, Count); // v1.43: сервер рассылает точку приземления всем клиентам.
        }

        // v1.43: фиксация осколка в серверной точке приземления (удалённая копия у клиента или локальный вызов).
        public void LandAt(Vector3 p)
        {
            if (Landed) return; // Уже приземлился.
            LandInternal(p, false); // Без повторной рассылки RPC.
        }

        void LandInternal(Vector3 p, bool allowSnap)
        {
            Landed = true; // Флаг.
            // v1.38: осколок гарантированно остаётся лежать на земле (страховочный Land через 2.4 с тоже ставит его на грунт, а не подвешивает в воздухе/под землёй).
            if (allowSnap) // Точная посадка на грунт при локальном падении.
            {
                float groundY = p.y; bool hasGround = false; int groundMask = (1 << Layers.Terrain) | (1 << Layers.Step) | (1 << Layers.Van) | (1 << Layers.Prop);
                if (Physics.Raycast(p + Vector3.up * 2.5f, Vector3.down, out RaycastHit groundHit, 14f, groundMask, QueryTriggerInteraction.Ignore)) { groundY = groundHit.point.y; hasGround = true; }
                else if (World != null && World.Planet != null) { groundY = World.Planet.SurfaceHeight(p.x, p.z); hasGround = true; }
                if (hasGround && (p.y < groundY - 0.02f || p.y > groundY + 0.45f)) p = new Vector3(p.x, groundY + 0.03f, p.z);
            }
            transform.position = p; // Фиксированная точка на грунте.
            if (_rb == null) _rb = GetComponent<Rigidbody>(); // Физика.
            if (_rb != null) { _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; _rb.isKinematic = true; _rb.detectCollisions = true; _rb.WakeUp(); } // v1.48: на земле кинематичен, но detectCollisions=true — иначе Physics.Raycast/E не видит коллайдер осколка.
            // v1.48: активный НЕ-триггер коллайдер на слое Interactable + компонент подбора PickupItem (E) + NetworkObject.
            gameObject.layer = Layers.Interactable;
            Collider[] cs = GetComponentsInChildren<Collider>(true); for (int i = 0; i < cs.Length; i++) { if (cs[i] != null) { cs[i].enabled = true; cs[i].isTrigger = false; } }
            if (Application.isPlaying && GetComponent<Unity.Netcode.NetworkObject>() == null) gameObject.AddComponent<Unity.Netcode.NetworkObject>();
            PickupItem pickup = GetComponent<PickupItem>(); if (pickup == null) pickup = gameObject.AddComponent<PickupItem>(); pickup.World = World; pickup.NetKey = NetKey;
            if (World != null) World.RegisterMiningShard(gameObject, Count, p, NetKey); // Регистрируем WorldPickup (E) с тем же сетевым ключом (привяжет Record к PickupItem).
            Sfx.PlaySpatial(SfxId.CrystalClink, p, 0.66f, UnityEngine.Random.Range(0.94f, 1.16f), 1.0f, 18f, null, 0.04f); // Звон падения кристалла.
        }
    }
}
