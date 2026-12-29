using System.Collections; // IEnumerator для перелёта.
using System.Collections.Generic; // List для чекпоинтов/подбираемых предметов.
using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Новый Input System.
using UnityEngine.Rendering; // AmbientMode, ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Собираемый предмет в мире (ресурс или доска) с маркером для сканера.</summary>
    public class WorldPickup
    {
        public GameObject Go; // Визуальный объект.
        public string Id, Name; // Идентификатор и название.
        public int Count, MaxStack; // Количество и максимум в стаке.
        public bool Resource; // Ресурс (стакается) или крафтовый предмет.
        public Vector3 Pos; // Мировая позиция для подбора.
        public Transform Marker; // Маркер-«ромбик» для сканера.
        public float MarkerUntil; // До какого времени горит маркер.
        public bool Taken; // Подобран ли предмет.
        public bool SideLoot; // true — ресурс на боковой лут-зоне (в 50–150 м от колеи), false — вдоль основной колеи.
        public int PoiIndex = -1; // Индекс боковой лут-зоны (-1 для ресурсов у дороги).
        public int ClusterIndex = -1; // v1.09: индекс кластера ресурсов (-1 — одиночная находка вдоль дороги).
        public int Index = -1; // Индекс в списке _pickups (сетевая синхронизация подобранных предметов).
        public bool VisualModelBound; // v0.69: визуал уже заменён детализированной моделью Res* (защита от повторного биндинга).
        public Collider HitCollider; // v0.77: точный триггер-коллайдер подбора по реальным габаритам 3D-модели (Raycast-E).
        public bool Dropped; // v0.86: предмет выброшен игроком из инвентаря (синхронизируется по сети и не входит в стартовый список мира).
        public string DropKey; // v0.86: стабильный сетевой ключ выброшенного предмета (индексы _pickups могут расходиться из-за осколков жил).
        public string NetKey; // v1.43: единый стабильный сетевой ключ динамического предмета (выброшенный/осколок), пусто — статический предмет карты.
        public bool Shard; // v1.43: физический осколок кристаллической жилы (серверный спавн/приземление).
        public Vector3 DropForward = Vector3.forward; // v0.86: ориентация выброшенного предмета.
        public int DroppedCount; // v0.86: исходное количество в выброшенном стаке (для сетевого снимка).
        public int HotbarSlotIndex = -1; // v1.50: индекс слота хотбара, из которого выброшен предмет (-1 — не из хотбара).
        public long OwnerClientId = -1; // v1.50: владелец брошенного предмета (clientId; 0 — хост/соло, -1 — нет).
    }

    /// <summary>Почтомат с письмом: стоит на чекпоинте/ключевой стоянке, открывается по E, подсвечивается сканером.</summary>
    public class WorldMailbox
    {
        public Vector3 Pos; // Точка взаимодействия.
        public Transform Marker; // Маркер-«ромбик» для сканера.
        public float MarkerUntil; // До какого времени горит маркер.
        public string Title, Author, Body; // Текст письма.
        public int Index; // Порядковый номер почтомата на маршруте.
        public bool Read; // Открыт ли почтомат (сохраняется в сессии v0.19).
    }

    /// <summary>Сетевой снимок всех кристаллических жил и мини-буровых установок мира (v0.23, кооп).</summary>
    [System.Serializable]
    public struct MiningNetworkState
    {
        public CrystalVeinNetworkState[] veins; // Жилы: прочность, отколотые сегменты/осколки, тряска.
        public CrystalDrillNetworkState[] drills; // Установки: позиция/поворот, цель, заряд, работа/выработка.
    }

    /// <summary>
    /// Точка входа прототипа: строит небо, планету, маршрут, чекпоинты, фургон, игрока и управляет перелётами.
    /// Сцена содержит только один объект с этим компонентом.
    /// </summary>
    public partial class WorldBootstrap : MonoBehaviour
    {
        [Header("Настройки прототипа")]
        public int startSeed = 1969; // Стартовый сид Луны.
        public const int FixedMapSeed = 1969; // v1.43: единый фиксированный сид статической карты (рельеф, дорога, рощи, декор, чекпоинты, терминалы, мосты) — всегда одни и те же координаты.
        public const string StaticLayoutVersion = "v1.43-static-layout"; // Версия фиксированной раскладки карты (контроль совпадения у хоста и клиентов).
        public float planetRadius = 2400f; // Радиус мини-планеты (ТЗ: 2400 м).
        public float routeLength = PlanetTerrain.RouteLengthDefault; // v1.13: длина большого маршрута (12,94 км: долина 3,12 км + серпантин 9,82 км до вершины 2500 м).
        const float ClimbPickupMaxLateral = PlanetTerrain.RoadShelfHalfWidth - 1.1f; // v1.13: ресурсы на серпантине не дальше 4,3 м от оси (полотно 10,8 м).
        public float KillY => PlanetTerrain.KillY; // v1.13: граница смерти ниже стартовой долины (−70 м < −50 м).
        public int AbyssRecoveries { get; private set; } // Сколько раз фургон/игрок возвращались с границы смерти (диагностика).
        [Tooltip("v0.58: сцена материализована Editor-скриптом (GameScene.unity) — при Play снимок очищается и мир собирается заново без дублей.")]
        public bool materializedScene; // Выставляется Editor-запеканием для GameScene.unity; в LunarVan_Prototype.unity = false.

        // --- Публичные ссылки ---
        public PlanetTerrain Planet { get; private set; } // Текущая планета.
        public PlayerRig Player { get; private set; } // Игрок.
        public VanRig Van { get; private set; } // Фургон.
        public GameUI UI { get; private set; } // Интерфейс.
        public Inventory Inventory { get; private set; } // Инвентарь.
        public CraftingSystem Crafting { get; private set; } // Система крафта и верстак в броневике.
        public int ExpeditionIndex { get; private set; } = 1; // Номер экспедиции (1 = Луна).
        public int CurrentSeed { get; private set; } // Сид текущей планеты (v1.43: для статической карты всегда FixedMapSeed).
        public int WorldLayoutHash { get; private set; } // v1.43: детерминированный хэш статической раскладки (проверка совпадения геометрии у хоста и клиентов).
        public WakeUpCutscene Cutscene { get; private set; } // v1.23: вступительная микрокатсцена новой экспедиции (3.5 с).
        bool _deferExpeditionTitle; // v1.23: титр экспедиции покажет WakeUpCutscene по завершении вступления (или его пропуска).
        public bool IsLaunching => _launching; // Идёт ли сейчас взлёт/полёт (для паузы и сохранения).

        // --- Внутренние объекты ---
        Transform _skyRoot; // Контейнер небесных тел (живёт всю игру).
        Transform _worldRoot; // Контейнер сгенерированного мира (пересоздаётся при перелёте).
        Transform _actorsRoot; // Контейнер фургона и игрока (живёт всю игру).
        Material _terrainMat, _roadMat; // Материалы рельефа и дороги.

        // --- Чекпоинты ---
        readonly List<float> _checkpointArc = new List<float>(); // Позиция чекпоинта вдоль маршрута (м).
        readonly List<Vector3> _checkpointPos = new List<Vector3>(); // Мировая позиция чекпоинта.
        readonly List<Renderer> _checkpointTops = new List<Renderer>(); // Светящиеся верхушки маяков.
        readonly List<bool> _checkpointOn = new List<bool>(); // Активирован ли чекпоинт.
        int _lastCheckpoint; // Индекс последнего активированного чекпоинта.

        // --- POI и подбираемые предметы ---
        Vector3 _padCenter, _padUp; // Центр и нормаль финальной площадки.
        Vector3 _terminalPos; // Позиция топливного терминала.
        // --- v1.24: научная квота образцов для эвакуации и сюжетный радиоперехват на серпантине ---
        public const int QuotaCrystals = 10; // Сколько кристаллов нужно собрать для эвакуации.
        public const int QuotaSamples = 5; // Сколько проб грунта/ресурсов нужно собрать для эвакуации.
        public int QuotaCrystalCount { get; private set; } // Собрано кристаллов (crystal + crystal_dust) в инвентаре.
        public int QuotaSampleCount { get; private set; } // Собрано проб грунта/ресурсов (прочие ресурсы) в инвентаре.
        public int QuotaCrystalsRemaining => Mathf.Max(0, QuotaCrystals - QuotaCrystalCount); // Сколько ещё кристаллов нужно добыть.
        public int QuotaSamplesRemaining => Mathf.Max(0, QuotaSamples - QuotaSampleCount); // Сколько ещё проб/ресурсов нужно добыть.
        public bool QuotaMet => QuotaCrystalCount >= QuotaCrystals && QuotaSampleCount >= QuotaSamples; // Набрана ли научная квота.
        public float ClimbInterceptTriggerArc => Planet != null ? Planet.ClimbStartArc + 26f : 0f; // Дуга первого витка серпантина, на которой срабатывает перехват.
        public bool ClimbRadioInterceptPlayed => _climbInterceptPlayed; // Был ли уже радиоперехват в этой экспедиции.
        public RadioVoiceProcessor InterceptRadio { get; private set; } // Радиотракт перехвата (RadioVoiceProcessor, группа Dialogue).
        bool _climbInterceptPlayed; // Перехват на серпантине уже проигран.
        float _climbRadioCheckTimer; // v1.36: троттлинг проверки дуги (4 раза/с вместо NearestRouteArc каждый кадр).
        // --- v1.25: финальная катсцена вершины, резонатор, магнитный купол и итоги экспедиции ---
        public SummitFinaleCutscene Finale { get; private set; } // Финальная катсцена/итоговое окно (создаётся при запуске терминала).
        public ResonatorAntenna Resonator { get; private set; } // Огромная антенна-резонатор на вершине Горы.
        public Vector3 PadCenter => _padCenter; // Центр финальной площадки (для купола/камеры катсцены).
        public int RunCollectedCrystals { get; private set; } // v1.25: всего собрано кристаллов за экспедицию (для итогов).
        public int RunCollectedSamples { get; private set; } // v1.25: всего собрано проб грунта/ресурсов за экспедицию.
        public bool FinaleTriggered => _finaleTriggered; // Терминал уже запустил финальную катсцену.
        bool _finaleTriggered; // Финальная катсцена запущена.
        public string LocalPlayerName // Позывной локального игрока для итогового окна.
        {
            get { string n = CharacterProfile.Current != null ? CharacterProfile.Current.nickname : ""; return string.IsNullOrWhiteSpace(n) ? "Пилот" : n.Trim(); }
        }
        readonly List<WorldMailbox> _mailboxes = new List<WorldMailbox>(); // Почтоматы с письмами вдоль маршрута (на чекпоинтах/стоянках).
        public IReadOnlyList<WorldMailbox> Mailboxes => _mailboxes; // Публичный доступ (тесты/подсказки).
        public IReadOnlyList<WorldPickup> Pickups => _pickups; // v0.86: все подбираемые предметы мира (включая выброшенные из инвентаря).
        public WorldPickup LastDroppedPickup { get; private set; } // v0.86: последний выброшенный игроком предмет (тесты/отладка).
        public WorldQualityManager Quality { get; private set; } // Менеджер качества окружения (LOD/декор/свет/частицы/туман/постобработка).
        public bool IsCoopClient { get; set; } // true — мир ведётся хостом (клиент коопа): чекпоинты/события активирует сервер, клиент лишь отправляет запросы.
        public StormAudio Storm { get; private set; } // Звуковые слои лунной бури и акустическая изоляция кабины (группа SFX).
        public GameplayMusicController GameplayMusic { get; private set; } // v0.97: бесшовная фоновая музыка игровой сцены (2 AudioSource, dsp-кроссфейд 3 с, группа Music).
        // --- Сессия v0.19: автосохранение, обучение и контекстные подсказки ---
        public AutoSaveManager AutoSave { get; private set; } // Автосохранение каждые 15 минут и на чекпоинтах (на хосте/сервере).
        public DeathSystem Death { get; internal set; } // v1.15: система окончательной гибели (экран поражения / орбитальный наблюдатель в коопе).
        public OceanWater Ocean { get; private set; } // v1.16: бескрайний токсичный океан вокруг острова (URP-вода, пена, отражения).
        public WaterKillZone WaterZone { get; private set; } // v1.16: уровень воды — окончательная смерть при погружении ниже океана.
        public float WaterLevel => PlanetTerrain.WaterLevel; // Уровень океана (−20 м).
        public TutorialManager Tutorial { get; private set; } // Вводное обучение «Бортовой инструктаж» с привязкой к сессии.
        public ContextHintManager ContextHints { get; private set; } // Контекстные микро-подсказки (один раз за прохождение).
        public bool IsTutorialCompleted { get; set; } // Флаг прохождения обучения (сохраняется в сессии).
        public HashSet<string> ShownHints { get; } = new HashSet<string>(); // Уже показанные контекстные подсказки (id, сохраняются в сессии).
        public Transform GeneratedRoot => _worldRoot; // Корень сгенерированного мира (для менеджера качества/тестов).
        readonly List<WorldPickup> _pickups = new List<WorldPickup>(); // Все предметы на планете.
        readonly Dictionary<string, WorldPickup> _droppedByKey = new Dictionary<string, WorldPickup>(); // v0.86: выброшенные предметы по стабильному сетевому ключу.
        readonly Dictionary<string, WorldPickup> _dynamicByKey = new Dictionary<string, WorldPickup>(); // v1.43: все динамические предметы (выброшенные + осколки) по стабильному сетевому ключу.
        readonly Dictionary<string, CrystalShardPickup> _shardsByKey = new Dictionary<string, CrystalShardPickup>(); // v1.43: физические осколки жил по сетевому ключу (полёт/приземление).
        int _nextDropKey; // v0.86: следующий номер ключа выброшенного предмета (только хост/оффлайн).
        readonly List<CrystalVein> _veins = new List<CrystalVein>(); // v0.23: все кристаллические жилы мира.
        struct PendingGrotto { public Transform Frame, Core, Rock; public List<Transform> Shards; } // Отложенная регистрация гротов-жил (добавляются в конец списка после полей/кластеров).
        readonly List<PendingGrotto> _pendingGrottos = new List<PendingGrotto>(); // Гроты, ожидающие AttachVein.
        void AttachPendingGrottos() { for (int i = 0; i < _pendingGrottos.Count; i++) { PendingGrotto g = _pendingGrottos[i]; AttachVein(g.Frame, g.Core, g.Rock, g.Shards, 120f); } _pendingGrottos.Clear(); } // Регистрируем гроты-жилы в конце списка (индексы обычных жил 0..144 не сдвигаются).
        readonly List<CrystalDrill> _drills = new List<CrystalDrill>(); // v0.23: установленные мини-буровые установки.
        public IReadOnlyList<CrystalVein> CrystalVeins => _veins; // Публичный доступ к жилам (тесты/сеть).
        public IReadOnlyList<CrystalDrill> CrystalDrills => _drills; // Публичный доступ к буровым установкам (тесты/сеть).
        float _groundScanTimer; // Таймер сканера (чтобы не запускать чаще раза в 5 с).
        bool _launching; // Идёт ли взлёт/полёт (ввод заблокирован).
        // --- Планетарная буря и радиация (расписание и атмосферу ведёт LunarStormManager) ---
        public LunarStormManager StormManager { get; private set; } // Менеджер лунной радиационной бури: 20 минут, фазы, свет, ветер, сетевой таймер.
        public bool StormActive => StormManager != null && StormManager.StormActive; // Идёт ли пик бури сейчас (радиация/шторки читают это).
        public float StormIntensity { get => StormManager != null ? StormManager.StormIntensity : 0f; set { if (StormManager != null) StormManager.StormIntensity = value; } } // 0..1 — интенсивность радиации (совместимость с тестами).
        public const float StormWarningLead = LunarStormManager.StormWarningLead; // Фаза приближения за 50 с до пика (45–60 с).
        public const float StormDuration = 150f; // Длительность пика по умолчанию (2,5 минуты, в пределах 2–3 минут).
        public float ExpeditionTime => StormManager != null ? StormManager.ExpeditionTime : 0f; // Время экспедиции (для датчика погоды/тестов).
        public float SecondsUntilStorm => StormManager != null ? StormManager.SecondsUntilStorm : 0f; // Секунд до следующего пика.
        public float StormTimeLeft => StormManager != null ? StormManager.StormTimeLeft : 0f; // Секунд до конца активного пика.
        public bool StormWarning => StormManager != null && StormManager.StormWarning; // Идёт фаза приближения (за 45–60 с до пика).
        public int StormPhase => StormManager != null ? StormManager.StormPhase : 0; // 0 — ясно, 1 — приближение, 2 — пик.
        Light _sunLight, _fillLight; // Солнце и заполняющий свет (меняем оттенок/яркость во время бури).
        Transform _lightingRoot; // v0.46: статичный контейнер источников света (НЕ вращается вместе с небом/камерой).
        Quaternion _sunBaseRotation = Quaternion.identity; // Неизменный угол основного Directional Light (Stable Fit).
        public int DuplicateDirectionalLightsRemoved { get; private set; } // v0.46: сколько лишних Directional Light удалено при старте.
        Color _baseSunColor = new Color(1f, 0.64f, 0.40f); // Тёплый низкий закатный/космический солнечный свет (контрастные длинные тени).
        float _baseSunIntensity = 2.05f; // Базовая яркость низкого солнца.
        float _baseFillIntensity = 0.06f; // Слабый контровой заполняющий свет (плоский залив убран — объём за счёт теней).
        Color _baseFillColor = new Color(0.42f, 0.40f, 0.85f); // Базовый холодный цвет Earthshine (в бурю уходит в песчаный).
        Color _baseAmbientColor = new Color(0.10f, 0.11f, 0.20f); // Тёмный холодный ambient для контрастных теней (как в BuildSky).
        float _baseSkyExposure = 1.35f; // Базовая экспозиция скайбокса.
        Color _baseSkyTint = Color.white; // v0.57: базовый оттенок скайбокса (в бурю приглушается к цвету мглы).
        public StormFogDome FogDome { get; private set; } // v0.57: купол непроглядной мглы бури вокруг камеры (скрывает яркое небо/планеты/горизонт).
        public Light SunLight => _sunLight; // v0.59: основной Directional Light (для настройки мягких теней по качеству).
        internal Color BaseSunColor => _baseSunColor; // Для LunarStormManager.
        internal float BaseSunIntensity => _baseSunIntensity; // Для LunarStormManager.
        internal Color BaseAmbientColor => _baseAmbientColor; // Для LunarStormManager.
        internal float BaseFillIntensity => _baseFillIntensity; // Для LunarStormManager.
        internal float BaseSkyExposure => _baseSkyExposure; // Для LunarStormManager.

        // Применяет освещение бури (приглушённый тёплый песчано-охристый свет/ambient) — вызывается из LunarStormManager.
        // v0.72: на пике отключает резкие солнечные тени, приглушает скайбокс (экспозиция/оттенок → песчаная мгла) и убирает холодный Earthshine.
        internal void ApplyStormLighting(Color sunColor, float sunIntensity, Color ambient, float fillIntensity, float skyExposure, float storm01 = 0f, bool disableSunShadows = false)
        {
            if (_sunLight != null) // Основной Directional Light.
            {
                _sunLight.color = sunColor; _sunLight.intensity = sunIntensity; // v0.72: приглушённый тёплый песчано-охристый свет (ровно 0.15 на пике).
                _sunLight.shadows = disableSunShadows ? LightShadows.None : LightShadows.Soft; // В бурю — без резких солнечных теней.
                _sunLight.shadowStrength = disableSunShadows ? 0f : 0.90f; // Тени полностью убираются на пике.
            }
            if (_fillLight != null) { _fillLight.intensity = fillIntensity; _fillLight.color = Color.Lerp(_baseFillColor, LunarStormManager.StormSunColor, Mathf.Clamp01(storm01)); _fillLight.shadows = LightShadows.None; } // Заполняющий свет приглушён и в бурю тёплый (без холодного синего).
            RenderSettings.ambientLight = ambient; // Ambient никогда не чёрный: тёмная тёплая охристая серость (0.24, 0.19, 0.14).
            Material sky = RenderSettings.skybox; // Скайбокс сцены.
            if (sky != null) // Есть скайбокс.
            {
                if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", skyExposure); // Экспозиция звёзд/неба (в бурю ~0.02 — почти погашено).
                if (sky.HasProperty("_Tint")) sky.SetColor("_Tint", Color.Lerp(_baseSkyTint, LunarStormManager.StormFogColorPeak, Mathf.Clamp01(storm01))); // Оттенок неба → песчаная мгла (0.24, 0.19, 0.14).
            }
        }

        // Возвращает базовое (спокойное) освещение сцены.
        internal void RestoreBaseLighting()
        {
            ApplyStormLighting(_baseSunColor, _baseSunIntensity, _baseAmbientColor, _baseFillIntensity, _baseSkyExposure, 0f, false); // Исходная палитра, мягкие тени и светлое небо.
        }

        // Названия планет по экспедициям (первая — Луна, дальше — процедурные миры).
        static readonly string[] PlanetNames =
        {
            "Луна · Море Тишины", "Ледяной мир · Криосфера", "Ржавый мир · Рубеж", "Кристальный мир · Аметист",
            "Ледяной мир · Иней", "Пустынный мир · Заря", "Кристальный мир · Молния", "Ледяной мир · Соль"
        };

        // Три стартовые записки для почтовых капсул — по одной на тир удалённости от Луны.
        const string NoteM01Title = "M-01. «Почта работает медленно, но работает»";
        const string NoteM01Author = "Автоматический ретранслятор «Луна-Почта-3»";
        const string NoteM01Body = "Уважаемый получатель! Ваше письмо доставлено в сектор «Море Тишины» с задержкой 4 812 суток. Причина задержки: метеорит, бюрократия, метеорит с бюрократией.\n\nПросим подтвердить получение, нажав зелёную кнопку. Если зелёной кнопки нет — нажмите любую и считайте, что мы договорились.\n\nP.S. Если вы читаете это на другой планете, значит, почта всё-таки обогнала вас. Не обижайтесь.";
        const string NoteH01Title = "H-01. «Не отвечай сразу»";
        const string NoteH01Author = "Переводчик экспедиции «Мост-2»";
        const string NoteH01Body = "Мы поставили на спутник вторую тарелку. Она не наша: выросла сама за три дня, повторяет форму нашей, но смотрит чуть левее.\n\nВ эфире — сигнал. Переводчик выдаёт два слова: «мама» и «глубина». Остальное — как будто кит поёт под водой, очень солёной.\n\nНе отвечай сразу. Если решишь ответить — скажи: «Мы ещё здесь». Пусть знают, что мы не сдались.";
        const string NoteA01Title = "A-01. «Глубина 666»";
        const string NoteA01Author = "Неизвестно";
        const string NoteA01Body = "Мы не строили эту волну. Мы её слушаем.\n\nШестьсот шестьдесят шесть — не номер станции. Это глубина, на которой кто-то поёт.\n\nЕсли вы слышите кита через радио — закройте боковую дверь фургона. Он уже рядом. Он не желает зла. Он просто очень большой и очень давно не слышал ответа.";

        // Старт игры: создаём UI, инвентарь, небо и первую экспедицию.
        // v0.58: при запуске материализованной GameScene.unity убирает baked-снимок (он для редактирования в Editor), чтобы не было дублей при Play.
        void ClearMaterializedSnapshotForRuntime()
        {
            for (int i = transform.childCount - 1; i >= 0; i--) DestroyImmediate(transform.GetChild(i).gameObject); // Дочерние объекты снимка.
            GraphicsPolish oldPolish = GetComponent<GraphicsPolish>(); if (oldPolish != null) DestroyImmediate(oldPolish); // v0.59: убираем baked-компонент графики (его списки не сериализуются; Start создаст новый).
            UnityEngine.SceneManagement.Scene sc = gameObject.scene; GameObject[] roots = sc.GetRootGameObjects(); // Корневые объекты сцены.
            for (int i = 0; i < roots.Length; i++) if (roots[i] != null && roots[i] != gameObject) DestroyImmediate(roots[i]); // Прочие корни снимка (Canvas, EventSystem и т.п.).
        }

        void Start()
        {
            // v1.42: клиент коопа ждёт спавн сетевого броневика (CoopVan) от хоста, чтобы собрать VanRig прямо на сетевом NetworkObject.
            if (CoopNetwork.IsCoopActive && !CoopNetwork.IsHost && CoopNetwork.VanSync == null)
            {
                StartCoroutine(CoopClientWaitForNetworkVanThenStart()); // Отложенный старт мира до прихода CoopVan.
                return; // Ждём.
            }
            BeginWorldStart(); // Обычный старт (соло/хост/клиент с уже полученным броневиком).
        }

        // v1.42: ожидание сетевого корня броневика перед сборкой мира у клиента (NGO присылает CoopVan до/во время загрузки сцены).
        IEnumerator CoopClientWaitForNetworkVanThenStart()
        {
            float waited = 0f; // Ожидание в реальном времени.
            while (CoopNetwork.VanSync == null && CoopNetwork.Role != CoopRole.None && waited < 12f) { waited += Time.unscaledDeltaTime; yield return null; }
            BeginWorldStart(); // Собираем мир (в BuildExpedition броневик будет построен на CoopNetwork.VanSync).
        }

        void BeginWorldStart()
        {
            bool loadedFromSave = GameSession.LoadOnStart; // v1.23: фиксируем до сброса флага — от этого зависит вступление и титр.
            bool coopClientStart = CoopNetwork.Role == CoopRole.Client; // Клиент коопа всегда ждёт решения хоста о вступлении.
            _deferExpeditionTitle = coopClientStart || !loadedFromSave; // Титр покажем после микрокатсцены (или сразу при её пропуске).
            if (materializedScene && Application.isPlaying) ClearMaterializedSnapshotForRuntime(); // v0.58: без дублирующего спавна поверх снимка.
            if (Application.isPlaying) routeLength = PlanetTerrain.RouteLengthDefault; // v1.13: в Play — полная карта 12,94 км; при Edit-запекании снимка оставляем короткий маршрут (компактный файл сцены).
            Time.timeScale = 1f; AudioListener.pause = false; // v1.14: старт экспедиции всегда в реальном времени и со звуком.
            GameSettings.Load(); // Читаем настройки звука/графики/управления.
            GameSettings.ApplyAll(); // Применяем их (громкость, качество, FPS, разрешение).
            Inventory = new Inventory(); // Личный инвентарь по ТЗ (20 + 5 быстрых + 5 слотов экипировки).
            Inventory.EquipStarterGear(); // Надеваем стартовый комплект: шлем, куртку, штаны, ботинки, рюкзак с баллоном кислорода.
            GameObject uiGo = new GameObject("GameUI"); // Объект интерфейса.
            UI = uiGo.AddComponent<GameUI>(); // Компонент UI.
            UI.Build(); // Строим HUD и модальные окна.
            UI.Bind(Inventory); // Привязываем инвентарь.
            UiWidgets.EnsureEventSystem(); // EventSystem для кнопок паузы/настроек.
            _actorsRoot = new GameObject("Actors").transform; // Контейнер актёров.
            BuildSky(); // Небо, Земля, планеты, солнце.
            StormManager = gameObject.AddComponent<LunarStormManager>(); // Менеджер лунной радиационной бури (20 минут, фазы, свет, ветер, молнии, сетевой таймер).
            StormManager.Initialize(this); // Запоминает базовое освещение и запускает расписание (первый пик через 20 минут).
            BuildExpedition(startSeed, 1); // Первая экспедиция на Луну.
            Crafting = gameObject.AddComponent<CraftingSystem>(); // Система крафта: ScriptableObject-рецепты, окно верстака, звук сборки.
            Crafting.Initialize(this, Inventory, UI, Van); // Привязываем к инвентарю, UI и верстаку броневика (после создания фургона).
            Quality = gameObject.AddComponent<WorldQualityManager>(); // Менеджер качества окружения: LOD рельефа/декора, окклюзия, огни, частицы, туман, постобработка.
            Quality.Initialize(this); // Подключаем к настройкам графики (Ультра/Высокие/Средние/Низкие) и текущему миру.
            GraphicsPolish polish = gameObject.AddComponent<GraphicsPolish>(); polish.Initialize(this); // v0.59: Reflection Probes, объёмные лучи фар/рассеивание солнца, SSAO/качество (только визуал).
            Storm = gameObject.AddComponent<StormAudio>(); // Звук лунной бури: ветер предупреждения, рёв, свист пыли, песок по обшивке + LowPass в кабине.
            Storm.Initialize(this); // Создаёт 4 слоя (группа SFX) с фильтрами низких частот.
            GameplayMusic = GetComponent<GameplayMusicController>(); if (GameplayMusic == null) GameplayMusic = gameObject.AddComponent<GameplayMusicController>(); // v0.97: компонент мог остаться от baked GameScene — переиспользуем.
            GameplayMusic.Initialize(this); // Создаёт/находит 2 AudioSource (A/B), маршрут Music, запуск dsp-кроссфейд-петли (3 с).
            PauseMenu.Create(this); // Меню паузы по Esc.
            ItemTooltipSystem.Create(); // Единая система всплывающих описаний предметов (тултипы в стиле бортового ассистента).
            // Если пришли из главного меню кнопкой «Продолжить» — загружаем сохранение хоста.
            if (GameSession.LoadOnStart) // Флаг выставлен в GameSession.ContinueGame() / ContinueCoopGame() (только хост/одиночка).
            {
                GameSession.LoadOnStart = false; // Сбрасываем, чтобы новые запуски не грузили сейв.
                bool coopClient = CoopNetwork.Role == CoopRole.Client; // v1.12: клиенты коопа никогда не грузят локальный сейв — мир и инвентарь восстанавливает хост.
                if (!coopClient) { if (SaveSystem.TryLoad(out SaveData loaded, GameSession.PendingBranch, GameSession.PendingSlot)) ApplySaveData(loaded); else UI.Toast("Сохранение не найдено или повреждено — начата новая экспедиция", 5f); } // Ветка Singleplayer → save_solo.json, Multiplayer → save_coop.json.
            }
            // v0.19: обучение, контекстные подсказки и автосохранение создаются после загрузки, чтобы сразу учесть флаги сессии.
            Tutorial = gameObject.AddComponent<TutorialManager>(); // «Бортовой инструктаж» (4 шага, кнопка «Пропустить обучение», F1).
            Tutorial.Initialize(this); // Строит компактную полупрозрачную панель и решает, запускать ли обучение по флагу isTutorialCompleted.
            ContextHints = gameObject.AddComponent<ContextHintManager>(); // Умные микро-подсказки (один раз за сессию, сохраняются в shownHints).
            ContextHints.Initialize(this); // Подключается к уже показанным подсказкам из сохранения.
            AutoSave = gameObject.AddComponent<AutoSaveManager>(); // Автосохранение каждые 15 минут реального времени и при активации чекпоинтов.
            AutoSave.Initialize(this); // Таймер 900 с, запись только на хосте/сервере, индикатор «Автосохранение...».
            CoopNetwork.BindWorld(this); // v0.32: если запущены из кооп-лобби — привязываем мир к сетевой сессии (хост/клиент).
            Death = gameObject.AddComponent<DeathSystem>(); Death.Initialize(this); // v1.15: окончательная гибель + экран поражения / орбитальный наблюдатель (создаётся после мира и UI).
            WaterZone = gameObject.AddComponent<WaterKillZone>(); WaterZone.Initialize(this); // v1.16: погружение ниже уровня океана — окончательная смерть «Погружение в токсичные воды сектора».
            // v1.23: вступительная микрокатсцена 3.5 с — только для новой экспедиции (не для «Продолжить»).
            // Клиент коопа всегда создаёт компонент и ждёт синхронного решения хоста (играть/пропустить).
            if (coopClientStart) { Cutscene = gameObject.AddComponent<WakeUpCutscene>(); Cutscene.Initialize(this, true); }
            else if (!loadedFromSave) { Cutscene = gameObject.AddComponent<WakeUpCutscene>(); Cutscene.Initialize(this, false); }
            else if (CoopNetwork.Role == CoopRole.Host && CoopNetwork.Session != null) CoopNetwork.Session.SkipIntroForAll(); // Хост продолжает сейв — клиентам вступление не играем.
        }

        // v1.23: крупный титр текущей экспедиции (показывается после вступительной микрокатсцены или сразу, если её нет).
        public void ShowExpeditionTitle()
        {
            if (UI != null) UI.ShowTitle($"ЭКСПЕДИЦИЯ {ExpeditionIndex}", PlanetNames[Mathf.Clamp(ExpeditionIndex - 1, 0, PlanetNames.Length - 1)], 3.5f); // Титр планеты.
        }

        // Создаёт небо: скайбокс со звёздами, Землю, несколько планет, направленный свет и «earthshine».
        void BuildSky()
        {
            if (_skyRoot == null)
            {
                _skyRoot = new GameObject("Sky").transform; // Контейнер неба (медленно вращается: планеты, Земля, туманности).
                _skyRoot.SetParent(transform, false); // Дочерний мира.
            }
            if (_lightingRoot == null)
            {
                _lightingRoot = new GameObject("Lighting").transform; // v0.46: отдельный статичный контейнер света — не вращается вместе с небом.
                _lightingRoot.SetParent(transform, false); // Дочерний мира.
                _lightingRoot.localPosition = Vector3.zero; _lightingRoot.localRotation = Quaternion.identity; _lightingRoot.localScale = Vector3.one; // Фиксированный базис.
            }
            // --- Скайбокс со звёздами (панорама 360°) ---
            Texture2D stars = Resources.Load<Texture2D>("Prototype/starfield"); // Наша процедурная звёздная панорама.
            Shader skyShader = Shader.Find("Skybox/Panoramic"); // Встроенный панорамный скайбокс.
            if (skyShader != null && stars != null) // Если всё на месте.
            {
                Material sky = new Material(skyShader); // Материал скайбокса.
                sky.SetTexture("_MainTex", stars); // Текстура звёзд.
                sky.SetFloat("_Mapping", 1f); // 1 = Latitude Longitude (панорама 2:1).
                sky.SetFloat("_ImageType", 0f); // 0 = 360 градусов.
                sky.SetFloat("_Exposure", _baseSkyExposure); // Яркость звёзд (запоминаем базу для затемнения неба в бурю).
                _baseSkyTint = sky.HasProperty("_Tint") ? sky.GetColor("_Tint") : Color.white; // v0.57: базовый оттенок неба (в бурю → цвет мглы).
                RenderSettings.skybox = sky; // Назначаем скайбокс сцене.
            }
            // Атмосферный туман спокойной погоды: мягкая холодная сине-фиолетовая/стальная дымка, видимость 250–350 м (Exp2).
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared; // Экспоненциальный квадратичный туман.
            RenderSettings.fogColor = LunarStormManager.CalmFogColor; RenderSettings.fogDensity = LunarStormManager.CalmFogDensity; // ≈309 м видимости.
            RenderSettings.fogStartDistance = 0f; RenderSettings.fogEndDistance = 0f; // Для Exp2 не используются.
            BuildHorizonHaze(); // Дымка у горизонта на небе в тон туману — дальний горизонт мягко растворяется, без резкой линии на фоне космоса.
            BuildStormFogDome(); // v0.57: купол непроглядной мглы бури (перекрывает небо/планеты/горизонт цветом тумана на пике).
            RenderSettings.ambientMode = AmbientMode.Flat; // Плоский ambient.
            _baseAmbientColor = new Color(0.10f, 0.11f, 0.20f); // Тёмный холодный ambient — тени читаются, объём рельефа не «залит».
            RenderSettings.ambientLight = _baseAmbientColor; // Контрастные тени с сине-фиолетовым оттенком.
            // --- Солнце: низкий направленный свет (закатное/космическое солнце) + видимый диск ---
            // Плоская Луна: старт смотрит вдоль +Z, справа +X, сверху +Y (без сферического базиса).
            // Низкий угол (~9° над горизонтом): от скал, кратеров и деревьев падают длинные выразительные тени.
            Vector3 sunDir = new Vector3(0.80f, 0.16f, 0.56f).normalized;
            GameObject sunGo = new GameObject("SunLight"); // Объект солнца.
            sunGo.transform.SetParent(_lightingRoot, false); // v0.46: в статичный контейнер света (не вращается вместе с небом и камерой).
            sunGo.transform.localPosition = Vector3.zero; // В начале координат.
            sunGo.transform.rotation = Quaternion.LookRotation(-sunDir, Vector3.up); // Свет светит от Солнца к планете.
            _sunBaseRotation = sunGo.transform.rotation; // Запоминаем неизменный угол солнца.
            Light sun = sunGo.AddComponent<Light>(); // Компонент света.
            sun.type = LightType.Directional; // Направленный свет.
            sun.color = new Color(1f, 0.64f, 0.40f); // Тёплый закатный розовато-оранжевый свет.
            _sunLight = sun; _baseSunColor = sun.color; _baseSunIntensity = sun.intensity; // Запоминаем солнце, его цвет и базовую яркость.
            sun.intensity = 2.05f; _baseSunIntensity = sun.intensity; // Яркость для контрастных длинных теней.
            sun.shadows = LightShadows.Soft; // Мягкие тени.
            sun.shadowStrength = 0.90f; // Глубокие тени — объём рельефа и объектов.
            Material sunMat = RuntimeKit.Lit("SunMat", new Color(1f, 0.9f, 0.65f), 0f, 0.1f, new Color(3f, 2.4f, 1.4f)); // Светящийся материал диска.
            GameObject sunDisc = RuntimeKit.Primitive(PrimitiveType.Sphere, "SunDisc", _lightingRoot, sunDir * 12500f, Vector3.one * 520f, sunMat, 0, false); // Диск Солнца (радиус ~260 м на 12,5 км) — синхронно со светом.
            sunDisc.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; // Солнце не должно ловить тени.
            // --- Земля: сфера с текстурой NASA Blue Marble (public domain) ---
            // Земля — слева-сверху по курсу, чтобы быть видимой в начале игры и не сливаться с Солнцем.
            Vector3 earthDir = new Vector3(-0.38f, 0.30f, 0.65f).normalized; // Примерно 22° над горизонтом слева по курсу — хорошо видна на старте.
            Texture2D earthTex = Resources.Load<Texture2D>("Prototype/earth_albedo"); // Текстура Земли.
            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit"); // Unlit-шейдер, чтобы Земля всегда была яркой.
            Material earthMat = unlitShader != null ? new Material(unlitShader) : new Material(sunMat); // Материал Земли.
            if (earthTex != null && earthMat.HasProperty("_BaseMap")) earthMat.SetTexture("_BaseMap", earthTex); // Назначаем текстуру.
            if (earthTex != null && earthMat.HasProperty("_MainTex")) earthMat.SetTexture("_MainTex", earthTex); // Запасное свойство.
            if (earthMat.HasProperty("_BaseColor")) earthMat.SetColor("_BaseColor", Color.white); // Белый цвет.
            earthMat.name = "EarthMat"; // Имя материала.
            GameObject earth = RuntimeKit.Primitive(PrimitiveType.Sphere, "Earth", _skyRoot, earthDir * 7600f, Vector3.one * 760f, earthMat, 0, false); // Сфера радиусом 380 м на 7,6 км.
            earth.transform.rotation = Quaternion.Euler(12f, 40f, -18f); // Поворачиваем текстуру, чтобы был виден красивый ракурс.
            earth.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; // Без теней.
            // --- Другие планеты: низкополигональные цветные шары, медленно плывущие в небе ---
            AddPlanet("Марс", new Color(0.78f, 0.36f, 0.22f), new Vector3(-0.55f, 0.38f, 0.62f), 10400f, 210f, false); // Красная планета.
            AddPlanet("Юпитер", new Color(0.82f, 0.69f, 0.52f), new Vector3(0.62f, 0.55f, 0.38f), 11800f, 320f, false); // Кремовый гигант.
            AddPlanet("Сатурн", new Color(0.86f, 0.76f, 0.55f), new Vector3(-0.22f, 0.68f, -0.68f), 12600f, 260f, true); // С кольцом.
            AddPlanet("Венера", new Color(0.92f, 0.78f, 0.48f), new Vector3(0.25f, 0.35f, 0.9f), 9800f, 160f, false); // Жёлтая планета.
            AddPlanet("Меркурий", new Color(0.6f, 0.58f, 0.55f), new Vector3(-0.8f, 0.25f, -0.25f), 11200f, 120f, false); // Серый маленький мир.
            BuildFantasySky(); // Гигантская планета с кольцами и цветные туманности на горизонте.
            // --- Earthshine: слабая синеватая подсветка с направления Земли ---
            GameObject fillGo = new GameObject("Earthshine"); // Объект заполняющего света.
            fillGo.transform.SetParent(_lightingRoot, false); // v0.46: статичный контейнер света (не вращается с небом).
            fillGo.transform.localPosition = Vector3.zero; // В начале координат.
            fillGo.transform.rotation = Quaternion.LookRotation(-earthDir, Vector3.up); // Свет от Земли.
            Light fill = fillGo.AddComponent<Light>(); // Компонент.
            fill.type = LightType.Directional; // Направленный.
            fill.color = _baseFillColor; // Слабая холодная контровая подсветка с ночной стороны (в бурю LunarStormManager/ApplyStormLighting переводит её в песчаный тон).
            fill.intensity = 0.06f; // Плоский залив убран: только лёгкий контровой свет, объём дают длинные тени низкого солнца.
            fill.shadows = LightShadows.None; // Без теней.
            _fillLight = fill; _baseFillIntensity = fill.intensity; // Запоминаем заполняющий свет.
            EnsureSingleMainDirectionalLight(); // v0.46: строго один основной Directional Light с тенями; дубли от старой генерации удаляются.
            // Направление взгляда игрока при старте будет вдоль дороги; Земля специально размещена в той же части неба.
        }

        // v0.46: гарантирует строго один основной Directional Light с тенями (SunLight); Earthshine остаётся без теней;
        // любые другие активные Directional Light (от старой генерации/сцены/меню) отключаются и удаляются.
        void EnsureSingleMainDirectionalLight()
        {
            if (_sunLight == null) return; // Солнце ещё не создано.
            _sunLight.enabled = true; _sunLight.shadows = LightShadows.Soft; _sunLight.transform.rotation = _sunBaseRotation; // Основной свет активен и стабилен.
            if (_fillLight != null) { _fillLight.shadows = LightShadows.None; _fillLight.shadowStrength = 0f; } // Контровой свет без теней.
            Light[] all = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None); // Все источники (включая выключенные).
            int removed = 0; // Сколько дублей убрано.
            for (int i = 0; i < all.Length; i++)
            {
                Light l = all[i]; if (l == null || l == _sunLight || l == _fillLight) continue; // Свои светила пропускаем.
                if (l.type != LightType.Directional) continue; // Только направленные.
                l.enabled = false; if (l.gameObject != null && l.gameObject != gameObject) Object.Destroy(l.gameObject); else Object.Destroy(l); removed++; DuplicateDirectionalLightsRemoved++; // Лишний Directional Light удаляется вместе с объектом-дублём (URP UniversalAdditionalLightData зависит от Light).
            }
            Debug.Log($"[LunarVan] Directional lights: main=SunLight (shadows Soft, fixed rotation), fill={( _fillLight != null ? "Earthshine (no shadows)" : "none")}, duplicatesRemoved={removed}"); // Лог.
        }

        // Атмосферная дымка у горизонта: огромная сфера вокруг камеры с градиентом от цвета тумана к прозрачному звёздному небу.
        void BuildHorizonHaze()
        {
            if (transform.Find("HorizonHaze") != null) return; // Уже создана (небо строится один раз).
            Shader sh = Shader.Find("LunarVan/HorizonHaze"); if (sh == null) return; // Шейдер не найден — работаем без дымки.
            Material mat = new Material(sh) { name = "HorizonHazeMat", renderQueue = 3020 }; // Материал дымки (после непрозрачных объектов).
            mat.SetColor("_Color", LunarStormManager.CalmFogColor); mat.SetFloat("_HorizonAlpha", 0.84f); mat.SetFloat("_FadeStart", 0f); mat.SetFloat("_FadeEnd", 0.34f); // v1.13: мягкая дымка у горизонта (~20°) — планеты и кольца на горизонте хорошо читаются с вершины 2500 м.ымка становится плотной песчаной и поднимается выше.
            const float radius = 6200f; // Внутри дальних плоскостей камер (16000), но за пределами тумана и большинства гор.
            GameObject go = RuntimeKit.Primitive(PrimitiveType.Sphere, "HorizonHaze", transform, Vector3.zero, Vector3.one * (radius * 2f), mat, 0, false); // Сфера-купол (без коллайдера).
            Renderer r = go.GetComponent<Renderer>(); if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; } // Без теней.
            HorizonHaze hz = go.AddComponent<HorizonHaze>(); hz.HorizonAlpha = 0.84f; hz.FadeEnd = 0.34f; hz.Initialize(mat); // Слежение за камерой и цветом тумана (v1.13: прозрачнее у горизонта).
        }

        // v0.57: купол непроглядной мглы бури вокруг основной камеры. На пике рисуется поверх неба/дальних планет и
        // заливает фон цветом RenderSettings.fogColor — яркий горизонт/звёзды/планеты не просвечивают сквозь туман.
        void BuildStormFogDome()
        {
            if (transform.Find("StormFogDome") != null) return; // Уже создан (небо строится один раз).
            Shader sh = Shader.Find("LunarVan/StormFogDome"); if (sh == null) return; // Шейдер не найден — остаётся плотный RenderSettings.fog.
            Material mat = new Material(sh) { name = "StormFogDomeMat", renderQueue = 2500 }; // После непрозрачных объектов, до прозрачных частиц.
            mat.SetColor("_Color", LunarStormManager.StormFogColorPeak); mat.SetFloat("_Alpha", 0f); // Стартует невидимым (спокойная погода).
            const float radius = 1400f; // Больше дальности видимости бури и дальности радара (22 м), меньше дальней плоскости камер (16000).
            GameObject go = RuntimeKit.Primitive(PrimitiveType.Sphere, "StormFogDome", transform, Vector3.zero, Vector3.one * (radius * 2f), mat, 0, false); // Сфера-купол без коллайдера.
            Renderer r = go.GetComponent<Renderer>(); if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.enabled = false; } // Без теней; включается только в бурю.
            FogDome = go.AddComponent<StormFogDome>(); FogDome.Radius = radius; FogDome.Initialize(this, mat); // Следит за камерой и цветом тумана.
        }

        // Направление стартовой точки (совпадает с BuildRoute в PlanetTerrain).
        static Vector3 PlanetStartDir()
        {
            return new Vector3(0.45f, 0.22f, 0.86f).normalized; // Та же стартовая точка, что в PlanetTerrain.BuildRoute.
        }

        // Фантазийное небо: гигантская полосатая планета с кольцами и три цветные туманности на горизонте.
        void BuildFantasySky()
        {
            // --- Гигантская планета с кольцами (справа-внизу у горизонта, хорошо видна со старта) ---
            Vector3 giantDir = new Vector3(0.46f, 0.17f, 0.87f).normalized; // Направление на гигант.
            float gd = 9000f, gr = 520f; // Дистанция и радиус планеты.
            GameObject giant = new GameObject("Sky_GiantRinged"); // Корень планеты.
            giant.transform.SetParent(_skyRoot, false); // В небо.
            giant.transform.position = giantDir * gd; // Позиция на небесной сфере.
            giant.transform.rotation = Quaternion.Euler(16f, 0f, -24f); // Наклон оси и колец.
            Material gBody = RuntimeKit.Lit("SkyGiantBody", new Color(0.55f, 0.42f, 0.88f), 0f, 0.15f, new Color(0.30f, 0.18f, 0.55f)); // Сиренево-фиолетовый газовый гигант.
            GameObject gSphere = RuntimeKit.Primitive(PrimitiveType.Sphere, "Body", giant.transform, Vector3.zero, Vector3.one * (gr * 2f), gBody, 0, false); // Шар планеты.
            gSphere.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; gSphere.GetComponent<Renderer>().receiveShadows = false; // Без теней.
            float d = gr * 2f; // Диаметр планеты в локальных единицах.
            // Цветные полосы-облака (тонкие диски чуть больше сечения шара на своей широте).
            MakeSkyBand(giant.transform, "Band1", 0.30f * gr, d * 1.015f, d * 0.014f, RuntimeKit.Lit("SkyGiantBand1", new Color(0.95f, 0.55f, 0.82f), 0f, 0.15f, new Color(0.42f, 0.20f, 0.36f))); // Розовая полоса.
            MakeSkyBand(giant.transform, "Band2", -0.05f * gr, d * 1.030f, d * 0.016f, RuntimeKit.Lit("SkyGiantBand2", new Color(0.35f, 0.75f, 0.95f), 0f, 0.15f, new Color(0.12f, 0.32f, 0.45f))); // Бирюзовая полоса.
            MakeSkyBand(giant.transform, "Band3", -0.34f * gr, d * 1.012f, d * 0.013f, RuntimeKit.Lit("SkyGiantBand3", new Color(0.90f, 0.78f, 1.0f), 0f, 0.15f, new Color(0.35f, 0.28f, 0.48f))); // Светлая полоса.
            // Кольца: три тонких диска вокруг оси планеты (цилиндр с осью Y лежит в экваториальной плоскости).
            MakeSkyRing(giant.transform, "RingOuter", d * 1.62f, d * 0.010f, RuntimeKit.Lit("SkyGiantRing1", new Color(0.72f, 0.62f, 0.95f), 0f, 0.2f, new Color(0.28f, 0.20f, 0.45f))); // Внешнее кольцо.
            MakeSkyRing(giant.transform, "RingMid", d * 1.40f, d * 0.018f, RuntimeKit.Lit("SkyGiantRing2", new Color(0.55f, 0.85f, 0.98f), 0f, 0.2f, new Color(0.16f, 0.36f, 0.48f))); // Среднее кольцо.
            MakeSkyRing(giant.transform, "RingInner", d * 1.24f, d * 0.009f, RuntimeKit.Lit("SkyGiantRing3", new Color(1.0f, 0.72f, 0.86f), 0f, 0.2f, new Color(0.42f, 0.22f, 0.34f))); // Внутреннее кольцо.
            // v0.77: плоские Quad-туманности удалены — в сборке/ночном небе они отображались розово-сиреневым прямоугольником.
            // В небе остаются только гигантская планета с кольцами, планеты/Земля и солнце без тестовых квадов.
        }

        // Тонкая цветная полоса-облако на планете (диск в экваториальной плоскости на высоте y).
        void MakeSkyBand(Transform parent, string name, float y, float diameter, float thickness, Material mat)
        {
            GameObject band = RuntimeKit.Primitive(PrimitiveType.Cylinder, name, parent, new Vector3(0f, y, 0f), new Vector3(diameter, thickness, diameter), mat, 0, false); // Диск-полоса.
            Renderer r = band.GetComponent<Renderer>(); if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; } // Без теней.
        }

        // Кольцо планеты (плоский цилиндр-диск с осью вдоль локальной Y).
        void MakeSkyRing(Transform parent, string name, float diameter, float thickness, Material mat)
        {
            GameObject ring = RuntimeKit.Primitive(PrimitiveType.Cylinder, name, parent, Vector3.zero, new Vector3(diameter, thickness, diameter), mat, 0, false); // Кольцо.
            Renderer r = ring.GetComponent<Renderer>(); if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; } // Без теней.
        }

        // Добавляет планету в небо: шар с цветом и, при желании, кольцо Сатурна.
        void AddPlanet(string name, Color color, Vector3 dir, float distance, float radius, bool ring)
        {
            Vector3 pos = dir.normalized * distance; // Позиция относительно центра планеты.
            Material mat = RuntimeKit.Lit("SkyPlanet_" + name, color, 0f, 0.15f); // Материал планеты (URP Lit).
            GameObject p = RuntimeKit.Primitive(PrimitiveType.Sphere, "Sky_" + name, _skyRoot, pos, Vector3.one * radius * 2f, mat, 0, false); // Sphere диаметром 2R.
            p.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; // Без теней.
            p.GetComponent<Renderer>().receiveShadows = false; // Без приёма теней.
            if (ring) // Если нужен Сатурн с кольцом.
            {
                Material ringMat = RuntimeKit.Lit("SkyPlanet_Ring", new Color(0.9f, 0.8f, 0.6f), 0.3f, 0.2f); // Материал кольца.
                GameObject r = RuntimeKit.Primitive(PrimitiveType.Cylinder, "Ring", p.transform, Vector3.zero, new Vector3(1.75f, 0.018f, 1.75f), ringMat, 0, false); // Плоское кольцо диаметром ~1,75 радиуса планеты.
                r.transform.localRotation = Quaternion.Euler(68f, 0f, 24f); // Наклоняем кольцо.
                r.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; // Без теней.
            }
        }

        // Строит (или перестраивает) экспедицию на планете с данным сидом.
        void BuildExpedition(int seed, int index)
        {
            seed = FixedMapSeed; // v1.43: статическая карта всегда строится из фиксированного сида (одинаковые координаты и коллизии у всех игроков, без зависимости от сейва/номера экспедиции).
            ExpeditionIndex = index; // Номер экспедиции (влияет только на оттенок/тир/название, не на геометрию).
            CurrentSeed = seed; // Сид (фиксированный).
            ResetStorm(); // На новой планете буря ещё не началась.
            _climbInterceptPlayed = false; // v1.24: на новой планете перехват на серпантине снова доступен.
            if (InterceptRadio != null) InterceptRadio.Stop(); // Старая реплика перехвата не должна звучать на новом мире.
            QuotaCrystalCount = 0; QuotaSampleCount = 0; // v1.24: квота считается заново по текущему инвентарю.
            _finaleTriggered = false; RunCollectedCrystals = 0; RunCollectedSamples = 0; Resonator = null; // v1.25: новая экспедиция — новая антенна и статистика; старая финальная катсцена (если была) пересоздастся.
            if (Finale != null) { Destroy(Finale.gameObject); Finale = null; }
            UI.CloseAllModals(); // Закрываем модалки.
            // Удаляем старый сгенерированный мир.
            if (_worldRoot != null) Destroy(_worldRoot.gameObject); // Старые чанки, дорога, чекпоинты, декор.
            if (Planet != null) Planet.Destroy(); // На всякий случай чистим чанки старой планеты (если ещё живы).
            _worldRoot = new GameObject("GeneratedWorld").transform; // Новый контейнер.
            _worldRoot.SetParent(transform, false); // Дочерний мира.
            // Фантазийная палитра реголита: Луна — лавандово-индиговая, дальше — цветовые вариации биомов.
            Color[] tints = { Color.white, new Color(0.82f, 1.0f, 1.05f), new Color(1.10f, 0.92f, 0.82f), new Color(0.96f, 0.86f, 1.10f) }; // Множители оттенков.
            Color tint = tints[Mathf.Abs(index - 1) % tints.Length]; // Выбираем оттенок.
            _terrainMat = RuntimeKit.Lit($"Terrain_{seed}", Color.white, 0f, 0.10f); // Материал рельефа (цвет — в процедурной текстуре).
            PlanetTerrain.ApplyRegolithTexture(_terrainMat, seed, tint); // Фантазийный реголит: индиговые моря, сиреневые возвышенности, бирюзовые и золотые крупинки.
            _roadMat = RuntimeKit.Lit("RoadMaterial", new Color(0.13f, 0.12f, 0.20f), 0f, 0.30f); // Тёмный фиолетово-базальтовый грунт дороги.
            Planet = new PlanetTerrain(_worldRoot, seed, planetRadius, _terrainMat, _roadMat, routeLength, tint); // v0.27: масштабный Unity Terrain 2000×8000 м (16 тайлов, TerrainCollider, слои реголита) + маршрут, плато, каньоны, кратеры.
            _pickups.Clear(); _droppedByKey.Clear(); _dynamicByKey.Clear(); _shardsByKey.Clear(); _nextDropKey = 0; // Чистим список предметов, ключи выброшенных/осколков.
            _veins.Clear(); _drills.Clear(); // v0.23: чистим жилы и буровые установки (старый мир будет уничтожен).
            _mailboxes.Clear(); // Чистим почтоматы.
            ResetEnvironmentModelStats(); // v0.45: сброс статистики моделей окружения (деревья/жилы/маячки/почтоматы/ящики).
            _checkpointArc.Clear(); _checkpointPos.Clear(); _checkpointTops.Clear(); _checkpointOn.Clear(); // Чистим чекпоинты.
            _lastCheckpoint = 0; // Сбрасываем прогресс.
            // --- Дорога, площадки, разметка, вехи ---
            BuildRoadAndPads(); // Дорога и стартовая/финальная площадки.
            BuildStartSiteAndFootprints(); // Лендер «Орёл», флаг, следы, декор.
            BuildCheckpoints(); // v1.13: 10 чекпоинтов — старт, 3 в долине, подножие, 4 перевала-площадки на серпантине и финиш с большим маяком на вершине.
            BuildSummitStation(); // v1.13: финальная станция эвакуации на вершине — огромный маяк 64 м, ангары, баки, антенны, огни.
            BuildMountainOverlooks(); // v1.09: смотровые площадки на внешних обрывах серпантина (настил, перила, маячок, вид на долину).
            GenerateGroveSites(); // v1.09: рощи больших деревьев (долина, подножие, склоны горы) с полянами у корней для кластеров ресурсов.
            BuildMountainWarningPosts(); // v1.13: редкие предупреждающие вешки с жёлтыми ромбами и янтарными огнями на внешней кромке серпантина.
            BuildRoadsideBeacons(); // Редкие вешки и тусклые аварийные маячки вдоль колеи (в долине).
            BuildSatelliteAndCapsule(); // Обломок спутника и сеть почтоматов с письмами на чекпоинтах.
            BuildPickups(); // v1.09: редкие одиночные находки вдоль дороги (в 3–4 раза реже) + плотные кластеры ресурсов у обломков зондов, маяков, смотровых площадок и корней рощ.
            BuildSidePois(); // Боковые POI в 50–150 м от колеи: обломки зондов, буровые, гроты, контейнеры (без собственного лута — кластеры спавнит BuildPickups).
            BuildSceneryProps(); // Камни, ровер, генератор (Kenney).
            BuildFantasyProps(); // Светящиеся кристаллы, необычные скалы-шпили и монолиты вдоль трассы.
            BuildAlienFlora(); // Инопланетная флора вдоль обочин (чистый визуал: плотность/дальность зависят от качества, коллайдеров нет).
            BuildBiomeEnvironment(); // Четыре биома (лес, руины, разломы, гейзеры) и лендмарки на переходах; LODGroup/instancing/Static.
            AttachPendingGrottos(); // Кристальные гроты боковых лут-зон становятся добываемыми жилами (в конце списка, после полей и кластеров).
            BuildWorldDressing(); // Шаг 3: сотни 3D-объектов по всей карте (скалы, деревья, кристаллы, кусты, индустриальные опоры/трубы/маячки, обломки) с GPU Instancing и LODGroup.
            BuildEnvironmentModels(); // v0.45: точечная подмена визуала деревьев/друз/маячков/почтоматов/ящиков на стилизованные FBX-модели (коллайдеры/свет/DecorTag/имя сохраняются).
            BuildVistaAndCarpet(); // v0.65: архитектура трассы (арки/тоннели/ущелья/мосты), дальние ориентиры и плотный ковёр флоры/камней/хлама вокруг дороги.
            BuildWorldOptimizations(); // Шаг 4: GPU Instancing на всех материалах мира, LODGroup для всего крупного декора/конструкций, Static, Occlusion Area и простые коллайдеры.
            // --- Ставим фургон и игрока ---
            int finalIdx = Planet.RoutePoints.Length - 1; // Индекс финальной точки.
            Vector3 padP = Planet.RoutePoints[finalIdx]; // Точка финиша в плане.
            _padCenter = new Vector3(padP.x, Planet.RouteRadii[finalIdx] + 0.14f, padP.z); // Центр финальной площадки на плоской Луне.
            _padUp = Vector3.up; // Нормаль плоскости.
            Vector3 startP = Planet.RoutePoints[0]; // Старт в плане.
            Vector3 startPos = new Vector3(startP.x, Planet.RouteRadii[0] + 0.08f, startP.z); // Стартовая точка на дороге.
            Vector3 fwdStart = RoadForwardAt(3f); // Направление дороги на старте.
            GraphicsPolish.CreateProbe(_worldRoot, "ReflectionProbe_StartPad", new Vector3(startPos.x, startPos.y + 3.4f, startPos.z), new Vector3(46f, 20f, 46f), false, false, 0.9f); // v0.59: внешняя проба отражений на стартовой площадке (небо/рельеф/броневик).
            // Фургон паркуем на правой обочине в 14 метрах от старта (смещение 4,3 м вправо от дороги).
            Vector3 vanGround = Planet.RoutePointAt(14f, 4.3f); // Точка на грунте справа от дороги.
            Vector3 vanPos = vanGround + Vector3.up * 0.12f; // Чуть выше грунта.
            Vector3 vanDir = Vector3.up; // Верх фургона — мировая вертикаль.
            Vector3 vanFwd = RoadForwardAt(16f); // Смотрит вдоль дороги.
            bool coopNet = CoopNetwork.IsCoopActive && CoopNetwork.Manager != null && CoopNetwork.Manager.IsListening; // v1.42: активная сетевая кооп-сессия.
            if (coopNet) // Сетевой броневик: единый NetworkObject с NetworkTransform/NetworkVariable для хоста и всех клиентов.
            {
                if (CoopNetwork.VanSync == null && CoopNetwork.IsHost) CoopNetwork.EnsureNetworkVanSpawned(); // Страховка: хост спавнит корень, если ещё не сделал.
                VanNetworkSync vanNet = CoopNetwork.VanSync; // Текущий сетевой броневик (DontDestroyOnLoad).
                if (vanNet != null)
                {
                    GameObject vanRoot = vanNet.gameObject; // Сетевой корень (переживает перезапуск экспедиции).
                    VanRig existing = vanRoot.GetComponent<VanRig>(); // Визуал/физика уже собраны (повторный запуск после перезапуска сцены)?
                    if (existing == null) // Первый запуск: собираем VanRig на сетевом корне (компоненты NetworkObject/ClientNetworkTransform/VanNetworkSync уже есть).
                    {
                        Van = VanRig.CreateOn(vanRoot, this, vanPos, vanDir, vanFwd); // Сборка на сетевом объекте.
                        vanNet.BindVan(Van); // Привязка NetworkVariable/сетевых обработчиков к собранному броневику.
                        Van.Teleport(vanPos, vanDir, vanFwd); // Фиксируем стартовую позицию (на сервере — через NetworkTransform.Teleport).
                    }
                    else // Перезапуск экспедиции/повторный вход в сцену — переиспользуем собранный броневик.
                    {
                        Van = existing; // Ссылка на броневик.
                        Van.World = this; // Новый мир.
                        Van.PrepareForNewExpedition(); // Сброс локальных систем (питание/шторки/радио/радар/форс/гудок).
                        if (vanNet.Van != Van) vanNet.BindVan(Van); else vanNet.ApplyAllToVan(true); // Перепривязка/применение серверного состояния.
                        Van.Teleport(vanPos, vanDir, vanFwd); // Перенос в новую стартовую точку (сервер синхронизирует NetworkTransform).
                    }
                    Van.FuelLoaded = false; // На новой планете топливо нужно добыть заново.
                    Van.TrySetSideDoor(true); // Дверь закрыта (на клиенте состояние придёт/уже пришло NetworkVariable).
                }
                else if (Van == null) // Крайний фолбэк (сеть без сетевого префаба): локальный фургон, чтобы мир не остался без машины.
                {
                    Van = VanRig.Create(_actorsRoot, this, vanPos, vanDir, vanFwd); // Локальный.
                    Van.FuelLoaded = false; Van.TrySetSideDoor(true);
                }
            }
            else if (Van == null) // Одиночная игра/вне сети — первый запуск, создаём фургон.
            {
                Van = VanRig.Create(_actorsRoot, this, vanPos, vanDir, vanFwd); // Создаём.
                Van.FuelLoaded = false; // На новой планете топливо нужно добыть заново.
                Van.TrySetSideDoor(true); // Дверь закрыта.
            }
            else // Соло-перелёт — переносим существующий фургон.
            {
                Van.Teleport(vanPos, vanDir, vanFwd); // Ставим в новую точку.
                Van.FuelLoaded = false; // Бак пуст после перелёта.
                Van.TrySetSideDoor(true); // Дверь закрыта.
            }
            // Игрок появляется на дороге в 8 метрах от стартовой площадки, лицом вдоль дороги к фургону и перевалу.
            int spawnIdx = RouteIndex(8f); // Индекс точки маршрута.
            Vector3 spawnP = Planet.RoutePoints[spawnIdx]; // Точка появления в плане.
            Vector3 spawnDir = Vector3.up; // Нормаль плоскости.
            Vector3 spawnPos = new Vector3(spawnP.x, Planet.RouteRadii[spawnIdx] + 0.08f, spawnP.z); // Ноги на дороге.
            Vector3 spawnFwd = RoadForwardAt(10f); // Взгляд вдоль дороги.
            if (Player == null) // Первый запуск — создаём игрока.
            {
                Player = PlayerRig.Create(_actorsRoot, this, Inventory); // Создаём.
            }
            Player.Van = Van; // Даём игроку ссылку на фургон.
            UI.Player = Player; // UI получает доступ к экипировке, кислороду и фильтру (окно рюкзака/подсказки).
            Player.SpawnAt(spawnPos, spawnDir, spawnFwd); // Ставим на дорогу.
            // Синхронно строим чанки вокруг старта, чтобы игрок и фургон стояли на земле.
            Planet.Refresh(spawnPos); // Первичная потоковая генерация.
            // Активируем стартовый чекпоинт (0) сразу.
            ActivateCheckpoint(0, true); // Без всплывающего сообщения? С сообщением — красиво.
            if (!_deferExpeditionTitle) ShowExpeditionTitle(); // v1.23: при вступлении титр покажет WakeUpCutscene после микрокатсцены.
            UI.Toast("Соберите научную квоту (10 кристаллов и 5 проб грунта/ресурсов) и доберитесь до главного маяка-резонатора на вершине Горы.", 6f); // v1.24: стартовая подсказка с целью экспедиции.
            if (Quality != null) Quality.OnWorldRebuilt(_worldRoot); // После перелёта/пересоздания мира заново регистрируем декор и применяем пресет качества.
            BuildOcean(); // v1.16: бескрайний океан вокруг острова (вода до горизонта, пена у берега, отражения) — под _worldRoot, пересоздаётся с миром.
            if (Death != null) Death.OnWorldRebuilt(); // v1.15: новая экспедиция/перелёт — скрываем экран поражения и выключаем наблюдателя.
            WorldLayoutHash = ComputeStaticLayoutHash(); // v1.43: фиксируем хэш раскладки статической карты для сверки хоста и клиентов.
            Debug.Log($"[LunarVan] Static map layout: version={StaticLayoutVersion}, seed={FixedMapSeed}, hash={WorldLayoutHash}, staticPickups={_pickups.Count}"); // Лог детерминированной раскладки.
        }

        // v1.43: детерминированный хэш статической геометрии/расстановки (имена + мировые позиции/повороты всех объектов GeneratedWorld).
        // Не зависит от UnityEngine.Random и строкового GetHashCode (FNV-1a по символам) — одинаков у хоста и всех клиентов.
        int ComputeStaticLayoutHash()
        {
            if (_worldRoot == null) return 0; // Нет мира.
            int h = unchecked((int)2166136261u); // FNV offset.
            h = unchecked(h * 16777619 ^ StaticLayoutVersion.Length); // Версия раскладки.
            Transform[] all = _worldRoot.GetComponentsInChildren<Transform>(true); // Все объекты сгенерированного мира.
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i]; if (t == null) continue; // Защита.
                string n = t.name; // Имя.
                for (int c = 0; c < n.Length; c++) { h = unchecked(h ^ n[c]); h = unchecked(h * 16777619); } // Стабильный хэш имени.
                Vector3 p = t.position; Quaternion q = t.rotation; // Мировые позиция/поворот.
                h = unchecked(h ^ Mathf.RoundToInt(p.x * 100f)); h = unchecked(h * 16777619); // X.
                h = unchecked(h ^ Mathf.RoundToInt(p.y * 100f)); h = unchecked(h * 16777619); // Y.
                h = unchecked(h ^ Mathf.RoundToInt(p.z * 100f)); h = unchecked(h * 16777619); // Z.
                h = unchecked(h ^ Mathf.RoundToInt(q.x * 1000f)); h = unchecked(h * 16777619); // QX.
                h = unchecked(h ^ Mathf.RoundToInt(q.y * 1000f)); h = unchecked(h * 16777619); // QY.
                h = unchecked(h ^ Mathf.RoundToInt(q.z * 1000f)); h = unchecked(h * 16777619); // QZ.
                h = unchecked(h ^ Mathf.RoundToInt(q.w * 1000f)); h = unchecked(h * 16777619); // QW.
            }
            return h; // Готово.
        }

        // v1.16: строит водную гладь океана (60×60 км, уровень −20 м) с URP-шейдером, Normal Map ряби и маской берега по высотам Terrain.
        void BuildOcean()
        {
            if (_worldRoot == null || Planet == null) return; // Мир не готов.
            Ocean = OceanWater.Create(_worldRoot, Planet); // Создаём океан (старый уничтожается вместе с _worldRoot).
        }

        // Возвращает индекс точки маршрута по расстоянию s (с ограничением).
        int RouteIndex(float s) => Planet.RouteIndex(s); // Шаг точек маршрута — 4 м, индекс ограничен.

        // Единичное направление «вперёд» вдоль дороги в точке s (в плоскости XZ).
        Vector3 RoadForwardAt(float s) => Planet.RouteForwardAt(s); // Делегируем плоской планете.

        // Единичное направление «вправо» вдоль дороги в точке s.
        Vector3 RoadRightAt(float s) => Planet.RouteRightAt(s); // Up × Forward = Right.

        // Мировая точка на грунте со смещением lateral метров вправо от дороги в точке s.
        Vector3 RouteOffsetDir(float s, float lateralMeters) => Planet.RoutePointAt(s, lateralMeters); // Точка на поверхности с учётом рельефа.

        // Создаёт поверхностный фрейм (позиция на рельефе + ориентация по вертикали) для установки объектов.
        // groundPos — приблизительная мировая точка (важны X и Z); высота Y берётся из рельефа + lift.
        Transform MakeSurfaceFrame(string name, Vector3 groundPos, Vector3 forward, Transform parent, float lift = 0f)
        {
            Vector3 up = Vector3.up; // Нормаль плоской Луны.
            Vector3 fwd = LunarMath.Tangent(forward, up).normalized; // Перед в горизонтальной плоскости.
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward; // Защита от вырождения.
            Vector3 pos = new Vector3(groundPos.x, Planet.SurfaceHeight(groundPos.x, groundPos.z) + lift, groundPos.z); // Точка на рельефе с подъёмом.
            Transform frame = RuntimeKit.Child(name, parent, pos, Quaternion.LookRotation(fwd, up)); // Создаём и ориентируем.
            frame.position = pos; // Явно ставим мировую позицию.
            return frame; // Возвращаем.
        }

        // Строит дорожное полотно, разметку, стартовую и финальную площадки на плоской Луне.
        void BuildRoadAndPads()
        {
            // Основная колея больше НЕ рисуется яркой отдельной лентой: она мягко впекается в текстуру-альфамапу рельефа
            // (пыльная полузанесённая колея с рутсами, PlanetTerrain.BuildChunkAlbedo / BlendAlphamap) — без резких границ и Z-fighting.
            // --- Стартовая площадка ---
            Vector3 startUp = Vector3.up; // Нормаль старта.
            Vector3 sP = Planet.RoutePoints[0]; // Старт в плане.
            Vector3 startPos = new Vector3(sP.x, Planet.RouteRadii[0] + 0.11f, sP.z); // Центр стартовой площадки.
            Transform startPad = RuntimeKit.Child("StartPad", _worldRoot, startPos, Quaternion.LookRotation(RoadForwardAt(1f), startUp)); // Фрейм площадки.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PadBase", startPad, Vector3.zero, new Vector3(16f, 0.05f, 16f), RuntimeKit.Lit("PadMat", new Color(0.13f, 0.15f, 0.19f), 0.25f, 0.32f), Layers.Terrain, false); // Тёмный базальт (радиус 8 м).
            BuildPadRing(startPad, 5.8f, 20, 0.065f); // Ледяная пунктирная кольцевая разметка.
            AddMetalPlatformTrigger(startPad, 15f, 0.08f); // Металлическая площадка: шаги по ней звучат как по металлу.
            // --- Финальная площадка ---
            int last = Planet.RoutePoints.Length - 1; // Последняя точка.
            Vector3 endUp = Vector3.up; // Нормаль финала.
            Vector3 eP = Planet.RoutePoints[last]; // Финиш в плане.
            Vector3 endPos = new Vector3(eP.x, Planet.RouteRadii[last] + 0.12f, eP.z); // Центр финальной площадки.
            Transform endPad = RuntimeKit.Child("LaunchPad", _worldRoot, endPos, Quaternion.LookRotation(RoadForwardAt(Planet.RouteActualLength), endUp)); // Фрейм финальной площадки.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PadBase", endPad, Vector3.zero, new Vector3(26f, 0.07f, 26f), RuntimeKit.Lit("PadMat", new Color(0.13f, 0.15f, 0.19f), 0.25f, 0.32f), Layers.Terrain, false); // Большая площадка под взлёт (радиус 13 м).
            BuildPadRing(endPad, 9.6f, 28, 0.085f); // Внешнее пунктирное кольцо.
            BuildPadRing(endPad, 4.2f, 14, 0.085f); // Внутреннее кольцо.
            Material padMarker = RuntimeKit.Lit("PadMarker", new Color(0.80f, 0.92f, 1f), 0f, 0.2f, new Color(0.25f, 0.45f, 0.55f)); // Светлая холодная разметка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "PadArrowStem", endPad, new Vector3(0f, 0.095f, 1.4f), new Vector3(0.42f, 0.025f, 2.0f), padMarker, Layers.Terrain, false); // Стержень стрелки взлёта.
            RuntimeKit.Primitive(PrimitiveType.Cube, "PadArrowL", endPad, new Vector3(-0.42f, 0.095f, 2.45f), new Vector3(0.42f, 0.025f, 1.1f), padMarker, Layers.Terrain, false, 0.2f, new Vector3(0f, 42f, 0f)); // Левая часть острия.
            RuntimeKit.Primitive(PrimitiveType.Cube, "PadArrowR", endPad, new Vector3(0.42f, 0.095f, 2.45f), new Vector3(0.42f, 0.025f, 1.1f), padMarker, Layers.Terrain, false, 0.2f, new Vector3(0f, -42f, 0f)); // Правая часть острия
            AddMetalPlatformTrigger(endPad, 20f, 0.10f); // Финальная площадка — металлическая поверхность для шагов..
            _padCenter = endPos; _padUp = endUp; // Запоминаем центр и нормаль для проверок запуска.
        }

        // Добавляет на промышленную площадку тонкий триггер (слой Step), чтобы FootstepSystem определял металлическую поверхность.
        void AddMetalPlatformTrigger(Transform pad, float size, float y)
        {
            GameObject go = new GameObject("MetalPlatformTrigger"); // Объект-триггер.
            go.transform.SetParent(pad, false); // Дочерний площадке.
            go.transform.localPosition = new Vector3(0f, y, 0f); // Чуть выше поверхности площадки.
            go.layer = Layers.Step; // Слой металлических поверхностей/ступеней.
            BoxCollider bc = go.AddComponent<BoxCollider>(); // Коробка-триггер.
            bc.isTrigger = true; bc.center = Vector3.zero; bc.size = new Vector3(size, 0.06f, size); // Габариты площадки.
        }

        // Рисует пунктирное кольцо из оранжевых сегментов на площадке (разметка, не залитая оранжевым кругом).
        void BuildPadRing(Transform parent, float radius, int segments, float y)
        {
            Material orange = RuntimeKit.Lit("PadIce", new Color(0.45f, 0.80f, 0.95f), 0.05f, 0.3f, new Color(0.18f, 0.5f, 0.7f)); // Ледяная светящаяся разметка (лунная станция).
            float step = 360f / segments; // Угол между сегментами.
            for (int i = 0; i < segments; i++) // По сегментам кольца.
            {
                float a = i * step * Mathf.Deg2Rad; // Угол сегмента в радианах.
                Vector3 pos = new Vector3(Mathf.Sin(a) * radius, y, Mathf.Cos(a) * radius); // Точка на окружности (XZ-плоскость фрейма).
                RuntimeKit.Primitive(PrimitiveType.Cube, "RingSeg" + i, parent, pos, new Vector3(0.95f, 0.025f, 0.28f), orange, Layers.Terrain, false, 0.2f, new Vector3(0f, a * Mathf.Rad2Deg, 0f)); // Сегмент, повёрнутый по касательной.
            }
        }

        // Строит стартовую площадку «Тишина-11»: лендер «Орёл», флаг, табличку, ровер, ящики, следы к фургону.
        void BuildStartSiteAndFootprints()
        {
            float startS = 1.5f; // Чуть впереди старта.
            Vector3 dir = RouteOffsetDir(startS, -9f); // Слева от дороги.
            Vector3 fwd = RoadForwardAt(startS); // Вдоль дороги.
            Transform site = MakeSurfaceFrame("ApolloSite", dir, fwd, _worldRoot); // Фрейм площадки.
            Material gold = RuntimeKit.Lit("LanderGold", new Color(0.82f, 0.62f, 0.24f), 0.55f, 0.35f); // Золотистая фольга.
            Material grey = RuntimeKit.Lit("LanderGrey", new Color(0.68f, 0.69f, 0.70f), 0.35f, 0.3f); // Светлый металл.
            Material dark = RuntimeKit.Lit("LanderDark", new Color(0.12f, 0.13f, 0.15f), 0.3f, 0.3f); // Тёмный металл.
            // Посадочная ступень «Орла»: восьмигранная тумба + верхняя кабина + опоры.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "DescentStage", site, new Vector3(0f, 1.35f, 0f), new Vector3(4.4f, 0.9f, 4.4f), gold, Layers.Prop, false, 0.35f, new Vector3(0f, 22.5f, 0f)); // Нижняя ступень.
            RuntimeKit.Primitive(PrimitiveType.Cube, "AscentStage", site, new Vector3(0f, 3.1f, 0f), new Vector3(2.5f, 1.9f, 2.7f), grey, Layers.Prop, false); // Верхняя кабина.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WindowL", site, new Vector3(-1.26f, 3.25f, 0.45f), new Vector3(0.04f, 0.5f, 0.7f), dark, Layers.Prop, false, 0.2f, new Vector3(0f, 0f, -18f)); // Левое окно.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WindowR", site, new Vector3(1.26f, 3.25f, 0.45f), new Vector3(0.04f, 0.5f, 0.7f), dark, Layers.Prop, false, 0.2f, new Vector3(0f, 0f, 18f)); // Правое окно.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DockingPort", site, new Vector3(0f, 4.1f, 0f), new Vector3(1.1f, 0.25f, 1.1f), grey, Layers.Prop, false); // Стыковочный узел сверху.
            for (int i = 0; i < 4; i++) // Четыре опоры.
            {
                float a = (45f + i * 90f) * Mathf.Deg2Rad; // Угол опоры.
                Vector3 p = new Vector3(Mathf.Cos(a) * 2.8f, 0.75f, Mathf.Sin(a) * 2.8f); // Точка опоры.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Leg" + i, site, p, new Vector3(0.14f, 1.8f, 0.14f), grey, Layers.Prop, false, 0.3f, new Vector3(Mathf.Sin(a) * 32f, 0f, -Mathf.Cos(a) * 32f)); // Наклонная стойка.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Foot" + i, site, new Vector3(Mathf.Cos(a) * 3.35f, 0.06f, Mathf.Sin(a) * 3.35f), new Vector3(1.1f, 0.05f, 1.1f), grey, Layers.Prop, false); // Пятка опоры.
            }
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "EngineBell", site, new Vector3(0f, 0.62f, 0f), new Vector3(1.4f, 0.3f, 1.4f), dark, Layers.Prop, false); // Сопло.
            // Флаг экспедиции на стойке.
            Transform flag = RuntimeKit.Child("Flag", site, new Vector3(3.2f, 0f, 2.0f), Quaternion.Euler(0f, -20f, 0f)); // Фрейм флага.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Pole", flag, new Vector3(0f, 1.65f, 0f), new Vector3(0.07f, 1.65f, 0.07f), grey, Layers.Prop, false); // Стойка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Cloth", flag, new Vector3(0.65f, 2.85f, 0f), new Vector3(1.3f, 0.78f, 0.025f), RuntimeKit.Lit("FlagBlue", new Color(0.16f, 0.45f, 0.78f), 0f, 0.2f), Layers.Prop, false, 0.2f, new Vector3(0f, 0f, -3f)); // Оранжевое полотнище.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ClothStripe", flag, new Vector3(0.65f, 2.85f, -0.02f), new Vector3(1.3f, 0.14f, 0.01f), RuntimeKit.Lit("FlagWhite", new Color(0.86f, 0.91f, 0.95f), 0f, 0.2f), Layers.Prop, false, 0.2f, new Vector3(0f, 0f, -3f)); // Кремовая полоса.
            // Табличка-парафраз на подставке.
            Transform plaque = RuntimeKit.Child("Plaque", site, new Vector3(-1.4f, 0f, 3.4f), Quaternion.Euler(-55f, 0f, 0f)); // Наклонённая табличка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Plate", plaque, new Vector3(0f, 1.2f, 0f), new Vector3(1.5f, 0.8f, 0.06f), gold, Layers.Prop, false); // Металлическая пластина.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Stand", plaque, new Vector3(0f, 0.45f, 0f), new Vector3(0.16f, 1.0f, 0.16f), dark, Layers.Prop, false); // Стойка.
            // Старый ровер и ящики Kenney (CC0).
            Vector3 roverDir = RouteOffsetDir(startS + 3f, -6.5f); // Справа от лендера, ближе к дороге.
            AddDecorTag(site.gameObject, 1, 1.0f, 1f); // Лендер и площадка — крупный статичный декор (LOD/окклюзия по качеству).
            AddSolidCapsule(site, new Vector3(0f, 2.2f, 0f), 2.5f, 5.0f); // Простой коллайдер лендера (капсула) — не меняется от качества.
            Transform roverFrame = MakeSurfaceFrame("RoverFrame", roverDir, RoadForwardAt(startS + 3f), _worldRoot); // Фрейм ровера.
            AddDecorTag(roverFrame.gameObject, 0, 1.2f, 1f); // Ровер — мелкий декор.
            AddSolidBox(roverFrame, new Vector3(0f, 0.6f, 0f), new Vector3(2.2f, 1.2f, 1.8f)); // Простой коллайдер ровера (коробка).
            RuntimeKit.Kenney("SpaceKit", "rover", roverFrame, new Vector3(0f, 0.05f, 0f), 1.6f, Quaternion.Euler(0f, 120f, 0f)); // Ровер Kenney.
            RuntimeKit.Kenney("SpaceKit", "barrel", site, new Vector3(-3.0f, 0.15f, 1.9f), 0.9f, Quaternion.Euler(0f, 30f, 0f)); // Бочка.
            RuntimeKit.Kenney("SpaceKit", "barrels", site, new Vector3(-3.7f, 0.15f, 1.2f), 0.9f, Quaternion.Euler(0f, -15f, 0f)); // Группа бочек.
            RuntimeKit.Kenney("SpaceKit", "craft_cargoA", site, new Vector3(2.1f, 0.15f, -2.0f), 1.3f, Quaternion.Euler(0f, 60f, 0f)); // Грузовой контейнер.
            // Следы «след в след» от лендера к фургону: статичные тёмные вдавленные прямоугольники.
            Material printMat = RuntimeKit.Lit("BootPrint", new Color(0.12f, 0.12f, 0.14f), 0f, 0.05f); // Тёмные следы.
            Vector3 landerWorld = site.position; // Мировая точка лендера (на поверхности).
            Vector3 vanWorld = RouteOffsetDir(11.0f, 5.6f); // Точка на грунте у боковой двери большого фургона.
            for (int i = 0; i < 16; i++) // 16 следов.
            {
                float f = (i + 0.5f) / 16f; // Прогресс от лендера к фургону.
                Vector3 p = Vector3.Lerp(landerWorld, vanWorld, f); // Точка на прямой в плане.
                Vector3 sd = Vector3.up; // Нормаль плоской Луны.
                Vector3 sf = vanWorld - landerWorld; sf.y = 0f; sf = sf.normalized; // Горизонтальное направление шага.
                Vector3 walkPos = new Vector3(p.x, Planet.SurfaceHeight(p.x, p.z) + 0.045f, p.z); // На поверхности.
                Vector3 side = Vector3.Cross(sd, sf) * (i % 2 == 0 ? 0.16f : -0.16f); // Чередуем левую/правую ногу.
                Transform footprint = RuntimeKit.Child("Footprint" + i, _worldRoot, walkPos + side, Quaternion.LookRotation(sf, sd)); // Ориентируем по ходу.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Print", footprint, Vector3.zero, new Vector3(0.16f, 0.025f, 0.36f), printMat, Layers.Terrain, false); // Сам след.
            }
        }

        // v1.13: редкие предупреждающие вешки на внешней кромке серпантина (каждые ~96 м): полосатая стойка, жёлтый ромб-отражатель,
        // янтарный огонёк; не ставятся у чекпоинтов, мостов и смотровых площадок. Без коллайдеров — только визуальные ориентиры над обрывом.
        public int MountainWarningPosts { get; private set; } // Число вешек серпантина (диагностика).
        void BuildMountainWarningPosts()
        {
            MountainWarningPosts = 0; if (Planet == null || _worldRoot == null) return; // Сброс/защита.
            float L = Planet.RouteActualLength; // Длина маршрута.
            Material pole = RuntimeKit.Lit("WarnPostPole", new Color(0.24f, 0.25f, 0.28f), 0.35f, 0.30f); // Тёмный металл стойки.
            Material orange = RuntimeKit.Lit("WarnPostOrange", new Color(0.88f, 0.42f, 0.10f), 0.15f, 0.36f); // Оранжевая эмаль.
            Material white = RuntimeKit.Lit("WarnPostWhite", new Color(0.84f, 0.84f, 0.80f), 0.10f, 0.38f); // Светлая полоса.
            Material yellow = RuntimeKit.Lit("WarnPostYellow", new Color(0.95f, 0.76f, 0.16f), 0.15f, 0.32f, new Color(0.42f, 0.28f, 0.04f)); // Жёлтый светоотражатель.
            Material lamp = RuntimeKit.Lit("WarnPostLamp", new Color(1f, 0.62f, 0.22f), 0f, 0.3f, new Color(1.4f, 0.68f, 0.18f)); // Янтарный огонёк.
            Material concrete = RuntimeKit.Lit("WarnPostBase", new Color(0.40f, 0.39f, 0.37f), 0.05f, 0.32f); // Бетонное основание.
            Transform root = RuntimeKit.Child("MountainWarningPosts", _worldRoot, Vector3.zero); // Контейнер.
            int idx = 0; // Номер вешки.
            for (float s = Planet.ClimbStartArc + 46f; s < L - 70f; s += 96f) // Редкий шаг по серпантину.
            {
                if (NearCheckpointArc(s, 36f) || Planet.IsBridgeAt(s) || Planet.NearBridgeCenter(s, 86f)) continue; // Не мешаем стоянкам/мостам.
                if (NearOverlookArc(s, 16f)) continue; // Не перекрываем въезд на смотровую площадку.
                Vector3 p = Planet.RouteWorldAt(s); Vector3 right = RoadRightAt(s); // Точка/направление.
                Vector3 toCenter = new Vector3(PlanetTerrain.MountainCenter.x - p.x, 0f, PlanetTerrain.MountainCenter.y - p.z); // К центру горы.
                float outer = Vector3.Dot(right, toCenter) >= 0f ? -1f : 1f; // Внешняя сторона (над обрывом).
                Vector3 dir = RouteOffsetDir(s, outer * (PlanetTerrain.RoadShelfHalfWidth + 0.72f)); // Чуть за кромкой полотна.
                Transform frame = MakeSurfaceFrame($"MountainWarningPost_{idx}", dir, RoadForwardAt(s), root); // Фрейм на грунте.
                idx++; MountainWarningPosts++; // Счётчики.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Base", frame, new Vector3(0f, 0.10f, 0f), new Vector3(0.46f, 0.22f, 0.46f), concrete, Layers.Prop, false, 0.25f); // Основание.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Pole", frame, new Vector3(0f, 1.30f, 0f), new Vector3(0.11f, 1.25f, 0.11f), pole, Layers.Prop, false, 0.3f); // Стойка 2,5 м.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "BandA", frame, new Vector3(0f, 0.75f, 0f), new Vector3(0.13f, 0.20f, 0.13f), orange, Layers.Prop, false, 0.3f); // Оранжевая полоса.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "BandB", frame, new Vector3(0f, 1.27f, 0f), new Vector3(0.13f, 0.20f, 0.13f), white, Layers.Prop, false, 0.3f); // Светлая полоса.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "BandC", frame, new Vector3(0f, 1.79f, 0f), new Vector3(0.13f, 0.20f, 0.13f), orange, Layers.Prop, false, 0.3f); // Оранжевая полоса.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Diamond", frame, new Vector3(0f, 2.32f, 0f), new Vector3(0.44f, 0.44f, 0.06f), yellow, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 45f)); // Жёлтый ромб-отражатель (лицом к дороге).
                RuntimeKit.Primitive(PrimitiveType.Cube, "DiamondDark", frame, new Vector3(0f, 2.32f, 0.035f), new Vector3(0.24f, 0.24f, 0.03f), pole, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 45f)); // Тёмная вставка.
                GameObject bulb = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(0f, 2.68f, 0f), new Vector3(0.17f, 0.17f, 0.17f), lamp, Layers.Prop, false); // Янтарный огонёк.
                PulseGlow pg = bulb.AddComponent<PulseGlow>(); pg.Target = bulb.GetComponent<Renderer>(); pg.Color = new Color(1f, 0.58f, 0.20f); pg.MinIntensity = 0.25f; pg.MaxIntensity = 1.0f; pg.Speed = 1.1f + (idx % 5) * 0.13f; pg.Phase = idx * 1.7f; // Мягкое мигание эмиссии.
                if ((idx & 3) == 0) // Каждая четвёртая вешка — с маленьким отражательным щитком-стрелкой к вершине.
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "ChevronL", frame, new Vector3(-0.15f, 2.02f, 0.03f), new Vector3(0.32f, 0.07f, 0.04f), yellow, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 32f)); // Левая грань стрелки.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "ChevronR", frame, new Vector3(0.15f, 2.02f, 0.03f), new Vector3(0.32f, 0.07f, 0.04f), yellow, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, -32f)); // Правая грань стрелки.
                }
            }
            Debug.Log($"[LunarVan] Mountain warning posts v1.13: count={MountainWarningPosts} (outer edge of serpentine, every ~96 m)"); // Лог.
        }

        // Создаёт маяки-чекпоинты вдоль маршрута (v1.13: 10 чекпоинтов — 4 в долине, подножие, 4 перевала-площадки серпантина и финишная станция).
        void BuildCheckpoints()
        {
            Material metal = RuntimeKit.Lit("CheckpointMetal", new Color(0.28f, 0.30f, 0.34f), 0.5f, 0.35f); // Металл маяка.
            Material dark = RuntimeKit.Lit("CheckpointDark", new Color(0.10f, 0.11f, 0.13f), 0.2f, 0.25f); // Тёмное основание.
            Material concrete = RuntimeKit.Lit("CheckpointConcrete", new Color(0.42f, 0.41f, 0.40f), 0.05f, 0.25f); // Бетон пьедестала.
            int nCp = PlanetTerrain.CheckpointFractions.Length; // 9 чекпоинтов (дуги синхронизированы с PlanetTerrain).
            for (int i = 0; i < nCp; i++) // По чекпоинтам.
            {
                bool summit = i == nCp - 1; // Финальный чекпоинт на вершине — большой маяк.
                bool pass = !summit && i >= 4 && Planet.IsClimbArc(Planet.CheckpointArc(i)); // v1.13: перевалы серпантина — подножие (4) и 4 площадки на подъёме (5–8).
                float s = Planet.CheckpointArc(i); // Дуга чекпоинта.
                float lateral = i == 0 ? -6.5f : (summit ? 11.0f : 6.4f); // Стартовый слева, перевалы/промежуточные справа за кромкой полотна, финальный на площадке вершины.
                Vector3 dir = RouteOffsetDir(s, lateral); // Точка сбоку от дороги.
                Transform frame = MakeSurfaceFrame($"Checkpoint_{i}", dir, RoadForwardAt(s), _worldRoot); // Фрейм на поверхности.
                GameObject top; // Верхний ромб-маяк (меняет цвет при активации).
                if (summit) // --- Большой маяк вершины (v1.08) ---
                {
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "SummitBase", frame, new Vector3(0f, 0.3f, 0f), new Vector3(4.6f, 0.3f, 4.6f), concrete, Layers.Prop, false); // Широкий бетонный пьедестал.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "SummitStep", frame, new Vector3(0f, 0.85f, 0f), new Vector3(3.0f, 0.35f, 3.0f), dark, Layers.Prop, false); // Ступень.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "Mast", frame, new Vector3(0f, 4.3f, 0f), new Vector3(0.72f, 3.3f, 0.72f), metal, Layers.Prop, false); // Высокая мачта (6.6 м).
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Panel", frame, new Vector3(0f, 4.85f, 0.04f), new Vector3(2.4f, 1.25f, 0.12f), dark, Layers.Prop, false); // Крупная панель-табло.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PanelGlow", frame, new Vector3(0f, 4.85f, -0.05f), new Vector3(2.0f, 0.9f, 0.06f), RuntimeKit.Lit("CheckpointPanel", new Color(0.30f, 0.70f, 0.88f), 0f, 0.2f, new Color(0.3f, 0.85f, 1.15f)), Layers.Prop, false); // Светящаяся вставка.
                    Material topMat = new Material(RuntimeKit.Lit("CheckpointTop", new Color(0.95f, 0.80f, 0.28f), 0f, 0.25f, new Color(2.0f, 1.35f, 0.35f))); // Уникальный материал верхушки.
                    top = RuntimeKit.Primitive(PrimitiveType.Cube, "SummitBeacon", frame, new Vector3(0f, 8.6f, 0f), new Vector3(1.7f, 1.7f, 1.7f), topMat, Layers.Prop, false, 0.25f, new Vector3(45f, 45f, 0f)); // Большой ромб-маяк.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "Antenna", frame, new Vector3(0f, 10.3f, 0f), new Vector3(0.11f, 1.15f, 0.11f), metal, Layers.Prop, false); // Антенна.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "FlagStick", frame, new Vector3(1.1f, 5.6f, 0f), new Vector3(0.07f, 1.4f, 0.07f), metal, Layers.Prop, false, 0.25f, new Vector3(0f, 0f, -10f)); // Флагшток.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Flag", frame, new Vector3(1.65f, 6.6f, 0f), new Vector3(1.15f, 0.62f, 0.04f), RuntimeKit.Lit("FlagWhite", new Color(0.86f, 0.91f, 0.95f), 0f, 0.2f, new Color(0.35f, 0.45f, 0.55f)), Layers.Prop, false); // Большое полотнище.
                    for (int k = 0; k < 4; k++) // Угловые маячки пьедестала.
                    {
                        float a = (45f + k * 90f) * Mathf.Deg2Rad; Vector3 lp = new Vector3(Mathf.Cos(a) * 2.05f, 0.72f, Mathf.Sin(a) * 2.05f); // Точка на пьедестале.
                        RuntimeKit.Primitive(PrimitiveType.Cylinder, "SummitPost" + k, frame, lp, new Vector3(0.22f, 0.45f, 0.22f), metal, Layers.Prop, false); // Тумба.
                        RuntimeKit.Primitive(PrimitiveType.Sphere, "SummitLamp" + k, frame, lp + new Vector3(0f, 0.52f, 0f), new Vector3(0.24f, 0.24f, 0.24f), RuntimeKit.Lit("CheckpointLamp", new Color(0.55f, 0.9f, 1f), 0f, 0.3f, new Color(0.5f, 1.4f, 2.0f)), Layers.Prop, false); // Огонёк.
                    }
                    AddDecorLight(frame, "CheckpointLight", new Vector3(0f, 6.2f, -1.2f), new Color(0.55f, 0.86f, 1f), 2.4f, 22f); // Яркая подсветка большого маяка.
                }
                else // --- Обычный/перевальный маяк ---
                {
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "Base", frame, new Vector3(0f, 0.15f, 0f), new Vector3(1.3f, 0.15f, 1.3f), dark, Layers.Prop, false); // Основание.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "Mast", frame, new Vector3(0f, 1.9f, 0f), new Vector3(0.32f, 1.9f, 0.32f), metal, Layers.Prop, false); // Мачта.
                    if (pass) RuntimeKit.Primitive(PrimitiveType.Cylinder, "PassCollar", frame, new Vector3(0f, 0.52f, 0f), new Vector3(1.65f, 0.30f, 1.65f), concrete, Layers.Prop, false); // v1.08: бетонный поясок перевала.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Panel", frame, new Vector3(0f, 2.3f, 0.02f), new Vector3(1.0f, 0.55f, 0.05f), dark, Layers.Prop, false); // Панель-табло.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PanelGlow", frame, new Vector3(0f, 2.3f, -0.02f), new Vector3(0.82f, 0.36f, 0.025f), RuntimeKit.Lit("CheckpointPanel", new Color(0.30f, 0.70f, 0.88f), 0f, 0.2f, new Color(0.3f, 0.85f, 1.15f)), Layers.Prop, false); // Светящаяся вставка.
                    Material topMat = new Material(RuntimeKit.Lit("CheckpointTop", new Color(0.95f, 0.80f, 0.28f), 0f, 0.25f, new Color(2.0f, 1.35f, 0.35f))); // Уникальный материал верхушки (оранжевый).
                    top = RuntimeKit.Primitive(PrimitiveType.Cube, "BeaconTop", frame, new Vector3(0f, 4.05f, 0f), new Vector3(0.55f, 0.55f, 0.55f), topMat, Layers.Prop, false, 0.25f, new Vector3(45f, 45f, 0f)); // Верхний ромб-маяк.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "Antenna", frame, new Vector3(0f, 4.8f, 0f), new Vector3(0.05f, 0.55f, 0.05f), metal, Layers.Prop, false); // Антенна.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "FlagStick", frame, new Vector3(0.5f, 2.9f, 0f), new Vector3(0.04f, 0.7f, 0.04f), metal, Layers.Prop, false, 0.1f, new Vector3(0f, 0f, -12f)); // Флажок.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Flag", frame, new Vector3(0.78f, 3.35f, 0f), new Vector3(0.55f, 0.32f, 0.025f), RuntimeKit.Lit("FlagWhite", new Color(0.86f, 0.91f, 0.95f), 0f, 0.2f), Layers.Prop, false); // Полотнище.
                    AddDecorLight(frame, "CheckpointLight", new Vector3(0f, 2.7f, -0.7f), new Color(0.55f, 0.86f, 1f), 1.1f, 7.5f); // Декоративная подсветка маяка.
                }
                AssignRenderLayer(frame, Layers.LargeLandmarks); // v1.11: станция чекпоинта — крупный объект (LargeLandmarks по пресету (не ближе 80 м)).
                _checkpointArc.Add(s); // Запоминаем дугу.
                _checkpointPos.Add(frame.position + frame.up * 1.2f); // Позиция для проверки близости.
                _checkpointTops.Add(top.GetComponent<Renderer>()); // Рендерер верхушки для смены цвета.
                _checkpointOn.Add(false); // Пока не активирован.
            }
            // --- Топливный терминал на финальной площадке ---
            Vector3 termDir = RouteOffsetDir(Planet.RouteActualLength - 1f, 5.2f); // Слева/справа от финальной площадки (по направлению движения — правее).
            Transform term = MakeSurfaceFrame("FuelTerminal", termDir, RoadForwardAt(Planet.RouteActualLength - 1f), _worldRoot); // Фрейм терминала.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Pedestal", term, new Vector3(0f, 0.45f, 0f), new Vector3(0.9f, 0.45f, 0.9f), dark, Layers.Prop, false); // Тумба.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Screen", term, new Vector3(0f, 1.05f, 0f), new Vector3(0.75f, 0.5f, 0.12f), RuntimeKit.Lit("FuelScreen", new Color(0.30f, 0.78f, 0.95f), 0f, 0.25f, new Color(0.3f, 0.9f, 1.2f)), Layers.Prop, false); // Экран.
            RuntimeKit.Kenney("SpaceKit", "machine_generator", term, new Vector3(1.1f, 0.05f, -0.8f), 1.2f, Quaternion.Euler(0f, 35f, 0f)); // Генератор рядом.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "FuelTank", term, new Vector3(-1.05f, 0.75f, -0.6f), new Vector3(0.85f, 1.05f, 0.85f), RuntimeKit.Lit("FuelTankMat", new Color(0.86f, 0.76f, 0.28f), 0.3f, 0.4f), Layers.Prop, false); // Оранжевый бак с топливом.
            _terminalPos = term.position + term.up * 0.8f; // Точка взаимодействия.
            // Декор площадки: бочки и ящик.
            RuntimeKit.Kenney("SpaceKit", "barrel", term, new Vector3(2.3f, 0.05f, 1.4f), 0.9f, Quaternion.Euler(0f, 10f, 0f)); // Бочка.
            RuntimeKit.Kenney("SpaceKit", "craft_cargoB", term, new Vector3(-2.4f, 0.05f, 1.2f), 1.2f, Quaternion.Euler(0f, -30f, 0f)); // Грузовой контейнер.
            AssignRenderLayer(term, Layers.LargeLandmarks); // v1.11: топливный терминал — крупный объект (слой LargeLandmarks).
            // --- v1.25: огромная антенна-резонатор на вершине (слева от площадки, напротив терминала) ---
            Vector3 resDir = RouteOffsetDir(Planet.RouteActualLength - 1f, -8.2f); // Левая сторона финальной площадки.
            Transform resFrame = MakeSurfaceFrame("ResonatorFrame", resDir, RoadForwardAt(Planet.RouteActualLength - 1f), _worldRoot); // Фрейм на грунте вершины.
            Resonator = ResonatorAntenna.Create(resFrame, resFrame.position, resFrame.rotation); // Сложенная антенна; раскроется в финальной катсцене.
        }

        // =====================================================================================
        // v1.13: финальная станция эвакуации на вершине (2500 м): огромный маяк 75 м с вращающимися лучами и пульсирующим фонарём,
        // ангар, резервуары, антенный комплекс, жилые модули, грузы и периметральные огни. Маяк НЕ назначается на cull-слои,
        // поэтому виден с самой долины и со всего серпантина (дальняя плоскость камер 16000 м, туман 0.00022).
        // =====================================================================================
        public Transform SummitStationRoot { get; private set; } // Корень станции эвакуации.
        public float SummitBeaconHeight { get; private set; } // Высота огромного маяка (м).
        public Vector3 SummitBeaconTop { get; private set; } // Мировая точка вершины маяка.
        void BuildSummitStation()
        {
            if (Planet == null || _worldRoot == null) return; // Мир не готов.
            int last = Planet.RoutePoints.Length - 1; Vector3 c = Planet.RoutePoints[last]; float baseY = Planet.RouteRadii[last]; // Центр вершины и высота 2500 м.
            Transform root = RuntimeKit.Child("SummitEvacuationStation", _worldRoot, new Vector3(c.x, baseY, c.z), Quaternion.identity); SummitStationRoot = root; // Корень станции в мировых координатах вершины.
            Material concrete = RuntimeKit.Lit("StationConcrete", new Color(0.45f, 0.44f, 0.42f), 0.05f, 0.32f); // Бетон.
            Material dark = RuntimeKit.Lit("StationDark", new Color(0.11f, 0.12f, 0.15f), 0.35f, 0.34f); // Тёмный металл.
            Material steel = RuntimeKit.Lit("StationSteel", new Color(0.46f, 0.49f, 0.54f), 0.65f, 0.36f); // Сталь.
            Material orange = RuntimeKit.Lit("StationOrange", new Color(0.82f, 0.38f, 0.10f), 0.2f, 0.38f); // Оранжевая эмаль.
            Material white = RuntimeKit.Lit("StationWhite", new Color(0.80f, 0.82f, 0.85f), 0.2f, 0.38f); // Светлый корпус модулей.
            Material hazard = RuntimeKit.Lit("StationHazard", new Color(0.92f, 0.72f, 0.16f), 0.15f, 0.34f, new Color(0.35f, 0.22f, 0.04f)); // Жёлтые полосы.
            Material glowCyan = RuntimeKit.Lit("StationGlowCyan", new Color(0.45f, 0.88f, 1f), 0f, 0.25f, new Color(1.6f, 2.4f, 3.0f)); // Яркий холодный фонарь.
            Material glowWarm = RuntimeKit.Lit("StationGlowWarm", new Color(1f, 0.74f, 0.36f), 0f, 0.28f, new Color(2.2f, 1.25f, 0.45f)); // Тёплые окна/огни.
            Material glowRed = RuntimeKit.Lit("StationGlowRed", new Color(1f, 0.25f, 0.16f), 0f, 0.28f, new Color(2.2f, 0.35f, 0.18f)); // Красные аварийные огни.
            // --- 1) Огромный маяк (локально −20, 0, −17) ---
            Transform beacon = RuntimeKit.Child("GiantSummitBeacon", root, new Vector3(-20f, 0f, -17f), Quaternion.identity); // Башня маяка.
            const float beaconTopY = 75f; // Полная высота маяка (м).
            // Пьедестал: две бетонные ступени и стальное кольцо.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconPlinth", beacon, new Vector3(0f, 0.75f, 0f), new Vector3(11.2f, 0.75f, 11.2f), concrete, Layers.Prop, false, 0.25f); // Нижняя плита (диаметр 11,2 м, высота 1,5 м).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconStep", beacon, new Vector3(0f, 1.75f, 0f), new Vector3(7.4f, 0.5f, 7.4f), dark, Layers.Prop, false, 0.3f); // Вторая ступень.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconStepRing", beacon, new Vector3(0f, 2.08f, 0f), new Vector3(6.4f, 0.22f, 6.4f), hazard, Layers.Prop, false, 0.3f); // Жёлтое кольцо.
            for (int k = 0; k < 8; k++) // Бетонные контрфорсы по кругу пьедестала.
            {
                float a = k * 45f * Mathf.Deg2Rad; Vector3 p = new Vector3(Mathf.Cos(a) * 4.4f, 0.8f, Mathf.Sin(a) * 4.4f); // Позиция.
                RuntimeKit.Primitive(PrimitiveType.Cube, "BeaconButtress", beacon, p, new Vector3(1.0f, 1.6f, 2.6f), concrete, Layers.Prop, false, 0.25f, new Vector3(0f, -k * 45f, 0f)); // Контрфорс.
            }
            // Восьмиярусная стальная решётчатая башня (2→60 м): 4 наклонные грани, пояса, диагонали и центральный ствол.
            const int levels = 8; float y0 = 2.2f, towerH = 58f, levelH = towerH / levels; // Ярусы.
            for (int l = 0; l < levels; l++) // По ярусам.
            {
                float ya = y0 + l * levelH, yb = ya + levelH; // Низ/верх яруса.
                float wa = Mathf.Lerp(2.7f, 0.85f, l / (float)levels), wb = Mathf.Lerp(2.7f, 0.85f, (l + 1) / (float)levels); // Полуширина яруса (сужается кверху).
                Vector3[] ca = { new Vector3(wa, ya, wa), new Vector3(-wa, ya, wa), new Vector3(-wa, ya, -wa), new Vector3(wa, ya, -wa) }; // Углы низа.
                Vector3[] cb = { new Vector3(wb, yb, wb), new Vector3(-wb, yb, wb), new Vector3(-wb, yb, -wb), new Vector3(wb, yb, -wb) }; // Углы верха.
                for (int s = 0; s < 4; s++) // Четыре грани.
                {
                    int sn = (s + 1) & 3; // Следующая грань.
                    BeamLocal(beacon, "BeaconLeg", ca[s], cb[s], 0.36f, l % 2 == 0 ? steel : dark); // Наклонная стойка (пояс).
                    BeamLocal(beacon, "BeaconRing", cb[s], cb[sn], 0.24f, steel); // Горизонтальный пояс яруса.
                    BeamLocal(beacon, "BeaconBrace", (l & 1) == 0 ? ca[s] : ca[sn], (l & 1) == 0 ? cb[sn] : cb[s], 0.16f, l == levels - 1 ? hazard : steel); // Диагональная связь (последний ярус — жёлтая).
                }
                Vector3 mid = new Vector3(0f, ya + levelH * 0.5f, 0f); // Середина яруса.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconShaft", beacon, mid, new Vector3(0.95f, levelH * 0.5f, 0.95f), dark, Layers.Prop, false, 0.35f); // Центральный ствол/лифт.
            }
            for (int k = 0; k < 8; k++) // Рёбра платформы на высоте 60 м.
            {
                float a = k * 45f * Mathf.Deg2Rad; Vector3 p = new Vector3(Mathf.Cos(a) * 1.65f, 60.3f, Mathf.Sin(a) * 1.65f); // Позиция.
                BeamLocal(beacon, "BeaconDeckStrut", new Vector3(0f, 58.6f, 0f), p, 0.18f, steel); // Подкос платформы.
            }
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconGallery", beacon, new Vector3(0f, 60.8f, 0f), new Vector3(7.6f, 0.35f, 7.6f), steel, Layers.Prop, false, 0.3f); // Галерея 60,8 м (диаметр 7,6 м).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconGalleryDeck", beacon, new Vector3(0f, 61.15f, 0f), new Vector3(7.0f, 0.12f, 7.0f), dark, Layers.Prop, false, 0.3f); // Настил галереи.
            for (int k = 0; k < 16; k++) // Перила галереи (16 стоек + поручень по кольцу).
            {
                float a0 = k * 22.5f * Mathf.Deg2Rad, a1 = (k + 1) * 22.5f * Mathf.Deg2Rad; Vector3 p0 = new Vector3(Mathf.Cos(a0) * 3.55f, 61.8f, Mathf.Sin(a0) * 3.55f), p1 = new Vector3(Mathf.Cos(a1) * 3.55f, 61.8f, Mathf.Sin(a1) * 3.55f); // Точки поручня.
                RuntimeKit.Primitive(PrimitiveType.Cube, "BeaconRailPost", beacon, new Vector3(p0.x, 61.8f, p0.z), new Vector3(0.10f, 1.25f, 0.10f), steel, Layers.Prop, false, 0.35f, new Vector3(0f, -k * 22.5f, 0f)); // Стойка.
                BeamLocal(beacon, "BeaconRail", p0, p1, 0.085f, hazard); // Поручень.
            }
            // Фонарь маяка (63–67,5 м): крупный светящийся шар, ромбовидные панели, вращающиеся лучи и шпиль.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconLanternBase", beacon, new Vector3(0f, 62.3f, 0f), new Vector3(3.2f, 0.45f, 3.2f), dark, Layers.Prop, false, 0.35f); // Основание фонаря.
            GameObject lantern = RuntimeKit.Primitive(PrimitiveType.Sphere, "SummitBeaconLantern", beacon, new Vector3(0f, 65.0f, 0f), new Vector3(4.8f, 4.8f, 4.8f), glowCyan, Layers.Prop, false); // Огромный фонарь (диаметр 4,8 м).
            GameObject halo = RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconHalo", beacon, new Vector3(0f, 65.0f, 0f), new Vector3(6.8f, 0.14f, 6.8f), hazard, Layers.Prop, false, 0.35f); // Широкое жёлтое кольцо-обойма.
            Transform rotor = RuntimeKit.Child("BeaconRotor", beacon, new Vector3(0f, 65.0f, 0f), Quaternion.identity); // Вращающийся узел лучей.
            for (int k = 0; k < 4; k++) // Четыре скрещённых луча-панели.
            {
                GameObject blade = RuntimeKit.Primitive(PrimitiveType.Cube, "BeaconBlade", rotor, Vector3.zero, new Vector3(22f, 0.45f, 1.0f), glowCyan, Layers.Prop, false, 0.25f, new Vector3(0f, k * 45f, 0f)); // Луч-панель (22 м).
                PulseGlow pg = blade.AddComponent<PulseGlow>(); pg.Target = blade.GetComponent<Renderer>(); pg.Color = new Color(0.42f, 0.86f, 1f); pg.MinIntensity = 0.35f; pg.MaxIntensity = 1.25f; pg.Speed = 1.1f; pg.Phase = k * 0.7f; // Пульсация.
            }
            SummitBeaconSpin spin = rotor.gameObject.AddComponent<SummitBeaconSpin>(); spin.DegreesPerSecond = 22f; // Медленное вращение лучей.
            PulseGlow lanternPulse = lantern.AddComponent<PulseGlow>(); lanternPulse.Target = lantern.GetComponent<Renderer>(); lanternPulse.Color = new Color(0.50f, 0.90f, 1f); lanternPulse.MinIntensity = 0.75f; lanternPulse.MaxIntensity = 1.35f; lanternPulse.Speed = 2.1f; lanternPulse.Phase = 0f; // Пульсация фонаря.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BeaconSpire", beacon, new Vector3(0f, 70.2f, 0f), new Vector3(0.34f, 4.7f, 0.34f), steel, Layers.Prop, false, 0.35f); // Шпиль.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "BeaconSpireTip", beacon, new Vector3(0f, 74.9f, 0f), new Vector3(0.55f, 0.55f, 0.55f), glowRed, Layers.Prop, false); // Красный огонь на шпиле (75 м).
            GameObject[] beaconLamps = { lantern, halo }; // Светящиеся элементы (для лога/тестов).
            AddDecorLight(beacon, "SummitBeaconLight", new Vector3(0f, 63.5f, 0f), new Color(0.52f, 0.86f, 1f), 6.0f, 90f); // Мощный холодный свет станции (без теней, один источник).
            SummitBeaconHeight = beaconTopY; SummitBeaconTop = beacon.position + Vector3.up * beaconTopY; // Запоминаем высоту и мировую вершину.
            // --- 2) Ангар эвакуации (локально +20, 0, −18) ---
            Transform hangar = RuntimeKit.Child("EvacHangar", root, new Vector3(20f, 0f, -18f), Quaternion.Euler(0f, -18f, 0f)); // Модуль ангара.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HangarFloor", hangar, new Vector3(0f, 0.18f, 0f), new Vector3(13.2f, 0.36f, 8.4f), concrete, Layers.Prop, false, 0.25f); // Плита.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HangarBody", hangar, new Vector3(0f, 2.55f, 0f), new Vector3(12.2f, 4.4f, 7.4f), white, Layers.Prop, false, 0.25f); // Корпус.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "HangarRoof", hangar, new Vector3(0f, 4.75f, 0f), new Vector3(7.5f, 6.3f, 7.5f), orange, Layers.Prop, false, 0.25f, new Vector3(0f, 0f, 90f)); // Арочная крыша (цилиндр вдоль X).
            RuntimeKit.Primitive(PrimitiveType.Cube, "HangarDoor", hangar, new Vector3(0f, 2.25f, 3.74f), new Vector3(6.6f, 4.0f, 0.10f), dark, Layers.Prop, false, 0.35f); // Ворота.
            for (int k = -3; k <= 3; k++) RuntimeKit.Primitive(PrimitiveType.Cube, "HangarDoorStripe", hangar, new Vector3(k * 0.9f, 2.25f, 3.80f), new Vector3(0.34f, 3.9f, 0.03f), k % 2 == 0 ? hazard : steel, Layers.Prop, false, 0.3f); // Рёбра ворот.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HangarWindowL", hangar, new Vector3(-4.4f, 3.0f, 3.72f), new Vector3(1.8f, 0.9f, 0.04f), glowWarm, Layers.Prop, false, 0.25f); // Окно.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HangarWindowR", hangar, new Vector3(4.4f, 3.0f, 3.72f), new Vector3(1.8f, 0.9f, 0.04f), glowWarm, Layers.Prop, false, 0.25f); // Окно.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HangarSign", hangar, new Vector3(0f, 5.25f, 0.25f), new Vector3(8.2f, 0.9f, 0.16f), dark, Layers.Prop, false, 0.3f); // Табло.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HangarSignGlow", hangar, new Vector3(0f, 5.25f, 0.34f), new Vector3(7.6f, 0.5f, 0.05f), glowCyan, Layers.Prop, false, 0.25f); // Светящаяся строка.
            AddSolidBox(hangar, new Vector3(0f, 2.5f, 0f), new Vector3(12.4f, 5.0f, 7.6f)); // Твёрдый корпус ангара.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "HangarMast", hangar, new Vector3(5.4f, 7.6f, -2.2f), new Vector3(0.14f, 3.1f, 0.14f), steel, Layers.Prop, false, 0.3f); // Мачта связи.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "HangarMastLight", hangar, new Vector3(5.4f, 9.25f, -2.2f), new Vector3(0.28f, 0.28f, 0.28f), glowRed, Layers.Prop, false); // Красный огонь.
            // --- 3) Резервуарный парк (локально −22, 0, +15) ---
            Transform tanks = RuntimeKit.Child("FuelTankFarm", root, new Vector3(-22f, 0f, 15f), Quaternion.Euler(0f, 12f, 0f)); // Парк резервуаров.
            for (int k = 0; k < 3; k++) // Три вертикальных бака.
            {
                Vector3 tp = new Vector3(k * 5.2f - 5.2f, 0f, k == 1 ? -2.4f : 0.8f); // Позиция.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "StationTank", tanks, tp + new Vector3(0f, 3.5f, 0f), new Vector3(4.2f, 4.4f, 4.2f), k == 1 ? orange : white, Layers.Prop, false, 0.35f); // Бак (диаметр 4,2 м, высота 8,8 м).
                RuntimeKit.Primitive(PrimitiveType.Sphere, "StationTankCap", tanks, tp + new Vector3(0f, 7.8f, 0f), new Vector3(4.2f, 1.3f, 4.2f), steel, Layers.Prop, false, 0.4f); // Сферическая крыша.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "StationTankBand", tanks, tp + new Vector3(0f, 5.1f, 0f), new Vector3(4.36f, 0.36f, 4.36f), hazard, Layers.Prop, false, 0.3f); // Жёлтый пояс.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "StationTankBase", tanks, tp + new Vector3(0f, 0.22f, 0f), new Vector3(5.0f, 0.44f, 5.0f), concrete, Layers.Prop, false, 0.25f); // Бетонная подушка.
            }
            BeamLocal(tanks, "TankPipeA", new Vector3(-5.2f, 1.2f, 3.2f), new Vector3(5.2f, 1.2f, 3.2f), 0.34f, orange); // Труба.
            BeamLocal(tanks, "TankPipeB", new Vector3(-5.2f, 1.2f, 3.2f), new Vector3(-5.2f, 5.2f, 0.8f), 0.30f, steel); // Стояк.
            BeamLocal(tanks, "TankPipeC", new Vector3(5.2f, 1.2f, 3.2f), new Vector3(5.2f, 5.2f, 0.8f), 0.30f, steel); // Стояк.
            // --- 4) Антенный комплекс (локально +22, 0, +16) ---
            Transform comms = RuntimeKit.Child("CommsArray", root, new Vector3(22f, 0f, 16f), Quaternion.identity); // Антенны.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CommsBase", comms, new Vector3(0f, 0.25f, 0f), new Vector3(5.2f, 0.5f, 5.2f), concrete, Layers.Prop, false, 0.25f); // Плита.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "CommsMast", comms, new Vector3(0f, 9.2f, 0f), new Vector3(0.55f, 8.8f, 0.55f), steel, Layers.Prop, false, 0.35f); // Мачта 17,6 м.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "CommsMastTop", comms, new Vector3(0f, 18.2f, 0f), new Vector3(0.12f, 1.8f, 0.12f), steel, Layers.Prop, false, 0.3f); // Штырь.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "CommsTopLight", comms, new Vector3(0f, 19.2f, 0f), new Vector3(0.32f, 0.32f, 0.32f), glowRed, Layers.Prop, false); // Огонь.
            for (int k = 0; k < 3; k++) // Три крестовины с дисками/панелями.
            {
                float a = k * 120f + 20f; float yr = 10.5f + k * 2.8f; Quaternion q = Quaternion.Euler(0f, a, 0f); Vector3 dir = q * Vector3.forward; // Направление.
                BeamLocal(comms, "CommsArm", new Vector3(0f, yr, 0f), new Vector3(dir.x * 2.6f, yr, dir.z * 2.6f), 0.18f, steel); // Кронштейн.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "CommsDish", comms, new Vector3(dir.x * 2.8f, yr, dir.z * 2.8f), new Vector3(2.3f, 0.16f, 2.3f), white, Layers.Prop, false, 0.4f, Quaternion.Euler(70f, a, 0f).eulerAngles); // Тарелка.
                RuntimeKit.Primitive(PrimitiveType.Cube, "CommsPanel", comms, new Vector3(-dir.z * 2.4f, yr - 0.4f, dir.x * 2.4f), new Vector3(1.8f, 0.1f, 1.2f), dark, Layers.Prop, false, 0.4f, new Vector3(0f, a, 0f)); // Солнечная панель.
            }
            RuntimeKit.Kenney("SpaceKit", "satelliteDish_detailed", comms, new Vector3(1.8f, 0.35f, -1.6f), 1.8f, Quaternion.Euler(0f, 35f, 0f)); // Наземная тарелка.
            // --- 5) Жилые модули, грузы и топливные баки вокруг площадки (кольцо радиусом 24–30 м, вне стартовой площадки 13 м) ---
            float[] modAngles = { 22f, 78f, 132f, 188f, 248f, 305f }; // Азимуты модулей (пропускаем сектор ангара/маяка/баков/антенн).
            for (int k = 0; k < modAngles.Length; k++) // По модулям.
            {
                float a = modAngles[k] * Mathf.Deg2Rad; float rad = k % 2 == 0 ? 25.5f : 29.5f; Vector3 mp = new Vector3(Mathf.Cos(a) * rad, 0f, Mathf.Sin(a) * rad); // Позиция на кольце.
                if (Mathf.Abs(mp.x - 20f) < 10f && Mathf.Abs(mp.z + 18f) > 10f) continue; // Не в ангар.
                Transform mod = RuntimeKit.Child("HabitatModule_" + k, root, mp, Quaternion.Euler(0f, -modAngles[k] + 90f, 0f)); // Модуль.
                float len = k % 2 == 0 ? 5.6f : 4.2f; // Длина.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "HabBody", mod, new Vector3(0f, 1.45f, 0f), new Vector3(2.7f, len * 0.5f, 2.7f), k % 2 == 0 ? white : orange, Layers.Prop, false, 0.35f, new Vector3(0f, 0f, 90f)); // Цилиндрический корпус.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "HabCapL", mod, new Vector3(-len * 0.5f, 1.45f, 0f), new Vector3(2.6f, 2.6f, 2.6f), steel, Layers.Prop, false, 0.35f); // Торец.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "HabCapR", mod, new Vector3(len * 0.5f, 1.45f, 0f), new Vector3(2.6f, 2.6f, 2.6f), steel, Layers.Prop, false, 0.35f); // Торец.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HabWindow", mod, new Vector3(0f, 1.55f, -1.34f), new Vector3(1.4f, 0.55f, 0.05f), glowWarm, Layers.Prop, false, 0.25f); // Светящееся окно к площадке.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HabFootL", mod, new Vector3(-len * 0.32f, 0.22f, 0f), new Vector3(0.7f, 0.44f, 2.4f), concrete, Layers.Prop, false, 0.25f); // Опора.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HabFootR", mod, new Vector3(len * 0.32f, 0.22f, 0f), new Vector3(0.7f, 0.44f, 2.4f), concrete, Layers.Prop, false, 0.25f); // Опора.
            }
            for (int k = 0; k < 10; k++) // Грузы/ящики по кольцу радиусом 17–20 м (вне полотна площадки).
            {
                float a = (k * 37f + 11f) * Mathf.Deg2Rad; float rad = 17.5f + (k % 3) * 1.2f; Vector3 cp = new Vector3(Mathf.Cos(a) * rad, 0f, Mathf.Sin(a) * rad); // Позиция.
                if (Mathf.Cos(a) * rad > -8f && Mathf.Sin(a) * rad > -6f) continue; // Сектор ангара/маяка свободен.
                float sc = k % 2 == 0 ? 1.4f : 1.0f; RuntimeKit.Kenney("SpaceKit", k % 3 == 0 ? "barrel" : (k % 3 == 1 ? "craft_cargoA" : "craft_cargoB"), root, cp + new Vector3(0f, 0.08f, 0f), sc, Quaternion.Euler(0f, k * 41f, 0f)); // Ящик/бочка Kenney.
            }
            // --- 6) Периметральные огни станции (8 мачт по кольцу 30 м) ---
            for (int k = 0; k < 8; k++) // По кругу.
            {
                float a = k * 45f * Mathf.Deg2Rad; Vector3 lp = new Vector3(Mathf.Cos(a) * 31f, 0f, Mathf.Sin(a) * 31f); // Позиция.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "StationLightPole", root, lp + new Vector3(0f, 1.9f, 0f), new Vector3(0.11f, 1.9f, 0.11f), steel, Layers.Prop, false, 0.3f); // Стойка.
                GameObject g = RuntimeKit.Primitive(PrimitiveType.Sphere, "StationLightBulb", root, lp + new Vector3(0f, 4.0f, 0f), new Vector3(0.38f, 0.38f, 0.38f), k % 2 == 0 ? glowCyan : glowWarm, Layers.Prop, false); // Лампа.
                PulseGlow pg = g.AddComponent<PulseGlow>(); pg.Target = g.GetComponent<Renderer>(); pg.Color = k % 2 == 0 ? new Color(0.45f, 0.86f, 1f) : new Color(1f, 0.68f, 0.30f); pg.MinIntensity = 0.35f; pg.MaxIntensity = 1.0f; pg.Speed = 1.3f + (k % 3) * 0.2f; pg.Phase = k * 0.9f; // Мягкое мигание.
            }
            Debug.Log($"[LunarVan] Summit evacuation station v1.13: beaconHeight={SummitBeaconHeight:0} m, top={SummitBeaconTop}, modules={modAngles.Length}, perimeterLights=8 (visible from valley, far layer)"); // Лог.
        }

        // Локальный брус между двумя точками (для башни маяка, станции, ферм).
        static GameObject BeamLocal(Transform parent, string name, Vector3 a, Vector3 b, float thickness, Material mat)
        {
            Vector3 d = b - a; float len = d.magnitude; if (len < 0.02f) return null; // Защита.
            return RuntimeKit.Primitive(PrimitiveType.Cube, name, parent, (a + b) * 0.5f, new Vector3(thickness, thickness, len), mat, Layers.Prop, false, 0.25f, Quaternion.LookRotation(d / len, Vector3.up).eulerAngles); // Ориентированный куб.
        }

        // Активирует чекпоинт: меняет цвет верхушки, обновляет цель, показывает сообщение.
        void ActivateCheckpoint(int index, bool silent = false)
        {
            if (index < 0 || index >= _checkpointOn.Count || _checkpointOn[index]) return; // Уже активен или неверный индекс.
            _checkpointOn[index] = true; // Помечаем.
            if (index >= _lastCheckpoint) _lastCheckpoint = index; // Запоминаем последний.
            if (index < _checkpointTops.Count) _checkpointTops[index].sharedMaterial = RuntimeKit.Lit("CheckpointActive", new Color(0.3f, 0.9f, 0.45f), 0f, 0.25f, new Color(0.4f, 2.2f, 0.6f)); // Зелёный свет.
            if (!silent) UI.Toast($"Чекпоинт {index + 1}/{_checkpointOn.Count} активирован. {(index == _checkpointOn.Count - 1 ? "Финиш: сдайте научную квоту на терминале маяка-резонатора и заправьте фургон." : "Дорога ведёт дальше.")}", 4f); // Сообщение.
            if (!silent) // Автосохранение на чекпоинте (не на стартовом silent-чекпоинте при загрузке/новой игре).
            {
                // v1.36: не пишем JSON+диск синхронно в кадре активации чекпоинта — откладываем на следующий кадр, чтобы убрать фриз на подъёме.
                if (AutoSave != null) { if (isActiveAndEnabled) StartCoroutine(DeferredCheckpointSave()); else AutoSave.SaveNow("checkpoint"); }
                if (Tutorial != null) Tutorial.NotifyCheckpointActivated(index); // Обучение: шаг 4 завершается на следующем чекпоинте.
            }
            if (CoopNetwork.IsHost && CoopNetwork.Session != null) CoopNetwork.Session.BroadcastCheckpointActivated(index); // v1.43: мгновенно обновляем маяк у всех клиентов.
        }

        // v1.36: отложенное автосохранение чекпоинта (следующий кадр, вне пика активации/спавна эффектов).
        IEnumerator DeferredCheckpointSave()
        {
            yield return null; // Следующий кадр.
            if (AutoSave != null) AutoSave.SaveNow("checkpoint"); // JSON-сохранение сессии на хосте + индикатор «Автосохранение...».
        }

        // Ставит редкие ненавязчивые ориентиры вдоль маршрута каждые 70 м (в 4,2–5,6 м от оси, чередуя стороны):
        // старые полузасыпанные дорожные вешки и тускло мигающие аварийные маячки (эмиссия + редкий точечный свет на High/Ultra).
        // Это только визуальные акценты направления: коллайдеров нет, на проходимость не влияют.
        void BuildRoadsideBeacons()
        {
            Material postMat = RuntimeKit.Lit("MarkerPost", new Color(0.22f, 0.22f, 0.26f), 0.35f, 0.28f); // Выцветший металл старой вешки.
            Material rustMat = RuntimeKit.Lit("MarkerRust", new Color(0.34f, 0.22f, 0.16f), 0.25f, 0.22f); // Ржавчина/пыль.
            Material reflector = RuntimeKit.Lit("MarkerReflector", new Color(0.62f, 0.52f, 0.42f), 0.1f, 0.3f, new Color(0.22f, 0.14f, 0.08f)); // Тусклый отражатель.
            Material beaconBody = RuntimeKit.Lit("EmergencyBeaconBody", new Color(0.20f, 0.19f, 0.17f), 0.35f, 0.25f); // Корпус аварийного маячка.
            Material beaconLamp = RuntimeKit.Lit("EmergencyBeaconLamp", new Color(1f, 0.55f, 0.25f), 0f, 0.3f, new Color(0.85f, 0.42f, 0.16f)); // Тускло мигающая лампа.
            Material beaconLampRed = RuntimeKit.Lit("EmergencyBeaconLampRed", new Color(1f, 0.32f, 0.22f), 0f, 0.3f, new Color(0.85f, 0.22f, 0.12f)); // Красноватая лампа.
            float L = Planet.RouteActualLength; // Длина трассы.
            int index = 0; // Номер ориентира.
            for (float s = 38f; s < L - 22f; s += 70f) // Каждые 70 м (в пределах 60–80 м — редко и ненавязчиво, без пропусков на стоянках).
            {
                if (Planet.IsClimbArc(s)) continue; // v1.08: на серпантине горы вместо вех — маяки перевалов.
                index++; // Следующий.
                float side = (index % 2 == 0) ? 1f : -1f; // Чередуем стороны.
                float lat = side * (4.2f + (index * 37 % 10) / 10f * 1.4f); // 4,2–5,6 м от оси (на обочине, вне полотна).
                if (NearCheckpointArc(s, 12f)) lat = side * 8.8f; // На стоянке — дальше от чекпоинта/почтомата (на безопасной площадке), шаг 70 м сохраняется.
                Vector3 dir = RouteOffsetDir(s, lat); // Точка на грунте.
                Transform frame = MakeSurfaceFrame($"Beacon_{s:0}_{index}", dir, RoadForwardAt(s), _worldRoot); // Фрейм ориентира.
                AddDecorTag(frame.gameObject, 1, 0.65f, 1f); // Крупный декор с сокращённой дистанцией: на Low виден на ~62 м, High ~208 м.
                float lean = ((index * 53) % 19 - 9) * 0.9f; // Небольшой случайный наклон (полузасыпанные/покосившиеся).
                float yaw = (index * 67) % 360; // Поворот вокруг оси.
                if (index % 3 == 0) // Каждый третий — тускло мигающий аварийный маячок.
                {
                    Transform body = RuntimeKit.Child("BeaconBody", frame, new Vector3(0f, 0.26f, 0f), Quaternion.Euler(lean, yaw, lean * 0.5f)); // Наклонённый, слегка вросший в грунт корпус.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Stand", body, new Vector3(0f, 0.22f, 0f), new Vector3(0.10f, 0.55f, 0.10f), beaconBody, Layers.Prop, false, 0.3f); // Стойка.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Box", body, new Vector3(0f, 0.56f, 0f), new Vector3(0.22f, 0.22f, 0.18f), beaconBody, Layers.Prop, false, 0.3f); // Корпус маячка.
                    Material lampMat = (index % 2 == 0) ? beaconLamp : beaconLampRed; // Цвет лампы.
                    GameObject lamp = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", body, new Vector3(0f, 0.72f, 0f), new Vector3(0.16f, 0.16f, 0.16f), lampMat, Layers.Prop, false); // Лампа.
                    PulseGlow pulse = lamp.AddComponent<PulseGlow>(); // Тусклое мигание эмиссии.
                    pulse.Target = lamp.GetComponent<Renderer>(); pulse.Color = (index % 2 == 0) ? new Color(1f, 0.52f, 0.22f) : new Color(1f, 0.30f, 0.20f); pulse.MinIntensity = 0.12f; pulse.MaxIntensity = 0.85f; pulse.Speed = 1.35f + (index % 5) * 0.17f; pulse.Phase = index * 1.7f; // Параметры.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Cap", body, new Vector3(0f, 0.85f, 0f), new Vector3(0.18f, 0.03f, 0.16f), rustMat, Layers.Prop, false); // Козырёк.
                    if (index % 6 == 0) AddDecorLight(frame, "BeaconLight", new Vector3(0f, 0.9f, 0f), (index % 2 == 0) ? new Color(1f, 0.55f, 0.28f) : new Color(1f, 0.34f, 0.24f), 0.75f, 5.5f); // Редкая тусклая подсветка (Medium+).
                    RuntimeKit.Primitive(PrimitiveType.Sphere, "DustMound", frame, new Vector3(0.05f, 0.02f, 0.03f), new Vector3(0.38f, 0.09f, 0.34f), rustMat, Layers.Prop, false); // Нанесённая пыль у основания маячка.
                }
                else // Старая полузасыпанная дорожная вешка (без света, только тусклый отражатель).
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Post", frame, new Vector3(0f, 0.20f, 0f), new Vector3(0.09f, 0.58f, 0.09f), postMat, Layers.Prop, false, 0.3f, new Vector3(lean, yaw, lean * 0.7f)); // Покосившийся полузасыпанный столбик.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Band", frame, new Vector3(0f, 0.34f, 0f), new Vector3(0.11f, 0.10f, 0.11f), rustMat, Layers.Prop, false, 0.3f, new Vector3(lean, yaw, lean * 0.7f)); // Ржавый пояс.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Reflector", frame, new Vector3(0f, 0.48f, 0f), new Vector3(0.07f, 0.08f, 0.07f), reflector, Layers.Prop, false, 0.3f, new Vector3(lean + 20f, yaw, lean * 0.7f)); // Тусклый отражатель.
                    RuntimeKit.Primitive(PrimitiveType.Sphere, "DustMound", frame, new Vector3(0.06f, 0.02f, 0.04f), new Vector3(0.42f, 0.10f, 0.38f), rustMat, Layers.Prop, false); // Нанесённая пыль/грунт у основания.
                }
            }
        }

        // Создаёт обломок спутника (декоративная стоянка) и сеть почтоматов с письмами на каждом чекпоинте/ключевой стоянке.
        void BuildSatelliteAndCapsule()
        {
            float s = Mathf.Min(Planet.ClimbStartArc - 55f, Planet.RouteActualLength * 0.50f); // v1.13: ключевая стоянка в долине у подножия (перед серпантином, в стороне от ущелий и мостов).
            Vector3 dir = RouteOffsetDir(s, -17f); // Слева от дороги, в стороне от полотна.
            Transform frame = MakeSurfaceFrame("SatelliteWreck", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм обломка.
            AddDecorTag(frame.gameObject, 1, 0.9f, 1f); // Ключевая стоянка — крупный декор (LOD/окклюзия по качеству, коллайдеры сохраняются).
            AddSolidBox(frame, new Vector3(1.1f, 0.8f, -0.1f), new Vector3(3.4f, 1.6f, 2.6f)); // Простой коллайдер обломка спутника (коробка).
            int tier = Mathf.Min(2, (ExpeditionIndex - 1) / 3); // Тир удалённости от Луны.
            RuntimeKit.Kenney("SpaceKit", tier == 0 ? "satelliteDish" : "satelliteDish_detailed", frame, new Vector3(0f, 0.1f, 0f), tier == 2 ? 2.4f : 2.0f, Quaternion.Euler(0f, 35f + tier * 40f, tier == 2 ? 18f : 0f)); // Тарелка спутника.
            Material metal = RuntimeKit.Lit("WreckMetal", new Color(0.55f, 0.57f, 0.62f), 0.5f, 0.35f); // Металл обломков.
            Material panel = RuntimeKit.Lit("WreckPanel", new Color(0.12f, 0.16f, 0.34f), 0.3f, 0.5f); // Солнечная панель.
            Material edge = tier == 2 ? RuntimeKit.Lit("WreckAlien", new Color(0.45f, 0.25f, 0.65f), 0.2f, 0.4f, new Color(0.5f, 0.15f, 0.9f)) : RuntimeKit.Lit("WreckFrame", new Color(0.45f, 0.47f, 0.52f), 0.4f, 0.3f); // Каркас.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Bus", frame, new Vector3(1.2f, 0.6f, -0.2f), new Vector3(1.3f, 0.85f, 1.7f), metal, Layers.Prop, false, 0.3f, new Vector3(0f, 20f, 8f)); // Корпус спутника.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SolarPanelL", frame, new Vector3(-0.6f, 0.95f, -0.1f), new Vector3(1.7f, 0.06f, 1.0f), panel, Layers.Prop, false, 0.35f, new Vector3(14f, 0f, 18f)); // Левая панель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SolarPanelR", frame, new Vector3(3.0f, 0.9f, -0.2f), new Vector3(1.7f, 0.06f, 1.0f), panel, Layers.Prop, false, 0.35f, new Vector3(-12f, 0f, -22f)); // Правая панель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Boom", frame, new Vector3(2.4f, 0.8f, -0.2f), new Vector3(1.6f, 0.08f, 0.08f), edge, Layers.Prop, false); // Штанга.
            if (tier == 2) RuntimeKit.Kenney("SpaceKit", "rock_crystals", frame, new Vector3(1.0f, 0.0f, 0.9f), 2.2f, Quaternion.Euler(0f, 40f, 0f)); // Кристаллы на дальних планетах.
            BuildPostalNetwork(); // Почтоматы с письмами вдоль всего маршрута.
        }

        // Расставляет почтоматы с письмами на каждом чекпоинте/ключевой стоянке (7 шт. на маршрут) и заполняет их письмами.
        void BuildPostalNetwork()
        {
            int tier = Mathf.Min(2, (ExpeditionIndex - 1) / 3); // Тир: 0–2 прыжка — люди, 3–6 — гибрид, 7+ — чужое.
            // Письма: первое — прежнее письмо по тиру, остальные — новые письма лунной почтовой сети.
            (string title, string author, string body)[] letters =
            {
                tier == 0 ? (NoteM01Title, NoteM01Author, NoteM01Body) : (tier == 1 ? (NoteH01Title, NoteH01Author, NoteH01Body) : (NoteA01Title, NoteA01Author, NoteA01Body)),
                ("П-02. «Станция „Сирена“»", "Смотритель маяка на гребне",
                 "Если ты читаешь это на первом серпантине, значит, гребень тебя пропустил. Хороший знак.\n\nСлева от дороги — обрыв в каньон, справа — фиолетовые кристаллы. Они поют, когда мимо проходит тяжёлая машина: низко, как турбина. Не отвечай им сигналом, они просто любопытные.\n\nДержись полотна. Здесь красиво, но край у дороги — не край обочины, а край мира."),
                ("П-03. «Тихий прилив»", "Гидролог экспедиции «Море-2»",
                 "Мы искали воду и нашли море. Правда, оно из пыли: индиговые волны застыли между плато, и по ним можно ехать.\n\nНа перевале держи ровный газ: подъём длинный, а на вершине — открытое плато, где солнце кажется ближе. Если увидишь высокий крест из тёмных камней — это наш старый указатель.\n\nОставь в почтомате хоть строчку для тех, кто поедет следом."),
                ("П-04. «Кристальный сад»", "Ботаник-любитель (не спрашивайте)",
                 "Кристаллы у дороги — не минералы. По крайней мере, не только они. Ночью они светятся сами, а днём собирают свет в синие прожилки.\n\nМы посадили один такой у входа в каньон. Через неделю их было три. Ещё через неделю они перегородили бы дорогу, если бы не броневик.\n\nПроезжая мост через поперечный каньон, не смотри вниз долго — там внизу тоже растёт сад."),
                ("П-05. «Последний рейс»", "Водитель «Полярного», борт 07",
                 "Второй серпантин — самый честный участок Луны. Слева стена, справа пропасть, посередине — узкая полоса грунта.\n\nЯ вёл здесь колонну из трёх машин. Дошла одна. Не потому, что другие были хуже, а потому что здесь нельзя спешить: только ровный руль, короткий тормоз и уважение к обрыву.\n\nЕсли у тебя тяжёлый броневик — уважай его инерцию. Он простит скорость, но не простит резкий поворот над каньоном."),
                ("П-06. «Мост над разломом»", "Мостовой инженер смены «Глубина-4»",
                 "Разломы здесь не просто трещины — это швы старой коры. Дно уходит на сорок метров вниз, и там, в синеватой дымке, что-то тускло светится. Не надейся разглядеть — просто держи руль ровно.\n\nНастил металлический, перила старые, но фермы мы проверяли каждую смену. Если начнётся буря — пережди её на безопасной стоянке у чекпоинта, а не посередине пролёта.\n\nИ не сигналь в разлом. Эхо здесь возвращается не сразу и не твоим голосом."),
                ("П-07. «Дымное плато»", "Наблюдатель геотермальной станции «Пар-9»",
                 "Гейзерное плато дышит. Из расщелин поднимается тёплый пар, а камни над ними висят, будто их кто-то забыл опустить. Мы называем их «парящими», хотя учёные спорят до сих пор.\n\nКрупные кристаллы тут светятся даже сквозь пыль — по ним легко держать направление. Только не съезжай в белую дымку у трещин: грунт там рыхлый.\n\nВпереди последний перевал и финишное плато. Ты почти доехал."),
                ("П-08. «Маяк на гребне»", "Автоматический ретранслятор «Луна-Почта-3»",
                 "До финишного плато осталось немного. Впереди — последний подъём и три поворота, а дальше площадка, где пахнет горячим железом и озоном.\n\nМы поставили здесь почтомат, чтобы даже в самый долгий рейс кто-то мог сказать: «Я доехал». Если ты дочитал до этой строки — считай, что сказал.\n\nПроверь топливо, закрой все бронешторки, если начинается буря, и не забудь забрать письмо с собой."),
                ("П-09. «До встречи на финише»", "Штаб экспедиции",
                 "Финишное плато. Дальше — только звёзды, орбитальная карта и следующий мир.\n\nОглянись назад: за спиной остался весь путь — стартовое плато, два серпантина, каньоны, кристальные поля и девять почтоматов. Каждый из них ждал именно тебя.\n\nЗаправь орбитальный модуль у терминала, сядь за руль, нажми M и выбери следующий маршрут. Луна отпускает только тех, кто доехал до конца. Хорошей дороги!")
            };
            // Боковое смещение почтоматов: на старте — справа от дороги, на промежуточных — слева (напротив маяка чекпоинта), на финише — слева на площадке.
            float[] laterals = { 6.2f, -6.2f, -6.2f, -6.2f, -6.2f, -6.2f, -6.2f, -6.2f, -6.0f }; // v1.13: десять почтоматов (по одному на чекпоинт), за кромкой полотна 10,8 м.
            for (int i = 0; i < _checkpointArc.Count; i++) // По всем чекпоинтам/стоянкам.
            {
                float s = _checkpointArc[i]; // Расстояние вдоль трассы.
                float lat = laterals[Mathf.Min(i, laterals.Length - 1)]; // Сторона и смещение.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                Transform frame = MakeSurfaceFrame($"Mailbox_{i}", ground, RoadForwardAt(s), _worldRoot); // Фрейм почтомата.
                Transform root = RuntimeKit.Child("Postbox", frame, Vector3.zero, Quaternion.Euler(0f, lat < 0f ? 180f : 0f, 0f)); // Корпус разворачиваем лицом к дороге.
                Material dark = RuntimeKit.Lit("MailDark", new Color(0.11f, 0.12f, 0.16f), 0.3f, 0.3f); // Тёмный металл.
                Material plate = RuntimeKit.Lit("MailPlate", new Color(0.30f, 0.33f, 0.40f), 0.45f, 0.34f); // Стальная плита.
                Material amber = RuntimeKit.Lit("CapsuleMat", new Color(0.95f, 0.62f, 0.28f), 0.2f, 0.35f, new Color(1.2f, 0.6f, 0.2f)); // Янтарный корпус почтомата.
                Material led = RuntimeKit.Lit("MailLed", new Color(0.40f, 0.92f, 1f), 0f, 0.35f, new Color(0.45f, 1.3f, 1.7f)); // Бирюзовый дисплей.
                Material white = RuntimeKit.Lit("MailWhite", new Color(0.86f, 0.88f, 0.92f), 0.2f, 0.38f); // Светлая панель.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Base", root, new Vector3(0f, 0.16f, 0f), new Vector3(1.05f, 0.16f, 1.05f), dark, Layers.Prop, false, 0.35f); // Основание.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Pedestal", root, new Vector3(0f, 0.62f, 0f), new Vector3(.62f, .74f, .58f), plate, Layers.Prop, false); // Тумба.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Body", root, new Vector3(0f, 1.28f, 0f), new Vector3(.74f, .74f, .64f), amber, Layers.Prop, false, 0.35f); // Янтарный корпус.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Roof", root, new Vector3(0f, 1.69f, 0f), new Vector3(.86f, .10f, .74f), dark, Layers.Prop, false); // Крышка.
                RuntimeKit.Primitive(PrimitiveType.Cube, "FrontPanel", root, new Vector3(-.385f, 1.38f, 0f), new Vector3(.03f, .44f, .50f), plate, Layers.Prop, false); // Передняя панель (лицом к дороге, local -X).
                RuntimeKit.Primitive(PrimitiveType.Cube, "Slot", root, new Vector3(-.405f, 1.22f, 0f), new Vector3(.025f, .09f, .34f), dark, Layers.Prop, false); // Щель для писем.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Display", root, new Vector3(-.406f, 1.48f, 0f), new Vector3(.02f, .16f, .36f), led, Layers.Prop, false, 0.3f); // Светящийся дисплей.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Stamp", root, new Vector3(-.405f, 1.04f, 0f), new Vector3(.02f, .18f, .30f), white, Layers.Prop, false); // Эмблема-конверт.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Antenna", root, new Vector3(.24f, 1.98f, .18f), new Vector3(.04f, .26f, .04f), plate, Layers.Prop, false, 0.4f); // Антенна.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "AntennaTip", root, new Vector3(.24f, 2.25f, .18f), new Vector3(.08f, .08f, .08f), led, Layers.Prop, false); // Огонёк антенны.
                for (int k = 0; k < 4; k++) // Болты по углам основания.
                {
                    float a = (45f + k * 90f) * Mathf.Deg2Rad; // Угол.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "Bolt" + k, root, new Vector3(Mathf.Cos(a) * .42f, .34f, Mathf.Sin(a) * .42f), new Vector3(.08f, .03f, .08f), RuntimeKit.Lit("MailBolt", new Color(0.68f, 0.70f, 0.74f), 0.75f, 0.45f), Layers.Prop, false, 0.4f); // Болт.
                }
                Transform marker = RuntimeKit.Child("MailboxMarker", frame, new Vector3(0f, 2.55f, 0f)); // Маркер для сканера.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Diamond", marker, Vector3.zero, new Vector3(.17f, .17f, .17f), RuntimeKit.Lit("ScannerMarker", new Color(1f, 0.7f, 0.25f), 0f, 0.3f, new Color(2.2f, 1.2f, 0.3f)), Layers.Prop, false, 0.3f, new Vector3(45f, 45f, 0f)); // Ромбик.
                marker.gameObject.SetActive(false); // Скрыт до сканирования.
                AssignRenderLayer(frame, Layers.LargeLandmarks); // v1.11: почтомат-станция у чекпоинта — крупный объект (слой LargeLandmarks).
                Vector3 toRoad = lat > 0f ? -frame.right : frame.right; // Направление к дороге.
                WorldMailbox mb = new WorldMailbox // Создаём запись почтомата.
                {
                    Pos = frame.position + frame.up * 0.95f + toRoad * .62f, // Точка взаимодействия перед почтоматом со стороны дороги.
                    Marker = marker, MarkerUntil = 0f, Index = i, // Маркер и номер.
                    Title = letters[Mathf.Min(i, letters.Length - 1)].title, Author = letters[Mathf.Min(i, letters.Length - 1)].author, Body = letters[Mathf.Min(i, letters.Length - 1)].body // Письмо.
                };
                _mailboxes.Add(mb); // В список.
            }
        }

        // v1.09: ресурсы спавнятся плотными кучками строго вокруг точек интереса (обломки зондов/POI, маяки-чекпоинты,
        // смотровые площадки серпантина, корни больших рощ); вдоль дороги — только редкие одиночные находки (в 3–4 раза реже).
        void BuildPickups()
        {
            Material metal = RuntimeKit.Lit("PickMetal", new Color(0.55f, 0.57f, 0.62f), 0.5f, 0.35f); // Металл.
            Material ice = RuntimeKit.Lit("PickIce", new Color(0.55f, 0.85f, 0.95f), 0.1f, 0.5f, new Color(0.2f, 0.5f, 0.7f)); // Лёд.
            Material board = RuntimeKit.Lit("PickBoard", new Color(0.80f, 0.58f, 0.32f), 0.0f, 0.2f); // Доски.
            Material chip = RuntimeKit.Lit("PickElectronics", new Color(0.16f, 0.5f, 0.36f), 0.2f, 0.3f, new Color(0.1f, 0.5f, 0.3f)); // Электроника.
            Material crystal = RuntimeKit.Lit("PickCrystal", new Color(0.58f, 0.38f, 0.95f), 0.1f, 0.5f, new Color(0.80f, 0.38f, 1.7f)); // Кристалл (яркое свечение для заметности).
            Material polymer = RuntimeKit.Lit("PickPolymer", new Color(0.25f, 0.45f, 0.65f), 0.0f, 0.3f); // Полимеры.
            Material markerMat = RuntimeKit.Lit("ScannerMarker", new Color(1f, 0.7f, 0.25f), 0f, 0.3f, new Color(2.2f, 1.2f, 0.3f)); // Материал маркера сканера.
            // Типы ресурсов (повторяются по кругу вдоль маршрута): id, название, количество, максимум стака, ресурс ли.
            (string id, string name, int count, int maxStack, bool res)[] types =
            {
                ("metal_scrap", "Металлолом", 3, 50, true), ("ice", "Лёд", 2, 50, true), ("planks", "Доска", 1, 50, true),
                ("electronics", "Электроника", 1, 50, true), ("metal_scrap", "Металлолом", 4, 50, true), ("ice", "Лёд", 3, 50, true),
                ("polymer", "Полимеры", 2, 50, true), ("planks", "Доска", 1, 50, true), ("crystal", "Кристалл", 1, 50, true),
                ("electronics", "Электроника", 2, 50, true), ("metal_scrap", "Металлолом", 5, 50, true), ("ice", "Лёд", 2, 50, true),
                ("polymer", "Полимеры", 3, 50, true), ("crystal", "Кристалл", 1, 50, true)
            };
            // Проверка, что место не занято почтоматом, маяком чекпоинта, терминалом или другим ресурсом (по плану, XZ).
            bool Occupied(Vector3 p, float minDist)
            {
                Vector2 a = new Vector2(p.x, p.z); // Точка в плане.
                for (int i = 0; i < _mailboxes.Count; i++) { Vector3 m = _mailboxes[i].Pos; if (Vector2.Distance(a, new Vector2(m.x, m.z)) < minDist) return true; } // Почтоматы.
                for (int i = 0; i < _checkpointPos.Count; i++) { Vector3 m = _checkpointPos[i]; if (Vector2.Distance(a, new Vector2(m.x, m.z)) < minDist) return true; } // Маяки чекпоинтов.
                if (Vector2.Distance(a, new Vector2(_terminalPos.x, _terminalPos.z)) < minDist + 1.0f) return true; // Топливный терминал.
                for (int i = 0; i < _pickups.Count; i++) { Vector3 m = _pickups[i].Pos; if (Vector2.Distance(a, new Vector2(m.x, m.z)) < minDist) return true; } // Уже поставленные ресурсы.
                return false; // Свободно.
            }
            uint st = (uint)(CurrentSeed * 3571 + 97); if (st == 0) st = 1; // Детерминированное состояние.
            int idx = 0; // Номер ресурса (уникальные имена Pickup_*).
            float L = Planet.RouteActualLength; // Длина трассы.
            RoadsidePickupCount = 0; RoadsideSingleCount = 0; RoadsideCrystalCount = 0; ResourceClusterPickupCount = 0; _resourceClusters.Clear(); // v1.09: статистика/список кластеров.

            // v1.09: плотная кучка ресурсов вокруг точки center (XZ; Y берётся из рельефа + lift — для настила смотровой площадки).
            int AddCluster(string kind, Vector3 center, float innerR, float outerR, float lift, (string id, string name, int count)[] items, bool sideLoot, int poiIndex, float absoluteTopY = float.NaN)
            {
                if (items == null || items.Length == 0) return 0; // Нечего спавнить.
                int clusterIndex = _resourceClusters.Count; int added = 0; int n = items.Length; float a0 = LunarMath.Next01(ref st) * Mathf.PI * 2f; // Старт кольца.
                for (int k = 0; k < n; k++) // По предметам кучки: чередуем ближнее/дальнее кольцо, чтобы куча была плотной, но не в одной точке.
                {
                    var it = items[k]; // Предмет.
                    float ang = a0 + k * (Mathf.PI * 2f / n) + (LunarMath.Next01(ref st) - 0.5f) * 0.30f; // Угол по кольцу.
                    float rr = (k % 2 == 0) ? Mathf.Lerp(innerR, Mathf.Lerp(innerR, outerR, 0.45f), LunarMath.Next01(ref st)) : Mathf.Lerp(Mathf.Lerp(innerR, outerR, 0.62f), outerR, LunarMath.Next01(ref st)); // Радиус.
                    Vector3 p = Vector3.zero; bool ok = false; // Точка.
                    for (int attempt = 0; attempt < 4 && !ok; attempt++) // Несколько попыток при занятом месте.
                    {
                        float a = ang + attempt * 1.05f; float r2 = Mathf.Max(innerR * 0.85f, rr - attempt * 0.10f * (outerR - innerR)); // Сдвиг по кольцу/к центру.
                        p = new Vector3(center.x + Mathf.Cos(a) * r2, 0f, center.z + Mathf.Sin(a) * r2); // Точка в плане.
                        if (Occupied(p, 1.30f)) continue; // Занято (плотная посадка: 1,3 м между предметами кучки).
                        ok = true; // Свободно.
                    }
                    if (!ok) continue; // Пропускаем.
                    float fwdS = Mathf.Clamp(Planet.NearestRouteArc(p), 0f, L - 1f); // Ориентация вдоль трассы.
                    float pointLift = float.IsNaN(absoluteTopY) ? lift : (absoluteTopY + 0.05f - Planet.SurfaceHeight(p.x, p.z)); // v1.09: на настиле площадки — точная высота настила в каждой точке кучки (склон под настилом не влияет).
                    WorldPickup rec = SpawnPickup(p, it.id, it.name, it.count, 50, true, RoadForwardAt(fwdS), idx, metal, ice, board, chip, crystal, polymer, markerMat, sideLoot, poiIndex, pointLift, clusterIndex); // Создаём.
                    if (rec == null) continue; // Защита.
                    idx++; added++; // Учтено.
                }
                if (added > 0) { float topY = float.IsNaN(absoluteTopY) ? center.y + lift : absoluteTopY + 0.05f; _resourceClusters.Add(new ResourceClusterInfo { Kind = kind, Center = new Vector3(center.x, topY, center.z), Radius = outerR, Count = added }); ResourceClusterPickupCount += added; } // Регистрируем кластер.
                return added; // Сколько добавили.
            }

            // 1) Редкие одиночные находки вдоль самой дороги: шаг 112 м (было 30 м — в 3,7 раза реже), на серпантине — строго на полке.
            int roadIdx = 0; // Счётчик придорожных находок.
            for (float s0 = 34f; s0 < L - 20f; s0 += 112f) // По всей длине маршрута.
            {
                var d = types[roadIdx % types.Length]; // Тип ресурса.
                float r1 = LunarMath.Next01(ref st), r2 = LunarMath.Next01(ref st); // Случайные числа.
                float side = (roadIdx % 2 == 0) ? 1f : -1f; // Чередуем сторону обочины.
                float lat; // Боковое смещение от оси дороги (в метрах).
                int mode = roadIdx % 7; // Режим размещения.
                if (mode == 0) lat = side * Mathf.Lerp(0.85f, 1.85f, r1); // Прямо на дорожном полотне/кромке.
                else if (mode == 3 || mode == 5) lat = side * Mathf.Lerp(3.6f, 8.6f, r1); // Обочина.
                else lat = side * Mathf.Lerp(5.2f, 11.2f, r1); // Обочина/у камней, но не дальше 11,2 м от оси.
                float s = s0 + (r2 - 0.5f) * 6f; // Небольшой разброс вдоль дороги.
                s = Mathf.Clamp(s, 14f, L - 12f); // Не у самой площадки старта/финиша.
                if (Planet.IsClimbArc(s)) lat = Mathf.Clamp(lat, -ClimbPickupMaxLateral, ClimbPickupMaxLateral); // v1.13: на серпантине ресурсы строго на полке дороги 10,8 м, не над обрывом.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                if (Occupied(ground, 3.5f)) // Место занято (например, кластером у маяка/площадки) — пробуем противоположную обочину/сдвиг.
                {
                    ground = RouteOffsetDir(Mathf.Clamp(s + 6f, 14f, L - 12f), -lat * 0.85f); // Альтернатива.
                    if (Occupied(ground, 3.5f)) { roadIdx++; continue; } // Всё равно занято — пропускаем.
                }
                SpawnPickup(ground, d.id, d.name, d.count, d.maxStack, d.res, RoadForwardAt(s), idx, metal, ice, board, chip, crystal, polymer, markerMat); // Создаём одиночную находку.
                idx++; roadIdx++; RoadsidePickupCount++; RoadsideSingleCount++; // Учтено.
            }
            // 1b) Светящиеся друзы кристаллов вдоль дороги: шаг 240 м (было 64 м — в 3,75 раза реже).
            int crystalIdx = 0; // Номер друзы.
            for (float s0 = 58f; s0 < L - 20f; s0 += 240f) // Каждые ~240 м.
            {
                crystalIdx++; // Следующая друза.
                float r = LunarMath.Next01(ref st); // Случайное смещение.
                float side = (crystalIdx % 2 == 0) ? 1f : -1f; // Чередуем обочины.
                float lat = side * Mathf.Lerp(4.8f, 9.0f, r); // У обочины/камней, но не дальше 9 м от оси.
                float s = Mathf.Clamp(s0 + (LunarMath.Next01(ref st) - 0.5f) * 8f, 16f, L - 12f); // Небольшой разброс вдоль дороги.
                if (Planet.IsClimbArc(s)) lat = Mathf.Clamp(lat, -ClimbPickupMaxLateral, ClimbPickupMaxLateral); // v1.13: на серпантине — на полке дороги 10,8 м.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                if (Occupied(ground, 3.5f)) // Занято — пробуем другую сторону.
                {
                    ground = RouteOffsetDir(Mathf.Clamp(s + 6f, 16f, L - 12f), -lat * 0.85f); // Альтернатива.
                    if (Occupied(ground, 3.5f)) continue; // Всё равно занято — пропускаем.
                }
                SpawnPickup(ground, "crystal", "Кристалл", 1, 50, true, RoadForwardAt(s), idx, metal, ice, board, chip, crystal, polymer, markerMat); // Создаём светящуюся друзу.
                idx++; RoadsidePickupCount++; RoadsideCrystalCount++; // Учтено.
            }

            // 2) Плотные кучки у боковых POI (обломки зондов, буровые вышки, кристальные гроты, грузовые контейнеры) — по 8 предметов вокруг сооружения.
            IReadOnlyList<PlanetTerrain.SidePoi> pois = Planet.SidePois; // Все боковые зоны.
            for (int i = 0; i < pois.Count; i++) // По зонам.
            {
                PlanetTerrain.SidePoi poi = pois[i]; Vector3 c = new Vector3(poi.XZ.x, Planet.SurfaceHeight(poi.XZ.x, poi.XZ.y), poi.XZ.y); // Центр зоны на выровненной площадке.
                switch (poi.Kind) // Тип зоны — своя «начинка» кучи.
                {
                    case 0: // Обломки разбитого зонда.
                        AddCluster("probe_wreck", c, 4.3f, 5.9f, 0f, new (string id, string name, int count)[] { ("electronics", "Электроника", 2), ("metal_scrap", "Металлолом", 4), ("metal_scrap", "Металлолом", 3), ("crystal", "Кристалл", 1), ("polymer", "Полимеры", 2), ("electronics", "Электроника", 1), ("ice", "Лёд", 2), ("metal_scrap", "Металлолом", 2) }, true, i);
                        break;
                    case 1: // Заброшенная буровая установка.
                        AddCluster("drill_rig", c, 4.2f, 5.6f, 0f, new (string id, string name, int count)[] { ("metal_scrap", "Металлолом", 5), ("electronics", "Электроника", 2), ("crystal", "Кристалл", 2), ("polymer", "Полимеры", 2), ("metal_scrap", "Металлолом", 3), ("ice", "Лёд", 2), ("crystal", "Кристалл", 1), ("electronics", "Электроника", 1) }, true, i);
                        break;
                    case 2: // Кристальный грот.
                        AddCluster("crystal_grotto", c, 4.9f, 6.3f, 0f, new (string id, string name, int count)[] { ("crystal", "Кристалл", 2), ("crystal", "Кристалл", 1), ("ice", "Лёд", 3), ("electronics", "Электроника", 1), ("crystal", "Кристалл", 2), ("ice", "Лёд", 2), ("crystal", "Кристалл", 1), ("crystal", "Кристалл", 1) }, true, i);
                        break;
                    default: // Разбитые грузовые контейнеры.
                        AddCluster("cargo_containers", c, 4.6f, 6.3f, 0f, new (string id, string name, int count)[] { ("polymer", "Полимеры", 3), ("electronics", "Электроника", 2), ("metal_scrap", "Металлолом", 5), ("planks", "Доска", 2), ("polymer", "Полимеры", 2), ("metal_scrap", "Металлолом", 3), ("electronics", "Электроника", 1), ("planks", "Доска", 1) }, true, i);
                        break;
                }
            }

            // 3) Кучки у маяков-чекпоинтов (по 5 предметов с внешней стороны маяка; стартовый маяк слева занят лендером — кучка у правой обочины рядом со стартом).
            int nCp = _checkpointArc.Count; // Число чекпоинтов (9).
            for (int i = 0; i < nCp; i++) // По чекпоинтам.
            {
                (string id, string name, int count)[] items = (i % 3 == 0) // Набор зависит от номера чекпоинта.
                    ? new (string id, string name, int count)[] { ("metal_scrap", "Металлолом", 3), ("ice", "Лёд", 2), ("electronics", "Электроника", 1), ("crystal", "Кристалл", 1), ("polymer", "Полимеры", 2) }
                    : (i % 3 == 1)
                    ? new (string id, string name, int count)[] { ("metal_scrap", "Металлолом", 4), ("polymer", "Полимеры", 2), ("ice", "Лёд", 2), ("crystal", "Кристалл", 1), ("electronics", "Электроника", 1) }
                    : new (string id, string name, int count)[] { ("ice", "Лёд", 3), ("metal_scrap", "Металлолом", 3), ("crystal", "Кристалл", 2), ("polymer", "Полимеры", 2), ("electronics", "Электроника", 1) };
                if (i == 0) // Стартовая стоянка: кучка у правой обочины в 7,5 м от старта (маяк слева занят «Орлом» и ровером).
                {
                    Vector3 c0 = RouteOffsetDir(7.5f, 7.6f); AddCluster("checkpoint_beacon", c0, 1.3f, 2.5f, 0f, items, false, -1); continue; // Кучка у старта.
                }
                bool summit = i == nCp - 1; float sb = _checkpointArc[i]; // Вершина/обычный.
                float latC = summit ? 16.4f : 8.9f; // Центр кучки с внешней стороны маяка: маяк на 11 м (вершина, пьедестал 2,3 м) или на 5 м (обычный).
                Vector3 c = RouteOffsetDir(Mathf.Clamp(sb + (summit ? 0f : 0.4f), 4f, L - 3f), latC); // Точка на площадке/полке.
                AddCluster("checkpoint_beacon", c, summit ? 1.4f : 1.5f, summit ? 2.6f : 2.3f, 0f, items, false, -1); // Кучка вокруг маяка.
            }

            // 4) Кучки на смотровых площадках серпантина (по 8 предметов на настиле; lift поднимает их с грунта склона на уровень DeckY).
            for (int i = 0; i < _overlookSites.Count; i++) // По площадкам.
            {
                OverlookSite site = _overlookSites[i]; Vector3 pc = site.PileCenter; float surf = Planet.SurfaceHeight(pc.x, pc.z); // Точка под кучкой (склон под настилом).
                Vector3 c = new Vector3(pc.x, surf, pc.z); // Центр кучи на настиле.
                AddCluster("overlook", c, 1.1f, 2.5f, 0f, new (string id, string name, int count)[] { ("electronics", "Электроника", 2), ("crystal", "Кристалл", 2), ("metal_scrap", "Металлолом", 3), ("polymer", "Полимеры", 2), ("ice", "Лёд", 3), ("crystal", "Кристалл", 1), ("planks", "Доска", 2), ("metal_scrap", "Металлолом", 4) }, false, -1, site.DeckY);
            }

            // 5) Кучки у корней больших рощ (по 8 предметов вокруг ствола патриарха: кристаллы/лёд/полимеры/металл).
            for (int i = 0; i < _groveSites.Count; i++) // По рощам.
            {
                GroveSite site = _groveSites[i]; Vector3 c = new Vector3(site.Center.x, Planet.SurfaceHeight(site.Center.x, site.Center.z), site.Center.z); // Центр рощи.
                AddCluster("grove_roots", c, 2.75f, 4.75f, 0f, new (string id, string name, int count)[] { ("crystal", "Кристалл", 2), ("crystal", "Кристалл", 1), ("ice", "Лёд", 3), ("crystal", "Кристалл", 1), ("polymer", "Полимеры", 2), ("crystal", "Кристалл", 2), ("metal_scrap", "Металлолом", 3), ("ice", "Лёд", 2) }, false, -1);
            }

            Debug.Log($"[LunarVan] Pickups (v1.09): total={_pickups.Count}, roadsideSingles={RoadsidePickupCount} (ribbon={RoadsideSingleCount}, crystals={RoadsideCrystalCount}; step 112/240 m), clusterItems={ResourceClusterPickupCount}, clusters={_resourceClusters.Count} [{ClusterSummary()}]"); // Лог.
        }

        // Создаёт визуал одного ресурса (существующие префабы-примитивы: металл, лёд, доски, электроника, кристалл, полимеры) и добавляет его в _pickups.
        WorldPickup SpawnPickup(Vector3 ground, string id, string name, int count, int maxStack, bool res, Vector3 forward, int idx,
            Material metal, Material ice, Material board, Material chip, Material crystal, Material polymer, Material markerMat,
            bool sideLoot = false, int poiIndex = -1, float lift = 0f, int clusterIndex = -1)
        {
            ItemDef pdef = ItemCatalog.Get(id, name, maxStack, res); // v0.83: единый itemId/название/лимит стака из каталога.
            id = pdef.Id; name = pdef.DisplayName; maxStack = pdef.MaxStack; res = pdef.IsResource;
            Transform frame = MakeSurfaceFrame($"Pickup_{id}_{idx}", ground, forward, _worldRoot, lift); // v1.09: фрейм на земле или на настиле смотровой площадки (lift).
            GameObject visual = RuntimeKit.Child("Visual", frame, new Vector3(0f, 0.18f, 0f)).gameObject; // Контейнер визуала.
            if (id == "metal_scrap") { RuntimeKit.Primitive(PrimitiveType.Cube, "PlateA", visual.transform, new Vector3(-0.12f, 0.05f, 0f), new Vector3(0.55f, 0.08f, 0.35f), metal, Layers.Prop, false, 0.35f, new Vector3(0f, 20f, 8f)); RuntimeKit.Primitive(PrimitiveType.Cube, "PlateB", visual.transform, new Vector3(0.14f, 0.14f, 0.05f), new Vector3(0.45f, 0.07f, 0.3f), metal, Layers.Prop, false, 0.35f, new Vector3(10f, -30f, -8f)); } // Кучка металла.
            else if (id == "ice") { for (int k = 0; k < 3; k++) RuntimeKit.Primitive(PrimitiveType.Cube, "Ice" + k, visual.transform, new Vector3((k - 1) * 0.22f, 0.22f + k * 0.06f, (k % 2) * 0.12f), new Vector3(0.26f, 0.55f + k * 0.15f, 0.26f), ice, Layers.Prop, false, 0.5f, new Vector3(18f * (k - 1), 35f * k, 14f * (k - 1))); } // Кристаллы льда.
            else if (id == "planks") { RuntimeKit.Primitive(PrimitiveType.Cube, "BoardA", visual.transform, new Vector3(0f, 0.06f, 0f), new Vector3(0.32f, 0.07f, 1.9f), board, Layers.Prop, false, 0.2f, new Vector3(0f, 15f, 0f)); RuntimeKit.Primitive(PrimitiveType.Cube, "BoardB", visual.transform, new Vector3(0.12f, 0.14f, 0.1f), new Vector3(0.32f, 0.07f, 1.9f), board, Layers.Prop, false, 0.2f, new Vector3(0f, 22f, 0f)); } // Стопка досок.
            else if (id == "electronics") { RuntimeKit.Primitive(PrimitiveType.Cube, "ChipBox", visual.transform, new Vector3(0f, 0.16f, 0f), new Vector3(0.42f, 0.3f, 0.32f), chip, Layers.Prop, false); RuntimeKit.Primitive(PrimitiveType.Cube, "ChipLight", visual.transform, new Vector3(0f, 0.32f, -0.085f), new Vector3(0.22f, 0.07f, 0.02f), RuntimeKit.Lit("PickLight", new Color(1f, 0.8f, 0.3f), 0f, 0.2f, new Color(1f, 0.7f, 0.2f)), Layers.Prop, false); } // Коробка с микросхемами.
            else if (id == "crystal") // Светящаяся друза кристаллов на каменном основании: несколько шардов с ярким emission и ореол-свечение.
            {
                Material rockBase = RuntimeKit.Lit("PickCrystalRock", new Color(0.13f, 0.11f, 0.20f), 0.2f, 0.28f); // Тёмное основание-порода.
                Material glowMat = RuntimeKit.Lit("PickCrystalGlow", new Color(0.82f, 0.62f, 1f), 0f, 0.35f, new Color(1.3f, 0.65f, 2.4f)); // Яркое свечение для заметности.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "CrystalRock", visual.transform, new Vector3(0f, -0.10f, 0f), new Vector3(0.62f, 0.09f, 0.62f), rockBase, Layers.Prop, false, 0.3f); // Каменная подложка.
                RuntimeKit.Primitive(PrimitiveType.Cube, "CrystalA", visual.transform, new Vector3(0f, 0.44f, 0f), new Vector3(0.30f, 0.86f, 0.30f), crystal, Layers.Prop, false, 0.55f, new Vector3(0f, 35f, 0f)); // Главный шард.
                RuntimeKit.Primitive(PrimitiveType.Cube, "CrystalB", visual.transform, new Vector3(-0.24f, 0.30f, 0.10f), new Vector3(0.22f, 0.56f, 0.22f), crystal, Layers.Prop, false, 0.5f, new Vector3(14f, 20f, 28f)); // Боковой шард слева.
                RuntimeKit.Primitive(PrimitiveType.Cube, "CrystalC", visual.transform, new Vector3(0.24f, 0.27f, -0.08f), new Vector3(0.20f, 0.50f, 0.20f), crystal, Layers.Prop, false, 0.5f, new Vector3(-12f, 60f, -26f)); // Боковой шард справа.
                RuntimeKit.Primitive(PrimitiveType.Cube, "CrystalD", visual.transform, new Vector3(0.05f, 0.20f, 0.28f), new Vector3(0.16f, 0.38f, 0.16f), glowMat, Layers.Prop, false, 0.5f, new Vector3(22f, 15f, 8f)); // Маленький яркий шард.
                GameObject halo = RuntimeKit.Primitive(PrimitiveType.Sphere, "CrystalGlow", visual.transform, new Vector3(0f, 0.52f, 0f), new Vector3(0.95f, 0.95f, 0.95f), glowMat, Layers.Prop, false); // Мягкое светящееся облачко-ореол.
                Renderer hr = halo.GetComponent<Renderer>(); if (hr != null) { hr.shadowCastingMode = ShadowCastingMode.Off; hr.receiveShadows = false; } // Ореол не отбрасывает теней.
            } // Кристалл.
            else // v0.86: любой другой предмет (инструмент/экипировка/расходник/компонент) — 3D-модель из HandItemModels, чтобы выброшенная вещь была видна в мире.
            {
                GameObject model = HandItemModels.Build(id, visual.transform, "DroppedModel"); // Модель предмета (Blender-префаб или примитивы).
                if (model != null)
                {
                    model.transform.localPosition = new Vector3(0f, 0.26f, 0f); model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // Перед игроком, лицом к камере.
                    model.transform.localScale = Vector3.one * 1.5f; RuntimeKit.SetLayer(model, Layers.Prop); // Масштаб/слой для подбора (заметно на грунте).
                }
            }
            Transform marker = RuntimeKit.Child("ScannerMarker", frame, new Vector3(0f, 1.25f, 0f)); // Маркер для сканера.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Diamond", marker, Vector3.zero, new Vector3(0.16f, 0.16f, 0.16f), markerMat, Layers.Prop, false, 0.3f, new Vector3(45f, 45f, 0f)); // Ромбик.
            marker.gameObject.SetActive(false); // Скрыт до сканера.
            WorldPickup rec = new WorldPickup { Go = visual, Id = id, Name = name, Count = count, MaxStack = maxStack, Resource = res, Pos = frame.position + frame.up * 0.6f, Marker = marker, Taken = false, SideLoot = sideLoot, PoiIndex = poiIndex, ClusterIndex = clusterIndex, DroppedCount = count }; // Запоминаем (включая признак бокового лута и индекс кластера v1.09).
            rec.Index = _pickups.Count; // Сетевой индекс = позиция в списке.
            _pickups.Add(rec); // В список.
            // v0.69: сразу подключаем детализированную модель ресурса (дорога/боковые кристаллы); боковой лут-кофр биндится после BuildWorldDressing.
            if (!sideLoot || id == "crystal") BindResourcePickupVisual(rec);
            EnsurePickupCollider(rec); // v0.77: точный триггер подбора по габаритам визуала.
            return rec; // Возвращаем запись.
        }

        // v0.86: локальный спавн выброшенного из инвентаря предмета в мире (хост/оффлайн или применение сетевого снимка).
        // Создаёт 3D-модель (Blender-префаб ресурса/инструмента или примитивы), коллайдер подбора, маркер и запись WorldPickup.
        // keyOverride — стабильный ключ из сетевого снимка; пустой — генерируем новый (хост/оффлайн).
        public WorldPickup SpawnDroppedPickupLocal(string id, string name, int count, Vector3 pos, Vector3 forward, string keyOverride = null, Vector3 throwVelocity = default, int hotbarSlot = -1, long ownerClientId = -1)
        {
            if (count <= 0 || string.IsNullOrWhiteSpace(id)) return null; // Нечего спавнить.
            ItemDef def = ItemCatalog.Get(id, name, 0, null); // Единый itemId/название/лимит стака.
            Material metal = RuntimeKit.Lit("PickMetal", new Color(0.55f, 0.57f, 0.62f), 0.5f, 0.35f); // Материалы совпадают с BuildPickups (кэш RuntimeKit.Lit вернёт те же).
            Material ice = RuntimeKit.Lit("PickIce", new Color(0.55f, 0.85f, 0.95f), 0.1f, 0.5f, new Color(0.2f, 0.5f, 0.7f));
            Material board = RuntimeKit.Lit("PickBoard", new Color(0.80f, 0.58f, 0.32f), 0.0f, 0.2f);
            Material chip = RuntimeKit.Lit("PickElectronics", new Color(0.16f, 0.5f, 0.36f), 0.2f, 0.3f, new Color(0.1f, 0.5f, 0.3f));
            Material crystal = RuntimeKit.Lit("PickCrystal", new Color(0.58f, 0.38f, 0.95f), 0.1f, 0.5f, new Color(0.80f, 0.38f, 1.7f));
            Material polymer = RuntimeKit.Lit("PickPolymer", new Color(0.25f, 0.45f, 0.65f), 0.0f, 0.3f);
            Material markerMat = RuntimeKit.Lit("ScannerMarker", new Color(1f, 0.7f, 0.25f), 0f, 0.3f, new Color(2.2f, 1.2f, 0.3f));
            string baseKey = !string.IsNullOrEmpty(keyOverride) ? keyOverride : "drop_" + (_nextDropKey++); // Стабильный ключ (хост/клиент совпадают по снимку).
            WorldPickup rec = SpawnPickup(pos, def.Id, def.DisplayName, Mathf.Min(count, def.MaxStack), def.MaxStack, def.IsResource, forward, _pickups.Count, metal, ice, board, chip, crystal, polymer, markerMat, false, -1);
            if (rec != null)
            {
                rec.Dropped = true; rec.NetKey = baseKey; rec.DropKey = baseKey; rec.DropForward = forward; rec.DroppedCount = rec.Count; LastDroppedPickup = rec; rec.HotbarSlotIndex = hotbarSlot; rec.OwnerClientId = ownerClientId; // v1.50: запоминаем слот хотбара и владельца.
                _droppedByKey[baseKey] = rec; // Регистрируем по ключу (независимо от индекса _pickups).
                _dynamicByKey[baseKey] = rec; // v1.43: единый реестр динамических предметов.
                if (count > def.MaxStack) // Если стак больше лимита — остаток отдельными стаками рядом (редкий случай).
                {
                    int left = count - def.MaxStack; int extraNo = 1;
                    while (left > 0)
                    {
                        int part = Mathf.Min(def.MaxStack, left); left -= part; string extraKey = baseKey + "_" + extraNo++; // Уникальный ключ остатка.
                        WorldPickup extra = SpawnPickup(pos + new Vector3(0.35f * (_pickups.Count - rec.Index), 0f, 0f), def.Id, def.DisplayName, part, def.MaxStack, def.IsResource, forward, _pickups.Count, metal, ice, board, chip, crystal, polymer, markerMat, false, -1);
                        if (extra == null) break;
                        extra.Dropped = true; extra.NetKey = extraKey; extra.DropKey = extraKey; extra.DropForward = forward; extra.DroppedCount = extra.Count; _droppedByKey[extraKey] = extra; _dynamicByKey[extraKey] = extra; // Остаток тоже по ключу.
                    }
                }
            }
            if (rec != null) // v1.48: любой выброшенный/брошенный предмет — физический объект с активными коллайдерами.
            {
                Transform frame = rec.Go.transform.parent; // Фрейм-контейнер (визуал + маркер) под _worldRoot.
                if (frame != null)
                {
                    rec.Go.layer = Layers.Interactable; // Слой подбора/взаимодействия (не блокирует движение игрока).
                    BoxCollider bc = rec.HitCollider as BoxCollider; if (bc == null) bc = rec.Go.GetComponent<BoxCollider>(); if (bc == null) bc = rec.Go.AddComponent<BoxCollider>(); // Коллайдер визуала.
                    bc.enabled = true; bc.isTrigger = false; FitBoxColliderToVisual(bc, rec.Go.transform); rec.HitCollider = bc; // Активный НЕ-триггер коллайдер.
                    PickupItem item = frame.GetComponent<PickupItem>(); if (item == null) item = frame.gameObject.AddComponent<PickupItem>(); item.World = this; item.Record = rec; item.NetKey = baseKey; // Компонент подбора по E.
                    if (Application.isPlaying && frame.GetComponent<Unity.Netcode.NetworkObject>() == null) frame.gameObject.AddComponent<Unity.Netcode.NetworkObject>(); // v1.48: сетевой NetworkObject-маркер выброшенного предмета.
                    ThrownPickupFlight flight = frame.GetComponent<ThrownPickupFlight>(); if (flight == null) flight = frame.gameObject.AddComponent<ThrownPickupFlight>(); // Физический полёт/падение.
                    bool thrown = throwVelocity.sqrMagnitude > 0.01f; // Бросок (Q) или обычный выброс.
                    Vector3 start = new Vector3(pos.x, frame.position.y + (thrown ? 1.15f : 0.35f), pos.z); // Старт: высота руки при броске / небольшой подъём при выбросе (падает под гравитацией).
                    flight.Begin(this, rec, start, throwVelocity); // Принудительно включает Rigidbody/гравитацию/коллайдеры и задаёт скорость.
                }
            }
            return rec; // Созданная запись (или null).
        }

        // v1.46: бросить предмет из руки (удержание Q) — с баллистическим полётом и сбиванием игрока при попадании.
        public WorldPickup ThrowPickupItem(string id, string name, int count, Vector3 pos, Vector3 forward, Vector3 velocity, int hotbarSlot = -1, long ownerClientId = -1)
        {
            if (count <= 0 || string.IsNullOrWhiteSpace(id)) return null; // Нечего бросать.
            ItemDef def = ItemCatalog.Get(id, name, 0, null); // Канонический itemId.
            if (CoopNetwork.IsConnectedClient && !CoopNetwork.IsHost) // v1.73: клиент кооп-сессии — предиктивный локальный спавн/полёт + запрос серверу с тем же ключом.
            {
                string key = "c" + CoopNetwork.LocalOwnerId + "_" + (_nextDropKey++); // Уникальный клиентский ключ (сервер создаст предмет с тем же ключом).
                WorldPickup predicted = SpawnDroppedPickupLocal(def.Id, def.DisplayName, count, pos, forward, key, velocity, hotbarSlot, CoopNetwork.LocalOwnerId); // Мгновенный локальный визуал/полёт (без ожидания RTT).
                if (CoopNetwork.Session != null) CoopNetwork.Session.RequestThrowPickupServerRpc(def.Id, def.DisplayName, count, pos, forward, velocity, hotbarSlot, key); // Запрос серверу (владелец — отправитель).
                return predicted; // Уже виден/летит локально; эхо-снимок сервера распознает ключ и не задублирует.
            }
            WorldPickup rec = SpawnDroppedPickupLocal(def.Id, def.DisplayName, count, pos, forward, null, velocity, hotbarSlot, ownerClientId); // Локальный/хост-спавн с полётом.
            if (CoopNetwork.IsCoopActive) CoopNetwork.NotifyWorldChanged(); // Ускоряем отправку снимка клиентам.
            if (rec != null && CoopNetwork.IsHost && CoopNetwork.Session != null) CoopNetwork.Session.BroadcastThrownPickup(rec, pos, forward, velocity); // Мгновенно запускаем полёт у всех клиентов.
            return rec;
        }

        // v1.46/v1.50: клиент создаёт брошенный предмет по RPC хоста (тот же старт/скорость/слот/владелец).
        public void ApplyThrownPickupNetwork(string key, string id, string name, int count, Vector3 pos, Vector3 forward, Vector3 velocity, int hotbarSlot = -1, long ownerClientId = -1)
        {
            if (string.IsNullOrWhiteSpace(id) || count <= 0) return; // Защита.
            string k = string.IsNullOrEmpty(key) ? ("throw_" + _nextDropKey++) : key; // Ключ.
            WorldPickup rec; if (!_droppedByKey.TryGetValue(k, out rec) || rec == null) rec = SpawnDroppedPickupLocal(id, name, count, pos, forward, k, velocity, hotbarSlot, ownerClientId); // Создаём с полётом, если ещё нет.
        }

        // v0.86: выброс предмета из инвентаря игроком. Клиент коопа отправляет запрос хосту (Radmin VPN), хост/оффлайн спавнит локально и рассылает снимком.
        public WorldPickup DropPickupItem(string id, string name, int count, Vector3 pos, Vector3 forward, int hotbarSlot = -1, long ownerClientId = -1)
        {
            if (count <= 0 || string.IsNullOrWhiteSpace(id)) return null; // Нечего выбрасывать.
            ItemDef def = ItemCatalog.Get(id, name, 0, null); // Канонический itemId.
            if (CoopNetwork.IsConnectedClient && !CoopNetwork.IsHost) // v1.73: клиент кооп-сессии — мгновенный локальный выброс + запрос серверу с тем же ключом.
            {
                string key = "c" + CoopNetwork.LocalOwnerId + "_" + (_nextDropKey++); // Уникальный клиентский ключ (сервер создаст предмет с тем же ключом).
                WorldPickup predicted = SpawnDroppedPickupLocal(def.Id, def.DisplayName, count, pos, forward, key, default, hotbarSlot, CoopNetwork.LocalOwnerId); // Мгновенный локальный визуал/падение.
                if (CoopNetwork.Session != null) CoopNetwork.Session.RequestDropPickupServerRpc(def.Id, def.DisplayName, count, pos, forward, hotbarSlot, key); // Запрос серверу (владелец — отправитель).
                return predicted; // Уже виден локально; эхо-снимок сервера распознает ключ и не задублирует.
            }
            WorldPickup rec = SpawnDroppedPickupLocal(def.Id, def.DisplayName, count, pos, forward, null, default, hotbarSlot, ownerClientId); // Локальный/хост-спавн.
            if (CoopNetwork.IsCoopActive) CoopNetwork.NotifyWorldChanged(); // Ускоряем отправку снимка клиентам.
            if (rec != null && CoopNetwork.IsHost && CoopNetwork.Session != null) CoopNetwork.Session.BroadcastDroppedPickup(rec); // v1.43: мгновенно создаём брошенный предмет у всех клиентов.
            return rec;
        }

        // v0.86: снимок выброшенных предметов для CoopWorldSnapshot (стабильные ключи + признак «подобран»).
        public DroppedPickupNet[] CaptureDroppedPickupsNetwork()
        {
            List<DroppedPickupNet> list = new List<DroppedPickupNet>(); // Результат.
            for (int i = 0; i < _pickups.Count; i++)
            {
                WorldPickup p = _pickups[i]; if (p == null || !p.Dropped) continue; // Только выброшенные игроками.
                string key = !string.IsNullOrEmpty(p.DropKey) ? p.DropKey : "drop_idx_" + i; // Защита от старых записей без ключа.
                list.Add(new DroppedPickupNet { key = key, id = p.Id, name = p.Name, count = Mathf.Max(1, p.Count), pos = p.Pos, forward = p.DropForward, taken = p.Taken, hotbarSlot = p.HotbarSlotIndex, ownerClientId = p.OwnerClientId }); // Данные для спавна/состояния у клиентов (v1.50: слот/владелец).
            }
            return list.ToArray(); // JSON-сериализуемый массив.
        }

        // v0.86: клиент применяет список выброшенных предметов от хоста — создаёт недостающие по ключу и применяет признак «подобран».
        // Не зависит от совпадения индексов _pickups (осколки жил могут добавляться в разном порядке у разных игроков).
        public void ApplyDroppedPickupsNetwork(DroppedPickupNet[] list)
        {
            if (list == null) return; // Нет данных (старый хост).
            for (int i = 0; i < list.Length; i++)
            {
                DroppedPickupNet d = list[i]; if (d == null || string.IsNullOrWhiteSpace(d.id) || d.count <= 0) continue; // Защита.
                string key = !string.IsNullOrEmpty(d.key) ? d.key : "drop_idx_" + i; // Ключ (совместимость со старым снимком).
                WorldPickup rec; if (!_droppedByKey.TryGetValue(key, out rec) || rec == null) rec = SpawnDroppedPickupLocal(d.id, d.name, d.count, d.pos, d.forward, key, default, d.hotbarSlot, d.ownerClientId); // Создаём локальную копию, если ещё нет (v1.50: слот/владелец).
                if (d.taken) MarkDroppedPickupTakenNetwork(key); // Уже подобран кем-то — скрываем.
            }
        }

        // v0.86: список ключей уже подобранных выброшенных предметов (клиент отправляет хосту запросы по ключу, не по индексу).
        public string[] CaptureTakenDroppedKeys()
        {
            List<string> keys = new List<string>(); // Результат.
            for (int i = 0; i < _pickups.Count; i++)
            {
                WorldPickup p = _pickups[i]; if (p == null || !p.Dropped || !p.Taken || string.IsNullOrEmpty(p.DropKey)) continue;
                keys.Add(p.DropKey);
            }
            return keys.ToArray();
        }

        // v0.86: отметить выброшенный предмет подобранным по сетевому ключу (хост или применение снимка у клиента).
        public void MarkDroppedPickupTakenNetwork(string key)
        {
            MarkDynamicPickupTakenNetwork(key); // v1.43: единый реестр динамических предметов.
        }

        // Расставляет крупные камни (Kenney) вдоль маршрута, чтобы мир не выглядел пустым.
        void BuildSceneryProps()
        {
            uint st = (uint)(CurrentSeed * 7919 + 13); if (st == 0) st = 1; // Детерминированное состояние.
            string[] rocks = { "rock_largeA", "rock_largeB", "rocks_smallA", "rocks_smallB" }; // Модели камней.
            for (float s = 22f; s < Planet.RouteActualLength - 22f; s += 58f) // Каждые 58 м.
            {
                float lat = (LunarMath.Next01(ref st) < 0.5f ? -1f : 1f) * Mathf.Lerp(8f, 20f, LunarMath.Next01(ref st)); // Сторона и удалённость от дороги.
                Vector3 dir = RouteOffsetDir(s + LunarMath.Next01(ref st) * 22f, lat); // Точка на поверхности.
                Transform frame = MakeSurfaceFrame($"Rock_{s:0}", dir, RoadForwardAt(s), _worldRoot); // Фрейм.
                AddDecorTag(frame.gameObject, 1, 1f, 1f); // v1.53: крупные камни — на слой крупных ориентиров (без резкого появления/исчезновения).
                string model = rocks[(int)(LunarMath.Next01(ref st) * rocks.Length) % rocks.Length]; // Выбор модели.
                float scale = model.StartsWith("rock_large") ? Mathf.Lerp(2.4f, 4.2f, LunarMath.Next01(ref st)) : Mathf.Lerp(2.2f, 3.6f, LunarMath.Next01(ref st)); // Размер.
                AddSolidSphere(frame, new Vector3(0f, 0.75f, 0f), scale * 0.62f); // Простой сферический коллайдер камня.
                RuntimeKit.Kenney("SpaceKit", model, frame, new Vector3(0f, 0.05f, 0f), scale, Quaternion.Euler(0f, LunarMath.Next01(ref st) * 360f, 0f)); // Камень.
            }
            // Пара крупных камней у старта — для красоты кадра.
            foreach ((float s, float lat, string model, float scale) in new[] { (8f, -18f, "rock_largeA", 4.0f), (22f, 16f, "rock_largeB", 3.6f), (30f, -15f, "rock_crystals", 2.4f) })
            {
                Vector3 dir = RouteOffsetDir(s, lat); // Направление.
                Transform frame = MakeSurfaceFrame("StartRock_" + model + s, dir, RoadForwardAt(s), _worldRoot); // Фрейм.
                AddDecorTag(frame.gameObject, 1, 1.3f, 1f); // v1.53: стартовые камни — крупный декор (без дистанционного скрытия).
                AddSolidSphere(frame, new Vector3(0f, 0.75f, 0f), scale * 0.62f); // Простой сферический коллайдер камня.
                RuntimeKit.Kenney("SpaceKit", model, frame, new Vector3(0f, 0.05f, 0f), scale, Quaternion.Euler(0f, s * 17f, 0f)); // Модель.
            }
        }

        // Проверяет, не слишком ли близко точка s к какому-либо чекпоинту (чтобы декор не перекрывал стоянки).
        bool NearCheckpointArc(float s, float margin)
        {
            for (int i = 0; i < _checkpointArc.Count; i++) if (Mathf.Abs(_checkpointArc[i] - s) < margin) return true; // Рядом с чекпоинтом.
            return false; // Свободно.
        }

        // Дополнительное фантазийное окружение вдоль трассы: светящиеся кристальные поля, скалы-шпили и тёмные монолиты с рунами.
        void BuildFantasyProps()
        {
            Material cyan = RuntimeKit.Lit("CrystalCyan", new Color(0.22f, 0.85f, 1f), 0.1f, 0.55f, new Color(0.25f, 1.0f, 1.3f)); // Светящийся бирюзовый кристалл.
            Material violet = RuntimeKit.Lit("CrystalViolet", new Color(0.62f, 0.32f, 1f), 0.1f, 0.5f, new Color(0.55f, 0.25f, 1.2f)); // Светящийся фиолетовый.
            Material magenta = RuntimeKit.Lit("CrystalMagenta", new Color(1f, 0.34f, 0.72f), 0.1f, 0.5f, new Color(1.1f, 0.25f, 0.7f)); // Светящийся малиновый.
            Material amber = RuntimeKit.Lit("CrystalAmber", new Color(1f, 0.68f, 0.22f), 0.1f, 0.5f, new Color(1.1f, 0.65f, 0.2f)); // Светящийся янтарный.
            Material[] crystalMats = { cyan, violet, magenta, amber }; // Палитра кристаллов.
            Material baseRock = RuntimeKit.Lit("FantasyRockDark", new Color(0.14f, 0.11f, 0.22f), 0.25f, 0.3f); // Тёмная базальтовая порода.
            Material monolithMat = RuntimeKit.Lit("FantasyMonolith", new Color(0.20f, 0.15f, 0.34f), 0.4f, 0.38f); // Тёмный индиговый монолит.
            Material runeCyan = RuntimeKit.Lit("RuneCyan", new Color(0.35f, 0.92f, 1f), 0f, 0.35f, new Color(0.3f, 1.1f, 1.4f)); // Светящаяся руна.
            Material runeMagenta = RuntimeKit.Lit("RuneMagenta", new Color(1f, 0.42f, 0.80f), 0f, 0.35f, new Color(1.1f, 0.3f, 0.8f)); // Розовая руна.
            uint st = (uint)(CurrentSeed * 6421 + 53); if (st == 0) st = 1; // Детерминированное состояние.
            float L = Planet.RouteActualLength; // Длина маршрута.
            // --- Светящиеся кристальные поля вдоль трассы (в 11,5–24 м от оси, в прямой видимости, но не на дороге) ---
            int ci = 0; // Номер поля.
            for (float s = 44f; s < L - 30f; s += 82f) // Каждые 82 м.
            {
                ci++; // Следующее поле.
                if (NearCheckpointArc(s, 15f)) continue; // Не мешаем стоянкам и безопасным площадкам.
                float side = (ci % 2 == 0) ? 1f : -1f; // Сторона.
                // Ищем ровное место: сначала дальше от оси (16–23 м), а на склонах/у каньонов — на широкой плоской полке у края дороги (10–10,8 м, вне полосы движения).
                float[] cand = { 20f, 23f, 16f, 10.8f, 10.0f }; // Кандидаты бокового смещения.
                float lat = side * 10.4f; // Запасной вариант — край широкой плоской полки (жила не мешает проезду и доступна для добычи).
                for (int c = 0; c < cand.Length; c++) // По кандидатам.
                {
                    Vector3 gp = RouteOffsetDir(s, side * cand[c]); const float e = 2.2f; // Точка и шаг градиента.
                    float sx = (Planet.SurfaceHeight(gp.x + e, gp.z) - Planet.SurfaceHeight(gp.x - e, gp.z)) / (2f * e), sz = (Planet.SurfaceHeight(gp.x, gp.z + e) - Planet.SurfaceHeight(gp.x, gp.z - e)) / (2f * e); // Уклон.
                    if (Mathf.Sqrt(sx * sx + sz * sz) <= 0.25f) { lat = side * cand[c]; break; } // Ровно — подходит (жила доступна для добычи).
                }
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                Transform frame = MakeSurfaceFrame($"CrystalField_{ci}", ground, RoadForwardAt(s), _worldRoot); // Фрейм поля.
                SinkCrystalFrame(frame); // v1.57: Raycast до рельефа и заглубление основания на 0.38 м — кристалл не висит над склоном.
                AddDecorTag(frame.gameObject, 1, 1.0f, 1f, new[] { "ShardSmallA", "ShardSmallB" }); // Крупный декор; на упрощённом LOD мелкие шарды скрываются.
                AddSolidSphere(frame, new Vector3(0f, 0.9f, 0f), 2.3f); // Простой сферический коллайдер кристального поля.
                int colorIdx = (ci + CurrentSeed) & 3; // Индекс цвета поля.
                Material cm = crystalMats[colorIdx]; // Цвет кристаллов поля.
                Color[] lightColors = { new Color(0.35f, 0.90f, 1f), new Color(0.65f, 0.45f, 1f), new Color(1f, 0.45f, 0.80f), new Color(1f, 0.75f, 0.35f) }; // Цвета точечной подсветки (совпадают с кристаллами).
                AddDecorLight(frame, (ci % 2 == 1) ? "CrystalLight" : "CrystalLightMinor", new Vector3(0f, 1.9f, 0f), lightColors[colorIdx], 1.5f, 8.5f); // Крупные кристаллы светят на High/Ultra; ключевые — и на Medium; на Low только emission.
                GameObject moundGo = RuntimeKit.Primitive(PrimitiveType.Sphere, "Mound", frame, new Vector3(0f, 0.12f, 0f), new Vector3(2.4f, 0.7f, 2.0f), baseRock, Layers.Prop, false, 0.25f, new Vector3(0f, ci * 37f, 0f)); // Каменный холм-основание.
                GameObject fieldCore = RuntimeKit.Primitive(PrimitiveType.Cube, "CrystalCore", frame, new Vector3(0f, 1.5f, 0f), new Vector3(0.68f, 3.0f, 0.68f), cm, Layers.Prop, false, 0.55f, new Vector3(4f, 20f + ci * 17f, 5f)); // v0.23: центральный кристалл жилы.
                List<Transform> fieldSegments = new List<Transform>(); // v0.23: боковые сегменты (откалываются по мере добычи).
                int shards = 4 + (int)(LunarMath.Next01(ref st) * 3f); // 4–6 светящихся шардов.
                for (int k = 0; k < shards; k++) // Шарды кристаллов.
                {
                    float h = Mathf.Lerp(1.1f, 2.9f, LunarMath.Next01(ref st)); // Высота шарда.
                    float w = Mathf.Lerp(0.28f, 0.56f, LunarMath.Next01(ref st)); // Толщина.
                    float ang = k * Mathf.PI * 2f / shards + LunarMath.Next01(ref st) * 0.7f; // Направление от центра.
                    float rad = Mathf.Lerp(0.15f, 0.85f, LunarMath.Next01(ref st)); // Отступ от центра.
                    Vector3 lp = new Vector3(Mathf.Cos(ang) * rad, h * 0.42f, Mathf.Sin(ang) * rad); // Позиция.
                    Vector3 eul = new Vector3(Mathf.Lerp(-24f, 24f, LunarMath.Next01(ref st)), LunarMath.Next01(ref st) * 360f, Mathf.Lerp(-24f, 24f, LunarMath.Next01(ref st))); // Наклон.
                    GameObject shardGo = RuntimeKit.Primitive(PrimitiveType.Cube, "Shard" + k, frame, lp, new Vector3(w, h, w), cm, Layers.Prop, false, 0.55f, eul); // Светящийся кристалл.
                    fieldSegments.Add(shardGo.transform); // v0.23: сегмент жилы.
                }
                if (ci % 3 == 0) // Иногда рядом маленькая россыпь другого цвета.
                {
                    Material cm2 = crystalMats[(ci + 2 + CurrentSeed) & 3]; // Второй цвет.
                    GameObject smallA = RuntimeKit.Primitive(PrimitiveType.Cube, "ShardSmallA", frame, new Vector3(-1.2f, 0.35f, 0.6f), new Vector3(0.3f, 1.0f, 0.3f), cm2, Layers.Prop, false, 0.5f, new Vector3(14f, 25f, -18f)); // Малый кристалл.
                    GameObject smallB = RuntimeKit.Primitive(PrimitiveType.Cube, "ShardSmallB", frame, new Vector3(1.1f, 0.28f, -0.7f), new Vector3(0.26f, 0.8f, 0.26f), cm2, Layers.Prop, false, 0.5f, new Vector3(-10f, 60f, 20f)); // Малый кристалл.
                    fieldSegments.Add(smallA.transform); fieldSegments.Add(smallB.transform); // v0.23: тоже части жилы.
                }
                AttachVein(frame, fieldCore.transform, moundGo.transform, fieldSegments, 100f); // v0.23: превращаем кристальное поле в добываемую жилу.
            }
            // --- Необычные скалы-шпили (стопки крупных пород, 16–34 м от дороги) ---
            string[] spireRocks = { "rock_largeA", "rock_largeB" }; // Модели пород.
            int si = 0; // Номер шпиля.
            for (float s = 115f; s < L - 45f; s += 118f) // Каждые 118 м.
            {
                si++; // Следующий.
                float side = (si % 2 == 0) ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(16f, 33f, LunarMath.Next01(ref st)); // Смещение.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"RockSpire_{si}", ground, RoadForwardAt(s), _worldRoot); // Фрейм.
                string model = spireRocks[(si + (int)(LunarMath.Next01(ref st) * 2f)) & 1]; // Модель.
                float yaw = LunarMath.Next01(ref st) * 360f; // Поворот.
                RuntimeKit.Kenney("SpaceKit", model, frame, new Vector3(0f, 0.1f, 0f), 5.4f, Quaternion.Euler(0f, yaw, 0f)); // Нижняя глыба.
                RuntimeKit.Kenney("SpaceKit", spireRocks[(si + 1) & 1], frame, new Vector3(0.5f, 2.9f, 0.2f), 3.6f, Quaternion.Euler(8f, yaw + 70f, 6f)); // Средняя глыба.
                GameObject topSpire = RuntimeKit.Kenney("SpaceKit", model, frame, new Vector3(0.1f, 5.1f, -0.1f), 2.2f, Quaternion.Euler(-6f, yaw + 150f, 8f)); // Верхушка-навершие.
                topSpire.name = "SpireTop"; // Имя для упрощённого LOD (верхушка скрывается на среднем плане).
                AddDecorTag(frame.gameObject, 1, 1.0f, 1f, new[] { "SpireTop" }); // Крупный декор; на упрощённом LOD скрывается верхушка.
                AddSolidCapsule(frame, new Vector3(0.2f, 2.8f, 0.05f), 2.4f, 6.4f); // Простой капсульный коллайдер скалы-шпиля.
            }
            // --- Тёмные монолиты с светящимися рунами (12,5–19 м от оси, на фоне плато и каньонов) ---
            int mi = 0; // Номер монолита.
            for (float s = 150f; s < L - 60f; s += 168f) // Каждые 168 м.
            {
                mi++; // Следующий.
                float side = (mi % 2 == 0) ? 1f : -1f; // Сторона.
                float lat = side * Mathf.Lerp(12.5f, 19f, LunarMath.Next01(ref st)); // Смещение от оси (за пределами полотна).
                Vector3 ground = RouteOffsetDir(s, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"Monolith_{mi}", ground, RoadForwardAt(s), _worldRoot); // Фрейм.
                AddDecorTag(frame.gameObject, 1, 1.0f, 1f, new[] { "RuneBack", "Cap" }); // Крупный декор; на упрощённом LOD скрываются тыльная руна и верхняя плита.
                float h = Mathf.Lerp(5.0f, 8.4f, LunarMath.Next01(ref st)); // Высота монолита.
                AddSolidBox(frame, new Vector3(0f, h * 0.5f - 0.1f, 0f), new Vector3(1.5f, h + 0.3f, 1.15f)); // Простой коробчатый коллайдер монолита.
                Quaternion rot = Quaternion.Euler(Mathf.Lerp(-12f, 12f, LunarMath.Next01(ref st)), LunarMath.Next01(ref st) * 360f, Mathf.Lerp(-12f, 12f, LunarMath.Next01(ref st))); // Наклон.
                Transform mono = RuntimeKit.Child("Stone", frame, new Vector3(0f, h * 0.5f - 0.2f, 0f), rot); // Наклонённый монолит.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Body", mono, Vector3.zero, new Vector3(1.15f, h, 0.78f), monolithMat, Layers.Prop, false, 0.35f); // Тело монолита.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Cap", mono, new Vector3(0f, h * 0.5f + 0.15f, 0f), new Vector3(1.35f, 0.28f, 0.95f), baseRock, Layers.Prop, false); // Верхняя плита.
                Material rune = (mi % 2 == 0) ? runeCyan : runeMagenta; // Цвет руны.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RuneA", mono, new Vector3(-0.18f, 0.4f, 0.40f), new Vector3(0.12f, h * 0.46f, 0.035f), rune, Layers.Prop, false, 0.3f); // Светящаяся руна.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RuneB", mono, new Vector3(0.20f, -0.5f, 0.40f), new Vector3(0.10f, h * 0.24f, 0.035f), rune, Layers.Prop, false, 0.3f); // Вторая руна.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RuneBack", mono, new Vector3(0f, 0f, -0.40f), new Vector3(0.12f, h * 0.55f, 0.035f), rune, Layers.Prop, false, 0.3f); // Руна с обратной стороны.
            }
        }

        // ——— Боковые лут-зоны (50–150 м от колеи): обломки зондов, буровые вышки, кристальные гроты, грузовые контейнеры ———
        // Каждая зона стоит на выровненной площадке (PlanetTerrain.SidePois), содержит характерные сооружения,
        // примитивные коллайдеры, LODGroup, DecorTag и повышенный лут (SideLoot = true, PoiIndex = индекс зоны).
        string SidePoiKindName(int kind)
        {
            switch (kind) { case 0: return "ProbeWreck"; case 1: return "DrillRig"; case 2: return "CrystalGrotto"; default: return "CargoContainers"; }
        }

        void BuildSidePois()
        {
            Material hull = RuntimeKit.Lit("SideHull", new Color(0.44f, 0.47f, 0.52f), 0.55f, 0.38f); // Корпус обломков.
            Material rust = RuntimeKit.Lit("SideRust", new Color(0.42f, 0.24f, 0.14f), 0.3f, 0.22f); // Ржавчина.
            Material darkMetal = RuntimeKit.Lit("SideDarkMetal", new Color(0.13f, 0.14f, 0.18f), 0.5f, 0.3f); // Тёмный металл.
            Material metal = RuntimeKit.Lit("PickMetal", new Color(0.55f, 0.57f, 0.62f), 0.5f, 0.35f); // Металл труб/стрелы (общий ключ с ресурсами).
            Material panel = RuntimeKit.Lit("SideSolar", new Color(0.10f, 0.16f, 0.36f), 0.35f, 0.55f); // Солнечные панели.
            Material hazard = RuntimeKit.Lit("SideHazard", new Color(0.82f, 0.56f, 0.16f), 0.25f, 0.35f, new Color(0.16f, 0.09f, 0.02f)); // Облезлая жёлтая краска.
            Material lampMat = RuntimeKit.Lit("SideLamp", new Color(1f, 0.52f, 0.22f), 0f, 0.3f, new Color(0.95f, 0.42f, 0.15f)); // Мигающая лампа.
            Material rock = RuntimeKit.Lit("SideRock", new Color(0.16f, 0.14f, 0.22f), 0.2f, 0.28f); // Тёмная порода грота.
            Material cryA = RuntimeKit.Lit("SideCrystalCyan", new Color(0.22f, 0.86f, 1f), 0.1f, 0.55f, new Color(0.25f, 1.1f, 1.4f)); // Бирюзовый кристалл.
            Material cryB = RuntimeKit.Lit("SideCrystalViolet", new Color(0.64f, 0.36f, 1f), 0.1f, 0.5f, new Color(0.6f, 0.3f, 1.3f)); // Фиолетовый кристалл.
            Material contA = RuntimeKit.Lit("SideContainerOrange", new Color(0.72f, 0.30f, 0.14f), 0.25f, 0.3f); // Оранжевый контейнер.
            Material contB = RuntimeKit.Lit("SideContainerTeal", new Color(0.14f, 0.40f, 0.46f), 0.25f, 0.3f); // Бирюзовый контейнер.
            Material contC = RuntimeKit.Lit("SideContainerOchre", new Color(0.68f, 0.56f, 0.20f), 0.25f, 0.3f); // Охристый контейнер.
            uint st = (uint)(CurrentSeed * 15013 + 211); if (st == 0) st = 1; // Детерминированный генератор.
            IReadOnlyList<PlanetTerrain.SidePoi> pois = Planet.SidePois; // Все боковые зоны. v1.09: лут вокруг зон спавнят кластеры BuildPickups (по 8 предметов строго вокруг сооружения).
            for (int i = 0; i < pois.Count; i++) // По зонам.
            {
                PlanetTerrain.SidePoi poi = pois[i]; // Текущая зона.
                Vector3 dir = new Vector3(poi.XZ.x, 0f, poi.XZ.y); // Точка в плане.
                Transform frame = MakeSurfaceFrame($"SidePoi_{i}_{SidePoiKindName(poi.Kind)}", dir, RoadForwardAt(poi.S), _worldRoot, 0.015f); // Фрейм зоны.
                switch (poi.Kind) // Тип зоны.
                {
                    case 0: // Обломки разбитого зонда.
                    {
                        RuntimeKit.Primitive(PrimitiveType.Cube, "Hull", frame, new Vector3(0f, 1.0f, 0f), new Vector3(2.6f, 1.5f, 1.9f), hull, Layers.Prop, false, 0.35f, new Vector3(0f, 15f, 9f)); // Корпус.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "HullNose", frame, new Vector3(0.4f, 1.1f, 1.2f), new Vector3(1.9f, 1.1f, 0.9f), darkMetal, Layers.Prop, false, 0.35f, new Vector3(8f, 15f, 9f)); // Носовой блок.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "WingL", frame, new Vector3(-2.3f, 1.4f, 0.2f), new Vector3(2.3f, 0.10f, 1.3f), panel, Layers.Prop, false, 0.35f, new Vector3(0f, 10f, 18f)); // Левая панель.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "WingR", frame, new Vector3(2.5f, 0.25f, -0.4f), new Vector3(2.4f, 0.10f, 1.3f), panel, Layers.Prop, false, 0.35f, new Vector3(4f, -34f, -7f)); // Отломанная правая панель.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "Rib", frame, new Vector3(-1.6f, 0.22f, 1.5f), new Vector3(0.18f, 0.2f, 2.2f), rust, Layers.Prop, false, 0.3f, new Vector3(0f, 40f, 12f)); // Обломок рамы.
                        RuntimeKit.Primitive(PrimitiveType.Sphere, "Dish", frame, new Vector3(0.9f, 2.1f, -0.3f), new Vector3(1.2f, 0.30f, 1.2f), hull, Layers.Prop, false, 0.35f, new Vector3(22f, 30f, 12f)); // Тарелка антенны.
                        RuntimeKit.Primitive(PrimitiveType.Cylinder, "Mast", frame, new Vector3(-0.8f, 2.0f, 0.4f), new Vector3(0.10f, 1.05f, 0.10f), darkMetal, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 24f)); // Штанга.
                        GameObject lamp = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(-1.2f, 2.9f, 0.4f), new Vector3(0.18f, 0.18f, 0.18f), lampMat, Layers.Prop, false); // Аварийная лампа.
                        PulseGlow pulse = lamp.AddComponent<PulseGlow>(); pulse.Target = lamp.GetComponent<Renderer>(); pulse.Color = new Color(1f, 0.5f, 0.22f); pulse.Speed = 1.4f; // Тусклое мигание.
                        AddSolidBox(frame, new Vector3(0.2f, 1.1f, 0.2f), new Vector3(3.4f, 2.2f, 2.8f)); // Примитивный коллайдер обломка.
                        AddDecorLight(frame, "BeaconLight", new Vector3(0f, 2.2f, 0f), new Color(1f, 0.55f, 0.25f), 0.9f, 6.5f); // Подсветка.
                        TrySpawnProbeWreckModel(frame, lampMat); // v0.69: детализированные обломки зонда ProbeWreck (старые примитивы скрываются, коллайдер/свет/лут сохраняются).
                        break;
                    }
                    case 1: // Заброшенная буровая установка.
                    {
                        RuntimeKit.Primitive(PrimitiveType.Cylinder, "Base", frame, new Vector3(0f, 0.22f, 0f), new Vector3(5.2f, 0.22f, 5.2f), darkMetal, Layers.Prop, false, 0.3f); // Основание-площадка.
                        for (int lvl = 0; lvl < 4; lvl++) // Четыре яруса фермы вышки.
                        {
                            float y = 1.0f + lvl * 1.55f; // Высота яруса.
                            float half = Mathf.Lerp(1.25f, 0.72f, lvl / 3f); // Сужение кверху.
                            for (int c = 0; c < 4; c++) // Четыре ноги.
                            {
                                float x = ((c & 1) == 0 ? -1f : 1f) * half, z = ((c & 2) == 0 ? -1f : 1f) * half; // Координаты угла.
                                RuntimeKit.Primitive(PrimitiveType.Cube, "DerrickLeg", frame, new Vector3(x, y, z), new Vector3(0.18f, 1.55f, 0.18f), lvl == 3 ? rust : hazard, Layers.Prop, false, 0.3f); // Нога фермы.
                            }
                            if (lvl > 0) // Горизонтальные связи.
                            {
                                RuntimeKit.Primitive(PrimitiveType.Cube, "DerrickBeam", frame, new Vector3(0f, y - 0.72f, half), new Vector3(half * 2f, 0.12f, 0.12f), darkMetal, Layers.Prop, false, 0.3f); // Передняя связь.
                                RuntimeKit.Primitive(PrimitiveType.Cube, "DerrickBeam", frame, new Vector3(half, y - 0.72f, 0f), new Vector3(0.12f, 0.12f, half * 2f), darkMetal, Layers.Prop, false, 0.3f); // Боковая связь.
                            }
                        }
                        RuntimeKit.Primitive(PrimitiveType.Cube, "TopDeck", frame, new Vector3(0.3f, 7.0f, 0f), new Vector3(2.3f, 0.22f, 2.3f), rust, Layers.Prop, false, 0.3f, new Vector3(6f, 12f, 11f)); // Покосившаяся верхняя площадка.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "BrokenBoom", frame, new Vector3(1.9f, 6.2f, 0.4f), new Vector3(3.4f, 0.16f, 0.18f), metal, Layers.Prop, false, 0.35f, new Vector3(0f, 20f, -32f)); // Упавшая стрела.
                        RuntimeKit.Primitive(PrimitiveType.Cylinder, "PipeA", frame, new Vector3(-3.0f, 0.55f, 1.5f), new Vector3(0.42f, 2.2f, 0.42f), metal, Layers.Prop, false, 0.4f, new Vector3(0f, 0f, 90f)); // Труба на земле.
                        RuntimeKit.Primitive(PrimitiveType.Cylinder, "PipeB", frame, new Vector3(-2.7f, 0.55f, 2.3f), new Vector3(0.36f, 2.0f, 0.36f), rust, Layers.Prop, false, 0.4f, new Vector3(14f, 0f, 90f)); // Вторая труба.
                        RuntimeKit.Primitive(PrimitiveType.Cylinder, "Tank", frame, new Vector3(3.2f, 1.25f, -1.6f), new Vector3(1.5f, 1.25f, 1.5f), hazard, Layers.Prop, false, 0.35f); // Топливный бак.
                        GameObject lamp = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(0.3f, 7.45f, 0f), new Vector3(0.2f, 0.2f, 0.2f), lampMat, Layers.Prop, false); // Аварийная лампа наверху.
                        PulseGlow pulse = lamp.AddComponent<PulseGlow>(); pulse.Target = lamp.GetComponent<Renderer>(); pulse.Color = new Color(1f, 0.42f, 0.2f); pulse.MinIntensity = 0.1f; pulse.MaxIntensity = 0.8f; pulse.Speed = 1.1f; // Тусклое мигание.
                        AddSolidBox(frame, new Vector3(0f, 3.6f, 0f), new Vector3(3.0f, 6.8f, 3.0f)); // Коллайдер вышки.
                        AddSolidBox(frame, new Vector3(3.2f, 1.25f, -1.6f), new Vector3(1.6f, 2.5f, 1.6f)); // Коллайдер бака.
                        AddSolidBox(frame, new Vector3(-2.85f, 0.55f, 1.9f), new Vector3(4.6f, 0.9f, 1.7f)); // Коллайдер труб.
                        AddDecorLight(frame, "BeaconLight", new Vector3(0f, 5.5f, 0f), new Color(1f, 0.5f, 0.22f), 1.0f, 8f); // Подсветка вышки.
                        break;
                    }
                    case 2: // Кристальный грот.
                    {
                        GameObject moundGo = RuntimeKit.Primitive(PrimitiveType.Sphere, "Mound", frame, new Vector3(0f, 0.35f, 0f), new Vector3(7.2f, 1.5f, 6.4f), rock, Layers.Prop, false, 0.25f, new Vector3(0f, i * 47f, 0f)); // Каменное основание грота.
                        GameObject coreGo = RuntimeKit.Primitive(PrimitiveType.Cube, "Core", frame, new Vector3(0f, 2.6f, 0f), new Vector3(0.85f, 5.0f, 0.85f), cryA, Layers.Prop, false, 0.55f, new Vector3(4f, 20f, 5f)); // Центральный кристалл.
                        List<Transform> grottoShards = new List<Transform>(); // Сегменты будущей добываемой жилы грота.
                        for (int k = 0; k < 7; k++) // Кольцо светящихся шардов вокруг.
                        {
                            float ang = k * Mathf.PI * 2f / 7f + 0.4f; // Угол.
                            float rad = Mathf.Lerp(1.5f, 2.8f, LunarMath.Next01(ref st)); // Радиус.
                            float h = Mathf.Lerp(1.8f, 4.4f, LunarMath.Next01(ref st)); // Высота шарда.
                            float w = Mathf.Lerp(0.32f, 0.62f, LunarMath.Next01(ref st)); // Толщина.
                            Vector3 p = new Vector3(Mathf.Cos(ang) * rad, h * 0.42f, Mathf.Sin(ang) * rad); // Позиция.
                            Vector3 eul = new Vector3(Mathf.Lerp(-20f, 20f, LunarMath.Next01(ref st)), LunarMath.Next01(ref st) * 360f, Mathf.Lerp(-20f, 20f, LunarMath.Next01(ref st))); // Наклон.
                            GameObject grottoShard = RuntimeKit.Primitive(PrimitiveType.Cube, "GrottoShard", frame, p, new Vector3(w, h, w), (k % 2 == 0) ? cryA : cryB, Layers.Prop, false, 0.55f, eul); // Светящийся шард.
                            grottoShards.Add(grottoShard.transform); // В сегменты жилы.
                        }
                        AddSolidSphere(frame, new Vector3(0f, 1.2f, 0f), 2.4f); // Примитивный сферический коллайдер грота.
                        AddDecorLight(frame, "CrystalLight", new Vector3(0f, 2.8f, 0f), new Color(0.36f, 0.9f, 1f), 1.7f, 10.5f); // Основная подсветка.
                        AddDecorLight(frame, "CrystalLightMinor", new Vector3(2.2f, 1.4f, 1.5f), new Color(0.65f, 0.45f, 1f), 1.0f, 7f); // Второстепенная подсветка.
                        SinkCrystalFrame(frame); // v1.57: грот-жила сажается в грунт по Raycast с заглублением основания на 0.38 м.
                        _pendingGrottos.Add(new PendingGrotto { Frame = frame, Core = coreGo.transform, Rock = moundGo.transform, Shards = grottoShards }); // Кристальный грот — добываемая жила; регистрируем после полей/кластеров (AttachPendingGrottos).
                        break;
                    }
                    default: // Разбитые грузовые контейнеры.
                    {
                        Material[] conts = { contA, contB, contC }; // Палитра контейнеров.
                        // Нижний контейнер.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "Container", frame, new Vector3(-1.6f, 1.3f, 0f), new Vector3(2.5f, 2.6f, 6.0f), conts[i % 3], Layers.Prop, false, 0.25f, new Vector3(0f, 6f, 0f));
                        // Верхний, покосившийся.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "Container", frame, new Vector3(-1.4f, 3.95f, 0.4f), new Vector3(2.5f, 2.6f, 6.0f), conts[(i + 1) % 3], Layers.Prop, false, 0.25f, new Vector3(0f, -5f, 4f));
                        // Упавший на землю с открытыми створками.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "Container", frame, new Vector3(3.0f, 1.15f, 1.8f), new Vector3(5.4f, 2.3f, 2.5f), conts[(i + 2) % 3], Layers.Prop, false, 0.25f, new Vector3(0f, 14f, 0f));
                        RuntimeKit.Primitive(PrimitiveType.Cube, "DoorA", frame, new Vector3(5.75f, 1.25f, 0.65f), new Vector3(0.09f, 2.2f, 1.15f), darkMetal, Layers.Prop, false, 0.3f, new Vector3(0f, -42f, 0f));
                        RuntimeKit.Primitive(PrimitiveType.Cube, "DoorB", frame, new Vector3(5.75f, 1.25f, 2.95f), new Vector3(0.09f, 2.2f, 1.15f), darkMetal, Layers.Prop, false, 0.3f, new Vector3(0f, 38f, 0f));
                        for (int r = 0; r < 4; r++) // Рёбра жёсткости нижнего контейнера.
                            RuntimeKit.Primitive(PrimitiveType.Cube, "Rib", frame, new Vector3(-2.87f, 1.3f, -2.2f + r * 1.45f), new Vector3(0.08f, 2.4f, 0.14f), darkMetal, Layers.Prop, false, 0.3f);
                        AddSolidBox(frame, new Vector3(-1.5f, 2.6f, 0.2f), new Vector3(2.7f, 5.4f, 6.2f)); // Коллайдер стопки.
                        AddSolidBox(frame, new Vector3(3.0f, 1.15f, 1.8f), new Vector3(5.6f, 2.4f, 2.6f)); // Коллайдер упавшего.
                        AddDecorLight(frame, "BeaconLight", new Vector3(0.6f, 4.4f, 0.2f), new Color(1f, 0.55f, 0.25f), 0.8f, 7f); // Тусклая лампа у контейнеров.
                        break;
                    }
                }
                AddDecorTag(frame.gameObject, 1, 1.05f, 1f, new[] { "Rib" }); // Крупный декор: окклюзия/дистанция/упрощённый LOD по качеству.
                AddLodGroup(frame, 7f); // LODGroup: полный силуэт вблизи, упрощённый каркас вдали.
            }
        }

        // ——— Четыре биома и лендмарки на переходах ———
        // Плавные переходы оттенков рельефа уже впечены в альфамапу чанков (PlanetTerrain); здесь — характерные объекты:
        // 1) кристальный лес: изогнутые биолюминесцентные деревья, гигантские грибы, кораллы;
        // 2) индустриальный каньон: полуразрушенные эстакады, трубы, буровые вышки, контейнеры, редкие маяки;
        // 3) кратерный разлом: парящее свечение на дне, гигантские кристаллы, предупреждающие огни у мостов;
        // 4) гейзерное плато: дымящиеся расщелины, парящие камни, крупные светящиеся кристаллы.
        // Плавное «перетекание» пейзажа у границ биом-секций: в пограничной полосе (75 м) с затухающей вероятностью
        // (до 55% у самой границы) появляются объекты соседнего биома — переход не выглядит резким обрывом декора.
        bool BiomeSceneryAllowed(float s, PlanetTerrain.BiomeType type, ref uint st)
        {
            if (Planet.BiomeTypeAt(s) == type) return true; // Внутри своей секции — всегда.
            float local = s - Mathf.Floor(s / PlanetTerrain.SectionLength) * PlanetTerrain.SectionLength; // 0..1000 внутри секции.
            const float fringe = 75f; // Ширина полосы перетекания у границы.
            bool prev = local < fringe && Planet.BiomeTypeAt(Mathf.Max(1f, s - local - 1f)) == type; // Соседняя секция слева.
            bool next = local > PlanetTerrain.SectionLength - fringe && Planet.BiomeTypeAt(s - local + PlanetTerrain.SectionLength + 1f) == type; // Соседняя секция справа.
            if (!prev && !next) return false; // Это не соседний биом.
            float edgeDist = prev ? local : PlanetTerrain.SectionLength - local; // Расстояние до границы (0 — на границе).
            float chance = 0.55f * (1f - Mathf.SmoothStep(0f, 1f, edgeDist / fringe)); // Затухающая вероятность к краю полосы (0.55 у границы → 0 на краю 75 м).
            return LunarMath.Next01(ref st) < chance; // Решаем детерминированно.
        }

        void BuildBiomeEnvironment()
        {
            Material trunk = RuntimeKit.Lit("BiomeTrunk", new Color(0.16f, 0.18f, 0.24f), 0.15f, 0.28f); // Изогнутые стволы.
            Material barkGlow = RuntimeKit.Lit("BiomeBarkGlow", new Color(0.25f, 0.62f, 0.58f), 0.05f, 0.3f, new Color(0.12f, 0.5f, 0.45f)); // Светящаяся кора.
            Material canopyA = RuntimeKit.Lit("BiomeCanopyCyan", new Color(0.16f, 0.66f, 0.72f), 0.05f, 0.35f, new Color(0.12f, 0.75f, 0.8f)); // Бирюзовая крона.
            Material canopyB = RuntimeKit.Lit("BiomeCanopyViolet", new Color(0.46f, 0.30f, 0.82f), 0.05f, 0.35f, new Color(0.35f, 0.18f, 0.8f)); // Фиолетовая крона.
            Material canopyC = RuntimeKit.Lit("BiomeCanopyPink", new Color(0.85f, 0.34f, 0.62f), 0.05f, 0.35f, new Color(0.75f, 0.22f, 0.5f)); // Розовая крона.
            Material[] canopies = { canopyA, canopyB, canopyC }; // Палитра крон.
            Material stem = RuntimeKit.Lit("BiomeMushStem", new Color(0.72f, 0.74f, 0.64f), 0.05f, 0.3f); // Ножки грибов.
            Material capA = RuntimeKit.Lit("BiomeMushCap", new Color(0.26f, 0.78f, 0.74f), 0.05f, 0.4f, new Color(0.2f, 0.85f, 0.72f)); // Шляпка-свечение.
            Material capB = RuntimeKit.Lit("BiomeMushCapViolet", new Color(0.58f, 0.34f, 0.92f), 0.05f, 0.4f, new Color(0.5f, 0.22f, 0.95f)); // Фиолетовая шляпка.
            Material coral = RuntimeKit.Lit("BiomeCoral", new Color(0.72f, 0.36f, 0.52f), 0.05f, 0.32f, new Color(0.35f, 0.12f, 0.22f)); // Кораллы.
            Material industrial = RuntimeKit.Lit("IndMetal", new Color(0.34f, 0.37f, 0.43f), 0.55f, 0.36f); // Промышленный металл.
            Material indDark = RuntimeKit.Lit("IndDark", new Color(0.13f, 0.14f, 0.18f), 0.45f, 0.3f); // Тёмный металл руин.
            Material indRust = RuntimeKit.Lit("IndRust", new Color(0.46f, 0.26f, 0.15f), 0.25f, 0.22f); // Ржавчина руин.
            Material indHazard = RuntimeKit.Lit("IndHazard", new Color(0.84f, 0.58f, 0.16f), 0.25f, 0.35f, new Color(0.16f, 0.09f, 0.02f)); // Облезлая краска.
            Material concrete = RuntimeKit.Lit("IndConcrete", new Color(0.42f, 0.40f, 0.40f), 0.1f, 0.24f); // Бетон эстакад.
            Material containerA = RuntimeKit.Lit("IndContainerRust", new Color(0.66f, 0.28f, 0.14f), 0.25f, 0.3f); // Контейнеры.
            Material containerB = RuntimeKit.Lit("IndContainerBlue", new Color(0.14f, 0.34f, 0.50f), 0.25f, 0.3f); // Контейнеры.
            Material containerC = RuntimeKit.Lit("IndContainerGreen", new Color(0.22f, 0.44f, 0.26f), 0.25f, 0.3f); // Контейнеры.
            Material[] containers = { containerA, containerB, containerC }; // Палитра контейнеров.
            Material lampAmber = RuntimeKit.Lit("IndLampAmber", new Color(1f, 0.56f, 0.22f), 0f, 0.3f, new Color(0.95f, 0.44f, 0.14f)); // Янтарная лампа.
            Material lampRed = RuntimeKit.Lit("IndLampRed", new Color(1f, 0.30f, 0.20f), 0f, 0.3f, new Color(0.95f, 0.2f, 0.1f)); // Красная лампа.
            Material stone = RuntimeKit.Lit("BiomeStone", new Color(0.30f, 0.28f, 0.34f), 0.1f, 0.25f); // Камень арок.
            Material stoneDark = RuntimeKit.Lit("BiomeStoneDark", new Color(0.15f, 0.14f, 0.20f), 0.15f, 0.28f); // Тёмный камень.
            Material runeCyan = RuntimeKit.Lit("BiomeRuneCyan", new Color(0.35f, 0.92f, 1f), 0f, 0.35f, new Color(0.3f, 1.1f, 1.4f)); // Руны/свечение.
            Material runeAmber = RuntimeKit.Lit("BiomeRuneAmber", new Color(1f, 0.66f, 0.26f), 0f, 0.35f, new Color(1.1f, 0.62f, 0.2f)); // Тёплое свечение.
            Material crystalCyan = RuntimeKit.Lit("CrystalCyan", new Color(0.22f, 0.85f, 1f), 0.1f, 0.55f, new Color(0.25f, 1.0f, 1.3f)); // Кристаллы (кэш с BuildFantasyProps).
            Material crystalViolet = RuntimeKit.Lit("CrystalViolet", new Color(0.62f, 0.32f, 1f), 0.1f, 0.5f, new Color(0.55f, 0.25f, 1.2f)); // Кристаллы.
            Material crystalAmber = RuntimeKit.Lit("CrystalAmber", new Color(1f, 0.68f, 0.22f), 0.1f, 0.5f, new Color(1.1f, 0.65f, 0.2f)); // Кристаллы.
            Material geyserRock = RuntimeKit.Lit("GeyserRock", new Color(0.26f, 0.24f, 0.24f), 0.15f, 0.25f); // Порода гейзеров.
            Material floatRock = RuntimeKit.Lit("FloatStone", new Color(0.28f, 0.27f, 0.36f), 0.2f, 0.3f, new Color(0.05f, 0.06f, 0.12f)); // Парящие камни.
            uint st = (uint)(CurrentSeed * 104729 + 71); if (st == 0) st = 1; // Детерминированный генератор.
            float L = Planet.RouteActualLength; // Длина маршрута.
            // --- Свечение на дне разломов под четырьмя мостами (плоские эмиссивные «облака» тумана, без коллайдеров) ---
            float[] riftCenters = { 2320f, 2720f, 6320f, 6720f }; // Центры разломов (совпадают с PlanetTerrain.BridgeCenters).
            Material mistMat = RuntimeKit.Lit("RiftMistGlow", new Color(0.22f, 0.45f, 0.95f), 0f, 0.2f, new Color(0.22f, 0.55f, 1.25f)); // Голубоватое свечение.
            for (int b = 0; b < riftCenters.Length; b++) // По разломам.
            {
                for (int k = -2; k <= 2; k++) // Пять пятен вдоль трещины.
                {
                    Vector3 p = RouteOffsetDir(riftCenters[b] + k * 1.5f, k * 8.5f); // Точка на дне разлома.
                    Transform f = MakeSurfaceFrame($"RiftMist_{b}_{k}", p, RoadForwardAt(riftCenters[b]), _worldRoot, 1.4f); // Фрейм на дне.
                    RuntimeKit.Primitive(PrimitiveType.Sphere, "Mist", f, new Vector3(0f, 0.2f, 0f), new Vector3(11f, 0.8f, 5f), mistMat, Layers.Prop, false, 0.1f, new Vector3(0f, k * 17f, 0f)); // Светящийся туман.
                    AddDecorTag(f.gameObject, 1, 1.25f, 1f); // Крупный декор: виден с моста и с края разлома, отключается по дистанции на Low.
                }
            }
            // --- Лендмарки на переходах биомов (границы секций каждые 1000 м): гигантское дерево, наклонённая вышка, каменная арка ---
            for (int b = 1; b < 8; b++) // Семь переходов между восемью секциями.
            {
                float s = b * PlanetTerrain.SectionLength + (b % 2 == 0 ? 36f : -36f); // Чуть в стороне от чекпоинта/почтомата на границе.
                float side = (b % 2 == 1) ? 1f : -1f; // Чередуем стороны.
                if (Planet.IsBridgeAt(s) || Planet.NearBridgeCenter(s, 80f)) { s = b * PlanetTerrain.SectionLength; side = -side; } // Не на пролёте моста.
                // Крупный дальний ориентир: ищем заметное ровное место в 40–74 м от колеи (в пределах видимости с дороги), но не на площадке лут-зоны.
                float latMag = 40f; float[] markCand = { 62f, 74f, 52f, 40f }; // Кандидаты удаления от оси (все — вдалеке, ≥40 м; запасной — 40 м).
                for (int c = 0; c < markCand.Length; c++) // По кандидатам.
                {
                    Vector3 gp = RouteOffsetDir(s, side * markCand[c]); const float e = 3.2f; // Точка и шаг градиента.
                    float sx = (Planet.SurfaceHeight(gp.x + e, gp.z) - Planet.SurfaceHeight(gp.x - e, gp.z)) / (2f * e), sz = (Planet.SurfaceHeight(gp.x, gp.z + e) - Planet.SurfaceHeight(gp.x, gp.z - e)) / (2f * e); // Уклон.
                    if (Mathf.Sqrt(sx * sx + sz * sz) > 0.95f) continue; // Слишком крутой склон для монумента.
                    bool nearPoi = false; IReadOnlyList<PlanetTerrain.SidePoi> markPois = Planet.SidePois; for (int pi = 0; pi < markPois.Count; pi++) if (Vector2.Distance(new Vector2(gp.x, gp.z), markPois[pi].XZ) < 18f) { nearPoi = true; break; } // Не на лут-зоне.
                    if (nearPoi) continue; // Пробуем следующее место.
                    latMag = markCand[c]; break; // Нашли дальний ровный ориентир.
                }
                float lat = side * latMag; // Итоговое смещение (вдалеке, 40–74 м от колеи).
                Vector3 dir = RouteOffsetDir(s, lat); // Точка на грунте.
                int kind = b % 3; // 1 — гигантское дерево, 2 — наклонённая вышка, 0 — каменная арка.
                string kindName = kind == 1 ? "GiantTree" : (kind == 2 ? "TiltedTower" : "StoneArch"); // Имя лендмарка.
                Transform frame = MakeSurfaceFrame($"Landmark_{kindName}_{b}", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм лендмарка.
                if (kind == 1) // Гигантское биолюминесцентное дерево (высота ~17–20 м).
                {
                    BuildAlienTree(frame, ref st, trunk, canopies, 16f, 19f, true); // Гигантский изогнутый ствол с кроной.
                    AddSolidCapsule(frame, new Vector3(0f, 4.8f, 0f), 1.45f, 9.6f); // Примитивный коллайдер ствола.
                    AddDecorLight(frame, "CrystalLight", new Vector3(0f, 12.5f, 2f), new Color(0.35f, 0.92f, 0.9f), 2.1f, 16f); // Подсветка кроны (видна издалека).
                    AddDecorLight(frame, "CrystalLightMinor", new Vector3(1.8f, 8.5f, -1.5f), new Color(0.65f, 0.42f, 1f), 1.2f, 10f); // Второй огонь.
                }
                else if (kind == 2) // Наклонённая буровая/ретрансляционная вышка.
                {
                    BuildTiltedTower(frame, ref st, industrial, indRust, indDark, lampAmber, 16f); // Высокая вышка с креном (видна издалека).
                    AddSolidBox(frame, new Vector3(0f, 5.4f, 0f), new Vector3(5.6f, 10.8f, 5.6f)); // Примитивный коллайдер.
                    AddDecorLight(frame, "BeaconLight", new Vector3(0f, 13.5f, 0f), new Color(1f, 0.52f, 0.24f), 1.6f, 14f); // Аварийный янтарный огонь.
                }
                else // Каменная арка.
                {
                    Vector3 fwd = RoadForwardAt(s); Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized; // Ось «вправо» от маршрута.
                    frame.rotation = Quaternion.LookRotation(-right * side, Vector3.up); // Разворачиваем арку проёмом и рунами к дороге (раньше стояла ребром).
                    frame.localScale = Vector3.one * 1.3f; // Крупнее и заметнее с дороги.
                    BuildStoneArch(frame, ref st, stone, stoneDark, runeCyan); // Арка из тёсаных глыб.
                    AddSolidCapsule(frame, new Vector3(-2.8f, 2.6f, 0f), 1.25f, 5.2f); // Коллайдер левой опоры.
                    AddSolidCapsule(frame, new Vector3(2.8f, 2.6f, 0f), 1.25f, 5.2f); // Коллайдер правой опоры.
                    AddDecorLight(frame, "CrystalLight", new Vector3(0f, 5.2f, 1.2f), new Color(0.35f, 0.9f, 1f), 1.6f, 12f); // Подсветка рун.
                }
                AddDecorTag(frame.gameObject, 1, 1.5f, 1f, new[] { "Detail" }); // Лендмарк — крупный декор с увеличенной дальностью.
                AddLodGroup(frame, 16f); // LODGroup для лендмарка.
            }
            // --- Биом 1: Кристальный инопланетный лес ---
            int treeIdx = 0, mushIdx = 0, coralIdx = 0; // Счётчики.
            for (float s = 42f; s < L - 32f; s += 28f) // v1.09: деревья каждые ~28 м в лесных секциях (гуще прежних 34 м; основную густоту дают рощи и пояса).
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.CrystalForest, ref st)) continue; // Лес (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 20f) || Planet.IsBridgeAt(s)) continue; // Не мешаем стоянкам и мостам.
                treeIdx++; // Следующее дерево.
                float side = (treeIdx % 2 == 0) ? 1f : -1f; // Сторона.
                float ss = s + (LunarMath.Next01(ref st) - 0.5f) * 12f; // Разброс вдоль дороги.
                float lat = side * Mathf.Lerp(25f, 50f, LunarMath.Next01(ref st)); // v1.09: 25–50 м от колеи (полка и обочина 23 м свободны).
                Vector3 dir = RouteOffsetDir(ss, lat); // Точка на грунте.
                if (Planet.DistanceToRoute(dir) < 24.5f) { treeIdx--; continue; } // v1.09: не ставим ствол на полку/обочину другой петли трассы.
                Transform frame = MakeSurfaceFrame($"ForestTree_{treeIdx}", dir, RoadForwardAt(ss), _worldRoot, 0.02f); // Фрейм дерева.
                BuildAlienTree(frame, ref st, trunk, canopies, 5.5f, 9.0f, false); // Изогнутое светящееся дерево.
                AddSolidCapsule(frame, new Vector3(0f, 2.4f, 0f), 0.5f, 4.8f); // Капсульный коллайдер ствола.
                AddDecorTag(frame.gameObject, 1, 1.05f, Mathf.Lerp(0.18f, 1f, LunarMath.Next01(ref st)), new[] { "Detail" }); // Плотность леса зависит от пресета.
                AddLodGroup(frame, 9f); // LODGroup дерева (упрощённый ствол вдали).
            }
            for (float s = 70f; s < L - 40f; s += 68f) // Гигантские светящиеся грибы.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.CrystalForest, ref st)) continue; // Лес (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 18f) || Planet.IsBridgeAt(s)) continue; // Не мешаем стоянкам.
                mushIdx++; // Следующий гриб.
                float side = (mushIdx % 2 == 0) ? 1f : -1f; // Сторона.
                float ss = s + (LunarMath.Next01(ref st) - 0.5f) * 10f; // Разброс.
                float lat = side * Mathf.Lerp(11f, 24f, LunarMath.Next01(ref st)); // 11–24 м от колеи.
                Vector3 dir = RouteOffsetDir(ss, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"GiantMushroom_{mushIdx}", dir, RoadForwardAt(ss), _worldRoot, 0.02f); // Фрейм.
                Material cap = (mushIdx % 2 == 0) ? capA : capB; // Цвет шляпки.
                BuildGiantMushroom(frame, ref st, stem, cap, cap); // Гриб.
                AddSolidCapsule(frame, new Vector3(0f, 1.2f, 0f), 0.55f, 2.4f); // Коллайдер ножки.
                AddDecorTag(frame.gameObject, 1, 0.9f, Mathf.Lerp(0.25f, 1f, LunarMath.Next01(ref st)), new[] { "Detail" }); // Средний/крупный декор.
                AddLodGroup(frame, 6f); // LODGroup.
            }
            for (float s = 95f; s < L - 40f; s += 92f) // Инопланетные кораллы у обочин.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.CrystalForest, ref st)) continue; // Лес (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 14f) || Planet.IsBridgeAt(s)) continue; // Не мешаем.
                coralIdx++; // Следующий коралл.
                float side = (coralIdx % 2 == 0) ? 1f : -1f; // Сторона.
                float lat = side * Mathf.Lerp(10f, 22f, LunarMath.Next01(ref st)); // 10–22 м от колеи (полотно и обочина свободны).
                Vector3 dir = RouteOffsetDir(s + (LunarMath.Next01(ref st) - 0.5f) * 12f, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"AlienCoral_{coralIdx}", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм.
                BuildCoral(frame, ref st, coral, (coralIdx % 2 == 0) ? canopyA : canopyB); // Коралл.
                AddDecorTag(frame.gameObject, 0, 1.0f, Mathf.Lerp(0.2f, 1f, LunarMath.Next01(ref st))); // Мелкий декор без коллайдеров.
            }
            // --- Биом 2: Индустриальный каньон и руины ---
            int overIdx = 0, pipeIdx = 0, derrickIdx = 0, contIdx = 0, indBeaconIdx = 0; // Счётчики.
            for (float s = 85f; s < L - 60f; s += 185f) // Полуразрушенные эстакады.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.IndustrialCanyon, ref st)) continue; // Индустриальный каньон (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 26f) || Planet.IsBridgeAt(s)) continue; // Не мешаем стоянкам.
                overIdx++; // Следующая эстакада.
                float side = (overIdx % 2 == 0) ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(14f, 22f, LunarMath.Next01(ref st)); // 14–22 м от колеи.
                float ss = s + (LunarMath.Next01(ref st) - 0.5f) * 18f; // Разброс.
                Vector3 dir = RouteOffsetDir(ss, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"IndustrialOverpass_{overIdx}", dir, RoadForwardAt(ss), _worldRoot, 0.02f); // Фрейм.
                BuildOverpassRuin(frame, ref st, concrete, industrial, indRust); // Эстакада.
                AddSolidBox(frame, new Vector3(0f, 4.6f, 0f), new Vector3(5.0f, 0.8f, 11f)); // Коллайдер пролёта.
                AddSolidBox(frame, new Vector3(-1.8f, 2.2f, -3.6f), new Vector3(1.4f, 4.4f, 1.4f)); // Коллайдер опоры.
                AddSolidBox(frame, new Vector3(1.8f, 2.2f, 3.6f), new Vector3(1.4f, 4.4f, 1.4f)); // Коллайдер опоры.
                GameObject opLamp = RuntimeKit.Primitive(PrimitiveType.Sphere, "WarningLamp", frame, new Vector3(1.9f, 4.85f, 2.6f), new Vector3(0.27f, 0.27f, 0.27f), lampAmber, Layers.Prop, false); // Тусклый янтарный фонарь на уцелевшей опоре (виден издалека).
                PulseGlow opPulse = opLamp.AddComponent<PulseGlow>(); opPulse.Target = opLamp.GetComponent<Renderer>(); opPulse.Color = new Color(1f, 0.52f, 0.24f); opPulse.MinIntensity = 0.1f; opPulse.MaxIntensity = 0.75f; opPulse.Speed = 0.95f; opPulse.Phase = overIdx * 1.3f; // Медленное мигание.
                AddDecorLight(frame, "BeaconLight", new Vector3(1.9f, 5.05f, 2.6f), new Color(1f, 0.52f, 0.24f), 1.15f, 10f); // Тёплая подсветка руин (High/Ultra).
                AddDecorTag(frame.gameObject, 1, 1.25f, 1f, new[] { "Detail", "Rubble" }); // Крупный декор.
                AddLodGroup(frame, 8f); // LODGroup эстакады.
            }
            for (float s = 110f; s < L - 60f; s += 104f) // Трубопроводы.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.IndustrialCanyon, ref st)) continue; // Индустриальный каньон (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 22f) || Planet.IsBridgeAt(s)) continue; // Не мешаем.
                pipeIdx++; // Следующий трубопровод.
                float side = (pipeIdx % 2 == 0) ? 1f : -1f; // Сторона.
                float lat = side * Mathf.Lerp(11f, 20f, LunarMath.Next01(ref st)); // 11–20 м от колеи.
                float ss = s + (LunarMath.Next01(ref st) - 0.5f) * 14f; // Разброс.
                Vector3 dir = RouteOffsetDir(ss, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"IndustrialPipes_{pipeIdx}", dir, RoadForwardAt(ss), _worldRoot, 0.02f); // Фрейм.
                BuildPipeRun(frame, ref st, industrial, indRust, indHazard); // Трубы на опорах.
                AddSolidBox(frame, new Vector3(0f, 0.9f, 0f), new Vector3(3.4f, 1.8f, 9.5f)); // Коллайдер труб.
                AddDecorTag(frame.gameObject, 1, 1.1f, 1f, new[] { "Detail" }); // Крупный декор.
                AddLodGroup(frame, 4f); // LODGroup.
            }
            for (float s = 135f; s < L - 70f; s += 228f) // Заброшенные буровые вышки.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.IndustrialCanyon, ref st)) continue; // Индустриальный каньон (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 30f) || Planet.IsBridgeAt(s)) continue; // Не мешаем.
                derrickIdx++; // Следующая вышка.
                float side = (derrickIdx % 2 == 0) ? 1f : -1f; // Сторона.
                float lat = side * Mathf.Lerp(14f, 23f, LunarMath.Next01(ref st)); // 14–23 м от колеи.
                Vector3 dir = RouteOffsetDir(s + (LunarMath.Next01(ref st) - 0.5f) * 16f, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"IndustrialDerrick_{derrickIdx}", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм.
                BuildDrillDerrick(frame, ref st, industrial, indRust, indDark, (derrickIdx % 2 == 0) ? lampRed : lampAmber, 9.5f); // Вышка.
                AddSolidBox(frame, new Vector3(0f, 4.5f, 0f), new Vector3(3.8f, 9f, 3.8f)); // Коллайдер вышки.
                AddDecorTag(frame.gameObject, 1, 1.25f, 1f, new[] { "Detail" }); // Крупный декор.
                AddLodGroup(frame, 10f); // LODGroup.
                AddDecorLight(frame, "BeaconLight", new Vector3(0f, 8.2f, 0f), new Color(1f, 0.45f, 0.2f), 1.0f, 9f); // Тусклый огонь вышки.
            }
            for (float s = 95f; s < L - 55f; s += 96f) // Грузовые контейнеры у дороги.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.IndustrialCanyon, ref st)) continue; // Индустриальный каньон (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 18f) || Planet.IsBridgeAt(s)) continue; // Не мешаем.
                contIdx++; // Следующий контейнер.
                float side = (contIdx % 2 == 0) ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(11f, 18f, LunarMath.Next01(ref st)); // 11–18 м от колеи.
                Vector3 dir = RouteOffsetDir(s + (LunarMath.Next01(ref st) - 0.5f) * 12f, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"IndustrialContainer_{contIdx}", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм.
                BuildCargoContainer(frame, ref st, containers[contIdx % 3], indDark, contIdx % 2 == 0); // Контейнер (иногда с открытой дверью).
                AddSolidBox(frame, new Vector3(0f, 1.3f, 0f), new Vector3(2.6f, 2.6f, 6.2f)); // Коллайдер контейнера.
                AddDecorTag(frame.gameObject, 1, 1.0f, 1f, new[] { "Detail" }); // Крупный декор.
                AddLodGroup(frame, 3f); // LODGroup.
            }
            for (float s = 120f; s < L - 60f; s += 142f) // Редкие старые маяки.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.IndustrialCanyon, ref st)) continue; // Индустриальный каньон (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 14f) || Planet.IsBridgeAt(s)) continue; // Не мешаем.
                indBeaconIdx++; // Следующий маяк.
                float side = (indBeaconIdx % 2 == 0) ? 1f : -1f; // Сторона.
                float lat = side * Mathf.Lerp(10f, 14f, LunarMath.Next01(ref st)); // 10–14 м от колеи (маяк не мешает проезду).
                Vector3 dir = RouteOffsetDir(s + (LunarMath.Next01(ref st) - 0.5f) * 10f, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"IndustrialBeacon_{indBeaconIdx}", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Pole", frame, new Vector3(0f, 1.6f, 0f), new Vector3(0.16f, 1.6f, 0.16f), indDark, Layers.Prop, false, 0.3f, new Vector3(4f, 0f, -5f)); // Наклонённая стойка.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Brace", frame, new Vector3(0.35f, 1.2f, 0f), new Vector3(0.9f, 0.08f, 0.08f), indRust, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 42f)); // Раскос.
                GameObject bulb = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(0f, 3.3f, 0f), new Vector3(0.28f, 0.28f, 0.28f), (indBeaconIdx % 2 == 0) ? lampAmber : lampRed, Layers.Prop, false); // Лампа.
                PulseGlow pg = bulb.AddComponent<PulseGlow>(); pg.Target = bulb.GetComponent<Renderer>(); pg.Color = (indBeaconIdx % 2 == 0) ? new Color(1f, 0.55f, 0.22f) : new Color(1f, 0.3f, 0.2f); pg.Speed = 1.0f + (indBeaconIdx % 3) * 0.2f; // Тусклое мигание.
                AddDecorTag(frame.gameObject, 1, 0.8f, 1f); // Крупный декор.
                if (indBeaconIdx % 2 == 0) AddDecorLight(frame, "BeaconLight", new Vector3(0f, 3.3f, 0f), new Color(1f, 0.5f, 0.24f), 0.85f, 6.5f); // Редкая подсветка.
            }
            // --- Биом 3: Кратерный разлом с мостами ---
            int riftCrystalIdx = 0; // Счётчик кристаллов разлома.
            for (float s = 70f; s < L - 60f; s += 82f) // Гигантские кристаллы и каменные шпили по краям разломов.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.RiftBridges, ref st)) continue; // Разломы (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 18f) || Planet.NearBridgeCenter(s, 52f)) continue; // Вне пролётов и стоянок.
                riftCrystalIdx++; // Следующий.
                float side = (riftCrystalIdx % 2 == 0) ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(15f, 30f, LunarMath.Next01(ref st)); // 15–30 м от колеи.
                Vector3 dir = RouteOffsetDir(s + (LunarMath.Next01(ref st) - 0.5f) * 14f, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"RiftCrystal_{riftCrystalIdx}", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм.
                SinkCrystalFrame(frame); // v1.57: плотная посадка в грунт (Raycast, -0.38 м).
                Material cm = (riftCrystalIdx % 3 == 0) ? crystalAmber : ((riftCrystalIdx % 3 == 1) ? crystalCyan : crystalViolet); // Цвет.
                BuildCrystalCluster(frame, ref st, stoneDark, cm, Mathf.Lerp(0.9f, 1.6f, LunarMath.Next01(ref st))); // Крупный кластер.
                AddSolidSphere(frame, new Vector3(0f, 1.4f, 0f), 2.2f); // Коллайдер.
                AddDecorTag(frame.gameObject, 1, 1.15f, 1f, new[] { "Detail" }); // Крупный декор.
                AddLodGroup(frame, 7f); // LODGroup.
                AddDecorLight(frame, (riftCrystalIdx % 2 == 0) ? "CrystalLight" : "CrystalLightMinor", new Vector3(0f, 2.4f, 0f), (riftCrystalIdx % 3 == 0) ? new Color(1f, 0.7f, 0.3f) : ((riftCrystalIdx % 3 == 1) ? new Color(0.35f, 0.9f, 1f) : new Color(0.65f, 0.45f, 1f)), 1.5f, 9f); // Подсветка.
            }
            for (int b = 0; b < riftCenters.Length; b++) // Предупреждающие огни у въездов на мосты.
            {
                for (int sideI = -1; sideI <= 1; sideI += 2) // С двух сторон дороги.
                {
                    float s = (sideI < 0 ? -1f : 1f) * 34f + riftCenters[b]; // За 34 м до моста.
                    Vector3 dir = RouteOffsetDir(s, sideI * 8.4f); // На краю плоской полки, вне полосы движения броневика.
                    Transform frame = MakeSurfaceFrame($"RiftPylon_{b}_{(sideI > 0 ? "R" : "L")}", dir, RoadForwardAt(s), _worldRoot, 0.01f); // Фрейм.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Base", frame, new Vector3(0f, 0.3f, 0f), new Vector3(0.34f, 0.6f, 0.34f), indDark, Layers.Prop, false, 0.3f); // Основание.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Post", frame, new Vector3(0f, 1.05f, 0f), new Vector3(0.12f, 1.0f, 0.12f), indHazard, Layers.Prop, false, 0.3f); // Стойка.
                    GameObject bulb = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(0f, 1.68f, 0f), new Vector3(0.24f, 0.24f, 0.24f), lampRed, Layers.Prop, false); // Красный маячок.
                    PulseGlow pg = bulb.AddComponent<PulseGlow>(); pg.Target = bulb.GetComponent<Renderer>(); pg.Color = new Color(1f, 0.28f, 0.16f); pg.MinIntensity = 0.12f; pg.MaxIntensity = 0.95f; pg.Speed = 1.6f; pg.Phase = b * 0.9f; // Мигание.
                    AddDecorTag(frame.gameObject, 1, 0.75f, 1f); // Крупный декор.
                    AddDecorLight(frame, "BeaconLight", new Vector3(0f, 1.75f, 0f), new Color(1f, 0.32f, 0.2f), 0.9f, 6f); // Подсветка.
                }
            }
            // --- Биом 4: Гейзерное/споровое плато ---
            int geyserIdx = 0, floatIdx = 0, bigCrystalIdx = 0; // Счётчики.
            for (float s = 65f; s < L - 55f; s += 74f) // Дымящиеся гейзеры.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.GeyserPlateau, ref st)) continue; // Гейзерное плато (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 18f) || Planet.IsBridgeAt(s)) continue; // Не мешаем.
                geyserIdx++; // Следующий гейзер.
                float side = (geyserIdx % 2 == 0) ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(11f, 24f, LunarMath.Next01(ref st)); // 11–24 м от колеи.
                Vector3 dir = RouteOffsetDir(s + (LunarMath.Next01(ref st) - 0.5f) * 12f, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"Geyser_{geyserIdx}", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм.
                BuildGeyser(frame, ref st, geyserRock, geyserIdx % 2 == 0 ? new Color(0.8f, 0.85f, 0.92f, 0.42f) : new Color(0.95f, 0.85f, 0.72f, 0.4f)); // Гейзер с паром.
                AddSolidSphere(frame, new Vector3(0f, 0.5f, 0f), 1.7f); // Примитивный коллайдер гейзера.
                AddDecorTag(frame.gameObject, 1, 0.95f, Mathf.Lerp(0.25f, 1f, LunarMath.Next01(ref st))); // Крупный декор (плотность/дистанция по пресету).
                AddDecorLight(frame, "BeaconLight", new Vector3(0f, 0.8f, 0f), new Color(0.55f, 0.85f, 1f), 0.7f, 6.5f); // Холодное свечение расщелины.
            }
            for (float s = 90f; s < L - 50f; s += 58f) // Парящие аномальные камни.
            {
                if (!BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.GeyserPlateau, ref st)) continue; // Гейзерное плато (с плавным перетеканием у границ).
                if (NearCheckpointArc(s, 16f) || Planet.IsBridgeAt(s)) continue; // Не мешаем.
                floatIdx++; // Следующий камень.
                float side = (floatIdx % 2 == 0) ? 1f : -1f; // Сторона.
                float lat = side * Mathf.Lerp(14f, 28f, LunarMath.Next01(ref st)); // 14–28 м от колеи.
                Vector3 dir = RouteOffsetDir(s + (LunarMath.Next01(ref st) - 0.5f) * 14f, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"FloatingStone_{floatIdx}", dir, RoadForwardAt(s), _worldRoot, 2.6f + LunarMath.Next01(ref st) * 2.4f); // Приподнят над грунтом.
                BuildFloatingStone(frame, ref st, floatRock, (floatIdx % 2 == 0) ? runeCyan : runeAmber); // Камень с рунным свечением.
                Transform bobTarget = frame.Find("BobRoot"); if (bobTarget == null) bobTarget = frame; // Парит только визуал (коллайдер на статичном фрейме — физика не смещается).
                FloatBob bob = bobTarget.gameObject.AddComponent<FloatBob>(); bob.Amplitude = 0.22f + LunarMath.Next01(ref st) * 0.2f; bob.Speed = 0.42f + LunarMath.Next01(ref st) * 0.25f; bob.Spin = 5f + LunarMath.Next01(ref st) * 8f; bob.Phase = floatIdx * 1.3f; // Плавное парение.
                AddSolidSphere(frame, new Vector3(0f, 0f, 0f), 1.15f); // Примитивный коллайдер камня (неподвижен на всех пресетах).
                AddDecorTag(frame.gameObject, 1, 0.9f, Mathf.Lerp(0.3f, 1f, LunarMath.Next01(ref st)), new[] { "Rune" }); // Крупный декор.
            }
            for (float s = 115f; s < L - 65f; s += 132f) // Крупные светящиеся кристаллы (гейзерное плато и лес).
            {
                PlanetTerrain.BiomeType bt = Planet.BiomeTypeAt(s); // Биом.
                bool inGp = bt == PlanetTerrain.BiomeType.GeyserPlateau || BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.GeyserPlateau, ref st); // Гейзерное плато (или его пограничная полоса).
                bool inCf = bt == PlanetTerrain.BiomeType.CrystalForest || BiomeSceneryAllowed(s, PlanetTerrain.BiomeType.CrystalForest, ref st); // Кристальный лес (или его пограничная полоса).
                if (!inGp && !inCf) continue; // Только эти два биома (и плавные переходы).
                if (NearCheckpointArc(s, 20f) || Planet.IsBridgeAt(s)) continue; // Не мешаем.
                bigCrystalIdx++; // Следующий кристалл.
                float side = (bigCrystalIdx % 2 == 0) ? -1f : 1f; // Сторона.
                float lat = side * Mathf.Lerp(16f, 30f, LunarMath.Next01(ref st)); // 16–30 м от колеи.
                Vector3 dir = RouteOffsetDir(s + (LunarMath.Next01(ref st) - 0.5f) * 14f, lat); // Точка.
                Transform frame = MakeSurfaceFrame($"BigCrystal_{bigCrystalIdx}", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм.
                SinkCrystalFrame(frame); // v1.57: плотная посадка в грунт (Raycast, -0.38 м).
                Material cm = (bigCrystalIdx % 3 == 0) ? crystalAmber : ((bigCrystalIdx % 3 == 1) ? crystalCyan : crystalViolet); // Цвет.
                BuildCrystalCluster(frame, ref st, stoneDark, cm, Mathf.Lerp(1.3f, 2.2f, LunarMath.Next01(ref st))); // Большой кластер.
                AddSolidCapsule(frame, new Vector3(0f, 2.2f, 0f), 1.3f, 4.4f); // Коллайдер.
                AddDecorTag(frame.gameObject, 1, 1.2f, 1f, new[] { "Detail" }); // Крупный декор.
                AddLodGroup(frame, 8f); // LODGroup.
                AddDecorLight(frame, (bigCrystalIdx % 2 == 0) ? "CrystalLight" : "CrystalLightMinor", new Vector3(0f, 3.0f, 0f), (bigCrystalIdx % 3 == 0) ? new Color(1f, 0.7f, 0.3f) : ((bigCrystalIdx % 3 == 1) ? new Color(0.35f, 0.9f, 1f) : new Color(0.65f, 0.45f, 1f)), 1.7f, 10f); // Подсветка крупного кристалла.
            }
        }

        // Строит биолюминесцентное дерево с изогнутым стволом: сегменты ствола изгибаются, ветви и крона светятся.
        void BuildAlienTree(Transform frame, ref uint st, Material trunk, Material[] canopies, float minH, float maxH, bool giant = false)
        {
            int segs = giant ? 7 : 5; // Сегментов ствола.
            float height = giant ? maxH : Mathf.Lerp(minH, maxH, LunarMath.Next01(ref st)); // Высота.
            float bendYaw = LunarMath.Next01(ref st) * 360f; // Направление изгиба.
            float bendAmount = giant ? 13f : Mathf.Lerp(8f, 17f, LunarMath.Next01(ref st)); // Сила изгиба.
            Vector3 cursor = Vector3.zero; // Низ ствола.
            Vector3 axis = Vector3.up; // Текущая ось сегмента.
            float segH = height / segs; // Высота сегмента.
            for (int k = 0; k < segs; k++) // По сегментам.
            {
                float t = k / (float)(segs - 1); // 0..1.
                float radius = Mathf.Lerp(giant ? 0.95f : 0.42f, giant ? 0.34f : 0.16f, t); // Сужение кверху.
                float tilt = bendAmount * Mathf.Sin(t * Mathf.PI * 0.9f); // Изгиб.
                Quaternion q = Quaternion.AngleAxis(tilt, Quaternion.Euler(0f, bendYaw, 0f) * Vector3.right); // Наклон сегмента.
                axis = q * Vector3.up; // Новая ось.
                Vector3 center = cursor + axis * (segH * 0.5f); // Центр сегмента.
                Transform seg = RuntimeKit.Child("Trunk" + k, frame, center, q); // Сегмент (имя Trunk — основной LOD).
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "TrunkMesh", seg, Vector3.zero, new Vector3(radius * 2f, segH * 0.55f, radius * 2f), trunk, Layers.Prop, false, 0.28f); // Цилиндр ствола.
                cursor += axis * segH; // Вверх к следующему сегменту.
                if (!giant && k == 1) // Светящаяся полоса коры.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "BarkGlow" + k, seg, new Vector3(0f, 0f, radius + 0.01f), new Vector3(0.10f, segH * 0.7f, 0.06f), canopies[1], Layers.Prop, false, 0.35f, new Vector3(0f, bendYaw, 0f)); // Полоса свечения.
            }
            Transform top = RuntimeKit.Child("Crown", frame, cursor, Quaternion.identity); // Крона наверху.
            Material can = canopies[(int)(LunarMath.Next01(ref st) * canopies.Length) % canopies.Length]; // Цвет кроны.
            Material can2 = canopies[(int)(LunarMath.Next01(ref st) * canopies.Length) % canopies.Length]; // Второй цвет.
            float crownR = giant ? 3.4f : Mathf.Lerp(1.5f, 2.2f, LunarMath.Next01(ref st)); // Размер кроны.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "CanopyA", top, new Vector3(0f, 0.2f, 0f), new Vector3(crownR * 2f, crownR * 1.25f, crownR * 2f), can, Layers.Prop, false, 0.35f); // Основная крона.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "CanopyB", top, new Vector3(crownR * 0.72f, -0.5f, crownR * 0.25f), new Vector3(crownR * 1.35f, crownR * 0.9f, crownR * 1.35f), can2, Layers.Prop, false, 0.35f, new Vector3(0f, 30f, 12f)); // Боковая крона.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "CanopyC", top, new Vector3(-crownR * 0.62f, -0.8f, -crownR * 0.32f), new Vector3(crownR * 1.25f, crownR * 0.8f, crownR * 1.25f), can, Layers.Prop, false, 0.35f, new Vector3(10f, 0f, -14f)); // Вторая боковая крона.
            int details = giant ? 5 : 2; // Мелкие светящиеся сферы.
            for (int d = 0; d < details; d++) // Детали (скрываются на упрощённом LOD).
            {
                float ang = LunarMath.Next01(ref st) * Mathf.PI * 2f; // Угол.
                Vector3 p = new Vector3(Mathf.Cos(ang) * crownR * 0.9f, Mathf.Lerp(-crownR * 0.8f, crownR * 0.5f, LunarMath.Next01(ref st)), Mathf.Sin(ang) * crownR * 0.9f); // Позиция.
                float ds = Mathf.Lerp(0.24f, 0.52f, LunarMath.Next01(ref st)) * (giant ? 1.5f : 1f); // Размер.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "Detail" + d, top, p, new Vector3(ds, ds, ds), can2, Layers.Prop, false, 0.35f); // Светящаяся сфера.
            }
            // Пара изогнутых ветвей.
            int branches = giant ? 4 : 2; // Ветвей.
            for (int b = 0; b < branches; b++) // По ветвям.
            {
                float by = height * Mathf.Lerp(0.55f, 0.9f, b / (float)Mathf.Max(1, branches - 1)); // Высота ветви.
                Vector3 bp = cursor - axis * (height - by < 0.1f ? 0.2f : (height - by)); // Точка на стволе.
                float yaw = bendYaw + (b % 2 == 0 ? 55f : -65f) + b * 23f; // Направление ветви.
                Quaternion bq = Quaternion.Euler(0f, yaw, 0f) * Quaternion.AngleAxis(52f, Vector3.forward); // Ветвь вверх-вбок.
                Transform br = RuntimeKit.Child("Branch" + b, frame, bp, bq); // Ветвь.
                float bl = giant ? 3.2f : 1.6f; // Длина ветви.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "DetailBranch", br, new Vector3(0f, bl * 0.5f, 0f), new Vector3(giant ? 0.42f : 0.22f, bl * 0.5f, giant ? 0.42f : 0.22f), trunk, Layers.Prop, false, 0.28f); // Цилиндр ветви.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "DetailLeaf", br, new Vector3(0f, bl * 0.95f, 0f), new Vector3(crownR * 0.75f, crownR * 0.5f, crownR * 0.75f), can, Layers.Prop, false, 0.35f); // Светящийся пучок на конце.
            }
        }

        // Гигантский светящийся гриб: изогнутая ножка и крупная шляпка с пятнами-свечением.
        void BuildGiantMushroom(Transform frame, ref uint st, Material stem, Material cap, Material capGlow)
        {
            float h = Mathf.Lerp(2.6f, 4.4f, LunarMath.Next01(ref st)); // Высота гриба.
            float bend = Mathf.Lerp(-12f, 12f, LunarMath.Next01(ref st)); // Изгиб ножки.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Stem", frame, new Vector3(0f, h * 0.45f, 0f), new Vector3(0.62f, h * 0.48f, 0.62f), stem, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, bend)); // Ножка.
            float r = Mathf.Lerp(1.5f, 2.4f, LunarMath.Next01(ref st)); // Радиус шляпки.
            Transform capRoot = RuntimeKit.Child("CapRoot", frame, new Vector3(Mathf.Sin(bend * Mathf.Deg2Rad) * h * 0.45f, h * 0.92f, 0f)); // Верхушка ножки.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "Cap", capRoot, Vector3.zero, new Vector3(r * 2.2f, r * 0.72f, r * 2.2f), cap, Layers.Prop, false, 0.4f); // Шляпка.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "CapUnder", capRoot, new Vector3(0f, -r * 0.16f, 0f), new Vector3(r * 1.85f, 0.07f, r * 1.85f), capGlow, Layers.Prop, false, 0.4f); // Светящиеся пластинки снизу.
            for (int k = 0; k < 4; k++) // Пятна на шляпке.
            {
                float ang = LunarMath.Next01(ref st) * Mathf.PI * 2f; // Угол.
                float rad = r * Mathf.Lerp(0.25f, 0.78f, LunarMath.Next01(ref st)); // Радиус.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "Detail" + k, capRoot, new Vector3(Mathf.Cos(ang) * rad, r * 0.28f, Mathf.Sin(ang) * rad), new Vector3(r * 0.42f, r * 0.18f, r * 0.42f), capGlow, Layers.Prop, false, 0.4f); // Светящееся пятно.
            }
        }

        // Инопланетный коралл: ветвящиеся светящиеся отростки (мелкий декор без коллайдеров).
        void BuildCoral(Transform frame, ref uint st, Material coral, Material glow)
        {
            int n = 4 + (int)(LunarMath.Next01(ref st) * 4f); // Число ветвей.
            for (int k = 0; k < n; k++) // По ветвям.
            {
                float ang = k * Mathf.PI * 2f / n + LunarMath.Next01(ref st) * 0.5f; // Направление.
                float h = Mathf.Lerp(0.5f, 1.35f, LunarMath.Next01(ref st)); // Высота ветви.
                float tilt = Mathf.Lerp(18f, 46f, LunarMath.Next01(ref st)); // Наклон.
                Vector3 dir = Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 0f) * new Vector3(0f, 1f, 0f); // Ось вверх.
                Quaternion q = Quaternion.Euler(Mathf.Cos(ang * 0.7f) * tilt, ang * Mathf.Rad2Deg, Mathf.Sin(ang * 0.7f) * tilt); // Поворот ветви.
                Transform br = RuntimeKit.Child("CoralBranch" + k, frame, new Vector3(0f, 0.08f, 0f), q); // Ветвь.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "BranchMesh", br, new Vector3(0f, h * 0.5f, 0f), new Vector3(0.14f, h * 0.5f, 0.14f), coral, Layers.Prop, false, 0.32f); // Отросток.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "BranchTip", br, new Vector3(0f, h * 1.02f, 0f), new Vector3(0.20f, 0.24f, 0.20f), glow, Layers.Prop, false, 0.35f); // Светящийся кончик.
            }
        }

        // Дымящийся гейзер: каменный конус с жерлом, свечением дна и системой частиц «GeyserSteam» (управляется пресетом качества).
        void BuildGeyser(Transform frame, ref uint st, Material rock, Color steamColor)
        {
            float r = Mathf.Lerp(1.2f, 1.9f, LunarMath.Next01(ref st)); // Радиус основания.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Base", frame, new Vector3(0f, 0.22f, 0f), new Vector3(r * 2.6f, 0.22f, r * 2.4f), rock, Layers.Prop, false, 0.25f); // Подошва.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "ConeLow", frame, new Vector3(0f, 0.55f, 0f), new Vector3(r * 2.0f, 0.42f, r * 1.9f), rock, Layers.Prop, false, 0.25f, new Vector3(0f, LunarMath.Next01(ref st) * 60f, 2f)); // Нижний ярус.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "ConeTop", frame, new Vector3(0f, 0.95f, 0f), new Vector3(r * 1.25f, 0.34f, r * 1.2f), rock, Layers.Prop, false, 0.25f, new Vector3(2f, LunarMath.Next01(ref st) * 60f, -2f)); // Верхний ярус.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "VentGlow", frame, new Vector3(0f, 1.24f, 0f), new Vector3(r * 0.55f, 0.05f, r * 0.55f), RuntimeKit.Lit("GeyserVentGlow", new Color(0.4f, 0.85f, 0.95f), 0f, 0.3f, new Color(0.3f, 0.9f, 1.1f)), Layers.Prop, false, 0.3f); // Светящееся жерло.
            for (int k = 0; k < 3; k++) // Камни-брызги вокруг жерла.
            {
                float ang = LunarMath.Next01(ref st) * Mathf.PI * 2f; // Угол.
                float rad = r * Mathf.Lerp(1.3f, 2.0f, LunarMath.Next01(ref st)); // Радиус.
                float sz = Mathf.Lerp(0.3f, 0.65f, LunarMath.Next01(ref st)); // Размер.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DetailRock" + k, frame, new Vector3(Mathf.Cos(ang) * rad, sz * 0.4f, Mathf.Sin(ang) * rad), new Vector3(sz, sz * 0.7f, sz), rock, Layers.Prop, false, 0.25f, new Vector3(0f, ang * Mathf.Rad2Deg, 12f)); // Камень.
            }
            // Пар: лёгкая система частиц (на Low — разрежённая, на High/Ultra — плотнее; управляется WorldQualityManager).
            Transform steamRoot = RuntimeKit.Child("GeyserSteam", frame, new Vector3(0f, 1.35f, 0f)); // Объект пара.
            ParticleSystem ps = steamRoot.gameObject.AddComponent<ParticleSystem>(); // Система частиц.
            ParticleSystem.MainModule main = ps.main; // Основные параметры.
            main.loop = true; main.playOnAwake = true; main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 4.0f); // Время жизни.
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 2.4f); main.startSize = new ParticleSystem.MinMaxCurve(0.9f, 2.2f); // Скорость и размер.
            main.startColor = new ParticleSystem.MinMaxGradient(steamColor, new Color(steamColor.r, steamColor.g, steamColor.b, steamColor.a * 0.55f)); // Полупрозрачный пар.
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 22; main.gravityModifier = -0.015f; // Вверх.
            ParticleSystem.EmissionModule em = ps.emission; em.enabled = true; em.rateOverTime = 7f; // Базовая эмиссия.
            ParticleSystem.ShapeModule shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 9f; shape.radius = 0.25f; // Узкий конус вверх.
            ParticleSystemRenderer pr = steamRoot.GetComponent<ParticleSystemRenderer>(); // Рендерер.
            pr.renderMode = ParticleSystemRenderMode.Billboard; pr.shadowCastingMode = ShadowCastingMode.Off; pr.receiveShadows = false; // Без теней.
            pr.sharedMaterial = GeyserSteamMaterial(); // Общий полупрозрачный материал пара.
        }

        // Материал частиц пара гейзеров (создаётся один раз, процедурная круглая текстура).
        Material _geyserSteamMat; // Кэш.
        Material GeyserSteamMaterial()
        {
            if (_geyserSteamMat != null) return _geyserSteamMat; // Уже создан.
            const int n = 48; // Размер мягкой круглой текстуры (v0.65: выше, чтобы пар не выглядел квадратами).
            Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "GeyserSteamTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }; // Текстура.
            Color[] px = new Color[n * n]; // Пиксели.
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f; float d = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)); px[y * n + x] = new Color(1f, 1f, 1f, d * d * (3f - 2f * d)); } // Мягкий радиальный градиент (края прозрачны).
            tex.SetPixels(px); tex.Apply(true); // Применяем.
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit"); if (sh == null) sh = Shader.Find("Sprites/Default"); // Шейдер частиц.
            Material m = new Material(sh) { name = "GeyserSteamMat" }; // Материал.
            m.enableInstancing = true; // GPU Instancing частиц пара.
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex); // URP текстура.
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex); // Запасное свойство.
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.85f)); // Белый множитель.
            if (m.HasProperty("_Color")) m.SetColor("_Color", new Color(1f, 1f, 1f, 0.85f)); // Запасной цвет.
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f); // Прозрачный.
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f); // Alpha-смешивание.
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha); // Источник.
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha); // Приёмник.
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f); // Без записи глубины.
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f); // Двусторонний.
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f); // Без отсечения по альфе.
            if (m.HasProperty("_SoftParticlesEnabled")) m.SetFloat("_SoftParticlesEnabled", 1f); // Мягкие частицы.
            if (m.HasProperty("_SoftParticlesNearFadeDistance")) m.SetFloat("_SoftParticlesNearFadeDistance", 0.2f); // Ближнее затухание у геометрии.
            if (m.HasProperty("_SoftParticlesFarFadeDistance")) m.SetFloat("_SoftParticlesFarFadeDistance", 1.5f); // Дальнее.
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.EnableKeyword("_SOFTPARTICLES_ON"); m.SetOverrideTag("RenderType", "Transparent"); // Прозрачность/мягкие частицы (без квадратных спрайтов).
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10; // Прозрачная очередь.
            _geyserSteamMat = m; // Кэшируем.
            return m; // Результат.
        }

        // Парящий аномальный камень с рунными светящимися вставками (поднимается над землёй, покачивается через FloatBob).
        void BuildFloatingStone(Transform frame, ref uint st, Material rock, Material rune)
        {
            float r = Mathf.Lerp(0.8f, 1.35f, LunarMath.Next01(ref st)); // Радиус камня.
            Transform bobRoot = RuntimeKit.Child("BobRoot", frame, Vector3.zero); // Контейнер парения (визуал покачивается, коллайдер фрейма остаётся на месте).
            Transform body = RuntimeKit.Child("StoneBody", bobRoot, Vector3.zero, Quaternion.Euler(Mathf.Lerp(-25f, 25f, LunarMath.Next01(ref st)), LunarMath.Next01(ref st) * 360f, Mathf.Lerp(-25f, 25f, LunarMath.Next01(ref st)))); // Наклонённое тело.
            RuntimeKit.Primitive(PrimitiveType.Cube, "StoneCore", body, Vector3.zero, new Vector3(r * 1.8f, r * 1.5f, r * 1.7f), rock, Layers.Prop, false, 0.3f); // Основной камень.
            RuntimeKit.Primitive(PrimitiveType.Cube, "StoneSideA", body, new Vector3(r * 0.95f, -r * 0.2f, 0.1f), new Vector3(r * 0.8f, r * 1.0f, r * 1.1f), rock, Layers.Prop, false, 0.3f, new Vector3(12f, 20f, -14f)); // Боковой скол.
            RuntimeKit.Primitive(PrimitiveType.Cube, "StoneSideB", body, new Vector3(-r * 0.7f, r * 0.45f, -r * 0.3f), new Vector3(r * 0.9f, r * 0.8f, r * 0.8f), rock, Layers.Prop, false, 0.3f, new Vector3(-18f, 35f, 10f)); // Верхний скол.
            for (int k = 0; k < 3; k++) // Светящиеся рунные полосы (детали скрываются на упрощённом LOD).
            {
                float ang = k * 120f + 30f; // Угол.
                Quaternion q = Quaternion.Euler(0f, ang, 0f); // Ориентация.
                Vector3 p = q * new Vector3(0f, Mathf.Lerp(-0.2f, 0.25f, LunarMath.Next01(ref st)) * r, r * 0.88f); // Позиция на грани.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Rune" + k, body, p, new Vector3(r * 0.14f, r * 0.9f, r * 0.06f), rune, Layers.Prop, false, 0.35f, new Vector3(0f, ang, 12f)); // Руна.
            }
            RuntimeKit.Primitive(PrimitiveType.Sphere, "CoreGlow", body, new Vector3(0f, -r * 0.85f, 0f), new Vector3(r * 0.6f, r * 0.25f, r * 0.6f), rune, Layers.Prop, false, 0.35f); // Свечение снизу.
        }

        // Крупный светящийся кристальный кластер на каменном основании (для разломов и гейзерного плато).
        void BuildCrystalCluster(Transform frame, ref uint st, Material rock, Material cm, float scale)
        {
            GameObject mound = RuntimeKit.Primitive(PrimitiveType.Sphere, "Mound", frame, new Vector3(0f, 0.25f * scale, 0f), new Vector3(3.2f * scale, 0.7f * scale, 2.8f * scale), rock, Layers.Prop, false, 0.25f, new Vector3(0f, LunarMath.Next01(ref st) * 60f, 0f)); // Основание.
            int shards = 5 + (int)(LunarMath.Next01(ref st) * 3f); // Число шардов.
            GameObject core = RuntimeKit.Primitive(PrimitiveType.Cube, "CrystalCore", frame, new Vector3(0f, 2.1f * scale, 0f), new Vector3(0.75f * scale, 4.2f * scale, 0.75f * scale), cm, Layers.Prop, false, 0.55f, new Vector3(4f, LunarMath.Next01(ref st) * 40f, 5f)); // Главный шард.
            List<Transform> segs = new List<Transform>(); // v0.23: боковые сегменты жилы.
            for (int k = 0; k < shards; k++) // Боковые шарды.
            {
                float ang = k * Mathf.PI * 2f / shards + LunarMath.Next01(ref st) * 0.5f; // Угол.
                float rad = Mathf.Lerp(0.6f, 1.6f, LunarMath.Next01(ref st)) * scale; // Радиус.
                float h = Mathf.Lerp(1.6f, 3.8f, LunarMath.Next01(ref st)) * scale; // Высота.
                float w = Mathf.Lerp(0.28f, 0.58f, LunarMath.Next01(ref st)) * scale; // Толщина.
                Vector3 p = new Vector3(Mathf.Cos(ang) * rad, h * 0.42f, Mathf.Sin(ang) * rad); // Позиция.
                Vector3 eul = new Vector3(Mathf.Lerp(-26f, 26f, LunarMath.Next01(ref st)), LunarMath.Next01(ref st) * 360f, Mathf.Lerp(-26f, 26f, LunarMath.Next01(ref st))); // Наклон.
                GameObject shard = RuntimeKit.Primitive(PrimitiveType.Cube, (k < 2 ? "Detail" : "Shard") + k, frame, p, new Vector3(w, h, w), cm, Layers.Prop, false, 0.55f, eul); // Шард.
                segs.Add(shard.transform); // v0.23: в сегменты жилы.
            }
            AttachVein(frame, core.transform, mound.transform, segs, 120f); // v0.23: крупный кластер — добываемая жила с прочностью.
        }

        public const float CrystalGroundSink = 0.38f; // v1.59: заглубление каменной подложки/основания кристалла в грунт, м (0.35–0.45).

        // v1.57: точка установки кристалла по Raycast до поверхности рельефа с заглублением основания (fallback — высота Terrain).
        Vector3 CrystalGroundPoint(Vector3 approx, float sink = CrystalGroundSink)
        {
            int mask = (1 << Layers.Terrain) | (1 << Layers.Step); // Только твёрдый рельеф/ступени.
            Vector3 origin = new Vector3(approx.x, approx.y + 6f, approx.z); // Старт чуть выше точки.
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 24f, mask, QueryTriggerInteraction.Ignore)) return hit.point + Vector3.down * sink; // Точный контакт с рельефом - заглубление.
            if (Planet != null) return new Vector3(approx.x, Planet.SurfaceHeight(approx.x, approx.z) - sink, approx.z); // Аналитический fallback.
            return approx + Vector3.down * sink; // Крайний случай.
        }
        // Сажает фрейм кристалла на грунт (по вертикали, X/Z не меняются).
        void SinkCrystalFrame(Transform frame, float sink = CrystalGroundSink) { if (frame != null) frame.position = CrystalGroundPoint(frame.position, sink); }

        // v1.57: LOD жилы — каменная подложка (RockBase) и ядро (Core) входят в упрощённый LOD1 и в тот же слой/дальность, что и кристалл,
        // поэтому основание никогда не исчезает раньше светящихся шардов (никаких «левитирующих» кристаллов вдалеке).
        void EnsureCrystalVeinLod(Transform frame, Transform rockBase, Transform core)
        {
            if (frame == null) return; // Нет фрейма.
            Renderer[] all = ActiveVisualRenderers(frame); if (all == null || all.Length < 2) return; // Одиночному рендереру LOD не нужен.
            List<Renderer> simple = new List<Renderer>(); // Упрощённый набор: подложка + ядро.
            Renderer rRock = rockBase != null ? (rockBase.GetComponent<Renderer>() != null ? rockBase.GetComponent<Renderer>() : rockBase.GetComponentInChildren<Renderer>(true)) : null;
            Renderer rCore = core != null ? (core.GetComponent<Renderer>() != null ? core.GetComponent<Renderer>() : core.GetComponentInChildren<Renderer>(true)) : null;
            if (rRock != null && System.Array.IndexOf(all, rRock) >= 0) simple.Add(rRock); // Каменное основание обязательно остаётся в LOD1.
            if (rCore != null && !simple.Contains(rCore) && System.Array.IndexOf(all, rCore) >= 0) simple.Add(rCore); // Ядро кристалла.
            if (simple.Count == 0) return; // Нет обязательных частей — не трогаем LOD.
            Bounds b; float h = TryVisualBounds(all, out b) ? Mathf.Max(1f, b.size.y) : 1f; // Высота для расчёта экранной доли.
            SetEnvironmentLod(frame, h, all, simple.ToArray()); // Единый LODGroup с подложкой в каждом уровне.
        }

        // v0.23: превращает кристаллический кластер во фрейме в добываемую жилу CrystalVein и регистрирует её в мире.
        CrystalVein AttachVein(Transform frame, Transform core, Transform rockBase, List<Transform> segments, float maxDurability)
        {
            if (frame == null || core == null) return null; // Нет основы.
            frame.gameObject.layer = Layers.Prop; // Слой жилы/декора для Raycast инструмента и столкновений.
            SwapCrystalVeinModel(frame, ref core, ref rockBase, segments); // v0.45: визуал жилы — CrystalVein_Cluster (RockBase/Core/Shard_0..3), старые примитивы скрыты; контракт откола сохранён.
            CrystalVein vein = frame.gameObject.GetComponent<CrystalVein>(); if (vein == null) vein = frame.gameObject.AddComponent<CrystalVein>(); // Компонент жилы.
            vein.Initialize(this, _veins.Count, rockBase, core, segments, maxDurability); // Инициализация (прочность, материалы, искры).
            EnsureCrystalVeinLod(frame, rockBase, core); // v1.57: подложка и ядро в одном LODGroup/слое — подложка не пропадает раньше кристалла.
            _veins.Add(vein); // В список мира.
            return vein; // Готово.
        }

        // Полуразрушенная эстакада: опоры, обломок пролёта с арматурой и мусором.
        void BuildOverpassRuin(Transform frame, ref uint st, Material concrete, Material metal, Material rust)
        {
            float len = Mathf.Lerp(8f, 12f, LunarMath.Next01(ref st)); // Длина пролёта.
            float tilt = Mathf.Lerp(6f, 15f, LunarMath.Next01(ref st)); // Крен.
            Transform deck = RuntimeKit.Child("Deck", frame, new Vector3(0f, 4.2f, 0f), Quaternion.Euler(tilt * 0.5f, LunarMath.Next01(ref st) * 20f - 10f, tilt)); // Пролёт.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DeckSlab", deck, Vector3.zero, new Vector3(4.2f, 0.6f, len), concrete, Layers.Prop, false, 0.24f); // Плита.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DeckRail", deck, new Vector3(2.0f, 0.45f, 0f), new Vector3(0.18f, 0.6f, len * 0.9f), metal, Layers.Prop, false, 0.3f); // Ограждение (уцелевшая часть).
            RuntimeKit.Primitive(PrimitiveType.Cube, "DeckBroken", deck, new Vector3(-1.5f, 0.15f, len * 0.48f), new Vector3(1.6f, 0.35f, 1.6f), concrete, Layers.Prop, false, 0.24f, new Vector3(22f, 15f, 18f)); // Отломанный край.
            for (int p = 0; p < 2; p++) // Опоры.
            {
                float z = p == 0 ? -len * 0.34f : len * 0.34f; // Позиция опоры.
                float x = p == 0 ? -1.8f : 1.8f; // Смещение.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Pillar", frame, new Vector3(x, 2.1f, z), new Vector3(1.3f, 4.2f, 1.3f), concrete, Layers.Prop, false, 0.24f, new Vector3(0f, LunarMath.Next01(ref st) * 20f, (p == 0 ? 1f : -1f) * 3f)); // Опора.
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarCap", frame, new Vector3(x, 4.15f, z), new Vector3(2.0f, 0.35f, 1.8f), concrete, Layers.Prop, false, 0.24f); // Оголовок.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Rebar", frame, new Vector3(x + 0.4f, 4.6f, z + 0.5f), new Vector3(0.08f, 0.9f, 0.08f), rust, Layers.Prop, false, 0.3f, new Vector3(24f, 0f, 18f)); // Арматура.
            }
            for (int d = 0; d < 4; d++) // Обломки бетона и арматуры на земле (скрываются на упрощённом LOD).
            {
                float ang = LunarMath.Next01(ref st) * Mathf.PI * 2f; // Угол.
                float rad = Mathf.Lerp(2.2f, 5.0f, LunarMath.Next01(ref st)); // Радиус.
                float sz = Mathf.Lerp(0.5f, 1.3f, LunarMath.Next01(ref st)); // Размер.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DetailRubble" + d, frame, new Vector3(Mathf.Cos(ang) * rad, sz * 0.3f, Mathf.Sin(ang) * rad), new Vector3(sz, sz * 0.55f, sz * 1.2f), (d % 2 == 0) ? concrete : rust, Layers.Prop, false, 0.25f, new Vector3(0f, LunarMath.Next01(ref st) * 90f, 12f)); // Обломок.
            }
        }

        // Трубопровод на опорах: несколько параллельных труб с фланцами и вентилем.
        void BuildPipeRun(Transform frame, ref uint st, Material metal, Material rust, Material hazard)
        {
            int pipes = 2 + (int)(LunarMath.Next01(ref st) * 2f); // 2–3 трубы.
            float len = Mathf.Lerp(7f, 11f, LunarMath.Next01(ref st)); // Длина участка.
            for (int p = 0; p < pipes; p++) // По трубам.
            {
                float x = (p - (pipes - 1) * 0.5f) * 0.72f; // Смещение.
                float y = 0.7f + (p % 2) * 0.45f; // Высота.
                float tilt = (p % 2 == 0) ? 3f : -5f; // Лёгкий наклон.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Pipe", frame, new Vector3(x, y, 0f), new Vector3(0.44f, len * 0.5f, 0.44f), (p % 2 == 0) ? metal : rust, Layers.Prop, false, 0.4f, new Vector3(90f, 0f, tilt)); // Труба.
                for (int f = -1; f <= 1; f += 2) // Фланцы.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "Flange", frame, new Vector3(x, y, f * len * 0.42f), new Vector3(0.62f, 0.09f, 0.62f), hazard, Layers.Prop, false, 0.35f, new Vector3(90f, 0f, tilt)); // Фланец.
            }
            for (int s = -1; s <= 1; s += 2) // Опора по краям.
            {
                RuntimeKit.Primitive(PrimitiveType.Cube, "Support", frame, new Vector3(0f, 0.55f, s * len * 0.34f), new Vector3(pipes * 0.8f, 1.0f, 0.35f), metal, Layers.Prop, false, 0.3f); // Опора.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DetailSaddle", frame, new Vector3(0f, 1.12f, s * len * 0.34f), new Vector3(pipes * 0.86f, 0.14f, 0.5f), rust, Layers.Prop, false, 0.3f); // Седло трубы.
            }
            RuntimeKit.Primitive(PrimitiveType.Sphere, "DetailValve", frame, new Vector3(0.5f, 1.25f, 0f), new Vector3(0.36f, 0.36f, 0.36f), hazard, Layers.Prop, false, 0.35f); // Вентиль.
        }

        // Заброшенная буровая вышка: решётчатая ферма с лебёдкой и мигающей лампой.
        void BuildDrillDerrick(Transform frame, ref uint st, Material metal, Material rust, Material dark, Material lampMat, float height)
        {
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Base", frame, new Vector3(0f, 0.18f, 0f), new Vector3(4.4f, 0.18f, 4.4f), dark, Layers.Prop, false, 0.3f); // Основание.
            int levels = 4; // Ярусов фермы.
            float w0 = 1.5f, w1 = 0.78f; // Полуширина внизу и вверху.
            for (int l = 0; l < levels; l++) // По ярусам.
            {
                float y = 1.0f + l * (height - 1.5f) / levels; // Низ яруса.
                float half = Mathf.Lerp(w0, w1, l / (float)(levels - 1)); // Полуширина яруса.
                for (int c = 0; c < 4; c++) // Ноги.
                {
                    float x = ((c & 1) == 0 ? -1f : 1f) * half, z = ((c & 2) == 0 ? -1f : 1f) * half; // Угол.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "DerrickLeg", frame, new Vector3(x, y + (height - 1.5f) / levels * 0.5f, z), new Vector3(0.20f, (height - 1.5f) / levels, 0.20f), (l % 2 == 0) ? metal : rust, Layers.Prop, false, 0.3f); // Нога.
                }
                RuntimeKit.Primitive(PrimitiveType.Cube, "DerrickBeam", frame, new Vector3(0f, y, half), new Vector3(half * 2f, 0.12f, 0.12f), dark, Layers.Prop, false, 0.3f); // Связь.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DerrickBeam", frame, new Vector3(half, y, 0f), new Vector3(0.12f, 0.12f, half * 2f), dark, Layers.Prop, false, 0.3f); // Связь.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DetailBrace", frame, new Vector3(0f, y + 0.75f, half), new Vector3(half * 2.4f, 0.08f, 0.08f), rust, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 38f)); // Раскос (деталь).
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "TopDeck", frame, new Vector3(0f, height - 0.15f, 0f), new Vector3(2.0f, 0.25f, 2.0f), metal, Layers.Prop, false, 0.3f); // Верхняя площадка.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Winch", frame, new Vector3(0f, 1.2f, 1.8f), new Vector3(1.1f, 0.6f, 1.1f), dark, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 90f)); // Лебёдка.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "DrillPipe", frame, new Vector3(2.2f, 0.45f, -1.4f), new Vector3(0.34f, 2.2f, 0.34f), rust, Layers.Prop, false, 0.4f, new Vector3(0f, 0f, 90f)); // Труба на земле.
            GameObject lamp = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(0f, height + 0.15f, 0f), new Vector3(0.24f, 0.24f, 0.24f), lampMat, Layers.Prop, false); // Лампа.
            PulseGlow pg = lamp.AddComponent<PulseGlow>(); pg.Target = lamp.GetComponent<Renderer>(); pg.Color = new Color(1f, 0.4f, 0.2f); pg.Speed = 1.2f; pg.Phase = height; // Мигание.
        }

        // Грузовой контейнер с рёбрами и (опционально) распахнутой дверью.
        void BuildCargoContainer(Transform frame, ref uint st, Material body, Material dark, bool openDoors)
        {
            float yaw = LunarMath.Next01(ref st) * 40f - 20f; // Небольшой поворот.
            Transform box = RuntimeKit.Child("ContainerBody", frame, new Vector3(0f, 1.3f, 0f), Quaternion.Euler(0f, yaw, 0f)); // Корпус.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Container", box, Vector3.zero, new Vector3(2.5f, 2.6f, 6.0f), body, Layers.Prop, false, 0.28f); // Контейнер.
            for (int r = 0; r < 5; r++) // Рёбра жёсткости (деталь).
                RuntimeKit.Primitive(PrimitiveType.Cube, "DetailRib" + r, box, new Vector3(-1.28f, 0f, -2.2f + r * 1.1f), new Vector3(0.08f, 2.4f, 0.14f), dark, Layers.Prop, false, 0.3f); // Ребро.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DetailTopRail", box, new Vector3(0f, 1.32f, 0f), new Vector3(2.6f, 0.10f, 6.1f), dark, Layers.Prop, false, 0.3f); // Верхний рельс.
            if (openDoors) // Распахнутые створки.
            {
                RuntimeKit.Primitive(PrimitiveType.Cube, "DoorA", box, new Vector3(-1.15f, 0f, 3.45f), new Vector3(1.1f, 2.3f, 0.09f), body, Layers.Prop, false, 0.28f, new Vector3(0f, -48f, 0f)); // Створка A.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DoorB", box, new Vector3(1.15f, 0f, 3.45f), new Vector3(1.1f, 2.3f, 0.09f), dark, Layers.Prop, false, 0.3f, new Vector3(0f, 42f, 0f)); // Створка B.
            }
        }

        // Каменная арка-лендмарк: две массивные опоры и клинчатый свод со светящимися рунами.
        void BuildStoneArch(Transform frame, ref uint st, Material stone, Material stoneDark, Material rune)
        {
            for (int side = -1; side <= 1; side += 2) // Две опоры.
            {
                float x = side * 2.8f; // Смещение опоры.
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarBase", frame, new Vector3(x, 0.55f, 0f), new Vector3(2.4f, 1.1f, 2.6f), stoneDark, Layers.Prop, false, 0.25f, new Vector3(0f, side * 6f, 0f)); // Основание опоры.
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarMid", frame, new Vector3(x, 2.2f, 0f), new Vector3(1.9f, 2.2f, 2.0f), stone, Layers.Prop, false, 0.25f, new Vector3(side * 2f, 0f, side * 3f)); // Средний блок.
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarTop", frame, new Vector3(x - side * 0.15f, 3.9f, 0f), new Vector3(1.7f, 1.3f, 1.8f), stone, Layers.Prop, false, 0.25f, new Vector3(0f, side * 12f, side * 6f)); // Верхний блок.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DetailRune" + side, frame, new Vector3(x - side * 1.03f, 2.3f, 0f), new Vector3(0.06f, 2.8f, 0.22f), rune, Layers.Prop, false, 0.35f); // Руна на опоре.
            }
            Transform arch = RuntimeKit.Child("Arch", frame, new Vector3(0f, 5.2f, 0f), Quaternion.Euler(0f, 0f, 4f)); // Свод.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Lintel", arch, Vector3.zero, new Vector3(6.6f, 1.2f, 2.1f), stone, Layers.Prop, false, 0.25f); // Клинчатая балка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LintelTop", arch, new Vector3(0.3f, 0.85f, 0f), new Vector3(5.2f, 0.7f, 1.7f), stoneDark, Layers.Prop, false, 0.25f, new Vector3(0f, 0f, -4f)); // Верхний камень.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DetailRune", arch, new Vector3(0f, -0.1f, 1.08f), new Vector3(3.2f, 0.18f, 0.06f), rune, Layers.Prop, false, 0.35f); // Светящаяся руна на своде.
        }

        // Наклонённая вышка-лендмарк: высокая ферма с креном, антеннами и мигающим маяком.
        void BuildTiltedTower(Transform frame, ref uint st, Material metal, Material rust, Material dark, Material lampMat, float height)
        {
            Transform tower = RuntimeKit.Child("Tower", frame, Vector3.zero, Quaternion.Euler(LunarMath.Next01(ref st) * 10f - 5f, LunarMath.Next01(ref st) * 60f, 17f)); // Крен ~17°.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Foot", tower, new Vector3(0f, 0.3f, 0f), new Vector3(3.6f, 0.3f, 3.6f), dark, Layers.Prop, false, 0.3f); // Подошва.
            int levels = 6; // Ярусов.
            float w0 = 1.45f, w1 = 0.55f; // Полуширина.
            for (int l = 0; l < levels; l++) // По ярусам.
            {
                float y = 0.8f + l * (height - 1.2f) / levels; // Низ яруса.
                float hh = (height - 1.2f) / levels; // Высота яруса.
                float half = Mathf.Lerp(w0, w1, l / (float)(levels - 1)); // Полуширина.
                for (int c = 0; c < 4; c++) // Ноги.
                {
                    float x = ((c & 1) == 0 ? -1f : 1f) * half, z = ((c & 2) == 0 ? -1f : 1f) * half; // Угол.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "TrussLeg", tower, new Vector3(x, y + hh * 0.5f, z), new Vector3(0.22f, hh, 0.22f), (l % 2 == 0) ? metal : rust, Layers.Prop, false, 0.32f); // Нога фермы.
                }
                RuntimeKit.Primitive(PrimitiveType.Cube, "TrussBeam", tower, new Vector3(0f, y, half), new Vector3(half * 2f, 0.13f, 0.13f), dark, Layers.Prop, false, 0.32f); // Связь.
                RuntimeKit.Primitive(PrimitiveType.Cube, "TrussBeam", tower, new Vector3(half, y, 0f), new Vector3(0.13f, 0.13f, half * 2f), dark, Layers.Prop, false, 0.32f); // Связь.
                if (l % 2 == 0) RuntimeKit.Primitive(PrimitiveType.Cube, "DetailBrace", tower, new Vector3(0f, y + hh * 0.5f, half), new Vector3(half * 2.1f, 0.07f, 0.07f), rust, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 42f)); // Раскос.
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "TopPlatform", tower, new Vector3(0f, height - 0.1f, 0f), new Vector3(2.0f, 0.26f, 2.0f), metal, Layers.Prop, false, 0.32f); // Верхняя площадка.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "AntennaMast", tower, new Vector3(0.4f, height + 1.4f, 0.2f), new Vector3(0.10f, 1.5f, 0.10f), dark, Layers.Prop, false, 0.3f); // Антенна.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "AntennaDish", tower, new Vector3(0.9f, height + 0.7f, 0.2f), new Vector3(1.3f, 0.18f, 1.3f), metal, Layers.Prop, false, 0.35f, new Vector3(0f, 0f, 52f)); // Тарелка.
            GameObject lamp = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", tower, new Vector3(0.4f, height + 2.95f, 0.2f), new Vector3(0.28f, 0.28f, 0.28f), lampMat, Layers.Prop, false); // Маяк.
            PulseGlow pg = lamp.AddComponent<PulseGlow>(); pg.Target = lamp.GetComponent<Renderer>(); pg.Color = new Color(1f, 0.48f, 0.2f); pg.MinIntensity = 0.12f; pg.MaxIntensity = 0.95f; pg.Speed = 1.15f; pg.Phase = 1.7f; // Мигание.
        }

        // v1.11: публичная обёртка для менеджера качества — LODGroup декору, у которого его ещё нет.
        public void AddRuntimeLodGroup(Transform root, float height) { AddLodGroup(root, height); }

        // v1.11: ставит рендереры объекта в очередь на слой дистанционного отсечения (SmallDetails/LargeLandmarks).
        // Применение отложено на следующий кадр (ApplyPendingRenderLayers): временные коллайдеры примитивов к тому моменту уже уничтожены,
        // а рендереры с постоянными коллайдерами (стволы, валуны, перила, настил) остаются на Prop/Step — физика не меняется.
        void AssignRenderLayer(Transform root, int layer)
        {
            if (root == null) return; // Нет объекта.
            Renderer[] rs = root.GetComponentsInChildren<Renderer>(true); // Все рендереры поддерева.
            for (int i = 0; i < rs.Length; i++) { Renderer r = rs[i]; if (r != null) EnqueueRenderLayer(r.gameObject, layer); } // В очередь.
        }

        // v1.55: пороги LODGroup для растительности (кусты с плодами, трава, грибы), мелких камней и пропсов.
        // LOD0→LOD1 — 4% высоты экрана (диапазон 0.04–0.06): полная модель с плодами/основанием не переключается в упор перед игроком;
        // LOD1→Culled — 1% (диапазон 0.01–0.015). Крупные ориентиры (выше 10 м) сохраняют прежнюю максимальную дальность (0.0015).
        public const float LodFullTransition = 0.04f; // screenRelativeTransitionHeight перехода LOD0 → LOD1 (0.04–0.06).
        public const float LodCullTransition = 0.01f; // screenRelativeTransitionHeight отсечения LOD1 → Culled для растительности/камней/пропсов (0.01–0.015).
        public const float LodLandmarkCullTransition = 0.0015f; // Крупные объекты/ориентиры (≥ 10 м) — прежняя максимальная дальность видимости.
        public const float LodSmallHeightThreshold = 10f; // Порог высоты (м): ниже — растения/камни/пропсы, выше — крупные ориентиры.
        public static float LodCullForHeight(float height) => height >= LodSmallHeightThreshold ? LodLandmarkCullTransition : LodCullTransition; // Выбор порога отсечения по габариту.

        // Добавляет LODGroup крупному объекту: LOD0 — все рендереры, LOD1 — упрощённый набор (ствол/корпус/опоры), далее отсечение.
        void AddLodGroup(Transform root, float height, params Renderer[] simplified)
        {
            if (root == null) return; // Нет объекта.
            LODGroup existing = root.GetComponent<LODGroup>(); if (existing != null) { existing.size = Mathf.Max(existing.size, height); return; } // v1.57: не дублируем и не перезаписываем уже настроенный LOD (например, у жил с RockBase в LOD1).
            Renderer[] raw = root.GetComponentsInChildren<Renderer>(true); // Все рендереры объекта.
            List<Renderer> meshRenderers = new List<Renderer>(); // Только геометрия: частицы/линии LODGroup не переключает.
            for (int i = 0; i < raw.Length; i++) { Renderer rr = raw[i]; if (rr != null && !(rr is ParticleSystemRenderer) && !(rr is TrailRenderer) && !(rr is LineRenderer)) meshRenderers.Add(rr); } // Фильтр.
            Renderer[] all = meshRenderers.ToArray(); // Рендереры для LODGroup.
            if (all.Length < 2) return; // Для одного рендерера LODGroup не требуется.
            if (simplified == null || simplified.Length == 0) // Упрощённый набор не задан — выбираем основные части автоматически.
            {
                string[] mainNames = { "Trunk", "Deck", "Pillar", "DerrickLeg", "TrussLeg", "ContainerBody", "Container", "Stem", "StoneCore", "RockBase", "Core", "Mound", "Lintel", "Base", "ConeLow" }; // Имена основных частей.
                List<Renderer> chosen = new List<Renderer>(); // Выбранные рендереры.
                int target = Mathf.Max(1, Mathf.Min(all.Length - 1, all.Length / 3)); // Сколько оставить в упрощённом LOD.
                for (int n = 0; n < mainNames.Length && chosen.Count < target; n++) // По приоритету имён.
                    for (int i = 0; i < all.Length && chosen.Count < target; i++) // По рендерерам.
                        if (all[i] != null && !chosen.Contains(all[i]) && all[i].name.StartsWith(mainNames[n])) chosen.Add(all[i]); // Добавляем.
                for (int i = 0; i < all.Length && chosen.Count < target; i++) if (all[i] != null && !chosen.Contains(all[i])) chosen.Add(all[i]); // Добираем остальные.
                simplified = chosen.ToArray(); // Итог.
            }
            if (simplified == null || simplified.Length == 0) return; // Нечего упрощать.
            List<Renderer> filtered = new List<Renderer>(); // Убираем из упрощённого набора частицы/линии и дубликаты.
            for (int i = 0; i < simplified.Length; i++) { Renderer rr = simplified[i]; if (rr == null || rr is ParticleSystemRenderer || rr is TrailRenderer || rr is LineRenderer) continue; if (!filtered.Contains(rr)) filtered.Add(rr); } // Только геометрия.
            if (filtered.Count == 0) filtered.Add(all[0]); // Хотя бы один основной рендерер.
            simplified = filtered.ToArray(); // Итог.
            LODGroup lg = root.gameObject.AddComponent<LODGroup>(); // Компонент LODGroup.
            LOD[] lods = new LOD[2]; // Два уровня: полный и упрощённый.
            lods[0] = new LOD(LodFullTransition, all); // v1.55: полный силуэт с плодами/деталями до 4% высоты экрана (не переключается в упор перед игроком).
            lods[1] = new LOD(LodCullForHeight(height), simplified); // v1.55: упрощённый силуэт до 1% (растения/камни/пропсы) или 0.15% (крупные ориентиры), затем отсечение.
            lg.SetLODs(lods); // Применяем.
            lg.RecalculateBounds(); // Пересчитываем границы.
            lg.size = Mathf.Max(lg.size, height); // Габарит для расчёта экранной доли.
            lg.fadeMode = LODFadeMode.None; // Без плавного растворения (дешевле).
        }

        // Простой примитивный коллайдер-коробка на статичном объекте (вместо тяжёлого MeshCollider; одинаков на всех пресетах качества).
        void AddSolidBox(Transform frame, Vector3 center, Vector3 size)
        {
            frame.gameObject.layer = Layers.Prop; // v1.09: твёрдые препятствия — на слое Prop, иначе игрок (MoveMask) и броневик игнорируют коллайдер.
            BoxCollider bc = frame.gameObject.AddComponent<BoxCollider>(); bc.center = center; bc.size = size; // Коробка по габаритам объекта.
        }

        // Простой примитивный коллайдер-сфера на статичном объекте (камни, кристальные поля).
        void AddSolidSphere(Transform frame, Vector3 center, float radius)
        {
            frame.gameObject.layer = Layers.Prop; // v1.09: слой Prop — игрок и броневик сталкиваются с препятствием.
            SphereCollider sc = frame.gameObject.AddComponent<SphereCollider>(); sc.center = center; sc.radius = radius; // Сфера.
        }

        // Простой примитивный коллайдер-капсула на статичном объекте (скалы-шпили).
        void AddSolidCapsule(Transform frame, Vector3 center, float radius, float height)
        {
            frame.gameObject.layer = Layers.Prop; // v1.09: слой Prop — капсула ствола/валуна реально блокирует игрока и броневик.
            CapsuleCollider cc = frame.gameObject.AddComponent<CapsuleCollider>(); cc.center = center; cc.radius = radius; cc.height = Mathf.Max(height, radius * 2f); cc.direction = 1; // Вертикальная капсула (высота не меньше диаметра).
        }

        // Помечает объект как декоративный для менеджера качества (LOD/дистанция/окклюзия). Коллайдеры объекта не трогаются.
        void AddDecorTag(GameObject go, int kind, float distanceScale, float densityRank, string[] detailNames = null)
        {
            if (go == null) return; // Нет объекта.
            DecorTag tag = go.AddComponent<DecorTag>(); // Маркер декора.
            tag.Kind = kind; tag.DistanceScale = distanceScale; tag.DensityRank = densityRank; tag.DetailChildNames = detailNames; // Параметры.
        }

        // Добавляет декоративный точечный источник света (управляется пресетом качества: Low — выкл, Medium — ключевые, High/Ultra — все).
        void AddDecorLight(Transform parent, string name, Vector3 localPos, Color color, float intensity, float range)
        {
            GameObject go = new GameObject(name); // Объект света.
            go.transform.SetParent(parent, false); // Дочерний фрейму.
            go.transform.localPosition = localPos; // Позиция.
            go.layer = 0; // Слой по умолчанию (не влияет на физику).
            Light l = go.AddComponent<Light>(); // Компонент Light.
            l.type = LightType.Point; l.color = color; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None; // Мягкая подсветка без теней.
        }

        // Инопланетная флора вдоль обочин: светящиеся стебли, листья и «фонарики» (чистый визуал, без коллайдеров).
        // Полный набор генерируется детерминированно; пресет качества управляет только плотностью (DensityRank) и дальностью отрисовки.
        void BuildAlienFlora()
        {
            Material stalk = RuntimeKit.Lit("FloraStalk", new Color(0.20f, 0.58f, 0.62f), 0.1f, 0.34f); // Стебли.
            Material leaf = RuntimeKit.Lit("FloraLeaf", new Color(0.20f, 0.52f, 0.46f), 0.05f, 0.30f, new Color(0.05f, 0.22f, 0.20f)); // Листья (лёгкое свечение).
            Material glowA = RuntimeKit.Lit("FloraGlowViolet", new Color(0.65f, 0.42f, 1f), 0f, 0.4f, new Color(0.55f, 0.25f, 1.2f)); // Фиолетовый фонарик.
            Material glowB = RuntimeKit.Lit("FloraGlowPink", new Color(1f, 0.46f, 0.80f), 0f, 0.4f, new Color(1.1f, 0.3f, 0.8f)); // Розовый фонарик.
            Material glowC = RuntimeKit.Lit("FloraGlowCyan", new Color(0.35f, 0.90f, 1f), 0f, 0.4f, new Color(0.25f, 1.0f, 1.3f)); // Бирюзовый фонарик.
            Material[] glows = { glowA, glowB, glowC }; // Палитра фонариков.
            uint st = (uint)(CurrentSeed * 9173 + 41); if (st == 0) st = 1; // Детерминированный генератор.
            float L = Planet.RouteActualLength; // Длина маршрута.
            int fi = 0; // Номер куста.
            for (float s0 = 26f; s0 < L - 18f; s0 += 26f) // Каждые ~26 м.
            {
                fi++; // Следующий куст.
                if (NearCheckpointArc(s0, 5f)) continue; // Не загораживаем стоянки.
                float side = (fi % 2 == 0) ? 1f : -1f; // Чередуем обочины.
                float lat = side * Mathf.Lerp(5.8f, 13.5f, LunarMath.Next01(ref st)); // Обочина/камни, вне полотна (|lat| >= 5,8 м).
                float s = Mathf.Clamp(s0 + (LunarMath.Next01(ref st) - 0.5f) * 7f, 12f, L - 12f); // Разброс вдоль дороги.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                Transform frame = MakeSurfaceFrame($"Flora_{fi}", ground, RoadForwardAt(s), _worldRoot); // Фрейм куста.
                Material gm = glows[(fi + CurrentSeed) & 1]; // Цвет фонарика (2 варианта).
                float h = Mathf.Lerp(0.35f, 0.65f, LunarMath.Next01(ref st)); // Высота стебля.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "StalkA", frame, new Vector3(0f, h * 0.5f, 0f), new Vector3(0.07f, h * 0.5f, 0.07f), stalk, Layers.Prop, false, 0.3f, new Vector3(LunarMath.Next01(ref st) * 16f - 8f, 0f, LunarMath.Next01(ref st) * 16f - 8f)); // Стебель A.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "StalkB", frame, new Vector3(0.16f, h * 0.38f, 0.08f), new Vector3(0.055f, h * 0.38f, 0.055f), stalk, Layers.Prop, false, 0.3f, new Vector3(LunarMath.Next01(ref st) * 20f - 10f, 0f, 18f)); // Стебель B.
                float yaw = LunarMath.Next01(ref st) * 360f; // Поворот листьев.
                RuntimeKit.Primitive(PrimitiveType.Cube, "LeafA", frame, new Vector3(-0.10f, h * 0.62f, 0.02f), new Vector3(0.24f, 0.035f, 0.09f), leaf, Layers.Prop, false, 0.3f, new Vector3(12f, yaw, -28f)); // Лист A.
                RuntimeKit.Primitive(PrimitiveType.Cube, "LeafB", frame, new Vector3(0.12f, h * 0.78f, -0.04f), new Vector3(0.20f, 0.03f, 0.08f), leaf, Layers.Prop, false, 0.3f, new Vector3(-10f, yaw + 130f, 26f)); // Лист B.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "BulbA", frame, new Vector3(0f, h + 0.06f, 0f), new Vector3(0.14f, 0.18f, 0.14f), gm, Layers.Prop, false); // Светящийся фонарик A.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "BulbB", frame, new Vector3(0.16f, h * 0.78f + 0.02f, 0.08f), new Vector3(0.10f, 0.13f, 0.10f), gm, Layers.Prop, false); // Фонарик B.
                float rank = ((fi * 37) % 100) / 100f; // Детерминированный ранг плотности 0..1 (равномерно).
                AddDecorTag(frame.gameObject, 0, 1f, rank); // Мелкий декор: плотность ограничивается пресетом (Low 0.30, Medium 0.60, High/Ultra 1.0).
            }
        }

        // --- Подсказки и взаимодействия пешком ---
        // Ближайший почтомат в радиусе maxDist (по всем почтоматам вдоль маршрута).
        WorldMailbox NearestMailbox(Vector3 pos, float maxDist)
        {
            WorldMailbox best = null; float bestD = maxDist; // Лучший кандидат.
            for (int i = 0; i < _mailboxes.Count; i++) // По почтоматам.
            {
                float d = Vector3.Distance(pos, _mailboxes[i].Pos); // Расстояние.
                if (d < bestD) { bestD = d; best = _mailboxes[i]; } // Ближе — запоминаем.
            }
            return best; // Результат.
        }

        // v1.24: пересчитывает научную квоту по инвентарю игрока: кристаллы (crystal + crystal_dust) и пробы грунта/ресурсы (остальные ресурсы).
        public void RefreshQuotaCounts()
        {
            int c = 0, sm = 0; Inventory inv = Inventory != null ? Inventory : (Player != null ? Player.Inventory : null); // Инвентарь локального игрока.
            if (inv != null)
            {
                for (int i = 0; i < inv.Slots.Length; i++) AddQuotaFromStack(inv.Slots[i], ref c, ref sm); // Рюкзак.
                for (int i = 0; i < inv.Quick.Length; i++) AddQuotaFromStack(inv.Quick[i], ref c, ref sm); // Быстрые слоты.
            }
            QuotaCrystalCount = c; QuotaSampleCount = sm; // Сохраняем.
        }

        // v1.36: кэш классификации id для квоты (0 — кристалл, 1 — прочий ресурс, 2 — не ресурс) — без Trim/ToLower/аллокаций каждый кадр.
        static readonly Dictionary<string, byte> QuotaKindCache = new Dictionary<string, byte>(32, System.StringComparer.Ordinal);
        // Учитывает один стак ресурса в квоту (кристаллы — crystal/crystal_dust, пробы грунта/ресурсы — все прочие ресурсы).
        static void AddQuotaFromStack(ItemStack st, ref int crystals, ref int samples)
        {
            if (st == null || st.Count <= 0 || string.IsNullOrEmpty(st.Id)) return; // Пусто.
            if (!QuotaKindCache.TryGetValue(st.Id, out byte kind)) // Классифицируем id один раз.
            {
                string id = ItemCatalog.NormalizeId(st.Id); // Канонический id (только при первом появлении id).
                if (id == "crystal" || id == "crystal_dust") kind = 0; // Кристаллы.
                else { ItemDef def = ItemCatalog.Get(id, st.DisplayName); kind = (st.IsResource || def.IsResource) ? (byte)1 : (byte)2; } // Прочие ресурсы/не ресурс.
                QuotaKindCache[st.Id] = kind; // Запоминаем.
            }
            if (kind == 0) crystals += st.Count; else if (kind == 1) samples += st.Count; // Суммируем без аллокаций.
        }

        // Короткая строка о том, чего не хватает для научной квоты (для терминала маяка-резонатора и подсказок).
        public string QuotaRemainingText()
        {
            RefreshQuotaCounts(); // Актуальные значения.
            if (QuotaMet) return "квота выполнена"; // Всё собрано.
            if (QuotaCrystalsRemaining > 0 && QuotaSamplesRemaining > 0) return $"осталось добыть: кристаллов {QuotaCrystalsRemaining}, проб грунта/ресурсов {QuotaSamplesRemaining}";
            if (QuotaCrystalsRemaining > 0) return $"осталось добыть: кристаллов {QuotaCrystalsRemaining}"; // Не хватает только кристаллов.
            return $"осталось добыть: проб грунта/ресурсов {QuotaSamplesRemaining}"; // Не хватает только проб.
        }

        // Прогресс сдачи научной квоты на терминале финального маяка: «кристаллы X/10, пробы Y/5».
        public string QuotaProgressText()
        {
            RefreshQuotaCounts(); // Актуальные значения.
            return $"кристаллы {Mathf.Min(QuotaCrystalCount, QuotaCrystals)}/{QuotaCrystals}, пробы грунта/ресурсов {Mathf.Min(QuotaSampleCount, QuotaSamples)}/{QuotaSamples}";
        }

        // Возвращает подсказку для ближайшего объекта мира (почтомат, терминал, предмет).
        // v0.77: при aimPickup=true (штатный PlayerRig) предмет/осколок выбирается ТОЛЬКО лучом прицела по его коллайдеру, а не по радиусу 2.9 м.
        public string FootPrompt(Vector3 pos, PlayerRig player = null, bool aimPickup = false)
        {
            if (Planet == null || _launching) return ""; // Мир не готов.
            WorldMailbox mb = NearestMailbox(pos, 4.2f); // Ближайший почтомат.
            if (mb != null) return $"E — открыть почтомат · письмо {mb.Index + 1}"; // Подсказка почтомата.
            if (Vector3.Distance(pos, _terminalPos) < 3.4f) // v1.24: терминал маяка-резонатора показывает прогресс сдачи научной квоты.
            {
                RefreshQuotaCounts(); // Актуальный прогресс.
                if (_finaleTriggered) return "Терминал маяка-резонатора · резонатор запущен, идёт эвакуация";
                if (!QuotaMet) return $"Терминал маяка-резонатора · квота не выполнена · {QuotaRemainingText()}";
                return $"E — сдать образцы ({QuotaProgressText()}) и запустить резонатор маяка";
            }
            ItemStack held = Player != null && Player.Inventory != null ? Player.Inventory.SelectedQuickItem() : null; // v0.23: активный предмет в руках.
            if (held != null && held.Id == MiningTools.MiniDrill) // Держим мини-буровую установку.
            {
                CrystalVein drillVein = NearestActiveVein(pos, 5.5f); // Жила рядом.
                if (drillVein != null) return $"E — установить мини-буровую установку у жилы (прочность {Mathf.RoundToInt(drillVein.Durability01 * 100f)}%)"; // Подсказка установки.
            }
            WorldPickup p = aimPickup && player != null ? FindAimedPickup(player.PlayerCamera, 3.8f) : NearestPickup(pos, 2.9f); // v0.77: прицельный Raycast или совместимый радиальный поиск.
            if (p != null) return $"E — подобрать: {p.Name}" + (p.Count > 1 ? $" ×{p.Count}" : ""); // Подсказка предмета.
            CrystalVein nearVein = NearestActiveVein(pos, 5.0f); // v0.23: кристаллическая жила рядом.
            if (nearVein != null) return $"Кристаллическая жила · прочность {Mathf.RoundToInt(nearVein.Durability01 * 100f)}% · ЛКМ — добывать резаком/киркой"; // Подсказка жилы.
            return ""; // Ничего рядом.
        }

        // v0.23: ближайшая невыработанная кристаллическая жила в радиусе maxDist.
        public CrystalVein NearestActiveVein(Vector3 pos, float maxDist)
        {
            CrystalVein best = null; float bestD = maxDist; // Лучший кандидат.
            for (int i = 0; i < _veins.Count; i++) // По жилам мира.
            {
                CrystalVein v = _veins[i]; if (v == null || v.Depleted) continue; // Пропускаем пустые.
                float d = Vector3.Distance(pos, v.transform.position); // Расстояние.
                if (d < bestD) { bestD = d; best = v; } // Ближе — запоминаем.
            }
            return best; // Результат.
        }

        // v1.43: снимок приземлившихся осколков жил (сервер → клиенты; ключ/позиция/количество/подобран).
        public DroppedPickupNet[] CaptureShardsNetwork()
        {
            List<DroppedPickupNet> list = new List<DroppedPickupNet>(); // Результат.
            for (int i = 0; i < _pickups.Count; i++)
            {
                WorldPickup p = _pickups[i]; if (p == null || !p.Shard || string.IsNullOrEmpty(p.NetKey)) continue; // Только осколки с ключом.
                list.Add(new DroppedPickupNet { key = p.NetKey, id = p.Id, name = p.Name, count = Mathf.Max(1, p.Count), pos = p.Pos, forward = Vector3.forward, taken = p.Taken }); // Данные.
            }
            return list.ToArray(); // Готово.
        }

        // v1.43: клиент применяет снимок приземлившихся осколков (создаёт недостающие по ключу, скрывает уже подобранные).
        public void ApplyShardsNetwork(DroppedPickupNet[] list)
        {
            if (list == null) return; // Нет данных.
            for (int i = 0; i < list.Length; i++)
            {
                DroppedPickupNet d = list[i]; if (d == null || string.IsNullOrEmpty(d.key)) continue; // Защита.
                if (_dynamicByKey.TryGetValue(d.key, out WorldPickup existing) && existing != null) { if (d.taken) MarkDynamicPickupTakenNetwork(d.key); continue; } // Уже есть.
                SpawnRemoteShardLanded(d.key, d.pos - Vector3.up * 0.22f, d.count); // Создаём/фиксируем приземлившийся осколок (p.Pos хранится с подъёмом 0.22).
                if (d.taken) MarkDynamicPickupTakenNetwork(d.key); // Уже подобран.
            }
        }

        // v1.43: находит динамический предмет (осколок/выброшенный) по стабильному сетевому ключу.
        public WorldPickup FindDynamicPickup(string key)
        {
            if (string.IsNullOrEmpty(key)) return null; // Нет ключа.
            if (_dynamicByKey.TryGetValue(key, out WorldPickup p) && p != null) return p; // Нашли.
            if (_droppedByKey.TryGetValue(key, out p) && p != null) return p; // Совместимость.
            return null; // Нет.
        }

        // v1.43: статический предмет карты по индексу (только неподвижные предметы, не выброшенные и не осколки).
        public WorldPickup GetStaticPickup(int index)
        {
            if (index < 0 || index >= _pickups.Count) return null; // Неверный индекс.
            WorldPickup p = _pickups[index]; if (p == null || p.Dropped || p.Shard || !string.IsNullOrEmpty(p.NetKey)) return null; // Не статический.
            return p; // Готово.
        }

        // v1.43: сервер (или клиент по RPC) помечает подобранным статический предмет/осколок/выброшенный по индексу или ключу.
        public void MarkPickupTakenNetwork(int index, string key = null)
        {
            WorldPickup p = !string.IsNullOrEmpty(key) ? FindDynamicPickup(key) : null; // Сначала по стабильному ключу.
            if (p == null && index >= 0 && index < _pickups.Count) p = _pickups[index]; // Затем по индексу (статический предмет).
            if (p == null || p.Taken) return; // Уже подобран/не найден.
            p.Taken = true; // Помечаем.
            HidePickupVisual(p); // v1.48: скрываем визуал и физический контейнер выброшенного предмета.
        }

        // v1.43: пометить динамический предмет подобранным по ключу (снимок/мгновенный RPC).
        public void MarkDynamicPickupTakenNetwork(string key)
        {
            WorldPickup p = FindDynamicPickup(key); if (p == null || p.Taken) return; // Не найден/уже подобран.
            p.Taken = true; // Флаг.
            HidePickupVisual(p); // v1.48: скрываем визуал и физический контейнер выброшенного предмета.
        }

        // v1.43: применить выдачу подобранного предмета локальному игроку (после серверного разрешения).
        public void ApplyLocalPickupGrant(int index, string key, string id, string name, int count, int maxStack, bool resource, int preferredHotbarSlot = -1)
        {
            if (Inventory == null || count <= 0) return; // Защита.
            int left = Inventory.AddWithHotbarPreference(id, name, count, maxStack, resource, preferredHotbarSlot); // v1.50: сначала слот хотбара, затем рюкзак.
            int added = count - Mathf.Max(0, left); // Сколько реально поместилось.
            if (added <= 0) { if (UI != null) UI.Toast("Рюкзак полон — освободите место"); return; } // Не поместилось.
            RecordCollectedFromPickup(id, resource, added); // Учитываем в квоте/статистике.
            if (UI != null) UI.Toast(left > 0 ? $"Взято частично: {name} ×{added}, осталось {left}" : $"Получено: {name} ×{added}"); // Сообщение.
            if (ContextHints != null) ContextHints.NotifyPickedUp(id); // Подсказка.
            if (Tutorial != null && id == "crystal") Tutorial.NotifyCrystalPicked(); // Обучение.
            if (left > 0 && Player != null) // Не поместившийся остаток выбрасываем рядом (сервер создаст предмет для всех).
            {
                Vector3 fwd = Player.transform.forward; Vector3 pos = Player.transform.position + fwd * 1.2f + Vector3.up * 0.05f;
                DropPickupItem(id, name, left, pos, fwd); // Через серверный запрос сброса.
            }
            if (UI != null) UI.RefreshHotbar(); // Обновить HUD.
            if (Player != null && Player.HandItems != null) Player.HandItems.RefreshNow(true); // v1.50: если восстановлен активный слот — предмет сразу в руке.
        }

        // v1.43: серверный старт осколка → RPC всем клиентам (одинаковая стартовая позиция/импульс).
        public void NotifyShardSpawned(string key, Vector3 pos, Quaternion rot, Vector3 scale, Vector3 linVel, Vector3 angVel, int count)
        {
            if (CoopNetwork.Session != null && CoopNetwork.IsHost) CoopNetwork.Session.BroadcastShardSpawned(key, pos, rot, scale, linVel, angVel, count); // Рассылка.
        }

        public void RegisterShardObject(string key, CrystalShardPickup shard)
        {
            if (!string.IsNullOrEmpty(key) && shard != null) _shardsByKey[key] = shard; // v1.43: реестр осколков по ключу.
        }

        // v1.43: серверный момент приземления осколка → RPC всем клиентам (финальная позиция/фиксация).
        public void NotifyShardLanded(string key, Vector3 pos, int count)
        {
            if (CoopNetwork.Session != null && CoopNetwork.IsHost) CoopNetwork.Session.BroadcastShardLanded(key, pos, count); // Рассылка.
        }

        // v1.43: клиент создаёт летящий осколок по серверному RPC (те же стартовые позиция/поворот/масштаб/скорости).
        public CrystalShardPickup SpawnRemoteShardFlying(string key, Vector3 pos, Quaternion rot, Vector3 scale, Vector3 linVel, Vector3 angVel, int count)
        {
            if (string.IsNullOrEmpty(key)) return null; // Нет ключа.
            if (_shardsByKey.TryGetValue(key, out CrystalShardPickup existing) && existing != null) return existing; // Уже создан.
            CrystalShardPickup shard = CreateShardPickupObject("CrystalShard_" + key, pos, rot, scale, key, Mathf.Max(1, count), true, false, linVel, angVel); // Создаём летящий осколок.
            return shard; // Готово.
        }

        // v1.43: клиент фиксирует осколок в серверной точке приземления; если осколок не летел (поздний вход/пропуск RPC) — создаёт приземлившийся.
        public CrystalShardPickup CompleteRemoteShardLanding(string key, Vector3 pos, int count)
        {
            if (string.IsNullOrEmpty(key)) return null; // Нет ключа.
            if (_shardsByKey.TryGetValue(key, out CrystalShardPickup shard) && shard != null) { shard.LandAt(pos); return shard; } // Уже есть объект — фиксируем.
            return SpawnRemoteShardLanded(key, pos, count); // Создаём приземлившийся осколок.
        }

        // v1.43: создаёт приземлившийся (неподвижный) осколок с подбираемым WorldPickup по стабильному ключу.
        public CrystalShardPickup SpawnRemoteShardLanded(string key, Vector3 pos, int count)
        {
            if (string.IsNullOrEmpty(key)) return null; // Нет ключа.
            if (_dynamicByKey.TryGetValue(key, out WorldPickup existingPickup) && existingPickup != null) // Уже зарегистрирован.
            {
                return existingPickup.Go != null ? existingPickup.Go.GetComponent<CrystalShardPickup>() : null; // Существующий компонент.
            }
            if (_shardsByKey.TryGetValue(key, out CrystalShardPickup flying) && flying != null) // v1.43: осколок уже создан (летит/приземлился) — фиксируем его, не дублируем.
            {
                flying.LandAt(pos); // Фиксация/регистрация.
                return flying; // Готово.
            }
            CrystalShardPickup shard = CreateShardPickupObject("CrystalShard_" + key, pos, Quaternion.identity, Vector3.one, key, Mathf.Max(1, count), true, true, Vector3.zero, Vector3.zero); // Создаём.
            if (shard != null) { shard.LandAt(pos); shard.gameObject.SetActive(!( _dynamicByKey.TryGetValue(key, out WorldPickup rec) && rec != null && rec.Taken)); } // Сразу фиксируем на грунте/регистрируем.
            return shard; // Готово.
        }

        // v1.43: конструктор визуала/физики осколка (используется серверным SpawnDroppedShard и клиентскими RPC-спавнами).
        CrystalShardPickup CreateShardPickupObject(string name, Vector3 worldPos, Quaternion rotation, Vector3 scale, string key, int count, bool remote, bool kinematic, Vector3 linVel, Vector3 angVel)
        {
            Transform root = _worldRoot != null ? _worldRoot : null; // Куда класть осколок.
            GameObject go = new GameObject(name); // Корень осколка.
            if (root != null) go.transform.SetParent(root, false); // В мир.
            go.transform.position = worldPos; go.transform.rotation = rotation; go.transform.localScale = scale; // Позиция/поворот/масштаб.
            go.layer = Layers.Interactable; // v1.48: слой взаимодействия/подбора (E).
            Transform visRoot = null; // Корень визуала.
            GameObject prefab = LoadResourcePrefab("CrystalShard"); // Префаб осколка.
            if (prefab != null)
            {
                GameObject vis = UnityEngine.Object.Instantiate(prefab, go.transform, false); // Модель.
                vis.name = "CrystalShardModel"; vis.transform.localPosition = Vector3.zero; vis.transform.localRotation = Quaternion.identity; vis.transform.localScale = Vector3.one;
                RuntimeKit.SetLayer(vis, Layers.Prop); // Слой.
                CrystalVein.DisableRockPartsStatic(vis.transform); // Без каменного основания.
                visRoot = vis.transform; // Запоминаем.
            }
            else // Запасной куб.
            {
                GameObject fallback = GameObject.CreatePrimitive(PrimitiveType.Cube); fallback.name = "CrystalShardFallback"; fallback.transform.SetParent(go.transform, false);
                fallback.transform.localScale = new Vector3(0.28f, 0.65f, 0.28f); fallback.transform.localRotation = Quaternion.Euler(18f, 35f, 12f);
                Collider fc = fallback.GetComponent<Collider>(); if (fc != null) UnityEngine.Object.Destroy(fc);
                fallback.GetComponent<Renderer>().sharedMaterial = RuntimeKit.Lit("PickCrystal", new Color(0.58f, 0.38f, 0.95f), 0.1f, 0.5f, new Color(0.80f, 0.38f, 1.7f));
                RuntimeKit.SetLayer(fallback, Layers.Prop);
            }
            CrystalVein.DisableRockPartsStatic(go.transform); // Страховка.
            if (visRoot != null && TryVisualLocalBounds(go.transform, out Bounds vb0)) visRoot.localPosition = new Vector3(-vb0.center.x, -vb0.min.y, -vb0.center.z); // Низ на y=0.
            CrystalVein.EnsureNeonShardMaterialsStatic(go.transform); // Неоновое свечение.
            BoxCollider bc = go.GetComponent<BoxCollider>(); if (bc == null) bc = go.AddComponent<BoxCollider>(); // Коллайдер.
            bc.isTrigger = false; bc.enabled = true; FitBoxColliderToVisual(bc, go.transform); // v1.48: активный НЕ-триггер коллайдер по габаритам визуала.
            Collider[] allCols = go.GetComponentsInChildren<Collider>(true); for (int ci = 0; ci < allCols.Length; ci++) if (allCols[ci] != null) { allCols[ci].enabled = true; allCols[ci].isTrigger = false; } // Все коллайдеры включены.
            Rigidbody rb = go.GetComponent<Rigidbody>(); if (rb == null) rb = go.AddComponent<Rigidbody>(); // Физика.
            rb.mass = 1.4f; rb.useGravity = true; rb.linearDamping = 0.08f; rb.angularDamping = 0.35f; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; rb.interpolation = RigidbodyInterpolation.Interpolate;
            if (kinematic) { rb.isKinematic = true; rb.detectCollisions = true; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.WakeUp(); } // v1.48: приземлившийся осколок кинематичен, но доступен для Raycast/E.
            else { rb.isKinematic = false; rb.detectCollisions = true; rb.linearVelocity = linVel; rb.angularVelocity = angVel; rb.WakeUp(); } // v1.48: летящий осколок — физика и гравитация включены принудительно.
            CrystalShardPickup shard = go.GetComponent<CrystalShardPickup>(); if (shard == null) shard = go.AddComponent<CrystalShardPickup>(); // Компонент.
            shard.Init(this, Mathf.Max(1, count), key, remote); // Инициализация (с ключом и флагом удалённого).
            if (Application.isPlaying && go.GetComponent<Unity.Netcode.NetworkObject>() == null) go.AddComponent<Unity.Netcode.NetworkObject>(); // v1.48: NetworkObject-маркер осколка.
            PickupItem pickup = go.GetComponent<PickupItem>(); if (pickup == null) pickup = go.AddComponent<PickupItem>(); pickup.World = this; pickup.NetKey = key; // v1.48: компонент подбора по E.
            _shardsByKey[key] = shard; // Реестр ключей.
            return shard; // Готово.
        }

        // v1.43: локальная регистрация приземлившегося осколка с ключом (сервер/соло/клиент).
        public WorldPickup RegisterMiningShard(GameObject go, int count, Vector3 pos, string netKey = null)
        {
            string key = !string.IsNullOrEmpty(netKey) ? netKey : "shard_local_" + (_nextDropKey++); // Стабильный ключ.
            if (_dynamicByKey.TryGetValue(key, out WorldPickup old) && old != null) return old; // Уже зарегистрирован.
            ItemDef cdef = ItemCatalog.Get("crystal", "Кристалл"); // v0.83: единый itemId/лимит стака ресурса (50).
            WorldPickup rec = new WorldPickup // Запись предмета.
            {
                Go = go, Id = cdef.Id, Name = cdef.DisplayName, Count = Mathf.Max(1, count), MaxStack = cdef.MaxStack, Resource = cdef.IsResource, // Данные кристалла.
                Pos = pos + Vector3.up * 0.22f, Marker = null, MarkerUntil = 0f, Taken = false, SideLoot = false, PoiIndex = -1, // Позиция/маркер.
                HitCollider = go != null ? (go.GetComponent<Collider>() != null ? go.GetComponent<Collider>() : go.GetComponentInChildren<Collider>()) : null, // v1.48: активный коллайдер осколка для прицельного E.
                NetKey = key, Shard = true // v1.43: стабильный сетевой ключ и признак осколка.
            };
            rec.Index = _pickups.Count; // Сетевой индекс (совпадает с позицией в списке).
            _pickups.Add(rec); // В общий список подбираемых предметов.
            _dynamicByKey[key] = rec; // В реестр динамических по ключу.
            if (go != null) // v1.48: гарантируем коллайдер/слой/компонент подбора/NetworkObject на каждом осколке.
            {
                go.layer = Layers.Interactable; // Слой взаимодействия.
                Collider[] cols = go.GetComponentsInChildren<Collider>(true); for (int i = 0; i < cols.Length; i++) if (cols[i] != null) { cols[i].enabled = true; cols[i].isTrigger = false; } // Активный НЕ-триггер коллайдер.
                if (Application.isPlaying && go.GetComponent<Unity.Netcode.NetworkObject>() == null) go.AddComponent<Unity.Netcode.NetworkObject>(); // Сетевой объект.
                PickupItem pickup = go.GetComponent<PickupItem>(); if (pickup == null) pickup = go.AddComponent<PickupItem>(); pickup.World = this; pickup.Record = rec; pickup.NetKey = key; // Компонент подбора по E.
            }
            return rec; // Готово.
        }

        // v0.23: регистрирует упавший осколок жилы как подбираемый по E предмет «Кристалл» (совместимость без ключа).
        public WorldPickup RegisterMiningShard(GameObject go, int count, Vector3 pos)
        {
            return RegisterMiningShard(go, count, pos, null); // Старый вызов.
        }

        // v0.77: локальные габариты реальной 3D-модели (активные включённые рендереры/меши) в координатах root.
        // Нужны для точных коллайдеров подбора: никаких раздутых единичных BoxCollider/родительских bounds.
        public static bool TryVisualLocalBounds(Transform root, out Bounds localBounds)
        {
            localBounds = new Bounds(); if (root == null) return false; // Нет корня.
            bool has = false; Vector3 min = Vector3.zero, max = Vector3.zero; // Аккумулятор в локальных координатах root.
            Matrix4x4 toRoot = root.worldToLocalMatrix; // Мировые → локальные оси root.
            Renderer[] rs = root.GetComponentsInChildren<Renderer>(true); // Все рендереры поддерева.
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i]; if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue; // Только видимые активные.
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue; // Эффекты не считаем.
                MeshFilter mf = r.GetComponent<MeshFilter>(); // Меш детали модели.
                if (mf != null && mf.sharedMesh != null)
                {
                    Bounds mb = mf.sharedMesh.bounds; Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix; // Меш → локальные оси root.
                    for (int c = 0; c < 8; c++)
                    {
                        Vector3 corner = mb.center + new Vector3((c & 1) == 0 ? -mb.extents.x : mb.extents.x, (c & 2) == 0 ? -mb.extents.y : mb.extents.y, (c & 4) == 0 ? -mb.extents.z : mb.extents.z); // Угол bounds меша.
                        Vector3 lp = m.MultiplyPoint3x4(corner); // В локальные оси.
                        if (!has) { min = lp; max = lp; has = true; } else { min = Vector3.Min(min, lp); max = Vector3.Max(max, lp); } // Расширяем.
                    }
                }
                else // Не-мешевый рендерер — по мировым bounds.
                {
                    Bounds b = r.bounds; // Мировые габариты.
                    for (int c = 0; c < 8; c++)
                    {
                        Vector3 corner = b.center + new Vector3((c & 1) == 0 ? -b.extents.x : b.extents.x, (c & 2) == 0 ? -b.extents.y : b.extents.y, (c & 4) == 0 ? -b.extents.z : b.extents.z); // Угол.
                        Vector3 lp = root.InverseTransformPoint(corner); // В локальные оси.
                        if (!has) { min = lp; max = lp; has = true; } else { min = Vector3.Min(min, lp); max = Vector3.Max(max, lp); } // Расширяем.
                    }
                }
            }
            if (!has) return false; // Нет видимой геометрии.
            Vector3 size = max - min; if (size.x < 0.01f && size.y < 0.01f && size.z < 0.01f) return false; // Пустой габарит.
            localBounds = new Bounds((min + max) * 0.5f, size); return true; // Готово.
        }

        // v0.77: подгоняет BoxCollider точно под активную 3D-модель (в локальных осях targetRoot).
        public static void FitBoxColliderToVisual(BoxCollider box, Transform targetRoot)
        {
            if (box == null || targetRoot == null) return; // Защита.
            if (TryVisualLocalBounds(targetRoot, out Bounds lb)) { box.center = lb.center; box.size = lb.size; } // Реальные габариты модели.
            else { box.center = Vector3.zero; box.size = new Vector3(0.2f, 0.2f, 0.2f); } // Безопасный минимальный запас.
        }

        // v0.77: гарантирует у подбираемого ресурса точный триггер-коллайдер по визуалу (слой Prop, не мешает движению).
        void EnsurePickupCollider(WorldPickup rec)
        {
            if (rec == null || rec.Go == null) return; // Нет визуала.
            Transform vis = rec.Go.transform; if (vis.gameObject.layer != Layers.Prop) vis.gameObject.layer = Layers.Prop; // Слой для Raycast-E.
            BoxCollider bc = vis.GetComponent<BoxCollider>(); if (bc == null) bc = vis.gameObject.AddComponent<BoxCollider>(); // Один триггер на визуале.
            bc.isTrigger = true; FitBoxColliderToVisual(bc, vis); rec.HitCollider = bc; // Точные габариты + ссылка для прицела.
        }

        // v0.77: предмет/осколок строго под прицелом камеры: луч попадает в его точный триггер (ближайшее препятствие на слое Prop).
        public WorldPickup FindAimedPickup(Camera cam, float maxDist = 3.8f)
        {
            if (cam == null || !cam.enabled) return null; // Нужна активная камера игрока.
            Ray ray = new Ray(cam.transform.position, cam.transform.forward); // Луч из глаз по центру экрана.
            RaycastHit[] hits = new RaycastHit[32]; // Буфер без аллокаций.
            int mask = (1 << Layers.Prop) | (1 << Layers.Interactable); // v1.48: обычные предметы (Prop) + осколки/выброшенные предметы (Interactable).
            int n = Physics.RaycastNonAlloc(ray, hits, Mathf.Max(0.5f, maxDist), mask, QueryTriggerInteraction.Collide); // Все попадания по слоям подбираемых объектов.
            WorldPickup best = null; float bestD = float.MaxValue; // Ближайший ИМЕННО подбираемый предмет/осколок под лучом.
            for (int i = 0; i < n; i++) // По попаданиям луча.
            {
                Collider hitCol = hits[i].collider; if (hitCol == null || hits[i].distance >= bestD) continue; // Не ближе текущего лучшего.
                WorldPickup found = null; // Найденная запись.
                for (int k = 0; k < _pickups.Count; k++) // Ищем запись с этим точным коллайдером подбора.
                {
                    WorldPickup p = _pickups[k]; if (p == null || p.Taken || p.HitCollider != hitCol) continue; // Только неподобранные и точный коллайдер визуала.
                    found = p; break; // Запоминаем.
                }
                if (found == null) // v1.48: компонент PickupItem на осколке/предмете (E-взаимодействие).
                {
                    PickupItem item = hitCol.GetComponentInParent<PickupItem>(); // Компонент подбора на объекте/родителе.
                    if (item != null && item.Record != null && !item.Record.Taken) found = item.Record; // Запись из компонента.
                }
                if (found != null) { best = found; bestD = hits[i].distance; } // Ближайший подбираемый объект.
            }
            return best; // null — прицел мимо всех предметов/осколков (в пустоту или в обычный декор).
        }

        // v0.23: устанавливает мини-буровую установку перед указанной жилой со стороны игрока.
        public CrystalDrill SpawnDrillAt(CrystalVein vein, Vector3 playerPos)
        {
            if (vein == null) return null; // Нет цели.
            Vector3 up = Vector3.up; // Плоская Луна.
            Vector3 away = LunarMath.Tangent(playerPos - vein.transform.position, up); // От жилы к игроку.
            if (away.sqrMagnitude < 0.01f) away = LunarMath.Tangent(vein.transform.forward, up); if (away.sqrMagnitude < 0.01f) away = Vector3.forward; // Защита.
            away.Normalize(); // Нормализуем.
            Vector3 drillPos = vein.transform.position + away * 1.9f; // В 1,9 м перед жилой.
            drillPos.y = Planet != null ? Planet.SurfaceHeight(drillPos.x, drillPos.z) + 0.02f : vein.transform.position.y; // На грунт.
            Vector3 look = LunarMath.Tangent(vein.transform.position - drillPos, up); if (look.sqrMagnitude < 0.001f) look = -away; look.Normalize(); // Смотрит на жилу.
            CrystalDrill drill = CrystalDrill.Create(_worldRoot, this, vein, drillPos, look, _drills.Count); // Создаём установку.
            _drills.Add(drill); // В список мира.
            if (IsCoopClient && drill != null) CoopNetwork.NotifyLocalDrillPlaced(drill); // Клиент сообщает хосту об установке буровой (сервер создаст копию и разошлёт снимок).
            return drill; // Готово.
        }

        // v0.23: находит жилу по сетевому индексу.
        public CrystalVein FindVeinByIndex(int index)
        {
            for (int i = 0; i < _veins.Count; i++) if (_veins[i] != null && _veins[i].VeinIndex == index) return _veins[i]; // Нашли.
            return null; // Нет.
        }

        // v0.23: находит мини-буровую установку по сетевому индексу.
        public CrystalDrill FindDrillByIndex(int index)
        {
            for (int i = 0; i < _drills.Count; i++) if (_drills[i] != null && _drills[i].DrillIndex == index) return _drills[i]; // Нашли.
            return null; // Нет.
        }

        // v0.23: снимок всех жил и буровых установок для синхронизации в кооперативе (Radmin VPN/хост → клиенты).
        public MiningNetworkState CaptureMiningNetworkState()
        {
            MiningNetworkState state = new MiningNetworkState // Снимок.
            {
                veins = new CrystalVeinNetworkState[_veins.Count], // Жилы.
                drills = new CrystalDrillNetworkState[_drills.Count] // Установки.
            };
            for (int i = 0; i < _veins.Count; i++) state.veins[i] = _veins[i] != null ? _veins[i].CaptureNetworkState() : default; // Прочность/осколки/тряска.
            for (int i = 0; i < _drills.Count; i++) state.drills[i] = _drills[i] != null ? _drills[i].CaptureNetworkState() : default; // Позиция/заряд/работа.
            return state; // Готово.
        }

        // v0.23: применяет сетевой снимок жил и буровых установок (удалённые клиенты/кооп): уменьшение жил, откол осколков, работа буров.
        public void ApplyMiningNetworkState(MiningNetworkState state)
        {
            if (state.veins != null) // Жилы.
            {
                for (int i = 0; i < state.veins.Length; i++) // По снимкам жил.
                {
                    CrystalVeinNetworkState vs = state.veins[i]; CrystalVein vein = FindVeinByIndex(vs.index); // Жила.
                    if (vein != null) vein.ApplyNetworkState(vs); // Применяем прочность/стадии/тряску.
                }
            }
            if (state.drills != null) // Буровые установки.
            {
                for (int i = 0; i < state.drills.Length; i++) // По снимкам установок.
                {
                    CrystalDrillNetworkState ds = state.drills[i]; CrystalDrill drill = FindDrillByIndex(ds.index); // Установка.
                    if (drill == null) // Ещё не создана локально — создаём удалённую копию.
                    {
                        CrystalVein target = FindVeinByIndex(ds.targetVeinIndex); // Целевая жила.
                        drill = CrystalDrill.CreateRemote(_worldRoot, this, target, ds); // Удалённая копия.
                        _drills.Add(drill); // В список.
                    }
                    else drill.ApplyNetworkState(ds); // Обновляем существующую.
                }
            }
        }

        // ——— v0.32: публичные помощники синхронизации мира в кооперативе (Radmin VPN / Unity Netcode) ———
        // Список индексов подобранных предметов (включая осколки кристаллов) для снимка мира.
        public int[] CaptureTakenPickupIndices()
        {
            List<int> list = new List<int>(); // Результат.
            for (int i = 0; i < _pickups.Count; i++) if (_pickups[i] != null && _pickups[i].Taken && !_pickups[i].Dropped && !_pickups[i].Shard && string.IsNullOrEmpty(_pickups[i].NetKey)) list.Add(i); // v1.43: только статические предметы карты (выброшенные и осколки — по стабильным ключам).
            return list.ToArray(); // Готово.
        }

        // Применяет список подобранных предметов от хоста.
        public void ApplyTakenPickupIndices(int[] indices)
        {
            if (indices == null) return; // Нет данных.
            for (int i = 0; i < indices.Length; i++) MarkPickupTakenNetwork(indices[i]); // По индексам.
        }

        // Состояние чекпоинтов (1 — активирован) для сетевого снимка.
        public int[] CaptureCheckpointFlags()
        {
            int[] flags = new int[_checkpointOn.Count]; // Массив.
            for (int i = 0; i < flags.Length; i++) flags[i] = _checkpointOn[i] ? 1 : 0; // Заполняем.
            return flags; // Готово.
        }

        // Применяет состояние чекпоинтов от хоста (без повторного автосохранения и тостов).
        public void ApplyCheckpointFlags(int[] flags)
        {
            if (flags == null) return; // Нет данных.
            for (int i = 0; i < flags.Length && i < _checkpointOn.Count; i++) if (flags[i] != 0 && !_checkpointOn[i]) ActivateCheckpoint(i, true); // Активируем только новые.
        }

        // Активация чекпоинта по запросу клиента на хосте (с обычным тостом и автосохранением хоста).
        public void ActivateCheckpointFromNetwork(int index, bool silent = false)
        {
            if (index < 0 || index >= _checkpointOn.Count || _checkpointOn[index]) return; // Неверный/уже активен.
            ActivateCheckpoint(index, silent); // Штатная активация хоста/клиента по сети.
        }

        // Ближайший незавершённый чекпоинт к позиции игрока/фургона (клиент просит хост активировать).
        public bool TryGetNearbyNextCheckpoint(Vector3 pos, float radius, out int nextIndex)
        {
            nextIndex = -1; // По умолчанию нет.
            for (int i = 0; i < _checkpointOn.Count; i++) if (!_checkpointOn[i]) { nextIndex = i; break; } // Следующий по порядку.
            if (nextIndex < 0) return false; // Все пройдены.
            return iDistance(pos, _checkpointPos[nextIndex]) < radius; // Рядом?
        }
        static float iDistance(Vector3 a, Vector3 b) => Vector3.Distance(a, b); // Короткая дистанция.

        // Состояние прочитанных почтоматов для сетевого снимка.
        public bool[] CaptureMailboxReadFlags()
        {
            bool[] flags = new bool[_mailboxes.Count]; // Массив.
            for (int i = 0; i < flags.Length; i++) flags[i] = _mailboxes[i] != null && _mailboxes[i].Read; // Заполняем.
            return flags; // Готово.
        }

        // Помечает почтомат прочитанным по сети (без открытия письма у клиента).
        public void MarkMailboxReadNetwork(int index)
        {
            if (index < 0 || index >= _mailboxes.Count) return; // Неверный индекс.
            if (_mailboxes[index] != null) _mailboxes[index].Read = true; // Помечаем.
        }

        // Применяет состояние прочитанных почтоматов от хоста.
        public void ApplyMailboxReadFlags(bool[] flags)
        {
            if (flags == null) return; // Нет данных.
            for (int i = 0; i < flags.Length && i < _mailboxes.Count; i++) if (flags[i]) MarkMailboxReadNetwork(i); // По индексам.
        }

        // Список индексов прочитанных почтоматов (для отправки запроса клиентом).
        public List<int> CaptureReadMailboxIndices()
        {
            List<int> list = new List<int>(); // Результат.
            for (int i = 0; i < _mailboxes.Count; i++) if (_mailboxes[i] != null && _mailboxes[i].Read) list.Add(i); // Прочитанные.
            return list; // Готово.
        }

        // Ищет ближайший неподобранный предмет в радиусе maxDist.
        WorldPickup NearestPickup(Vector3 pos, float maxDist)
        {
            WorldPickup best = null; float bestD = maxDist; // Лучший кандидат и дистанция.
            foreach (WorldPickup p in _pickups) // По всем предметам.
            {
                if (p.Taken) continue; // Уже подобран.
                float d = Vector3.Distance(pos, p.Pos); // Расстояние.
                if (d < bestD) { bestD = d; best = p; } // Ближе — запоминаем.
            }
            return best; // Результат.
        }

        // Обрабатывает E у объектов мира; возвращает true, если что-то произошло.
        // v0.77: aimPickup=true — подобрать можно только предмет/осколок, реально попавший под прицел (точный коллайдер модели).
        public bool FootInteract(Vector3 pos, PlayerRig player, bool aimPickup = false)
        {
            if (Planet == null || _launching) return false; // Нельзя.
            WorldMailbox mb = NearestMailbox(pos, 4.2f); // Ближайший почтомат.
            if (mb != null) // Почтомат с письмом.
            {
                mb.Read = true; // Помечаем почтомат открытым (состояние сохраняется в сессии v0.19).
                if (CoopNetwork.IsConnectedClient && !CoopNetwork.IsHost) { if (CoopNetwork.Session != null) CoopNetwork.Session.RequestMailboxServerRpc(mb.Index); } // v1.43: клиент → сервер (обновление у всех).
                else if (CoopNetwork.IsHost && CoopNetwork.Session != null) CoopNetwork.Session.BroadcastMailboxRead(mb.Index); // Хост → всем сразу.
                UI.ShowNote(mb.Title, mb.Author, mb.Body); // Открываем письмо (та же механика записок).
                return true; // Обработано.
            }
            if (Vector3.Distance(pos, _terminalPos) < 3.4f) // v1.24/v1.25: терминал финального маяка — сдача научной квоты, запуск резонатора и финальная катсцена.
            {
                RefreshQuotaCounts(); // Актуальный прогресс квоты.
                if (_finaleTriggered) { UI.Toast("Резонатор уже запущен — идёт финальная эвакуация.", 3f); return true; } // Повторное нажатие во время катсцены.
                if (!QuotaMet) { UI.Toast($"Терминал маяка-резонатора: квота не выполнена · {QuotaRemainingText()} (сейчас: {QuotaProgressText()})", 5f); return true; } // Квота ещё не набрана — подсказываем, чего не хватает.
                if (!Van.OrbitalModuleInstalled) { UI.Toast("Сначала установите орбитальный модуль (в прототипе он уже стоит)."); return true; } // Нет модуля.
                if (!Van.FuelLoaded) // Заправляем и запускаем финальную сцену (в коопе — сервер подтверждает топливо всем).
                {
                    Van.FuelLoaded = true; UI.Toast($"Образцы приняты ({QuotaProgressText()}). Резонатор на вершине запускается!", 5f);
                    if (CoopNetwork.IsHost && CoopNetwork.Session != null) CoopNetwork.Session.BroadcastVanFuel(true); // Клиенты получают FuelLoaded=true.
                }
                RequestSummitFinaleFromTerminal(); // Хост/одиночка стартуют сразу; клиент просит хоста запустить синхронно для всех.
                return true; // Обработано.
            }
            if (player != null && player.Inventory != null) // v0.23: установка мини-буровой установки по E перед жилой.
            {
                ItemStack held = player.Inventory.SelectedQuickItem(); // Выбранный слот.
                if (held != null && held.Id == MiningTools.MiniDrill && player.Mode == PlayerMode.OnFoot) // В руках мини-буровая установка.
                {
                    CrystalVein vein = NearestActiveVein(pos, 5.5f); // Жила рядом.
                    if (vein != null) // Можно ставить.
                    {
                        if (!player.Inventory.Remove(MiningTools.MiniDrill, 1)) { UI.Toast("Нет мини-буровой установки в рюкзаке"); return true; } // Списываем предмет.
                        if (player.HandItems != null) player.HandItems.RefreshNow(true); // Модель в руке исчезает сразу.
                        if (CoopNetwork.IsConnectedClient && !CoopNetwork.IsHost) // v1.43: клиент просит сервер создать авторитетную буровую.
                        {
                            if (CoopNetwork.Session != null) CoopNetwork.Session.RequestPlaceDrillServerRpc(vein.VeinIndex, player.transform.position); // ServerRpc.
                            UI.Toast("Мини-буровая установка устанавливается…", 2.2f); // Сообщение (копия появится по сети).
                            return true; // Обработано.
                        }
                        CrystalDrill drill = SpawnDrillAt(vein, player.transform.position); // Ставим перед жилой (хост/соло).
                        UI.Toast(drill != null ? $"Мини-буровая установка установлена (заряд {Mathf.RoundToInt(drill.Charge)}%): бурит жилу автоматически" : "Не удалось установить буровую установку", 3.4f); // Сообщение.
                        return true; // Обработано.
                    }
                }
            }
            WorldPickup p = aimPickup && player != null ? FindAimedPickup(player.PlayerCamera, 3.8f) : NearestPickup(pos, 2.9f); // v0.77: прицельный Raycast или совместимый радиальный поиск.
            if (p != null) return PickupRecordFromInteraction(p, player); // v1.48: единая логика подбора (WorldPickup/PickupItem).
            return false; // Ничего не нашли.
        }

        // v1.48: единая логика подбора записи WorldPickup (используется FootInteract и компонентом PickupItem по E).
        public bool PickupRecordFromInteraction(WorldPickup p, PlayerRig player = null)
        {
            if (p == null || p.Taken || Inventory == null) return false; // Нечего подбирать.
            int preferredSlot = p.OwnerClientId >= 0 && p.OwnerClientId == CoopNetwork.LocalOwnerId ? p.HotbarSlotIndex : -1; // v1.50: исходный слот хотбара только для владельца.
            if (CoopNetwork.IsConnectedClient && !CoopNetwork.IsHost) // v1.43: подбор контролирует сервер (предмет выдаётся после разрешения/проверки занятости).
            {
                if (!Inventory.HasSpaceForPickup(p.Id, 1, p.MaxStack, preferredSlot)) { if (UI != null) UI.Toast("Рюкзак полон — освободите место"); return true; } // Нет места ни в хотбаре, ни в рюкзаке.
                if (CoopNetwork.Session != null) CoopNetwork.Session.RequestPickupKeyServerRpc(p.Index, !string.IsNullOrEmpty(p.NetKey) ? p.NetKey : (p.DropKey ?? "")); // ServerRpc подбора.
                return true; // Обработано (предмет появится после GrantPickupClientRpc).
            }
            int left = Inventory.AddWithHotbarPreference(p.Id, p.Name, p.Count, p.MaxStack, p.Resource, preferredSlot); // v1.50: сначала исходный/свободный слот хотбара, затем рюкзак.
            if (left == p.Count) { if (UI != null) UI.Toast("Рюкзак полон — освободите место"); return true; } // Не поместилось ничего.
            if (left > 0) { p.Count = left; if (UI != null) UI.Toast($"Взято частично, осталось {left}"); return true; } // Поместилось частично.
            p.Taken = true; // Помечаем подобранным.
            RecordCollectedFromPickup(p.Id, p.Resource, p.Count); // v1.25: учитываем вклад в квоту/статистику забега.
            HidePickupVisual(p); // Скрываем визуал + физический контейнер выброшенного предмета (если есть Rigidbody).
            if (CoopNetwork.IsHost && CoopNetwork.Session != null) CoopNetwork.Session.BroadcastPickupTaken(p); // v1.43: мгновенно скрываем у всех клиентов.
            if (UI != null) { UI.Toast($"Получено: {p.Name} ×{p.Count}"); UI.RefreshHotbar(); } // Сообщение + HUD.
            if (Player != null && Player.HandItems != null) Player.HandItems.RefreshNow(true); // v1.50: если подобранный предмет лёг в активный слот — сразу в руке.
            if (ContextHints != null) ContextHints.NotifyPickedUp(p.Id); // Первый кристалл → микро-подсказка о заправке (v0.19).
            if (Tutorial != null && p.Id == "crystal") Tutorial.NotifyCrystalPicked(); // Обучение: шаг «Ресурсы и кристаллы».
            return true; // Обработано.
        }

        // v1.48: скрывает визуал подобранного предмета; для выброшенных физических предметов гасит и родительский фрейм с Rigidbody.
        public void HidePickupVisual(WorldPickup p)
        {
            if (p == null) return; // Нет записи.
            if (p.Go != null) { Transform frame = p.Go.transform.parent; p.Go.SetActive(false); if (frame != null && frame.GetComponent<Rigidbody>() != null) frame.gameObject.SetActive(false); } // Визуал и физический контейнер (не _worldRoot).
            if (p.Marker != null) p.Marker.gameObject.SetActive(false); // Маркер сканера.
        }

        // Импульс сканера: подсвечивает предметы и капсулу в радиусе 60 м на 5 секунд.
        public void FireScanner(Vector3 pos)
        {
            if (Planet == null || _launching) return; // Нельзя.
            int found = 0; // Сколько целей нашли.
            float until = Time.time + 5f; // Время, до которого горит подсветка.
            foreach (WorldPickup p in _pickups) // По предметам.
            {
                if (p.Taken) continue; // Подобранные пропускаем.
                if (Vector3.Distance(pos, p.Pos) <= 60f) { p.MarkerUntil = until; if (p.Marker != null) p.Marker.gameObject.SetActive(true); found++; } // В радиусе — включаем маркер.
            }
            for (int i = 0; i < _mailboxes.Count; i++) // Почтоматы тоже цели сканера.
            {
                WorldMailbox mb = _mailboxes[i]; // Почтомат.
                if (Vector3.Distance(pos, mb.Pos) <= 60f) { mb.MarkerUntil = until; if (mb.Marker != null) mb.Marker.gameObject.SetActive(true); found++; } // В радиусе — включаем маркер.
            }
            UI.Toast(found > 0 ? $"Сканер: найдено целей — {found}. Метки на компас и в мире на 5 с." : "Сканер: в радиусе 60 м целей нет."); // Сообщение.
        }

        // v0.24: цель для стрелки-компаса ретро-экрана — следующий неактивный чекпоинт/маяк (после всех — финальный терминал/площадка).
        public bool TryGetNextCheckpointTarget(Vector3 fromPos, out Vector3 target)
        {
            target = _terminalPos; // По умолчанию финальный терминал.
            if (_checkpointPos == null || _checkpointPos.Count == 0) return false; // Чекпоинтов нет.
            for (int i = 0; i < _checkpointPos.Count; i++) // По последовательным чекпоинтам.
            {
                bool on = i < _checkpointOn.Count && _checkpointOn[i]; // Активирован ли.
                if (!on) { target = _checkpointPos[i]; return true; } // Первый неактивный — следующая цель.
            }
            if (_terminalPos == Vector3.zero) target = _padCenter; // Запасная цель — финальная площадка.
            return true; // Все чекпоинты пройдены — компас ведёт к терминалу/площадке.
        }

        // Подсказка для водителя (вызывается из PlayerRig.UpdateDriving).
        public string DrivingPrompt(PlayerRig p)
        {
            if (Planet == null || _launching) return ""; // Нельзя.
            if (Van != null && Van.EngineStalled) return "Батарея 0% — двигатель заглушен. Выйдите (F) и зарядите у энергоприёмника кристаллом или Энергоячейкой"; // v0.25: блокировка двигателя при 0%; v0.39: выход из-за руля — F.
            float dPad = Vector3.Distance(Van.transform.position, _padCenter); // Расстояние до финальной площадки.
            if (dPad < 20f) // На финальной площадке.
            {
                if (!_checkpointOn[_checkpointOn.Count - 1]) return "Финальная площадка. Активируйте чекпоинт и сдайте образцы на терминале маяка-резонатора."; // Чекпоинт ещё не активирован.
                RefreshQuotaCounts();
                if (!QuotaMet) return $"Выйдите из-за руля (F), сдайте научную квоту на терминале маяка-резонатора · {QuotaRemainingText()}"; // v1.24: квота ещё не набрана.
                if (!_finaleTriggered) return "Выйдите из-за руля (F), подойдите к терминалу маяка-резонатора и нажмите E — сдать образцы и запустить резонатор."; // v1.25: ждём активации терминала.
                if (!Van.FuelLoaded) return "Выйдите из-за руля (F), подойдите к терминалу маяка-резонатора и нажмите E."; // Нет топлива.
                return "M — орбитальная карта и запуск · F — выйти из-за руля в салон"; // Всё готово.
            }
            return Van.SpeedMps > 1f ? "Держитесь колеи и вех — они ведут к финальной площадке · F — выйти из-за руля · мышь — осмотреться" : "F — выйти из-за руля · мышь — осмотреться · следуйте по дороге к финальной площадке"; // В пути (v0.39: выход F).
        }

        // Пытается открыть орбитальную карту (M за рулём).
        public void TryOpenMap(PlayerRig p)
        {
            if (_launching) return; // Уже летим.
            float dPad = Vector3.Distance(Van.transform.position, _padCenter); // До площадки.
            if (dPad > 20f) { UI.Toast("Орбитальная карта доступна только на финальной стартовой площадке"); return; } // Не на площадке.
            if (!Van.OrbitalModuleInstalled) { UI.Toast("Нужен орбитальный модуль"); return; } // Нет модуля.
            if (!_checkpointOn[_checkpointOn.Count - 1]) { UI.Toast("Сначала активируйте финальный чекпоинт"); return; } // Чекпоинт не активен.
            ShowMap(); // Открываем карту; чек-лист сам покажет, чего не хватает.
        }

        // Показывает/обновляет орбитальную карту с чек-листом и подсказкой.
        void ShowMap(string hintOverride = null)
        {
            string name = NextPlanetName(); // Имя следующей планеты.
            int nextTier = Mathf.Min(2, ExpeditionIndex / 3); // Тир следующей планеты.
            string tierName = nextTier == 0 ? "человеческие спутники" : (nextTier == 1 ? "гибридные обломки" : "нечеловеческие обломки"); // Описание тира.
            string body = $"Цель: {name}\nТип обломков: {tierName}.\nПерелёт расходует 1 топливный заряд. После посадки начнётся новая экспедиция: дорога, чекпоинты и финальная площадка с топливом."; // Описание.
RefreshQuotaCounts(); // v1.24: актуальный прогресс научной квоты для чек-листа.
                        string Check(bool ok, string text) => (ok ? "✓ " : "✗ ") + text + "\n"; // Форматирование строки чек-листа.
            string checklist =
                Check(Van.OrbitalModuleInstalled, "Орбитальный модуль установлен") +
                Check(Van.FuelLoaded, "Топливо загружено (1 заряд)") +
                Check(QuotaMet, $"Научная квота: {QuotaProgressText()}") +
                Check(Vector3.Distance(Van.transform.position, _padCenter) <= 20f, "Фургон на финальной площадке") +
                Check(Van.SpeedMps < 1.2f, "Фургон остановлен") +
                Check(Van.SideDoorClosed, "Боковая дверь закрыта") +
                Check(Player.Mode == PlayerMode.Driving, "Водитель за рулём"); // Чек-лист.
            string hint; // Подсказка.
            if (hintOverride != null) hint = hintOverride; // Внешний текст (при отказе запуска).
            else hint = CanLaunchNow() ? "Enter — запустить двигатели · Esc — закрыть" : "Запуск недоступен: проверьте чек-лист · Esc — закрыть"; // Авто-подсказка.
            UI.ShowMap("LUNAR BOARD · ОРБИТАЛЬНАЯ КАРТА · ЗАПУСК", body, checklist, hint); // Показываем.
        }

        // Имя следующей планеты (по номеру следующей экспедиции).
        string NextPlanetName()
        {
            return PlanetNames[Mathf.Clamp(ExpeditionIndex, 0, PlanetNames.Length - 1)]; // Индекс следующей экспедиции = текущий (0-based).
        }

        // Проверяет все условия запуска прямо сейчас.
        bool CanLaunchNow()
        {
            RefreshQuotaCounts(); // v1.24: эвакуация невозможна без выполненной научной квоты.
            return !_launching && Van != null && Player != null && Player.Mode == PlayerMode.Driving && Van.OrbitalModuleInstalled && Van.FuelLoaded && QuotaMet &&
                   Van.SideDoorClosed && Van.SpeedMps < 1.2f && Vector3.Distance(Van.transform.position, _padCenter) <= 20f && _checkpointOn.Count > 0 && _checkpointOn[_checkpointOn.Count - 1]; // Все условия из ТЗ.
        }

        // Возвращает точку возрождения на последнем активированном чекпоинте (на дороге рядом с ним) и направление взгляда.
        public bool TryGetCheckpointRespawn(out Vector3 pos, out Vector3 forward)
        {
            pos = Vector3.zero; forward = Vector3.forward; // Запасные значения.
            if (Planet == null) return false; // Мир не готов.
            int idx = -1; // Последний активированный чекпоинт.
            for (int i = 0; i < _checkpointOn.Count; i++) if (_checkpointOn[i]) idx = i; // Ищем максимальный активный.
            if (idx < 0 || idx >= _checkpointArc.Count) return false; // Нет активных чекпоинтов.
            float s = Mathf.Clamp(_checkpointArc[idx], 0f, Planet.RouteActualLength - 2f); // Расстояние вдоль трассы.
            Vector3 p = RouteOffsetDir(s, 0f); // Точка на дороге у чекпоинта.
            pos = new Vector3(p.x, Planet.SurfaceHeight(p.x, p.z) + 0.08f, p.z); // Ноги чуть выше полотна.
            forward = RoadForwardAt(Mathf.Min(Planet.RouteActualLength, s + 6f)); // Смотрим вдоль дороги.
            return true; // Есть точка возрождения.
        }

        // Вспомогательная проверка нажатия Enter/Esc через новый Input System.
        static bool Pressed(UnityEngine.InputSystem.Controls.KeyControl key)
        {
            return key != null && key.wasPressedThisFrame; // Нажата в этом кадре.
        }

        // Каждый кадр: потоковая генерация, чекпоинты, маркеры, орбитальная карта, небо.
        // v0.65: после всех Update (включая StormManager.Tick) применяем спокойный биомный оттенок дымки/света.
        void LateUpdate()
        {
            if (_pendingRenderLayers.Count > 0 && Time.frameCount >= _pendingLayerFrame) ApplyPendingRenderLayers(); // v1.11: применяем отложенные слои отсечения (после кадра сборки мира).
            if (Quality != null && Planet != null && Player != null) Quality.ApplyCalmBiomeAtmosphere(); // Плавный переход атмосферы между биомами.
        }

        void Update()
        {
            if (Planet == null || Player == null) return; // Мир не готов.
            if (Time.timeScale <= 0f) return; // v1.14: мир не обновляем только при полной одиночной паузе; в кооп-меню буря, чекпоинты и мир идут в реальном времени.
            if (_skyRoot != null) // Медленное движение неба (только визуал: планеты, Земля, туманности).
            {
                _skyRoot.RotateAround(Planet.Center, Vector3.up, 0.008f * Time.deltaTime); // Планеты и Земля плывут очень медленно.
                if (RenderSettings.skybox != null) RenderSettings.skybox.SetFloat("_Rotation", Time.time * 0.12f); // Звёзды тоже еле заметно вращаются.
            }
            if (_sunLight != null && _sunLight.transform.rotation != _sunBaseRotation) _sunLight.transform.rotation = _sunBaseRotation; // v0.46: основное солнце не вращается вместе с небом и не зависит от поворота камеры.
            if (_launching) return; // Во время взлёта/полёта мир не обновляем (перестроится в корутине).
            UpdateStorm(Time.deltaTime); // Планетарная буря: расписание, интенсивность, тонировка света.
            Planet.UpdateStreaming(Player.transform.position); // Строим/удаляем чанки вокруг игрока.
            UpdateCheckpoints(); // Активация чекпоинтов.
            UpdateClimbRadioIntercept(); // v1.24: сюжетный радиоперехват при въезде на первый виток горного серпантина.
            UpdateAbyssGuard(); // v1.13: killY = −70 м (ниже стартовой долины −50 м) — возврат фургона/игрока на последний чекпоинт.
            UpdateMarkers(); // Скрываем маркеры сканера по таймеру.
            UpdateObjective(); // Строка цели в HUD.
            // --- Орбитальная карта: Enter — запуск, Esc — закрыть ---
            if (UI.MapOpen)
            {
                if (Pressed(Keyboard.current?.enterKey) || Pressed(Keyboard.current?.numpadEnterKey)) // Enter.
                {
                    if (CanLaunchNow()) { UI.CloseMap(); StartCoroutine(LaunchRoutine()); } // Запуск.
                    else { ShowMap("Запуск недоступен: проверьте чек-лист"); } // Обновляем подсказку.
                }
                else if (Pressed(Keyboard.current?.escapeKey)) UI.CloseMap(); // Esc закрывает карту.
            }
        }

        // Сбрасывает состояние бури (новая экспедиция/загрузка): делегируем LunarStormManager.
        void ResetStorm()
        {
            if (StormManager != null) StormManager.ResetStorm(); // Расписание 20 минут, спокойное освещение.
        }

        // Запускает планетарную бурю принудительно (для тестов/событий/быстрого теста); seconds <= 0 — стандартный пик 2,5 минуты.
        public void ForceStorm(float seconds = 0f)
        {
            if (StormManager != null) StormManager.ForceStorm(seconds); // Через менеджер бури.
        }

        // Каждый кадр: менеджер бури ведёт фазы/свет/ветер/молнии, HUD получает состояние датчика погоды.
        void UpdateStorm(float dt)
        {
            if (StormManager != null) StormManager.Tick(dt); // Расписание, фазы, освещение, порывы, тряска, сетевой таймер.
            if (UI != null) UI.SetWeather(StormActive, StormWarning, SecondsUntilStorm, StormTimeLeft, StormIntensity); // Датчик погоды/бури на HUD.
        }

        // Проверяет следующий по порядку чекпоинт: активирует только его, когда игрок или фургон рядом (последовательный прогресс).
        void UpdateCheckpoints()
        {
            if (IsCoopClient) return; // В коопе чекпоинты активирует хост (сервер), клиенты получают состояние по сети.
            int next = -1; // Ближайший незавершённый чекпоинт по порядку.
            for (int i = 0; i < _checkpointOn.Count; i++) // Ищем первый неактивный.
            {
                if (!_checkpointOn[i]) { next = i; break; } // Нашли.
            }
            if (next < 0) return; // Все чекпоинты уже пройдены.
            float dp = Vector3.Distance(Player.transform.position, _checkpointPos[next]); // Игрок рядом?
            float dv = Van != null ? Vector3.Distance(Van.transform.position, _checkpointPos[next]) : 999f; // Фургон рядом?
            if (Mathf.Min(dp, dv) < 11.5f) ActivateCheckpoint(next); // Активируем только следующий по маршруту.
        }

        // v1.15: падение ниже killY (−70 м, ниже стартовой долины −50 м) — окончательная гибель (причина «падение с высоты»),
        // БЕЗ возврата на чекпоинт. Экран поражения/наблюдатель включает DeathSystem; мир в коопе продолжает жить в реальном времени.
        float _abyssRecoverAt; // Антидребезг (сек).
        public int AbyssDeaths { get; private set; } // Сколько раз игрок погиб ниже killY (диагностика).
        void UpdateAbyssGuard()
        {
            if (Planet == null || Player == null || Player.IsDead) return; // Не готово или игрок уже мёртв.
            if (Player.transform.position.y >= PlanetTerrain.KillY) return; // Выше границы смерти.
            AbyssDeaths++; AbyssRecoveries = AbyssDeaths; _abyssRecoverAt = Time.time; // Счётчик (имя AbyssRecoveries сохранено для совместимости).
            if (Player.Health != null) Player.Health.ApplyFatal(DamageCause.Fall); // Финальная гибель без респавна на чекпоинте.
        }

        float _nextMarkerCheckTime; // v1.11: маркеры сканера проверяем 5 раз в секунду (0.2 с), а не каждый кадр.
        // Скрывает маркеры сканера, у которых истёк таймер.
        void UpdateMarkers()
        {
            if (Time.time < _nextMarkerCheckTime) return; // v1.11: троттлинг 0.2 с.
            _nextMarkerCheckTime = Time.time + 0.2f; // Следующая проверка.
            foreach (WorldPickup p in _pickups) // По предметам.
            {
                if (p.Marker != null && p.Marker.gameObject.activeSelf && Time.time > p.MarkerUntil) p.Marker.gameObject.SetActive(false); // Время вышло — скрыть.
            }
            for (int i = 0; i < _mailboxes.Count; i++) // Маркеры почтоматов.
            {
                WorldMailbox mb = _mailboxes[i]; // Почтомат.
                if (mb.Marker != null && mb.Marker.gameObject.activeSelf && Time.time > mb.MarkerUntil) mb.Marker.gameObject.SetActive(false); // Время вышло — скрыть.
            }
        }

        // ================= v1.25: финальная катсцена вершины, резонатор, купол и итоги =================
        // Учитывает подобранный предмет в статистику забега (кристаллы и пробы грунта/ресурсы).
        public void RecordCollectedFromPickup(string id, bool isResource, int count)
        {
            if (count <= 0 || string.IsNullOrEmpty(id)) return; string cid = ItemCatalog.NormalizeId(id);
            if (cid == "crystal" || cid == "crystal_dust") RunCollectedCrystals += count; // Кристаллы.
            else if (isResource) RunCollectedSamples += count; // Прочие ресурсы — пробы грунта/ресурсов.
        }

        // Активация терминала с выполненной квотой: одиночка/хост запускают сцену сразу, клиент просит хоста синхронизировать всех.
        public void RequestSummitFinaleFromTerminal()
        {
            if (_finaleTriggered) return; // Уже запущено.
            _finaleTriggered = true; // Флаг (на клиенте — до прихода расписания от хоста).
            if (CoopNetwork.IsCoopActive && !CoopNetwork.IsHost) { if (CoopNetwork.Session != null) CoopNetwork.Session.RequestSummitFinaleServerRpc(); return; } // Клиент → хост.
            BeginSummitFinaleHost(); // Одиночка или хост.
        }

        // Длительность финальной катсцены = длина outro_helios + щелчок тангенты + короткий хвост (чтобы окно открылось сразу после аудио).
        public float FinaleDurationSeconds()
        {
            AudioClip c = Sfx.Library != null ? Sfx.Library.outroHelios : null; // Импортированный файл.
            return (c != null ? c.length : 56.3f) + RadioVoiceProcessor.SquelchLeadSeconds + 0.12f;
        }

        // Хост/одиночка: создаёт финальную катсцену, рассылает клиентам общее серверное время старта и запускает её у себя.
        public void BeginSummitFinaleHost()
        {
            if (Finale != null && (Finale.IsScheduled || Finale.HasStarted)) return; // Уже идёт.
            _finaleTriggered = true; Finale = SummitFinaleCutscene.Ensure(this); float dur = FinaleDurationSeconds();
            if (CoopNetwork.IsCoopActive && CoopNetwork.IsHost && CoopNetwork.Session != null)
            {
                double startServer = CoopNetwork.Manager != null ? CoopNetwork.Manager.ServerTime.Time + 0.30 : 0.0; // Общий старт с запасом на доставку RPC.
                CoopNetwork.Session.BroadcastSummitFinale(startServer, dur); // RPC всем клиентам.
                Finale.ScheduleStart(startServer, dur, true); // Синхронно по серверному времени.
            }
            else Finale.ScheduleStart((double)Time.unscaledTime, dur, false); // Одиночка.
            Debug.Log("[LunarVan] v1.25: финальная катсцена вершины запущена (duration=" + dur.ToString("F2") + "s, coop=" + CoopNetwork.IsCoopActive + ")");
        }

        // Клиент: получил от хоста общее серверное время старта финальной катсцены.
        public void StartSummitFinaleClient(double startServer, float duration)
        {
            _finaleTriggered = true; if (Finale == null) Finale = SummitFinaleCutscene.Ensure(this);
            Finale.ScheduleStart(startServer, duration, true);
            Debug.Log("[LunarVan] v1.25: клиент запускает финальную катсцену по расписанию хоста (start=" + startServer.ToString("F2") + ", dur=" + duration.ToString("F2") + ")");
        }

        // Локальные итоги (одиночка/резерв клиента до прихода сетевого пакета).
        public FinaleSummaryData BuildFinaleSummaryLocal()
        {
            RefreshQuotaCounts(); FinaleSummaryData d = new FinaleSummaryData();
            d.planetTitle = PlanetNames[Mathf.Clamp(ExpeditionIndex - 1, 0, PlanetNames.Length - 1)];
            d.elapsedSeconds = StormManager != null ? StormManager.ExpeditionTime : Time.time;
            d.stormsSurvived = StormManager != null ? StormManager.StormsSurvived + (StormManager.StormActive ? 1 : 0) : 0;
            int c = Mathf.Max(RunCollectedCrystals, QuotaCrystalCount), sm = Mathf.Max(RunCollectedSamples, QuotaSampleCount);
            d.totalCrystals = c; d.totalSamples = sm; d.quotaCrystals = QuotaCrystals; d.quotaSamples = QuotaSamples;
            d.players = new[] { new FinalePlayerStat { name = LocalPlayerName, crystals = c, samples = sm, host = !CoopNetwork.IsCoopActive || CoopNetwork.IsHost } };
            return d;
        }

        // Полные итоги для хоста/одиночки: статистика забега + вклад хоста и всех клиентов (по сети).
        public FinaleSummaryData BuildFinaleSummaryHost()
        {
            RefreshQuotaCounts(); FinaleSummaryData d = new FinaleSummaryData();
            d.planetTitle = PlanetNames[Mathf.Clamp(ExpeditionIndex - 1, 0, PlanetNames.Length - 1)];
            d.elapsedSeconds = StormManager != null ? StormManager.ExpeditionTime : Time.time;
            d.stormsSurvived = StormManager != null ? StormManager.StormsSurvived + (StormManager.StormActive ? 1 : 0) : 0;
            d.quotaCrystals = QuotaCrystals; d.quotaSamples = QuotaSamples;
            int hostC = Mathf.Max(RunCollectedCrystals, QuotaCrystalCount), hostS = Mathf.Max(RunCollectedSamples, QuotaSampleCount);
            List<FinalePlayerStat> list = new List<FinalePlayerStat> { new FinalePlayerStat { name = LocalPlayerName, crystals = hostC, samples = hostS, host = true } };
            int tc = hostC, ts = hostS;
            if (CoopNetwork.IsCoopActive && CoopNetwork.Session != null) // Вклад подключённых гостей.
            {
                foreach (KeyValuePair<ulong, FinalePlayerStat> kv in CoopNetwork.Session.ClientRunStats)
                {
                    FinalePlayerStat ps = kv.Value; if (ps == null) continue; // Пропуск.
                    FinalePlayerStat copy = new FinalePlayerStat { name = ps.name, crystals = ps.crystals, samples = ps.samples, host = false };
                    list.Add(copy); tc += copy.crystals; ts += copy.samples;
                }
            }
            d.totalCrystals = Mathf.Max(tc, QuotaCrystals); d.totalSamples = Mathf.Max(ts, QuotaSamples); d.players = list.ToArray();
            return d;
        }

        // Клиент: пришли итоги от хоста (JSON) — обновляем открытое окно «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА».
        public void ApplyFinaleSummaryNetwork(string json) { if (Finale != null) Finale.ApplyNetworkSummary(json); }

        string _lastObjectiveTitle = "", _lastObjectiveGoal = ""; // v0.34: последний отправленный текст задания (не дёргаем баннер каждый кадр).
        int _objKeyExp = -1, _objKeyNext = -1, _objKeyState = -1; // v1.11: ключ состояния цели — строки формируются только при изменении (0 GC в кадре).
        int _objKeyCrystals = -1, _objKeySamples = -1, _objKeyQuotaMet = -1; // v1.24: ключ прогресса научной квоты.
        float _objectiveTimer; // v1.36: троттлинг HUD-цели (10 раз/с вместо каждого кадра).
        // v1.36: обновление строки цели по таймеру (0.1 с) — без лишней работы в каждом кадре.
        void UpdateObjective()
        {
            _objectiveTimer -= Time.unscaledDeltaTime; if (_objectiveTimer > 0f) return; _objectiveTimer = 0.1f;
            RefreshObjectiveNow();
        }
        // Обновляет строку цели в HUD (v1.11: без интерполяции строк каждый кадр — только при смене состояния).
        void RefreshObjectiveNow()
        {
            RefreshQuotaCounts(); // v1.24: актуальные счётчики квоты (кристаллы/пробы грунта-ресурсы).
            int shownC = Mathf.Min(QuotaCrystalCount, QuotaCrystals), shownS = Mathf.Min(QuotaSampleCount, QuotaSamples); bool qMet = QuotaMet;
            if (UI != null) UI.SetQuotaTracker(QuotaCrystalCount, QuotaCrystals, QuotaSampleCount, QuotaSamples, _checkpointOn.Count > 0 && _checkpointOn[_checkpointOn.Count - 1], Van != null && Van.FuelLoaded); // v1.24: постоянный трекер в углу экрана.
            bool finalOn = _checkpointOn.Count > 0 && _checkpointOn[_checkpointOn.Count - 1]; // Активирован ли финальный чекпоинт.
            int next = 0; // Номер следующего чекпоинта (для ключа состояния).
            if (!finalOn) for (int i = 0; i < _checkpointOn.Count; i++) { if (!_checkpointOn[i]) { next = i; break; } } // Первый неактивный.
            int state = !finalOn ? 0 : (!Van.FuelLoaded ? 1 : (Player.Mode != PlayerMode.Driving ? 2 : 3)); // Фаза цели.
            if (ExpeditionIndex == _objKeyExp && next == _objKeyNext && state == _objKeyState && shownC == _objKeyCrystals && shownS == _objKeySamples && (qMet ? 1 : 0) == _objKeyQuotaMet) return; // Ничего не изменилось — выходим без аллокаций.
            _objKeyExp = ExpeditionIndex; _objKeyNext = next; _objKeyState = state; _objKeyCrystals = shownC; _objKeySamples = shownS; _objKeyQuotaMet = qMet ? 1 : 0; // Запоминаем ключ.
            string name = PlanetNames[Mathf.Clamp(ExpeditionIndex - 1, 0, PlanetNames.Length - 1)]; // Имя текущей планеты.
            string quota = $"Квота образцов: кристаллы {shownC}/{QuotaCrystals}, пробы грунта/ресурсов {shownS}/{QuotaSamples}."; // v1.24: прогресс квоты в баннере задания.
            string goal; // Текущая цель.
            if (state == 0) goal = $"{quota} Доберитесь до главного маяка-резонатора на вершине Горы (чекпоинт {next + 1}/{_checkpointOn.Count})."; // Идём по маршруту.
            else if (state == 1) // Финиш: терминал маяка-резонатора.
            {
                if (!qMet) goal = $"{quota} Терминал маяка-резонатора: {QuotaRemainingText()}."; // Квота ещё не набрана — сколько осталось.
                else goal = $"{quota} Квота выполнена · E у терминала маяка-резонатора — сдать образцы и запустить резонатор."; // v1.25: запуск финальной катсцены.
            }
            else if (state == 2) goal = "Топливо в баке · сядьте за руль и нажмите M"; // Нужно сесть за руль.
            else goal = "Готово к запуску · M — орбитальная карта"; // Готово.
            string title = $"ЭКСПЕДИЦИЯ {ExpeditionIndex} · {name}"; // Заголовок задания.
            if (title != _lastObjectiveTitle || goal != _lastObjectiveGoal) // v0.34: отправляем только при изменении текста (баннер 5 с не перезапускается каждый кадр).
            {
                _lastObjectiveTitle = title; _lastObjectiveGoal = goal; UI.SetObjective(title, goal); // Обновляем HUD.
            }
        }

        // v1.24: при въезде броневика на первый виток горного серпантина играет сюжетный радиоперехват «Гелиос» (radio_intercept):
        // сигнал вызова рации + реплика с плавающими помехами + синхронные субтитры; управление и обзор не блокируются.
        void UpdateClimbRadioIntercept()
        {
            if (_climbInterceptPlayed || _finaleTriggered || _launching || IsCoopClient || Planet == null || Van == null) return; // Уже играли / финал уже начался / клиент ждёт RPC хоста / мир не готов.
            _climbRadioCheckTimer -= Time.deltaTime; if (_climbRadioCheckTimer > 0f) return; _climbRadioCheckTimer = 0.25f; // v1.36: не гоняем линейный поиск по трассе каждый кадр во время подъёма.
            float arc = Planet.NearestRouteArc(Van.transform.position); // Пройденная дуга маршрута по ближайшей точке к фургону.
            if (arc < ClimbInterceptTriggerArc) return; // Ещё не въехали на подъём серпантина.
            _climbInterceptPlayed = true; // Один раз за экспедицию.
            if (CoopNetwork.IsHost && CoopNetwork.Session != null) CoopNetwork.Session.BroadcastClimbIntercept(); // v1.24: кооп — всем клиентам одновременно.
            PlayClimbRadioInterceptLocal(); // Локально (хост/одиночка).
        }

        // Локальное воспроизведение перехвата на серпантине (вызывается хостом/одиночкой и по RPC у клиентов).
        public void PlayClimbRadioInterceptLocal()
        {
            _climbInterceptPlayed = true; // Флаг (для клиента, получившего RPC).
            if (InterceptRadio == null)
            {
                GameObject go = new GameObject("ClimbInterceptRadio"); go.transform.SetParent(transform, false); // Отдельный объект-радиотракт.
                InterceptRadio = go.AddComponent<RadioVoiceProcessor>(); InterceptRadio.SubtitlesEnabled = true; // Синхронные субтитры диспетчера «Гелиоса».
            }
            InterceptRadio.PlayLine(RadioLine.RadioIntercept); // Сигнал вызова рации → щелчок тангенты → radio_intercept с плавающими помехами.
            Debug.Log("[LunarVan] v1.24: радиоперехват на серпантине запущен (arc=" + (Planet != null ? Planet.NearestRouteArc(Van.transform.position).ToString("F0") : "?") + "), callSignals=" + InterceptRadio.CallSignalCount);
        }

        // Сетевой вызов у клиентов (из CoopSessionNetwork.PlayClimbInterceptClientRpc).
        public void PlayClimbRadioInterceptNetwork() { if (IsCoopClient) PlayClimbRadioInterceptLocal(); }

        // Собирает полное сохранение: текущий мир + все данные игроков (в мультиплеере хост добавит сюда остальных) + фургон +
        // чекпоинты, почтоматы, таймер 20-минутной бури, обучение (isTutorialCompleted) и контекстные подсказки (shownHints).
        public SaveData CreateSaveData()
        {
            SaveData data = new SaveData(); // Новый снимок.
            data.version = 4; // v1.12: формат с ветками сохранения и инвентарями всех игроков в коопе.
            data.mode = CoopNetwork.IsCoopActive ? "coop" : "single"; // Ветка сохранения.
            data.seed = CurrentSeed; // Сид планеты.
            data.expeditionIndex = ExpeditionIndex; // Номер экспедиции.
            data.players.Clear(); // Список игроков.
            data.players.Add(Player.CapturePlayerSave("host", true)); // [0] — хост/одиночный игрок (profileId, никнейм, инвентарь, экипировка).
            if (CoopNetwork.IsCoopActive && CoopNetwork.IsHost && CoopNetwork.Session != null) CoopNetwork.Session.AppendRosterTo(data.players); // v1.12: кооп — добавить сохранённые инвентари/экипировку всех игроков (profileId/никнейм).
            VanRig.VehicleNetworkState vs = Van != null ? Van.CaptureVehicleNetworkState() : default; // Снимок бортовых систем (заряд, тумблеры, сбои, шторки).
            data.van = new VanSave // Снимок фургона.
            {
                position = Van.transform.position, forward = Van.transform.forward, rotation = Van.transform.rotation, fuelLoaded = Van.FuelLoaded,
                sideDoorClosed = Van.SideDoorClosed, orbitalModuleInstalled = Van.OrbitalModuleInstalled,
                batteryCharge = vs.power.chargePercent, headlightsOn = vs.power.headlightsOn, interiorLightsOn = vs.power.interiorLightsOn,
                powerQuirk = vs.power.activeQuirk, powerQuirkTimeLeft = vs.power.quirkTimeLeft, windowsOpen = vs.windowsOpen,
                frontShutterOpen = vs.frontShutterOpen, radarScreenOn = vs.radarScreenOn // v0.24: лобовые шторки и экран радара.
            };
            data.checkpoints = new List<bool>(_checkpointOn); // Активные чекпоинты.
            data.lastCheckpoint = _lastCheckpoint; // Последний активный.
            data.takenPickups.Clear(); // Подобранные предметы (по индексам).
            for (int i = 0; i < _pickups.Count; i++) if (_pickups[i].Taken) data.takenPickups.Add(i); // Добавляем индексы.
            // --- v0.19: состояние почтоматов, таймер бури, обучение и показанные подсказки ---
            data.readMailboxes.Clear(); // Открытые почтоматы.
            for (int i = 0; i < _mailboxes.Count; i++) if (_mailboxes[i].Read) data.readMailboxes.Add(i); // Индексы прочитанных писем.
            LunarStormManager sm = StormManager; // Менеджер 20-минутной бури.
            if (sm != null) // Сохраняем расписание и фазу, чтобы восстановить оставшееся время до следующей бури.
            {
                LunarStormManager.StormNetworkState st = sm.CaptureNetworkState(); // Полный снимок таймеров/фазы.
                data.secondsUntilStorm = sm.SecondsUntilStorm; // Явное оставшееся время до следующего пика (сек).
                data.stormExpeditionTime = st.expeditionTime; data.stormNextStormAt = st.nextStormAt; data.stormPeakStart = st.stormPeakStart;
                data.stormActive = st.stormActive; data.stormTimeLeft = st.stormTimeLeft; data.stormIntensity = st.stormIntensity; data.stormVisual = st.stormVisual;
            }
            data.isTutorialCompleted = IsTutorialCompleted; // Флаг прохождения обучения текущей сессии.
            data.shownHints.Clear(); // Уже показанные контекстные подсказки.
            if (ShownHints.Count > 0) { List<string> hints = new List<string>(ShownHints); hints.Sort(); data.shownHints.AddRange(hints); } // Стабильный порядок.
            return data; // Отдаём.
        }

        // Применяет сохранение: пересобирает планету с тем же сидом, затем восстанавливает фургон, игрока, чекпоинты, предметы,
        // почтоматы, таймер бури, обучение и показанные подсказки.
        public void ApplySaveData(SaveData data)
        {
            if (data == null || data.players == null || data.players.Count == 0) return; // Нет данных.
            UI.CloseAllModals(); // Закрываем окна.
            BuildExpedition(data.seed, data.expeditionIndex); // Строим ту же планету (сид + номер экспедиции детерминируют мир).
            // Восстанавливаем фургон (позиция + поворот v0.19; старые сейвы используют forward).
            Vector3 vanUp = Vector3.up; // Плоская Луна: верх — мировая вертикаль.
            Vector3 vanFwd = data.version >= 3 ? data.van.rotation * Vector3.forward : data.van.forward; // Полный поворот из сейва v0.19.
            vanFwd = LunarMath.Tangent(vanFwd, vanUp); // Направление вперёд в горизонтальной плоскости.
            if (vanFwd.sqrMagnitude < 0.001f) vanFwd = RoadForwardAt(14f); // Запасное направление.
            Van.Teleport(data.van.position, vanUp, vanFwd.normalized); // Ставим фургон.
            Van.OrbitalModuleInstalled = data.van.orbitalModuleInstalled; // Модуль.
            Van.FuelLoaded = data.van.fuelLoaded; // Топливо.
            Van.TrySetSideDoor(data.van.sideDoorClosed); // Дверь.
            // Восстанавливаем бортовые системы v0.17 (старые сохранения v1 получают полный заряд и включённые тумблеры).
            VanRig.VehicleNetworkState vs = new VanRig.VehicleNetworkState // Снимок из сохранения.
            {
                power = new VehiclePowerSystem.PowerNetworkState
                {
                    chargePercent = data.version >= 2 ? data.van.batteryCharge : 100f, headlightsOn = data.version >= 2 ? data.van.headlightsOn : true,
                    interiorLightsOn = data.version >= 2 ? data.van.interiorLightsOn : true, activeQuirk = data.version >= 2 ? data.van.powerQuirk : 0,
                    quirkTimeLeft = data.version >= 2 ? data.van.powerQuirkTimeLeft : 0f, generatorGlow = 0f
                },
                windowsOpen = data.version >= 2 ? data.van.windowsOpen : null,
                cockpitSynced = data.version >= 3, sideDoorClosed = data.van.sideDoorClosed, buttonPressCounters = null, // v0.21: дверь/кнопки без ложных срабатываний при загрузке.
                boostTimeLeft = 0f, boostCooldownLeft = 0f, boostCount = 0, hornCounter = 0, // Форсаж/гудок при загрузке сбрасываются.
                v024Synced = true, frontShutterOpen = data.van.frontShutterOpen, radarScreenOn = data.van.radarScreenOn // v0.24: лобовые шторки и экран радара из сохранения.
            };
            Van.ApplyVehicleNetworkState(vs); // Заряд, тумблеры, сбои, шторки, дверь и кнопки.
            // Восстанавливаем игрока (хоста). В мультиплеере здесь будет цикл по data.players.
            PlayerSave ps = data.players[0]; // Первый игрок — хост.
            Vector3 focus = ps.mode == (int)PlayerMode.OnFoot ? ps.position : data.van.position; // Где строить чанки: у игрока или у фургона.
            Planet.Refresh(focus); // Синхронно строим LOD0-чанки вокруг точки восстановления.
            Player.RestoreFromSave(ps, Van); // Ставим игрока в сохранённое состояние (режим, инвентарь, HP, шлем, RAD, экипировка, фильтр).
            // Восстанавливаем чекпоинты.
            Material activeMat = RuntimeKit.Lit("CheckpointActive", new Color(0.3f, 0.9f, 0.45f), 0f, 0.25f, new Color(0.4f, 2.2f, 0.6f)); // Зелёный.
            Material idleMat = RuntimeKit.Lit("CheckpointTop", new Color(0.95f, 0.80f, 0.28f), 0f, 0.25f, new Color(2.0f, 1.35f, 0.35f)); // Оранжевый.
            for (int i = 0; i < _checkpointOn.Count; i++) // По чекпоинтам.
            {
                bool on = i < data.checkpoints.Count && data.checkpoints[i]; // Состояние из сейва.
                _checkpointOn[i] = on; // Флаг.
                if (i < _checkpointTops.Count) _checkpointTops[i].sharedMaterial = on ? activeMat : idleMat; // Цвет маяка.
            }
            _lastCheckpoint = Mathf.Clamp(data.lastCheckpoint, 0, Mathf.Max(0, _checkpointOn.Count - 1)); // Последний активный.
            // Восстанавливаем подобранные предметы.
            foreach (int idx in data.takenPickups) // Индексы.
            {
                if (idx < 0 || idx >= _pickups.Count) continue; // Защита.
                WorldPickup p = _pickups[idx]; p.Taken = true; // Помечаем.
                if (p.Go != null) p.Go.SetActive(false); // Скрываем визуал.
                if (p.Marker != null) p.Marker.gameObject.SetActive(false); // И маркер.
            }
            // --- v0.19: почтоматы, таймер бури, обучение и показанные подсказки ---
            if (data.version >= 3) // Новые поля есть только в сейвах v0.19+.
            {
                if (data.readMailboxes != null) foreach (int idx in data.readMailboxes) if (idx >= 0 && idx < _mailboxes.Count) _mailboxes[idx].Read = true; // Открытые почтоматы.
                if (StormManager != null) // Восстанавливаем оставшееся время до следующей 20-минутной бури и фазу.
                {
                    StormManager.ApplyNetworkState(new LunarStormManager.StormNetworkState
                    {
                        expeditionTime = data.stormExpeditionTime, nextStormAt = data.stormNextStormAt, stormPeakStart = data.stormPeakStart,
                        stormActive = data.stormActive, stormTimeLeft = data.stormTimeLeft, stormIntensity = data.stormIntensity, stormVisual = data.stormVisual
                    });
                }
            }
            IsTutorialCompleted = data.version >= 3 && data.isTutorialCompleted; // Флаг прохождения обучения.
            ShownHints.Clear(); // Показанные контекстные подсказки.
            if (data.version >= 3 && data.shownHints != null) foreach (string hint in data.shownHints) if (!string.IsNullOrEmpty(hint)) ShownHints.Add(hint);
            RefreshObjectiveNow(); // Сразу обновляем строку цели.
            if (Tutorial != null) Tutorial.OnSaveApplied(IsTutorialCompleted); // Обучение не запускается, если оно уже пройдено/пропущено.
            if (ContextHints != null) ContextHints.OnSaveApplied(); // Синхронизируем список показанных подсказок.
            if (AutoSave != null) AutoSave.ResetTimer(); // После загрузки — новый 15-минутный интервал.
            UI.ShowTitle("ЗАГРУЗКА", "Экспедиция " + data.expeditionIndex, 2f); // Титр.
            UI.Toast("Сохранение загружено: " + data.savedAt, 4f); // Тост.
        }

        // Корутина перелёта: запуск двигателей, взлёт от первого лица, полёт, скрытая перестройка планеты, посадка.
        IEnumerator LaunchRoutine()
        {
            _launching = true; // Блокируем мир и ввод.
            UI.CloseAllModals(); // Закрываем карту.
            Player.enabled = false; // Игрок не управляет персонажем во время ролика.
            Van.InputEnabled = false; // Фургон тоже не управляется вручную.
            Van.LaunchLocked = true; // Физика фургона отключается.
            Rigidbody rb = Van.GetComponent<Rigidbody>(); // Достаём Rigidbody.
            if (rb != null) { rb.isKinematic = true; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; } // Обездвиживаем.
            Transform vanT = Van.transform; // Трансформ фургона.
            Vector3 startPos = vanT.position; // Стартовая позиция для анимации.
            Vector3 up = Van.PlanetUp; // Нормаль планеты под фургоном.
            Camera cockpit = Van.CockpitCamera; // Камера из кабины.
            Vector3 camBase = cockpit.transform.localPosition; // Запоминаем базовую позицию камеры.
            UI.ShowTitle("ЗАПУСК ДВИГАТЕЛЕЙ", "Тяга 100% · все системы в норме", 2.2f); // Титр.
            UI.Toast("Двигатели запускаются…", 2f); // Сообщение.
            // 1) Короткая тряска на месте.
            float t = 0f; // Время.
            while (t < 1.4f) // 1,4 секунды.
            {
                t += Time.unscaledDeltaTime; // Накапливаем реальное время.
                cockpit.transform.localPosition = camBase + UnityEngine.Random.insideUnitSphere * 0.012f; // Тряска камеры.
                yield return null; // Ждём кадр.
            }
            // 2) Взлёт: поднимаем фургон вверх по нормали с ускорением; камера трясётся сильнее.
            float climbTime = 4.2f; // Длительность видимого взлёта.
            t = 0f; // Сброс времени.
            while (t < climbTime) // Пока взлетаем.
            {
                t += Time.unscaledDeltaTime; // Время.
                float k = Mathf.Clamp01(t / climbTime); // Прогресс 0..1.
                float h = Mathf.Pow(k, 2.2f) * 620f; // v1.13: высота взлёта 620 м — старт с вершины 2500 м над долиной.
                vanT.position = startPos + up * h; // Поднимаем фургон.
                vanT.RotateAround(vanT.position, Vector3.Cross(up, vanT.forward), 14f * Time.unscaledDeltaTime * k); // Лёгкий наклон вперёд.
                cockpit.transform.localPosition = camBase + UnityEngine.Random.insideUnitSphere * (0.01f + 0.03f * k); // Тряска усиливается.
                yield return null; // Ждём кадр.
            }
            // 3) Полёт: затемняем экран и перестраиваем планету, пока экран чёрный.
            UI.ShowTitle("ПОЛЁТ", NextPlanetName(), 2.5f); // Титр полёта.
            yield return UI.FadeTo(1f, 0.9f); // Уходим в затемнение.
            yield return new WaitForSecondsRealtime(0.5f); // Пауза «в космосе».
            // Восстанавливаем камеру и строим следующую экспедицию (это может занять время, экран чёрный).
            cockpit.transform.localPosition = camBase; // Камера на место.
            int nextSeed = unchecked(CurrentSeed * 1103515245 + 12345); // Новый сид из старого (детерминированно).
            if (nextSeed < 0) nextSeed = -nextSeed; // Положительный сид.
            BuildExpedition(nextSeed, ExpeditionIndex + 1); // Новая планета, дорога, чекпоинты, фургон и игрок на старте.
            yield return new WaitForSecondsRealtime(0.7f); // Небольшая пауза перед посадкой.
            // 4) Посадка: проявляем экран, игрок уже стоит у старта новой экспедиции.
            Player.enabled = true; // Возвращаем управление игроком.
            yield return UI.FadeTo(0f, 1.4f); // Плавно проявляем.
            _launching = false; // Разблокируем мир.
            UI.Toast("Посадка завершена. Новая экспедиция: дорога, чекпоинты и топливо на финальной площадке.", 4f); // Сообщение.
        }
    }
}
