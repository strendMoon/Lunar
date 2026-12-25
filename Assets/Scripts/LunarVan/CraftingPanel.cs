using System.Collections.Generic; // List.
using UnityEngine; // Unity API.
using UnityEngine.UI; // Canvas, Text, Image, Button.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Модальное окно верстака: вкладка «СПИСОК КРАФТОВ / РЕЦЕПТЫ» с полным каталогом (иконка, название, польза,
    /// ингредиенты с иконками и количеством «есть/нужно», зелёный/красный) и панель выбранного рецепта с кнопкой «СКРАФТИТЬ».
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
        static readonly Color Green = new Color(0.55f, 0.95f, 0.60f, 1f); // Хватает ресурсов.
        static readonly Color Red = new Color(1f, 0.45f, 0.42f, 1f); // Не хватает ресурсов.
        static readonly Color TabActive = new Color(0.30f, 0.24f, 0.16f, 1f); // Активная вкладка.
        static readonly Color TabIdle = new Color(0.09f, 0.13f, 0.20f, 0.96f); // Неактивная вкладка.

        const float PanelW = 1680f, PanelH = 960f; // Размер модальной панели (референс 1920×1080).
        const float CatalogX = 36f, CatalogY = 156f, CatalogW = 1010f, CatalogH = 742f; // Область каталога.
        const float DetailX = 1062f, DetailY = 156f, DetailW = 582f, DetailH = 742f; // Область выбранного рецепта.
        const int MaxIng = 4; // Максимум ингредиентов в карточке/панели.

        Font _font; // Шрифт BoldPixels.
        CraftingSystem _system; // Логика крафта.
        Canvas _canvas; // Свой Canvas.
        RectTransform _root, _panel; // Затемнение и панель.
        RectTransform _catalogRoot, _workspaceRoot, _detailRoot; // Контейнеры вкладок и правой панели.
        Image _tabCatalogBg, _tabWorkBg; // Фоны вкладок.
        Text _invSummary, _wsBody, _wsHint, _catalogCount; // Тексты каталога/рабочего стола/запасов.
        bool _catalogTab = true; // Активна ли вкладка «СПИСОК КРАФТОВ / РЕЦЕПТЫ» (по умолчанию — да).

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

        // --- Правая панель выбранного рецепта ---
        Image _dIcon; // Большая иконка.
        UiTooltipTrigger _detailTooltip; // v0.19: тултип большой иконки выбранного рецепта.
        Text _dName, _dTier, _dDesc, _dResult, _dOwned, _dStatus, _dProgressLabel; // Тексты.
        readonly RectTransform[] _dRows = new RectTransform[MaxIng]; // Строки ингредиентов.
        readonly Image[] _dIngIcons = new Image[MaxIng]; // Иконки ингредиентов.
        readonly Text[] _dIngNames = new Text[MaxIng]; // Названия ингредиентов.
        readonly Text[] _dIngCounts = new Text[MaxIng]; // Количество «есть/нужно».
        Button _craftButton; // Кнопка «СКРАФТИТЬ».
        Text _craftButtonLabel; // Подпись кнопки (меняем цвет при недоступности).
        Image _progressFill; // Полоса прогресса сборки.

        public bool IsOpen { get; private set; } // Открыто ли окно.
        public bool CatalogTabActive => _catalogTab; // Какая вкладка активна (для тестов).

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
            T("Sub", _panel, "Лунная экспедиция · переработка ресурсов и снаряжение · рецепты ScriptableObject", 15, Muted, TextAnchor.UpperLeft, 38f, 58f, 720f, 24f);
            _invSummary = T("InvSummary", _panel, "", 14, Ink, TextAnchor.UpperRight, 700f, 20f, 944f, 56f); // Сводка запасов справа сверху.
            _invSummary.lineSpacing = 1.05f; // Плотнее.
            // Вкладки: «СПИСОК КРАФТОВ / РЕЦЕПТЫ» и «РАБОЧИЙ СТОЛ».
            Button tabCatalog = UiWidgets.MakeButton(_panel, "СПИСОК КРАФТОВ / РЕЦЕПТЫ", 36f, 96f, 380f, 46f, () => SetCatalogTab(true), 19); // Главная вкладка-каталог.
            _tabCatalogBg = tabCatalog.GetComponent<Image>(); // Фон вкладки каталога.
            Button tabWork = UiWidgets.MakeButton(_panel, "РАБОЧИЙ СТОЛ", 424f, 96f, 230f, 46f, () => SetCatalogTab(false), 19); // Вкладка рабочего стола.
            _tabWorkBg = tabWork.GetComponent<Image>(); // Фон второй вкладки.
            _catalogCount = T("CatalogCount", _panel, "", 15, Cyan, TextAnchor.MiddleLeft, 676f, 96f, 600f, 46f); // Счётчик рецептов.
            _catalogRoot = C("CatalogRoot", _panel, CatalogX, CatalogY, CatalogW, CatalogH); // Контейнер каталога.
            _workspaceRoot = C("WorkspaceRoot", _panel, CatalogX, CatalogY, CatalogW, CatalogH); // Контейнер рабочего стола.
            _detailRoot = C("DetailRoot", _panel, DetailX, DetailY, DetailW, DetailH); // Контейнер выбранного рецепта.
            T("Footer", _panel, "E / Esc — закрыть верстак · ЛКМ — выбрать рецепт · «СКРАФТИТЬ» запускает сборку", 14, Muted, TextAnchor.MiddleLeft, 36f, 912f, 1250f, 32f); // Подсказка внизу.
            Button closeBtn = UiWidgets.MakeButton(_panel, "ЗАКРЫТЬ", 1470f, 906f, 174f, 38f, () => _system.Close(), 16); // Кнопка закрытия.
            if (closeBtn != null) { RectTransform crt = closeBtn.GetComponent<RectTransform>(); crt.anchoredPosition = new Vector2(1470f, -906f); crt.sizeDelta = new Vector2(174f, 38f); } // Точная позиция внизу справа.
            BuildWorkspace(); // Вкладка «Рабочий стол».
            BuildDetail(); // Правая панель выбранного рецепта.
            BuildCatalog(); // Карточки всех рецептов.
            _root.gameObject.SetActive(false); // Изначально окно закрыто.
            IsOpen = false; // Флаг.
        }

        // Показывает окно (вызывается из CraftingSystem.Open).
        public void Show()
        {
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

        // Переключает вкладки: true — полный каталог рецептов, false — рабочий стол.
        public void SetCatalogTab(bool catalog)
        {
            _catalogTab = catalog; // Запоминаем.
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

        // Строит вкладку «Рабочий стол»: сводка по выбранному рецепту и подсказки.
        void BuildWorkspace()
        {
            P("Bg", _workspaceRoot, PaneBg, 0f, 0f, CatalogW, CatalogH); // Фон.
            P("Stripe", _workspaceRoot, Accent, 0f, 0f, CatalogW, 4f); // Акцентная линия.
            T("Title", _workspaceRoot, "РАБОЧИЙ СТОЛ ВЕРСТАКА", 26, Accent, TextAnchor.UpperLeft, 28f, 22f, 950f, 36f, true);
            T("Sub", _workspaceRoot, "Здесь собираются детали и снаряжение из ресурсов, найденных вдоль лунной трассы.", 16, Muted, TextAnchor.UpperLeft, 30f, 62f, 950f, 26f);
            _wsBody = T("Body", _workspaceRoot, "", 19, Ink, TextAnchor.UpperLeft, 30f, 108f, 950f, 420f); // Текст о выбранном рецепте и запасах.
            _wsBody.lineSpacing = 1.25f; // Читаемость.
            _wsHint = T("Hint", _workspaceRoot, "Выберите рецепт во вкладке «СПИСОК КРАФТОВ / РЕЦЕПТЫ» → нажмите «СКРАФТИТЬ».\nГотовый предмет сразу появится в рюкзаке (Tab / I).", 15, Cyan, TextAnchor.LowerLeft, 30f, 596f, 950f, 70f); // Подсказка.
        }

        // Строит правую панель выбранного рецепта с кнопкой «СКРАФТИТЬ» и полосой прогресса.
        void BuildDetail()
        {
            P("Bg", _detailRoot, PaneBg, 0f, 0f, DetailW, DetailH); // Фон панели.
            P("Stripe", _detailRoot, Cyan, 0f, 0f, DetailW, 4f); // Бирюзовая линия.
            _dIcon = Icon("Icon", _detailRoot, 24f, 24f, 96f); // Большая иконка результата.
            _dIcon.raycastTarget = true; _detailTooltip = _dIcon.gameObject.AddComponent<UiTooltipTrigger>(); // v0.19: наведение на иконку показывает тултип.
            _dName = T("Name", _detailRoot, "", 24, Accent, TextAnchor.UpperLeft, 136f, 24f, 426f, 62f, true); // Название.
            _dName.lineSpacing = 1.0f; // Плотнее.
            _dTier = T("Tier", _detailRoot, "", 14, Muted, TextAnchor.UpperLeft, 136f, 86f, 426f, 22f); // Уровень/тип.
            _dDesc = T("Desc", _detailRoot, "", 16, Ink, TextAnchor.UpperLeft, 24f, 136f, 534f, 66f); // Польза предмета.
            _dDesc.lineSpacing = 1.15f; // Интервал.
            T("ReqLabel", _detailRoot, "ТРЕБУЕТСЯ:", 15, Accent, TextAnchor.UpperLeft, 24f, 210f, 534f, 22f); // Заголовок требований.
            for (int i = 0; i < MaxIng; i++) // До четырёх строк ингредиентов.
            {
                RectTransform row = P("ReqRow" + i, _detailRoot, SlotBg, 24f, 238f + i * 44f, 534f, 38f); // Строка.
                _dRows[i] = row; // Запоминаем.
                _dIngIcons[i] = Icon("Icon", row, 6f, 5f, 28f); // Иконка ингредиента.
                _dIngNames[i] = T("Name", row, "", 16, Ink, TextAnchor.MiddleLeft, 44f, 4f, 320f, 30f); // Название.
                _dIngCounts[i] = T("Count", row, "", 16, Ink, TextAnchor.MiddleRight, 360f, 4f, 164f, 30f); // «есть/нужно».
            }
            T("ResultLabel", _detailRoot, "РЕЗУЛЬТАТ:", 15, Accent, TextAnchor.UpperLeft, 24f, 418f, 534f, 22f); // Заголовок результата.
            P("ResultBg", _detailRoot, SlotBg, 24f, 444f, 534f, 66f); // Плашка результата.
            _dResult = T("Result", _detailRoot, "", 19, Ink, TextAnchor.UpperLeft, 38f, 450f, 506f, 28f); // Строка результата.
            _dOwned = T("Owned", _detailRoot, "", 14, Muted, TextAnchor.UpperLeft, 38f, 478f, 506f, 22f); // Сколько уже в рюкзаке.
            _craftButton = UiWidgets.MakeButton(_detailRoot, "СКРАФТИТЬ", 24f, 526f, 534f, 66f, OnCraftClicked, 25); // Главная кнопка сборки.
            _craftButtonLabel = _craftButton != null ? _craftButton.GetComponentInChildren<Text>() : null; // Подпись кнопки.
            _dStatus = T("Status", _detailRoot, "", 15, Ink, TextAnchor.MiddleCenter, 24f, 598f, 534f, 24f); // Статус доступности/сборки.
            RectTransform bar = P("ProgressBar", _detailRoot, new Color(0.08f, 0.11f, 0.17f, 1f), 24f, 628f, 534f, 18f); // Фон полосы прогресса.
            bar.GetComponent<Image>().raycastTarget = false; // Не перехватывает клики.
            RectTransform fill = RuntimeKit.UiPanel("Fill", bar, Accent, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Заполнение.
            _progressFill = fill.GetComponent<Image>(); // Картинка заполнения.
            _progressFill.raycastTarget = false; _progressFill.enabled = false; // Заполнение меняет ширину (anchorMax.x) и включается только во время сборки.
            _dProgressLabel = T("ProgressLabel", _detailRoot, "", 14, Muted, TextAnchor.MiddleCenter, 24f, 650f, 534f, 22f); // Подпись прогресса.
            T("DetailFooter", _detailRoot, "Закрыть верстак: E или Esc · после сборки предмет появится в рюкзаке", 13, Muted, TextAnchor.MiddleCenter, 24f, 684f, 534f, 40f); // Нижняя подсказка.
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

        // Клик по кнопке «СКРАФТИТЬ».
        void OnCraftClicked()
        {
            if (_system != null) _system.StartCraftSelected(); // Запускаем сборку выбранного рецепта (щелчок и звук сборки — внутри CraftingSystem).
        }

        // Обновляет всё окно: вкладки, запасы, карточки, правую панель, прогресс и доступность кнопки.
        public void RefreshUI()
        {
            if (_system == null || _root == null) return; // Не построено.
            if (!IsOpen) return; // Скрытое окно не перерисовываем.
            if (_tabCatalogBg != null) _tabCatalogBg.color = _catalogTab ? TabActive : TabIdle; // Активная вкладка.
            if (_tabWorkBg != null) _tabWorkBg.color = !_catalogTab ? TabActive : TabIdle; // Вторая вкладка.
            if (_catalogRoot != null) _catalogRoot.gameObject.SetActive(_catalogTab); // Показ каталога.
            if (_workspaceRoot != null) _workspaceRoot.gameObject.SetActive(!_catalogTab); // Показ рабочего стола.
            Inventory inv = _system.Inventory; // Инвентарь.
            string summary = BuildInventorySummary(inv); // Сводка запасов.
            if (_invSummary != null) _invSummary.text = summary; // Верхняя строка.
            if (_catalogCount != null) _catalogCount.text = $"В каталоге: {_system.Recipes.Count} рецептов · доступно сейчас: {_system.CountAffordable()}"; // Счётчик.
            // --- Карточки каталога ---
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
            // --- Правая панель выбранного рецепта ---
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
            // --- Кнопка, статус, прогресс ---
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
            // --- Рабочий стол ---
            if (_wsBody != null) _wsBody.text = BuildWorkspaceText(sel, inv); // Текст вкладки.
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

        // Короткая сводка содержимого инвентаря для верхней строки окна.
        static string BuildInventorySummary(Inventory inv)
        {
            if (inv == null) return ""; // Нет инвентаря.
            Dictionary<string, int> counts = new Dictionary<string, int>(); // id → количество.
            Dictionary<string, string> names = new Dictionary<string, string>(); // id → название.
            for (int i = 0; i < Inventory.SlotCount; i++) { ItemStack s = inv.Slots[i]; if (s != null) { counts[s.Id] = (counts.TryGetValue(s.Id, out int c) ? c : 0) + s.Count; names[s.Id] = s.DisplayName; } } // Рюкзак.
            for (int i = 0; i < Inventory.QuickCount; i++) { ItemStack s = inv.Quick[i]; if (s != null) { counts[s.Id] = (counts.TryGetValue(s.Id, out int c2) ? c2 : 0) + s.Count; names[s.Id] = s.DisplayName; } } // Быстрые слоты.
            System.Text.StringBuilder sb = new System.Text.StringBuilder("В РЮКЗАКЕ: "); // Начало.
            bool first = true; // Первый ли элемент.
            foreach (KeyValuePair<string, int> kv in counts) // По предметам.
            {
                if (kv.Key == "scanner" || kv.Key == "multitool") continue; // Инструменты не показываем.
                if (!first) sb.Append(" · "); // Разделитель.
                sb.Append(names[kv.Key]).Append(" ").Append(kv.Value); // «Металлолом 4».
                first = false; // Дальше не первый.
            }
            if (first) sb.Append("пусто"); // Пустой рюкзак.
            return sb.ToString(); // Готовая строка.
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
        public bool WorkspaceVisible => _workspaceRoot != null && _workspaceRoot.gameObject.activeSelf; // Виден ли «Рабочий стол».
        public Color TabCatalogColor => _tabCatalogBg != null ? _tabCatalogBg.color : Color.clear; // Цвет вкладки каталога.
        public Button CraftButton => _craftButton; // Кнопка «СКРАФТИТЬ».
        public Button CatalogTabButton => _tabCatalogBg != null ? _tabCatalogBg.GetComponent<Button>() : null; // Кнопка-вкладка «СПИСОК КРАФТОВ / РЕЦЕПТЫ».
        public string StatusText => _dStatus != null ? _dStatus.text : ""; // Статус выбранного рецепта.
        public Color StatusColor => _dStatus != null ? _dStatus.color : Color.clear; // Цвет статуса.
        public string ProgressText => _dProgressLabel != null ? _dProgressLabel.text : ""; // Подпись прогресса сборки.
        public float ProgressFill => _progressFill != null && _progressFill.enabled ? _progressFill.rectTransform.anchorMax.x : 0f; // Заполнение полосы прогресса (0..1).
        public string DetailName => _dName != null ? _dName.text : ""; // Имя выбранного рецепта на правой панели.
        public bool DetailIconReady => _dIcon != null && _dIcon.enabled && _dIcon.sprite != null; // Иконка на правой панели.
        public string DetailIngredientText(int ing) => ing >= 0 && ing < MaxIng && _dRows[ing] != null && _dRows[ing].gameObject.activeSelf && _dIngCounts[ing] != null ? _dIngCounts[ing].text : null; // «есть/нужно» на правой панели.
        public Color DetailIngredientColor(int ing) => ing >= 0 && ing < MaxIng && _dIngCounts[ing] != null ? _dIngCounts[ing].color : Color.clear; // Цвет на правой панели.
        public UiTooltipTrigger CardTooltip(int i) => i >= 0 && i < _cards.Count ? _cards[i].Tooltip : null; // v0.19: тултип карточки рецепта (для тестов/отладки).
        public UiTooltipTrigger DetailTooltip => _detailTooltip; // v0.19: тултип большой иконки выбранного рецепта.

        // Текст вкладки «Рабочий стол».
        static string BuildWorkspaceText(CraftingRecipe sel, Inventory inv)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(); // Сборка текста.
            sb.Append("ВЫБРАНО: ").Append(sel != null ? sel.displayName : "—").Append("\n\n"); // Выбранный рецепт.
            if (sel != null) // Если выбран.
            {
                sb.Append(sel.description).Append("\n\n"); // Польза.
                sb.Append("Нужно: "); // Требования.
                if (sel.ingredients != null) for (int i = 0; i < sel.ingredients.Length; i++) { CraftIngredient ing = sel.ingredients[i]; if (i > 0) sb.Append(", "); sb.Append(string.IsNullOrEmpty(ing.displayName) ? ing.id : ing.displayName).Append(" ").Append(inv.Count(ing.id)).Append("/").Append(ing.count); } // Каждый ингредиент.
                sb.Append("\nРезультат: ×").Append(sel.resultCount).Append(" · ").Append(sel.displayName); // Результат.
            }
            else sb.Append("Кликните по карточке рецепта в каталоге, чтобы выбрать его."); // Ничего не выбрано.
            sb.Append("\n\n").Append(BuildInventorySummary(inv)); // Запасы.
            return sb.ToString(); // Готово.
        }
    }
}
