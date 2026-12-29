using UnityEngine; // Mathf, AudioListener.
using UnityEngine.Audio; // AudioMixer, AudioMixerGroup.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Аудиоканалы микшера MainAudioMixer.</summary>
    public enum AudioChannel { Sfx = 0, Music = 1, VoiceChat = 2, Dialogue = 3 }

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
        public const string ParamDialogue = "DialogueVolume"; // v1.23: реплики/радиопереговоры (группа Dialogue вложена в SFX).
        public const float MinLinearVolume = 0.0001f; // Минимальное значение ползунка (соответствует -80 дБ = полная тишина).
        const float FloorDb = -80f; // Нижний предел в дБ.

        static bool _initTried; // Пытались ли загрузить микшер.
        public static AudioMixer Mixer { get; private set; } // MainAudioMixer.
        public static AudioMixerGroup MasterGroup { get; private set; } // Мастер-группа.
        public static AudioMixerGroup SfxGroup { get; private set; } // Группа «Спецэффекты».
        public static AudioMixerGroup MusicGroup { get; private set; } // Группа «Музыка».
        public static AudioMixerGroup VoiceChatGroup { get; private set; } // Группа «Голосовой чат / мультиплеер».
        public static AudioMixerGroup DialogueGroup { get; private set; } // v1.23: группа «Реплики/радио» (вложена в SFX).
        public static bool MixerReady { get { EnsureInitialized(); return Mixer != null && SfxGroup != null && MusicGroup != null && VoiceChatGroup != null && DialogueGroup != null; } } // Готов ли микшер (включая Dialogue).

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
            DialogueGroup = FindGroup("Dialogue"); // v1.23: реплики/радиопереговоры (вложена в SFX).
            if (DialogueGroup == null) DialogueGroup = SfxGroup; // Совместимость со старым микшером без группы Dialogue — идём в SFX.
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
        public const float MaxVoiceLinear = 2f; // v1.61: верхний предел ползунка «Голосовой чат» — 200%.
        public const float MaxBoostDecibels = 6.0206f; // 20·log10(2) — +6 дБ для 200% громкости голоса.
        public static float LinearToDecibels(float linear)
        {
            float v = Mathf.Clamp(linear, MinLinearVolume, MaxVoiceLinear); // v1.61: до 200% для голосового чата (не ниже 0.0001).
            if (linear <= MinLinearVolume) return FloorDb; // Полная тишина.
            return Mathf.Clamp(Mathf.Log10(v) * 20f, FloorDb, MaxBoostDecibels); // Логарифмический пересчёт (200% → +6 дБ).
        }

        // Текущие значения в дБ для ползунков (для тестов/отладки).
        public static float MasterDecibels => LinearToDecibels(GameSettings.MasterVolume); // Мастер.
        public static float SfxDecibels => LinearToDecibels(GameSettings.SfxVolume); // SFX.
        public static float MusicDecibels => LinearToDecibels(GameSettings.MusicVolume); // Музыка.
        public static float VoiceChatDecibels => 0f; // v1.64: группа VoiceChat нейтральна (0 дБ) — громкость голоса применяется напрямую к сэмплам и AudioSource.volume (без двойного усиления/аттенюации).
        public static float VoiceChatVolumeLinear => Mathf.Clamp(GameSettings.VoiceVolume, 0f, MaxVoiceLinear); // v1.61: линейная громкость голоса 0..2 (0–200%).
        public static float DialogueDecibels => LinearToDecibels(GameSettings.DialogueVolume); // v1.27: громкость диалогов/радиопереговоров в дБ.
        public static float DialogueVolumeLinear => Mathf.Clamp01(GameSettings.DialogueVolume); // v1.27: линейная громкость диалогов (0..1).

        // Применяет громкости из GameSettings к группам MainAudioMixer (вызывается из GameSettings.ApplyAudioAndControls и при старте).
        public static void ApplyVolumes()
        {
            EnsureInitialized(); // Микшер.
            if (Mixer != null) // Есть микшер — управляем группами.
            {
                SetMixerParam(ParamMaster, MasterDecibels); // Master.
                SetMixerParam(ParamSfx, SfxDecibels); // SFX.
                SetMixerParam(ParamMusic, MusicDecibels); // Music.
                SetMixerParam(ParamVoiceChat, 0f); // v1.64: VoiceChat всегда 0 дБ — регулировка 0–200% идёт в CoopVoiceChat (сэмплы + AudioSource.volume).
                SetMixerParam(ParamDialogue, DialogueDecibels); // v1.27: отдельная группа Dialogue (сюжетные радиопереговоры/озвучка).
                AudioListener.volume = 1f; // Общая громкость полностью через мастер-группу микшера.
            }
            else AudioListener.volume = Mathf.Clamp01(GameSettings.MasterVolume); // Запасной вариант без микшера.
            ApplyVoiceVolumeToAllSources(); // v1.61: напрямую применяем множитель ко всем AudioSource голосового чата напарников.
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
        public static AudioMixerGroup DialogueOutput { get { EnsureInitialized(); return DialogueGroup != null ? DialogueGroup : SfxGroup; } } // v1.23: группа Dialogue (fallback SFX).
        public static AudioMixerGroup MusicOutput { get { EnsureInitialized(); return MusicGroup; } } // Группа Music.

        // Направляет AudioSource входящего голоса (сетевой войс-чат) в группу VoiceChat.
        public static void ApplyVoiceChatSource(AudioSource source)
        {
            if (source == null) return; // Нет источника.
            AudioMixerGroup g = VoiceChatOutput; if (g != null) source.outputAudioMixerGroup = g; // Группа VoiceChat (нейтральная, 0 дБ).
            source.bypassEffects = true; source.bypassListenerEffects = true; source.bypassReverbZones = true; source.reverbZoneMix = 0f; // v1.64: чистый голос без фильтров/реверба.
            source.volume = Mathf.Clamp01(GameSettings.VoiceVolume); // v1.64: AudioSource.volume ограничен 1.0; дополнительное усиление 0–200% идёт по сэмплам в CoopVoiceChat.
        }

        // v1.61/v1.64: мгновенно применяет громкость ползунка (0–200%) ко всем голосовым каналам напарников в комнате (хост и клиенты).
        public static void ApplyVoiceVolumeToAllSources()
        {
            float vol = Mathf.Clamp(GameSettings.VoiceVolume, 0f, MaxVoiceLinear); // 0..2 (0–200%).
            foreach (CoopPlayerNetwork p in CoopNetwork.AllProxies) // Все сетевые игроки на этой машине (и хост, и клиенты).
            {
                if (p == null || p.Voice == null) continue; // Нет голосового канала.
                p.Voice.SetPlaybackVolume(vol); // Source.volume = clamp01(vol), программный множитель сэмплов читает GameSettings.VoiceVolume в Update.
                if (p.Voice.Source != null) { AudioMixerGroup g = VoiceChatOutput; if (g != null && p.Voice.Source.outputAudioMixerGroup != g) p.Voice.Source.outputAudioMixerGroup = g; } // Гарантируем нейтральную группу VoiceChat.
            }
        }

        // Публичный параметр громкости входящего голоса других игроков (0..2 = 0–200%) для менеджера войс-чата мультиплеера.
        public static void SetVoiceChatVolume(float linear)
        {
            GameSettings.VoiceVolume = Mathf.Clamp(linear, 0f, MaxVoiceLinear); // Запоминаем линейное значение 0..2.
            EnsureInitialized(); if (Mixer != null) SetMixerParam(ParamVoiceChat, 0f); // Микшер-группа VoiceChat нейтральна (0 дБ), без двойной регулировки.
            ApplyVoiceVolumeToAllSources(); // v1.64: сразу ко всем играющим голосовым каналам (сэмплы + Source.volume).
        }

        // Назначает группу микшера для AudioSource (null-safe).
        public static void Route(AudioSource source, AudioChannel channel)
        {
            if (source == null) return; // Нет источника.
            AudioMixerGroup g = channel == AudioChannel.Music ? MusicOutput : (channel == AudioChannel.VoiceChat ? VoiceChatOutput : (channel == AudioChannel.Dialogue ? DialogueOutput : SfxOutput)); // Нужная группа.
            if (g != null) source.outputAudioMixerGroup = g; // Назначаем.
        }
    }
}
