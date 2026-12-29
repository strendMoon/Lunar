using System; // Action, Type.
using System.Collections.Generic; // List.
using System.Reflection; // Рефлексия для URP Volume/Profile.
using System.Linq.Expressions; // v1.11: компилируемые сеттеры VolumeParameter<T> (без рефлексии/боксинга в кадре).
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
        public float LayerCullSmall; // v1.36: радиус отсечения слоя SmallDetails (мелкие детали/кристаллы), м; эффективно не менее 80 м.
        public float LayerCullLarge; // v1.36: радиус отсечения слоя LargeLandmarks (крупные объекты/ориентиры), м; эффективно не менее 80 м.
        public float DecorDensity; // Плотность инопланетной флоры (0..1).
        public float LodBias; // QualitySettings.lodBias (агрессивность перехода на простые модели).
        public int MaxLODLevel; // QualitySettings.maximumLODLevel (v1.55: 0 на всех пресетах — LOD0 доступен, иначе детали пропадают на Low).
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
        public float StormFogDensity; // Плотность тумана бури на пике (Exp2 0.24, видимость ~4–6 м) — ОДИНАКОВА на всех пресетах.
        public int StormFogMode; // 2 — Exp2 на всех пресетах (видимость 4–6 м не зависит от качества).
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
            // v1.36/v1.53: мелкие детали/кристаллы 80 м, крупные/ориентиры/скалы — без дистанционного отсечения (15000 м, до дальней плоскости);
            // SSAO и объёмный туман выключены; тени 40 м (низкое разрешение, 1 каскад); частицы сокращены.
            LayerCullSmall = 80f, LayerCullLarge = 15000f, SmallDecorDistance = 80f, LargeDecorDistance = 15000f, DecorDensity = 0.30f, LodBias = 0.55f, MaxLODLevel = 0, MeshDetailLevel = 0,
            DetailObjectDistance = 25f, DetailObjectDensity = 0.35f, TreeDistance = 75f, TreeBillboardDistance = 30f, HazeStrength = 0f, VolumetricFog = false,
            ShadowQuality = ShadowQuality.HardOnly, ShadowCascades = 1, ShadowResolutionLevel = 0, ShadowDistance = 40f, PixelLightCount = 0,
            SmallDecorShadows = false, SoftShadows = false, PointLightsLevel = 0,
            StormParticlesMax = 90, StormParticleRate = 55f, StormFogDensity = 0.24f, StormFogMode = 2, // Сокращённое число частиц бури.
            StormCloudRate = 2f, StormCloudMax = 4, StormStreakRate = 1f, StormStreakMax = 1, StormHeadlightRate = 6f, StormHeadlightMax = 8,
            StormSparkRate = 0f, StormSparkMax = 0, StormLightning = false,
            PostFx = false, BloomIntensity = 0f, VignetteIntensity = 0f,
            OcclusionInterval = 0.5f, OcclusionMinDistance = 14f
        };

        // 1 — Среднее: сбалансированные дистанции среднего плана, базовые тени ключевых объектов, умеренные частицы, ключевые огни.
        static readonly EnvQualityProfile Medium = new EnvQualityProfile
        {
            Tier = 1, Name = "Среднее", TerrainLod1Radius = 270f, TerrainActiveRadius = 520f, TerrainLod1Res = 14, TerrainLod2Res = 6,
            // v1.36/v1.53: мелкие детали/кристаллы 110 м, крупные/ориентиры/скалы — без дистанционного отсечения (15000 м); упрощённые тени 80 м (жёсткие, 2 каскада); стандартная плотность декора.
            LayerCullSmall = 110f, LayerCullLarge = 15000f, SmallDecorDistance = 110f, LargeDecorDistance = 15000f, DecorDensity = 0.60f, LodBias = 0.80f, MaxLODLevel = 0, MeshDetailLevel = 1,
            DetailObjectDistance = 55f, DetailObjectDensity = 0.60f, TreeDistance = 140f, TreeBillboardDistance = 55f, HazeStrength = 0.62f, VolumetricFog = false,
            ShadowQuality = ShadowQuality.HardOnly, ShadowCascades = 2, ShadowResolutionLevel = 1, ShadowDistance = 80f, PixelLightCount = 2,
            SmallDecorShadows = false, SoftShadows = false, PointLightsLevel = 1,
            StormParticlesMax = 135, StormParticleRate = 95f, StormFogDensity = 0.24f, StormFogMode = 2, // Умеренное число частиц бури.
            StormCloudRate = 3.5f, StormCloudMax = 8, StormStreakRate = 1f, StormStreakMax = 1, StormHeadlightRate = 10f, StormHeadlightMax = 12,
            StormSparkRate = 2f, StormSparkMax = 4, StormLightning = false,
            PostFx = false, BloomIntensity = 0f, VignetteIntensity = 0f,
            OcclusionInterval = 0.35f, OcclusionMinDistance = 16f
        };

        // 2 — Высокое (по умолчанию): полная плотность флоры и камней, мягкие тени, объёмный туман, подсветка крупных кристаллов и маяков, постобработка.
        static readonly EnvQualityProfile High = new EnvQualityProfile
        {
            Tier = 2, Name = "Высокое", TerrainLod1Radius = 320f, TerrainActiveRadius = 640f, TerrainLod1Res = 16, TerrainLod2Res = 8,
            // v1.36/v1.53: мелкие детали/кристаллы 160 м, крупные/ориентиры/скалы — без дистанционного отсечения (15000 м); SSAO вкл., качественные тени 140 м, полная плотность декора.
            LayerCullSmall = 160f, LayerCullLarge = 15000f, SmallDecorDistance = 160f, LargeDecorDistance = 15000f, DecorDensity = 1.0f, LodBias = 1.15f, MaxLODLevel = 0, MeshDetailLevel = 2,
            DetailObjectDistance = 110f, DetailObjectDensity = 1.0f, TreeDistance = 280f, TreeBillboardDistance = 100f, HazeStrength = 1.0f, VolumetricFog = true,
            ShadowQuality = ShadowQuality.All, ShadowCascades = 4, ShadowResolutionLevel = 2, ShadowDistance = 140f, PixelLightCount = 4,
            SmallDecorShadows = true, SoftShadows = true, PointLightsLevel = 2,
            StormParticlesMax = 150, StormParticleRate = 130f, StormFogDensity = 0.24f, StormFogMode = 2, // Полная плотность частиц бури.
            StormCloudRate = 5f, StormCloudMax = 12, StormStreakRate = 1f, StormStreakMax = 1, StormHeadlightRate = 14f, StormHeadlightMax = 16,
            StormSparkRate = 4f, StormSparkMax = 6, StormLightning = true,
            PostFx = true, BloomIntensity = 0.38f, VignetteIntensity = 0.18f,
            OcclusionInterval = 0.25f, OcclusionMinDistance = 18f
        };

        // 3 — Ультра: максимальные дальности, качество теней, частиц и постобработки.
        static readonly EnvQualityProfile Ultra = new EnvQualityProfile
        {
            Tier = 3, Name = "Ультра", TerrainLod1Radius = 480f, TerrainActiveRadius = 900f, TerrainLod1Res = 24, TerrainLod2Res = 12,
            // v1.36/v1.53: мелкие детали/кристаллы 230 м, крупные/ориентиры/скалы — без дистанционного отсечения (15000 м); макс. SSAO, тени 200 м (4 каскада), Realtime Reflection Probe в салоне, макс. детализация Terrain.
            LayerCullSmall = 230f, LayerCullLarge = 15000f, SmallDecorDistance = 230f, LargeDecorDistance = 15000f, DecorDensity = 1.0f, LodBias = 1.60f, MaxLODLevel = 0, MeshDetailLevel = 3,
            DetailObjectDistance = 200f, DetailObjectDensity = 1.0f, TreeDistance = 520f, TreeBillboardDistance = 180f, HazeStrength = 1.15f, VolumetricFog = true,
            ShadowQuality = ShadowQuality.All, ShadowCascades = 4, ShadowResolutionLevel = 3, ShadowDistance = 200f, PixelLightCount = 8,
            SmallDecorShadows = true, SoftShadows = true, PointLightsLevel = 2,
            StormParticlesMax = 160, StormParticleRate = 220f, StormFogDensity = 0.24f, StormFogMode = 2, // Максимальная детализация частиц бури.
            StormCloudRate = 6f, StormCloudMax = 16, StormStreakRate = 1f, StormStreakMax = 1, StormHeadlightRate = 16f, StormHeadlightMax = 16,
            StormSparkRate = 6f, StormSparkMax = 6, StormLightning = true,
            PostFx = true, BloomIntensity = 0.55f, VignetteIntensity = 0.24f,
            OcclusionInterval = 0.20f, OcclusionMinDistance = 18f
        };

        public const float MinNoPopDistance = 80f; // v1.36: строгий минимум дальности — ничего не пропадает/не появляется резко ближе 80 м.
        // v1.53: крупные скалы/валуны/деревья/ориентиры НЕ отсекаются по дистанции слоя — 15000 м (фактически до дальней плоскости камеры 16000 м),
        // чтобы гигантские объекты не возникали/не исчезали рывком при шаге игрока (раньше было 180 м на «Высоком»).
        public const float LandmarkMinCullDistance = 15000f;
        public static float EffectiveLayerCullSmall(EnvQualityProfile p) => Mathf.Max(MinNoPopDistance, p.LayerCullSmall); // Фактическая дальность мелких деталей/кристаллов.
        public static float EffectiveLayerCullLarge(EnvQualityProfile p) => Mathf.Max(LandmarkMinCullDistance, p.LayerCullLarge); // v1.53: крупные объекты/ориентиры — до дальней плоскости (без pop-in).

        public static readonly EnvQualityProfile[] Profiles = { Low, Medium, High, Ultra }; // Все пресеты по индексу QualityIndex.
        public static int Tier => GameSettings.EffectiveQualityIndex; // v1.36: фактический индекс пресета (в главном меню — Ультра).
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
        // v0.65: спокойная атмосфера — летающие споры/пыльца и цветовой оттенок биома.
        ParticleSystem _calmSpores, _calmDust; // Летящие светящиеся споры и мягкая пыльца (спокойная погода).
        ParticleSystemRenderer _calmSporesRenderer, _calmDustRenderer; // Рендереры слоёв.
        Material _calmSporeMat, _calmDustMat; // Материалы с круглой мягкой текстурой (без квадратов).
        float _calmSporeRateNow, _calmDustRateNow; // Текущая эмиссия спокойных частиц (для тестов/отладки).
        float _biomeTickTimer; Vector3 _biomeFocus; float _cachedBiomeArc; Color _biomeFogColorNow = LunarStormManager.CalmFogColor; // Кэш биома/оттенка дымки.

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
        int _occlusionCursor; // v1.11: курсор ротации бюджета лучей окклюзии.
        float _calmColorArc = -999f; int _calmColorTier = -1; bool _calmColorInit; bool _calmSporeHasColor, _calmDustHasColor; // v1.11: кэш цвета спокойных частиц (не дёргаем материал каждый кадр).
        Action<float> _setBloomIntensity, _setVignetteIntensity, _setGrainIntensity, _setPostExposure, _setContrast, _setSaturation; // v1.11: быстрые сеттеры VolumeParameter<float>.
        Action<Color> _setColorFilter; // v1.11: быстрый сеттер цветового фильтра.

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
        Material _particleMat, _cloudMat, _streakMat, _headlightMat, _sparkMat; // Материалы слоёв (URP Particles/Unlit + Soft Particles; песчаный оттенок задают частицы).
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
        object _postTonemap, _postColor; // v0.59: ACES Tonemapping и нативная цветокоррекция (Color Adjustments).
        static readonly Color PostBaseFilter = new Color(1f, 0.975f, 0.94f, 1f); // Базовая лёгкая тёплая кинокоррекция.
        static readonly Color PostSandFilter = new Color(1f, 0.78f, 0.55f, 1f); // v0.72: цветокоррекция URP Volume под песчаную бурю (тёмно-охристая).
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
        public float CalmSporeRateNow => _calmSporeRateNow; // v0.65: эмиссия светящихся спор в спокойную погоду.
        public float CalmDustRateNow => _calmDustRateNow; // v0.65: эмиссия мягкой пыльцы.
        public int CalmSporeMaxParticles => _calmSpores != null ? _calmSpores.main.maxParticles : 0; // Максимум частиц спор по пресету.
        public bool CalmSporesVisible => _calmSporesRenderer != null && _calmSporesRenderer.enabled; // Виден ли слой спор.
        public Texture2D CalmParticleTexture => _calmSporeMat != null && _calmSporeMat.HasProperty("_BaseMap") ? _calmSporeMat.GetTexture("_BaseMap") as Texture2D : null; // Круглая текстура частиц.
        public int BiomeIndexNow { get; private set; } // v0.65: текущий биом атмосферы (0..3).
        public Color BiomeFogColorNow => _biomeFogColorNow; // v0.65: целевой оттенок дымки текущего биома.
        public int CalmAtmosphereApplyCount { get; private set; } // v0.65: сколько раз применялся биомный оттенок (диагностика).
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
        public int StormTotalMaxParticles => StormMaxParticles + StormCloudMaxParticles + StormStreakMaxParticles + StormHeadlightMaxParticles + StormSparkMaxParticles; // v0.71: суммарный лимит частиц всех слоёв бури (120–200 крупных вихрей, без тысяч мелких).
        public int StormActiveLayers { get; private set; } // Сколько слоёв частиц реально эмитит сейчас.
        public bool StormLightningVisible => _lightningGo != null && _lightningGo.activeSelf; // Видна ли сейчас молния.
        public bool LightningSupported => _profile.StormLightning; // Разрешены ли динамические молнии на пресете.
        public float StormVisibilityNow => RenderSettings.fog ? LunarStormManager.VisibilityMetersFor(RenderSettings.fogDensity) : 999f; // v0.57: практическая видимость (80% скрытия Exp2-туманом), м.
        public bool FogActive => RenderSettings.fog; // Включён ли туман бури.
        public FogMode FogModeNow => RenderSettings.fogMode; // Режим тумана.
        public float FogDensityNow => RenderSettings.fog ? RenderSettings.fogDensity : 0f; // Плотность тумана (Exp2).
        public Color FogColorNow => RenderSettings.fogColor; // Текущий цвет тумана.
        public bool PostFxAvailable => _postAvailable; // Доступна ли постобработка (URP Volume).
        public bool PostFxActive => _postGo != null && _postGo.activeSelf; // Включена ли постобработка на текущем пресете.
        public float PostBloomNow { get; private set; } // Текущий Bloom (для тестов).
        public float PostVignetteNow { get; private set; } // Текущая виньетка (для тестов).
        public float PostGrainNow { get; private set; } // Текущая зернистость/помехи (для тестов).
        public Color PostColorFilterNow { get; private set; } = new Color(1f, 0.975f, 0.94f, 1f); // v0.72: текущий colorFilter URP Volume.
        public float PostExposureNow { get; private set; } = 0.08f; // v0.72: текущая экспозиция Color Adjustments.
        public float PostContrastNow { get; private set; } = 12f; // v0.72: текущий контраст Color Adjustments.
        public float PostSaturationNow { get; private set; } = 8f; // v0.72: текущая насыщенность Color Adjustments.
        public float HazeStrengthNow { get; private set; } // Сила объёмной дымки горизонта на текущем пресете (0.35 Low … 1.15 Ultra).
        public float LandmarkDrawDistance => Mathf.Max(EnvironmentQuality.MinNoPopDistance, _profile.LayerCullLarge); // v1.36: ориентиры/лендмарки — по второй ступени дальности, не ближе 80 м.
        // v1.11: двухуровневая дальность отрисовки (Layer Cull Distances) и аудит декора.
        public float LayerCullSmallNow { get; private set; } // v1.36: фактическая дальность мелких деталей (слой SmallDetails), м.
        public float LayerCullLargeNow { get; private set; } // v1.36: фактическая дальность крупных объектов (слой LargeLandmarks), м.
        public int LayerCullCamerasApplied { get; private set; } // Сколько камер игрока получили layerCullDistances.
        public int DecorOnSmallLayer { get; private set; } // Объектов декора на слое SmallDetails.
        public int DecorOnLargeLayer { get; private set; } // Объектов декора на слое LargeLandmarks.
        public int DecorLodAdded { get; private set; } // LODGroup, добавленных менеджером качества при регистрации декора.
        public int OcclusionRaysLastEval { get; private set; } // Лучей окклюзии в последнем проходе (бюджет).
        public const int OcclusionRayBudget = 48; // v1.11: не более 48 Linecast за проход (без микрофризов при езде).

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
            _items.Clear(); _lights.Clear(); _geysers.Clear(); DecorWithColliders = 0; ReplacedMeshColliders = 0; FloraTotal = 0; _colliderStatPending = true; _colliderStatFrame = Time.frameCount + 1; DecorOnSmallLayer = DecorOnLargeLayer = DecorLodAdded = 0; _occlusionCursor = 0; _calmColorInit = false; // Чистим списки и счётчики (v1.11: + слои/LOD/кэш цвета).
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
            // v1.36: слой дистанционного отсечения камеры (Layer Cull Distances). Мелкие детали/кристаллы → SmallDetails (80/110/160/230 м),
            // крупные объекты/ориентиры → LargeLandmarks (80/130/180/350 м, не ближе 80 м). Рендереры с коллайдером остаются на Prop (физика).
            int detailLayer = tag.Kind == 0 ? Layers.SmallDetails : Layers.LargeLandmarks; // Целевой слой.
            if (_world != null) for (int r = 0; r < rends.Length; r++) { Renderer rr = rends[r]; if (rr != null) _world.EnqueueRenderLayer(rr.gameObject, detailLayer); } // v1.11: отложенный перенос рендереров (после уничтожения временных коллайдеров примитивов; постоянные коллайдеры остаются на Prop).
            if (tag.Kind == 0) DecorOnSmallLayer++; else DecorOnLargeLayer++; // Статистика по слоям.
            // v1.11: LODGroup для всех деревьев/скал/построек с несколькими рендерерами (если его ещё нет) — упрощение на средних дистанциях.
            if (rends.Length >= 2 && root.GetComponentInChildren<LODGroup>(true) == null && _world != null) { _world.AddRuntimeLodGroup(root, Mathf.Max(1f, b.size.y)); DecorLodAdded++; } // Группа LOD.
            // GPU Instancing на повторяющихся материалах природы/камней (общие URP Lit материалы).
            for (int r = 0; r < rends.Length; r++) { Renderer rr = rends[r]; if (rr == null) continue; Material[] mats = rr.sharedMaterials; for (int m = 0; m < mats.Length; m++) { Material mat = mats[m]; if (mat != null && !mat.enableInstancing) mat.enableInstancing = true; } } // Instancing.
            _items.Add(item); // В список.
            if (root.name.StartsWith("Flora_")) FloraTotal++; // Флора.
            // Помечаем статичное окружение как Static (для статической батчировки/куллинга; объекты не движутся).
            RuntimeKit.MarkStaticTree(root.gameObject); // isStatic = true.
            if (tag.Kind == 0) foreach (Renderer r in rends) r.shadowCastingMode = ShadowCastingMode.Off; // Тени мелкого декора включаются только на High/Ultra в ApplyPreset.
        }

        // Реакция на смену качества в меню настроек (реальное время).
        void OnQualityChanged(int index) { if (_initialized) ApplyPreset(false); }

        // v1.36/v1.53: layerCullDistances[SmallDetails] по пресету (не ближе 80 м), [LargeLandmarks] — 15000 м (без дистанционного pop-in), layerCullSpherical = true.
        void ApplyLayerCullDistances()
        {
            LayerCullSmallNow = EnvironmentQuality.EffectiveLayerCullSmall(_profile); LayerCullLargeNow = EnvironmentQuality.EffectiveLayerCullLarge(_profile); // v1.36: фактические радиусы (не ближе 80 м).
            int applied = 0; // Счётчик камер.
            if (_world != null) // Мир готов.
            {
                if (_world.Player != null) { Camera[] cams = _world.Player.GetComponentsInChildren<Camera>(true); for (int i = 0; i < cams.Length; i++) if (ApplyLayerCull(cams[i], _profile)) applied++; } // Камеры игрока (основная камера от первого лица и служебные).
                if (_world.Van != null) { Camera[] cams = _world.Van.GetComponentsInChildren<Camera>(true); for (int i = 0; i < cams.Length; i++) if (ApplyLayerCull(cams[i], _profile)) applied++; } // Камеры броневика (водительская, зеркала, задний вид).
            }
            LayerCullCamerasApplied = applied; // Статистика.
        }

        // Настраивает камере дистанции отсечения по слоям (камера предпросмотра персонажа не затрагивается).
        public static bool ApplyLayerCull(Camera cam, EnvQualityProfile p)
        {
            if (cam == null) return false; // Нет камеры.
            if (cam.cullingMask == (1 << Layers.Preview)) return false; // Камера превью рюкзака/кастомизации — только слой Preview.
            float[] d = cam.layerCullDistances; if (d == null || d.Length != 32) d = new float[32]; // Массив дистанций по 32 слоям.
            d[Layers.SmallDetails] = EnvironmentQuality.EffectiveLayerCullSmall(p); // v1.36: мелкие детали/кристаллы — 80/110/160/230 м.
            d[Layers.LargeLandmarks] = EnvironmentQuality.EffectiveLayerCullLarge(p); // v1.53: крупные объекты/ориентиры — 15000 м (до дальней плоскости, без pop-in).
            cam.layerCullDistances = d; cam.layerCullSpherical = true; // Сферическая дистанция вокруг камеры.
            return true; // Применено.
        }

        // v1.11: быстрый вызов компилированного сеттера VolumeParameter<T> (с откатом на рефлексию, если делегат не собрался).
        static void SetPostFloat(ref Action<float> setter, object component, string field, float value)
        {
            if (component == null) return; // Нет параметра.
            if (setter == null) setter = BuildFloatVolumeSetter(component, field) ?? NoopFloat; // Собираем один раз.
            setter(value); // Без рефлексии и боксинга.
        }
        static readonly Action<float> NoopFloat = _ => { }; // Заглушка (если параметр отсутствует в данной версии URP).
        static void SetPostColor(ref Action<Color> setter, object component, string field, Color value)
        {
            if (component == null) return; // Нет параметра.
            if (setter == null) setter = BuildColorVolumeSetter(component, field) ?? NoopColor; // Собираем один раз.
            setter(value); // Без рефлексии.
        }
        static readonly Action<Color> NoopColor = _ => { }; // Заглушка.

        // Применяет текущий профиль качества: рельеф, тени, свет, частицы, туман, постобработку и пересчёт декора.
        void ApplyPreset(bool force)
        {
            _profile = EnvironmentQuality.Current; // Актуальный профиль.
            if (!force && _lastTier == _profile.Tier) return; // Уже применён.
            _lastTier = _profile.Tier; // Запоминаем.
            if (_world != null && _world.Planet != null) _world.Planet.SetQuality(_profile); // LOD/дальность рельефа (коллайдеры LOD0 не меняются).
            ApplyLayerCullDistances(); // v1.36: layerCullDistances (SmallDetails/LargeLandmarks по пресету, не ближе 80 м) + layerCullSpherical на камерах игрока.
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
            // v0.59: мягкие тени высокого разрешения на High/Ultra, жёсткие на Low/Medium (разрешение карты теней задаёт GameSettings/URP).
            if (_world != null && _world.SunLight != null) { _world.SunLight.shadows = _profile.SoftShadows ? LightShadows.Soft : LightShadows.Hard; _world.SunLight.shadowStrength = _profile.SoftShadows ? 0.9f : 0.8f; }
            // Частицы бури: лимиты всех слоёв по пресету (на Low/Medium меньше частиц; молнии только High/Ultra).
            ApplyStormLayerLimits();
            // Постобработка: Bloom/Vignette/Grain только на High/Ultra (если URP Volume доступен).
            if (_postGo != null) // Volume создан.
            {
                bool on = _profile.PostFx; if (_postGo.activeSelf != on) _postGo.SetActive(on); // Вкл/выкл.
                if (on) { SetPostFloat(ref _setBloomIntensity, _postBloom, "intensity", _profile.BloomIntensity); SetPostFloat(ref _setVignetteIntensity, _postVignette, "intensity", _profile.VignetteIntensity); SetPostFloat(ref _setGrainIntensity, _postGrain, "intensity", 0f); PostBloomNow = _profile.BloomIntensity; PostVignetteNow = _profile.VignetteIntensity; PostGrainNow = 0f; } // Базовые значения (буря усилит их динамически).
            }
            // Объёмная дымка горизонта: High/Ultra — полная, Medium — ослабленная, Low — минимальная (базовый туман остаётся на всех пресетах).
            if (_horizonHaze == null) _horizonHaze = UnityEngine.Object.FindFirstObjectByType<HorizonHaze>(); // Находим купол дымки (создан BuildSky).
            // v1.11: объёмная дымка горизонта выключена на Низком (VolumetricFog = false + HazeStrength = 0), на Среднем — облегчённая, на Высоком/Ультра — полная.
            float haze = _profile.VolumetricFog ? _profile.HazeStrength : (_profile.Tier == 1 ? _profile.HazeStrength : 0f); HazeStrengthNow = haze; // Для тестов/отладки.
            if (_horizonHaze != null) _horizonHaze.SetStrength(haze); // Меняем только прозрачность дымки (визуал).
            // Пар гейзеров: на Low — разрежённый, на Medium — умеренный, на High/Ultra — плотный (частицы только визуал).
            float geyserMul = _profile.Tier <= 0 ? 0.35f : (_profile.Tier == 1 ? 0.65f : (_profile.Tier == 2 ? 1.0f : 1.3f)); // Множитель плотности пара.
            for (int i = 0; i < _geysers.Count; i++) // По гейзерам.
            {
                GeyserSteam g = _geysers[i]; if (g.System == null) continue; // Нет системы.
                ParticleSystem.EmissionModule em = g.System.emission; em.rateOverTime = g.BaseRate * geyserMul; // Плотность пара по пресету.
                ParticleSystem.MainModule main = g.System.main; main.maxParticles = _profile.Tier <= 0 ? 8 : (_profile.Tier == 1 ? 14 : 22); // Максимум частиц.
            }
            ApplyCalmLimits(); // v0.65: лимиты спокойных частиц по пресету.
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
            // v1.36: пересчёт декора только по таймеру (не чаще 4 раз/с) — без покадрового обхода тысяч объектов при езде в гору.
            if (_occlusionTimer >= Mathf.Max(0.25f, _profile.OcclusionInterval)) // Пора пересчитать.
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
            int visible = 0, simplified = 0, culled = 0, occluded = 0, floraVisible = 0, rays = 0; // Счётчики.
            int count = _items.Count; int start = count > 0 ? _occlusionCursor % count : 0; // v1.11: ротация старта, чтобы бюджет лучей охватывал все объекты.
            for (int k = 0; k < count; k++) // По декору (в порядке ротации).
            {
                DecorItem it = _items[(start + k) % count]; if (it.Root == null) continue; // Объект уничтожен.
                float distSq = (it.Center - focus).sqrMagnitude; // v1.36: без sqrt на каждый объект (тысячи проверок за проход).
                int state; // Желаемое состояние.
                if (it.Kind >= 1) // v1.53: крупные скалы/валуны/деревья/ориентиры НИКОГДА не скрываем пообъектно (ни дистанцией, ни плотностью, ни окклюзией) — только фрустум, LODGroup и дальняя плоскость камеры.
                {
                    state = 0; it.Occluded = false; // Всегда полный набор рендереров; упрощение — на стороне LODGroup.
                }
                else // Мелкий декор (трава/кусты/мелкие кристаллы/галька) — лёгкое дистанционное/окклюзионное упрощение.
                {
                    // v1.36: строгая дальность мелких деталей по пресету, но никогда не ближе 80 м — без pop-in.
                    float far = EnvironmentQuality.EffectiveLayerCullSmall(_profile);
                    float farSq = far * far; float mid = far * (0.42f + 0.13f * _profile.MeshDetailLevel); float midSq = mid * mid; // Границы LOD.
                    float minSq = _profile.OcclusionMinDistance * _profile.OcclusionMinDistance; // Ближняя зона без окклюзии.
                    // v1.55: плотность флоры действует только за пределами полной дальности пресета (80/110/160/230 м) — внутри неё ничего не «плавает» на горизонте.
                    bool densityHidden = distSq > farSq && it.DensityRank < 0.999f && it.DensityRank > _profile.DecorDensity;
                    if (force) it.Occluded = false; // При смене качества/регистрации окклюзию считаем заново.
                    if (densityHidden || distSq > farSq) { state = 2; it.Occluded = false; } // Скрыт по плотности (дальше 80 м) или дистанции.
                    else if (distSq <= minSq || distSq >= 130f * 130f || rays >= OcclusionRayBudget) state = distSq > midSq ? 1 : 0; // Близко/далеко/бюджет лучей — без окклюзии (v1.11: ≤ 48 Linecast за проход, без микрофризов).
                    else // Проверяем окклюзию рельефом (скалы, гребни, каньоны) в пределах бюджета.
                    {
                        rays++; // Учтён луч.
                        if (_worldRoot != null && _worldRoot.gameObject.activeInHierarchy) // Мир активен.
                        {
                            RaycastHit hit; float d = Mathf.Sqrt(distSq); // Дистанция до центра объекта (только для 48 лучей за проход).
                            if (d > 0.5f && Physics.Linecast(focus, it.Center, out hit, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore) && hit.distance < d - 3f) it.Occluded = true; // Рельеф перекрывает объект.
                            else it.Occluded = false; // Виден.
                        }
                        if (it.Occluded) state = 3; else state = distSq > midSq ? 1 : 0; // Окклюзия или LOD по дистанции.
                    }
                }
                if (state != it.State || force) ApplyDecorState(it, state); // Применяем (только рендереры).
                if (state == 0) visible++; else if (state == 1) simplified++; else { culled++; if (state == 3) occluded++; } // Счётчики.
                if (it.Name.StartsWith("Flora_") && state < 2) floraVisible++; // Видимая флора.
            }
            OcclusionRaysLastEval = rays; // v1.11: фактическое число лучей (диагностика).
            if (count > 0) _occlusionCursor = (start + rays) % count; // Следующий проход начнёт с неохваченных объектов.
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
            if (_particleTex != null) return _particleTex; // Уже загружена/создана.
            // v0.70: постоянная мягкая круглая текстура пылевого облака (Radial Gradient, край Alpha = 0), сгенерированная LunarStormAssetSetup.
            Texture2D assetTex = Resources.Load<Texture2D>("Prototype/Storm/StormDustSoft");
            if (assetTex != null) { _particleTex = assetTex; return _particleTex; }
            const int n = 64; // Запасная процедурная текстура, если ассет ещё не сгенерирован.
            _particleTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "StormParticle", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Color[] px = new Color[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f; float d = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)); float a = d * d * (3f - 2f * d); px[y * n + x] = new Color(1f, 1f, 1f, a); }
            _particleTex.SetPixels(px); _particleTex.Apply(true);
            return _particleTex;
        }

        // v0.70: материал слоя частиц. Берём постоянный ассет Resources/Prototype/Storm/<name>.mat на шейдере
        // Universal Render Pipeline/Particles/Unlit (Surface = Transparent, Soft Particles) и копируем его:
        // так прозрачный вариант и soft-частицы гарантированно есть и в редакторе, и в собранном билде (без квадратов).
        Material CreateStormParticleMaterial(string name, bool lit, Color tint, bool additive)
        {
            Texture2D tex = EnsureStormParticleTexture(); // Круглая мягкая текстура (Radial Gradient до Alpha=0).
            Material baseMat = Resources.Load<Material>("Prototype/Storm/" + name);
            Material m;
            if (baseMat != null)
            {
                m = new Material(baseMat) { name = name, enableInstancing = true }; // Копия ассета с уже включёнными ключами варианта.
            }
            else
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (sh == null) sh = Shader.Find("Sprites/Default");
                m = new Material(sh) { name = name, enableInstancing = true };
                if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
                if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
                if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", additive ? (float)BlendMode.One : (float)BlendMode.SrcAlpha);
                if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
                if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
                if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
                if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
                if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
                if (m.HasProperty("_ReceiveFog")) m.SetFloat("_ReceiveFog", 1f);
                if (m.HasProperty("_ColorMode")) m.SetFloat("_ColorMode", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.EnableKeyword("_SOFTPARTICLES_ON");
                m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHAPREMULTIPLY_ON"); m.DisableKeyword("_ALPHAMODULATE_ON");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent + (additive ? 20 : 10);
            }
            // v0.85: всегда применяем выбранный режим смешивания (Alpha или Additive) даже к копии постоянного ассета.
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", additive ? (float)BlendMode.One : (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
            // Ещё раз гарантируем прозрачный проход/Soft Particles на копии (ключи уже пришли из ассета).
            const float softNear = 0.25f, softFar = 2.6f;
            if (m.HasProperty("_SoftParticlesEnabled")) m.SetFloat("_SoftParticlesEnabled", 1f);
            if (m.HasProperty("_SoftParticlesNearFadeDistance")) m.SetFloat("_SoftParticlesNearFadeDistance", softNear);
            if (m.HasProperty("_SoftParticlesFarFadeDistance")) m.SetFloat("_SoftParticlesFarFadeDistance", softFar);
            if (m.HasProperty("_SoftParticleFadeParams")) m.SetVector("_SoftParticleFadeParams", new Vector4(softNear, 1f / Mathf.Max(0.01f, softFar - softNear), 0f, 0f));
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.EnableKeyword("_SOFTPARTICLES_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.renderQueue < (int)RenderQueue.Transparent) m.renderQueue = (int)RenderQueue.Transparent + (additive ? 20 : 10);
            return m;
        }

        // Настраивает общие поля ParticleSystem (цикл, мировой космос, мягкая форма).
        ParticleSystem CreateStormParticleObject(string name, Transform parent, Vector3 localPos)
        {
            GameObject go = new GameObject(name); // Объект.
            go.transform.SetParent(parent, false); // Дочерний менеджеру (переживает перелёты).
            go.transform.localPosition = localPos; // Позиция.
            go.layer = Layers.StormParticles; // v0.73: выделенный слой StormParticles — камера ретро-радара не рисует частицы бури/споры.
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
            // v0.70: песчаная палитра бури — тёплая пыль/реголит; все слои на постоянных URP Particles/Unlit материалах.
            Color sandDustTint = new Color(0.92f, 0.84f, 0.72f, 0.56f); // Материал мелкой взвеси (тёплый песочный).
            Color cloudMatTint = new Color(0.86f, 0.90f, 0.98f, 0.50f); // Базовый тинт облаков (частицы задают тёплый песочный оттенок).
            Color sandStreak = new Color(0.64f, 0.56f, 0.44f, 0.85f); // v0.85: пыльно-песчаная/серо-охристая позёмка (не белые палки). // Быстрая позёмка/струи песка.
            Color warmBeam = new Color(1.0f, 0.90f, 0.72f, 0.62f); // Взвесь в лучах фар (тёплый свет).
            Color coldSpark = new Color(0.76f, 0.90f, 1.0f, 0.95f); // Искры статики (голубовато-белые).
            _particleMat = CreateStormParticleMaterial("StormFineDustMat", false, sandDustTint, false); // Слой 1: мягкая песчаная взвесь (Alpha).
            _cloudMat = CreateStormParticleMaterial("StormCloudMat", false, cloudMatTint, false); // Слой 2: плотные пылевые валы (Alpha, Unlit + Soft Particles).
            _streakMat = CreateStormParticleMaterial("StormStreakMat", false, sandStreak, false); // v0.85: Alpha-позёмка вместо аддитивных белых палок. // Слой 3: аддитивная позёмка.
            _headlightMat = CreateStormParticleMaterial("StormHeadlightDustMat", false, warmBeam, true); // Слой 4: взвесь в фарах.
            _sparkMat = CreateStormParticleMaterial("StormSparksMat", false, coldSpark, true); // Слой 5: искры статики.

            // --- Слой 1: мелкая летящая взвесь пыли вокруг игрока/камеры (быстрая, «снежная» крупа в ветре) ---
            _storm = CreateStormParticleObject("StormDust", transform, Vector3.zero); // Имя сохранено для совместимости.
            {
                ParticleSystem.MainModule main = _storm.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.3f); main.startSpeed = 0f; // Время жизни; собственная скорость 0 — частицы гонит только горизонтальный ветер.
                main.startSize = new ParticleSystem.MinMaxCurve(3.0f, 6.0f); // v0.71: крупные полупрозрачные вихри пыли 3–6 м.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.86f, 0.72f, 0.52f, 0.42f), new Color(0.55f, 0.44f, 0.30f, 0.24f)); // Полупрозрачная песчаная стена.
                main.maxParticles = EnvironmentQuality.Current.StormParticlesMax; main.gravityModifier = 0f; // Лимит 120–160 крупных вихрей; строго горизонтальный ветер.
                ParticleSystem.ShapeModule shape = _storm.shape; shape.scale = new Vector3(34f, 11f, 26f); // Облако вокруг камеры/стёкол, вытянуто по ветру.
                ParticleSystem.VelocityOverLifetimeModule vel = _storm.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(20f, 32f); vel.y = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(-2f, 2f); // Поток ветра (направление обновляется каждый кадр).
                ParticleSystem.NoiseModule noise = _storm.noise; noise.enabled = false; noise.strength = 1.2f; noise.frequency = 0.28f; noise.scrollSpeed = 0.55f; // Завихрения на High/Ultra.
                _stormRenderer = _storm.GetComponent<ParticleSystemRenderer>(); _stormRenderer.sharedMaterial = _particleMat; // Материал.
            }
            // --- Слой 2: густые клубящиеся пылевые валы/облака реголита (крупные мягкие билборды, медленно клубящиеся) ---
            _stormClouds = CreateStormParticleObject("StormClouds", transform, Vector3.zero); // Объект слоя.
            {
                ParticleSystem.MainModule main = _stormClouds.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(2.0f, 3.4f); main.startSpeed = 0f; // Долгая жизнь; строго горизонтальный поток по ветру.
                main.startSize = new ParticleSystem.MinMaxCurve(3.0f, 6.0f); // v0.71: тот же масштаб крупных вихрей 3–6 м.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.78f, 0.64f, 0.46f, 0.28f), new Color(0.48f, 0.38f, 0.28f, 0.16f)); // Полупрозрачные песчаные валы.
                main.maxParticles = EnvironmentQuality.Current.StormCloudMax; main.gravityModifier = 0f; // Лёгкий слой вихрей; строго горизонтально.
                ParticleSystem.ShapeModule shape = _stormClouds.shape; shape.scale = new Vector3(36f, 10f, 28f); // Широкая коробка вокруг стёкол.
                ParticleSystem.VelocityOverLifetimeModule vel = _stormClouds.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(12f, 20f); vel.y = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(-1f, 1f); // Медленный вал.
                ParticleSystem.NoiseModule noise = _stormClouds.noise; noise.enabled = true; noise.strength = 2.0f; noise.frequency = 0.15f; noise.scrollSpeed = 0.35f; // Клубящиеся завихрения.
                ParticleSystem.ColorOverLifetimeModule col = _stormClouds.colorOverLifetime; col.enabled = true; // Плавное появление/растворение облаков.
                Gradient g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 0.55f), new GradientColorKey(Color.white, 1f) }, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) }); col.color = new ParticleSystem.MinMaxGradient(g); // Мягкие края.
                _cloudsRenderer = _stormClouds.GetComponent<ParticleSystemRenderer>(); _cloudsRenderer.sharedMaterial = _cloudMat; // Материал.
            }
            // --- Слой 3: быстрые струи/позёмка, проносящиеся мимо окон и камеры (вытянутые в движении) ---
            _stormStreaks = CreateStormParticleObject("StormStreaks", transform, Vector3.zero); // Объект слоя.
            {
                ParticleSystem.MainModule main = _stormStreaks.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.0f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.8f); // v0.85: мягкие пыльные вихри. // Короткая жизнь.
                main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.26f); // v0.85: мягкие пыльно-песчаные вихри (не тонкие белые палки). // Мягкие вытянутые струи песка.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.64f, 0.56f, 0.44f, 0.24f), new Color(0.50f, 0.44f, 0.36f, 0.16f)); // v0.85: серо-охристая пыль, Alpha 0.16–0.24 (0.15–0.25). // Тёплая песчаная позёмка.
                main.maxParticles = EnvironmentQuality.Current.StormStreakMax; main.gravityModifier = 0f; // Без гравитации.
                ParticleSystem.ShapeModule shape = _stormStreaks.shape; shape.scale = new Vector3(18f, 8f, 18f); // Вокруг камеры.
                ParticleSystem.VelocityOverLifetimeModule vel = _stormStreaks.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(14f, 24f); vel.y = new ParticleSystem.MinMaxCurve(-0.4f, 0.6f); vel.z = new ParticleSystem.MinMaxCurve(-2f, 2f); // v0.85: умеренный ветер. // Очень быстро мимо окон.
                _streaksRenderer = _stormStreaks.GetComponent<ParticleSystemRenderer>(); _streaksRenderer.sharedMaterial = _streakMat; // Материал.
                _streaksRenderer.renderMode = ParticleSystemRenderMode.Stretch; _streaksRenderer.lengthScale = 1.5f; _streaksRenderer.velocityScale = 0.022f; _streaksRenderer.cameraVelocityScale = 0f; // v0.85: Length Scale 1.5 (1.2–1.8) вместо 4.0 — мягкие песчано-пылевые вихри. // Вытянутые струи.
            }
            // --- Слой 4: мелкая взвесь пыли в лучах фар (тёплые светящиеся крупинки впереди машины) ---
            _stormHeadlight = CreateStormParticleObject("StormHeadlightDust", transform, Vector3.zero); // Объект слоя.
            {
                ParticleSystem.MainModule main = _stormHeadlight.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.8f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 1.0f); // Жизнь в луче.
                main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.18f); // Крупинки.
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.90f, 0.72f, 0.62f), new Color(0.82f, 0.70f, 0.54f, 0.34f)); // Тёплый свет фар / песчаная взвесь.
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
            EnsureCalmAtmosphereFx(); // v0.65: спокойные споры/пыльца (круглые мягкие частицы).
            ApplyStormLayerLimits(); // Лимиты по текущему пресету.
            // v0.49: триггер-модуль Inside=Kill на всех слоях бури + Bounds-фильтр частиц внутри салона (коллайдер StormCabinTrigger броневика).
            _stormCabinShield = gameObject.AddComponent<StormCabinShield>(); // Компонент защиты салона.
            _stormCabinShield.Configure(() => _world != null && _world.Van != null ? _world.Van.StormCabinTrigger : null, new[] { _storm, _stormClouds, _stormStreaks, _stormHeadlight, _stormSparks, _calmSpores, _calmDust }); // v1.37: все слои частиц, включая спокойную пыльцу/споры — внутрь салона не попадают.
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
            RuntimeKit.SetLayer(_lightningGo, Layers.StormParticles); // v0.73: молния тоже на слое StormParticles — не попадает в кадр радара.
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

        // v0.65: создаёт два спокойных слоя частиц — светящиеся споры и мягкую пыльцу (круглая радиальная текстура, без квадратов).
        void EnsureCalmAtmosphereFx()
        {
            if (_calmSpores != null) return; // Уже создано.
            _calmSporeMat = CreateStormParticleMaterial("CalmSporeMat", false, new Color(0.42f, 1.0f, 0.82f, 0.9f), false); // v0.65: Alpha-blend (текстурная альфа даёт мягкие круглые споры без квадратов; аддитив без премультипликации рисовал бы квадратные билборды).
            _calmDustMat = CreateStormParticleMaterial("CalmPollenDustMat", false, new Color(0.72f, 0.82f, 0.9f, 0.34f), false); // Мягкая полупрозрачная пыльца.
            _calmSpores = CreateStormParticleObject("CalmSpores", transform, Vector3.zero); // Слой спор.
            {
                ParticleSystem.MainModule main = _calmSpores.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(3.5f, 7.5f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.04f, 0.26f); // Долгий мягкий дрейф.
                main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.11f); main.startColor = Color.white; // Мелкие светящиеся точки.
                main.maxParticles = 0; main.gravityModifier = -0.012f; main.simulationSpace = ParticleSystemSimulationSpace.World; // Медленно поднимаются вверх.
                ParticleSystem.ShapeModule shape = _calmSpores.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(28f, 8f, 28f); // Облако вокруг игрока/камеры.
                ParticleSystem.NoiseModule noise = _calmSpores.noise; noise.enabled = true; noise.strength = 0.32f; noise.frequency = 0.18f; noise.scrollSpeed = 0.22f; // Плавное вихревое парение.
                _calmSporesRenderer = _calmSpores.GetComponent<ParticleSystemRenderer>(); _calmSporesRenderer.sharedMaterial = _calmSporeMat; _calmSporesRenderer.enabled = false; // Материал/выкл до спокойной погоды.
            }
            _calmDust = CreateStormParticleObject("CalmPollenDust", transform, Vector3.zero); // Слой пыльцы.
            {
                ParticleSystem.MainModule main = _calmDust.main; // Параметры.
                main.startLifetime = new ParticleSystem.MinMaxCurve(5.0f, 9.5f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.03f, 0.18f); // Медленный дрейф.
                main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.18f); main.startColor = Color.white; // Крупнее спор, мягкие.
                main.maxParticles = 0; main.gravityModifier = -0.006f; main.simulationSpace = ParticleSystemSimulationSpace.World; // Почти парят.
                ParticleSystem.ShapeModule shape = _calmDust.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(30f, 9f, 30f); // Вокруг обзора.
                ParticleSystem.NoiseModule noise = _calmDust.noise; noise.enabled = true; noise.strength = 0.22f; noise.frequency = 0.12f; noise.scrollSpeed = 0.16f; // Лёгкие завихрения.
                _calmDustRenderer = _calmDust.GetComponent<ParticleSystemRenderer>(); _calmDustRenderer.sharedMaterial = _calmDustMat; _calmDustRenderer.enabled = false; // Материал.
            }
        }

        // v0.65: лимиты частиц спокойной погоды по пресету (даже на Low остаётся немного спор, но дёшево).
        void ApplyCalmLimits()
        {
            if (_calmSpores != null) { ParticleSystem.MainModule m = _calmSpores.main; m.maxParticles = _profile.Tier <= 0 ? 24 : (_profile.Tier == 1 ? 64 : (_profile.Tier == 2 ? 120 : 180)); } // Споры.
            if (_calmDust != null) { ParticleSystem.MainModule m = _calmDust.main; m.maxParticles = _profile.Tier <= 0 ? 14 : (_profile.Tier == 1 ? 40 : (_profile.Tier == 2 ? 80 : 120)); } // Пыльца.
        }

        // v0.65: кэш ближайшей дуги маршрута для игрока (обновляется 4 раза в секунду или при перемещении > 8 м).
        float CurrentBiomeArc(Vector3 focus)
        {
            if (_world == null || _world.Planet == null) return 0f; // Нет мира.
            _biomeTickTimer -= Time.unscaledDeltaTime; // Таймер.
            if (_biomeTickTimer <= 0f) { _biomeTickTimer = 0.25f; _biomeFocus = focus; _cachedBiomeArc = _world.Planet.NearestRouteArc(focus); } // v1.36: только по таймеру 4 раза/с.
            return _cachedBiomeArc; // Дуга s.
        }

        // v0.65: споры/пыльца в спокойную погоду — следуют за обзором, окрашиваются под биом и гаснут в бурю.
        void UpdateCalmParticles(Vector3 focus, float visual01, float s)
        {
            if (_calmSpores == null) return; // Не созданы.
            float calm = 1f - Mathf.Clamp01(visual01); // 1 — спокойно, 0 — пик бури.
            // v1.11: цвет материалов спор/пыльцы пересчитываем только при смене биома/пресета (а не каждый кадр).
            if (!_calmColorInit || _calmColorTier != _profile.Tier || Mathf.Abs(s - _calmColorArc) > 1.5f)
            {
                _calmColorInit = true; _calmColorTier = _profile.Tier; _calmColorArc = s; // Кэш.
                Color spore = BiomeAtmosphere.SporeColor(_world.Planet, s); Color dust = BiomeAtmosphere.DustColor(_world.Planet, s); // Палитра биома.
                if (_calmSporeMat != null) { Color sc = new Color(spore.r, spore.g, spore.b, 0.92f); _calmSporeMat.SetColor("_BaseColor", sc); if (!_calmSporeHasColor) _calmSporeHasColor = _calmSporeMat.HasProperty("_Color"); if (_calmSporeHasColor) _calmSporeMat.SetColor("_Color", sc); } // Цвет спор.
                if (_calmDustMat != null) { Color dc = new Color(dust.r, dust.g, dust.b, 0.34f); _calmDustMat.SetColor("_BaseColor", dc); if (!_calmDustHasColor) _calmDustHasColor = _calmDustMat.HasProperty("_Color"); if (_calmDustHasColor) _calmDustMat.SetColor("_Color", dc); } // Цвет пыльцы.
            }
            float tierMul = _profile.Tier <= 0 ? 0.30f : (_profile.Tier == 1 ? 0.60f : (_profile.Tier == 2 ? 1.0f : 1.35f)); // Плотность по пресету.
            float active = calm * calm; // В бурю гаснут.
            _calmSporeRateNow = active * 26f * tierMul; _calmDustRateNow = active * 17f * tierMul; // Эмиссия.
            ParticleSystem.EmissionModule se = _calmSpores.emission; se.rateOverTime = _calmSporeRateNow; // Споры.
            ParticleSystem.EmissionModule de = _calmDust.emission; de.rateOverTime = _calmDustRateNow; // Пыльца.
            bool on = active > 0.04f && _calmSporeRateNow > 0.5f; // Видимость.
            if (_calmSporesRenderer != null && _calmSporesRenderer.enabled != on) _calmSporesRenderer.enabled = on; // Вкл/выкл спор.
            bool onDust = active > 0.04f && _calmDustRateNow > 0.5f; // Пыльца.
            if (_calmDustRenderer != null && _calmDustRenderer.enabled != onDust) _calmDustRenderer.enabled = onDust; // Вкл/выкл пыльцы.
            Vector3 pos = new Vector3(focus.x, focus.y - 0.6f, focus.z); // Центр облака частиц вокруг обзора.
            if (_calmSpores != null) _calmSpores.transform.position = pos; // Споры.
            if (_calmDust != null) _calmDust.transform.position = pos; // Пыльца.
        }

        // v0.65: оттенок спокойной дымки/освещения по биому (вызывается из WorldBootstrap.LateUpdate после StormManager.Tick).
        public void ApplyCalmBiomeAtmosphere()
        {
            if (_world == null || _world.Planet == null) return; // Нет мира.
            float visual = _world.StormManager != null ? Mathf.Clamp01(_world.StormManager.StormVisual) : Mathf.Clamp01(_world.StormIntensity); // Визуал бури.
            float calm = 1f - Mathf.Clamp01(visual); // 1 — спокойно.
            Vector3 focus = FocusPoint(); float s = CurrentBiomeArc(focus); // Позиция/биом.
            _biomeFogColorNow = BiomeAtmosphere.FogColor(_world.Planet, s); BiomeIndexNow = (int)_world.Planet.BiomeTypeAt(s); // Текущий биом.
            if (calm <= 0.01f) return; // В бурю не вмешиваемся.
            float w = calm * calm; // Плавное проявление к спокойной погоде.
            RenderSettings.fogColor = Color.Lerp(RenderSettings.fogColor, _biomeFogColorNow, w); // Оттенок дымки биома (плотность не меняем).
            CalmAtmosphereApplyCount++; // Диагностика.
            if (_world.SunLight != null) _world.SunLight.color = Color.Lerp(_world.SunLight.color, BiomeAtmosphere.SunColor(_world.Planet, s), w); // Тёплый оттенок солнца биома.
            RenderSettings.ambientLight = Color.Lerp(RenderSettings.ambientLight, BiomeAtmosphere.AmbientColor(_world.Planet, s), w); // Ambient биома.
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
            SetStormWind(_storm, _windDir, 18f, 30f, windFactor); // v0.71: крупные вихри пыли быстро несутся горизонтально по ветру.
            SetStormWind(_stormClouds, _windDir, 10f, 18f, windFactor); // Второй слой вихрей — горизонтально, чуть медленнее.
            SetStormWind(_stormStreaks, _windDir, 18f, 34f, windFactor); // Единичный остаточный порыв (1 частица).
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
            // --- v0.57: единая глобальная стена мглы (одинаково в салоне и снаружи, для всех основных камер игрока). ---
            // Спокойно: мягкая холодная дымка (0.0036, ≈352 м) → пик: плотный Exp2 0.24 (≈5.3 м практической видимости, 4–6 м по ТЗ),
            // цвет (0.24, 0.19, 0.14), без условий «в гермозоне/снаружи» и без ослабления при выходе из броневика.
            float visual01 = Mathf.Clamp01(visual); // 0 — спокойно, 1 — пик бури.
            LunarStormManager.ApplyGlobalFog(visual01, flash, out _, out _); // RenderSettings.fog=true, Exp2, density 0.0036→0.24, color (0.24,0.19,0.14).
            if (_world.Planet != null) // v0.65: обновляем текущий биом атмосферы и подмешиваем его оттенок дымки (в бурю вес 0).
            {
                float atmoArc = CurrentBiomeArc(focus); _biomeFogColorNow = BiomeAtmosphere.FogColor(_world.Planet, atmoArc); BiomeIndexNow = (int)_world.Planet.BiomeTypeAt(atmoArc); // Кэш для тестов/скриншотов (NeariestRouteArc — раз в 0.25 с, не каждый кадр).
                float calmW = 1f - Mathf.Clamp01(visual01); if (calmW > 0.01f) RenderSettings.fogColor = Color.Lerp(RenderSettings.fogColor, _biomeFogColorNow, calmW * calmW); // Тот же оттенок, что TintCalmFog, но без лишнего прохода по 2000 точкам трассы.
                UpdateCalmParticles(focus, visual01, atmoArc); // v0.65: споры/пыльца в спокойную погоду (в бурю гаснут).
            }
            else UpdateCalmParticles(focus, visual01, 0f);
            // --- Молнии и постобработка ---
            UpdateStormLightning(focus, sm); // Молнии только High/Ultra.
            if (_postGo != null && _postGo.activeSelf) // Постобработка включена (High/Ultra).
            {
                float rad = _world.Player != null && _world.Player.Health != null ? Mathf.Clamp01(_world.Player.Health.RadiationLevel) : 0f; // Уровень радиации.
                float bloom = _profile.BloomIntensity + visual * 0.42f + flash * 0.25f; // Bloom от фар/маячков сквозь пыль.
                float vignette = _profile.VignetteIntensity + visual * 0.16f + rad * 0.14f; // Виньетка.
                float grain = visual * (0.22f + rad * 0.55f) + flash * 0.12f; // Зернистость/помехи, усиливается с радиацией.
                // v0.72: URP Volume под цвет песчаной бури — тёплый охристый фильтр, приглушённая экспозиция/насыщенность.
                float sandMix = Mathf.SmoothStep(0f, 1f, visual); // Плавный переход к песчаной пурге.
                Color filter = Color.Lerp(PostBaseFilter, PostSandFilter, sandMix); // Тёплый песчаный фильтр.
                float exposure = Mathf.Lerp(0.08f, -0.20f, visual); // В бурю кадр слегка притемняется.
                float contrast = Mathf.Lerp(12f, 6f, visual); // Мягче контраст в плотной мгле.
                float saturation = Mathf.Lerp(8f, -18f, visual); // Убираем холодные/яркие цвета, уводим в охру.
                PostBloomNow = bloom; PostVignetteNow = vignette; PostGrainNow = grain; // Для тестов/отладки.
                PostColorFilterNow = filter; PostExposureNow = exposure; PostContrastNow = contrast; PostSaturationNow = saturation; // Диагностика.
                SetPostFloat(ref _setBloomIntensity, _postBloom, "intensity", bloom); // Bloom (быстрый делегат, без рефлексии/GC).
                SetPostFloat(ref _setVignetteIntensity, _postVignette, "intensity", vignette); // Vignette.
                SetPostFloat(ref _setGrainIntensity, _postGrain, "intensity", grain); // FilmGrain.
                SetPostColor(ref _setColorFilter, _postColor, "colorFilter", filter); // Цветокоррекция под песчаную бурю.
                SetPostFloat(ref _setPostExposure, _postColor, "postExposure", exposure); // Экспозиция.
                SetPostFloat(ref _setContrast, _postColor, "contrast", contrast); // Контраст.
                SetPostFloat(ref _setSaturation, _postColor, "saturation", saturation); // Насыщенность.
            }
            else // Постобработка выключена.
            {
                PostBloomNow = 0f; PostVignetteNow = 0f; PostGrainNow = 0f; // Стандартные нули.
                PostColorFilterNow = PostBaseFilter; PostExposureNow = 0.08f; PostContrastNow = 12f; PostSaturationNow = 8f; // Базовые значения (Volume выключен).
            }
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
                // v0.59: ACES Tonemapping (кинематографичные контрасты без пересветов) и нативная цветокоррекция Color Adjustments.
                try
                {
                    Type toneType = FindRuntimeType("UnityEngine.Rendering.Universal.Tonemapping"); // Tonemapping.
                    if (toneType != null) { _postTonemap = add.MakeGenericMethod(toneType).Invoke(profile, addArgs); SetVolumeParamEnum(_postTonemap, "mode", 2); } // 2 = ACES (None=0, Neutral=1, ACES=2).
                }
                catch (Exception) { _postTonemap = null; } // Без Tonemapping — Bloom/Vignette работают.
                try
                {
                    Type colorType = FindRuntimeType("UnityEngine.Rendering.Universal.ColorAdjustments"); // Color Adjustments.
                    if (colorType != null) { _postColor = add.MakeGenericMethod(colorType).Invoke(profile, addArgs); SetVolumeParam(_postColor, "postExposure", 0.08f); SetVolumeParam(_postColor, "contrast", 12f); SetVolumeParam(_postColor, "saturation", 8f); SetVolumeParam(_postColor, "hueShift", 0f); SetVolumeParamColor(_postColor, "colorFilter", PostBaseFilter); } // Лёгкая тёплая кинокоррекция (в бурю → PostSandFilter).
                }
                catch (Exception) { _postColor = null; } // Без Color Adjustments.
                _setBloomIntensity = BuildFloatVolumeSetter(_postBloom, "intensity"); _setVignetteIntensity = BuildFloatVolumeSetter(_postVignette, "intensity"); _setGrainIntensity = BuildFloatVolumeSetter(_postGrain, "intensity"); // v1.11: быстрые сеттеры.
                _setPostExposure = BuildFloatVolumeSetter(_postColor, "postExposure"); _setContrast = BuildFloatVolumeSetter(_postColor, "contrast"); _setSaturation = BuildFloatVolumeSetter(_postColor, "saturation"); _setColorFilter = BuildColorVolumeSetter(_postColor, "colorFilter"); // v1.11.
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

        // v1.11: компилирует быстрый сеттер VolumeParameter<float>.value (Expression → Action<float>, без рефлексии и боксинга в Update).
        static Action<float> BuildFloatVolumeSetter(object component, string fieldName)
        {
            try
            {
                if (component == null) return null; // Нет компонента.
                FieldInfo f = component.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance); if (f == null) return null; // Поля нет.
                object param = f.GetValue(component); if (param == null) return null; // Нет VolumeParameter.
                PropertyInfo v = param.GetType().GetProperty("value"); if (v == null || !v.CanWrite) return null; // Нет сеттера value.
                ParameterExpression arg = Expression.Parameter(typeof(float), "v"); // Аргумент float.
                Expression val = v.PropertyType == typeof(float) ? (Expression)arg : Expression.Convert(arg, v.PropertyType); // Приведение к типу параметра.
                Expression body = Expression.Assign(Expression.Property(Expression.Constant(param), v), val); // param.value = v.
                return Expression.Lambda<Action<float>>(body, arg).Compile(); // Быстрый делегат.
            }
            catch (Exception) { return null; } // Несовпадение версии URP — останется заглушка.
        }

        // v1.11: быстрый сеттер VolumeParameter<Color>.value (Color Adjustments → colorFilter).
        static Action<Color> BuildColorVolumeSetter(object component, string fieldName)
        {
            try
            {
                if (component == null) return null;
                FieldInfo f = component.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance); if (f == null) return null;
                object param = f.GetValue(component); if (param == null) return null;
                PropertyInfo v = param.GetType().GetProperty("value"); if (v == null || !v.CanWrite) return null;
                ParameterExpression arg = Expression.Parameter(typeof(Color), "c");
                Expression val = v.PropertyType == typeof(Color) ? (Expression)arg : Expression.Convert(arg, v.PropertyType);
                Expression body = Expression.Assign(Expression.Property(Expression.Constant(param), v), val);
                return Expression.Lambda<Action<Color>>(body, arg).Compile();
            }
            catch (Exception) { return null; }
        }

        // v0.59: устанавливает enum-параметр VolumeParameter<TEnum> (например, Tonemapping.mode = ACES).
        static void SetVolumeParamEnum(object component, string fieldName, int enumValue)
        {
            if (component == null) return; // Нет компонента.
            FieldInfo f = component.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance); if (f == null) return; // Поля нет.
            object param = f.GetValue(component); if (param == null) return; // Нет параметра.
            PropertyInfo v = param.GetType().GetProperty("value"); if (v == null || !v.CanWrite) return; // Нет сеттера.
            Type vt = v.PropertyType; object val = vt.IsEnum ? Enum.ToObject(vt, enumValue) : (object)enumValue; // Enum или int.
            try { v.SetValue(param, val); } catch (Exception) { } // Пишем.
        }

        // v0.59: устанавливает цветовой параметр VolumeParameter<Color> (например, ColorAdjustments.colorFilter).
        static void SetVolumeParamColor(object component, string fieldName, Color value)
        {
            if (component == null) return; // Нет компонента.
            FieldInfo f = component.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance); if (f == null) return; // Поля нет.
            object param = f.GetValue(component); if (param == null) return; // Нет параметра.
            PropertyInfo v = param.GetType().GetProperty("value"); if (v != null && v.CanWrite) { try { v.SetValue(param, value); } catch (Exception) { } } // Пишем цвет.
        }

        // Отписка при уничтожении.
        void OnDestroy()
        {
            GameSettings.OnQualityChanged -= OnQualityChanged; // Снимаем подписку.
        }
    }
}
