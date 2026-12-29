using UnityEngine; // Screen, FullScreenMode, PlayerPrefs, GameObject, RuntimeInitializeOnLoadMethod.
using UnityEngine.SceneManagement; // SceneManager, Scene, LoadSceneMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.58: единый глобальный контроллер экрана для всех сцен (MainMenu, GameScene, LunarVan_Prototype и любых других из Build Settings).
    /// • Постоянный DontDestroyOnLoad-менеджер подписан на SceneManager.sceneLoaded и при каждой загрузке сцены подтверждает и применяет
    ///   только сохранённые игроком ширину/высоту и режим экрана (FullScreenWindow / ExclusiveFullScreen).
    /// • Если игрок ещё не менял настройки экрана вручную — при первом запуске на любой сцене ставится текущее нативное разрешение
    ///   рабочего стола (Screen.currentResolution) в режиме FullScreenWindow.
    /// • Никаких жёстких сбросов в оконный режим/1280×720 в Awake/Start/OnSceneLoaded нет.
    /// </summary>
    public class DisplaySettingsApplier : MonoBehaviour
    {
        public const string PrefCustom = "lv_display_custom"; // 1 — игрок вручную сохранил разрешение/режим.
        public const string PrefWidth = "lv_display_width"; // Сохранённая ширина, px.
        public const string PrefHeight = "lv_display_height"; // Сохранённая высота, px.
        public const string PrefMode = "lv_display_mode"; // Сохранённый FullScreenMode (int).
        public const int DefaultWidth = 1920; // Запасная ширина, если Screen.currentResolution недоступно (например, batchmode).
        public const int DefaultHeight = 1080; // Запасная высота.

        static DisplaySettingsApplier _instance; // Единственный постоянный менеджер.
        public static DisplaySettingsApplier Instance => _instance; // Доступ для тестов/отладки.
        public static int AppliedWidth { get; private set; } // Последняя применённая ширина.
        public static int AppliedHeight { get; private set; } // Последняя применённая высота.
        public static FullScreenMode AppliedMode { get; private set; } = FullScreenMode.FullScreenWindow; // Последний применённый режим.
        public static int ApplyCount { get; private set; } // Сколько раз применялись настройки экрана (диагностика).
        public static int LastSceneApplyFrame { get; private set; } = -1; // Кадр последнего применения при загрузке сцены.

        // Создаёт постоянный менеджер до загрузки первой сцены (работает при любом старте игры и перезапуске сцены).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (_instance != null) return; // Уже создан.
            GameObject go = new GameObject("DisplaySettingsApplier"); // Объект-менеджер.
            DontDestroyOnLoad(go); // Переживает все загрузки сцен и рестарты.
            _instance = go.AddComponent<DisplaySettingsApplier>(); // Компонент.
        }

        void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(gameObject); return; } // Защита от дублей.
            _instance = this; DontDestroyOnLoad(gameObject); // Единственный экземпляр.
            SceneManager.sceneLoaded -= OnSceneLoaded; // Без двойной подписки.
            SceneManager.sceneLoaded += OnSceneLoaded; // Любая сцена из Build Settings.
        }

        void OnDestroy()
        {
            if (_instance == this) { SceneManager.sceneLoaded -= OnSceneLoaded; _instance = null; } // Отписка.
        }

        // Автоматическое применение сохранённых (или дефолтных нативных) настроек экрана при загрузке любой сцены.
        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ApplySavedDisplaySettings(); // Подтверждаем и применяем только сохранённые значения либо нативный дефолт.
            LastSceneApplyFrame = Time.frameCount; // Диагностика.
        }

        // Есть ли сохранённые вручную настройки экрана.
        public static bool HasCustomSettings => PlayerPrefs.GetInt(PrefCustom, 0) == 1;

        // Текущий сохранённый режим (или FullScreenWindow по умолчанию).
        public static FullScreenMode SavedMode
        {
            get
            {
                if (!HasCustomSettings) return FullScreenMode.FullScreenWindow; // До первого изменения — полный экран (окно без рамок).
                int m = PlayerPrefs.GetInt(PrefMode, (int)FullScreenMode.FullScreenWindow); // Сохранённый код.
                return m == (int)FullScreenMode.ExclusiveFullScreen ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.FullScreenWindow; // Только два поддерживаемых режима.
            }
        }

        // Текущий целевой режим экрана (для UI настроек).
        public static FullScreenMode CurrentMode => SavedMode;

        // Целевые параметры экрана: сохранённые игроком ИЛИ (если он ещё не менял) нативное разрешение рабочего стола + FullScreenWindow.
        public static void GetTargetDisplaySettings(out int width, out int height, out FullScreenMode mode)
        {
            if (HasCustomSettings) // Игрок уже сохранял настройки экрана — используем только их.
            {
                width = PlayerPrefs.GetInt(PrefWidth, 0); height = PlayerPrefs.GetInt(PrefHeight, 0); // Сохранённые ширина/высота.
                mode = SavedMode; // Сохранённый режим (FullScreenWindow / ExclusiveFullScreen).
                if (width < 320 || height < 240) { Resolution native = Screen.currentResolution; width = native.width >= 320 ? native.width : DefaultWidth; height = native.height >= 240 ? native.height : DefaultHeight; } // Страховка от битых значений.
                return; // Готово.
            }
            Resolution cur = Screen.currentResolution; // Текущее нативное разрешение рабочего стола (например, 1920×1080).
            width = cur.width >= 320 ? cur.width : DefaultWidth; // Ширина нативного разрешения.
            height = cur.height >= 240 ? cur.height : DefaultHeight; // Высота нативного разрешения.
            mode = FullScreenMode.FullScreenWindow; // По умолчанию — полноэкранный оконный режим (FullScreenWindow).
        }

        // Применяет сохранённые настройки (или нативный дефолт) к экрану; повторные вызовы с теми же параметрами не дёргают дисплей.
        public static void ApplySavedDisplaySettings(bool force = false)
        {
            int w, h; FullScreenMode m; GetTargetDisplaySettings(out w, out h, out m); // Целевые значения.
            ApplyDisplaySettings(w, h, m, force); // Применяем.
        }

        // Единая точка вызова Screen.SetResolution во всём проекте.
        public static void ApplyDisplaySettings(int width, int height, FullScreenMode mode, bool force = false)
        {
            width = Mathf.Clamp(width, 320, 7680); height = Mathf.Clamp(height, 240, 4320); // Защита от некорректных значений.
            mode = mode == FullScreenMode.ExclusiveFullScreen ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.FullScreenWindow; // Только FullScreenWindow / ExclusiveFullScreen.
            AppliedWidth = width; AppliedHeight = height; AppliedMode = mode; // Запоминаем применённые параметры.
            // В batchmode/без графики реальный переключатель дисплея недоступен — не вызываем системный SetResolution, но состояние подтверждаем.
            if (Application.isBatchMode) { ApplyCount++; return; }
            if (!force && Screen.width == width && Screen.height == height && Screen.fullScreenMode == mode) { ApplyCount++; return; } // Уже в нужном режиме — не сбрасываем окно/фуллскрин.
            Screen.SetResolution(width, height, mode); // Единственный вызов установки разрешения/режима экрана.
            ApplyCount++;
        }

        // Сохраняет выбор игрока (ширина × высота + FullScreenWindow/ExclusiveFullScreen) и сразу применяет его.
        public static void SaveCustomDisplaySettings(int width, int height, FullScreenMode mode, bool apply = true)
        {
            width = Mathf.Clamp(width, 320, 7680); height = Mathf.Clamp(height, 240, 4320); // Нормализация.
            mode = mode == FullScreenMode.ExclusiveFullScreen ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.FullScreenWindow; // Только два режима.
            PlayerPrefs.SetInt(PrefCustom, 1); PlayerPrefs.SetInt(PrefWidth, width); PlayerPrefs.SetInt(PrefHeight, height); PlayerPrefs.SetInt(PrefMode, (int)mode); // Сохраняем.
            PlayerPrefs.Save(); // Сразу на диск.
            if (apply) ApplyDisplaySettings(width, height, mode, true); // Применяем.
        }

        // Переключает режим FullScreenWindow ↔ ExclusiveFullScreen с сохранением текущих ширины/высоты.
        public static FullScreenMode ToggleFullScreenMode()
        {
            int w, h; FullScreenMode cur; GetTargetDisplaySettings(out w, out h, out cur); // Текущие параметры.
            FullScreenMode next = cur == FullScreenMode.ExclusiveFullScreen ? FullScreenMode.FullScreenWindow : FullScreenMode.ExclusiveFullScreen; // Следующий режим.
            SaveCustomDisplaySettings(w, h, next, true); // Сохраняем и применяем.
            return next; // Новый режим.
        }

        // Подпись режима для UI настроек.
        public static string ModeLabel(FullScreenMode mode) => mode == FullScreenMode.ExclusiveFullScreen ? "Эксклюзивный полный экран" : "Полноэкранное окно"; // Русская подпись.

        // Сброс сохранённых настроек экрана (для тестов/сброса): следующий запуск снова возьмёт нативное разрешение и FullScreenWindow.
        public static void ClearSavedDisplaySettings()
        {
            PlayerPrefs.DeleteKey(PrefCustom); PlayerPrefs.DeleteKey(PrefWidth); PlayerPrefs.DeleteKey(PrefHeight); PlayerPrefs.DeleteKey(PrefMode); PlayerPrefs.Save();
        }
    }
}
