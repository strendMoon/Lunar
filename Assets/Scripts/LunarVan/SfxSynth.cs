using System.Collections.Generic; // Dictionary.
using UnityEngine; // AudioClip, AudioSource, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Тип поверхности под ногами для системы шагов.</summary>
    public enum SurfaceType { Regolith = 0, Metal = 1, VanInterior = 2 }

    /// <summary>Идентификаторы звуковых эффектов (реальные CC0-аудиофайлы из AudioLibrary).</summary>
    public enum SfxId
    {
        UiOpen, UiClose, UiClick, CraftOpen, CraftClose, // Интерфейс и инвентарь.
        FootstepRegolith, FootstepMetal, FootstepVan, // Шаги (запасные id; основные банки — в AudioLibrary).
        EngineLoop, SuspensionLoop /* v1.70: резерв (звук трения колёс удалён), не использовать */, StairsServo, Shutter, // Броневик.
        StormWarningWind, StormRoar, StormDust, StormSand, // Слои лунной бури.
        ToggleClick, HermeticBeep, GeigerTick, GeneratorCharge, FuseReset, QuirkZap, // Приборка/энергосистема/сбои.
        CraftAssembly, // Сборка на верстаке.
        Horn, // Громкий 3D-гудок броневика (v0.21, кнопка на приборке).
        MiningLaserLoop, MiningLaserImpact, PickaxeHit, CrystalClink, CrystalBreak, DrillLoop, // Добыча кристаллических жил (v0.23).
        FrontShutter, // Тяжёлый механизм лобовых бронешторок (v0.24).
        LowBatteryWarning, // Короткий предупреждающий сигнал низкого заряда батареи (v0.25).
        HandbrakeRatchet, // v1.10: механическая трещотка ручника (затягивание/отпускание), 3D SFX.
        BridgeRumble, BridgeCreak, // v1.13: гул и скрип деревянно-металлических мостов при проезде (3D SFX).
        WaterSplash, SuitShortCircuit, // v1.16: всплеск токсичной воды и короткое замыкание скафандра
        BeltLatch // v1.18: короткая защёлка поясного крепления при смене предмета с пояса. при погружении (SFX).
    }

    /// <summary>
    /// Проигрывание звуковых эффектов через MainAudioMixer (группа SFX). Все клипы — настоящие аудиофайлы CC0,
    /// назначенные в AudioLibrary (Resources/Audio/AudioLibrary) редакторным скриптом AudioAssetSetup.
    /// Процедурный синтез через AudioClip.Create полностью удалён.
    /// UI-звуки — локальные двухмерные (не реплицируются в мультиплеере); пространственные звуки — 3D (spatialBlend = 1).
    /// </summary>
    public static class Sfx
    {
        // --- Публичная статистика (для тестов/отладки) ---
        public static int UiPlayCount { get; private set; } // Сколько раз проигран UI-звук.
        public static int SpatialPlayCount { get; private set; } // Сколько раз создан пространственный одноразовый звук.
        public static SfxId LastUiId { get; private set; } // Последний UI-звук.
        public static SfxId LastSpatialId { get; private set; } // Последний пространственный звук.

        static AudioLibrary _library; // Кэш библиотеки клипов.
        static bool _libraryTried; // Пытались ли загрузить библиотеку.
        static readonly Dictionary<SfxId, AudioClip> Cache = new Dictionary<SfxId, AudioClip>(); // Кэш найденных клипов.
        static AudioSource _uiSource; // Глобальный 2D-источник UI-звуков (локальный для клиента).

        // Глобальный UI-источник (2D, группа SFX); переживает загрузку сцен.
        public static AudioSource UiAudioSource => GetUiSource(); // Публичный доступ к локальному UI-источнику (тесты/отладка).

        // Библиотека реальных аудиоклипов (Resources/Audio/AudioLibrary.asset).
        public static AudioLibrary Library
        {
            get
            {
                if (!_libraryTried) // Ленивая загрузка один раз.
                {
                    _libraryTried = true; // Отмечаем попытку.
                    _library = Resources.Load<AudioLibrary>("Audio/AudioLibrary"); // Грузим ассет из Resources.
                    if (_library == null) Debug.LogError("[LunarVan] AudioLibrary не найден в Resources/Audio/AudioLibrary — звуки не назначены."); // Диагностика.
                }
                return _library; // Библиотека или null.
            }
        }

        static AudioSource GetUiSource()
        {
            if (_uiSource != null) return _uiSource; // Уже есть.
            GameObject go = GameObject.Find("GlobalSfx"); // Ищем существующий объект.
            if (go == null) { go = new GameObject("GlobalSfx"); UnityEngine.Object.DontDestroyOnLoad(go); } // Создаём постоянный объект.
            _uiSource = go.GetComponent<AudioSource>(); if (_uiSource == null) _uiSource = go.AddComponent<AudioSource>(); // Компонент.
            _uiSource.playOnAwake = false; _uiSource.loop = false; _uiSource.spatialBlend = 0f; _uiSource.dopplerLevel = 0f; // 2D, чётко от игрока.
            _uiSource.ignoreListenerPause = true; // v1.14: клики по кнопкам UI слышны даже при одиночной паузе (AudioListener.pause = true).
            AudioManager.Route(_uiSource, AudioChannel.Sfx); // Группа SFX.
            return _uiSource; // Готово.
        }

        // Проигрывает локальный UI-звук (инвентарь, крафт, слоты) — тихий, только для этого клиента.
        public static void PlayUi(SfxId id, float volume = 0.55f, float pitch = 1f)
        {
            AudioClip clip = GetOne(id); if (clip == null) return; // Нет клипа.
            AudioSource s = GetUiSource(); if (s == null) return; // Нет источника.
            s.ignoreListenerPause = true; // v1.14: UI-клики слышны и при AudioListener.pause = true (одиночная пауза).
            s.pitch = Mathf.Clamp(pitch, 0.7f, 1.3f); // Высота (для UI почти без разброса).
            s.PlayOneShot(clip, Mathf.Clamp01(volume)); // Играем в группе SFX.
            UiPlayCount++; LastUiId = id; // Счётчики.
        }

        // Создаёт одноразовый пространственный звук (3D, spatialBlend = 1.0, группа SFX) в точке pos.
        public static AudioSource PlaySpatial(SfxId id, Vector3 pos, float volume = 0.8f, float pitch = 1f, float minDist = 1.5f, float maxDist = 30f, Transform parent = null, float pitchJitter = 0.03f)
        {
            AudioClip clip = GetOne(id); if (clip == null) return null; // Нет клипа.
            GameObject go = new GameObject("Sfx_" + id); // Объект звука.
            if (parent != null) go.transform.SetParent(parent, false); // Родитель (например, модель удалённого игрока).
            go.transform.position = pos; // Позиция в мире.
            AudioSource s = go.AddComponent<AudioSource>(); // Источник.
            s.playOnAwake = false; s.loop = false; s.spatialBlend = 1f; // Полностью 3D.
            s.rolloffMode = AudioRolloffMode.Logarithmic; s.minDistance = Mathf.Max(0.1f, minDist); s.maxDistance = Mathf.Max(minDist + 0.1f, maxDist); s.dopplerLevel = 0f; s.spread = 25f; // Пространственное затухание.
            s.clip = clip; s.volume = Mathf.Clamp01(volume); s.pitch = Mathf.Clamp(pitch + UnityEngine.Random.Range(-pitchJitter, pitchJitter), 0.5f, 2f); // Громкость/высота.
            AudioManager.Route(s, AudioChannel.Sfx); // Группа SFX.
            s.Play(); // Играем.
            SfxAutoDestroy.AutoDestroy(go, clip.length / Mathf.Max(0.1f, Mathf.Abs(s.pitch)) + 0.15f); // Удаляем после окончания.
            SpatialPlayCount++; LastSpatialId = id; // Счётчики.
            return s; // Для тестов/отладки.
        }

        // v1.40: мягкий одиночный фолбэк-шаг (Footsteps/Soft/step_char_soft.wav) из AudioLibrary.
        public static AudioClip GetFootstepSingle()
        {
            AudioLibrary lib = Library; // Библиотека.
            return lib != null ? lib.footstepSingle : null; // Клип или null.
        }

        // Возвращает случайную вариацию шага для поверхности.
        public static AudioClip RandomFootstep(SurfaceType surface, out int variant)
        {
            AudioClip[] bank = GetFootsteps(surface); // Банк вариаций из AudioLibrary.
            if (bank == null || bank.Length == 0) { variant = 0; return null; } // Нет клипов.
            variant = UnityEngine.Random.Range(0, bank.Length); // Случайная вариация.
            return bank[variant]; // Клип.
        }

        // Возвращает 4 вариации шагов для поверхности из AudioLibrary (без генерации в C#).
        public static AudioClip[] GetFootsteps(SurfaceType surface)
        {
            AudioLibrary lib = Library; // Библиотека.
            if (lib == null) return new AudioClip[0]; // Нет библиотеки.
            return lib.GetFootsteps(surface); // Массив клипов (regolith/metal/van).
        }

        // Возвращает аудиоклип по идентификатору SFX из AudioLibrary (с кэшем).
        public static AudioClip GetOne(SfxId id)
        {
            if (Cache.TryGetValue(id, out AudioClip cached) && cached != null) return cached; // Из кэша.
            AudioLibrary lib = Library; // Библиотека.
            if (lib == null) return null; // Нет библиотеки.
            AudioClip clip = lib.Get(id); // Ищем клип.
            if (clip != null) Cache[id] = clip; // В кэш.
            else Debug.LogWarning("[LunarVan] В AudioLibrary не назначен клип для " + id); // Диагностика.
            return clip; // Результат.
        }

        // Радиоклипы (0 — «Тишина FM», 1 — «Волна 666») из AudioLibrary (группа Music).
        public static AudioClip GetRadioClip(int stationIndex)
        {
            AudioLibrary lib = Library; if (lib == null) return null; // Нет библиотеки.
            return stationIndex <= 0 ? lib.radioTishina : lib.radioWave666; // Нужная станция.
        }

        // Звук удушья/вакуума игрока.
        public static AudioClip GetSuffocation() => Library != null ? Library.suffocation : null; // Из библиотеки.

        // v1.40: атмосферный звук урона от бури (глухой удар песка + треск скафандра + предупреждающий импульс).
        public static AudioClip GetRadiationTick() => Library != null ? Library.radiationTick : null; // Из библиотеки.
    }

    /// <summary>Уничтожает одноразовый объект звука после окончания клипа.</summary>
    public class SfxAutoDestroy : MonoBehaviour
    {
        float _life; // Сколько осталось жить.
        public static void AutoDestroy(GameObject go, float seconds) { if (go == null) return; SfxAutoDestroy d = go.AddComponent<SfxAutoDestroy>(); d._life = Mathf.Max(0.05f, seconds); } // Планируем удаление.
        void Update() { _life -= Time.unscaledDeltaTime; if (_life <= 0f) Destroy(gameObject); } // По таймеру удаляем.
    }
}
