using System; // Serializable.
using UnityEngine; // ScriptableObject, AudioClip.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Запись библиотеки: идентификатор SFX → назначенный в редакторе аудиофайл (CC0).</summary>
    [Serializable]
    public struct SfxClipEntry
    {
        public SfxId id; // Идентификатор звука.
        public AudioClip clip; // Реальный аудиофайл из Assets/Audio/... (назначается Editor-скриптом AudioAssetSetup).
    }

    /// <summary>
    /// ScriptableObject-библиотека реальных аудиоклипов (CC0 / Public Domain), лежит в Resources/Audio/AudioLibrary.asset.
    /// Заполняется редакторным скриптом AudioAssetSetup: ссылки на файлы из Assets/Audio/UI, Footsteps, Vehicle, Storm, Music.
    /// В C# больше нет процедурного синтеза AudioClip.Create.
    /// </summary>
    public class AudioLibrary : ScriptableObject
    {
        [Tooltip("Одноразовые и зацикленные SFX: UI, броневик, приборка, буря.")]
        public SfxClipEntry[] sfx = new SfxClipEntry[0]; // Таблица SFX.
        [Tooltip("4 вариации шага по лунному реголиту (Assets/Audio/Footsteps/regolith_*.ogg).")]
        public AudioClip[] footstepsRegolith = new AudioClip[0]; // Реголит.
        [Tooltip("4 вариации шага по металлу — ступени/мосты (Assets/Audio/Footsteps/metal_*.ogg).")]
        public AudioClip[] footstepsMetal = new AudioClip[0]; // Металл.
        [Tooltip("4 вариации шага по настилу кабины (Assets/Audio/Footsteps/van_*.ogg).")]
        public AudioClip[] footstepsVan = new AudioClip[0]; // Кабина.
        [Tooltip("v1.01: одиночный удар шага персонажа (Assets/Audio/Footsteps/Step_Single/step_char.wav) — PlayOneShot по Animation Event OnFootstep.")]
        public AudioClip footstepSingle; // Основной одиночный шаг.
        [Tooltip("Радио «Тишина FM» (Assets/Audio/Music/radio_tishina.ogg).")]
        public AudioClip radioTishina; // Радио 1.
        [Tooltip("Радио «Волна 666» (Assets/Audio/Music/radio_wave666.ogg).")]
        public AudioClip radioWave666; // Радио 2.
        [Tooltip("Фоновая музыка игровой сцены (Assets/Audio/Music/GameplayMusic.wav, v0.97).")]
        public AudioClip gameplayMusic; // Бесшовная кроссфейд-музыка GameScene.
        [Tooltip("Звук удушья/вакуума игрока (Assets/Audio/Vehicle/suffocation.ogg).")]
        public AudioClip suffocation; // Удушье.
        [Tooltip("Звук радиационного тика игрока (Assets/Audio/Vehicle/radiation_tick.ogg).")]
        public AudioClip radiationTick; // Радиация.
        [Tooltip("v1.23: реплика «Гелиос» на старте экспедиции (Assets/Audio/Voice/intro_helios.wav).")]
        public AudioClip introHelios; // Вступительное сообщение станции «Гелиос».
        [Tooltip("v1.23: перехваченная радиореплика «Гелиос» (Assets/Audio/Voice/radio_intercept.wav).")]
        public AudioClip radioIntercept; // Радиоперехват.
        [Tooltip("v1.23: финальная реплика «Гелиос» (Assets/Audio/Voice/outro_helios.wav).")]
        public AudioClip outroHelios; // Финальное сообщение станции «Гелиос».

        // v1.23: клип радиореплики «Гелиоса» по типу линии.
        public AudioClip GetRadioLine(RadioLine line) => line == RadioLine.IntroHelios ? introHelios : (line == RadioLine.RadioIntercept ? radioIntercept : outroHelios);

        // Возвращает клип по идентификатору SFX (или null, если не назначен).
        public AudioClip Get(SfxId id)
        {
            if (sfx == null) return null; // Таблица пуста.
            for (int i = 0; i < sfx.Length; i++) if (sfx[i].id == id) return sfx[i].clip; // Ищем запись.
            return null; // Не найдено.
        }

        // Возвращает банк из 4 вариаций шагов для поверхности.
        public AudioClip[] GetFootsteps(SurfaceType surface)
        {
            if (surface == SurfaceType.Metal) return footstepsMetal ?? new AudioClip[0]; // Металл.
            if (surface == SurfaceType.VanInterior) return footstepsVan ?? new AudioClip[0]; // Кабина.
            return footstepsRegolith ?? new AudioClip[0]; // Реголит.
        }
    }
}
