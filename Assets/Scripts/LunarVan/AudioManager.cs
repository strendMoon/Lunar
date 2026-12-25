using UnityEngine; // Mathf, AudioListener.
using UnityEngine.Audio; // AudioMixer, AudioMixerGroup.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Аудиоканалы микшера MainAudioMixer.</summary>
    public enum AudioChannel { Sfx = 0, Music = 1, VoiceChat = 2 }

    /// <summary>
    /// Центральный доступ к MainAudioMixer (Resources/Audio/MainAudioMixer): группы SFX, Music, VoiceChat,
    /// логарифмический пересчёт громкости ползунков в дБ, применение настроек и API для сетевого войс-чата.
    /// Все настройки локальны для клиента (мультиплеерная совместимость: у каждого игрока свои ползунки).
    /// </summary>
    public static class AudioManager
    {
        public const string MixerResourcePath = "Audio/MainAudioMixer"; // Путь ресурса микшера.
        public const string ParamMaster = "MasterVolume"; // Открытый параметр мастер-громкости.
        public const string ParamSfx = "SFXVolume"; // Спецэффекты.
        public const string ParamMusic = "MusicVolume"; // Музыка/радио.
        public const string ParamVoiceChat = "VoiceChatVolume"; // Голосовой чат / мультиплеер.
        public const float MinLinearVolume = 0.0001f; // Минимальное значение ползунка (соответствует -80 дБ = полная тишина).
        const float FloorDb = -80f; // Нижний предел в дБ.

        static bool _initTried; // Пытались ли загрузить микшер.
        public static AudioMixer Mixer { get; private set; } // MainAudioMixer.
        public static AudioMixerGroup MasterGroup { get; private set; } // Мастер-группа.
        public static AudioMixerGroup SfxGroup { get; private set; } // Группа «Спецэффекты».
        public static AudioMixerGroup MusicGroup { get; private set; } // Группа «Музыка».
        public static AudioMixerGroup VoiceChatGroup { get; private set; } // Группа «Голосовой чат / мультиплеер».
        public static bool MixerReady { get { EnsureInitialized(); return Mixer != null && SfxGroup != null && MusicGroup != null && VoiceChatGroup != null; } } // Готов ли микшер.

        // Ленивая загрузка микшера из Resources и поиск групп (безопасно вызывать откуда угодно).
        public static void EnsureInitialized()
        {
            if (_initTried) return; // Уже пробовали.
            _initTried = true; // Однократно.
            Mixer = Resources.Load<AudioMixer>(MixerResourcePath); // Грузим ассет.
            if (Mixer == null) { Debug.LogWarning("[LunarVan] MainAudioMixer не найден в Resources/Audio — звук работает без микшера."); return; } // Нет микшера.
            MasterGroup = FindGroup("Master"); // Мастер-группа.
            SfxGroup = FindGroup("SFX"); // SFX.
            MusicGroup = FindGroup("Music"); // Музыка.
            VoiceChatGroup = FindGroup("VoiceChat"); // Голосовой чат.
        }

        // Ищет группу по точному имени среди найденных микшером.
        static AudioMixerGroup FindGroup(string name)
        {
            if (Mixer == null) return null; // Нет микшера.
            AudioMixerGroup[] groups = Mixer.FindMatchingGroups(name); // Кандидаты.
            if (groups == null) return null; // Нет.
            for (int i = 0; i < groups.Length; i++) if (groups[i] != null && groups[i].name == name) return groups[i]; // Точное имя.
            return groups.Length > 0 ? groups[0] : null; // Первый из найденных.
        }

        // Пересчёт линейной громкости ползунка (0..1) в децибелы: 20·log10(v); 0.0001 и ниже → -80 дБ (полная тишина).
        public static float LinearToDecibels(float linear)
        {
            float v = Mathf.Clamp(linear, MinLinearVolume, 1f); // Не ниже 0.0001.
            if (linear <= MinLinearVolume) return FloorDb; // Полная тишина.
            return Mathf.Clamp(Mathf.Log10(v) * 20f, FloorDb, 0f); // Логарифмический пересчёт.
        }

        // Текущие значения в дБ для ползунков (для тестов/отладки).
        public static float MasterDecibels => LinearToDecibels(GameSettings.MasterVolume); // Мастер.
        public static float SfxDecibels => LinearToDecibels(GameSettings.SfxVolume); // SFX.
        public static float MusicDecibels => LinearToDecibels(GameSettings.MusicVolume); // Музыка.
        public static float VoiceChatDecibels => LinearToDecibels(GameSettings.VoiceVolume); // Голосовой чат.
        public static float VoiceChatVolumeLinear => Mathf.Clamp01(GameSettings.VoiceVolume); // Линейная громкость голоса.

        // Применяет громкости из GameSettings к группам MainAudioMixer (вызывается из GameSettings.ApplyAudioAndControls и при старте).
        public static void ApplyVolumes()
        {
            EnsureInitialized(); // Микшер.
            if (Mixer != null) // Есть микшер — управляем группами.
            {
                SetMixerParam(ParamMaster, MasterDecibels); // Master.
                SetMixerParam(ParamSfx, SfxDecibels); // SFX.
                SetMixerParam(ParamMusic, MusicDecibels); // Music.
                SetMixerParam(ParamVoiceChat, VoiceChatDecibels); // VoiceChat.
                AudioListener.volume = 1f; // Общая громкость полностью через мастер-группу микшера.
            }
            else AudioListener.volume = Mathf.Clamp01(GameSettings.MasterVolume); // Запасной вариант без микшера.
        }

        // Устанавливает значение открытого параметра микшера (если он есть).
        static void SetMixerParam(string param, float db)
        {
            if (Mixer == null) return; // Нет микшера.
            Mixer.SetFloat(param, db); // Устанавливаем дБ.
        }

        // Публичный API для сетевого войс-чата: группа, в которую направляется входящий голос других игроков.
        public static AudioMixerGroup VoiceChatOutput { get { EnsureInitialized(); return VoiceChatGroup; } } // Группа VoiceChat.
        public static AudioMixerGroup SfxOutput { get { EnsureInitialized(); return SfxGroup; } } // Группа SFX.
        public static AudioMixerGroup MusicOutput { get { EnsureInitialized(); return MusicGroup; } } // Группа Music.

        // Направляет AudioSource входящего голоса (сетевой войс-чат) в группу VoiceChat.
        public static void ApplyVoiceChatSource(AudioSource source)
        {
            if (source == null) return; // Нет источника.
            AudioMixerGroup g = VoiceChatOutput; if (g != null) source.outputAudioMixerGroup = g; // Группа VoiceChat (локальная громкость у каждого клиента).
        }

        // Публичный параметр громкости входящего голоса других игроков (0..1) для менеджера войс-чата мультиплеера.
        public static void SetVoiceChatVolume(float linear01)
        {
            GameSettings.VoiceVolume = Mathf.Clamp01(linear01); // Запоминаем линейное значение.
            EnsureInitialized(); if (Mixer != null) SetMixerParam(ParamVoiceChat, LinearToDecibels(GameSettings.VoiceVolume)); // В дБ в группу VoiceChat.
        }

        // Назначает группу микшера для AudioSource (null-safe).
        public static void Route(AudioSource source, AudioChannel channel)
        {
            if (source == null) return; // Нет источника.
            AudioMixerGroup g = channel == AudioChannel.Music ? MusicOutput : (channel == AudioChannel.VoiceChat ? VoiceChatOutput : SfxOutput); // Нужная группа.
            if (g != null) source.outputAudioMixerGroup = g; // Назначаем.
        }
    }
}
