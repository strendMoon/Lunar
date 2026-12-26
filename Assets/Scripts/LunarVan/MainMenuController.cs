using System; // StringComparison.
using System.Collections; // IEnumerator (не используется, но оставим для расширения).
using UnityEngine; // Unity API.
using UnityEngine.EventSystems; // EventSystem.
using UnityEngine.InputSystem; // Keyboard.
using UnityEngine.InputSystem.UI; // InputSystemUIInputModule.
using UnityEngine.Rendering; // AmbientMode, ShadowCastingMode.
using UnityEngine.UI; // Canvas, Text, Image, Button.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Главное меню: тематический 3D-фон (Луна, Земля, звёзды) + кнопки, настройки и комната хоста.</summary>
    public class MainMenuController : MonoBehaviour
    {
        Canvas _canvas; // Canvas меню.
        RectTransform _mainPanel, _leftShade; // Основная колонка кнопок и левая фоновая полоса.
        RectTransform _roomPanel; // Панель «Создать игру».
        SettingsPanel _settings; // Панель настроек.
        CharacterCustomizationPanel _character; // Экран «Персонаж» (v0.26): кастомизация и 3D-превью.
        public CharacterCustomizationPanel CharacterPanel => _character; // Публичный доступ (тесты/интеграция).
        public bool IsCharacterOpen => _character != null && _character.IsOpen; // Открыт ли экран персонажа.
        // --- v0.32: кооперативное лобби (хост) и подключение по IPv4 (Radmin VPN / LAN) ---
        RectTransform _joinPanel; // Всплывающее окно «Присоединиться».
        InputField _joinIpInput; // Поле ввода IP/порта хоста.
        Text _joinStatus; // Статус подключения/ошибка.
        Text _roomStatus; // Статус комнаты хоста.
        Text _hostIpText; // Отображаемый IPv4 хоста.
        Text _roomFooter; // Подсказка внизу лобби.
        readonly Text[] _slotTexts = new Text[4]; // Тексты 4 слотов лобби.
        Button _joinCancelButton, _copyIpButton, _startHostButton, _joinConnectButton; // Кнопки.
        float _lobbyUiTimer; // Таймер обновления лобби.
        public RectTransform RoomPanel => _roomPanel; // Доступ для тестов.
        public RectTransform JoinPanel => _joinPanel; // Доступ для тестов.
        public InputField JoinIpInput => _joinIpInput; // Поле IP.
        public Text JoinStatusText => _joinStatus; // Статус подключения.
        public Text HostIpText => _hostIpText; // IP хоста.
        public Text RoomStatusText => _roomStatus; // Статус комнаты.
        public Text[] LobbySlotTexts => _slotTexts; // Слоты лобби.
        public Button JoinCancelButton => _joinCancelButton; public Button CopyIpButton => _copyIpButton; public Button StartHostButton => _startHostButton; public Button JoinConnectButton => _joinConnectButton; // Кнопки для тестов.
        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f); // Светлый текст.
        static readonly Color Muted = new Color(0.72f, 0.77f, 0.84f); // Второстепенный.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f); // Оранжевый акцент.

        void Awake()
        {
            Time.timeScale = 1f; // Снимаем возможную паузу.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // В меню курсор виден.
            GameSettings.Load(); // Читаем настройки.
            CharacterProfile.Load(); // v0.26: загружаем профиль персонажа (ник, внешность, одежда) из PlayerPrefs.
            GameSettings.ApplyAll(); // Применяем звук/графику/управление.
            BuildBackdrop(); // 3D-фон.
            BuildUi(); // Интерфейс.
            UiWidgets.EnsureEventSystem(); // EventSystem для кликов.
        }

        // Строит тематический фон: звёздное небо, Земля, лунный горизонт, камни и свет.
        void BuildBackdrop()
        {
            // Камера.
            GameObject camGo = new GameObject("MenuCamera"); // Объект камеры.
            camGo.transform.position = new Vector3(0f, 2.9f, -8f); // Чуть над поверхностью Луны.
            camGo.transform.rotation = Quaternion.Euler(-3f, 0f, 0f); // Лёгкий взгляд вверх, к Земле.
            Camera cam = camGo.AddComponent<Camera>(); // Камера.
            cam.fieldOfView = 55f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 4000f; // Параметры.
            cam.clearFlags = CameraClearFlags.Skybox; // Рисуем скайбокс.
            camGo.AddComponent<AudioListener>(); // Слушатель звука.
            // Скайбокс.
            Texture2D stars = Resources.Load<Texture2D>("Prototype/starfield"); // Звёзды.
            Shader skyShader = Shader.Find("Skybox/Panoramic"); // Панорамный скайбокс.
            if (skyShader != null && stars != null) // Если всё на месте.
            {
                Material sky = new Material(skyShader); // Материал.
                sky.SetTexture("_MainTex", stars); // Текстура.
                sky.SetFloat("_Mapping", 1f); sky.SetFloat("_ImageType", 0f); sky.SetFloat("_Exposure", 1.25f); // Панорама 360.
                RenderSettings.skybox = sky; // Назначаем.
            }
            RenderSettings.ambientMode = AmbientMode.Flat; // Плоский ambient.
            RenderSettings.ambientLight = new Color(0.19f, 0.21f, 0.27f); // Холодный свет.
            RenderSettings.fog = false; // Без тумана.
            // Свет.
            GameObject lightGo = new GameObject("MenuSun"); // Солнце.
            lightGo.transform.rotation = Quaternion.Euler(38f, -35f, 0f); // Направление.
            Light sun = lightGo.AddComponent<Light>(); // Компонент.
            sun.type = LightType.Directional; sun.color = new Color(1f, 0.93f, 0.82f); sun.intensity = 1.45f; sun.shadows = LightShadows.Soft; // Тёплый свет с тенями.
            // Земля.
            Texture2D earthTex = Resources.Load<Texture2D>("Prototype/earth_albedo"); // Текстура NASA.
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); // Unlit, чтобы Земля всегда была яркой.
            Material earthMat = unlit != null ? new Material(unlit) : new Material(RuntimeKit.LitShader()); // Материал.
            if (earthMat.HasProperty("_BaseMap") && earthTex != null) earthMat.SetTexture("_BaseMap", earthTex); // Текстура.
            if (earthMat.HasProperty("_MainTex") && earthTex != null) earthMat.SetTexture("_MainTex", earthTex); // Запасное свойство.
            if (earthMat.HasProperty("_BaseColor")) earthMat.SetColor("_BaseColor", Color.white); // Белый.
            GameObject earth = RuntimeKit.Primitive(PrimitiveType.Sphere, "MenuEarth", transform, new Vector3(38f, 24f, 58f), Vector3.one * 9.5f, earthMat, 0, false); // Земля справа-сверху.
            earth.transform.rotation = Quaternion.Euler(18f, 35f, -22f); // Ракурс.
            earth.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; // Без теней.
            // Плоская Луна: ровная поверхность с процедурным реголитом (верх плоскости на y=2, как раньше у сферы).
            Material moonMat = RuntimeKit.Lit("MenuMoon", Color.white, 0f, 0.08f); // Материал реголита (цвет — в текстуре).
            PlanetTerrain.ApplyRegolithTexture(moonMat, 1969, new Color(0.66f, 0.68f, 0.72f)); // Та же процедурная лунная текстура, что и в игре.
            if (moonMat.HasProperty("_BaseMap")) moonMat.SetTextureScale("_BaseMap", new Vector2(14f, 12f)); // Тайлинг на большой плоскости.
            GameObject moon = RuntimeKit.Primitive(PrimitiveType.Cube, "MenuMoon", transform, new Vector3(0f, 1.5f, 40f), new Vector3(260f, 1f, 220f), moonMat, 0, false); // Плоская плита-горизонт.
            moon.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; // Тени не нужны.
            // Пара камней Kenney у горизонта для силуэта.
            RuntimeKit.Kenney("SpaceKit", "rock_largeA", transform, new Vector3(-7f, 1.98f, 6f), 2.5f, Quaternion.Euler(0f, 35f, 0f)); // Камень слева на поверхности.
            RuntimeKit.Kenney("SpaceKit", "rocks_smallA", transform, new Vector3(6.5f, 1.98f, 8f), 2.2f, Quaternion.Euler(0f, -40f, 0f)); // Камни справа.
            RuntimeKit.Kenney("SpaceKit", "rock_crystals", transform, new Vector3(10.5f, 1.93f, 12f), 1.6f, Quaternion.Euler(0f, 15f, 0f)); // Кристаллы.
            RuntimeKit.Kenney("CarKit", "van", transform, new Vector3(8.2f, 1.86f, 13.5f), 1.35f, Quaternion.Euler(0f, -35f, 0f)); // Фургон Kenney справа — тематический силуэт.
        }

        // Строит Canvas и главное меню.
        void BuildUi()
        {
            GameObject canvasGo = new GameObject("MenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Canvas.
            canvasGo.transform.SetParent(transform, false); // Дочерний меню.
            _canvas = canvasGo.GetComponent<Canvas>(); // Компонент.
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 10; // Поверх 3D-фона.
            CanvasScaler sc = canvasGo.GetComponent<CanvasScaler>(); // Масштабирование.
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // 1920×1080.
            // Левая полупрозрачная панель под заголовок и кнопки.
            _leftShade = RuntimeKit.UiPanel("LeftShade", canvasGo.transform, new Color(0.02f, 0.04f, 0.08f, 0.78f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(760f, 0f)); // Полоса слева.
            _mainPanel = RuntimeKit.UiPanel("MainPanel", canvasGo.transform, new Color(0f, 0f, 0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(92f, -90f), new Vector2(560f, 900f)); // Колонка меню.
            RuntimeKit.UiText("Kicker", _mainPanel, "LUNAR BOARD · КООПЕРАТИВНАЯ ЭКСПЕДИЦИЯ", RuntimeKit.UiFont(), 18, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -56f), new Vector2(620f, -20f)); // Надзаголовок.
            RuntimeKit.UiText("Title", _mainPanel, "LUNAR BOARD", RuntimeKit.UiFont(), 62, new Color(0.98f, 0.95f, 0.88f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -190f), new Vector2(700f, -84f), true); // v0.34: крупный стилизованный заголовок Lunar Board.
            RuntimeKit.UiPanel("TitleAccent", _mainPanel, Accent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -200f), new Vector2(300f, 6f)); // Акцентная линия под заголовком.
            RuntimeKit.UiPanel("TitleAccentCyan", _mainPanel, new Color(0.30f, 0.80f, 0.95f, 0.9f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(306f, -200f), new Vector2(70f, 6f)); // Бирюзовый сегмент.
            RuntimeKit.UiText("Subtitle", _mainPanel, "Лунная экспедиция: плоская Луна, дорога с чекпоинтами и фургон,\nкоторый летает в космос. Один экипаж. Одна дорога.", RuntimeKit.UiFont(), 20, new Color(0.82f, 0.86f, 0.92f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -282f), new Vector2(560f, -220f)); // Подзаголовок.
            // Кнопки. Если есть сохранение — первой показываем «Продолжить».
            float y = 370f; // Стартовая Y кнопок.
            if (SaveSystem.HasSave()) // Есть сохранение.
            {
                UiWidgets.MakeButton(_mainPanel, "ПРОДОЛЖИТЬ", 0f, y, 460f, 60f, () => { GameSession.ContinueGame(); }, 24); // Продолжить.
                y += 74f; // Сдвиг.
            }
            UiWidgets.MakeButton(_mainPanel, "ОДИНОЧНАЯ ИГРА", 0f, y, 460f, 60f, () => GameSession.StartNewGame(), 24); // Новая одиночная игра.
            y += 74f;
            UiWidgets.MakeButton(_mainPanel, "СОЗДАТЬ КОМНАТУ", 0f, y, 280f, 60f, OpenRoom, 19); // v0.32: хост-комната (StartHost + IP Radmin VPN + копирование).
            UiWidgets.MakeButton(_mainPanel, "ПРИСОЕДИНИТЬСЯ", 290f, y, 170f, 60f, OpenJoinDialog, 14); // v0.32: подключение к хосту по IPv4:7777.
            y += 74f;
            UiWidgets.MakeButton(_mainPanel, "ПЕРСОНАЖ", 0f, y, 460f, 60f, OpenCharacter, 24); // v0.26: кастомизация внешности, одежды и ника с 3D-превью.
            y += 74f;
            UiWidgets.MakeButton(_mainPanel, "НАСТРОЙКИ", 0f, y, 460f, 60f, OpenSettings, 24); // Настройки.
            y += 74f;
            UiWidgets.MakeButton(_mainPanel, "ВЫЙТИ", 0f, y, 460f, 60f, () => Application.Quit(), 24); // Выход.
            RuntimeKit.UiText("Footer", _mainPanel, "LUNAR BOARD · v0.34-dev · кооп по Radmin VPN (IPv4:7777) · 8 км · 4 биома · один экипаж", RuntimeKit.UiFont(), 15, Muted, TextAnchor.LowerLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 10f), new Vector2(600f, 40f)); // Подвал.

            // Панель «Создать комнату» (лобби хоста, v0.32).
            _roomPanel = RuntimeKit.UiPanel("RoomPanel", canvasGo.transform, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение.
            RectTransform room = RuntimeKit.UiPanel("Room", _roomPanel, new Color(0.05f, 0.09f, 0.15f, 0.985f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(920f, 650f)); // Центральная панель.
            RuntimeKit.UiText("Title", room, "LUNAR BOARD · КООПЕРАТИВНАЯ КОМНАТА (Radmin VPN / LAN)", RuntimeKit.UiFont(), 28, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -72f), new Vector2(-44f, -26f)); // Заголовок.
            RuntimeKit.UiText("Sub", room, "Сервер запущен (StartHost) и слушает все интерфейсы 0.0.0.0:7777 · клиенты подключаются по вашему IPv4", RuntimeKit.UiFont(), 15, Muted, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -102f), new Vector2(-44f, -78f)); // Подзаголовок.
            RuntimeKit.UiPanel("IpBox", room, new Color(0.10f, 0.15f, 0.23f, 0.95f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(44f, -118f), new Vector2(832f, 92f)); // Блок IP.
            _hostIpText = RuntimeKit.UiText("HostIp", room, "Ваш IPv4 (Radmin VPN): определяется...", RuntimeKit.UiFont(), 24, Ink, TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(64f, -160f), new Vector2(680f, -112f)); // IP крупно.
            _copyIpButton = UiWidgets.MakeButton(room, "СКОПИРОВАТЬ IP", 656f, 140f, 204f, 46f, CopyHostIp, 17); // Копирование IP в буфер обмена.
            _roomStatus = RuntimeKit.UiText("RoomStatus", room, "Ожидание игроков...", RuntimeKit.UiFont(), 17, Accent, TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -238f), new Vector2(-44f, -212f)); // Статус комнаты.
            for (int i = 0; i < 4; i++) // Строки слотов.
            {
                RuntimeKit.UiPanel("Slot" + i, room, new Color(0.10f, 0.15f, 0.23f, 0.95f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(44f, -274f - i * 54f), new Vector2(832f, 44f)); // Строка.
                _slotTexts[i] = RuntimeKit.UiText("SlotText" + i, room, "", RuntimeKit.UiFont(), 18, i == 0 ? Accent : Ink, TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(62f, -281f - i * 54f), new Vector2(860f, -241f - i * 54f)); // Текст строки.
            }
            _startHostButton = UiWidgets.MakeButton(room, "НАЧАТЬ ЭКСПЕДИЦИЮ", 44f, 536f, 440f, 54f, StartHostGame, 21); // Хост стартует игру для всех.
            UiWidgets.MakeButton(room, "← НАЗАД", 700f, 536f, 176f, 54f, CloseRoom, 20); // Назад (останавливает сервер).
            _roomFooter = RuntimeKit.UiText("RoomFooter", room, "Друзья в Radmin VPN вводят ваш IP и порт 7777 в окне «Присоединиться». Автосохранение каждые 15 минут — у хоста.", RuntimeKit.UiFont(), 14, Muted, TextAnchor.LowerLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(44f, 16f), new Vector2(-44f, 50f)); // Подсказка.
            _roomPanel.gameObject.SetActive(false); // Скрыта.

            // Всплывающее окно «Присоединиться» (клиент, v0.32).
            _joinPanel = RuntimeKit.UiPanel("JoinPanel", canvasGo.transform, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение.
            RectTransform jp = RuntimeKit.UiPanel("Join", _joinPanel, new Color(0.05f, 0.09f, 0.15f, 0.985f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(720f, 430f)); // Панель.
            RuntimeKit.UiText("Title", jp, "LUNAR BOARD · ПОДКЛЮЧЕНИЕ К КОМНАТЕ", RuntimeKit.UiFont(), 28, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -70f), new Vector2(-44f, -26f)); // Заголовок.
            RuntimeKit.UiText("Hint", jp, "Введите IPv4-адрес хоста в Radmin VPN (начинается на 26.) или IP:порт (по умолчанию 7777):", RuntimeKit.UiFont(), 15, Muted, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -112f), new Vector2(-44f, -84f)); // Подсказка.
            RectTransform ipBg = RuntimeKit.UiPanel("IpField", jp, new Color(0.10f, 0.15f, 0.23f, 0.95f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(44f, -136f), new Vector2(632f, 56f)); // Фон поля.
            _joinIpInput = ipBg.gameObject.AddComponent<InputField>(); // InputField.
            Text ipTxt = RuntimeKit.UiText("Text", ipBg, "", RuntimeKit.UiFont(), 22, Ink, TextAnchor.MiddleLeft, Vector2.zero, Vector2.one, new Vector2(14f, 2f), new Vector2(-14f, -2f)); ipTxt.supportRichText = false; ipTxt.raycastTarget = false; // Вводимый текст.
            Text ipPh = RuntimeKit.UiText("Placeholder", ipBg, "26.x.x.x:7777", RuntimeKit.UiFont(), 20, new Color(0.55f, 0.60f, 0.68f), TextAnchor.MiddleLeft, Vector2.zero, Vector2.one, new Vector2(14f, 2f), new Vector2(-14f, -2f)); ipPh.raycastTarget = false; // Плейсхолдер.
            _joinIpInput.targetGraphic = ipBg.GetComponent<Image>(); _joinIpInput.textComponent = ipTxt; _joinIpInput.placeholder = ipPh; // Связи.
            _joinIpInput.contentType = InputField.ContentType.Standard; _joinIpInput.lineType = InputField.LineType.SingleLine; _joinIpInput.characterLimit = 40; // Одна строка.
            _joinIpInput.caretColor = Ink; _joinIpInput.selectionColor = new Color(0.97f, 0.68f, 0.33f, 0.4f); // Каретка.
            _joinIpInput.text = CoopNetwork.LoadLastAddress(); // Автоподстановка последнего IP из PlayerPrefs.
            _joinStatus = RuntimeKit.UiText("JoinStatus", jp, "", RuntimeKit.UiFont(), 18, Ink, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -238f), new Vector2(-44f, -200f)); // Статус подключения.
            _joinConnectButton = UiWidgets.MakeButton(jp, "ПОДКЛЮЧИТЬСЯ", 44f, 340f, 320f, 56f, ConnectFromJoinDialog, 21); // Подключиться.
            _joinCancelButton = UiWidgets.MakeButton(jp, "ОТМЕНА", 378f, 340f, 190f, 56f, CancelJoinDialog, 20); // Отмена/закрыть.
            RuntimeKit.UiText("JoinFooter", jp, "Хост должен нажать «Создать комнату» и сообщить свой IPv4 из Radmin VPN. Порт по умолчанию — 7777.", RuntimeKit.UiFont(), 13, Muted, TextAnchor.LowerLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(44f, 14f), new Vector2(-44f, 44f)); // Подсказка.
            _joinPanel.gameObject.SetActive(false); // Скрыта.

            // Экран «Персонаж» (v0.26): кастомизация внешности/одежды/ника с живым 3D-превью.
            GameObject charGo = new GameObject("CharacterCustomization"); // Объект экрана.
            charGo.transform.SetParent(canvasGo.transform, false); // В Canvas.
            _character = charGo.AddComponent<CharacterCustomizationPanel>(); // Компонент.
            _character.Build(canvasGo.transform, transform, OnCharacterClosed); // Строим UI + 3D-сцену превью (v0.55: колбэк возвращает меню).

            // Панель настроек (создаётся последней, чтобы быть поверх).
            GameObject sp = new GameObject("SettingsPanel"); // Объект панели.
            sp.transform.SetParent(canvasGo.transform, false); // В Canvas.
            _settings = sp.AddComponent<SettingsPanel>(); // Компонент.
            _settings.Build(canvasGo.transform, null); // Строим (закрытие обрабатывает MainMenuController).
        }

        // Открывает экран «Персонаж» (v0.26).
        public void OpenCharacter()
        {
            if (_roomPanel != null) _roomPanel.gameObject.SetActive(false); // Комнату прячем.
            if (_settings != null && _settings.IsOpen) _settings.Close(); // Настройки прячем.
            if (_mainPanel != null) _mainPanel.gameObject.SetActive(false); // v0.55: кнопки главного меню не просвечивают сквозь окно персонажа.
            if (_leftShade != null) _leftShade.gameObject.SetActive(false); // Левая полоса меню тоже скрыта.
            if (_character != null) _character.Open(); // Показываем кастомизацию с 3D-превью.
        }

        // v0.55: окно персонажа закрылось — возвращаем основное меню.
        void OnCharacterClosed()
        {
            if (_mainPanel != null) _mainPanel.gameObject.SetActive(true);
            if (_leftShade != null) _leftShade.gameObject.SetActive(true);
        }

        // Открывает настройки.
        void OpenSettings()
        {
            _roomPanel.gameObject.SetActive(false); // Комнату прячем.
            if (_character != null && _character.IsOpen) _character.Close(); // Экран персонажа прячем.
            _settings.Open(); // Настройки поверх.
        }

        // Открывает лобби хоста: StartHost() (локальный сервер + клиент), определяет IPv4 Radmin VPN (26.x.x.x) и показывает его.
        public void OpenRoom()
        {
            _settings.Close(); // Настройки прячем, если были открыты.
            if (_character != null && _character.IsOpen) _character.Close(); // Экран персонажа прячем.
            if (_joinPanel != null) _joinPanel.gameObject.SetActive(false); // Окно клиента прячем.
            if (CoopNetwork.Role != CoopRole.Host || CoopNetwork.State != CoopConnectionState.Hosting) // Ещё не хостим — запускаем сервер+клиент.
            {
                if (CoopNetwork.State != CoopConnectionState.Offline) CoopNetwork.Shutdown(); // Закрываем прошлую попытку.
                bool ok = CoopNetwork.StartHost(CoopNetwork.DefaultPort); // StartHost(), слушаем 0.0.0.0:7777.
                if (!ok) { _roomPanel.gameObject.SetActive(true); _roomPanel.SetAsLastSibling(); RefreshLobbyUi(); return; } // Покажем ошибку в лобби.
            }
            _roomPanel.gameObject.SetActive(true); // Показываем комнату.
            _roomPanel.SetAsLastSibling(); // Поверх меню.
            _lobbyUiTimer = 0f; RefreshLobbyUi(); // Сразу обновляем IP/слоты.
        }

        // «Скопировать IP»: адрес хоста (IPv4:7777) в системный буфер обмена.
        public void CopyHostIp()
        {
            string text = CoopNetwork.CopyHostAddress(); // GUIUtility.systemCopyBuffer.
            if (_roomStatus != null) { _roomStatus.text = "IP скопирован в буфер обмена: " + text; _roomStatus.color = new Color(0.55f, 0.9f, 0.6f); } // Подтверждение.
        }

        // «Начать экспедицию»: команда клиентам загрузить сцену и локальный запуск у хоста.
        public void StartHostGame()
        {
            if (CoopNetwork.Role != CoopRole.Host) return; // Только хост.
            if (!CoopNetwork.StartGameAsHost()) { _roomStatus.text = "Не удалось начать игру: " + CoopNetwork.LastError; _roomStatus.color = new Color(1f, 0.55f, 0.45f); return; } // Ошибка.
            _roomPanel.gameObject.SetActive(false); // Лобби скрываем (сцена загрузится).
        }

        // Закрывает панель комнаты и останавливает сервер (если игра ещё не началась).
        public void CloseRoom()
        {
            if (CoopNetwork.Role == CoopRole.Host) CoopNetwork.Shutdown(); // Закрываем комнату.
            _roomPanel.gameObject.SetActive(false); // Прячем.
        }

        // Открывает окно «Присоединиться» (клиент): поле IP с автосохранением последнего адреса.
        public void OpenJoinDialog()
        {
            _settings.Close(); // Настройки прячем.
            if (_character != null && _character.IsOpen) _character.Close(); // Персонажа прячем.
            _roomPanel.gameObject.SetActive(false); // Лобби хоста прячем.
            if (CoopNetwork.Role == CoopRole.Host) CoopNetwork.Shutdown(); // Если были хостом — останавливаем сервер.
            if (_joinIpInput != null) _joinIpInput.text = CoopNetwork.LoadLastAddress(); // Последний IP из PlayerPrefs.
            if (_joinStatus != null) { _joinStatus.text = ""; _joinStatus.color = Ink; } // Сброс статуса.
            if (_joinCancelButton != null) { _joinCancelButton.GetComponentInChildren<Text>(true).text = "ОТМЕНА"; } // Подпись.
            _joinPanel.gameObject.SetActive(true); _joinPanel.SetAsLastSibling(); // Показываем поверх меню.
        }

        // Кнопка «Подключиться»: читаем IP, сохраняем в PlayerPrefs и вызываем StartClient().
        public void ConnectFromJoinDialog()
        {
            string input = _joinIpInput != null ? _joinIpInput.text : ""; // Введённый адрес.
            if (!CoopNetwork.ParseAddress(input, out _, out _)) { if (_joinStatus != null) { _joinStatus.text = "Ошибка: неверный IP-адрес (пример 26.12.34.56:7777)"; _joinStatus.color = new Color(1f, 0.55f, 0.45f); } return; } // Валидация.
            CoopNetwork.SaveLastAddress(input); // Автосохранение последнего IP.
            if (_joinStatus != null) { _joinStatus.text = "Подключение..."; _joinStatus.color = Accent; } // Статус.
            if (!CoopNetwork.StartClient(input)) { if (_joinStatus != null) { _joinStatus.text = CoopNetwork.LastError; _joinStatus.color = new Color(1f, 0.55f, 0.45f); } } // Ошибка запуска.
        }

        // «Отмена» в окне подключения: останавливает попытку и сбрасывает статус.
        public void CancelJoinDialog()
        {
            if (CoopNetwork.Role == CoopRole.Client || CoopNetwork.State == CoopConnectionState.Error) CoopNetwork.CancelConnect(); // Отменяем подключение/сбрасываем ошибку.
            if (_joinStatus != null) { _joinStatus.text = ""; _joinStatus.color = Ink; } // Чистый статус.
            if (_joinCancelButton != null) { _joinCancelButton.GetComponentInChildren<Text>(true).text = "ОТМЕНА"; } // Подпись.
            _joinPanel.gameObject.SetActive(false); // Закрываем окно.
        }

        // Обновляет лобби хоста: IP, статус, слоты игроков.
        void RefreshLobbyUi()
        {
            if (_roomPanel == null || !_roomPanel.gameObject.activeSelf) return; // Лобби не открыто.
            if (_hostIpText != null) _hostIpText.text = CoopNetwork.Role == CoopRole.Host ? ("Ваш IPv4 (Radmin VPN): " + CoopNetwork.HostAddressText) : ("Ошибка запуска сервера: " + CoopNetwork.LastError); // IP/ошибка.
            int count = CoopNetwork.ConnectedPlayerCount; if (count < 1 && CoopNetwork.Role == CoopRole.Host) count = 1; // Хост всегда в комнате.
            if (_roomStatus != null && !_roomStatus.text.StartsWith("IP скопирован", StringComparison.Ordinal)) // Не затираем подтверждение копирования.
            {
                _roomStatus.text = CoopNetwork.Role == CoopRole.Host ? ($"Сервер запущен · игроков: {count}/{CoopNetwork.MaxPlayers} · ожидание подключений (порт {CoopNetwork.Port})") : ("Ошибка: " + CoopNetwork.LastError); // Статус.
                _roomStatus.color = CoopNetwork.Role == CoopRole.Host ? Accent : new Color(1f, 0.55f, 0.45f); // Цвет.
            }
            for (int i = 0; i < _slotTexts.Length; i++) // Слоты.
            {
                if (_slotTexts[i] == null) continue; // Нет текста.
                if (i == 0) _slotTexts[i].text = "ХОСТ · вы · готов" + (CoopNetwork.Role == CoopRole.Host ? $" · {CoopNetwork.HostAddressText}" : ""); // Хост.
                else if (i < count && CoopNetwork.Role == CoopRole.Host) _slotTexts[i].text = $"ИГРОК {i + 1} · подключён · готов"; // Подключённый клиент.
                else _slotTexts[i].text = $"ИГРОК {i + 1} · свободно · ожидание подключения"; // Свободный слот.
            }
            if (_startHostButton != null) _startHostButton.interactable = CoopNetwork.Role == CoopRole.Host; // Старт доступен хосту.
        }

        // Обновляет окно клиента по состоянию CoopNetwork (Подключение... / Ошибка / Подключено).
        void RefreshJoinUi()
        {
            if (_joinPanel == null || !_joinPanel.gameObject.activeSelf || _joinStatus == null) return; // Окно не открыто.
            if (CoopNetwork.Role == CoopRole.Client && CoopNetwork.State == CoopConnectionState.Connecting) { _joinStatus.text = "Подключение..."; _joinStatus.color = Accent; } // Ждём.
            else if (CoopNetwork.State == CoopConnectionState.Error) { _joinStatus.text = string.IsNullOrEmpty(CoopNetwork.LastError) ? "Ошибка: сервер не найден" : CoopNetwork.LastError; _joinStatus.color = new Color(1f, 0.55f, 0.45f); } // Ошибка с кнопкой отмены.
            else if (CoopNetwork.Role == CoopRole.Client && CoopNetwork.State == CoopConnectionState.Connected) { _joinStatus.text = $"Подключено к {CoopNetwork.JoinAddress}:{CoopNetwork.Port}! Ожидание старта экспедиции хостом..."; _joinStatus.color = new Color(0.55f, 0.9f, 0.6f); } // Успех, ждём старт.
            if (_joinCancelButton != null) { Text ct = _joinCancelButton.GetComponentInChildren<Text>(true); if (ct != null) ct.text = CoopNetwork.State == CoopConnectionState.Error ? "ОТМЕНА" : (CoopNetwork.State == CoopConnectionState.Connected ? "ОТКЛЮЧИТЬСЯ" : "ОТМЕНА"); } // Подпись отмены.
        }

        // Esc закрывает настройки или комнату.
        void Update()
        {
            // v0.32: обновление статусов лобби/подключения (IP, слоты, «Подключение...», «Ошибка: сервер не найден»).
            _lobbyUiTimer -= Time.unscaledDeltaTime; // Таймер.
            if (_lobbyUiTimer <= 0f) { _lobbyUiTimer = 0.25f; RefreshLobbyUi(); RefreshJoinUi(); } // Обновляем 4 раза в секунду.
            if (SettingsPanelEscapeConsumed()) return; // Esc только что отменил переназначение — не закрываем панель.
            bool esc = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame; // Нажат Esc.
            if (!esc) return; // Не нажат.
            if (_character != null && _character.IsOpen) { _character.Close(); return; } // Закрываем экран персонажа.
            if (_settings != null && _settings.IsOpen) { _settings.Close(); return; } // Закрываем настройки.
            if (_joinPanel != null && _joinPanel.gameObject.activeSelf) { CancelJoinDialog(); return; } // Закрываем окно подключения/отменяем.
            if (_roomPanel != null && _roomPanel.gameObject.activeSelf) { CloseRoom(); return; } // Закрываем комнату (и останавливаем сервер).
        }

        // Проверяет, что Esc был съеден панелью настроек в этом кадре.
        bool SettingsPanelEscapeConsumed()
        {
            return _settings != null && (_settings.AwaitingRebind || _settings.ConsumedEscapeThisFrame); // Ждём клавишу или только что отменили.
        }
    }
}
