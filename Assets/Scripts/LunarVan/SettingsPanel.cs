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
        public bool AwaitingRebind => _awaiting.HasValue || _awaitingVoiceKey; // Ждём ли нажатия клавиши/кнопки мыши для переназначения.
        public bool ConsumedEscapeThisFrame => _escapeFrame == Time.frameCount; // Съели ли Esc в этом кадре (отмена переназначения).

        Action _onClose; // Колбэк закрытия (родитель решает, что делать).
        RectTransform _root, _panel, _content; // Корень на весь экран, панель, область вкладки.
        Text _hintText; // Подсказка внизу.
        int _tab; // Активная вкладка: 0 аудио, 1 графика, 2 управление.
        GameAction? _awaiting; // Какое действие ждёт новую клавишу.
        bool _awaitingVoiceKey; int _voiceBindFrame = -1; // v1.07: ждём клавишу/кнопку мыши для голосового чата; кадр старта (игнор клика по кнопке «Изменить»).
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
            _hintText = AddLabel(_panel, "Изменения применяются сразу и сохраняются автоматически", 250f, 746f, 600f, 30f, 15, Muted, TextAnchor.MiddleLeft); _hintText.name = "HintText"; // Пояснение.
            _root.gameObject.SetActive(false); // Скрыта до открытия.
        }

        // v0.58: привязка к УЖЕ материализованной в сцене панели настроек (SettingsRoot/SettingsPanel в Canvas) без генерации с нуля.
        public void BindExisting(Transform canvasParent, Action onClose)
        {
            _onClose = onClose; // Колбэк закрытия (для меню — null, закрытие обрабатывает MainMenuController).
            Transform rootT = canvasParent.Find("SettingsRoot"); if (rootT == null) return; // Нет панели в сцене.
            _root = rootT as RectTransform; _panel = rootT.Find("SettingsPanel") as RectTransform; _content = _panel != null ? _panel.Find("Content") as RectTransform : null; // Корень/панель/контент.
            if (_root == null || _panel == null || _content == null) return; // Неполная иерархия.
            _hintText = _panel.Find("HintText") != null ? _panel.Find("HintText").GetComponent<Text>() : null; // Подсказка.
            string[] tabNames = { "Btn_АУДИО", "Btn_ГРАФИКА", "Btn_УПРАВЛЕНИЕ" }; // Имена кнопок вкладок.
            for (int i = 0; i < 3; i++) // Вкладки.
            {
                Transform tt = _panel.Find(tabNames[i]); Button tb = tt != null ? tt.GetComponent<Button>() : null; _tabs[i] = tb; if (tb == null) continue; // Кнопка.
                int idx = i; tb.onClick.RemoveAllListeners(); tb.onClick.AddListener(() => { _tab = idx; _awaiting = null; _awaitingVoiceKey = false; Rebuild(); }); // Переключение вкладки.
            }
            Transform backT = _panel.Find("Btn_← НАЗАД"); Button back = backT != null ? backT.GetComponent<Button>() : null; if (back != null) { back.onClick.RemoveAllListeners(); back.onClick.AddListener(Close); } // Назад.
            _root.gameObject.SetActive(false); IsOpen = false; // Скрыта до открытия.
        }

        // Создаёт кнопку вкладки.
        void MakeTab(string title, float x, float y, int index)
        {
            Button b = UiWidgets.MakeButton(_panel, title, x, y, 195f, 44f, () => { _tab = index; _awaiting = null; _awaitingVoiceKey = false; Rebuild(); }, 19); // Кнопка.
            b.GetComponent<Image>().color = TabOff; // Фон вкладки (подсветим активную в Rebuild).
            _tabs[index] = b; // Запоминаем.
        }
        readonly Button[] _tabs = new Button[3]; // Кнопки вкладок.

        // Открывает панель.
        public void Open()
        {
            IsOpen = true; // Флаг.
            _awaiting = null; _awaitingVoiceKey = false; // Сбрасываем ожидание клавиши.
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
            _awaiting = null; _awaitingVoiceKey = false; // Сбрасываем ожидание.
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
            for (int i = _content.childCount - 1; i >= 0; i--) RuntimeKit.DestroySafe(_content.GetChild(i).gameObject); // Чистим старую вкладку (v0.58: безопасно в Edit Mode).
            if (_tab == 0) BuildAudio(); // Аудио.
            else if (_tab == 1) BuildGraphics(); // Графика.
            else BuildControls(); // Управление.
        }

        // --- Вкладка «Аудио» ---
        void BuildAudio()
        {
            // v1.27: семь компактных строк по 54 px: Общая, Музыка, Звуки, Голос, Диалоги, Микрофон (усиление), Порог микрофона.
            AudioRow(0, "Общая громкость", GameSettings.MasterVolume, v => { GameSettings.MasterVolume = v; GameSettings.ApplyAudioAndControls(); GameSettings.Save(); }, 1f, 54f); // Мастер-громкость (по умолчанию 70%).
            AudioRow(1, "Музыка", GameSettings.MusicVolume, v => { GameSettings.MusicVolume = v; GameSettings.ApplyAudioAndControls(); GameSettings.Save(); }, 1f, 54f); // Музыка (группа Music).
            AudioRow(2, "Звуки и эффекты", GameSettings.SfxVolume, v => { GameSettings.SfxVolume = v; GameSettings.ApplyAudioAndControls(); GameSettings.Save(); }, 1f, 54f); // SFX (шаги, буря, верстак, броневик, интерфейс).
            AudioRow(3, "Громкость голоса (напарников)", GameSettings.VoiceVolume, v => { GameSettings.VoiceVolume = Mathf.Clamp01(v); GameSettings.ApplyAudioAndControls(); GameSettings.Save(); }, 1f, 54f); // v1.07: входящий голос (группа VoiceChat) 0–100%.
            AudioRow(4, "Диалоги", GameSettings.DialogueVolume, v => { GameSettings.SetDialogueVolume(v); GameSettings.Save(); }, 1f, 54f); // v1.27: сюжетные радиопереговоры и озвучка (группа Dialogue: intro_helios, radio_intercept, outro_helios, щелчки и шум эфира) 0–100%.
            AudioRow(5, "Громкость микрофона (усиление)", GameSettings.MicGain, v => { GameSettings.SetMicGain(v); }, 2f, 54f); // v1.07: усиление микрофона 0–200%.
            AudioRow(6, "Порог активации микрофона", GameSettings.VoiceActivationThreshold, v => { GameSettings.SetVoiceActivationThreshold(v); }, 1f, 54f); // v1.07: порог отсечения фоновой тишины (режим без PTT).
            // v1.07: блок голосового чата всегда виден в настройках (даже в одиночной игре — настроить можно заранее).
            AddLabel(_content, "ГОЛОСОВОЙ ЧАТ · ТОЛЬКО В КООПЕРАТИВЕ (RADMIN VPN)", 0f, 384f, 760f, 24f, 16, Accent, TextAnchor.MiddleLeft); // Заголовок блока.
            AddLabel(_content, "Push-to-Talk (Нажми и говори)", 0f, 410f, 420f, 40f, 20, Ink, TextAnchor.MiddleLeft); // Подпись переключателя.
            UiWidgets.MakeButton(_content, GameSettings.VoicePushToTalk ? "ВКЛ" : "ВЫКЛ", 440f, 408f, 140f, 36f, () => { GameSettings.SetVoicePushToTalk(!GameSettings.VoicePushToTalk); Rebuild(); }, 18); // Toggle PTT (по умолчанию ВКЛ).
            AddLabel(_content, "Клавиша голосового чата", 0f, 450f, 300f, 36f, 20, Ink, TextAnchor.MiddleLeft); // Подпись привязки.
            bool waiting = _awaitingVoiceKey; // Ждём назначение?
            AddLabel(_content, waiting ? "…" : GameSettings.VoiceKeyLabel(), 300f, 450f, 180f, 36f, 20, Accent, TextAnchor.MiddleLeft); // Текущая клавиша/кнопка (V / М по умолчанию).
            UiWidgets.MakeButton(_content, waiting ? "Нажмите клавишу/мышь…" : "Изменить", 500f, 448f, 300f, 36f, () => { _awaiting = null; _awaitingVoiceKey = true; _voiceBindFrame = Time.frameCount; Rebuild(); }, 17); // Запуск переназначения (клавиатура или мышь).
            AddLabel(_content, "В одиночной игре голосовой чат отключён: микрофон не захватывается, иконки в HUD нет. PTT: передача только пока зажата клавиша; без PTT — постоянная передача выше порога тишины. По умолчанию V / М; можно назначить любую клавишу или кнопку мыши в разделе «Управление».", 0f, 494f, 1000f, 70f, 14, Muted, TextAnchor.UpperLeft); // Пояснение.
        }

        // Одна строка аудио: подпись, слайдер (0..max), числовое значение в процентах (0%..max*100%).
        void AudioRow(int row, string label, float value, Action<float> setter, float max = 1f, float rowHeight = 78f)
        {
            float y = row * rowHeight; // Y строки.
            AddLabel(_content, label, 0f, y + 10f, 340f, 40f, 21, Ink, TextAnchor.MiddleLeft); // Подпись.
            Text valueText = AddLabel(_content, "", 890f, y + 10f, 90f, 40f, 21, Accent, TextAnchor.MiddleRight); // Текущее значение.
            valueText.text = Mathf.RoundToInt(value * 100f) + "%"; // Проценты (для усиления микрофона 0..2 → 0..200%).
            UiWidgets.MakeSlider(_content, 360f, y + 8f, 500f, 44f, 0f, max, value, v => { setter(v); valueText.text = Mathf.RoundToInt(v * 100f) + "%"; }); // Слайдер.
        }

        // --- Вкладка «Графика» ---
        void BuildGraphics()
        {
            // v1.58: разрешение — из сохранённых настроек экрана (DisplaySettingsApplier), без принудительного оконного режима.
            int tw, th; FullScreenMode tm; DisplaySettingsApplier.GetTargetDisplaySettings(out tw, out th, out tm); // Текущие целевые параметры экрана.
            if (GameSettings.ResolutionIndex < 0) GameSettings.ResolutionIndex = GameSettings.FindResolutionIndex(tw, th); // Ближайший пункт списка к текущему разрешению.
            Text resText = null; // Объявляем заранее, чтобы лямбда могла обращаться к переменной.
            resText = CyclerRow(0, "Разрешение", ResLabel(), d =>
            {
                int cur = GameSettings.ResolutionIndex < 0 ? GameSettings.FindResolutionIndex(tw, th) : GameSettings.ResolutionIndex; // Текущий индекс.
                cur = (cur + d + GameSettings.Resolutions.Length) % GameSettings.Resolutions.Length; // Следующий пункт.
                GameSettings.ResolutionIndex = cur; // Запоминаем выбранный пункт.
                Vector2Int r = GameSettings.Resolutions[cur]; // Ширина × высота.
                DisplaySettingsApplier.SaveCustomDisplaySettings(r.x, r.y, DisplaySettingsApplier.CurrentMode, true); // v1.58: сохраняем и применяем с текущим режимом экрана.
                GameSettings.Save(); resText.text = ResLabel(); // Профиль + обновляем подпись.
            }); // Циклер разрешения.
            // Качество.
            Text qText = null; // Заранее.
            qText = CyclerRow(1, "Качество графики", GameSettings.QualityNames[GameSettings.QualityIndex], d => { GameSettings.QualityIndex = (GameSettings.QualityIndex + d + 4) % 4; GameSettings.ApplyQuality(); GameSettings.Save(); qText.text = GameSettings.QualityNames[GameSettings.QualityIndex]; }); // Циклер качества.
            // Ограничение FPS.
            Text fText = null; // Заранее.
            fText = CyclerRow(2, "Ограничение FPS", FpsLabel(), d => { GameSettings.FpsIndex = (GameSettings.FpsIndex + d + GameSettings.FpsOptions.Length) % GameSettings.FpsOptions.Length; GameSettings.ApplyFps(); GameSettings.Save(); fText.text = FpsLabel(); }); // Циклер FPS.
            // v1.58: режим экрана — только FullScreenWindow / ExclusiveFullScreen (без оконного сброса).
            Text modeText = null; // Заранее.
            modeText = CyclerRow(3, "Режим экрана", DisplaySettingsApplier.ModeLabel(DisplaySettingsApplier.CurrentMode), d => { DisplaySettingsApplier.ToggleFullScreenMode(); modeText.text = DisplaySettingsApplier.ModeLabel(DisplaySettingsApplier.CurrentMode); }); // Переключатель режима экрана.
            // v0.98: ползунок силы покачивания камеры от первого лица (0% — полностью выключено, 100% — базовые амплитуды).
            AudioRow(4, "Тряска камеры", Mathf.Clamp01(GameSettings.CameraShake), v => { GameSettings.SetCameraShake(v); GameSettings.Save(); }); // Сохраняется в PlayerPrefs и settings_profile.json, применяется мгновенно.
            AddLabel(_content, "Качество меняет в реальном времени только визуал: LOD и дальность рельефа, LOD Bias и максимальный LOD (на «Низком» — упрощённая геометрия), дистанции и плотность декора/флоры, детали и деревья Terrain, тени (на «Высоком»/«Ультра» — мягкие), окклюзию, огни кристаллов и маяков (на «Низком» только Emission), объёмную дымку и туман бури, частицы и постобработку. Коллайдеры дороги, мостов, скал, чекпоинты, почтоматы и кристальные жилы не меняются.\nТряска камеры: 0% — покачивание при ходьбе/беге полностью отключено, 100% — мягкий базовый Head Bobbing.", 0f, 338f, 1000f, 140f, 15, Muted, TextAnchor.UpperLeft);        }

        // Подпись текущего разрешения.
        string ResLabel()
        {
            int w, h; FullScreenMode m; DisplaySettingsApplier.GetTargetDisplaySettings(out w, out h, out m); // v1.58: фактическое целевое разрешение (сохранённое или нативное).
            return w + " × " + h; // Строка.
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
            AddLabel(_content, "Нажмите «Изменить» и затем нужную клавишу. Esc — отмена. Клавиши 1–5 (быстрые слоты), Q (выброс предмета), Tab (сводка задач), ЛКМ (сканер) и Esc (пауза) фиксированы. По умолчанию инвентарь — I, радио/эмоция — B.", 0f, 142f + GameSettings.Actions.Length * rowH + 4f, 1000f, 44f, 15, Muted, TextAnchor.UpperLeft); // Пояснение.
        }

        // Создаёт текстовую метку в координатах от левого верхнего угла родителя.
        static Text AddLabel(Transform parent, string text, float x, float y, float w, float h, int size, Color color, TextAnchor anchor)
        {
            return RuntimeKit.UiText("Label", parent, text, RuntimeKit.UiFont(), size, color, anchor, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y - h), new Vector2(x + w, -y)); // UiText с якорем в левый верхний угол.
        }

        // Каждый кадр: если ждём клавишу — ловим первую нажатую (для голосового чата — также кнопку мыши).
        void Update()
        {
            if (!IsOpen) return; // Панель закрыта.
            if (_awaiting.HasValue) // Переназначение игрового действия (клавиатура).
            {
                Keyboard kb0 = Keyboard.current; if (kb0 == null) return; // Нет клавиатуры.
                foreach (var ctrl in kb0.allKeys) // По всем клавишам.
                {
                    if (ctrl == null || !ctrl.wasPressedThisFrame) continue; // Не нажата в этом кадре.
                    if (ctrl.keyCode == Key.Escape) { _awaiting = null; _escapeFrame = Time.frameCount; Rebuild(); return; } // Esc — отмена.
                    if (GameSettings.IsReservedKey(ctrl.keyCode)) { _awaiting = null; Rebuild(); return; } // v1.45: Q и Tab зарезервированы (выброс предмета / сводка задач).
                    GameSettings.SetKey(_awaiting.Value, ctrl.keyCode); // Назначаем клавишу.
                    _awaiting = null; Rebuild(); return; // Одно нажатие — одна привязка.
                }
                return;
            }
            if (!_awaitingVoiceKey) return; // Не ждём клавишу голосового чата.
            if (Time.frameCount <= _voiceBindFrame) return; // Клик по самой кнопке «Изменить» не считаем привязкой.
            Keyboard kb = Keyboard.current; // Клавиатура.
            if (kb != null) // Любая клавиша клавиатуры (Esc — отмена).
            {
                foreach (var ctrl in kb.allKeys)
                {
                    if (ctrl == null || !ctrl.wasPressedThisFrame) continue; // Не нажата.
                    if (ctrl.keyCode == Key.Escape) { _awaitingVoiceKey = false; _escapeFrame = Time.frameCount; Rebuild(); return; } // Отмена.
                    if (ctrl.keyCode == Key.None) continue; // Служебное.
                    GameSettings.SetVoiceKey((int)ctrl.keyCode); _awaitingVoiceKey = false; Rebuild(); return; // Клавиша сохранена в PlayerPrefs и профиль.
                }
            }
            Mouse m = Mouse.current; // Мышь (ЛКМ/ПКМ/СКМ/боковые кнопки).
            if (m != null)
            {
                int code = 0; // Код кнопки мыши.
                if (m.leftButton != null && m.leftButton.wasPressedThisFrame) code = GameSettings.VoiceMouseLeft;
                else if (m.rightButton != null && m.rightButton.wasPressedThisFrame) code = GameSettings.VoiceMouseRight;
                else if (m.middleButton != null && m.middleButton.wasPressedThisFrame) code = GameSettings.VoiceMouseMiddle;
                else if (m.forwardButton != null && m.forwardButton.wasPressedThisFrame) code = GameSettings.VoiceMouseForward;
                else if (m.backButton != null && m.backButton.wasPressedThisFrame) code = GameSettings.VoiceMouseBack;
                if (code != 0) { GameSettings.SetVoiceKey(code); _awaitingVoiceKey = false; Rebuild(); return; }
            }
        }
    }
}
