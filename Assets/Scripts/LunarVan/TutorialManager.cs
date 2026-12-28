using UnityEngine; // MonoBehaviour, Canvas, CanvasGroup, Color.
using UnityEngine.InputSystem; // Keyboard (F1).
using UnityEngine.UI; // Text, Image, Button.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Вводное стартовое обучение «Бортовой инструктаж»: компактная полупрозрачная панель с 4 шагами,
    /// явная кнопка «Пропустить обучение» и горячая клавиша F1. Не блокирует управление и обзор (обычный Canvas без затемнения).
    /// Флаг isTutorialCompleted и список подсказок сохраняются в данных сессии (SaveData v0.19).
    /// </summary>
    public class TutorialManager : MonoBehaviour
    {
        public const int StepCount = 4; // Четыре шага обучения.

        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f, 1f); // Основной текст.
        static readonly Color Muted = new Color(0.70f, 0.75f, 0.82f, 1f); // Второстепенный.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f, 1f); // Оранжевый акцент.
        static readonly Color Cyan = new Color(0.42f, 0.86f, 1f, 1f); // Бирюзовый акцент ассистента.
        public static readonly Color PanelBg = new Color(0.04f, 0.07f, 0.12f, 0.82f); // Полупрозрачная панель.

        // Тексты шагов (короткие задачи «Бортового инструктажа»).
        static readonly string[] Titles =
        {
            "ОСНОВЫ И ГЕРМЕТИЧНОСТЬ",
            "РЕСУРСЫ И КРИСТАЛЛЫ",
            "ВЕРСТАК И КРАФТ",
            "ЦЕЛЬ МАРШРУТА"
        };
        static readonly string[] Bodies =
        {
            "Внутри броневика с закрытой дверью и всеми бронешторками (герметичная кабина) безопасно: кислород не расходуется. Шлем — постоянная часть скафандра; снаружи расходуется кислород баллона (заправляйте кристаллами) — следите за баллоном.",
            "Собирайте ресурсы вдоль старой колеи и в точках интереса в стороне. Кристаллы заправляют баллон кислорода (+45%) и батарею броневика (+35%).",
            "В салоне подойдите к верстаку и нажмите E: переработайте ресурсы в компоненты и скрафтите Фильтр от радиации или Ремкомплект для броневика.",
            "Едьте по ориентирам и старой колее от чекпоинта к чекпоинту, проверяйте почтоматы и следите за датчиком бури. На финише заправьте модуль и нажмите M."
        };

        public static TutorialManager Instance { get; private set; } // Текущий менеджер обучения.
        public bool IsActive { get; private set; } // Идёт ли обучение сейчас.
        public int CurrentStep => _stepIndex + 1; // Текущий шаг 1..4.
        public bool IsPanelVisible => _panel != null && _panel.gameObject.activeSelf; // Показана ли панель.
        public float PanelBackgroundAlpha => _panelImage != null ? _panelImage.color.a : 0f; // Полупрозрачность панели (0.82).
        public string StepTitleText => _title != null ? _title.text : ""; // Заголовок шага.
        public string StepBodyText => _body != null ? _body.text : ""; // Текст шага.
        public string StepCounterText => _stepCounter != null ? _stepCounter.text : ""; // «ШАГ 1 / 4».
        public Button SkipButton => _skipButton; // Кнопка «Пропустить обучение».
        public Button NextButton => _nextButton; // Кнопка «Далее / Завершить».
        public Canvas Canvas => _canvas; // Canvas обучения.

        WorldBootstrap _world; // Мир.
        Canvas _canvas; // Отдельный Canvas (sortingOrder 90 — под модальными окнами).
        RectTransform _panel; // Панель инструктажа.
        Image _panelImage; // Фон панели.
        Text _title, _body, _stepCounter, _hint; // Тексты.
        Button _skipButton, _nextButton; // Кнопки.
        Text _nextLabel; // Подпись кнопки «Далее/Завершить».
        int _stepIndex; // 0..3.

        // Инициализация из WorldBootstrap.Start (после загрузки/старта сессии).
        public void Initialize(WorldBootstrap world)
        {
            _world = world; // Запоминаем мир.
            Instance = this; // Текущий экземпляр.
            Build(); // Строим компактную панель.
            if (_world != null && _world.IsTutorialCompleted) // Обучение уже пройдено/пропущено в сохранении — не запускаем.
            {
                IsActive = false; ApplyVisibility(false); return;
            }
            StartTutorial(); // Новая сессия/незавершённое обучение — запускаем с шага 1.
        }

        // Строит отдельный Canvas и компактную полупрозрачную панель справа (не перекрывает центр и HUD).
        void Build()
        {
            GameObject canvasGo = new GameObject("TutorialCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Canvas обучения.
            canvasGo.transform.SetParent(transform, false); // Дочерний объект.
            _canvas = canvasGo.GetComponent<Canvas>(); // Компонент.
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 90; // Под модальными окнами (UI 100, крафт 150, пауза 300).
            CanvasScaler sc = canvasGo.GetComponent<CanvasScaler>(); // Масштабирование.
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // Как у основного UI.
            _panel = RuntimeKit.UiPanel("TutorialPanel", canvasGo.transform, PanelBg, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-22f, 10f), new Vector2(440f, 286f)); // Панель справа по центру.
            _panelImage = _panel.GetComponent<Image>(); if (_panelImage != null) _panelImage.raycastTarget = false; // Фон не перехватывает клики/обзор.
            P("TopLine", PanelLineColor(), 0f, 0f, 440f, 3f); // Бирюзовая линия сверху.
            P("TopAccent", Accent, 0f, 0f, 110f, 3f); // Оранжевый сегмент.
            T("Header", "LUNAR BOARD · БОРТОВОЙ ИНСТРУКТАЖ", 13, Cyan, TextAnchor.UpperLeft, 20f, 14f, 280f, 22f, true); // Заголовок.
            _stepCounter = T("StepCounter", "ШАГ 1 / 4", 13, Accent, TextAnchor.UpperRight, 270f, 14f, 150f, 22f); // Счётчик шагов.
            _title = T("Title", Titles[0], 19, Accent, TextAnchor.UpperLeft, 20f, 48f, 400f, 28f, true); // Заголовок шага.
            _body = T("Body", Bodies[0], 15, Ink, TextAnchor.UpperLeft, 20f, 84f, 400f, 118f); // Текст шага.
            _body.lineSpacing = 1.12f; // Читаемость.
            _nextButton = UiWidgets.MakeButton(_panel, "ДАЛЕЕ [ENTER]", 20f, 212f, 190f, 44f, NextStep, 15); // v0.41: заметная кнопка перехода/завершения.
            _nextLabel = _nextButton != null ? _nextButton.GetComponentInChildren<Text>() : null; // Подпись кнопки.
            _skipButton = UiWidgets.MakeButton(_panel, "ПРОПУСТИТЬ [F1]", 220f, 212f, 200f, 44f, SkipTutorial, 14); // v0.41: кнопка пропуска рядом.
            _hint = T("Hint", "Enter / N — далее · F1 — пропустить · шаги сменяются сами при действии", 12, Muted, TextAnchor.MiddleLeft, 20f, 260f, 400f, 18f); // Подсказка.
            ApplyVisibility(false); // По умолчанию скрыта до решения Initialize.
        }

        static Color PanelLineColor() => new Color(0.30f, 0.80f, 0.95f, 0.85f); // Бирюзовая линия.

        // Панель в координатах от левого верхнего угла родителя (x вправо, y вниз).
        RectTransform P(string name, Color color, float x, float y, float w, float h)
        {
            RectTransform rt = RuntimeKit.UiPanel(name, _panel, color, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(w, h)); // Панель.
            Image img = rt.GetComponent<Image>(); if (img != null) img.raycastTarget = false; // Декоративные линии не ловят клики.
            return rt; // Готово.
        }

        // Текст в координатах от левого верхнего угла родителя.
        Text T(string name, string content, int size, Color color, TextAnchor anchor, float x, float y, float w, float h, bool shadow = false)
        {
            return RuntimeKit.UiText(name, _panel, content, RuntimeKit.UiFont(), size, color, anchor, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y - h), new Vector2(x + w, -y), shadow); // Текст.
        }

        // Запускает обучение с первого шага (новая сессия).
        public void StartTutorial()
        {
            IsActive = true; _stepIndex = 0; // Первый шаг.
            ApplyVisibility(true); // Показываем панель.
            RefreshStep(); // Заполняем тексты.
        }

        // Повторное прохождение «Бортового инструктажа» (вызов из кода; в меню паузы кнопки повтора больше нет — v0.53).
        public void ReplayTutorial()
        {
            if (_world != null) _world.IsTutorialCompleted = false; // Пока идёт повтор — флаг снова false (сохранится true после завершения/пропуска).
            StartTutorial(); // С первого шага.
            if (_world != null && _world.UI != null) _world.UI.Toast("Повтор обучения: «Бортовой инструктаж»", 3f); // Сообщение.
        }

        // Переход к следующему шагу; на последнем шаге — завершение обучения.
        public void NextStep()
        {
            if (!IsActive) return; // Обучение не идёт.
            if (_stepIndex >= StepCount - 1) { CompleteTutorial(false); return; } // Последний шаг — завершаем.
            AdvanceToStep(_stepIndex + 1); // Следующий.
        }

        // Пропуск обучения по кнопке «Пропустить обучение» или F1: мгновенно завершает обучение и ставит флаг.
        public void SkipTutorial()
        {
            if (!IsActive) return; // Уже завершено/скрыто.
            CompleteTutorial(true); // Мгновенное завершение.
        }

        // Завершает обучение, записывает isTutorialCompleted = true в сессию и сохраняет флаг.
        void CompleteTutorial(bool skipped)
        {
            IsActive = false; // Обучение завершено.
            if (_world != null) _world.IsTutorialCompleted = true; // Флаг сессии (попадёт в автосейв/чекпоинт и текущее сохранение).
            ApplyVisibility(false); // Прячем панель.
            if (_world != null && _world.UI != null) _world.UI.Toast(skipped ? "Обучение пропущено. Хорошей экспедиции!" : "Бортовой инструктаж завершён. Хорошей экспедиции!", 3.5f); // Сообщение.
            bool saved = false; // Сохранён ли флаг в файл текущей сессии.
            if (_world != null && _world.AutoSave != null) saved = _world.AutoSave.SaveNow("tutorial", false); // Сразу сохраняем флаг в JSON (без индикатора).
            if (!saved && _world != null && _world.Player != null && _world.Van != null && !(CoopNetwork.IsCoopActive && !CoopNetwork.IsHost)) // v0.41: резервная запись, даже если AutoSave ещё не готов; v1.12: в коопе клиент не сохраняет.
            {
                SaveData data = _world.CreateSaveData(); data.saveReason = "tutorial"; SaveSystem.Save(data, CoopNetwork.IsCoopActive ? SaveBranch.Multiplayer : SaveBranch.Singleplayer); // Только ветка текущего режима.
            }
        }

        // Сохранение прочитанного состояния из ApplySaveData: если обучение пройдено — не запускаем.
        public void OnSaveApplied(bool completed)
        {
            if (completed) { IsActive = false; ApplyVisibility(false); } // Загруженное сохранение с завершённым обучением — не мешаем игре.
            else if (!IsActive && _world != null && !_world.IsTutorialCompleted) StartTutorial(); // Старое сохранение без флага — запускаем обучение.
        }

        // Уведомление от WorldBootstrap: подобран кристалл → если открыт шаг 2, переходим к верстаку.
        public void NotifyCrystalPicked()
        {
            if (IsActive && _stepIndex == 1) AdvanceToStep(2); // Шаг «Ресурсы и кристаллы» выполнен.
        }

        // Уведомление от WorldBootstrap: активирован следующий чекпоинт → шаг «Цель маршрута» завершён.
        public void NotifyCheckpointActivated(int index)
        {
            if (IsActive && _stepIndex == StepCount - 1 && index >= 1) CompleteTutorial(false); // Дошли до следующего чекпоинта.
        }

        // Переход на указанный шаг (0..3).
        void AdvanceToStep(int index)
        {
            _stepIndex = Mathf.Clamp(index, 0, StepCount - 1); // В пределах шагов.
            RefreshStep(); // Обновляем тексты/кнопку.
        }

        // Обновляет заголовок, текст, счётчик и подпись кнопки для текущего шага.
        void RefreshStep()
        {
            if (_title != null) _title.text = Titles[Mathf.Clamp(_stepIndex, 0, Titles.Length - 1)]; // Заголовок.
            if (_body != null) _body.text = Bodies[Mathf.Clamp(_stepIndex, 0, Bodies.Length - 1)]; // Текст.
            if (_stepCounter != null) _stepCounter.text = $"ШАГ {_stepIndex + 1} / {StepCount}"; // Счётчик.
            if (_nextLabel != null) _nextLabel.text = _stepIndex >= StepCount - 1 ? "ГОТОВО [ENTER]" : "ДАЛЕЕ [ENTER]"; // v0.41: подпись кнопки/клавиши Enter.
        }

        // Показ/скрытие панели обучения.
        void ApplyVisibility(bool visible)
        {
            if (_panel != null) _panel.gameObject.SetActive(visible); // Только панель; Canvas остаётся активным.
        }

        // Обрабатывает F1 (пропуск), Enter/N (следующий шаг/готово) и автоматическое продвижение по игровым действиям.
        void Update()
        {
            if (!IsActive) return; // Обучение не идёт.
            if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) { SkipTutorial(); return; } // F1 — мгновенный пропуск.
            // v0.41: Enter / NumpadEnter / N листают шаги инструктажа на ходу (управление персонажем и камерой не блокируются).
            // Не перехватываем Enter, когда открыт модальный UI (например, карта: там Enter запускает ракету) или пауза.
            if (!GameUI.IsAnyUIOpen && GameSettings.TutorialNextPressed()) { NextStep(); return; } // Следующий шаг или «Готово» на последнем.
            if (_world == null || _world.Player == null) return; // Мир не готов.
            if (_stepIndex == 0 && _world.Player.Mode != PlayerMode.OnFoot) { AdvanceToStep(1); return; } // Игрок зашёл в броневик — переходим к ресурсам.
            if (_stepIndex == 2 && _world.Crafting != null && _world.Crafting.IsOpen) { AdvanceToStep(3); return; } // Открыл верстак — переходим к цели маршрута.
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null; // Сброс ссылки.
        }
    }
}
