using System; // Enum, Action.
using System.Reflection; // PropertyInfo/FieldInfo для настроек URP через рефлексию.
using UnityEngine; // PlayerPrefs, Screen, QualitySettings, Application.
using UnityEngine.InputSystem; // Keyboard, Key.
using UnityEngine.InputSystem.Controls; // KeyControl.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Действия, для которых можно переназначить клавишу в настройках управления.</summary>
    public enum GameAction
    {
        Forward, Back, Left, Right, Jump, Sprint, Interact, Inventory, Helmet, Door, Radio, Map, SelfRight
    }

    /// <summary>Настройки игры: звук, графика, управление, привязки клавиш. Хранятся в PlayerPrefs.</summary>
    public static class GameSettings
    {
        // --- Звук (0..1) ---
        public static float MasterVolume = 1f; // Общая громкость.
        public static float MusicVolume = 0.8f; // Музыка/радио.
        public static float SfxVolume = 0.9f; // Эффекты (задел).
        public static float VoiceVolume = 1f; // Голосовой чат (задел).

        // --- Управление ---
        public static float MouseSensitivity = 0.115f; // Чувствительность мыши (рад на пиксель).
        public static bool InvertMouse = false; // Инверсия оси Y.

        // --- Графика ---
        public static int ResolutionIndex = -1; // Индекс выбранного разрешения (-1 = текущее).
        public static int QualityIndex = 2; // 0 Низкое, 1 Среднее, 2 Высокое, 3 Ультра.
        public static event Action<int> OnQualityChanged; // Событие смены пресета графики (реальное время): на него подписан менеджер окружения.
        public static int FpsIndex = 2; // Индекс в FpsOptions.

        public static readonly string[] QualityNames = { "Низкое", "Среднее", "Высокое", "Ультра" }; // Подписи качества.
        // v0.46: стабильные каскады теней и дальность (единые для всех пресетов; ShadowDistance растёт по пресетам в EnvQualityProfile).
        public const int ShadowCascadeCount = 4; // Всегда 4 каскада — ровные границы теней без «прыжков» при повороте камеры.
        public const float ShadowCascadeBorder = 0.15f; // Плавное смешивание соседних каскадов (Cascade Border).
        public const float ShadowDepthBias = 1.2f; // Depth Bias 1.0–1.5 — убирает shadow acne на склонах Terrain.
        public const float ShadowNormalBias = 1.0f; // Normal Bias 1.0 — без полосатой ряби на рельефе.
        public static readonly Vector3 ShadowCascade4Split = new Vector3(0.10f, 0.25f, 0.50f); // Распределение 4 каскадов (10% / 25% / 50% / 100% дальности).
        public static readonly int[] FpsOptions = { 30, 60, 90, 120, 144, 240, -1 }; // Ограничение FPS (-1 = без ограничения).
        public static readonly Vector2Int[] Resolutions = // Доступные разрешения (оконный режим).
        {
            new Vector2Int(1280, 720), new Vector2Int(1600, 900), new Vector2Int(1920, 1080),
            new Vector2Int(2560, 1440), new Vector2Int(3840, 2160)
        };

        // Действия в том порядке, в котором они показываются в настройках.
        public static readonly GameAction[] Actions =
        {
            GameAction.Forward, GameAction.Back, GameAction.Left, GameAction.Right, GameAction.Jump, GameAction.Sprint,
            GameAction.Interact, GameAction.Inventory, GameAction.Helmet, GameAction.Radio, GameAction.Map, GameAction.SelfRight
        };

        // Русские подписи действий для меню настроек.
        public static string ActionLabel(GameAction a)
        {
            switch (a)
            {
                case GameAction.Forward: return "Вперёд";
                case GameAction.Back: return "Назад";
                case GameAction.Left: return "Влево";
                case GameAction.Right: return "Вправо";
                case GameAction.Jump: return "Прыжок / ручник";
                case GameAction.Sprint: return "Бег";
                case GameAction.Interact: return "Взаимодействие (E)";
                case GameAction.Inventory: return "Рюкзак";
                case GameAction.Helmet: return "Шлем";
                case GameAction.Door: return "Боковая дверь";
                case GameAction.Radio: return "Радио";
                case GameAction.Map: return "Орбитальная карта";
                case GameAction.SelfRight: return "Поставить фургон на колёса";
            }
            return a.ToString();
        }

        // Клавиши по умолчанию.
        static Key DefaultKey(GameAction a)
        {
            switch (a)
            {
                case GameAction.Forward: return Key.W;
                case GameAction.Back: return Key.S;
                case GameAction.Left: return Key.A;
                case GameAction.Right: return Key.D;
                case GameAction.Jump: return Key.Space;
                case GameAction.Sprint: return Key.LeftShift;
                case GameAction.Interact: return Key.E;
                case GameAction.Inventory: return Key.Tab;
                case GameAction.Helmet: return Key.H;
                case GameAction.Door: return Key.G;
                case GameAction.Radio: return Key.Q;
                case GameAction.Map: return Key.M;
                case GameAction.SelfRight: return Key.R;
            }
            return Key.None;
        }

        static Key[] _keys; // Текущие привязки (индекс = (int)GameAction).

        // Загружает настройки из PlayerPrefs (вызывается при старте меню/игры).
        public static void Load()
        {
            MasterVolume = PlayerPrefs.GetFloat("lv_vol_master", 1f); // Громкость.
            MusicVolume = PlayerPrefs.GetFloat("lv_vol_music", 0.8f);
            SfxVolume = PlayerPrefs.GetFloat("lv_vol_sfx", 0.9f);
            VoiceVolume = PlayerPrefs.GetFloat("lv_vol_voice", 1f);
            MouseSensitivity = PlayerPrefs.GetFloat("lv_mouse_sens", 0.115f); // Чувствительность.
            InvertMouse = PlayerPrefs.GetInt("lv_mouse_invert", 0) == 1; // Инверсия.
            ResolutionIndex = PlayerPrefs.GetInt("lv_res_index", -1); // Разрешение.
            QualityIndex = Mathf.Clamp(PlayerPrefs.GetInt("lv_quality", 2), 0, 3); // Качество.
            FpsIndex = Mathf.Clamp(PlayerPrefs.GetInt("lv_fps", 2), 0, FpsOptions.Length - 1); // Лимит FPS.
            _keys = new Key[Enum.GetValues(typeof(GameAction)).Length]; // Массив по числу значений enum (индексы = (int)GameAction, включая неиспользуемую Door).
            for (int i = 0; i < _keys.Length; i++) _keys[i] = Key.None; // По умолчанию — без клавиши.
            foreach (GameAction a in Actions) _keys[(int)a] = (Key)PlayerPrefs.GetInt("lv_key_" + a, (int)DefaultKey(a)); // Читаем настройку или default.
            if (_keys[(int)GameAction.Door] == Key.None) _keys[(int)GameAction.Door] = DefaultKey(GameAction.Door); // Неиспользуемое действие — на всякий случай.
        }

        // Сохраняет все настройки в PlayerPrefs.
        public static void Save()
        {
            PlayerPrefs.SetFloat("lv_vol_master", MasterVolume);
            PlayerPrefs.SetFloat("lv_vol_music", MusicVolume);
            PlayerPrefs.SetFloat("lv_vol_sfx", SfxVolume);
            PlayerPrefs.SetFloat("lv_vol_voice", VoiceVolume);
            PlayerPrefs.SetFloat("lv_mouse_sens", MouseSensitivity);
            PlayerPrefs.SetInt("lv_mouse_invert", InvertMouse ? 1 : 0);
            PlayerPrefs.SetInt("lv_res_index", ResolutionIndex);
            PlayerPrefs.SetInt("lv_quality", QualityIndex);
            PlayerPrefs.SetInt("lv_fps", FpsIndex);
            if (_keys != null) for (int i = 0; i < Actions.Length; i++) PlayerPrefs.SetInt("lv_key_" + Actions[i], (int)_keys[i]);
            PlayerPrefs.Save();
        }

        // Возвращает клавишу для действия.
        public static Key KeyFor(GameAction a)
        {
            if (_keys == null) Load(); // На всякий случай.
            return _keys[(int)a];
        }

        // Назначает новую клавишу действию и сохраняет настройки.
        public static void SetKey(GameAction a, Key key)
        {
            if (_keys == null) Load();
            _keys[(int)a] = key;
            Save();
        }

        // Тестовый ввод для автотестов (в обычной игре — null): позволяет прогонять сценарии без физической клавиатуры.
        public static System.Collections.Generic.HashSet<GameAction> SimHeld; // Виртуально удерживаемые действия.
        public static System.Collections.Generic.HashSet<GameAction> SimPressed; // Виртуально нажатые в этом кадре действия.
        public static bool SimSeatPressed; // v0.39: тестовое нажатие фиксированной клавиши посадки/выхода из кресла (F).

        // v0.39: фиксированная клавиша посадки в кресло водителя/пассажира и выхода из него — строго F (KeyCode.F / Key.F).
        // Не привязана к переназначаемому действию Interact (E), чтобы E/ЛКМ в кресле работали только с кнопками приборной панели.
        public static bool SeatPressed()
        {
            if (SimSeatPressed) return true; // Тестовое нажатие.
            Keyboard k = Keyboard.current; // Текущая клавиатура.
            if (k == null) return false; // Нет клавиатуры.
            KeyControl f = k.fKey; // Физическая клавиша F (KeyCode.F).
            return f != null && f.wasPressedThisFrame; // Нажата в этом кадре.
        }

        // v0.40: единый контроллер обзора для пешего персонажа, салона, водительского и пассажирского кресел.
        // Возвращает приращение угла наклона камеры (X-эйлер) по вертикальной дельте мыши с учётом настройки «Инверсия мыши».
        // Используется везде одинаково: камера смотрит как LookRotation(...) * Euler(-pitch, 0, 0), поэтому неинвертированная
        // мышь вверх (deltaY > 0) поднимает взгляд (камера X увеличивается) — и пешком, и в салоне, и за рулём/на пассажирском кресле.
        public static float MouseLookPitchDelta(float rawDeltaY)
        {
            return (InvertMouse ? 1f : -1f) * rawDeltaY * MouseSensitivity; // При инверсии знак противоположный.
        }

        // v0.40: тестовое приращение мыши за кадр (0 — читаем реальную мышь Input System).
        public static Vector2 SimMouseDelta = Vector2.zero;

        // Единое чтение дельты мыши для всех камер (пешком, салон, кресла водителя и пассажира).
        public static Vector2 ReadMouseDelta()
        {
            if (SimMouseDelta.sqrMagnitude > 0f) return SimMouseDelta; // Тестовый ввод.
            return Mouse.current != null ? Mouse.current.delta.ReadValue() : Vector2.zero; // Реальная мышь.
        }

        // v0.41: тестовое нажатие «Далее» в обучении (Enter/NumpadEnter/N).
        public static bool SimTutorialNextPressed = false;

        // v0.41: переключение шага обучения с клавиатуры — Enter, NumpadEnter или N (работает на ходу, не забирая управление).
        public static bool TutorialNextPressed()
        {
            if (SimTutorialNextPressed) return true; // Тестовый ввод.
            if (Keyboard.current == null) return false; // Нет клавиатуры.
            return Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame || Keyboard.current.nKey.wasPressedThisFrame;
        }

        // Горизонтальная дельта обзора (yaw) — тоже единая для всех камер.
        public static float MouseLookYawDelta(float rawDeltaX)
        {
            return rawDeltaX * MouseSensitivity; // Влево-вправо без инверсии.
        }

        // Нажата ли клавиша действия в этом кадре.
        public static bool Pressed(GameAction a)
        {
            if (SimPressed != null && SimPressed.Contains(a)) return true; // Тестовое нажатие.
            Keyboard k = Keyboard.current; // Текущая клавиатура.
            if (k == null) return false;
            KeyControl ctrl = k[KeyFor(a)]; // Контрол нужной клавиши.
            return ctrl != null && ctrl.wasPressedThisFrame;
        }

        // Удерживается ли клавиша действия.
        public static bool Held(GameAction a)
        {
            if (SimHeld != null && SimHeld.Contains(a)) return true; // Тестовое удержание.
            Keyboard k = Keyboard.current;
            if (k == null) return false;
            KeyControl ctrl = k[KeyFor(a)];
            return ctrl != null && ctrl.isPressed;
        }

        // Красивая подпись клавиши для интерфейса.
        public static string KeyLabel(Key k)
        {
            switch (k)
            {
                case Key.Space: return "Пробел";
                case Key.LeftShift: return "Левый Shift";
                case Key.RightShift: return "Правый Shift";
                case Key.LeftCtrl: return "Левый Ctrl";
                case Key.RightCtrl: return "Правый Ctrl";
                case Key.LeftAlt: return "Левый Alt";
                case Key.RightAlt: return "Правый Alt";
                case Key.Enter: return "Enter";
                case Key.Escape: return "Esc";
                case Key.Backspace: return "Backspace";
                case Key.Tab: return "Tab";
                case Key.UpArrow: return "Стрелка вверх";
                case Key.DownArrow: return "Стрелка вниз";
                case Key.LeftArrow: return "Стрелка влево";
                case Key.RightArrow: return "Стрелка вправо";
                case Key.None: return "—";
            }
            return k.ToString();
        }

        // Применяет звук и управление (вызывается при загрузке и изменении ползунков «Настройки -> Аудио»).
        // Громкости Master / Music / SFX / VoiceChat пересчитываются в дБ (20·log10) и идут в группы MainAudioMixer.
        public static void ApplyAudioAndControls()
        {
            AudioManager.ApplyVolumes(); // Микшер: Master, SFX, Music, VoiceChat (логарифмический пересчёт в децибелы; 0.0001 → -80 дБ).
        }

        // Применяет лимит FPS.
        public static void ApplyFps()
        {
            int fps = FpsOptions[Mathf.Clamp(FpsIndex, 0, FpsOptions.Length - 1)]; // Выбранный лимит.
            QualitySettings.vSyncCount = 0; // Чтобы targetFrameRate работал, VSync выключаем.
            Application.targetFrameRate = fps; // -1 = без ограничения.
        }

        // Применяет качество графики: тени, LOD Bias, свет, анизотропия, URP render scale/shadow settings (через рефлексию)
        // и уведомляет менеджер окружения (LOD рельефа, декор, огни, частицы, туман, постобработка) для смены в реальном времени.
        public static void ApplyQuality()
        {
            EnvQualityProfile q = EnvironmentQuality.Get(QualityIndex); // Профиль текущего пресета (0 Низкое … 3 Ультра).
            QualitySettings.lodBias = q.LodBias; // Агрессивность LOD: Low 0.55 (ранний переход на простые модели) … Ultra 1.6.
            QualitySettings.maximumLODLevel = q.MaxLODLevel; // Low = 1: все LODGroup сразу показывают упрощённый LOD (лёгкая геометрия).
            QualitySettings.terrainTreeDistance = q.TreeDistance; // Глобальная дальность деревьев Terrain (Low 75 … Ultra 460 м); детальные дистанции Terrain применяет WorldQualityManager через PlanetTerrain.SetQuality.
            QualitySettings.shadows = q.ShadowQuality; // Тени: HardOnly на Low/Medium, All (мягкие) на High/Ultra.
            QualitySettings.shadowDistance = q.ShadowDistance; // Дальность теней (v0.46: 150–260 м на всех пресетах, чтобы тени гор не обрезались у игрока).
            QualitySettings.shadowCascades = ShadowCascadeCount; // v0.46: стабильные 4 каскада на всех пресетах.
            QualitySettings.shadowProjection = ShadowProjection.StableFit; // Стабильная проекция теней (не «плывут» при повороте камеры).
            QualitySettings.shadowResolution = (ShadowResolution)Mathf.Clamp(q.ShadowResolutionLevel, 0, 3); // Разрешение теней.
            QualitySettings.pixelLightCount = q.PixelLightCount; // Сколько точечных источников учитывает рендер.
            QualitySettings.antiAliasing = QualityIndex >= 3 ? 4 : (QualityIndex == 2 ? 2 : 0); // MSAA для встроенного рендера.
            QualitySettings.anisotropicFiltering = QualityIndex == 0 ? AnisotropicFiltering.Disable : (QualityIndex == 1 ? AnisotropicFiltering.Enable : AnisotropicFiltering.ForceEnable); // Анизотропия.
            QualitySettings.realtimeReflectionProbes = QualityIndex >= 2; // Реалтайм-пробы отражений только на High/Ultra.
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline; // Текущий URP-ассет.
            if (rp != null)
            {
                Type t = rp.GetType(); // Тип ассета.
                SetUrpProp(t, rp, "renderScale", QualityIndex == 0 ? 0.7f : (QualityIndex == 1 ? 0.85f : (QualityIndex == 2 ? 1.0f : 1.2f))); // 0.7 / 0.85 / 1.0 / 1.2.
                SetUrpProp(t, rp, "shadowDistance", q.ShadowDistance); // Дублируем дальность теней в URP (основной источник для URP-каскадов).
                SetUrpProp(t, rp, "shadowCascadeCount", ShadowCascadeCount); // v0.46: всегда 4 каскада URP.
                SetUrpProp(t, rp, "cascade4Split", ShadowCascade4Split); // Стабильное распределение каскадов (10/25/50/100%).
                SetUrpProp(t, rp, "cascadeBorder", ShadowCascadeBorder); // Плавный переход между каскадами (Cascade Border 0.15).
                SetUrpProp(t, rp, "shadowDepthBias", ShadowDepthBias); // Depth Bias 1.2 — без shadow acne на склонах Terrain.
                SetUrpProp(t, rp, "shadowNormalBias", ShadowNormalBias); // Normal Bias 1.0 — без полосатой ряби.
                SetUrpProp(t, rp, "conservativeEnclosingSphere", true); // Stable Fit: консервативная охватывающая сфера каскадов — границы не дёргаются при повороте камеры.
                SetUrpProp(t, rp, "mainLightShadowmapResolution", QualityIndex == 0 ? 512 : (QualityIndex == 1 ? 1024 : (QualityIndex == 2 ? 2048 : 4096))); // Карта теней основного света.
                SetUrpProp(t, rp, "supportsHDR", QualityIndex >= 2); // HDR на High/Ultra.
                SetUrpProp(t, rp, "msaaSampleCount", QualityIndex >= 3 ? 4 : (QualityIndex == 2 ? 2 : 1)); // MSAA URP.
            }
            OnQualityChanged?.Invoke(QualityIndex); // Менеджер окружения применяет пресет в реальном времени.
        }

        // Устанавливает свойство (или поле) URP-ассета через рефлексию; ошибки игнорируются, чтобы не ломать игру.
        static void SetUrpProp(Type t, object rp, string name, object value)
        {
            try // Безопасно.
            {
                PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance); // Свойство.
                if (p != null && p.CanWrite) { p.SetValue(rp, value); return; } // Записываем свойство.
                FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance); // Поле.
                if (f != null) f.SetValue(rp, value); // Записываем поле.
            }
            catch { /* Свойство может отсутствовать в другой версии URP — не страшно. */ }
        }

        // Применяет выбранное разрешение (оконный режим).
        public static void ApplyResolution()
        {
            int idx = ResolutionIndex; // Индекс.
            if (idx < 0) idx = FindResolutionIndex(Screen.width, Screen.height); // Если не выбран — ближайшее к текущему.
            Vector2Int r = Resolutions[Mathf.Clamp(idx, 0, Resolutions.Length - 1)]; // Размер.
            if (Screen.width != r.x || Screen.height != r.y) Screen.SetResolution(r.x, r.y, FullScreenMode.Windowed); // Меняем, если отличается.
        }

        // Находит ближайшее разрешение из списка к текущему.
        public static int FindResolutionIndex(int w, int h)
        {
            int best = 0; int bestDelta = int.MaxValue; // Лучший индекс и разница.
            for (int i = 0; i < Resolutions.Length; i++) // Перебираем.
            {
                int d = Mathf.Abs(Resolutions[i].x - w) + Mathf.Abs(Resolutions[i].y - h); // Манхэттенское расстояние.
                if (d < bestDelta) { bestDelta = d; best = i; } // Запоминаем ближайшее.
            }
            return best; // Результат.
        }

        // Применяет все настройки сразу.
        public static void ApplyAll()
        {
            if (_keys == null) Load(); // Гарантируем загрузку.
            ApplyAudioAndControls(); // Звук.
            ApplyQuality(); // Качество.
            ApplyFps(); // FPS.
            if (ResolutionIndex >= 0) ApplyResolution(); // Разрешение меняем только если игрок явно выбрал его в настройках.
        }
    }
}
