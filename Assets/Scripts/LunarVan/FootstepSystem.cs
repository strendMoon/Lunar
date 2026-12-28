using System; // Action, StringComparison.
using UnityEngine; // MonoBehaviour, AudioSource, AudioLowPassFilter, AudioReverbFilter, Physics.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Система шагов игрока (FootstepSystem), v1.40: мягкие поверхностно-специфичные сэмплы (Assets/Audio/Footsteps/Soft/*.wav)
    /// проигрываются ТОЛЬКО через AudioSource.PlayOneShot строго по Animation Event "OnFootstep" на клипах Walk*/Run*
    /// (левая стопа — начало цикла, правая — середина цикла), с защитой от двойного срабатывания minStepInterval = 0.22 с
    /// и проверкой isGrounded && !isSeated && реального движения. Loop на AudioSource шагов выключен.
    /// Поверхность определяется Raycast-ом вниз:
    ///  • триггер/пол внутри броневика → кабина: мягкий глухой сэмпл, LowPass 1000 Гц, деликатная короткая реверберация, питч ×0.94;
    ///  • слой ступеней/металлические площадки → металл: мягкий сэмпл, LowPass 2600 Гц, деликатный короткий резонанс, питч ×0.98;
    ///  • Terrain/реголит → мягкий глухой песчаный сэмпл: LowPass 1500 Гц.
    /// Громкость шагов по умолчанию снижена на 60% (оставлено 40% от прежних значений).
    /// Звук локального игрока — 2D в группе SFX. Шаги напарников в коопе (Radmin VPN) синхронизируются счётчиком StepCount
    /// и проигрываются в 3D (spatialBlend = 1.0) в точке модели напарника, тоже через PlayOneShot и группу SFX.
    /// </summary>
    public class FootstepSystem : MonoBehaviour
    {
        // --- v1.01: параметры одиночного шага ---
        public const float MinStepInterval = 0.22f; // Защита от двойного срабатывания Animation Event, с.
        public const float WalkPitchMin = 0.93f, WalkPitchMax = 1.07f; // Разброс высоты тона Random.Range(0.93f, 1.07f).
        // v1.40: громкость шагов по умолчанию снижена на 60% — оставлено 40% от прежних значений.
        public const float WalkVolumeMin = 0.26f, WalkVolumeMax = 0.32f; // 40% от 0.65–0.80.
        public const float RunVolumeMin = 0.34f, RunVolumeMax = 0.40f; // 40% от 0.85–1.00.
        public const float LandingVolumeMin = 0.344f, LandingVolumeMax = 0.384f; // 40% от 0.86–0.96.
        public const float WalkVolumeScale = 0.40f; // Коэффициент снижения громкости шагов по умолчанию (60% тише).
        public const float CabinPitchShift = 0.94f; // v1.40: чуть ниже и мягче в салоне (без звона).
        public const float MetalPitchShift = 0.98f; // v1.40: мягкий металл без высокого «скрежета».
        public const float RegolithLowPassHz = 1500f; // Глухой мягкий тембр лунного реголита (LowPass).
        public const float MetalLowPassHz = 2600f; // v1.40: мягкий металл — срезаем резкие ВЧ.
        public const float VanInteriorLowPassHz = 1000f; // Глухой мягкий пол салона броневика (LowPass).
        public const float MinMoveSpeed = 0.25f; // Минимальная скорость реального движения (Idle/стоя на месте — тишина).

        PlayerRig _player; // Владелец-игрок.
        AudioSource _localSource; // Локальный источник шагов (2D, группа SFX, loop = false, только PlayOneShot).
        AudioLowPassFilter _lowPass; // Приглушение/тембр шагов (кабина, реголит).
        AudioReverbFilter _reverb; // Лёгкая реверберация/резонанс (кабина, металл).
        Vector3 _lastPos; // Позиция в прошлом кадре (для fallback без Animator и отладки).
        PlayerMode _lastMode; // Режим в прошлом кадре.
        float _stride; // Накопленная дистанция (отладка/fallback).
        float _fallbackStride; // Накопленная дистанция для fallback-режима без Animator.
        bool _hasLast; // Была ли прошлая позиция.
        float _lastStepTime = -100f; // Время последнего реально проигранного шага (Time.time).
        int _blockedStepCount; // Сколько событий подавлено защитой minStepInterval.
        AudioClip _stepClip; // v1.40: мягкий одиночный фолбэк-шаг (step_char_soft.wav).

        // --- Публичное состояние (для тестов/отладки/мультиплеера) ---
        public int StepCount { get; private set; } // Сколько шагов реально проиграно локальным игроком (синхронизируется в кооп).
        public SurfaceType LastSurface { get; private set; } // Поверхность последнего шага.
        public float LastStepPitch { get; private set; } = 1f; // Итоговый тон последнего шага (0.93–1.07 × поверхностный сдвиг).
        public float LastStepVolume { get; private set; } // Громкость последнего шага (0.65–0.80 ходьба / 0.85–1.0 бег).
        public AudioSource LocalSource => _localSource; // Локальный источник (2D, SFX).
        public bool LocalLowPassActive => _lowPass != null && _lowPass.enabled; // Включён ли LowPass.
        public bool LocalReverbActive => _reverb != null && _reverb.enabled; // Включена ли реверберация/резонанс.
        public float StrideAccumulated => _stride; // Накопленная дистанция (для отладки).
        public int LandingCount { get; private set; } // Сколько приземлений озвучено (v0.22).
        public SurfaceType LastLandingSurface { get; private set; } // Поверхность последнего приземления.
        public event Action OnStep; // v0.98: событие постановки ноги на землю (HeadBobController синхронизирует нижнюю точку качка).
        public AudioClip StepClip => _stepClip; // v1.01: основной одиночный клип шага.
        public float LastStepTime => _lastStepTime; // Время последнего шага (Time.time).
        public int LastStepFrame { get; private set; } = -1; // Кадр последнего шага.
        public int BlockedStepCount => _blockedStepCount; // Сколько дублей подавлено minStepInterval.
        public float MinStepIntervalSeconds => MinStepInterval; // Для тестов/отладки.
        public float LocalLowPassCutoffHz => _lowPass != null ? _lowPass.cutoffFrequency : 22000f; // Текущий срез LowPass.
        public static float LastRemoteStepPitch { get; private set; } = 1f; // v1.01: тон последнего 3D-шага напарника (для тестов/отладки).
        public static float LastRemoteStepVolume { get; private set; } // v1.01: громкость последнего 3D-шага напарника (volumeScale для PlayOneShot).
        public static SurfaceType LastRemoteStepSurface { get; private set; } // v1.01: поверхность последнего 3D-шага напарника.

        // Инициализация: создаёт локальный 2D-источник шагов (loop = false, только PlayOneShot) с фильтрами (группа SFX).
        public void Initialize(PlayerRig player)
        {
            _player = player; // Запоминаем игрока.
            _stepClip = Sfx.GetFootstepSingle(); // v1.40: мягкий фолбэк-шаг (step_char_soft.wav).
            GameObject go = new GameObject("FootstepAudio"); // Объект источника.
            go.transform.SetParent(transform, false); // Дочерний игроку.
            _localSource = go.AddComponent<AudioSource>(); // Источник.
            _localSource.playOnAwake = false; _localSource.loop = false; _localSource.clip = null; // v1.01: Loop ОБЯЗАТЕЛЬНО выключен, только PlayOneShot(stepClip).
            _localSource.spatialBlend = 0f; _localSource.dopplerLevel = 0f; _localSource.volume = 1f; // 2D, чётко от себя; громкость задаёт PlayOneShot.
            AudioManager.Route(_localSource, AudioChannel.Sfx); // Группа SFX (управляется ползунком громкости эффектов).
            _lowPass = go.AddComponent<AudioLowPassFilter>(); _lowPass.enabled = false; _lowPass.cutoffFrequency = 22000f; _lowPass.lowpassResonanceQ = 1f; // Тембр (реголит/кабина).
            _reverb = go.AddComponent<AudioReverbFilter>(); _reverb.enabled = false; _reverb.reverbPreset = AudioReverbPreset.Room; _reverb.dryLevel = -2f; _reverb.room = -1400f; _reverb.decayTime = 0.45f; _reverb.reverbLevel = -8f; _reverb.reflectionsLevel = -12f; // Лёгкая реверберация/резонанс.
            _lastPos = transform.position; _lastMode = player != null ? player.Mode : PlayerMode.OnFoot; // Начальная позиция.
        }

        // Каждый кадр: отслеживаем телепорты/режим и (только если Animator недоступен) fallback по дистанции.
        // В обычной игре шаги озвучиваются строго Animation Event "OnFootstep" → OnFootstep().
        void Update()
        {
            if (_player == null) return; // Не инициализировано.
            float dt = Time.deltaTime; // Игровое время (пауза → 0).
            if (dt <= 0f || _player.IsRespawning) { _hasLast = false; return; } // Пауза/респаун — шаги не считаем.
            PlayerMode mode = _player.Mode; // Текущий режим.
            Vector3 pos = _player.transform.position; // Позиция ног/корня.
            if (!_hasLast || mode != _lastMode) { _lastPos = pos; _lastMode = mode; _hasLast = true; _stride = 0f; _fallbackStride = 0f; return; } // Телепорт/смена режима — сбрасываем.
            Vector3 delta = pos - _lastPos; _lastPos = pos; // Перемещение за кадр.
            float moved = new Vector2(delta.x, delta.z).magnitude; // Горизонтальное перемещение.
            if (moved > 2.2f) { _stride = 0f; _fallbackStride = 0f; return; } // Телепорт (тесты/возрождение) — не шагаем.
            if (mode == PlayerMode.Driving) { _stride = 0f; _fallbackStride = 0f; return; } // За рулём шагов нет.
            if (_player.IsSeated) { _fallbackStride = 0f; return; } // В кресле машины — молчим.
            if (mode == PlayerMode.OnFoot && !_player.IsGrounded) { _fallbackStride = 0f; return; } // В прыжке/полёте шаги не копим.
            if (moved < 0.0005f) { _fallbackStride = 0f; return; } // Стоим на месте.
            _stride += moved; if (_stride > 20f) _stride = 0f; // Отладочный счётчик дистанции.
            // Основной путь — Animation Events на Walk*/Run*. Fallback по дистанции используется только без Animator (процедурная анимация).
            if (_player.Body != null && _player.Body.AnimatorReady) { _fallbackStride = 0f; return; } // Шаги идут строго из анимации.
            float speed = moved / dt; // Фактическая скорость.
            if (speed < MinMoveSpeed) return; // Стоим — тишина.
            bool sprint = mode == PlayerMode.OnFoot && speed > 4.5f; // Бег.
            float strideLen = mode == PlayerMode.InVan ? 1.05f : (sprint ? 1.65f : 1.5f); // Длина шага fallback.
            _fallbackStride += moved; // Копим дистанцию.
            if (_fallbackStride < strideLen) return; // Ещё не шаг.
            _fallbackStride -= strideLen; if (_fallbackStride > strideLen) _fallbackStride = 0f; // Остаток.
            if (Time.time - _lastStepTime < MinStepInterval) return; // Та же защита от дублей.
            DoStep(DetectSurface(), sprint); _lastStepTime = Time.time; // Fallback-шаг (PlayOneShot).
        }

        /// <summary>
        /// v1.01: обработчик Animation Event "OnFootstep" из клипов Walk*/Run* (через PlayerBody.OnFootstep на CharacterBody).
        /// Срабатывает строго в кадр постановки стопы; проверяет isGrounded && !isSeated && реальное движение и minStepInterval.
        /// </summary>
        public void OnFootstep()
        {
            if (_player == null) return; // Не инициализировано.
            if (_player.IsRespawning) return; // Респаун — тишина.
            PlayerMode mode = _player.Mode; // Режим игрока.
            if (mode != PlayerMode.OnFoot && mode != PlayerMode.InVan) return; // За рулём/вне пешего режима шагов нет (в т.ч. кресло водителя).
            if (_player.IsSeated) return; // Пассажирское кресло — молчим.
            if (!_player.IsGrounded) return; // Прыжок/полёт — молчим (isGrounded).
            if (_player.MoveSpeed < MinMoveSpeed) return; // Idle/стоим на месте — молчим.
            float now = Time.time; // Текущее игровое время.
            if (now - _lastStepTime < MinStepInterval) { _blockedStepCount++; return; } // Защита от двойного срабатывания (minStepInterval = 0.22 с).
            bool sprint = mode == PlayerMode.OnFoot && _player.IsSprinting; // Бег — только пешком на Shift/высокой скорости.
            DoStep(DetectSurface(), sprint); // Одиночный PlayOneShot шага + OnStep для HeadBobController.
            _lastStepTime = now; // Запоминаем время шага.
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
                        if (go.name == "VanInteriorTrigger" || _player.Mode == PlayerMode.InVan || _player.Mode == PlayerMode.Driving) return SurfaceType.VanInterior; // Триггер/пол внутри кабины → металлический пол салона.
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

        // v1.40: поверхностно-специфичные мягкие сэмплы (4 вариации на поверхность) вместо одного резкого клипа для всего.
        AudioClip ResolveStepClip(SurfaceType surface)
        {
            AudioClip bankClip = Sfx.RandomFootstep(surface, out int variant); // Случайная мягкая вариация банка поверхности.
            if (bankClip != null) return bankClip; // Есть банк — используем его.
            if (_stepClip == null) _stepClip = Sfx.GetFootstepSingle(); // Фолбэк — мягкий одиночный шаг.
            return _stepClip; // Клип или null.
        }

        static AudioClip StaticStepClip(SurfaceType surface)
        {
            AudioClip bankClip = Sfx.RandomFootstep(surface, out int variant); // Мягкая вариация банка поверхности.
            if (bankClip != null) return bankClip; // Есть банк.
            return Sfx.GetFootstepSingle(); // Мягкий фолбэк.
        }

        // v1.40: мягкий глухой тембр шагов по поверхностям: LowPass для всех, деликатная короткая реверберация без звона.
        void ApplySurfaceTimbre(SurfaceType surface)
        {
            if (_lowPass != null) // Фильтр низких частот.
            {
                if (surface == SurfaceType.Regolith) { _lowPass.enabled = true; _lowPass.cutoffFrequency = RegolithLowPassHz; _lowPass.lowpassResonanceQ = 0.9f; } // Улица/реголит: глухой песчаный тембр.
                else if (surface == SurfaceType.VanInterior) { _lowPass.enabled = true; _lowPass.cutoffFrequency = VanInteriorLowPassHz; _lowPass.lowpassResonanceQ = 0.9f; } // Салон: приглушённый мягкий пол.
                else { _lowPass.enabled = true; _lowPass.cutoffFrequency = MetalLowPassHz; _lowPass.lowpassResonanceQ = 0.85f; } // Металл снаружи: убираем резкие ВЧ, оставляем мягкий глухой удар.
            }
            if (_reverb != null) // Очень деликатный короткий резонанс (без синтетического звона).
            {
                if (surface == SurfaceType.VanInterior) // Салон броневика.
                {
                    _reverb.enabled = true; _reverb.reverbPreset = AudioReverbPreset.Room; _reverb.dryLevel = 0f; _reverb.room = -1900f; _reverb.decayTime = 0.26f; _reverb.reverbLevel = -18f; _reverb.reflectionsLevel = -15f;
                }
                else if (surface == SurfaceType.Metal) // Металлические площадки/ступени.
                {
                    _reverb.enabled = true; _reverb.reverbPreset = AudioReverbPreset.Room; _reverb.dryLevel = 0f; _reverb.room = -1700f; _reverb.decayTime = 0.22f; _reverb.reverbLevel = -18f; _reverb.reflectionsLevel = -16f;
                }
                else _reverb.enabled = false; // Реголит — без реверберации.
            }
        }

        // v1.01: итоговый pitch шага: базовый Random.Range(0.93f, 1.07f) + сдвиг для металлического пола/салона.
        public static float SurfacePitch(SurfaceType surface, float basePitch)
        {
            if (surface == SurfaceType.VanInterior) return basePitch * CabinPitchShift; // Лёгкий металлический сдвиг в салоне.
            if (surface == SurfaceType.Metal) return basePitch * MetalPitchShift; // Металл снаружи.
            return basePitch; // Реголит: ровно 0.93–1.07, глухость даёт LowPass.
        }

        // v1.40: громкость шага (40% от прежней): бег 0.34–0.40, ходьба 0.26–0.32.
        public static float StepVolume(bool sprint, float roll)
        {
            return sprint ? Mathf.Lerp(RunVolumeMin, RunVolumeMax, Mathf.Clamp01(roll)) : Mathf.Lerp(WalkVolumeMin, WalkVolumeMax, Mathf.Clamp01(roll));
        }

        // Проигрывает локальный одиночный шаг: PlayOneShot(stepClip) с разбросом тона/громкости и тембром поверхности.
        void DoStep(SurfaceType surface, bool sprint)
        {
            AudioClip clip = ResolveStepClip(surface); // Одиночный клип шага (step_char.wav).
            float basePitch = UnityEngine.Random.Range(WalkPitchMin, WalkPitchMax); // v1.01: строго Random.Range(0.93f, 1.07f).
            float pitch = SurfacePitch(surface, basePitch); // + лёгкий сдвиг для металла/салона.
            float volume = StepVolume(sprint, UnityEngine.Random.value); // v1.40: бег 0.34–0.40; ходьба 0.26–0.32 (40% от прежней громкости).
            ApplySurfaceTimbre(surface); // LowPass/резонанс под поверхность.
            if (clip != null && _localSource != null) // Есть клип и источник.
            {
                _localSource.loop = false; // Контрольно: никогда не зацикливаем.
                _localSource.pitch = Mathf.Clamp(pitch, 0.5f, 2f); // Тон текущего удара.
                _localSource.PlayOneShot(clip, Mathf.Clamp01(volume)); // СТРОГО одиночный удар PlayOneShot (без Play/loop).
            }
            StepCount++; LastSurface = surface; LastStepPitch = pitch; LastStepVolume = volume; _lastStepTime = Time.time; LastStepFrame = Time.frameCount; // Счётчики/статистика (StepCount уходит в кооп).
            OnStep?.Invoke(); // v0.98/v1.01: та же точка, что и звук/Animation Event — HeadBobController сбрасывает фазу в нижнюю точку качка.
        }

        // v0.22/v1.01: мягкое приземление — одиночный PlayOneShot того же шага чуть ниже тоном и с тембром поверхности; блокирует лишний шаг сразу после Land.
        public void PlayLanding()
        {
            SurfaceType surface = DetectSurface(); // Текущая поверхность под ногами.
            AudioClip clip = ResolveStepClip(surface); // Одиночный клип шага (или запасной банк).
            LastLandingSurface = surface; LandingCount++; // Счётчики/статистика.
            _lastStepTime = Time.time; // Защита от немедленного шага при переходе Land → Walk.
            if (clip == null) return; // Нет клипа.
            float basePitch = UnityEngine.Random.Range(0.84f, 0.96f); // Ниже обычного шага — мягкое приземление.
            float pitch = SurfacePitch(surface, basePitch); // С учётом металла/салона.
            float volume = Mathf.Lerp(LandingVolumeMin, LandingVolumeMax, UnityEngine.Random.value); // v1.40: 40% от прежней громкости приземления (0.344–0.384).
            ApplySurfaceTimbre(surface); // Тембр поверхности.
            if (_localSource != null) { _localSource.loop = false; _localSource.pitch = Mathf.Clamp(pitch, 0.5f, 2f); _localSource.PlayOneShot(clip, volume); } // Одиночный PlayOneShot в группе SFX.
            LastStepPitch = pitch; LastStepVolume = volume; // Для тестов/отладки.
        }

        // --- Мультиплеер: шаги других игроков в 3D-пространстве (spatialBlend = 1.0), группа SFX, PlayOneShot ---
        // Приземление удалённого игрока (v0.22/v1.01): 3D-звук по поверхности в точке модели.
        public static AudioSource PlayRemoteLanding(Transform remotePlayerModel, SurfaceType surface)
        {
            Vector3 pos = remotePlayerModel != null ? remotePlayerModel.position : Vector3.zero; // Позиция модели.
            return PlayRemoteLanding(pos, surface); // Общий метод.
        }

        public static AudioSource PlayRemoteLanding(Vector3 pos, SurfaceType surface)
        {
            AudioClip clip = StaticStepClip(surface); // Одиночный клип шага (step_char.wav).
            if (clip == null) return null; // Нет клипа.
            float pitch = SurfacePitch(surface, UnityEngine.Random.Range(0.84f, 0.96f)); // Ниже тоном.
            float volume = Mathf.Lerp(LandingVolumeMin, LandingVolumeMax, UnityEngine.Random.value); // v1.40: 40% от прежней громкости приземления.
            GameObject go = new GameObject("RemoteLanding"); go.transform.position = pos; // Объект в точке приземления.
            AudioSource s = go.AddComponent<AudioSource>(); // Источник.
            s.playOnAwake = false; s.loop = false; s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Logarithmic; s.minDistance = 1.4f; s.maxDistance = 28f; s.dopplerLevel = 0f; s.spread = 30f; // 3D.
            s.clip = clip; s.volume = 1f; s.pitch = Mathf.Clamp(pitch, 0.5f, 2f); // Параметры (громкость задаёт PlayOneShot).
            AudioManager.Route(s, AudioChannel.Sfx); // Группа SFX.
            AddRemoteSurfaceFilters(go, surface); // Тембр поверхности (реголит/металл/салон).
            s.PlayOneShot(clip, volume); // Одиночный удар.
            SfxAutoDestroy.AutoDestroy(go, clip.length / Mathf.Max(0.1f, Mathf.Abs(pitch)) + 0.15f); // Удаляем после окончания.
            return s; // Источник.
        }

        // Вызывается сетевым слоем/скриптом удалённого игрока в точке его модели (Transform) при шаге.
        public static AudioSource PlayRemoteFootstep(Transform remotePlayerModel, SurfaceType surface, bool sprint = false)
        {
            Vector3 pos = remotePlayerModel != null ? remotePlayerModel.position : Vector3.zero; // Позиция модели удалённого игрока.
            return PlayRemoteFootstep(pos, surface, sprint); // Общий метод.
        }

        // Создаёт одноразовый 3D-источник шага в мировой точке pos (spatialBlend = 1.0, группа SFX): PlayOneShot(step_char), тон 0.93–1.07 + поверхность.
        public static AudioSource PlayRemoteFootstep(Vector3 pos, SurfaceType surface, bool sprint = false)
        {
            AudioClip clip = StaticStepClip(surface); // Одиночный клип шага (step_char.wav).
            if (clip == null) return null; // Нет клипа — не создаём пустой источник.
            float pitch = SurfacePitch(surface, UnityEngine.Random.Range(WalkPitchMin, WalkPitchMax)); // v1.01: тон 0.93–1.07 + сдвиг металла/салона.
            float volume = StepVolume(sprint, UnityEngine.Random.value); // v1.40: бег 0.34–0.40; ходьба 0.26–0.32 (40% от прежней громкости).
            GameObject go = new GameObject("RemoteFootstep"); // Объект удалённого шага.
            go.transform.position = pos; // В точке модели удалённого игрока.
            AudioSource s = go.AddComponent<AudioSource>(); // Источник.
            s.playOnAwake = false; s.loop = false; s.spatialBlend = 1f; // Полностью 3D, без Loop.
            s.rolloffMode = AudioRolloffMode.Logarithmic; s.minDistance = 1.4f; s.maxDistance = 28f; s.dopplerLevel = 0f; s.spread = 30f; // Пространственное затухание.
            s.clip = clip; s.volume = 1f; s.pitch = Mathf.Clamp(pitch, 0.5f, 2f); // Параметры.
            AudioManager.Route(s, AudioChannel.Sfx); // Группа SFX (локальная громкость у каждого клиента).
            AddRemoteSurfaceFilters(go, surface); // Тембр поверхности для напарника.
            s.PlayOneShot(clip, Mathf.Clamp01(volume)); // Одиночный удар (без Play/loop).
            LastRemoteStepPitch = pitch; LastRemoteStepVolume = Mathf.Clamp01(volume); LastRemoteStepSurface = surface; // Для тестов/отладки.
            SfxAutoDestroy.AutoDestroy(go, clip.length / Mathf.Max(0.1f, Mathf.Abs(pitch)) + 0.15f); // Удаляем после окончания.
            return s; // Возвращаем источник (для тестов/отладки).
        }

        // v1.40: мягкие фильтры тембра для удалённого 3D-источника шага (все поверхности глухие, без звона).
        static void AddRemoteSurfaceFilters(GameObject go, SurfaceType surface)
        {
            if (go == null) return; // Нет объекта.
            AudioLowPassFilter lp = go.AddComponent<AudioLowPassFilter>(); // LowPass для всех поверхностей.
            if (surface == SurfaceType.Regolith) { lp.cutoffFrequency = RegolithLowPassHz; lp.lowpassResonanceQ = 0.9f; lp.enabled = true; }
            else if (surface == SurfaceType.VanInterior) // Салон броневика: приглушённый пол + деликатная короткая реверберация.
            {
                lp.cutoffFrequency = VanInteriorLowPassHz; lp.lowpassResonanceQ = 0.9f; lp.enabled = true;
                AudioReverbFilter rv = go.AddComponent<AudioReverbFilter>(); rv.enabled = true; rv.reverbPreset = AudioReverbPreset.Room; rv.dryLevel = 0f; rv.room = -1900f; rv.decayTime = 0.26f; rv.reverbLevel = -18f; rv.reflectionsLevel = -15f;
            }
            else // Металл снаружи: мягкий срез ВЧ + деликатный короткий резонанс.
            {
                lp.cutoffFrequency = MetalLowPassHz; lp.lowpassResonanceQ = 0.85f; lp.enabled = true;
                AudioReverbFilter rv = go.AddComponent<AudioReverbFilter>(); rv.enabled = true; rv.reverbPreset = AudioReverbPreset.Room; rv.dryLevel = 0f; rv.room = -1700f; rv.decayTime = 0.22f; rv.reverbLevel = -18f; rv.reflectionsLevel = -16f;
            }
        }
    }
}
