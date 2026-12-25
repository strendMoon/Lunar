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
    }

    /// <summary>Почтомат с письмом: стоит на чекпоинте/ключевой стоянке, открывается по E, подсвечивается сканером.</summary>
    public class WorldMailbox
    {
        public Vector3 Pos; // Точка взаимодействия.
        public Transform Marker; // Маркер-«ромбик» для сканера.
        public float MarkerUntil; // До какого времени горит маркер.
        public string Title, Author, Body; // Текст письма.
        public int Index; // Порядковый номер почтомата на маршруте.
    }

    /// <summary>
    /// Точка входа прототипа: строит небо, планету, маршрут, чекпоинты, фургон, игрока и управляет перелётами.
    /// Сцена содержит только один объект с этим компонентом.
    /// </summary>
    public class WorldBootstrap : MonoBehaviour
    {
        [Header("Настройки прототипа")]
        public int startSeed = 1969; // Стартовый сид Луны.
        public float planetRadius = 2400f; // Радиус мини-планеты (ТЗ: 2400 м).
        public float routeLength = 1800f; // Длина большого маршрута экспедиции (1800 м).

        // --- Публичные ссылки ---
        public PlanetTerrain Planet { get; private set; } // Текущая планета.
        public PlayerRig Player { get; private set; } // Игрок.
        public VanRig Van { get; private set; } // Фургон.
        public GameUI UI { get; private set; } // Интерфейс.
        public Inventory Inventory { get; private set; } // Инвентарь.
        public CraftingSystem Crafting { get; private set; } // Система крафта и верстак в броневике.
        public int ExpeditionIndex { get; private set; } = 1; // Номер экспедиции (1 = Луна).
        public int CurrentSeed { get; private set; } // Сид текущей планеты.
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
        readonly List<WorldMailbox> _mailboxes = new List<WorldMailbox>(); // Почтоматы с письмами вдоль маршрута (на чекпоинтах/стоянках).
        public IReadOnlyList<WorldMailbox> Mailboxes => _mailboxes; // Публичный доступ (тесты/подсказки).
        public WorldQualityManager Quality { get; private set; } // Менеджер качества окружения (LOD/декор/свет/частицы/туман/постобработка).
        public StormAudio Storm { get; private set; } // Звуковые слои лунной бури и акустическая изоляция кабины (группа SFX).
        public Transform GeneratedRoot => _worldRoot; // Корень сгенерированного мира (для менеджера качества/тестов).
        readonly List<WorldPickup> _pickups = new List<WorldPickup>(); // Все предметы на планете.
        float _groundScanTimer; // Таймер сканера (чтобы не запускать чаще раза в 5 с).
        bool _launching; // Идёт ли взлёт/полёт (ввод заблокирован).
        // --- Планетарная буря и радиация ---
        public bool StormActive; // Идёт ли буря сейчас.
        public float StormIntensity; // 0..1 — плавная интенсивность бури (влияет на радиацию через открытые шторки).
        public const float StormWarningLead = 45f; // За сколько секунд до бури включается фаза предупреждения (в диапазоне 30–60 с).
        public const float StormDuration = 18f; // Длительность бури, сек.
        public const float StormCalmAfter = 15f; // Спокойное окно после бури до начала предупреждения, сек.
        float _expeditionTime; // Время с начала экспедиции (для расписания бурь).
        float _nextStormAt = 55f; // Когда начнётся следующая буря (сек): 10 с покоя + 45 с предупреждения.
        public float ExpeditionTime => _expeditionTime; // Время экспедиции (для датчика погоды/тестов).
        public float SecondsUntilStorm => Mathf.Max(0f, _nextStormAt - _expeditionTime); // Секунд до начала бури.
        public float StormTimeLeft => Mathf.Max(0f, _stormTimeLeft); // Секунд до конца активной бури.
        public bool StormWarning => !StormActive && _nextStormAt > _expeditionTime && (_nextStormAt - _expeditionTime) <= StormWarningLead; // Идёт фаза предупреждения (за 30–60 с до бури).
        public int StormPhase => StormActive ? 2 : (StormWarning ? 1 : 0); // 0 — ясно, 1 — предупреждение, 2 — буря.
        float _stormTimeLeft; // Сколько секунд осталось текущей буре.
        bool _stormWarned; // Предупреждение за 5 секунд уже показано.
        Light _sunLight; // Солнце (меняем оттенок во время бури).
        Color _baseSunColor = new Color(1f, 0.94f, 0.84f); // Базовый цвет солнца.
        Color _baseAmbientColor = new Color(0.21f, 0.23f, 0.28f); // Базовый окружающий свет.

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
        void Start()
        {
            routeLength = 1800f; // Большая карта: протяжённый маршрут 1800 м (перекрываем старое сериализованное значение сцены).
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
            BuildExpedition(startSeed, 1); // Первая экспедиция на Луну.
            Crafting = gameObject.AddComponent<CraftingSystem>(); // Система крафта: ScriptableObject-рецепты, окно верстака, звук сборки.
            Crafting.Initialize(this, Inventory, UI, Van); // Привязываем к инвентарю, UI и верстаку броневика (после создания фургона).
            Quality = gameObject.AddComponent<WorldQualityManager>(); // Менеджер качества окружения: LOD рельефа/декора, окклюзия, огни, частицы, туман, постобработка.
            Quality.Initialize(this); // Подключаем к настройкам графики (Ультра/Высокие/Средние/Низкие) и текущему миру.
            Storm = gameObject.AddComponent<StormAudio>(); // Звук лунной бури: ветер предупреждения, рёв, свист пыли, песок по обшивке + LowPass в кабине.
            Storm.Initialize(this); // Создаёт 4 слоя (группа SFX) с фильтрами низких частот.
            PauseMenu.Create(this); // Меню паузы по Esc.
            // Если пришли из главного меню кнопкой «Продолжить» — загружаем сохранение хоста.
            if (GameSession.LoadOnStart) // Флаг выставлен в GameSession.ContinueGame().
            {
                GameSession.LoadOnStart = false; // Сбрасываем, чтобы новые запуски не грузили сейв.
                if (SaveSystem.TryLoad(out SaveData loaded, GameSession.PendingSlot)) ApplySaveData(loaded); // Применяем сейв.
                else UI.Toast("Сохранение не найдено или повреждено — начата новая экспедиция", 5f); // Понятное сообщение.
            }
        }

        // Создаёт небо: скайбокс со звёздами, Землю, несколько планет, направленный свет и «earthshine».
        void BuildSky()
        {
            if (_skyRoot == null)
            {
                _skyRoot = new GameObject("Sky").transform; // Контейнер неба.
                _skyRoot.SetParent(transform, false); // Дочерний мира.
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
                sky.SetFloat("_Exposure", 1.35f); // Яркость звёзд.
                RenderSettings.skybox = sky; // Назначаем скайбокс сцене.
            }
            RenderSettings.fog = false; // В вакууме тумана нет.
            RenderSettings.ambientMode = AmbientMode.Flat; // Плоский ambient.
            _baseAmbientColor = new Color(0.19f, 0.17f, 0.31f); // Фантазийный фиолетово-синий заполняющий свет.
            RenderSettings.ambientLight = _baseAmbientColor; // Контрастные тени с сиреневым оттенком.
            // --- Солнце: направленный свет + видимый диск ---
            // Плоская Луна: старт смотрит вдоль +Z, справа +X, сверху +Y (без сферического базиса).
            // Солнце — справа-сверху по курсу, чтобы стартовая площадка была ярко освещена тёплым светом.
            Vector3 sunDir = new Vector3(0.60f, 0.50f, 0.35f).normalized;
            GameObject sunGo = new GameObject("SunLight"); // Объект солнца.
            sunGo.transform.SetParent(_skyRoot, false); // В небо.
            sunGo.transform.rotation = Quaternion.LookRotation(-sunDir, Vector3.up); // Свет светит от Солнца к планете.
            Light sun = sunGo.AddComponent<Light>(); // Компонент света.
            sun.type = LightType.Directional; // Направленный свет.
            sun.color = new Color(1f, 0.90f, 0.86f); // Тёплый розовато-белый солнечный свет.
            _sunLight = sun; _baseSunColor = sun.color; // Запоминаем солнце и его базовый цвет.
            sun.intensity = 1.95f; // Яркость для контрастных теней.
            sun.shadows = LightShadows.Soft; // Мягкие тени.
            sun.shadowStrength = 0.85f; // Сила теней.
            Material sunMat = RuntimeKit.Lit("SunMat", new Color(1f, 0.9f, 0.65f), 0f, 0.1f, new Color(3f, 2.4f, 1.4f)); // Светящийся материал диска.
            GameObject sunDisc = RuntimeKit.Primitive(PrimitiveType.Sphere, "SunDisc", _skyRoot, sunDir * 12500f, Vector3.one * 520f, sunMat, 0, false); // Диск Солнца (радиус ~260 м на 12,5 км).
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
            fillGo.transform.SetParent(_skyRoot, false); // В небо.
            fillGo.transform.rotation = Quaternion.LookRotation(-earthDir, Vector3.up); // Свет от Земли.
            Light fill = fillGo.AddComponent<Light>(); // Компонент.
            fill.type = LightType.Directional; // Направленный.
            fill.color = new Color(0.55f, 0.45f, 1.0f); // Сиренево-синяя подсветка ночной стороны.
            fill.intensity = 0.36f; // Мягкое фантазийное заполнение.
            fill.shadows = LightShadows.None; // Без теней.
            // Направление взгляда игрока при старте будет вдоль дороги; Земля специально размещена в той же части неба.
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
            // --- Цветные туманности на горизонте (мягкие светящиеся полотна) ---
            AddNebula("NebulaMagenta", new Vector3(-0.55f, 0.13f, 0.82f), 11500f, 5600f, new Color(0.95f, 0.30f, 0.72f), CurrentSeed + 11); // Розово-пурпурная слева.
            AddNebula("NebulaCyan", new Vector3(0.66f, 0.09f, 0.75f), 11200f, 4800f, new Color(0.25f, 0.80f, 0.95f), CurrentSeed + 37); // Бирюзовая справа.
            AddNebula("NebulaViolet", new Vector3(0.06f, 0.08f, 0.99f), 12000f, 6500f, new Color(0.55f, 0.36f, 1.0f), CurrentSeed + 73); // Фиолетовая по центру.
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

        // Мягкая цветная туманность: квадрат с процедурной радиальной текстурой, обращённый к началу координат.
        void AddNebula(string name, Vector3 dir, float distance, float size, Color color, int seed)
        {
            dir.Normalize(); // Единичное направление.
            const int n = 128; // Размер текстуры туманности.
            Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = name + "_Tex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }; // Текстура.
            Color[] px = new Color[n * n]; // Пиксели.
            for (int y = 0; y < n; y++) // По Y.
            {
                for (int x = 0; x < n; x++) // По X.
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f; // Координаты -1..1.
                    float r = Mathf.Sqrt(u * u + v * v); // Радиус.
                    float fall = Mathf.Clamp01(1f - r); // Радиальное затухание.
                    float cloud = LunarMath.Fbm(new Vector3((u + 1f) * 1.8f, (v + 1f) * 1.8f, seed * 0.017f), seed, 4, 1f, 2.05f, 0.55f); // Клочковатость.
                    float alpha = Mathf.Pow(fall, 2.1f) * Mathf.Clamp01(0.35f + cloud * 0.9f); // Прозрачность.
                    Color c = color * (0.65f + cloud * 0.55f); c.a = alpha * 0.85f; // Цвет с вариацией яркости.
                    px[y * n + x] = c; // Пишем.
                }
            }
            tex.SetPixels(px); tex.Apply(); // Применяем.
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); if (unlit == null) unlit = Shader.Find("Sprites/Default"); // Шейдер.
            Material mat = new Material(unlit) { name = name + "_Mat" }; // Материал.
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex); // Текстура URP.
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex); // Запасное свойство.
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white); // Белый множитель.
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f); // Прозрачный.
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f); // Alpha.
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); // Источник.
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha); // Цель.
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f); // Без записи глубины.
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); mat.SetOverrideTag("RenderType", "Transparent"); mat.renderQueue = 2850; // Прозрачная очередь (за планетами).
            mat.SetShaderPassEnabled("DepthOnly", false); mat.SetShaderPassEnabled("DepthNormals", false); // Без depth-проходов.
            Mesh mesh = new Mesh { name = name + "_Quad" }; // Квадрат.
            float h = size * 0.5f; // Половина размера.
            mesh.vertices = new[] { new Vector3(-h, -h, 0f), new Vector3(h, -h, 0f), new Vector3(-h, h, 0f), new Vector3(h, h, 0f) }; // Углы.
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) }; // UV.
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 }; // Лицевая сторона к камере.
            mesh.RecalculateBounds(); // Границы.
            GameObject go = RuntimeKit.MeshObject(name, _skyRoot, mesh, mat, 0, false); // Объект.
            go.transform.position = dir * distance; // На небесной сфере.
            go.transform.rotation = Quaternion.LookRotation(dir, Vector3.up); // Лицом к началу координат.
            Renderer rend = go.GetComponent<Renderer>(); if (rend != null) { rend.shadowCastingMode = ShadowCastingMode.Off; rend.receiveShadows = false; } // Без теней.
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
            ExpeditionIndex = index; // Номер экспедиции.
            CurrentSeed = seed; // Сид.
            ResetStorm(); // На новой планете буря ещё не началась.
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
            Planet = new PlanetTerrain(_worldRoot, seed, planetRadius, _terrainMat, _roadMat, routeLength); // Большая плоская Луна: маршрут 1800 м, плато, каньоны, гребни, кратеры.
            _pickups.Clear(); // Чистим список предметов.
            _mailboxes.Clear(); // Чистим почтоматы.
            _checkpointArc.Clear(); _checkpointPos.Clear(); _checkpointTops.Clear(); _checkpointOn.Clear(); // Чистим чекпоинты.
            _lastCheckpoint = 0; // Сбрасываем прогресс.
            // --- Дорога, площадки, разметка, вехи ---
            BuildRoadAndPads(); // Дорога и стартовая/финальная площадки.
            BuildStartSiteAndFootprints(); // Лендер «Орёл», флаг, следы, декор.
            BuildCheckpoints(); // Семь последовательных чекпоинтов (старт, 5 промежуточных, финиш).
            BuildRoadsideBeacons(); // Пары вех вдоль дороги.
            BuildSatelliteAndCapsule(); // Обломок спутника и сеть почтоматов с письмами на чекпоинтах.
            BuildPickups(); // Ресурсы строго вдоль дороги (трасса, обочины, стоянки, чекпоинты).
            BuildSceneryProps(); // Камни, ровер, генератор (Kenney).
            BuildFantasyProps(); // Светящиеся кристаллы, необычные скалы-шпили и монолиты вдоль трассы.
            BuildAlienFlora(); // Инопланетная флора вдоль обочин (чистый визуал: плотность/дальность зависят от качества, коллайдеров нет).
            // --- Ставим фургон и игрока ---
            int finalIdx = Planet.RoutePoints.Length - 1; // Индекс финальной точки.
            Vector3 padP = Planet.RoutePoints[finalIdx]; // Точка финиша в плане.
            _padCenter = new Vector3(padP.x, Planet.RouteRadii[finalIdx] + 0.14f, padP.z); // Центр финальной площадки на плоской Луне.
            _padUp = Vector3.up; // Нормаль плоскости.
            Vector3 startP = Planet.RoutePoints[0]; // Старт в плане.
            Vector3 startPos = new Vector3(startP.x, Planet.RouteRadii[0] + 0.08f, startP.z); // Стартовая точка на дороге.
            Vector3 fwdStart = RoadForwardAt(3f); // Направление дороги на старте.
            // Фургон паркуем на правой обочине в 14 метрах от старта (смещение 4,3 м вправо от дороги).
            Vector3 vanGround = Planet.RoutePointAt(14f, 4.3f); // Точка на грунте справа от дороги.
            Vector3 vanPos = vanGround + Vector3.up * 0.12f; // Чуть выше грунта.
            Vector3 vanDir = Vector3.up; // Верх фургона — мировая вертикаль.
            Vector3 vanFwd = RoadForwardAt(16f); // Смотрит вдоль дороги.
            if (Van == null) // Первый запуск — создаём фургон.
            {
                Van = VanRig.Create(_actorsRoot, this, vanPos, vanDir, vanFwd); // Создаём.
            }
            else // Перелёт — переносим существующий.
            {
                Van.Teleport(vanPos, vanDir, vanFwd); // Ставим в новую точку.
                Van.FuelLoaded = false; // Бак пуст после перелёта.
            }
            Van.FuelLoaded = false; // На новой планете топливо нужно добыть заново.
            Van.TrySetSideDoor(true); // Дверь закрыта.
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
            UI.ShowTitle($"ЭКСПЕДИЦИЯ {index}", PlanetNames[Mathf.Clamp(index - 1, 0, PlanetNames.Length - 1)], 3.5f); // Титр планеты.
            UI.Toast("Следуйте по колее и вехам к финальной площадке. На финальном чекпоинте — топливо для перелёта.", 5f); // Стартовая подсказка.
            if (Quality != null) Quality.OnWorldRebuilt(_worldRoot); // После перелёта/пересоздания мира заново регистрируем декор и применяем пресет качества.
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
            // --- Дорога: лента-меш вдоль маршрута (по две вершины на точку) ---
            int n = Planet.RoutePoints.Length; // Число точек маршрута.
            Vector3[] verts = new Vector3[n * 2]; // Левая и правая кромки.
            Vector3[] norms = new Vector3[n * 2]; // Нормали вверх.
            float half = 2.45f; // Половина ширины полотна (дорога ~4,9 м).
            for (int k = 0; k < n; k++) // По точкам.
            {
                float s = k * 4f; // Расстояние от старта.
                Vector3 up = Vector3.up; // Нормаль плоскости.
                Vector3 fwd = RoadForwardAt(s); // Вперёд.
                Vector3 right = Vector3.Cross(up, fwd).normalized; // Вправо.
                Vector3 center = Planet.RouteWorldAt(s, 0.12f); // Центр полотна чуть выше выровненного рельефа (запас от LOD-сетки).
                verts[k * 2] = center - right * half; // Левая кромка.
                verts[k * 2 + 1] = center + right * half; // Правая кромка.
                norms[k * 2] = up; norms[k * 2 + 1] = up; // Нормали вверх.
            }
            int[] tris = new int[(n - 1) * 12]; // Два треугольника в одну сторону + два в обратную (двусторонняя лента).
            int t = 0; // Курсор.
            for (int k = 0; k < n - 1; k++) // По сегментам.
            {
                int a = k * 2, b = a + 1, c = a + 2, d = a + 3; // Четыре вершины.
                tris[t++] = a; tris[t++] = c; tris[t++] = b; tris[t++] = b; tris[t++] = c; tris[t++] = d; // Лицевая сторона.
                tris[t++] = a; tris[t++] = b; tris[t++] = c; tris[t++] = b; tris[t++] = d; tris[t++] = c; // Обратная сторона.
            }
            Mesh road = new Mesh { name = "RoadRibbon" }; // Меш дороги.
            road.vertices = verts; road.normals = norms; road.triangles = tris; road.RecalculateBounds(); // Заполняем.
            RuntimeKit.MeshObject("Road", _worldRoot, road, _roadMat, Layers.Terrain, false); // Создаём объект (без коллайдера: едем по рельефу под ним).
            // --- Прерывистая осевая разметка (светящиеся ледяные штрихи) ---
            Material dashMat = RuntimeKit.Lit("RoadDash", new Color(0.55f, 0.85f, 1f), 0f, 0.3f, new Color(0.22f, 0.5f, 0.68f)); // Холодные светящиеся штрихи.
            for (float s = 6f; s < Planet.RouteActualLength - 5f; s += 10f) // Каждые 10 м.
            {
                Vector3 p = Planet.RouteWorldAt(s, 0.131f); // Чуть выше полотна.
                Vector3 f = RoadForwardAt(s); // Вдоль дороги.
                Transform dash = RuntimeKit.Child("RoadDash", _worldRoot, p, Quaternion.LookRotation(f, Vector3.up)); // Фрейм штриха.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Stripe", dash, Vector3.zero, new Vector3(0.16f, 0.012f, 2.4f), dashMat, Layers.Terrain, false); // Штрих.
            }
            // --- Стартовая площадка ---
            Vector3 startUp = Vector3.up; // Нормаль старта.
            Vector3 sP = Planet.RoutePoints[0]; // Старт в плане.
            Vector3 startPos = new Vector3(sP.x, Planet.RouteRadii[0] + 0.11f, sP.z); // Центр стартовой площадки.
            Transform startPad = RuntimeKit.Child("StartPad", _worldRoot, startPos, Quaternion.LookRotation(RoadForwardAt(1f), startUp)); // Фрейм площадки.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PadBase", startPad, Vector3.zero, new Vector3(16f, 0.05f, 16f), RuntimeKit.Lit("PadMat", new Color(0.13f, 0.15f, 0.19f), 0.25f, 0.32f), Layers.Terrain, false); // Тёмный базальт (радиус 8 м).
            BuildPadRing(startPad, 5.8f, 20, 0.065f); // Ледяная пунктирная кольцевая разметка.
            AddMetalPlatformTrigger(startPad, 15f, 0.08f); // Металлическая площадка: шаги по ней звучат как по металлу.
            // --- Финальная площадка ---
            int last = n - 1; // Последняя точка.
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

        // Создаёт маяки-чекпоинты вдоль маршрута.
        void BuildCheckpoints()
        {
            float[] fractions = { 0f, 0.16f, 0.32f, 0.48f, 0.64f, 0.80f, 1f }; // Семь последовательных чекпоинтов: старт, пять промежуточных, финиш.
            Material metal = RuntimeKit.Lit("CheckpointMetal", new Color(0.28f, 0.30f, 0.34f), 0.5f, 0.35f); // Металл маяка.
            Material dark = RuntimeKit.Lit("CheckpointDark", new Color(0.10f, 0.11f, 0.13f), 0.2f, 0.25f); // Тёмное основание.
            for (int i = 0; i < fractions.Length; i++) // По чекпоинтам.
            {
                float s = fractions[i] * (Planet.RouteActualLength - 2f); // Чуть не доходя до самого края.
                if (i == fractions.Length - 1) s = Planet.RouteActualLength - 1f; // Финиш — на площадке.
                float lateral = i == 0 ? -6.5f : 5.0f; // Стартовый маяк слева, остальные справа.
                if (i == fractions.Length - 1) lateral = 7.5f; // Финальный — сбоку от площадки.
                Vector3 dir = RouteOffsetDir(s, lateral); // Направление сбоку от дороги.
                Transform frame = MakeSurfaceFrame($"Checkpoint_{i}", dir, RoadForwardAt(s), _worldRoot); // Фрейм на поверхности.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Base", frame, new Vector3(0f, 0.15f, 0f), new Vector3(1.3f, 0.15f, 1.3f), dark, Layers.Prop, false); // Основание.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Mast", frame, new Vector3(0f, 1.9f, 0f), new Vector3(0.32f, 1.9f, 0.32f), metal, Layers.Prop, false); // Мачта.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Panel", frame, new Vector3(0f, 2.3f, 0.02f), new Vector3(1.0f, 0.55f, 0.05f), dark, Layers.Prop, false); // Панель-табло.
                RuntimeKit.Primitive(PrimitiveType.Cube, "PanelGlow", frame, new Vector3(0f, 2.3f, -0.02f), new Vector3(0.82f, 0.36f, 0.025f), RuntimeKit.Lit("CheckpointPanel", new Color(0.30f, 0.70f, 0.88f), 0f, 0.2f, new Color(0.3f, 0.85f, 1.15f)), Layers.Prop, false); // Светящаяся вставка.
                Material topMat = new Material(RuntimeKit.Lit("CheckpointTop", new Color(0.95f, 0.80f, 0.28f), 0f, 0.25f, new Color(2.0f, 1.35f, 0.35f))); // Уникальный материал верхушки (оранжевый).
                GameObject top = RuntimeKit.Primitive(PrimitiveType.Cube, "BeaconTop", frame, new Vector3(0f, 4.05f, 0f), new Vector3(0.55f, 0.55f, 0.55f), topMat, Layers.Prop, false, 0.25f, new Vector3(45f, 45f, 0f)); // Верхний ромб-маяк.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Antenna", frame, new Vector3(0f, 4.8f, 0f), new Vector3(0.05f, 0.55f, 0.05f), metal, Layers.Prop, false); // Антенна.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "FlagStick", frame, new Vector3(0.5f, 2.9f, 0f), new Vector3(0.04f, 0.7f, 0.04f), metal, Layers.Prop, false, 0.25f, new Vector3(0f, 0f, -12f)); // Флажок.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Flag", frame, new Vector3(0.78f, 3.35f, 0f), new Vector3(0.55f, 0.32f, 0.025f), RuntimeKit.Lit("FlagWhite", new Color(0.86f, 0.91f, 0.95f), 0f, 0.2f), Layers.Prop, false); // Полотнище.
                AddDecorLight(frame, "CheckpointLight", new Vector3(0f, 2.7f, -0.7f), new Color(0.55f, 0.86f, 1f), 1.1f, 7.5f); // Декоративная подсветка маяка (вкл. на Средних/Высоких/Ультра, на Низких — только emission).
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
        }

        // Активирует чекпоинт: меняет цвет верхушки, обновляет цель, показывает сообщение.
        void ActivateCheckpoint(int index, bool silent = false)
        {
            if (index < 0 || index >= _checkpointOn.Count || _checkpointOn[index]) return; // Уже активен или неверный индекс.
            _checkpointOn[index] = true; // Помечаем.
            if (index >= _lastCheckpoint) _lastCheckpoint = index; // Запоминаем последний.
            if (index < _checkpointTops.Count) _checkpointTops[index].sharedMaterial = RuntimeKit.Lit("CheckpointActive", new Color(0.3f, 0.9f, 0.45f), 0f, 0.25f, new Color(0.4f, 2.2f, 0.6f)); // Зелёный свет.
            if (!silent) UI.Toast($"Чекпоинт {index + 1}/{_checkpointOn.Count} активирован. {(index == _checkpointOn.Count - 1 ? "Финиш: заправьте фургон у терминала." : "Дорога ведёт дальше.")}", 4f); // Сообщение.
        }

        // Ставит пары светящихся вех вдоль дороги каждые 36 м.
        void BuildRoadsideBeacons()
        {
            Material post = RuntimeKit.Lit("BeaconPost", new Color(0.16f, 0.17f, 0.20f), 0.3f, 0.3f); // Тёмный столбик.
            Material glow = RuntimeKit.Lit("BeaconGlow", new Color(0.45f, 0.85f, 1f), 0f, 0.25f, new Color(0.4f, 1.0f, 1.4f)); // Оранжевый огонёк.
            for (float s = 20f; s < Planet.RouteActualLength - 16f; s += 36f) // Шаг 36 м.
            {
                for (int side = -1; side <= 1; side += 2) // Левая и правая сторона.
                {
                    Vector3 dir = RouteOffsetDir(s, side * 3.5f); // Направление сбоку от дороги.
                    Transform frame = MakeSurfaceFrame($"Beacon_{s:0}_{side}", dir, RoadForwardAt(s), _worldRoot); // На поверхности.
                    AddDecorTag(frame.gameObject, 1, 0.8f, 1f); // Вехи — крупный статичный декор (дальность зависит от пресета).
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Post", frame, new Vector3(0f, 0.55f, 0f), new Vector3(0.08f, 1.1f, 0.08f), post, Layers.Prop, false); // Столбик.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Reflector", frame, new Vector3(0f, 1.16f, 0f), new Vector3(0.15f, 0.15f, 0.15f), glow, Layers.Prop, false, 0.25f, new Vector3(45f, 45f, 0f)); // Отражатель-ромбик.
                }
            }
        }

        // Создаёт обломок спутника (декоративная стоянка) и сеть почтоматов с письмами на каждом чекпоинте/ключевой стоянке.
        void BuildSatelliteAndCapsule()
        {
            float s = Planet.RouteActualLength * 0.50f; // Ключевая стоянка около середины пути (рядом с чекпоинтом 4).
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
                ("П-06. «Маяк на гребне»", "Автоматический ретранслятор «Луна-Почта-3»",
                 "До финишного плато осталось немного. Впереди — последний подъём и три поворота, а дальше площадка, где пахнет горячим железом и озоном.\n\nМы поставили здесь почтомат, чтобы даже в самый долгий рейс кто-то мог сказать: «Я доехал». Если ты дочитал до этой строки — считай, что сказал.\n\nПроверь топливо, закрой все бронешторки, если начинается буря, и не забудь забрать письмо с собой."),
                ("П-07. «До встречи на финише»", "Штаб экспедиции",
                 "Финишное плато. Дальше — только звёзды, орбитальная карта и следующий мир.\n\nОглянись назад: за спиной остался весь путь — стартовое плато, два серпантина, каньоны, кристальные поля и семь почтоматов. Каждый из них ждал именно тебя.\n\nЗаправь орбитальный модуль у терминала, сядь за руль, нажми M и выбери следующий маршрут. Луна отпускает только тех, кто доехал до конца. Хорошей дороги!")
            };
            // Боковое смещение почтоматов: на старте — справа от дороги, на промежуточных — слева (напротив маяка чекпоинта), на финише — слева на площадке.
            float[] laterals = { 5.4f, -5.4f, -5.4f, -5.4f, -5.4f, -5.4f, -5.0f };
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

        // Создаёт подбираемые ресурсы строго вдоль трассы: на дороге/кромке, на обочинах (в радиусе до 11,5 м от оси), у чекпоинтов и стоянок.
        // В пустоши и глухие кратеры ресурсы не расставляются: |lateral| <= 11.5 м (в пределах 15 м от полотна), каждые ~30 м пути.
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
                ("metal_scrap", "Металлолом", 3, 60, true), ("ice", "Лёд", 2, 60, true), ("planks", "Доска", 1, 1, false),
                ("electronics", "Электроника", 1, 60, true), ("metal_scrap", "Металлолом", 4, 60, true), ("ice", "Лёд", 3, 60, true),
                ("polymer", "Полимеры", 2, 60, true), ("planks", "Доска", 1, 1, false), ("crystal", "Кристалл", 1, 1, true),
                ("electronics", "Электроника", 2, 60, true), ("metal_scrap", "Металлолом", 5, 60, true), ("ice", "Лёд", 2, 60, true),
                ("polymer", "Полимеры", 3, 60, true), ("crystal", "Кристалл", 1, 1, true)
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
            int idx = 0; // Номер ресурса.
            float L = Planet.RouteActualLength; // Длина трассы.
            // 1) Основная лента ресурсов вдоль всей дороги каждые ~30 м.
            for (float s0 = 28f; s0 < L - 16f; s0 += 30f) // По всей длине маршрута.
            {
                var d = types[idx % types.Length]; // Тип ресурса.
                float r1 = LunarMath.Next01(ref st), r2 = LunarMath.Next01(ref st); // Случайные числа.
                float side = (idx % 2 == 0) ? 1f : -1f; // Чередуем сторону обочины.
                float lat; // Боковое смещение от оси дороги (в метрах).
                int mode = idx % 7; // Режим размещения.
                if (mode == 0) lat = side * Mathf.Lerp(0.85f, 1.85f, r1); // Прямо на дорожном полотне/кромке.
                else if (mode == 3 || mode == 5) lat = side * Mathf.Lerp(3.6f, 8.6f, r1); // Обочина.
                else lat = side * Mathf.Lerp(5.2f, 11.2f, r1); // Обочина/у камней, но не дальше 11,2 м от оси.
                float s = s0 + (r2 - 0.5f) * 6f; // Небольшой разброс вдоль дороги.
                s = Mathf.Clamp(s, 14f, L - 12f); // Не у самой площадки старта/финиша.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                if (Occupied(ground, 2.1f)) // Место занято — пробуем противоположную обочину/сдвиг.
                {
                    ground = RouteOffsetDir(Mathf.Clamp(s + 5f, 14f, L - 12f), -lat * 0.85f); // Альтернатива.
                    if (Occupied(ground, 2.1f)) { idx++; continue; } // Всё равно занято — пропускаем.
                }
                SpawnPickup(ground, d.id, d.name, d.count, d.maxStack, d.res, RoadForwardAt(s), idx, metal, ice, board, chip, crystal, polymer, markerMat); // Создаём визуал и запись.
                idx++; // Следующий.
            }
            // 2) Дополнительно по одному ресурсу на обочине возле каждого чекпоинта/почтомата (ключевые стоянки).
            for (int c = 0; c < _checkpointArc.Count; c++) // По чекпоинтам.
            {
                var d = types[(idx + c * 3) % types.Length]; // Тип ресурса.
                float s = Mathf.Clamp(_checkpointArc[c] + 6.5f, 12f, L - 12f); // Чуть дальше чекпоинта.
                float lat = (c % 2 == 0 ? 1f : -1f) * Mathf.Lerp(6.5f, 9.2f, LunarMath.Next01(ref st)); // На обочине в 6,5–9,2 м от оси.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                if (Occupied(ground, 2.2f)) ground = RouteOffsetDir(Mathf.Clamp(s + 4f, 12f, L - 12f), -lat); // Пробуем другую сторону.
                if (Occupied(ground, 2.2f)) continue; // Занято — пропускаем.
                SpawnPickup(ground, d.id, d.name, d.count, d.maxStack, d.res, RoadForwardAt(s), idx, metal, ice, board, chip, crystal, polymer, markerMat); // Создаём.
                idx++; // Следующий.
            }
            // 3) Светящиеся друзы кристаллов на камнях/обочинах вдоль всего маршрута — topливо для заправки баллона кислорода.
            int crystalIdx = 0; // Номер друзы.
            for (float s0 = 46f; s0 < L - 20f; s0 += 64f) // Каждые ~64 м.
            {
                crystalIdx++; // Следующая друза.
                float r = LunarMath.Next01(ref st); // Случайное смещение.
                float side = (crystalIdx % 2 == 0) ? 1f : -1f; // Чередуем обочины.
                float lat = side * Mathf.Lerp(4.8f, 9.0f, r); // У обочины/камней, но не дальше 9 м от оси.
                float s = Mathf.Clamp(s0 + (LunarMath.Next01(ref st) - 0.5f) * 8f, 16f, L - 12f); // Небольшой разброс вдоль дороги.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                if (Occupied(ground, 2.3f)) // Занято почтоматом/маяком/другим ресурсом — пробуем другую сторону.
                {
                    ground = RouteOffsetDir(Mathf.Clamp(s + 5f, 16f, L - 12f), -lat * 0.85f); // Альтернатива.
                    if (Occupied(ground, 2.3f)) continue; // Всё равно занято — пропускаем.
                }
                SpawnPickup(ground, "crystal", "Кристалл", 1, 60, true, RoadForwardAt(s), idx, metal, ice, board, chip, crystal, polymer, markerMat); // Создаём светящуюся друзу.
                idx++; // Следующий.
            }
        }

        // Создаёт визуал одного ресурса (существующие префабы-примитивы: металл, лёд, доски, электроника, кристалл, полимеры) и добавляет его в _pickups.
        void SpawnPickup(Vector3 ground, string id, string name, int count, int maxStack, bool res, Vector3 forward, int idx,
            Material metal, Material ice, Material board, Material chip, Material crystal, Material polymer, Material markerMat)
        {
            Transform frame = MakeSurfaceFrame($"Pickup_{id}_{idx}", ground, forward, _worldRoot); // Фрейм на земле.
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
            Transform marker = RuntimeKit.Child("ScannerMarker", frame, new Vector3(0f, 1.25f, 0f)); // Маркер для сканера.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Diamond", marker, Vector3.zero, new Vector3(0.16f, 0.16f, 0.16f), markerMat, Layers.Prop, false, 0.3f, new Vector3(45f, 45f, 0f)); // Ромбик.
            marker.gameObject.SetActive(false); // Скрыт до сканера.
            _pickups.Add(new WorldPickup { Go = visual, Id = id, Name = name, Count = count, MaxStack = maxStack, Resource = res, Pos = frame.position + frame.up * 0.6f, Marker = marker, Taken = false }); // Запоминаем.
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
                AddDecorTag(frame.gameObject, 0, 1f, 1f); // Камень — мелкий декор (дистанция отрисовки зависит от качества).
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
                AddDecorTag(frame.gameObject, 0, 1.3f, 1f); // Стартовые камни — мелкий декор с чуть большей дистанцией.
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

        // Фантазийное окружение вдоль трассы: светящиеся кристальные поля, скалы-шпили и тёмные монолиты с рунами.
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
                if (NearCheckpointArc(s, 8f)) continue; // Не мешаем стоянкам.
                float side = (ci % 2 == 0) ? 1f : -1f; // Сторона.
                float lat = side * Mathf.Lerp(11.5f, 24f, LunarMath.Next01(ref st)); // Боковое смещение.
                Vector3 ground = RouteOffsetDir(s, lat); // Точка на грунте.
                Transform frame = MakeSurfaceFrame($"CrystalField_{ci}", ground, RoadForwardAt(s), _worldRoot); // Фрейм поля.
                AddDecorTag(frame.gameObject, 1, 1.0f, 1f, new[] { "ShardSmallA", "ShardSmallB" }); // Крупный декор; на упрощённом LOD мелкие шарды скрываются.
                AddSolidSphere(frame, new Vector3(0f, 0.9f, 0f), 2.3f); // Простой сферический коллайдер кристального поля.
                int colorIdx = (ci + CurrentSeed) & 3; // Индекс цвета поля.
                Material cm = crystalMats[colorIdx]; // Цвет кристаллов поля.
                Color[] lightColors = { new Color(0.35f, 0.90f, 1f), new Color(0.65f, 0.45f, 1f), new Color(1f, 0.45f, 0.80f), new Color(1f, 0.75f, 0.35f) }; // Цвета точечной подсветки (совпадают с кристаллами).
                AddDecorLight(frame, (ci % 2 == 1) ? "CrystalLight" : "CrystalLightMinor", new Vector3(0f, 1.9f, 0f), lightColors[colorIdx], 1.5f, 8.5f); // Крупные кристаллы светят на High/Ultra; ключевые — и на Medium; на Low только emission.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "Mound", frame, new Vector3(0f, 0.12f, 0f), new Vector3(2.4f, 0.7f, 2.0f), baseRock, Layers.Prop, false, 0.25f, new Vector3(0f, ci * 37f, 0f)); // Каменный холм-основание.
                int shards = 4 + (int)(LunarMath.Next01(ref st) * 3f); // 4–6 светящихся шардов.
                for (int k = 0; k < shards; k++) // Шарды кристаллов.
                {
                    float h = Mathf.Lerp(1.1f, 2.9f, LunarMath.Next01(ref st)); // Высота шарда.
                    float w = Mathf.Lerp(0.28f, 0.56f, LunarMath.Next01(ref st)); // Толщина.
                    float ang = k * Mathf.PI * 2f / shards + LunarMath.Next01(ref st) * 0.7f; // Направление от центра.
                    float rad = Mathf.Lerp(0.15f, 0.85f, LunarMath.Next01(ref st)); // Отступ от центра.
                    Vector3 lp = new Vector3(Mathf.Cos(ang) * rad, h * 0.42f, Mathf.Sin(ang) * rad); // Позиция.
                    Vector3 eul = new Vector3(Mathf.Lerp(-24f, 24f, LunarMath.Next01(ref st)), LunarMath.Next01(ref st) * 360f, Mathf.Lerp(-24f, 24f, LunarMath.Next01(ref st))); // Наклон.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Shard" + k, frame, lp, new Vector3(w, h, w), cm, Layers.Prop, false, 0.55f, eul); // Светящийся кристалл.
                }
                if (ci % 3 == 0) // Иногда рядом маленькая россыпь другого цвета.
                {
                    Material cm2 = crystalMats[(ci + 2 + CurrentSeed) & 3]; // Второй цвет.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "ShardSmallA", frame, new Vector3(-1.2f, 0.35f, 0.6f), new Vector3(0.3f, 1.0f, 0.3f), cm2, Layers.Prop, false, 0.5f, new Vector3(14f, 25f, -18f)); // Малый кристалл.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "ShardSmallB", frame, new Vector3(1.1f, 0.28f, -0.7f), new Vector3(0.26f, 0.8f, 0.26f), cm2, Layers.Prop, false, 0.5f, new Vector3(-10f, 60f, 20f)); // Малый кристалл.
                }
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

        // Простой примитивный коллайдер-коробка на статичном объекте (вместо тяжёлого MeshCollider; одинаков на всех пресетах качества).
        void AddSolidBox(Transform frame, Vector3 center, Vector3 size)
        {
            BoxCollider bc = frame.gameObject.AddComponent<BoxCollider>(); bc.center = center; bc.size = size; // Коробка по габаритам объекта.
        }

        // Простой примитивный коллайдер-сфера на статичном объекте (камни, кристальные поля).
        void AddSolidSphere(Transform frame, Vector3 center, float radius)
        {
            SphereCollider sc = frame.gameObject.AddComponent<SphereCollider>(); sc.center = center; sc.radius = radius; // Сфера.
        }

        // Простой примитивный коллайдер-капсула на статичном объекте (скалы-шпили).
        void AddSolidCapsule(Transform frame, Vector3 center, float radius, float height)
        {
            CapsuleCollider cc = frame.gameObject.AddComponent<CapsuleCollider>(); cc.center = center; cc.radius = radius; cc.height = height; cc.direction = 1; // Вертикальная капсула.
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

        // Возвращает подсказку для ближайшего объекта мира (почтомат, терминал, предмет).
        public string FootPrompt(Vector3 pos)
        {
            if (Planet == null || _launching) return ""; // Мир не готов.
            WorldMailbox mb = NearestMailbox(pos, 4.2f); // Ближайший почтомат.
            if (mb != null) return $"E — открыть почтомат · письмо {mb.Index + 1}"; // Подсказка почтомата.
            if (Vector3.Distance(pos, _terminalPos) < 3.4f) return Van.FuelLoaded ? "Топливо уже загружено в орбитальный модуль" : "E — заправить орбитальный модуль (1 заряд)"; // Терминал.
            WorldPickup p = NearestPickup(pos, 2.9f); // Ближайший предмет.
            if (p != null) return $"E — подобрать: {p.Name}" + (p.Count > 1 ? $" ×{p.Count}" : ""); // Подсказка предмета.
            return ""; // Ничего рядом.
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
        public bool FootInteract(Vector3 pos, PlayerRig player)
        {
            if (Planet == null || _launching) return false; // Нельзя.
            WorldMailbox mb = NearestMailbox(pos, 4.2f); // Ближайший почтомат.
            if (mb != null) // Почтомат с письмом.
            {
                UI.ShowNote(mb.Title, mb.Author, mb.Body); // Открываем письмо (та же механика записок).
                return true; // Обработано.
            }
            if (Vector3.Distance(pos, _terminalPos) < 3.4f) // Терминал.
            {
                if (Van.FuelLoaded) { UI.Toast("Топливо уже в баке. Садитесь за руль и нажмите M на финальной площадке."); return true; } // Уже заправлено.
                if (!Van.OrbitalModuleInstalled) { UI.Toast("Сначала установите орбитальный модуль (в прототипе он уже стоит)."); return true; } // Нет модуля.
                Van.FuelLoaded = true; // Заправляем.
                UI.Toast("Топливо загружено: 1 заряд. Садитесь за руль и нажмите M для орбитальной карты.", 4f); // Сообщение.
                return true; // Обработано.
            }
            WorldPickup p = NearestPickup(pos, 2.9f); // Предмет.
            if (p != null) // Если есть предмет.
            {
                int left = Inventory.Add(p.Id, p.Name, p.Count, p.MaxStack, p.Resource); // Пытаемся положить в инвентарь.
                if (left == p.Count) { UI.Toast("Рюкзак полон — освободите место"); return true; } // Не поместилось ничего.
                if (left > 0) { p.Count = left; UI.Toast($"Взято частично, осталось {left}"); return true; } // Поместилось частично.
                p.Taken = true; // Помечаем подобранным.
                if (p.Go != null) p.Go.SetActive(false); // Скрываем визуал.
                if (p.Marker != null) p.Marker.gameObject.SetActive(false); // И маркер.
                UI.Toast($"Получено: {p.Name} ×{p.Count}"); // Сообщение.
                return true; // Обработано.
            }
            return false; // Ничего не нашли.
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

        // Подсказка для водителя (вызывается из PlayerRig.UpdateDriving).
        public string DrivingPrompt(PlayerRig p)
        {
            if (Planet == null || _launching) return ""; // Нельзя.
            float dPad = Vector3.Distance(Van.transform.position, _padCenter); // Расстояние до финальной площадки.
            if (dPad < 20f) // На финальной площадке.
            {
                if (!_checkpointOn[_checkpointOn.Count - 1]) return "Финальная площадка. Активируйте чекпоинт и заправьте фургон у терминала."; // Чекпоинт ещё не активирован.
                if (!Van.FuelLoaded) return "Выйдите из-за руля (E), подойдите к топливному терминалу и нажмите E."; // Нет топлива.
                return "M — орбитальная карта и запуск · E — выйти из-за руля в салон"; // Всё готово.
            }
            return Van.SpeedMps > 1f ? "Держитесь колеи и вех — они ведут к финальной площадке · мышь — осмотреться" : "E — выйти из-за руля · мышь — осмотреться · следуйте по дороге к финальной площадке"; // В пути.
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
            string Check(bool ok, string text) => (ok ? "✓ " : "✗ ") + text + "\n"; // Форматирование строки чек-листа.
            string checklist =
                Check(Van.OrbitalModuleInstalled, "Орбитальный модуль установлен") +
                Check(Van.FuelLoaded, "Топливо загружено (1 заряд)") +
                Check(Vector3.Distance(Van.transform.position, _padCenter) <= 20f, "Фургон на финальной площадке") +
                Check(Van.SpeedMps < 1.2f, "Фургон остановлен") +
                Check(Van.SideDoorClosed, "Боковая дверь закрыта") +
                Check(Player.Mode == PlayerMode.Driving, "Водитель за рулём"); // Чек-лист.
            string hint; // Подсказка.
            if (hintOverride != null) hint = hintOverride; // Внешний текст (при отказе запуска).
            else hint = CanLaunchNow() ? "Enter — запустить двигатели · Esc — закрыть" : "Запуск недоступен: проверьте чек-лист · Esc — закрыть"; // Авто-подсказка.
            UI.ShowMap("ОРБИТАЛЬНАЯ КАРТА · ЗАПУСК", body, checklist, hint); // Показываем.
        }

        // Имя следующей планеты (по номеру следующей экспедиции).
        string NextPlanetName()
        {
            return PlanetNames[Mathf.Clamp(ExpeditionIndex, 0, PlanetNames.Length - 1)]; // Индекс следующей экспедиции = текущий (0-based).
        }

        // Проверяет все условия запуска прямо сейчас.
        bool CanLaunchNow()
        {
            return !_launching && Van != null && Player != null && Player.Mode == PlayerMode.Driving && Van.OrbitalModuleInstalled && Van.FuelLoaded &&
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
        void Update()
        {
            if (Planet == null || Player == null) return; // Мир не готов.
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) return; // Пауза — мир не обновляем.
            if (_skyRoot != null) // Медленное движение неба.
            {
                _skyRoot.RotateAround(Planet.Center, Vector3.up, 0.008f * Time.deltaTime); // Планеты и Земля плывут очень медленно.
                if (RenderSettings.skybox != null) RenderSettings.skybox.SetFloat("_Rotation", Time.time * 0.12f); // Звёзды тоже еле заметно вращаются.
            }
            if (_launching) return; // Во время взлёта/полёта мир не обновляем (перестроится в корутине).
            UpdateStorm(Time.deltaTime); // Планетарная буря: расписание, интенсивность, тонировка света.
            Planet.UpdateStreaming(Player.transform.position); // Строим/удаляем чанки вокруг игрока.
            UpdateCheckpoints(); // Активация чекпоинтов.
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

        // Сбрасывает состояние бури (новая экспедиция/загрузка).
        void ResetStorm()
        {
            _expeditionTime = 0f; _nextStormAt = StormWarningLead + 10f; _stormTimeLeft = 0f; // Таймеры: 10 с покоя, затем 45 с предупреждения, первая буря через 55 с.
            StormActive = false; StormIntensity = 0f; _stormWarned = false; // Спокойно.
            if (_sunLight != null) _sunLight.color = _baseSunColor; // Возвращаем обычный цвет солнца.
            RenderSettings.ambientLight = _baseAmbientColor; // И обычный окружающий свет.
        }

        // Запускает планетарную бурю принудительно (для тестов/событий); seconds — длительность.
        public void ForceStorm(float seconds = 18f)
        {
            StormActive = true; _stormTimeLeft = Mathf.Max(1f, seconds); _stormWarned = true; // Буря активна.
            StormIntensity = Mathf.Max(StormIntensity, 0.5f); // Быстрый вход.
            if (UI != null) UI.Toast("ПЛАНЕТАРНАЯ БУРЯ! Открытые бронешторки пропускают радиацию в салон — закройте их (E).", 5f); // Предупреждение.
        }

        // Каждый кадр ведёт цикл бури: спокойно 10 с → предупреждение 45 с (за 30–60 с до бури) → буря 18 с → снова спокойно.
        void UpdateStorm(float dt)
        {
            if (!StormActive) // Спокойный период или фаза предупреждения.
            {
                _expeditionTime += dt; // Идёт время экспедиции.
                float until = _nextStormAt - _expeditionTime; // Сколько до бури.
                if (!_stormWarned && until <= StormWarningLead) // Пора предупредить (за 45 с до начала).
                {
                    _stormWarned = true; // Показываем один раз.
                    if (UI != null) UI.Toast($"Приближается планетарная буря! До начала ~{Mathf.CeilToInt(Mathf.Max(0f, until))} с. Закройте все бронешторки окон (E) и дверь фургона.", 5f); // Тост.
                }
                if (until <= 0f) // Буря начинается.
                {
                    StormActive = true; _stormTimeLeft = StormDuration; // Активна 18 секунд.
                    if (UI != null) UI.Toast("ПЛАНЕТАРНАЯ БУРЯ! Открытые бронешторки пропускают радиацию в салон. Закройте их (E).", 6f); // Тост.
                }
            }
            else // Буря идёт.
            {
                _stormTimeLeft -= dt; // Тикает длительность.
                if (_stormTimeLeft <= 0f) // Буря закончилась.
                {
                    StormActive = false; _nextStormAt = _expeditionTime + StormWarningLead + StormCalmAfter; _stormWarned = false; // После бури: 15 с покоя + 45 с предупреждения.
                    if (UI != null) UI.Toast("Буря стихла. Можно открыть бронешторки для обзора.", 4f); // Тост.
                }
            }
            StormIntensity = Mathf.MoveTowards(StormIntensity, StormActive ? 1f : 0f, dt / (StormActive ? 2.5f : 3.5f)); // Плавный вход/выход.
            if (_sunLight != null) _sunLight.color = Color.Lerp(_baseSunColor, new Color(1f, 0.62f, 0.38f), StormIntensity * 0.65f); // Пыльно-оранжевый оттенок солнца.
            RenderSettings.ambientLight = Color.Lerp(_baseAmbientColor, new Color(0.32f, 0.19f, 0.12f), StormIntensity * 0.70f); // Бурая дымка в освещении.
            if (UI != null) UI.SetWeather(StormActive, StormWarning, SecondsUntilStorm, _stormTimeLeft, StormIntensity); // Датчик погоды/бури на HUD.
        }

        // Проверяет следующий по порядку чекпоинт: активирует только его, когда игрок или фургон рядом (последовательный прогресс).
        void UpdateCheckpoints()
        {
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

        // Скрывает маркеры сканера, у которых истёк таймер.
        void UpdateMarkers()
        {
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

        // Обновляет строку цели в HUD.
        void UpdateObjective()
        {
            string name = PlanetNames[Mathf.Clamp(ExpeditionIndex - 1, 0, PlanetNames.Length - 1)]; // Имя текущей планеты.
            bool finalOn = _checkpointOn.Count > 0 && _checkpointOn[_checkpointOn.Count - 1]; // Активирован ли финальный чекпоинт.
            string goal; // Текущая цель.
            if (!finalOn) // Идём по маршруту.
            {
                int next = 0; // Номер следующего чекпоинта.
                for (int i = 0; i < _checkpointOn.Count; i++) { if (!_checkpointOn[i]) { next = i; break; } } // Первый неактивный.
                goal = $"Чекпоинт {next + 1}/{_checkpointOn.Count} · следуйте по дороге, вехам и почтоматам к финальной площадке"; // Цель.
            }
            else if (!Van.FuelLoaded) goal = "Финиш · заправьте фургон у топливного терминала (E)"; // Нужно топливо.
            else if (Player.Mode != PlayerMode.Driving) goal = "Топливо в баке · сядьте за руль и нажмите M"; // Нужно сесть за руль.
            else goal = "Готово к запуску · M — орбитальная карта"; // Готово.
            UI.SetObjective($"ЭКСПЕДИЦИЯ {ExpeditionIndex} · {name}", goal); // Обновляем HUD.
        }

        // Собирает полное сохранение: текущий мир + все данные игроков (в мультиплеере хост добавит сюда остальных) + фургон + чекпоинты + предметы.
        public SaveData CreateSaveData()
        {
            SaveData data = new SaveData(); // Новый снимок.
            data.version = 1; // Версия формата.
            data.seed = CurrentSeed; // Сид планеты.
            data.expeditionIndex = ExpeditionIndex; // Номер экспедиции.
            data.players.Clear(); // Список игроков.
            data.players.Add(Player.CapturePlayerSave("host", true)); // Сейчас в одиночной игре один игрок-хост; в мультиплеере здесь будут записи всех клиентов.
            data.van = new VanSave // Снимок фургона.
            {
                position = Van.transform.position, forward = Van.transform.forward, fuelLoaded = Van.FuelLoaded,
                sideDoorClosed = Van.SideDoorClosed, orbitalModuleInstalled = Van.OrbitalModuleInstalled
            };
            data.checkpoints = new List<bool>(_checkpointOn); // Активные чекпоинты.
            data.lastCheckpoint = _lastCheckpoint; // Последний активный.
            data.takenPickups.Clear(); // Подобранные предметы (по индексам).
            for (int i = 0; i < _pickups.Count; i++) if (_pickups[i].Taken) data.takenPickups.Add(i); // Добавляем индексы.
            return data; // Отдаём.
        }

        // Применяет сохранение: пересобирает планету с тем же сидом, затем восстанавливает фургон, игрока, чекпоинты и предметы.
        public void ApplySaveData(SaveData data)
        {
            if (data == null || data.players == null || data.players.Count == 0) return; // Нет данных.
            UI.CloseAllModals(); // Закрываем окна.
            BuildExpedition(data.seed, data.expeditionIndex); // Строим ту же планету (сид + номер экспедиции детерминируют мир).
            // Восстанавливаем фургон.
            Vector3 vanUp = Vector3.up; // Плоская Луна: верх — мировая вертикаль.
            Vector3 vanFwd = LunarMath.Tangent(data.van.forward, vanUp); // Направление вперёд в горизонтальной плоскости.
            if (vanFwd.sqrMagnitude < 0.001f) vanFwd = RoadForwardAt(14f); // Запасное направление.
            Van.Teleport(data.van.position, vanUp, vanFwd.normalized); // Ставим фургон.
            Van.OrbitalModuleInstalled = data.van.orbitalModuleInstalled; // Модуль.
            Van.FuelLoaded = data.van.fuelLoaded; // Топливо.
            Van.TrySetSideDoor(data.van.sideDoorClosed); // Дверь.
            // Восстанавливаем игрока (хоста). В мультиплеере здесь будет цикл по data.players.
            PlayerSave ps = data.players[0]; // Первый игрок — хост.
            Vector3 focus = ps.mode == (int)PlayerMode.OnFoot ? ps.position : data.van.position; // Где строить чанки: у игрока или у фургона.
            Planet.Refresh(focus); // Синхронно строим LOD0-чанки вокруг точки восстановления.
            Player.RestoreFromSave(ps, Van); // Ставим игрока в сохранённое состояние (режим, инвентарь, HP, шлем).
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
            UpdateObjective(); // Сразу обновляем строку цели.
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
                float h = Mathf.Pow(k, 2.2f) * 240f; // Высота: 240 м с разгоном.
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
