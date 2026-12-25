using System.Collections; // IEnumerator для плавного затемнения.
using System.Collections.Generic; // List для слотов.
using UnityEngine; // Unity API.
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
        Font _font; // Шрифт для всех надписей.

        // --- Ссылки на HUD ---
        Text _objectiveTitle, _objectiveSub, _prompt, _status, _toast, _hint; // Текстовые поля HUD.
        RectTransform _promptPanel, _toastPanel; // Подложки подсказки и всплывающего сообщения.
        RectTransform _stormPanel; // Панель предупреждения о планетарной буре и радиации.
        Text _stormText; // Текст состояния бури/радиации в салоне.
        Text _flightTitle, _flightSub; // Крупный титр при перелёте.
        Image _fade; // Чёрный полноэкранный прямоугольник для затемнения.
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
        public bool CraftOpen => Crafting != null && Crafting.IsOpen; // Открыто ли окно крафта (блокирует обзор/движение игрока).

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
            BuildHud(canvasGo.transform); // Строим HUD.
            BuildInventory(canvasGo.transform); // Строим окно рюкзака.
            BuildNote(canvasGo.transform); // Строим окно записки.
            BuildMap(canvasGo.transform); // Строим орбитальную карту.
            BuildOverlays(canvasGo.transform); // Строим титр и затемнение.
            ShowPrompt(""); // Изначально подсказка пустая.
            HideToast(); // Изначально сообщение скрыто.
        }

        // Создаёт HUD: цель экспедиции, прицел, подсказка, статус, быстрые слоты, подсказки управления.
        void BuildHud(Transform root)
        {
            // Левая верхняя панель с целью экспедиции.
            RectTransform obj = RuntimeKit.UiPanel("Objective", root, PanelBg, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -24f), new Vector2(660f, 92f));
            _objectiveTitle = RuntimeKit.UiText("Title", obj, "ЭКСПЕДИЦИЯ", _font, 24, Accent, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(18f, 42f), new Vector2(-18f, -12f), true); // Заголовок.
            _objectiveSub = RuntimeKit.UiText("Sub", obj, "", _font, 16, Ink, TextAnchor.LowerLeft, Vector2.zero, Vector2.one, new Vector2(18f, 8f), new Vector2(-18f, -46f)); // Подзаголовок.
            // Прицел в центре экрана — маленькая точка.
            RuntimeKit.UiPanel("Crosshair", root, new Color(1f, 1f, 1f, 0.82f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(6f, 6f));
            // Подсказка управления справа сверху.
            _hint = RuntimeKit.UiText("Hint", root, "WASD — идти · Shift — бег · E — действие · в фургон — по ступеням\nTab/I — рюкзак · 1–5 — слоты · H — шлем · M — карта · Esc — пауза", _font, 15, Muted, TextAnchor.UpperRight, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-680f, -104f), new Vector2(-28f, -24f), true);
            // Панель контекстной подсказки внизу по центру.
            _promptPanel = RuntimeKit.UiPanel("PromptPanel", root, PanelBg, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 148f), new Vector2(980f, 46f));
            _prompt = RuntimeKit.UiText("Prompt", _promptPanel, "", _font, 19, Ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(14f, 4f), new Vector2(-14f, -4f));
            // Статус здоровья/шлема слева снизу.
            _status = RuntimeKit.UiText("Status", root, "", _font, 18, Ink, TextAnchor.LowerLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(30f, 30f), new Vector2(560f, 80f), true);
            // Быстрые слоты внизу по центру.
            for (int i = 0; i < Inventory.QuickCount; i++) // Пять слотов.
            {
                float x = (i - (Inventory.QuickCount - 1) * 0.5f) * 88f; // Смещение по X относительно центра.
                RectTransform slot = RuntimeKit.UiPanel($"Quick{i + 1}", root, SlotBg, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(x, 28f), new Vector2(78f, 78f)); // Подложка слота.
                _quickBgs[i] = slot.GetComponent<Image>(); // Запоминаем Image для подсветки.
                RuntimeKit.UiText("Num", slot, (i + 1).ToString(), _font, 15, Accent, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(7f, 4f), new Vector2(-6f, -6f)); // Номер слота.
                _quickNames[i] = RuntimeKit.UiText("Name", slot, "", _font, 11, Ink, TextAnchor.LowerCenter, Vector2.zero, Vector2.one, new Vector2(2f, 4f), new Vector2(-2f, -50f)); // Название предмета (внизу).
                _quickIcons[i] = MakeIcon(slot, 42f, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f)); // Иконка предмета сверху по центру.
            }
            // Всплывающее сообщение сверху по центру.
            _toastPanel = RuntimeKit.UiPanel("ToastPanel", root, new Color(0.04f, 0.07f, 0.12f, 0.92f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -132f), new Vector2(980f, 52f));
            _toast = RuntimeKit.UiText("Toast", _toastPanel, "", _font, 19, Ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(16f, 4f), new Vector2(-16f, -4f));
            // Панель состояния планетарной бури/радиации (под всплывающим сообщением).
            _stormPanel = RuntimeKit.UiPanel("StormPanel", root, new Color(0.12f, 0.06f, 0.03f, 0.90f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -196f), new Vector2(1220f, 44f)); // Тёмно-янтарная подложка.
            _stormText = RuntimeKit.UiText("StormText", _stormPanel, "", _font, 18, new Color(1f, 0.78f, 0.42f), TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(14f, 3f), new Vector2(-14f, -3f)); // Текст.
            _stormPanel.gameObject.SetActive(false); // Пока нет бури — скрыта.
        }

        // Создаёт окно рюкзака: 20 кликабельных ячеек 5×4, 5 быстрых слотов и панель предпросмотра персонажа справа.
        void BuildInventory(Transform root)
        {
            _inventoryRoot = RuntimeKit.UiPanel("InventoryRoot", root, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // На весь экран.
            RectTransform panel = RuntimeKit.UiPanel("Panel", _inventoryRoot, PanelSolid, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1580f, 820f)); // Центральная панель (с колонкой персонажа).
            _invTitle = RuntimeKit.UiText("Title", panel, "ПОЛЕВОЙ РЮКЗАК · 20 СЛОТОВ + 5 БЫСТРЫХ", _font, 28, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(34f, -62f), new Vector2(-360f, -20f)); // Заголовок.
            _invSub = RuntimeKit.UiText("Sub", panel, "ЛКМ — выбрать предмет; клик по быстрому слоту — экипировать выбранное (или сделать слот активным).", _font, 16, Muted, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(34f, -96f), new Vector2(-360f, -62f)); // Пояснение.
            for (int i = 0; i < Inventory.SlotCount; i++) // Двадцать ячеек.
            {
                int col = i % 5, row = i / 5; // Сетка 5 столбцов, 4 строки.
                float x = 34f + col * 232f; // X ячейки.
                float y = -132f - row * 128f; // Y ячейки (от верхнего края).
                RectTransform cell = RuntimeKit.UiPanel($"Slot{i}", panel, SlotBg, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(218f, 112f)); // Ячейка.
                _slotBgs[i] = cell.GetComponent<Image>(); // Запоминаем фон.
                int idx = i; // Локальная копия индекса для замыкания.
                _slotButtons[i] = MakeSlotButton(cell, _slotBgs[i], () => OnMainSlotClicked(idx)); // Делаем ячейку кликабельной.
                RuntimeKit.UiText("Num", cell, (i + 1).ToString(), _font, 13, Muted, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -6f)); // Номер.
                _slotIcons[i] = MakeIcon(cell, 58f, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -14f), new Vector2(58f, 58f)); // Иконка предмета слева вверху.
                _slotNames[i] = RuntimeKit.UiText("Name", cell, "", _font, 16, Ink, TextAnchor.MiddleLeft, Vector2.zero, Vector2.one, new Vector2(78f, 22f), new Vector2(-8f, -18f)); // Название справа от иконки.
                _slotCounts[i] = RuntimeKit.UiText("Count", cell, "", _font, 19, Accent, TextAnchor.LowerRight, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-10f, -68f)); // Количество.
            }
            // Быстрые слоты внизу панели (тоже кликабельные).
            for (int i = 0; i < Inventory.QuickCount; i++) // Пять ячеек.
            {
                RectTransform cell = RuntimeKit.UiPanel($"QuickSlot{i}", panel, SlotBg, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(34f + i * 232f, 74f), new Vector2(218f, 62f)); // Ячейка.
                _quickSlotBgs[i] = cell.GetComponent<Image>(); // Фон быстрого слота для подсветки активного.
                int idx = i; // Локальная копия индекса.
                _quickSlotButtons[i] = MakeSlotButton(cell, _quickSlotBgs[i], () => OnQuickSlotClicked(idx)); // Кнопка быстрого слота.
                RuntimeKit.UiText("Num", cell, $"БЫСТРЫЙ {i + 1}", _font, 11, Muted, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(58f, 4f), new Vector2(-8f, -6f)); // Подпись.
                Text quickName = RuntimeKit.UiText("Name", cell, "", _font, 16, Ink, TextAnchor.LowerLeft, Vector2.zero, Vector2.one, new Vector2(58f, 6f), new Vector2(-8f, -28f)); // Название.
                _quickSlotNames.Add(quickName); // Запоминаем для обновления.
                _quickSlotIcons.Add(MakeIcon(cell, 46f, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(46f, 46f))); // Иконка слева.
            }
            _invInfo = RuntimeKit.UiText("Info", panel, "Выбрано: —", _font, 16, Ink, TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(34f, 148f), new Vector2(-360f, 182f)); // Строка выбранного предмета.
            _invFooter = RuntimeKit.UiText("Footer", panel, "Tab / I / Esc — закрыть · клик по выбранному быстрому слоту — снять в рюкзак", _font, 15, Muted, TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(34f, 18f), new Vector2(-360f, 62f)); // Подсказка внизу.
            _inventoryRoot.gameObject.SetActive(false); // Изначально рюкзак закрыт.
            BuildCharacterPreview(panel); // Панель персонажа справа (типовая модель, кастомизация позже).
        }
        readonly List<Text> _quickSlotNames = new List<Text>(); // Названия в быстрых слотах внутри окна рюкзака.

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
            RectTransform frame = RuntimeKit.UiPanel("CharacterFrame", panel, new Color(0.06f, 0.10f, 0.16f, 0.96f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-30f, -132f), new Vector2(310f, 600f)); // Рамка справа.
            RuntimeKit.UiText("Label", frame, "ПЕРСОНАЖ · ТИПОВОЙ", _font, 17, Accent, TextAnchor.MiddleCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -42f), new Vector2(-8f, -8f)); // Заголовок панели.
            // Область картинки (RawImage) — сюда выводится RenderTexture камеры предпросмотра.
            GameObject rawGo = new GameObject("PreviewImage", typeof(RectTransform), typeof(RawImage)); // Объект RawImage.
            rawGo.transform.SetParent(frame, false); // В рамку.
            RectTransform rt = rawGo.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = new Vector2(8f, 58f); rt.offsetMax = new Vector2(-8f, -44f); // Растягиваем внутри рамки с отступами.
            RawImage raw = rawGo.GetComponent<RawImage>(); // Компонент RawImage.
            raw.raycastTarget = false; // Не перехватывает клики (клики идут по слотам слева).
            raw.color = Color.white; // Без тонировки.
            _previewRT = new RenderTexture(420, 700, 16, RenderTextureFormat.ARGB32); // Текстура предпросмотра.
            _previewRT.name = "CharacterPreviewRT"; _previewRT.antiAliasing = 2; _previewRT.wrapMode = TextureWrapMode.Clamp; _previewRT.Create(); // Параметры и создание.
            raw.texture = _previewRT; // Показываем текстуру в UI.
            RuntimeKit.UiText("Caption", frame, "Типовая модель · кастомизация позже", _font, 14, Muted, TextAnchor.MiddleCenter, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 8f), new Vector2(-8f, 48f)); // Подпись снизу.
            // Сцена предпросмотра далеко под миром; её видит только камера предпросмотра (слой Preview = 30).
            GameObject stage = new GameObject("CharacterPreviewStage"); // Отдельная сцена-контейнер.
            stage.transform.position = new Vector3(0f, -4000f, 0f); // Вдали от игрового мира.
            _previewModelRoot = RuntimeKit.Child("ModelRoot", stage.transform, Vector3.zero); // Контейнер для вращения модели.
            PlayerBody.Create(_previewModelRoot, "PreviewBody", true, Layers.Preview); // Полная модель персонажа (со шлемом) на слое Preview.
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
            if (_inventory.Slots[i] == null) { _selectedSlot = -1; RefreshInventoryUI(); return; } // Пустая — сбрасываем выбор.
            _selectedSlot = _selectedSlot == i ? -1 : i; // Переключаем выбор.
            RefreshInventoryUI(); // Обновляем подсветку и строку информации.
        }

        // Клик по быстрому слоту: с выбранным предметом — экипировать/обменять; без выбора — сделать активным; повторно по активному — снять в рюкзак.
        void OnQuickSlotClicked(int i)
        {
            if (_inventory == null || i < 0 || i >= Inventory.QuickCount) return; // Защита.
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

        // Устанавливает верхнюю строку цели экспедиции.
        public void SetObjective(string title, string subtitle)
        {
            if (_objectiveTitle != null) _objectiveTitle.text = title; // Заголовок.
            if (_objectiveSub != null) _objectiveSub.text = subtitle; // Подзаголовок.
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

        // Обновляет строку состояния (HP/шлем). По ТЗ статус показывается, только если HP < 100 или шлем снят.
        public void SetStatus(float hp, bool helmetOn, bool inVan, bool doorClosed)
        {
            if (_status == null) return; // UI не готов.
            bool show = hp < 99.5f || !helmetOn; // Показывать ли статус.
            if (!show) { _status.text = ""; return; } // Если всё в порядке — не занимаем экран.
            string zone = !inVan ? "ВНЕ ФУРГОНА" : (doorClosed ? "САЛОН ГЕРМЕТИЧЕН" : "ДВЕРЬ ОТКРЫТА"); // Где мы и герметичен ли салон.
            _status.text = (!helmetOn ? "⚠ БЕЗ ШЛЕМА · " : "") + $"HP {Mathf.CeilToInt(hp)} / 100 · {zone}"; // Формируем строку.
            _status.color = (!helmetOn || hp < 50f) ? new Color(1f, 0.55f, 0.42f) : Ink; // Красноватый оттенок при опасности.
        }

        // Показывает состояние планетарной бури и радиации в салоне (0% при всех закрытых шторках).
        public void SetStormStatus(bool active, float intensity, int openWindows, int totalWindows, float radInside, bool insideVan)
        {
            if (_stormPanel == null || _stormText == null) return; // UI ещё не построен.
            bool show = active || intensity > 0.01f; // Показывать, пока буря идёт или затухает.
            if (!show) { if (_stormPanel.gameObject.activeSelf) _stormPanel.gameObject.SetActive(false); return; } // Скрываем в спокойное время.
            if (!_stormPanel.gameObject.activeSelf) _stormPanel.gameObject.SetActive(true); // Показываем панель.
            int percent = Mathf.RoundToInt(Mathf.Clamp01(radInside) * 100f); // Радиация в салоне в процентах.
            if (insideVan) // Игрок внутри бронекабины.
            {
                if (openWindows <= 0) // Все шторки закрыты.
                {
                    _stormText.text = $"ПЛАНЕТАРНАЯ БУРЯ · все бронешторки закрыты ({totalWindows}/{totalWindows}) · радиация в салоне: 0% · безопасно"; // Защита полная.
                    _stormText.color = new Color(0.55f, 0.95f, 0.75f); // Зелёный.
                }
                else // Часть шторок открыта — радиация проникает пропорционально.
                {
                    _stormText.text = $"ПЛАНЕТАРНАЯ БУРЯ · открыто шторок: {openWindows}/{totalWindows} · радиация в салоне: {percent}% · закройте шторки (E)"; // Предупреждение.
                    _stormText.color = new Color(1f, 0.62f, 0.38f); // Оранжево-красный.
                }
            }
            else // Снаружи.
            {
                _stormText.text = $"ПЛАНЕТАРНАЯ БУРЯ · наденьте шлем, укройтесь в фургоне и закройте все бронешторки ({openWindows}/{totalWindows} открыто)"; // Совет.
                _stormText.color = new Color(1f, 0.72f, 0.40f); // Янтарный.
            }
        }

        // Открывает/закрывает рюкзак; при открытии показывает курсор мыши и включает предпросмотр персонажа.
        public void SetInventoryOpen(bool open)
        {
            if (open && (NoteOpen || MapOpen || CraftOpen)) return; // Не открываем рюкзак поверх записки/карты/верстака.
            if (open && !InventoryOpen) _selectedSlot = -1; // При новом открытии сбрасываем выбор предмета.
            InventoryOpen = open; // Состояние.
            if (_inventoryRoot != null) _inventoryRoot.gameObject.SetActive(open); // Показ/скрытие.
            if (_previewCamera != null) _previewCamera.enabled = open; // Камера предпросмотра персонажа работает только в рюкзаке.
            if (open) // Открыли рюкзак.
            {
                Cursor.lockState = CursorLockMode.None; // Освобождаем курсор, чтобы можно было кликать по ячейкам.
                Cursor.visible = true; // Показываем курсор мыши.
                RefreshInventoryUI(); // Перерисовываем ячейки.
            }
            else // Закрыли рюкзак.
            {
                _selectedSlot = -1; // Сбрасываем выбор.
                if (PauseMenu.Instance == null || !PauseMenu.Instance.IsOpen) // Если пауза не открыта поверх.
                {
                    Cursor.lockState = CursorLockMode.Locked; // Снова захватываем курсор для обзора мышью.
                    Cursor.visible = false; // Прячем курсор.
                }
            }
        }

        // Заполняет окно рюкзака текущим содержимым инвентаря.
        public void RefreshInventoryUI()
        {
            if (_inventory == null) return; // Нет данных.
            if (_invTitle != null) _invTitle.text = "ПОЛЕВОЙ РЮКЗАК · 20 СЛОТОВ + 5 БЫСТРЫХ"; // Заголовок.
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
            }
            for (int i = 0; i < _quickSlotNames.Count && i < Inventory.QuickCount; i++) // Быстрые слоты в окне.
            {
                ItemStack s = _inventory.Quick[i]; // Предмет.
                _quickSlotNames[i].text = s != null ? s.DisplayName : "—"; // Название.
                if (i < _quickSlotIcons.Count) SetIcon(_quickSlotIcons[i], s); // Иконка.
                if (i < _quickSlotBgs.Length && _quickSlotBgs[i] != null) _quickSlotBgs[i].color = i == _inventory.SelectedQuick ? new Color(0.24f, 0.44f, 0.60f, 1f) : SlotBg; // Активный быстрый слот подсвечен.
            }
            if (_invInfo != null) // Строка выбранного предмета.
            {
                ItemStack sel = _selectedSlot >= 0 && _selectedSlot < Inventory.SlotCount ? _inventory.Slots[_selectedSlot] : null; // Выбранный стак.
                _invInfo.text = sel != null ? $"Выбрано: {sel.DisplayName} ×{sel.Count} — кликните по быстрому слоту внизу, чтобы экипировать" : "Выбрано: — (кликните по предмету в рюкзаке)"; // Текст подсказки.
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
            if (_fade != null) _fade.color = new Color(0f, 0f, 0f, Mathf.Clamp01(alpha)); // Меняем альфу.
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
        }
    }
}
