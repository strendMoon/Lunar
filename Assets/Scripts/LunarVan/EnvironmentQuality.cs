using System; // Action, Type.
using System.Collections.Generic; // List.
using System.Reflection; // Рефлексия для URP Volume/Profile.
using UnityEngine; // Unity API.
using UnityEngine.Rendering; // ShadowCastingMode, FogMode, IndexFormat.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Пресет качества окружения (0 Низкое, 1 Среднее, 2 Высокое, 3 Ультра).</summary>
    public struct EnvQualityProfile
    {
        public int Tier; // Индекс пресета.
        public string Name; // Название.
        public float TerrainLod1Radius; // Радиус среднего LOD рельефа (визуальный; LOD0 с коллайдером всегда 128 м).
        public float TerrainActiveRadius; // Дальность отрисовки рельефа.
        public int TerrainLod1Res; // Разрешение сетки LOD1.
        public int TerrainLod2Res; // Разрешение сетки LOD2.
        public float SmallDecorDistance; // Дистанция отрисовки мелкого декора (камни, флора, мелкие объекты).
        public float LargeDecorDistance; // Дистанция отрисовки крупного декора (шпили, монолиты, кристальные поля, вехи).
        public float DecorDensity; // Плотность инопланетной флоры (0..1).
        public float LodBias; // QualitySettings.lodBias (агрессивность перехода на простые модели).
        public int MeshDetailLevel; // 0..3 — как рано включается упрощённый LOD декора.
        public ShadowQuality ShadowQuality; // Режим теней.
        public int ShadowCascades; // Каскады теней.
        public int ShadowResolutionLevel; // 0..3 (Low..VeryHigh).
        public float ShadowDistance; // Дальность теней.
        public int PixelLightCount; // Сколько точечных источников видит рендер.
        public bool SmallDecorShadows; // Тени от мелкой флоры/камней.
        public bool SoftShadows; // Мягкие тени.
        public int PointLightsLevel; // 0 — выкл, 1 — только ключевые, 2 — все декоративные.
        public int StormParticlesMax; // Максимум частиц бури.
        public float StormParticleRate; // Базовая плотность частиц бури (частиц/с при 100% бури).
        public float StormFogDensity; // Плотность тумана бури (для Exp2).
        public int StormFogMode; // 0 — без тумана, 1 — простой Linear (Low), 2 — Exp2 (объёмный).
        public bool PostFx; // Включена ли постобработка (Bloom/Vignette) на пресете.
        public float BloomIntensity; // Интенсивность Bloom.
        public float VignetteIntensity; // Интенсивность виньетки постобработки.
        public float OcclusionInterval; // Период проверки окклюзии декора, сек.
        public float OcclusionMinDistance; // Ближе этой дистанции окклюзия не проверяется (декор всегда виден).
    }

    /// <summary>Профили качества окружения и быстрый доступ к текущему пресету из GameSettings.QualityIndex.</summary>
    public static class EnvironmentQuality
    {
        // 0 — Низкое: минимальные дистанции декора, агрессивный LOD Bias, без теней флоры, простые частицы/туман, без точечных огней декора.
        static readonly EnvQualityProfile Low = new EnvQualityProfile
        {
            Tier = 0, Name = "Низкое", TerrainLod1Radius = 200f, TerrainActiveRadius = 380f, TerrainLod1Res = 12, TerrainLod2Res = 6,
            SmallDecorDistance = 34f, LargeDecorDistance = 95f, DecorDensity = 0.30f, LodBias = 0.55f, MeshDetailLevel = 0,
            ShadowQuality = ShadowQuality.HardOnly, ShadowCascades = 1, ShadowResolutionLevel = 0, ShadowDistance = 28f, PixelLightCount = 0,
            SmallDecorShadows = false, SoftShadows = false, PointLightsLevel = 0,
            StormParticlesMax = 90, StormParticleRate = 18f, StormFogDensity = 0.006f, StormFogMode = 1, PostFx = false, BloomIntensity = 0f, VignetteIntensity = 0f,
            OcclusionInterval = 0.5f, OcclusionMinDistance = 14f
        };

        // 1 — Среднее: сбалансированные дистанции среднего плана, базовые тени ключевых объектов, умеренные частицы, ключевые огни.
        static readonly EnvQualityProfile Medium = new EnvQualityProfile
        {
            Tier = 1, Name = "Среднее", TerrainLod1Radius = 270f, TerrainActiveRadius = 520f, TerrainLod1Res = 14, TerrainLod2Res = 6,
            SmallDecorDistance = 68f, LargeDecorDistance = 170f, DecorDensity = 0.60f, LodBias = 0.80f, MeshDetailLevel = 1,
            ShadowQuality = ShadowQuality.HardOnly, ShadowCascades = 2, ShadowResolutionLevel = 1, ShadowDistance = 58f, PixelLightCount = 2,
            SmallDecorShadows = false, SoftShadows = false, PointLightsLevel = 1,
            StormParticlesMax = 280, StormParticleRate = 55f, StormFogDensity = 0.012f, StormFogMode = 2, PostFx = false, BloomIntensity = 0f, VignetteIntensity = 0f,
            OcclusionInterval = 0.35f, OcclusionMinDistance = 16f
        };

        // 2 — Высокое (по умолчанию): полная плотность флоры и камней, мягкие тени, объёмный туман, подсветка крупных кристаллов и маяков, постобработка.
        static readonly EnvQualityProfile High = new EnvQualityProfile
        {
            Tier = 2, Name = "Высокое", TerrainLod1Radius = 320f, TerrainActiveRadius = 640f, TerrainLod1Res = 16, TerrainLod2Res = 8,
            SmallDecorDistance = 130f, LargeDecorDistance = 320f, DecorDensity = 1.0f, LodBias = 1.15f, MeshDetailLevel = 2,
            ShadowQuality = ShadowQuality.All, ShadowCascades = 4, ShadowResolutionLevel = 2, ShadowDistance = 95f, PixelLightCount = 4,
            SmallDecorShadows = true, SoftShadows = true, PointLightsLevel = 2,
            StormParticlesMax = 700, StormParticleRate = 130f, StormFogDensity = 0.022f, StormFogMode = 2, PostFx = true, BloomIntensity = 0.28f, VignetteIntensity = 0.18f,
            OcclusionInterval = 0.25f, OcclusionMinDistance = 18f
        };

        // 3 — Ультра: максимальные дальности, качество теней, частиц и постобработки.
        static readonly EnvQualityProfile Ultra = new EnvQualityProfile
        {
            Tier = 3, Name = "Ультра", TerrainLod1Radius = 420f, TerrainActiveRadius = 820f, TerrainLod1Res = 20, TerrainLod2Res = 10,
            SmallDecorDistance = 220f, LargeDecorDistance = 600f, DecorDensity = 1.0f, LodBias = 1.60f, MeshDetailLevel = 3,
            ShadowQuality = ShadowQuality.All, ShadowCascades = 4, ShadowResolutionLevel = 3, ShadowDistance = 150f, PixelLightCount = 8,
            SmallDecorShadows = true, SoftShadows = true, PointLightsLevel = 2,
            StormParticlesMax = 1200, StormParticleRate = 220f, StormFogDensity = 0.030f, StormFogMode = 2, PostFx = true, BloomIntensity = 0.42f, VignetteIntensity = 0.24f,
            OcclusionInterval = 0.20f, OcclusionMinDistance = 18f
        };

        public static readonly EnvQualityProfile[] Profiles = { Low, Medium, High, Ultra }; // Все пресеты по индексу QualityIndex.
        public static int Tier => Mathf.Clamp(GameSettings.QualityIndex, 0, 3); // Текущий индекс пресета.
        public static EnvQualityProfile Current => Profiles[Tier]; // Текущий профиль.
        public static EnvQualityProfile Get(int index) => Profiles[Mathf.Clamp(index, 0, 3)]; // Профиль по индексу.
    }

    /// <summary>Маркер декоративного объекта: тип (мелкий/крупный), масштаб дистанции, плотность и детали для упрощённого LOD.</summary>
    public class DecorTag : MonoBehaviour
    {
        public int Kind = 0; // 0 — мелкий декор (камни, флора), 1 — крупный (шпили, монолиты, кристальные поля, вехи).
        public float DistanceScale = 1f; // Множитель дистанции отрисовки.
        public float DensityRank = 1f; // 0..1 — доля плотности (для флоры: видна, если rank <= DecorDensity); 1 — видна всегда.
        public string[] DetailChildNames; // Имена дочерних объектов, которые скрываются на упрощённом LOD (средний план).
    }

    /// <summary>
    /// Менеджер качества окружения: связывает настройки графики (Ультра/Высокие/Средние/Низкие) с генератором карты и декором.
    /// В реальном времени меняет: LOD рельефа (без изменения коллайдеров LOD0), дальность и детализацию декора, плотность флоры,
    /// окклюзию (line-of-sight по рельефу), тени, точечные огни кристаллов/маяков, частицы и туман бури, постобработку.
    /// ВАЖНО: настройки влияют только на визуал — Renderer'ы включаются/выключаются, коллайдеры и геймплейные объекты не трогаются.
    /// </summary>
    public class WorldQualityManager : MonoBehaviour
    {
        class DecorItem
        {
            public Transform Root; public string Name; public Renderer[] Renderers; public bool[] IsDetail; // Визуал.
            public Collider[] Colliders; // Только для диагностики/проверки целостности (никогда не отключаются).
            public int Kind; public float DistanceScale; public float DensityRank; public Vector3 Center; // Параметры.
            public int State; // 0 — полный LOD, 1 — упрощённый LOD, 2 — скрыт по дистанции/плотности, 3 — скрыт окклюзией.
            public bool Occluded; // Перекрыт ли рельефом (line-of-sight окклюзия).
        }
        class DecorLight { public Light Light; public int Importance; public int Index; }
        class GeyserSteam { public ParticleSystem System; public float BaseRate; } // Пар гейзеров (число частиц зависит от пресета).

        WorldBootstrap _world; // Мир.
        Transform _worldRoot; // Корень сгенерированного мира.
        readonly List<DecorItem> _items = new List<DecorItem>(); // Декоративные объекты под управлением качества.
        readonly List<DecorLight> _lights = new List<DecorLight>(); // Декоративные точечные источники.
        readonly List<GeyserSteam> _geysers = new List<GeyserSteam>(); // Паровые системы гейзеров (чисто визуал).
        EnvQualityProfile _profile; // Текущий профиль.
        int _lastTier = -1; // Последний применённый пресет.
        float _occlusionTimer; // Таймер проверки окклюзии.
        Vector3 _lastFocus; // Фокус прошлой проверки.
        bool _initialized; // Инициализирован ли менеджер.
        bool _colliderStatPending; // Нужно ли пересчитать число декоративных объектов с постоянными коллайдерами (после кадра регистрации).
        int _colliderStatFrame; // Кадр, после которого временные коллайдеры примитивов уже уничтожены.

        // --- Частицы и туман бури ---
        ParticleSystem _storm; // Система частиц пыли/снега бури вокруг игрока.
        ParticleSystemRenderer _stormRenderer; // Рендерер частиц.
        Texture2D _particleTex; // Процедурная текстура частицы.
        Material _particleMat; // Материал частиц.
        float _stormRateNow; // Текущая плотность эмиссии (для тестов).

        // --- Постобработка (URP Volume через рефлексию, без жёсткой зависимости от asmdef URP) ---
        GameObject _postGo; // Объект глобального Volume.
        object _postProfile, _postBloom, _postVignette; // Profile/Bloom/Vignette.
        bool _postTried, _postAvailable; // Пробовали ли создать и доступна ли постобработка.

        // --- Публичная статистика (HUD/тесты/отладка) ---
        public int CurrentTier => _lastTier; // Текущий применённый пресет.
        public EnvQualityProfile CurrentProfile => _profile; // Профиль.
        public int DecorTotal => _items.Count; // Всего декоративных объектов.
        public int DecorVisible { get; private set; } // Видны в полном LOD.
        public int DecorSimplified { get; private set; } // Видны в упрощённом LOD (скрыты мелкие детали).
        public int DecorCulled { get; private set; } // Скрыты по дистанции/плотности.
        public int DecorOccluded { get; private set; } // Скрыты окклюзией (за рельефом/поворотом).
        public int DecorWithColliders { get; private set; } // Сколько декоративных объектов имеют постоянные коллайдеры (их не отключаем).
        public int ReplacedMeshColliders { get; private set; } // Сколько тяжёлых MeshCollider заменено примитивными за последнюю сборку мира.
        public int FloraTotal { get; private set; } // Всего кустов инопланетной флоры.
        public int FloraVisible { get; private set; } // Видимых кустов флоры.
        public int TotalLights => _lights.Count; // Всего декоративных огней.
        public int GeyserCount => _geysers.Count; // Всего дымящихся гейзеров (паровые системы).
        public int ActiveLights { get; private set; } // Включённых огней на текущем пресете.
        public float StormRateNow => _stormRateNow; // Текущая эмиссия частиц бури.
        public int StormMaxParticles => _storm != null ? _storm.main.maxParticles : 0; // Максимум частиц бури.
        public bool FogActive => RenderSettings.fog; // Включён ли туман бури.
        public FogMode FogModeNow => RenderSettings.fogMode; // Режим тумана.
        public float FogDensityNow => RenderSettings.fog ? RenderSettings.fogDensity : 0f; // Плотность тумана (Exp2).
        public bool PostFxAvailable => _postAvailable; // Доступна ли постобработка (URP Volume).
        public bool PostFxActive => _postGo != null && _postGo.activeSelf; // Включена ли постобработка на текущем пресете.

        // Инициализация (вызывается один раз из WorldBootstrap.Start после создания мира и UI).
        public void Initialize(WorldBootstrap world)
        {
            _world = world; _profile = EnvironmentQuality.Current; _lastTier = EnvironmentQuality.Tier; // Запоминаем мир и профиль.
            GameSettings.OnQualityChanged += OnQualityChanged; // Реальное время: переключение качества в меню настроек.
            EnsureStormFx(); // Частицы бури.
            EnsurePostFx(); // Глобальный Volume постобработки (если URP доступен).
            OnWorldRebuilt(world.GeneratedRoot); // Регистрируем декор текущего мира и применяем пресет.
            _initialized = true; // Готово.
        }

        // При перелёте на новую планету: мир пересоздан — заново собираем декор и применяем текущий пресет.
        public void OnWorldRebuilt(Transform worldRoot)
        {
            _worldRoot = worldRoot; // Новый корень.
            _items.Clear(); _lights.Clear(); _geysers.Clear(); DecorWithColliders = 0; ReplacedMeshColliders = 0; FloraTotal = 0; _colliderStatPending = true; _colliderStatFrame = Time.frameCount + 1; // Чистим списки и счётчики.
            if (_worldRoot != null) // Регистрируем весь декоративный декор и огни.
            {
                foreach (Transform child in _worldRoot) RegisterFromRoot(child); // По объектам мира.
                foreach (Transform tr in _worldRoot.GetComponentsInChildren<Transform>(true)) // Ищем декоративные огни.
                {
                    if (tr.name != "CrystalLight" && tr.name != "CrystalLightMinor" && tr.name != "BeaconLight" && tr.name != "CheckpointLight") continue; // Только наши огни.
                    Light l = tr.GetComponent<Light>(); if (l == null) continue; // Компонент света.
                    DecorLight dl = new DecorLight { Light = l, Index = _lights.Count, Importance = tr.name == "CrystalLightMinor" ? 1 : 0 }; // Второстепенные кристаллы — importance 1, ключевые и маяки — 0.
                    _lights.Add(dl); // В список.
                }
                foreach (ParticleSystem ps in _worldRoot.GetComponentsInChildren<ParticleSystem>(true)) // Ищем паровые системы гейзеров.
                {
                    if (ps == null || ps.gameObject.name != "GeyserSteam") continue; // Только наши гейзеры.
                    float baseRate = ps.emission.rateOverTime.constant; // Базовая плотность пара.
                    _geysers.Add(new GeyserSteam { System = ps, BaseRate = baseRate > 0.1f ? baseRate : 7f }); // В список.
                }
            }
            ApplyPreset(true); // Применяем текущий пресет качества (в т.ч. свет, туман, частицы, LOD).
        }

        // Регистрирует объект мира, если на нём есть DecorTag (игровые объекты без тега не трогаем).
        void RegisterFromRoot(Transform t)
        {
            if (t == null) return; // Нет объекта.
            DecorTag tag = t.GetComponent<DecorTag>(); // Тег декора.
            if (tag != null) RegisterDecor(t, tag); // Регистрируем.
        }

        // Регистрирует декоративный объект: кэширует рендереры и коллайдеры, заменяет тяжёлые MeshCollider на примитивные, помечает Static.
        void RegisterDecor(Transform root, DecorTag tag)
        {
            Renderer[] rends = root.GetComponentsInChildren<Renderer>(true); // Все рендереры (включая выключенные).
            if (rends.Length == 0) return; // Нечего отрисовывать.
            ReplacedMeshColliders += RuntimeKit.ReplaceMeshCollidersWithPrimitives(root.gameObject); // Тяжёлые MeshCollider → Box/Sphere/Capsule (коллайдеры сохраняются).
            Collider[] cols = root.GetComponentsInChildren<Collider>(true); // Коллайдеры (не отключаем никогда).
            DecorItem item = new DecorItem { Root = root, Name = root.name, Renderers = rends, IsDetail = new bool[rends.Length], Colliders = cols, Kind = tag.Kind, DistanceScale = Mathf.Max(0.1f, tag.DistanceScale), DensityRank = Mathf.Clamp01(tag.DensityRank) }; // Запись.
            // Отмечаем детальные рендереры (скрываются на упрощённом LOD среднего плана).
            if (tag.DetailChildNames != null && tag.DetailChildNames.Length > 0) // Если заданы имена деталей.
            {
                for (int r = 0; r < rends.Length; r++) // По рендерерам.
                {
                    Transform rt = rends[r].transform; // Текущий трансформ.
                    while (rt != null && rt != root) // Поднимаемся до корня.
                    {
                        bool match = false; for (int k = 0; k < tag.DetailChildNames.Length; k++) if (rt.name == tag.DetailChildNames[k]) { match = true; break; } // Совпадение имени.
                        if (match) { item.IsDetail[r] = true; break; } // Деталь.
                        rt = rt.parent; // Выше.
                    }
                }
            }
            // Центр объекта для окклюзии/дистанции: середина габаритов рендереров.
            Bounds b = rends[0].bounds; for (int r = 1; r < rends.Length; r++) b.Encapsulate(rends[r].bounds); // Общий AABB.
            item.Center = b.center; // Центр.
            item.State = -1; // Ещё не применяли.
            _items.Add(item); // В список.
            if (root.name.StartsWith("Flora_")) FloraTotal++; // Флора.
            // Помечаем статичное окружение как Static (для статической батчировки/куллинга; объекты не движутся).
            RuntimeKit.MarkStaticTree(root.gameObject); // isStatic = true.
            if (tag.Kind == 0) foreach (Renderer r in rends) r.shadowCastingMode = ShadowCastingMode.Off; // Тени мелкого декора включаются только на High/Ultra в ApplyPreset.
        }

        // Реакция на смену качества в меню настроек (реальное время).
        void OnQualityChanged(int index) { if (_initialized) ApplyPreset(false); }

        // Применяет текущий профиль качества: рельеф, тени, свет, частицы, туман, постобработку и пересчёт декора.
        void ApplyPreset(bool force)
        {
            _profile = EnvironmentQuality.Current; // Актуальный профиль.
            if (!force && _lastTier == _profile.Tier) return; // Уже применён.
            _lastTier = _profile.Tier; // Запоминаем.
            if (_world != null && _world.Planet != null) _world.Planet.SetQuality(_profile); // LOD/дальность рельефа (коллайдеры LOD0 не меняются).
            // Декоративные точечные огни: Low — все выкл (только emission), Medium — ключевые, High/Ultra — все.
            ActiveLights = 0; // Счётчик.
            for (int i = 0; i < _lights.Count; i++) // По огням.
            {
                DecorLight dl = _lights[i]; if (dl.Light == null) continue; // Нет света.
                bool on = _profile.PointLightsLevel >= 2 || (_profile.PointLightsLevel == 1 && dl.Importance == 0); // Правило включения: 0 — выкл, 1 — ключевые, 2 — все.
                dl.Light.enabled = on; if (on) ActiveLights++; // Включаем/выключаем только Light.enabled (emission остаётся всегда).
            }
            // Тени мелкого декора: только High/Ultra (на Low/Medium мелкая флора/камни не отбрасывают тени).
            for (int i = 0; i < _items.Count; i++) // По декору.
            {
                DecorItem it = _items[i]; if (it.Kind != 0) continue; // Только мелкий декор/флора.
                ShadowCastingMode sm = _profile.SmallDecorShadows ? ShadowCastingMode.On : ShadowCastingMode.Off; // Режим теней.
                for (int r = 0; r < it.Renderers.Length; r++) if (it.Renderers[r] != null) it.Renderers[r].shadowCastingMode = sm; // Применяем.
            }
            // Частицы бури: максимум частиц и шум.
            if (_storm != null) // Система создана.
            {
                ParticleSystem.MainModule main = _storm.main; main.maxParticles = _profile.StormParticlesMax; // Максимум частиц.
                ParticleSystem.NoiseModule noise = _storm.noise; noise.enabled = _profile.Tier >= 2; // Клочковатость только на High/Ultra.
                if (noise.enabled) { noise.strength = 0.55f; noise.frequency = 0.35f; noise.scrollSpeed = 0.4f; } // Параметры шума.
            }
            // Постобработка: Bloom/Vignette только на High/Ultra (если URP Volume доступен).
            if (_postGo != null) // Volume создан.
            {
                bool on = _profile.PostFx; if (_postGo.activeSelf != on) _postGo.SetActive(on); // Вкл/выкл.
                if (on) { SetVolumeParam(_postBloom, "intensity", _profile.BloomIntensity); SetVolumeParam(_postVignette, "intensity", _profile.VignetteIntensity); } // Яркость эффектов.
            }
            // Пар гейзеров: на Low — разрежённый, на Medium — умеренный, на High/Ultra — плотный (частицы только визуал).
            float geyserMul = _profile.Tier <= 0 ? 0.35f : (_profile.Tier == 1 ? 0.65f : (_profile.Tier == 2 ? 1.0f : 1.3f)); // Множитель плотности пара.
            for (int i = 0; i < _geysers.Count; i++) // По гейзерам.
            {
                GeyserSteam g = _geysers[i]; if (g.System == null) continue; // Нет системы.
                ParticleSystem.EmissionModule em = g.System.emission; em.rateOverTime = g.BaseRate * geyserMul; // Плотность пара по пресету.
                ParticleSystem.MainModule main = g.System.main; main.maxParticles = _profile.Tier <= 0 ? 8 : (_profile.Tier == 1 ? 14 : 22); // Максимум частиц.
            }
            UpdateStormFx(Time.unscaledDeltaTime); // Сразу обновляем эмиссию/туман.
            EvaluateDecor(true); // Пересчитываем видимость декора.
        }

        // Главный цикл: контроль смены качества (страховка), обновление окклюзии/дистанций декора и погодных эффектов.
        void Update()
        {
            if (!_initialized) return; // Не готово.
            if (_colliderStatPending && Time.frameCount > _colliderStatFrame) // После кадра регистрации (временные коллайдеры примитивов уже уничтожены) считаем постоянные коллайдеры декора.
            {
                _colliderStatPending = false; int withCols = 0; // Счётчик.
                for (int i = 0; i < _items.Count; i++) { DecorItem it = _items[i]; if (it.Root != null && it.Root.GetComponentsInChildren<Collider>(true).Length > 0) withCols++; } // Есть ли постоянные коллайдеры.
                DecorWithColliders = withCols; // Сохраняем.
            }
            if (EnvironmentQuality.Tier != _lastTier) ApplyPreset(false); // Качество изменили напрямую — применяем.
            float dt = Time.unscaledDeltaTime; // Реальное время (работает и при паузе).
            _occlusionTimer += dt; // Таймер проверки.
            Vector3 focus = FocusPoint(); // Точка обзора (глаза игрока).
            if (_occlusionTimer >= _profile.OcclusionInterval || (focus - _lastFocus).sqrMagnitude > 16f) // Пора пересчитать.
            {
                _occlusionTimer = 0f; _lastFocus = focus; EvaluateDecor(false); // Обновляем видимость декора (рендереры).
            }
            UpdateStormFx(dt); // Частицы и туман бури.
        }

        // Точка обзора: глаза игрока (или фургон/мир).
        Vector3 FocusPoint()
        {
            if (_world != null && _world.Player != null) return _world.Player.transform.position + Vector3.up * 1.6f; // Глаза игрока.
            if (_world != null && _world.Van != null) return _world.Van.transform.position + Vector3.up * 2f; // Фургон.
            return transform.position; // Запасной вариант.
        }

        // Пересчитывает состояние каждого декоративного объекта: полный LOD → упрощённый → скрыт (дистанция/плотность/окклюзия).
        // ВАЖНО: меняются только Renderer.enabled; коллайдеры и геймплейные объекты не затрагиваются.
        void EvaluateDecor(bool force)
        {
            Vector3 focus = FocusPoint(); // Точка обзора.
            int visible = 0, simplified = 0, culled = 0, occluded = 0, floraVisible = 0; // Счётчики.
            for (int i = 0; i < _items.Count; i++) // По декору.
            {
                DecorItem it = _items[i]; if (it.Root == null) continue; // Объект уничтожен.
                float dist = Vector3.Distance(focus, it.Center); // Дистанция до центра.
                float far = (it.Kind == 0 ? _profile.SmallDecorDistance : _profile.LargeDecorDistance) * it.DistanceScale; // Дальность отрисовки по типу.
                float mid = far * (0.42f + 0.13f * _profile.MeshDetailLevel); // Граница упрощённого LOD (агрессивнее на Low).
                int state; // Желаемое состояние.
                bool densityHidden = it.DensityRank < 0.999f && it.DensityRank > _profile.DecorDensity; // Плотность флоры (rank 0..1); объекты с rank=1 (камни, вехи, кристаллы) от плотности не зависят.
                if (force) it.Occluded = false; // При смене качества/регистрации окклюзию считаем заново.
                if (densityHidden || dist > far) state = 2; // Скрыт по плотности или дистанции.
                else if (dist <= _profile.OcclusionMinDistance || dist >= 130f) state = dist > mid ? 1 : 0; // Близко — без проверки окклюзии; далеко за пределами коллайдеров рельефа — тоже.
                else // Проверяем окклюзию рельефом (скалы, гребни, каньоны).
                {
                    if (_worldRoot != null && _worldRoot.gameObject.activeInHierarchy) // Мир активен.
                    {
                        RaycastHit hit; Vector3 dir = it.Center - focus; float d = dir.magnitude; // Луч к центру объекта.
                        if (d > 0.5f && Physics.Linecast(focus, it.Center, out hit, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore) && hit.distance < d - 3f) it.Occluded = true; // Рельеф перекрывает объект.
                        else it.Occluded = false; // Виден.
                    }
                    if (it.Occluded) state = 3; else state = dist > mid ? 1 : 0; // Окклюзия или LOD по дистанции.
                }
                if (state != it.State || force) ApplyDecorState(it, state); // Применяем (только рендереры).
                if (state == 0) visible++; else if (state == 1) simplified++; else { culled++; if (state == 3) occluded++; } // Счётчики.
                if (it.Name.StartsWith("Flora_") && state < 2) floraVisible++; // Видимая флора.
            }
            DecorVisible = visible; DecorSimplified = simplified; DecorCulled = culled; DecorOccluded = occluded; FloraVisible = floraVisible; // Статистика.
        }

        // Применяет состояние LOD к объекту: полный (все рендереры), упрощённый (без мелких деталей), скрытый. Коллайдеры не трогаем.
        void ApplyDecorState(DecorItem it, int state)
        {
            it.State = state; // Запоминаем.
            for (int r = 0; r < it.Renderers.Length; r++) // По рендерерам.
            {
                Renderer rd = it.Renderers[r]; if (rd == null) continue; // Пропускаем уничтоженные.
                bool on = state == 0 || (state == 1 && !it.IsDetail[r]); // В упрощённом LOD детали скрыты; в скрытом — всё выключено.
                if (rd.enabled != on) rd.enabled = on; // Только визуал.
            }
        }

        // Создаёт систему частиц бури вокруг игрока (пыль/снег), если ещё не создана.
        void EnsureStormFx()
        {
            if (_storm != null) return; // Уже есть.
            GameObject go = new GameObject("StormDust"); // Объект частиц.
            go.transform.SetParent(transform, false); // Дочерний мира (переживает перелёты).
            _storm = go.AddComponent<ParticleSystem>(); // Система частиц.
            ParticleSystem.MainModule main = _storm.main; // Основные параметры.
            main.loop = true; main.playOnAwake = true; main.startLifetime = new ParticleSystem.MinMaxCurve(2.0f, 3.6f); // Время жизни.
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 9f); main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.30f); // Скорость и размер.
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.95f, 0.68f, 0.45f, 0.32f), new Color(0.72f, 0.55f, 0.88f, 0.26f)); // Пыльно-сиреневые частицы.
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 700; main.gravityModifier = 0.02f; // Мировой космос.
            ParticleSystem.EmissionModule em = _storm.emission; em.enabled = true; em.rateOverTime = 0f; // Эмиссия управляется штормом.
            ParticleSystem.ShapeModule shape = _storm.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(46f, 16f, 46f); // Коробка вокруг игрока.
            ParticleSystem.VelocityOverLifetimeModule vel = _storm.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(5f, 11f); vel.y = new ParticleSystem.MinMaxCurve(-0.6f, 0.8f); vel.z = new ParticleSystem.MinMaxCurve(-2.5f, 2.5f); // Ветер.
            ParticleSystem.NoiseModule noise = _storm.noise; noise.enabled = false; noise.strength = 0.55f; noise.frequency = 0.35f; noise.scrollSpeed = 0.4f; // Шум для High/Ultra.
            // Процедурная круглая мягкая текстура частицы и прозрачный Unlit-материал.
            const int n = 32; _particleTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "StormParticle", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }; // Текстура.
            Color[] px = new Color[n * n]; for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f; float a = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)); px[y * n + x] = new Color(1f, 1f, 1f, a * a); } _particleTex.SetPixels(px); _particleTex.Apply(); // Заполняем.
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit"); if (sh == null) sh = Shader.Find("Sprites/Default"); // Шейдер частиц.
            _particleMat = new Material(sh) { name = "StormParticleMat" }; // Материал.
            if (_particleMat.HasProperty("_BaseMap")) _particleMat.SetTexture("_BaseMap", _particleTex); // URP текстура.
            if (_particleMat.HasProperty("_MainTex")) _particleMat.SetTexture("_MainTex", _particleTex); // Запасное свойство.
            if (_particleMat.HasProperty("_BaseColor")) _particleMat.SetColor("_BaseColor", Color.white); // Белый множитель.
            if (_particleMat.HasProperty("_Surface")) _particleMat.SetFloat("_Surface", 1f); // Прозрачный.
            if (_particleMat.HasProperty("_Blend")) _particleMat.SetFloat("_Blend", 0f); // Alpha-смешивание.
            if (_particleMat.HasProperty("_ZWrite")) _particleMat.SetFloat("_ZWrite", 0f); // Без записи глубины.
            _stormRenderer = go.GetComponent<ParticleSystemRenderer>(); // Рендерер частиц.
            _stormRenderer.sharedMaterial = _particleMat; _stormRenderer.renderMode = ParticleSystemRenderMode.Billboard; _stormRenderer.shadowCastingMode = ShadowCastingMode.Off; _stormRenderer.receiveShadows = false; _stormRenderer.enabled = false; // Без теней.
        }

        // Обновляет частицы и туман бури по текущей интенсивности и профилю качества (каждый кадр).
        void UpdateStormFx(float dt)
        {
            if (_storm == null || _world == null) return; // Не готово.
            float intensity = Mathf.Clamp01(_world.StormIntensity); // 0..1.
            // Частицы: плотность = базовая × интенсивность; на Low — упрощённо (меньше частиц, без шума).
            _stormRateNow = intensity * _profile.StormParticleRate; // Частиц/с.
            ParticleSystem.EmissionModule em = _storm.emission; em.rateOverTime = _stormRateNow; // Эмиссия.
            bool particlesOn = _stormRateNow > 0.5f; // Есть ли смысл рисовать.
            if (_stormRenderer != null && _stormRenderer.enabled != particlesOn) _stormRenderer.enabled = particlesOn; // Вкл/выкл рендерер.
            Vector3 focus = FocusPoint(); // Центр вокруг игрока.
            _storm.transform.position = new Vector3(focus.x, focus.y - 3f, focus.z); // Коробка эмиссии вокруг игрока.
            // Туман: только во время бури (в вакууме в спокойное время тумана нет).
            bool fogOn = intensity > 0.02f && _profile.StormFogMode > 0; // Включён ли туман.
            if (fogOn) // Настраиваем.
            {
                RenderSettings.fog = true; // Включаем.
                RenderSettings.fogColor = Color.Lerp(new Color(0.22f, 0.16f, 0.15f, 1f), new Color(0.34f, 0.22f, 0.18f, 1f), intensity); // Пыльная дымка.
                if (_profile.StormFogMode == 1) // Low: простой линейный туман (дешёвый).
                {
                    RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogStartDistance = 22f; RenderSettings.fogEndDistance = Mathf.Lerp(130f, 70f, intensity); RenderSettings.fogDensity = 0f; // Линейный.
                }
                else // Medium/High/Ultra: экспоненциальный туман (объёмная дымка).
                {
                    RenderSettings.fogMode = FogMode.ExponentialSquared; RenderSettings.fogDensity = _profile.StormFogDensity * intensity; // Плотность.
                }
            }
            else if (RenderSettings.fog) RenderSettings.fog = false; // Вне бури тумана нет.
        }

        // Пытается создать глобальный URP Volume с Bloom + Vignette через рефлексию (постобработка для High/Ultra).
        void EnsurePostFx()
        {
            if (_postTried) return; _postTried = true; // Однократно.
            try // Всё в try/catch: если URP-типы недоступны, просто работаем без постобработки.
            {
                Type volumeType = FindRuntimeType("UnityEngine.Rendering.Volume"); // Volume.
                Type profileType = FindRuntimeType("UnityEngine.Rendering.VolumeProfile"); // VolumeProfile.
                Type bloomType = FindRuntimeType("UnityEngine.Rendering.Universal.Bloom"); // Bloom.
                Type vignetteType = FindRuntimeType("UnityEngine.Rendering.Universal.Vignette"); // Vignette.
                if (volumeType == null || profileType == null || bloomType == null || vignetteType == null) return; // URP-типы не найдены.
                ScriptableObject profile = ScriptableObject.CreateInstance(profileType); // Профиль.
                _postProfile = profile; // Запоминаем.
                MethodInfo add = null; foreach (MethodInfo m in profileType.GetMethods(BindingFlags.Public | BindingFlags.Instance)) { if (m.Name == "Add" && m.IsGenericMethodDefinition) { add = m; break; } } // VolumeProfile.Add<T>(bool overrides = false).
                if (add == null) return; // Нет метода добавления.
                int pc = add.GetParameters().Length; // Число параметров (bool overrides).
                object[] addArgs = new object[pc]; for (int i = 0; i < pc; i++) addArgs[i] = true; // overrides = true для всех параметров.
                _postBloom = add.MakeGenericMethod(bloomType).Invoke(profile, addArgs); // Bloom создаётся профилем и возвращается.
                _postVignette = add.MakeGenericMethod(vignetteType).Invoke(profile, addArgs); // Vignette.
                SetVolumeParam(_postBloom, "threshold", 0.95f); SetVolumeParam(_postBloom, "scatter", 0.55f); SetVolumeParam(_postBloom, "intensity", 0.30f); // Параметры Bloom.
                SetVolumeParam(_postVignette, "smoothness", 0.35f); SetVolumeParam(_postVignette, "intensity", 0.20f); // Параметры Vignette.
                _postGo = new GameObject("QualityPostFx"); // Глобальный Volume.
                _postGo.transform.SetParent(transform, false); // Дочерний мира.
                Component vol = _postGo.AddComponent(volumeType); // Компонент Volume.
                volumeType.GetProperty("isGlobal")?.SetValue(vol, true); // Глобальный.
                volumeType.GetProperty("priority")?.SetValue(vol, 50f); // Приоритет выше сценовых.
                volumeType.GetProperty("sharedProfile")?.SetValue(vol, profile); // Наш профиль.
                _postGo.SetActive(false); // Включается на High/Ultra.
                _postAvailable = true; // Успех.
            }
            catch (Exception e) { Debug.LogWarning("[LunarVan] Постобработка URP недоступна: " + e.Message); _postGo = null; _postAvailable = false; } // Без постобработки.
        }

        // Ищет тип в загруженных сборках по полному имени.
        static Type FindRuntimeType(string fullName)
        {
            Type t = Type.GetType(fullName); if (t != null) return t; // Прямой поиск.
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) { t = a.GetType(fullName); if (t != null) return t; } // По сборкам.
            return null; // Не найден.
        }

        // Устанавливает значение VolumeParameter<float> (поле компонента постобработки).
        static void SetVolumeParam(object component, string fieldName, float value)
        {
            if (component == null) return; // Нет компонента.
            FieldInfo f = component.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance); if (f == null) return; // Поля нет.
            object param = f.GetValue(component); if (param == null) return; // Нет параметра.
            PropertyInfo v = param.GetType().GetProperty("value"); if (v != null && v.CanWrite) v.SetValue(param, value); // Пишем значение.
        }

        // Отписка при уничтожении.
        void OnDestroy()
        {
            GameSettings.OnQualityChanged -= OnQualityChanged; // Снимаем подписку.
        }
    }
}
