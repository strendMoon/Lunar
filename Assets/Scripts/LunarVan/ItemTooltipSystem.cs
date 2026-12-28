using System.Collections.Generic; // Dictionary.
using UnityEngine; // MonoBehaviour, Canvas, RectTransform, Color.
using UnityEngine.EventSystems; // IPointerEnterHandler, IPointerExitHandler, PointerEventData.
using UnityEngine.UI; // CanvasGroup, Image, Text.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Описание предмета для всплывающего тултипа «Бортового ассистента».</summary>
    public class ItemTooltipData
    {
        public string Id; // Технический id.
        public string Name; // Название.
        public string Category; // Категория (ресурс/экипировка/компонент/инструмент).
        public string Description; // Краткое описание.
        public string Usage; // Практическое применение (подсвечивается отдельным цветом).
    }

    /// <summary>Единый справочник описаний всех предметов игры для тултипов инвентаря, экипировки и верстака.</summary>
    public static class ItemTooltipDatabase
    {
        static readonly Dictionary<string, ItemTooltipData> Items = Build(); // Таблица id → описание.

        static Dictionary<string, ItemTooltipData> Build()
        {
            Dictionary<string, ItemTooltipData> d = new Dictionary<string, ItemTooltipData>(); // Результат.
            void Add(string id, string name, string category, string description, string usage)
            {
                d[id] = new ItemTooltipData { Id = id, Name = name, Category = category, Description = description, Usage = usage }; // Запись.
            }
            // --- Базовые ресурсы ---
            Add("metal_scrap", "Металлолом", "Ресурс · металл",
                "Обломки корпуса, крепежа и старых конструкций. Базовое сырьё для верстака.",
                "Верстак: Очищенный сплав (3 шт. + Кристалл), Ремкомплект для броневика (2 шт.).");
            Add("ice", "Лёд", "Ресурс · лёд",
                "Замёрзшая вода из лунных расщелин и старых баков.",
                "Верстак: Герметик (2 шт. + Полимеры), Фильтр от радиации, Улучшенный баллон кислорода.");
            Add("planks", "Доска", "Материал · стройматериал",
                "Сухая доска для ремонта и обустройства стоянок.",
                "Хранится в рюкзаке как стройматериал для ремонта и обустройства; доски стакаются в одной ячейке (до 50 шт.).");
            Add("electronics", "Электроника", "Ресурс · компоненты",
                "Платы, датчики и разъёмы уцелевших приборов.",
                "Верстак: Энергоячейка (1 шт.), Фильтр от радиации, Сигнальный маячок.");
            Add("crystal", "Кристалл", "Ресурс · энергия",
                "Светящаяся лунная друза, накапливающая энергию.",
                "Заправка: баллон кислорода в рюкзаке (+45%: выберите кристалл → «ЗАПРАВИТЬ БАЛЛОН» или ПКМ) либо батарея броневика у энергоприёмника в салоне (E, +35%). Также нужен для Очищенного сплава, Энергоячейки и Усиленного аккумулятора.");
            Add("polymer", "Полимеры", "Ресурс · полимер",
                "Пластичные гранулы и обломки композитных деталей.",
                "Верстак: Герметик (1 шт. + Лёд).");
            // --- Экипировка ---
            Add("helmet", "Шлем скафандра", "Экипировка · голова (несъёмный)",
                "Герметичный шлем с разъёмом для фильтра вентиляции — неотъемлемая часть скафандра.",
                "Всегда надет: слот «Голова» только визуальный, шлем нельзя снять или выбросить. Вне герметичной кабины расходуется кислород баллона (заправка кристаллами).");
            Add("jacket", "Куртка скафандра", "Экипировка · куртка",
                "Защитная куртка скафандра с тепло- и радиационной защитой.",
                "Слот «Куртка»: с курткой меньше радиационный урон; снять/надеть можно в герметичной кабине.");
            Add("pants", "Штаны скафандра", "Экипировка · штаны",
                "Часть скафандра для длительных выходов на поверхность.",
                "Слот «Штаны»: входит в стартовый комплект и отображается в превью персонажа.");
            Add("shoes", "Ботинки скафандра", "Экипировка · обувь",
                "Прочные ботинки с лунным протектором.",
                "Слот «Обувь»: входит в стартовый комплект и отображается в превью персонажа.");
            Add("o2_pack", "Рюкзак с баллоном кислорода", "Экипировка · рюкзак + O₂",
                "Штатный рюкзак с баллоном дыхательной смеси на 100%.",
                "Слот «Рюкзак + O₂»: показывает заряд O₂; заправляется кристаллом (+45%). В него можно вставить Фильтр от радиации.");
            Add("oxygen_tank", "Улучшенный баллон кислорода", "Экипировка · рюкзак + O₂",
                "Увеличенный баллон для долгих выходов без броневика.",
                "Слот «Рюкзак + O₂»: заменяет штатный рюкзак и снижает расход кислорода на 25% (≈0.156%/с вместо 0.208%/с — около 10.7 минут). Крафтится на верстаке.");
            // --- Инструменты ---
            Add("scanner", "Сканер", "Инструмент · быстрый слот",
                "Ручной сканер целей и ресурсов вокруг игрока.",
                "Быстрый слот 1: ЛКМ подсвечивает ресурсы и почтоматы в радиусе 60 м на 5 секунд.");
            Add("multitool", "Мультитул", "Инструмент · быстрый слот",
                "Универсальный инструмент экспедиции (задел под ремонт и сборку).",
                "Хранится в быстром слоте 2; в текущей версии используется как элемент снаряжения и не расходуется.");
            Add("laser_cutter", "Ручной лазерный резак", "Инструмент добычи · быстрый слот",
                "Компактный лазерный резак для добычи лунных кристаллов из жил. Плавит породу лучом и откалывает осколки.",
                "Выберите в быстром слоте, наведитесь на кристаллическую жилу и удерживайте ЛКМ: искры, луч и звук работы, жила уменьшается и теряет свечение. Крафт: 2 Металлолома на верстаке.");
            Add("pickaxe", "Кирка-перфоратор", "Инструмент добычи · быстрый слот",
                "Ударный инструмент для откалывания кристаллов от жилы.",
                "Выберите в быстром слоте и удерживайте ЛКМ на кристаллической жиле: каждый замах наносит урон и откалывает осколки.");
            Add("reinforced_cutter", "Усиленный лазерный резак", "Инструмент добычи · уровень 2",
                "Форсированный лазерный резак с мощным излучателем и дополнительной энергоячейкой.",
                "Удерживайте ЛКМ на кристаллической жиле: режет в 2 раза быстрее обычного резака и выбивает в 2 раза больше осколков с одной жилы. Крафт: Очищенный сплав + Кристалл + Энергоячейка.");
            Add("minidrill", "Переносная мини-буровая установка", "Инструмент добычи · уровень 2",
                "Автономный бур на треноге с зарядом на 100%. Самостоятельно вгрызается в кристаллическую жилу.",
                "Выберите в быстром слоте, подойдите к кристаллической жиле и нажмите E — установка встанет перед жилой, начнёт вибрировать, выпускать пыль/искры и сама отколет кристаллы, пока не выработает жилу или заряд. Крафт: 2 Очищенных сплава + 2 Энергоячейки + Кристалл.");
            // --- Компоненты и снаряжение верстака ---
            Add("alloy", "Очищенный сплав", "Компонент · уровень 1",
                "Пластичный лунный сплав для корпусов, крепежа и снаряжения.",
                "Верстак: 3 Металлолома + 1 Кристалл. Нужен для Ремкомплекта, Фильтра от радиации, Усиленного аккумулятора, Маячка и Улучшенного баллона.");
            Add("wiring", "Проводка", "Материал · разбор",
                "Медные и композитные жилы, извлечённые из техно-хлама и списанных приборов.",
                "Получается на верстаке во вкладке «Разбор» из Металлолома (цикл переработки) и Электроники.");
            Add("crystal_dust", "Кристальная пыль", "Материал · разбор",
                "Мелкая светящаяся крошка, остающаяся при утилизации техно-хлама и приборов.",
                "Получается на верстаке во вкладке «Разбор» из Металлолома (цикл переработки).");
            Add("energy_cell", "Энергоячейка", "Компонент · уровень 1",
                "Компактный источник питания для приборов, маяков и батарей.",
                "Верстак: 2 Кристалла + 1 Электроника. Нужна для Усиленного аккумулятора (2 шт.) и Сигнального маячка.");
            Add("sealant", "Герметик", "Компонент · уровень 1",
                "Быстротвердеющая смесь для ремонта и защиты от радиации.",
                "Верстак: 2 Льда + 1 Полимеры. Нужен для Ремкомплекта, Фильтра от радиации и Улучшенного баллона.");
            Add("repair_kit", "Ремкомплект для броневика", "Снаряжение · уровень 2",
                "Полевой ремонт брони и ходовой: экономит время в долгой дороге.",
                "У щитка предохранителей в салоне: E с ремкомплектом в рюкзаке мгновенно сбрасывает сбой электроники (альтернатива удержанию E 1.2 с).");
            Add("rad_filter", "Фильтр от радиации", "Снаряжение · уровень 2",
                "Сменный фильтр вентиляции: нейтрализует радиацию в бурю, расходуя ресурс.",
                "ПКМ / «ИСПОЛЬЗОВАТЬ ФИЛЬТР» — активировать напрямую (заряд 100%), либо вставить в слот «Голова» или «Рюкзак + O₂». Защищает от RAD в бурю, расходуя заряд.");
            Add("power_battery", "Усиленный аккумулятор", "Снаряжение · уровень 2",
                "Ёмкая батарея для приборов и орбитального модуля в долгой экспедиции.",
                "Крафтится на верстаке из 2 Энергоячеек, 1 Очищенного сплава и 2 Кристаллов; запасной энергорезерв экспедиции.");
            Add("beacon", "Сигнальный маячок", "Снаряжение · уровень 2",
                "Радиомаяк для отметки стоянок и подачи сигнала бедствия.",
                "Крафтится на верстаке из Энергоячейки, Электроники и Очищенного сплава; используется как маркер стоянки или сигнал в экспедиции.");
            return d; // Готово.
        }

        // Возвращает описание предмета по id (или безопасное описание-заглушку).
        public static ItemTooltipData Get(string id, string fallbackName = null)
        {
            if (!string.IsNullOrEmpty(id) && Items.TryGetValue(id, out ItemTooltipData data)) return data; // Из справочника.
            string name = !string.IsNullOrEmpty(fallbackName) ? fallbackName : (!string.IsNullOrEmpty(id) ? id : "Предмет"); // Имя-заглушка.
            return new ItemTooltipData { Id = id ?? "", Name = name, Category = "Предмет", Description = "Описание уточняется бортовым ассистентом.", Usage = "Используйте предмет в инвентаре или на верстаке." }; // Заглушка.
        }

        // Есть ли точное описание в справочнике.
        public static bool Has(string id) => !string.IsNullOrEmpty(id) && Items.ContainsKey(id);
    }

    /// <summary>Компонент-триггер наведения: вызывает единый тултип при входе/выходе курсора (IPointerEnterHandler/IPointerExitHandler).</summary>
    public class UiTooltipTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public string ItemId; // id предмета (пусто — тултип не показывается).
        public string DisplayNameFallback; // Запасное имя, если id неизвестен.
        public RectTransform TargetOverride; // Необязательная цель позиционирования (по умолчанию этот RectTransform).
        public bool IsHovered { get; private set; } // Наведён ли курсор сейчас.

        // Устанавливает предмет для тултипа.
        public void SetItem(string id, string fallbackName = null)
        {
            if (ItemId != id) { IsHovered = false; } // Сменился предмет — сбрасываем наведение.
            ItemId = id; DisplayNameFallback = fallbackName; // Запоминаем.
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (string.IsNullOrEmpty(ItemId)) return; // Пустой слот/нет предмета.
            IsHovered = true; // Наведение активно.
            if (ItemTooltipSystem.Instance != null) ItemTooltipSystem.Instance.ShowItem(ItemId, DisplayNameFallback, TargetOverride != null ? TargetOverride : transform as RectTransform, this); // Показываем тултип.
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            IsHovered = false; // Наведение снято.
            if (ItemTooltipSystem.Instance != null) ItemTooltipSystem.Instance.HideFor(this); // Прячем, если это был текущий триггер.
        }

        void OnDisable()
        {
            if (IsHovered) { IsHovered = false; if (ItemTooltipSystem.Instance != null) ItemTooltipSystem.Instance.HideFor(this); } // При закрытии окна прячем.
        }
    }

    /// <summary>
    /// Единое стилизованное UI-окно подсказки (Tooltip) в стилистике бортового ассистента лунной экспедиции.
    /// Плавно появляется/исчезает, показывает название, категорию, описание и подсвеченное практическое применение,
    /// автоматически подстраивает позицию и не уезжает за края экрана.
    /// </summary>
    public class ItemTooltipSystem : MonoBehaviour
    {
        public static ItemTooltipSystem Instance { get; private set; } // Текущий экземпляр.
        public static readonly Color UsageAccent = new Color(1f, 0.82f, 0.36f, 1f); // Подсветка практического применения.
        public static readonly Color CategoryColor = new Color(0.42f, 0.86f, 1f, 1f); // Цвет категории.
        public static readonly Color DescriptionColor = new Color(0.93f, 0.92f, 0.88f, 1f); // Цвет описания.
        public static readonly Color PanelBackgroundColor = new Color(0.055f, 0.075f, 0.115f, 0.97f); // v0.84: тёмный графитово-синий, почти непрозрачный (Alpha 0.97).
        public const float PanelWidth = 300f; // v0.84: компактная ширина тултипа 280–320 px (вместо растянутого окна).
        public const float PanelAlphaValue = 0.97f; // v0.84: Alpha подложки в диапазоне 0.96–0.98.
        public static readonly Vector2 PanelSize = new Vector2(PanelWidth, 0f); // Совместимость: ширина фиксирована, высота динамическая (ContentSizeFitter).

        // --- Публичное состояние (для тестов/отладки) ---
        public bool IsVisible => _targetAlpha > 0.5f && _panel != null && _panel.gameObject.activeSelf; // Показан ли тултип.
        public string CurrentItemId { get; private set; } = ""; // id текущего предмета.
        public string CurrentName => _name != null ? _name.text : ""; // Название.
        public string CurrentCategory => _category != null ? _category.text : ""; // Категория.
        public string CurrentDescription => _description != null ? _description.text : ""; // Описание.
        public string CurrentUsage => _usage != null ? _usage.text : ""; // Практическое применение.
        public Color UsageTextColor => _usage != null ? _usage.color : Color.clear; // Цвет применения (подсвечен).
        public float CanvasGroupAlpha => _group != null ? _group.alpha : 0f; // Плавная прозрачность.
        public RectTransform Panel => _panel; // Панель тултипа.
        public float CurrentPanelWidth => _panel != null ? _panel.rect.width : 0f; // v0.84: фактическая ширина после layout.
        public float CurrentPanelHeight => _panel != null ? _panel.rect.height : 0f; // v0.84: фактическая динамическая высота после ContentSizeFitter.
        public VerticalLayoutGroup PanelLayout => _layout; // v0.84: VerticalLayoutGroup корня тултипа (для тестов/отладки).
        public ContentSizeFitter PanelFitter => _fitter; // v0.84: ContentSizeFitter корня тултипа (Vertical = PreferredSize).
        public Vector2 LastAnchoredPosition { get; private set; } // Последняя позиция (для тестов).
        public float CanvasScaleFactor => _canvas != null ? _canvas.scaleFactor : 1f; // Масштаб Canvas для проверки границ.
        public bool LastClampedX { get; private set; } // Была ли корректировка по X.
        public bool LastClampedY { get; private set; } // Была ли корректировка по Y.

        Canvas _canvas; // Canvas тултипа (поверх UI и верстака, под паузой).
        RectTransform _panel; // Панель.
        CanvasGroup _group; // Группа прозрачности.
        Image _panelImage; // Фон.
        VerticalLayoutGroup _layout; // v0.84: вертикальная раскладка с отступами/спейсингом.
        ContentSizeFitter _fitter; // v0.84: авто-подгонка высоты под текст.
        Text _name, _category, _description, _usage; // Тексты.
        float _alpha, _targetAlpha; // Текущая/целевая прозрачность.
        UiTooltipTrigger _currentTrigger; // Текущий наведённый триггер.

        // Создаёт единственный экземпляр системы (вызывается из WorldBootstrap.Start).
        public static ItemTooltipSystem Create()
        {
            if (Instance != null) return Instance; // Уже создана.
            GameObject go = new GameObject("ItemTooltipSystem"); // Объект.
            ItemTooltipSystem system = go.AddComponent<ItemTooltipSystem>(); // Компонент.
            system.Build(); // Строим UI.
            return system; // Готово.
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; } // Один экземпляр.
            Instance = this; // Запоминаем.
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null; // Сброс.
        }

        // Строит Canvas sortingOrder 250 (выше UI 100 и верстака 150, ниже паузы 300).
        void Build()
        {
            GameObject canvasGo = new GameObject("TooltipCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Canvas.
            canvasGo.transform.SetParent(transform, false); // Дочерний объект.
            _canvas = canvasGo.GetComponent<Canvas>(); // Компонент.
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 250; // Поверх инвентаря и верстака.
            CanvasScaler sc = canvasGo.GetComponent<CanvasScaler>(); // Масштабирование.
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // Как у основного UI.
            _panel = RuntimeKit.UiPanel("TooltipPanel", canvasGo.transform, PanelBackgroundColor, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(PanelWidth, 0f)); // v0.84: ширина 300, высота НЕ фиксируется (0 + ContentSizeFitter).
            _panelImage = _panel.GetComponent<Image>(); if (_panelImage != null) { _panelImage.raycastTarget = false; _panelImage.color = PanelBackgroundColor; } // Почти непрозрачный фон, не перехватывает мышь.
            _group = _panel.gameObject.AddComponent<CanvasGroup>(); // Плавное появление.
            _group.alpha = 0f; _group.blocksRaycasts = false; _group.interactable = false; // Не мешает вводу.
            // v0.84: VerticalLayoutGroup (Padding Left=14, Right=14, Top=10, Bottom=12; Spacing=6) + ContentSizeFitter (Vertical=PreferredSize, Horizontal=Unconstrained).
            _layout = _panel.gameObject.AddComponent<VerticalLayoutGroup>(); // Вертикальная раскладка контента.
            _layout.padding = new RectOffset(14, 14, 10, 12); // Left, Right, Top, Bottom.
            _layout.spacing = 6f; // Спейсинг между блоками.
            _layout.childAlignment = TextAnchor.UpperLeft; // Прижатие к верху.
            _layout.childControlWidth = true; _layout.childControlHeight = true; // Управляем размерами детей.
            _layout.childForceExpandWidth = true; _layout.childForceExpandHeight = false; // Растягиваем по ширине, высота — по контенту.
            _layout.childScaleWidth = false; _layout.childScaleHeight = false;
            _fitter = _panel.gameObject.AddComponent<ContentSizeFitter>(); // Авто-высота корня.
            _fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained; // Ширина остаётся 300 px.
            _fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize; // Высота = preferred size контента (без пустоты снизу).
            _panel.sizeDelta = new Vector2(PanelWidth, 0f); // Высота не задаётся жёстко.
            // Тонкая рамка и акцентные линии — декоративные, вне VerticalLayoutGroup (ignoreLayout), Raycast Target = false.
            AddTooltipFrame(); // Тонкая бирюзовая рамка + оранжевый акцент.
            // Текстовые блоки: у каждого ContentSizeFitter (Vertical = PreferredSize, Horizontal = Unconstrained).
            Font font = RuntimeKit.UiFont(); // Единый пиксельный шрифт.
            MakeTooltipText("Header", "БОРТОВОЙ АССИСТЕНТ · ДАННЫЕ ПРЕДМЕТА", font, 10, CategoryColor, false); // Шапка.
            _name = MakeTooltipText("Name", "", font, 20, new Color(0.97f, 0.68f, 0.33f), true); // Название.
            _category = MakeTooltipText("Category", "", font, 12, CategoryColor, false); // Категория.
            AddTooltipDivider("Divider", 0.30f); // Тонкий разделитель.
            MakeTooltipText("DescLabel", "ОПИСАНИЕ", font, 9, new Color(0.60f, 0.68f, 0.78f, 1f), false); // Подпись описания.
            _description = MakeTooltipText("Description", "", font, 13, DescriptionColor, false); _description.lineSpacing = 1.08f; // Описание.
            MakeTooltipText("UsageLabel", "ПРАКТИЧЕСКОЕ ПРИМЕНЕНИЕ", font, 9, UsageAccent, false); // Подпись применения.
            _usage = MakeTooltipText("Usage", "", font, 13, UsageAccent, false); _usage.lineSpacing = 1.08f; // Применение (подсвечено).
            _panel.gameObject.SetActive(false); // Изначально скрыт.
        }

        // v0.84: текстовый блок тултипа с ContentSizeFitter (Vertical = PreferredSize, Horizontal = Unconstrained) — плотная авто-высота без пустот.
        Text MakeTooltipText(string name, string content, Font font, int fontSize, Color color, bool shadow)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text)); // Объект текста.
            go.transform.SetParent(_panel, false); // В панель (ребёнок VerticalLayoutGroup).
            RectTransform rt = go.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f); // Верхний левый угол — ширину/высоту задаёт VerticalLayoutGroup + ContentSizeFitter.
            rt.anchoredPosition = Vector2.zero; rt.sizeDelta = new Vector2(PanelWidth - 28f, 20f); // Стартовая ширина = внутренняя ширина панели (300 - 14 - 14), высота пересчитывается по тексту.
            Text t = go.GetComponent<Text>(); // Текст.
            t.font = font; t.fontSize = fontSize; t.color = color; t.alignment = TextAnchor.UpperLeft; t.text = content; // Стиль.
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow; t.raycastTarget = false; t.supportRichText = false; // Перенос строк, без обрезки.
            if (shadow) { Shadow sh = go.AddComponent<Shadow>(); sh.effectColor = new Color(0f, 0f, 0f, 0.75f); sh.effectDistance = new Vector2(1.5f, -1.5f); } // Лёгкая тень названия.
            ContentSizeFitter fit = go.AddComponent<ContentSizeFitter>(); // v0.84: авто-высота текстового блока.
            fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained; fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return t; // Готово.
        }

        // v0.84: декоративная линия/рамка внутри панели, не участвующая в VerticalLayoutGroup и не ловящая мышь.
        void AddTooltipOverlay(string name, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 size)
        {
            RectTransform rt = RuntimeKit.UiPanel(name, _panel, color, anchorMin, anchorMax, pivot, anchoredPos, size); // Image-панель.
            Image img = rt.GetComponent<Image>(); if (img != null) img.raycastTarget = false; // Raycast Target = false.
            LayoutElement le = rt.gameObject.AddComponent<LayoutElement>(); le.ignoreLayout = true; // Вне раскладки.
        }

        void AddTooltipFrame()
        {
            Color line = new Color(0.30f, 0.80f, 0.95f, 0.85f); // Тонкая бирюзовая рамка.
            AddTooltipOverlay("FrameTop", line, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 2f));
            AddTooltipOverlay("FrameBottom", new Color(0.30f, 0.80f, 0.95f, 0.55f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 2f));
            AddTooltipOverlay("FrameLeft", new Color(0.30f, 0.80f, 0.95f, 0.35f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(2f, 0f));
            AddTooltipOverlay("FrameRight", new Color(0.30f, 0.80f, 0.95f, 0.35f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(2f, 0f));
            AddTooltipOverlay("TopAccent", new Color(0.97f, 0.68f, 0.33f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(86f, 2f)); // Оранжевый акцент.
        }

        // v0.84: тонкий разделитель участвует в раскладке (фиксированная высота 1 px), не ловит мышь.
        void AddTooltipDivider(string name, float alpha)
        {
            RectTransform rt = RuntimeKit.UiPanel(name, _panel, new Color(0.30f, 0.80f, 0.95f, alpha), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 1f));
            Image img = rt.GetComponent<Image>(); if (img != null) img.raycastTarget = false;
            LayoutElement le = rt.gameObject.AddComponent<LayoutElement>(); le.minHeight = 1f; le.preferredHeight = 1f; le.flexibleHeight = 0f; le.flexibleWidth = 1f;
        }

        // v0.84: принудительный пересчёт раскладки/высоты после смены текста (до позиционирования и в кадре показа).
        void RebuildTooltipLayout()
        {
            if (_panel == null) return;
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(_panel);
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(_panel);
        }

        // Показывает тултип для предмета (вызывается триггером наведения или тестом).
        public void ShowItem(string itemId, string fallbackName, RectTransform target, UiTooltipTrigger trigger = null)
        {
            if (GameUI.Instance != null && GameUI.Instance.ContextMenuOpen) { HideImmediate(); return; } // v0.86: на время открытого контекстного меню ПКМ тултип скрыт.
            ItemTooltipData data = ItemTooltipDatabase.Get(itemId, fallbackName); // Описание.
            _currentTrigger = trigger; CurrentItemId = data.Id; // Текущее состояние.
            if (_name != null) _name.text = data.Name; // Название.
            if (_category != null) _category.text = data.Category; // Категория.
            if (_description != null) _description.text = data.Description; // Описание.
            if (_usage != null) { _usage.text = data.Usage; _usage.color = UsageAccent; } // Применение (подсвечено).
            if (_category != null) _category.color = CategoryColor;
            if (_description != null) _description.color = DescriptionColor;
            bool wasActive = _panel.gameObject.activeSelf; // Была ли панель активна.
            if (!wasActive) { _alpha = 0f; _group.alpha = 0f; } // Плавное появление с нуля.
            _targetAlpha = 1f; _panel.gameObject.SetActive(true); // Показываем.
            RebuildTooltipLayout(); // v0.84: пересчитываем высоту под объём текста (ContentSizeFitter) до позиционирования.
            if (target != null) PositionAt(target); // Автопозиция у цели.
            else { LastAnchoredPosition = new Vector2(40f, -40f); _panel.anchoredPosition = LastAnchoredPosition; } // Запасная позиция.
        }

        // Позиционирует тултип рядом с целью и корректирует, чтобы он не уезжал за края экрана.
        void PositionAt(RectTransform target)
        {
            Vector3[] corners = new Vector3[4]; target.GetWorldCorners(corners); // Углы цели в мире.
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(null, corners[0]); // Нижний левый угол в экранных пикселях.
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(null, corners[2]); // Верхний правый угол.
            Rect targetRect = new Rect(bl.x, bl.y, Mathf.Max(1f, tr.x - bl.x), Mathf.Max(1f, tr.y - bl.y)); // Экранный прямоугольник цели.
            Vector2 pos = ComputeAnchoredPosition(targetRect, out bool clampedX, out bool clampedY); // Считаем позицию с учётом краёв.
            LastAnchoredPosition = pos; LastClampedX = clampedX; LastClampedY = clampedY; // Диагностика.
            _panel.anchoredPosition = pos; // Применяем (pivot top-left).
        }

        // Вычисляет anchoredPosition (pivot top-left) для окна рядом с целью и гарантирует, что оно в пределах экрана.
        public Vector2 ComputeAnchoredPosition(Rect targetScreenRect, out bool clampedX, out bool clampedY)
        {
            float sf = Mathf.Max(0.0001f, _canvas != null ? _canvas.scaleFactor : 1f); // Масштаб CanvasScaler.
            float cw = Screen.width / sf; float ch = Screen.height / sf; // Размер Canvas в его единицах.
            float pw = _panel != null && _panel.rect.width > 1f ? _panel.rect.width : PanelWidth; // v0.84: фактическая ширина панели.
            float ph = _panel != null && _panel.rect.height > 1f ? _panel.rect.height : 140f; // v0.84: фактическая динамическая высота (после ContentSizeFitter).
            float txMin = targetScreenRect.xMin / sf; float txMax = targetScreenRect.xMax / sf; // X цели.
            float tyTop = (Screen.height - targetScreenRect.yMax) / sf; // Верх цели в координатах от верхнего края.
            float x = txMax + 14f; // Справа от цели.
            float y = tyTop; // Верх окна выравниваем по верху цели.
            clampedX = false; clampedY = false; // Флаги корректировки.
            if (x + pw > cw - 8f) { x = txMin - 14f - pw; clampedX = true; } // Не влезает справа — показываем слева.
            if (x < 8f) { x = 8f; clampedX = true; } // Не влезает слева — прижимаем к краю.
            if (y + ph > ch - 8f) { y = ch - ph - 8f; clampedY = true; } // Не влезает снизу — поднимаем.
            if (y < 8f) { y = 8f; clampedY = true; } // Не влезает сверху — опускаем.
            return new Vector2(x, -y); // anchoredPosition (pivot top-left, y вниз отрицательный).
        }

        // Скрывает тултип, если скрывается именно текущий триггер.
        public void HideFor(UiTooltipTrigger trigger)
        {
            if (_currentTrigger != null && trigger != null && _currentTrigger != trigger) return; // Уже наведён другой слот.
            Hide(); // Плавно скрываем.
        }

        // Плавно скрывает тултип (исчезает за ~0.1 с).
        public void Hide()
        {
            _currentTrigger = null; _targetAlpha = 0f; // Цель — прозрачность 0.
        }

        // Мгновенно скрывает тултип (при закрытии рюкзака/верстака).
        public void HideImmediate()
        {
            _currentTrigger = null; _targetAlpha = 0f; _alpha = 0f; // Сброс.
            if (_group != null) _group.alpha = 0f; // Прозрачность.
            if (_panel != null) _panel.gameObject.SetActive(false); // Прячем.
        }

        // Плавное появление/исчезновение (unscaled-время, не зависит от паузы).
        void Update()
        {
            if (_panel == null) return; // Ещё не построено.
            if (!Mathf.Approximately(_alpha, _targetAlpha)) // Анимируем прозрачность.
            {
                _alpha = Mathf.MoveTowards(_alpha, _targetAlpha, Time.unscaledDeltaTime / 0.12f); // 0.12 с.
                if (_group != null) _group.alpha = _alpha; // Применяем.
                _panel.localScale = Vector3.one * Mathf.Lerp(0.97f, 1f, _alpha); // Лёгкое «всплытие».
                if (_alpha <= 0f && _targetAlpha <= 0f) { _panel.gameObject.SetActive(false); _panel.localScale = Vector3.one; } // Полностью скрыт.
            }
            else if (_targetAlpha <= 0f && _panel.gameObject.activeSelf) // Если уже прозрачен — выключаем.
            {
                _panel.gameObject.SetActive(false); _panel.localScale = Vector3.one;
            }
        }
    }
}
