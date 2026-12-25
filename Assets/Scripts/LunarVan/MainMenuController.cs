using System.Collections; // IEnumerator (не используется, но оставим для расширения).
using UnityEngine; // Unity API.
using UnityEngine.EventSystems; // EventSystem.
using UnityEngine.InputSystem; // Keyboard.
using UnityEngine.InputSystem.UI; // InputSystemUIInputModule.
using UnityEngine.Rendering; // AmbientMode, ShadowCastingMode.
using UnityEngine.UI; // Canvas, Text, Image, Button.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Главное меню: тематический 3D-фон (Луна, Земля, звёзды) + кнопки, настройки и комната хоста.</summary>
    public class MainMenuController : MonoBehaviour
    {
        Canvas _canvas; // Canvas меню.
        RectTransform _mainPanel; // Основная колонка кнопок.
        RectTransform _roomPanel; // Панель «Создать игру».
        SettingsPanel _settings; // Панель настроек.
        CharacterCustomizationPanel _character; // Экран «Персонаж» (v0.26): кастомизация и 3D-превью.
        public CharacterCustomizationPanel CharacterPanel => _character; // Публичный доступ (тесты/интеграция).
        public bool IsCharacterOpen => _character != null && _character.IsOpen; // Открыт ли экран персонажа.
        static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f); // Светлый текст.
        static readonly Color Muted = new Color(0.72f, 0.77f, 0.84f); // Второстепенный.
        static readonly Color Accent = new Color(0.97f, 0.68f, 0.33f); // Оранжевый акцент.

        void Awake()
        {
            Time.timeScale = 1f; // Снимаем возможную паузу.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // В меню курсор виден.
            GameSettings.Load(); // Читаем настройки.
            CharacterProfile.Load(); // v0.26: загружаем профиль персонажа (ник, внешность, одежда) из PlayerPrefs.
            GameSettings.ApplyAll(); // Применяем звук/графику/управление.
            BuildBackdrop(); // 3D-фон.
            BuildUi(); // Интерфейс.
            UiWidgets.EnsureEventSystem(); // EventSystem для кликов.
        }

        // Строит тематический фон: звёздное небо, Земля, лунный горизонт, камни и свет.
        void BuildBackdrop()
        {
            // Камера.
            GameObject camGo = new GameObject("MenuCamera"); // Объект камеры.
            camGo.transform.position = new Vector3(0f, 2.9f, -8f); // Чуть над поверхностью Луны.
            camGo.transform.rotation = Quaternion.Euler(-3f, 0f, 0f); // Лёгкий взгляд вверх, к Земле.
            Camera cam = camGo.AddComponent<Camera>(); // Камера.
            cam.fieldOfView = 55f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 4000f; // Параметры.
            cam.clearFlags = CameraClearFlags.Skybox; // Рисуем скайбокс.
            camGo.AddComponent<AudioListener>(); // Слушатель звука.
            // Скайбокс.
            Texture2D stars = Resources.Load<Texture2D>("Prototype/starfield"); // Звёзды.
            Shader skyShader = Shader.Find("Skybox/Panoramic"); // Панорамный скайбокс.
            if (skyShader != null && stars != null) // Если всё на месте.
            {
                Material sky = new Material(skyShader); // Материал.
                sky.SetTexture("_MainTex", stars); // Текстура.
                sky.SetFloat("_Mapping", 1f); sky.SetFloat("_ImageType", 0f); sky.SetFloat("_Exposure", 1.25f); // Панорама 360.
                RenderSettings.skybox = sky; // Назначаем.
            }
            RenderSettings.ambientMode = AmbientMode.Flat; // Плоский ambient.
            RenderSettings.ambientLight = new Color(0.19f, 0.21f, 0.27f); // Холодный свет.
            RenderSettings.fog = false; // Без тумана.
            // Свет.
            GameObject lightGo = new GameObject("MenuSun"); // Солнце.
            lightGo.transform.rotation = Quaternion.Euler(38f, -35f, 0f); // Направление.
            Light sun = lightGo.AddComponent<Light>(); // Компонент.
            sun.type = LightType.Directional; sun.color = new Color(1f, 0.93f, 0.82f); sun.intensity = 1.45f; sun.shadows = LightShadows.Soft; // Тёплый свет с тенями.
            // Земля.
            Texture2D earthTex = Resources.Load<Texture2D>("Prototype/earth_albedo"); // Текстура NASA.
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); // Unlit, чтобы Земля всегда была яркой.
            Material earthMat = unlit != null ? new Material(unlit) : new Material(RuntimeKit.LitShader()); // Материал.
            if (earthMat.HasProperty("_BaseMap") && earthTex != null) earthMat.SetTexture("_BaseMap", earthTex); // Текстура.
            if (earthMat.HasProperty("_MainTex") && earthTex != null) earthMat.SetTexture("_MainTex", earthTex); // Запасное свойство.
            if (earthMat.HasProperty("_BaseColor")) earthMat.SetColor("_BaseColor", Color.white); // Белый.
            GameObject earth = RuntimeKit.Primitive(PrimitiveType.Sphere, "MenuEarth", transform, new Vector3(38f, 24f, 58f), Vector3.one * 9.5f, earthMat, 0, false); // Земля справа-сверху.
            earth.transform.rotation = Quaternion.Euler(18f, 35f, -22f); // Ракурс.
            earth.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; // Без теней.
            // Плоская Луна: ровная поверхность с процедурным реголитом (верх плоскости на y=2, как раньше у сферы).
            Material moonMat = RuntimeKit.Lit("MenuMoon", Color.white, 0f, 0.08f); // Материал реголита (цвет — в текстуре).
            PlanetTerrain.ApplyRegolithTexture(moonMat, 1969, new Color(0.66f, 0.68f, 0.72f)); // Та же процедурная лунная текстура, что и в игре.
            if (moonMat.HasProperty("_BaseMap")) moonMat.SetTextureScale("_BaseMap", new Vector2(14f, 12f)); // Тайлинг на большой плоскости.
            GameObject moon = RuntimeKit.Primitive(PrimitiveType.Cube, "MenuMoon", transform, new Vector3(0f, 1.5f, 40f), new Vector3(260f, 1f, 220f), moonMat, 0, false); // Плоская плита-горизонт.
            moon.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; // Тени не нужны.
            // Пара камней Kenney у горизонта для силуэта.
            RuntimeKit.Kenney("SpaceKit", "rock_largeA", transform, new Vector3(-7f, 1.98f, 6f), 2.5f, Quaternion.Euler(0f, 35f, 0f)); // Камень слева на поверхности.
            RuntimeKit.Kenney("SpaceKit", "rocks_smallA", transform, new Vector3(6.5f, 1.98f, 8f), 2.2f, Quaternion.Euler(0f, -40f, 0f)); // Камни справа.
            RuntimeKit.Kenney("SpaceKit", "rock_crystals", transform, new Vector3(10.5f, 1.93f, 12f), 1.6f, Quaternion.Euler(0f, 15f, 0f)); // Кристаллы.
            RuntimeKit.Kenney("CarKit", "van", transform, new Vector3(8.2f, 1.86f, 13.5f), 1.35f, Quaternion.Euler(0f, -35f, 0f)); // Фургон Kenney справа — тематический силуэт.
        }

        // Строит Canvas и главное меню.
        void BuildUi()
        {
            GameObject canvasGo = new GameObject("MenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Canvas.
            canvasGo.transform.SetParent(transform, false); // Дочерний меню.
            _canvas = canvasGo.GetComponent<Canvas>(); // Компонент.
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 10; // Поверх 3D-фона.
            CanvasScaler sc = canvasGo.GetComponent<CanvasScaler>(); // Масштабирование.
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // 1920×1080.
            // Левая полупрозрачная панель под заголовок и кнопки.
            RuntimeKit.UiPanel("LeftShade", canvasGo.transform, new Color(0.02f, 0.04f, 0.08f, 0.78f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(760f, 0f)); // Полоса слева.
            _mainPanel = RuntimeKit.UiPanel("MainPanel", canvasGo.transform, new Color(0f, 0f, 0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(92f, -90f), new Vector2(560f, 900f)); // Колонка меню.
            RuntimeKit.UiText("Kicker", _mainPanel, "КООПЕРАТИВНАЯ ЭКСПЕДИЦИЯ · UNITY 6.7 LTS", RuntimeKit.UiFont(), 18, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -56f), new Vector2(600f, -20f)); // Надзаголовок.
            RuntimeKit.UiText("Title", _mainPanel, "ЛУННЫЙ\nФУРГОН", RuntimeKit.UiFont(), 72, new Color(0.98f, 0.95f, 0.88f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -214f), new Vector2(620f, -68f), true); // Заголовок.
            RuntimeKit.UiText("Subtitle", _mainPanel, "Плоская Луна, дорога с чекпоинтами, обычный фургон,\nкоторый летает в космос. Один экипаж. Одна дорога.", RuntimeKit.UiFont(), 20, new Color(0.82f, 0.86f, 0.92f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -286f), new Vector2(560f, -226f)); // Подзаголовок.
            // Кнопки. Если есть сохранение — первой показываем «Продолжить».
            float y = 370f; // Стартовая Y кнопок.
            if (SaveSystem.HasSave()) // Есть сохранение.
            {
                UiWidgets.MakeButton(_mainPanel, "ПРОДОЛЖИТЬ", 0f, y, 460f, 60f, () => { GameSession.ContinueGame(); }, 24); // Продолжить.
                y += 74f; // Сдвиг.
            }
            UiWidgets.MakeButton(_mainPanel, "ОДИНОЧНАЯ ИГРА", 0f, y, 460f, 60f, () => GameSession.StartNewGame(), 24); // Новая одиночная игра.
            y += 74f;
            UiWidgets.MakeButton(_mainPanel, "СОЗДАТЬ ИГРУ  ·  ХОСТ", 0f, y, 460f, 60f, OpenRoom, 24); // Комната хоста (задел под мультиплеер).
            y += 74f;
            UiWidgets.MakeButton(_mainPanel, "ПЕРСОНАЖ", 0f, y, 460f, 60f, OpenCharacter, 24); // v0.26: кастомизация внешности, одежды и ника с 3D-превью.
            y += 74f;
            UiWidgets.MakeButton(_mainPanel, "НАСТРОЙКИ", 0f, y, 460f, 60f, OpenSettings, 24); // Настройки.
            y += 74f;
            UiWidgets.MakeButton(_mainPanel, "ВЫЙТИ", 0f, y, 460f, 60f, () => Application.Quit(), 24); // Выход.
            RuntimeKit.UiText("Footer", _mainPanel, "v0.26.0 · персонаж: внешность, гражданская одежда под скафандром, 3D-превью, профиль в PlayerPrefs, сеть и 3D-ник · 8 км, 4 биома", RuntimeKit.UiFont(), 15, Muted, TextAnchor.LowerLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 10f), new Vector2(600f, 40f)); // Подвал.

            // Панель «Создать игру».
            _roomPanel = RuntimeKit.UiPanel("RoomPanel", canvasGo.transform, new Color(0f, 0f, 0f, 0.72f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); // Затемнение.
            RectTransform room = RuntimeKit.UiPanel("Room", _roomPanel, new Color(0.05f, 0.09f, 0.15f, 0.985f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(920f, 640f)); // Центральная панель.
            RuntimeKit.UiText("Title", room, "СЕТЕВАЯ ИГРА · КОМНАТА ХОСТА", RuntimeKit.UiFont(), 30, Accent, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -76f), new Vector2(-44f, -28f)); // Заголовок.
            RuntimeKit.UiText("Info", room, "Комната создана локально. Сетевой слой (Fish-Net, Radmin/Hamachi и Steam-приглашения) будет подключён на следующем этапе — сейчас слоты 2–4 зарезервированы, а запуск идёт в одиночном прототипе на вашем ПК.", RuntimeKit.UiFont(), 19, Ink, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(44f, -176f), new Vector2(-44f, -96f)); // Текст.
            string[] slots = { "ХОСТ  ·  вы  ·  готов", "ИГРОК 2  ·  свободно  ·  ожидание сети", "ИГРОК 3  ·  свободно  ·  ожидание сети", "ИГРОК 4  ·  свободно  ·  ожидание сети" }; // Слоты.
            for (int i = 0; i < slots.Length; i++) // Рисуем строки слотов.
            {
                RuntimeKit.UiPanel("Slot" + i, room, new Color(0.10f, 0.15f, 0.23f, 0.95f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(44f, -226f - i * 62f), new Vector2(832f, 50f)); // Строка.
                RuntimeKit.UiText("SlotText" + i, room, slots[i], RuntimeKit.UiFont(), 20, i == 0 ? Accent : Ink, TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(62f, -236f - i * 62f), new Vector2(860f, -190f - i * 62f)); // Текст строки.
            }
            UiWidgets.MakeButton(room, "ЗАПУСТИТЬ ИГРУ (ЛОКАЛЬНО)", 44f, 520f, 380f, 54f, () => { _roomPanel.gameObject.SetActive(false); GameSession.StartNewGame(); }, 21); // Запуск.
            UiWidgets.MakeButton(room, "← НАЗАД", 446f, 520f, 180f, 54f, CloseRoom, 21); // Назад.
            RuntimeKit.UiText("RoomFooter", room, "Сетевая комната и приглашения появятся в следующем обновлении прототипа.", RuntimeKit.UiFont(), 15, Muted, TextAnchor.LowerRight, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(44f, 24f), new Vector2(-44f, 58f)); // Примечание.
            _roomPanel.gameObject.SetActive(false); // Скрыта.

            // Экран «Персонаж» (v0.26): кастомизация внешности/одежды/ника с живым 3D-превью.
            GameObject charGo = new GameObject("CharacterCustomization"); // Объект экрана.
            charGo.transform.SetParent(canvasGo.transform, false); // В Canvas.
            _character = charGo.AddComponent<CharacterCustomizationPanel>(); // Компонент.
            _character.Build(canvasGo.transform, transform, null); // Строим UI + 3D-сцену превью.

            // Панель настроек (создаётся последней, чтобы быть поверх).
            GameObject sp = new GameObject("SettingsPanel"); // Объект панели.
            sp.transform.SetParent(canvasGo.transform, false); // В Canvas.
            _settings = sp.AddComponent<SettingsPanel>(); // Компонент.
            _settings.Build(canvasGo.transform, null); // Строим (закрытие обрабатывает MainMenuController).
        }

        // Открывает экран «Персонаж» (v0.26).
        public void OpenCharacter()
        {
            if (_roomPanel != null) _roomPanel.gameObject.SetActive(false); // Комнату прячем.
            if (_settings != null && _settings.IsOpen) _settings.Close(); // Настройки прячем.
            if (_character != null) _character.Open(); // Показываем кастомизацию с 3D-превью.
        }

        // Открывает настройки.
        void OpenSettings()
        {
            _roomPanel.gameObject.SetActive(false); // Комнату прячем.
            if (_character != null && _character.IsOpen) _character.Close(); // Экран персонажа прячем.
            _settings.Open(); // Настройки поверх.
        }

        // Открывает панель комнаты.
        void OpenRoom()
        {
            _settings.Close(); // Настройки прячем, если были открыты.
            if (_character != null && _character.IsOpen) _character.Close(); // Экран персонажа прячем.
            _roomPanel.gameObject.SetActive(true); // Показываем комнату.
            _roomPanel.SetAsLastSibling(); // Поверх меню (но под настройками, если их открыть).
        }

        // Закрывает панель комнаты.
        void CloseRoom()
        {
            _roomPanel.gameObject.SetActive(false); // Прячем.
        }

        // Esc закрывает настройки или комнату.
        void Update()
        {
            if (SettingsPanelEscapeConsumed()) return; // Esc только что отменил переназначение — не закрываем панель.
            bool esc = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame; // Нажат Esc.
            if (!esc) return; // Не нажат.
            if (_character != null && _character.IsOpen) { _character.Close(); return; } // Закрываем экран персонажа.
            if (_settings != null && _settings.IsOpen) { _settings.Close(); return; } // Закрываем настройки.
            if (_roomPanel != null && _roomPanel.gameObject.activeSelf) { CloseRoom(); return; } // Закрываем комнату.
        }

        // Проверяет, что Esc был съеден панелью настроек в этом кадре.
        bool SettingsPanelEscapeConsumed()
        {
            return _settings != null && (_settings.AwaitingRebind || _settings.ConsumedEscapeThisFrame); // Ждём клавишу или только что отменили.
        }
    }
}
