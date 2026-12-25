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

    /// <summary>
    /// Точка входа прототипа: строит небо, планету, маршрут, чекпоинты, фургон, игрока и управляет перелётами.
    /// Сцена содержит только один объект с этим компонентом.
    /// </summary>
    public class WorldBootstrap : MonoBehaviour
    {
        [Header("Настройки прототипа")]
        public int startSeed = 1969; // Стартовый сид Луны.
        public float planetRadius = 2400f; // Радиус мини-планеты (ТЗ: 2400 м).
        public float routeLength = 650f; // Длина демо-маршрута (в ТЗ 1200–4000 м; для быстрого теста короче).

        // --- Публичные ссылки ---
        public PlanetTerrain Planet { get; private set; } // Текущая планета.
        public PlayerRig Player { get; private set; } // Игрок.
        public VanRig Van { get; private set; } // Фургон.
        public GameUI UI { get; private set; } // Интерфейс.
        public Inventory Inventory { get; private set; } // Инвентарь.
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
        Vector3 _capsulePos; // Позиция почтовой капсулы.
        Transform _capsuleMarker; // Маркер капсулы для сканера.
        float _capsuleMarkerUntil; // Таймер маркера капсулы.
        string _noteTitle, _noteAuthor, _noteBody; // Текст текущей записки.
        readonly List<WorldPickup> _pickups = new List<WorldPickup>(); // Все предметы на планете.
        float _groundScanTimer; // Таймер сканера (чтобы не запускать чаще раза в 5 с).
        bool _launching; // Идёт ли взлёт/полёт (ввод заблокирован).
        // --- Планетарная буря и радиация ---
        public bool StormActive; // Идёт ли буря сейчас.
        public float StormIntensity; // 0..1 — плавная интенсивность бури (влияет на радиацию через открытые шторки).
        float _expeditionTime; // Время с начала экспедиции (для расписания бурь).
        float _nextStormAt = 35f; // Когда начнётся следующая буря (сек).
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
            GameSettings.Load(); // Читаем настройки звука/графики/управления.
            GameSettings.ApplyAll(); // Применяем их (громкость, качество, FPS, разрешение).
            Inventory = new Inventory(); // Личный инвентарь по ТЗ (20 + 5 быстрых).
            GameObject uiGo = new GameObject("GameUI"); // Объект интерфейса.
            UI = uiGo.AddComponent<GameUI>(); // Компонент UI.
            UI.Build(); // Строим HUD и модальные окна.
            UI.Bind(Inventory); // Привязываем инвентарь.
            UiWidgets.EnsureEventSystem(); // EventSystem для кнопок паузы/настроек.
            _actorsRoot = new GameObject("Actors").transform; // Контейнер актёров.
            BuildSky(); // Небо, Земля, планеты, солнце.
            BuildExpedition(startSeed, 1); // Первая экспедиция на Луну.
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
            _baseAmbientColor = new Color(0.21f, 0.23f, 0.28f); // Запоминаем базовый окружающий свет.
            RenderSettings.ambientLight = _baseAmbientColor; // Холодный заполняющий свет (чуть ярче, чтобы тени читались).
            // --- Солнце: направленный свет + видимый диск ---
            // Плоская Луна: старт смотрит вдоль +Z, справа +X, сверху +Y (без сферического базиса).
            // Солнце — справа-сверху по курсу, чтобы стартовая площадка была ярко освещена тёплым светом.
            Vector3 sunDir = new Vector3(0.60f, 0.50f, 0.35f).normalized;
            GameObject sunGo = new GameObject("SunLight"); // Объект солнца.
            sunGo.transform.SetParent(_skyRoot, false); // В небо.
            sunGo.transform.rotation = Quaternion.LookRotation(-sunDir, Vector3.up); // Свет светит от Солнца к планете.
            Light sun = sunGo.AddComponent<Light>(); // Компонент света.
            sun.type = LightType.Directional; // Направленный свет.
            sun.color = new Color(1f, 0.94f, 0.84f); // Тёплый солнечный свет.
            _sunLight = sun; _baseSunColor = sun.color; // Запоминаем солнце и его базовый цвет.
            sun.intensity = 1.8f; // Яркость.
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
            // --- Earthshine: слабая синеватая подсветка с направления Земли ---
            GameObject fillGo = new GameObject("Earthshine"); // Объект заполняющего света.
            fillGo.transform.SetParent(_skyRoot, false); // В небо.
            fillGo.transform.rotation = Quaternion.LookRotation(-earthDir, Vector3.up); // Свет от Земли.
            Light fill = fillGo.AddComponent<Light>(); // Компонент.
            fill.type = LightType.Directional; // Направленный.
            fill.color = new Color(0.45f, 0.62f, 0.95f); // Холодный синий.
            fill.intensity = 0.28f; // Слабая подсветка ночной стороны.
            fill.shadows = LightShadows.None; // Без теней.
            // Направление взгляда игрока при старте будет вдоль дороги; Земля специально размещена в той же части неба.
        }

        // Направление стартовой точки (совпадает с BuildRoute в PlanetTerrain).
        static Vector3 PlanetStartDir()
        {
            return new Vector3(0.45f, 0.22f, 0.86f).normalized; // Та же стартовая точка, что в PlanetTerrain.BuildRoute.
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
            // Цвет рельефа зависит от номера экспедиции: Луна серая, дальше — лёгкие оттенки.
            Color[] tints = { new Color(0.62f, 0.62f, 0.64f), new Color(0.62f, 0.72f, 0.78f), new Color(0.70f, 0.55f, 0.46f), new Color(0.58f, 0.55f, 0.70f) }; // Палитра биомов.
            Color tint = tints[Mathf.Abs(index - 1) % tints.Length]; // Выбираем оттенок.
            _terrainMat = RuntimeKit.Lit($"Terrain_{seed}", Color.white, 0f, 0.08f); // Материал рельефа (цвет — в процедурной текстуре).
            PlanetTerrain.ApplyRegolithTexture(_terrainMat, seed, tint); // Процедурный реголит: пятна, крапинки, мелкие кратеры.
            _roadMat = RuntimeKit.Lit("RoadMaterial", new Color(0.16f, 0.18f, 0.23f), 0f, 0.28f); // Материал дороги — тёмный укатанный базальт.
            Planet = new PlanetTerrain(_worldRoot, seed, planetRadius, _terrainMat, _roadMat); // Создаём плоскую Луну (рельеф + маршрут).
            _pickups.Clear(); // Чистим список предметов.
            _checkpointArc.Clear(); _checkpointPos.Clear(); _checkpointTops.Clear(); _checkpointOn.Clear(); // Чистим чекпоинты.
            _lastCheckpoint = 0; // Сбрасываем прогресс.
            // --- Дорога, площадки, разметка, вехи ---
            BuildRoadAndPads(); // Дорога и стартовая/финальная площадки.
            BuildStartSiteAndFootprints(); // Лендер «Орёл», флаг, следы, декор.
            BuildCheckpoints(); // Четыре чекпоинта.
            BuildRoadsideBeacons(); // Пары вех вдоль дороги.
            BuildSatelliteAndCapsule(); // Обломок спутника и почтовая капсула.
            BuildPickups(); // Ресурсы вдоль маршрута.
            BuildSceneryProps(); // Камни, бочки, ровер, генератор (Kenney).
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
            Player.SpawnAt(spawnPos, spawnDir, spawnFwd); // Ставим на дорогу.
            // Синхронно строим чанки вокруг старта, чтобы игрок и фургон стояли на земле.
            Planet.Refresh(spawnPos); // Первичная потоковая генерация.
            // Активируем стартовый чекпоинт (0) сразу.
            ActivateCheckpoint(0, true); // Без всплывающего сообщения? С сообщением — красиво.
            // Выбираем записку по тиру удалённости от Луны.
            int tier = Mathf.Min(2, (index - 1) / 3); // 0–2 прыжка — люди, 3–6 — гибрид, 7+ — чужое.
            if (tier == 0) { _noteTitle = NoteM01Title; _noteAuthor = NoteM01Author; _noteBody = NoteM01Body; } // Человеческая записка.
            else if (tier == 1) { _noteTitle = NoteH01Title; _noteAuthor = NoteH01Author; _noteBody = NoteH01Body; } // Гибридная.
            else { _noteTitle = NoteA01Title; _noteAuthor = NoteA01Author; _noteBody = NoteA01Body; } // Нечеловеческая.
            UI.ShowTitle($"ЭКСПЕДИЦИЯ {index}", PlanetNames[Mathf.Clamp(index - 1, 0, PlanetNames.Length - 1)], 3.5f); // Титр планеты.
            UI.Toast("Следуйте по колее и вехам к финальной площадке. На финальном чекпоинте — топливо для перелёта.", 5f); // Стартовая подсказка.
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
                Vector3 center = Planet.RouteWorldAt(s, 0.07f); // Центр полотна чуть выше дороги.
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
                Vector3 p = Planet.RouteWorldAt(s, 0.088f); // Чуть выше полотна.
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
            RuntimeKit.Primitive(PrimitiveType.Cube, "PadArrowR", endPad, new Vector3(0.42f, 0.095f, 2.45f), new Vector3(0.42f, 0.025f, 1.1f), padMarker, Layers.Terrain, false, 0.2f, new Vector3(0f, -42f, 0f)); // Правая часть острия.
            _padCenter = endPos; _padUp = endUp; // Запоминаем центр и нормаль для проверок запуска.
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
            Transform roverFrame = MakeSurfaceFrame("RoverFrame", roverDir, RoadForwardAt(startS + 3f), _worldRoot); // Фрейм ровера.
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
            float[] fractions = { 0f, 0.34f, 0.67f, 1f }; // Четыре чекпоинта: старт, два промежуточных, финал.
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
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Post", frame, new Vector3(0f, 0.55f, 0f), new Vector3(0.08f, 1.1f, 0.08f), post, Layers.Prop, false); // Столбик.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Reflector", frame, new Vector3(0f, 1.16f, 0f), new Vector3(0.15f, 0.15f, 0.15f), glow, Layers.Prop, false, 0.25f, new Vector3(45f, 45f, 0f)); // Отражатель-ромбик.
                }
            }
        }

        // Создаёт обломок спутника и почтовую капсулу в стороне от дороги.
        void BuildSatelliteAndCapsule()
        {
            float s = Planet.RouteActualLength * 0.56f; // Чуть дальше середины пути.
            Vector3 dir = RouteOffsetDir(s, -11f); // Слева от дороги.
            Transform frame = MakeSurfaceFrame("SatelliteWreck", dir, RoadForwardAt(s), _worldRoot, 0.02f); // Фрейм обломка.
            // Чем дальше от Луны, тем «чужее» обломок: меняем наклон и набор деталей.
            int tier = Mathf.Min(2, (ExpeditionIndex - 1) / 3); // Тир.
            RuntimeKit.Kenney("SpaceKit", tier == 0 ? "satelliteDish" : "satelliteDish_detailed", frame, new Vector3(0f, 0.1f, 0f), tier == 2 ? 2.4f : 2.0f, Quaternion.Euler(0f, 35f + tier * 40f, tier == 2 ? 18f : 0f)); // Тарелка спутника.
            Material metal = RuntimeKit.Lit("WreckMetal", new Color(0.55f, 0.57f, 0.6f), 0.5f, 0.35f); // Металл обломков.
            Material panel = RuntimeKit.Lit("WreckPanel", new Color(0.10f, 0.18f, 0.32f), 0.3f, 0.5f); // Солнечная панель.
            Material edge = tier == 2 ? RuntimeKit.Lit("WreckAlien", new Color(0.45f, 0.25f, 0.65f), 0.2f, 0.4f, new Color(0.5f, 0.15f, 0.9f)) : RuntimeKit.Lit("WreckFrame", new Color(0.45f, 0.47f, 0.5f), 0.4f, 0.3f); // Каркас/чужой материал.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Bus", frame, new Vector3(1.2f, 0.6f, -0.2f), new Vector3(1.3f, 0.85f, 1.7f), metal, Layers.Prop, false, 0.3f, new Vector3(0f, 20f, 8f)); // Корпус спутника.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SolarPanelL", frame, new Vector3(-0.6f, 0.95f, -0.1f), new Vector3(1.7f, 0.06f, 1.0f), panel, Layers.Prop, false, 0.35f, new Vector3(14f, 0f, 18f)); // Левая панель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SolarPanelR", frame, new Vector3(3.0f, 0.9f, -0.2f), new Vector3(1.7f, 0.06f, 1.0f), panel, Layers.Prop, false, 0.35f, new Vector3(-12f, 0f, -22f)); // Правая панель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Boom", frame, new Vector3(2.4f, 0.8f, -0.2f), new Vector3(1.6f, 0.08f, 0.08f), edge, Layers.Prop, false); // Штанга.
            if (tier == 2) // На дальних планетах добавляем «растущие» кристаллы.
            {
                RuntimeKit.Kenney("SpaceKit", "rock_crystals", frame, new Vector3(1.0f, 0.0f, 0.9f), 2.2f, Quaternion.Euler(0f, 40f, 0f)); // Кристаллы.
            }
            // Почтовая капсула: тёплый светящийся контейнер, её можно открыть.
            Material capsuleMat = RuntimeKit.Lit("CapsuleMat", new Color(0.95f, 0.62f, 0.28f), 0.2f, 0.35f, new Color(1.2f, 0.6f, 0.2f)); // Янтарная капсула.
            RuntimeKit.Primitive(PrimitiveType.Cube, "PostalCapsule", frame, new Vector3(1.9f, 1.22f, 0.55f), new Vector3(0.34f, 0.34f, 0.34f), capsuleMat, Layers.Prop, false, 0.3f, new Vector3(25f, 35f, 15f)); // Капсула.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CapsuleSlot", frame, new Vector3(1.9f, 1.22f, 0.63f), new Vector3(0.2f, 0.05f, 0.02f), RuntimeKit.Lit("CapsuleSlot", new Color(0.1f, 0.08f, 0.06f), 0f, 0.2f), Layers.Prop, false, 0.2f, new Vector3(25f, 35f, 15f)); // Щель для письма.
            _capsulePos = frame.position + frame.up * 1.25f + frame.forward * 0.55f + frame.right * 1.9f; // Мировая точка для взаимодействия.
            _capsuleMarker = RuntimeKit.Child("CapsuleScannerMarker", frame, new Vector3(1.9f, 2.25f, 0.55f)); // Маркер для сканера.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Diamond", _capsuleMarker, Vector3.zero, new Vector3(0.16f, 0.16f, 0.16f), RuntimeKit.Lit("ScannerMarker", new Color(1f, 0.7f, 0.25f), 0f, 0.3f, new Color(2.2f, 1.2f, 0.3f)), Layers.Prop, false, 0.3f, new Vector3(45f, 45f, 0f)); // Ромбик.
            _capsuleMarker.gameObject.SetActive(false); // Скрыт до сканирования.
        }

        // Создаёт подбираемые ресурсы вдоль маршрута (металлолом, лёд, доски, электроника, кристалл, полимеры).
        void BuildPickups()
        {
            Material metal = RuntimeKit.Lit("PickMetal", new Color(0.55f, 0.57f, 0.6f), 0.5f, 0.35f); // Металл.
            Material ice = RuntimeKit.Lit("PickIce", new Color(0.55f, 0.85f, 0.95f), 0.1f, 0.5f, new Color(0.2f, 0.5f, 0.7f)); // Лёд.
            Material board = RuntimeKit.Lit("PickBoard", new Color(0.80f, 0.58f, 0.32f), 0.0f, 0.2f); // Доски.
            Material chip = RuntimeKit.Lit("PickElectronics", new Color(0.16f, 0.5f, 0.36f), 0.2f, 0.3f, new Color(0.1f, 0.5f, 0.3f)); // Электроника.
            Material crystal = RuntimeKit.Lit("PickCrystal", new Color(0.55f, 0.35f, 0.9f), 0.1f, 0.5f, new Color(0.5f, 0.2f, 1.1f)); // Кристалл.
            Material polymer = RuntimeKit.Lit("PickPolymer", new Color(0.25f, 0.45f, 0.65f), 0.0f, 0.3f); // Полимеры.
            // Точки: расстояние вдоль дороги, боковое смещение, тип.
            (float s, float lat, string id, string name, int count, int maxStack, bool res)[] defs =
            {
                (38f, -3.2f, "metal_scrap", "Металлолом", 3, 60, true),
                (86f, 4.2f, "ice", "Лёд", 2, 60, true),
                (132f, -4.0f, "planks", "Доска", 1, 1, false),
                (168f, 3.8f, "planks", "Доска", 1, 1, false),
                (236f, -4.5f, "electronics", "Электроника", 2, 60, true),
                (308f, 4.0f, "crystal", "Кристалл", 1, 1, true),
                (382f, -3.6f, "polymer", "Полимеры", 2, 60, true),
                (468f, 4.4f, "metal_scrap", "Металлолом", 4, 60, true),
                (548f, -3.4f, "ice", "Лёд", 3, 60, true),
            };
            int idx = 0; // Номер предмета для позиции.
            foreach (var d in defs) // По списку.
            {
                if (d.s > Planet.RouteActualLength - 12f) continue; // Не ставим слишком близко к финишу.
                Vector3 dir = RouteOffsetDir(d.s, d.lat); // Направление на поверхности.
                Transform frame = MakeSurfaceFrame($"Pickup_{d.id}_{idx}", dir, RoadForwardAt(d.s), _worldRoot); // Фрейм на земле.
                GameObject visual = RuntimeKit.Child("Visual", frame, new Vector3(0f, 0.18f, 0f)).gameObject; // Контейнер визуала.
                if (d.id == "metal_scrap") { RuntimeKit.Primitive(PrimitiveType.Cube, "PlateA", visual.transform, new Vector3(-0.12f, 0.05f, 0f), new Vector3(0.55f, 0.08f, 0.35f), metal, Layers.Prop, false, 0.35f, new Vector3(0f, 20f, 8f)); RuntimeKit.Primitive(PrimitiveType.Cube, "PlateB", visual.transform, new Vector3(0.14f, 0.14f, 0.05f), new Vector3(0.45f, 0.07f, 0.3f), metal, Layers.Prop, false, 0.35f, new Vector3(10f, -30f, -8f)); } // Кучка металла.
                else if (d.id == "ice") { for (int k = 0; k < 3; k++) RuntimeKit.Primitive(PrimitiveType.Cube, "Ice" + k, visual.transform, new Vector3((k - 1) * 0.22f, 0.22f + k * 0.06f, (k % 2) * 0.12f), new Vector3(0.26f, 0.55f + k * 0.15f, 0.26f), ice, Layers.Prop, false, 0.5f, new Vector3(18f * (k - 1), 35f * k, 14f * (k - 1))); } // Кристаллы льда.
                else if (d.id == "board") { RuntimeKit.Primitive(PrimitiveType.Cube, "BoardA", visual.transform, new Vector3(0f, 0.06f, 0f), new Vector3(0.32f, 0.07f, 1.9f), board, Layers.Prop, false, 0.2f, new Vector3(0f, 15f, 0f)); RuntimeKit.Primitive(PrimitiveType.Cube, "BoardB", visual.transform, new Vector3(0.12f, 0.14f, 0.1f), new Vector3(0.32f, 0.07f, 1.9f), board, Layers.Prop, false, 0.2f, new Vector3(0f, 22f, 0f)); } // Стопка досок.
                else if (d.id == "electronics") { RuntimeKit.Primitive(PrimitiveType.Cube, "ChipBox", visual.transform, new Vector3(0f, 0.16f, 0f), new Vector3(0.42f, 0.3f, 0.32f), chip, Layers.Prop, false); RuntimeKit.Primitive(PrimitiveType.Cube, "ChipLight", visual.transform, new Vector3(0f, 0.32f, -0.085f), new Vector3(0.22f, 0.07f, 0.02f), RuntimeKit.Lit("PickLight", new Color(1f, 0.8f, 0.3f), 0f, 0.2f, new Color(1f, 0.7f, 0.2f)), Layers.Prop, false); } // Коробка с микросхемами.
                else if (d.id == "crystal") { RuntimeKit.Primitive(PrimitiveType.Cube, "Crystal", visual.transform, new Vector3(0f, 0.35f, 0f), new Vector3(0.34f, 0.72f, 0.34f), crystal, Layers.Prop, false, 0.55f, new Vector3(0f, 45f, 0f)); } // Кристалл.
                else { RuntimeKit.Primitive(PrimitiveType.Cylinder, "PolyA", visual.transform, new Vector3(-0.16f, 0.12f, 0f), new Vector3(0.3f, 0.5f, 0.3f), polymer, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 90f)); RuntimeKit.Primitive(PrimitiveType.Cylinder, "PolyB", visual.transform, new Vector3(0.16f, 0.12f, 0.05f), new Vector3(0.3f, 0.5f, 0.3f), polymer, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 90f)); } // Рулоны полимера.
                Transform marker = RuntimeKit.Child("ScannerMarker", frame, new Vector3(0f, 1.25f, 0f)); // Маркер для сканера.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Diamond", marker, Vector3.zero, new Vector3(0.16f, 0.16f, 0.16f), RuntimeKit.Lit("ScannerMarker", new Color(1f, 0.7f, 0.25f), 0f, 0.3f, new Color(2.2f, 1.2f, 0.3f)), Layers.Prop, false, 0.3f, new Vector3(45f, 45f, 0f)); // Ромбик.
                marker.gameObject.SetActive(false); // Скрыт до сканера.
                _pickups.Add(new WorldPickup { Go = visual, Id = d.id, Name = d.name, Count = d.count, MaxStack = d.maxStack, Resource = d.res, Pos = frame.position + frame.up * 0.6f, Marker = marker, Taken = false }); // Запоминаем.
                idx++; // Следующий индекс.
            }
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
                string model = rocks[(int)(LunarMath.Next01(ref st) * rocks.Length) % rocks.Length]; // Выбор модели.
                float scale = model.StartsWith("rock_large") ? Mathf.Lerp(2.4f, 4.2f, LunarMath.Next01(ref st)) : Mathf.Lerp(2.2f, 3.6f, LunarMath.Next01(ref st)); // Размер.
                RuntimeKit.Kenney("SpaceKit", model, frame, new Vector3(0f, 0.05f, 0f), scale, Quaternion.Euler(0f, LunarMath.Next01(ref st) * 360f, 0f)); // Камень.
            }
            // Пара крупных камней у старта — для красоты кадра.
            foreach ((float s, float lat, string model, float scale) in new[] { (8f, -18f, "rock_largeA", 4.0f), (22f, 16f, "rock_largeB", 3.6f), (30f, -15f, "rock_crystals", 2.4f) })
            {
                Vector3 dir = RouteOffsetDir(s, lat); // Направление.
                Transform frame = MakeSurfaceFrame("StartRock_" + model + s, dir, RoadForwardAt(s), _worldRoot); // Фрейм.
                RuntimeKit.Kenney("SpaceKit", model, frame, new Vector3(0f, 0.05f, 0f), scale, Quaternion.Euler(0f, s * 17f, 0f)); // Модель.
            }
        }

        // --- Подсказки и взаимодействия пешком ---
        // Возвращает подсказку для ближайшего объекта мира (капсула, терминал, предмет).
        public string FootPrompt(Vector3 pos)
        {
            if (Planet == null || _launching) return ""; // Мир не готов.
            if (Vector3.Distance(pos, _capsulePos) < 4.2f) return "E — открыть почтовую капсулу"; // Капсула (радиус чуть больше: она внутри обломка).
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
            if (Vector3.Distance(pos, _capsulePos) < 4.2f) // Капсула.
            {
                UI.ShowNote(_noteTitle, _noteAuthor, _noteBody); // Открываем записку.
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
            if (Vector3.Distance(pos, _capsulePos) <= 60f) // Капсула тоже цель.
            {
                _capsuleMarkerUntil = until; if (_capsuleMarker != null) _capsuleMarker.gameObject.SetActive(true); found++;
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
            _expeditionTime = 0f; _nextStormAt = 35f; _stormTimeLeft = 0f; // Таймеры: первая буря через 35 с, длительность 18 с.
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

        // Каждый кадр ведёт цикл бури: спокойно 40 с → предупреждение за 5 с → буря 18 с → снова спокойно.
        void UpdateStorm(float dt)
        {
            if (!StormActive) // Спокойный период.
            {
                _expeditionTime += dt; // Идёт время экспедиции.
                float until = _nextStormAt - _expeditionTime; // Сколько до бури.
                if (!_stormWarned && until <= 5f) // Пора предупредить.
                {
                    _stormWarned = true; // Показываем один раз.
                    if (UI != null) UI.Toast("Приближается планетарная буря! Закройте все бронешторки окон (E) и дверь фургона.", 5f); // Тост.
                }
                if (until <= 0f) // Буря начинается.
                {
                    StormActive = true; _stormTimeLeft = 18f; // Активна 18 секунд.
                    if (UI != null) UI.Toast("ПЛАНЕТАРНАЯ БУРЯ! Открытые бронешторки пропускают радиацию в салон. Закройте их (E).", 6f); // Тост.
                }
            }
            else // Буря идёт.
            {
                _stormTimeLeft -= dt; // Тикает длительность.
                if (_stormTimeLeft <= 0f) // Буря закончилась.
                {
                    StormActive = false; _nextStormAt = _expeditionTime + 40f; _stormWarned = false; // Следующая через 40 с.
                    if (UI != null) UI.Toast("Буря стихла. Можно открыть бронешторки для обзора.", 4f); // Тост.
                }
            }
            StormIntensity = Mathf.MoveTowards(StormIntensity, StormActive ? 1f : 0f, dt / (StormActive ? 2.5f : 3.5f)); // Плавный вход/выход.
            if (_sunLight != null) _sunLight.color = Color.Lerp(_baseSunColor, new Color(1f, 0.62f, 0.38f), StormIntensity * 0.65f); // Пыльно-оранжевый оттенок солнца.
            RenderSettings.ambientLight = Color.Lerp(_baseAmbientColor, new Color(0.32f, 0.19f, 0.12f), StormIntensity * 0.70f); // Бурая дымка в освещении.
        }

        // Проверяет, не активировал ли игрок/фургон новый чекпоинт.
        void UpdateCheckpoints()
        {
            for (int i = 0; i < _checkpointPos.Count; i++) // По всем чекпоинтам.
            {
                if (_checkpointOn[i]) continue; // Уже активен.
                float dp = Vector3.Distance(Player.transform.position, _checkpointPos[i]); // Игрок рядом?
                float dv = Van != null ? Vector3.Distance(Van.transform.position, _checkpointPos[i]) : 999f; // Фургон рядом?
                if (Mathf.Min(dp, dv) < 11.5f) ActivateCheckpoint(i); // Активируем.
            }
        }

        // Скрывает маркеры сканера, у которых истёк таймер.
        void UpdateMarkers()
        {
            foreach (WorldPickup p in _pickups) // По предметам.
            {
                if (p.Marker != null && p.Marker.gameObject.activeSelf && Time.time > p.MarkerUntil) p.Marker.gameObject.SetActive(false); // Время вышло — скрыть.
            }
            if (_capsuleMarker != null && _capsuleMarker.gameObject.activeSelf && Time.time > _capsuleMarkerUntil) _capsuleMarker.gameObject.SetActive(false); // Маркер капсулы.
        }

        // Обновляет строку цели в HUD.
        void UpdateObjective()
        {
            string name = PlanetNames[Mathf.Clamp(ExpeditionIndex - 1, 0, PlanetNames.Length - 1)]; // Имя текущей планеты.
            bool finalOn = _checkpointOn.Count > 0 && _checkpointOn[_checkpointOn.Count - 1]; // Активирован ли финальный чекпоинт.
            string goal; // Текущая цель.
            if (!finalOn) goal = $"Чекпоинт {_lastCheckpoint + 1}/{_checkpointOn.Count} · следуйте по колее и вехам к финальной площадке"; // Идём по маршруту.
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
