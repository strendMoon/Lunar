using System; // StringComparison.
using UnityEngine; // MonoBehaviour, AudioSource, Physics.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Система шагов игрока (FootstepSystem): синхронно с перемещением/анимацией ходьбы и бега проигрывает шаги
    /// с разбросом тона 0.92–1.08 и лёгким разбросом громкости. Поверхность определяется Raycast-ом вниз:
    /// триггер внутри броневика → резиновый настил кабины (глухо, с LowPass и лёгкой реверберацией);
    /// слой ступеней/металлические площадки → звонкий металл; Terrain → хрустящий лунный реголит.
    /// Локальный игрок слышит шаги чётко от себя (2D, группа SFX). Для мультиплеера есть статический API
    /// PlayRemoteFootstep: шаги других игроков создаются в 3D (spatialBlend = 1.0) в точке их модели, группа SFX.
    /// </summary>
    public class FootstepSystem : MonoBehaviour
    {
        PlayerRig _player; // Владелец-игрок.
        AudioSource _localSource; // Локальный источник шагов (2D, группа SFX).
        AudioLowPassFilter _lowPass; // Приглушение шагов по настилу кабины.
        AudioReverbFilter _reverb; // Лёгкая реверберация закрытого пространства кабины.
        Vector3 _lastPos; // Позиция в прошлом кадре.
        PlayerMode _lastMode; // Режим в прошлом кадре.
        float _stride; // Накопленная дистанция с последнего шага.
        bool _hasLast; // Была ли прошлая позиция.

        // --- Публичное состояние (для тестов/отладки/мультиплеера) ---
        public int StepCount { get; private set; } // Сколько шагов сделано локальным игроком.
        public SurfaceType LastSurface { get; private set; } // Поверхность последнего шага.
        public float LastStepPitch { get; private set; } = 1f; // Тон последнего шага (0.92–1.08).
        public float LastStepVolume { get; private set; } // Громкость последнего шага.
        public AudioSource LocalSource => _localSource; // Локальный источник (2D, SFX).
        public bool LocalLowPassActive => _lowPass != null && _lowPass.enabled; // Включён ли LowPass (шаг по кабине).
        public bool LocalReverbActive => _reverb != null && _reverb.enabled; // Включена ли реверберация кабины.
        public float StrideAccumulated => _stride; // Накопленная дистанция (для отладки).
        public int LandingCount { get; private set; } // Сколько приземлений озвучено (v0.22).
        public SurfaceType LastLandingSurface { get; private set; } // Поверхность последнего приземления.

        // Инициализация: создаёт локальный 2D-источник шагов с фильтрами (группа SFX).
        public void Initialize(PlayerRig player)
        {
            _player = player; // Запоминаем игрока.
            GameObject go = new GameObject("FootstepAudio"); // Объект источника.
            go.transform.SetParent(transform, false); // Дочерний игроку.
            _localSource = go.AddComponent<AudioSource>(); // Источник.
            _localSource.playOnAwake = false; _localSource.loop = false; _localSource.spatialBlend = 0f; _localSource.dopplerLevel = 0f; _localSource.volume = 1f; // 2D, чётко от себя.
            AudioManager.Route(_localSource, AudioChannel.Sfx); // Группа SFX.
            _lowPass = go.AddComponent<AudioLowPassFilter>(); _lowPass.enabled = false; _lowPass.cutoffFrequency = 22000f; _lowPass.lowpassResonanceQ = 1f; // Приглушение для кабины.
            _reverb = go.AddComponent<AudioReverbFilter>(); _reverb.enabled = false; _reverb.reverbPreset = AudioReverbPreset.Room; _reverb.dryLevel = -2f; _reverb.room = -1400f; _reverb.decayTime = 0.45f; _reverb.reverbLevel = -8f; _reverb.reflectionsLevel = -12f; // Лёгкая реверберация.
            _lastPos = transform.position; _lastMode = player != null ? player.Mode : PlayerMode.OnFoot; // Начальная позиция.
        }

        // Каждый кадр: накапливаем реально пройденную дистанцию и делаем шаг при пересечении длины шага.
        void Update()
        {
            if (_player == null) return; // Не инициализировано.
            float dt = Time.deltaTime; // Игровое время (пауза → 0).
            if (dt <= 0f || _player.IsRespawning) { _hasLast = false; return; } // Пауза/респаун — шаги не считаем.
            PlayerMode mode = _player.Mode; // Текущий режим.
            Vector3 pos = _player.transform.position; // Позиция ног/корня.
            if (!_hasLast || mode != _lastMode) { _lastPos = pos; _lastMode = mode; _hasLast = true; _stride = 0f; return; } // Телепорт/смена режима — сбрасываем шаг.
            Vector3 delta = pos - _lastPos; _lastPos = pos; // Перемещение за кадр.
            float moved = new Vector2(delta.x, delta.z).magnitude; // Горизонтальное перемещение.
            if (moved > 2.2f) { _stride = 0f; return; } // Телепорт (тесты/возрождение) — не шагаем.
            if (mode == PlayerMode.Driving) { _stride = 0f; return; } // За рулём шагов нет.
            if (mode == PlayerMode.OnFoot && !_player.IsGrounded) { _stride = Mathf.Min(_stride, 0.6f); return; } // В прыжке/полёте шаги не копим.
            if (moved < 0.0005f) return; // Стоим на месте.
            float speed = moved / dt; // Фактическая скорость.
            bool sprint = mode == PlayerMode.OnFoot && speed > 4.5f; // Бег.
            float strideLen = mode == PlayerMode.InVan ? 1.05f : (sprint ? 1.65f : 1.5f); // Длина шага: бег на Shift чаще (1.65 м), синхронно с Animator-бегом.
            _stride += moved; // Копим дистанцию.
            if (_stride >= strideLen) // Пора сделать шаг.
            {
                _stride -= strideLen; if (_stride > strideLen) _stride = 0f; // Остаток (с защитой от накопления).
                DoStep(DetectSurface(), mode, sprint); // Звук шага.
            }
        }

        // Определяет поверхность под ногами лучом вниз (триггер кабины, слой ступеней/металла, Terrain → реголит).
        public SurfaceType DetectSurface()
        {
            if (_player == null) return SurfaceType.Regolith; // Нет игрока.
            Vector3 origin = _player.transform.position + Vector3.up * 0.35f; // Чуть выше ног.
            int mask = (1 << Layers.Van) | (1 << Layers.Step) | (1 << Layers.Terrain) | (1 << Layers.Prop); // Что может быть под ногами.
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 1.4f, mask, QueryTriggerInteraction.Collide); // Луч вниз (включая триггеры).
            if (hits != null && hits.Length > 0) // Есть попадания.
            {
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance)); // От ближнего к дальнему.
                for (int i = 0; i < hits.Length; i++) // По попаданиям.
                {
                    Collider c = hits[i].collider; if (c == null) continue; // Нет коллайдера.
                    GameObject go = c.gameObject; int layer = go.layer; // Объект и слой.
                    if (layer == Layers.Step) return SurfaceType.Metal; // Ступени/порожек/металлические площадки (триггеры Layer.Step).
                    if (layer == Layers.Van) // Броневик.
                    {
                        if (go.name == "VanInteriorTrigger" || _player.Mode == PlayerMode.InVan || _player.Mode == PlayerMode.Driving) return SurfaceType.VanInterior; // Триггер внутри кабины → резиновый настил.
                        continue; // Иначе (внешний корпус) смотрим, что ниже.
                    }
                    if (layer == Layers.Prop) // Индустриальные конструкции/декор.
                    {
                        if (IsMetalName(go.name)) return SurfaceType.Metal; // Металлические конструкции по имени.
                        continue; // Остальное пропускаем.
                    }
                    if (layer == Layers.Terrain) // Рельеф/дорога/площадки.
                    {
                        return IsMetalName(go.name) ? SurfaceType.Metal : SurfaceType.Regolith; // Металлическая площадка или лунный реголит/дорога.
                    }
                }
            }
            return _player.Mode == PlayerMode.InVan ? SurfaceType.VanInterior : SurfaceType.Regolith; // Запасной вариант по режиму.
        }

        // Металлическая ли поверхность по имени объекта (ступени, мосты, площадки, конструкции).
        static bool IsMetalName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false; // Нет имени.
            return n.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Bridge", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Pad", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Stairs", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Landing", StringComparison.OrdinalIgnoreCase) >= 0; // Признаки металла.
        }

        // Проигрывает локальный шаг: случайный тон 0.92–1.08, лёгкий разброс громкости, фильтры для кабины.
        void DoStep(SurfaceType surface, PlayerMode mode, bool sprint)
        {
            AudioClip clip = Sfx.RandomFootstep(surface, out int variant); // Клип вариации из AudioLibrary.
            if (clip == null) return; // Нет клипа — шаг без звука (не синтезируем).
            float pitch = UnityEngine.Random.Range(0.92f, 1.08f); // Разброс тона по ТЗ.
            float baseVol = surface == SurfaceType.VanInterior ? 0.42f : (surface == SurfaceType.Metal ? 0.62f : 0.52f); // База по поверхности.
            float volume = baseVol * UnityEngine.Random.Range(0.9f, 1f) * (sprint ? 1.12f : 1f); // Лёгкий разброс громкости и бег чуть громче.
            bool inCabin = surface == SurfaceType.VanInterior; // Глухой настил кабины.
            if (_lowPass != null) { _lowPass.enabled = inCabin; _lowPass.cutoffFrequency = inCabin ? 1500f : 22000f; } // Приглушение высоких для кабины.
            if (_reverb != null) { _reverb.enabled = inCabin; if (inCabin) _reverb.reverbPreset = AudioReverbPreset.Room; } // Лёгкая реверберация закрытого пространства.
            if (_localSource != null) { _localSource.pitch = pitch; _localSource.PlayOneShot(clip, Mathf.Clamp01(volume)); } // Играем 2D в группе SFX.
            StepCount++; LastSurface = surface; LastStepPitch = pitch; LastStepVolume = volume; // Счётчики/статистика.
        }

        // v0.22: мягкое приземление — звук шага по текущей поверхности (чуть ниже тоном и громче), с фильтрами кабины.
        public void PlayLanding()
        {
            SurfaceType surface = DetectSurface(); // Текущая поверхность под ногами.
            AudioClip clip = Sfx.RandomFootstep(surface, out int variant); // Реальный CC0-сэмпл поверхности.
            LastLandingSurface = surface; LandingCount++; // Счётчики/статистика.
            if (clip == null) return; // Нет клипа.
            float pitch = UnityEngine.Random.Range(0.84f, 0.96f); // Ниже обычного шага — мягкое приземление.
            float baseVol = surface == SurfaceType.VanInterior ? 0.46f : (surface == SurfaceType.Metal ? 0.68f : 0.58f); // База по поверхности.
            float volume = Mathf.Clamp01(baseVol * UnityEngine.Random.Range(0.92f, 1f) * 1.12f); // Чуть громче шага.
            bool inCabin = surface == SurfaceType.VanInterior; // Кабина — приглушённо.
            if (_lowPass != null) { _lowPass.enabled = inCabin; _lowPass.cutoffFrequency = inCabin ? 1500f : 22000f; } // LowPass кабины.
            if (_reverb != null) { _reverb.enabled = inCabin; if (inCabin) _reverb.reverbPreset = AudioReverbPreset.Room; } // Реверб кабины.
            if (_localSource != null) { _localSource.pitch = pitch; _localSource.PlayOneShot(clip, volume); } // 2D в группе SFX.
            LastStepPitch = pitch; LastStepVolume = volume; // Для тестов/отладки.
        }

        // --- Мультиплеер: шаги других игроков в 3D-пространстве (spatialBlend = 1.0), группа SFX ---
        // Приземление удалённого игрока (v0.22): 3D-звук по поверхности в точке модели.
        public static AudioSource PlayRemoteLanding(Transform remotePlayerModel, SurfaceType surface)
        {
            Vector3 pos = remotePlayerModel != null ? remotePlayerModel.position : Vector3.zero; // Позиция модели.
            return PlayRemoteLanding(pos, surface); // Общий метод.
        }

        public static AudioSource PlayRemoteLanding(Vector3 pos, SurfaceType surface)
        {
            AudioClip clip = Sfx.RandomFootstep(surface, out int variant); // Клип поверхности.
            if (clip == null) return null; // Нет клипа.
            float pitch = UnityEngine.Random.Range(0.84f, 0.96f); // Ниже тоном.
            float baseVol = surface == SurfaceType.VanInterior ? 0.46f : (surface == SurfaceType.Metal ? 0.68f : 0.58f); // Громкость.
            GameObject go = new GameObject("RemoteLanding"); go.transform.position = pos; // Объект в точке приземления.
            AudioSource s = go.AddComponent<AudioSource>(); // Источник.
            s.playOnAwake = false; s.loop = false; s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Logarithmic; s.minDistance = 1.4f; s.maxDistance = 28f; s.dopplerLevel = 0f; s.spread = 30f; // 3D.
            s.clip = clip; s.pitch = pitch; s.volume = Mathf.Clamp01(baseVol * 1.12f); // Параметры.
            AudioManager.Route(s, AudioChannel.Sfx); // Группа SFX.
            if (surface == SurfaceType.VanInterior) { AudioLowPassFilter lp = go.AddComponent<AudioLowPassFilter>(); lp.cutoffFrequency = 1500f; lp.lowpassResonanceQ = 1f; } // Кабина.
            s.Play(); // Играем.
            SfxAutoDestroy.AutoDestroy(go, clip.length / Mathf.Max(0.1f, Mathf.Abs(pitch)) + 0.15f); // Удаляем после окончания.
            return s; // Источник.
        }

        // Вызывается сетевым слоем/скриптом удалённого игрока в точке его модели (Transform) при шаге.
        public static AudioSource PlayRemoteFootstep(Transform remotePlayerModel, SurfaceType surface, bool sprint = false)
        {
            Vector3 pos = remotePlayerModel != null ? remotePlayerModel.position : Vector3.zero; // Позиция модели удалённого игрока.
            return PlayRemoteFootstep(pos, surface, sprint); // Общий метод.
        }

        // Создаёт одноразовый 3D-источник шага в мировой точке pos (spatialBlend = 1.0, группа SFX), с разбросом тона 0.92–1.08.
        public static AudioSource PlayRemoteFootstep(Vector3 pos, SurfaceType surface, bool sprint = false)
        {
            AudioClip clip = Sfx.RandomFootstep(surface, out int variant); // Клип из AudioLibrary.
            if (clip == null) return null; // Нет клипа — не создаём пустой источник.
            float pitch = UnityEngine.Random.Range(0.92f, 1.08f); // Разброс тона.
            float baseVol = surface == SurfaceType.VanInterior ? 0.42f : (surface == SurfaceType.Metal ? 0.62f : 0.52f); // База по поверхности.
            float volume = baseVol * UnityEngine.Random.Range(0.9f, 1f) * (sprint ? 1.12f : 1f); // Громкость.
            GameObject go = new GameObject("RemoteFootstep"); // Объект удалённого шага.
            go.transform.position = pos; // В точке модели удалённого игрока.
            AudioSource s = go.AddComponent<AudioSource>(); // Источник.
            s.playOnAwake = false; s.loop = false; s.spatialBlend = 1f; // Полностью 3D.
            s.rolloffMode = AudioRolloffMode.Logarithmic; s.minDistance = 1.4f; s.maxDistance = 28f; s.dopplerLevel = 0f; s.spread = 30f; // Пространственное затухание.
            s.clip = clip; s.pitch = pitch; s.volume = Mathf.Clamp01(volume); // Параметры.
            AudioManager.Route(s, AudioChannel.Sfx); // Группа SFX (локальная громкость у каждого клиента).
            if (surface == SurfaceType.VanInterior) { AudioLowPassFilter lp = go.AddComponent<AudioLowPassFilter>(); lp.cutoffFrequency = 1500f; lp.lowpassResonanceQ = 1f; } // Если удалённый игрок в кабине — приглушаем.
            s.Play(); // Играем.
            SfxAutoDestroy.AutoDestroy(go, clip.length / Mathf.Max(0.1f, Mathf.Abs(pitch)) + 0.15f); // Удаляем после окончания.
            return s; // Возвращаем источник (для тестов/отладки).
        }
    }
}
