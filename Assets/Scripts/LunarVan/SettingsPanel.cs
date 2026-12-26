using System; // Action.
using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Keyboard, Key.
using UnityEngine.UI; // Button, Text.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Панель настроек: Аудио, Графика, Управление. Используется и в главном меню, и в паузе.</summary>
    public class SettingsPanel : MonoBehaviour
    {
        public bool IsOpen { get; private set; } // Открыта ли панель.
        public bool AwaitingRebind => _awaiting.HasValue; // Ждём ли нажатия клавиши для переназначения.
        public bool ConsumedEscapeThisFrame => _escapeFrame == Time.frameCount; // Съели ли Esc в этом кадре (отмена переназначения).

        Action _onClose; // Колбэк закрытия (родитель решает, что делать).
        RectTransform _root, _panel, _content; // Корень на весь экран, панель, область вкладки.
        Text _hintText; // Подсказка внизу.
        int _tab; // Активная вкладка: 0 аудио, 1 графика, 2 управление.
        GameAction? _awaiting; // Какое действие ждёт новую клавишу.
        int _escapeFrame = -1; // Кадр, в котором Esc отменил переназначение.

        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f); // Светлый текст.
        static readonly Color Muted = new Color(0.68f, 0.73f, 0.80f); // Второстепенный.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f); // Акцент.
        static readonly Color PanelBg = new Color(0.05f, 0.09f, 0.15f, 0.985f); // Фон панели.
        static readonly Color TabOn = new Color(0.77f, 0.42f, 0.18f, 0.98f); // Активная вкладка.
        static readonly Color TabOff = new Color(0.10f, 0.15f, 0.23f, 0.95f); // Неактивная вкладка.

        // Создаёт панель внутри указанного Canvas (родителя).
        public void Build(Transform canvasParent, Action onClose)
        {
            _onClose = onClose; // Запоминаем колбэк.
            _root = RuntimeKit.UiPanel("SettingsRoot", canvasParent, new Color(0f, 0f, 0f, 0.74f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение на весь экран.
            _panel = RuntimeKit.UiPanel("SettingsPanel", _root, PanelBg, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1120f, 800f)); // Центральная панель.
            AddLabel(_panel, "НАСТРОЙКИ", 40f, 26f, 500f, 44f, 30, Accent, TextAnchor.UpperLeft); // Заголовок.
            // Вкладки.
            MakeTab("АУДИО", 40f, 86f, 0); // Вкладка 0.
            MakeTab("ГРАФИКА", 250f, 86f, 1); // Вкладка 1.
            MakeTab("УПРАВЛЕНИЕ", 460f, 86f, 2); // Вкладка 2.
            _content = RuntimeKit.UiPanel("Content", _panel, new Color(0f, 0f, 0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(40f, -150f), new Vector2(1040f, 580f)); // Область содержимого вкладки.
            // Кнопка «Назад» и подсказка.
            UiWidgets.MakeButton(_panel, "← НАЗАД", 40f, 738f, 190f, 44f, Close, 19); // Назад.
            _hintText = AddLabel(_panel, "Изменения применяются сразу и сохраняются автоматически", 250f, 746f, 600f, 30f, 15, Muted, TextAnchor.MiddleLeft); // Пояснение.
            _root.gameObject.SetActive(false); // Скрыта до открытия.
        }

        // Создаёт кнопку вкладки.
        void MakeTab(string title, float x, float y, int index)
        {
            Button b = UiWidgets.MakeButton(_panel, title, x, y, 195f, 44f, () => { _tab = index; _awaiting = null; Rebuild(); }, 19); // Кнопка.
            b.GetComponent<Image>().color = TabOff; // Фон вкладки (подсветим активную в Rebuild).
            _tabs[index] = b; // Запоминаем.
        }
        readonly Button[] _tabs = new Button[3]; // Кнопки вкладок.

        // Открывает панель.
        public void Open()
        {
            IsOpen = true; // Флаг.
            _awaiting = null; // Сбрасываем ожидание клавиши.
            _tab = 0; // Всегда начинаем с аудио.
            _root.gameObject.SetActive(true); // Показываем.
            _root.SetAsLastSibling(); // Поверх остальных элементов Canvas.
            Rebuild(); // Строим содержимое.
        }

        // Закрывает панель и сообщает родителю.
        public void Close()
        {
            if (!IsOpen) return; // Уже закрыта.
            IsOpen = false; // Флаг.
            _awaiting = null; // Сбрасываем ожидание.
            _root.gameObject.SetActive(false); // Прячем.
            _onClose?.Invoke(); // Родительский колбэк.
        }

        // Перерисовывает активную вкладку и подсветку вкладок.
        void Rebuild()
        {
            for (int i = 0; i < 3; i++) // Подсветка вкладок.
            {
                if (_tabs[i] == null) continue;
                _tabs[i].GetComponent<Image>().color = i == _tab ? TabOn : TabOff; // Активная — оранжевая.
            }
            for (int i = _content.childCount - 1; i >= 0; i--) Destroy(_content.GetChild(i).gameObject); // Чистим старую вкладку.
            if (_tab == 0) BuildAudio(); // Аудио.
            else if (_tab == 1) BuildGraphics(); // Графика.
            else BuildControls(); // Управление.
        }

        // --- Вкладка «Аудио» ---
        void BuildAudio()
        {
            AudioRow(0, "Общая громкость", GameSettings.MasterVolume, v => { GameSettings.MasterVolume = v; GameSettings.ApplyAudioAndControls(); GameSettings.Save(); }); // Мастер-громкость.
            AudioRow(1, "Музыка / радио", GameSettings.MusicVolume, v => { GameSettings.MusicVolume = v; GameSettings.ApplyAudioAndControls(); GameSettings.Save(); }); // Музыка (группа Music).
            AudioRow(2, "Звуки и эффекты", GameSettings.SfxVolume, v => { GameSettings.SfxVolume = v; GameSettings.ApplyAudioAndControls(); GameSettings.Save(); }); // SFX (шаги, буря, верстак, броневик, интерфейс).
            AudioRow(3, "Голосовой чат", GameSettings.VoiceVolume, v => { GameSettings.VoiceVolume = v; GameSettings.ApplyAudioAndControls(); GameSettings.Save(); }); // Голос (группа VoiceChat/мультиплеер).
            AddLabel(_content, "Все ползунки идут в MainAudioMixer: SFX (шаги, буря, верстак, броневик, интерфейс), Music (радио/эмбиент), VoiceChat (голос игроков в мультиплеере). Громкость пересчитывается в дБ (20·log10); 0% = полная тишина.", 0f, 370f, 1000f, 70f, 16, Muted, TextAnchor.UpperLeft); // Пояснение.
        }

        // Одна строка аудио: подпись, слайдер, числовое значение.
        void AudioRow(int row, string label, float value, Action<float> setter)
        {
            float y = row * 78f; // Y строки.
            AddLabel(_content, label, 0f, y + 10f, 340f, 40f, 22, Ink, TextAnchor.MiddleLeft); // Подпись.
            Text valueText = AddLabel(_content, "", 890f, y + 10f, 90f, 40f, 22, Accent, TextAnchor.MiddleRight); // Текущее значение.
            valueText.text = Mathf.RoundToInt(value * 100f) + "%"; // Проценты.
            UiWidgets.MakeSlider(_content, 360f, y + 8f, 500f, 44f, 0f, 1f, value, v => { setter(v); valueText.text = Mathf.RoundToInt(v * 100f) + "%"; }); // Слайдер.
        }

        // --- Вкладка «Графика» ---
        void BuildGraphics()
        {
            // Разрешение.
            if (GameSettings.ResolutionIndex < 0) GameSettings.ResolutionIndex = GameSettings.FindResolutionIndex(Screen.width, Screen.height); // Если не задано — ближайшее к текущему.
            Text resText = null; // Объявляем заранее, чтобы лямбда могла обращаться к переменной.
            resText = CyclerRow(0, "Разрешение", ResLabel(), d => { GameSettings.ResolutionIndex = (GameSettings.ResolutionIndex + d + GameSettings.Resolutions.Length) % GameSettings.Resolutions.Length; GameSettings.ApplyResolution(); GameSettings.Save(); resText.text = ResLabel(); }); // Циклер разрешения.
            // Качество.
            Text qText = null; // Заранее.
            qText = CyclerRow(1, "Качество графики", GameSettings.QualityNames[GameSettings.QualityIndex], d => { GameSettings.QualityIndex = (GameSettings.QualityIndex + d + 4) % 4; GameSettings.ApplyQuality(); GameSettings.Save(); qText.text = GameSettings.QualityNames[GameSettings.QualityIndex]; }); // Циклер качества.
            // Ограничение FPS.
            Text fText = null; // Заранее.
            fText = CyclerRow(2, "Ограничение FPS", FpsLabel(), d => { GameSettings.FpsIndex = (GameSettings.FpsIndex + d + GameSettings.FpsOptions.Length) % GameSettings.FpsOptions.Length; GameSettings.ApplyFps(); GameSettings.Save(); fText.text = FpsLabel(); }); // Циклер FPS.
            AddLabel(_content, "Качество меняет в реальном времени только визуал: LOD и дальность рельефа, LOD Bias и максимальный LOD (на «Низком» — упрощённая геометрия), дистанции и плотность декора/флоры, детали и деревья Terrain, тени (на «Высоком»/«Ультра» — мягкие), окклюзию, огни кристаллов и маяков (на «Низком» только Emission), объёмную дымку и туман бури, частицы и постобработку. Коллайдеры дороги, мостов, скал, чекпоинты, почтоматы и кристальные жилы не меняются.", 0f, 270f, 1000f, 116f, 15, Muted, TextAnchor.UpperLeft);        }

        // Подпись текущего разрешения.
        string ResLabel()
        {
            int i = Mathf.Clamp(GameSettings.ResolutionIndex, 0, GameSettings.Resolutions.Length - 1); // Индекс.
            return GameSettings.Resolutions[i].x + " × " + GameSettings.Resolutions[i].y; // Строка.
        }

        // Подпись текущего лимита FPS.
        string FpsLabel()
        {
            int v = GameSettings.FpsOptions[GameSettings.FpsIndex]; // Значение.
            return v < 0 ? "Без ограничения" : v + " FPS"; // Текст.
        }

        // Строка-циклер: подпись, кнопка «<», значение, кнопка «>». Возвращает Text значения, чтобы обновлять его из колбэка.
        Text CyclerRow(int row, string label, string value, Action<int> onDelta)
        {
            float y = row * 86f; // Y строки.
            AddLabel(_content, label, 0f, y + 10f, 340f, 44f, 22, Ink, TextAnchor.MiddleLeft); // Подпись.
            Text valueText = AddLabel(_content, value, 420f, y + 10f, 360f, 44f, 22, Accent, TextAnchor.MiddleCenter); // Значение.
            UiWidgets.MakeButton(_content, "‹", 360f, y + 8f, 52f, 46f, () => onDelta(-1), 28); // Влево.
            UiWidgets.MakeButton(_content, "›", 788f, y + 8f, 52f, 46f, () => onDelta(+1), 28); // Вправо.
            return valueText; // Для обновления текста.
        }

        // --- Вкладка «Управление» ---
        void BuildControls()
        {
            AddLabel(_content, "Инверсия мыши", 0f, 8f, 340f, 40f, 21, Ink, TextAnchor.MiddleLeft); // Подпись.
            UiWidgets.MakeButton(_content, GameSettings.InvertMouse ? "ВКЛ" : "ВЫКЛ", 380f, 6f, 150f, 40f, () => { GameSettings.InvertMouse = !GameSettings.InvertMouse; GameSettings.Save(); Rebuild(); }, 19); // Переключатель.

            AddLabel(_content, "Чувствительность мыши", 0f, 60f, 340f, 40f, 21, Ink, TextAnchor.MiddleLeft); // Подпись.
            Text sensText = AddLabel(_content, GameSettings.MouseSensitivity.ToString("0.000"), 890f, 60f, 90f, 40f, 21, Accent, TextAnchor.MiddleRight); // Значение.
            UiWidgets.MakeSlider(_content, 360f, 58f, 500f, 42f, 0.03f, 0.35f, GameSettings.MouseSensitivity, v => { GameSettings.MouseSensitivity = v; GameSettings.Save(); sensText.text = v.ToString("0.000"); }); // Слайдер.

            AddLabel(_content, "ПРИВЯЗКА КЛАВИШ", 0f, 116f, 500f, 32f, 18, Accent, TextAnchor.MiddleLeft); // Заголовок списка.
            float rowH = 27f; // Высота строки (компактно, чтобы список из 13 действий поместился над кнопкой «Назад»).
            for (int i = 0; i < GameSettings.Actions.Length; i++) // По действиям.
            {
                GameAction a = GameSettings.Actions[i]; // Действие.
                float y = 142f + i * rowH; // Y строки.
                AddLabel(_content, GameSettings.ActionLabel(a), 0f, y, 360f, rowH, 17, Ink, TextAnchor.MiddleLeft); // Название действия.
                bool waiting = _awaiting.HasValue && _awaiting.Value == a; // Ждём ли клавишу для этого действия.
                AddLabel(_content, waiting ? "…" : GameSettings.KeyLabel(GameSettings.KeyFor(a)), 370f, y, 150f, rowH, 17, waiting ? Accent : Ink, TextAnchor.MiddleCenter); // Текущая клавиша.
                UiWidgets.MakeButton(_content, waiting ? "Нажмите клавишу…" : "Изменить", 530f, y - 1f, 190f, 24f, () => { _awaiting = a; Rebuild(); }, 14); // Кнопка запуска переназначения.
            }
            AddLabel(_content, "Нажмите «Изменить» и затем нужную клавишу. Esc — отмена. Клавиши 1–5 (быстрые слоты), ЛКМ (сканер) и Esc (пауза) фиксированы.", 0f, 142f + GameSettings.Actions.Length * rowH + 4f, 1000f, 44f, 15, Muted, TextAnchor.UpperLeft); // Пояснение.
        }

        // Создаёт текстовую метку в координатах от левого верхнего угла родителя.
        static Text AddLabel(Transform parent, string text, float x, float y, float w, float h, int size, Color color, TextAnchor anchor)
        {
            return RuntimeKit.UiText("Label", parent, text, RuntimeKit.UiFont(), size, color, anchor, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y - h), new Vector2(x + w, -y)); // UiText с якорем в левый верхний угол.
        }

        // Каждый кадр: если ждём клавишу — ловим первую нажатую.
        void Update()
        {
            if (!IsOpen || !_awaiting.HasValue) return; // Панель закрыта или не ждём клавишу.
            Keyboard kb = Keyboard.current; // Клавиатура.
            if (kb == null) return; // Нет клавиатуры.
            foreach (var ctrl in kb.allKeys) // По всем клавишам.
            {
                if (ctrl == null || !ctrl.wasPressedThisFrame) continue; // Не нажата в этом кадре.
                if (ctrl.keyCode == Key.Escape) // Esc — отмена переназначения.
                {
                    _awaiting = null; _escapeFrame = Time.frameCount; Rebuild(); return; // Снимаем ожидание и помечаем кадр.
                }
                GameSettings.SetKey(_awaiting.Value, ctrl.keyCode); // Назначаем клавишу.
                _awaiting = null; // Завершаем ожидание.
                Rebuild(); // Перерисовываем список.
                return; // Одно нажатие — одна привязка.
            }
        }
    }
}
