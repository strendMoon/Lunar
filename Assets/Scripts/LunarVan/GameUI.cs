using System.Collections; // IEnumerator для плавного затемнения.
using System.Collections.Generic; // List для слотов.
using UnityEngine; // Unity API.
using UnityEngine.EventSystems; // PointerEventData.
using UnityEngine.UI; // uGUI: Canvas, Text, Image.
using UnityEngine.InputSystem; // v0.86: позиция курсора для контекстного меню ПКМ.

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
        static readonly Dictionary<int, Sprite> HudRoundSprites = new Dictionary<int, Sprite>(); // v1.39: кэш скруглённых 9-slice спрайтов HUD.
        static readonly Dictionary<string, Sprite> HudGlyphSprites = new Dictionary<string, Sprite>(); // v1.39: кэш векторных иконок HUD (сердце/баллон/радиация/фильтр).

        // --- Ссылки на HUD ---
        Text _objectiveTitle, _objectiveSub, _prompt, _status, _toast; // Текстовые поля HUD (подсказка управления в правом верхнем углу удалена).
        RectTransform _oxygenPanel; // Панель кислорода на HUD (слева снизу).
        Image _oxygenFill; // Полоса заряда баллона на HUD.
        Text _oxygenText; // Текст заряда баллона и фильтра на HUD.
        public PlayerRig Player; // Ссылка на игрока (надевание/снятие экипировки, кислород, фильтр) — назначает WorldBootstrap.
        RectTransform _promptPanel, _toastPanel; // Подложки подсказки и всплывающего сообщения.
        RectTransform _crosshairRoot; bool _drivingCleanHud; // v1.51: прицел и режим «чистого лобового стекла» за рулём (без подсказок/точки).
        public bool DrivingCleanHudActive => _drivingCleanHud; // Активен ли режим скрытия прицела/подсказок за рулём.
        public bool CrosshairVisible => _crosshairRoot != null && _crosshairRoot.gameObject.activeSelf; // Видна ли центральная точка прицела (для тестов).
        public bool PromptPanelVisible => _promptPanel != null && _promptPanel.gameObject.activeSelf; // Видна ли чёрная плашка подсказки (для тестов).
        public string PromptTextForTests => _prompt != null ? _prompt.text : ""; // Текст подсказки (для тестов).
        RectTransform _stormPanel; // Панель предупреждения о планетарной буре и радиации.
        public const float StormBannerMaxWidth = 840f; // v0.85: максимальная внутренняя ширина текста баннера бури (итого ≤ 876 px с отступами, а не 1220).
        public const float StormBannerMinWidth = 320f; // v0.85: минимальная внутренняя ширина текста (короткие статусы — компактная плашка).
        public const float StormBannerSidePadding = 18f; // v0.85: боковые отступы баннера бури (Left/Right).
        Text _stormText; // Текст состояния бури/радиации в салоне.
        Text _hudBatteryText; // v1.74: индикатор заряда батареи броневика в HUD.
        Image _hudBatteryFill; // v1.74: полоса заряда батареи броневика в HUD.
        int _shownVanBatteryPct = -1; // v1.74: кэш последнего показанного процента батареи броневика.
        Text _flightTitle, _flightSub; // Крупный титр при перелёте.
        Image _fade; // Чёрный полноэкранный прямоугольник для затемнения.
        // --- v0.19: индикатор автосохранения, панель контекстных подсказок и триггеры тултипов ---
        RectTransform _autoSaveRoot; CanvasGroup _autoSaveGroup; Text _autoSaveText; float _autoSaveUntil; // Индикатор «Автосохранение...».
        RectTransform _assistantRoot; CanvasGroup _assistantGroup; Text _assistantText; float _assistantUntil; float _assistantShownAt; string _assistantId = ""; // «Бортовой ассистент».
        // --- v0.34: единый контейнер визор-HUD, динамический баннер заданий и стек уведомлений ---
        public const float ObjectiveVisibleSeconds = 5f; // Баннер чекпоинта/задания виден 5 секунд после старта/обновления текста.
        RectTransform _hudRoot; // Корень всего игрового HUD (v1.20: виден всегда, шлем постоянный; подсказки прицела — вне него).
        CanvasGroup _hudCanvasGroup; // v1.23: прозрачность всего HUD для плавного включения визора/HUD после вступительной микрокатсцены.
        public float HudAlpha => _hudCanvasGroup != null ? _hudCanvasGroup.alpha : 1f; // Текущая прозрачность HUD (0 — скрыт визуально, 1 — полностью виден).
        RectTransform _leftStack; // Вертикальный контейнер (VerticalLayoutGroup) баннера заданий и подсказок ассистента.
        RectTransform _objectiveRoot; CanvasGroup _objectiveGroup; Text _objectiveTitleLegacy; // Корень/группа/старое поле (не используется).
        // --- v1.24: постоянный трекер цели экспедиции (научная квота образцов и маяк-резонатор на вершине) ---
        RectTransform _quotaRoot; Text _quotaHeader, _quotaCrystal, _quotaSample, _quotaGoal; // Панель и строки трекера.
        // --- v1.45: шкала удержания Q (выброс активного предмета из руки) под центральным прицелом ---
        RectTransform _dropProgressRoot; Image _dropProgressFill; float _dropProgress01; // Корень/заливка/текущее значение шкалы.
        public RectTransform DropProgressRoot => _dropProgressRoot; // Корень шкалы (для тестов).
        public Image DropProgressFill => _dropProgressFill; // Заливка шкалы (для тестов).
        public bool DropProgressVisible => _dropProgressRoot != null && _dropProgressRoot.gameObject.activeSelf; // Видна ли шкала.
        public float DropProgress01 => _dropProgress01; // Текущий прогресс 0..1.
        // --- v1.65: шкала реанимации напарника (удержание E, 3.0 с) под центральным прицелом ---
        RectTransform _reviveProgressRoot; Image _reviveProgressFill; float _reviveProgress01; // Корень/заливка/текущее значение шкалы реанимации.
        public RectTransform ReviveProgressRoot => _reviveProgressRoot; // Корень шкалы реанимации (для тестов).
        public Image ReviveProgressFill => _reviveProgressFill; // Заливка шкалы реанимации (для тестов).
        public bool ReviveProgressVisible => _reviveProgressRoot != null && _reviveProgressRoot.gameObject.activeSelf; // Видна ли шкала реанимации.
        public float ReviveProgress01 => _reviveProgress01; // Текущий прогресс реанимации 0..1.
        // --- v1.46: подсказка подъёма из ragdoll внизу экрана («[Пробел] Встать» после 2.0 с) ---
        RectTransform _ragdollPromptRoot; Text _ragdollPromptText; // Корень и текст подсказки.
        public RectTransform RagdollPromptRoot => _ragdollPromptRoot; // Корень (для тестов).
        public bool RagdollPromptVisible => _ragdollPromptRoot != null && _ragdollPromptRoot.gameObject.activeSelf; // Видна ли подсказка.
        public string RagdollPromptText => _ragdollPromptText != null ? _ragdollPromptText.text : ""; // Текст подсказки.
        // --- v1.39/v1.45: оверлей сводки задач по удержанию TAB (цель экспедиции, квота и датчик атмосферы/бури) ---
        RectTransform _tabInfoRoot; CanvasGroup _tabInfoGroup; float _hudInfoAlpha; bool _objectiveLayoutDirty; // Плавное появление/скрытие блоков по удержанию Tab.
        public bool InfoPanelsVisible => _tabInfoRoot != null && _tabInfoRoot.gameObject.activeInHierarchy && _hudInfoAlpha > 0.01f; // Видны ли информационные блоки сводки (Tab).
        public float InfoPanelsAlpha => _hudInfoAlpha; // Текущая прозрачность блоков сводки Tab (0..1).
        public bool WeatherPanelVisible => _weatherPanel != null && _weatherPanel.gameObject.activeInHierarchy; // Виден ли датчик атмосферы/бури.
        public RectTransform WeatherPanelRoot => _weatherPanel; public RectTransform QuotaTrackerRoot => _quotaRoot; public RectTransform TabInfoRoot => _tabInfoRoot; // Для тестов вёрстки.
        int _quotaShownCrystals = -1, _quotaShownCrystalQuota = -1, _quotaShownSamples = -1, _quotaShownSampleQuota = -1; bool _quotaShownMet, _quotaShownDelivered, _quotaShownBeacon; // Кэш для обновления без лишних аллокаций.
        public bool QuotaTrackerVisible => _quotaRoot != null && _quotaRoot.gameObject.activeInHierarchy; // v1.39: трекер квоты виден только в окне инвентаря (TAB).
        public string QuotaTrackerCrystalText => _quotaCrystal != null ? _quotaCrystal.text : ""; // Строка кристаллов (для тестов).
        public string QuotaTrackerSampleText => _quotaSample != null ? _quotaSample.text : ""; // Строка проб грунта/ресурсов.
        public string QuotaTrackerGoalText => _quotaGoal != null ? _quotaGoal.text : ""; // Строка цели «маяк-резонатор на вершине».

        string _objectiveLastTitle = "", _objectiveLastSub = ""; // Последние тексты задания (повтор каждым кадром не перезапускает таймер).
        float _objectiveUntil, _objectiveShownAt; bool _objectiveInitialized; // Таймер 5 с и время плавного появления.
        LayoutElement _objectiveSubLayout, _assistantLayout; // Элементы авторазмера по высоте текста.
        public bool HudVisible => _hudRoot != null && _hudRoot.gameObject.activeSelf; // Виден ли HUD (v1.20: всегда, шлем постоянный).
        public bool ObjectiveBannerVisible => _objectiveRoot != null && _objectiveRoot.gameObject.activeInHierarchy; // v1.39: виден только в окне инвентаря (TAB).
        public string ObjectiveBannerTitle => _objectiveTitle != null ? _objectiveTitle.text : ""; // Заголовок баннера.
        public string ObjectiveBannerText => _objectiveSub != null ? _objectiveSub.text : ""; // Текст задания.
        public float ObjectiveBannerRemaining => Mathf.Max(0f, _objectiveUntil - Time.unscaledTime); // Остаток 5-секундного показа.
        public float ObjectiveBannerAlpha => _objectiveRoot != null && _objectiveRoot.gameObject.activeInHierarchy && _tabInfoGroup != null ? _tabInfoGroup.alpha : 0f; // v1.39: прозрачность блока в оверлее TAB.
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
        // v0.86: контекстное меню ПКМ по слотам рюкзака/быстрого доступа/экипировки (вместо старой кнопки «ИСПОЛЬЗОВАТЬ»).
        public static readonly Color ContextMenuBackground = new Color(0.055f, 0.075f, 0.115f, 0.98f); // Тёмная графитово-синяя непрозрачная подложка Alpha=0.98.
        public bool ContextMenuOpen { get; private set; } // Открыто ли контекстное меню.
        public RectTransform ContextMenuPanel => _ctxPanel; // Панель меню (для тестов/отладки).
        public IReadOnlyList<Button> ContextMenuButtons => _ctxButtons; // Кнопки текущего меню.
        Canvas _ctxCanvas; // Отдельный Canvas поверх тултипов (sortingOrder 270 > 250).
        RectTransform _ctxPanel; // Панель контекстного меню.
        readonly List<Button> _ctxButtons = new List<Button>(); // Кнопки-пункты меню.
        SlotKind _ctxKind; int _ctxIndex; // Слот, для которого открыто меню.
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
        RectTransform _voiceHudRoot; Text _voiceHudText; Image _voiceHudMic, _voiceHudStem, _voiceHudBase; // v1.07: индикатор голосового чата (создаётся ТОЛЬКО в кооп-сессии; в одиночной игре отсутствует).
        public RectTransform VoiceHudRoot => _voiceHudRoot; // Корень иконки микрофона (null в одиночной игре).
        public bool VoiceHudVisible => _voiceHudRoot != null && _voiceHudRoot.gameObject.activeSelf; // Виден ли индикатор голоса.
        public string VoiceHudLabel => _voiceHudText != null ? _voiceHudText.text : ""; // Текст индикатора голоса.
        public Color VoiceHudIconColor => _voiceHudMic != null ? _voiceHudMic.color : Color.clear; // Цвет иконки микрофона.
        // --- v1.10: индикатор ручника [P] Ручник в правом нижнем углу HUD водителя ---
        RectTransform _handbrakeRoot; CanvasGroup _handbrakeGroup; Image _handbrakeBg, _handbrakeKeyBg, _handbrakeEdge, _handbrakeKeyEdge; Text _handbrakeKeyText, _handbrakeLabel, _handbrakeSub; // Плашка-кнопка.
        public RectTransform HandbrakeHudRoot => _handbrakeRoot; // Корень плашки (для тестов вёрстки).
        public bool HandbrakeHudVisible => _handbrakeRoot != null && _handbrakeRoot.gameObject.activeSelf; // Видна ли плашка (только за рулём).
        public bool HandbrakeHudLit => _handbrakeLit; // Подсвечена ли плашка (ручник затянут).
        public bool HandbrakeHudBlinking => _handbrakeBlink; // Мигает ли (газ при затянутом ручнике).
        public float HandbrakeHudAlpha => _handbrakeGroup != null ? _handbrakeGroup.alpha : 1f; // Текущая прозрачность (мигание).
        public Color HandbrakeHudColor => _handbrakeBg != null ? _handbrakeBg.color : Color.clear; // Цвет фона плашки.
        public string HandbrakeHudText => _handbrakeLabel != null ? _handbrakeLabel.text : ""; // Основная надпись плашки.
        public string HandbrakeHudSubText => _handbrakeSub != null ? _handbrakeSub.text : ""; // Подпись состояния (СНЯТ / ЗАТЯНУТ / ГАЗ · СНЯТЬ [P]).
        bool _handbrakeLit, _handbrakeBlink; // Текущее состояние плашки.
        bool _hbHudStateInit, _hbShownOn, _hbShownRev; // v1.11: кэш состояния плашки ручника (цвета/текст — только при изменении).
        // --- v1.11: кэш значений HUD (убираем per-frame строки, layout- и Canvas-перестройки) ---
        string _lastPromptText = "\0"; // Последний текст подсказки (ShowPrompt не пересобирает layout при повторе).
        LayoutElement _stormTextLayout; // Кэш LayoutElement текста бури.
        int _shownHpCeil = -1, _shownHpPct = -1, _shownHpBand = -1; // HP.
        int _shownStatusKey = -1; // Строка статуса.
        int _shownO2Key = -1; // Кислород.
        int _shownRadKey = -1, _shownFilterKey = -1; // RAD и строка фильтра.
        int _shownWeatherMode = -1, _shownWeatherSeconds = -1; // Датчик погоды.
        int _stormUiKey = -1; bool _stormUiShown; // Баннер бури.
        int _voiceShownState = -1, _voicePttCacheCode = -999; string _voicePttLabel = ""; // Голосовой HUD.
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
        public static bool IsAnyUIOpen => Instance != null && (Instance.InventoryOpen || Instance.NoteOpen || Instance.MapOpen || Instance.CraftOpen || (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) || (DeathScreen.Instance != null && DeathScreen.Instance.IsShowing) || (SummitFinaleCutscene.Instance != null && SummitFinaleCutscene.Instance.SummaryOpen));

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
            _hudCanvasGroup = _hudRoot.gameObject.AddComponent<CanvasGroup>(); _hudCanvasGroup.alpha = 1f; _hudCanvasGroup.blocksRaycasts = false; _hudCanvasGroup.interactable = false; // v1.23: управляемая прозрачность HUD (микрокатсцена).
            BuildHud(_hudRoot); // Строим HUD внутри визор-корня (подсказка прицела остаётся вне него).
            BuildQuotaTracker(_hudRoot); // v1.24: постоянный трекер научной квоты и цели на маяк-резонатор в правом верхнем углу.
            BuildHandbrakeHud(canvasGo.transform); // v1.10: плашка [P] Ручник в правом нижнем углу (вне визор-корня — видна за рулём всегда, скрыта вне водительского места).
            BuildInventory(canvasGo.transform); // Строим окно рюкзака.
            BuildTabInfoOverlay(canvasGo.transform); // v1.39/v1.45: сводка задач по удержанию Tab поверх игры (цель/квота и датчик атмосферы).
            BuildNote(canvasGo.transform); // Строим окно записки.
            BuildMap(canvasGo.transform); // Строим орбитальную карту.
            BuildOverlays(canvasGo.transform); // Строим титр и затемнение.
            BuildDropProgress(canvasGo.transform); // v1.45: шкала выброса предмета удержанием Q под прицелом (поверх HUD).
            BuildReviveProgress(canvasGo.transform); // v1.65: шкала реанимации напарника удержанием E под прицелом.
            BuildRagdollPrompt(canvasGo.transform); // v1.46: подсказка «[Пробел] Встать» внизу экрана после 2.0 с ragdoll.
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
            _crosshairRoot = RuntimeKit.UiPanel("Crosshair", root, new Color(1f, 1f, 1f, 0.82f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(6f, 6f)); // v0.41: прицел не ловит клики.
            TransparentHit(_crosshairRoot); // v1.51: сохраняем ссылку, чтобы скрывать точку за рулём.
            // (Текстовая инструкция управления в правом верхнем углу удалена: остаются обучение и контекстные подсказки.)
            // v0.75: компактная мини-плашка контекстной подсказки ровно по центру чуть ниже прицела (вне визор-корня — работает и без шлема).
            // Ширина/высота подгоняются строго под текст (HorizontalLayoutGroup + ContentSizeFitter), без растягивания на весь экран.
            _promptPanel = RuntimeKit.UiPanel("PromptPanel", root.parent, PanelBg, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, -18f), new Vector2(220f, 28f)); // Верх плашки на 18 px ниже центра прицела.
            TransparentHit(_promptPanel); // v0.41: панель подсказки не перехватывает клики.
            HorizontalLayoutGroup promptLayout = _promptPanel.gameObject.AddComponent<HorizontalLayoutGroup>(); // Горизонтальная раскладка под размер текста.
            promptLayout.childAlignment = TextAnchor.MiddleCenter; promptLayout.childControlWidth = true; promptLayout.childControlHeight = true; // Управляем размером текста из раскладки.
            promptLayout.childForceExpandWidth = false; promptLayout.childForceExpandHeight = false; promptLayout.spacing = 0f; // Без растяжения и лишних промежутков.
            promptLayout.padding = new RectOffset(12, 12, 5, 5); // Аккуратные отступы: слева/справа 12, сверху/снизу 5.
            ContentSizeFitter promptFit = _promptPanel.gameObject.AddComponent<ContentSizeFitter>(); // Плашка плотно облегает текст.
            promptFit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize; promptFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize; // Автоподгонка ширины и высоты.
            _prompt = RuntimeKit.UiText("Prompt", _promptPanel, "", _font, 14, Ink, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Компактный шрифт 14 вместо 19.
            _prompt.horizontalOverflow = HorizontalWrapMode.Overflow; _prompt.verticalOverflow = VerticalWrapMode.Overflow; _prompt.lineSpacing = 0.90f; // Одна строка без лишней высоты блока.
            _prompt.raycastTarget = false; // Текст не перехватывает клики.

            // ================= v1.39: ПАНЕЛЬ ЖИЗНЕОБЕСПЕЧЕНИЯ (слева снизу): компактный скруглённый sci-fi блок =================
            // HP / O₂ / RAD: иконка-бейдж + подпись + значение + скруглённая полоса прогресса; фильтр/статус — в нижней строке.
            const float vitalsW = 348f, vitalsH = 156f; // v1.74: +20 px под строку батареи броневика.
            Color vitBorder = new Color(0.26f, 0.70f, 0.90f, 0.42f); // Тонкая скруглённая рамка блока.
            Color vitBg = new Color(0.028f, 0.046f, 0.078f, 0.93f); // Тёмная полупрозрачная подложка.
            Color colHp = new Color(0.36f, 0.80f, 1f, 1f); // Акцент здоровья.
            Color colO2 = OxygenGood; // Акцент кислорода.
            Color colRad = new Color(1f, 0.72f, 0.30f, 1f); // Акцент радиации.
            _oxygenPanel = RuntimeKit.UiPanel("VitalsPanel", root, vitBorder, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(22f, 20f), new Vector2(vitalsW, vitalsH)); // Корень панели (имя _oxygenPanel сохранено для совместимости).
            Image vitOuter = _oxygenPanel.GetComponent<Image>(); vitOuter.raycastTarget = false; vitOuter.sprite = HudRoundedSprite(15); vitOuter.type = Image.Type.Sliced; // Скруглённая рамка.
            RectTransform vit = RuntimeKit.UiPanel("Bg", _oxygenPanel, vitBg, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-3f, -3f)); // Внутренняя скруглённая подложка.
            StyleRounded(vit.GetComponent<Image>(), 14);
            // --- Заголовок блока ---
            UiRectTL("HeaderDot", _oxygenPanel, colO2, 14f, 9f, 6f, 6f, 3); // Светодиод системы.
            UiTextTL("VitalsHeader", _oxygenPanel, "ЖИЗНЕОБЕСПЕЧЕНИЕ", _font, 10, new Color(0.50f, 0.83f, 0.96f, 1f), TextAnchor.MiddleLeft, 25f, 4f, 148f, 14f);
            UiTextTL("VitalsSys", _oxygenPanel, "СИСТЕМА · ОНЛАЙН", _font, 9, new Color(0.42f, 0.58f, 0.70f, 0.95f), TextAnchor.MiddleRight, 180f, 4f, 154f, 14f);
            UiRectTL("VitalsSepTop", _oxygenPanel, new Color(0.35f, 0.68f, 0.90f, 0.20f), 14f, 19f, 320f, 1f, 1);
            // --- HP: сердце-иконка, подпись, число/процент, полоса ---
            RectTransform bpHp; HudBadge(_oxygenPanel, "HpBadge", "heart", colHp, 12f, 22f, 26f, out bpHp);
            UiTextTL("HpLabel", _oxygenPanel, "ЗДОРОВЬЕ", _font, 10, new Color(0.62f, 0.86f, 1f, 1f), TextAnchor.MiddleLeft, 46f, 22f, 82f, 12f);
            _hudHpValue = UiTextTL("HpValue", _oxygenPanel, "100 / 100", _font, 10, Ink, TextAnchor.MiddleRight, 132f, 22f, 98f, 12f);
            _hudHpPercent = UiTextTL("HpPercent", _oxygenPanel, "100%", _font, 11, Ink, TextAnchor.MiddleRight, 234f, 21f, 100f, 13f);
            _hudHpFill = HudBarRounded("HpBar", _oxygenPanel, 46f, 36f, 288f, 7f, new Color(0.30f, 0.86f, 0.98f, 1f), 4);
            // --- O₂: иконка баллона, строка состояния и полоса ---
            RectTransform bpO2; _hudO2Icon = HudBadge(_oxygenPanel, "O2Badge", "oxygen", colO2, 12f, 50f, 26f, out bpO2);
            _oxygenText = UiTextTL("OxygenText", _oxygenPanel, "КИСЛОРОД · БАЛЛОН 100%", _font, 10, OxygenGood, TextAnchor.MiddleLeft, 46f, 50f, 288f, 12f);
            _oxygenFill = HudBarRounded("O2Bar", _oxygenPanel, 46f, 64f, 288f, 7f, OxygenGood, 4);
            // --- RAD: иконка радиации, подпись/статус и полоса с отметкой критического порога 25% ---
            RectTransform bpRad; HudBadge(_oxygenPanel, "RadBadge", "radiation", colRad, 12f, 78f, 26f, out bpRad);
            UiTextTL("RadLabel", _oxygenPanel, "РАДИАЦИЯ", _font, 10, new Color(1f, 0.78f, 0.42f, 1f), TextAnchor.MiddleLeft, 46f, 78f, 88f, 12f);
            _hudRadText = UiTextTL("RadText", _oxygenPanel, "RAD 0% · норма", _font, 10, Ink, TextAnchor.MiddleRight, 138f, 78f, 196f, 12f);
            _hudRadFill = HudBarRounded("RadBar", _oxygenPanel, 46f, 92f, 288f, 7f, OxygenGood, 4);
            RectTransform radBg = _hudRadFill.transform.parent as RectTransform; // Фон полосы RAD.
            if (radBg != null) // Отметка критического порога (25%) поверх полосы.
            {
                RectTransform mark = RuntimeKit.UiPanel("RadCriticalMark", radBg, new Color(1f, 0.42f, 0.36f, 0.95f), new Vector2(HealthSystem.CriticalRadiationThreshold, 0f), new Vector2(HealthSystem.CriticalRadiationThreshold, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(2f, 11f));
                Image mi = mark.GetComponent<Image>(); mi.raycastTarget = false; mi.sprite = HudRoundedSprite(2); mi.type = Image.Type.Sliced;
            }
            // --- Нижняя строка: разделитель + компактная плашка фильтра (когда активен) ИЛИ строка статуса ---
            UiRectTL("VitalsSep", _oxygenPanel, new Color(0.35f, 0.65f, 0.85f, 0.16f), 14f, 104f, 320f, 1f, 1);
            _hudFilterRoot = UiRectTL("FilterRow", _oxygenPanel, new Color(0.07f, 0.17f, 0.22f, 0.82f), 12f, 108f, 324f, 18f, 9);
            RectTransform fIconRt = UiRectTL("FilterIcon", _hudFilterRoot, OxygenGood, 6f, 3f, 12f, 12f, 0);
            Image fIcon = fIconRt.GetComponent<Image>(); fIcon.sprite = HudGlyphSprite("filter"); fIcon.type = Image.Type.Simple; fIcon.preserveAspect = true; fIcon.color = OxygenGood;
            _hudFilterText = UiTextTL("FilterText", _hudFilterRoot, "ФИЛЬТР · 100%", _font, 10, OxygenGood, TextAnchor.MiddleLeft, 22f, 0f, 206f, 18f);
            _hudFilterFill = HudBarRounded("FilterBar", _hudFilterRoot, 236f, 6f, 82f, 6f, OxygenGood, 3);
            _hudFilterRoot.gameObject.SetActive(false); // Скрыта, пока фильтр не активирован.
            _status = UiTextTL("Status", _oxygenPanel, "", _font, 10, Muted, TextAnchor.MiddleLeft, 12f, 108f, 324f, 18f); // Статус внизу панели (скрывается, пока показана плашка фильтра).
            // v1.74: строка заряда батареи броневика (обновляется мгновенно по BatteryCharge.OnValueChanged и в Update).
            UiRectTL("BatterySep", _oxygenPanel, new Color(0.35f, 0.65f, 0.85f, 0.16f), 14f, 128f, 320f, 1f, 1);
            _hudBatteryText = UiTextTL("BatteryText", _oxygenPanel, "БАТАРЕЯ БРОНЕВИКА · 100%", _font, 10, Ink, TextAnchor.MiddleLeft, 14f, 132f, 244f, 16f);
            _hudBatteryFill = HudBarRounded("BatteryBar", _oxygenPanel, 264f, 139f, 72f, 6f, OxygenGood, 3);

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
            // v0.85: компактный баннер предупреждения о буре по центру сверху (авто-ширина/высота, перенос длинного текста, не во всю ширину экрана).
            _stormPanel = RuntimeKit.UiPanel("StormPanel", root, new Color(0.12f, 0.06f, 0.03f, 0.92f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -196f), new Vector2(0f, 0f)); // Тёмно-янтарная подложка; размер вычисляет ContentSizeFitter.
            TransparentHit(_stormPanel); // v0.41: панель бури не перехватывает клики.
            VerticalLayoutGroup stormVlg = _stormPanel.gameObject.AddComponent<VerticalLayoutGroup>(); // Компактная раскладка с боковыми отступами.
            stormVlg.padding = new RectOffset((int)StormBannerSidePadding, (int)StormBannerSidePadding, 6, 6); // Отступы по бокам 18 px, сверху/снизу 6 px.
            stormVlg.spacing = 0f; stormVlg.childAlignment = TextAnchor.MiddleCenter; stormVlg.childControlWidth = true; stormVlg.childControlHeight = true; stormVlg.childForceExpandWidth = true; stormVlg.childForceExpandHeight = false; // Текст по ширине, высота по контенту.
            ContentSizeFitter stormFit = _stormPanel.gameObject.AddComponent<ContentSizeFitter>(); // Авто-размер по тексту.
            stormFit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize; stormFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize; // Компактная ширина и высота.
            _stormText = RuntimeKit.UiText("StormText", _stormPanel, "", _font, 17, new Color(1f, 0.78f, 0.42f), TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero); // Текст.
            _stormText.horizontalOverflow = HorizontalWrapMode.Wrap; _stormText.verticalOverflow = VerticalWrapMode.Overflow; _stormText.raycastTarget = false; // v0.85: перенос длинного текста при необходимости, без обрезки.
            LayoutElement stormLe = _stormText.gameObject.AddComponent<LayoutElement>(); stormLe.preferredWidth = StormBannerMinWidth; stormLe.flexibleWidth = 1f; _stormTextLayout = stormLe; // v1.11: кэш LayoutElement (без GetComponent в UpdateStormBannerLayout).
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
            _autoSaveRoot = RuntimeKit.UiPanel("AutoSaveIndicator", root, new Color(0.04f, 0.07f, 0.12f, 0.90f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-22f, 78f), new Vector2(252f, 34f)); // Уголок экрана (v1.10: над плашкой ручника).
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

        // v1.10: компактная плашка-кнопка [P] Ручник в правом нижнем углу HUD водителя.
        // Нейтральный тёмный фон, когда ручник снят; яркая янтарно-красная подсветка, когда затянут; мигает при газе на ручнике.
        void BuildHandbrakeHud(Transform canvas)
        {
            _handbrakeRoot = RuntimeKit.UiPanel("HandbrakeBadge", canvas, new Color(0.06f, 0.08f, 0.12f, 0.92f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-22f, 20f), new Vector2(214f, 48f)); // Правый нижний угол экрана.
            _handbrakeBg = _handbrakeRoot.GetComponent<Image>(); if (_handbrakeBg != null) _handbrakeBg.raycastTarget = false; // Фон плашки.
            _handbrakeGroup = _handbrakeRoot.gameObject.AddComponent<CanvasGroup>(); _handbrakeGroup.alpha = 1f; _handbrakeGroup.blocksRaycasts = false; _handbrakeGroup.interactable = false; // Прозрачность для мигания.
            _handbrakeEdge = RuntimeKit.UiPanel("Edge", _handbrakeRoot, new Color(0.30f, 0.80f, 0.95f, 0.85f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 2f)).GetComponent<Image>(); // Акцентная линия сверху.
            if (_handbrakeEdge != null) _handbrakeEdge.raycastTarget = false;
            RectTransform keyRt = RuntimeKit.UiPanel("KeyCap", _handbrakeRoot, new Color(0.14f, 0.18f, 0.25f, 0.98f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(36f, 32f)); // Клавиша [P].
            _handbrakeKeyBg = keyRt.GetComponent<Image>(); if (_handbrakeKeyBg != null) _handbrakeKeyBg.raycastTarget = false;
            _handbrakeKeyEdge = RuntimeKit.UiPanel("KeyCapAccent", keyRt, new Color(0.30f, 0.80f, 0.95f, 0.85f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 2f)).GetComponent<Image>(); // Нижняя кромка клавиши.
            if (_handbrakeKeyEdge != null) _handbrakeKeyEdge.raycastTarget = false;
            _handbrakeKeyText = RuntimeKit.UiText("Key", keyRt, "P", _font, 20, Ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, true); _handbrakeKeyText.raycastTarget = false; // Буква P.
            _handbrakeLabel = RuntimeKit.UiText("Label", _handbrakeRoot, "РУЧНИК", _font, 15, Ink, TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(60f, 19f), new Vector2(-10f, -4f), true); _handbrakeLabel.horizontalOverflow = HorizontalWrapMode.Overflow; _handbrakeLabel.raycastTarget = false; // Название.
            _handbrakeSub = RuntimeKit.UiText("Sub", _handbrakeRoot, "СНЯТ", _font, 10, new Color(0.58f, 0.68f, 0.78f, 0.95f), TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(60f, 4f), new Vector2(-10f, -28f), true); _handbrakeSub.horizontalOverflow = HorizontalWrapMode.Overflow; _handbrakeSub.raycastTarget = false; // Подпись состояния.
            _handbrakeRoot.gameObject.SetActive(false); // Скрыта, пока игрок не за рулём.
        }

        // v1.10: обновляет плашку ручника каждый кадр: видимость (только Driving), цвет (снят/затянут), мигание (газ на ручнике).
        void UpdateHandbrakeHud()
        {
            if (_handbrakeRoot == null) return; // HUD ещё не построен.
            VanRig van = Player != null ? Player.Van : null; // Броневик игрока.
            bool driving = Player != null && Player.Mode == PlayerMode.Driving && van != null; // Игрок сидит за рулём.
            if (_handbrakeRoot.gameObject.activeSelf != driving) _handbrakeRoot.gameObject.SetActive(driving); // Показать/скрыть плашку.
            if (!driving) { _handbrakeLit = false; _handbrakeBlink = false; _hbHudStateInit = false; if (_handbrakeGroup != null) _handbrakeGroup.alpha = 1f; return; } // Вне водительского места — скрыта.
            bool on = van.HandbrakeOn; // Ручник затянут.
            bool rev = on && van.HandbrakeThrottleHeld; // Водитель жмёт газ на затянутом ручнике.
            _handbrakeLit = on; _handbrakeBlink = rev; // Состояние для тестов/отладки.
            if (!_hbHudStateInit || on != _hbShownOn || rev != _hbShownRev) // v1.11: цвета/текст обновляем только при смене состояния ручника.
            {
                _hbHudStateInit = true; _hbShownOn = on; _hbShownRev = rev; // Кэш.
                if (_handbrakeBg != null) _handbrakeBg.color = on ? new Color(0.93f, 0.34f, 0.10f, 0.97f) : new Color(0.06f, 0.08f, 0.12f, 0.92f); // Янтарно-красная подсветка / нейтральный тёмный.
                Color edge = on ? new Color(1f, 0.76f, 0.34f, 1f) : new Color(0.30f, 0.80f, 0.95f, 0.85f); // Акцентная линия.
                if (_handbrakeEdge != null) _handbrakeEdge.color = edge;
                if (_handbrakeKeyBg != null) _handbrakeKeyBg.color = on ? new Color(0.16f, 0.06f, 0.02f, 0.96f) : new Color(0.14f, 0.18f, 0.25f, 0.98f); // Клавиша [P].
                if (_handbrakeKeyEdge != null) _handbrakeKeyEdge.color = edge;
                if (_handbrakeKeyText != null) _handbrakeKeyText.color = on ? new Color(1f, 0.86f, 0.58f, 1f) : Ink; // Буква P.
                if (_handbrakeLabel != null) { _handbrakeLabel.text = "РУЧНИК"; _handbrakeLabel.color = on ? new Color(1f, 0.97f, 0.92f, 1f) : Ink; } // Название.
                if (_handbrakeSub != null) { _handbrakeSub.text = on ? (rev ? "ГАЗ · СНЯТЬ [P]" : "ЗАТЯНУТ") : "СНЯТ"; _handbrakeSub.color = on ? new Color(1f, 0.91f, 0.74f, 0.98f) : new Color(0.58f, 0.68f, 0.78f, 0.95f); } // Подпись состояния.
            }
            _handbrakeGroup.alpha = rev ? (0.60f + 0.40f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 7.5f))) : 1f; // Мигание-напоминание снять ручник.
        }

        // ================= v1.39: скруглённые спрайты, векторные иконки и helper-функции нового HUD =================
        static Sprite HudRoundedSprite(int radius)
        {
            radius = Mathf.Clamp(radius, 2, 32); // Радиус скругления в px (9-slice border).
            if (HudRoundSprites.TryGetValue(radius, out Sprite cached) && cached != null) return cached;
            int size = radius * 2 + 4; // Небольшой центр для растяжения 9-slice.
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "HudRound" + radius, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                int inside = 0;
                for (int sy = 0; sy < 4; sy++) for (int sx = 0; sx < 4; sx++)
                {
                    float pxX = x + (sx + 0.5f) * 0.25f, pxY = y + (sy + 0.5f) * 0.25f;
                    float dx = Mathf.Max(radius - pxX, pxX - (size - radius), 0f); float dy = Mathf.Max(radius - pxY, pxY - (size - radius), 0f);
                    if (dx * dx + dy * dy <= radius * radius + 0.0001f) inside++;
                }
                px[y * size + x] = new Color(1f, 1f, 1f, inside / 16f);
            }
            tex.SetPixels(px); tex.Apply(false, true);
            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
            sp.name = "HudRoundSprite" + radius; sp.hideFlags = HideFlags.HideAndDontSave; HudRoundSprites[radius] = sp; return sp;
        }

        static Sprite HudGlyphSprite(string kind)
        {
            if (HudGlyphSprites.TryGetValue(kind, out Sprite cached) && cached != null) return cached;
            const int S = 64, SS = 4; // 64×64 с 4×4 суперсэмплингом — чёткие края иконок.
            Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "HudGlyph_" + kind, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            Color[] px = new Color[S * S];
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                int inside = 0;
                for (int sy = 0; sy < SS; sy++) for (int sx = 0; sx < SS; sx++)
                {
                    float u = ((x + (sx + 0.5f) / SS) / S) * 2f - 1f; float v = ((y + (sy + 0.5f) / SS) / S) * 2f - 1f;
                    if (HudGlyphInside(kind, u, v)) inside++;
                }
                px[y * S + x] = new Color(1f, 1f, 1f, inside / (float)(SS * SS));
            }
            tex.SetPixels(px); tex.Apply(false, true);
            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, S, S), new Vector2(0.5f, 0.5f), 100f); sp.name = "HudGlyphSprite_" + kind; sp.hideFlags = HideFlags.HideAndDontSave; HudGlyphSprites[kind] = sp; return sp;
        }

        static bool InRoundedRect(float x, float y, float xmin, float xmax, float ymin, float ymax, float r)
        {
            if (x < xmin || x > xmax || y < ymin || y > ymax) return false;
            float cx = Mathf.Clamp(x, xmin + r, xmax - r); float cy = Mathf.Clamp(y, ymin + r, ymax - r);
            float dx = x - cx, dy = y - cy; return dx * dx + dy * dy <= r * r + 1e-5f;
        }

        static bool HudGlyphInside(string kind, float x, float y)
        {
            switch (kind)
            {
                case "heart": // Сердце: два круга + нижний клин.
                {
                    if ((x + 0.34f) * (x + 0.34f) + (y - 0.22f) * (y - 0.22f) <= 0.44f * 0.44f) return true;
                    if ((x - 0.34f) * (x - 0.34f) + (y - 0.22f) * (y - 0.22f) <= 0.44f * 0.44f) return true;
                    if (y <= 0.16f && y >= -0.82f) { float w = 0.78f * (y + 0.82f) / 0.98f; if (Mathf.Abs(x) <= w) return true; }
                    return false;
                }
                case "oxygen": // Баллон кислорода: корпус с двумя технологическими полосами, горловина и вентиль.
                {
                    bool body = InRoundedRect(x, y, -0.38f, 0.38f, -0.80f, 0.26f, 0.18f);
                    if (body && ((y >= -0.08f && y <= 0.02f) || (y >= -0.52f && y <= -0.42f))) return false;
                    if (body) return true;
                    if (InRoundedRect(x, y, -0.16f, 0.16f, 0.20f, 0.52f, 0.05f)) return true;
                    if (InRoundedRect(x, y, -0.29f, 0.29f, 0.50f, 0.64f, 0.06f)) return true;
                    if (InRoundedRect(x, y, -0.07f, 0.07f, 0.62f, 0.78f, 0.04f)) return true;
                    return false;
                }
                case "radiation": // Знак радиации: центральный круг + три лепестка.
                {
                    float r2 = x * x + y * y; if (r2 <= 0.17f * 0.17f) return true;
                    if (r2 >= 0.25f * 0.25f && r2 <= 0.86f * 0.86f)
                    {
                        float inv = 1f / Mathf.Sqrt(Mathf.Max(r2, 1e-6f));
                        for (int i = 0; i < 3; i++) { float a = (90f + i * 120f) * Mathf.Deg2Rad; if ((x * Mathf.Cos(a) + y * Mathf.Sin(a)) * inv >= 0.84f) return true; }
                    }
                    return false;
                }
                case "filter": // Щит-фильтр с тремя вентиляционными прорезями.
                {
                    bool shield = false;
                    if (y >= 0f && InRoundedRect(x, y, -0.62f, 0.62f, 0f, 0.74f, 0.14f)) shield = true;
                    else if (y < 0f && y >= -0.86f) { float w = 0.62f * (y + 0.86f) / 0.86f; if (Mathf.Abs(x) <= w) shield = true; }
                    if (!shield) return false;
                    if (Mathf.Abs(x) <= 0.37f && ((y >= 0.36f && y <= 0.46f) || (y >= 0.14f && y <= 0.24f) || (y >= -0.08f && y <= 0.02f))) return false;
                    return true;
                }
            }
            return false;
        }

        static Image StyleRounded(Image img, int radius) { if (img == null) return null; img.sprite = HudRoundedSprite(radius); img.type = Image.Type.Sliced; img.raycastTarget = false; return img; }

        // Скруглённая панель/ячейка с якорем от верхнего левого угла (yTop — отступ сверху).
        static RectTransform UiRectTL(string name, Transform parent, Color color, float x, float yTop, float w, float h, int radius = 0)
        {
            RectTransform rt = RuntimeKit.UiPanel(name, parent, color, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -yTop), new Vector2(w, h));
            Image img = rt.GetComponent<Image>(); img.raycastTarget = false; if (radius > 0) { img.sprite = HudRoundedSprite(radius); img.type = Image.Type.Sliced; img.fillCenter = true; }
            return rt;
        }

        static Text UiTextTL(string name, Transform parent, string content, Font font, int fontSize, Color color, TextAnchor anchor, float x, float yTop, float w, float h, bool shadow = false)
        {
            Text t = RuntimeKit.UiText(name, parent, content, font, fontSize, color, anchor, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -(yTop + h)), new Vector2(x + w, -yTop), shadow);
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow; t.raycastTarget = false; return t;
        }

        // Скруглённая полоса прогресса (v1.39): тёмный трек, цветное заполнение с бликом; возвращает Image заполнения для SetBarFill.
        Image HudBarRounded(string name, Transform parent, float x, float yTop, float w, float h, Color fillColor, int radius = 4)
        {
            RectTransform bg = UiRectTL(name + "Bg", parent, new Color(0.085f, 0.12f, 0.185f, 0.96f), x, yTop, w, h, radius);
            RectTransform fillRt = RuntimeKit.UiPanel(name + "Fill", bg, fillColor, Vector2.zero, Vector2.one, new Vector2(0f, 0.5f), Vector2.zero, Vector2.zero);
            Image fill = fillRt.GetComponent<Image>(); fill.raycastTarget = false; fill.sprite = HudRoundedSprite(radius); fill.type = Image.Type.Sliced;
            RectTransform sheen = RuntimeKit.UiPanel("Sheen", fillRt, new Color(1f, 1f, 1f, 0.16f), new Vector2(0f, 0.52f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            Image sh = sheen.GetComponent<Image>(); sh.raycastTarget = false; sh.sprite = HudRoundedSprite(Mathf.Max(2, radius - 1)); sh.type = Image.Type.Sliced;
            SetBarFill(fill, 1f); return fill;
        }

        // Иконка в скруглённом бейдже (рамка-акцент + тёмная подложка + белый глиф); возвращает Image глифа.
        Image HudBadge(Transform parent, string name, string glyph, Color accent, float x, float yTop, float size, out RectTransform badgeRoot)
        {
            int radius = Mathf.Max(6, Mathf.RoundToInt(size * 0.34f));
            badgeRoot = UiRectTL(name, parent, new Color(accent.r, accent.g, accent.b, 0.55f), x, yTop, size, size, radius);
            RectTransform inner = RuntimeKit.UiPanel("Inner", badgeRoot, new Color(0.032f, 0.055f, 0.09f, 0.98f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-2.4f, -2.4f));
            StyleRounded(inner.GetComponent<Image>(), Mathf.Max(4, radius - 1));
            GameObject go = new GameObject("Glyph", typeof(RectTransform), typeof(Image)); go.transform.SetParent(badgeRoot, false);
            RectTransform grt = go.GetComponent<RectTransform>(); grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.5f); grt.pivot = new Vector2(0.5f, 0.5f); grt.anchoredPosition = Vector2.zero; grt.sizeDelta = new Vector2(size * 0.64f, size * 0.64f);
            Image gi = go.GetComponent<Image>(); gi.sprite = HudGlyphSprite(glyph); gi.type = Image.Type.Simple; gi.color = Color.Lerp(accent, Color.white, 0.62f); gi.raycastTarget = false; gi.preserveAspect = true; return gi;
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
            RectTransform rt = fill.rectTransform; float v = Mathf.Clamp01(value01); // RectTransform заполнения и доля 0..1.
            // v1.11: если ширина не изменилась — не трогаем anchors (иначе Canvas перестраивает геометрию каждый кадр).
            if (Mathf.Abs(rt.anchorMax.x - v) < 0.0004f && rt.anchorMin.x == 0f && rt.anchorMin.y == 0f && rt.anchorMax.y == 1f && rt.offsetMin.x == 0f && rt.offsetMin.y == 0f && rt.offsetMax.x == 0f && rt.offsetMax.y == 0f) return;
            rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(v, 1f); rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero; // Ширина = доля.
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
                UiRightClick rc = cell.gameObject.AddComponent<UiRightClick>(); rc.OnRightClick = () => OnSlotRightClicked(SlotKind.Main, idx); // v0.86: ПКМ — контекстное меню действий.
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
                UiRightClick rcq = cell.gameObject.AddComponent<UiRightClick>(); rcq.OnRightClick = () => OnSlotRightClicked(SlotKind.Quick, idx); // v0.86: ПКМ — контекстное меню быстрого слота.
                BindSlotDrag(cell, SlotKind.Quick, idx); // v0.41: перетаскивание из/в быстрый слот.
                RuntimeKit.UiText("Num", cell, $"БЫСТРЫЙ {i + 1}", _font, 11, Muted, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(54f, 4f), new Vector2(-8f, -6f)); // Подпись.
                Text quickName = RuntimeKit.UiText("Name", cell, "", _font, 15, Ink, TextAnchor.LowerLeft, Vector2.zero, Vector2.one, new Vector2(54f, 6f), new Vector2(-8f, -28f)); // Название.
                _quickSlotNames.Add(quickName); // Запоминаем для обновления.
                _quickSlotIcons.Add(MakeIcon(cell, 44f, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(44f, 44f))); // Иконка слева.
            }
            // --- v1.38: 2 рабочих слота экипировки (голова/шлем и рюкзак с баллоном O₂) по центру справа от рюкзака, напротив модели персонажа ---
            for (int e = 0; e < EquipmentRules.SlotCount; e++) // Два слота: голова (шлем) и рюкзак с баллоном.
            {
                int slot = e; // Локальная копия.
                float ex = 1084f, ey = 300f + e * 140f; // Колонка 150×118, два слота по центру относительно превью 126…726.
                RectTransform cell = RuntimeKit.UiPanel($"EquipSlot{e}", panel, EquipSlotBg, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(ex, -ey), new Vector2(150f, 118f)); // Ячейка слота.
                _equipBgs[e] = cell.GetComponent<Image>(); // Фон.
                _equipButtons[e] = MakeSlotButton(cell, _equipBgs[e], () => OnEquipSlotClicked(slot)); // Клик — надеть/снять/вставить фильтр/заправить.
                UiRightClick rc = cell.gameObject.AddComponent<UiRightClick>(); rc.OnRightClick = () => OnSlotRightClicked(SlotKind.Equip, slot); // v0.86: ПКМ — контекстное меню слота экипировки.
                _equipTooltips[e] = cell.gameObject.AddComponent<UiTooltipTrigger>(); // v0.19: тултип слота экипировки.
                BindSlotDrag(cell, SlotKind.Equip, slot); // v0.41: приём предмета перетаскиванием на слот экипировки.
                // v0.34: заголовок категории ровно по центру в верхней части ячейки.
                string[] equipTitles = { "Голова", "Рюкзак" }; // v1.38: только рабочие слоты (шлем и рюкзак с O₂).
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
            // v0.86: старая кнопка «ИСПОЛЬЗОВАТЬ» полностью удалена — действия выполняются из контекстного меню ПКМ.
            // v0.34: строки-подсказки, ActionHint и нижний Footer («Tab / R / ESC...») удалены из окна рюкзака.
            _inventoryRoot.gameObject.SetActive(false); // Изначально рюкзак закрыт.
            BuildCharacterPreview(panel); // Панель персонажа справа (обновляется по экипировке).
        }
        readonly List<Text> _quickSlotNames = new List<Text>(); // Названия в быстрых слотах внутри окна рюкзака.

        // v0.86: ПКМ по слоту (рюкзак/быстрый доступ/экипировка) — открыть компактное контекстное меню рядом с курсором.
        void OnSlotRightClicked(SlotKind kind, int index)
        {
            if (_inventory == null) return; // Нет данных.
            Vector2 screenPos = Mouse.current != null ? Mouse.current.position.ReadValue() : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f); // Позиция курсора.
            OpenContextMenu(kind, index, screenPos); // Открываем меню.
        }

        void OpenContextMenu(SlotKind kind, int index, Vector2 screenPos)
        {
            if (_inventory == null) return; // Нет инвентаря.
            if (_ctxCanvas == null) EnsureContextMenu(); // Строим Canvas/панель один раз.
            CloseContextMenu(); // Закрываем предыдущее меню.
            ItemStack stack = kind == SlotKind.Main ? (index >= 0 && index < Inventory.SlotCount ? _inventory.Slots[index] : null)
                : kind == SlotKind.Quick ? (index >= 0 && index < Inventory.QuickCount ? _inventory.Quick[index] : null)
                : (index >= 0 && index < EquipmentRules.SlotCount ? _inventory.Equipment[index] : null); // Предмет слота.
            if (stack == null || stack.Count <= 0) return; // Пустой слот — меню не открываем.
            ItemCatalog.Apply(stack); // Канонический id/название/лимит.
            if (kind == SlotKind.Equip && index == (int)EquipmentSlot.Head) return; // v1.20: шлем не снимается/не выбрасывается — ПКМ по слоту «Голова» без меню.
            if (ItemCatalog.NormalizeId(stack.Id) == "helmet") return; // v1.20: шлем не является переносимым предметом рюкзака — без ПКМ-меню.
            ClearContextButtons(); // Убираем кнопки прошлого меню.
            _ctxKind = kind; _ctxIndex = index; // Запоминаем слот.
            int idx = index; // Локальные копии для замыканий.
            if (kind == SlotKind.Equip) // Слот экипировки: снять / выбросить (в герметичной кабине).
            {
                AddContextButton("Снять", () => { if (Player != null) Player.TryUnequipEquipment(idx); });
                AddContextButton("Выбросить (1 шт.)", () => { if (Player != null) Player.DropEquipmentItem(idx, false); });
                if (stack.Count > 1) AddContextButton("Выбросить всё", () => { if (Player != null) Player.DropEquipmentItem(idx, true); });
            }
            else // Рюкзак или быстрый слот.
            {
                bool quick = kind == SlotKind.Quick; // Быстрый слот?
                string cid = ItemCatalog.NormalizeId(stack.Id); // Канонический itemId.
                if (cid == "crystal") AddContextButton("Заправить баллон", () => { if (Player != null) Player.UseInventorySlot(quick, idx); });
                else if (cid == "rad_filter") AddContextButton("Использовать фильтр", () => { if (Player != null) Player.UseInventorySlot(quick, idx); });
                else if (EquipmentRules.SlotForItem(cid) >= 0) AddContextButton("Надеть", () => { if (Player != null) Player.UseInventorySlot(quick, idx); });
                AddContextButton("Выбросить (1 шт.)", () => { if (Player != null) Player.DropInventorySlot(quick, idx, false); }); // Выбросить 1 шт.
                if (stack.Count > 1) AddContextButton("Выбросить всё", () => { if (Player != null) Player.DropInventorySlot(quick, idx, true); }); // Выбросить весь стак.
                if (stack.Count >= 2 && stack.MaxStack > 1) AddContextButton("Разделить стак", () => { if (Player != null) Player.SplitInventorySlot(quick, idx); }); // Разделить стак пополам.
            }
            _ctxCanvas.gameObject.SetActive(true); _ctxPanel.gameObject.SetActive(true); // Показываем меню (выше слотов и тултипов).
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(_ctxPanel); LayoutRebuilder.ForceRebuildLayoutImmediate(_ctxPanel); // Авторазмер до позиционирования.
            PlaceContextMenuAt(screenPos); // Рядом с курсором, с корректировкой у краёв экрана.
            ContextMenuOpen = true; // Меню открыто.
            if (ItemTooltipSystem.Instance != null) ItemTooltipSystem.Instance.HideImmediate(); // На время меню тултип описания скрыт.
        }

        // v0.86: создаёт Canvas/панель контекстного меню (один раз): непрозрачная графитово-синяя подложка Alpha=0.98, тонкая рамка, ContentSizeFitter.
        void EnsureContextMenu()
        {
            if (_ctxCanvas != null) return; // Уже создано.
            GameObject canvasGo = new GameObject("InventoryContextCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Отдельный Canvas поверх тултипов.
            canvasGo.transform.SetParent(transform, false); // Дочерний GameUI (переживает открытие/закрытие рюкзака).
            _ctxCanvas = canvasGo.GetComponent<Canvas>(); _ctxCanvas.renderMode = RenderMode.ScreenSpaceOverlay; _ctxCanvas.sortingOrder = 270; // Выше тултипов (250) и всех слотов.
            CanvasScaler sc = canvasGo.GetComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // Как основной UI.
            RectTransform catcher = RuntimeKit.UiPanel("ContextCatcher", canvasGo.transform, new Color(0f, 0f, 0f, 0.01f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Ловушка клика вне меню.
            Image catcherImg = catcher.GetComponent<Image>(); catcherImg.raycastTarget = true; // Ловит ЛКМ вне меню.
            Button catcherBtn = catcher.gameObject.AddComponent<Button>(); catcherBtn.transition = Selectable.Transition.None; catcherBtn.onClick.AddListener(CloseContextMenu); // Клик вне меню закрывает его.
            _ctxPanel = RuntimeKit.UiPanel("ContextMenuPanel", canvasGo.transform, ContextMenuBackground, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(0f, 0f)); // Панель меню.
            Image pimg = _ctxPanel.GetComponent<Image>(); pimg.color = ContextMenuBackground; pimg.raycastTarget = true; // Непрозрачная подложка Alpha=0.98.
            VerticalLayoutGroup vlg = _ctxPanel.gameObject.AddComponent<VerticalLayoutGroup>(); // Компактная вертикальная раскладка пунктов.
            vlg.padding = new RectOffset(8, 8, 8, 8); vlg.spacing = 3f; vlg.childAlignment = TextAnchor.UpperLeft; // Отступы/спейсинг.
            vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false; vlg.childScaleWidth = false; vlg.childScaleHeight = false;
            ContentSizeFitter fit = _ctxPanel.gameObject.AddComponent<ContentSizeFitter>(); // Авторазмер по пунктам меню.
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize; fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            AddContextFrame(); // Тонкая рамка (вне раскладки, не ловит мышь).
            canvasGo.SetActive(false); // Скрыто до открытия.
        }

        void AddContextFrame()
        {
            Color line = new Color(0.30f, 0.80f, 0.95f, 0.80f); // Тонкая бирюзовая рамка в стиле UI.
            void Layer(string n, Color c, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 size)
            {
                RectTransform rt = RuntimeKit.UiPanel(n, _ctxPanel, c, aMin, aMax, pivot, Vector2.zero, size); Image im = rt.GetComponent<Image>(); if (im != null) im.raycastTarget = false; LayoutElement le = rt.gameObject.AddComponent<LayoutElement>(); le.ignoreLayout = true;
            }
            Layer("FrameTop", line, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 2f));
            Layer("FrameBottom", new Color(0.30f, 0.80f, 0.95f, 0.50f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 2f));
            Layer("FrameLeft", new Color(0.30f, 0.80f, 0.95f, 0.35f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(2f, 0f));
            Layer("FrameRight", new Color(0.30f, 0.80f, 0.95f, 0.35f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(2f, 0f));
        }

        Button AddContextButton(string label, System.Action action)
        {
            float width = Mathf.Max(184f, label.Length * 10f + 34f); // Компактная ширина по тексту пункта.
            Button b = UiWidgets.MakeButton(_ctxPanel, label, 0f, 0f, width, 30f, null, 15, true); // Кнопка в стиле UI.
            b.name = "CtxBtn_" + label; b.onClick.RemoveAllListeners();
            b.onClick.AddListener(() => { CloseContextMenu(); _selectedSlot = -1; action?.Invoke(); RefreshInventoryUI(); RefreshHotbar(); }); // Закрытие меню + действие + обновление UI (выбор в рюкзаке сбрасываем).
            LayoutElement le = b.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = width; le.preferredHeight = 30f; le.minHeight = 30f; le.flexibleWidth = 1f; // Размер пункта для VerticalLayoutGroup/ContentSizeFitter.
            _ctxButtons.Add(b); return b;
        }

        void ClearContextButtons()
        {
            for (int i = 0; i < _ctxButtons.Count; i++) if (_ctxButtons[i] != null) { _ctxButtons[i].gameObject.SetActive(false); Destroy(_ctxButtons[i].gameObject); } // Убираем старые пункты.
            _ctxButtons.Clear();
        }

        void PlaceContextMenuAt(Vector2 screenPos)
        {
            RectTransform canvasRt = _ctxCanvas != null ? _ctxCanvas.transform as RectTransform : null; if (canvasRt == null || _ctxPanel == null) return; // Нет Canvas.
            float cw = canvasRt.rect.width, ch = canvasRt.rect.height; float w = _ctxPanel.rect.width, h = _ctxPanel.rect.height; // Размеры Canvas и меню.
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt, screenPos, null, out Vector2 local); // Курсор в локальных координатах Canvas.
            float x = local.x + cw * 0.5f + 14f; // Смещение от курсора вправо.
            float yDown = ch * 0.5f - local.y + 8f; // Смещение от курсора вниз.
            x = Mathf.Clamp(x, 8f, Mathf.Max(8f, cw - w - 8f)); // Не уезжает за правый/левый край.
            yDown = Mathf.Clamp(yDown, 8f, Mathf.Max(8f, ch - h - 8f)); // Не уезжает за нижний/верхний край.
            _ctxPanel.anchoredPosition = new Vector2(x, -yDown); // Pivot/anchor top-left.
        }

        // v0.86: закрыть контекстное меню (ЛКМ вне, Escape, выбор действия, закрытие рюкзака).
        public void CloseContextMenu()
        {
            ContextMenuOpen = false; // Флаг.
            if (_ctxCanvas != null) _ctxCanvas.gameObject.SetActive(false); // Прячем Canvas меню.
        }

        // v0.86: поиск кнопки контекстного меню по части подписи (для тестов/отладки).
        public Button FindContextMenuButton(string labelPart)
        {
            if (string.IsNullOrEmpty(labelPart)) return null;
            for (int i = 0; i < _ctxButtons.Count; i++)
            {
                Button b = _ctxButtons[i]; if (b == null) continue; Text t = b.GetComponentInChildren<Text>(true); if (t != null && t.text != null && t.text.ToLowerInvariant().Contains(labelPart.ToLowerInvariant())) return b;
            }
            return null;
        }

        // Клик по слоту экипировки: надеть выбранное, вставить фильтр в шлем/рюкзак, заправить баллон кристаллом или снять надетое.
        void OnEquipSlotClicked(int slot)
        {
            if (_inventory == null || Player == null) return; // Не готово.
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
            else if (slot == (int)EquipmentSlot.Head) // v1.20: шлем — несъёмная часть скафандра.
            {
                Toast("Шлем — несъёмная часть скафандра"); if (Player != null) Player.TryUnequipEquipment(slot); // Внутри — защита и тост.
            }
            else if (_inventory.Equipment[slot] != null) // Без выбора — снять надетое (если позволяют условия).
            {
                Player.TryUnequipEquipment(slot); // Снять (проверка герметичной кабины внутри PlayerRig).
            }
            else Toast("Выберите предмет в рюкзаке, чтобы надеть его"); // Пустой слот и ничего не выбрано.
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
            Sfx.PlayUi(SfxId.UiClick, 0.5f); // Щелчок быстрого слота.
            if (_selectedSlot >= 0 && _inventory.Slots[_selectedSlot] != null) // В рюкзаке выбран предмет — переносим его в этот быстрый слот.
            {
                ItemStack main = _inventory.Slots[_selectedSlot]; // Что переносим.
                ItemStack old = _inventory.Quick[i]; // Что было в быстром слоте.
                bool merged = ItemCatalog.CanMerge(main, old); // v0.83: одинаковый стакающийся itemId — объединение стаков.
                _inventory.EquipToQuick(_selectedSlot, i); // Меняем местами / переносим в пустой / объединяем стаки.
                _inventory.SelectedQuick = i; // Слот становится активным.
                _selectedSlot = -1; // Сбрасываем выбор в рюкзаке.
                Toast(merged ? $"Объединено: {main.DisplayName} → быстрый слот {i + 1}" : old != null ? $"Обмен: {main.DisplayName} → быстрый слот {i + 1}" : $"Экипировано в быстрый слот {i + 1}: {main.DisplayName}"); // Сообщение.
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

        // v1.23: задаёт визуальную прозрачность HUD (0 — выключен на время вступления, 1 — штатный режим). Активность корня не меняется.
        public void SetHudAlpha(float alpha)
        {
            if (_hudCanvasGroup == null && _hudRoot != null) { _hudCanvasGroup = _hudRoot.GetComponent<CanvasGroup>(); if (_hudCanvasGroup == null) _hudCanvasGroup = _hudRoot.gameObject.AddComponent<CanvasGroup>(); _hudCanvasGroup.blocksRaycasts = false; _hudCanvasGroup.interactable = false; }
            if (_hudCanvasGroup != null) _hudCanvasGroup.alpha = Mathf.Clamp01(alpha);
        }

        // v1.24: постоянная панель в правом верхнем углу (под датчиком погоды): текущая цель экспедиции — научная квота
        // (10 кристаллов и 5 проб грунта/ресурсов) и выход к главному маяку-резонатору на вершине Горы.
        void BuildQuotaTracker(Transform root)
        {
            _quotaRoot = RuntimeKit.UiPanel("QuotaTracker", root, PanelBg, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -92f), new Vector2(440f, 158f)); // Верхний правый угол под погодой.
            TransparentHit(_quotaRoot); // Не перехватывает клики.
            RectTransform top = RuntimeKit.UiPanel("QuotaLine", _quotaRoot, new Color(0.30f, 0.80f, 0.95f, 0.85f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 2f)); top.GetComponent<Image>().raycastTarget = false; // Бирюзовая линия сверху.
            RectTransform acc = RuntimeKit.UiPanel("QuotaAccent", _quotaRoot, Accent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(96f, 2f)); acc.GetComponent<Image>().raycastTarget = false; // Оранжевый акцент.
            _quotaHeader = HudText("QuotaHeader", _quotaRoot, "ЦЕЛЬ ЭКСПЕДИЦИИ · НАУЧНАЯ КВОТА", 11, new Color(0.45f, 0.80f, 0.94f, 1f), TextAnchor.UpperLeft, 14f, 134f, 412f, 16f); // Заголовок панели.
            _quotaCrystal = HudText("QuotaCrystal", _quotaRoot, "◆ Кристаллы: 0 / 10", 16, Ink, TextAnchor.MiddleLeft, 14f, 98f, 412f, 24f, true); // Кристаллы.
            _quotaSample = HudText("QuotaSample", _quotaRoot, "◆ Пробы грунта/ресурсы: 0 / 5", 16, Ink, TextAnchor.MiddleLeft, 14f, 72f, 412f, 24f, true); // Пробы грунта/ресурсы.
            _quotaGoal = HudText("QuotaGoal", _quotaRoot, "➤ Добраться до главного маяка-резонатора на вершине Горы", 13, Muted, TextAnchor.UpperLeft, 14f, 14f, 412f, 50f); // Цель выхода.
            _quotaGoal.horizontalOverflow = HorizontalWrapMode.Wrap; _quotaGoal.verticalOverflow = VerticalWrapMode.Overflow; _quotaGoal.lineSpacing = 0.95f;
        }

        // v1.39/v1.45: создаёт оверлей сводки задач по удержанию TAB (цель экспедиции, квота, датчик атмосферы/бури).
        // Показывается только пока зажата клавиша Tab (или в тестовом удержании) и не зависит от открытия инвентаря (I).
        void BuildTabInfoOverlay(Transform canvas)
        {
            _tabInfoRoot = RuntimeKit.UiPanel("TabInfoOverlay", canvas, new Color(0f, 0f, 0f, 0f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            TransparentHit(_tabInfoRoot);
            _tabInfoGroup = _tabInfoRoot.gameObject.AddComponent<CanvasGroup>(); _tabInfoGroup.alpha = 0f; _tabInfoGroup.blocksRaycasts = false; _tabInfoGroup.interactable = false;
            if (_objectiveRoot != null) // Баннер цели: верхний левый угол над панелью рюкзака.
            {
                _objectiveRoot.SetParent(_tabInfoRoot, false);
                _objectiveRoot.anchorMin = _objectiveRoot.anchorMax = new Vector2(0f, 1f); _objectiveRoot.pivot = new Vector2(0f, 1f); _objectiveRoot.anchoredPosition = new Vector2(24f, -20f); _objectiveRoot.sizeDelta = new Vector2(520f, 56f);
                if (_objectiveGroup != null) _objectiveGroup.alpha = 1f;
            }
            if (_weatherPanel != null) _weatherPanel.SetParent(_tabInfoRoot, false); // Датчик атмосферы/бури: правый верхний угол.
            if (_quotaRoot != null) // Трекер цели экспедиции: под датчиком атмосферы.
            {
                _quotaRoot.SetParent(_tabInfoRoot, false);
                _quotaRoot.anchorMin = _quotaRoot.anchorMax = new Vector2(1f, 1f); _quotaRoot.pivot = new Vector2(1f, 1f); _quotaRoot.anchoredPosition = new Vector2(-22f, -92f);
            }
            _tabInfoRoot.gameObject.SetActive(false); _hudInfoAlpha = 0f; // В игре блоки скрыты, обзор свободен.
        }

        // v1.45: создаёт скрытую шкалу выброса предмета (удержание Q) — небольшая горизонтальная полоса прямо под прицелом.
        void BuildDropProgress(Transform canvas)
        {
            _dropProgressRoot = RuntimeKit.UiPanel("DropProgress", canvas, new Color(0.02f, 0.04f, 0.07f, 0.86f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -26f), new Vector2(172f, 12f)); // Подложка шкалы.
            Image bg = _dropProgressRoot.GetComponent<Image>(); bg.raycastTarget = false; bg.sprite = HudRoundedSprite(6); bg.type = Image.Type.Sliced; // Скруглённая подложка, не ловит клики.
            RectTransform fill = RuntimeKit.UiPanel("Fill", _dropProgressRoot, Accent, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(3f, 0f), new Vector2(0f, 6f)); // Полоса заполнения.
            _dropProgressFill = fill.GetComponent<Image>(); _dropProgressFill.raycastTarget = false; _dropProgressFill.sprite = HudRoundedSprite(3); _dropProgressFill.type = Image.Type.Sliced; // Скруглённая заливка.
            _dropProgressRoot.gameObject.SetActive(false); _dropProgress01 = 0f; // Скрыта до удержания Q.
        }

        // v1.65: создаёт скрытую шкалу реанимации напарника — полоса под прицелом (заполняется 3.0 с удержания E).
        void BuildReviveProgress(Transform canvas)
        {
            _reviveProgressRoot = RuntimeKit.UiPanel("ReviveProgress", canvas, new Color(0.02f, 0.05f, 0.07f, 0.90f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -26f), new Vector2(220f, 14f)); // Подложка шкалы.
            Image bg = _reviveProgressRoot.GetComponent<Image>(); bg.raycastTarget = false; bg.sprite = HudRoundedSprite(7); bg.type = Image.Type.Sliced; // Скруглённая подложка, не ловит клики.
            RectTransform fill = RuntimeKit.UiPanel("Fill", _reviveProgressRoot, new Color(0.30f, 0.90f, 0.68f, 1f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(3f, 0f), new Vector2(0f, 7f)); // Полоса заполнения (бирюзовая).
            _reviveProgressFill = fill.GetComponent<Image>(); _reviveProgressFill.raycastTarget = false; _reviveProgressFill.sprite = HudRoundedSprite(4); _reviveProgressFill.type = Image.Type.Sliced; // Скруглённая заливка.
            _reviveProgressRoot.gameObject.SetActive(false); _reviveProgress01 = 0f; // Скрыта до наведения на погибшего напарника.
        }

        // v1.65: обновляет шкалу реанимации под прицелом (0..1, visible=false — скрыть) и сдвигает подсказку ниже шкалы.
        public void SetReviveProgress(float progress01, bool visible)
        {
            progress01 = Mathf.Clamp01(progress01); // 0..1.
            _reviveProgress01 = visible ? progress01 : 0f; // Запоминаем для тестов.
            if (_reviveProgressRoot != null) // Шкала построена.
            {
                if (_reviveProgressRoot.gameObject.activeSelf != visible) _reviveProgressRoot.gameObject.SetActive(visible); // Вкл/выкл.
                if (_reviveProgressFill != null) _reviveProgressFill.rectTransform.sizeDelta = new Vector2(Mathf.Max(0f, 214f * _reviveProgress01), 7f); // Ширина заливки по прогрессу.
            }
            ApplyUnderCrosshairPromptOffset(); // Подсказка под прицелом не перекрывает активную шкалу.
        }

        void ApplyUnderCrosshairPromptOffset()
        {
            if (_promptPanel == null || _drivingCleanHud) return; // За рулём подсказка скрыта.
            bool anyBar = DropProgressVisible || ReviveProgressVisible; // Активна ли какая-либо шкала под прицелом.
            float py = anyBar ? -52f : -18f; // Опускаем подсказку на время шкалы.
            if (!Mathf.Approximately(_promptPanel.anchoredPosition.y, py)) _promptPanel.anchoredPosition = new Vector2(0f, py); // Применяем при изменении.
        }

        // v1.46: создаёт скрытую подсказку подъёма из ragdoll внизу экрана (появляется ровно через 2.0 с после падения).
        void BuildRagdollPrompt(Transform canvas)
        {
            _ragdollPromptRoot = RuntimeKit.UiPanel("RagdollStandPrompt", canvas, new Color(0.04f, 0.07f, 0.12f, 0.94f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 132f), new Vector2(320f, 54f)); // Плашка внизу по центру (над панелью быстрых слотов).
            Image bg = _ragdollPromptRoot.GetComponent<Image>(); bg.raycastTarget = false; bg.sprite = HudRoundedSprite(14); bg.type = Image.Type.Sliced; // Скруглённая подложка, не ловит клики.
            RectTransform accent = RuntimeKit.UiPanel("Accent", _ragdollPromptRoot, Accent, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(4f, 30f)); // Акцентная полоска слева.
            TransparentHit(accent); // Не перехватывает клики.
            _ragdollPromptText = RuntimeKit.UiText("Text", _ragdollPromptRoot, "[Пробел] Встать", _font, 24, Ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(24f, 0f), new Vector2(-14f, 0f), true); // Текст подсказки.
            _ragdollPromptText.raycastTarget = false; // Не ловит клики.
            _ragdollPromptRoot.gameObject.SetActive(false); // Скрыта до истечения 2.0 с.
        }

        // v1.46: показывает/прячет подсказку подъёма из ragdoll (текст по умолчанию «[Пробел] Встать»).
        public void SetRagdollPrompt(bool visible, string text = null)
        {
            if (_ragdollPromptRoot == null) return; // UI ещё не построен.
            if (visible)
            {
                if (_ragdollPromptText != null && !string.IsNullOrEmpty(text)) _ragdollPromptText.text = text; // Текст подсказки.
                if (!_ragdollPromptRoot.gameObject.activeSelf) { _ragdollPromptRoot.gameObject.SetActive(true); _ragdollPromptRoot.SetAsLastSibling(); } // Показываем поверх HUD.
            }
            else if (_ragdollPromptRoot.gameObject.activeSelf) _ragdollPromptRoot.gameObject.SetActive(false); // Прячем.
        }

        // v1.45: обновляет шкалу выброса под прицелом (0..1, visible=false — сразу скрыть). Заодно сдвигает подсказку ниже, чтобы не перекрывались.
        public void SetDropProgress(float progress01, bool visible)
        {
            progress01 = Mathf.Clamp01(progress01); // 0..1.
            _dropProgress01 = visible ? progress01 : 0f; // Запоминаем для тестов.
            if (_dropProgressRoot != null) // Шкала построена.
            {
                if (_dropProgressRoot.gameObject.activeSelf != visible) _dropProgressRoot.gameObject.SetActive(visible); // Вкл/выкл.
                if (_dropProgressFill != null) _dropProgressFill.rectTransform.sizeDelta = new Vector2(Mathf.Max(0f, 166f * _dropProgress01), 6f); // Ширина заливки по прогрессу.
            }
            ApplyUnderCrosshairPromptOffset(); // Подсказка под прицелом не должна перекрывать шкалу (Q или реанимация).
        }

        // v1.24: обновляет трекер квоты (строки пересобираются только при изменении значений).
        public void SetQuotaTracker(int crystals, int crystalQuota, int samples, int sampleQuota, bool beaconFinal, bool fuelLoaded)
        {
            int c = Mathf.Clamp(crystals, 0, crystalQuota), s = Mathf.Clamp(samples, 0, sampleQuota); bool met = crystals >= crystalQuota && samples >= sampleQuota;
            if (_quotaRoot == null) return; // HUD ещё не построен.
            if (c == _quotaShownCrystals && crystalQuota == _quotaShownCrystalQuota && s == _quotaShownSamples && sampleQuota == _quotaShownSampleQuota && met == _quotaShownMet && beaconFinal == _quotaShownBeacon && fuelLoaded == _quotaShownDelivered) return; // Ничего не изменилось.
            _quotaShownCrystals = c; _quotaShownCrystalQuota = crystalQuota; _quotaShownSamples = s; _quotaShownSampleQuota = sampleQuota; _quotaShownMet = met; _quotaShownBeacon = beaconFinal; _quotaShownDelivered = fuelLoaded;
            Color done = new Color(0.42f, 0.90f, 0.55f, 1f), need = Ink;
            if (_quotaCrystal != null) { _quotaCrystal.text = $"{(crystals >= crystalQuota ? "✓" : "◆")} Кристаллы: {c} / {crystalQuota}"; _quotaCrystal.color = crystals >= crystalQuota ? done : need; }
            if (_quotaSample != null) { _quotaSample.text = $"{(samples >= sampleQuota ? "✓" : "◆")} Пробы грунта/ресурсы: {s} / {sampleQuota}"; _quotaSample.color = samples >= sampleQuota ? done : need; }
            if (_quotaGoal != null)
            {
                if (fuelLoaded) { _quotaGoal.text = "✓ Образцы сданы · маяк-резонатор активирован"; _quotaGoal.color = done; }
                else if (met && beaconFinal) { _quotaGoal.text = "✓ Квота набрана · сдайте образцы на терминале маяка-резонатора (E)"; _quotaGoal.color = done; }
                else if (met) { _quotaGoal.text = "✓ Квота набрана · доберитесь до главного маяка-резонатора на вершине Горы"; _quotaGoal.color = done; }
                else { _quotaGoal.text = "➤ Добраться до главного маяка-резонатора на вершине Горы и сдать образцы"; _quotaGoal.color = Muted; }
            }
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
            if (_objectiveRoot != null) // v1.39/v1.45: баннер цели показывается только в сводке по Tab; текст и высота обновляются здесь.
            {
                _objectiveUntil = Time.unscaledTime + ObjectiveVisibleSeconds; // Совместимость свойства остатка.
                _objectiveShownAt = Time.unscaledTime;
                _objectiveLayoutDirty = true; // Пересчитать высоту при следующем показе по Tab.
                if (_tabInfoRoot != null && _tabInfoRoot.gameObject.activeSelf && !_objectiveRoot.gameObject.activeSelf) { _objectiveRoot.gameObject.SetActive(true); LayoutRebuilder.ForceRebuildLayoutImmediate(_objectiveRoot); _objectiveLayoutDirty = false; }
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

        // Показывает компактную контекстную подсказку под прицелом; пустая строка скрывает панель.
        // v1.51: режим водителя — принудительно скрывает центральную точку прицела и любые подсказки (чёрную плашку) на лобовом стекле.
        public void SetDrivingCleanHud(bool driving)
        {
            _drivingCleanHud = driving; // Запоминаем состояние.
            if (_crosshairRoot != null && _crosshairRoot.gameObject.activeSelf == driving) _crosshairRoot.gameObject.SetActive(!driving); // Точка прицела скрыта за рулём.
            if (driving) // За рулём — гасим плашку и текст принудительно, даже если кто-то вызвал ShowPrompt.
            {
                if (_prompt != null) _prompt.text = ""; // Пустой текст.
                _lastPromptText = "\0"; // Следующий ShowPrompt после выхода из-за руля сработает.
                if (_promptPanel != null && _promptPanel.gameObject.activeSelf) _promptPanel.gameObject.SetActive(false); // Плашка скрыта.
            }
        }

        public void ShowPrompt(string text)
        {
            if (_prompt == null) return; // UI ещё не построен.
            if (_drivingCleanHud) // v1.51: за рулём подсказки полностью отключены (никакой чёрной плашки по центру лобового стекла).
            {
                if (_prompt.text.Length > 0) _prompt.text = ""; // Чистим текст.
                _lastPromptText = "\0"; // Чтобы после выхода из-за руля подсказки снова могли появляться.
                if (_promptPanel != null && _promptPanel.gameObject.activeSelf) _promptPanel.gameObject.SetActive(false); // Плашка скрыта.
                if (_promptPanel != null && _promptPanel.anchoredPosition.y != -18f) _promptPanel.anchoredPosition = new Vector2(0f, -18f); // Возвращаем базовую позицию.
                return; // Никаких подсказок за рулём.
            }
            text = text ?? ""; // Текст подсказки.
            if (text == _lastPromptText) return; // v1.11: текст не изменился — не трогаем UGUI и не пересобираем layout каждый кадр.
            _lastPromptText = text; // Запоминаем.
            _prompt.text = text; // Текст подсказки.
            bool show = !string.IsNullOrEmpty(text); // Панель видна только при наличии текста.
            if (_promptPanel != null) // Панель есть.
            {
                if (_promptPanel.gameObject.activeSelf != show) _promptPanel.gameObject.SetActive(show); // Вкл/выкл.
                if (show) LayoutRebuilder.ForceRebuildLayoutImmediate(_promptPanel); // v0.75: сразу пересчитываем ширину/высоту под новый текст.
            }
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
            int ceil = Mathf.CeilToInt(v), pct = Mathf.RoundToInt(v); // Целые значения для текста.
            if (ceil != _shownHpCeil) { _shownHpCeil = ceil; if (_hudHpValue != null) _hudHpValue.text = $"{ceil} / 100"; } // v1.11: строка только при изменении.
            if (pct != _shownHpPct) { _shownHpPct = pct; if (_hudHpPercent != null) _hudHpPercent.text = $"{pct}%"; } // Процент только при изменении.
            if (_hudHpFill != null) // Полоса.
            {
                SetBarFill(_hudHpFill, Mathf.Max(0.0001f, _hudHp01)); // Ширина = доля здоровья (без лишних перестроек — см. SetBarFill).
                int band = _hudHp01 > 0.5f ? 2 : (_hudHp01 > HealthSystem.LowHpThreshold ? 1 : 0); // Бирюзовый → янтарный → красный.
                if (band != _shownHpBand) // v1.11: цвет меняем только при переходе порога.
                {
                    _shownHpBand = band; _hudHpFill.color = band == 2 ? new Color(0.30f, 0.86f, 0.98f, 1f) : (band == 1 ? new Color(1f, 0.72f, 0.30f, 1f) : new Color(1f, 0.25f, 0.22f, 1f)); // Цвет (при HP<25% пульсирует в Update).
                    if (band != 0) { if (_hudHpValue != null) _hudHpValue.color = Ink; if (_hudHpPercent != null) _hudHpPercent.color = Ink; } // Обычный цвет текста.
                }
            }
        }

        // Обновляет строку состояния (HP/шлем/куртка). Статус показывается, только если HP < 100, шлем или куртка сняты.
        public void SetStatus(float hp, bool helmetOn, bool inVan, bool doorClosed, bool jacketOn = true)
        {
            if (_status == null) return; // UI не готов.
            helmetOn = true; // v1.20: шлем всегда надет — предупреждений «БЕЗ ШЛЕМА» нет.
            // v1.11: строка статуса пересобирается только при смене состояния (0 аллокаций в обычном кадре).
            int key = (hp < 99.5f ? 1 : 0) | (inVan ? 4 : 0) | (doorClosed ? 8 : 0) | (!jacketOn ? 16 : 0) | (hp < 50f ? 32 : 0) | (Mathf.CeilToInt(hp) << 8);
            if (key == _shownStatusKey) return; // Ничего не изменилось.
            _shownStatusKey = key; // Запоминаем.
            bool show = hp < 99.5f || !jacketOn; // Показывать ли статус.
            if (!show) { _status.text = "✓ СКАФАНДР ГЕРМЕТИЧЕН · " + (!inVan ? "ВНЕ ФУРГОНА" : (doorClosed ? "САЛОН ГЕРМЕТИЧЕН" : "ДВЕРЬ ОТКРЫТА")); _status.color = Muted; return; }
            string zone = !inVan ? "ВНЕ ФУРГОНА" : (doorClosed ? "САЛОН ГЕРМЕТИЧЕН" : "ДВЕРЬ ОТКРЫТА"); // Где мы и герметичен ли салон.
            string warn = (!jacketOn ? "⚠ БЕЗ КУРТКИ · " : ""); // Предупреждение о снятой куртке.
            _status.text = warn + $"HP {Mathf.CeilToInt(hp)} / 100 · {zone}"; // Формируем строку.
            _status.color = (!jacketOn || hp < 50f) ? new Color(1f, 0.55f, 0.42f) : Ink; // Красноватый оттенок при опасности.
        }

        // Обновляет индикатор кислорода на панели жизнеобеспечения (иконка, подпись, полоса).
        public void SetOxygen(float percent, bool hasBackpack, bool draining, bool filterActive, float filterCharge)
        {
            if (_oxygenText == null) return; // HUD не построен.
            if (_oxygenPanel != null && !_oxygenPanel.gameObject.activeSelf) _oxygenPanel.gameObject.SetActive(true); // Панель всегда видна.
            float p01 = Mathf.Clamp01(percent); int p = Mathf.RoundToInt(p01 * 100f); // Процент 0..100.
            _hudO2Low = hasBackpack && p <= 15; // Низкий остаток — мигание в Update.
            int o2key = p | (hasBackpack ? 128 : 0) | (draining ? 256 : 0); // v1.11: ключ состояния строки O₂.
            if (o2key == _shownO2Key) return; // Ничего не изменилось — без строк и перерисовки.
            _shownO2Key = o2key; // Запоминаем.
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

        // v1.74: обновляет индикатор заряда батареи броневика в HUD (0..100%). Кэширует процент, чтобы не перестраивать UI каждый кадр.
        public void SetVanBattery(float percent)
        {
            if (_hudBatteryText == null) return; // HUD не построен.
            float p01 = Mathf.Clamp01(percent / 100f); int p = Mathf.RoundToInt(p01 * 100f); // 0..100%.
            if (p == _shownVanBatteryPct) return; // Ничего не изменилось.
            _shownVanBatteryPct = p; // Запоминаем.
            Color c = p > 50 ? OxygenGood : (p > 20 ? OxygenMid : OxygenBad); // Цвет по уровню заряда.
            _hudBatteryText.text = $"БАТАРЕЯ БРОНЕВИКА · {p}%"; // Текст.
            _hudBatteryText.color = c; // Цвет текста.
            if (_hudBatteryFill != null) { SetBarFill(_hudBatteryFill, Mathf.Max(0.001f, p01)); _hudBatteryFill.color = c; } // Полоса.
        }

        // Обновляет шкалу RAD, подпись и компактный индикатор активного фильтра (иконка + ресурс + прогресс-бар).
        public void SetRadiation(float level01, bool hazard, bool filterActive, float filterCharge, int filterHost, float criticalThreshold)
        {
            float l = Mathf.Clamp01(level01); int p = Mathf.RoundToInt(l * 100f); // RAD 0..100%.
            // v1.11: полоса/подпись RAD обновляются только при смене процента/опасности/режима фильтра.
            int radKey = p | (hazard ? 128 : 0) | (l > criticalThreshold * 0.55f ? 256 : 0) | (l > 0.02f ? 512 : 0) | (filterActive ? 1024 : 0);
            if (radKey != _shownRadKey) // Изменилось — обновляем RAD.
            {
                _shownRadKey = radKey; // Запоминаем.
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
            }
            _hudFilterOn = filterActive; _hudFilter01 = Mathf.Clamp01(filterCharge / 100f); // Состояние фильтра для анимации.
            if (_status != null && _status.gameObject.activeSelf == filterActive) _status.gameObject.SetActive(!filterActive); // v1.39: плашка фильтра и строка статуса делят нижнюю строку.
            if (_hudFilterRoot != null) // Строка фильтра отображается только когда фильтр активирован.
            {
                if (_hudFilterRoot.gameObject.activeSelf != filterActive) _hudFilterRoot.gameObject.SetActive(filterActive); // Показ/скрытие.
                if (filterActive) // Заполняем данные (только при смене процента/места установки/цветового порога).
                {
                    int chargeInt = Mathf.RoundToInt(filterCharge); int fband = filterCharge > 30f ? 2 : (filterCharge > 10f ? 1 : 0); // Целое значение и цветовой порог.
                    int fkey = chargeInt | ((filterHost & 7) << 8) | (fband << 12); // Ключ строки фильтра.
                    if (fkey != _shownFilterKey) // Изменилось — обновляем строку фильтра.
                    {
                        _shownFilterKey = fkey; // Запоминаем.
                        string host = filterHost == 2 ? "В ШЛЕМЕ" : (filterHost == 3 ? "В РЮКЗАКЕ" : "ПРЯМОЙ"); // Где установлен.
                        Color fc = fband == 2 ? OxygenGood : (fband == 1 ? OxygenMid : OxygenBad); // Цвет по остатку ресурса.
                        if (_hudFilterText != null) { _hudFilterText.text = $"ФИЛЬТР · {chargeInt}% · {host}"; _hudFilterText.color = fc; } // Текст ресурса.
                        if (_hudFilterFill != null) { SetBarFill(_hudFilterFill, Mathf.Max(0.001f, filterCharge / 100f)); _hudFilterFill.color = fc; } // Прогресс-бар ресурса.
                    }
                }
            }
        }

        // Обновляет датчик погоды/бури: 0 — ясно (нейтральный цвет), 1 — предупреждение (мигает), 2 — буря (мигает).
        public void SetWeather(bool stormActive, bool warning, float secondsUntilStorm, float stormTimeLeft, float stormIntensity)
        {
            if (_weatherText == null || _weatherPanel == null) return; // HUD не построен.
            // v1.11: строка датчика формируется только при смене режима или целой секунды (а не каждый кадр).
            int wmode = stormActive ? 2 : (warning ? 1 : 0); int wsecs = stormActive ? Mathf.CeilToInt(Mathf.Max(0f, stormTimeLeft)) : Mathf.CeilToInt(Mathf.Max(0f, secondsUntilStorm));
            if (_shownWeatherMode == wmode && _shownWeatherSeconds == wsecs && _weatherText.text.Length > 0) return; // Ничего не изменилось.
            _shownWeatherMode = wmode; _shownWeatherSeconds = wsecs; // Запоминаем.
            // v1.39: видимость датчика управляется оверлеем TAB (инвентарь), здесь только обновляем данные.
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

        // v0.85: компактная ширина баннера бури по объёму текста (min..max) с переносом строк; высота — ContentSizeFitter.
        void UpdateStormBannerLayout()
        {
            if (_stormPanel == null || _stormText == null) return; // Не построено.
            if (_stormTextLayout == null) _stormTextLayout = _stormText.GetComponent<LayoutElement>(); if (_stormTextLayout == null) _stormTextLayout = _stormText.gameObject.AddComponent<LayoutElement>(); // v1.11: кэшированный элемент раскладки (без GetComponent каждый вызов).
            float preferred = _stormText.preferredWidth; // Ширина текста в одну строку.
            float inner = Mathf.Clamp(preferred, StormBannerMinWidth, StormBannerMaxWidth); // Компактно, но не шире лимита — длинный текст переносится.
            _stormTextLayout.preferredWidth = inner; _stormTextLayout.minWidth = 0f; _stormTextLayout.flexibleWidth = 1f; // Задаём ширину текста; высоту посчитает VerticalLayoutGroup/ContentSizeFitter.
            LayoutRebuilder.ForceRebuildLayoutImmediate(_stormPanel); // v1.11: один пересчёт только при смене текста (без Canvas.ForceUpdateCanvases ×2 каждый кадр).
        }

        // Показывает состояние планетарной бури и радиации в салоне (0% при всех закрытых шторках; активный фильтр нейтрализует радиацию).
        public void SetStormStatus(bool active, float intensity, int openWindows, int totalWindows, float radInside, bool insideVan, bool filterActive = false, float filterCharge = 0f)
        {
            if (_stormPanel == null || _stormText == null) return; // UI ещё не построен.
            bool show = active || intensity > 0.01f; // Показывать, пока буря идёт или затухает.
            if (!show) { if (_stormPanel.gameObject.activeSelf) _stormPanel.gameObject.SetActive(false); _stormUiShown = false; _stormUiKey = -1; return; } // Скрываем в спокойное время.
            int percent = Mathf.RoundToInt(Mathf.Clamp01(radInside) * 100f); // Радиация в салоне в процентах.
            bool filterWorks = filterActive && filterCharge > 0f; // Фильтр защищает, пока есть заряд.
            // v1.11: ключ состояния баннера бури — строка и layout пересобираются только при изменении (0 GC/кадр в бурю).
            int branch = insideVan ? (openWindows <= 0 ? 0 : (filterWorks ? 1 : 2)) : 3; int chargeInt = Mathf.RoundToInt(filterCharge); // Ветка текста и заряд фильтра.
            int uiKey = branch | ((openWindows & 63) << 3) | ((totalWindows & 63) << 9) | ((percent & 127) << 15) | (filterWorks ? 1 << 22 : 0) | ((chargeInt & 255) << 23); // Ключ.
            if (_stormUiShown && _stormUiKey == uiKey) return; // Ничего не изменилось.
            _stormUiShown = true; _stormUiKey = uiKey; // Запоминаем.
            if (!_stormPanel.gameObject.activeSelf) _stormPanel.gameObject.SetActive(true); // Показываем панель.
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
                _stormText.text = $"ПЛАНЕТАРНАЯ БУРЯ · укройтесь в фургоне и закройте все бронешторки ({openWindows}/{totalWindows} открыто)" + (filterWorks ? $" · фильтр: {Mathf.RoundToInt(filterCharge)}%" : ""); // Совет.
                _stormText.color = new Color(1f, 0.72f, 0.40f); // Янтарный.
            }
            UpdateStormBannerLayout(); // v0.85: компактная ширина по тексту + перенос строк, центрирование сверху сохраняется.
        }

        // Открывает/закрывает рюкзак; при открытии показывает курсор мыши и включает предпросмотр персонажа.
        public void SetInventoryOpen(bool open)
        {
            if (open && (NoteOpen || MapOpen || CraftOpen)) return; // Не открываем рюкзак поверх записки/карты/верстака.
            bool changed = InventoryOpen != open; // Реально ли меняется состояние (не играем звук при повторном вызове).
            if (open && !InventoryOpen) _selectedSlot = -1; // При новом открытии сбрасываем выбор предмета.
            InventoryOpen = open; // Состояние.
            if (!open) { EndSlotDrag(); CloseContextMenu(); } // v0.41/0.86: при закрытии рюкзака отменяем перетаскивание и закрываем контекстное меню.
            if (changed) Sfx.PlayUi(open ? SfxId.UiOpen : SfxId.UiClose, open ? 0.55f : 0.48f); // Мягкий звук открытия/закрытия рюкзака (локально).
            if (_inventoryRoot != null) _inventoryRoot.gameObject.SetActive(open); // Показ/скрытие.
            if (!open && ItemTooltipSystem.Instance != null) ItemTooltipSystem.Instance.HideImmediate(); // При закрытии рюкзака прячем тултип.
            if (_previewCamera != null) _previewCamera.enabled = open; // Камера предпросмотра персонажа работает только в рюкзаке.
            if (open) // Открыли рюкзак.
            {
                PauseMenu.EnsureRealtimePlayback(); // v1.14: полевой рюкзак — оверлей поверх живого мира; в коопе никогда не ставит Time.timeScale=0 и не глушит звук.
                ApplyCursorState(true); // v0.41: строго None + visible для кликов по ячейкам.
                if (_inventory != null) _inventory.Normalize(); // v0.83: при открытии рюкзака схлопываем разорванные неполные стаки одинаковых ресурсов.
                RefreshInventoryUI(); RefreshHotbar(); // Перерисовываем ячейки и HUD.
            }
            else // Закрыли рюкзак.
            {
                _selectedSlot = -1; // Сбрасываем выбор.
                if (!IsAnyUIOpen) ApplyCursorState(false); // v0.41: захватываем курсор только если не открыт другой UI (верстак/пауза/карта/записка).
            }
        }

        // Заполняет окно рюкзака текущим содержимым инвентаря, слотами экипировки и превью персонажа.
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
                _previewBody.SetEquipment(true, true, true, true, hasPack); // v1.38: шлем и скафандр всегда на модели; переключается только рюкзак.
                _previewBody.ApplyProfile(CharacterProfile.Current, false); // v0.26: актуальный профиль (одежда/причёска/лицо) в превью рюкзака.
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
            UpdateTabInfoPanels(); // v1.39: цель/квота и датчик атмосферы плавно появляются только при открытом инвентаре (TAB).
            UpdateAssistantAndAutoSave(); // v0.19: плавное появление/затухание подсказок ассистента и индикатора «Автосохранение...».
            UpdateVisorVisibility(); // v1.20: HUD всегда виден (шлем постоянный).
            UpdateVoiceHud(); // v1.07: иконка микрофона только в активной кооп-сессии (в одиночной игре объекта нет).
            UpdateHandbrakeHud(); // v1.10: плашка [P] Ручник в правом нижнем углу — только за рулём; цвет/мигание по состоянию ручника.
            UpdateHudAnimations(); // Пульсация HP<25%, виньетка, вспышка урона, мигание O₂ и датчика бури.
        }

        // v1.39/v1.45: плавное появление/скрытие сводки задач (цель экспедиции, квота, датчик атмосферы/бури) по удержанию Tab.
        void UpdateTabInfoPanels()
        {
            if (_tabInfoRoot == null) return; // Оверлей ещё не построен.
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f); // Независимо от таймскейла.
            bool blocked = (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) || (DeathScreen.Instance != null && DeathScreen.Instance.IsShowing) || WakeUpCutscene.BlocksGameplay || SummitFinaleCutscene.BlocksGameplay; // В паузе/катсцене/на экране гибели сводку не показываем.
            bool tabHeld = GameSettings.TabHeld() && !blocked; // v1.45: Tab — только сводка задач (пока удерживается); инвентарь открывается клавишей I.
            _hudInfoAlpha = Mathf.MoveTowards(_hudInfoAlpha, tabHeld ? 1f : 0f, dt / 0.12f); // Плавный fade 0.12 с.
            bool show = tabHeld || _hudInfoAlpha > 0.0005f;
            if (show)
            {
                if (!_tabInfoRoot.gameObject.activeSelf) _tabInfoRoot.gameObject.SetActive(true);
                bool hasObjective = !string.IsNullOrEmpty(_objectiveLastTitle);
                if (_objectiveRoot != null && _objectiveRoot.gameObject.activeSelf != hasObjective) _objectiveRoot.gameObject.SetActive(hasObjective);
                if (hasObjective && _objectiveLayoutDirty) { LayoutRebuilder.ForceRebuildLayoutImmediate(_objectiveRoot); _objectiveLayoutDirty = false; }
            }
            else if (_tabInfoRoot.gameObject.activeSelf) _tabInfoRoot.gameObject.SetActive(false);
            if (_tabInfoGroup != null) _tabInfoGroup.alpha = _hudInfoAlpha;
            if (_objectiveGroup != null) _objectiveGroup.alpha = 1f; // Прозрачностью управляет общий _tabInfoGroup.
        }

        // v1.07: индикатор голосового чата в игровом HUD. Создаётся и обновляется ТОЛЬКО при активной кооп-сессии (хост/клиент);
        // в одиночной игре объект отсутствует полностью (микрофон не захватывается, иконки нет).
        void UpdateVoiceHud()
        {
            if (!CoopNetwork.IsCoopActive) // Одиночная игра / сессия не запущена.
            {
                if (_voiceHudRoot != null) { RuntimeKit.DestroySafe(_voiceHudRoot.gameObject); _voiceHudRoot = null; _voiceHudText = null; _voiceHudMic = null; _voiceHudStem = null; _voiceHudBase = null; } // Убираем иконку.
                _voiceShownState = -1; _voicePttCacheCode = -999; // v1.11: сброс кэша строки.
                return; // В одиночной игре ничего не создаём.
            }
            if (_voiceHudRoot == null) BuildVoiceHud(); // Первое появление в кооп-сессии.
            if (_voiceHudRoot == null) return; // HUD ещё не построен.
            CoopVoiceCapture cap = CoopVoiceCapture.Local; // Локальный захват микрофона.
            bool micOk = cap != null && cap.Active; // Микрофон реально захвачен.
            bool localTx = micOk && cap.IsTransmitting; // Локальная передача голоса.
            bool remoteRx = CoopVoiceChat.AnyRemoteSpeaking; // Говорит кто-то из напарников.
            bool pttOn = GameSettings.VoicePushToTalk; // Режим PTT.
            // v1.11: состояние 0 — нет микрофона, 1 — передача PTT, 2 — передача VAD, 3 — эфир, 4 — ожидание PTT, 5 — ожидание VAD.
            int vstate = !micOk ? 0 : (localTx ? (pttOn ? 1 : 2) : (remoteRx ? 3 : (pttOn ? 4 : 5)));
            if (vstate == _voiceShownState && (vstate != 4 || _voicePttCacheCode == GameSettings.VoiceKeyCode)) return; // v1.11: без строки/перерисовки каждый кадр.
            _voiceShownState = vstate; // Запоминаем состояние.
            Color c; string label; // Цвет иконки и текст.
            if (vstate == 0) { label = "ГОЛОС · НЕТ МИКРОФОНА"; c = new Color(0.65f, 0.70f, 0.78f, 0.92f); } // Нет устройства/доступа.
            else if (vstate == 1) { label = "ГОЛОС · ПЕРЕДАЧА [PTT]"; c = new Color(0.45f, 1f, 0.62f, 1f); } // Говорим (PTT).
            else if (vstate == 2) { label = "ГОЛОС · ПЕРЕДАЧА"; c = new Color(0.45f, 1f, 0.62f, 1f); } // Говорим (VAD).
            else if (vstate == 3) { label = "ГОЛОС · ЭФИР"; c = Accent; } // Слушаем напарника.
            else if (vstate == 4) { if (_voicePttCacheCode != GameSettings.VoiceKeyCode) { _voicePttCacheCode = GameSettings.VoiceKeyCode; _voicePttLabel = "ГОЛОС · PTT [" + GameSettings.VoiceKeyLabel() + "]"; } label = _voicePttLabel; c = new Color(0.55f, 0.85f, 1f, 1f); } // Ждём нажатия PTT (строка кэширована до смены клавиши).
            else { label = "ГОЛОС · АКТИВАЦИЯ"; c = new Color(0.55f, 0.85f, 1f, 1f); } // Режим порога.
            if (_voiceHudText != null) { _voiceHudText.text = label; _voiceHudText.color = c; } // Текст.
            if (_voiceHudMic != null) _voiceHudMic.color = c; if (_voiceHudStem != null) _voiceHudStem.color = c; if (_voiceHudBase != null) _voiceHudBase.color = c; // Иконка микрофона.
        }

        // v1.07: создаёт компактную панель «ГОЛОС · …» с иконкой микрофона в правом верхнем углу (под датчиком погоды).
        void BuildVoiceHud()
        {
            Transform parent = _hudRoot != null ? (Transform)_hudRoot : transform; // Внутри HUD (v1.20: всегда виден).
            _voiceHudRoot = RuntimeKit.UiPanel("VoiceChatHud", parent, new Color(0.04f, 0.07f, 0.12f, 0.84f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -90f), new Vector2(320f, 36f)); // Панель под WeatherPanel.
            TransparentHit(_voiceHudRoot); // Не перехватывает клики.
            Color ic = new Color(0.55f, 0.85f, 1f, 1f); // Базовый цвет иконки.
            _voiceHudMic = RuntimeKit.UiPanel("MicIconCapsule", _voiceHudRoot, ic, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(21f, 2f), new Vector2(8f, 14f)).GetComponent<Image>(); // Капсула микрофона.
            _voiceHudStem = RuntimeKit.UiPanel("MicIconStem", _voiceHudRoot, ic, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(21f, -7f), new Vector2(2f, 6f)).GetComponent<Image>(); // Ножка.
            _voiceHudBase = RuntimeKit.UiPanel("MicIconBase", _voiceHudRoot, ic, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(21f, -11f), new Vector2(12f, 2f)).GetComponent<Image>(); // Основание.
            if (_voiceHudMic != null) _voiceHudMic.raycastTarget = false; if (_voiceHudStem != null) _voiceHudStem.raycastTarget = false; if (_voiceHudBase != null) _voiceHudBase.raycastTarget = false; // Не кликабельны.
            _voiceHudText = RuntimeKit.UiText("VoiceChatText", _voiceHudRoot, "ГОЛОС", _font, 13, ic, TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(38f, 0f), new Vector2(-10f, 0f)); // Текст состояния.
            if (_voiceHudText != null) _voiceHudText.raycastTarget = false; // Не кликабелен.
        }

        // v1.20: шлем всегда надет; HUD (и 2D-оверлей визора) больше не скрывается и не переключается по шлему — HUD виден всегда.
        void UpdateVisorVisibility()
        {
            if (_hudRoot == null) return; // HUD не построен.
            if (!_hudRoot.gameObject.activeSelf) _hudRoot.gameObject.SetActive(true); // HUD всегда активен.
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
            if (_weatherPanel != null && _weatherPanel.gameObject.activeInHierarchy) // Датчик виден (в оверлее TAB).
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
