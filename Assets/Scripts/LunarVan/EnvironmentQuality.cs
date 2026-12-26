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
        public int MaxLODLevel; // QualitySettings.maximumLODLevel (Low = 1: принудительно упрощённый LOD у LODGroup).
        public int MeshDetailLevel; // 0..3 — как рано включается упрощённый LOD декора.
        public float DetailObjectDistance; // Terrain.detailObjectDistance — дальность деталей/мелкой травы Terrain (Low 25 … Ultra 180 м).
        public float DetailObjectDensity; // Terrain.detailObjectDensity — плотность деталей Terrain.
        public float TreeDistance; // Terrain.treeDistance / QualitySettings.terrainTreeDistance — дальность деревьев.
        public float TreeBillboardDistance; // Terrain.treeBillboardDistance — переход деревьев в билборд.
        public float HazeStrength; // Сила объёмной дымки у горизонта (HorizonHaze): Low 0.35 → Ultra 1.15.
        public bool VolumetricFog; // Объёмная дымка/многослойный атмосферный туман (High/Ultra).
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
        public float StormFogDensity; // Плотность тумана бури на пике (Exp2, видимость ~3 м) — ОДИНАКОВА на всех пресетах.
        public int StormFogMode; // 2 — Exp2 на всех пресетах (видимость 3 м не зависит от качества).
        public float StormCloudRate; // Плотность слоя густых пылевых валов/облаков (частиц/с при 100% бури).
        public int StormCloudMax; // Максимум частиц слоя облаков.
        public float StormStreakRate; // Плотность слоя быстрых струй/позёмки, проносящихся мимо окон.
        public int StormStreakMax; // Максимум частиц слоя струй.
        public float StormHeadlightRate; // Плотность слоя взвеси в лучах фар.
        public int StormHeadlightMax; // Максимум частиц взвеси в лучах фар.
        public float StormSparkRate; // Плотность искр статики на корпусе (0 на Низком).
        public int StormSparkMax; // Максимум искр статики.
        public bool StormLightning; // Динамические вспышки молний в облаках (только Высокое/Ультра).
        public bool PostFx; // Включена ли постобработка (Bloom/Vignette/Grain) на пресете.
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
            SmallDecorDistance = 34f, LargeDecorDistance = 95f, DecorDensity = 0.30f, LodBias = 0.55f, MaxLODLevel = 1, MeshDetailLevel = 0,
            DetailObjectDistance = 25f, DetailObjectDensity = 0.35f, TreeDistance = 75f, TreeBillboardDistance = 30f, HazeStrength = 0.35f, VolumetricFog = false,
            ShadowQuality = ShadowQuality.HardOnly, ShadowCascades = 4, ShadowResolutionLevel = 0, ShadowDistance = 150f, PixelLightCount = 0,
            SmallDecorShadows = false, SoftShadows = false, PointLightsLevel = 0,
            StormParticlesMax = 90, StormParticleRate = 18f, StormFogDensity = 0.58f, StormFogMode = 2,
            StormCloudRate = 5f, StormCloudMax = 24, StormStreakRate = 16f, StormStreakMax = 36, StormHeadlightRate = 12f, StormHeadlightMax = 20,
            StormSparkRate = 0f, StormSparkMax = 0, StormLightning = false,
            PostFx = false, BloomIntensity = 0f, VignetteIntensity = 0f,
            OcclusionInterval = 0.5f, OcclusionMinDistance = 14f
        };

        // 1 — Среднее: сбалансированные дистанции среднего плана, базовые тени ключевых объектов, умеренные частицы, ключевые огни.
        static readonly EnvQualityProfile Medium = new EnvQualityProfile
        {
            Tier = 1, Name = "Среднее", TerrainLod1Radius = 270f, TerrainActiveRadius = 520f, TerrainLod1Res = 14, TerrainLod2Res = 6,
            SmallDecorDistance = 68f, LargeDecorDistance = 170f, DecorDensity = 0.60f, LodBias = 0.80f, MaxLODLevel = 0, MeshDetailLevel = 1,
            DetailObjectDistance = 55f, DetailObjectDensity = 0.60f, TreeDistance = 140f, TreeBillboardDistance = 55f, HazeStrength = 0.62f, VolumetricFog = false,
            ShadowQuality = ShadowQuality.HardOnly, ShadowCascades = 4, ShadowResolutionLevel = 1, ShadowDistance = 185f, PixelLightCount = 2,
            SmallDecorShadows = false, SoftShadows = false, PointLightsLevel = 1,
            StormParticlesMax = 280, StormParticleRate = 55f, StormFogDensity = 0.58f, StormFogMode = 2,
            StormCloudRate = 11f, StormCloudMax = 70, StormStreakRate = 42f, StormStreakMax = 100, StormHeadlightRate = 28f, StormHeadlightMax = 55,
            StormSparkRate = 5f, StormSparkMax = 36, StormLightning = false,
            PostFx = false, BloomIntensity = 0f, VignetteIntensity = 0f,
            OcclusionInterval = 0.35f, OcclusionMinDistance = 16f
        };

        // 2 — Высокое (по умолчанию): полная плотность флоры и камней, мягкие тени, объёмный туман, подсветка крупных кристаллов и маяков, постобработка.
        static readonly EnvQualityProfile High = new EnvQualityProfile
        {
            Tier = 2, Name = "Высокое", TerrainLod1Radius = 320f, TerrainActiveRadius = 640f, TerrainLod1Res = 16, TerrainLod2Res = 8,
            SmallDecorDistance = 130f, LargeDecorDistance = 320f, DecorDensity = 1.0f, LodBias = 1.15f, MaxLODLevel = 0, MeshDetailLevel = 2,
            DetailObjectDistance = 110f, DetailObjectDensity = 1.0f, TreeDistance = 280f, TreeBillboardDistance = 100f, HazeStrength = 1.0f, VolumetricFog = true,
            ShadowQuality = ShadowQuality.All, ShadowCascades = 4, ShadowResolutionLevel = 2, ShadowDistance = 220f, PixelLightCount = 4,
            SmallDecorShadows = true, SoftShadows = true, PointLightsLevel = 2,
            StormParticlesMax = 700, StormParticleRate = 130f, StormFogDensity = 0.58f, StormFogMode = 2,
            StormCloudRate = 22f, StormCloudMax = 160, StormStreakRate = 95f, StormStreakMax = 220, StormHeadlightRate = 55f, StormHeadlightMax = 120,
            StormSparkRate = 16f, StormSparkMax = 85, StormLightning = true,
            PostFx = true, BloomIntensity = 0.38f, VignetteIntensity = 0.18f,
            OcclusionInterval = 0.25f, OcclusionMinDistance = 18f
        };

        // 3 — Ультра: максимальные дальности, качество теней, частиц и постобработки.
        static readonly EnvQualityProfile Ultra = new EnvQualityProfile
        {
            Tier = 3, Name = "Ультра", TerrainLod1Radius = 420f, TerrainActiveRadius = 820f, TerrainLod1Res = 20, TerrainLod2Res = 10,
            SmallDecorDistance = 220f, LargeDecorDistance = 600f, DecorDensity = 1.0f, LodBias = 1.60f, MaxLODLevel = 0, MeshDetailLevel = 3,
            DetailObjectDistance = 180f, DetailObjectDensity = 1.0f, TreeDistance = 460f, TreeBillboardDistance = 160f, HazeStrength = 1.15f, VolumetricFog = true,
            ShadowQuality = ShadowQuality.All, ShadowCascades = 4, ShadowResolutionLevel = 3, ShadowDistance = 260f, PixelLightCount = 8,
            SmallDecorShadows = true, SoftShadows = true, PointLightsLevel = 2,
            StormParticlesMax = 1200, StormParticleRate = 220f, StormFogDensity = 0.58f, StormFogMode = 2,
            StormCloudRate = 30f, StormCloudMax = 230, StormStreakRate = 130f, StormStreakMax = 310, StormHeadlightRate = 75f, StormHeadlightMax = 170,
            StormSparkRate = 24f, StormSparkMax = 120, StormLightning = true,
            PostFx = true, BloomIntensity = 0.55f, VignetteIntensity = 0.24f,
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

        // --- Многослойные частицы, туман и молнии бури ---
        HorizonHaze _horizonHaze; // Объёмная дымка горизонта (сила зависит от пресета: Low 0.35 → Ultra 1.15).
        ParticleSystem _storm; // Слой 1: мелкая летящая взвесь пыли вокруг игрока/камеры.
        ParticleSystemRenderer _stormRenderer; // Рендерер слоя 1.
        ParticleSystem _stormClouds; // Слой 2: густые клубящиеся пылевые валы/облака.
        ParticleSystemRenderer _cloudsRenderer; // Рендерер слоя 2.
        ParticleSystem _stormStreaks; // Слой 3: быстрые струи/позёмка, проносящиеся мимо окон.
        ParticleSystemRenderer _streaksRenderer; // Рендерер слоя 3.
        ParticleSystem _stormHeadlight; // Слой 4: взвесь пыли в лучах фар броневика.
        ParticleSystemRenderer _headlightRenderer; // Рендерер слоя 4.
        ParticleSystem _stormSparks; // Слой 5: искры статики на корпусе и антеннах броневика.
        ParticleSystemRenderer _sparksRenderer; // Рендерер слоя 5.
        Texture2D _particleTex; // Процедурная круглая мягкая текстура частицы.
        Material _particleMat, _cloudMat, _streakMat, _headlightMat, _sparkMat; // Материалы слоёв (холодные сине-серые, не чёрные).
        StormCabinShield _stormCabinShield; // v0.49: защита салона — частицы бури не залетают внутрь кабины (Trigger Inside=Kill + Bounds-фильтр).
        // v0.49: публичный доступ для тестов/отладки.
        public StormCabinShield StormShield => _stormCabinShield; // Компонент защиты салона.
        public Texture2D StormParticleTexture => _particleTex; // Круглая радиальная текстура частиц.
        public Material StormDustMaterial => _particleMat; // Материал слоя 1 (мягкая взвесь).
        public Material StormCloudMaterial => _cloudMat; // Материал слоя 2 (клубы).
        public Material StormStreakMaterial => _streakMat; // Материал слоя 3 (струи).
        public Material StormHeadlightMaterial => _headlightMat; // Материал слоя 4 (взвесь в фарах).
        public Material StormSparkMaterial => _sparkMat; // Материал слоя 5 (искры).
        float _stormRateNow, _cloudRateNow, _streakRateNow, _headlightRateNow, _sparkRateNow; // Текущие эмиссии слоёв (для тестов).
        Vector3 _windDir = Vector3.right; // Направление ветра для потоков частиц.
        // Молнии (только High/Ultra).
        GameObject _lightningGo; // Корень молнии.
        Renderer[] _lightningRenderers; // Сегменты молнии.
        Light _lightningLight; // Вспышка-подсветка.
        Material _lightningMat; // Яркий материал молнии (не туманится).
        int _lastLightningCount = -1; // Номер последней отрисованной молнии.

        // --- Постобработка (URP Volume через рефлексию, без жёсткой зависимости от asmdef URP) ---
        GameObject _postGo; // Объект глобального Volume.
        object _postProfile, _postBloom, _postVignette, _postGrain; // Profile/Bloom/Vignette/FilmGrain.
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
        public float StormRateNow => _stormRateNow; // Текущая эмиссия слоя мелкой взвеси.
        public int StormMaxParticles => _storm != null ? _storm.main.maxParticles : 0; // Максимум частиц слоя мелкой взвеси.
        public float StormCloudRateNow => _cloudRateNow; // Эмиссия слоя облаков.
        public int StormCloudMaxParticles => _stormClouds != null ? _stormClouds.main.maxParticles : 0; // Максимум частиц облаков.
        public float StormStreakRateNow => _streakRateNow; // Эмиссия слоя быстрых струй.
        public int StormStreakMaxParticles => _stormStreaks != null ? _stormStreaks.main.maxParticles : 0; // Максимум частиц струй.
        public float StormHeadlightRateNow => _headlightRateNow; // Эмиссия взвеси в лучах фар.
        public int StormHeadlightMaxParticles => _stormHeadlight != null ? _stormHeadlight.main.maxParticles : 0; // Максимум частиц взвеси фар.
        public float StormSparkRateNow => _sparkRateNow; // Эмиссия искр статики.
        public int StormSparkMaxParticles => _stormSparks != null ? _stormSparks.main.maxParticles : 0; // Максимум искр.
        public int StormActiveLayers { get; private set; } // Сколько слоёв частиц реально эмитит сейчас.
        public bool StormLightningVisible => _lightningGo != null && _lightningGo.activeSelf; // Видна ли сейчас молния.
        public bool LightningSupported => _profile.StormLightning; // Разрешены ли динамические молнии на пресете.
        public float StormVisibilityNow => RenderSettings.fog && RenderSettings.fogDensity > 0.0001f ? Mathf.Sqrt(3f) / RenderSettings.fogDensity : 999f; // Дистанция 95% непрозрачности Exp2-тумана, м.
        public bool FogActive => RenderSettings.fog; // Включён ли туман бури.
        public FogMode FogModeNow => RenderSettings.fogMode; // Режим тумана.
        public float FogDensityNow => RenderSettings.fog ? RenderSettings.fogDensity : 0f; // Плотность тумана (Exp2).
        public Color FogColorNow => RenderSettings.fogColor; // Текущий цвет тумана.
        public bool PostFxAvailable => _postAvailable; // Доступна ли постобработка (URP Volume).
        public bool PostFxActive => _postGo != null && _postGo.activeSelf; // Включена ли постобработка на текущем пресете.
        public float PostBloomNow { get; private set; } // Текущий Bloom (для тестов).
        public float PostVignetteNow { get; private set; } // Текущая виньетка (для тестов).
        public float PostGrainNow { get; private set; } // Текущая зернистость/помехи (для тестов).
        public float HazeStrengthNow { get; private set; } // Сила объёмной дымки горизонта на текущем пресете (0.35 Low … 1.15 Ultra).
        public float LandmarkDrawDistance => _profile.LargeDecorDistance * 1.5f; // Максимальная дальность отрисовки лендмарков (DistanceScale 1.5 у Landmark_*).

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
                    if (tr.name != "CrystalLight" && tr.name != "CrystalLightMinor" && tr.name != "BeaconLight" && tr.name != "CheckpointLight" && tr.name != "WarmBeaconLight") continue; // Только наши огни.
                    Light l = tr.GetComponent<Light>(); if (l == null) continue; // Компонент света.
                    DecorLight dl = new DecorLight { Light = l, Index = _lights.Count, Importance = (tr.name == "CrystalLightMinor" || tr.name == "WarmBeaconLight") ? 1 : 0 }; // Второстепенные (кристаллы/тёплые маячки) — importance 1, ключевые — 0.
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
            // Частицы бури: лимиты всех слоёв по пресету (на Low/Medium меньше частиц; молнии только High/Ultra).
            ApplyStormLayerLimits();
            // Постобработка: Bloom/Vignette/Grain только на High/Ultra (если URP Volume доступен).
            if (_postGo != null) // Volume создан.
            {
                bool on = _profile.PostFx; if (_postGo.activeSelf != on) _postGo.SetActive(on); // Вкл/выкл.
                if (on) { SetVolumeParam(_postBloom, "intensity", _profile.BloomIntensity); SetVolumeParam(_postVignette, "intensity", _profile.VignetteIntensity); SetVolumeParam(_postGrain, "intensity", 0f); PostBloomNow = _profile.BloomIntensity; PostVignetteNow = _profile.VignetteIntensity; PostGrainNow = 0f; } // Базовые значения (буря усилит их динамически).
            }
            // Объёмная дымка горизонта: High/Ultra — полная, Medium — ослабленная, Low — минимальная (базовый туман остаётся на всех пресетах).
            if (_horizonHaze == null) _horizonHaze = UnityEngine.Object.FindFirstObjectByType<HorizonHaze>(); // Находим купол дымки (создан BuildSky).
            HazeStrengthNow = _profile.HazeStrength; // Для тестов/отладки.
            if (_horizonHaze != null) _horizonHaze.SetStrength(_profile.HazeStrength); // Меняем только прозрачность дымки (визуал).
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

        // ——— Многослойный визуал лунной радиационной бури (туман 3 м, 5 слоёв частиц, молнии) ———
        // Создаёт процедурную мягкую круглую текстуру частиц (общую для всех слоёв).
        Texture2D EnsureStormParticleTexture()
        {
            if (_particleTex != null) return _particleTex; // Уже создана.
            const int n = 48; // Размер текстуры (мягкие облака и мелкая взвесь).
            _particleTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "StormParticle", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }; // Текстура.
            Color[] px = new Color[n * n]; // Пиксели.
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f; float d = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)); float a = d * d * (3f - 2f * d); px[y * n + x] = new Color(1f, 1f, 1f, a); } // Мягкий радиальный градиент.
            _particleTex.SetPixels(px); _particleTex.Apply(true); // Применяем.
            return _particleTex; // Результат.
        }

        // Создаёт материал частиц бури (v0.49): полупрозрачный URP Particles/Lit или Particles/Unlit с мягкой круглой текстурой,
        // альфа-смешиванием/аддитивом и Soft Particles (плавное растворение у геометрии) — без квадратных спрайтов.
        // lit = true — URP Particles/Lit (воспринимает ambient, фары и маячки); lit = false — Unlit (струи/взвесь фар/искры).
        Material CreateStormParticleMaterial(string name, bool lit, Color tint, bool additive)
        {
            Shader sh = lit ? Shader.Find("Universal Render Pipeline/Particles/Lit") : Shader.Find("Universal Render Pipeline/Particles/Unlit"); // Шейдер частиц URP.
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit"); // Запасной URP Unlit.
            if (sh == null) sh = Shader.Find("Sprites/Default"); // Самый стойкий запасной вариант.
            Material m = new Material(sh) { name = name }; // Материал.
            m.enableInstancing = true; // GPU Instancing для частиц.
            Texture2D tex = EnsureStormParticleTexture(); // Общая круглая радиальная текстура (мягкий градиент альфы к краям).
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex); // URP текстура.
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex); // Запасное свойство.
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint); // URP цвет.
            if (m.HasProperty("_Color")) m.SetColor("_Color", tint); // Запасной цвет.
            // v0.49: полная настройка прозрачности URP-частиц (раньше не включался ключ _SURFACE_TYPE_TRANSPARENT и blending — спрайты рисовались квадратными).
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f); // Прозрачный (Transparent).
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f); // 2 — аддитивное, 0 — альфа-смешивание.
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", additive ? (float)BlendMode.One : (float)BlendMode.SrcAlpha); // Источник: One / SrcAlpha.
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha); // Приёмник: One / OneMinusSrcAlpha.
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); // Альфа-канал.
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha); // Альфа-канал.
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f); // Без записи глубины.
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f); // Двусторонний.
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f); // Без отсечения по альфе.
            if (m.HasProperty("_ReceiveFog")) m.SetFloat("_ReceiveFog", 1f); // Частицы растворяются в тумане бури.
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f); // Матовые частицы.
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHAPREMULTIPLY_ON"); m.DisableKeyword("_ALPHAMODULATE_ON"); // Ключи прозрачности.
            m.SetOverrideTag("RenderType", "Transparent"); // Тег прозрачного рендера.
            m.renderQueue = (int)RenderQueue.Transparent + (additive ? 20 : 10); // После непрозрачных; клубы/взвесь рисуются в прозрачной очереди.
            // Soft Particles: плавное растворение частицы у поверхности геометрии (камера/URP-ассет с depth texture уже включены).
            if (m.HasProperty("_SoftParticlesEnabled")) m.SetFloat("_SoftParticlesEnabled", 1f); // Включено.
            const float softNear = 0.15f, softFar = 1.8f; // Дистанции мягкого затухания у геометрии, м.
            if (m.HasProperty("_SoftParticlesNearFadeDistance")) m.SetFloat("_SoftParticlesNearFadeDistance", softNear); // Ближняя граница.
            if (m.HasProperty("_SoftParticlesFarFadeDistance")) m.SetFloat("_SoftParticlesFarFadeDistance", softFar); // Дальняя граница.
            if (m.HasProperty("_SoftParticleFadeParams")) m.SetVector("_SoftParticleFadeParams", new Vector4(softNear, 1f / Mathf.Max(0.01f, softFar - softNear), 0f, 0f)); // Параметры для шейдера.
            m.EnableKeyword("_SOFTPARTICLES_ON"); // Ключ мягких частиц.
            if (lit) // Лёгкое холодное самосвечение, чтобы взвесь не проваливалась в чёрный даже в тени.
            {
                if (m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(tint.r, tint.g, tint.b, 1f) * 0.22f); } // Мягкий холодный подсвет.
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; // Актуальный флаг.
            }
            return m; // Готовый материал.
        }

        // Настраивает общие поля ParticleSystem (цикл, мировой космос, мягкая форма).
        ParticleSystem CreateStormParticleObject(string name, Transform parent, Vector3 localPos)
        {
            GameObject go = new GameObject(name); // Объект.
            go.transform.SetParent(parent, false); // Дочерний менеджеру (переживает перелёты).
            go.transform.localPosition = localPos; // Позиция.
            ParticleSystem ps = go.AddComponent<ParticleSystem>(); // Система частиц.
            ParticleSystem.MainModule main = ps.main; // Основные параметры.
            main.loop = true; main.playOnAwake = true; main.simulationSpace = ParticleSystemSimulationSpace.World; // Бесконечный мировой поток.
            main.scalingMode = ParticleSystemScalingMode.Hierarchy; // Масштаб от родителя (единичный).
            ParticleSystem.EmissionModule em = ps.emission; em.enabled = true; em.rateOverTime = 0f; // Эмиссией управляет буря.
            ParticleSystem.ShapeModule shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Box; // Коробка вокруг камеры/машины.
            ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>(); // Рендерер.
            pr.renderMode = ParticleSystemRenderMode.Billboard; pr.shadowCastingMode = ShadowCastingMode.Off; pr.receiveShadows = false; pr.enabled = false; // Без теней, выключен до бури.
            return ps; // Система.
        }

        // Создаёт все слои частиц бури, материалы, молнии (один раз, при инициализации мира/менеджера качества).
        void EnsureStormFx()
        {
            if (_storm != null) return; // Уже создано.
            EnsureStormParticleTexture(); // Общая текстура частиц.
            // Общие холодные палитры: тёмно-синяя серость, а не чёрный.
            Color coldDust = new Color(0.66f, 0.78f, 0.94f, 0.46f); // Мелкая взвесь (lit: холодный сине-серый).
            Color coldCloud = new Color(0.52f, 0.64f, 0.82f, 0.34f); // Густые облака (lit: сине-серый).
            Color coldStreak = new Color(0.78f, 0.88f, 1.0f, 0.62f); // Быстрые струи (additive: светлая сине-серая взвесь).
            Color warmBeam = new Color(1.0f, 0.94f, 0.80f, 0.60f); // Взвесь в лучах фар (тёплый свет).
            Color coldSpark = new Color(0.72f, 0.90f, 1.0f, 1.0f); // Искры статики (голубовато-белые).
            _particleMat = CreateStormParticleMaterial("StormFineDustMat", true, coldDust, false); // Слой 1: lit-материал.
            _cloudMat = CreateStormParticleMaterial("StormCloudMat", true, coldCloud, false); // Слой 2: lit-материал.
            _streakMat = CreateStormParticleMaterial("StormStreakMat", false, coldStreak, true); // Слой 3: аддитивные струи.
            _headlightMat = CreateStormParticleMaterial("StormHeadlightDustMat", false, warmBeam, true); // Слой 4: взвесь в фарах.
            _sparkMat = CreateStormParticleMaterial("StormSparksMat", false, coldSpark, true); // Слой 5: искры статики.

            // --- Слой 1: мелкая летящая взвесь пыли вокруг игрока/камеры (быстрая, «снежная» крупа в ветре) ---
            _storm = CreateStormParticleObject("StormDust", transform, Vector3.zero); // Имя сохранено для совместимости.
            {
                ParticleSystem.MainModule main = _storm.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.9f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 1.0f); // Время жизни/скорость.
                main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.22f); // Размер крупинок.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.78f, 0.88f, 1.0f, 0.52f), new Color(0.50f, 0.62f, 0.82f, 0.32f)); // Холодная сине-серая взвесь.
                main.maxParticles = EnvironmentQuality.Current.StormParticlesMax; main.gravityModifier = 0.02f; // Лимит и почти нулевая гравитация.
                ParticleSystem.ShapeModule shape = _storm.shape; shape.scale = new Vector3(30f, 12f, 30f); // Коробка вокруг камеры.
                ParticleSystem.VelocityOverLifetimeModule vel = _storm.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(5f, 11f); vel.y = new ParticleSystem.MinMaxCurve(-0.4f, 0.8f); vel.z = new ParticleSystem.MinMaxCurve(-2f, 2f); // Поток ветра (направление обновляется каждый кадр).
                ParticleSystem.NoiseModule noise = _storm.noise; noise.enabled = false; noise.strength = 1.2f; noise.frequency = 0.28f; noise.scrollSpeed = 0.55f; // Завихрения на High/Ultra.
                _stormRenderer = _storm.GetComponent<ParticleSystemRenderer>(); _stormRenderer.sharedMaterial = _particleMat; // Материал.
            }
            // --- Слой 2: густые клубящиеся пылевые валы/облака реголита (крупные мягкие билборды, медленно клубящиеся) ---
            _stormClouds = CreateStormParticleObject("StormClouds", transform, Vector3.zero); // Объект слоя.
            {
                ParticleSystem.MainModule main = _stormClouds.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(2.4f, 4.4f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 1.0f); // Долгая жизнь.
                main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3.6f); // Крупные клубы.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.56f, 0.68f, 0.86f, 0.34f), new Color(0.36f, 0.47f, 0.66f, 0.22f)); // Холодные сине-серые облака.
                main.maxParticles = EnvironmentQuality.Current.StormCloudMax; main.gravityModifier = -0.008f; // Лёгкий подъём.
                ParticleSystem.ShapeModule shape = _stormClouds.shape; shape.scale = new Vector3(34f, 10f, 34f); // Широкая коробка.
                ParticleSystem.VelocityOverLifetimeModule vel = _stormClouds.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(2.5f, 6.5f); vel.y = new ParticleSystem.MinMaxCurve(-0.14f, 0.14f); vel.z = new ParticleSystem.MinMaxCurve(-1.2f, 1.2f); // Медленный вал.
                ParticleSystem.NoiseModule noise = _stormClouds.noise; noise.enabled = true; noise.strength = 2.0f; noise.frequency = 0.15f; noise.scrollSpeed = 0.35f; // Клубящиеся завихрения.
                ParticleSystem.ColorOverLifetimeModule col = _stormClouds.colorOverLifetime; col.enabled = true; // Плавное появление/растворение облаков.
                Gradient g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 0.55f), new GradientColorKey(Color.white, 1f) }, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) }); col.color = new ParticleSystem.MinMaxGradient(g); // Мягкие края.
                _cloudsRenderer = _stormClouds.GetComponent<ParticleSystemRenderer>(); _cloudsRenderer.sharedMaterial = _cloudMat; // Материал.
            }
            // --- Слой 3: быстрые струи/позёмка, проносящиеся мимо окон и камеры (вытянутые в движении) ---
            _stormStreaks = CreateStormParticleObject("StormStreaks", transform, Vector3.zero); // Объект слоя.
            {
                ParticleSystem.MainModule main = _stormStreaks.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.30f, 0.70f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.8f); // Короткая жизнь.
                main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.13f); // Тонкие струи.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.86f, 0.93f, 1.0f, 0.72f), new Color(0.62f, 0.75f, 0.95f, 0.42f)); // Светлая сине-серая взвесь.
                main.maxParticles = EnvironmentQuality.Current.StormStreakMax; main.gravityModifier = 0f; // Без гравитации.
                ParticleSystem.ShapeModule shape = _stormStreaks.shape; shape.scale = new Vector3(18f, 8f, 18f); // Вокруг камеры.
                ParticleSystem.VelocityOverLifetimeModule vel = _stormStreaks.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(18f, 34f); vel.y = new ParticleSystem.MinMaxCurve(-0.5f, 0.7f); vel.z = new ParticleSystem.MinMaxCurve(-3f, 3f); // Очень быстро мимо окон.
                _streaksRenderer = _stormStreaks.GetComponent<ParticleSystemRenderer>(); _streaksRenderer.sharedMaterial = _streakMat; // Материал.
                _streaksRenderer.renderMode = ParticleSystemRenderMode.Stretch; _streaksRenderer.lengthScale = 5.5f; _streaksRenderer.velocityScale = 0.045f; _streaksRenderer.cameraVelocityScale = 0f; // Вытянутые струи.
            }
            // --- Слой 4: мелкая взвесь пыли в лучах фар (тёплые светящиеся крупинки впереди машины) ---
            _stormHeadlight = CreateStormParticleObject("StormHeadlightDust", transform, Vector3.zero); // Объект слоя.
            {
                ParticleSystem.MainModule main = _stormHeadlight.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.8f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 1.0f); // Жизнь в луче.
                main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.18f); // Крупинки.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.94f, 0.80f, 0.68f), new Color(0.86f, 0.86f, 0.86f, 0.36f)); // Тёплый свет фар / холодная взвесь.
                main.maxParticles = EnvironmentQuality.Current.StormHeadlightMax; main.gravityModifier = 0f; // Без гравитации.
                ParticleSystem.ShapeModule shape = _stormHeadlight.shape; shape.scale = new Vector3(2.8f, 1.5f, 9.5f); // Конус-коробка перед фарами.
                ParticleSystem.VelocityOverLifetimeModule vel = _stormHeadlight.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(1.2f, 2.8f); vel.y = new ParticleSystem.MinMaxCurve(-0.2f, 0.3f); vel.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f); // Лёгкий дрейф в луче.
                ParticleSystem.NoiseModule noise = _stormHeadlight.noise; noise.enabled = false; // Без шума.
                _headlightRenderer = _stormHeadlight.GetComponent<ParticleSystemRenderer>(); _headlightRenderer.sharedMaterial = _headlightMat; // Материал.
            }
            // --- Слой 5: мелкие искры статики на металлическом корпусе и антеннах броневика ---
            _stormSparks = CreateStormParticleObject("StormHullSparks", transform, Vector3.zero); // Объект слоя.
            {
                ParticleSystem.MainModule main = _stormSparks.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.10f, 0.34f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 2.2f); // Короткие быстрые искры.
                main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.085f); // Мелкие.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.80f, 0.93f, 1.0f, 0.95f), new Color(0.55f, 0.78f, 1.0f, 0.75f)); // Голубовато-белые.
                main.maxParticles = EnvironmentQuality.Current.StormSparkMax; main.gravityModifier = 0.5f; // Падают.
                ParticleSystem.ShapeModule shape = _stormSparks.shape; shape.scale = new Vector3(3.3f, 3.0f, 9.2f); // Коробка по габаритам корпуса и антенн.
                shape.randomDirectionAmount = 1f; // Разлёт в разные стороны.
                _sparksRenderer = _stormSparks.GetComponent<ParticleSystemRenderer>(); _sparksRenderer.sharedMaterial = _sparkMat; // Материал.
            }
            EnsureLightningFx(); // Молнии.
            ApplyStormLayerLimits(); // Лимиты по текущему пресету.
            // v0.49: триггер-модуль Inside=Kill на всех слоях бури + Bounds-фильтр частиц внутри салона (коллайдер StormCabinTrigger броневика).
            _stormCabinShield = gameObject.AddComponent<StormCabinShield>(); // Компонент защиты салона.
            _stormCabinShield.Configure(() => _world != null && _world.Van != null ? _world.Van.StormCabinTrigger : null, new[] { _storm, _stormClouds, _stormStreaks, _stormHeadlight, _stormSparks }); // Слои бури.
            _stormCabinShield.SyncTrigger(); // Сразу привязываем коллайдер салона (если фургон уже создан).
        }

        // Лимиты частиц и шум всех слоёв по текущему пресету качества.
        void ApplyStormLayerLimits()
        {
            if (_storm != null) // Слой 1.
            {
                ParticleSystem.MainModule main = _storm.main; main.maxParticles = _profile.StormParticlesMax; // Максимум частиц.
                ParticleSystem.NoiseModule noise = _storm.noise; noise.enabled = _profile.Tier >= 2; // Клочковатость только на High/Ultra.
                if (noise.enabled) { noise.strength = 1.2f; noise.frequency = 0.28f; noise.scrollSpeed = 0.55f; } // Параметры.
            }
            if (_stormClouds != null) // Слой 2.
            {
                ParticleSystem.MainModule main = _stormClouds.main; main.maxParticles = _profile.StormCloudMax; // Максимум облаков.
                ParticleSystem.NoiseModule noise = _stormClouds.noise; noise.enabled = _profile.Tier >= 1; // На Low — без шума, дешевле.
                if (noise.enabled) { noise.strength = _profile.Tier >= 3 ? 2.4f : 2.0f; noise.frequency = 0.15f; noise.scrollSpeed = 0.35f; } // Клубы.
            }
            if (_stormStreaks != null) { ParticleSystem.MainModule main = _stormStreaks.main; main.maxParticles = _profile.StormStreakMax; } // Слой 3.
            if (_stormHeadlight != null) { ParticleSystem.MainModule main = _stormHeadlight.main; main.maxParticles = _profile.StormHeadlightMax; } // Слой 4.
            if (_stormSparks != null) { ParticleSystem.MainModule main = _stormSparks.main; main.maxParticles = _profile.StormSparkMax; } // Слой 5.
            if (_lightningGo != null && !_profile.StormLightning) _lightningGo.SetActive(false); // На Low/Medium молнии выключены.
        }

        // Создаёт визуал молнии (яркие сегменты + вспышка-свет), изначально выключенный.
        void EnsureLightningFx()
        {
            _lightningGo = new GameObject("StormLightning"); // Корень молнии.
            _lightningGo.transform.SetParent(transform, false); // Дочерний менеджеру.
            Shader sh = Shader.Find("Sprites/Default"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit"); // Шейдер, не уходящий в туман.
            _lightningMat = new Material(sh) { name = "StormLightningMat" }; // Материал молнии.
            if (_lightningMat.HasProperty("_Color")) _lightningMat.SetColor("_Color", new Color(0.86f, 0.94f, 1f, 1f)); // Холодный бело-голубой.
            Vector3[] pts = { new Vector3(0f, 9.5f, 0f), new Vector3(1.1f, 7.6f, 0.1f), new Vector3(-0.8f, 5.9f, -0.1f), new Vector3(0.9f, 4.1f, 0.1f), new Vector3(-0.55f, 2.3f, 0f), new Vector3(0.2f, 0.1f, 0f) }; // Ломаная молнии.
            for (int i = 0; i < pts.Length - 1; i++) // Сегменты.
            {
                Vector3 a = pts[i], b = pts[i + 1]; Vector3 mid = (a + b) * 0.5f; Vector3 d = b - a; float len = d.magnitude; // Геометрия сегмента.
                GameObject seg = RuntimeKit.Primitive(PrimitiveType.Cube, "BoltSeg" + i, _lightningGo.transform, mid, new Vector3(0.15f, len, 0.15f), _lightningMat, 0, false); // Тонкий яркий сегмент.
                seg.transform.localPosition = mid; seg.transform.localRotation = Quaternion.FromToRotation(Vector3.up, d.normalized); // Ориентируем вдоль ломаной.
                Renderer r = seg.GetComponent<Renderer>(); if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; } // Без теней.
            }
            GameObject glow = RuntimeKit.Primitive(PrimitiveType.Sphere, "BoltGlow", _lightningGo.transform, new Vector3(0.2f, 0.2f, 0f), new Vector3(1.6f, 1.6f, 1.6f), _lightningMat, 0, false); // Свечение в основании.
            Renderer gr = glow.GetComponent<Renderer>(); if (gr != null) { gr.shadowCastingMode = ShadowCastingMode.Off; gr.receiveShadows = false; } // Без теней.
            GameObject lightGo = new GameObject("LightningLight"); // Свет вспышки.
            lightGo.transform.SetParent(_lightningGo.transform, false); lightGo.transform.localPosition = new Vector3(0f, 4.5f, 0f); // В середине молнии.
            _lightningLight = lightGo.AddComponent<Light>(); _lightningLight.type = LightType.Point; _lightningLight.color = new Color(0.66f, 0.82f, 1f); _lightningLight.range = 55f; _lightningLight.intensity = 0f; _lightningLight.shadows = LightShadows.None; // Холодная вспышка.
            _lightningRenderers = _lightningGo.GetComponentsInChildren<Renderer>(true); // Все рендереры молнии.
            _lightningGo.SetActive(false); // Включается только на вспышку.
        }

        // Меняет местами направление/скорость потока частиц по ветру бури (без создания новых объектов).
        void SetStormWind(ParticleSystem ps, Vector3 dir, float minSpeed, float maxSpeed, float factor)
        {
            if (ps == null) return; // Нет системы.
            ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime; // Модуль скорости.
            float a = minSpeed * factor, b = maxSpeed * factor; // Скорости.
            float x1 = dir.x * a, x2 = dir.x * b, z1 = dir.z * a, z2 = dir.z * b; // Проекции на оси.
            vel.x = new ParticleSystem.MinMaxCurve(Mathf.Min(x1, x2), Mathf.Max(x1, x2)); // X.
            vel.z = new ParticleSystem.MinMaxCurve(Mathf.Min(z1, z2), Mathf.Max(z1, z2)); // Z.
        }

        // Устанавливает эмиссию слоя и включает/выключает его рендерер (только визуал, физика не затрагивается).
        void SetStormLayerEmission(ParticleSystem ps, ParticleSystemRenderer pr, float rate)
        {
            if (ps == null) return; // Нет системы.
            ParticleSystem.EmissionModule em = ps.emission; em.rateOverTime = rate; // Плотность.
            bool on = rate > 0.3f; // Есть ли смысл рисовать.
            if (pr != null && pr.enabled != on) pr.enabled = on; // Только визуал.
        }

        // Обновляет молнию: позиция/яркость по вспышке менеджера; на Low/Medium не показывается.
        void UpdateStormLightning(Vector3 focus, LunarStormManager storm)
        {
            if (_lightningGo == null) return; // Не создана.
            float flash = storm != null ? storm.LightningFlash : 0f; // 0..1.
            bool on = _profile.StormLightning && flash > 0.03f; // Только High/Ultra.
            if (_lightningGo.activeSelf != on) _lightningGo.SetActive(on); // Вкл/выкл.
            if (!on) { if (_lightningLight != null) _lightningLight.intensity = 0f; if (storm != null) _lastLightningCount = storm.LightningCount; return; } // Погашена.
            if (storm != null && storm.LightningCount != _lastLightningCount) // Новая вспышка — переставляем молнию вдалеке в случайном секторе.
            {
                _lastLightningCount = storm.LightningCount; // Запоминаем.
                Vector3 fwd = Vector3.forward; if (_world != null && _world.Player != null && _world.Player.PlayerCamera != null) fwd = _world.Player.PlayerCamera.transform.forward; // Взгляд игрока.
                fwd.y = 0f; if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward; fwd.Normalize(); // Горизонтальное направление.
                float ang = Mathf.Sin(storm.LightningCount * 2.399f) * 70f; // Разброс влево/вправо от взгляда.
                Vector3 dir = Quaternion.AngleAxis(ang, Vector3.up) * fwd; // Направление на молнию.
                float dist = 11f + (storm.LightningCount % 4) * 2.6f; // Удалённость в пылевых облаках.
                Vector3 pos = new Vector3(focus.x, focus.y - 3.0f, focus.z) + dir * dist; // Основание молнии.
                _lightningGo.transform.position = pos; // Позиция.
                _lightningGo.transform.rotation = Quaternion.LookRotation(dir, Vector3.up); // Плоскость молнии к камере.
                float sc = 0.85f + (storm.LightningCount % 3) * 0.28f; _lightningGo.transform.localScale = new Vector3(sc, sc, sc); // Размер.
            }
            float f = Mathf.Clamp01(flash); // Яркость вспышки.
            if (_lightningLight != null) _lightningLight.intensity = f * 9f; // Подсветка ближайших облаков/рельефа.
            if (_lightningMat != null && _lightningMat.HasProperty("_Color")) _lightningMat.SetColor("_Color", Color.Lerp(new Color(0.30f, 0.42f, 0.58f, 1f), new Color(0.95f, 0.98f, 1f, 1f), f)); // Яркость сегментов.
        }

        // Главный апдейт визуала бури: туман 3 м (одинаков для всех пресетов), 5 слоёв частиц, молнии, фары, постобработка.
        void UpdateStormFx(float dt)
        {
            if (_storm == null || _world == null) return; // Не готово.
            if (_stormCabinShield != null) _stormCabinShield.SyncTrigger(); // v0.49: держим актуальным коллайдер салона в Particle Trigger.
            LunarStormManager sm = _world.StormManager; // Менеджер фаз/ветра/молний.
            float visual = sm != null ? Mathf.Clamp01(sm.StormVisual) : Mathf.Clamp01(_world.StormIntensity); // Визуальная интенсивность (подход → пик → стихание).
            float gust = sm != null ? sm.Gust01 : 0.5f; // Порыв.
            float flash = sm != null ? sm.LightningFlash : 0f; // Вспышка молнии.
            _windDir = sm != null ? sm.WindDirection : Vector3.right; // Ветер.
            float windFactor = 0.75f + 0.55f * gust; // Порывистость потока.
            // --- Плотность эмиссии слоёв ---
            _stormRateNow = visual * _profile.StormParticleRate; // Слой 1: мелкая взвесь.
            _cloudRateNow = visual * _profile.StormCloudRate * (0.80f + 0.35f * gust); // Слой 2: густые валы.
            _streakRateNow = visual * _profile.StormStreakRate * (0.80f + 0.45f * gust); // Слой 3: быстрые струи.
            _headlightRateNow = visual * _profile.StormHeadlightRate * (0.80f + 0.40f * gust); // Слой 4: взвесь в фарах.
            float sparkVisual = Mathf.Clamp01(Mathf.Max(visual, (sm != null ? sm.Approach01 : 0f) * 0.45f)); // Первые искры статики уже в фазе приближения.
            _sparkRateNow = _profile.StormSparkRate > 0f ? sparkVisual * _profile.StormSparkRate * (0.45f + 0.80f * gust) : 0f; // Слой 5: искры на корпусе.
            SetStormLayerEmission(_storm, _stormRenderer, _stormRateNow); // Слой 1.
            SetStormLayerEmission(_stormClouds, _cloudsRenderer, _cloudRateNow); // Слой 2.
            SetStormLayerEmission(_stormStreaks, _streaksRenderer, _streakRateNow); // Слой 3.
            SetStormLayerEmission(_stormHeadlight, _headlightRenderer, _headlightRateNow); // Слой 4.
            SetStormLayerEmission(_stormSparks, _sparksRenderer, _sparkRateNow); // Слой 5.
            SetStormWind(_storm, _windDir, 8f, 16f, windFactor); // Ветер для мелкой взвеси.
            SetStormWind(_stormClouds, _windDir, 2.5f, 6.5f, windFactor); // Ветер для облаков.
            SetStormWind(_stormStreaks, _windDir, 18f, 34f, windFactor); // Ветер для струй.
            SetStormWind(_stormHeadlight, _windDir, 1.2f, 2.8f, 1f); // Лёгкий дрейф взвеси в луче.
            // --- Позиции слоёв: вокруг игрока/камеры; взвесь фар и искры — у броневика ---
            Vector3 focus = FocusPoint(); // Глаза игрока/камера.
            if (_storm != null) _storm.transform.position = new Vector3(focus.x, focus.y - 2.5f, focus.z); // Слой 1.
            if (_stormClouds != null) _stormClouds.transform.position = new Vector3(focus.x, focus.y - 1.2f, focus.z); // Слой 2.
            if (_stormStreaks != null) _stormStreaks.transform.position = new Vector3(focus.x, focus.y - 1.2f, focus.z); // Слой 3.
            VanRig van = _world.Van; // Броневик.
            if (van != null) // Есть машина.
            {
                Vector3 fwd = van.transform.forward; fwd.y = 0f; if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward; fwd.Normalize(); // Горизонтальный перед.
                if (_stormHeadlight != null) { _stormHeadlight.transform.position = van.transform.position + Vector3.up * 1.75f + fwd * 5.8f; _stormHeadlight.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up); } // Впереди фар.
                if (_stormSparks != null) { _stormSparks.transform.position = van.transform.position + Vector3.up * 2.0f; _stormSparks.transform.rotation = van.transform.rotation; } // По корпусу и антеннам.
                // Яркостью/дальностью фар управляет VanRig.UpdateVehicleSystems с учётом энергосистемы и сбоев.
            }
            // --- Атмосферный туман: в спокойную погоду — мягкая холодная дымка (видимость ≈309 м), в бурю — густой Exp2 до ~3 м ---
            float visual01 = Mathf.Clamp01(visual); // 0 — спокойно, 1 — пик бури.
            RenderSettings.fog = true; // Туман включён всегда (спокойная дымка + буря).
            RenderSettings.fogMode = FogMode.ExponentialSquared; // Всегда Exp2 (и на Низком тоже — равные условия видимости).
            Color calmCol = LunarStormManager.CalmFogColor; // Холодный сине-фиолетовый/стальной оттенок спокойной дымки.
            Color stormCol = new Color(LunarStormManager.StormFogColorR, LunarStormManager.StormFogColorG, LunarStormManager.StormFogColorB, 1f); // Плотный тёмно-сине-серый, не чёрный.
            float blend = LunarMath.Smooth(0f, 1f, visual01); // Плавный переход дымка → буря.
            RenderSettings.fogColor = Color.Lerp(calmCol, stormCol, blend) + new Color(0.06f, 0.08f, 0.11f) * flash; // Вспышка молнии чуть подсвечивает мглу.
            RenderSettings.fogDensity = Mathf.Lerp(LunarStormManager.CalmFogDensity, _profile.StormFogDensity, visual01); // 0.0056 (≈309 м) → 0.58 (≈3 м).
            RenderSettings.fogStartDistance = 0f; RenderSettings.fogEndDistance = 0f; // Для Exp2 не используются.
            // --- Молнии и постобработка ---
            UpdateStormLightning(focus, sm); // Молнии только High/Ultra.
            if (_postGo != null && _postGo.activeSelf) // Постобработка включена (High/Ultra).
            {
                float rad = _world.Player != null && _world.Player.Health != null ? Mathf.Clamp01(_world.Player.Health.RadiationLevel) : 0f; // Уровень радиации.
                float bloom = _profile.BloomIntensity + visual * 0.42f + flash * 0.25f; // Bloom от фар/маячков сквозь пыль.
                float vignette = _profile.VignetteIntensity + visual * 0.16f + rad * 0.14f; // Виньетка.
                float grain = visual * (0.22f + rad * 0.55f) + flash * 0.12f; // Зернистость/помехи, усиливается с радиацией.
                PostBloomNow = bloom; PostVignetteNow = vignette; PostGrainNow = grain; // Для тестов/отладки.
                SetVolumeParam(_postBloom, "intensity", bloom); // Bloom.
                SetVolumeParam(_postVignette, "intensity", vignette); // Vignette.
                SetVolumeParam(_postGrain, "intensity", grain); // FilmGrain.
            }
            else { PostBloomNow = 0f; PostVignetteNow = 0f; PostGrainNow = 0f; } // Постобработка выключена.
            StormActiveLayers = (_stormRateNow > 0.3f ? 1 : 0) + (_cloudRateNow > 0.3f ? 1 : 0) + (_streakRateNow > 0.3f ? 1 : 0) + (_headlightRateNow > 0.3f ? 1 : 0) + (_sparkRateNow > 0.3f ? 1 : 0); // Активные слои.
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
                SetVolumeParam(_postBloom, "threshold", 0.85f); SetVolumeParam(_postBloom, "scatter", 0.62f); SetVolumeParam(_postBloom, "intensity", 0.38f); // Лёгкий Bloom: кристаллы, фары, янтарные маячки.
                SetVolumeParam(_postVignette, "smoothness", 0.35f); SetVolumeParam(_postVignette, "intensity", 0.20f); // Параметры Vignette.
                try // FilmGrain (зернистость/помехи) — если тип доступен в URP.
                {
                    Type grainType = FindRuntimeType("UnityEngine.Rendering.Universal.FilmGrain"); // Тип FilmGrain.
                    if (grainType != null) { _postGrain = add.MakeGenericMethod(grainType).Invoke(profile, addArgs); SetVolumeParam(_postGrain, "intensity", 0f); SetVolumeParam(_postGrain, "response", 0.8f); } // Создаём и обнуляем.
                }
                catch (Exception) { _postGrain = null; } // Без FilmGrain постобработка продолжает работать.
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
