using System.Collections; // IEnumerator для плавного затемнения.
using System.Collections.Generic; // List для слотов.
using UnityEngine; // Unity API.
using UnityEngine.EventSystems; // PointerEventData.
using UnityEngine.UI; // uGUI: Canvas, Text, Image.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Весь интерфейс прототипа строится кодом при старте: HUD, рюкзак, записка, орбитальная карта, затемнение.</summary>
    public class GameUI : MonoBehaviour
    {
        // --- Цвета и шрифт ---
        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f, 1f); // Основной светлый текст.
        static readonly Color Muted = new Color(0.70f, 0.75f, 0.82f, 1f); // Второстепенный текст.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f, 1f); // Оранжевый акцент (как фургон).
        static readonly Color PanelBg = new Color(0.04f, 0.07f, 0.12f, 0.86f); // Тёмно-синяя полупрозрачная панель.
        static readonly Color PanelSolid = new Color(0.05f, 0.09f, 0.15f, 0.97f); // Почти непрозрачная панель модалок.
        static readonly Color SlotBg = new Color(0.10f, 0.15f, 0.22f, 0.95f); // Фон ячейки инвентаря.
        static readonly Color SlotSel = new Color(0.20f, 0.28f, 0.38f, 1f); // Фон выбранной ячейки.
        static readonly Color EquipSlotBg = new Color(0.09f, 0.13f, 0.20f, 0.95f); // Фон пустого слота экипировки.
        static readonly Color EquipSlotOn = new Color(0.12f, 0.22f, 0.30f, 0.98f); // Фон слота с надетым предметом.
        static readonly Color OxygenGood = new Color(0.38f, 0.90f, 0.96f, 1f); // Кислорода достаточно.
        static readonly Color OxygenMid = new Color(1f, 0.72f, 0.30f, 1f); // Кислорода мало.
        static readonly Color OxygenBad = new Color(1f, 0.42f, 0.38f, 1f); // Кислород на нуле / нет баллона.
        Font _font; // Шрифт для всех надписей.

        // --- Ссылки на HUD ---
        Text _objectiveTitle, _objectiveSub, _prompt, _status, _toast; // Текстовые поля HUD (подсказка управления в правом верхнем углу удалена).
        RectTransform _oxygenPanel; // Панель кислорода на HUD (слева снизу).
        Image _oxygenFill; // Полоса заряда баллона на HUD.
        Text _oxygenText; // Текст заряда баллона и фильтра на HUD.
        public PlayerRig Player; // Ссылка на игрока (надевание/снятие экипировки, кислород, фильтр) — назначает WorldBootstrap.
        RectTransform _promptPanel, _toastPanel; // Подложки подсказки и всплывающего сообщения.
        RectTransform _stormPanel; // Панель предупреждения о планетарной буре и радиации.
        Text _stormText; // Текст состояния бури/радиации в салоне.
        Text _flightTitle, _flightSub; // Крупный титр при перелёте.
        Image _fade; // Чёрный полноэкранный прямоугольник для затемнения.
        // --- v0.19: индикатор автосохранения, панель контекстных подсказок и триггеры тултипов ---
        RectTransform _autoSaveRoot; CanvasGroup _autoSaveGroup; Text _autoSaveText; float _autoSaveUntil; // Индикатор «Автосохранение...».
        RectTransform _assistantRoot; CanvasGroup _assistantGroup; Text _assistantText; float _assistantUntil; float _assistantShownAt; string _assistantId = ""; // «Бортовой ассистент».
        // --- v0.34: единый контейнер визор-HUD, динамический баннер заданий и стек уведомлений ---
        public const float ObjectiveVisibleSeconds = 5f; // Баннер чекпоинта/задания виден 5 секунд после старта/обновления текста.
        RectTransform _hudRoot; // Корень всего игрового HUD (скрывается при снятом шлеме; подсказки прицела — вне него).
        RectTransform _leftStack; // Вертикальный контейнер (VerticalLayoutGroup) баннера заданий и подсказок ассистента.
        RectTransform _objectiveRoot; CanvasGroup _objectiveGroup; Text _objectiveTitleLegacy; // Корень/группа/старое поле (не используется).
        string _objectiveLastTitle = "", _objectiveLastSub = ""; // Последние тексты задания (повтор каждым кадром не перезапускает таймер).
        float _objectiveUntil, _objectiveShownAt; bool _objectiveInitialized; // Таймер 5 с и время плавного появления.
        LayoutElement _objectiveSubLayout, _assistantLayout; // Элементы авторазмера по высоте текста.
        public bool HudVisible => _hudRoot != null && _hudRoot.gameObject.activeSelf; // Виден ли визор-HUD (шлем надет).
        public bool ObjectiveBannerVisible => _objectiveRoot != null && _objectiveRoot.gameObject.activeSelf; // Виден ли баннер задания.
        public string ObjectiveBannerTitle => _objectiveTitle != null ? _objectiveTitle.text : ""; // Заголовок баннера.
        public string ObjectiveBannerText => _objectiveSub != null ? _objectiveSub.text : ""; // Текст задания.
        public float ObjectiveBannerRemaining => Mathf.Max(0f, _objectiveUntil - Time.unscaledTime); // Остаток 5-секундного показа.
        public float ObjectiveBannerAlpha => _objectiveGroup != null ? _objectiveGroup.alpha : 0f; // Прозрачность (плавное появление/скрытие).
        public RectTransform ObjectiveBannerRoot => _objectiveRoot; public RectTransform LeftStackRoot => _leftStack; public RectTransform AssistantRoot => _assistantRoot; // Для тестов вёрстки.
        readonly UiTooltipTrigger[] _slotTooltips = new UiTooltipTrigger[Inventory.SlotCount]; // Тултипы 20 ячеек рюкзака.
        readonly UiTooltipTrigger[] _equipTooltips = new UiTooltipTrigger[EquipmentRules.SlotCount]; // Тултипы 5 слотов экипировки.
        readonly List<UiTooltipTrigger> _quickSlotTooltips = new List<UiTooltipTrigger>(); // Тултипы быстрых слотов в рюкзаке.
        public bool AutoSaveIndicatorVisible => _autoSaveRoot != null && _autoSaveRoot.gameObject.activeSelf; // Виден ли индикатор автосохранения.
        public string AutoSaveIndicatorText => _autoSaveText != null ? _autoSaveText.text : ""; // Текст индикатора.
        public bool AssistantHintVisible => _assistantRoot != null && _assistantRoot.gameObject.activeSelf; // Видна ли подсказка ассистента.
        public string AssistantHintText => _assistantText != null ? _assistantText.text : ""; // Текст подсказки.
        public string AssistantHintId => _assistantId; // id последней показанной подсказки.
        Text[] _quickNames = new Text[Inventory.QuickCount]; // Названия предметов в быстрых слотах.
        Image[] _quickBgs = new Image[Inventory.QuickCount]; // Фон быстрых слотов.
        Image[] _quickIcons = new Image[Inventory.QuickCount]; // Иконки предметов в HUD-слотах.
        readonly Image[] _slotIcons = new Image[Inventory.SlotCount]; // Иконки в 20 ячейках рюкзака.
        readonly List<Image> _quickSlotIcons = new List<Image>(); // Иконки быстрых слотов в окне рюкзака.
        float _toastUntil; // До какого времени (Time.unscaledTime) показывать всплывающее сообщение.
        float _titleUntil; // До какого времени показывать крупный титр.
        CanvasGroup _titleGroup; // Прозрачность титра.

        // --- Ссылки на модальные окна ---
        RectTransform _inventoryRoot, _noteRoot, _mapRoot; // Корни трёх модальных окон.
        Text _invTitle, _invSub, _invFooter; // Тексты окна рюкзака.
        readonly Text[] _slotNames = new Text[Inventory.SlotCount]; // Названия в 20 ячейках.
        readonly Text[] _slotCounts = new Text[Inventory.SlotCount]; // Количество в 20 ячейках.
        readonly Image[] _slotBgs = new Image[Inventory.SlotCount]; // Фон 20 ячеек.
        readonly Button[] _slotButtons = new Button[Inventory.SlotCount]; // Кнопки 20 ячеек (клики мышью).
        readonly Image[] _quickSlotBgs = new Image[Inventory.QuickCount]; // Фон быстрых слотов в окне рюкзака.
        readonly Button[] _quickSlotButtons = new Button[Inventory.QuickCount]; // Кнопки быстрых слотов в окне рюкзака.
        Text _invInfo; // Строка с выбранным предметом и подсказкой.
        int _selectedSlot = -1; // Выбранная ячейка рюкзака (-1 — ничего не выбрано).
        readonly Image[] _equipIcons = new Image[EquipmentRules.SlotCount]; // Иконки надетых предметов.
        readonly Image[] _equipBgs = new Image[EquipmentRules.SlotCount]; // Фоны слотов экипировки.
        readonly Text[] _equipNames = new Text[EquipmentRules.SlotCount]; // Названия надетых предметов.
        readonly Text[] _equipExtras = new Text[EquipmentRules.SlotCount]; // Нижние строки слотов (O₂ / фильтр).
        readonly Button[] _equipButtons = new Button[EquipmentRules.SlotCount]; // Кнопки слотов экипировки.
        Image _o2BarFill; // Полоса кислорода на слоте рюкзака с баллоном.
        Button _useButton; // Контекстная кнопка «Использовать / Надеть / Заправить баллон».
        Text _useButtonLabel; // Подпись контекстной кнопки.
        // v0.41: Drag & Drop по ячейкам рюкзака/быстрых слотов (перенос/обмен предметов мышью).
        enum SlotKind { Main, Quick, Equip }
        RectTransform _dragGhost; Image _dragGhostIcon; // Перетаскиваемая иконка-призрак.
        bool _dragActive; SlotKind _dragKind; int _dragIndex; // Источник перетаскивания.
        PlayerBody _previewBody; // Модель персонажа в превью рюкзака (обновляется по экипировке).
        Camera _previewCamera; // Камера предпросмотра персонажа в рюкзаке.
        RenderTexture _previewRT; // Текстура предпросмотра.
        Transform _previewModelRoot; // Контейнер модели персонажа для вращения в предпросмотре.
        Text _noteTitle, _noteAuthor, _noteBody; // Тексты записки.
        Text _mapTitle, _mapBody, _mapChecklist, _mapHint; // Тексты орбитальной карты.
        Inventory _inventory; // Ссылка на инвентарь для отрисовки.

        // --- Публичные состояния, которые читают другие системы ---
        public bool InventoryOpen { get; private set; } // Открыт ли рюкзак.
        public bool NoteOpen { get; private set; } // Открыта ли записка.
        public bool MapOpen { get; private set; } // Открыта ли орбитальная карта.
        public CraftingPanel Crafting; // Окно верстака (создаётся CraftingSystem в том же Canvas-дереве).
        // --- HUD витальных показателей (v0.11.0) ---
        Image _hudHpFill, _hudO2Icon; // Полоса HP и иконка кислорода.
        Text _hudHpValue, _hudHpPercent; // Числовое значение и процент HP.
        float _hudHp01 = 1f; // Текущее здоровье 0..1 (для пульсации <25% и виньетки).
        Image _hudRadFill; // Полоса RAD.
        Text _hudRadText; // Подпись RAD (процент/статус).
        RectTransform _hudFilterRoot; // Строка активного фильтра (видна только при активированном фильтре).
        Image _hudFilterFill; // Полоса оставшегося ресурса фильтра.
        Text _hudFilterText; // Текст фильтра («ФИЛЬТР · 96% · В РЮКЗАКЕ»).
        bool _hudFilterOn; float _hudFilter01 = 1f; // Состояние фильтра для плавной анимации.
        RectTransform _weatherPanel; // Датчик погоды/бури (справа сверху).
        Image _weatherBg, _weatherDot; // Фон и светодиод датчика.
        Text _weatherTitle, _weatherText; // Заголовок и состояние погоды.
        int _weatherMode; // 0 — ясно, 1 — предупреждение (мигает), 2 — буря (мигает).
        Image _vignette, _damageFlash; // Виньетка по краям (HP<25% / удушье) и вспышка урона.
        float _hudDamageFlash, _hudSuffocation; // Значения эффектов от HealthSystem.
        bool _hudNoO2, _hudO2Low; // Нет кислорода / низкий остаток (для мигания индикатора O₂).
        float _hudWarnAlpha = 1f; // Текущая прозрачность тревожных элементов (для тестов/отладки).
        public bool CraftOpen => Crafting != null && Crafting.IsOpen; // Открыто ли окно крафта (блокирует обзор/движение игрока).
        public static GameUI Instance { get; private set; } // v0.41: глобальный доступ к UI для проверки модальных окон.
        // v0.41: глобальный флаг любого открытого модального UI (рюкзак, записка, карта, верстак, пауза/настройки).
        // Пока он true, курсор свободен/виден, а обзор и машина не перехватывают мышь и не ставят CursorLockMode.Locked.
        public static bool IsAnyUIOpen => Instance != null && (Instance.InventoryOpen || Instance.NoteOpen || Instance.MapOpen || Instance.CraftOpen || (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen));

        void Awake() { Instance = this; } // v0.41: регистрируем единственный экземпляр UI.
        void OnDestroy() { if (Instance == this) Instance = null; } // Сброс ссылки.

        // v0.41: единое управление курсором. free=true — открыт UI (None + visible), иначе захват для обзора (Locked + скрыт).
        public static void ApplyCursorState(bool free)
        {
            if (free) { if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None; if (!Cursor.visible) Cursor.visible = true; }
            else { if (Cursor.lockState != CursorLockMode.Locked) Cursor.lockState = CursorLockMode.Locked; if (Cursor.visible) Cursor.visible = false; }
        }

        // Инициализация: создаём Canvas и все элементы. Вызывается из WorldBootstrap после создания UI-объекта.
        public void Build()
        {
            _font = RuntimeKit.UiFont(); // Общий системный шрифт с кириллицей (Arial/Helvetica/Segoe UI/LegacyRuntime).
            GameObject canvasGo = new GameObject("UI_Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Создаём Canvas с рейкастером для кнопок паузы.
            canvasGo.transform.SetParent(transform, false); // Делаем дочерним объекту UI.
            Canvas canvas = canvasGo.GetComponent<Canvas>(); // Компонент Canvas.
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; // Поверх всего мира.
            canvas.sortingOrder = 100; // Самый верхний слой.
            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>(); // Масштабирование под разрешение.
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; // Масштабируем от референсного разрешения.
            scaler.referenceResolution = new Vector2(1920f, 1080f); // Референс 1920×1080.
            scaler.matchWidthOrHeight = 0.5f; // Компромисс между шириной и высотой.
            _hudRoot = RuntimeKit.UiPanel("HudRoot", canvasGo.transform, new Color(0f, 0f, 0f, 0f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // v0.34: единый корень визор-HUD (датчики/баннеры/слоты) — скрывается без шлема.
            TransparentHit(_hudRoot); // Не перехватывает клики.
            BuildHud(_hudRoot); // Строим HUD внутри визор-корня (подсказка прицела остаётся вне него).
            BuildInventory(canvasGo.transform); // Строим окно рюкзака.
            BuildNote(canvasGo.transform); // Строим окно записки.
            BuildMap(canvasGo.transform); // Строим орбитальную карту.
            BuildOverlays(canvasGo.transform); // Строим титр и затемнение.
            ShowPrompt(""); // Изначально подсказка пустая.
            HideToast(); // Изначально сообщение скрыто.
        }

        // Создаёт HUD в стиле научно-фантастической лунной экспедиции: виньетка/вспышка урона, цель, прицел, подсказка,
        // панель жизнеобеспечения (HP, O₂, RAD + фильтр, статус), датчик погоды/бури, быстрые слоты, тост и строка бури.
        void BuildHud(Transform root)
        {
            // Виньетка (пульсирует при HP<25% и удушье) и вспышка урона — позади панелей HUD, клики не перехватывают.
            _vignette = MakeFullscreenOverlay("LowHealthVignette", root, BuildVignetteSprite(), new Color(0.9f, 0.08f, 0.06f, 0f)); // Лёгкая виньетка по краям экрана.
            _damageFlash = MakeFullscreenOverlay("DamageFlash", root, null, new Color(0.95f, 0.08f, 0.05f, 0f)); // Красная вспышка при уроне.
            // ================= v0.34: ЛЕВЫЙ ВЕРХНИЙ СТЕК (VerticalLayoutGroup): баннер заданий + подсказки ассистента =================
            _leftStack = RuntimeKit.UiPanel("LeftTopStack", root, new Color(0f, 0f, 0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -20f), new Vector2(520f, 80f)); // Контейнер стека.
            TransparentHit(_leftStack); // Не перехватывает клики.
            VerticalLayoutGroup stackVlg = _leftStack.gameObject.AddComponent<VerticalLayoutGroup>(); // Вертикальная раскладка дочерних баннеров.
            stackVlg.childAlignment = TextAnchor.UpperLeft; stackVlg.childControlWidth = true; stackVlg.childControlHeight = true; stackVlg.childForceExpandWidth = true; stackVlg.childForceExpandHeight = false; stackVlg.spacing = 6f; stackVlg.padding = new RectOffset(0, 0, 0, 0); // Компактные отступы.
            ContentSizeFitter stackFit = _leftStack.gameObject.AddComponent<ContentSizeFitter>(); stackFit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained; stackFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize; // Высота стека по содержимому.
            // Баннер цели экспедиции/чекпоинта: фон автоматически подстраивается под объём текста (ContentSizeFitter + VerticalLayoutGroup).
            _objectiveRoot = RuntimeKit.UiPanel("Objective", _leftStack, PanelBg, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(520f, 56f)); // Фон баннера.
            Image objBg = _objectiveRoot.GetComponent<Image>(); if (objBg != null) objBg.raycastTarget = false; // Не ловит клики.
            _objectiveGroup = _objectiveRoot.gameObject.AddComponent<CanvasGroup>(); _objectiveGroup.alpha = 0f; _objectiveGroup.blocksRaycasts = false; // Плавное появление/затухание.
            VerticalLayoutGroup objVlg = _objectiveRoot.gameObject.AddComponent<VerticalLayoutGroup>(); // Вертикальная раскладка заголовка и текста.
            objVlg.childAlignment = TextAnchor.UpperLeft; objVlg.childControlWidth = true; objVlg.childControlHeight = true; objVlg.childForceExpandWidth = true; objVlg.childForceExpandHeight = false; objVlg.spacing = 1f; objVlg.padding = new RectOffset(12, 12, 6, 7); // Уменьшенные отступы.
            ContentSizeFitter objFit = _objectiveRoot.gameObject.AddComponent<ContentSizeFitter>(); objFit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained; objFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize; // Фон по высоте текста.
            _objectiveTitle = RuntimeKit.UiText("Title", _objectiveRoot, "LUNAR BOARD · ЭКСПЕДИЦИЯ", _font, 18, Accent, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, true); // Заголовок задания (компактнее).
            _objectiveTitle.horizontalOverflow = HorizontalWrapMode.Wrap; _objectiveTitle.verticalOverflow = VerticalWrapMode.Overflow; _objectiveTitle.lineSpacing = 0.92f; _objectiveTitle.raycastTarget = false; // Плотные строки.
            LayoutElement titleLe = _objectiveTitle.gameObject.AddComponent<LayoutElement>(); titleLe.preferredHeight = 22f; // Высота заголовка.
            _objectiveSub = RuntimeKit.UiText("Sub", _objectiveRoot, "", _font, 13, Ink, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero); // Подзаголовок задания (компактнее).
            _objectiveSub.horizontalOverflow = HorizontalWrapMode.Wrap; _objectiveSub.verticalOverflow = VerticalWrapMode.Overflow; _objectiveSub.lineSpacing = 0.95f; _objectiveSub.raycastTarget = false; // Плотные строки.
            _objectiveSubLayout = _objectiveSub.gameObject.AddComponent<LayoutElement>(); _objectiveSubLayout.preferredHeight = 18f; // Высота текста (пересчитывается в SetObjective).
            _objectiveRoot.gameObject.SetActive(false); // До первого задания баннер скрыт.
            // Прицел в центре экрана — маленькая точка.
            TransparentHit(RuntimeKit.UiPanel("Crosshair", root, new Color(1f, 1f, 1f, 0.82f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(6f, 6f))); // v0.41: прицел не ловит клики.
            // (Текстовая инструкция управления в правом верхнем углу удалена: остаются обучение и контекстные подсказки.)
            // Панель контекстной подсказки внизу по центру — ВНЕ визор-корня, чтобы интерактивные подсказки прицела работали и без шлема.
            _promptPanel = RuntimeKit.UiPanel("PromptPanel", root.parent, PanelBg, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 252f), new Vector2(980f, 46f)); // Над панелью жизнеобеспечения (не перекрывает её).
            TransparentHit(_promptPanel); // v0.41: панель подсказки не перехватывает клики.
            _prompt = RuntimeKit.UiText("Prompt", _promptPanel, "", _font, 19, Ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(14f, 4f), new Vector2(-14f, -4f));

            // ================= ПАНЕЛЬ ЖИЗНЕОБЕСПЕЧЕНИЯ (слева снизу): HP, O₂, RAD, фильтр, статус =================
            // Компактная версия v0.16: 400×138 вместо 620×214 (−35% по ширине и высоте), уменьшены отступы, шрифты и иконки.
            _oxygenPanel = RuntimeKit.UiPanel("VitalsPanel", root, PanelBg, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(22f, 20f), new Vector2(400f, 138f)); // Корень панели (имя _oxygenPanel сохранено для совместимости).
            TransparentHit(_oxygenPanel); // Панель не перехватывает клики.
            RectTransform vit = _oxygenPanel; // Ссылка для раскладки.
            HudRect("VitalsLine", vit, new Color(0.30f, 0.80f, 0.95f, 0.85f), 0f, 135f, 400f, 2f); // Бирюзовая линия сверху.
            HudRect("VitalsAccent", vit, Accent, 0f, 135f, 78f, 2f); // Оранжевый акцент.
            HudRect("VitalsCorner", vit, new Color(0.30f, 0.80f, 0.95f, 0.55f), 0f, 0f, 2f, 135f); // Боковая линия.
            HudText("VitalsHeader", vit, "ЖИЗНЕОБЕСПЕЧЕНИЕ · ЭКСПЕДИЦИЯ", 10, new Color(0.45f, 0.80f, 0.94f, 1f), TextAnchor.UpperLeft, 10f, 119f, 380f, 14f); // Компактный заголовок панели.
            // --- HP: полоса + число + процент ---
            HudText("HpLabel", vit, "HP", 14, new Color(0.40f, 0.86f, 1f, 1f), TextAnchor.MiddleLeft, 10f, 94f, 30f, 22f, true); // Метка HP.
            _hudHpValue = HudText("HpValue", vit, "100 / 100", 13, Ink, TextAnchor.MiddleLeft, 40f, 94f, 94f, 22f, true); // Здоровье числом.
            _hudHpFill = HudBar("HpBar", vit, 138f, 100f, 190f, 9f, new Color(0.30f, 0.86f, 0.98f, 1f)); // Полоса здоровья.
            _hudHpPercent = HudText("HpPercent", vit, "100%", 12, Ink, TextAnchor.MiddleRight, 334f, 94f, 56f, 22f, true); // Процент HP.
            // --- O₂: иконка баллона, подпись, полоса ---
            _hudO2Icon = HudIcon("O2Icon", vit, "o2_pack", 8f, 61f, 22f); // Компактная иконка баллона.
            _oxygenText = HudText("OxygenText", vit, "КИСЛОРОД · БАЛЛОН 100%", 10, OxygenGood, TextAnchor.MiddleLeft, 36f, 72f, 354f, 15f, true); // Текст кислорода.
            _oxygenFill = HudBar("O2Bar", vit, 36f, 62f, 354f, 8f, OxygenGood); // Полоса кислорода.
            // --- RAD: полоса с отметкой критического порога 25% и подпись ---
            HudText("RadLabel", vit, "RAD", 12, new Color(1f, 0.72f, 0.30f, 1f), TextAnchor.MiddleLeft, 8f, 38f, 32f, 18f, true); // Метка RAD.
            _hudRadFill = HudBar("RadBar", vit, 42f, 43f, 206f, 8f, OxygenGood); // Полоса радиации.
            RectTransform radBg = _hudRadFill.transform.parent as RectTransform; // Фон полосы RAD.
            if (radBg != null) // Отметка критического порога (25%) поверх полосы.
            {
                RectTransform mark = RuntimeKit.UiPanel("RadCriticalMark", radBg, new Color(1f, 0.42f, 0.36f, 0.95f), new Vector2(HealthSystem.CriticalRadiationThreshold, 0f), new Vector2(HealthSystem.CriticalRadiationThreshold, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(2f, 14f));
                mark.GetComponent<Image>().raycastTarget = false; // Не кликабельна.
            }
            _hudRadText = HudText("RadText", vit, "RAD 0% · норма", 10, Ink, TextAnchor.MiddleRight, 252f, 38f, 140f, 18f, true); // Текст RAD.
            // --- Активный фильтр от радиации (строка видна только когда фильтр активирован) ---
            _hudFilterRoot = HudRect("FilterRow", vit, new Color(0.08f, 0.16f, 0.22f, 0.60f), 8f, 17f, 384f, 20f); // Подложка строки фильтра.
            HudIcon("FilterIcon", _hudFilterRoot, "rad_filter", 3f, 2f, 16f); // Компактная иконка фильтра.
            _hudFilterText = HudText("FilterText", _hudFilterRoot, "ФИЛЬТР · 100%", 10, OxygenGood, TextAnchor.MiddleLeft, 22f, 2f, 214f, 16f, true); // Текст и ресурс фильтра.
            _hudFilterFill = HudBar("FilterBar", _hudFilterRoot, 240f, 7f, 136f, 6f, OxygenGood); // Прогресс-бар оставшегося ресурса фильтра.
            _hudFilterRoot.gameObject.SetActive(false); // Скрыта, пока фильтр не активирован.
            // --- Строка статуса/предупреждений (БЕЗ ШЛЕМА, БЕЗ КУРТКИ, зона) ---
            _status = HudText("Status", vit, "", 10, Ink, TextAnchor.MiddleLeft, 10f, 1f, 380f, 14f, true); // Статус внизу панели.

            // ================= ДАТЧИК ПОГОДЫ / БУРИ (справа сверху) =================
            _weatherPanel = RuntimeKit.UiPanel("WeatherPanel", root, PanelBg, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -22f), new Vector2(440f, 60f)); // Компактный индикатор атмосферы в правом верхнем углу (без лишней текстовой инструкции).
            _weatherBg = _weatherPanel.GetComponent<Image>(); _weatherBg.raycastTarget = false; // Фон датчика.
            HudRect("WeatherLine", _weatherPanel, new Color(0.30f, 0.80f, 0.95f, 0.80f), 0f, 0f, 440f, 2f); // Линия снизу.
            _weatherDot = HudRect("WeatherDot", _weatherPanel, OxygenGood, 14f, 24f, 12f, 12f).GetComponent<Image>(); // Светодиод состояния.
            _weatherTitle = HudText("WeatherTitle", _weatherPanel, "АТМОСФЕРА · ДАТЧИК БУРИ", 11, new Color(0.45f, 0.80f, 0.94f, 1f), TextAnchor.UpperLeft, 36f, 36f, 392f, 16f); // Заголовок датчика.
            _weatherText = HudText("WeatherText", _weatherPanel, "ЯСНО", 17, OxygenGood, TextAnchor.MiddleLeft, 36f, 8f, 392f, 26f, true); // Состояние погоды.

            // Быстрые слоты внизу по центру.
            for (int i = 0; i < Inventory.QuickCount; i++) // Пять слотов.
            {
                float x = (i - (Inventory.QuickCount - 1) * 0.5f) * 88f; // Смещение по X относительно центра.
                RectTransform slot = RuntimeKit.UiPanel($"Quick{i + 1}", root, SlotBg, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(x, 28f), new Vector2(78f, 78f)); // Подложка слота.
                _quickBgs[i] = slot.GetComponent<Image>(); TransparentHit(slot); // v0.41: HUD-слоты декоративные и не ловят клики.
                RuntimeKit.UiText("Num", slot, (i + 1).ToString(), _font, 15, Accent, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(7f, 4f), new Vector2(-6f, -6f)); // Номер слота.
                _quickNames[i] = RuntimeKit.UiText("Name", slot, "", _font, 11, Ink, TextAnchor.LowerCenter, Vector2.zero, Vector2.one, new Vector2(2f, 4f), new Vector2(-2f, -50f)); // Название предмета (внизу).
                _quickIcons[i] = MakeIcon(slot, 42f, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f)); // Иконка предмета сверху по центру.
            }
            // Всплывающее сообщение сверху по центру.
            _toastPanel = RuntimeKit.UiPanel("ToastPanel", root, new Color(0.04f, 0.07f, 0.12f, 0.92f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -132f), new Vector2(980f, 52f));
            TransparentHit(_toastPanel); // v0.41: баннер уведомлений не перехватывает клики.
            _toast = RuntimeKit.UiText("Toast", _toastPanel, "", _font, 19, Ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(16f, 4f), new Vector2(-16f, -4f));
            // Панель состояния планетарной бури/радиации (под всплывающим сообщением).
            _stormPanel = RuntimeKit.UiPanel("StormPanel", root, new Color(0.12f, 0.06f, 0.03f, 0.90f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -196f), new Vector2(1220f, 44f)); // Тёмно-янтарная подложка.
            TransparentHit(_stormPanel); // v0.41: панель бури не перехватывает клики.
            _stormText = RuntimeKit.UiText("StormText", _stormPanel, "", _font, 18, new Color(1f, 0.78f, 0.42f), TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(14f, 3f), new Vector2(-14f, -3f)); // Текст.
            _stormPanel.gameObject.SetActive(false); // Пока нет бури — скрыта.
            // ================= v0.19: ПАНЕЛЬ КОНТЕКСТНЫХ ПОДСКАЗОК «БОРТОВОЙ АССИСТЕНТ» (слева сверху под целью) =================
            _assistantRoot = RuntimeKit.UiPanel("AssistantHint", _leftStack, new Color(0.04f, 0.07f, 0.12f, 0.93f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(520f, 74f)); // Баннер «Бортового ассистента» в общем вертикальном стеке.
            Image abg = _assistantRoot.GetComponent<Image>(); if (abg != null) abg.raycastTarget = false; // Не перехватывает клики.
            _assistantGroup = _assistantRoot.gameObject.AddComponent<CanvasGroup>(); _assistantGroup.alpha = 1f; _assistantGroup.blocksRaycasts = false; // Плавное появление.
            VerticalLayoutGroup asVlg = _assistantRoot.gameObject.AddComponent<VerticalLayoutGroup>(); // Вертикальная раскладка: заголовок + текст.
            asVlg.childAlignment = TextAnchor.UpperLeft; asVlg.childControlWidth = true; asVlg.childControlHeight = true; asVlg.childForceExpandWidth = true; asVlg.childForceExpandHeight = false; asVlg.spacing = 2f; asVlg.padding = new RectOffset(14, 14, 7, 8); // Компактные отступы.
            ContentSizeFitter asFit = _assistantRoot.gameObject.AddComponent<ContentSizeFitter>(); asFit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained; asFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize; // Высота по тексту.
            Text asTitle = RuntimeKit.UiText("Title", _assistantRoot, "БОРТОВОЙ АССИСТЕНТ · ПОДСКАЗКА", _font, 11, new Color(0.42f, 0.86f, 1f, 1f), TextAnchor.UpperLeft, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, true); // Заголовок.
            asTitle.raycastTarget = false; LayoutElement asTitleLe = asTitle.gameObject.AddComponent<LayoutElement>(); asTitleLe.preferredHeight = 16f; // Высота заголовка.
            _assistantText = RuntimeKit.UiText("Text", _assistantRoot, "", _font, 14, Ink, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero); // Текст подсказки.
            _assistantText.horizontalOverflow = HorizontalWrapMode.Wrap; _assistantText.verticalOverflow = VerticalWrapMode.Overflow; _assistantText.lineSpacing = 1.0f; _assistantText.raycastTarget = false; // Плотные строки.
            _assistantLayout = _assistantText.gameObject.AddComponent<LayoutElement>(); _assistantLayout.preferredHeight = 20f; // Высота текста (пересчитывается в ShowAssistantHint).
            _assistantRoot.gameObject.SetActive(false); // Скрыта до первой подсказки.
            // ================= v0.19: ИНДИКАТОР АВТОСОХРАНЕНИЯ (правый нижний угол, 2–3 с) =================
            _autoSaveRoot = RuntimeKit.UiPanel("AutoSaveIndicator", root, new Color(0.04f, 0.07f, 0.12f, 0.90f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-22f, 20f), new Vector2(252f, 34f)); // Уголок экрана.
            Image asbg = _autoSaveRoot.GetComponent<Image>(); if (asbg != null) asbg.raycastTarget = false; // Не мешает кликам.
            _autoSaveGroup = _autoSaveRoot.gameObject.AddComponent<CanvasGroup>(); _autoSaveGroup.alpha = 1f; _autoSaveGroup.blocksRaycasts = false; // Плавное затухание.
            RectTransform asDot = RuntimeKit.UiPanel("Dot", _autoSaveRoot, new Color(0.42f, 0.86f, 1f, 1f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0.5f), new Vector2(12f, 17f), new Vector2(8f, 8f)); // Иконка-точка.
            if (asDot.GetComponent<Image>() != null) asDot.GetComponent<Image>().raycastTarget = false;
            _autoSaveText = RuntimeKit.UiText("Text", _autoSaveRoot, "Автосохранение...", _font, 15, Ink, TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(28f, 2f), new Vector2(-10f, -2f)); // Надпись.
            _autoSaveRoot.gameObject.SetActive(false); // Скрыт до автосохранения.
            // Начальные значения HUD.
            SetHealth(100f); SetWeather(false, false, 60f, 0f, 0f); // HP 100%, штиль.
            if (_hudFilterRoot != null) _hudFilterRoot.gameObject.SetActive(false); // Фильтр не активен.
        }

        // Панель HUD в координатах от левого нижнего угла родителя (не перехватывает клики).
        RectTransform HudRect(string name, Transform parent, Color color, float x, float y, float w, float h)
        {
            RectTransform rt = RuntimeKit.UiPanel(name, parent, color, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(x, y), new Vector2(w, h)); // Панель.
            rt.GetComponent<Image>().raycastTarget = false; // HUD не ловит клики.
            return rt; // Готово.
        }

        // Текст HUD в координатах от левого нижнего угла родителя.
        Text HudText(string name, Transform parent, string content, int size, Color color, TextAnchor anchor, float x, float y, float w, float h, bool shadow = false)
        {
            return RuntimeKit.UiText(name, parent, content, _font, size, color, anchor, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(x, y), new Vector2(x + w, y + h), shadow); // Текст.
        }

        // Иконка предмета в HUD (без фона) от левого нижнего угла родителя.
        Image HudIcon(string name, Transform parent, string iconId, float x, float y, float size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image)); // Объект иконки.
            go.transform.SetParent(parent, false); // В родителя.
            RectTransform rt = go.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 0f); rt.pivot = new Vector2(0f, 0f); rt.anchoredPosition = new Vector2(x, y); rt.sizeDelta = new Vector2(size, size); // Позиция и размер.
            Image img = go.GetComponent<Image>(); img.sprite = RuntimeKit.IconSprite(iconId); img.preserveAspect = true; img.raycastTarget = false; // Спрайт и настройки.
            return img; // Готово.
        }

        // Полоса HUD: фон + заполнение (ширина заполнения задаётся через SetBarFill).
        Image HudBar(string name, Transform parent, float x, float y, float w, float h, Color fillColor)
        {
            RectTransform bg = HudRect(name + "Bg", parent, new Color(0.05f, 0.08f, 0.13f, 0.96f), x, y, w, h); // Фон полосы.
            RectTransform fillRt = RuntimeKit.UiPanel(name + "Fill", bg, fillColor, Vector2.zero, Vector2.one, new Vector2(0f, 0.5f), Vector2.zero, Vector2.zero); // Заполнение.
            Image fill = fillRt.GetComponent<Image>(); fill.raycastTarget = false; // Картинка заполнения.
            SetBarFill(fill, 1f); // Изначально полная.
            return fill; // Возвращаем заполнение.
        }

        // Устанавливает ширину заполнения полосы (0..1) через якоря (Image без спрайта не поддерживает Filled).
        static void SetBarFill(Image fill, float value01)
        {
            if (fill == null) return; // Нет полосы.
            RectTransform rt = fill.rectTransform; // RectTransform заполнения.
            rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(Mathf.Clamp01(value01), 1f); rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero; // Ширина = доля.
        }

        // Отключает перехват кликов у фоновой панели HUD.
        static void TransparentHit(RectTransform panel)
        {
            if (panel == null) return; // Нет панели.
            Image img = panel.GetComponent<Image>(); if (img != null) img.raycastTarget = false; // Клики проходят сквозь HUD.
        }

        // Создаёт полноэкранный оверлей (виньетка/вспышка) первым слоем HUD, не перехватывающий клики.
        static Image MakeFullscreenOverlay(string name, Transform parent, Sprite sprite, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image)); // Объект.
            go.transform.SetParent(parent, false); // В Canvas (перед остальными панелями).
            RectTransform rt = go.GetComponent<RectTransform>(); rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero; // На весь экран.
            Image img = go.GetComponent<Image>(); img.sprite = sprite; img.color = color; img.raycastTarget = false; img.enabled = false; // Не кликабельно, изначально скрыто.
            return img; // Готово.
        }

        // Процедурная текстура виньетки (прозрачный центр, плавное затемнение к краям).
        static Sprite BuildVignetteSprite()
        {
            const int n = 128; // Размер текстуры.
            Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "HudVignette", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }; // Текстура.
            Color[] px = new Color[n * n]; // Пиксели.
            for (int y = 0; y < n; y++) // По Y.
            {
                for (int x = 0; x < n; x++) // По X.
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f; // Координаты -1..1.
                    float r = Mathf.Sqrt(u * u * 0.92f + v * v * 0.92f); // Радиус от центра.
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.64f, 1.05f, r)); // Нарастание только у самых краёв.
                    px[y * n + x] = new Color(1f, 1f, 1f, Mathf.Pow(a, 1.8f)); // Белый с альфой (цвет задаёт Image.color).
                }
            }
            tex.SetPixels(px); tex.Apply(); // Применяем.
            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, n, n), new Vector2(0.5f, 0.5f), 100f); sp.name = "HudVignetteSprite"; return sp; // Спрайт.
        }

        // Создаёт окно рюкзака: 20 кликабельных ячеек 5×4, 5 быстрых слотов, 5 слотов экипировки вертикально напротив превью персонажа.
        void BuildInventory(Transform root)
        {
            _inventoryRoot = RuntimeKit.UiPanel("InventoryRoot", root, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // На весь экран.
            RectTransform panel = RuntimeKit.UiPanel("Panel", _inventoryRoot, PanelSolid, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1580f, 820f)); // Центральная панель.
            _invTitle = RuntimeKit.UiText("Title", panel, "Полевой рюкзак", _font, 28, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(30f, -58f), new Vector2(-360f, -14f)); // v0.34: только заголовок «Полевой рюкзак» без пояснений.
            // --- Основная сетка 5×4 (сжата по ширине, чтобы справа поместились слоты экипировки и превью) ---
            for (int i = 0; i < Inventory.SlotCount; i++) // Двадцать ячеек.
            {
                int col = i % 5, row = i / 5; // Сетка 5 столбцов, 4 строки.
                float x = 30f + col * 212f; // X ячейки.
                float y = 126f + row * 120f; // Y ячейки (от верхнего края).
                RectTransform cell = RuntimeKit.UiPanel($"Slot{i}", panel, SlotBg, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(198f, 106f)); // Ячейка.
                _slotBgs[i] = cell.GetComponent<Image>(); // Запоминаем фон.
                int idx = i; // Локальная копия индекса для замыкания.
                _slotButtons[i] = MakeSlotButton(cell, _slotBgs[i], () => OnMainSlotClicked(idx)); // Делаем ячейку кликабельной.
                UiRightClick rc = cell.gameObject.AddComponent<UiRightClick>(); rc.OnRightClick = () => OnMainSlotRightClicked(idx); // ПКМ — использовать/заправить/надеть.
                _slotTooltips[idx] = cell.gameObject.AddComponent<UiTooltipTrigger>(); // v0.19: всплывающее описание предмета при наведении.
                BindSlotDrag(cell, SlotKind.Main, idx); // v0.41: перетаскивание предметов мышью.
                RuntimeKit.UiText("Num", cell, (i + 1).ToString(), _font, 13, Muted, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -6f)); // Номер.
                _slotIcons[i] = MakeIcon(cell, 54f, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(10f, -14f), new Vector2(54f, 54f)); // Иконка предмета слева вверху.
                _slotNames[i] = RuntimeKit.UiText("Name", cell, "", _font, 15, Ink, TextAnchor.MiddleLeft, Vector2.zero, Vector2.one, new Vector2(70f, 26f), new Vector2(-8f, -14f)); // Название справа от иконки.
                _slotCounts[i] = RuntimeKit.UiText("Count", cell, "", _font, 17, Accent, TextAnchor.LowerRight, Vector2.zero, Vector2.one, new Vector2(8f, 5f), new Vector2(-10f, -66f)); // Количество.
            }
            // Быстрые слоты внизу панели (тоже кликабельные).
            for (int i = 0; i < Inventory.QuickCount; i++) // Пять ячеек.
            {
                RectTransform cell = RuntimeKit.UiPanel($"QuickSlot{i}", panel, SlotBg, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(30f + i * 212f, 70f), new Vector2(198f, 62f)); // Ячейка.
                _quickSlotBgs[i] = cell.GetComponent<Image>(); // Фон быстрого слота для подсветки активного.
                int idx = i; // Локальная копия индекса.
                _quickSlotButtons[i] = MakeSlotButton(cell, _quickSlotBgs[i], () => OnQuickSlotClicked(idx)); // Кнопка быстрого слота.
                _quickSlotTooltips.Add(cell.gameObject.AddComponent<UiTooltipTrigger>()); // v0.19: тултип быстрого слота в рюкзаке.
                BindSlotDrag(cell, SlotKind.Quick, idx); // v0.41: перетаскивание из/в быстрый слот.
                RuntimeKit.UiText("Num", cell, $"БЫСТРЫЙ {i + 1}", _font, 11, Muted, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(54f, 4f), new Vector2(-8f, -6f)); // Подпись.
                Text quickName = RuntimeKit.UiText("Name", cell, "", _font, 15, Ink, TextAnchor.LowerLeft, Vector2.zero, Vector2.one, new Vector2(54f, 6f), new Vector2(-8f, -28f)); // Название.
                _quickSlotNames.Add(quickName); // Запоминаем для обновления.
                _quickSlotIcons.Add(MakeIcon(cell, 44f, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(44f, 44f))); // Иконка слева.
            }
            // --- 5 слотов экипировки вертикально справа от рюкзака, напротив модели персонажа ---
            for (int e = 0; e < EquipmentRules.SlotCount; e++) // Пять слотов: голова, куртка, штаны, обувь, рюкзак с баллоном.
            {
                int slot = e; // Локальная копия.
                float ex = 1084f, ey = 128f + e * 120f; // Колонка 150×118 с шагом 120 (напротив превью 126…726): больше места под центрированную иконку.
                RectTransform cell = RuntimeKit.UiPanel($"EquipSlot{e}", panel, EquipSlotBg, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(ex, -ey), new Vector2(150f, 118f)); // Ячейка слота.
                _equipBgs[e] = cell.GetComponent<Image>(); // Фон.
                _equipButtons[e] = MakeSlotButton(cell, _equipBgs[e], () => OnEquipSlotClicked(slot)); // Клик — надеть/снять/вставить фильтр/заправить.
                UiRightClick rc = cell.gameObject.AddComponent<UiRightClick>(); rc.OnRightClick = () => OnEquipSlotClicked(slot); // ПКМ — то же действие.
                _equipTooltips[e] = cell.gameObject.AddComponent<UiTooltipTrigger>(); // v0.19: тултип слота экипировки.
                BindSlotDrag(cell, SlotKind.Equip, slot); // v0.41: приём предмета перетаскиванием на слот экипировки.
                // v0.34: заголовок категории ровно по центру в верхней части ячейки (Голова / Куртка / Штаны / Обувь / Рюкзак).
                string[] equipTitles = { "Голова", "Куртка", "Штаны", "Обувь", "Рюкзак" }; // Точные названия категорий.
                RuntimeKit.UiText("Label", cell, equipTitles[Mathf.Clamp(e, 0, equipTitles.Length - 1)], _font, 12, Accent, TextAnchor.UpperCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -23f), new Vector2(-4f, -5f)); // Центрированный заголовок.
                _equipIcons[e] = MakeIcon(cell, 60f, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -2f), new Vector2(60f, 60f)); // Увеличенная иконка ровно по центру ячейки (с отступом от заголовка).
                _equipNames[e] = RuntimeKit.UiText("Name", cell, "", _font, 12, Ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(4f, 16f), new Vector2(-4f, -24f)); // v0.34: название предмета внутри ячейки скрыто — только в тултипе.
                _equipNames[e].lineSpacing = 1.0f; _equipNames[e].gameObject.SetActive(false); // Полностью скрываем текст названия.
                _equipExtras[e] = RuntimeKit.UiText("Extra", cell, "", _font, 10, Muted, TextAnchor.LowerCenter, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -102f)); // Нижняя строка (O₂ / фильтр).
                if (e == (int)EquipmentSlot.Backpack) // Полоса кислорода на слоте рюкзака с баллоном (под иконкой, над нижней строкой).
                {
                    RectTransform barBg = RuntimeKit.UiPanel("O2BarBg", cell, new Color(0.05f, 0.08f, 0.13f, 1f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(20f, 17f), new Vector2(110f, 6f)); // Фон шкалы.
                    barBg.GetComponent<Image>().raycastTarget = false; // Не мешает клику.
                    RectTransform fill = RuntimeKit.UiPanel("O2BarFill", barBg, OxygenGood, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Заполнение шкалы.
                    _o2BarFill = fill.GetComponent<Image>(); _o2BarFill.raycastTarget = false; // Запоминаем.
                }
            }
            // --- Строка выбранного предмета и контекстная кнопка действия ---
            _useButton = UiWidgets.MakeButton(panel, "ИСПОЛЬЗОВАТЬ", 30f, 648f, 330f, 34f, OnUseButtonClicked, 16, false); // Кнопка «Использовать / Надеть / Заправить баллон».
            _useButtonLabel = _useButton != null ? _useButton.GetComponentInChildren<Text>() : null; // Подпись кнопки.
            // v0.34: строки-подсказки над кнопкой, ActionHint и нижний Footer («Tab / R / ESC...») удалены из окна рюкзака.
            _inventoryRoot.gameObject.SetActive(false); // Изначально рюкзак закрыт.
            BuildCharacterPreview(panel); // Панель персонажа справа (обновляется по экипировке).
        }
        readonly List<Text> _quickSlotNames = new List<Text>(); // Названия в быстрых слотах внутри окна рюкзака.

        // ПКМ по основной ячейке: использовать/заправить/надеть предмет (делегируем игроку).
        void OnMainSlotRightClicked(int i)
        {
            if (_inventory == null || i < 0 || i >= Inventory.SlotCount) return; // Защита.
            Sfx.PlayUi(SfxId.UiClick, 0.5f); // Щелчок использования предмета.
            ItemStack s = _inventory.Slots[i]; if (s == null) return; // Пусто.
            if (Player == null) { Toast("Игрок ещё не готов"); return; } // Нет игрока.
            if (Player.UseInventoryItem(i, true)) _selectedSlot = -1; // Если предмет ушёл из рюкзака — сбрасываем выбор.
            RefreshInventoryUI(); RefreshHotbar(); // Обновляем окно и HUD.
        }

        // Клик по слоту экипировки: надеть выбранное, вставить фильтр в шлем/рюкзак, заправить баллон кристаллом или снять надетое.
        void OnEquipSlotClicked(int slot)
        {
            if (_inventory == null || Player == null) return; // Не готово.
            if (Player.IsHelmetAnimating && slot == (int)EquipmentSlot.Head) return; // v0.36: клики по слоту шлема во время анимации шлема полностью игнорируются.
            Sfx.PlayUi(SfxId.UiClick, 0.5f); // Щелчок слота экипировки.
            ItemStack sel = _selectedSlot >= 0 && _selectedSlot < Inventory.SlotCount ? _inventory.Slots[_selectedSlot] : null; // Выбранный предмет в рюкзаке.
            if (sel != null && sel.Id == "rad_filter" && (slot == (int)EquipmentSlot.Head || slot == (int)EquipmentSlot.Backpack)) // Вставка фильтра в связке со шлемом/рюкзаком.
            {
                if (Player.TryInsertFilterIntoSlot(slot)) _selectedSlot = -1; // Успех — предмет ушёл из рюкзака.
                RefreshInventoryUI(); RefreshHotbar(); return; // Готово.
            }
            if (sel != null && sel.Id == "crystal" && slot == (int)EquipmentSlot.Backpack) // Заправка баллона перетаскиванием/кликом кристалла на слот рюкзака.
            {
                Player.TryRefuelFromCrystal(); RefreshInventoryUI(); RefreshHotbar(); return; // Готово.
            }
            if (sel != null) // Надеть выбранный предмет.
            {
                if (Player.TryEquipFromInventory(_selectedSlot, slot)) _selectedSlot = -1; // Успех — выбор сбрасываем.
            }
            else if (_inventory.Equipment[slot] != null) // Без выбора — снять надетое (если позволяют условия).
            {
                Player.TryUnequipEquipment(slot); // Снять (проверка герметичной кабины внутри PlayerRig).
            }
            else Toast("Выберите предмет в рюкзаке, чтобы надеть его"); // Пустой слот и ничего не выбрано.
            RefreshInventoryUI(); RefreshHotbar(); // Обновляем окно и HUD.
        }

        // Нажатие контекстной кнопки «Использовать / Надеть / Заправить баллон» для выбранного предмета.
        void OnUseButtonClicked()
        {
            if (_inventory == null || Player == null || _selectedSlot < 0 || _selectedSlot >= Inventory.SlotCount) return; // Нет выбора.
            if (Player.IsHelmetAnimating) return; // v0.36: во время анимации шлема кнопка «Использовать» игнорируется.
            Sfx.PlayUi(SfxId.UiClick, 0.5f); // Щелчок контекстной кнопки.
            ItemStack s = _inventory.Slots[_selectedSlot]; if (s == null) return; // Пусто.
            if (Player.UseInventoryItem(_selectedSlot, false)) _selectedSlot = -1; // Предмет использован/надет/перемещён.
            RefreshInventoryUI(); RefreshHotbar(); // Обновляем окно и HUD.
        }

        // v0.41: подключает Drag & Drop обработчики к ячейке (основной/быстрый/экипировка).
        void BindSlotDrag(RectTransform cell, SlotKind kind, int index)
        {
            UiSlotDrag d = cell.gameObject.AddComponent<UiSlotDrag>(); // Компонент событий перетаскивания.
            d.BeginAction = e => BeginSlotDrag(kind, index, e); // Начало перетаскивания.
            d.DragAction = MoveSlotDrag; // Ведение призрака за курсором.
            d.EndAction = e => EndSlotDrag(); // Отпускание кнопки мыши.
            d.DropAction = e => DropSlot(kind, index, e); // Сброс на целевую ячейку.
        }

        // v0.41: начинаем перетаскивание, если в исходной ячейке есть предмет (из экипировки не тянем — там клик/ПКМ).
        void BeginSlotDrag(SlotKind kind, int index, PointerEventData e)
        {
            if (!InventoryOpen || _inventory == null || e == null || e.button != PointerEventData.InputButton.Left) return; // Только в открытом рюкзаке ЛКМ.
            if (kind == SlotKind.Equip) return; // Экипировку перетаскиванием не снимаем.
            ItemStack item = kind == SlotKind.Main ? (_inventory.Slots[index]) : _inventory.Quick[index]; // Что тянем.
            if (item == null) return; // Пустая ячейка — нечего тащить.
            _dragActive = true; _dragKind = kind; _dragIndex = index; // Запоминаем источник.
            if (ItemTooltipSystem.Instance != null) ItemTooltipSystem.Instance.HideImmediate(); // Прячем тултип на время перетаскивания.
            EnsureDragGhost(); // Создаём/показываем иконку-призрак.
            if (_dragGhostIcon != null) { _dragGhostIcon.sprite = RuntimeKit.IconSprite(item.Id); _dragGhostIcon.enabled = _dragGhostIcon.sprite != null; } // Иконка предмета.
            _dragGhost.gameObject.SetActive(true); _dragGhost.SetAsLastSibling(); // Поверх окна рюкзака.
            MoveSlotDrag(e); // Ставим призрак под курсор.
        }

        // v0.41: создаёт полупрозрачную иконку-призрак, следующую за курсором (не перехватывает рейкасты).
        void EnsureDragGhost()
        {
            if (_dragGhost != null) return; // Уже создан.
            Transform canvasRt = _inventoryRoot != null ? _inventoryRoot.parent : transform; // Корень Canvas.
            GameObject go = new GameObject("SlotDragGhost", typeof(RectTransform), typeof(Image), typeof(CanvasGroup)); // Объект.
            go.transform.SetParent(canvasRt, false); // В Canvas (последним — поверх рюкзака).
            _dragGhost = go.GetComponent<RectTransform>(); _dragGhost.anchorMin = _dragGhost.anchorMax = new Vector2(0.5f, 0.5f); _dragGhost.pivot = new Vector2(0.5f, 0.5f); _dragGhost.sizeDelta = new Vector2(64f, 64f); // По центру в точке курсора.
            _dragGhostIcon = go.GetComponent<Image>(); _dragGhostIcon.preserveAspect = true; _dragGhostIcon.raycastTarget = false; // Иконка.
            CanvasGroup cg = go.GetComponent<CanvasGroup>(); cg.blocksRaycasts = false; cg.interactable = false; cg.alpha = 0.85f; // Не мешает Drop.
            go.SetActive(false); // Скрыт до перетаскивания.
        }

        // v0.41: двигает иконку-призрак за курсором мыши.
        void MoveSlotDrag(PointerEventData e)
        {
            if (!_dragActive || _dragGhost == null || e == null) return; // Нет активного перетаскивания.
            RectTransform canvasRt = _inventoryRoot != null ? _inventoryRoot.parent as RectTransform : null; // RectTransform Canvas.
            if (canvasRt != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt, e.position, e.pressEventCamera, out Vector2 lp)) _dragGhost.anchoredPosition = lp; // Позиция в координатах Canvas.
        }

        // v0.41: завершение перетаскивания (сброс/отмена) — прячем призрак и очищаем состояние.
        void EndSlotDrag()
        {
            _dragActive = false; // Больше не тащим.
            if (_dragGhost != null) _dragGhost.gameObject.SetActive(false); // Прячем призрак.
        }

        // v0.41: обработка сброса предмета на целевую ячейку (обмен/перенос/экипировка).
        void DropSlot(SlotKind dstKind, int dstIndex, PointerEventData e)
        {
            if (!_dragActive || _inventory == null) return; // Нет активного перетаскивания.
            SlotKind srcKind = _dragKind; int srcIndex = _dragIndex; // Источник.
            EndSlotDrag(); // Завершаем до изменения данных.
            if (srcKind == dstKind && srcIndex == dstIndex) return; // Сбросили на ту же ячейку.
            if (srcKind == SlotKind.Main && dstKind == SlotKind.Main) // Обмен двух слотов рюкзака.
            {
                if (_inventory.SwapMainSlots(srcIndex, dstIndex)) { _selectedSlot = -1; Sfx.PlayUi(SfxId.UiClick, 0.5f); RefreshInventoryUI(); }
            }
            else if (srcKind == SlotKind.Main && dstKind == SlotKind.Quick) // Перенос/обмен рюкзак → быстрый слот (та же логика, что клик по слоту с выбранным предметом).
            {
                _selectedSlot = srcIndex; OnQuickSlotClicked(dstIndex); // Использует EquipToQuick/обмен и обновляет UI/HUD.
            }
            else if (srcKind == SlotKind.Quick && dstKind == SlotKind.Main) // Обмен быстрый слот ↔ рюкзак.
            {
                if (_inventory.SwapQuickWithMain(srcIndex, dstIndex)) { Sfx.PlayUi(SfxId.UiClick, 0.5f); Toast("Предметы перемещены"); RefreshInventoryUI(); RefreshHotbar(); if (Player != null && Player.HandItems != null) Player.HandItems.RefreshNow(); }
            }
            else if (srcKind == SlotKind.Quick && dstKind == SlotKind.Quick) // Обмен быстрых слотов.
            {
                if (_inventory.SwapQuickSlots(srcIndex, dstIndex)) { Sfx.PlayUi(SfxId.UiClick, 0.5f); Toast("Быстрые слоты обменяны"); RefreshInventoryUI(); RefreshHotbar(); if (Player != null && Player.HandItems != null) Player.HandItems.RefreshNow(); }
            }
            else if (srcKind == SlotKind.Main && dstKind == SlotKind.Equip) // Надеть/вставить фильтр/заправить — как клик по слоту экипировки с выбранным предметом.
            {
                _selectedSlot = srcIndex; OnEquipSlotClicked(dstIndex);
            }
            else if (srcKind == SlotKind.Quick && dstKind == SlotKind.Equip) // Из быстрого слота на экипировку: сначала переносим в выбранный, затем применяем.
            {
                ItemStack q = _inventory.Quick[srcIndex]; if (q != null && q.Id == "crystal" && dstIndex == (int)EquipmentSlot.Backpack) { _inventory.SelectedQuick = srcIndex; if (Player != null) Player.TryRefuelFromCrystal(); RefreshInventoryUI(); RefreshHotbar(); }
                else Toast("Перетащите предмет из рюкзака на слот экипировки"); // Для остальных — подсказка.
            }
        }

        // Делает ячейку кнопкой: подсветка при наведении/нажатии и вызов onClick по клику мышью.
        static Button MakeSlotButton(RectTransform cell, Image bg, UnityEngine.Events.UnityAction onClick)
        {
            Button b = cell.gameObject.AddComponent<Button>(); // Компонент Button на существующей ячейке.
            b.targetGraphic = bg; // Подсвечиваем фон ячейки.
            ColorBlock cb = b.colors; // Цветовые состояния.
            cb.normalColor = Color.white; // Обычное.
            cb.highlightedColor = new Color(1.18f, 1.24f, 1.32f, 1f); // При наведении — светлее.
            cb.pressedColor = new Color(0.80f, 0.86f, 0.94f, 1f); // При нажатии — темнее.
            cb.selectedColor = Color.white; // Без отдельного selected-цвета.
            cb.fadeDuration = 0.06f; // Быстрый переход.
            b.colors = cb; // Применяем.
            b.onClick.AddListener(onClick); // Подписка на клик.
            return b; // Готово.
        }

        // Создаёт панель предпросмотра персонажа: RawImage с RenderTexture, отдельная камера и модель на слое Preview.
        void BuildCharacterPreview(RectTransform panel)
        {
            RectTransform frame = RuntimeKit.UiPanel("CharacterFrame", panel, new Color(0.06f, 0.10f, 0.16f, 0.96f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -126f), new Vector2(312f, 600f)); // Рамка справа, напротив слотов экипировки (x 1244…1556, y 126…726).
            RuntimeKit.UiText("Label", frame, "Персонаж", _font, 17, Accent, TextAnchor.MiddleCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -42f), new Vector2(-8f, -8f)); // v0.34: только заголовок «Персонаж».
            // Область картинки (RawImage) — сюда выводится RenderTexture камеры предпросмотра.
            GameObject rawGo = new GameObject("PreviewImage", typeof(RectTransform), typeof(RawImage)); // Объект RawImage.
            rawGo.transform.SetParent(frame, false); // В рамку.
            RectTransform rt = rawGo.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = new Vector2(8f, 10f); rt.offsetMax = new Vector2(-8f, -44f); // Растягиваем внутри рамки (подпись снизу удалена).
            RawImage raw = rawGo.GetComponent<RawImage>(); // Компонент RawImage.
            raw.raycastTarget = false; // Не перехватывает клики (клики идут по слотам слева).
            raw.color = Color.white; // Без тонировки.
            _previewRT = new RenderTexture(420, 700, 16, RenderTextureFormat.ARGB32); // Текстура предпросмотра.
            _previewRT.name = "CharacterPreviewRT"; _previewRT.antiAliasing = 2; _previewRT.wrapMode = TextureWrapMode.Clamp; _previewRT.Create(); // Параметры и создание.
            raw.texture = _previewRT; // Показываем текстуру в UI.
            // Сцена предпросмотра далеко под миром; её видит только камера предпросмотра (слой Preview = 30).
            GameObject stage = new GameObject("CharacterPreviewStage"); // Отдельная сцена-контейнер.
            stage.transform.position = new Vector3(0f, -4000f, 0f); // Вдали от игрового мира.
            _previewModelRoot = RuntimeKit.Child("ModelRoot", stage.transform, Vector3.zero); // Контейнер для вращения модели.
            _previewBody = PlayerBody.Create(_previewModelRoot, "PreviewBody", true, Layers.Preview); // Полная модель персонажа на слое Preview (экипировка обновляется в RefreshInventoryUI).
            _previewBody.ApplyProfile(CharacterProfile.Current, false); // v0.26: внешность/одежда из профиля игрока.
            // Подиум под ногами: тёмный цилиндр и бирюзовый ободок.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PreviewPedestal", stage.transform, new Vector3(0f, -0.10f, 0f), new Vector3(0.90f, 0.10f, 0.90f), RuntimeKit.Lit("PreviewPedestal", new Color(0.10f, 0.14f, 0.20f), 0.4f, 0.35f), Layers.Preview, false); // Подиум (верх на y=0).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PreviewPedestalRing", stage.transform, new Vector3(0f, -0.012f, 0f), new Vector3(0.96f, 0.012f, 0.96f), RuntimeKit.Lit("PreviewRing", new Color(0.08f, 0.58f, 0.74f), 0.35f, 0.42f, new Color(0.04f, 0.28f, 0.38f)), Layers.Preview, false); // Бирюзовый ободок.
            // Камера предпросмотра: смотрит на персонажа спереди, рендерит только слой Preview в _previewRT.
            GameObject camGo = new GameObject("PreviewCamera"); // Камера.
            camGo.transform.SetParent(stage.transform, false); // Дочерняя сцене.
            camGo.transform.localPosition = new Vector3(0f, 1.32f, 4.3f); // Дистанция, чтобы фигура целиком влезла в кадр.
            camGo.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, 1.00f, 0f) - camGo.transform.localPosition, Vector3.up); // Смотрит на центр фигуры.
            _previewCamera = camGo.AddComponent<Camera>(); // Компонент камеры.
            _previewCamera.clearFlags = CameraClearFlags.SolidColor; // Свой фон.
            _previewCamera.backgroundColor = new Color(0.05f, 0.08f, 0.13f, 1f); // Тёмно-синий фон панели.
            _previewCamera.cullingMask = 1 << Layers.Preview; // Только слой предпросмотра.
            _previewCamera.fieldOfView = 32f; // Умеренный обзор.
            _previewCamera.nearClipPlane = 0.1f; _previewCamera.farClipPlane = 20f; // Плоскости.
            _previewCamera.depth = -10; // Не влияет на основной рендер.
            _previewCamera.targetTexture = _previewRT; // Рисуем в текстуру панели.
            _previewCamera.enabled = false; // Включается только при открытом рюкзаке.
            // Мягкая подсветка модели (точечный свет только для слоя Preview).
            GameObject lightGo = new GameObject("PreviewLight"); // Объект света.
            lightGo.layer = Layers.Preview; // Слой предпросмотра.
            lightGo.transform.SetParent(stage.transform, false); // Дочерний сцене.
            lightGo.transform.localPosition = new Vector3(1.6f, 2.4f, 2.8f); // Спереди-справа-сверху.
            Light pl = lightGo.AddComponent<Light>(); // Компонент Light.
            pl.type = LightType.Point; pl.range = 10f; pl.intensity = 2.4f; pl.color = new Color(0.90f, 0.96f, 1f); // Параметры света.
            pl.cullingMask = 1 << Layers.Preview; pl.shadows = LightShadows.None; // Только модель, без теней.
        }

        // Клик по основной ячейке: выбрать предмет (повторный клик — снять выбор); пустая ячейка сбрасывает выбор.
        void OnMainSlotClicked(int i)
        {
            if (_inventory == null || i < 0 || i >= Inventory.SlotCount) return; // Защита.
            Sfx.PlayUi(SfxId.UiClick, 0.5f); // Тихий щелчок слота (локально, группа SFX).
            if (_inventory.Slots[i] == null) { _selectedSlot = -1; RefreshInventoryUI(); return; } // Пустая — сбрасываем выбор.
            _selectedSlot = _selectedSlot == i ? -1 : i; // Переключаем выбор.
            RefreshInventoryUI(); // Обновляем подсветку и строку информации.
        }

        // Клик по быстрому слоту: с выбранным предметом — экипировать/обменять; без выбора — сделать активным; повторно по активному — снять в рюкзак.
        void OnQuickSlotClicked(int i)
        {
            if (_inventory == null || i < 0 || i >= Inventory.QuickCount) return; // Защита.
            if (Player != null && Player.IsHelmetAnimating) return; // v0.36: во время анимации шлема быстрые слоты не переключаются (предмет вернётся в запомненный слот).
            Sfx.PlayUi(SfxId.UiClick, 0.5f); // Щелчок быстрого слота.
            if (_selectedSlot >= 0 && _inventory.Slots[_selectedSlot] != null) // В рюкзаке выбран предмет — переносим его в этот быстрый слот.
            {
                ItemStack main = _inventory.Slots[_selectedSlot]; // Что переносим.
                ItemStack old = _inventory.Quick[i]; // Что было в быстром слоте.
                _inventory.EquipToQuick(_selectedSlot, i); // Меняем местами (или переносим в пустой).
                _inventory.SelectedQuick = i; // Слот становится активным.
                _selectedSlot = -1; // Сбрасываем выбор в рюкзаке.
                Toast(old != null ? $"Обмен: {main.DisplayName} → быстрый слот {i + 1}" : $"Экипировано в быстрый слот {i + 1}: {main.DisplayName}"); // Сообщение.
            }
            else if (_inventory.Quick[i] == null) // Пустой быстрый слот без выбора.
            {
                _inventory.SelectedQuick = i; // Делаем активным (пустым).
                Toast($"Быстрый слот {i + 1} пуст"); // Сообщение.
            }
            else if (_inventory.SelectedQuick == i) // Повторный клик по активному слоту — снять предмет в рюкзак.
            {
                ItemStack q = _inventory.Quick[i]; // Что снимаем.
                if (_inventory.UnequipQuick(i)) Toast($"Снято в рюкзак: {q.DisplayName}"); // Успех.
                else Toast("В рюкзаке нет места для этого предмета"); // Не поместилось.
            }
            else // Клик по неактивному слоту — просто делаем его активным.
            {
                _inventory.SelectedQuick = i; // Активный слот.
                Toast($"Активный быстрый слот {i + 1}: {_inventory.Quick[i].DisplayName}"); // Сообщение.
            }
            if (Player != null && Player.HandItems != null) Player.HandItems.RefreshNow(); // v0.35: клик в слоте — та же анимация доставания/убирания из-за спины.
            RefreshInventoryUI(); // Обновляем окно рюкзака.
            RefreshHotbar(); // Обновляем HUD.
        }


        // Создаёт окно записки из почтовой капсулы.
        void BuildNote(Transform root)
        {
            _noteRoot = RuntimeKit.UiPanel("NoteRoot", root, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение.
            RectTransform panel = RuntimeKit.UiPanel("Panel", _noteRoot, new Color(0.93f, 0.89f, 0.80f, 0.98f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(940f, 680f)); // «Бумажная» панель.
            _noteTitle = RuntimeKit.UiText("Title", panel, "", _font, 28, new Color(0.12f, 0.16f, 0.22f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(48f, -92f), new Vector2(-48f, -36f)); // Заголовок записки.
            _noteAuthor = RuntimeKit.UiText("Author", panel, "", _font, 17, new Color(0.33f, 0.38f, 0.44f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(48f, -128f), new Vector2(-48f, -92f)); // Автор.
            _noteBody = RuntimeKit.UiText("Body", panel, "", _font, 22, new Color(0.14f, 0.17f, 0.22f), TextAnchor.UpperLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(48f, 90f), new Vector2(-48f, -150f)); // Текст.
            _noteBody.lineSpacing = 1.25f; // Чуть больше межстрочного интервала для читаемости.
            RuntimeKit.UiText("Footer", panel, "E / Esc — сложить записку", _font, 15, new Color(0.38f, 0.42f, 0.48f), TextAnchor.LowerRight, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(48f, 28f), new Vector2(-48f, 62f)); // Подсказка.
            _noteRoot.gameObject.SetActive(false); // Изначально скрыто.
        }

        // Создаёт окно орбитальной карты/запуска.
        void BuildMap(Transform root)
        {
            _mapRoot = RuntimeKit.UiPanel("MapRoot", root, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение.
            RectTransform panel = RuntimeKit.UiPanel("Panel", _mapRoot, PanelSolid, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1040f, 660f)); // Панель.
            _mapTitle = RuntimeKit.UiText("Title", panel, "ОРБИТАЛЬНАЯ КАРТА", _font, 30, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -76f), new Vector2(-40f, -28f)); // Заголовок.
            _mapBody = RuntimeKit.UiText("Body", panel, "", _font, 20, Ink, TextAnchor.UpperLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(40f, 230f), new Vector2(-40f, -100f)); // Описание цели.
            _mapBody.lineSpacing = 1.2f; // Интервал.
            _mapChecklist = RuntimeKit.UiText("Checklist", panel, "", _font, 20, Ink, TextAnchor.UpperLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(40f, 96f), new Vector2(-40f, 226f)); // Чек-лист запуска.
            _mapChecklist.lineSpacing = 1.25f; // Интервал.
            _mapHint = RuntimeKit.UiText("Hint", panel, "", _font, 17, Muted, TextAnchor.LowerRight, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(40f, 28f), new Vector2(-40f, 68f)); // Подсказка внизу.
            _mapRoot.gameObject.SetActive(false); // Изначально скрыто.
        }

        // Создаёт крупный титр и чёрный экран затемнения.
        void BuildOverlays(Transform root)
        {
            GameObject titleGo = new GameObject("FlightTitle", typeof(RectTransform), typeof(CanvasGroup)); // Объект титра.
            titleGo.transform.SetParent(root, false); // В Canvas.
            RectTransform rt = titleGo.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = new Vector2(0f, 0.5f); rt.anchorMax = new Vector2(1f, 0.5f); rt.offsetMin = new Vector2(0f, -90f); rt.offsetMax = new Vector2(0f, 90f); // По центру экрана.
            _titleGroup = titleGo.GetComponent<CanvasGroup>(); // Группа прозрачности.
            _titleGroup.alpha = 0f; _titleGroup.blocksRaycasts = false; // Сначала невидим.
            _flightTitle = RuntimeKit.UiText("Title", titleGo.transform, "", _font, 46, Ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(0f, 30f), new Vector2(0f, 0f), true); // Крупный титр.
            _flightSub = RuntimeKit.UiText("Sub", titleGo.transform, "", _font, 22, Accent, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(0f, -28f), new Vector2(0f, 28f), true); // Подзаголовок.
            _fade = RuntimeKit.UiPanel("Fade", root, Color.black, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero).GetComponent<Image>(); // Полноэкранный чёрный прямоугольник.
            _fade.raycastTarget = false; // v0.41: затемнение/затемняющий оверлей НЕ должен перехватывать клики по инвентарю/записке/карте.
            _fade.color = new Color(0f, 0f, 0f, 0f); // Прозрачный по умолчанию.
        }

        // Привязывает инвентарь к UI (вызывается один раз после создания инвентаря).
        public void Bind(Inventory inventory)
        {
            _inventory = inventory; // Запоминаем ссылку.
            RefreshHotbar(); // Сразу обновляем быстрые слоты.
        }

        // Создаёт Image-иконку в ячейке (без фона); спрайт задаётся позже в Refresh*.
        static Image MakeIcon(Transform parent, float size, Vector2 anchor, Vector2 pivot, Vector2 anchoredPos, Vector2? explicitSize = null)
        {
            GameObject go = new GameObject("Icon", typeof(RectTransform), typeof(Image)); // Объект иконки.
            go.transform.SetParent(parent, false); // В ячейку.
            RectTransform rt = go.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = pivot; // Якорь и точка отсчёта.
            rt.anchoredPosition = anchoredPos; // Позиция.
            Vector2 sz = explicitSize ?? new Vector2(size, size); // Размер (квадрат по умолчанию).
            rt.sizeDelta = sz; // Применяем.
            Image img = go.GetComponent<Image>(); // Компонент Image.
            img.preserveAspect = true; // Не искажать иконку.
            img.raycastTarget = false; // Не перехватывать клики.
            img.enabled = false; // Пока предмета нет — иконка скрыта.
            return img; // Возвращаем.
        }

        // Включает/выключает иконку и назначает спрайт по id предмета.
        static void SetIcon(Image img, ItemStack s)
        {
            if (img == null) return; // Нет иконки.
            if (s == null) { img.enabled = false; return; } // Пустая ячейка.
            Sprite sp = RuntimeKit.IconSprite(s.Id); // Спрайт по id.
            img.sprite = sp; // Назначаем.
            img.enabled = sp != null; // Показываем, если спрайт есть.
        }

        // Обновляет HUD быстрых слотов (названия, иконки и подсветку выбранного).
        public void RefreshHotbar()
        {
            if (_inventory == null) return; // Если инвентарь ещё не привязан.
            for (int i = 0; i < Inventory.QuickCount; i++) // По всем быстрым слотам.
            {
                ItemStack s = _inventory.Quick[i]; // Предмет в слоте.
                if (_quickNames[i] != null) _quickNames[i].text = s != null ? ShortName(s.DisplayName) : "—"; // Название (или прочерк).
                if (_quickBgs[i] != null) _quickBgs[i].color = i == _inventory.SelectedQuick ? SlotSel : SlotBg; // Подсветка выбранного.
                SetIcon(_quickIcons[i], s); // Иконка предмета.
            }
        }

        // Короткое имя для слота 78×78: обрезает длинные названия.
        static string ShortName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "—"; // Пустое имя.
            return s.Length > 8 ? s.Substring(0, 7) + "." : s; // Не длиннее 8 символов.
        }

        // Устанавливает верхнюю строку цели экспедиции. Баннер плавно появляется на 5 секунд при каждом изменении текста и скрывается.
        public void SetObjective(string title, string subtitle)
        {
            title = title ?? ""; subtitle = subtitle ?? ""; // Нормализация.
            if (title == _objectiveLastTitle && subtitle == _objectiveLastSub) return; // Тот же текст (UpdateObjective зовётся каждый кадр) — таймер не перезапускаем.
            _objectiveLastTitle = title; _objectiveLastSub = subtitle; // Запоминаем новый текст.
            if (_objectiveTitle != null) _objectiveTitle.text = title; // Заголовок.
            if (_objectiveSub != null) _objectiveSub.text = subtitle; // Подзаголовок.
            if (_objectiveSubLayout != null) _objectiveSubLayout.preferredHeight = MeasureTextHeight(_objectiveSub, 496f); // Авто-высота фона по объёму текста.
            if (_objectiveRoot != null) // Показываем баннер на 5 секунд с плавным появлением.
            {
                _objectiveUntil = Time.unscaledTime + ObjectiveVisibleSeconds; // Таймер скрытия 5 с.
                _objectiveShownAt = Time.unscaledTime; // Старт плавного появления.
                if (_objectiveGroup != null) _objectiveGroup.alpha = 0f; // Появится плавно.
                if (!_objectiveRoot.gameObject.activeSelf) _objectiveRoot.gameObject.SetActive(true); // Включаем.
                if (_leftStack != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_leftStack); // Пересчёт стека (нижние уведомления сдвигаются).
            }
        }

        // Высота обёрнутого текста в пикселях UI для заданной ширины (для ContentSizeFitter + VerticalLayoutGroup).
        public static float MeasureTextHeight(Text t, float width)
        {
            if (t == null) return 18f; // Нет текста.
            TextGenerationSettings gs = t.GetGenerationSettings(new Vector2(Mathf.Max(40f, width), 0f)); // Настройки генерации.
            gs.horizontalOverflow = HorizontalWrapMode.Wrap; gs.verticalOverflow = VerticalWrapMode.Overflow; gs.scaleFactor = 1f; // Перенос строк.
            float h = t.cachedTextGeneratorForLayout.GetPreferredHeight(t.text ?? "", gs) / Mathf.Max(0.01f, t.pixelsPerUnit); // Высота в UI-единицах.
            return Mathf.Max(t.fontSize + 4f, h + 2f); // Минимальная высота строки + запас.
        }

        // Показывает контекстную подсказку внизу; пустая строка скрывает панель.
        public void ShowPrompt(string text)
        {
            if (_prompt == null) return; // UI ещё не построен.
            _prompt.text = text ?? ""; // Текст подсказки.
            if (_promptPanel != null) _promptPanel.gameObject.SetActive(!string.IsNullOrEmpty(text)); // Панель видна только при наличии текста.
        }

        // Показывает всплывающее сообщение на 3 секунды (или меньше, если уже показано более важное).
        public void Toast(string text, float seconds = 3f)
        {
            if (_toast == null) return; // UI не готов.
            _toast.text = text; // Текст.
            _toastUntil = Time.unscaledTime + seconds; // Время, до которого держим сообщение.
            if (_toastPanel != null) _toastPanel.gameObject.SetActive(true); // Показываем панель.
        }

        // Скрывает всплывающее сообщение.
        void HideToast()
        {
            if (_toastPanel != null) _toastPanel.gameObject.SetActive(false); // Выключаем панель.
            _toastUntil = 0f; // Сбрасываем таймер.
        }

        // Обновляет шкалу здоровья HP (полоса, число, процент). Пульсация при HP<25% и виньетка — в Update.
        public void SetHealth(float hp)
        {
            float v = Mathf.Clamp(hp, 0f, 100f); // Здоровье 0..100.
            _hudHp01 = v / 100f; // Доля для пульсации/виньетки.
            if (_hudHpValue != null) _hudHpValue.text = $"{Mathf.CeilToInt(v)} / 100"; // Числовое значение.
            if (_hudHpPercent != null) _hudHpPercent.text = $"{Mathf.RoundToInt(v)}%"; // Процент.
            if (_hudHpFill != null) // Полоса.
            {
                SetBarFill(_hudHpFill, Mathf.Max(0.0001f, _hudHp01)); // Ширина = доля здоровья.
                Color c = _hudHp01 > 0.5f ? new Color(0.30f, 0.86f, 0.98f, 1f) : (_hudHp01 > HealthSystem.LowHpThreshold ? new Color(1f, 0.72f, 0.30f, 1f) : new Color(1f, 0.25f, 0.22f, 1f)); // Бирюзовый → янтарный → красный.
                _hudHpFill.color = c; // Цвет (при HP<25% пульсирует в Update).
                if (_hudHp01 > HealthSystem.LowHpThreshold) { if (_hudHpValue != null) _hudHpValue.color = Ink; if (_hudHpPercent != null) _hudHpPercent.color = Ink; } // Обычный цвет текста.
            }
        }

        // Обновляет строку состояния (HP/шлем/куртка). Статус показывается, только если HP < 100, шлем или куртка сняты.
        public void SetStatus(float hp, bool helmetOn, bool inVan, bool doorClosed, bool jacketOn = true)
        {
            if (_status == null) return; // UI не готов.
            bool show = hp < 99.5f || !helmetOn || !jacketOn; // Показывать ли статус.
            if (!show) { _status.text = "✓ СКАФАНДР ГЕРМЕТИЧЕН · " + (!inVan ? "ВНЕ ФУРГОНА" : (doorClosed ? "САЛОН ГЕРМЕТИЧЕН" : "ДВЕРЬ ОТКРЫТА")); _status.color = Muted; return; } // Всё в порядке — нейтральная строка зоны.
            string zone = !inVan ? "ВНЕ ФУРГОНА" : (doorClosed ? "САЛОН ГЕРМЕТИЧЕН" : "ДВЕРЬ ОТКРЫТА"); // Где мы и герметичен ли салон.
            string warn = (!helmetOn ? "⚠ БЕЗ ШЛЕМА · " : "") + (!jacketOn ? "⚠ БЕЗ КУРТКИ · " : ""); // Предупреждения о снятом снаряжении.
            _status.text = warn + $"HP {Mathf.CeilToInt(hp)} / 100 · {zone}"; // Формируем строку.
            _status.color = (!helmetOn || !jacketOn || hp < 50f) ? new Color(1f, 0.55f, 0.42f) : Ink; // Красноватый оттенок при опасности.
        }

        // Обновляет индикатор кислорода на панели жизнеобеспечения (иконка, подпись, полоса).
        public void SetOxygen(float percent, bool hasBackpack, bool draining, bool filterActive, float filterCharge)
        {
            if (_oxygenText == null) return; // HUD не построен.
            if (_oxygenPanel != null && !_oxygenPanel.gameObject.activeSelf) _oxygenPanel.gameObject.SetActive(true); // Панель всегда видна.
            float p01 = Mathf.Clamp01(percent); int p = Mathf.RoundToInt(p01 * 100f); // Процент 0..100.
            Color c = !hasBackpack ? OxygenBad : (p > 30 ? OxygenGood : (p > 15 ? OxygenMid : OxygenBad)); // Цвет по остатку.
            _oxygenText.text = !hasBackpack ? "КИСЛОРОД · БАЛЛОН НЕ НАДЕТ (слот 5)" : $"КИСЛОРОД · БАЛЛОН {p}%" + (draining ? " · РАСХОД" : ""); // Текст строки O₂.
            _oxygenText.color = c; // Цвет текста.
            _hudO2Low = hasBackpack && p <= 15; // Низкий остаток — мигание в Update.
            if (_hudO2Icon != null) _hudO2Icon.color = hasBackpack ? Color.white : new Color(1f, 1f, 1f, 0.3f); // Иконка баллона.
            if (_oxygenFill != null) // Полоса кислорода.
            {
                _oxygenFill.enabled = hasBackpack; // Без баллона полосы нет.
                if (hasBackpack) { SetBarFill(_oxygenFill, Mathf.Max(0.001f, p01)); _oxygenFill.color = c; } // Ширина и цвет.
            }
        }

        // Обновляет шкалу RAD, подпись и компактный индикатор активного фильтра (иконка + ресурс + прогресс-бар).
        public void SetRadiation(float level01, bool hazard, bool filterActive, float filterCharge, int filterHost, float criticalThreshold)
        {
            float l = Mathf.Clamp01(level01); int p = Mathf.RoundToInt(l * 100f); // RAD 0..100%.
            if (_hudRadFill != null) // Полоса RAD.
            {
                SetBarFill(_hudRadFill, Mathf.Max(0.0001f, l)); // Ширина = уровень.
                _hudRadFill.color = hazard ? new Color(1f, 0.26f, 0.22f, 1f) : (l > criticalThreshold * 0.55f ? OxygenMid : OxygenGood); // Красный при опасности, янтарный при росте, бирюзовый в норме.
            }
            if (_hudRadText != null) // Подпись RAD.
            {
                _hudRadText.text = $"RAD {p}% · " + (hazard ? "ОПАСНО" : (l > 0.02f ? "внимание" : "норма")); // Текст.
                _hudRadText.color = hazard ? new Color(1f, 0.45f, 0.40f, 1f) : Ink; // Цвет.
            }
            _hudFilterOn = filterActive; _hudFilter01 = Mathf.Clamp01(filterCharge / 100f); // Состояние фильтра для анимации.
            if (_hudFilterRoot != null) // Строка фильтра отображается только когда фильтр активирован.
            {
                if (_hudFilterRoot.gameObject.activeSelf != filterActive) _hudFilterRoot.gameObject.SetActive(filterActive); // Показ/скрытие.
                if (filterActive) // Заполняем данные.
                {
                    string host = filterHost == 2 ? "В ШЛЕМЕ" : (filterHost == 3 ? "В РЮКЗАКЕ" : "ПРЯМОЙ"); // Где установлен.
                    Color fc = filterCharge > 30f ? OxygenGood : (filterCharge > 10f ? OxygenMid : OxygenBad); // Цвет по остатку ресурса.
                    if (_hudFilterText != null) { _hudFilterText.text = $"ФИЛЬТР · {Mathf.RoundToInt(filterCharge)}% · {host}"; _hudFilterText.color = fc; } // Текст ресурса.
                    if (_hudFilterFill != null) { SetBarFill(_hudFilterFill, Mathf.Max(0.001f, filterCharge / 100f)); _hudFilterFill.color = fc; } // Прогресс-бар ресурса.
                }
            }
        }

        // Обновляет датчик погоды/бури: 0 — ясно (нейтральный цвет), 1 — предупреждение (мигает), 2 — буря (мигает).
        public void SetWeather(bool stormActive, bool warning, float secondsUntilStorm, float stormTimeLeft, float stormIntensity)
        {
            if (_weatherText == null || _weatherPanel == null) return; // HUD не построен.
            if (!_weatherPanel.gameObject.activeSelf) _weatherPanel.gameObject.SetActive(true); // Датчик всегда виден.
            if (stormActive) // Активная буря.
            {
                _weatherMode = 2; // Тревожный режим.
                _weatherText.text = $"⚠ ПЛАНЕТАРНАЯ БУРЯ · осталось {Mathf.CeilToInt(Mathf.Max(0f, stormTimeLeft))} с"; // Текст.
                _weatherText.color = new Color(1f, 0.38f, 0.32f, 1f); _weatherDot.color = new Color(1f, 0.38f, 0.32f, 1f); // Красный.
                _weatherBg.color = new Color(0.16f, 0.05f, 0.04f, 0.92f); // Тёмно-красный фон.
            }
            else if (warning) // Фаза предупреждения (за 45 с до бури).
            {
                _weatherMode = 1; // Мигающий тревожный режим.
                _weatherText.text = $"⚠ ШТОРМ ЧЕРЕЗ {Mathf.CeilToInt(Mathf.Max(0f, secondsUntilStorm))} с · ЗАКРОЙТЕ ШТОРКИ"; // Текст предупреждения.
                _weatherText.color = new Color(1f, 0.72f, 0.26f, 1f); _weatherDot.color = new Color(1f, 0.72f, 0.26f, 1f); // Янтарный.
                _weatherBg.color = new Color(0.14f, 0.09f, 0.03f, 0.92f); // Тёмно-янтарный фон.
            }
            else // Спокойная погода.
            {
                _weatherMode = 0; // Нейтральный режим.
                _weatherText.text = $"ЯСНО · до бури {Mathf.CeilToInt(Mathf.Max(0f, secondsUntilStorm))} с"; // Нейтральный текст.
                _weatherText.color = OxygenGood; _weatherDot.color = OxygenGood; // Спокойный бирюзовый.
                _weatherBg.color = PanelBg; // Обычный фон.
                _hudWarnAlpha = 1f; // Без мигания.
                _weatherText.color = new Color(_weatherText.color.r, _weatherText.color.g, _weatherText.color.b, 1f); _weatherDot.color = new Color(_weatherDot.color.r, _weatherDot.color.g, _weatherDot.color.b, 1f); // Полная непрозрачность.
            }
        }

        // Передаёт эффекты от HealthSystem: импульс урона (вспышка), сила удушья (виньетка/пульс O₂), пустой ли кислород.
        public void SetHudEffects(float damageFlash01, float suffocation01, bool noO2)
        {
            _hudDamageFlash = Mathf.Clamp01(damageFlash01); // Вспышка урона.
            _hudSuffocation = Mathf.Clamp01(suffocation01); // Удушье/вакуум.
            _hudNoO2 = noO2; // Кислорода нет — мигает индикатор O₂.
        }

        // Показывает состояние планетарной бури и радиации в салоне (0% при всех закрытых шторках; активный фильтр нейтрализует радиацию).
        public void SetStormStatus(bool active, float intensity, int openWindows, int totalWindows, float radInside, bool insideVan, bool filterActive = false, float filterCharge = 0f)
        {
            if (_stormPanel == null || _stormText == null) return; // UI ещё не построен.
            bool show = active || intensity > 0.01f; // Показывать, пока буря идёт или затухает.
            if (!show) { if (_stormPanel.gameObject.activeSelf) _stormPanel.gameObject.SetActive(false); return; } // Скрываем в спокойное время.
            if (!_stormPanel.gameObject.activeSelf) _stormPanel.gameObject.SetActive(true); // Показываем панель.
            int percent = Mathf.RoundToInt(Mathf.Clamp01(radInside) * 100f); // Радиация в салоне в процентах.
            bool filterWorks = filterActive && filterCharge > 0f; // Фильтр защищает, пока есть заряд.
            if (insideVan) // Игрок внутри бронекабины.
            {
                if (openWindows <= 0) // Все шторки закрыты.
                {
                    _stormText.text = $"ПЛАНЕТАРНАЯ БУРЯ · все бронешторки закрыты ({totalWindows}/{totalWindows}) · радиация в салоне: 0% · безопасно" + (filterWorks ? $" · фильтр: {Mathf.RoundToInt(filterCharge)}%" : ""); // Защита полная.
                    _stormText.color = new Color(0.55f, 0.95f, 0.75f); // Зелёный.
                }
                else if (filterWorks) // Открытые шторки, но фильтр от радиации активен и расходует заряд.
                {
                    _stormText.text = $"ПЛАНЕТАРНАЯ БУРЯ · открыто шторок: {openWindows}/{totalWindows} · радиация {percent}% нейтрализуется фильтром · заряд фильтра: {Mathf.RoundToInt(filterCharge)}%"; // Фильтр защищает.
                    _stormText.color = new Color(0.50f, 0.92f, 1f); // Бирюзовый.
                }
                else // Часть шторок открыта — радиация проникает пропорционально.
                {
                    _stormText.text = $"ПЛАНЕТАРНАЯ БУРЯ · открыто шторок: {openWindows}/{totalWindows} · радиация в салоне: {percent}% · закройте шторки (E)"; // Предупреждение.
                    _stormText.color = new Color(1f, 0.62f, 0.38f); // Оранжево-красный.
                }
            }
            else // Снаружи.
            {
                _stormText.text = $"ПЛАНЕТАРНАЯ БУРЯ · наденьте шлем, укройтесь в фургоне и закройте все бронешторки ({openWindows}/{totalWindows} открыто)" + (filterWorks ? $" · фильтр: {Mathf.RoundToInt(filterCharge)}%" : ""); // Совет.
                _stormText.color = new Color(1f, 0.72f, 0.40f); // Янтарный.
            }
        }

        // Открывает/закрывает рюкзак; при открытии показывает курсор мыши и включает предпросмотр персонажа.
        public void SetInventoryOpen(bool open)
        {
            if (open && (NoteOpen || MapOpen || CraftOpen)) return; // Не открываем рюкзак поверх записки/карты/верстака.
            bool changed = InventoryOpen != open; // Реально ли меняется состояние (не играем звук при повторном вызове).
            if (open && !InventoryOpen) _selectedSlot = -1; // При новом открытии сбрасываем выбор предмета.
            InventoryOpen = open; // Состояние.
            if (!open) EndSlotDrag(); // v0.41: при закрытии рюкзака отменяем перетаскивание.
            if (changed) Sfx.PlayUi(open ? SfxId.UiOpen : SfxId.UiClose, open ? 0.55f : 0.48f); // Мягкий звук открытия/закрытия рюкзака (локально).
            if (_inventoryRoot != null) _inventoryRoot.gameObject.SetActive(open); // Показ/скрытие.
            if (!open && ItemTooltipSystem.Instance != null) ItemTooltipSystem.Instance.HideImmediate(); // При закрытии рюкзака прячем тултип.
            if (_previewCamera != null) _previewCamera.enabled = open; // Камера предпросмотра персонажа работает только в рюкзаке.
            if (open) // Открыли рюкзак.
            {
                ApplyCursorState(true); // v0.41: строго None + visible для кликов по ячейкам.
                RefreshInventoryUI(); // Перерисовываем ячейки.
            }
            else // Закрыли рюкзак.
            {
                _selectedSlot = -1; // Сбрасываем выбор.
                if (!IsAnyUIOpen) ApplyCursorState(false); // v0.41: захватываем курсор только если не открыт другой UI (верстак/пауза/карта/записка).
            }
        }

        // Заполняет окно рюкзака текущим содержимым инвентаря, слотами экипировки, превью и контекстной кнопкой действия.
        public void RefreshInventoryUI()
        {
            if (_inventory == null) return; // Нет данных.
            if (_invTitle != null) _invTitle.text = "Полевой рюкзак"; // v0.34: строго «Полевой рюкзак».
            for (int i = 0; i < Inventory.SlotCount; i++) // Основные ячейки.
            {
                ItemStack s = _inventory.Slots[i]; // Предмет.
                if (_slotNames[i] != null) _slotNames[i].text = s != null ? s.DisplayName : ""; // Название.
                if (_slotCounts[i] != null) _slotCounts[i].text = s != null ? (s.MaxStack > 1 ? $"{s.Count}/{s.MaxStack}" : "1 шт.") : ""; // Количество/тип.
                if (_slotBgs[i] != null) // Фон ячейки.
                {
                    if (i == _selectedSlot) _slotBgs[i].color = new Color(0.24f, 0.44f, 0.60f, 1f); // Выбранная ячейка — яркая синяя подсветка.
                    else if (s != null) _slotBgs[i].color = s.IsResource ? SlotBg : new Color(0.16f, 0.19f, 0.27f, 0.95f); // Ресурсы и предметы чуть разными оттенками.
                    else _slotBgs[i].color = new Color(0.08f, 0.11f, 0.16f, 0.8f); // Пустая ячейка.
                }
                SetIcon(_slotIcons[i], s); // Иконка предмета.
                if (_slotTooltips[i] != null) _slotTooltips[i].SetItem(s != null ? s.Id : null, s != null ? s.DisplayName : null); // v0.19: данные для тултипа ячейки.
            }
            for (int i = 0; i < _quickSlotNames.Count && i < Inventory.QuickCount; i++) // Быстрые слоты в окне.
            {
                ItemStack s = _inventory.Quick[i]; // Предмет.
                _quickSlotNames[i].text = s != null ? s.DisplayName : "—"; // Название.
                if (i < _quickSlotIcons.Count) SetIcon(_quickSlotIcons[i], s); // Иконка.
                if (i < _quickSlotTooltips.Count && _quickSlotTooltips[i] != null) _quickSlotTooltips[i].SetItem(s != null ? s.Id : null, s != null ? s.DisplayName : null); // v0.19: тултип быстрого слота.
                if (i < _quickSlotBgs.Length && _quickSlotBgs[i] != null) _quickSlotBgs[i].color = i == _inventory.SelectedQuick ? new Color(0.24f, 0.44f, 0.60f, 1f) : SlotBg; // Активный быстрый слот подсвечен.
            }
            // --- 5 слотов экипировки: иконка, название, шкала кислорода и фильтр ---
            float ox = Player != null ? Player.OxygenPercent : 1f; // Заряд баллона 0..1.
            string packId = _inventory.EquippedId((int)EquipmentSlot.Backpack); // Что надето в слот рюкзака.
            bool hasPack = EquipmentRules.IsBackpack(packId); // Есть ли баллон.
            bool filterHead = Player != null && Player.FilterHost == 2 && Player.FilterCharge > 0f; // Фильтр в шлеме.
            bool filterPack = Player != null && Player.FilterHost == 3 && Player.FilterCharge > 0f; // Фильтр в рюкзаке.
            for (int e = 0; e < EquipmentRules.SlotCount; e++) // По слотам.
            {
                ItemStack eq = _inventory.Equipment[e]; // Надетый предмет.
                if (_equipNames[e] != null) { _equipNames[e].text = ""; if (_equipNames[e].gameObject.activeSelf) _equipNames[e].gameObject.SetActive(false); } // v0.34: название надетого предмета внутри ячейки скрыто — только в тултипе ItemTooltipSystem.
                SetIcon(_equipIcons[e], eq); // Иконка (или скрыта) по центру ячейки.
                if (_equipTooltips[e] != null) _equipTooltips[e].SetItem(eq != null ? eq.Id : null, eq != null ? eq.DisplayName : null); // v0.19: тултип слота экипировки.
                if (_equipBgs[e] != null) _equipBgs[e].color = eq != null ? EquipSlotOn : EquipSlotBg; // Фон слота.
                if (_equipExtras[e] != null) // Нижняя строка слота.
                {
                    if (e == (int)EquipmentSlot.Backpack) // Рюкзак с баллоном: процент кислорода и, если вставлен, заряд фильтра.
                    {
                        if (hasPack) _equipExtras[e].text = $"O₂ {Mathf.RoundToInt(ox * 100f)}%" + (filterPack ? $" · Ф {Mathf.RoundToInt(Player.FilterCharge)}%" : ""); // Процент заряда прямо на слоте.
                        else _equipExtras[e].text = "нет баллона"; // Пусто.
                        _equipExtras[e].color = !hasPack ? OxygenBad : (ox > 0.3f ? OxygenGood : (ox > 0.15f ? OxygenMid : OxygenBad)); // Цвет по остатку.
                    }
                    else if (e == (int)EquipmentSlot.Head) // Шлем: показываем вставленный фильтр.
                    {
                        _equipExtras[e].text = filterHead ? $"ФИЛЬТР {Mathf.RoundToInt(Player.FilterCharge)}%" : ""; // Заряд фильтра в шлеме.
                        _equipExtras[e].color = OxygenGood; // Бирюзовый.
                    }
                }
            }
            if (_o2BarFill != null) // Шкала кислорода на слоте рюкзака.
            {
                bool show = hasPack; _o2BarFill.enabled = show; // Только если надет рюкзак с баллоном.
                if (show)
                {
                    RectTransform frt = _o2BarFill.rectTransform; // RectTransform шкалы.
                    frt.anchorMin = Vector2.zero; frt.anchorMax = new Vector2(Mathf.Max(0.001f, Mathf.Clamp01(ox)), 1f); frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero; // Ширина = заряд.
                    _o2BarFill.color = ox > 0.3f ? OxygenGood : (ox > 0.15f ? OxygenMid : OxygenBad); // Цвет.
                }
            }
            // --- Превью персонажа: показываем ровно надетую экипировку ---
            if (_previewBody != null) // Модель в рюкзаке.
            {
                _previewBody.SetEquipment(_inventory.HasEquipped((int)EquipmentSlot.Head, "helmet"), _inventory.HasEquipped((int)EquipmentSlot.Jacket, "jacket"),
                    _inventory.HasEquipped((int)EquipmentSlot.Pants, "pants"), _inventory.HasEquipped((int)EquipmentSlot.Shoes, "shoes"), hasPack); // Шлем, куртка, штаны, обувь, рюкзак.
                _previewBody.ApplyProfile(CharacterProfile.Current, false); // v0.26: актуальный профиль (одежда/причёска/лицо) в превью рюкзака.
            }
            // --- Выбранный предмет, контекстная кнопка и строка подсказки ---
            ItemStack sel = _selectedSlot >= 0 && _selectedSlot < Inventory.SlotCount ? _inventory.Slots[_selectedSlot] : null; // Выбранный стак.
            string label = "ИСПОЛЬЗОВАТЬ"; bool canUse = false; string info; // Параметры кнопки и текст.
            if (sel == null) info = "Выбрано: — (кликните по предмету в рюкзаке; слоты экипировки справа — надеть/снять; ПКМ — быстрое действие)"; // Ничего не выбрано.
            else if (sel.Id == "crystal") // Кристалл — заправка баллона.
            {
                label = "ЗАПРАВИТЬ БАЛЛОН"; canUse = hasPack && ox < 0.999f; // Доступно при надетом баллоне и неполном заряде.
                if (!hasPack) info = $"Выбрано: {sel.DisplayName} ×{sel.Count} — наденьте рюкзак с баллоном (слот 5), чтобы заправлять кислород"; // Нет баллона.
                else if (ox >= 0.999f) info = $"Выбрано: {sel.DisplayName} ×{sel.Count} — баллон уже полон ({Mathf.RoundToInt(ox * 100f)}%)"; // Полный.
                else info = $"Выбрано: {sel.DisplayName} ×{sel.Count} — ПКМ / «Заправить баллон»: +45% кислорода (или кликните кристаллом по слоту рюкзака)"; // Подсказка.
            }
            else if (sel.Id == "rad_filter") // Фильтр от радиации.
            {
                label = "ИСПОЛЬЗОВАТЬ ФИЛЬТР"; bool active = Player != null && Player.FilterActive; canUse = !active; // Прямое использование, если фильтр ещё не активен.
                info = active ? $"Выбрано: {sel.DisplayName} — фильтр уже активен (заряд {Mathf.RoundToInt(Player.FilterCharge)}%)" : $"Выбрано: {sel.DisplayName} — ПКМ / «Использовать фильтр»: активировать напрямую; или кликните по слоту Шлема/Рюкзака, чтобы вставить"; // Подсказка.
            }
            else if (EquipmentRules.SlotForItem(sel.Id) >= 0) // Съёмное снаряжение.
            {
                int sl = EquipmentRules.SlotForItem(sel.Id); label = "НАДЕТЬ"; canUse = true; // Можно надеть.
                info = $"Выбрано: {sel.DisplayName} — ПКМ, «Надеть» или клик по слоту «{EquipmentRules.SlotName(sl)}» справа"; // Подсказка.
            }
            else info = $"Выбрано: {sel.DisplayName} ×{sel.Count} — кликните по быстрому слоту внизу, чтобы экипировать"; // Обычный предмет.
            if (_useButton != null) // Контекстная кнопка.
            {
                _useButton.interactable = canUse; // Доступность.
                UiWidgets.SetButtonLabel(_useButton, label); // Подпись («Использовать», «Надеть», «Заправить баллон»...).
                if (_useButtonLabel != null) _useButtonLabel.color = canUse ? new Color(0.96f, 0.94f, 0.87f) : new Color(0.62f, 0.65f, 0.70f); // Цвет текста.
            }
        }

        // Открывает окно записки.
        public void ShowNote(string title, string author, string body)
        {
            if (NoteOpen || MapOpen || CraftOpen) return; // Не перекрываем другие модалки.
            NoteOpen = true; // Флаг.
            if (_noteTitle != null) _noteTitle.text = title; // Заголовок.
            if (_noteAuthor != null) _noteAuthor.text = author; // Автор.
            if (_noteBody != null) _noteBody.text = body; // Текст.
            if (_noteRoot != null) _noteRoot.gameObject.SetActive(true); // Показываем.
        }

        // Закрывает окно записки.
        public void CloseNote()
        {
            NoteOpen = false; // Флаг.
            if (_noteRoot != null) _noteRoot.gameObject.SetActive(false); // Скрываем.
        }

        // Открывает орбитальную карту с переданным текстом и чек-листом.
        public void ShowMap(string title, string body, string checklist, string hint)
        {
            if (NoteOpen || InventoryOpen || CraftOpen) return; // Не открываем поверх других модалок.
            MapOpen = true; // Флаг.
            if (_mapTitle != null) _mapTitle.text = title; // Заголовок.
            if (_mapBody != null) _mapBody.text = body; // Описание планеты.
            if (_mapChecklist != null) _mapChecklist.text = checklist; // Чек-лист.
            if (_mapHint != null) _mapHint.text = hint; // Подсказка.
            if (_mapRoot != null) _mapRoot.gameObject.SetActive(true); // Показываем.
        }

        // Закрывает орбитальную карту.
        public void CloseMap()
        {
            MapOpen = false; // Флаг.
            if (_mapRoot != null) _mapRoot.gameObject.SetActive(false); // Скрываем.
        }

        // Принудительно закрывает все модальные окна (используется при перелёте/начале игры).
        public void CloseAllModals()
        {
            SetInventoryOpen(false); // Рюкзак.
            CloseNote(); // Записка.
            CloseMap(); // Карта.
            if (Crafting != null) Crafting.Hide(); // Верстак (перелёт/новая экспедиция).
        }

        // Показывает крупный титр на несколько секунд.
        public void ShowTitle(string title, string subtitle, float seconds = 4f)
        {
            if (_flightTitle != null) _flightTitle.text = title; // Заголовок.
            if (_flightSub != null) _flightSub.text = subtitle; // Подзаголовок.
            _titleUntil = Time.unscaledTime + seconds; // До какого времени виден титр.
            if (_titleGroup != null) _titleGroup.alpha = 1f; // Сразу непрозрачный.
        }

        // Устанавливает прозрачность затемнения (0 — прозрачно, 1 — чёрный экран).
        public void SetFade(float alpha)
        {
            if (_fade != null) { float a = Mathf.Clamp01(alpha); _fade.color = new Color(0f, 0f, 0f, a); _fade.enabled = a > 0.001f; _fade.raycastTarget = false; } // v0.41: меняем альфу, не перехватываем клики.
        }

        // Плавно меняет затемнение за duration секунд.
        public IEnumerator FadeTo(float target, float duration)
        {
            float start = _fade != null ? _fade.color.a : 0f; // Начальная альфа.
            float t = 0f; // Прошедшее время.
            while (t < duration) // Пока не прошло duration.
            {
                t += Time.unscaledDeltaTime; // Накапливаем время (не зависит от таймскейла).
                SetFade(Mathf.Lerp(start, target, Mathf.Clamp01(t / duration))); // Интерполируем альфу.
                yield return null; // Ждём следующий кадр.
            }
            SetFade(target); // Гарантированно ставим конечное значение.
        }

        // Каждый кадр обновляет таймеры всплывающих сообщений и титра.
        void Update()
        {
            if (InventoryOpen && _previewModelRoot != null) _previewModelRoot.localRotation = Quaternion.Euler(0f, Mathf.Sin(Time.unscaledTime * 0.7f) * 28f, 0f); // В открытом рюкзаке персонаж медленно покачивается, показывая модель с разных сторон.
            if (_toastPanel != null && _toastPanel.gameObject.activeSelf && Time.unscaledTime > _toastUntil) HideToast(); // Скрываем сообщение по таймеру.
            if (_titleGroup != null) // Если титр есть.
            {
                float remain = _titleUntil - Time.unscaledTime; // Сколько осталось.
                _titleGroup.alpha = Mathf.Clamp01(remain / 0.8f); // Плавно исчезает за последние 0,8 с.
            }
            UpdateObjectiveBanner(); // v0.34: плавное появление/скрытие баннера задания через 5 секунд.
            UpdateAssistantAndAutoSave(); // v0.19: плавное появление/затухание подсказок ассистента и индикатора «Автосохранение...».
            UpdateVisorVisibility(); // v0.34: весь игровой HUD виден только при надетом шлеме скафандра (подсказка прицела — отдельно).
            UpdateHudAnimations(); // Пульсация HP<25%, виньетка, вспышка урона, мигание O₂ и датчика бури.
        }

        // v0.34: таймер баннера задания — 5 секунд, плавное появление 0.25 с / исчезновение 0.5 с, затем SetActive(false).
        void UpdateObjectiveBanner()
        {
            if (_objectiveRoot == null || !_objectiveRoot.gameObject.activeSelf) return; // Баннер не показан.
            float now = Time.unscaledTime; float remain = _objectiveUntil - now; // Остаток времени.
            if (remain <= 0f) // 5 секунд истекли — скрываем баннер (нижние уведомления поднимаются вверх через VerticalLayoutGroup).
            {
                if (_objectiveGroup != null) _objectiveGroup.alpha = 0f; // Прозрачность.
                _objectiveRoot.gameObject.SetActive(false); // Скрываем.
                if (_leftStack != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_leftStack); // Пересчёт стека.
                return;
            }
            if (_objectiveGroup != null) // Плавная альфа.
            {
                float fadeIn = Mathf.Clamp01((now - _objectiveShownAt) / 0.25f); // Появление.
                float fadeOut = Mathf.Clamp01(remain / 0.5f); // Исчезновение в конце.
                _objectiveGroup.alpha = Mathf.Min(fadeIn, fadeOut); // Итог.
            }
        }

        // v0.34: визор-режим — весь HUD (датчики, баннеры, слоты, тосты, прицел) виден только при надетом шлеме в слоте «Голова».
        void UpdateVisorVisibility()
        {
            if (_hudRoot == null) return; // HUD не построен.
            bool helmetOn = Player == null || Player.HelmetEquipped; // Шлем надет (до привязки игрока не прячем).
            if (_hudRoot.gameObject.activeSelf != helmetOn) // Состояние изменилось.
            {
                _hudRoot.gameObject.SetActive(helmetOn); // Скрываем/показываем весь игровой HUD; меню, рюкзак, верстак и _promptPanel — вне него.
                if (helmetOn && _leftStack != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_leftStack); // При возврате шлема пересчитываем стек.
            }
        }

        // Показывает ненавязчивый индикатор «Автосохранение...» в углу экрана на 2–3 секунды (без паузы и фризов).
        public void ShowAutoSaveIndicator(string text = "Автосохранение...", float seconds = 2.6f)
        {
            if (_autoSaveRoot == null) return; // UI не построен.
            if (_autoSaveText != null) _autoSaveText.text = string.IsNullOrEmpty(text) ? "Автосохранение..." : text; // Текст.
            _autoSaveUntil = Time.unscaledTime + Mathf.Max(0.1f, seconds); // Время показа.
            _autoSaveGroup.alpha = 1f; // Видим сразу.
            _autoSaveRoot.gameObject.SetActive(true); // Показываем.
        }

        // Прячет индикатор автосохранения.
        public void HideAutoSaveIndicator()
        {
            if (_autoSaveRoot != null) _autoSaveRoot.gameObject.SetActive(false); // Скрываем.
        }

        // Показывает контекстную микро-подсказку «Бортового ассистента» на 5–6 секунд.
        public void ShowAssistantHint(string id, string text, float seconds = 5.5f)
        {
            if (_assistantRoot == null) return; // UI не построен.
            _assistantId = id ?? ""; // id подсказки.
            if (_assistantText != null) _assistantText.text = text ?? ""; // Текст.
            if (_assistantLayout != null) _assistantLayout.preferredHeight = MeasureTextHeight(_assistantText, 492f); // Авто-высота подсказки.
            _assistantUntil = Time.unscaledTime + Mathf.Max(0.1f, seconds); // Длительность.
            _assistantShownAt = Time.unscaledTime; // Для плавного появления.
            _assistantGroup.alpha = 0f; // Появится плавно за 0.18 с.
            _assistantRoot.gameObject.SetActive(true); // Показываем.
            if (_leftStack != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_leftStack); // Пересчёт стека.
        }

        // Прячет подсказку ассистента.
        public void HideAssistantHint()
        {
            if (_assistantRoot != null) _assistantRoot.gameObject.SetActive(false); // Скрываем.
        }

        // Анимирует индикатор автосохранения и панель подсказок (unscaled-время).
        void UpdateAssistantAndAutoSave()
        {
            float now = Time.unscaledTime; // Реальное время.
            if (_autoSaveRoot != null && _autoSaveRoot.gameObject.activeSelf) // Индикатор автосохранения.
            {
                float remain = _autoSaveUntil - now; // Остаток.
                if (remain <= 0f) HideAutoSaveIndicator(); // Время вышло.
                else if (_autoSaveGroup != null) _autoSaveGroup.alpha = Mathf.Clamp01(remain / 0.45f); // Плавное затухание в конце.
            }
            if (_assistantRoot != null && _assistantRoot.gameObject.activeSelf) // Подсказка ассистента.
            {
                float remain = _assistantUntil - now; // Остаток.
                if (remain <= 0f) HideAssistantHint(); // Время вышло (5–6 с).
                else if (_assistantGroup != null)
                {
                    float fadeIn = Mathf.Clamp01((now - _assistantShownAt) / 0.18f); // Плавное появление 0.18 с.
                    float fadeOut = Mathf.Clamp01(remain / 0.45f); // Плавное исчезновение 0.45 с.
                    _assistantGroup.alpha = Mathf.Min(fadeIn, fadeOut); // Итоговая прозрачность.
                }
            }
        }

        // Анимация HUD (unscaled-время): пульс красной шкалы HP и виньетки при HP<25%, виньетка/вспышка урона при удушье,
        // мигание индикатора кислорода при низком остатке и мигание датчика погоды в фазе предупреждения/бури.
        void UpdateHudAnimations()
        {
            float now = Time.unscaledTime; // Реальное время (работает и при открытых модалках).
            float hpPulse = 0.5f + 0.5f * Mathf.Sin(now * 7.5f); // Пульс 0..1.
            bool lowHp = _hudHp01 < HealthSystem.LowHpThreshold; // Здоровье ниже 25%.
            if (_hudHpFill != null && lowHp) _hudHpFill.color = Color.Lerp(new Color(0.70f, 0.08f, 0.07f, 1f), new Color(1f, 0.38f, 0.30f, 1f), hpPulse); // Красная пульсирующая шкала.
            if (_hudHpValue != null) _hudHpValue.color = lowHp ? Color.Lerp(new Color(1f, 0.55f, 0.50f, 1f), new Color(1f, 0.96f, 0.90f, 1f), hpPulse) : Ink; // Число HP пульсирует.
            if (_hudHpPercent != null) _hudHpPercent.color = lowHp ? Color.Lerp(new Color(1f, 0.30f, 0.24f, 1f), new Color(1f, 0.78f, 0.68f, 1f), hpPulse) : Ink; // Процент пульсирует.
            // Виньетка: красная при HP<25%, сиренево-фиолетовая при удушье/вакууме (лёгкая, по краям экрана).
            float vigA = 0f; Color vigC = new Color(0.90f, 0.08f, 0.06f, 1f); // Цвет и прозрачность.
            if (lowHp) vigA = 0.12f + 0.12f * hpPulse; // Лёгкая пульсирующая красная виньетка (0.12…0.24).
            if (_hudSuffocation > 0.01f) // Удушье/вакуум.
            {
                float sp = 0.5f + 0.5f * Mathf.Sin(now * 6.2f); float a = (0.08f + 0.12f * sp) * _hudSuffocation; // Лёгкий пульс удушья (0.08…0.20).
                if (a > vigA || !lowHp) { vigA = a; vigC = new Color(0.55f, 0.16f, 0.82f, 1f); } // Фиолетово-сиреневый оттенок.
            }
            if (_vignette != null) { bool on = vigA > 0.01f; if (_vignette.enabled != on) _vignette.enabled = on; _vignette.color = new Color(vigC.r, vigC.g, vigC.b, Mathf.Clamp01(vigA)); } // Применяем виньетку.
            if (_damageFlash != null) { float fa = Mathf.Clamp01(_hudDamageFlash) * 0.20f; bool on = fa > 0.005f; if (_damageFlash.enabled != on) _damageFlash.enabled = on; _damageFlash.color = new Color(0.95f, 0.10f, 0.06f, fa); } // Вспышка урона.
            // Мигание индикатора кислорода при низком остатке (<15%) или нуле.
            if (_oxygenText != null) // Текст кислорода.
            {
                Color c = _oxygenText.color; // Текущий цвет.
                float a = (_hudNoO2 || _hudO2Low) && !lowHp ? 0.45f + 0.55f * Mathf.Abs(Mathf.Sin(now * 6f)) : 1f; // Прозрачность.
                _oxygenText.color = new Color(c.r, c.g, c.b, a); // Применяем.
            }
            // Датчик погоды: в спокойную погоду горит ровно, в предупреждении/бурю — мигает тревожным сигналом.
            if (_weatherPanel != null && _weatherPanel.gameObject.activeSelf) // Датчик виден.
            {
                if (_weatherMode == 0) _hudWarnAlpha = 1f; // Спокойно — без мигания.
                else // Тревожный режим.
                {
                    float blink = 0.5f + 0.5f * Mathf.Sin(now * 8f); // Мигание 0..1.
                    _hudWarnAlpha = 0.42f + 0.58f * blink; // Прозрачность света/текста.
                    if (_weatherText != null) { Color c = _weatherText.color; _weatherText.color = new Color(c.r, c.g, c.b, _hudWarnAlpha); } // Мигает текст.
                    if (_weatherDot != null) { Color d = _weatherDot.color; _weatherDot.color = new Color(d.r, d.g, d.b, _hudWarnAlpha); } // Мигает светодиод.
                    if (_weatherBg != null) { Color b = _weatherBg.color; float k = 0.75f + 0.25f * blink; _weatherBg.color = new Color(b.r * k, b.g * k, b.b * k, b.a); } // Пульсирует фон.
                }
            }
        }
    }
}
