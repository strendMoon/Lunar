using UnityEngine; // MonoBehaviour, AudioSource, AudioLowPassFilter.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Звуковые слои лунной бури и акустическая изоляция кабины броневика.
    /// Слои (все в группе SFX): нарастающий гул ветра в фазе предупреждения, основной рёв бури, свист пыли и скрежет песка по обшивке.
    /// Когда игрок внутри броневика с закрытой дверью и всеми закрытыми бронешторками — буря плавно приглушается и проходит
    /// через фильтр низких частот (AudioLowPassFilter на каждом слое). Снаружи или при открытых шторках звук бури полный и чистый.
    /// </summary>
    public class StormAudio : MonoBehaviour
    {
        public const float CabinAttenuation = 0.30f; // Во сколько раз тише буря в герметичной кабине.
        public const float PlanetHumBaseScale = 0.35f; // v0.97: базовый гул планеты — 35% от прежней громкости (тихий атмосферный фон).
        public const float CabinCutoffHz = 700f; // v0.97: частота среза LowPass в герметичной кабине (~700 Гц, тихая защищённая кабина).
        public const float OpenCutoffHz = 22000f; // Частота среза снаружи/при открытых шторках (фильтр фактически выключен).
        public const float IsolationFadeSeconds = 1.1f; // Плавность приглушения/восстановления.

        WorldBootstrap _world; // Мир (буря, игрок, фургон).
        AudioSource _wind, _roar, _dust, _sand; // Четыре слоя бури.
        AudioSource[] _sources; // Все слои.
        AudioLowPassFilter[] _filters; // Фильтры низких частот слоёв.

        // --- Публичное состояние (HUD/тесты/отладка) ---
        public AudioSource WindSource => _wind; // Нарастающий ветер (предупреждение).
        public AudioSource RoarSource => _roar; // Основной рёв.
        public AudioSource DustSource => _dust; // Свист пыли.
        public AudioSource SandSource => _sand; // Скрежет песка по обшивке.
        public AudioSource[] Sources => _sources; // Все источники.
        public AudioLowPassFilter[] Filters => _filters; // Все фильтры.
        public float Isolation01 { get; private set; } // 0 — снаружи/открыто, 1 — герметичная кабина (плавно).
        public bool IsCabinSealed { get; private set; } // Игрок внутри, дверь и все шторки закрыты.
        public bool IsCabinIsolated => IsCabinSealed && Isolation01 > 0.5f; // Кабина реально изолирует звук.
        public float WarningGain { get; private set; } // Громкость слоя предупреждения (0..1).
        public float RoarGain { get; private set; } // Громкость рёва (0..1).
        public float DustGain { get; private set; } // Громкость свиста пыли.
        public float SandGain { get; private set; } // Громкость скрежета песка.
        public float EffectiveCutoffHz => _filters != null && _filters.Length > 0 ? _filters[0].cutoffFrequency : OpenCutoffHz; // Текущая частота среза.
        public bool LowPassEnabled => _filters != null && _filters.Length > 0 && _filters[0].enabled; // Включён ли LowPass.
        public float TotalVolumeNow { get; private set; } // Суммарная текущая громкость слоёв (для тестов).

        // Создаёт четыре зацикленных 2D-источника в группе SFX с фильтрами низких частот.
        public void Initialize(WorldBootstrap world)
        {
            _world = world; // Мир.
            _wind = MakeLayer("StormWindLayer", SfxId.StormWarningWind); // Ветер предупреждения.
            _roar = MakeLayer("StormRoarLayer", SfxId.StormRoar); // Рёв бури.
            _dust = MakeLayer("StormDustLayer", SfxId.StormDust); // Свист пыли.
            _sand = MakeLayer("StormSandLayer", SfxId.StormSand); // Скрежет песка.
            _sources = new[] { _wind, _roar, _dust, _sand }; // Все слои.
            _filters = new AudioLowPassFilter[_sources.Length]; // Фильтры.
            for (int i = 0; i < _sources.Length; i++) // Создаём фильтр для каждого слоя.
            {
                AudioLowPassFilter lp = _sources[i].gameObject.AddComponent<AudioLowPassFilter>(); // LowPass.
                lp.enabled = false; lp.cutoffFrequency = OpenCutoffHz; lp.lowpassResonanceQ = 1.1f; // По умолчанию выключен.
                _filters[i] = lp; // Запоминаем.
                _sources[i].volume = 0f; _sources[i].Play(); // Запускаем петлю (громкость 0 до начала бури).
            }
            Isolation01 = 0f; IsCabinSealed = false; // Снаружи.
        }

        // Создаёт один зацикленный слой бури (2D, группа SFX, процедурный клип).
        AudioSource MakeLayer(string name, SfxId id)
        {
            GameObject go = new GameObject(name); // Объект слоя.
            go.transform.SetParent(transform, false); // Дочерний миру.
            AudioSource s = go.AddComponent<AudioSource>(); // Источник.
            s.playOnAwake = false; s.loop = true; s.spatialBlend = 0f; s.dopplerLevel = 0f; s.volume = 0f; // Фоновый 2D-слой.
            s.clip = Sfx.GetOne(id); // Реальный CC0-клип из AudioLibrary (Assets/Audio/Storm).
            AudioManager.Route(s, AudioChannel.Sfx); // Группа SFX.
            return s; // Готово.
        }

        // Каждый кадр: громкости слоёв по фазе бури, изоляция кабины и LowPass.
        void Update()
        {
            if (_world == null || _sources == null) return; // Не инициализировано.
            float dt = Time.unscaledDeltaTime; // Реальное время (работает и при паузе).
            PlayerRig pl = _world.Player; VanRig van = _world.Van; // Ссылки.
            bool inVan = pl != null && (pl.Mode == PlayerMode.InVan || pl.Mode == PlayerMode.Driving); // Внутри броневика.
            bool allShuttersClosed = van != null && van.OpenWindowCount == 0; // Все бронешторки закрыты.
            bool doorClosed = van != null && van.SideDoorClosed; // Дверь закрыта.
            bool sealedCabin = inVan && allShuttersClosed && doorClosed; // Герметичная кабина (игрок внутри, дверь и все шторки закрыты).
            IsCabinSealed = sealedCabin; // Запоминаем.
            Isolation01 = Mathf.MoveTowards(Isolation01, sealedCabin ? 1f : 0f, dt / IsolationFadeSeconds); // Плавное приглушение/восстановление.
            float iso = Mathf.SmoothStep(0f, 1f, Isolation01); // Сглаженная изоляция.
            float cabinMult = Mathf.Lerp(1f, CabinAttenuation, iso); // Множитель громкости бури (1 → 0.30).
            float intensity = _world.StormIntensity; // 0..1.
            bool warning = _world.StormWarning; // Фаза предупреждения (за 45 с).
            bool active = _world.StormActive; // Буря активна.
            // Слой 1: нарастающий гул ветра в фазе предупреждения (растёт по мере приближения бури); в бурю — тихий фон.
            float until = _world.SecondsUntilStorm; // Секунд до бури.
            float warnPhase = warning ? Mathf.Clamp01(1f - Mathf.InverseLerp(0f, WorldBootstrap.StormWarningLead, until)) : 0f; // 0 → 1 к началу бури.
            WarningGain = warning ? Mathf.Lerp(0.12f, 1f, warnPhase) : (active ? 0.35f * intensity : 0f); // Громкость ветра.
            // Слой 2: основной рёв бури.
            RoarGain = Mathf.Clamp01(intensity); // Рёв.
            // Слой 3: свист пыли (немного «дышит»).
            DustGain = Mathf.Clamp01(intensity * (0.7f + 0.3f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 0.9f)))); // Пыль.
            // Слой 4: скрежет песка по обшивке (сильнее рядом с броневиком).
            float nearVan = 0f; if (van != null && pl != null) nearVan = Mathf.Clamp01(1f - (Vector3.Distance(pl.transform.position, van.transform.position) - 4f) / 16f); // Близость к корпусу.
            SandGain = Mathf.Clamp01(intensity * Mathf.Lerp(0.3f, 1f, nearVan)); // Песок.
            // Применяем громкости (с изоляцией кабины).
            TotalVolumeNow = 0f; // Сумма для отладки.
            // v0.97: все слои дополнительно умножены на PlanetHumBaseScale (0.35) — гул планеты стал тихим атмосферным фоном.
            Apply(_wind, PlanetHumBaseScale * 0.55f * WarningGain * cabinMult); // Ветер.
            Apply(_roar, PlanetHumBaseScale * 0.62f * RoarGain * cabinMult); // Рёв.
            Apply(_dust, PlanetHumBaseScale * 0.22f * DustGain * cabinMult); // Свист.
            Apply(_sand, PlanetHumBaseScale * 0.34f * SandGain * cabinMult); // Скрежет.
            // Фильтр низких частот: плавно от 22000 Гц (снаружи/открыто) к 700 Гц (герметичная кабина с закрытой дверью).
            float cutoff = Mathf.Lerp(OpenCutoffHz, CabinCutoffHz, iso); // Частота среза.
            bool stormNoise = active || intensity > 0.01f || warning; // Есть ли что фильтровать (буря или её предупреждение).
            bool lpOn = Isolation01 > 0.02f && stormNoise; // Включаем только при реальной изоляции и наличии звука бури.
            for (int i = 0; i < _filters.Length; i++) // По слоям.
            {
                AudioLowPassFilter lp = _filters[i]; if (lp == null) continue; // Нет фильтра.
                if (lp.enabled != lpOn) lp.enabled = lpOn; // Вкл/выкл.
                lp.cutoffFrequency = Mathf.Clamp(cutoff, 200f, 22000f); lp.lowpassResonanceQ = 1.1f; // Срез (одинаков для всех слоёв).
            }
        }

        // Устанавливает громкость слоя и копит суммарную громкость.
        void Apply(AudioSource s, float volume)
        {
            float v = Mathf.Clamp01(volume); // 0..1.
            if (s != null) s.volume = v; // Громкость.
            TotalVolumeNow += v; // Сумма.
        }
    }
}
