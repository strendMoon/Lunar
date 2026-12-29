using System; // Action.
using Unity.Netcode; // NetworkManager.
using UnityEngine; // Unity API.
using UnityEngine.UI; // Canvas, Button, Text.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>v1.15: читаемые названия причин гибели для экрана поражения.</summary>
    public static class DeathCauseText
    {
        public static string Describe(DamageCause cause)
        {
            switch (cause)
            {
                case DamageCause.Suffocation: return "Удушье — закончился кислород";
                case DamageCause.Vacuum: return "Разгерметизация скафандра (вакуум)";
                case DamageCause.Radiation: return "Радиационная буря";
                case DamageCause.Fall: return "Падение с высоты";
                case DamageCause.ToxicOcean: return "Погружение в токсичные воды сектора";
                default: return "Неизвестная причина";
            }
        }
    }

    /// <summary>
    /// v1.15: экран поражения «ВЫ ПОГИБЛИ ВО ВО ВРЕМЯ ЭКСПЕДИЦИИ». Полупрозрачный оверлей поверх мира, крупный заголовок,
    /// строка причины гибели и СТРОГО 3 кнопки: «Начать заново» (в коопе только хост), «Настройки», «Главное меню».
    /// Респавн на чекпоинте отсутствует: перезапуск возможен только кнопкой (одиночка/хост) с начала экспедиции.
    /// </summary>
    public class DeathScreen : MonoBehaviour
    {
        public static DeathScreen Instance { get; private set; } // Единственный экран поражения.
        public bool IsShowing => _active; // Показан ли экран поражения (включая открытые поверх него настройки).
        public bool SettingsOpen => _settings != null && _settings.IsOpen; // Открыто ли стандартное окно настроек.
        public bool RestartAllowed { get; private set; } // Доступен ли перезапуск (одиночка или хост коопа).
        public bool IsCoopDefeat { get; private set; } // Экран поражения в кооперативе (все игроки мертвы).
        public DamageCause LastCause { get; private set; } // Причина гибели.
        public bool RestartButtonVisible => _restartButton != null && _restartButton.gameObject.activeSelf; // v1.52: кнопка «Начать заново» видна только хосту/в одиночке.
        public Button RestartButton => _restartButton; // Кнопка 1 «Начать заново».
        public Button SettingsButton => _settingsButton; // Кнопка 2 «Настройки».
        public Button MainMenuButton => _mainMenuButton; // Кнопка 3 «Главное меню».
        public string TitleText => _title != null ? _title.text : ""; // Заголовок (для тестов).
        public string CauseText => _causeLine != null ? _causeLine.text : ""; // Строка причины (для тестов).
        public string InfoText => _info != null ? _info.text : ""; // Пояснение режима (для тестов).
        public string RestartButtonText => _restartButton != null ? (_restartButton.GetComponentInChildren<Text>(true) != null ? _restartButton.GetComponentInChildren<Text>(true).text : "") : ""; // Подпись кнопки 1.
        public const string DefeatTitle = "ВЫ ПОГИБЛИ ВО ВРЕМЯ ЭКСПЕДИЦИИ"; // Точный заголовок по ТЗ.
        // v1.52: верхняя надпись после гибели (до итогового окна поражения) — строго по центру, 15 px от верхнего края.
        public const float BannerTopOffsetPixels = 15f; // Отступ от верхнего края экрана, px (1920×1080 reference).
        public const string DeathBannerTitle = "ВЫ ПОГИБЛИ"; // Точный заголовок баннера.
        public const string DeathBannerHintCoop = "[ЛКМ] Наблюдать за напарником • [ESC] Меню"; // Подсказка в кооперативе.
        public const string DeathBannerHintSolo = "[ESC] Меню"; // Подсказка в одиночке (напарников нет).
        public const string ClientWaitStatus = "Ожидание решения хоста"; // v1.52: статус клиента в коопе.
        public bool BannerVisible => _bannerRoot != null && _bannerRoot.gameObject.activeSelf; // Виден ли верхний баннер «ВЫ ПОГИБЛИ».
        public string BannerTitle => _bannerTitle != null ? _bannerTitle.text : ""; // Текст заголовка баннера (для тестов).
        public string BannerHint => _bannerHint != null ? _bannerHint.text : ""; // Текст подсказки баннера (для тестов).
        public float BannerTopOffset => _bannerRoot != null ? -_bannerRoot.anchoredPosition.y : 0f; // Фактический отступ баннера от верха, px.

        bool _active; // Экран поражения активен.
        Canvas _canvas; // Canvas экрана поражения (sortingOrder 400).
        RectTransform _root, _panel; // Корневые элементы.
        Text _title, _causeLine, _info; // Тексты.
        Button _restartButton, _settingsButton, _mainMenuButton; // Строго три кнопки.
        SettingsPanel _settings; // Стандартное окно настроек (отдельный Canvas 410, вне иерархии экрана поражения).
        GameObject _settingsCanvasGo; // Отдельный Canvas настроек.
        GameObject _bannerCanvasGo; // v1.52: отдельный Canvas верхнего баннера «ВЫ ПОГИБЛИ» (sortingOrder 290 — под паузой 300 и поражением 400).
        RectTransform _bannerRoot; // Корень баннера (верх по центру, отступ 15 px).
        Text _bannerTitle, _bannerHint; // Заголовок и мелкая подсказка.

        static readonly Color Ink = new Color(0.96f, 0.94f, 0.88f); // Светлый текст.
        static readonly Color Muted = new Color(0.68f, 0.73f, 0.80f); // Второстепенный.
        static readonly Color Danger = new Color(0.90f, 0.30f, 0.20f); // Красный акцент.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f); // Оранжевый акцент.

        // Создаёт экран поражения (Canvas + 3 кнопки + отдельный Canvas стандартных настроек).
        public static DeathScreen Create()
        {
            UiWidgets.EnsureEventSystem(); // EventSystem для кликов.
            GameObject go = new GameObject("DeathScreen"); // Объект экрана.
            DeathScreen ds = go.AddComponent<DeathScreen>(); // Компонент.
            ds.Build(); // Строим UI.
            Instance = ds; // Регистрируем.
            return ds; // Готово.
        }

        void Build()
        {
            // --- Canvas экрана поражения (поверх HUD/паузы/наблюдателя) ---
            GameObject canvasGo = new GameObject("DeathCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Canvas.
            canvasGo.transform.SetParent(transform, false); // Дочерний объект.
            _canvas = canvasGo.GetComponent<Canvas>(); _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 400; // Поверх всего игрового HUD и паузы.
            CanvasScaler sc = canvasGo.GetComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // 1920×1080.
            _root = RuntimeKit.UiPanel("DeathRoot", canvasGo.transform, new Color(0.035f, 0.012f, 0.018f, 0.84f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Полупрозрачное затемнение с багровым оттенком.
            _panel = RuntimeKit.UiPanel("DeathPanel", _root, new Color(0.055f, 0.065f, 0.10f, 0.94f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900f, 600f)); // Центральная панель.
            RuntimeKit.UiPanel("TopAccent", _panel, Danger, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 4f)); // Красная полоса сверху.
            RuntimeKit.UiPanel("LeftAccent", _panel, new Color(0.97f, 0.68f, 0.33f, 0.55f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, 0f)); // Тонкая оранжевая линия слева.
            RuntimeKit.UiText("Overline", _panel, "ЭКСПЕДИЦИЯ ПРЕРВАНА · LUNAR BOARD", RuntimeKit.UiFont(), 15, new Color(0.86f, 0.56f, 0.42f), TextAnchor.UpperCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -50f), new Vector2(-40f, -24f)); // Надзаголовок.
            _title = RuntimeKit.UiText("Title", _panel, DefeatTitle, RuntimeKit.UiFont(), 42, Ink, TextAnchor.MiddleCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(50f, -158f), new Vector2(-50f, -74f)); // Крупный заголовок (точная строка ТЗ).
            _title.horizontalOverflow = HorizontalWrapMode.Wrap; _title.verticalOverflow = VerticalWrapMode.Overflow; _title.fontStyle = FontStyle.Bold; // Перенос на две строки при необходимости, жирный.
            _causeLine = RuntimeKit.UiText("Cause", _panel, "", RuntimeKit.UiFont(), 22, new Color(0.98f, 0.78f, 0.48f), TextAnchor.MiddleCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(60f, -206f), new Vector2(-60f, -166f)); // Строка причины гибели.
            _info = RuntimeKit.UiText("Info", _panel, "", RuntimeKit.UiFont(), 15, Muted, TextAnchor.MiddleCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(60f, -244f), new Vector2(-60f, -212f)); // Пояснение про респавн/хоста.
            RuntimeKit.UiPanel("Divider", _panel, new Color(1f, 1f, 1f, 0.10f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -258f), new Vector2(-140f, 1f)); // Разделитель.
            // --- СТРОГО 3 КНОПКИ: «Начать заново», «Настройки», «Главное меню» ---
            _restartButton = MakeDeathButton("Начать заново", 286f, RestartExpedition, true); // 1. Перезапуск текущей экспедиции (в коопе только хост).
            _settingsButton = MakeDeathButton("Настройки", 366f, OpenSettings, true); // 2. Стандартное окно настроек.
            _mainMenuButton = MakeDeathButton("Главное меню", 446f, GoMainMenu, true); // 3. Выход в главное меню.
            RuntimeKit.UiText("Hint", _panel, "Возврат на чекпоинт отключён · смерть окончательна в текущем забеге", RuntimeKit.UiFont(), 14, new Color(0.56f, 0.60f, 0.68f), TextAnchor.LowerCenter, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(40f, 24f), new Vector2(-40f, 52f)); // Нижняя подсказка (не кнопка).
            _root.gameObject.SetActive(false); // Скрыт до гибели.

            // --- v1.52: верхний баннер «ВЫ ПОГИБЛИ» (строго по центру, 15 px от верхнего края; под паузой и итоговым окном) ---
            _bannerCanvasGo = new GameObject("DeathBannerCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Отдельный Canvas баннера.
            _bannerCanvasGo.transform.SetParent(transform, false); // Дочерний объект.
            Canvas bCan = _bannerCanvasGo.GetComponent<Canvas>(); bCan.renderMode = RenderMode.ScreenSpaceOverlay; bCan.sortingOrder = 290; // Выше HUD (100) и наблюдателя (250), ниже паузы (300) и поражения (400).
            CanvasScaler bSc = _bannerCanvasGo.GetComponent<CanvasScaler>(); bSc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; bSc.referenceResolution = new Vector2(1920f, 1080f); bSc.matchWidthOrHeight = 0.5f; // Как у остальных панелей.
            _bannerRoot = RuntimeKit.UiPanel("DeathBanner", _bannerCanvasGo.transform, new Color(0f, 0f, 0f, 0f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -BannerTopOffsetPixels), new Vector2(1200f, 110f)); // Верх по центру, ровно 15 px от верхнего края.
            Image bImg = _bannerRoot.GetComponent<Image>(); if (bImg != null) bImg.raycastTarget = false; // Не перехватывает клики/ЛКМ.
            _bannerTitle = RuntimeKit.UiText("BannerTitle", _bannerRoot, DeathBannerTitle, RuntimeKit.UiFont(), 40, new Color(0.97f, 0.32f, 0.24f), TextAnchor.UpperCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -52f), new Vector2(0f, 0f), true); // Крупно «ВЫ ПОГИБЛИ».
            _bannerTitle.fontStyle = FontStyle.Bold; _bannerTitle.horizontalOverflow = HorizontalWrapMode.Overflow; _bannerTitle.raycastTarget = false; // Жирный, не ловит мышь.
            _bannerHint = RuntimeKit.UiText("BannerHint", _bannerRoot, DeathBannerHintCoop, RuntimeKit.UiFont(), 17, new Color(0.93f, 0.90f, 0.84f, 0.94f), TextAnchor.UpperCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -84f), new Vector2(0f, -58f), true); // Мелкая подсказка под заголовком.
            _bannerHint.horizontalOverflow = HorizontalWrapMode.Overflow; _bannerHint.raycastTarget = false; // Не ловит мышь.
            _bannerRoot.gameObject.SetActive(false); // Скрыт, пока игрок жив.

            // --- Стандартное окно настроек: отдельный Canvas 410 и отдельный корень (вне DeathScreen, чтобы на экране поражения было ровно 3 кнопки) ---
            _settingsCanvasGo = new GameObject("DeathSettingsCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Отдельный Canvas настроек.
            Canvas sCan = _settingsCanvasGo.GetComponent<Canvas>(); sCan.renderMode = RenderMode.ScreenSpaceOverlay; sCan.sortingOrder = 410; // Поверх экрана поражения.
            CanvasScaler sSc = _settingsCanvasGo.GetComponent<CanvasScaler>(); sSc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sSc.referenceResolution = new Vector2(1920f, 1080f); sSc.matchWidthOrHeight = 0.5f; // Масштаб как у остальных панелей.
            GameObject sp = new GameObject("DeathSettings"); sp.transform.SetParent(_settingsCanvasGo.transform, false); // Объект панели.
            _settings = sp.AddComponent<SettingsPanel>(); _settings.Build(_settingsCanvasGo.transform, OnSettingsClosed); // Стандартная панель настроек (аудио/графика/управление).
        }

        // Создаёт кнопку экрана поражения (ширина 520, высота 60, по центру панели).
        Button MakeDeathButton(string label, float yFromTop, Action onClick, bool interactable)
        {
            Button b = UiWidgets.MakeButton(_panel, label, 190f, yFromTop, 520f, 60f, onClick, 24, interactable); // Стандартная кнопка в стиле игры.
            Image img = b.GetComponent<Image>(); if (img != null) img.color = new Color(0.12f, 0.15f, 0.22f, 0.96f); // Чуть более тёмный фон под экран поражения.
            Text t = b.GetComponentInChildren<Text>(true); if (t != null) t.fontStyle = FontStyle.Normal; // Обычное начертание подписи.
            return b; // Готова.
        }

        // v1.52: показывает/прячет верхний баннер «ВЫ ПОГИБЛИ» с подсказкой (кооп — с ЛКМ-наблюдением, одиночка — только ESC).
        public void SetDeathBanner(bool visible, bool coop)
        {
            if (_bannerRoot == null) return; // UI ещё не построен.
            if (visible)
            {
                if (_bannerTitle != null) _bannerTitle.text = DeathBannerTitle; // Заголовок.
                if (_bannerHint != null) _bannerHint.text = coop ? DeathBannerHintCoop : DeathBannerHintSolo; // Подсказка по режиму.
                if (!_bannerRoot.gameObject.activeSelf) _bannerRoot.gameObject.SetActive(true); // Показываем.
            }
            else if (_bannerRoot.gameObject.activeSelf) _bannerRoot.gameObject.SetActive(false); // Прячем.
        }

        // Показывает экран поражения с причиной гибели. Вызывается DeathSystem, когда живых напарников не осталось (или одиночка).
        public void Show(DamageCause cause, bool coopDefeat, bool restartAllowed)
        {
            LastCause = cause; IsCoopDefeat = coopDefeat; RestartAllowed = restartAllowed; _active = true; // Состояние.
            SetDeathBanner(false, coopDefeat); // v1.52: итоговое окно перекрывает верхний баннер.
            if (_settings != null && _settings.IsOpen) _settings.Close(); // Закрываем настройки, если были открыты.
            if (_causeLine != null) _causeLine.text = "Причина гибели: " + DeathCauseText.Describe(cause); // Строка причины.
            if (_info != null) _info.text = coopDefeat ? (restartAllowed ? "Кооперативная экспедиция · перезапуск для всей комнаты доступен хосту" : ClientWaitStatus) : "Одиночная экспедиция · начните заново с самого начала маршрута"; // Пояснение режима (у клиента — статус ожидания хоста).
            RefreshRestartAvailability(); // Активность/видимость кнопки «Начать заново» (в коопе только у хоста).
            if (_panel != null) _panel.gameObject.SetActive(true); // Панель с кнопками.
            if (_root != null) _root.gameObject.SetActive(true); // Полупрозрачный оверлей поверх мира.
            if (_canvas != null) _canvas.enabled = true; // Canvas активен.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Курсор свободен для кнопок и настроек.
        }

        // Скрывает экран поражения (переход в режим наблюдателя или новая экспедиция).
        public void Hide()
        {
            _active = false; // Экран выключен.
            SetDeathBanner(false, false); // v1.52: баннер тоже скрываем (новая экспедиция/сброс).
            if (_settings != null && _settings.IsOpen) _settings.Close(); // Настройки закрываем.
            if (_root != null) _root.gameObject.SetActive(false); // Прячем оверлей.
        }

        // Обновляет доступность «Начать заново»: в одиночке/у хоста кнопка видна и активна, у клиента коопа скрыта (он видит статус «Ожидание решения хоста»).
        public void RefreshRestartAvailability()
        {
            if (_restartButton == null) return; // Кнопки ещё нет.
            if (_restartButton.gameObject.activeSelf != RestartAllowed) _restartButton.gameObject.SetActive(RestartAllowed); // v1.52: клиент коопа не видит кнопку рестарта.
            _restartButton.interactable = RestartAllowed; // Активность.
            Text t = _restartButton.GetComponentInChildren<Text>(true); if (t != null) t.color = RestartAllowed ? Ink : new Color(0.62f, 0.66f, 0.72f, 0.85f); // Серый текст у клиента.
        }

        // Открывает стандартное окно настроек поверх экрана поражения; при закрытии возвращаемся к экрану поражения.
        public void OpenSettings()
        {
            if (!_active || _settings == null) return; // Только с активного экрана поражения.
            if (_panel != null) _panel.gameObject.SetActive(false); // Прячем кнопки поражения, оставляя затемнение.
            _settings.Open(); // Стандартное окно настроек (свой Canvas 410).
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Курсор для настроек.
        }

        // Колбэк SettingsPanel: настройки закрыты.
        void OnSettingsClosed()
        {
            if (!_active) return; // Экран поражения уже скрыт — ничего не возвращаем.
            if (_panel != null) _panel.gameObject.SetActive(true); // Возвращаем панель с 3 кнопками.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Курсор остаётся свободным.
        }

        // Кнопка 1: «Начать заново» — перезапуск текущей экспедиции с самого начала (в коопе — только хост, для всей комнаты).
        public void RestartExpedition()
        {
            if (!RestartAllowed) { RefreshRestartAvailability(); return; } // Клиент коопа не может перезапускать.
            Hide(); // Прячем экран.
            Time.timeScale = 1f; AudioListener.pause = false; // Реальное время и звук для новой сцены.
            bool listening = PauseMenu.IsMultiplayerListening; // v1.41: активная сетевая сессия (NetworkManager.IsListening), а не только флаг роли.
            if (listening) // Кооператив: перезапуск строго через сетевой менеджер сцен, только сервер/хост.
            {
                if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return; // Защита от вызова на клиенте.
                CoopNetwork.RestartExpeditionAsHost(); // NetworkManager.SceneManager.LoadScene: все подключённые игроки остаются в комнате и перезагружаются вместе с хостом.
            }
            else GameSession.RestartExpedition(); // Одиночная экспедиция — сброс текущей ветки и перезагрузка сцены.
        }

        // Кнопка 3: «Главное меню».
        public void GoMainMenu()
        {
            Hide(); // Прячем экран.
            Time.timeScale = 1f; AudioListener.pause = false; // Снимаем возможную паузу.
            GameSession.GoToMainMenu(); // Штатный выход в главное меню (закрывает кооп-сессию, грузит MainMenu).
        }

        // Esc на экране поражения: если открыты настройки — SettingsPanel закроет их сам; сам экран поражения Esc не закрывает.
        void Update()
        {
            if (!_active) return; // Не показан.
            if (!GameUI.IsAnyUIOpen) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; } // Курсор всегда свободен на экране поражения.
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null; // Ссылка.
            if (_settingsCanvasGo != null) Destroy(_settingsCanvasGo); // Убираем отдельный Canvas настроек.
            if (_bannerCanvasGo != null) Destroy(_bannerCanvasGo); // v1.52: убираем Canvas баннера.
        }
    }
}
