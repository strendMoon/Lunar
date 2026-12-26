using System; // Action для построения кнопок.
using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Keyboard.
using UnityEngine.UI; // Canvas, Text, VerticalLayoutGroup, LayoutElement.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Меню паузы по Esc: Продолжить, Начать заново, Сохранить, Настройки, Главное меню (VerticalLayoutGroup).</summary>
    public class PauseMenu : MonoBehaviour
    {
        public static PauseMenu Instance; // Текущее меню паузы (одно на игру).
        public bool IsOpen { get; private set; } // Открыта ли пауза.
        WorldBootstrap _world; // Мир.
        Canvas _canvas; // Canvas паузы (sortingOrder 300).
        RectTransform _root, _pausePanel; // Корень и панель кнопок.
        SettingsPanel _settings; // Панель настроек.
        Text _status; // Строка «Сохранено / ошибка».
        RectTransform _buttons; // v0.53: вертикальный контейнер кнопок (VerticalLayoutGroup).
        Button _continueButton, _restartButton, _saveButton, _settingsButton, _mainMenuButton; // Кнопки в строгом порядке сверху вниз.
        public RectTransform ButtonsRoot => _buttons; // Доступ для тестов/отладки.
        public Button ContinueButton => _continueButton; // 1. Продолжить.
        public Button RestartButton => _restartButton; // 2. Начать заново (в мультиплеере — только хост).
        public Button SaveButton => _saveButton; // 3. Сохранить (строго над «Главное меню»).
        public Button SettingsButton => _settingsButton; // 4. Настройки.
        public Button MainMenuButton => _mainMenuButton; // 5. Главное меню.
        public bool RestartAllowed => !CoopNetwork.IsCoopActive || CoopNetwork.IsHost; // v0.53: перезапуск доступен в одиночке и только хосту в мультиплеере.
        // v0.54: панель кооперативной сессии перенесена с игрового HUD внутрь меню паузы (статус Хост/Клиент, IP:порт Radmin VPN, игроки 1/4, кнопка копирования).
        RectTransform _coopPanel; Text _coopStatus, _coopCopyFeedback; Button _copyIpButton; // Элементы кооп-панели паузы.
        public RectTransform CoopPanel => _coopPanel; // Доступ для тестов/отладки.
        public Text CoopStatusText => _coopStatus; // Текст статуса кооп-сессии (роль, IP:порт, игроки).
        public Button CopyIpButton => _copyIpButton; // Кнопка «Скопировать IP» в паузе.
        public Text CoopCopyFeedbackText => _coopCopyFeedback; // Подтверждение копирования IP.
        bool _vanInputBeforePause; // Включён ли был ввод фургона до паузы.
        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f); // Текст.
        static readonly Color Muted = new Color(0.70f, 0.75f, 0.82f); // Второстепенный.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f); // Акцент.

        // Создаёт меню паузы для мира.
        public static PauseMenu Create(WorldBootstrap world)
        {
            UiWidgets.EnsureEventSystem(); // EventSystem для кликов.
            GameObject go = new GameObject("PauseMenu"); // Объект.
            PauseMenu pm = go.AddComponent<PauseMenu>(); // Компонент.
            pm._world = world; // Ссылка на мир.
            pm.Build(); // Строим UI.
            Instance = pm; // Запоминаем.
            return pm; // Возвращаем.
        }

        // Строит Canvas, панель и настройки.
        void Build()
        {
            GameObject canvasGo = new GameObject("PauseCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Canvas.
            canvasGo.transform.SetParent(transform, false); // Дочерний объект.
            _canvas = canvasGo.GetComponent<Canvas>(); // Компонент.
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 300; // Поверх HUD.
            CanvasScaler sc = canvasGo.GetComponent<CanvasScaler>(); // Масштабирование.
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // 1920×1080.
            _root = RuntimeKit.UiPanel("PauseRoot", canvasGo.transform, new Color(0f, 0f, 0f, 0.68f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение.
            _pausePanel = RuntimeKit.UiPanel("PausePanel", _root, new Color(0.05f, 0.09f, 0.15f, 0.985f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(560f, 640f)); // Панель.
            RuntimeKit.UiText("Title", _pausePanel, "ПАУЗА", RuntimeKit.UiFont(), 36, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -72f), new Vector2(-44f, -28f)); // Заголовок.
            RuntimeKit.UiText("Sub", _pausePanel, "LUNAR BOARD · экспедиция приостановлена. Мир ждёт.", RuntimeKit.UiFont(), 17, Muted, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -106f), new Vector2(-44f, -76f)); // Подзаголовок.
            // v0.53: кнопки паузы в вертикальном списке (VerticalLayoutGroup) в строгом порядке сверху вниз:
            // 1) Продолжить · 2) Начать заново · 3) Сохранить · 4) Настройки · 5) Главное меню. Кнопка «Повторить обучение» удалена.
            _buttons = RuntimeKit.UiPanel("PauseButtons", _pausePanel, new Color(0f, 0f, 0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(44f, -128f), new Vector2(472f, 346f)); // Контейнер кнопок.
            Image buttonsBg = _buttons.GetComponent<Image>(); if (buttonsBg != null) buttonsBg.raycastTarget = false; // Прозрачный фон не ловит клики.
            VerticalLayoutGroup vlg = _buttons.gameObject.AddComponent<VerticalLayoutGroup>(); // Вертикальная раскладка.
            vlg.padding = new RectOffset(0, 0, 0, 0); vlg.spacing = 12f; vlg.childAlignment = TextAnchor.UpperCenter; // Отступы/выравнивание.
            vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false; // Кнопки одинаковой ширины, высота из LayoutElement.
            _continueButton = MakePauseButton("ПРОДОЛЖИТЬ", Close, 22); // 1. Продолжить.
            _restartButton = MakePauseButton("НАЧАТЬ ЗАНОВО", RestartExpedition, 22); // 2. Начать заново.
            _saveButton = MakePauseButton("СОХРАНИТЬ", SaveNow, 22); // 3. Сохранить (строго над «Главное меню»).
            _settingsButton = MakePauseButton("НАСТРОЙКИ", OpenSettings, 22); // 4. Настройки (в паузе есть).
            _mainMenuButton = MakePauseButton("В ГЛАВНОЕ МЕНЮ", GoMainMenu, 22); // 5. Главное меню.
            LayoutRebuilder.ForceRebuildLayoutImmediate(_buttons); // Сразу раскладываем кнопки по порядку сверху вниз.
            // v0.54: блок кооперативной сессии внутри меню паузы (под списком кнопок; в одиночной игре скрыт).
            _coopPanel = RuntimeKit.UiPanel("CoopInfoPanel", _pausePanel, new Color(0.04f, 0.07f, 0.12f, 0.82f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(44f, -478f), new Vector2(472f, 140f)); // Панель кооп-сессии.
            RuntimeKit.UiText("CoopTitle", _coopPanel, "КООПЕРАТИВНАЯ СЕССИЯ · RADMIN VPN", RuntimeKit.UiFont(), 13, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -34f), new Vector2(-16f, -8f)); // Заголовок блока.
            _coopStatus = RuntimeKit.UiText("CoopStatus", _coopPanel, "", RuntimeKit.UiFont(), 15, new Color(0.86f, 0.92f, 1f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -96f), new Vector2(-16f, -38f)); // Статус: роль, IP:порт, игроки.
            _coopCopyFeedback = RuntimeKit.UiText("CoopCopyFeedback", _coopPanel, "", RuntimeKit.UiFont(), 13, new Color(0.55f, 0.9f, 0.6f), TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -126f), new Vector2(266f, -96f)); // Подтверждение копирования.
            _copyIpButton = UiWidgets.MakeButton(_coopPanel, "СКОПИРОВАТЬ IP", 282f, 96f, 174f, 32f, CopyCoopIp, 13); // Кнопка копирования IP в один клик.
            _coopPanel.gameObject.SetActive(false); // По умолчанию (одиночка) блок скрыт; включает RefreshCoopPanel().
            _status = RuntimeKit.UiText("Status", _pausePanel, "", RuntimeKit.UiFont(), 16, Muted, TextAnchor.UpperLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(44f, 44f), new Vector2(-44f, 100f)); // Статус сохранения.
            RuntimeKit.UiText("Hint", _pausePanel, "Esc — продолжить · настройки применяются сразу", RuntimeKit.UiFont(), 14, Muted, TextAnchor.LowerRight, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(44f, 16f), new Vector2(-44f, 42f)); // Подсказка.

            // Настройки (создаются последними и открываются поверх паузы).
            GameObject sp = new GameObject("PauseSettings"); // Объект.
            sp.transform.SetParent(canvasGo.transform, false); // В Canvas паузы.
            _settings = sp.AddComponent<SettingsPanel>(); // Компонент.
            _settings.Build(canvasGo.transform, OnSettingsClosed); // Строим; при закрытии возвращаемся к панели паузы.
            _root.gameObject.SetActive(false); // Пауза скрыта.
            RefreshCoopPanel(); // v0.54: если запущена кооп-сессия — панель кооп-статуса сразу видна в паузе.
        }

        // v0.53: создаёт кнопку паузы внутри VerticalLayoutGroup с одинаковой высотой 58 px и растяжением по ширине контейнера.
        Button MakePauseButton(string label, Action onClick, int fontSize)
        {
            Button b = UiWidgets.MakeButton(_buttons, label, 0f, 0f, 472f, 58f, onClick, fontSize); // Кнопка в общем стиле.
            LayoutElement le = b.gameObject.AddComponent<LayoutElement>(); // Параметры для VerticalLayoutGroup.
            le.preferredHeight = 58f; le.minHeight = 58f; le.preferredWidth = 472f; le.flexibleWidth = 1f; le.flexibleHeight = 0f; // Высота/ширина.
            return b; // Готова.
        }

        // Открывает паузу.
        public void Open()
        {
            if (IsOpen) return; // Уже открыта.
            IsOpen = true; // Флаг.
            Time.timeScale = 0f; // Останавливаем игровое время (одиночный прототип).
            GameUI.ApplyCursorState(true); // v0.41: показываем курсор (None + visible).
            if (_world != null && _world.Van != null) // Если фургон есть.
            {
                _vanInputBeforePause = _world.Van.InputEnabled; // Запоминаем ввод.
                _world.Van.InputEnabled = false; // Блокируем управление фургоном.
            }
            _status.text = SaveSystem.HasSave() ? "Сохранение: " + SaveSystem.SlotPath() : "Сохранений пока нет"; // Показываем путь.
            _status.color = Muted; // Обычный цвет статуса сохранения.
            if (_coopCopyFeedback != null) _coopCopyFeedback.text = ""; // Сброс подтверждения копирования IP.
            _root.gameObject.SetActive(true); // Показываем Canvas паузы.
            _settings.Close(); // Настройки закрыты (если были открыты).
            _pausePanel.gameObject.SetActive(true); // Панель кнопок.
            RefreshRestartAvailability(); // v0.53: в мультиплеере «Начать заново» активна только у хоста.
            RefreshCoopPanel(); // v0.54: статус Хост/Клиент, IP Radmin VPN, игроки 1/4 и кнопка копирования внутри паузы.
        }

        // v0.54: обновляет кооперативный блок в меню паузы (в одиночке скрыт, в мультиплеере — статус Хост/Клиент, IP:порт, игроки N/4 и кнопка «Скопировать IP»).
        public void RefreshCoopPanel()
        {
            bool coop = CoopNetwork.Role == CoopRole.Host || CoopNetwork.Role == CoopRole.Client; // Активна ли кооп-сессия (хост или клиент).
            if (_coopPanel != null) _coopPanel.gameObject.SetActive(coop); // Показываем блок только в кооперативе.
            if (_pausePanel != null) _pausePanel.sizeDelta = new Vector2(560f, coop ? 784f : 640f); // В кооперативе панель паузы выше — под кнопками размещается блок сессии.
            if (!coop || _coopStatus == null) return; // В одиночке текст не нужен.
            int count = CoopNetwork.ConnectedPlayerCount; if (count < 1 && CoopNetwork.Role == CoopRole.Host) count = 1; // Хост всегда в комнате (минимум 1/4).
            _coopStatus.text = FormatCoopStatus(CoopNetwork.Role, CoopNetwork.Role == CoopRole.Host ? CoopNetwork.HostIp : CoopNetwork.JoinAddress, CoopNetwork.Port, count, CoopNetwork.MaxPlayers); // Статус Хост/Клиент + IP:порт + игроки N/4 (без дублирования порта).
            if (_copyIpButton != null) _copyIpButton.gameObject.SetActive(true); // Кнопка копирования IP.
        }

        // v0.54: форматтер текста кооп-блока для паузы (вынесен для тестов/клиентского вида): статус Хост/Клиент, IP:порт Radmin VPN, игроки N/4.
        public static string FormatCoopStatus(CoopRole role, string address, int port, int players, int maxPlayers)
        {
            if (role == CoopRole.Host) return $"КООП · ВЫ ХОСТ · {address}:{port} (Radmin VPN)\nИгроков: {players}/{maxPlayers} · автосохранение у хоста"; // Хост.
            if (role == CoopRole.Client) return $"КООП · ВЫ КЛИЕНТ · {address}:{port} (Radmin VPN)\nИгроков: {players}/{maxPlayers} · хост ведёт мир и бурю"; // Клиент.
            return ""; // Оффлайн.
        }

        // v0.54: копирует IP:порт хоста Radmin VPN в системный буфер обмена в один клик и показывает подтверждение.
        public void CopyCoopIp()
        {
            if (CoopNetwork.Role != CoopRole.Host && CoopNetwork.Role != CoopRole.Client) return; // Только в кооп-сессии.
            string copied = CoopNetwork.CopyHostAddress(); // Копируем HostAddressText (хост: свой IP:порт; клиент: адрес хоста).
            if (_coopCopyFeedback != null) _coopCopyFeedback.text = "IP скопирован: " + copied; // Подтверждение.
            RefreshCoopPanel(); // Актуализируем текст (число игроков/роль).
        }

        // v0.53: включает/выключает кнопку «Начать заново» в зависимости от роли в мультиплеере (одиночка/хост — активна, клиент — нет).
        public void RefreshRestartAvailability()
        {
            if (_restartButton == null) return; // Кнопки ещё нет.
            bool allowed = RestartAllowed; // Одиночная игра или хост комнаты.
            _restartButton.interactable = allowed; // Активность.
            Text t = _restartButton.GetComponentInChildren<Text>(true); if (t != null) t.color = allowed ? new Color(0.96f, 0.94f, 0.87f) : new Color(0.65f, 0.68f, 0.73f); // Серый текст у клиента.
        }

        // Закрывает паузу и возвращает игру.
        public void Close()
        {
            if (!IsOpen) return; // Не открыта.
            IsOpen = false; // Флаг.
            Time.timeScale = 1f; // Возвращаем время.
            if (!GameUI.IsAnyUIOpen) GameUI.ApplyCursorState(false); // v0.41: прячем курсор, если не открыт другой UI.
            if (_world != null && _world.Van != null && _world.Player != null) // Если мир жив.
            {
                _world.Van.InputEnabled = _vanInputBeforePause && _world.Player.Mode == PlayerMode.Driving && !_world.IsLaunching; // Восстанавливаем ввод, если всё ещё за рулём.
            }
            _settings.Close(); // Настройки закрыты.
            _root.gameObject.SetActive(false); // Прячем Canvas.
        }

        // Открывает настройки поверх паузы.
        void OpenSettings()
        {
            _pausePanel.gameObject.SetActive(false); // Прячем кнопки паузы.
            _settings.Open(); // Показываем настройки.
        }

        // Колбэк SettingsPanel: настройки закрылись.
        void OnSettingsClosed()
        {
            if (IsOpen) _pausePanel.gameObject.SetActive(true); // Если пауза ещё открыта — возвращаем кнопки.
        }

        // Сохраняет игру в основной слот.
        void SaveNow()
        {
            if (_world == null) return; // Нет мира.
            SaveData data = _world.CreateSaveData(); // Собираем снимок.
            bool ok = SaveSystem.Save(data); // Пишем JSON.
            _status.text = ok ? "Сохранено: " + SaveSystem.SlotPath() + " · " + data.savedAt : "Ошибка сохранения — подробности в консоли"; // Статус.
            _status.color = ok ? new Color(0.55f, 0.9f, 0.6f) : new Color(1f, 0.55f, 0.45f); // Цвет статуса.
            if (ok) _world.UI.Toast("Игра сохранена (хост и игроки, инвентарь, фургон, чекпоинты)", 3f); // Тост (под паузой не виден, но пригодится).
        }

        // v0.53: «Начать заново» — сбрасывает прогресс текущей сессии и перезагружает игровую сцену с самого начала.
        // В мультиплеере активна только у хоста: хост рассылает клиентам команду перезагрузки через сетевую сессию (Radmin VPN).
        public void RestartExpedition()
        {
            if (_world == null) return; // Нет мира.
            if (CoopNetwork.IsCoopActive && !CoopNetwork.IsHost) { RefreshRestartAvailability(); return; } // Клиент не может перезапускать.
            IsOpen = false; // Снимаем флаг паузы.
            if (_settings != null) _settings.Close(); // Закрываем настройки.
            _root.gameObject.SetActive(false); // Прячем Canvas.
            Time.timeScale = 1f; // Возвращаем время (новая сцена стартует без паузы).
            if (CoopNetwork.IsCoopActive && CoopNetwork.IsHost) CoopNetwork.RestartExpeditionAsHost(); // Мультиплеер: хост перезапускает сцену для всей комнаты.
            else GameSession.RestartExpedition(); // Одиночная игра: сброс сессии, удаление текущего сейва и перезагрузка сцены.
        }

        // Выход в главное меню.
        void GoMainMenu()
        {
            IsOpen = false; // Сбрасываем флаг.
            if (_settings != null) _settings.Close(); // Настройки.
            _root.gameObject.SetActive(false); // Прячем.
            Time.timeScale = 1f; // Возвращаем время.
            GameSession.GoToMainMenu(); // Грузим главное меню.
        }

        // Каждый кадр обрабатывает Esc: настройки → пауза → открытие паузы.
        void Update()
        {
            bool esc = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame; // Нажат Esc.
            if (_settings != null && _settings.IsOpen) // Настройки открыты.
            {
                if (_settings.AwaitingRebind || _settings.ConsumedEscapeThisFrame) return; // Ждём клавишу/только что отменили — не закрываем.
                if (esc) _settings.Close(); // Esc закрывает настройки (и возвращает панель паузы).
                return; // Пока настройки открыты, паузу не трогаем.
            }
            if (IsOpen) // Пауза открыта.
            {
                RefreshRestartAvailability(); // Роль в мультиплеере могла измениться — обновляем доступность «Начать заново».
                RefreshCoopPanel(); // v0.54: обновляем счётчик игроков/статус кооп-сессии в паузе.
                if (esc) Close(); // Esc закрывает паузу.
                return; // Иначе ничего.
            }
            if (_world == null || _world.Player == null) return; // Мир ещё не готов.
            if (!esc) return; // Esc не нажат.
            if (_world.UI == null || _world.UI.InventoryOpen || _world.UI.NoteOpen || _world.UI.MapOpen || _world.UI.CraftOpen) return; // Другие окна обрабатывают Esc сами.
            if (CraftingSystem.EscConsumedFrame == Time.frameCount) return; // Esc уже обработан окном крафта в этом кадре — пауза не открывается.
            if (_world.IsLaunching || _world.Player.enabled == false) return; // Во время ролика перелёта пауза не нужна.
            Open(); // Открываем паузу.
        }

        // При уничтожении объекта сбрасываем ссылку и время.
        void OnDestroy()
        {
            if (Instance == this) Instance = null; // Ссылка.
            Time.timeScale = 1f; // На всякий случай.
        }
    }
}
