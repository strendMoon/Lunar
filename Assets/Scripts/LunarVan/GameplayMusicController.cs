using UnityEngine;

namespace LunarVan
{
    /// <summary>
    /// v0.97: бесшовная фоновая музыка игровой сцены (GameScene). Два чередующихся AudioSource (A/B) играют один клип
    /// со сдвигом (длина трека − кроссфейд 3.0 с); старт следующего источника планируется через AudioSettings.dspTime
    /// (PlayScheduled), громкость перетекает по equal-power кроссфейду. Оба источника идут строго в группу Music
    /// MainAudioMixer (ползунок «Музыка»), базовая громкость 0.62 — комфортный фон, не перебивающий шаги и голос.
    /// </summary>
    [DisallowMultipleComponent]
    public class GameplayMusicController : MonoBehaviour
    {
        public AudioClip Clip; // Клип Assets/Audio/Music/GameplayMusic.wav (из AudioLibrary.gameplayMusic).
        public float CrossfadeSeconds = 3.0f; // Нахлёст конца с началом трека (3 с).
        public float SourceVolume = 0.62f; // Комфортная базовая громкость (в группе Music; регулируется ползунком «Музыка»).
        public AudioSource SourceA; // Первый источник (A).
        public AudioSource SourceB; // Второй источник (B).

        WorldBootstrap _world; // Мир (для повторной инициализации).
        AudioSource[] _sources = new AudioSource[2]; // [A, B].
        int _active, _incoming; // Активный (полная громкость) и входящий (кроссфейд) источники.
        double _clipLength, _fade, _cycle; // Длина клипа, кроссфейд, период запуска следующего источника.
        double _activeStartDsp, _incomingStartDsp; // dsp-время старта активного и входящего источников.
        bool _incomingScheduled, _running; // Запланирован ли входящий; идёт ли воспроизведение.
        float _fadeAlpha; // 0..1 прогресс кроссфейда.

        public bool IsRunning => _running;
        public bool IsCrossfading => _running && _fadeAlpha > 0f && _fadeAlpha < 1f;
        public float CrossfadeAlpha => _fadeAlpha;
        public double NextSwitchDspTime => _incomingStartDsp;
        public double FadeDuration => _fade;
        public double TrackLength => _clipLength;
        public int ActiveSourceIndex => _active;
        public AudioSource ActiveSource => _sources[_active];
        public AudioSource InactiveSource => _sources[_incoming];
        public AudioSource SourceFor(int index) { return _sources != null && index >= 0 && index < 2 ? _sources[index] : null; }

        // Вызывается из WorldBootstrap.Start (и в Edit Mode при запекании GameScene).
        public void Initialize(WorldBootstrap world)
        {
            _world = world;
            ResolveSources();
            if (Clip == null)
            {
                AudioLibrary lib = Sfx.Library; if (lib != null) Clip = lib.gameplayMusic; // Клип из Resources/Audio/AudioLibrary.asset.
                if (Clip == null) Clip = Resources.Load<AudioClip>("Audio/Music/GameplayMusic");
            }
            for (int i = 0; i < 2; i++) Configure(_sources[i]);
            if (Clip == null) { Debug.LogWarning("[LunarVan] GameplayMusicController: клип GameplayMusic не найден — музыка игровой сцены отключена."); return; }
            if (Application.isPlaying) Begin(); // В рантайме запускаем сразу; в Edit Mode (запекание сцены) только сериализуем ссылки.
        }

        void Start()
        {
            ResolveSources();
            if (Clip == null && Sfx.Library != null) Clip = Sfx.Library.gameplayMusic;
            Configure(_sources[0]); Configure(_sources[1]);
            if (Application.isPlaying && !_running && Clip != null) Begin(); // Запасной запуск, если Initialize не вызван.
        }

        void OnEnable()
        {
            if (_sources != null && _sources[0] != null) { ResolveSources(); Configure(_sources[0]); Configure(_sources[1]); }
        }

        void ResolveSources()
        {
            if (SourceA == null) SourceA = FindOrCreateSource("GameplayMusicSourceA");
            if (SourceB == null) SourceB = FindOrCreateSource("GameplayMusicSourceB");
            _sources[0] = SourceA; _sources[1] = SourceB;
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
            s.clip = Clip; s.playOnAwake = false; s.loop = false; // Цикл — через dsp-планировщик и кроссфейд, а не AudioSource.loop.
            s.spatialBlend = 0f; s.volume = 0f; s.pitch = 1f; s.mute = false; s.priority = 8; s.bypassEffects = false; s.bypassListenerEffects = false; s.reverbZoneMix = 0f;
            AudioManager.Route(s, AudioChannel.Music); // Строго группа Music MainAudioMixer (ползунок «Музыка»).
        }

        void Begin()
        {
            StopAll();
            _clipLength = Mathf.Max(0.1f, Clip.length);
            _fade = Mathf.Clamp(CrossfadeSeconds, 0.1f, Mathf.Min(3f, (float)_clipLength * 0.30f)); // 3.0 с для 15-секундного трека.
            _cycle = Mathf.Max(0.05f, (float)(_clipLength - _fade)); // 12.0 с.
            _active = 0; _incoming = 1; _fadeAlpha = 0f; _incomingScheduled = false;
            _activeStartDsp = AudioSettings.dspTime + 0.30;
            _incomingStartDsp = _activeStartDsp + _cycle;
            StartSource(0, _activeStartDsp);
            _sources[0].volume = SourceVolume; _sources[1].volume = 0f;
            _running = true;
        }

        void StartSource(int index, double dspTime)
        {
            AudioSource s = _sources[index]; if (s == null || Clip == null) return;
            s.Stop(); s.clip = Clip; s.timeSamples = 0; s.volume = 0f; s.PlayScheduled(dspTime); // Точный старт по dspTime.
        }

        void StopAll()
        {
            if (_sources != null) for (int i = 0; i < 2; i++) if (_sources[i] != null) { _sources[i].Stop(); _sources[i].volume = 0f; }
            _running = false; _incomingScheduled = false; _fadeAlpha = 0f;
        }

        void OnDisable() { StopAll(); }

        void Update()
        {
            if (!_running || _sources == null || _sources[0] == null || _sources[1] == null) return;
            double now = AudioSettings.dspTime;
            if (!_incomingScheduled && now >= _incomingStartDsp - 0.25) { StartSource(_incoming, _incomingStartDsp); _incomingScheduled = true; }
            if (now < _incomingStartDsp)
            {
                _fadeAlpha = 0f; _sources[_active].volume = SourceVolume; _sources[_incoming].volume = 0f;
                return;
            }
            float u = Mathf.Clamp01((float)((now - _incomingStartDsp) / _fade)); _fadeAlpha = u;
            float outGain = Mathf.Cos(u * Mathf.PI * 0.5f); float inGain = Mathf.Sin(u * Mathf.PI * 0.5f); // Equal-power кроссфейд.
            _sources[_active].volume = SourceVolume * outGain; _sources[_incoming].volume = SourceVolume * inGain;
            if (u >= 1f || !_sources[_active].isPlaying)
            {
                _sources[_active].Stop(); _sources[_active].timeSamples = 0; _sources[_active].volume = 0f;
                int oldActive = _active; _active = _incoming; _incoming = oldActive;
                _activeStartDsp = _incomingStartDsp; _incomingStartDsp += _cycle; _incomingScheduled = false; _fadeAlpha = 0f;
                _sources[_active].volume = SourceVolume; _sources[_incoming].volume = 0f;
            }
        }
    }
}
