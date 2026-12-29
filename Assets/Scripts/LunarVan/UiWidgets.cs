using System; // Action.
using UnityEngine; // Unity API.
using UnityEngine.EventSystems; // EventSystem.
using UnityEngine.InputSystem.UI; // InputSystemUIInputModule.
using UnityEngine.UI; // Button, Slider, Image, Text.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Простые конструкторы кнопок и слайдеров для меню (только код, без префабов).</summary>
    public static class UiWidgets
    {
        // v0.41: гарантирует активный EventSystem именно с InputSystemUIInputModule и назначенными default-действиями
        // (в проекте activeInputHandler = Input System only; StandaloneInputModule/пустой модуль не получают клики мыши).
        public static void EnsureEventSystem()
        {
            EventSystem es = UnityEngine.Object.FindFirstObjectByType<EventSystem>(); // Ищем существующий.
            if (es == null) // Нет — создаём.
            {
                GameObject go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule)); // Создаём.
                es = go.GetComponent<EventSystem>(); // Компонент.
            }
            if (es == null) return; // Защита.
            for (int i = 0; i < es.transform.childCount; i++) es.transform.GetChild(i).gameObject.SetActive(true); // Модуль может быть выключенным дочерним объектом.
            InputSystemUIInputModule module = es.GetComponent<InputSystemUIInputModule>(); // Нужный модуль нового Input System.
            if (module == null) // Модуля нет (например, остался старый StandaloneInputModule).
            {
                BaseInputModule[] old = es.GetComponents<BaseInputModule>(); // Все старые модули.
                for (int i = 0; i < old.Length; i++) if (old[i] != null) old[i].enabled = false; // Отключаем несовместимые.
                module = es.gameObject.AddComponent<InputSystemUIInputModule>(); // Добавляем правильный.
            }
            if (module != null) // Настраиваем.
            {
                module.enabled = true; // Активен.
                if (module.actionsAsset == null) module.AssignDefaultActions(); // Без default-действий клики/наведение не работают.
            }
            es.enabled = true; // EventSystem активен.
            es.sendNavigationEvents = false; // Отключаем навигацию Tab/стрелками, чтобы они не перехватывали игровые клавиши.
        }

        static readonly Color ButtonBg = new Color(0.10f, 0.16f, 0.25f, 0.95f); // Фон кнопки.
        static readonly Color ButtonHover = new Color(0.16f, 0.26f, 0.39f, 1f); // Фон при наведении.
        static readonly Color ButtonPress = new Color(0.08f, 0.12f, 0.19f, 1f); // Фон при нажатии.
        static readonly Color ButtonDisabled = new Color(0.08f, 0.10f, 0.14f, 0.6f); // Недоступная кнопка.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f, 1f); // Оранжевый акцент.

        // Создаёт кнопку в координатах «от левого верхнего угла родителя»: x вправо, y вниз.
        public static Button MakeButton(Transform parent, string label, float x, float y, float w, float h, Action onClick, int fontSize = 22, bool interactable = true)
        {
            RectTransform rt = RuntimeKit.UiPanel("Btn_" + label, parent, ButtonBg, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(w, h)); // Панель-кнопка.
            Image img = rt.GetComponent<Image>(); // Картинка кнопки.
            Button b = rt.gameObject.AddComponent<Button>(); // Компонент Button.
            b.targetGraphic = img; // Что подсвечивать.
            ColorBlock cb = b.colors; // Цветовые состояния.
            cb.normalColor = Color.white; // Обычный цвет (умножается на цвет картинки — оставляем белым).
            cb.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f); // Подсветка.
            cb.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f); // Нажатие.
            cb.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.75f); // Недоступна.
            cb.fadeDuration = 0.08f; // Скорость смены цвета.
            b.colors = cb; // Применяем.
            b.interactable = interactable; // Доступность.
            b.onClick.AddListener(() => onClick?.Invoke()); // Подписка на клик (подписка всегда, даже если кнопка создана неактивной — её можно включить позже).
            Text t = RuntimeKit.UiText("Text", rt, label, RuntimeKit.UiFont(), fontSize, new Color(0.96f, 0.94f, 0.87f), TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f)); // Текст.
            t.raycastTarget = false; // Текст не должен перехватывать клик.
            if (!interactable) t.color = new Color(0.65f, 0.68f, 0.73f); // Серый текст у недоступной.
            return b; // Возвращаем кнопку.
        }

        // Меняет подпись кнопки (первый Text-ребёнок).
        public static void SetButtonLabel(Button b, string label)
        {
            if (b == null) return; // Нет кнопки.
            Text t = b.GetComponentInChildren<Text>(); // Текст внутри.
            if (t != null) t.text = label; // Меняем.
        }

        // Создаёт горизонтальный слайдер в координатах от левого верхнего угла.
        public static Slider MakeSlider(Transform parent, float x, float y, float w, float h, float min, float max, float value, Action<float> onChange, bool wholeNumbers = false, float step = 0f)
        {
            GameObject root = new GameObject("Slider", typeof(RectTransform), typeof(Slider)); // Корень слайдера.
            root.transform.SetParent(parent, false); // В родителя.
            RectTransform rt = root.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f); // Левый верхний угол родителя.
            rt.anchoredPosition = new Vector2(x, -y); rt.sizeDelta = new Vector2(w, h); // Позиция и размер.
            // Фон.
            RectTransform bg = RuntimeKit.UiPanel("Background", root.transform, new Color(0.12f, 0.16f, 0.22f, 1f), new Vector2(0f, 0.25f), new Vector2(1f, 0.75f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Тёмная полоса.
            Image bgImg = bg.GetComponent<Image>(); // Картинка фона.
            // Область заполнения.
            GameObject fillAreaGo = new GameObject("Fill Area", typeof(RectTransform)); // Контейнер заполнения.
            fillAreaGo.transform.SetParent(root.transform, false); // В слайдер.
            RectTransform fillArea = fillAreaGo.GetComponent<RectTransform>(); // RectTransform.
            fillArea.anchorMin = new Vector2(0f, 0.25f); fillArea.anchorMax = new Vector2(1f, 0.75f); fillArea.offsetMin = Vector2.zero; fillArea.offsetMax = Vector2.zero; // По всей полосе.
            RectTransform fill = RuntimeKit.UiPanel("Fill", fillArea, Accent, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Оранжевое заполнение.
            // Область ручки.
            GameObject handleAreaGo = new GameObject("Handle Slide Area", typeof(RectTransform)); // Контейнер ручки.
            handleAreaGo.transform.SetParent(root.transform, false); // В слайдер.
            RectTransform handleArea = handleAreaGo.GetComponent<RectTransform>(); // RectTransform.
            handleArea.anchorMin = Vector2.zero; handleArea.anchorMax = Vector2.one; handleArea.offsetMin = new Vector2(12f, 0f); handleArea.offsetMax = new Vector2(-12f, 0f); // С отступами, чтобы ручка не вылезала.
            RectTransform handle = RuntimeKit.UiPanel("Handle", handleArea, new Color(0.98f, 0.95f, 0.88f, 1f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(24f, 0f)); // Светлая ручка.
            Slider s = root.GetComponent<Slider>(); // Компонент Slider.
            s.fillRect = fill; // Что заполняется.
            s.handleRect = handle; // Ручка.
            s.targetGraphic = handle.GetComponent<Image>(); // Графика ручки.
            s.direction = Slider.Direction.LeftToRight; // Слева направо.
            s.minValue = min; s.maxValue = max; s.wholeNumbers = wholeNumbers; // Диапазон.
            s.SetValueWithoutNotify(Mathf.Clamp(value, min, max)); // Начальное значение без вызова колбэка.
            s.onValueChanged.AddListener(v => { if (step > 0f) { float q = Mathf.Clamp(Mathf.Round(v / step) * step, min, max); if (Mathf.Abs(q - v) > 0.0001f) s.SetValueWithoutNotify(q); v = q; } onChange?.Invoke(v); }); // v1.61: опциональный шаг (например, 5% = 0.05) с подтягиванием ползунка.
            return s; // Возвращаем.
        }
    }
}
