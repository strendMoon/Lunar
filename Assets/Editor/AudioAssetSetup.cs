using System.Collections.Generic; // List.
using System.IO; // Directory.
using UnityEditor; // AssetDatabase, AudioImporter, MenuItem.
using UnityEngine; // AudioClip, Debug.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// Назначает реальные CC0-аудиофайлы из Assets/Audio/... в ScriptableObject AudioLibrary (Resources/Audio/AudioLibrary.asset).
    /// Вызывается из SetupAndTest / CreateSceneMenu / BuildWindows и доступен в меню Lunar Board.
    /// Никакого процедурного синтеза: только импортированные .ogg/.wav файлы.
    /// </summary>
    public static class AudioAssetSetup
    {
        const string LibraryPath = "Assets/Resources/Audio/AudioLibrary.asset"; // Путь библиотеки в Resources (грузится в рантайме).
        const string AudioRoot = "Assets/Audio"; // Корень аудиофайлов.

        // Пункт меню Unity: Lunar Board → Аудио — перепривязать CC0 клипы.
        [MenuItem("Lunar Board/Аудио — перепривязать CC0 клипы")]
        public static void EnsureLibraryMenu()
        {
            EnsureLibrary(); // Перепривязка.
            AssetDatabase.SaveAssets(); // Сохраняем.
        }

        // Создаёт/обновляет AudioLibrary и назначает все клипы из Assets/Audio/UI, Footsteps, Vehicle, Storm, Music.
        public static void EnsureLibrary()
        {
            AssetDatabase.Refresh(); // Подхватываем новые аудиофайлы.
            Directory.CreateDirectory("Assets/Resources/Audio"); // Папка ресурса.
            // Длинные WAV-петли бури импортируем сжатыми в Vorbis (меньше билд и память), чтобы не тащить 60-секундный PCM.
            ConfigureLongClip("Assets/Audio/Storm/storm_wind.wav"); // Ветер.
            ConfigureLongClip("Assets/Audio/Storm/storm_roar.wav"); // Рёв.
            ConfigureLongClip("Assets/Audio/Storm/storm_sand.wav"); // Песок.
            EnsureMenuMusicImport(); // v0.96: музыка Главного меню — PCM без пауз на стыке (кроссфейд-петля в MainMenuMusicController).
            EnsureGameplayMusicImport(); // v0.97: музыка игровой сцены — PCM без пауз на стыке (кроссфейд-петля 3 с в GameplayMusicController).
            EnsureEngineLoopImport(); // v0.99: основной звук двигателя броневика — PCM/моно/DecompressOnLoad, бесшовный Crossfade Loop (loop=true без пауз).
            EnsureFootstepSingleImport(); // v1.40: мягкие сэмплы шагов (Footsteps/Soft/*.wav) и звук урона бури — PCM/моно/DecompressOnLoad.
            EnsureRadioVoiceImport(); // v1.23: три радиореплики «Гелиоса» (Assets/Audio/Voice) — PCM/моно/DecompressOnLoad; DSP-рация применяется в рантайме, исходники не меняются.
            AudioLibrary lib = AssetDatabase.LoadAssetAtPath<AudioLibrary>(LibraryPath); // Существующая библиотека.
            if (lib == null) // Ещё не создана.
            {
                lib = ScriptableObject.CreateInstance<AudioLibrary>(); // Новый экземпляр.
                AssetDatabase.CreateAsset(lib, LibraryPath); // Сохраняем как ассет.
            }
            // Таблица SFX: реальные файлы из структурированных папок.
            var entries = new List<SfxClipEntry> // Список записей.
            {
                Entry(SfxId.UiOpen, "UI/ui_open.ogg"), Entry(SfxId.UiClose, "UI/ui_close.ogg"), Entry(SfxId.UiClick, "UI/ui_click.ogg"), // UI: инвентарь/слоты.
                Entry(SfxId.CraftOpen, "UI/craft_open.ogg"), Entry(SfxId.CraftClose, "UI/craft_close.ogg"), Entry(SfxId.CraftAssembly, "UI/craft_assembly.ogg"), // Верстак/сборка.
                Entry(SfxId.FootstepRegolith, "Footsteps/Soft/regolith_soft_0.wav"), Entry(SfxId.FootstepMetal, "Footsteps/Soft/metal_soft_0.wav"), Entry(SfxId.FootstepVan, "Footsteps/Soft/van_soft_0.wav"), // v1.40: мягкие запасные id шагов.
                Entry(SfxId.EngineLoop, "Vehicle/EngineLoop/sound_machine_loop.wav"), Entry(SfxId.SuspensionLoop, "Vehicle/suspension_loop.ogg"), Entry(SfxId.StairsServo, "Vehicle/stairs_servo.ogg"), Entry(SfxId.Shutter, "Vehicle/shutter.ogg"), // Броневик (v0.99: основной двигатель — sound_machine_loop.wav, Crossfade Loop).
                Entry(SfxId.ToggleClick, "Vehicle/toggle_click.ogg"), Entry(SfxId.HermeticBeep, "Vehicle/hermetic_beep.ogg"), Entry(SfxId.GeigerTick, "Vehicle/geiger_tick.ogg"), // Приборка.
                Entry(SfxId.GeneratorCharge, "Vehicle/generator_charge.ogg"), Entry(SfxId.FuseReset, "Vehicle/fuse_reset.ogg"), Entry(SfxId.QuirkZap, "Vehicle/quirk_zap.ogg"), // Энергосистема/сбои.
                Entry(SfxId.StormWarningWind, "Storm/storm_wind.wav"), Entry(SfxId.StormRoar, "Storm/storm_roar.wav"), Entry(SfxId.StormDust, "Storm/storm_dust.ogg"), Entry(SfxId.StormSand, "Storm/storm_sand.wav"), // Буря.
                Entry(SfxId.Horn, "Vehicle/horn.wav"), // Гудок броневика (v0.21).
                Entry(SfxId.MiningLaserLoop, "Mining/mining_laser.wav"), Entry(SfxId.MiningLaserImpact, "Mining/mining_laser_hit.wav"), Entry(SfxId.PickaxeHit, "Mining/pickaxe_hit.wav"), // Добыча: резак/кирка (v0.23).
                Entry(SfxId.CrystalClink, "Mining/crystal_clink.wav"), Entry(SfxId.CrystalBreak, "Mining/crystal_break.wav"), Entry(SfxId.DrillLoop, "Mining/drill_loop.wav"), // Осколки/мини-буровая (v0.23).
                Entry(SfxId.FrontShutter, "Vehicle/front_shutter.wav"), // Тяжёлый механизм лобовых бронешторок (v0.24).
                Entry(SfxId.LowBatteryWarning, "Vehicle/low_battery_beep.wav"), // Предупреждение низкого заряда батареи (v0.25).
                Entry(SfxId.HandbrakeRatchet, "Vehicle/handbrake_ratchet.wav"), // v1.10: механическая трещотка ручника (группа SFX).
                Entry(SfxId.BridgeRumble, "Vehicle/bridge_rumble.wav"), Entry(SfxId.BridgeCreak, "Vehicle/bridge_creak.wav"), // v1.13: гул/скрип мостов при проезде (группа SFX).
                Entry(SfxId.WaterSplash, "Vehicle/water_splash.wav"), Entry(SfxId.SuitShortCircuit, "Vehicle/suit_short_circuit.wav"), // v1.16: всплеск токсичной воды и короткое замыкание скафандра.
                Entry(SfxId.BeltLatch, "Vehicle/belt_latch.wav") // v1.18: короткая защёлка поясного крепления (смена предмета с пояса).
            };
            lib.sfx = entries.ToArray(); // Записываем таблицу.
            lib.footstepsRegolith = Bank("Footsteps/Soft/regolith_soft_", 4, ".wav"); // v1.40: 4 мягкие вариации шага по реголиту.
            lib.footstepsMetal = Bank("Footsteps/Soft/metal_soft_", 4, ".wav"); // v1.40: 4 мягкие вариации шага по металлу.
            lib.footstepsVan = Bank("Footsteps/Soft/van_soft_", 4, ".wav"); // v1.40: 4 мягкие вариации шага в салоне.
            lib.footstepSingle = Clip("Footsteps/Soft/step_char_soft.wav"); // v1.40: мягкий одиночный фолбэк-шаг.
            lib.radioTishina = Clip("Music/radio_tishina.ogg"); // Радио «Тишина FM».
            lib.radioWave666 = Clip("Music/radio_wave666.ogg"); // Радио «Волна 666».
            lib.gameplayMusic = Clip("Music/GameplayMusic.wav"); // v0.97: фоновая музыка игровой сцены (GameScene).
            lib.suffocation = Clip("Vehicle/suffocation.ogg"); // Удушье.
            lib.radiationTick = Clip("Vehicle/storm_damage.wav"); // v1.40: атмосферный звук урона от бури (глухой удар песка + треск скафандра + мягкий импульс).
            lib.introHelios = Clip("Voice/intro_helios.wav"); // v1.23: вступление «Гелиоса» на старте экспедиции.
            lib.radioIntercept = Clip("Voice/radio_intercept.wav"); // v1.23: радиоперехват.
            lib.outroHelios = Clip("Voice/outro_helios.wav"); // v1.23: финал экспедиции.
            EditorUtility.SetDirty(lib); // Помечаем изменённым.
            AssetDatabase.SaveAssets(); // Сохраняем ассет и метаданные.
            int missing = 0; // Счётчик неназначенных.
            if (lib.sfx != null) for (int i = 0; i < lib.sfx.Length; i++) if (lib.sfx[i].clip == null) missing++; // Проверка SFX.
            if (lib.footstepsRegolith == null || lib.footstepsMetal == null || lib.footstepsVan == null || lib.footstepsRegolith.Length < 4 || lib.footstepsMetal.Length < 4 || lib.footstepsVan.Length < 4) missing++; // Проверка шагов.
            if (lib.footstepSingle == null) missing++; // v1.01: проверка одиночного шага.
            if (lib.radioTishina == null || lib.radioWave666 == null || lib.suffocation == null || lib.radiationTick == null) missing++; // Проверка радио/игрока.
            if (lib.introHelios == null || lib.radioIntercept == null || lib.outroHelios == null) missing++; // v1.23: проверка радиореплик «Гелиоса».
            Debug.Log($"[LunarVan] AudioLibrary готова: sfx={lib.sfx.Length}, footsteps=12, footstepSingle={(lib.footstepSingle != null ? lib.footstepSingle.name : "null")}, radio=2, missing={missing}, path={LibraryPath}"); // Лог.
            if (missing > 0) Debug.LogError("[LunarVan] AudioLibrary: часть клипов не назначена — проверьте файлы в Assets/Audio."); // Ошибка.
        }

        static SfxClipEntry Entry(SfxId id, string relativePath)
        {
            return new SfxClipEntry { id = id, clip = Clip(relativePath) }; // Запись id → клип.
        }

        static AudioClip[] Bank(string prefix, int count, string ext = ".ogg")
        {
            AudioClip[] arr = new AudioClip[count]; // Массив вариаций.
            for (int i = 0; i < count; i++) arr[i] = Clip(prefix + i + ext); // Загружаем каждый файл.
            return arr; // Готово.
        }

        static AudioClip Clip(string relativePath)
        {
            string path = AudioRoot + "/" + relativePath; // Полный путь в проекте.
            AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(path); // Импортированный клип.
            if (c == null) Debug.LogError("[LunarVan] Аудиофайл не найден или не импортирован: " + path); // Диагностика.
            return c; // Результат (может быть null — тогда EnsureLibrary сообщит missing).
        }

        // v0.97: импорт музыки игровой сцены Assets/Audio/Music/GameplayMusic.wav — PCM целиком в памяти (без пауз на стыке).
        public static void EnsureGameplayMusicImport() { ConfigureMusicClip(AudioRoot + "/Music/GameplayMusic.wav"); }

        // v0.99: импорт основного звука двигателя Assets/Audio/Vehicle/EngineLoop/sound_machine_loop.wav — PCM, mono, DecompressOnLoad, preload (бесшовный loop=true).
        public static void EnsureEngineLoopImport() { ConfigurePcmMonoClip(AudioRoot + "/Vehicle/EngineLoop/sound_machine_loop.wav"); }

        // v1.40: импорт мягких сэмплов шагов и звука урона бури — PCM, mono, DecompressOnLoad, preload (PlayOneShot, без Loop).
        public static void EnsureFootstepSingleImport()
        {
            string[] paths =
            {
                "/Footsteps/Soft/regolith_soft_0.wav", "/Footsteps/Soft/regolith_soft_1.wav", "/Footsteps/Soft/regolith_soft_2.wav", "/Footsteps/Soft/regolith_soft_3.wav",
                "/Footsteps/Soft/metal_soft_0.wav", "/Footsteps/Soft/metal_soft_1.wav", "/Footsteps/Soft/metal_soft_2.wav", "/Footsteps/Soft/metal_soft_3.wav",
                "/Footsteps/Soft/van_soft_0.wav", "/Footsteps/Soft/van_soft_1.wav", "/Footsteps/Soft/van_soft_2.wav", "/Footsteps/Soft/van_soft_3.wav",
                "/Footsteps/Soft/step_char_soft.wav", "/Vehicle/storm_damage.wav"
            };
            for (int i = 0; i < paths.Length; i++) ConfigurePcmMonoClip(AudioRoot + paths[i]); // PCM/моно/DecompressOnLoad.
        }

        // v1.23: импорт трёх радиореплик «Гелиоса» Assets/Audio/Voice/*.wav — PCM/моно/DecompressOnLoad (без изменения исходного содержимого).
        public static void EnsureRadioVoiceImport()
        {
            ConfigurePcmMonoClip(AudioRoot + "/Voice/intro_helios.wav"); // Вступление.
            ConfigurePcmMonoClip(AudioRoot + "/Voice/radio_intercept.wav"); // Радиоперехват.
            ConfigurePcmMonoClip(AudioRoot + "/Voice/outro_helios.wav"); // Финал.
        }

        static void ConfigurePcmMonoClip(string path)
        {
            AudioImporter imp = AssetImporter.GetAtPath(path) as AudioImporter; // Импортер.
            if (imp == null) { Debug.LogWarning("[LunarVan] Аудиофайл не найден: " + path); return; } // Нет файла.
            AudioImporterSampleSettings st = imp.defaultSampleSettings; // Текущие настройки.
            bool changed = false; // Менялись ли настройки.
            if (st.loadType != AudioClipLoadType.DecompressOnLoad) { st.loadType = AudioClipLoadType.DecompressOnLoad; changed = true; } // Декодирован в память — мгновенный старт и точный loop без задержек.
            if (st.compressionFormat != AudioCompressionFormat.PCM) { st.compressionFormat = AudioCompressionFormat.PCM; changed = true; } // PCM без стыковых артефактов.
            if (Mathf.Abs(st.quality - 1f) > 0.001f) { st.quality = 1f; changed = true; } // Максимальное качество.
            if (!st.preloadAudioData) { st.preloadAudioData = true; changed = true; } // Предзагрузка до старта сцены.
            if (!imp.forceToMono) { imp.forceToMono = true; changed = true; } // Моно — корректное 3D-позиционирование (spatialBlend = 1.0).
            if (imp.loadInBackground) { imp.loadInBackground = false; changed = true; } // Грузим сразу.
            if (changed) { imp.defaultSampleSettings = st; imp.SaveAndReimport(); } // Применяем настройки импорта.
        }

        // v0.96: импорт музыки Главного меню Assets/Audio/Music/MainMenuMusic.wav — PCM целиком в памяти (без стриминга/паузы на стыке).
        public static void EnsureMenuMusicImport() { ConfigureMusicClip(AudioRoot + "/Music/MainMenuMusic.wav"); }

        static void ConfigureMusicClip(string path)
        {
            AudioImporter imp = AssetImporter.GetAtPath(path) as AudioImporter;
            if (imp == null) { Debug.LogWarning("[LunarVan] Музыкальный файл не найден: " + path); return; }
            AudioImporterSampleSettings st = imp.defaultSampleSettings;
            bool changed = false;
            if (st.loadType != AudioClipLoadType.DecompressOnLoad) { st.loadType = AudioClipLoadType.DecompressOnLoad; changed = true; } // Декодирован в память — dsp-старт без задержек.
            if (st.compressionFormat != AudioCompressionFormat.PCM) { st.compressionFormat = AudioCompressionFormat.PCM; changed = true; } // Без потерь/стыковых артефактов.
            if (Mathf.Abs(st.quality - 1f) > 0.001f) { st.quality = 1f; changed = true; }
            if (!st.preloadAudioData) { st.preloadAudioData = true; changed = true; } // Предзагрузка до старта сцены.
            if (imp.forceToMono) { imp.forceToMono = false; changed = true; } // Сохраняем стерео.
            if (imp.loadInBackground) { imp.loadInBackground = false; changed = true; }
            if (changed) { imp.defaultSampleSettings = st; imp.SaveAndReimport(); } // Применяем настройки импорта.
        }

        // Настраивает импорт длинного WAV: сжатие Vorbis в памяти (экономия размера билда/памяти), без изменения содержимого.
        static void ConfigureLongClip(string path)
        {
            AudioImporter imp = AssetImporter.GetAtPath(path) as AudioImporter; // Импортер.
            if (imp == null) return; // Нет файла/импортера.
            AudioImporterSampleSettings st = imp.defaultSampleSettings; // Текущие настройки.
            bool changed = false; // Менялись ли настройки.
            if (st.loadType != AudioClipLoadType.CompressedInMemory) { st.loadType = AudioClipLoadType.CompressedInMemory; changed = true; } // Сжатие в памяти.
            if (st.compressionFormat != AudioCompressionFormat.Vorbis) { st.compressionFormat = AudioCompressionFormat.Vorbis; changed = true; } // Vorbis.
            if (Mathf.Abs(st.quality - 0.6f) > 0.01f) { st.quality = 0.6f; changed = true; } // Качество 60%.
            if (changed) { imp.defaultSampleSettings = st; imp.SaveAndReimport(); } // Применяем и переимпортируем.
        }
    }
}
