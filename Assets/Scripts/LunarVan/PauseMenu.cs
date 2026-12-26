using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Keyboard.
using UnityEngine.UI; // Canvas, Text.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Меню паузы по Esc: Продолжить, Настройки, В главное меню, Сохранить.</summary>
    public class PauseMenu : MonoBehaviour
    {
        public static PauseMenu Instance; // Текущее меню паузы (одно на игру).
        public bool IsOpen { get; private set; } // Открыта ли пауза.
        WorldBootstrap _world; // Мир.
        Canvas _canvas; // Canvas паузы (sortingOrder 300).
        RectTransform _root, _pausePanel; // Корень и панель кнопок.
        SettingsPanel _settings; // Панель настроек.
        Text _status; // Строка «Сохранено / ошибка».
        Button _replayTutorialButton; // v0.19: кнопка «Повторить обучение».
        public Button ReplayTutorialButton => _replayTutorialButton; // Доступ для тестов/отладки.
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
            UiWidgets.MakeButton(_pausePanel, "ПРОДОЛЖИТЬ", 44f, 128f, 472f, 58f, Close, 22); // Продолжить.
            UiWidgets.MakeButton(_pausePanel, "НАСТРОЙКИ", 44f, 198f, 472f, 58f, OpenSettings, 22); // Настройки.
            UiWidgets.MakeButton(_pausePanel, "В ГЛАВНОЕ МЕНЮ", 44f, 268f, 472f, 58f, GoMainMenu, 22); // В меню.
            UiWidgets.MakeButton(_pausePanel, "СОХРАНИТЬ", 44f, 338f, 472f, 58f, SaveNow, 22); // Сохранить.
            _replayTutorialButton = UiWidgets.MakeButton(_pausePanel, "ПОВТОРИТЬ ОБУЧЕНИЕ", 44f, 406f, 472f, 50f, ReplayTutorial, 20); // v0.19: повторить «Бортовой инструктаж».
            _status = RuntimeKit.UiText("Status", _pausePanel, "", RuntimeKit.UiFont(), 16, Muted, TextAnchor.UpperLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(44f, 44f), new Vector2(-44f, 118f)); // Статус сохранения.
            RuntimeKit.UiText("Hint", _pausePanel, "Esc — продолжить · настройки применяются сразу", RuntimeKit.UiFont(), 14, Muted, TextAnchor.LowerRight, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(44f, 16f), new Vector2(-44f, 42f)); // Подсказка.

            // Настройки (создаются последними и открываются поверх паузы).
            GameObject sp = new GameObject("PauseSettings"); // Объект.
            sp.transform.SetParent(canvasGo.transform, false); // В Canvas паузы.
            _settings = sp.AddComponent<SettingsPanel>(); // Компонент.
            _settings.Build(canvasGo.transform, OnSettingsClosed); // Строим; при закрытии возвращаемся к панели паузы.
            _root.gameObject.SetActive(false); // Пауза скрыта.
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
            _root.gameObject.SetActive(true); // Показываем Canvas паузы.
            _settings.Close(); // Настройки закрыты (если были открыты).
            _pausePanel.gameObject.SetActive(true); // Панель кнопок.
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

        // Повторно запускает вводное обучение (кнопка «Повторить обучение» в паузе) и закрывает паузу.
        public void ReplayTutorial()
        {
            if (_world == null || _world.Tutorial == null) return; // Обучение недоступно.
            Close(); // Закрываем паузу и возвращаем управление.
            _world.Tutorial.ReplayTutorial(); // Запускаем «Бортовой инструктаж» с шага 1.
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
