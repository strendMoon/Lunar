using System; // Enum, Action.
using System.Reflection; // PropertyInfo/FieldInfo для настроек URP через рефлексию.
using System.IO;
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
        public const float DefaultMasterVolume = 0.7f; // v1.03: комфортная общая громкость по умолчанию — 70% (на 30% тише прежних 100%; ≈ −3.1 дБ в MainAudioMixer).
        public static float MasterVolume = DefaultMasterVolume; // Общая громкость (старт 0.7f; ползунок 0–100%).
        public static float MusicVolume = 0.8f; // Музыка/радио.
        public static float SfxVolume = 0.9f; // Эффекты (задел).
        public static float VoiceVolume = 1f; // v1.07/v1.61: громкость голоса напарников (входящий VoiceChat, 0..2 = 0–200%, по умолчанию 100%).
        public const float DefaultDialogueVolume = 0.85f; // v1.27: громкость сюжетных радиопереговоров/озвучки по умолчанию — 85%.
        public static float DialogueVolume = DefaultDialogueVolume; // v1.27: громкость всех реплик RadioVoiceProcessor (группа Dialogue), 0..1, ползунок «Диалоги» 0–100%.
        public static bool VoicePushToTalk = true; // v1.07: Push-to-Talk (Вкл по умолчанию); Выкл — постоянная передача с порогом активации.
        public static float MicGain = 1f; // v1.07: усиление микрофона 0..2 (ползунок «Громкость микрофона (усиление)» 0–200%).
        public static float VoiceActivationThreshold = 0.03f; // v1.07: порог отсечения фоновой тишины (RMS 0..1) в режиме постоянной передачи.
        public static string VoiceMicrophoneName = ""; // v1.60: выбранное имя микрофона из Microphone.devices ("" — первый доступный).
        public static int VoiceKeyCode = (int)Key.V; // v1.07: клавиша голосового чата (InputSystem Key.V = физическая V / русская М); <0 — кнопка мыши.
        public const int VoiceMouseLeft = -1, VoiceMouseRight = -2, VoiceMouseMiddle = -3, VoiceMouseForward = -4, VoiceMouseBack = -5; // v1.07: коды кнопок мыши для голосового чата.
        public static bool? SimVoiceKeyHeld; // v1.07: тестовое удержание клавиши голосового чата (в обычной игре null).

        // --- Управление ---
        public static float MouseSensitivity = 0.115f; // Чувствительность мыши (рад на пиксель).
        public static bool InvertMouse = false; // Инверсия оси Y.
        public static float CameraShake = 1f; // v0.98: сила покачивания камеры (Head Bobbing), 0 — полностью выключено, 1 — 100%.
        public const string CameraShakePrefKey = "lv_camera_shake"; // Ключ PlayerPrefs.
        public static string SettingsProfilePath => Path.Combine(Application.persistentDataPath, "settings_profile.json"); // Файл профиля настроек.
        [Serializable] public class SettingsProfileData { public double masterVolume, musicVolume, sfxVolume, voiceVolume, dialogueVolume, mouseSensitivity, cameraShake; public bool invertMouse; public int resolutionIndex, qualityIndex, fpsIndex; public bool voicePushToTalk; public double micGain, voiceActivationThreshold; public int voiceKey; public string voiceMicrophone; public int[] actionKeys; } // v1.60: + voiceMicrophone. // v0.98/v1.03/v1.07/v1.45: профиль настроек для файла (double — чистые значения; actionKeys — привязки клавиш по индексу GameAction).

        // --- Графика ---
        public static int ResolutionIndex = -1; // Индекс выбранного разрешения (-1 = текущее).
        public static int QualityIndex = 2; // 0 Низкое, 1 Среднее, 2 Высокое, 3 Ультра.
        public static bool MenuUltraOverride; // v1.36: в главном меню принудительно действует профиль Ультра (Bloom/метеорит) независимо от сохранённого QualityIndex.
        public static int EffectiveQualityIndex => MenuUltraOverride ? 3 : Mathf.Clamp(QualityIndex, 0, 3); // Фактический индекс для применения настроек (меню = 3, игра = выбор игрока).
        public static event Action<int> OnQualityChanged; // Событие смены пресета графики (реальное время): на него подписан менеджер окружения.
        public static int FpsIndex = 2; // Индекс в FpsOptions.

        public static readonly string[] QualityNames = { "Низкое", "Среднее", "Высокое", "Ультра" }; // Подписи качества.
        // v0.46/v0.63: стабильные каскады теней и единая дальность Shadow Distance = 200 м на всех пресетах (плавные длинные тени у горизонта; былетам в EnvQualityProfile).
        public const int ShadowCascadeCount = 4; // Всегда 4 каскада — ровные границы теней без «прыжков» при повороте камеры.
        public const float ShadowCascadeBorder = 0.15f; // Плавное смешивание соседних каскадов (Cascade Border).
        public const float ShadowDepthBias = 1.2f; // Depth Bias 1.0–1.5 — убирает shadow acne на склонах Terrain.
        public const float ShadowNormalBias = 1.0f; // Normal Bias 1.0 — без полосатой ряби на рельефе.
        public static readonly Vector3 ShadowCascade4Split = new Vector3(0.10f, 0.25f, 0.50f); // Распределение 4 каскадов (10% / 25% / 50% / 100% дальности).
        public static readonly int[] FpsOptions = { 30, 60, 90, 120, 144, 240, -1 }; // Ограничение FPS (-1 = без ограничения).
        public static readonly Vector2Int[] Resolutions = // Доступные разрешения для выбора в настройках (режим экрана задаётся отдельно: FullScreenWindow / ExclusiveFullScreen).
        {
            new Vector2Int(1280, 720), new Vector2Int(1600, 900), new Vector2Int(1920, 1080),
            new Vector2Int(2560, 1440), new Vector2Int(3840, 2160)
        };

        // Действия в том порядке, в котором они показываются в настройках.
        public static readonly GameAction[] Actions =
        {
            GameAction.Forward, GameAction.Back, GameAction.Left, GameAction.Right, GameAction.Jump, GameAction.Sprint,
            GameAction.Interact, GameAction.Inventory, GameAction.Radio, GameAction.Map, GameAction.SelfRight // v1.20: действие Helmet отключено (шлем всегда надет).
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
                case GameAction.Jump: return "Прыжок";
                case GameAction.Sprint: return "Бег";
                case GameAction.Interact: return "Взаимодействие (E)";
                case GameAction.Inventory: return "Инвентарь"; // v1.45: пункт «Инвентарь» в настройках управления.
                case GameAction.Helmet: return "Шлем (отключено)"; // v1.20: клавиша снятия шлема удалена.
                case GameAction.Door: return "Боковая дверь";
                case GameAction.Radio: return "Радио / эмоция"; // v1.45: по умолчанию B (Q освобождена под выброс предмета).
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
                case GameAction.Inventory: return Key.I; // v1.45: инвентарь только на I (Tab — сводка задач).
                case GameAction.Helmet: return Key.None; // v1.20: H больше не снимает/надевает шлем.
                case GameAction.Door: return Key.G;
                case GameAction.Radio: return Key.B; // v1.45: радио/эмоция перенесены с Q на B (Q — удержание для выброса предмета).
                case GameAction.Map: return Key.M;
                case GameAction.SelfRight: return Key.R;
            }
            return Key.None;
        }

        static Key[] _keys; // Текущие привязки (индекс = (int)GameAction).

        // Загружает настройки из PlayerPrefs (вызывается при старте меню/игры).
        public static void Load()
        {
            MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat("lv_vol_master", ReadMasterVolumeFromProfile(DefaultMasterVolume))); // v1.03: без сохранённого значения/профиля — новые комфортные 70%; старые сейвы и ползунки 0–100% сохраняются.
            MusicVolume = PlayerPrefs.GetFloat("lv_vol_music", 0.8f);
            SfxVolume = PlayerPrefs.GetFloat("lv_vol_sfx", 0.9f);
            VoiceVolume = Mathf.Clamp(PlayerPrefs.GetFloat("lv_vol_voice", 1f), 0f, 2f); // v1.61: громкость голоса напарников (VoiceChat) 0–200%.
            DialogueVolume = Mathf.Clamp01(PlayerPrefs.GetFloat("lv_vol_dialogue", ReadDialogueVolumeFromProfile(DefaultDialogueVolume))); // v1.27: громкость диалогов/радиопереговоров (PlayerPrefs, запасной вариант — файл профиля, иначе 85%).
            VoicePushToTalk = PlayerPrefs.GetInt("lv_voice_ptt", 1) == 1; // v1.07: Push-to-Talk включён по умолчанию.
            MicGain = Mathf.Clamp(PlayerPrefs.GetFloat("lv_voice_gain", 1f), 0f, 2f); // v1.07: усиление микрофона 0–200%.
            VoiceActivationThreshold = Mathf.Clamp01(PlayerPrefs.GetFloat("lv_voice_threshold", 0.03f)); // v1.07: порог отсечения тишины.
            VoiceKeyCode = SanitizeVoiceKey(PlayerPrefs.GetInt("lv_voice_key", (int)Key.V)); // v1.07: клавиша/кнопка мыши голосового чата (V / М по умолчанию).
            VoiceMicrophoneName = PlayerPrefs.GetString("lv_voice_mic", ReadVoiceMicrophoneFromProfile()); // v1.60: выбранный микрофон (PlayerPrefs или профиль).
            SimVoiceKeyHeld = null; // Тестовое удержание не переживает загрузку настроек.
            MouseSensitivity = PlayerPrefs.GetFloat("lv_mouse_sens", 0.115f); // Чувствительность.
            InvertMouse = PlayerPrefs.GetInt("lv_mouse_invert", 0) == 1; // Инверсия.
            CameraShake = Mathf.Clamp01(PlayerPrefs.GetFloat(CameraShakePrefKey, ReadCameraShakeFromProfile(1f))); // v0.98: покачивание камеры (PlayerPrefs, запасной вариант — файл профиля настроек).
            ResolutionIndex = PlayerPrefs.GetInt("lv_res_index", -1); // Разрешение.
            QualityIndex = Mathf.Clamp(PlayerPrefs.GetInt("lv_quality", 2), 0, 3); // Качество.
            FpsIndex = Mathf.Clamp(PlayerPrefs.GetInt("lv_fps", 2), 0, FpsOptions.Length - 1); // Лимит FPS.
            _keys = new Key[Enum.GetValues(typeof(GameAction)).Length]; // Массив по числу значений enum (индексы = (int)GameAction, включая неиспользуемую Door).
            for (int i = 0; i < _keys.Length; i++) _keys[i] = Key.None; // По умолчанию — без клавиши.
            int[] profileKeys = ReadActionKeysFromProfile(); // v1.45: привязки из settings_profile.json (запасной источник, если PlayerPrefs очищен).
            foreach (GameAction a in Actions)
            {
                Key kk = DefaultKey(a); // Базовая клавиша по умолчанию.
                if (PlayerPrefs.HasKey("lv_key_" + a)) kk = (Key)PlayerPrefs.GetInt("lv_key_" + a, (int)kk); // Сохранённая в PlayerPrefs привязка.
                else if (profileKeys != null && (int)a < profileKeys.Length && profileKeys[(int)a] > 0) kk = (Key)profileKeys[(int)a]; // v1.45: или из профиля настроек.
                if (kk == Key.None) kk = DefaultKey(a); // v1.28: битый/пустой Key.None не допускаем.
                if (a == GameAction.Inventory && kk == Key.Tab) kk = Key.I; // v1.45: миграция старой привязки «Инвентарь = Tab» → I.
                if (a == GameAction.Radio && kk == Key.Q) kk = Key.B; // v1.45: миграция старой привязки «Радио = Q» → B.
                if (kk == Key.Tab || kk == Key.Q) kk = DefaultKey(a); // v1.45: Tab (сводка задач) и Q (выброс предмета) зарезервированы и не конфликтуют с действиями.
                _keys[(int)a] = kk; // Запоминаем.
            }
            if (_keys[(int)GameAction.Door] == Key.None) _keys[(int)GameAction.Door] = DefaultKey(GameAction.Door); // Неиспользуемое действие — на всякий случай.
        }

        // Сохраняет все настройки в PlayerPrefs.
        public static void Save()
        {
            PlayerPrefs.SetFloat("lv_vol_master", MasterVolume);
            PlayerPrefs.SetFloat("lv_vol_music", MusicVolume);
            PlayerPrefs.SetFloat("lv_vol_sfx", SfxVolume);
            PlayerPrefs.SetFloat("lv_vol_voice", Mathf.Clamp(VoiceVolume, 0f, 2f)); // v1.61: 0–200%.
            PlayerPrefs.SetFloat("lv_vol_dialogue", Mathf.Clamp01(DialogueVolume)); // v1.27: громкость диалогов/радиопереговоров.
            PlayerPrefs.SetInt("lv_voice_ptt", VoicePushToTalk ? 1 : 0);
            PlayerPrefs.SetFloat("lv_voice_gain", Mathf.Clamp(MicGain, 0f, 2f));
            PlayerPrefs.SetFloat("lv_voice_threshold", Mathf.Clamp01(VoiceActivationThreshold));
            PlayerPrefs.SetInt("lv_voice_key", SanitizeVoiceKey(VoiceKeyCode));
            PlayerPrefs.SetString("lv_voice_mic", VoiceMicrophoneName ?? ""); // v1.60: выбранный микрофон.
            PlayerPrefs.SetFloat("lv_mouse_sens", MouseSensitivity);
            PlayerPrefs.SetInt("lv_mouse_invert", InvertMouse ? 1 : 0);
            PlayerPrefs.SetFloat(CameraShakePrefKey, Mathf.Clamp01(CameraShake)); // v0.98: сила покачивания камеры.
            PlayerPrefs.SetInt("lv_res_index", ResolutionIndex);
            PlayerPrefs.SetInt("lv_quality", QualityIndex);
            PlayerPrefs.SetInt("lv_fps", FpsIndex);
            if (_keys != null) for (int i = 0; i < Actions.Length; i++) PlayerPrefs.SetInt("lv_key_" + Actions[i], (int)_keys[i]);
            PlayerPrefs.Save();
            SaveSettingsProfileFile(); // v0.98: дублируем настройки в файл профиля settings_profile.json.
        }

        // v0.98: файл профиля настроек (рядом с сохранениями игры) — синхронизирован с PlayerPrefs.
        static void SaveSettingsProfileFile()
        {
            try
            {
                SettingsProfileData d = new SettingsProfileData { masterVolume = Math.Round((double)Mathf.Clamp01(MasterVolume), 3), musicVolume = Math.Round((double)MusicVolume, 3), sfxVolume = Math.Round((double)SfxVolume, 3), voiceVolume = Math.Round((double)Mathf.Clamp(VoiceVolume, 0f, 2f), 3), dialogueVolume = Math.Round((double)Mathf.Clamp01(DialogueVolume), 3), mouseSensitivity = Math.Round((double)MouseSensitivity, 4), cameraShake = Math.Round((double)Mathf.Clamp01(CameraShake), 3), invertMouse = InvertMouse, resolutionIndex = ResolutionIndex, qualityIndex = QualityIndex, fpsIndex = FpsIndex, voicePushToTalk = VoicePushToTalk, micGain = Math.Round((double)Mathf.Clamp(MicGain, 0f, 2f), 3), voiceActivationThreshold = Math.Round((double)Mathf.Clamp01(VoiceActivationThreshold), 3), voiceKey = SanitizeVoiceKey(VoiceKeyCode), voiceMicrophone = VoiceMicrophoneName ?? "", actionKeys = CaptureActionKeys() }; // v1.03/v1.07/v1.45: чистые значения и привязки клавиш в settings_profile.json.
                File.WriteAllText(SettingsProfilePath, JsonUtility.ToJson(d, true));
            }
            catch (Exception) { }
        }

        // v1.45: снимок всех привязок клавиш по индексу GameAction (для записи в профиль настроек).
        static int[] CaptureActionKeys()
        {
            if (_keys == null) Load(); // На всякий случай.
            int[] arr = new int[_keys.Length]; // Копия массива.
            for (int i = 0; i < arr.Length; i++) arr[i] = (int)_keys[i]; // Коды клавиш.
            return arr; // Готово.
        }

        // v1.45: чтение привязок клавиш из файла профиля настроек (null, если файла/поля нет).
        static int[] ReadActionKeysFromProfile()
        {
            try
            {
                if (!File.Exists(SettingsProfilePath)) return null; // Профиля нет.
                string json = File.ReadAllText(SettingsProfilePath); // Текст профиля.
                if (json.IndexOf("\"actionKeys\"", StringComparison.Ordinal) < 0) return null; // В старом профиле нет привязок.
                SettingsProfileData d = JsonUtility.FromJson<SettingsProfileData>(json); // Разбор.
                return d != null ? d.actionKeys : null; // Массив или null.
            }
            catch (Exception) { return null; }
        }

        // v1.60: запасное чтение выбранного микрофона из файла профиля настроек.
        static string ReadVoiceMicrophoneFromProfile()
        {
            try
            {
                if (!File.Exists(SettingsProfilePath)) return ""; // Профиля нет.
                string json = File.ReadAllText(SettingsProfilePath); // Текст профиля.
                SettingsProfileData d = JsonUtility.FromJson<SettingsProfileData>(json); // Разбор.
                return d != null && d.voiceMicrophone != null ? d.voiceMicrophone : ""; // Имя устройства или пусто.
            }
            catch (Exception) { return ""; }
        }

        // v1.03: запасное чтение общей громкости из файла профиля настроек (если PlayerPrefs очищен, но профиль сохранён).
        static float ReadMasterVolumeFromProfile(float fallback)
        {
            try
            {
                if (!File.Exists(SettingsProfilePath)) return fallback; // Профиля нет — стартовые 70%.
                string json = File.ReadAllText(SettingsProfilePath); // Текст профиля.
                if (json.IndexOf("\"masterVolume\"", StringComparison.Ordinal) < 0) return fallback; // В старом/неполном профиле нет поля — не глушим звук, берём 70%.
                SettingsProfileData d = JsonUtility.FromJson<SettingsProfileData>(json); // Разбор.
                return d != null ? Mathf.Clamp01((float)d.masterVolume) : fallback; // Сохранённый пользователем уровень (включая 0% и 100%).
            }
            catch (Exception) { return fallback; }
        }

        static float ReadCameraShakeFromProfile(float fallback)
        {
            try
            {
                if (!File.Exists(SettingsProfilePath)) return fallback;
                SettingsProfileData d = JsonUtility.FromJson<SettingsProfileData>(File.ReadAllText(SettingsProfilePath));
                return d != null ? Mathf.Clamp01((float)d.cameraShake) : fallback;
            }
            catch (Exception) { return fallback; }
        }

        // v1.27: запасное чтение громкости диалогов из файла профиля (если PlayerPrefs очищен, но профиль сохранён).
        static float ReadDialogueVolumeFromProfile(float fallback)
        {
            try
            {
                if (!File.Exists(SettingsProfilePath)) return fallback; // Профиля нет — 85%.
                string json = File.ReadAllText(SettingsProfilePath); // Текст профиля.
                if (json.IndexOf("\"dialogueVolume\"", StringComparison.Ordinal) < 0) return fallback; // В старом профиле нет поля — не глушим диалоги, берём 85%.
                SettingsProfileData d = JsonUtility.FromJson<SettingsProfileData>(json); // Разбор.
                return d != null ? Mathf.Clamp01((float)d.dialogueVolume) : fallback; // Сохранённый пользователем уровень (включая 0% и 100%).
            }
            catch (Exception) { return fallback; }
        }

        // v1.27: мгновенно задаёт громкость диалогов/радиопереговоров (0..1) и применяет её к группе Dialogue микшера.
        public static void SetDialogueVolume(float value01)
        {
            DialogueVolume = Mathf.Clamp01(value01); // Запоминаем.
            AudioManager.ApplyVolumes(); // Сразу применяем к микшеру (группа Dialogue).
        }

        // v0.98: мгновенно применяет силу покачивания камеры (0..1) без перезапуска сцены.
        public static void SetCameraShake(float value01)
        {
            CameraShake = Mathf.Clamp01(value01); // HeadBobController читает значение каждый кадр — эффект применяется сразу.
        }

        // v1.07: проверка допустимости кода клавиши/кнопки мыши голосового чата (иначе — V / М).
        public static int SanitizeVoiceKey(int code)
        {
            if (code >= VoiceMouseBack && code <= VoiceMouseLeft) return code; // Кнопки мыши: ЛКМ/ПКМ/СКМ/боковые (-5..-1).
            if (code > 0 && Enum.IsDefined(typeof(Key), (Key)code)) return code; // Любая клавиша клавиатуры (Key.None = 0 не допускаем).
            return (int)Key.V; // По умолчанию — физическая V (русская М).
        }

        // v1.07: читаемая подпись привязанной клавиши/кнопки мыши для настроек и HUD.
        public static string VoiceKeyLabel()
        {
            int code = SanitizeVoiceKey(VoiceKeyCode);
            switch (code)
            {
                case VoiceMouseLeft: return "ЛКМ";
                case VoiceMouseRight: return "ПКМ";
                case VoiceMouseMiddle: return "СКМ";
                case VoiceMouseForward: return "Мышь 4";
                case VoiceMouseBack: return "Мышь 5";
            }
            if (code == (int)Key.V) return "V / М"; // Физическая клавиша V совпадает с русской М.
            return KeyLabel((Key)code);
        }

        // v1.07: назначить клавишу/кнопку мыши голосового чата и сохранить (PlayerPrefs + профиль).
        public static void SetVoiceKey(int code) { VoiceKeyCode = SanitizeVoiceKey(code); Save(); }
        public static void SetVoicePushToTalk(bool on) { VoicePushToTalk = on; Save(); }
        public static void SetMicGain(float gain01to2) { MicGain = Mathf.Clamp(gain01to2, 0f, 2f); Save(); }
        public static void SetVoiceActivationThreshold(float threshold01) { VoiceActivationThreshold = Mathf.Clamp01(threshold01); Save(); }
        // v1.60: сохранить выбранное имя микрофона (PlayerPrefs + профиль).
        public static void SetVoiceMicrophone(string deviceName) { VoiceMicrophoneName = deviceName ?? ""; Save(); }

        // v1.07: удерживается ли сейчас клавиша/кнопка мыши голосового чата (для PTT).
        public static bool VoiceKeyHeld()
        {
            if (SimVoiceKeyHeld.HasValue) return SimVoiceKeyHeld.Value; // Тестовое удержание.
            int code = SanitizeVoiceKey(VoiceKeyCode);
            if (code > 0) // Клавиша клавиатуры.
            {
                Keyboard kb = Keyboard.current; if (kb == null) return false; // Нет клавиатуры.
                KeyControl ctrl = kb[(Key)code]; return ctrl != null && ctrl.isPressed; // Удержание.
            }
            Mouse m = Mouse.current; if (m == null) return false; // Нет мыши.
            switch (code)
            {
                case VoiceMouseLeft: return m.leftButton != null && m.leftButton.isPressed;
                case VoiceMouseRight: return m.rightButton != null && m.rightButton.isPressed;
                case VoiceMouseMiddle: return m.middleButton != null && m.middleButton.isPressed;
                case VoiceMouseForward: return m.forwardButton != null && m.forwardButton.isPressed;
                case VoiceMouseBack: return m.backButton != null && m.backButton.isPressed;
            }
            return false;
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
            if (a == GameAction.Helmet) return; // v1.20: действие шлема отключено и не переназначается.
            if (key == Key.None || key == Key.Escape) return; // Некорректная клавиша.
            if (key == Key.Q || key == Key.Tab) return; // v1.45: Q (выброс предмета) и Tab (сводка задач) зарезервированы.
            if (_keys == null) Load();
            _keys[(int)a] = key;
            Save();
        }

        // v1.45: зарезервирована ли физическая клавиша за фиксированным действием (Q — выброс, Tab — сводка задач).
        public static bool IsReservedKey(Key key) { return key == Key.Q || key == Key.Tab; }

        // v1.45: удерживается ли Tab (сводка задач: «Цель экспедиции» и «Атмосфера / Датчик бури»).
        public static bool SimTabHeld; // Тестовое удержание Tab.
        public static bool TabHeld()
        {
            if (SimTabHeld) return true; // Тестовое удержание.
            Keyboard k = Keyboard.current; if (k == null) return false; // Нет клавиатуры.
            KeyControl tab = k.tabKey; // Физическая клавиша Tab (KeyCode.Tab), не переназначается.
            return tab != null && tab.isPressed; // Удерживается/нажата.
        }

        // v1.45: удерживается ли Q (выброс активного предмета из руки, 1.0 с).
        public static bool SimDropHeld; // Тестовое удержание Q.
        public static bool DropKeyHeld()
        {
            if (SimDropHeld) return true; // Тестовое удержание.
            Keyboard k = Keyboard.current; if (k == null) return false; // Нет клавиатуры.
            KeyControl q = k.qKey; // Физическая клавиша Q (KeyCode.Q), фиксированная.
            return q != null && q.isPressed; // Удерживается.
        }

        // v1.46/v1.56: нажата ли Пробел (KeyCode.Space) — подъём из ragdoll после 2.0 с (только когда IsRagdoll && !IsDead && !IsDriving).
        public static bool SimSpacePressed; // Тестовое нажатие Пробела (KeyDown, один кадр).
        public static bool SimSpaceHeld; // v1.56: тестовое удержание Пробела (рабочий тормоз броневика за рулём).
        public static bool SpacePressed()
        {
            if (SimSpacePressed) return true; // Тестовое нажатие.
            Keyboard k = Keyboard.current; if (k == null) return false; // Нет клавиатуры.
            KeyControl space = k.spaceKey; // Физическая клавиша Пробел (KeyCode.Space).
            return space != null && space.wasPressedThisFrame; // Нажата в этом кадре (KeyDown).
        }
        // v1.56: удерживается ли Пробел (KeyCode.Space, аналог Input.GetKey) — рабочий тормоз броневика при IsDriving == true.
        // Не конфликтует с подъёмом из ragdoll: там используется KeyDown (SpacePressed) и только при IsRagdoll && !IsDead && !IsDriving.
        public static bool SpaceHeld()
        {
            if (SimSpaceHeld) return true; // Тестовое удержание.
            Keyboard k = Keyboard.current; if (k == null) return false; // Нет клавиатуры.
            KeyControl space = k.spaceKey; // Физическая клавиша Пробел (KeyCode.Space).
            return space != null && space.isPressed; // Удерживается (Key).
        }

        // v1.52: нажат ли ЛКМ в этом кадре (наблюдение за напарником после гибели и др.).
        public static bool SimLeftClickPressed; // Тестовое нажатие ЛКМ.
        public static bool LeftClickPressed()
        {
            if (SimLeftClickPressed) return true; // Тестовое нажатие.
            return Mouse.current != null && Mouse.current.leftButton != null && Mouse.current.leftButton.wasPressedThisFrame; // Реальная мышь.
        }

        // Тестовый ввод для автотестов (в обычной игре — null): позволяет прогонять сценарии без физической клавиатуры.
        public static System.Collections.Generic.HashSet<GameAction> SimHeld; // Виртуально удерживаемые действия.
        public static System.Collections.Generic.HashSet<GameAction> SimPressed; // Виртуально нажатые в этом кадре действия.
        public static bool SimSeatPressed; // v0.39: тестовое нажатие фиксированной клавиши посадки/выхода из кресла (F).
        public static bool SimHandbrakePressed; // v1.10: тестовое нажатие ручника (физическая клавиша P / KeyCode.P).
        public static bool SimViewPressed; // v1.21: тестовое нажатие фиксированной клавиши L (переключение 1-е/3-е лицо).
        // v1.21: фиксированная клавиша L (KeyCode.L / Key.L) — переключение вида от первого/третьего лица.
        public static bool ViewTogglePressed()
        {
            if (SimViewPressed) return true; // Тестовое нажатие.
            Keyboard k = Keyboard.current; // Текущая клавиатура.
            if (k == null) return false; // Нет клавиатуры.
            KeyControl l = k.lKey; // Физическая клавиша L (Key.L = KeyCode.L).
            return l != null && l.wasPressedThisFrame; // Нажата в этом кадре.
        }

        // v1.10: клавиша ручника — физическая P (KeyCode.P; на русской раскладке — «З»), только когда игрок за рулём.
        public static bool HandbrakePressed()
        {
            if (SimHandbrakePressed) return true; // Тестовое нажатие.
            Keyboard k = Keyboard.current; // Текущая клавиатура (в проекте только новый Input System — activeInputHandler = 1).
            if (k == null) return false; // Нет клавиатуры.
            KeyControl p = k.pKey; // Физическая клавиша P (KeyCode.P), независимо от раскладки (русская «З»).
            return p != null && p.wasPressedThisFrame; // Нажата в этом кадре.
        }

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
            Key key = KeyFor(a); if (key == Key.None) return false; // v1.28: неактивное действие не читает Keyboard[Key.None] (иначе исключение).
            KeyControl ctrl = k[key]; // Контрол нужной клавиши.
            return ctrl != null && ctrl.wasPressedThisFrame;
        }

        // Удерживается ли клавиша действия.
        public static bool Held(GameAction a)
        {
            if (SimHeld != null && SimHeld.Contains(a)) return true; // Тестовое удержание.
            Keyboard k = Keyboard.current;
            if (k == null) return false;
            Key key = KeyFor(a); if (key == Key.None) return false; // v1.28: неактивное действие не читает Keyboard[Key.None].
            KeyControl ctrl = k[key];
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
        // Громкости Master / Music / SFX / VoiceChat / Dialogue пересчитываются в дБ (20·log10) и идут в группы MainAudioMixer.
        public static void ApplyAudioAndControls()
        {
            AudioManager.ApplyVolumes(); // Микшер: Master, SFX, Music, VoiceChat, Dialogue (логарифмический пересчёт в децибелы; 0.0001 → -80 дБ).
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
            int qi = EffectiveQualityIndex; // v1.36: в главном меню — принудительно Ультра (3), в игре — сохранённый выбор игрока.
            EnvQualityProfile q = EnvironmentQuality.Get(qi); // Профиль применяемого пресета (0 Низкое … 3 Ультра).
            QualitySettings.lodBias = q.LodBias; // Агрессивность LOD: Low 0.55 (ранний переход на простые модели) … Ultra 1.6.
            QualitySettings.maximumLODLevel = q.MaxLODLevel; // v1.55: 0 на всех пресетах — полная модель LOD0 видна до порога 5% высоты экрана.
            QualitySettings.terrainTreeDistance = q.TreeDistance; // Глобальная дальность деревьев Terrain (Low 75 … Ultra 460 м); детальные дистанции Terrain применяет WorldQualityManager через PlanetTerrain.SetQuality.
            QualitySettings.shadows = q.ShadowQuality; // Тени: HardOnly на Low/Medium, All (мягкие) на High/Ultra.
            QualitySettings.shadowDistance = q.ShadowDistance; // v1.11: 40 (Низкие) / 80 (Средние) / 140 (Высокие) / 200 (Ультра) — жёсткая привязка к пресету.
            QualitySettings.shadowCascades = q.ShadowCascades; // v1.11: 1 / 2 / 4 / 4 каскада по пресету (Ультра — 4 каскада).
            QualitySettings.shadowProjection = ShadowProjection.StableFit; // Стабильная проекция теней (не «плывут» при повороте камеры).
            QualitySettings.shadowResolution = (ShadowResolution)Mathf.Clamp(q.ShadowResolutionLevel, 0, 3); // Разрешение теней.
            QualitySettings.pixelLightCount = q.PixelLightCount; // Сколько точечных источников учитывает рендер.
            QualitySettings.antiAliasing = qi >= 3 ? 4 : (qi == 2 ? 2 : 0); // MSAA для встроенного рендера.
            QualitySettings.anisotropicFiltering = qi == 0 ? AnisotropicFiltering.Disable : (qi == 1 ? AnisotropicFiltering.Enable : AnisotropicFiltering.ForceEnable); // Анизотропия.
            QualitySettings.realtimeReflectionProbes = qi >= 1; // v1.11: Realtime Reflection Probes активны со Среднего (салон — с Высокого/Ультра, см. GraphicsPolish.ConfigureProbes).
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline; // Текущий URP-ассет.
            if (rp != null)
            {
                Type t = rp.GetType(); // Тип ассета.
                SetUrpProp(t, rp, "renderScale", qi == 0 ? 0.7f : (qi == 1 ? 0.85f : (qi == 2 ? 1.0f : 1.2f))); // 0.7 / 0.85 / 1.0 / 1.2.
                SetUrpProp(t, rp, "shadowDistance", q.ShadowDistance); // Дублируем дальность теней в URP (основной источник для URP-каскадов).
                SetUrpProp(t, rp, "shadowCascadeCount", q.ShadowCascades); // v1.11: число каскадов URP по пресету (Low 1, Medium 2, High 4, Ultra 4).
                SetUrpProp(t, rp, "cascade4Split", ShadowCascade4Split); // Стабильное распределение каскадов (10/25/50/100%).
                SetUrpProp(t, rp, "cascadeBorder", ShadowCascadeBorder); // Плавный переход между каскадами (Cascade Border 0.15).
                SetUrpProp(t, rp, "shadowDepthBias", ShadowDepthBias); // Depth Bias 1.2 — без shadow acne на склонах Terrain.
                SetUrpProp(t, rp, "shadowNormalBias", ShadowNormalBias); // Normal Bias 1.0 — без полосатой ряби.
                SetUrpProp(t, rp, "conservativeEnclosingSphere", true); // Stable Fit: консервативная охватывающая сфера каскадов — границы не дёргаются при повороте камеры.
                SetUrpProp(t, rp, "mainLightShadowmapResolution", qi == 0 ? 512 : (qi == 1 ? 1024 : (qi == 2 ? 2048 : 4096))); // Карта теней основного света.
                SetUrpProp(t, rp, "supportsHDR", qi >= 2); // HDR на High/Ultra.
                SetUrpProp(t, rp, "msaaSampleCount", qi >= 3 ? 4 : (qi == 2 ? 2 : 1)); // MSAA URP.
            }
            GraphicsPolish.ApplyUrpQuality(qi); // v0.59: SSAO (полный High/Ultra, упрощённый Medium, выкл Low) и карта теней 2048/4096 через рефлексию URP.
            OnQualityChanged?.Invoke(qi); // Менеджер окружения применяет пресет в реальном времени.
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

        // v1.58: применение разрешения/режима экрана делегировано единому DisplaySettingsApplier (без жёсткого сброса в оконный режим).
        // Используются только сохранённые игроком ширина/высота/режим, а до первого изменения — нативное разрешение + FullScreenWindow.
        public static void ApplyResolution()
        {
            DisplaySettingsApplier.ApplySavedDisplaySettings(); // Единая точка Screen.SetResolution во всём проекте.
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
            ApplyResolution(); // v1.58: всегда через DisplaySettingsApplier — сохранённые значения либо нативный дефолт (FullScreenWindow), без оконного сброса.
        }
    }
}
