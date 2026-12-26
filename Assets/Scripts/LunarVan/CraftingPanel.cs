using System.Collections.Generic; // List.
using UnityEngine; // Unity API.
using UnityEngine.UI; // Canvas, Text, Image, Button.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Модальное окно верстака: вкладка «КРАФТ» с полным каталогом рецептов (иконка, название, польза,
    /// ингредиенты с иконками и количеством «есть/нужно», зелёный/красный) и панель выбранного рецепта с кнопкой «СКРАФТИТЬ»,
    /// а также вкладка «РАЗБОР» (v0.48) — список предметов из инвентаря, доступных для утилизации, с иконками и количеством
    /// возвращаемых базовых материалов, подсказками ItemTooltipSystem и кнопкой «РАЗОБРАТЬ».
    /// Строится кодом на отдельном Canvas (sortingOrder 150) поверх HUD.
    /// </summary>
    public class CraftingPanel : MonoBehaviour
    {
        // --- Палитра в стиле лунной экспедиции ---
        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f, 1f); // Основной текст.
        static readonly Color Muted = new Color(0.70f, 0.75f, 0.82f, 1f); // Второстепенный текст.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f, 1f); // Оранжевый акцент.
        static readonly Color Cyan = new Color(0.42f, 0.86f, 1f, 1f); // Бирюзовый акцент терминала.
        static readonly Color PanelSolid = new Color(0.045f, 0.075f, 0.13f, 0.985f); // Фон панели.
        static readonly Color PaneBg = new Color(0.07f, 0.11f, 0.18f, 0.96f); // Фон правой панели.
        static readonly Color SlotBg = new Color(0.10f, 0.15f, 0.22f, 0.95f); // Фон карточки/строки.
        static readonly Color SlotSel = new Color(0.20f, 0.34f, 0.50f, 1f); // Выбранная карточка.
        static readonly Color SlotBlocked = new Color(0.13f, 0.10f, 0.11f, 0.95f); // Фон заблокированной карточки разбора.
        static readonly Color Green = new Color(0.55f, 0.95f, 0.60f, 1f); // Хватает ресурсов.
        static readonly Color Red = new Color(1f, 0.45f, 0.42f, 1f); // Не хватает ресурсов / запрет.
        static readonly Color TabActive = new Color(0.30f, 0.24f, 0.16f, 1f); // Активная вкладка.
        static readonly Color TabIdle = new Color(0.09f, 0.13f, 0.20f, 0.96f); // Неактивная вкладка.

        const float PanelW = 1680f, PanelH = 960f; // Размер модальной панели (референс 1920×1080).
        const float CatalogX = 36f, CatalogY = 156f, CatalogW = 1010f, CatalogH = 742f; // Область каталога/разбора.
        const float DetailX = 1062f, DetailY = 156f, DetailW = 582f, DetailH = 742f; // Область выбранного рецепта/предмета.
        const int MaxIng = 4; // Максимум ингредиентов в карточке/панели (и материалов возврата в разборе).
        const int MaxSalvageCards = 16; // Пул карточек вкладки «Разбор» (2 столбца × 8 строк).
        const float SalvageCardW = 490f, SalvageCardH = 76f, SalvageGapX = 6f, SalvageGapY = 4f, SalvageTop = 92f; // Геометрия списка разбора.

        Font _font; // Шрифт BoldPixels.
        CraftingSystem _system; // Логика крафта.
        Canvas _canvas; // Свой Canvas.
        RectTransform _root, _panel; // Затемнение и панель.
        RectTransform _catalogRoot, _workspaceRoot, _detailRoot; // Контейнеры вкладок и правой панели («_workspaceRoot» — вкладка «Разбор»).
        Image _tabCatalogBg, _tabWorkBg; // Фоны вкладок.
        Text _tabCatalogLabel, _tabWorkLabel; // Подписи вкладок («КРАФТ» / «РАЗБОР»).
        Text _invSummary, _wsTitle, _salvageEmpty, _catalogCount; // Тексты каталога/разбора/запасов.
        bool _catalogTab = true; // Активна ли вкладка «КРАФТ» (по умолчанию — да; при каждом открытии верстака — «Крафт»).

        // --- Карточки каталога ---
        class CardView
        {
            public CraftingRecipe Recipe; // Рецепт карточки.
            public RectTransform Root; // Корень карточки.
            public Image Bg, Icon; // Фон и иконка результата.
            public Text Name, Desc, Owned; // Название, польза, «в рюкзаке».
            public Image[] IngIcons = new Image[MaxIng]; // Иконки ингредиентов.
            public Text[] IngCounts = new Text[MaxIng]; // Количество «есть/нужно».
            public UiTooltipTrigger Tooltip; // v0.19: всплывающее описание рецепта/предмета при наведении.
        }
        readonly List<CardView> _cards = new List<CardView>(); // Все карточки рецептов.

        // --- Карточки разбора (v0.48) ---
        class SalvageCardView
        {
            public RectTransform Root; // Корень карточки.
            public Image Bg, Icon; // Фон и иконка предмета.
            public Text Name, Desc, Count; // Название, категория/причина, «в рюкзаке: N».
            public Image[] OutIcons = new Image[MaxIng]; // Иконки возвращаемых материалов.
            public Text[] OutCounts = new Text[MaxIng]; // Количество «×N».
            public UiTooltipTrigger ItemTip; // Тултип предмета (зона иконки/названия/описания).
            public UiTooltipTrigger[] OutTips = new UiTooltipTrigger[MaxIng]; // Тултипы материалов возврата.
        }
        readonly List<SalvageCardView> _salvageCards = new List<SalvageCardView>(); // Пул карточек разбора.
        readonly List<SalvageEntry> _salvageEntries = new List<SalvageEntry>(); // Показанные сейчас строки разбора.

        // --- Правая панель выбранного рецепта/предмета разбора ---
        Image _dIcon; // Большая иконка.
        UiTooltipTrigger _detailTooltip; // v0.19: тултип большой иконки выбранного рецепта/предмета.
        Text _dName, _dTier, _dDesc, _dResult, _dOwned, _dStatus, _dProgressLabel; // Тексты.
        Text _dReqLabel, _dResultLabel; // Заголовки блоков («ТРЕБУЕТСЯ:»/«ПОЛУЧИТЕ ПРИ РАЗБОРЕ:», «РЕЗУЛЬТАТ:»/«ПОСЛЕ РАЗБОРА:»).
        readonly RectTransform[] _dRows = new RectTransform[MaxIng]; // Строки ингредиентов/материалов возврата.
        readonly Image[] _dIngIcons = new Image[MaxIng]; // Иконки ингредиентов/материалов.
        readonly Text[] _dIngNames = new Text[MaxIng]; // Названия ингредиентов/материалов.
        readonly Text[] _dIngCounts = new Text[MaxIng]; // Количество «есть/нужно» / «×N».
        Button _craftButton; // Кнопка «СКРАФТИТЬ» / «РАЗОБРАТЬ».
        Text _craftButtonLabel; // Подпись кнопки (меняем цвет при недоступности).
        Image _progressFill; // Полоса прогресса сборки.

        public bool IsOpen { get; private set; } // Открыто ли окно.
        public bool CatalogTabActive => _catalogTab; // Какая вкладка активна (для тестов): true — «Крафт», false — «Разбор».

        // Строит Canvas и всё модальное окно. Вызывается один раз из CraftingSystem.
        public void Build(CraftingSystem system)
        {
            _system = system; // Логика.
            _font = RuntimeKit.UiFont(); // Пиксельный шрифт проекта.
            GameObject canvasGo = new GameObject("CraftingCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Canvas окна.
            canvasGo.transform.SetParent(transform, false); // Дочерний объект.
            _canvas = canvasGo.GetComponent<Canvas>(); // Компонент.
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 150; // Поверх HUD, под паузой (300).
            CanvasScaler sc = canvasGo.GetComponent<CanvasScaler>(); // Масштабирование.
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // Как у основного UI.
            _root = RuntimeKit.UiPanel("CraftingRoot", canvasGo.transform, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение на весь экран.
            _root.GetComponent<Image>().raycastTarget = true; // Перехватываем клики, пока окно открыто.
            _panel = RuntimeKit.UiPanel("Panel", _root, PanelSolid, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(PanelW, PanelH)); // Центральная панель.
            P("TopLine", _panel, Accent, 0f, 0f, PanelW, 5f); // Оранжевая линия сверху.
            P("TopGlow", _panel, new Color(0.25f, 0.75f, 0.92f, 0.55f), 0f, 5f, PanelW, 2f); // Тонкая бирюзовая линия.
            // Заголовок и подзаголовок.
            T("Title", _panel, "ВЕРСТАК · КРАФТ-ТЕРМИНАЛ", 30, Accent, TextAnchor.UpperLeft, 36f, 18f, 720f, 40f, true);
            // Вкладки: «КРАФТ» (по умолчанию) и «РАЗБОР» (v0.48: заменила бесполезный «Рабочий стол»).
            Button tabCatalog = UiWidgets.MakeButton(_panel, "КРАФТ", 36f, 96f, 230f, 46f, () => SetCatalogTab(true), 19); // Главная вкладка-каталог.
            _tabCatalogBg = tabCatalog.GetComponent<Image>(); _tabCatalogLabel = tabCatalog.GetComponentInChildren<Text>(); // Фон и подпись вкладки каталога.
            Button tabWork = UiWidgets.MakeButton(_panel, "РАЗБОР", 282f, 96f, 260f, 46f, () => SetCatalogTab(false), 19); // v0.48: вкладка разбора/утилизации.
            _tabWorkBg = tabWork.GetComponent<Image>(); _tabWorkLabel = tabWork.GetComponentInChildren<Text>(); // Фон и подпись второй вкладки.
            _catalogCount = T("CatalogCount", _panel, "", 15, Cyan, TextAnchor.MiddleLeft, 566f, 96f, 720f, 46f); // Счётчик рецептов/разбора.
            _catalogRoot = C("CatalogRoot", _panel, CatalogX, CatalogY, CatalogW, CatalogH); // Контейнер каталога.
            _workspaceRoot = C("SalvageRoot", _panel, CatalogX, CatalogY, CatalogW, CatalogH); // Контейнер вкладки «Разбор».
            _detailRoot = C("DetailRoot", _panel, DetailX, DetailY, DetailW, DetailH); // Контейнер выбранного рецепта/предмета.
            Button closeBtn = UiWidgets.MakeButton(_panel, "ЗАКРЫТЬ", 1470f, 906f, 174f, 38f, () => _system.Close(), 16); // Кнопка закрытия.
            if (closeBtn != null) { RectTransform crt = closeBtn.GetComponent<RectTransform>(); crt.anchoredPosition = new Vector2(1470f, -906f); crt.sizeDelta = new Vector2(174f, 38f); } // Точная позиция внизу справа.
            BuildWorkspace(); // v0.48: вкладка «Разбор» (утилизация предметов и техно-хлама).
            BuildDetail(); // Правая панель выбранного рецепта/предмета разбора.
            BuildCatalog(); // Карточки всех рецептов.
            _root.gameObject.SetActive(false); // Изначально окно закрыто.
            IsOpen = false; // Флаг.
        }

        // Показывает окно (вызывается из CraftingSystem.Open). v0.48: при открытии всегда активна вкладка «Крафт».
        public void Show()
        {
            _catalogTab = true; // Список рецептов виден сразу при открытии верстака.
            IsOpen = true; // Флаг.
            if (_root != null) _root.gameObject.SetActive(true); // Включаем.
            if (_canvas != null) _canvas.enabled = true; // Canvas активен.
            RefreshUI(); // Обновляем данные.
        }

        // Скрывает окно (вызывается из CraftingSystem.Close/ForceClose).
        public void Hide()
        {
            IsOpen = false; // Флаг.
            if (ItemTooltipSystem.Instance != null) ItemTooltipSystem.Instance.HideImmediate(); // v0.19: при закрытии верстака прячем тултип.
            if (_root != null) _root.gameObject.SetActive(false); // Выключаем.
        }

        // Переключает вкладки: true — «Крафт» (каталог рецептов), false — «Разбор» (утилизация предметов).
        public void SetCatalogTab(bool catalog)
        {
            _catalogTab = catalog; // Запоминаем.
            if (!_catalogTab && _system != null) _system.EnsureSalvageSelection(null); // Актуализируем выбор в списке разбора.
            RefreshUI(); // Перерисовываем.
        }

        // Создаёт контейнер без фона (не перехватывает клики).
        RectTransform C(string name, Transform parent, float x, float y, float w, float h)
        {
            RectTransform rt = RuntimeKit.UiPanel(name, parent, new Color(0f, 0f, 0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(w, h)); // Панель-контейнер.
            rt.GetComponent<Image>().raycastTarget = false; // Не мешает кликам.
            return rt; // Готово.
        }

        // Панель с фоном в координатах от левого верхнего угла родителя (x вправо, y вниз).
        RectTransform P(string name, Transform parent, Color color, float x, float y, float w, float h)
        {
            return RuntimeKit.UiPanel(name, parent, color, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(w, h)); // Стандартная панель.
        }

        // Текст в координатах от левого верхнего угла родителя.
        Text T(string name, Transform parent, string content, int size, Color color, TextAnchor anchor, float x, float y, float w, float h, bool shadow = false)
        {
            return RuntimeKit.UiText(name, parent, content, _font, size, color, anchor, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y - h), new Vector2(x + w, -y), shadow); // Текст.
        }

        // Иконка предмета (без фона) в координатах от левого верхнего угла родителя.
        Image Icon(string name, Transform parent, float x, float y, float size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image)); // Объект иконки.
            go.transform.SetParent(parent, false); // В родителя.
            RectTransform rt = go.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f); // Левый верхний угол.
            rt.anchoredPosition = new Vector2(x, -y); rt.sizeDelta = new Vector2(size, size); // Позиция и размер.
            Image img = go.GetComponent<Image>(); // Компонент Image.
            img.preserveAspect = true; img.raycastTarget = false; // Без искажений и кликов.
            return img; // Готово.
        }

        // Назначает иконку по id предмета (или скрывает, если id пуст).
        static void SetIcon(Image img, string id)
        {
            if (img == null) return; // Нет иконки.
            if (string.IsNullOrEmpty(id)) { img.enabled = false; return; } // Скрыть.
            img.sprite = RuntimeKit.IconSprite(id); img.enabled = img.sprite != null; // Спрайт из Resources/Prototype/Icons.
        }

        // Строит вкладку «Разбор» (v0.48): заголовок, подсказку, пустое состояние и пул карточек предметов инвентаря.
        void BuildWorkspace()
        {
            P("Bg", _workspaceRoot, PaneBg, 0f, 0f, CatalogW, CatalogH); // Фон.
            P("Stripe", _workspaceRoot, Accent, 0f, 0f, CatalogW, 4f); // Акцентная линия.
            _wsTitle = T("Title", _workspaceRoot, "РАЗБОР · УТИЛИЗАЦИЯ ПРЕДМЕТОВ И ТЕХНО-ХЛАМА", 22, Accent, TextAnchor.UpperLeft, 26f, 14f, 958f, 32f, true);
            T("Hint", _workspaceRoot, "Выберите предмет слева: скрафченные вещи и расходники вернут 50–70% базовых материалов, техно-хлам — сплав, проводку или кристальную пыль.", 12, Muted, TextAnchor.UpperLeft, 26f, 48f, 958f, 32f);
            _salvageEmpty = T("SalvageEmpty", _workspaceRoot, "В рюкзаке нет предметов для разбора.", 16, Muted, TextAnchor.MiddleCenter, 26f, 320f, 958f, 40f); // Пустой список.
            for (int i = 0; i < MaxSalvageCards; i++) // Пул карточек (2 столбца × 8 строк).
            {
                int col = i % 2, row = i / 2; // Позиция в сетке.
                float x = 12f + col * (SalvageCardW + SalvageGapX), y = SalvageTop + row * (SalvageCardH + SalvageGapY); // Координаты.
                SalvageCardView c = new SalvageCardView(); c.Root = P("SalvageCard_" + i, _workspaceRoot, SlotBg, x, y, SalvageCardW, SalvageCardH); // Карточка.
                c.Bg = c.Root.GetComponent<Image>(); c.Bg.raycastTarget = true; // Фон-кнопка.
                Button btn = c.Root.gameObject.AddComponent<Button>(); btn.targetGraphic = c.Bg; // Кнопка выбора предмета.
                ColorBlock cb = btn.colors; cb.normalColor = Color.white; cb.highlightedColor = new Color(1.22f, 1.26f, 1.32f, 1f); cb.pressedColor = new Color(0.82f, 0.88f, 0.96f, 1f); cb.selectedColor = Color.white; cb.fadeDuration = 0.06f; btn.colors = cb; // Цветовые состояния.
                int idx = i; btn.onClick.AddListener(() => OnSalvageCardClicked(idx)); // Клик — выбор предмета.
                c.Icon = Icon("Icon", c.Root, 10f, 8f, 44f); // Иконка предмета.
                c.Name = T("Name", c.Root, "", 15, Ink, TextAnchor.UpperLeft, 62f, 3f, 300f, 20f, true); // Название.
                c.Count = T("Count", c.Root, "", 12, Cyan, TextAnchor.UpperRight, 330f, 4f, 150f, 18f); // «в рюкзаке: N».
                c.Desc = T("Desc", c.Root, "", 11, Muted, TextAnchor.UpperLeft, 62f, 24f, 420f, 20f); // Категория/причина запрета.
                // Невидимая зона наведения на верхнюю часть карточки (иконка/название/описание) — тултип предмета через ItemTooltipSystem.
                RectTransform zone = P("InfoZone", c.Root, new Color(0f, 0f, 0f, 0f), 0f, 0f, SalvageCardW, 46f); // Зона тултипа.
                zone.GetComponent<Image>().raycastTarget = true; c.ItemTip = zone.gameObject.AddComponent<UiTooltipTrigger>(); // Триггер тултипа предмета.
                for (int k = 0; k < MaxIng; k++) // Материалы возврата: иконка + количество + тултип материала.
                {
                    float ix = 62f + k * 108f; // X чипа.
                    c.OutIcons[k] = Icon("OutIcon" + k, c.Root, ix, 50f, 22f); // Иконка материала.
                    c.OutIcons[k].raycastTarget = true; c.OutTips[k] = c.OutIcons[k].gameObject.AddComponent<UiTooltipTrigger>(); // Тултип материала при наведении.
                    c.OutCounts[k] = T("OutCount" + k, c.Root, "", 12, Ink, TextAnchor.MiddleLeft, ix + 25f, 49f, 80f, 22f); // «×N».
                }
                _salvageCards.Add(c); // В пул.
            }
        }

        // Клик по карточке разбора: выбираем предмет.
        void OnSalvageCardClicked(int index)
        {
            if (_system == null || index < 0 || index >= _salvageEntries.Count) return; // Нет записи.
            Sfx.PlayUi(SfxId.UiClick, 0.45f); // Тихий щелчок.
            _system.SelectSalvage(_salvageEntries[index].Id); // Выбор.
        }

        // Строит правую панель выбранного рецепта/предмета разбора с кнопкой «СКРАФТИТЬ»/«РАЗОБРАТЬ» и полосой прогресса.
        void BuildDetail()
        {
            P("Bg", _detailRoot, PaneBg, 0f, 0f, DetailW, DetailH); // Фон панели.
            P("Stripe", _detailRoot, Cyan, 0f, 0f, DetailW, 4f); // Бирюзовая линия.
            _dIcon = Icon("Icon", _detailRoot, 24f, 24f, 96f); // Большая иконка результата/предмета.
            _dIcon.raycastTarget = true; _detailTooltip = _dIcon.gameObject.AddComponent<UiTooltipTrigger>(); // v0.19: наведение на иконку показывает тултип.
            _dName = T("Name", _detailRoot, "", 24, Accent, TextAnchor.UpperLeft, 136f, 24f, 426f, 62f, true); // Название.
            _dName.lineSpacing = 1.0f; // Плотнее.
            _dTier = T("Tier", _detailRoot, "", 14, Muted, TextAnchor.UpperLeft, 136f, 86f, 426f, 22f); // Уровень/тип.
            _dDesc = T("Desc", _detailRoot, "", 16, Ink, TextAnchor.UpperLeft, 24f, 136f, 534f, 66f); // Польза предмета/причина запрета.
            _dDesc.lineSpacing = 1.15f; // Интервал.
            _dReqLabel = T("ReqLabel", _detailRoot, "ТРЕБУЕТСЯ:", 15, Accent, TextAnchor.UpperLeft, 24f, 210f, 534f, 22f); // Заголовок требований/возврата.
            for (int i = 0; i < MaxIng; i++) // До четырёх строк ингредиентов/материалов возврата.
            {
                RectTransform row = P("ReqRow" + i, _detailRoot, SlotBg, 24f, 238f + i * 44f, 534f, 38f); // Строка.
                _dRows[i] = row; // Запоминаем.
                _dIngIcons[i] = Icon("Icon", row, 6f, 5f, 28f); // Иконка ингредиента/материала.
                _dIngNames[i] = T("Name", row, "", 16, Ink, TextAnchor.MiddleLeft, 44f, 4f, 320f, 30f); // Название.
                _dIngCounts[i] = T("Count", row, "", 16, Ink, TextAnchor.MiddleRight, 360f, 4f, 164f, 30f); // «есть/нужно» / «×N».
            }
            _dResultLabel = T("ResultLabel", _detailRoot, "РЕЗУЛЬТАТ:", 15, Accent, TextAnchor.UpperLeft, 24f, 418f, 534f, 22f); // Заголовок результата/после разбора.
            P("ResultBg", _detailRoot, SlotBg, 24f, 444f, 534f, 66f); // Плашка результата.
            _dResult = T("Result", _detailRoot, "", 19, Ink, TextAnchor.UpperLeft, 38f, 450f, 506f, 28f); // Строка результата.
            _dOwned = T("Owned", _detailRoot, "", 14, Muted, TextAnchor.UpperLeft, 38f, 478f, 506f, 22f); // Сколько уже в рюкзаке/пометка.
            _craftButton = UiWidgets.MakeButton(_detailRoot, "СКРАФТИТЬ", 24f, 526f, 534f, 66f, OnCraftClicked, 25); // Главная кнопка сборки/разбора.
            _craftButtonLabel = _craftButton != null ? _craftButton.GetComponentInChildren<Text>() : null; // Подпись кнопки.
            _dStatus = T("Status", _detailRoot, "", 15, Ink, TextAnchor.MiddleCenter, 24f, 598f, 534f, 24f); // Статус доступности/сборки/разбора.
            RectTransform bar = P("ProgressBar", _detailRoot, new Color(0.08f, 0.11f, 0.17f, 1f), 24f, 628f, 534f, 18f); // Фон полосы прогресса.
            bar.GetComponent<Image>().raycastTarget = false; // Не перехватывает клики.
            RectTransform fill = RuntimeKit.UiPanel("Fill", bar, Accent, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Заполнение.
            _progressFill = fill.GetComponent<Image>(); // Картинка заполнения.
            _progressFill.raycastTarget = false; _progressFill.enabled = false; // Заполнение меняет ширину (anchorMax.x) и включается только во время сборки.
            _dProgressLabel = T("ProgressLabel", _detailRoot, "", 14, Muted, TextAnchor.MiddleCenter, 24f, 650f, 534f, 22f); // Подпись прогресса.
        }

        // Строит полный каталог рецептов: две группы (компоненты и снаряжение), карточки в два столбца.
        void BuildCatalog()
        {
            P("Bg", _catalogRoot, PaneBg, 0f, 0f, CatalogW, CatalogH); // Фон каталога.
            P("Stripe", _catalogRoot, Accent, 0f, 0f, CatalogW, 4f); // Акцентная линия.
            const float cardW = 498f, cardH = 100f, gap = 5f; // Размеры карточек и зазор (v0.23: компактнее — 11 рецептов).
            float y = 14f; // Текущая вертикальная позиция внутри каталога.
            AddGroup("УРОВЕНЬ 1 · КОМПОНЕНТЫ — переработка базовых лунных ресурсов", RecipeTier.Component, ref y, cardW, cardH, gap); // Компоненты.
            y += 6f; // Отступ между группами.
            AddGroup("УРОВЕНЬ 2 · СНАРЯЖЕНИЕ ЭКСПЕДИЦИИ — из ресурсов и скрафченных компонентов", RecipeTier.Equipment, ref y, cardW, cardH, gap); // Снаряжение.
        }

        // Добавляет группу карточек одного уровня в каталог.
        void AddGroup(string title, RecipeTier tier, ref float y, float cardW, float cardH, float gap)
        {
            T("Group_" + tier, _catalogRoot, title, 14, Cyan, TextAnchor.MiddleLeft, 14f, y, CatalogW - 28f, 22f); // Заголовок группы.
            y += 26f; // Отступ после заголовка.
            int col = 0; // Текущий столбец.
            List<CraftingRecipe> list = _system.RecipesOfTier(tier); // Рецепты этого уровня (в порядке sortOrder).
            for (int i = 0; i < list.Count; i++) // По рецептам.
            {
                CraftingRecipe r = list[i]; // Рецепт.
                float x = 14f + col * (cardW + gap); // X карточки.
                if (col == 0) { if (i > 0) y += cardH + gap; } // Переход на новую строку.
                AddCard(r, x, y, cardW, cardH); // Создаём карточку.
                col = (col + 1) % 2; // Второй столбец.
            }
            if (list.Count > 0) y += cardH + gap; // Сдвигаем вниз после последней строки группы.
        }

        // Создаёт одну карточку рецепта: иконка, название, польза, ингредиенты с иконками и «есть/нужно».
        void AddCard(CraftingRecipe r, float x, float y, float w, float h)
        {
            CardView c = new CardView { Recipe = r }; // Данные карточки.
            c.Root = P("Card_" + r.recipeId, _catalogRoot, SlotBg, x, y, w, h); // Фон-панель.
            c.Bg = c.Root.GetComponent<Image>(); // Картинка фона.
            c.Bg.raycastTarget = true; // Кликабельна.
            Button btn = c.Root.gameObject.AddComponent<Button>(); // Кнопка выбора рецепта.
            btn.targetGraphic = c.Bg; // Подсветка фона.
            ColorBlock cb = btn.colors; cb.normalColor = Color.white; cb.highlightedColor = new Color(1.22f, 1.26f, 1.32f, 1f); cb.pressedColor = new Color(0.82f, 0.88f, 0.96f, 1f); cb.selectedColor = Color.white; cb.fadeDuration = 0.06f; btn.colors = cb; // Цветовые состояния.
            btn.onClick.AddListener(() => { Sfx.PlayUi(SfxId.UiClick, 0.45f); _system.Select(r); }); // Клик — тихий щелчок и выбор рецепта.
            c.Tooltip = c.Root.gameObject.AddComponent<UiTooltipTrigger>(); c.Tooltip.SetItem(r.recipeId, r.displayName); // v0.19: тултип карточки/иконки рецепта.
            c.Icon = Icon("Icon", c.Root, 12f, 10f, 56f); // Иконка результата.
            c.Name = T("Name", c.Root, r.displayName, 16, Ink, TextAnchor.UpperLeft, 78f, 5f, 310f, 22f, true); // Название.
            c.Owned = T("Owned", c.Root, "", 13, Cyan, TextAnchor.UpperRight, 340f, 5f, 148f, 20f); // «в рюкзаке: N».
            c.Desc = T("Desc", c.Root, r.description, 12, Muted, TextAnchor.UpperLeft, 78f, 27f, 408f, 32f); // Польза (две строки).
            c.Desc.lineSpacing = 0.95f; // Плотнее.
            int n = Mathf.Min(MaxIng, r.ingredients != null ? r.ingredients.Length : 0); // Число ингредиентов.
            for (int i = 0; i < n; i++) // Чипы ингредиентов.
            {
                float ix = 78f + i * 100f; // X чипа.
                c.IngIcons[i] = Icon("IngIcon" + i, c.Root, ix, 64f, 24f); // Иконка ингредиента.
                c.IngCounts[i] = T("IngCount" + i, c.Root, "", 14, Ink, TextAnchor.MiddleLeft, ix + 28f, 64f, 68f, 24f); // «есть/нужно».
                SetIcon(c.IngIcons[i], r.ingredients[i].id); // Спрайт ингредиента.
            }
            _cards.Add(c); // В список.
        }

        // Клик по главной кнопке правой панели: «СКРАФТИТЬ» на вкладке «Крафт» или «РАЗОБРАТЬ» на вкладке «Разбор».
        void OnCraftClicked()
        {
            if (_system == null) return; // Нет логики.
            if (_catalogTab) _system.StartCraftSelected(); // Запускаем сборку выбранного рецепта (щелчок и звук сборки — внутри CraftingSystem).
            else _system.SalvageSelected(); // v0.48: разбираем выбранный предмет (звук разбора — внутри CraftingSystem).
        }

        // Обновляет всё окно: вкладки, запасы, карточки, правую панель, прогресс и доступность кнопки.
        public void RefreshUI()
        {
            if (_system == null || _root == null) return; // Не построено.
            if (!IsOpen) return; // Скрытое окно не перерисовываем.
            if (_tabCatalogBg != null) _tabCatalogBg.color = _catalogTab ? TabActive : TabIdle; // Активная вкладка.
            if (_tabWorkBg != null) _tabWorkBg.color = !_catalogTab ? TabActive : TabIdle; // Вторая вкладка.
            if (_catalogRoot != null) _catalogRoot.gameObject.SetActive(_catalogTab); // Показ каталога.
            if (_workspaceRoot != null) _workspaceRoot.gameObject.SetActive(!_catalogTab); // Показ разбора.
            Inventory inv = _system.Inventory; // Инвентарь.
            if (_catalogCount != null) _catalogCount.text = _catalogTab ? $"В каталоге: {_system.Recipes.Count} рецептов · доступно сейчас: {_system.CountAffordable()}" : BuildSalvageCounterText(); // Счётчик.
            if (_catalogTab) RefreshCatalogTab(inv); // Вкладка «Крафт».
            else RefreshSalvageTab(inv); // v0.48: вкладка «Разбор».
        }

        // Текст счётчика для вкладки «Разбор».
        string BuildSalvageCounterText()
        {
            int avail = 0, total = 0; for (int i = 0; i < _salvageEntries.Count; i++) { if (_salvageEntries[i].Blocked) continue; avail++; total += _salvageEntries[i].Available; } // Доступные виды/штуки.
            if (_salvageEntries.Count == 0) return "Разбор: в рюкзаке нет подходящих предметов"; // Пусто.
            return $"Разбор: доступно видов: {avail} · предметов: {total} · заблокировано: {_salvageEntries.Count - avail}"; // Сводка.
        }

        // --- Вкладка «Крафт» (каталог рецептов и правая панель выбранного рецепта) ---
        void RefreshCatalogTab(Inventory inv)
        {
            // Карточки каталога.
            for (int ci = 0; ci < _cards.Count; ci++)
            {
                CardView c = _cards[ci]; // Карточка.
                CraftingRecipe r = c.Recipe; // Рецепт.
                bool selected = _system.Selected == r; // Выбрана ли.
                if (c.Bg != null) c.Bg.color = selected ? SlotSel : SlotBg; // Подсветка выбранной.
                SetIcon(c.Icon, r.iconId); // Иконка результата.
                if (c.Owned != null) c.Owned.text = $"в рюкзаке: {inv.Count(r.recipeId)}"; // Сколько уже есть.
                if (c.Tooltip != null) c.Tooltip.SetItem(r.recipeId, r.displayName); // v0.19: актуальные данные тултипа карточки.
                int n = Mathf.Min(MaxIng, r.ingredients != null ? r.ingredients.Length : 0); // Ингредиентов.
                for (int i = 0; i < MaxIng; i++) // Все чипы.
                {
                    bool on = i < n; // Активен ли чип.
                    if (c.IngIcons[i] != null) { if (on) SetIcon(c.IngIcons[i], r.ingredients[i].id); else c.IngIcons[i].enabled = false; } // Иконка.
                    if (c.IngCounts[i] != null) // Текст «есть/нужно».
                    {
                        if (!on) { c.IngCounts[i].text = ""; continue; } // Пустой чип.
                        int have = inv.Count(r.ingredients[i].id); int need = r.ingredients[i].count; // Есть и нужно.
                        c.IngCounts[i].text = $"{have}/{need}"; // Формат 2/3.
                        c.IngCounts[i].color = have >= need ? Green : Red; // Зелёный/красный.
                    }
                }
            }
            // Правая панель выбранного рецепта.
            if (_dReqLabel != null) { _dReqLabel.text = "ТРЕБУЕТСЯ:"; _dReqLabel.color = Accent; } // Заголовок требований.
            if (_dResultLabel != null) _dResultLabel.text = "РЕЗУЛЬТАТ:"; // Заголовок результата.
            if (_dTier != null) _dTier.color = Muted; // Обычный цвет уровня.
            if (_craftButtonLabel != null) _craftButtonLabel.text = "СКРАФТИТЬ"; // Подпись кнопки.
            CraftingRecipe sel = _system.Selected; // Выбранный рецепт.
            if (sel == null) // Ничего не выбрано.
            {
                SetIcon(_dIcon, ""); if (_detailTooltip != null) _detailTooltip.SetItem(null); if (_dName != null) _dName.text = "ВЫБЕРИТЕ РЕЦЕПТ"; if (_dTier != null) _dTier.text = ""; if (_dDesc != null) _dDesc.text = "Кликните по карточке в списке слева, чтобы увидеть состав и собрать предмет."; if (_dResult != null) _dResult.text = "—"; if (_dOwned != null) _dOwned.text = ""; // Заглушки.
                for (int i = 0; i < MaxIng; i++) { if (_dRows[i] != null) _dRows[i].gameObject.SetActive(false); } // Прячем строки.
            }
            else // Рецепт выбран.
            {
                SetIcon(_dIcon, sel.iconId); if (_detailTooltip != null) _detailTooltip.SetItem(sel.recipeId, sel.displayName); if (_dName != null) _dName.text = sel.displayName; // Иконка и имя.
                if (_dTier != null) _dTier.text = sel.tier == RecipeTier.Component ? "УРОВЕНЬ 1 · КОМПОНЕНТ" : "УРОВЕНЬ 2 · СНАРЯЖЕНИЕ ЭКСПЕДИЦИИ"; // Уровень.
                if (_dDesc != null) _dDesc.text = sel.description; // Польза.
                if (_dResult != null) _dResult.text = $"×{sel.resultCount} · {sel.displayName}"; // Результат.
                if (_dOwned != null) _dOwned.text = $"В рюкзаке сейчас: {inv.Count(sel.recipeId)} шт."; // Сколько уже есть.
                int n = Mathf.Min(MaxIng, sel.ingredients != null ? sel.ingredients.Length : 0); // Ингредиентов.
                for (int i = 0; i < MaxIng; i++) // Строки требований.
                {
                    bool on = i < n; if (_dRows[i] != null) _dRows[i].gameObject.SetActive(on); // Показ строки.
                    if (!on) continue; // Не активна.
                    CraftIngredient ing = sel.ingredients[i]; // Ингредиент.
                    int have = inv.Count(ing.id); // Есть в инвентаре.
                    SetIcon(_dIngIcons[i], ing.id); // Иконка.
                    if (_dIngNames[i] != null) _dIngNames[i].text = string.IsNullOrEmpty(ing.displayName) ? ing.id : ing.displayName; // Название.
                    if (_dIngCounts[i] != null) { _dIngCounts[i].text = $"{have}/{ing.count}"; _dIngCounts[i].color = have >= ing.count ? Green : Red; } // Количество.
                }
            }
            // Кнопка, статус, прогресс.
            bool crafting = _system.CraftingInProgress; // Идёт ли сборка.
            bool affordable = sel != null && inv.CanAfford(sel); // Хватает ли ресурсов.
            bool space = sel != null && inv.HasSpaceFor(sel.recipeId, sel.resultCount, sel.resultMaxStack); // Есть ли место.
            bool canCraft = sel != null && affordable && space && !crafting; // Можно ли нажать.
            if (_craftButton != null) // Кнопка.
            {
                _craftButton.interactable = canCraft; // Доступность.
                if (_craftButtonLabel != null) _craftButtonLabel.color = canCraft ? new Color(1f, 0.93f, 0.80f) : new Color(0.62f, 0.65f, 0.70f); // Цвет подписи.
            }
            if (_dStatus != null) // Статус.
            {
                if (crafting) { CraftingRecipe cur = _system.ActiveRecipe; _dStatus.text = $"Идёт сборка: {cur.displayName}…"; _dStatus.color = Cyan; } // Идёт сборка.
                else if (sel == null) { _dStatus.text = "Рецепт не выбран"; _dStatus.color = Muted; } // Нет рецепта.
                else if (!affordable) { _dStatus.text = "Не хватает: " + MissingText(sel, inv); _dStatus.color = Red; } // Не хватает ресурсов.
                else if (!space) { _dStatus.text = "В рюкзаке нет места для результата"; _dStatus.color = Red; } // Нет места.
                else { _dStatus.text = "Ресурсов хватает — можно крафтить"; _dStatus.color = Green; } // Всё готово.
            }
            float p = _system.Progress01; // Прогресс 0..1.
            if (_progressFill != null) // Заполнение полосы: ширина = прогресс (Image без спрайта не умеет Filled, поэтому тянем якорь).
            {
                bool show = crafting && p > 0.001f; // Показывать ли заполнение.
                _progressFill.enabled = show; // В покое полоса пустая.
                if (show) // Тянем заполнение слева направо.
                {
                    RectTransform frt = _progressFill.rectTransform; // RectTransform заполнения.
                    frt.anchorMin = new Vector2(0f, 0f); frt.anchorMax = new Vector2(Mathf.Clamp01(p), 1f); frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero; // Ширина = прогресс.
                }
            }
            if (_dProgressLabel != null) _dProgressLabel.text = crafting ? $"СБОРКА… {Mathf.RoundToInt(p * 100f)}%" : (sel != null && !crafting && affordable && space ? "Готово к сборке" : ""); // Подпись прогресса.
        }

        // --- Вкладка «Разбор» (v0.48: список предметов инвентаря, материалы возврата, тултипы, «РАЗОБРАТЬ») ---
        void RefreshSalvageTab(Inventory inv)
        {
            _salvageEntries.Clear(); _salvageEntries.AddRange(_system.BuildSalvageEntries()); // Актуальный список из инвентаря.
            _system.EnsureSalvageSelection(_salvageEntries); // Держим выбор актуальным.
            if (_salvageEmpty != null) _salvageEmpty.gameObject.SetActive(_salvageEntries.Count == 0); // Пустое состояние.
            for (int i = 0; i < _salvageCards.Count; i++) // По пулу карточек.
            {
                SalvageCardView c = _salvageCards[i]; if (c == null || c.Root == null) continue; // Защита.
                bool on = i < _salvageEntries.Count; if (c.Root.gameObject.activeSelf != on) c.Root.gameObject.SetActive(on); // Показ.
                if (!on) { if (c.ItemTip != null) c.ItemTip.SetItem(null); for (int k = 0; k < MaxIng; k++) if (c.OutTips[k] != null) c.OutTips[k].SetItem(null); continue; } // Скрытая карточка.
                SalvageEntry e = _salvageEntries[i]; bool selected = _system.SelectedSalvageId == e.Id; // Запись и выбор.
                if (c.Bg != null) c.Bg.color = selected ? SlotSel : (e.Blocked ? SlotBlocked : SlotBg); // Подсветка/затемнение.
                SetIcon(c.Icon, e.Id); if (c.Name != null) c.Name.text = e.Name; if (c.Name != null) c.Name.color = e.Blocked ? new Color(0.85f, 0.70f, 0.68f, 1f) : Ink; // Иконка и название.
                if (c.Count != null) c.Count.text = $"в рюкзаке: {e.Available}"; // Количество в инвентаре.
                if (c.Desc != null) { c.Desc.text = e.Blocked ? ("НЕЛЬЗЯ РАЗОБРАТЬ · " + e.BlockReason) : e.Note; c.Desc.color = e.Blocked ? Red : Muted; } // Категория/причина.
                if (c.ItemTip != null) c.ItemTip.SetItem(e.Id, e.Name); // Тултип предмета.
                for (int k = 0; k < MaxIng; k++) // Материалы возврата.
                {
                    bool has = !e.Blocked && e.Outputs != null && k < e.Outputs.Count; // Есть ли материал.
                    if (c.OutIcons[k] != null) { if (has) SetIcon(c.OutIcons[k], e.Outputs[k].Id); else c.OutIcons[k].enabled = false; } // Иконка.
                    if (c.OutCounts[k] != null) c.OutCounts[k].text = has ? $"×{e.Outputs[k].Count}" : (e.Blocked && k == 0 ? "—" : ""); // Количество.
                    if (c.OutTips[k] != null) c.OutTips[k].SetItem(has ? e.Outputs[k].Id : null, has ? e.Outputs[k].Name : null); // Тултип материала.
                }
            }
            // Правая панель выбранного для разбора предмета.
            if (_dReqLabel != null) { _dReqLabel.text = "ПОЛУЧИТЕ ПРИ РАЗБОРЕ:"; _dReqLabel.color = Accent; } // Заголовок возврата.
            if (_dResultLabel != null) _dResultLabel.text = "ПОСЛЕ РАЗБОРА:"; // Заголовок результата.
            if (_craftButtonLabel != null) _craftButtonLabel.text = "РАЗОБРАТЬ"; // Подпись кнопки.
            if (_progressFill != null) _progressFill.enabled = false; // Полоса прогресса сборки в разборе не нужна.
            if (_dProgressLabel != null) _dProgressLabel.text = ""; // Подпись прогресса пустая.
            SalvageEntry se = null; for (int i = 0; i < _salvageEntries.Count; i++) if (_salvageEntries[i].Id == _system.SelectedSalvageId) { se = _salvageEntries[i]; break; } // Выбранный предмет.
            bool crafting = _system.CraftingInProgress; // Идёт ли сборка.
            bool canSalvage = false; string reason = ""; // Доступность кнопки и причина.
            if (se == null) // Ничего не выбрано.
            {
                SetIcon(_dIcon, ""); if (_detailTooltip != null) _detailTooltip.SetItem(null); if (_dName != null) _dName.text = "ВЫБЕРИТЕ ПРЕДМЕТ"; if (_dTier != null) { _dTier.text = "РАЗБОР · УТИЛИЗАЦИЯ"; _dTier.color = Muted; } if (_dDesc != null) _dDesc.text = "Кликните по предмету в списке слева — верстак покажет материалы, которые вернутся после разбора."; // Заглушки.
                for (int i = 0; i < MaxIng; i++) if (_dRows[i] != null) _dRows[i].gameObject.SetActive(false); // Прячем строки.
                if (_dResult != null) _dResult.text = "—"; if (_dOwned != null) _dOwned.text = ""; // Пусто.
                if (_dStatus != null) { _dStatus.text = "Предмет не выбран"; _dStatus.color = Muted; } // Статус.
                reason = "Предмет не выбран"; // Причина.
            }
            else // Предмет выбран.
            {
                canSalvage = _system.CanSalvageSelected(out reason); // Проверяем доступность (заблокирован/занято/нет места).
                if (_dReqLabel != null) { _dReqLabel.text = se.Blocked ? "РАЗБОР НЕВОЗМОЖЕН:" : "ПОЛУЧИТЕ ПРИ РАЗБОРЕ:"; _dReqLabel.color = se.Blocked ? Red : Accent; } // Заголовок блока возврата/запрета.
                SetIcon(_dIcon, se.Id); if (_detailTooltip != null) _detailTooltip.SetItem(se.Id, se.Name); if (_dName != null) _dName.text = se.Name; // Иконка/имя/тултип.
                if (_dTier != null) { _dTier.text = se.Blocked ? "РАЗБОР · НЕДОСТУПНО" : "РАЗБОР · ВОЗВРАТ 50–70% БАЗОВЫХ МАТЕРИАЛОВ"; _dTier.color = se.Blocked ? Red : Muted; } // Тип.
                if (_dDesc != null) _dDesc.text = se.Blocked ? ("Разбор запрещён: " + se.BlockReason + ". Это критически важный предмет для прохождения.") : ItemTooltipDatabase.Get(se.Id).Description; // Описание/причина запрета.
                if (_dResult != null) _dResult.text = $"−1 × {se.Name}"; // Что уйдёт из инвентаря.
                if (_dOwned != null) _dOwned.text = $"В рюкзаке: {se.Available} шт. · {se.Note}"; // Количество и категория.
                int n = se.Blocked ? 0 : Mathf.Min(MaxIng, se.Outputs != null ? se.Outputs.Count : 0); // Материалов возврата.
                for (int i = 0; i < MaxIng; i++) // Строки материалов возврата.
                {
                    bool on = i < n; if (_dRows[i] != null) _dRows[i].gameObject.SetActive(on); // Показ строки.
                    if (!on) continue; // Не активна.
                    SalvageOutput o = se.Outputs[i]; // Материал.
                    SetIcon(_dIngIcons[i], o.Id); // Иконка.
                    if (_dIngNames[i] != null) _dIngNames[i].text = o.Name; // Название.
                    if (_dIngCounts[i] != null) { _dIngCounts[i].text = $"×{o.Count}"; _dIngCounts[i].color = Green; } // Количество.
                }
                if (_dStatus != null) // Статус.
                {
                    if (se.Blocked) { _dStatus.text = se.BlockReason; _dStatus.color = Red; } // Запрет.
                    else if (crafting) { CraftingRecipe cur = _system.ActiveRecipe; _dStatus.text = $"Верстак занят сборкой: {cur.displayName}…"; _dStatus.color = Cyan; } // Занято сборкой.
                    else if (!canSalvage) { _dStatus.text = string.IsNullOrEmpty(reason) ? "Разбор недоступен" : reason; _dStatus.color = Red; } // Причина отказа.
                    else { _dStatus.text = "Можно разобрать: " + SalvageOutputsText(se.Outputs); _dStatus.color = Green; } // Готово.
                }
            }
            if (_craftButton != null) // Кнопка «РАЗОБРАТЬ».
            {
                _craftButton.interactable = se != null && canSalvage; // Доступность.
                if (_craftButtonLabel != null) _craftButtonLabel.color = _craftButton.interactable ? new Color(1f, 0.93f, 0.80f) : new Color(0.62f, 0.65f, 0.70f); // Цвет подписи.
            }
        }

        // Строка «Материал ×N, ...» для статуса разбора.
        static string SalvageOutputsText(List<SalvageOutput> outputs)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(); // Строка.
            if (outputs != null) for (int i = 0; i < outputs.Count; i++) { if (outputs[i] == null) continue; if (sb.Length > 0) sb.Append(", "); sb.Append(outputs[i].Name).Append(" ×").Append(outputs[i].Count); } // Состав возврата.
            return sb.Length > 0 ? sb.ToString() : "—"; // Итог.
        }

        // Формирует строку «Не хватает: ...» для выбранного рецепта.
        static string MissingText(CraftingRecipe sel, Inventory inv)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(); // Сборка строки.
            if (sel.ingredients != null) // По ингредиентам.
            {
                for (int i = 0; i < sel.ingredients.Length; i++) // Каждый.
                {
                    CraftIngredient ing = sel.ingredients[i]; int have = inv.Count(ing.id); // Есть.
                    if (have >= ing.count) continue; // Хватает.
                    if (sb.Length > 0) sb.Append(", "); // Разделитель.
                    string nm = string.IsNullOrEmpty(ing.displayName) ? ing.id : ing.displayName; // Имя.
                    sb.Append(nm).Append(" ").Append(have).Append("/").Append(ing.count); // «Металлолом 1/3».
                }
            }
            return sb.Length > 0 ? sb.ToString() : "—"; // Результат.
        }

        // --- Публичные диагностические доступы (для тестов и отладки) ---
        public int CardCount => _cards.Count; // Число карточек в каталоге.
        public CraftingRecipe CardRecipe(int i) => i >= 0 && i < _cards.Count ? _cards[i].Recipe : null; // Рецепт карточки.
        public string CardName(int i) => CardRecipe(i) != null ? _cards[i].Name.text : null; // Название в карточке.
        public string CardDesc(int i) => CardRecipe(i) != null ? _cards[i].Desc.text : null; // Польза в карточке.
        public bool CardIconReady(int i) => i >= 0 && i < _cards.Count && _cards[i].Icon != null && _cards[i].Icon.enabled && _cards[i].Icon.sprite != null; // Иконка результата загружена.
        public string CardIngredientText(int i, int ing) => i >= 0 && i < _cards.Count && ing >= 0 && ing < MaxIng && _cards[i].IngCounts[ing] != null ? _cards[i].IngCounts[ing].text : null; // «есть/нужно».
        public Color CardIngredientColor(int i, int ing) => i >= 0 && i < _cards.Count && ing >= 0 && ing < MaxIng && _cards[i].IngCounts[ing] != null ? _cards[i].IngCounts[ing].color : Color.clear; // Зелёный/красный.
        public Color CardBackground(int i) => i >= 0 && i < _cards.Count && _cards[i].Bg != null ? _cards[i].Bg.color : Color.clear; // Фон карточки (подсветка выбранной).
        public bool CatalogVisible => _catalogRoot != null && _catalogRoot.gameObject.activeSelf; // Виден ли каталог.
        public bool WorkspaceVisible => _workspaceRoot != null && _workspaceRoot.gameObject.activeSelf; // Совместимость: видна ли вкладка «Разбор».
        public bool SalvageVisible => WorkspaceVisible; // v0.48: видна ли вкладка «Разбор».
        public bool SalvageTabActive => !_catalogTab; // v0.48: активна ли вкладка «Разбор».
        public Color TabCatalogColor => _tabCatalogBg != null ? _tabCatalogBg.color : Color.clear; // Цвет вкладки каталога.
        public string CatalogTabLabel => _tabCatalogLabel != null ? _tabCatalogLabel.text : ""; // Подпись вкладки «КРАФТ».
        public string SalvageTabLabel => _tabWorkLabel != null ? _tabWorkLabel.text : ""; // Подпись вкладки «РАЗБОР».
        public Button CraftButton => _craftButton; // Кнопка «СКРАФТИТЬ»/«РАЗОБРАТЬ».
        public string CraftButtonText => _craftButtonLabel != null ? _craftButtonLabel.text : ""; // Подпись главной кнопки.
        public Button CatalogTabButton => _tabCatalogBg != null ? _tabCatalogBg.GetComponent<Button>() : null; // Кнопка-вкладка «КРАФТ».
        public Button SalvageTabButton => _tabWorkBg != null ? _tabWorkBg.GetComponent<Button>() : null; // v0.48: кнопка-вкладка «РАЗБОР».
        public string StatusText => _dStatus != null ? _dStatus.text : ""; // Статус выбранного рецепта/предмета разбора.
        public Color StatusColor => _dStatus != null ? _dStatus.color : Color.clear; // Цвет статуса.
        public string ProgressText => _dProgressLabel != null ? _dProgressLabel.text : ""; // Подпись прогресса сборки.
        public float ProgressFill => _progressFill != null && _progressFill.enabled ? _progressFill.rectTransform.anchorMax.x : 0f; // Заполнение полосы прогресса (0..1).
        public string DetailName => _dName != null ? _dName.text : ""; // Имя выбранного рецепта/предмета на правой панели.
        public bool DetailIconReady => _dIcon != null && _dIcon.enabled && _dIcon.sprite != null; // Иконка на правой панели.
        public string DetailIngredientText(int ing) => ing >= 0 && ing < MaxIng && _dRows[ing] != null && _dRows[ing].gameObject.activeSelf && _dIngCounts[ing] != null ? _dIngCounts[ing].text : null; // «есть/нужно»/«×N» на правой панели.
        public Color DetailIngredientColor(int ing) => ing >= 0 && ing < MaxIng && _dIngCounts[ing] != null ? _dIngCounts[ing].color : Color.clear; // Цвет на правой панели.
        public string DetailResultText => _dResult != null ? _dResult.text : ""; // Строка результата/после разбора.
        public string DetailReqLabel => _dReqLabel != null ? _dReqLabel.text : ""; // Заголовок блока требований/возврата.
        public UiTooltipTrigger CardTooltip(int i) => i >= 0 && i < _cards.Count ? _cards[i].Tooltip : null; // v0.19: тултип карточки рецепта (для тестов/отладки).
        public UiTooltipTrigger DetailTooltip => _detailTooltip; // v0.19: тултип большой иконки выбранного рецепта/предмета.

        // --- v0.48: диагностические доступы вкладки «Разбор» ---
        public int SalvageCardCount => _salvageEntries.Count; // Сколько предметов показано в списке разбора.
        public SalvageEntry SalvageEntryAt(int i) => i >= 0 && i < _salvageEntries.Count ? _salvageEntries[i] : null; // Запись списка разбора.
        public bool SalvageIconReady(int i) => i >= 0 && i < _salvageCards.Count && i < _salvageEntries.Count && _salvageCards[i].Icon != null && _salvageCards[i].Icon.enabled && _salvageCards[i].Icon.sprite != null; // Иконка предмета загружена.
        public string SalvageCardName(int i) => i >= 0 && i < _salvageEntries.Count && i < _salvageCards.Count && _salvageCards[i].Name != null ? _salvageCards[i].Name.text : null; // Название в карточке разбора.
        public string SalvageCardDesc(int i) => i >= 0 && i < _salvageEntries.Count && i < _salvageCards.Count && _salvageCards[i].Desc != null ? _salvageCards[i].Desc.text : null; // Категория/причина.
        public string SalvageCardCountText(int i) => i >= 0 && i < _salvageEntries.Count && i < _salvageCards.Count && _salvageCards[i].Count != null ? _salvageCards[i].Count.text : null; // «в рюкзаке: N».
        public bool SalvageOutputVisible(int i, int k) => i >= 0 && i < _salvageEntries.Count && k >= 0 && k < MaxIng && _salvageCards[i].OutIcons[k] != null && _salvageCards[i].OutIcons[k].enabled; // Виден ли материал возврата.
        public string SalvageOutputText(int i, int k) => i >= 0 && i < _salvageEntries.Count && k >= 0 && k < MaxIng && _salvageCards[i].OutCounts[k] != null ? _salvageCards[i].OutCounts[k].text : null; // «×N» в карточке.
        public bool SalvageOutputIconReady(int i, int k) => i >= 0 && i < _salvageEntries.Count && k >= 0 && k < MaxIng && _salvageCards[i].OutIcons[k] != null && _salvageCards[i].OutIcons[k].enabled && _salvageCards[i].OutIcons[k].sprite != null; // Иконка материала загружена.
        public UiTooltipTrigger SalvageItemTooltip(int i) => i >= 0 && i < _salvageCards.Count ? _salvageCards[i].ItemTip : null; // Тултип предмета в списке разбора.
        public UiTooltipTrigger SalvageOutputTooltip(int i, int k) => i >= 0 && i < _salvageCards.Count && k >= 0 && k < MaxIng ? _salvageCards[i].OutTips[k] : null; // Тултип материала возврата.
        public bool SalvageEmptyVisible => _salvageEmpty != null && _salvageEmpty.gameObject.activeSelf; // Показано ли «нет предметов для разбора».
    }
}
