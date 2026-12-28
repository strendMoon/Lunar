using System; // Action.
using UnityEngine; // MonoBehaviour, RectTransform, Color, Camera, Light, RenderTexture.
using UnityEngine.EventSystems; // EventSystem.
using UnityEngine.InputSystem; // Mouse.
using UnityEngine.UI; // RawImage, InputField, Button, Text, Slider.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Экран «Персонаж» главного меню (v0.26): слева — никнейм, ползунки внешности (телосложение, кожа, цвет волос, цвет ткани),
    /// переключатели причёски (5), лица/бороды/визора (4) и гражданской одежды (4 комплекта); справа — живое 3D-превью
    /// персонажа без шлема и скафандра (PlayerBody на слое Preview, рендер в RenderTexture) с вращением мышью.
    /// Изменения сразу применяются к превью и сохраняются в PlayerPrefs (CharacterProfile).
    /// </summary>
    public class CharacterCustomizationPanel : MonoBehaviour
    {
        public const int PreviewTexWidth = 580, PreviewTexHeight = 740; // Размер текстуры 3D-превью.

        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f); // Основной текст.
        static readonly Color Muted = new Color(0.68f, 0.73f, 0.80f); // Второстепенный.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f); // Оранжевый акцент.
        static readonly Color PanelBg = new Color(0.05f, 0.09f, 0.15f, 0.98f); // v0.55: непрозрачная левая фоновая панель (Alpha = 0.98), кнопки главного меню не просвечивают.
        static readonly Color RowBg = new Color(0.10f, 0.15f, 0.23f, 0.92f); // Фон полей/подложек.

        // --- Публичное состояние (для тестов/отладки) ---
        public bool IsOpen { get; private set; } // Открыт ли экран.
        public CharacterProfile Profile => _profile; // Текущий рабочий профиль.
        public PlayerBody PreviewBody { get; private set; } // 3D-модель персонажа в превью.
        public float PanelBackgroundAlpha => PanelBg.a; // v0.55: прозрачность фоновой панели (0.98).
        public Camera PreviewCamera { get; private set; } // Камера превью.
        public RenderTexture PreviewTexture { get; private set; } // Текстура превью.
        public Transform PreviewModelRoot { get; private set; } // Контейнер вращения модели.
        public float PreviewYaw { get; private set; } // Текущий угол поворота модели вокруг Y.
        public InputField NicknameInput { get; private set; } // Поле ввода позывного.
        public Slider BuildSlider { get; private set; } // Ползунок телосложения.
        public Slider SkinSlider { get; private set; } // Ползунок оттенка кожи.
        public Slider HairColorSlider { get; private set; } // Ползунок цвета волос.
        public Slider ClothColorSlider { get; private set; } // Ползунок цвета гражданской ткани.
        // v1.17.3: 4 ползунка цветов слотов скафандра (Mat_Helmet_Body, Mat_Suit_Jacket, Mat_Suit_Pants, Mat_Suit_Boots).
        public Slider HelmetColorSlider { get; private set; } public Slider JacketColorSlider { get; private set; } public Slider PantsColorSlider { get; private set; } public Slider BootsColorSlider { get; private set; }
        public bool PreviewSuit => _previewSuit; // Показывать в превью скафандр целиком (шлем/куртка/штаны/сапоги/рюкзак) — для живой покраски слотов.
        public Button PreviewModeButton { get; private set; } // Кнопка переключения «скафандр / гражданская одежда».
        public Text HairstyleValue { get; private set; } // Надпись выбранной причёски.
        public Text FaceValue { get; private set; } // Надпись выбранного лица/деталей.
        public Text OutfitValue { get; private set; } // Надпись выбранного комплекта одежды.
        public Text SavedHint { get; private set; } // Подсказка о сохранении.

        Text _buildValue, _skinValue, _hairColorValue, _clothColorValue, _helmetColorValue, _jacketColorValue, _pantsColorValue, _bootsColorValue; // Подписи значений ползунков.
        Action _onClose; // Колбэк закрытия (для главного меню).
        RectTransform _root, _panel, _previewRawRect; // UI-корень, панель, область превью.
        RawImage _previewRaw; // Картинка 3D-превью.
        CharacterProfile _profile; // Рабочая копия профиля.
        Transform _stage; // 3D-сцена превью (далеко от меню).
        bool _dragging; // Тянем мышь для вращения модели.
        bool _previewSuit = true; // v1.17.3: показывать скафандр в превью (иначе гражданская одежда).

        // Создаёт экран внутри Canvas главного меню; worldParent — объект меню для отдельной 3D-сцены превью.
        public void Build(Transform canvasParent, Transform worldParent, Action onClose)
        {
            _onClose = onClose; // Колбэк.
            BuildPreviewStage(worldParent); // 3D-превью (модель, свет, камера, RenderTexture).
            // --- UI ---
            _root = RuntimeKit.UiPanel("CharacterRoot", canvasParent, new Color(0f, 0f, 0f, 0.76f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение на весь экран.
            _panel = RuntimeKit.UiPanel("CharacterPanel", _root, PanelBg, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1640f, 920f)); // Центральная панель.
            RuntimeKit.UiText("Title", _panel, "ПЕРСОНАЖ · КАСТОМИЗАЦИЯ ЭКИПАЖА", RuntimeKit.UiFont(), 30, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -70f), new Vector2(-40f, -20f)); // Заголовок (offsetMin/offsetMax: верх 20..70).
            RuntimeKit.UiText("Subtitle", _panel, "Шлем — неотъемлемая часть герметичного скафандра: персонаж всегда в полном скафандре; цвета слотов применяются сразу и передаются по сети.", RuntimeKit.UiFont(), 16, Muted, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(42f, -104f), new Vector2(-40f, -70f)); // Подзаголовок (верх 70..104).
            // --- Левая панель настроек ---
            AddLabel("Позывной (никнейм)", 40f, 100f, 150f, 36f, 18, Ink, TextAnchor.MiddleLeft); // Подпись ника.
            NicknameInput = BuildInputField(190f, 96f, 360f, 44f); // Поле ввода ника.
            BuildSlider = BuildSliderRow("Телосложение", 148f, CharacterProfile.BuildMin, CharacterProfile.BuildMax, 0.01f, v => { _profile.build = v; OnProfileEdited(false); }, v => v.ToString("0.00"), out _buildValue);
            SkinSlider = BuildSliderRow("Оттенок кожи", 196f, 0f, 1f, 0.01f, v => { _profile.skinTone = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%", out _skinValue);
            HairColorSlider = BuildSliderRow("Цвет волос", 244f, 0f, 1f, 0.01f, v => { _profile.hairColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%", out _hairColorValue);
            // v1.17.3: 4 независимых цвета слотов скафандра.
            HelmetColorSlider = BuildSliderRow("Цвет шлема", 292f, 0f, 1f, 0.01f, v => { _profile.helmetColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%", out _helmetColorValue);
            JacketColorSlider = BuildSliderRow("Цвет куртки", 340f, 0f, 1f, 0.01f, v => { _profile.jacketColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%", out _jacketColorValue);
            PantsColorSlider = BuildSliderRow("Цвет штанов", 388f, 0f, 1f, 0.01f, v => { _profile.pantsColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%", out _pantsColorValue);
            BootsColorSlider = BuildSliderRow("Цвет сапог", 436f, 0f, 1f, 0.01f, v => { _profile.bootsColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%", out _bootsColorValue);
            ClothColorSlider = BuildSliderRow("Цвет ткани", 484f, 0f, 1f, 0.01f, v => { _profile.clothColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%", out _clothColorValue);
            HairstyleValue = BuildCyclerRow("Причёска", 536f, d => CycleHairstyle(d), out Button _);
            FaceValue = BuildCyclerRow("Лицо / детали", 584f, d => CycleFaceStyle(d), out Button _);
            OutfitValue = BuildCyclerRow("Одежда (гражд.)", 632f, d => CycleOutfit(d), out Button _, 16);
            AddLabel("Цвета скафандра (шлем, куртка, штаны, сапоги) применяются к 3D-модели сразу\nи передаются по сети (Radmin VPN) в JSON-профиле.", 40f, 690f, 480f, 48f, 15, Muted, TextAnchor.UpperLeft);
            SavedHint = AddLabel("", 40f, 742f, 480f, 30f, 16, new Color(0.55f, 0.95f, 0.7f), TextAnchor.MiddleLeft); SavedHint.name = "SavedHint";
            PreviewModeButton = UiWidgets.MakeButton(_panel, "Вид: скафандр (всегда)", 40f, 780f, 424f, 42f, TogglePreviewMode, 17); PreviewModeButton.gameObject.name = "Btn_PreviewMode"; PreviewModeButton.gameObject.SetActive(false); // v1.20: без переключателя на «голову без шлема»/гражданскую одежду в превью.
            UiWidgets.MakeButton(_panel, "СОХРАНИТЬ", 40f, 844f, 220f, 48f, SaveProfile, 19);
            UiWidgets.MakeButton(_panel, "← НАЗАД", 274f, 844f, 190f, 48f, Close, 19);
            // --- Правая область 3D-превью ---
            RuntimeKit.UiPanel("PreviewBg", _panel, new Color(0.03f, 0.055f, 0.095f, 0.96f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(566f, -92f), new Vector2(1034f, 812f)); // Подложка превью.
            RuntimeKit.UiPanel("PreviewFrame", _panel, new Color(0.12f, 0.26f, 0.36f, 0.9f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(777f, -96f), new Vector2(612f, 756f)); // Рамка вокруг экрана превью.
            GameObject rawGo = new GameObject("PreviewRawImage", typeof(RectTransform), typeof(RawImage)); // Картинка 3D-превью.
            rawGo.transform.SetParent(_panel, false); // В панель.
            _previewRawRect = rawGo.GetComponent<RectTransform>(); _previewRawRect.anchorMin = _previewRawRect.anchorMax = new Vector2(0f, 1f); _previewRawRect.pivot = new Vector2(0f, 1f); _previewRawRect.anchoredPosition = new Vector2(793f, -104f); _previewRawRect.sizeDelta = new Vector2(PreviewTexWidth, PreviewTexHeight); // Позиция/размер.
            _previewRaw = rawGo.GetComponent<RawImage>(); _previewRaw.texture = PreviewTexture; _previewRaw.raycastTarget = true; // Текстура и приём мыши.
            AddLabel("Поворот модели — зажмите ЛКМ на превью · персонаж всегда в полном скафандре со шлемом", 580f, 860f, 1006f, 36f, 15, Muted, TextAnchor.MiddleCenter); // Подсказка.
            _root.gameObject.SetActive(false); // Скрыт до открытия.
        }

        // v0.58: привязка к УЖЕ материализованному в сцене экрану «Персонаж» (вендоренный UI + 3D-сцена превью) без генерации с нуля.
        // Вызывается из MainMenuController при загрузке испечённой сцены MainMenu.unity.
        public void BindExisting(Transform canvasParent, Transform worldParent, Action onClose)
        {
            _onClose = onClose; // Колбэк закрытия.
            _root = canvasParent.Find("CharacterRoot") as RectTransform; // Корень экрана в Canvas.
            _panel = _root != null ? _root.Find("CharacterPanel") as RectTransform : null; // Панель.
            if (_root == null || _panel == null) { Debug.LogWarning("[LunarVan] CharacterCustomizationPanel.BindExisting: CharacterRoot/CharacterPanel не найдены в сцене."); return; }
            _profile = CharacterProfile.Load().Clone(); // Рабочий профиль.
            Transform subT = _panel.Find("Subtitle"); Text subText = subT != null ? subT.GetComponent<Text>() : null;
            if (subText != null) subText.text = "Шлем — неотъемлемая часть герметичного скафандра: персонаж всегда в полном скафандре; цвета слотов применяются сразу и передаются по сети."; // v1.20: актуальная подпись и в материализованной сцене.
            // --- 3D-сцена превью: уже стоит в сцене (CharacterPreviewStage) ---
            _stage = worldParent != null ? worldParent.Find("CharacterPreviewStage") : null; // Сцена превью.
            if (_stage != null) // Нашли сцену.
            {
                PreviewModelRoot = _stage.Find("PreviewModelRoot"); // Контейнер вращения.
                PreviewBody = _stage.GetComponentInChildren<PlayerBody>(true); // Модель персонажа.
                if (PreviewBody != null) // Модель есть — восстанавливаем её ссылки на дочерние FBX-части и материалы.
                {
                    PreviewBody.RebindExisting(true); PreviewBody.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); PreviewBody.SetWorld(null); PreviewBody.SetFirstPerson(false); _previewSuit = true; ApplyPreviewEquipment(); PreviewBody.ApplyProfile(CharacterProfile.Current, false);
                }
                Transform camT = _stage.Find("CharacterPreviewCamera"); PreviewCamera = camT != null ? camT.GetComponent<Camera>() : null; // Камера превью.
                // RenderTexture — рантайм-ресурс: пересоздаём и привязываем к камере и RawImage.
                PreviewTexture = new RenderTexture(PreviewTexWidth, PreviewTexHeight, 16, RenderTextureFormat.ARGB32) { name = "CharacterPreviewRT", antiAliasing = 2, wrapMode = TextureWrapMode.Clamp }; PreviewTexture.Create();
                if (PreviewCamera != null) { PreviewCamera.targetTexture = PreviewTexture; PreviewCamera.enabled = false; }
            }
            // --- UI: поле ника, ползунки, цилеры, кнопки ---
            Transform nf = _panel.Find("NicknameField"); NicknameInput = nf != null ? nf.GetComponent<InputField>() : null; // Поле ника.
            if (NicknameInput != null) // Переподключаем обработчики ввода (делегаты не сериализуются).
            {
                NicknameInput.onValueChanged.RemoveAllListeners(); NicknameInput.onEndEdit.RemoveAllListeners();
                NicknameInput.onValueChanged.AddListener(v => { if (_profile == null) return; _profile.nickname = string.IsNullOrWhiteSpace(v) ? "" : v.Trim(); if (!string.IsNullOrEmpty(_profile.nickname)) { CharacterProfile.Save(_profile); if (SavedHint != null) SavedHint.text = "Сохранено автоматически"; } });
                NicknameInput.onEndEdit.AddListener(v => { if (_profile == null) return; _profile.nickname = string.IsNullOrWhiteSpace(v) ? CharacterProfile.GenerateNickname() : v.Trim(); _profile.Sanitize(); NicknameInput.SetTextWithoutNotify(_profile.nickname); CharacterProfile.Save(_profile); if (PreviewBody != null) PreviewBody.ApplyProfile(_profile, false); });
            }
            BuildSlider = BindSlider("Телосложение", out _buildValue, v => { _profile.build = v; OnProfileEdited(false); }, v => v.ToString("0.00")); // Телосложение.
            SkinSlider = BindSlider("Оттенок кожи", out _skinValue, v => { _profile.skinTone = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%"); // Кожа.
            HairColorSlider = BindSlider("Цвет волос", out _hairColorValue, v => { _profile.hairColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%"); // Волосы.
            ClothColorSlider = BindSlider("Цвет ткани", out _clothColorValue, v => { _profile.clothColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%"); // Ткань.
            // v1.17.3: 4 ползунка слотов скафандра.
            HelmetColorSlider = BindSlider("Цвет шлема", out _helmetColorValue, v => { _profile.helmetColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%");
            JacketColorSlider = BindSlider("Цвет куртки", out _jacketColorValue, v => { _profile.jacketColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%");
            PantsColorSlider = BindSlider("Цвет штанов", out _pantsColorValue, v => { _profile.pantsColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%");
            BootsColorSlider = BindSlider("Цвет сапог", out _bootsColorValue, v => { _profile.bootsColor = v; OnProfileEdited(false); }, v => Mathf.RoundToInt(v * 100f) + "%");
            HairstyleValue = BindCycler("Причёска", CycleHairstyle); // Причёска.
            FaceValue = BindCycler("Лицо / детали", CycleFaceStyle); // Лицо.
            OutfitValue = BindCycler("Одежда (гражд.)", CycleOutfit); // Одежда.
            Transform hint = _panel.Find("SavedHint"); SavedHint = hint != null ? hint.GetComponent<Text>() : SavedHint; // Подсказка сохранения.
            BindButton(SaveProfile, "Btn_СОХРАНИТЬ"); BindButton(Close, "Btn_← НАЗАД"); // Кнопки.
            Transform pmb = _panel.Find("Btn_PreviewMode"); PreviewModeButton = pmb != null ? pmb.GetComponent<Button>() : PreviewModeButton; if (PreviewModeButton != null) PreviewModeButton.gameObject.SetActive(false); // v1.20: переключатель вида превью отключён.
            Transform rawT = _panel.Find("PreviewRawImage"); _previewRawRect = rawT as RectTransform; _previewRaw = rawT != null ? rawT.GetComponent<RawImage>() : null; if (_previewRaw != null) { _previewRaw.texture = PreviewTexture; _previewRaw.raycastTarget = true; } // Картинка превью.
            _root.gameObject.SetActive(false); IsOpen = false; // Скрыт до открытия.
        }

        // v0.58: находит ползунок по имени Slider_<label>, переподключает onValueChanged и возвращает подпись значения.
        Slider BindSlider(string label, out Text valueText, Action<float> onChange, Func<float, string> format)
        {
            Transform st = _panel.Find("Slider_" + label); Slider s = st != null ? st.GetComponent<Slider>() : null; // Ползунок.
            Transform vt = _panel.Find("Value_" + label); valueText = vt != null ? vt.GetComponent<Text>() : null; // Подпись значения.
            Text val = valueText; if (s == null) return null; // Нет ползунка.
            s.onValueChanged.RemoveAllListeners(); s.onValueChanged.AddListener(v => { if (val != null) val.text = format(v); onChange(v); }); // Обработчик.
            return s; // Готово.
        }

        // v0.58: находит текстовое значение цилера Value_<label> и переподключает кнопки Btn_Left_/Btn_Right_<label>.
        Text BindCycler(string label, Action<int> onDelta)
        {
            Transform vt = _panel.Find("Value_" + label); Text value = vt != null ? vt.GetComponent<Text>() : null; // Значение.
            Transform lt = _panel.Find("Btn_Left_" + label), rt = _panel.Find("Btn_Right_" + label); // Кнопки.
            Button lb = lt != null ? lt.GetComponent<Button>() : null, rb = rt != null ? rt.GetComponent<Button>() : null; // Компоненты.
            if (lb != null) { lb.onClick.RemoveAllListeners(); lb.onClick.AddListener(() => onDelta(-1)); } // Влево.
            if (rb != null) { rb.onClick.RemoveAllListeners(); rb.onClick.AddListener(() => onDelta(+1)); } // Вправо.
            return value; // Текст.
        }

        // v0.58: переподключает кнопку панели по имени.
        void BindButton(Action action, string name)
        {
            Transform bt = _panel.Find(name); Button b = bt != null ? bt.GetComponent<Button>() : null; if (b == null) return; b.onClick.RemoveAllListeners(); b.onClick.AddListener(() => action?.Invoke()); // Подписка.
        }

        // Создаёт отдельную 3D-сцену превью далеко от меню: модель без экипировки, подиум, свет, камера и RenderTexture.
        void BuildPreviewStage(Transform worldParent)
        {
            GameObject stageGo = new GameObject("CharacterPreviewStage"); // Сцена превью.
            stageGo.transform.SetParent(worldParent, false); // Дочерняя меню.
            stageGo.transform.position = new Vector3(0f, -600f, 0f); // Далеко под миром, чтобы не видела камера меню/игры.
            _stage = stageGo.transform; // Запоминаем.
            PreviewModelRoot = RuntimeKit.Child("PreviewModelRoot", _stage, Vector3.zero); // Контейнер вращения модели.
            PreviewBody = PlayerBody.Create(PreviewModelRoot, "CharacterPreviewBody", true, Layers.Preview); // Полная модель на слое Preview.
            // v0.55: разворачиваем модель лицом к камере превью (камера впереди смотрит вдоль +Z, персонаж по умолчанию смотрит +Z — поворот на 180° по Y).
            PreviewBody.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            PreviewBody.SetWorld(null); // Явно без мира (в меню).
            PreviewBody.SetFirstPerson(false); // Полная модель с головой.
            _previewSuit = true; ApplyPreviewEquipment(); // v1.17.3: по умолчанию показываем скафандр целиком (видны 4 слота покраски).
            PreviewBody.ApplyProfile(CharacterProfile.Current, false); // Текущий профиль.
            // Подиум и кольцо (слой Preview — видны только камере превью).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PreviewPedestal", _stage, new Vector3(0f, -0.07f, 0f), new Vector3(0.92f, 0.07f, 0.92f), RuntimeKit.Lit("CharPrevPedestal", new Color(0.09f, 0.13f, 0.19f), 0.4f, 0.35f), Layers.Preview, false); // Подиум.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PreviewPedestalRing", _stage, new Vector3(0f, 0.005f, 0f), new Vector3(0.96f, 0.012f, 0.96f), RuntimeKit.Lit("CharPrevRing", new Color(0.08f, 0.58f, 0.74f), 0.35f, 0.42f, new Color(0.05f, 0.35f, 0.5f)), Layers.Preview, false); // Бирюзовое кольцо.
            // Свет: два точечных источника рядом со сценой превью (не засвечивают меню из-за малого радиуса).
            GameObject keyGo = new GameObject("PreviewKeyLight"); keyGo.transform.SetParent(_stage, false); keyGo.transform.localPosition = new Vector3(-1.8f, 3.1f, -2.4f); // Ключевой свет.
            Light key = keyGo.AddComponent<Light>(); key.type = LightType.Point; key.color = new Color(1f, 0.90f, 0.78f); key.intensity = 2.6f; key.range = 7f; key.shadows = LightShadows.Soft; // Тёплый ключевой.
            GameObject fillGo = new GameObject("PreviewFillLight"); fillGo.transform.SetParent(_stage, false); fillGo.transform.localPosition = new Vector3(2.2f, 1.9f, -2.0f); // Заполняющий свет.
            Light fill = fillGo.AddComponent<Light>(); fill.type = LightType.Point; fill.color = new Color(0.45f, 0.75f, 1f); fill.intensity = 1.6f; fill.range = 6f; fill.shadows = LightShadows.None; // Холодный заполняющий.
            // RenderTexture и камера превью (портретная, только слой Preview).
            PreviewTexture = new RenderTexture(PreviewTexWidth, PreviewTexHeight, 16, RenderTextureFormat.ARGB32); // Текстура.
            PreviewTexture.name = "CharacterPreviewRT"; PreviewTexture.antiAliasing = 2; PreviewTexture.wrapMode = TextureWrapMode.Clamp; PreviewTexture.Create(); // Параметры.
            GameObject camGo = new GameObject("CharacterPreviewCamera"); camGo.transform.SetParent(_stage, false); // Камера.
            camGo.transform.localPosition = new Vector3(0f, 1.16f, -3.45f); // Спереди, чуть выше пояса.
            camGo.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, 1.02f, 0f) - camGo.transform.localPosition, Vector3.up); // Смотрит на центр персонажа.
            PreviewCamera = camGo.AddComponent<Camera>(); // Компонент.
            PreviewCamera.clearFlags = CameraClearFlags.SolidColor; PreviewCamera.backgroundColor = new Color(0.035f, 0.06f, 0.10f, 1f); // Тёмный фон.
            PreviewCamera.cullingMask = 1 << Layers.Preview; // Только модель/подиум превью.
            PreviewCamera.fieldOfView = 34f; PreviewCamera.nearClipPlane = 0.1f; PreviewCamera.farClipPlane = 20f; PreviewCamera.depth = -10; // Параметры.
            PreviewCamera.targetTexture = PreviewTexture; PreviewCamera.enabled = false; // Рисует только при открытом экране.
        }

        // Открывает экран: загружает профиль, обновляет контролы и превью, включает камеру.
        public void Open()
        {
            _profile = CharacterProfile.Load().Clone(); // Свежая копия из PlayerPrefs.
            IsOpen = true; // Флаг.
            _root.gameObject.SetActive(true); _root.SetAsLastSibling(); // Показываем поверх.
            PreviewYaw = 0f; if (PreviewModelRoot != null) PreviewModelRoot.localRotation = Quaternion.identity; // Сброс поворота.
            if (PreviewCamera != null) PreviewCamera.enabled = true; // Включаем рендер превью.
            if (PreviewBody != null) { PreviewBody.ApplyProfile(_profile, false); ApplyPreviewEquipment(); } // v1.17.3: скафандр/гражданская одежда по переключателю.
            RefreshControls(); // Заполняем поля/ползунки.
            SavedHint.text = "Профиль загружен"; // Статус.
        }

        // Закрывает экран, сохраняет профиль и выключает камеру превью.
        public void Close()
        {
            if (!IsOpen) return; // Уже закрыт.
            SaveProfile(false); // Сохраняем перед закрытием.
            IsOpen = false; // Флаг.
            _root.gameObject.SetActive(false); // Скрываем UI.
            if (PreviewCamera != null) PreviewCamera.enabled = false; // Камера превью выкл.
            _onClose?.Invoke(); // Родительский колбэк.
        }

        // Сохраняет профиль в PlayerPrefs (кнопка «СОХРАНИТЬ» или автосохранение при изменении).
        // v1.17.3: переключение вида превью «скафандр ↔ гражданская одежда» (чтобы ползунки слотов были видны сразу).
        // v1.20: переключатель «скафандр/гражданская одежда» удалён — в Главном меню персонаж всегда в полном скафандре со шлемом.
        public void TogglePreviewMode() { _previewSuit = true; ApplyPreviewEquipment(); }
        void ApplyPreviewEquipment()
        {
            _previewSuit = true;
            if (PreviewBody != null) PreviewBody.SetEquipment(true, true, true, true, true);
            if (PreviewModeButton != null) { Text t = PreviewModeButton.GetComponentInChildren<Text>(); if (t != null) t.text = "Вид: скафандр (всегда)"; }
        }

        public void SaveProfile() { SaveProfile(true); }
        void SaveProfile(bool showHint)
        {
            if (_profile == null) _profile = CharacterProfile.Load().Clone(); // Защита.
            _profile.Sanitize(); // Нормализация (ник не пустой, диапазоны).
            CharacterProfile.Save(_profile); // В PlayerPrefs (JSON + ключи).
            if (NicknameInput != null) NicknameInput.SetTextWithoutNotify(_profile.nickname); // Показываем очищенный ник.
            if (SavedHint != null) SavedHint.text = showHint ? "Профиль сохранён в PlayerPrefs" : ""; // Статус.
            if (PreviewBody != null) PreviewBody.ApplyProfile(_profile, false); // Превью.
        }

        // Вызывается при изменении любого контрола: обновляет превью и сохраняет профиль.
        void OnProfileEdited(bool refreshControls)
        {
            if (_profile == null) return; // Нет профиля.
            _profile.Sanitize(); // Диапазоны (ник не трогаем, если пустой в процессе ввода — см. OnNicknameChanged).
            if (!string.IsNullOrWhiteSpace(_profile.nickname)) CharacterProfile.Save(_profile); // Автосохранение.
            if (PreviewBody != null) PreviewBody.ApplyProfile(_profile, false); // Живое превью.
            if (refreshControls) RefreshControls(); // При необходимости синхронизируем контролы.
            if (SavedHint != null) SavedHint.text = "Сохранено автоматически"; // Статус.
        }

        // Заполняет контролы значениями профиля без вызова колбэков.
        void RefreshControls()
        {
            if (_profile == null) return; // Нет профиля.
            if (NicknameInput != null) NicknameInput.SetTextWithoutNotify(_profile.nickname); // Ник.
            if (BuildSlider != null) BuildSlider.SetValueWithoutNotify(_profile.build); // Телосложение.
            if (SkinSlider != null) SkinSlider.SetValueWithoutNotify(_profile.skinTone); // Кожа.
            if (HairColorSlider != null) HairColorSlider.SetValueWithoutNotify(_profile.hairColor); // Волосы.
            if (ClothColorSlider != null) ClothColorSlider.SetValueWithoutNotify(_profile.clothColor); // Ткань.
            if (HelmetColorSlider != null) HelmetColorSlider.SetValueWithoutNotify(_profile.helmetColor); if (JacketColorSlider != null) JacketColorSlider.SetValueWithoutNotify(_profile.jacketColor);
            if (PantsColorSlider != null) PantsColorSlider.SetValueWithoutNotify(_profile.pantsColor); if (BootsColorSlider != null) BootsColorSlider.SetValueWithoutNotify(_profile.bootsColor);
            if (_buildValue != null) _buildValue.text = _profile.build.ToString("0.00"); // Подпись телосложения.
            if (_skinValue != null) _skinValue.text = Mathf.RoundToInt(_profile.skinTone * 100f) + "%"; // Подпись кожи.
            if (_hairColorValue != null) _hairColorValue.text = Mathf.RoundToInt(_profile.hairColor * 100f) + "%"; // Подпись волос.
            if (_clothColorValue != null) _clothColorValue.text = Mathf.RoundToInt(_profile.clothColor * 100f) + "%"; // Подпись ткани.
            if (_helmetColorValue != null) _helmetColorValue.text = Mathf.RoundToInt(_profile.helmetColor * 100f) + "%"; if (_jacketColorValue != null) _jacketColorValue.text = Mathf.RoundToInt(_profile.jacketColor * 100f) + "%";
            if (_pantsColorValue != null) _pantsColorValue.text = Mathf.RoundToInt(_profile.pantsColor * 100f) + "%"; if (_bootsColorValue != null) _bootsColorValue.text = Mathf.RoundToInt(_profile.bootsColor * 100f) + "%";
            if (HairstyleValue != null) HairstyleValue.text = CharacterProfile.HairstyleNames[_profile.hairstyle]; // Причёска.
            if (FaceValue != null) FaceValue.text = CharacterProfile.FaceStyleNames[_profile.faceStyle]; // Лицо.
            if (OutfitValue != null) OutfitValue.text = CharacterProfile.OutfitStyleNames[_profile.outfitStyle]; // Одежда.
        }

        // Переключает причёску по кругу (delta = ±1).
        public void CycleHairstyle(int delta)
        {
            if (_profile == null) return; // Нет профиля.
            _profile.hairstyle = ((_profile.hairstyle + delta) % CharacterProfile.HairstyleCount + CharacterProfile.HairstyleCount) % CharacterProfile.HairstyleCount; // Циклически.
            if (HairstyleValue != null) HairstyleValue.text = CharacterProfile.HairstyleNames[_profile.hairstyle]; // Надпись.
            OnProfileEdited(false); // Применить/сохранить.
        }

        // Переключает лицо/детали (delta = ±1).
        public void CycleFaceStyle(int delta)
        {
            if (_profile == null) return; // Нет профиля.
            _profile.faceStyle = ((_profile.faceStyle + delta) % CharacterProfile.FaceStyleCount + CharacterProfile.FaceStyleCount) % CharacterProfile.FaceStyleCount; // Циклически.
            if (FaceValue != null) FaceValue.text = CharacterProfile.FaceStyleNames[_profile.faceStyle]; // Надпись.
            OnProfileEdited(false); // Применить/сохранить.
        }

        // Переключает гражданский комплект одежды (delta = ±1).
        public void CycleOutfit(int delta)
        {
            if (_profile == null) return; // Нет профиля.
            _profile.outfitStyle = ((_profile.outfitStyle + delta) % CharacterProfile.OutfitStyleCount + CharacterProfile.OutfitStyleCount) % CharacterProfile.OutfitStyleCount; // Циклически.
            if (OutfitValue != null) OutfitValue.text = CharacterProfile.OutfitStyleNames[_profile.outfitStyle]; // Надпись.
            OnProfileEdited(false); // Применить/сохранить.
        }

        // Устанавливает поворот модели в превью (мышью или тестом).
        public void SetPreviewYaw(float yaw)
        {
            PreviewYaw = yaw; if (PreviewModelRoot != null) PreviewModelRoot.localRotation = Quaternion.Euler(0f, PreviewYaw, 0f); // Поворот.
        }

        // Обработка ввода: вращение мышью по области превью + лёгкая idle-анимация модели.
        void Update()
        {
            if (!IsOpen) return; // Закрыт.
            float dt = Time.unscaledDeltaTime; // Реальное время.
            if (PreviewBody != null) PreviewBody.AnimateLocomotion(0f, 0f, 0f, true, false, false, false, dt); // Живая idle-анимация (Animator).
            if (_previewRawRect != null && Mouse.current != null) // Мышь доступна.
            {
                Vector2 mp = Mouse.current.position.ReadValue(); // Позиция курсора.
                bool over = RectTransformUtility.RectangleContainsScreenPoint(_previewRawRect, mp, null); // Курсор над превью?
                if (Mouse.current.leftButton.wasPressedThisFrame && over) // Начало вращения.
                {
                    _dragging = true; // Тянем.
                    if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null); // Снимаем фокус с поля ввода.
                }
                if (!Mouse.current.leftButton.isPressed) _dragging = false; // Кнопка отпущена.
                if (_dragging && over) SetPreviewYaw(PreviewYaw + Mouse.current.delta.ReadValue().x * 0.45f); // Вращаем по X мыши.
            }
        }

        // --- Хелперы построения UI ---
        Text AddLabel(string text, float x, float y, float w, float h, int size, Color color, TextAnchor anchor)
        {
            return RuntimeKit.UiText("Label", _panel, text, RuntimeKit.UiFont(), size, color, anchor, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -(y + h)), new Vector2(x + w, -y)); // Текст в координатах от левого верхнего угла (offsetMin/offsetMax).
        }

        InputField BuildInputField(float x, float y, float w, float h)
        {
            RectTransform bg = RuntimeKit.UiPanel("NicknameField", _panel, RowBg, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(w, h)); // Фон поля.
            InputField input = bg.gameObject.AddComponent<InputField>(); // Компонент InputField.
            Text txt = RuntimeKit.UiText("Text", bg, "", RuntimeKit.UiFont(), 20, Ink, TextAnchor.MiddleLeft, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f)); txt.supportRichText = false; txt.raycastTarget = false; // Вводимый текст.
            Text ph = RuntimeKit.UiText("Placeholder", bg, "Введите позывной…", RuntimeKit.UiFont(), 19, new Color(0.55f, 0.60f, 0.68f), TextAnchor.MiddleLeft, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f)); ph.raycastTarget = false; // Подсказка.
            input.targetGraphic = bg.GetComponent<Image>(); input.textComponent = txt; input.placeholder = ph; // Связи.
            input.contentType = InputField.ContentType.Standard; input.lineType = InputField.LineType.SingleLine; input.characterLimit = CharacterProfile.NicknameMaxLength; // Одна строка, лимит.
            input.caretColor = Ink; input.selectionColor = new Color(0.97f, 0.68f, 0.33f, 0.4f); // Каретка/выделение.
            input.onValueChanged.AddListener(v => { if (_profile == null) return; _profile.nickname = string.IsNullOrWhiteSpace(v) ? "" : v.Trim(); if (!string.IsNullOrEmpty(_profile.nickname)) { CharacterProfile.Save(_profile); if (SavedHint != null) SavedHint.text = "Сохранено автоматически"; } }); // Ввод ника.
            input.onEndEdit.AddListener(v => { if (_profile == null) return; _profile.nickname = string.IsNullOrWhiteSpace(v) ? CharacterProfile.GenerateNickname() : v.Trim(); _profile.Sanitize(); input.SetTextWithoutNotify(_profile.nickname); CharacterProfile.Save(_profile); if (PreviewBody != null) PreviewBody.ApplyProfile(_profile, false); }); // Завершение ввода — нормализация/сохранение.
            return input; // Поле.
        }

        Slider BuildSliderRow(string label, float y, float min, float max, float step, Action<float> onChange, Func<float, string> format, out Text valueText)
        {
            AddLabel(label, 40f, y + 6f, 150f, 36f, 18, Ink, TextAnchor.MiddleLeft); // Подпись.
            Text val = AddLabel("", 462f, y + 6f, 88f, 36f, 17, Accent, TextAnchor.MiddleRight); // Значение.
            valueText = val; // Сохраняем для обновления при открытии/изменении.
            float initial = min + (max - min) * 0.5f; // Будет заменено в RefreshControls.
            Slider s = UiWidgets.MakeSlider(_panel, 190f, y + 4f, 262f, 40f, min, max, initial, v => { val.text = format(v); onChange(v); }); // Ползунок.
            s.gameObject.name = "Slider_" + label; val.gameObject.name = "Value_" + label; // v0.58: стабильные имена для привязки после запекания сцены.
            val.text = format(initial); // Начальная подпись.
            return s; // Слайдер.
        }

        Text BuildCyclerRow(string label, float y, Action<int> onDelta, out Button leftButton, int labelSize = 18)
        {
            AddLabel(label, 40f, y + 6f, 150f, 36f, labelSize, Ink, TextAnchor.MiddleLeft); // Подпись.
            Text value = AddLabel("", 236f, y + 6f, 232f, 36f, 18, Accent, TextAnchor.MiddleCenter); value.gameObject.name = "Value_" + label; // Текущее значение.
            leftButton = UiWidgets.MakeButton(_panel, "‹", 190f, y + 2f, 44f, 42f, () => onDelta(-1), 26); leftButton.gameObject.name = "Btn_Left_" + label; // Влево.
            Button rightBtn = UiWidgets.MakeButton(_panel, "›", 470f, y + 2f, 44f, 42f, () => onDelta(+1), 26); rightBtn.gameObject.name = "Btn_Right_" + label; // Вправо.
            return value; // Текст значения.
        }
    }
}
