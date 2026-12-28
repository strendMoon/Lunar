using System;
using System.Collections.Generic; // Список активных радиотрактов.
using UnityEngine;
using UnityEngine.Audio; // AudioSource, AudioMixerGroup, встроенные фильтры.
using UnityEngine.EventSystems; // Проверка фокуса поля ввода (чат/ник).
using UnityEngine.InputSystem; // Клавиша G (KeyCode.G).
using UnityEngine.UI; // Субтитры радиопереговоров и подсказка [G].

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Радиореплики станции «Гелиос» (Assets/Audio/Voice).</summary>
    public enum RadioLine { IntroHelios = 0, RadioIntercept = 1, OutroHelios = 2 }

    /// <summary>Одна строка синхронных субтитров: окно времени в секундах от начала реплики + текст.</summary>
    [Serializable]
    public struct RadioSubtitleCue
    {
        public float start; // Начало окна, с.
        public float end; // Конец окна, с.
        public string text; // Текст субтитра.
        public RadioSubtitleCue(float start, float end, string text) { this.start = start; this.end = end; this.text = text; }
    }

    /// <summary>
    /// v1.23: DSP-тракт космической рации (RadioVoiceProcessor). Все три реплики «Гелиоса» (intro_helios, radio_intercept,
    /// outro_helios) проигрываются через отдельный AudioSource в группе Dialogue (или SFX) микшера MainAudioMixer с неразрушающей
    /// цепочкой встроенных фильтров Unity: AudioHighPassFilter (380 Гц) → AudioLowPassFilter (3400 Гц) → AudioDistortionFilter (0.18).
    /// Исходные WAV-файлы не изменяются. Перед началом и в конце реплики — короткий щелчок тангенты (Squelch Click) и тихое
    /// фоновое шипение эфира во время речи. Для реплик предусмотрены синхронные субтитры (отдельный Canvas поверх HUD).
    /// </summary>
    public class RadioVoiceProcessor : MonoBehaviour
    {
        public const float HighPassCutoff = 380f; // Нижняя граница полосы передатчика, Гц.
        public const float LowPassCutoff = 3400f; // Верхняя граница полосы передатчика, Гц.
        public const float DistortionLevel = 0.18f; // Лёгкая аналоговая хрипотца.
        public const float SquelchLeadSeconds = 0.06f; // Щелчок тангенты звучит чуть раньше голоса.
        public const float HissTargetVolume = 0.05f; // Тихий фоновый шум эфира во время речи.
        public const float DefaultVoiceVolume = 1f; // Громкость голоса (внутри группы Dialogue/SFX).
        public const float CallSignalSeconds = 0.62f; // v1.24: длительность сигнала вызова рации перед срочным радиоперехватом.
        public const string SkipHintLabel = "[G] Пропустить запись"; // v1.26: подсказка рядом с субтитрами.
        static readonly List<RadioVoiceProcessor> ActiveProcessors = new List<RadioVoiceProcessor>(); // Все существующие радиотракты (для глобального пропуска по G).
        static int _lastHotkeyFrame = -1; // Защита от повторной обработки G несколькими трактами в одном кадре.

        // --- Публичное состояние тракта (для UI, тестов и отладки) ---
        public AudioSource VoiceSource { get; private set; } // Отдельный источник всех трёх реплик (с фильтрами на том же объекте).
        public AudioSource SquelchSource { get; private set; } // Щелчок тангенты в начале/конце.
        public AudioSource HissSource { get; private set; } // Тихое шипение эфира во время речи.
        public AudioSource CallSource { get; private set; } // v1.24: двухтональный сигнал вызова рации перед важной репликой.
        public int CallSignalCount { get; private set; } // Сколько раз проигрывался сигнал вызова.
        public bool FloatingInterference { get; private set; } // v1.24: включены ли «плавающие» радиопомехи (лёгкое гуляние шума/полосы) для текущей реплики.
        public float InterferenceOffsetHz { get; private set; } // Текущее смещение среза ФНЧ из-за плавающих помех, Гц.
        public AudioHighPassFilter HighPass { get; private set; } // ФВЧ 380 Гц.
        public AudioLowPassFilter LowPass { get; private set; } // ФНЧ 3400 Гц.
        public AudioDistortionFilter Distortion { get; private set; } // Лёгкая хрипотца 0.18.
        public AudioMixerGroup OutputGroup { get; private set; } // Группа Dialogue (fallback SFX).
        public AudioClip CurrentClip { get; private set; } // Текущая реплика.
        public RadioLine CurrentLine { get; private set; } // Тип текущей реплики.
        public bool IsVoiceActive { get; private set; } // Реплика запланирована или звучит.
        public bool IsSpeaking => VoiceSource != null && VoiceSource.isPlaying; // Идёт ли звук прямо сейчас.
        public float VoiceTime => VoiceSource != null ? VoiceSource.time : 0f; // Позиция воспроизведения, с.
        public float ClipLength => CurrentClip != null ? CurrentClip.length : 0f; // Длина реплики, с.
        public float PlaybackTime // Время реплики с учётом запланированной задержки (для субтитров/тестов).
        {
            get
            {
                if (!IsVoiceActive || VoiceSource == null) return 0f;
                if (VoiceSource.isPlaying) return VoiceSource.time;
                double wait = _voiceStartDsp - AudioSettings.dspTime;
                return wait > 0.0 ? _startOffset : VoiceSource.time;
            }
        }
        public bool HissAudible => HissSource != null && HissSource.isPlaying && HissSource.volume > 0.005f; // Слышно ли шипение.
        public int OpenClickCount { get; private set; } // Сколько раз был щелчок открытия канала.
        public int CloseClickCount { get; private set; } // Сколько раз был щелчок закрытия канала.
        public int SquelchClickCount => OpenClickCount + CloseClickCount; // Всего щелчков тангенты.
        public bool SubtitlesEnabled = true; // Показывать синхронные субтитры реплик.
        public bool SubtitlesVisible { get; private set; } // Видна ли сейчас плашка субтитров.
        public bool SkipHintVisible { get; private set; } // v1.26: видна ли подсказка [G] Пропустить запись рядом с субтитрами.
        public string SkipHintText => _skipHintText != null ? _skipHintText.text : ""; // Текст подсказки (для тестов).
        public string CurrentSubtitleText { get; private set; } = ""; // Текущая строка субтитров.
        public AudioClip IntroHeliosClip { get; private set; } // Кэш клипов из AudioLibrary.
        public AudioClip RadioInterceptClip { get; private set; }
        public AudioClip OutroHeliosClip { get; private set; }

        bool _built; // Тракт и вспомогательные клипы созданы.
        bool _voiceStarted; // Голос уже реально стартовал (после щелчка).
        bool _voiceSeenPlaying; // Источник реально вышел в состояние isPlaying (защита от ложного «конца» на кадре старта).
        double _voiceStartDsp; // Момент старта голоса по часам DSP.
        float _startOffset; // С какого места стартовала реплика (для кооп-синхронизации).
        AudioClip _squelchClip; // Процедурный короткий щелчок тангенты (генерируется в памяти, исходники не меняются).
        AudioClip _hissClip; // Процедурное тихое шипение эфира (зацикленный шум).
        AudioClip _callClip; // v1.24: процедурный двухтональный сигнал вызова рации.
        float _callDelay; // Задержка голоса после сигнала вызова (с).
        RadioSubtitleCue[] _cues; // Текущая таблица субтитров.
        float _hissKick; // Мгновенная прибавка шипения на щелчках.
        // --- Субтитры ---
        Canvas _subCanvas; // Отдельный Canvas субтитров (surface order 130).
        CanvasGroup _subGroup; // Прозрачность плашки.
        Text _subSpeaker; // Метка канала.
        Text _subText; // Основной текст реплики.
        Image _subAccent; // Цветная полоса слева.
        float _subAlpha; // Текущая сглаженная прозрачность.
        string _lastSubText = ""; // Кэш последнего текста.
        RectTransform _skipHintRoot; Text _skipHintText; // v1.26: мини-подсказка «[G] Пропустить запись» рядом с субтитрами.

        // --- Таблицы синхронных субтитров (время по исходным WAV, выверено по дорожкам речи) ---
        public static readonly RadioSubtitleCue[] IntroHeliosCues =
        {
            new RadioSubtitleCue(0.00f, 5.95f, "Орбитальная станция «Гелиос» на связи. «Авангард-8», мягкая посадка подтверждена."),
            new RadioSubtitleCue(6.00f, 10.72f, "Телеметрия броневика в зелёной зоне. Напоминаю протокол высадки:"),
            new RadioSubtitleCue(10.76f, 14.34f, "Ваша главная задача — провести геологическую разведку сектора,"),
            new RadioSubtitleCue(14.38f, 18.32f, "собрать образцы местных кристаллов и глубокие пробы грунта."),
            new RadioSubtitleCue(18.37f, 26.42f, "Будьте предельно внимательны: месяц назад в этом самом квадрате бесследно исчезла седьмая смена."),
            new RadioSubtitleCue(26.46f, 30.38f, "Их маяки просто замолчали во время аномального шторма."),
            new RadioSubtitleCue(30.43f, 34.10f, "Подождите… Что это на экранах? Внимание!"),
            new RadioSubtitleCue(34.16f, 38.96f, "Радар фиксирует падение неизвестного горящего объекта с высокой орбиты."),
            new RadioSubtitleCue(39.00f, 41.16f, "Он идёт прямо в океан, к востоку от вашего сектора."),
            new RadioSubtitleCue(41.19f, 44.20f, "Уходите из низины!"),
            new RadioSubtitleCue(44.24f, 45.74f, "Удар подтверждён."),
            new RadioSubtitleCue(45.78f, 49.66f, "Над островом мгновенно формируется плотный магнитный купол."),
            new RadioSubtitleCue(49.70f, 53.98f, "Связь сходит с ума! Наш челнок не сможет сесть в долине…"),
            new RadioSubtitleCue(54.02f, 55.64f, "Нас просто разорвёт!"),
            new RadioSubtitleCue(55.67f, 57.34f, "«Авангард-8», слышите меня?"),
            new RadioSubtitleCue(57.38f, 61.92f, "Соберите образцы по пути и доберитесь по серпантину на самую вершину горы."),
            new RadioSubtitleCue(62.00f, 66.15f, "Только там, выше уровня шторма, мы попробуем поймать ваш сигнал.")
        };

        public static readonly RadioSubtitleCue[] RadioInterceptCues =
        {
            new RadioSubtitleCue(0.00f, 7.80f, "Приём. Вы меня слышите сквозь помехи? Это «Гелиос». Мы наконец-то поймали слабый отклик вашего передатчика с горного серпантина."),
            new RadioSubtitleCue(8.44f, 10.90f, "Слушайте меня очень внимательно. Времени мало."),
            new RadioSubtitleCue(11.48f, 16.04f, "Мы расшифровали траекторию того багрового объекта, что рухнул в океан при вашей высадке."),
            new RadioSubtitleCue(16.72f, 25.04f, "Это не метеорит. По сигнатуре корпуса это орбитальный чёрный ящик пропавшего «Авангарда-7» — они сами сбросили его перед гибелью."),
            new RadioSubtitleCue(25.64f, 29.22f, "Похоже, седьмая смена успела раскрыть природу местных кристаллов."),
            new RadioSubtitleCue(29.84f, 35.08f, "Магнитный купол над островом сжимается. Внизу уже бушует смертельный пыле-магнитный шторм."),
            new RadioSubtitleCue(35.56f, 38.18f, "Не останавливайтесь на перевале. Жмите выше!"),
            new RadioSubtitleCue(38.96f, 42.60f, "На самой вершине горы наши датчики фиксируют старую катапульту-ретранслятор."),
            new RadioSubtitleCue(43.16f, 46.92f, "Загрузите собранные кристаллы и пробы грунта в главный терминал на пике."),
            new RadioSubtitleCue(47.52f, 50.84f, "Только резонанс кристаллов сможет пробить купол для нашего челнока."),
            new RadioSubtitleCue(51.32f, 52.36f, "Держитесь, ребята.")
        };

        public static readonly RadioSubtitleCue[] OutroHeliosCues =
        {
            new RadioSubtitleCue(0.00f, 5.96f, "Внимание, «Авангард-8». Резонатор на вершине запущен на полную мощность."),
            new RadioSubtitleCue(6.00f, 9.96f, "Энергетический луч кристаллов прожёг магнитный купол над островом."),
            new RadioSubtitleCue(10.00f, 13.96f, "Экраны радаров очистились, мы снова видим вашу площадку."),
            new RadioSubtitleCue(14.00f, 17.96f, "Входящий пакет данных с главного маяка принят и расшифрован."),
            new RadioSubtitleCue(18.00f, 23.96f, "Образцы кристаллов, пробы грунта и бортовой самописец пропавшего «Авангарда-7» у нас."),
            new RadioSubtitleCue(24.00f, 25.96f, "Теперь мы знаем правду."),
            new RadioSubtitleCue(26.00f, 31.96f, "Это не просто минерал: они накапливают энергию планетарного ядра и сбрасывают её во время бурь."),
            new RadioSubtitleCue(32.00f, 36.96f, "Седьмая смена пыталась предупредить станцию, пожертвовав собой, чтобы сохранить эти данные."),
            new RadioSubtitleCue(37.00f, 40.96f, "А вы смогли довести их дело до конца."),
            new RadioSubtitleCue(41.00f, 48.96f, "Спасательный модуль уже отстыковался от «Гелиоса», вошёл в верхний слой атмосферы и идёт на посадку в 500 метрах от вашего броневика."),
            new RadioSubtitleCue(49.00f, 51.96f, "Закрепите груз и готовьтесь к эвакуации."),
            new RadioSubtitleCue(52.00f, 54.96f, "Вы сделали невероятный экипаж."),
            new RadioSubtitleCue(55.00f, 56.28f, "Возвращаемся домой!")
        };

        // Ленивая инициализация при первом обращении (можно вешать на пустой объект и вызывать PlayLine).
        void Awake() { if (!ActiveProcessors.Contains(this)) ActiveProcessors.Add(this); EnsureBuilt(); }
        void OnDestroy() { ActiveProcessors.Remove(this); } // Чистим список при выгрузке сцены.

        // Возвращает клипы реплик из AudioLibrary (Resources/Audio/AudioLibrary.asset).
        void ResolveLibraryClips()
        {
            if (IntroHeliosClip != null && RadioInterceptClip != null && OutroHeliosClip != null) return;
            AudioLibrary lib = Sfx.Library; // Библиотека клипов проекта.
            if (lib != null)
            {
                if (IntroHeliosClip == null) IntroHeliosClip = lib.introHelios;
                if (RadioInterceptClip == null) RadioInterceptClip = lib.radioIntercept;
                if (OutroHeliosClip == null) OutroHeliosClip = lib.outroHelios;
            }
        }

        // Клип для реплики (по типу).
        public AudioClip ClipFor(RadioLine line)
        {
            ResolveLibraryClips();
            return line == RadioLine.IntroHelios ? IntroHeliosClip : (line == RadioLine.RadioIntercept ? RadioInterceptClip : OutroHeliosClip);
        }

        // Таблица субтитров для реплики.
        public static RadioSubtitleCue[] CuesFor(RadioLine line)
        {
            return line == RadioLine.IntroHelios ? IntroHeliosCues : (line == RadioLine.RadioIntercept ? RadioInterceptCues : OutroHeliosCues);
        }

        // Строит DSP-тракт: отдельный AudioSource + три встроенных фильтра, источники щелчка и шипения, клипы в памяти.
        public void EnsureBuilt()
        {
            if (_built) return; _built = true;
            if (!ActiveProcessors.Contains(this)) ActiveProcessors.Add(this);
            ResolveLibraryClips();
            OutputGroup = AudioManager.DialogueOutput; // Группа Dialogue (fallback SFX), если микшер недоступен — звук идёт напрямую в Master.
            if (OutputGroup == null) OutputGroup = AudioManager.SfxOutput;

            // --- Отдельный AudioSource реплик с цепочкой фильтров на том же GameObject ---
            GameObject vgo = new GameObject("RadioVoiceSource"); vgo.transform.SetParent(transform, false);
            VoiceSource = vgo.AddComponent<AudioSource>();
            VoiceSource.playOnAwake = false; VoiceSource.loop = false; VoiceSource.spatialBlend = 0f; VoiceSource.dopplerLevel = 0f;
            VoiceSource.volume = DefaultVoiceVolume; VoiceSource.priority = 24; VoiceSource.reverbZoneMix = 0f; VoiceSource.ignoreListenerPause = true;
            HighPass = vgo.AddComponent<AudioHighPassFilter>(); HighPass.cutoffFrequency = HighPassCutoff; HighPass.highpassResonanceQ = 0.7f;
            LowPass = vgo.AddComponent<AudioLowPassFilter>(); LowPass.cutoffFrequency = LowPassCutoff; LowPass.lowpassResonanceQ = 0.7f;
            Distortion = vgo.AddComponent<AudioDistortionFilter>(); Distortion.distortionLevel = DistortionLevel;

            // --- Щелчок тангенты (отдельный 2D-источник в той же группе) ---
            GameObject sgo = new GameObject("RadioSquelchSource"); sgo.transform.SetParent(transform, false);
            SquelchSource = sgo.AddComponent<AudioSource>();
            SquelchSource.playOnAwake = false; SquelchSource.loop = false; SquelchSource.spatialBlend = 0f; SquelchSource.dopplerLevel = 0f;
            SquelchSource.volume = 0.85f; SquelchSource.priority = 28; SquelchSource.reverbZoneMix = 0f; SquelchSource.ignoreListenerPause = true;

            // --- Тихий шум эфира (зацикленный, громкость плавно поднимается на речи) ---
            GameObject hgo = new GameObject("RadioHissSource"); hgo.transform.SetParent(transform, false);
            HissSource = hgo.AddComponent<AudioSource>();
            HissSource.playOnAwake = false; HissSource.loop = true; HissSource.spatialBlend = 0f; HissSource.dopplerLevel = 0f;
            HissSource.volume = 0f; HissSource.priority = 64; HissSource.reverbZoneMix = 0f; HissSource.ignoreListenerPause = true;

            // v1.24: сигнал вызова рации (двухтональный селективный вызов) — отдельный 2D-источник в той же группе.
            GameObject cgo = new GameObject("RadioCallSource"); cgo.transform.SetParent(transform, false);
            CallSource = cgo.AddComponent<AudioSource>();
            CallSource.playOnAwake = false; CallSource.loop = false; CallSource.spatialBlend = 0f; CallSource.dopplerLevel = 0f;
            CallSource.volume = 0.8f; CallSource.priority = 26; CallSource.reverbZoneMix = 0f; CallSource.ignoreListenerPause = true;

            if (OutputGroup != null) { VoiceSource.outputAudioMixerGroup = OutputGroup; SquelchSource.outputAudioMixerGroup = OutputGroup; HissSource.outputAudioMixerGroup = OutputGroup; CallSource.outputAudioMixerGroup = OutputGroup; }
            _squelchClip = BuildSquelchClip(); SquelchSource.clip = _squelchClip;
            _hissClip = BuildHissClip(); HissSource.clip = _hissClip;
            _callClip = BuildCallSignalClip(); CallSource.clip = _callClip;
            VoiceSource.mute = false;
        }

        // Короткий щелчок тангенты (0.11 с): резкий фронт + короткий шумовой хвост (генерируется в памяти, файлы не меняются).
        static AudioClip BuildSquelchClip()
        {
            const int rate = 48000; const float len = 0.11f; int n = Mathf.RoundToInt(rate * len);
            float[] data = new float[n]; System.Random rnd = new System.Random(4711);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float env = Mathf.Exp(-t / 0.022f); // Быстрый спад щелчка.
                float noise = (float)(rnd.NextDouble() * 2.0 - 1.0);
                float click = noise * env * 0.55f + Mathf.Sin(2f * Mathf.PI * 1450f * t) * Mathf.Exp(-t / 0.007f) * 0.42f;
                float second = t >= 0.045f ? (float)(rnd.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-(t - 0.045f) / 0.016f) * 0.28f : 0f; // Второй короткий «чк» тангенты.
                data[i] = Mathf.Clamp(click + second, -0.92f, 0.92f);
            }
            AudioClip c = AudioClip.Create("RadioSquelchClick", n, 1, rate, false); c.SetData(data, 0); return c;
        }

        // Тихий шум эфира: 2 с бесшовного (кроссфейд) полосового шума, слегка модулированного.
        static AudioClip BuildHissClip()
        {
            const int rate = 24000; const float len = 2f; int n = Mathf.RoundToInt(rate * len); int fade = rate / 20;
            float[] data = new float[n + fade]; System.Random rnd = new System.Random(90210);
            float lp = 0f, hp = 0f;
            for (int i = 0; i < n + fade; i++)
            {
                float w = (float)(rnd.NextDouble() * 2.0 - 1.0);
                lp += (w - lp) * 0.35f; // Немного смягчаем верх.
                hp = 0.82f * (hp + lp - hp * 0.85f); // Полосовой оттенок эфира.
                data[i] = Mathf.Clamp(hp * 0.32f, -0.5f, 0.5f);
            }
            float[] loop = new float[n];
            for (int i = 0; i < n; i++) loop[i] = data[i];
            for (int i = 0; i < fade; i++) // Кроссфейд хвоста в начало — без щелчка на стыке.
            {
                float k = i / (float)fade; loop[i] = Mathf.Lerp(data[i], loop[i] * 0.0f + data[n + i], k);
            }
            AudioClip c = AudioClip.Create("RadioStaticHiss", n, 1, rate, false); c.SetData(loop, 0); return c;
        }

        // v1.24: двухтональный сигнал вызова рации (0.62 с): «пи-пи» селективного вызова в полосе рации.
        static AudioClip BuildCallSignalClip()
        {
            const int rate = 48000; const float len = CallSignalSeconds; int n = Mathf.RoundToInt(rate * len);
            float[] data = new float[n]; System.Random rnd = new System.Random(20261);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate; float v = 0f;
                // Тон 1: 0.00–0.19 с, 1180 Гц; короткая пауза; тон 2: 0.25–0.45 с, 1560 Гц; лёгкий шумовой хвост.
                if (t < 0.19f) v = Tone(t, 1180f) * Mathf.Clamp01(t / 0.008f) * Mathf.Clamp01((0.19f - t) / 0.015f);
                else if (t >= 0.25f && t < 0.45f) v = Tone(t - 0.25f, 1560f) * Mathf.Clamp01((t - 0.25f) / 0.008f) * Mathf.Clamp01((0.45f - t) / 0.015f);
                float hiss = (float)(rnd.NextDouble() * 2.0 - 1.0) * 0.05f * Mathf.Exp(-Mathf.Max(0f, t - 0.45f) / 0.06f);
                data[i] = Mathf.Clamp(v * 0.42f + hiss, -0.9f, 0.9f);
            }
            AudioClip c = AudioClip.Create("RadioCallSignal", n, 1, rate, false); c.SetData(data, 0); return c;
        }

        // Простой двухгармонический тон с мягкой атакой (для сигнала вызова).
        static float Tone(float t, float freq)
        {
            return Mathf.Sin(2f * Mathf.PI * freq * t) * 0.78f + Mathf.Sin(2f * Mathf.PI * freq * 2f * t) * 0.16f + Mathf.Sin(2f * Mathf.PI * freq * 3f * t) * 0.06f;
        }

        // Запускает радиореплику через DSP-тракт: щелчок тангенты → голос через фильтры + шипение эфира → щелчок в конце.
        public bool PlayLine(RadioLine line, float startOffset = 0f)
        {
            EnsureBuilt();
            AudioClip clip = ClipFor(line);
            if (clip == null) { Debug.LogWarning("[RadioVoice] Клип реплики не назначен в AudioLibrary: " + line); return false; }
            bool callAlert = line == RadioLine.RadioIntercept && startOffset <= 0.001f && CallSource != null && _callClip != null; // v1.24: срочный радиоперехват начинается с сигнала вызова рации.
            return PlayClip(clip, line, CuesFor(line), startOffset, callAlert);
        }

        // Запускает произвольный клип (любой из трёх файлов) через тот же тракт; субтитры — по переданной таблице или по имени клипа.
        public bool PlayClip(AudioClip clip, RadioLine line = RadioLine.IntroHelios, RadioSubtitleCue[] cues = null, float startOffset = 0f, bool callAlert = false)
        {
            EnsureBuilt(); if (clip == null) return false;
            if (IsVoiceActive) StopInternal(false); // Предыдущая реплика обрывается без лишнего щелчка закрытия (его даст новая).
            CurrentClip = clip; CurrentLine = line; _startOffset = Mathf.Clamp(startOffset, 0f, Mathf.Max(0f, clip.length - 0.02f));
            _cues = cues ?? CuesForByClipName(clip.name);
            FloatingInterference = line == RadioLine.RadioIntercept; InterferenceOffsetHz = 0f; LowPass.cutoffFrequency = LowPassCutoff; // v1.24: плавающие помехи — у перехвата с серпантина.
            VoiceSource.clip = clip; VoiceSource.volume = DefaultVoiceVolume;
            VoiceSource.time = _startOffset;
            double now = AudioSettings.dspTime; _callDelay = 0f;
            if (callAlert && CallSource != null && _callClip != null) // Сигнал вызова рации перед срочной репликой.
            {
                _callDelay = CallSignalSeconds; CallSource.Stop(); CallSource.Play(); CallSignalCount++;
            }
            _voiceStartDsp = now + _callDelay + SquelchLeadSeconds; _voiceStarted = false; _voiceSeenPlaying = false;
            IsVoiceActive = true;
            SquelchSource.Stop(); SquelchSource.time = 0f;
            if (_callDelay > 0f) { SquelchSource.clip = _squelchClip; SquelchSource.PlayScheduled(now + _callDelay); } // Щелчок тангенты — сразу перед голосом.
            else SquelchSource.PlayOneShot(_squelchClip, 0.9f);
            OpenClickCount++; _hissKick = 0.02f;
            VoiceSource.PlayDelayed(_callDelay + SquelchLeadSeconds); // Голос стартует сразу после щелчка (и сигнала вызова).
            if (!HissSource.isPlaying) { HissSource.volume = 0f; HissSource.time = 0f; HissSource.Play(); }
            if (SubtitlesEnabled) EnsureSubtitleUI();
            UpdateSkipHintState(); // v1.26: сразу показываем подсказку [G] Пропустить запись рядом с субтитрами.
            return true;
        }

        // Определяет таблицу субтитров по имени клипа (если PlayClip вызван напрямую).
        public static RadioSubtitleCue[] CuesForByClipName(string clipName)
        {
            if (!string.IsNullOrEmpty(clipName))
            {
                if (clipName.IndexOf("intercept", StringComparison.OrdinalIgnoreCase) >= 0) return RadioInterceptCues;
                if (clipName.IndexOf("outro", StringComparison.OrdinalIgnoreCase) >= 0) return OutroHeliosCues;
            }
            return IntroHeliosCues;
        }

        // Останавливает реплику вручную (с коротким щелчком закрытия канала, как при отпускании тангенты).
        public void Stop()
        {
            if (!IsVoiceActive) return;
            StopInternal(true);
        }

        void StopInternal(bool playCloseClick, bool instantStop = false)
        {
            if (VoiceSource != null) VoiceSource.Stop(); // Мгновенно останавливаем голос.
            if (CallSource != null) CallSource.Stop(); // И сигнал вызова, если он ещё звучал.
            if (SquelchSource != null) // Отменяем отложенный щелчок и при необходимости даём короткий финальный щелчок отключения рации.
            {
                SquelchSource.Stop();
                if (playCloseClick && _squelchClip != null) { SquelchSource.PlayOneShot(_squelchClip, 0.82f); CloseClickCount++; _hissKick = instantStop ? 0f : 0.015f; }
            }
            IsVoiceActive = false; _voiceStarted = false; _voiceSeenPlaying = false; _cues = null; _callDelay = 0f;
            if (LowPass != null) LowPass.cutoffFrequency = LowPassCutoff; InterferenceOffsetHz = 0f;
            if (instantStop) { _hissKick = 0f; if (HissSource != null) { HissSource.Stop(); HissSource.volume = 0f; } } // Шипение эфира гаснет сразу (без плавного хвоста).
            HideSubtitle(); UpdateSkipHintState(); // Субтитры и подсказка [G] сразу скрываются.
        }

        // v1.26: мгновенный пропуск текущей реплики по G: стоп голоса/шипения/субтитров + короткий финальный щелчок тангенты.
        public void SkipNow()
        {
            if (!IsVoiceActive) { UpdateSkipHintState(); return; }
            StopInternal(true, true);
        }

        // v1.26: есть ли сейчас активная радиопередача/аудиозапись (любой тракт).
        public static bool AnyVoiceActive
        {
            get { for (int i = ActiveProcessors.Count - 1; i >= 0; i--) { RadioVoiceProcessor p = ActiveProcessors[i]; if (p == null) { ActiveProcessors.RemoveAt(i); continue; } if (p.IsVoiceActive) return true; } return false; }
        }

        // v1.26: нажата ли клавиша G (KeyCode.G) в этом кадре.
        public static bool SkipKeyPressed() { return Keyboard.current != null && Keyboard.current.gKey != null && Keyboard.current.gKey.wasPressedThisFrame; }

        // v1.26: открыто ли поле ввода текста/чата (тогда G не перехватываем).
        public static bool IsTextInputFocused()
        {
            EventSystem es = EventSystem.current; if (es != null && es.currentSelectedGameObject != null) { if (es.currentSelectedGameObject.GetComponent<InputField>() != null) return true; }
            InputField[] fields = UnityEngine.Object.FindObjectsByType<InputField>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < fields.Length; i++) if (fields[i] != null && fields[i].isFocused) return true;
            return false;
        }

        // v1.26: обработка G в Update каждого радиотракта (с защитой от повторного срабатывания в одном кадре).
        static void HandleSkipHotkey()
        {
            if (Time.frameCount == _lastHotkeyFrame) return; if (!SkipKeyPressed()) return; if (IsTextInputFocused()) return; if (!AnyVoiceActive) return;
            _lastHotkeyFrame = Time.frameCount; RequestSkip(); // Запрос на пропуск (в коопе — через хост, синхронно для всех).
        }

        // v1.26: пропуск с синхронизацией в коопе: одиночка/хост — сразу (хост рассылает RPC), клиент — ServerRpc хосту.
        public static void RequestSkip()
        {
            if (!AnyVoiceActive) return;
            if (CoopNetwork.IsCoopActive)
            {
                if (CoopNetwork.Role == CoopRole.Host) { if (CoopNetwork.Session != null) CoopNetwork.Session.HostRadioSkip(); else SkipAllLocal(); }
                else if (CoopNetwork.Role == CoopRole.Client) { if (CoopNetwork.Session != null) CoopNetwork.Session.RequestRadioSkipServerRpc(); else SkipAllLocal(); }
                else SkipAllLocal();
            }
            else SkipAllLocal();
        }

        // v1.26: локальный синхронный пропуск всех активных реплик (у всех игроков по RPC) + досрочное завершение финальной катсцены.
        public static void SkipAllLocal()
        {
            for (int i = ActiveProcessors.Count - 1; i >= 0; i--) { RadioVoiceProcessor p = ActiveProcessors[i]; if (p == null) { ActiveProcessors.RemoveAt(i); continue; } if (p.IsVoiceActive) p.SkipNow(); }
            if (SummitFinaleCutscene.Instance != null) SummitFinaleCutscene.Instance.SkipToSummary(); // G во время финального outro_helios сразу открывает окно «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА».
        }

        void Update()
        {
            if (!_built) return;
            HandleSkipHotkey(); // v1.26: G — пропустить активную радиопередачу/аудиозапись (с кооп-синхронизацией).
            float dt = Time.unscaledDeltaTime; // Аудио/субтитры не зависят от паузы времени.
            if (IsVoiceActive)
            {
                if (!_voiceStarted && AudioSettings.dspTime >= _voiceStartDsp && VoiceSource != null) _voiceStarted = true;
                if (_voiceStarted && VoiceSource != null && VoiceSource.isPlaying) _voiceSeenPlaying = true;
                // Реплика доиграла: источник уже играл и остановился (плюс страховка по таймауту, если старт не состоялся).
                bool ended = _voiceStarted && VoiceSource != null && (!VoiceSource.isPlaying && (_voiceSeenPlaying || AudioSettings.dspTime > _voiceStartDsp + 0.25));
                if (ended)
                {
                    IsVoiceActive = false; _voiceStarted = false; _voiceSeenPlaying = false; CloseClickCount++; _cues = null;
                    if (LowPass != null) LowPass.cutoffFrequency = LowPassCutoff; InterferenceOffsetHz = 0f; // После реплики полоса снова строго 3400 Гц.
                    if (SquelchSource != null && _squelchClip != null) { SquelchSource.PlayOneShot(_squelchClip, 0.8f); _hissKick = 0.015f; }
                }
                else UpdateSubtitles();
                if (FloatingInterference && LowPass != null) // v1.24: «плавающие» радиопомехи — срез полосы и шум эфира слегка гуляют.
                {
                    float wob = Mathf.Sin(Time.unscaledTime * 2.1f) * 110f + (Mathf.PerlinNoise(Time.unscaledTime * 1.6f, 9.1f) - 0.5f) * 240f;
                    InterferenceOffsetHz = wob; LowPass.cutoffFrequency = Mathf.Clamp(LowPassCutoff + wob, 2900f, 3600f);
                }
            }
            else if (SubtitlesVisible || _subAlpha > 0.001f) UpdateSubtitlesIdle(dt);
            UpdateHiss(dt);
            UpdateSkipHintState(); // v1.26: подсказка [G] Пропустить запись видна, пока активна реплика.
        }

        void UpdateHiss(float dt)
        {
            if (HissSource == null) return;
            float speaking = IsVoiceActive && AudioSettings.dspTime >= _voiceStartDsp - _callDelay - SquelchLeadSeconds - 0.01 ? 1f : 0f; // Шипение эфира открывается вместе с сигналом вызова/щелчком тангенты и держится до конца реплики.
            float flutter = 1f; // v1.24: плавающие помехи — медленное гуляние уровня шума + редкие всплески треска.
            if (FloatingInterference && speaking > 0f)
            {
                float n1 = Mathf.PerlinNoise(Time.unscaledTime * 0.85f, 5.3f); float n2 = Mathf.PerlinNoise(Time.unscaledTime * 4.6f, 1.9f);
                flutter = 0.75f + 0.55f * n1 + (n2 > 0.66f ? 2.2f * (n2 - 0.66f) / 0.34f : 0f);
            }
            float target = speaking * HissTargetVolume * flutter;
            float vol = Mathf.MoveTowards(HissSource.volume, target, dt * HissTargetVolume * 6f); // Плавное появление/затухание шипения.
            _hissKick = Mathf.MoveTowards(_hissKick, 0f, dt * 0.08f);
            HissSource.volume = Mathf.Clamp01(vol + (_hissKick > 0f ? _hissKick * 0.6f : 0f));
            if (!IsVoiceActive && HissSource.volume <= 0.001f && HissSource.isPlaying) { HissSource.Stop(); HissSource.volume = 0f; }
        }

        // --- Синхронные субтитры ---
        void EnsureSubtitleUI()
        {
            if (_subCanvas != null) return;
            GameObject cgo = new GameObject("RadioSubtitleCanvas", typeof(Canvas), typeof(CanvasScaler));
            cgo.transform.SetParent(transform, false);
            _subCanvas = cgo.GetComponent<Canvas>(); _subCanvas.renderMode = RenderMode.ScreenSpaceOverlay; _subCanvas.sortingOrder = 130;
            CanvasScaler sc = cgo.GetComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f;

            RectTransform panel = RuntimeKit.UiPanel("RadioSubtitlePanel", cgo.transform, new Color(0.015f, 0.035f, 0.07f, 0.84f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 56f), new Vector2(1280f, 120f));
            panel.GetComponent<Image>().raycastTarget = false;
            _subGroup = panel.gameObject.AddComponent<CanvasGroup>(); _subGroup.alpha = 0f; _subGroup.blocksRaycasts = false; _subGroup.interactable = false;
            // Тонкая цветная полоса-акцент слева и линия канала.
            _subAccent = RuntimeKit.UiPanel("Accent", panel, new Color(0.32f, 0.86f, 0.98f, 0.95f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(6f, 0f)).GetComponent<Image>(); _subAccent.raycastTarget = false;
            RectTransform topLine = RuntimeKit.UiPanel("TopLine", panel, new Color(0.32f, 0.86f, 0.98f, 0.35f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(0f, 2f)); topLine.GetComponent<Image>().raycastTarget = false;
            Font font = RuntimeKit.UiFont();
            _subSpeaker = RuntimeKit.UiText("Speaker", panel, "ГЕЛИОС · КАНАЛ СВЯЗИ", font, 16, new Color(0.45f, 0.9f, 1f, 0.95f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(26f, -14f), new Vector2(-20f, -4f));
            _subText = RuntimeKit.UiText("Line", panel, "", font, 25, new Color(0.94f, 0.97f, 1f, 1f), TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(26f, 10f), new Vector2(-24f, -30f), true);
            _subText.lineSpacing = 1.08f;
            // v1.26: мини-подсказка «[G] Пропустить запись» рядом с субтитрами (справа над плашкой, не зависит от их плавной альфы).
            _skipHintRoot = RuntimeKit.UiPanel("RadioSkipHint", cgo.transform, new Color(0.04f, 0.08f, 0.13f, 0.92f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(1f, 0f), new Vector2(636f, 184f), new Vector2(238f, 32f));
            Image shBg = _skipHintRoot.GetComponent<Image>(); shBg.raycastTarget = false;
            RectTransform shLine = RuntimeKit.UiPanel("Accent", _skipHintRoot, new Color(0.32f, 0.86f, 0.98f, 0.9f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(4f, 0f)); shLine.GetComponent<Image>().raycastTarget = false;
            _skipHintText = RuntimeKit.UiText("Text", _skipHintRoot, SkipHintLabel, font, 15, new Color(0.62f, 0.93f, 1f, 1f), TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-4f, 0f));
            _skipHintRoot.gameObject.SetActive(false); SkipHintVisible = false;
        }

        // v1.26: показывает/скрывает подсказку [G] Пропустить запись и синхронизирует активность Canvas субтитров.
        void UpdateSkipHintState()
        {
            bool showHint = IsVoiceActive && _skipHintRoot != null;
            if (_skipHintRoot != null && _skipHintRoot.gameObject.activeSelf != showHint) _skipHintRoot.gameObject.SetActive(showHint);
            SkipHintVisible = showHint && _subCanvas != null && _subCanvas.gameObject.activeSelf;
            SyncSubtitleCanvas();
            SkipHintVisible = showHint && _subCanvas != null && _subCanvas.gameObject.activeSelf;
        }

        // Canvas субтитров активен, пока видны субтитры или подсказка [G].
        void SyncSubtitleCanvas()
        {
            if (_subCanvas == null) return; bool need = (_subGroup != null && _subGroup.alpha > 0.01f) || (IsVoiceActive && _skipHintRoot != null);
            if (_subCanvas.gameObject.activeSelf != need) _subCanvas.gameObject.SetActive(need);
        }

        void UpdateSubtitles()
        {
            if (!SubtitlesEnabled || _cues == null || _cues.Length == 0) { if (SubtitlesVisible) HideSubtitle(); return; }
            if (!_voiceStarted) { _subAlpha = Mathf.MoveTowards(_subAlpha, 0f, Time.unscaledDeltaTime / 0.10f); ApplySubtitleVisual(_subAlpha); return; } // Субтитры появляются вместе с голосом, а не во время сигнала вызова.
            float t = PlaybackTime; RadioSubtitleCue active = default; bool found = false;
            for (int i = 0; i < _cues.Length; i++)
            {
                if (t >= _cues[i].start - 0.02f && t <= _cues[i].end + 0.02f) { active = _cues[i]; found = true; break; }
            }
            if (!found) { _subAlpha = Mathf.MoveTowards(_subAlpha, 0f, Time.unscaledDeltaTime / 0.12f); ApplySubtitleVisual(_subAlpha); return; }
            float a = Mathf.Clamp01(Mathf.Min((t - active.start + 0.02f) / 0.10f, (active.end + 0.02f - t) / 0.12f));
            _subAlpha = Mathf.MoveTowards(_subAlpha, a, Time.unscaledDeltaTime / 0.08f);
            ApplySubtitleVisual(_subAlpha);
            if (active.text != _lastSubText) { _lastSubText = active.text; CurrentSubtitleText = active.text; if (_subText != null) _subText.text = active.text; }
        }

        void UpdateSubtitlesIdle(float dt)
        {
            _subAlpha = Mathf.MoveTowards(_subAlpha, 0f, dt / 0.15f); ApplySubtitleVisual(_subAlpha);
        }

        void ApplySubtitleVisual(float alpha)
        {
            if (_subGroup == null) return;
            _subGroup.alpha = Mathf.Clamp01(alpha); SubtitlesVisible = _subGroup.alpha > 0.01f;
            SyncSubtitleCanvas(); // Canvas остаётся активным, если видна подсказка [G].
        }

        // Скрывает плашку субтитров немедленно (при остановке/смене реплики).
        void HideSubtitle() { _subAlpha = 0f; _lastSubText = ""; CurrentSubtitleText = ""; ApplySubtitleVisual(0f); }
    }
}
