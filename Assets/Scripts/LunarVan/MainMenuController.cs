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
        public bool UsingMaterializedScene { get; private set; } // v0.58: true — меню загружено из испечённой сцены MainMenu.unity и привязано к готовым объектам (без генерации с нуля).
        // --- v0.32: кооперативное лобби (хост) и подключение по IPv4 (Radmin VPN / LAN) ---
        RectTransform _joinPanel; // Всплывающее окно «Присоединиться».
        InputField _joinIpInput; // Поле ввода IP/порта хоста.
        Text _joinStatus; // Статус подключения/ошибка.
        Text _roomStatus; // Статус комнаты хоста.
        Text _hostIpText; // Отображаемый IPv4 хоста.
        Text _roomFooter; // Подсказка внизу лобби.
        Text _coopSaveInfo; // v1.12: строка прогресса кооп-сейва (чекпоинт, экспедиция, дата) в окне «Создать комнату».
        Button _continueHostButton, _mainContinueButton; // v1.12: «Продолжить кооп-экспедицию» и кнопка «Продолжить» главного меню (только соло-сейв).
        int _coopSaveUiTick; // v1.12: обновление строки кооп-сейва раз в ~1 с (не читаем файл каждый тик лобби).
        readonly Text[] _slotTexts = new Text[4]; // Тексты 4 слотов лобби.
        Button _joinCancelButton, _copyIpButton, _startHostButton, _joinConnectButton; // Кнопки.
        RectTransform _disconnectPanel; // v1.44: модальное окно «Соединение разорвано: хост завершил сессию».
        Text _disconnectText; // Текст уведомления.
        Button _disconnectOkButton; // Кнопка «ОК».
        public RectTransform DisconnectNoticePanel => _disconnectPanel; // Доступ для тестов.
        public Text DisconnectNoticeText => _disconnectText; // Текст для тестов.
        public Button DisconnectNoticeOkButton => _disconnectOkButton; // Кнопка «ОК» для тестов.
        public bool IsDisconnectNoticeOpen => _disconnectPanel != null && _disconnectPanel.gameObject.activeSelf; // Открыто ли уведомление.
        float _lobbyUiTimer; // Таймер обновления лобби.
        public RectTransform RoomPanel => _roomPanel; // Доступ для тестов.
        public RectTransform JoinPanel => _joinPanel; // Доступ для тестов.
        public InputField JoinIpInput => _joinIpInput; // Поле IP.
        public Text JoinStatusText => _joinStatus; // Статус подключения.
        public Text HostIpText => _hostIpText; // IP хоста.
        public Text RoomStatusText => _roomStatus; // Статус комнаты.
        public Text[] LobbySlotTexts => _slotTexts; // Слоты лобби.
        public Button JoinCancelButton => _joinCancelButton; public Button CopyIpButton => _copyIpButton; public Button StartHostButton => _startHostButton; public Button JoinConnectButton => _joinConnectButton; // Кнопки для тестов.
        public Button MainContinueButton => _mainContinueButton; // v1.12: кнопка «Продолжить» (только одиночный сейв).
        public Button ContinueHostButton => _continueHostButton; // v1.12: кнопка «Продолжить кооп-экспедицию» в окне «Создать комнату».
        public Text CoopSaveInfoText => _coopSaveInfo; // v1.12: строка прогресса/времени кооп-сейва.
        public bool CoopContinueAvailable => SaveSystem.HasSave(SaveBranch.Multiplayer); // v1.12: есть ли save_coop.json.
        public bool SoloContinueAvailable => SaveSystem.HasSave(SaveBranch.Singleplayer); // v1.12: есть ли save_solo.json.
        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f); // Светлый текст.
        static readonly Color Muted = new Color(0.72f, 0.77f, 0.84f); // Второстепенный.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f); // Оранжевый акцент.

        void Awake()
        {
            Time.timeScale = 1f; AudioListener.pause = false; // v1.14: снимаем возможную паузу времени и слушателя.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // В меню курсор виден.
            GameSettings.Load(); // Читаем настройки (сохранённый QualityIndex игрока не меняем).
            CharacterProfile.Load(); // v0.26: загружаем профиль персонажа (ник, внешность, одежда) из PlayerPrefs.
            GameSettings.MenuUltraOverride = true; // v1.36: главное меню всегда на Ультра — Bloom/Emission метеорита независимо от настроек игрока.
            GameSettings.ApplyAll(); // Применяем звук/графику/управление (графика — профиль Ультра).
            if (HasMaterializedScene()) { BindMaterializedScene(); MainMenuBackdropBuilder.EnsureRuntimeEffects(transform); } // v0.58: в сцене уже есть готовый Canvas/камера/экраны — только привязываем ссылки и обработчики; v0.90: Bloom камеры меню.
            else { BuildBackdrop(); BuildUi(); UiWidgets.EnsureEventSystem(); MainMenuBackdropBuilder.EnsureRuntimeEffects(transform); } // Фолбэк для пустой сцены (старый рантайм-режим).
            RefreshMainContinueButton(); // v1.12: «Продолжить» проверяет и грузит ТОЛЬКО одиночный сейв (save_solo.json).
            Time.timeScale = 1f; AudioListener.pause = false; // v1.44: меню всегда в реальном времени.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // v1.44: курсор свободен.
            EnsureDisconnectNotice(); // v1.44: создаём окно уведомления об обрыве связи.
            string notice = CoopNetwork.ConsumeMainMenuNotice(); // v1.44: если клиента выбросило из-за отключения хоста — показываем сообщение.
            if (!string.IsNullOrEmpty(notice)) ShowDisconnectNotice(notice); // Всплывающее окно с кнопкой «ОК».
        }

        // v1.44: создаёт скрытое модальное окно уведомления о разрыве соединения (поверх всех панелей главного меню).
        void EnsureDisconnectNotice()
        {
            if (_disconnectPanel != null || _canvas == null) return; // Уже создано / нет Canvas.
            _disconnectPanel = RuntimeKit.UiPanel("DisconnectNoticePanel", _canvas.transform, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение всего экрана.
            RectTransform box = RuntimeKit.UiPanel("DisconnectNotice", _disconnectPanel, new Color(0.05f, 0.09f, 0.15f, 0.985f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(820f, 340f)); // Центральная панель.
            RuntimeKit.UiPanel("TopAccent", box, Accent, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(-72f, 4f)); // Акцентная линия сверху.
            RuntimeKit.UiText("Title", box, "LUNAR BOARD · СОЕДИНЕНИЕ", RuntimeKit.UiFont(), 20, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -64f), new Vector2(-44f, -28f)); // Заголовок.
            _disconnectText = RuntimeKit.UiText("Message", box, CoopNetwork.HostDisconnectedNotice, RuntimeKit.UiFont(), 26, Ink, TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(44f, 92f), new Vector2(-44f, -108f)); // Текст уведомления.
            _disconnectOkButton = UiWidgets.MakeButton(box, "ОК", 300f, 238f, 220f, 58f, CloseDisconnectNotice, 22); // Кнопка «ОК».
            _disconnectPanel.gameObject.SetActive(false); // Изначально скрыто.
        }

        // v1.44: показывает модальное окно «Соединение разорвано: хост завершил сессию» с кнопкой «ОК».
        public void ShowDisconnectNotice(string message)
        {
            EnsureDisconnectNotice(); if (_disconnectPanel == null) return; // Нет UI.
            if (_joinPanel != null) _joinPanel.gameObject.SetActive(false); // Прячем окно подключения.
            if (_roomPanel != null) _roomPanel.gameObject.SetActive(false); // Прячем лобби.
            if (_settings != null && _settings.IsOpen) _settings.Close(); // Настройки.
            if (_character != null && _character.IsOpen) _character.Close(); // Персонажа.
            if (_mainPanel != null) _mainPanel.gameObject.SetActive(true); if (_leftShade != null) _leftShade.gameObject.SetActive(true); // Основное меню на фоне.
            if (_disconnectText != null) _disconnectText.text = string.IsNullOrEmpty(message) ? CoopNetwork.HostDisconnectedNotice : message; // Текст.
            _disconnectPanel.gameObject.SetActive(true); _disconnectPanel.SetAsLastSibling(); // Поверх всего.
            Time.timeScale = 1f; AudioListener.pause = false; Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Реальное время/курсор.
        }

        // v1.44: закрывает окно уведомления по кнопке «ОК»/Esc.
        public void CloseDisconnectNotice()
        {
            if (_disconnectPanel != null) _disconnectPanel.gameObject.SetActive(false); // Скрываем.
            RefreshMainContinueButton(); // Актуализируем кнопки меню.
        }

        void OnDestroy()
        {
            GameSettings.MenuUltraOverride = false; // v1.36: при выходе из меню возвращаем игровой профиль игрока (QualityIndex не менялся).
        }

        // v0.58: проверяет, что сцена уже материализована (есть MenuCanvas и MenuCamera, созданные Editor-скриптом запекания).
        public bool HasMaterializedScene() => transform.Find("MenuCanvas") != null && transform.Find("MenuCamera") != null;

        // v0.58: вызывается Editor-скриптом Tools → Lunar Board → Bake All Scenes & Prefabs в Edit Mode: строит фон, Canvas и все экраны в сцене.
        public void BakeSceneInEditor()
        {
            if (HasMaterializedScene()) return; // Уже построено в сцене.
            BuildBackdrop(); BuildUi(); UiWidgets.EnsureEventSystem(); // Материализуем всю иерархию меню в редактируемые объекты сцены.
        }

        // v0.58: привязка к существующим объектам материализованной сцены MainMenu.unity (никакого дублирующего спавна UI/камеры/фона при Play).
        public void BindMaterializedScene()
        {
            UsingMaterializedScene = true; // Метка для тестов/отладки.
            Transform canvasT = transform.Find("MenuCanvas"); _canvas = canvasT != null ? canvasT.GetComponent<Canvas>() : null; // Canvas.
            if (_canvas == null) return; // Нет Canvas.
            _leftShade = canvasT.Find("LeftShade") as RectTransform; _mainPanel = canvasT.Find("MainPanel") as RectTransform; // Левая полоса и колонка кнопок.
            // --- Главные кнопки: переподключаем обработчики ---
            WireButton(_mainPanel, "Btn_ПРОДОЛЖИТЬ", () => GameSession.ContinueGame()); WireButton(_mainPanel, "Btn_ОДИНОЧНАЯ ИГРА", () => GameSession.StartNewGame()); WireButton(_mainPanel, "Btn_СОЗДАТЬ КОМНАТУ", OpenRoom); WireButton(_mainPanel, "Btn_ПРИСОЕДИНИТЬСЯ", OpenJoinDialog); WireButton(_mainPanel, "Btn_ПЕРСОНАЖ", OpenCharacter); WireButton(_mainPanel, "Btn_НАСТРОЙКИ", OpenSettings); WireButton(_mainPanel, "Btn_ВЫЙТИ", () => Application.Quit()); // Кнопки.
            _mainContinueButton = FindButton(_mainPanel, "Btn_ПРОДОЛЖИТЬ"); RefreshMainContinueButton(); // v1.12: «Продолжить» — только одиночный сейв (save_solo.json), иначе скрыта и неактивна.
            // --- Лобби хоста ---
            _roomPanel = canvasT.Find("RoomPanel") as RectTransform; if (_roomPanel != null)
            {
                Transform room = _roomPanel.Find("Room"); _hostIpText = FindText(room, "HostIp"); _roomStatus = FindText(room, "RoomStatus"); _roomFooter = FindText(room, "RoomFooter"); _copyIpButton = FindButton(room, "Btn_СКОПИРОВАТЬ IP"); // Ссылки.
                _coopSaveInfo = FindText(room, "CoopSaveInfo"); // v1.12: строка прогресса кооп-сейва.
                _continueHostButton = FindButton(room, "Btn_ПРОДОЛЖИТЬ КООП-ЭКСПЕДИЦИЮ"); // v1.12: продолжить кооп-экспедицию из save_coop.json.
                _startHostButton = FindButton(room, "Btn_НОВАЯ КООП-ЭКСПЕДИЦИЯ") ?? FindButton(room, "Btn_НАЧАТЬ ЭКСПЕДИЦИЮ"); // v1.12: новая кооп-экспедиция (чистый save_coop.json, одиночный сейв не трогается).
                for (int i = 0; i < 4; i++) _slotTexts[i] = FindText(room, "SlotText" + i); // Слоты.
                WireButton(room, "Btn_СКОПИРОВАТЬ IP", CopyHostIp); WireButton(room, "Btn_НОВАЯ КООП-ЭКСПЕДИЦИЯ", StartHostGame); WireButton(room, "Btn_НАЧАТЬ ЭКСПЕДИЦИЮ", StartHostGame); WireButton(room, "Btn_ПРОДОЛЖИТЬ КООП-ЭКСПЕДИЦИЮ", StartHostContinueGame); WireButton(room, "Btn_← НАЗАД", CloseRoom); // Обработчики.
                RefreshCoopSaveUi(); // v1.12: прогресс/доступность продолжения кооп-экспедиции.
                _roomPanel.gameObject.SetActive(false); // Скрыто до открытия.
            }
            // --- Окно «Присоединиться» ---
            _joinPanel = canvasT.Find("JoinPanel") as RectTransform; if (_joinPanel != null)
            {
                Transform jp = _joinPanel.Find("Join"); Transform ipField = jp != null ? jp.Find("IpField") : null; _joinIpInput = ipField != null ? ipField.GetComponent<InputField>() : null; _joinStatus = FindText(jp, "JoinStatus"); // Поле IP и статус.
                _joinConnectButton = FindButton(jp, "Btn_ПОДКЛЮЧИТЬСЯ"); _joinCancelButton = FindButton(jp, "Btn_ОТМЕНА"); // Кнопки.
                WireButton(jp, "Btn_ПОДКЛЮЧИТЬСЯ", ConnectFromJoinDialog); WireButton(jp, "Btn_ОТМЕНА", CancelJoinDialog); // Обработчики.
                _joinPanel.gameObject.SetActive(false); // Скрыто до открытия.
            }
            // --- Экран «Персонаж» (UI + 3D-превью уже в сцене) ---
            Transform charT = canvasT.Find("CharacterCustomization"); _character = charT != null ? charT.GetComponent<CharacterCustomizationPanel>() : null; if (_character != null) _character.BindExisting(canvasT, transform, OnCharacterClosed); // Привязка.
            // --- Панель настроек ---
            Transform spT = canvasT.Find("SettingsPanel"); _settings = spT != null ? spT.GetComponent<SettingsPanel>() : null; if (_settings != null) _settings.BindExisting(canvasT, null); // Привязка.
            UiWidgets.EnsureEventSystem(); // EventSystem уже в сцене — просто гарантируем корректный модуль ввода.
        }

        // v0.58: поиск дочернего Transform по имени на любой глубине.
        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null; if (root.name == name) return root; for (int i = 0; i < root.childCount; i++) { Transform r = FindDeep(root.GetChild(i), name); if (r != null) return r; } return null;
        }
        static Text FindText(Transform root, string name) { Transform t = FindDeep(root, name); return t != null ? t.GetComponent<Text>() : null; }
        static Button FindButton(Transform root, string name) { Transform t = FindDeep(root, name); return t != null ? t.GetComponent<Button>() : null; }
        static void WireButton(Transform root, string name, UnityEngine.Events.UnityAction action) { Button b = FindButton(root, name); if (b == null) return; b.onClick.RemoveAllListeners(); b.onClick.AddListener(action); }
        static void TurnButton(Transform root, string name, bool on) { Button b = FindButton(root, name); if (b != null) b.gameObject.SetActive(on); }

        // Строит тематический фон: звёздное небо, Земля, лунный горизонт, камни и свет.
        // v0.90: живой 3D-фон меню — экспоненциальный туман и мягкий горизонт с горами, туманность/Млечный Путь,
        // голубое свечение атмосферы Земли, актуальный броневик LunarRover.prefab с фарами/габаритами,
        // раскалённый метеорит на 30% пути к броневику (левитация 3с/3с + огненно-дымный шлейф и искры).
        void BuildBackdrop()
        {
            MainMenuBackdropBuilder.Build(transform);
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
            // v0.58: кнопка «Продолжить» всегда присутствует в материализованной сцене; при отсутствии сохранения скрыта (BindMaterializedScene / эта строка).
            Button contBtn = UiWidgets.MakeButton(_mainPanel, "ПРОДОЛЖИТЬ", 0f, y, 460f, 60f, () => { GameSession.ContinueGame(); }, 24); _mainContinueButton = contBtn; RefreshMainContinueButton(); y += 74f; // v1.12: Продолжить — только одиночный сейв (save_solo.json), место зарезервировано.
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
            RuntimeKit.UiText("Footer", _mainPanel, "LUNAR BOARD · v1.17.0 · кооп по Radmin VPN (IPv4:7777) · остров 6×10 км · серпантин 12,9 км · 4 биома", RuntimeKit.UiFont(), 15, Muted, TextAnchor.LowerLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 10f), new Vector2(600f, 40f)); // Подвал.

            // Панель «Создать комнату» (лобби хоста, v0.32).
            _roomPanel = RuntimeKit.UiPanel("RoomPanel", canvasGo.transform, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение.
            RectTransform room = RuntimeKit.UiPanel("Room", _roomPanel, new Color(0.05f, 0.09f, 0.15f, 0.985f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(920f, 720f)); // Центральная панель (v1.12: выше — добавлен выбор кооп-экспедиции).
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
            _coopSaveInfo = RuntimeKit.UiText("CoopSaveInfo", room, "", RuntimeKit.UiFont(), 15, Muted, TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -530f), new Vector2(-44f, -500f)); // v1.12: прогресс/чекпоинт/время кооп-сейва.
            _continueHostButton = UiWidgets.MakeButton(room, "ПРОДОЛЖИТЬ КООП-ЭКСПЕДИЦИЮ", 44f, 552f, 410f, 52f, StartHostContinueGame, 17); // v1.12: продолжить из save_coop.json (только если файл есть).
            _startHostButton = UiWidgets.MakeButton(room, "НОВАЯ КООП-ЭКСПЕДИЦИЯ", 466f, 552f, 410f, 52f, StartHostGame, 18); // v1.12: чистая кооп-экспедиция (save_solo.json не трогается).
            UiWidgets.MakeButton(room, "← НАЗАД", 44f, 616f, 220f, 44f, CloseRoom, 18); // Назад (останавливает сервер).
            _roomFooter = RuntimeKit.UiText("RoomFooter", room, "Друзья в Radmin VPN вводят ваш IP и порт 7777 в окне «Присоединиться». Сохранение кооп-экспедиции (save_coop.json) — только у хоста: инвентари всех игроков восстанавливаются при повторном входе.", RuntimeKit.UiFont(), 13, Muted, TextAnchor.LowerLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(44f, 16f), new Vector2(-44f, 50f)); // Подсказка.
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
            _lobbyUiTimer = 0f; RefreshCoopSaveUi(); RefreshLobbyUi(); // Сразу обновляем IP/слоты и прогресс кооп-сейва (v1.12).
        }

        // «Скопировать IP»: адрес хоста (IPv4:7777) в системный буфер обмена.
        public void CopyHostIp()
        {
            string text = CoopNetwork.CopyHostAddress(); // GUIUtility.systemCopyBuffer.
            if (_roomStatus != null) { _roomStatus.text = "IP скопирован в буфер обмена: " + text; _roomStatus.color = new Color(0.55f, 0.9f, 0.6f); } // Подтверждение.
        }

        // v1.12: «Новая кооп-экспедиция» — чистит ТОЛЬКО save_coop.json (save_solo.json не трогается) и запускает игру для всех.
        public void StartHostGame() { StartHostGameInternal(false); }

        // v1.12: «Продолжить кооп-экспедицию» — хост загружает save_coop.json (мир, чекпоинт, буря, фургон, инвентари всех игроков).
        public void StartHostContinueGame()
        {
            if (!SaveSystem.HasSave(SaveBranch.Multiplayer)) { if (_roomStatus != null) { _roomStatus.text = "Кооп-сохранение не найдено — начните новую кооп-экспедицию"; _roomStatus.color = new Color(1f, 0.55f, 0.45f); } return; } // Нет сейва.
            StartHostGameInternal(true); // Продолжение.
        }

        // Общий запуск экспедиции хостом: continueCoop=false — новая, true — из save_coop.json.
        void StartHostGameInternal(bool continueCoop)
        {
            if (CoopNetwork.Role != CoopRole.Host) return; // Только хост.
            if (!CoopNetwork.StartGameAsHost(continueCoop)) { if (_roomStatus != null) { _roomStatus.text = "Не удалось начать игру: " + CoopNetwork.LastError; _roomStatus.color = new Color(1f, 0.55f, 0.45f); } return; } // Ошибка.
            _roomPanel.gameObject.SetActive(false); // Лобби скрываем (сцена загрузится).
        }

        // v1.12: обновляет кнопку «Продолжить» главного меню — она проверяет ТОЛЬКО одиночный сейв Saves/Singleplayer/save_solo.json.
        public void RefreshMainContinueButton()
        {
            if (_mainContinueButton == null) _mainContinueButton = FindButton(_mainPanel, "Btn_ПРОДОЛЖИТЬ"); // Ссылка (материализованная сцена/рантайм).
            bool hasSolo = SaveSystem.HasSave(SaveBranch.Singleplayer); // Только одиночная ветка.
            if (_mainContinueButton != null) { _mainContinueButton.gameObject.SetActive(hasSolo); _mainContinueButton.interactable = hasSolo; } // Неактивна/скрыта, если соло-сейва нет.
        }

        // v1.12: обновляет блок выбора кооп-экспедиции в окне «Создать комнату»: доступность «Продолжить» и прогресс/чекпоинт/время сейва.
        public void RefreshCoopSaveUi()
        {
            SaveSummary sum = SaveSystem.GetSummary(SaveBranch.Multiplayer); // Сводка save_coop.json.
            if (_coopSaveInfo != null) { _coopSaveInfo.text = SaveSystem.DescribeSummary(sum); _coopSaveInfo.color = sum.exists ? new Color(0.62f, 0.90f, 0.68f) : Muted; } // Прогресс/чекпоинт/дата.
            if (_continueHostButton != null) // Кнопка «Продолжить кооп-экспедицию».
            {
                _continueHostButton.interactable = sum.exists; // Только если save_coop.json существует.
                Text t = _continueHostButton.GetComponentInChildren<Text>(true); if (t != null) t.color = sum.exists ? Ink : new Color(0.65f, 0.68f, 0.73f); // Подпись/цвет.
            }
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
            _coopSaveUiTick++; if ((_coopSaveUiTick & 3) == 0) RefreshCoopSaveUi(); // v1.12: раз в секунду обновляем прогресс кооп-сейва (не читаем файл 4 раза в секунду).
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
            if (_lobbyUiTimer <= 0f) { _lobbyUiTimer = 0.25f; RefreshMainContinueButton(); RefreshLobbyUi(); RefreshJoinUi(); } // Обновляем 4 раза в секунду (v1.12: + доступность «Продолжить» по наличию save_solo.json).
            if (SettingsPanelEscapeConsumed()) return; // Esc только что отменил переназначение — не закрываем панель.
            bool esc = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame; // Нажат Esc.
            if (IsDisconnectNoticeOpen) { if (esc) CloseDisconnectNotice(); return; } // v1.44: пока открыто уведомление — Esc закрывает только его.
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
