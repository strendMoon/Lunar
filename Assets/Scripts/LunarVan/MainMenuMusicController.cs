using UnityEngine;

namespace LunarVan
{
    /// <summary>
    /// v0.96: бесшовная фоновая музыка Главного меню. Два чередующихся AudioSource (A/B) играют один и тот же клип
    /// со сдвигом (длина трека − кроссфейд); старт следующего источника планируется через AudioSettings.dspTime (PlayScheduled),
    /// а громкость плавно перетекает по equal-power кроссфейду 2.8 с. Оба источника направлены в группу Music MainAudioMixer,
    /// поэтому громкость регулируется ползунком «Музыка» и сохраняется через GameSettings.
    /// </summary>
    [DisallowMultipleComponent]
    public class MainMenuMusicController : MonoBehaviour
    {
        public AudioClip Clip; // Клип Assets/Audio/Music/MainMenuMusic.wav.
        public float CrossfadeSeconds = 2.8f; // Длительность нахлёста конца с началом (2.5–3 с).
        public float SourceVolume = 1f; // Базовая громкость источников (0 дБ в группе Music = 1).
        public AudioSource SourceA; // Первый источник (A).
        public AudioSource SourceB; // Второй источник (B).

        AudioSource[] _sources = new AudioSource[2]; // Упорядоченные источники [A, B].
        AudioSource _a, _b; // Ссылки на источники.
        int _active; // Индекс активного (играющего с полной громкостью) источника.
        int _incoming; // Индекс следующего источника (кроссфейд-входящий).
        double _clipLength; // Длина клипа, сек.
        double _fade; // Длительность кроссфейда, сек.
        double _cycle; // Период запуска следующего источника = длина − кроссфейд.
        double _activeStartDsp; // dsp-время старта активного источника.
        double _incomingStartDsp; // dsp-время старта входящего источника.
        bool _incomingScheduled; // Запланирован ли уже входящий источник через PlayScheduled.
        bool _running; // Идёт ли воспроизведение.
        float _fadeAlpha; // 0..1 прогресс кроссфейда (для отладки/тестов).

        public bool IsRunning => _running; // Идёт ли музыка.
        public bool IsCrossfading => _running && _fadeAlpha > 0f && _fadeAlpha < 1f; // Идёт ли сейчас нахлёст.
        public float CrossfadeAlpha => _fadeAlpha; // 0..1 прогресс кроссфейда.
        public double NextSwitchDspTime => _incomingStartDsp; // dsp-время старта следующего источника.
        public double FadeDuration => _fade; // Фактическая длительность кроссфейда.
        public double TrackLength => _clipLength; // Длина клипа.
        public int ActiveSourceIndex => _active; // Активный источник.
        public AudioSource ActiveSource => _sources[_active]; // Активный AudioSource.
        public AudioSource InactiveSource => _sources[_incoming]; // Входящий/второй AudioSource.
        public AudioSource SourceFor(int index) { return _sources != null && index >= 0 && index < 2 ? _sources[index] : null; } // Источник по индексу.

        void Awake()
        {
            ResolveSources(); // Находим/создаём два AudioSource.
            if (Clip == null) Clip = Resources.Load<AudioClip>("Audio/Music/MainMenuMusic"); // Запасной путь, если ссылка не сериализована.
            for (int i = 0; i < 2; i++) Configure(_sources[i]); // Настройка источников и маршрутизация в Music.
        }

        void OnEnable()
        {
            // Если компонент включён в рантайме до Start — подготовка источников безопасна и повторяема.
            if (_sources != null && _sources[0] != null) { ResolveSources(); Configure(_a); Configure(_b); }
        }

        void Start()
        {
            ResolveSources(); if (Clip == null) Clip = Resources.Load<AudioClip>("Audio/Music/MainMenuMusic");
            if (Clip == null) { Debug.LogWarning("[LunarVan] MainMenuMusicController: клип MainMenuMusic не найден — фоновая музыка меню отключена."); return; }
            Configure(_a); Configure(_b);
            Begin();
        }

        void ResolveSources()
        {
            if (SourceA == null) SourceA = FindOrCreateSource("MenuMusicSourceA");
            if (SourceB == null) SourceB = FindOrCreateSource("MenuMusicSourceB");
            _a = SourceA; _b = SourceB; _sources[0] = _a; _sources[1] = _b;
        }

        AudioSource FindOrCreateSource(string sourceName)
        {
            Transform t = transform.Find(sourceName);
            if (t == null) { GameObject go = new GameObject(sourceName); go.transform.SetParent(transform, false); t = go.transform; }
            AudioSource s = t.GetComponent<AudioSource>(); if (s == null) s = t.gameObject.AddComponent<AudioSource>();
            return s;
        }

        void Configure(AudioSource s)
        {
            if (s == null) return;
            s.clip = Clip; s.playOnAwake = false; s.loop = false; // Зацикливание делает наш dsp-планировщик с кроссфейдом, а не AudioSource.loop (без щелчка на стыке).
            s.spatialBlend = 0f; s.volume = 0f; s.pitch = 1f; s.mute = false; s.priority = 0; s.bypassEffects = false; s.bypassListenerEffects = false; s.reverbZoneMix = 0f;
            AudioManager.Route(s, AudioChannel.Music); // Оба источника → группа Music MainAudioMixer (ползунок «Музыка»).
        }

        void Begin()
        {
            StopAll();
            _clipLength = Mathf.Max(0.1f, Clip.length);
            _fade = Mathf.Clamp(CrossfadeSeconds, 0.1f, Mathf.Min(3f, (float)_clipLength * 0.30f)); // 2.8 с по умолчанию (в пределах 2.5–3 с).
            _cycle = Mathf.Max(0.05f, (float)(_clipLength - _fade));
            _active = 0; _incoming = 1; _fadeAlpha = 0f; _incomingScheduled = false;
            _activeStartDsp = AudioSettings.dspTime + 0.30; // Небольшой запас на подготовку первого источника.
            _incomingStartDsp = _activeStartDsp + _cycle;
            StartSource(0, _activeStartDsp);
            _sources[0].volume = SourceVolume; _sources[1].volume = 0f;
            _running = true;
        }

        void StartSource(int index, double dspTime)
        {
            AudioSource s = _sources[index]; if (s == null || Clip == null) return;
            s.Stop(); s.clip = Clip; s.timeSamples = 0; s.volume = 0f; s.PlayScheduled(dspTime); // Точный старт по часам DSP.
        }

        void StopAll()
        {
            if (_sources != null) for (int i = 0; i < 2; i++) if (_sources[i] != null) { _sources[i].Stop(); _sources[i].volume = 0f; }
            _running = false; _incomingScheduled = false; _fadeAlpha = 0f;
        }

        void OnDisable() { StopAll(); }

        void Update()
        {
            if (!_running || _sources == null || _a == null || _b == null) return;
            double now = AudioSettings.dspTime;
            // Планируем входящий источник заранее (за 0.25 с до старта) через dspTime.
            if (!_incomingScheduled && now >= _incomingStartDsp - 0.25)
            {
                StartSource(_incoming, _incomingStartDsp); _incomingScheduled = true;
            }
            if (now < _incomingStartDsp)
            {
                // До начала нахлёста активный источник звучит на полной громкости.
                _fadeAlpha = 0f; _sources[_active].volume = SourceVolume; _sources[_incoming].volume = 0f;
                return;
            }
            // Кроссфейд: исходящий затухает, входящий нарастает (equal-power, без провала громкости).
            float u = Mathf.Clamp01((float)((now - _incomingStartDsp) / _fade));
            _fadeAlpha = u;
            float outGain = Mathf.Cos(u * Mathf.PI * 0.5f); float inGain = Mathf.Sin(u * Mathf.PI * 0.5f);
            _sources[_active].volume = SourceVolume * outGain; _sources[_incoming].volume = SourceVolume * inGain;
            if (u >= 1f || !_sources[_active].isPlaying)
            {
                // Нахлёст завершён: старый источник доиграл (или уже остановлен), меняем роли A/B.
                _sources[_active].Stop(); _sources[_active].timeSamples = 0; _sources[_active].volume = 0f;
                int oldActive = _active; _active = _incoming; _incoming = oldActive;
                _activeStartDsp = _incomingStartDsp; _incomingStartDsp += _cycle; _incomingScheduled = false; _fadeAlpha = 0f;
                _sources[_active].volume = SourceVolume; _sources[_incoming].volume = 0f;
            }
        }

        /// <summary>Перезапуск планировщика с начала (например, после смены настроек/для тестов).</summary>
        public void Restart() { if (_sources != null && _sources[0] != null && Clip != null) { Configure(_a); Configure(_b); Begin(); } }
    }
}
