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
                Entry(SfxId.FootstepRegolith, "Footsteps/regolith_0.ogg"), Entry(SfxId.FootstepMetal, "Footsteps/metal_0.ogg"), Entry(SfxId.FootstepVan, "Footsteps/van_0.ogg"), // Запасные id шагов.
                Entry(SfxId.EngineLoop, "Vehicle/engine_loop.ogg"), Entry(SfxId.SuspensionLoop, "Vehicle/suspension_loop.ogg"), Entry(SfxId.StairsServo, "Vehicle/stairs_servo.ogg"), Entry(SfxId.Shutter, "Vehicle/shutter.ogg"), // Броневик.
                Entry(SfxId.ToggleClick, "Vehicle/toggle_click.ogg"), Entry(SfxId.HermeticBeep, "Vehicle/hermetic_beep.ogg"), Entry(SfxId.GeigerTick, "Vehicle/geiger_tick.ogg"), // Приборка.
                Entry(SfxId.GeneratorCharge, "Vehicle/generator_charge.ogg"), Entry(SfxId.FuseReset, "Vehicle/fuse_reset.ogg"), Entry(SfxId.QuirkZap, "Vehicle/quirk_zap.ogg"), // Энергосистема/сбои.
                Entry(SfxId.StormWarningWind, "Storm/storm_wind.wav"), Entry(SfxId.StormRoar, "Storm/storm_roar.wav"), Entry(SfxId.StormDust, "Storm/storm_dust.ogg"), Entry(SfxId.StormSand, "Storm/storm_sand.wav"), // Буря.
                Entry(SfxId.Horn, "Vehicle/horn.wav"), // Гудок броневика (v0.21).
                Entry(SfxId.MiningLaserLoop, "Mining/mining_laser.wav"), Entry(SfxId.MiningLaserImpact, "Mining/mining_laser_hit.wav"), Entry(SfxId.PickaxeHit, "Mining/pickaxe_hit.wav"), // Добыча: резак/кирка (v0.23).
                Entry(SfxId.CrystalClink, "Mining/crystal_clink.wav"), Entry(SfxId.CrystalBreak, "Mining/crystal_break.wav"), Entry(SfxId.DrillLoop, "Mining/drill_loop.wav"), // Осколки/мини-буровая (v0.23).
                Entry(SfxId.FrontShutter, "Vehicle/front_shutter.wav"), // Тяжёлый механизм лобовых бронешторок (v0.24).
                Entry(SfxId.LowBatteryWarning, "Vehicle/low_battery_beep.wav") // Предупреждение низкого заряда батареи (v0.25).
            };
            lib.sfx = entries.ToArray(); // Записываем таблицу.
            lib.footstepsRegolith = Bank("Footsteps/regolith_", 4); // 4 вариации реголита.
            lib.footstepsMetal = Bank("Footsteps/metal_", 4); // 4 вариации металла.
            lib.footstepsVan = Bank("Footsteps/van_", 4); // 4 вариации кабины.
            lib.radioTishina = Clip("Music/radio_tishina.ogg"); // Радио «Тишина FM».
            lib.radioWave666 = Clip("Music/radio_wave666.ogg"); // Радио «Волна 666».
            lib.suffocation = Clip("Vehicle/suffocation.ogg"); // Удушье.
            lib.radiationTick = Clip("Vehicle/radiation_tick.ogg"); // Радиационный тик.
            EditorUtility.SetDirty(lib); // Помечаем изменённым.
            AssetDatabase.SaveAssets(); // Сохраняем ассет и метаданные.
            int missing = 0; // Счётчик неназначенных.
            if (lib.sfx != null) for (int i = 0; i < lib.sfx.Length; i++) if (lib.sfx[i].clip == null) missing++; // Проверка SFX.
            if (lib.footstepsRegolith == null || lib.footstepsMetal == null || lib.footstepsVan == null || lib.footstepsRegolith.Length < 4 || lib.footstepsMetal.Length < 4 || lib.footstepsVan.Length < 4) missing++; // Проверка шагов.
            if (lib.radioTishina == null || lib.radioWave666 == null || lib.suffocation == null || lib.radiationTick == null) missing++; // Проверка радио/игрока.
            Debug.Log($"[LunarVan] AudioLibrary готова: sfx={lib.sfx.Length}, footsteps=12, radio=2, missing={missing}, path={LibraryPath}"); // Лог.
            if (missing > 0) Debug.LogError("[LunarVan] AudioLibrary: часть клипов не назначена — проверьте файлы в Assets/Audio."); // Ошибка.
        }

        static SfxClipEntry Entry(SfxId id, string relativePath)
        {
            return new SfxClipEntry { id = id, clip = Clip(relativePath) }; // Запись id → клип.
        }

        static AudioClip[] Bank(string prefix, int count)
        {
            AudioClip[] arr = new AudioClip[count]; // Массив вариаций.
            for (int i = 0; i < count; i++) arr[i] = Clip(prefix + i + ".ogg"); // Загружаем каждый файл.
            return arr; // Готово.
        }

        static AudioClip Clip(string relativePath)
        {
            string path = AudioRoot + "/" + relativePath; // Полный путь в проекте.
            AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(path); // Импортированный клип.
            if (c == null) Debug.LogError("[LunarVan] Аудиофайл не найден или не импортирован: " + path); // Диагностика.
            return c; // Результат (может быть null — тогда EnsureLibrary сообщит missing).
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
