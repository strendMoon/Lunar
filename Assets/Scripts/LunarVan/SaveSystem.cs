using System; // Serializable, DateTime.
using System.Collections.Generic; // List.
using System.IO; // File, Directory, Path.
using UnityEngine; // JsonUtility, Application, SceneManager.
using UnityEngine.SceneManagement; // SceneManager.
using Unity.Netcode; // NetworkManager (определение кооп-сессии при перезапуске).

namespace LunarVan // Пространство имён игры.
{
    /// <summary>v1.12: независимые ветки сохранений — одиночная игра и кооператив (Radmin VPN).</summary>
    public enum SaveBranch { Singleplayer = 0, Multiplayer = 1 }

    /// <summary>Один предмет в сохранении.</summary>
    [Serializable]
    public class ItemSave
    {
        public int slot; // Номер ячейки (0..19 для рюкзака, 0..4 для быстрых).
        public string id; // Технический id.
        public string name; // Название.
        public int count; // Количество.
        public int maxStack; // Максимум в стаке.
        public bool resource; // Ресурс или крафтовый предмет.
    }

    /// <summary>Снимок одного игрока: позиция, состояние, инвентарь. В кооп-сохранении — по записи на каждого игрока (profileId / никнейм).</summary>
    [Serializable]
    public class PlayerSave
    {
        public string playerId = "host"; // ID игрока (для хоста — "host", у гостей — PlayerProfileId).
        public string profileId = ""; // v1.12: уникальный постоянный ID профиля (CharacterProfile.ProfileId).
        public string nickname = ""; // v1.12: никнейм игрока (резервный ключ сопоставления в кооп-сейве).
        public bool isHost = true; // Хост ли это.
        public Vector3 position; // Позиция корня (ноги / место в фургоне).
        public Vector3 up; // Локальная вертикаль в точке сохранения.
        public Vector3 lookForward; // Направление взгляда.
        public float hp = 100f; // Здоровье.
        public bool helmetOn = true; // Надет ли шлем.
        public int mode; // 0 — пешком, 1 — в салоне, 2 — за рулём.
        public int selectedQuick; // Выбранный быстрый слот.
        public List<ItemSave> slots = new List<ItemSave>(); // Основные ячейки.
        public List<ItemSave> quick = new List<ItemSave>(); // Быстрые слоты.
        public bool hasEquipment; // Есть ли сохранённая экипировка (новые сохранения v0.10.0+).
        public List<ItemSave> equipment = new List<ItemSave>(); // v1.38: 2 слота экипировки (0 — шлем, 1 — рюкзак с O₂).
        public float oxygen = 100f; // Заряд баллона кислорода 0..100.
        public float filterCharge; // Ресурс активного фильтра от радиации 0..100.
        public int filterHost; // Где активен фильтр: 0 — нет, 1 — прямо, 2 — шлем, 3 — рюкзак.
        public bool filterActive; // Активен ли фильтр от радиации в момент сохранения (v0.19).
        public float radiation; // Текущий уровень радиации 0..1 (v0.19).
    }

    /// <summary>Снимок фургона.</summary>
    [Serializable]
    public class VanSave
    {
        public Vector3 position; // Позиция.
        public Vector3 forward; // Направление вперёд (поворот).
        public Quaternion rotation; // Полный поворот корпуса (v0.19).
        public bool fuelLoaded; // Заправлен ли модуль.
        public bool sideDoorClosed = true; // Закрыта ли боковая дверь.
        public bool orbitalModuleInstalled = true; // Установлен ли орбитальный модуль.
        // --- Бортовые системы v0.17 (энергия, тумблеры, сбои, бронешторки) ---
        public float batteryCharge = 100f; // Заряд батареи 0–100%.
        public bool headlightsOn = true; // Тумблер внешних фар.
        public bool interiorLightsOn = true; // Тумблер света салона.
        public int powerQuirk; // Активный сбой электроники (VehicleQuirk).
        public float powerQuirkTimeLeft; // Остаток сбоя, сек.
        public bool[] windowsOpen; // Состояния боковых бронешторок (true — открыта).
        public bool frontShutterOpen; // Состояние лобовых бронешторок (v0.24).
        public bool radarScreenOn; // Питание ретро-экрана «Радар / Ночное видение» (v0.24).
    }

    /// <summary>Полное сохранение хоста (одиночная игра или кооператив).</summary>
    [Serializable]
    public class SaveData
    {
        public int version = 4; // Версия формата (v1.12: ветки Singleplayer/Multiplayer, инвентари всех игроков в коопе).
        public string mode = "single"; // v1.12: "single" — одиночный сейв, "coop" — кооперативный сейв.
        public string savedAt = ""; // Дата сохранения (для меню).
        public string saveReason = ""; // Причина сохранения: timer / checkpoint / manual / tutorial (v0.19).
        public bool isAutoSave; // Автосохранение (v0.19).
        public int seed; // Сид текущей планеты.
        public int expeditionIndex = 1; // Номер экспедиции.
        public List<PlayerSave> players = new List<PlayerSave>(); // Все игроки: [0] — хост/одиночный игрок; далее — сохранённые инвентари гостей (profileId/никнейм).
        public VanSave van = new VanSave(); // Фургон.
        public List<bool> checkpoints = new List<bool>(); // Активированные чекпоинты.
        public int lastCheckpoint; // Последний активный чекпоинт.
        public List<int> takenPickups = new List<int>(); // Индексы подобранных предметов.
        // --- Сессия v0.19: почтоматы, таймер бури, обучение и контекстные подсказки ---
        public List<int> readMailboxes = new List<int>(); // Индексы открытых почтоматов.
        public float secondsUntilStorm; // Оставшееся время до следующей 20-минутной бури на момент сохранения.
        public float stormExpeditionTime; // Время экспедиции (для восстановления расписания бури).
        public float stormNextStormAt; // Момент следующего пика.
        public float stormPeakStart; // Начало текущего/последнего пика.
        public bool stormActive; // Идёт ли пик бури.
        public float stormTimeLeft; // Остаток пика, сек.
        public float stormIntensity; // Радиационная интенсивность 0..1.
        public float stormVisual; // Визуальная интенсивность 0..1.
        public bool isTutorialCompleted; // Пройдено ли вводное обучение в этой сессии.
        public List<string> shownHints = new List<string>(); // Уже показанные контекстные подсказки (id).
    }

    /// <summary>Краткая сводка сохранения для меню (кнопка «Продолжить кооп-экспедицию»).</summary>
    public struct SaveSummary
    {
        public bool exists; // Есть ли файл.
        public string mode; // single / coop.
        public int expedition; // Номер экспедиции.
        public int checkpoint; // Пройдено чекпоинтов (1..total).
        public int checkpointTotal; // Всего чекпоинтов.
        public int players; // Сколько игроков в сейве.
        public string savedAt; // Дата/время сохранения.
        public string reason; // Причина: manual / checkpoint / timer / tutorial.
    }

    /// <summary>
    /// v1.12: локальное сохранение и загрузка JSON. Две полностью изолированные ветки:
    ///   • Saves/Singleplayer/save_solo.json  — только одиночная игра («Продолжить» в главном меню);
    ///   • Saves/Multiplayer/save_coop.json   — только кооператив Radmin VPN (пишет строго хост; хранит инвентари/экипировку всех игроков).
    /// </summary>
    public static class SaveSystem
    {
        public const string DefaultSlot = "save_solo"; // Основной одиночный слот (файл save_solo.json).
        public const string CoopSlot = "save_coop"; // Кооперативный слот (файл save_coop.json).
        public const string LegacySlot = "slot1"; // Старый слот одиночной игры (однократная миграция в save_solo.json).

        // Корень и изолированные папки/файлы веток.
        public static string SavesRoot => Path.Combine(Application.persistentDataPath, "Saves"); // .../Saves.
        public static string SavesFolder => SavesRoot; // Совместимость со старыми вызовами.
        public static string SingleplayerFolder => Path.Combine(SavesRoot, "Singleplayer"); // .../Saves/Singleplayer.
        public static string MultiplayerFolder => Path.Combine(SavesRoot, "Multiplayer"); // .../Saves/Multiplayer.
        public static string SingleSavePath => Path.Combine(SingleplayerFolder, "save_solo.json"); // Одиночный сейв.
        public static string CoopSavePath => Path.Combine(MultiplayerFolder, "save_coop.json"); // Кооперативный сейв.

        static bool _legacyChecked; // Миграция старого slot1.json выполнена.

        // Папка ветки.
        public static string FolderFor(SaveBranch branch) => branch == SaveBranch.Multiplayer ? MultiplayerFolder : SingleplayerFolder; // Папка ветки.

        // Основной путь ветки.
        public static string SlotPath(SaveBranch branch) => branch == SaveBranch.Multiplayer ? CoopSavePath : SingleSavePath; // Файл ветки.

        // Путь по имени слота (совместимость + тестовые слоты): save_solo/coop → основные файлы, иные имена → Singleplayer/<slot>.json.
        public static string SlotPath(string slot = DefaultSlot)
        {
            string s = string.IsNullOrEmpty(slot) ? DefaultSlot : slot; // Нормализация.
            if (s == CoopSlot || s == "coop" || s == "Multiplayer") return CoopSavePath; // Кооперативная ветка.
            string file = s == LegacySlot ? DefaultSlot : s; // Старый slot1 ведёт на save_solo.json.
            return Path.Combine(SingleplayerFolder, file + ".json"); // Одиночная ветка.
        }

        // Есть ли сохранение в ветке (для одиночной — с однократной миграцией старого slot1.json).
        public static bool HasSave(SaveBranch branch)
        {
            if (branch == SaveBranch.Singleplayer) MigrateLegacySingleIfNeeded(); // Старый сейв → save_solo.json.
            return File.Exists(SlotPath(branch)); // Проверяем файл ветки.
        }

        // Совместимость: HasSave("save_solo" | "coop" | тестовый_слот).
        public static bool HasSave(string slot = DefaultSlot) => File.Exists(SlotPath(slot)); // Проверяем файл.

        public static bool HasSingleSave => HasSave(SaveBranch.Singleplayer); // Есть ли одиночный сейв.
        public static bool HasCoopSave => HasSave(SaveBranch.Multiplayer); // Есть ли кооп-сейв.

        // Однократная миграция старого одиночного сейва saves/slot1.json → Saves/Singleplayer/save_solo.json (кооп-ветку не трогает).
        static void MigrateLegacySingleIfNeeded()
        {
            if (_legacyChecked) return; // Уже проверяли.
            _legacyChecked = true; // Флаг.
            try
            {
                if (File.Exists(SingleSavePath)) return; // Новый сейв уже есть — ничего не делаем.
                string legacy = Path.Combine(Application.persistentDataPath, "saves", "slot1.json"); // Старый путь.
                if (!File.Exists(legacy)) return; // Старого сейва нет.
                if (string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(SingleSavePath), StringComparison.OrdinalIgnoreCase)) return; // Тот же файл.
                Directory.CreateDirectory(SingleplayerFolder); // Папка ветки.
                File.Copy(legacy, SingleSavePath, true); // Копируем в новый одиночный слот.
                Debug.Log("[LunarVan] Старое сохранение slot1.json перенесено в Saves/Singleplayer/save_solo.json"); // Лог.
            }
            catch (Exception e) { Debug.LogWarning("[LunarVan] Не удалось перенести старое сохранение: " + e.Message); } // Ошибка диска — не критично.
        }

        // Удаляет файлы ветки (основной, .bak, .tmp).
        public static bool Delete(SaveBranch branch) => DeleteSlot(SlotPath(branch)); // Удаление ветки.

        // v0.53: удаляет файл сохранения слота (совместимость).
        public static bool Delete(string slot = DefaultSlot) => DeleteSlot(SlotPath(slot)); // Удаление слота.

        static bool DeleteSlot(string path)
        {
            try
            {
                bool removed = false; // Флаг.
                if (File.Exists(path)) { File.Delete(path); removed = true; } // Основной файл.
                string bak = path + ".bak"; if (File.Exists(bak)) { File.Delete(bak); removed = true; } // Резервная копия.
                string tmp = path + ".tmp"; if (File.Exists(tmp)) { File.Delete(tmp); removed = true; } // Временный файл.
                return removed; // Готово.
            }
            catch (Exception e) { Debug.LogWarning("[LunarVan] Не удалось удалить сохранение: " + e.Message); return false; } // Ошибка диска.
        }

        // Сохраняет данные в ветку (Singleplayer → save_solo.json, Multiplayer → save_coop.json) атомарно.
        public static bool Save(SaveData data, SaveBranch branch)
        {
            if (data == null) return false; // Нечего писать.
            data.mode = branch == SaveBranch.Multiplayer ? "coop" : "single"; // Метка ветки в файле.
            return WriteAtomic(SlotPath(branch), data); // Запись.
        }

        // Совместимость: Save(data) / Save(data, "coop" | "slot1" | тестовый_слот).
        public static bool Save(SaveData data, string slot = DefaultSlot)
        {
            string s = string.IsNullOrEmpty(slot) ? DefaultSlot : slot; // Нормализация.
            bool coop = s == CoopSlot || s == "coop" || s == "Multiplayer"; // Кооперативный слот.
            if (data != null) data.mode = coop ? "coop" : "single"; // Метка ветки.
            return WriteAtomic(SlotPath(s), data); // Запись.
        }

        static bool WriteAtomic(string path, SaveData data)
        {
            if (data == null) return false; // Нечего писать.
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)); // Папка ветки.
                data.savedAt = DateTime.Now.ToString("dd.MM.yyyy HH:mm"); // Ставим дату.
                string json = JsonUtility.ToJson(data, true); // Красивый JSON.
                string tmp = path + ".tmp"; // Временный файл.
                File.WriteAllText(tmp, json); // Пишем во временный.
                if (File.Exists(path)) File.Replace(tmp, path, path + ".bak"); else File.Move(tmp, path); // Атомарно заменяем (с бэкапом).
                return true; // Успех.
            }
            catch (Exception e) // Ошибка диска/прав.
            {
                Debug.LogWarning("[LunarVan] Не удалось сохранить игру: " + e.Message); // Лог.
                return false; // Провал.
            }
        }

        // Загружает сохранение ветки; при ошибке/отсутствии — false.
        public static bool TryLoad(out SaveData data, SaveBranch branch)
        {
            if (branch == SaveBranch.Singleplayer) MigrateLegacySingleIfNeeded(); // Старый одиночный сейв.
            return TryLoadPath(SlotPath(branch), out data); // Чтение файла ветки.
        }

        // v1.12: загрузка по ветке и слоту (PendingBranch + PendingSlot): кооп-ветка читает только save_coop.json, одиночная — save_solo/слот.
        public static bool TryLoad(out SaveData data, SaveBranch branch, string slot)
        {
            if (branch == SaveBranch.Multiplayer) return TryLoad(out data, SaveBranch.Multiplayer); // Кооп-ветка читает строго save_coop.json.
            if (string.IsNullOrEmpty(slot) || slot == CoopSlot || slot == "coop" || slot == "Multiplayer" || slot == DefaultSlot || slot == LegacySlot) return TryLoad(out data, SaveBranch.Singleplayer); // Одиночная ветка — строго save_solo.json (даже если передан кооп-слот).
            return TryLoad(out data, slot); // Кастомный тестовый слот в одиночной папке.
        }

        // Совместимость: TryLoad(out data, "save_solo" | "coop" | тестовый_слот).
        public static bool TryLoad(out SaveData data, string slot = DefaultSlot) => TryLoadPath(SlotPath(slot), out data); // Чтение файла слота.

        static bool TryLoadPath(string path, out SaveData data)
        {
            data = null; // По умолчанию пусто.
            try
            {
                if (!File.Exists(path)) return false; // Нет файла.
                data = JsonUtility.FromJson<SaveData>(File.ReadAllText(path)); // Читаем JSON.
                return data != null; // Успех, если что-то прочитали.
            }
            catch (Exception e) // Битый JSON/доступ.
            {
                Debug.LogWarning("[LunarVan] Не удалось загрузить сохранение: " + e.Message); // Лог.
                data = null; // Сбрасываем.
                return false; // Провал.
            }
        }

        // v1.12: краткая сводка сейва ветки для меню (чекпоинт, экспедиция, дата, игроки).
        public static SaveSummary GetSummary(SaveBranch branch)
        {
            SaveSummary s = new SaveSummary { mode = branch == SaveBranch.Multiplayer ? "coop" : "single", checkpointTotal = PlanetTerrain.CheckpointFractions.Length }; // По умолчанию (v1.13: 10 чекпоинтов).
            if (!TryLoad(out SaveData d, branch) || d == null) return s; // Нет файла/битый JSON.
            s.exists = true; s.mode = string.IsNullOrEmpty(d.mode) ? s.mode : d.mode; s.expedition = Mathf.Max(1, d.expeditionIndex); // Базовые поля.
            s.checkpointTotal = d.checkpoints != null && d.checkpoints.Count > 0 ? d.checkpoints.Count : PlanetTerrain.CheckpointFractions.Length; // Всего чекпоинтов.
            int done = 0; if (d.checkpoints != null) for (int i = 0; i < d.checkpoints.Count; i++) if (d.checkpoints[i]) done++; // Пройдено.
            if (done == 0 && d.lastCheckpoint >= 0) done = Mathf.Min(s.checkpointTotal, d.lastCheckpoint + 1); // Запасной вариант по lastCheckpoint.
            s.checkpoint = Mathf.Clamp(done, 0, s.checkpointTotal); // Прогресс.
            s.players = d.players != null ? d.players.Count : 0; // Игроков в сейве.
            s.savedAt = d.savedAt ?? ""; // Дата.
            s.reason = d.saveReason ?? ""; // Причина.
            return s; // Готово.
        }

        // v1.12: человекочитаемая подпись прогресса кооп-сейва для окна «Создать комнату».
        public static string DescribeSummary(SaveSummary s)
        {
            if (!s.exists) return "Кооп-сохранение не найдено — доступна только новая экспедиция"; // Нет сейва.
            string reason = s.reason == "checkpoint" ? "автосохранение на чекпоинте" : (s.reason == "timer" ? "автосохранение" : (s.reason == "tutorial" ? "обучение" : "вручную")); // Причина.
            return $"Кооп-сохранение: чекпоинт {s.checkpoint}/{s.checkpointTotal} · экспедиция {s.expedition} · {s.savedAt} · {reason} · игроков в сейве: {s.players}"; // Строка.
        }

        // Упаковывает инвентарь в список для сохранения.
        public static List<ItemSave> PackInventory(Inventory inv)
        {
            inv.Normalize(); // v0.83: сохраняем только канонические/схлопнутые стаки.
            List<ItemSave> result = new List<ItemSave>(); // Результат.
            for (int i = 0; i < Inventory.SlotCount; i++) // Основные ячейки.
            {
                ItemStack s = inv.Slots[i]; // Предмет.
                if (s == null) continue; // Пустые пропускаем.
                result.Add(new ItemSave { slot = i, id = s.Id, name = s.DisplayName, count = s.Count, maxStack = s.MaxStack, resource = s.IsResource }); // Добавляем запись.
            }
            return result; // Отдаём.
        }

        // Упаковывает быстрые слоты.
        public static List<ItemSave> PackQuick(Inventory inv)
        {
            inv.Normalize(); // v0.83: канонические стаки.
            List<ItemSave> result = new List<ItemSave>(); // Результат.
            for (int i = 0; i < Inventory.QuickCount; i++) // Быстрые слоты.
            {
                ItemStack s = inv.Quick[i]; // Предмет.
                if (s == null) continue; // Пустые пропускаем.
                result.Add(new ItemSave { slot = i, id = s.Id, name = s.DisplayName, count = s.Count, maxStack = s.MaxStack, resource = s.IsResource }); // Добавляем.
            }
            return result; // Отдаём.
        }

        // Упаковывает 5 слотов экипировки.
        public static List<ItemSave> PackEquipment(Inventory inv)
        {
            inv.Normalize(); // v0.83: канонические стаки.
            List<ItemSave> result = new List<ItemSave>(); // Результат.
            for (int i = 0; i < inv.Equipment.Length; i++) // По слотам экипировки.
            {
                ItemStack s = inv.Equipment[i]; if (s == null) continue; // Пустые пропускаем.
                result.Add(new ItemSave { slot = i, id = s.Id, name = s.DisplayName, count = s.Count, maxStack = s.MaxStack, resource = s.IsResource }); // Запись.
            }
            return result; // Готово.
        }

        // v1.12: снимок инвентаря/экипировки игрока для кооп-сейва (profileId + никнейм).
        public static PlayerSave CaptureVault(Inventory inv, CharacterProfile profile, int selectedQuick = -1)
        {
            PlayerSave ps = new PlayerSave { isHost = false, hasEquipment = true }; // Запись.
            CharacterProfile p = profile ?? CharacterProfile.Current; // Профиль.
            string pid = p != null ? p.ProfileId : ""; // Уникальный ID профиля (генерируется при необходимости).
            ps.profileId = pid ?? ""; ps.playerId = string.IsNullOrEmpty(pid) ? "guest" : pid; ps.nickname = p != null ? (p.nickname ?? "") : ""; // Идентификация.
            if (inv != null) // Инвентарь передан.
            {
                ps.selectedQuick = selectedQuick >= 0 ? Mathf.Clamp(selectedQuick, 0, Inventory.QuickCount - 1) : inv.SelectedQuick; // Выбранный быстрый слот.
                ps.slots = PackInventory(inv); ps.quick = PackQuick(inv); ps.equipment = PackEquipment(inv); // Рюкзак, быстрые слоты, экипировка.
            }
            return ps; // Готово.
        }

        // Восстанавливает 5 слотов экипировки из сохранения (сначала очищает текущие).
        public static void UnpackEquipment(Inventory inv, PlayerSave ps)
        {
            if (inv == null) return; // Нет инвентаря.
            for (int i = 0; i < inv.Equipment.Length; i++) inv.Equipment[i] = null; // Очищаем слоты.
            if (ps == null || ps.equipment == null) return; // Нечего восстанавливать.
            foreach (ItemSave s in ps.equipment) // По записям.
            {
                if (s == null || string.IsNullOrEmpty(s.id)) continue; // Защита.
                string id = ItemCatalog.NormalizeId(s.id); int slot = EquipmentRules.SlotForItem(id); // v1.38: старые слоты 0..4 → актуальные по id (рюкзак из старого слота 4 переносится в слот 1, одежда отбрасывается).
                if (slot < 0 || slot >= inv.Equipment.Length) continue; // Устаревший предмет (jacket/pants/shoes) или неизвестный id.
                inv.ForceEquip(slot, new ItemStack(id, s.name, Mathf.Max(1, s.count), Mathf.Max(1, s.maxStack), s.resource)); // Ставим предмет, если он подходит слоту.
            }
            inv.Normalize(); // v0.83: канонические itemId/лимиты стака.
        }

        // Восстанавливает инвентарь из сохранения (сначала очищает текущий).
        public static void UnpackInventory(Inventory inv, PlayerSave ps)
        {
            if (inv == null) return; // Нет инвентаря.
            for (int i = 0; i < inv.Slots.Length; i++) inv.Slots[i] = null; // Очищаем основные.
            for (int i = 0; i < inv.Quick.Length; i++) inv.Quick[i] = null; // Очищаем быстрые.
            if (ps.slots != null) foreach (ItemSave s in ps.slots) // Основные.
            {
                if (s == null || s.slot < 0 || s.slot >= inv.Slots.Length || string.IsNullOrEmpty(s.id)) continue; // Защита от мусора.
                inv.Slots[s.slot] = new ItemStack(s.id, s.name, s.count, Mathf.Max(1, s.maxStack), s.resource); // Восстанавливаем стак.
            }
            if (ps.quick != null) foreach (ItemSave s in ps.quick) // Быстрые.
            {
                if (s == null || s.slot < 0 || s.slot >= inv.Quick.Length || string.IsNullOrEmpty(s.id)) continue; // Защита.
                inv.Quick[s.slot] = new ItemStack(s.id, s.name, s.count, Mathf.Max(1, s.maxStack), s.resource); // Восстанавливаем.
            }
            inv.SelectedQuick = Mathf.Clamp(ps.selectedQuick, 0, Inventory.QuickCount - 1); // Выбранный слот.
            inv.Normalize(); // v0.83: при загрузке чиним itemId/maxStack и схлопываем разорванные неполные стаки одинаковых ресурсов.
        }

        // v1.12: полное применение сейва игрока к инвентарю (рюкзак + быстрые слоты + экипировка).
        public static void ApplyVault(Inventory inv, PlayerSave ps)
        {
            if (inv == null || ps == null) return; // Защита.
            UnpackInventory(inv, ps); // Рюкзак и быстрые слоты.
            if (ps.hasEquipment || (ps.equipment != null && ps.equipment.Count > 0)) UnpackEquipment(inv, ps); // Экипировка.
        }
    }

    /// <summary>Состояние между сценами: какую ветку сохранения грузить (одиночную или кооперативную).</summary>
    public static class GameSession
    {
        public static bool LoadOnStart; // true — после загрузки сцены применить сохранение выбранной ветки.
        public static string PendingSlot = SaveSystem.DefaultSlot; // Слот (save_solo / save_coop).
        public static SaveBranch PendingBranch = SaveBranch.Singleplayer; // v1.12: ветка сохранения.

        // Запуск новой одиночной игры (одиночная ветка; кооп-сейв не трогается).
        public static void StartNewGame()
        {
            LoadOnStart = false; // Без загрузки.
            PendingBranch = SaveBranch.Singleplayer; PendingSlot = SaveSystem.DefaultSlot; // Одиночная ветка.
            Time.timeScale = 1f; AudioListener.pause = false; // Сбрасываем паузу.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем игру.
        }

        // Продолжение одиночного сохранения (ТОЛЬКО Saves/Singleplayer/save_solo.json).
        public static void ContinueGame(string slot = SaveSystem.DefaultSlot)
        {
            if (!SaveSystem.HasSave(SaveBranch.Singleplayer) && slot == SaveSystem.DefaultSlot) return; // Соло-сейва нет — кнопка неактивна.
            LoadOnStart = true; // После старта применить сейв.
            PendingBranch = SaveBranch.Singleplayer; PendingSlot = slot; // Одиночная ветка/слот.
            Time.timeScale = 1f; AudioListener.pause = false; // Сбрасываем паузу.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем игру.
        }

        // v0.32: загрузка игровой сцены в кооперативе (клиенты и перезапуск) — чистый мир без локального сейва.
        public static void StartCoopGame()
        {
            LoadOnStart = false; // Сетевую экспедицию начинаем с чистого мира, без локального сохранения.
            PendingBranch = SaveBranch.Multiplayer; PendingSlot = SaveSystem.CoopSlot; // Кооперативная ветка.
            Time.timeScale = 1f; AudioListener.pause = false; // Сбрасываем паузу.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем игру.
        }

        // v1.41: подготовка новой кооп-экспедиции хоста без локальной загрузки сцены (саму сцену грузит NetworkManager.SceneManager.LoadScene для всех).
        public static void PrepareNewCoopGame()
        {
            SaveSystem.Delete(SaveBranch.Multiplayer); // Чистый кооп-сейв (save_solo.json остаётся нетронутым).
            LoadOnStart = false; PendingBranch = SaveBranch.Multiplayer; PendingSlot = SaveSystem.CoopSlot; Time.timeScale = 1f; AudioListener.pause = false; // Флаги.
        }

        // v1.12: новая кооп-экспедиция хоста — удаляет ТОЛЬКО save_coop.json (одиночный сейв не трогается) и грузит чистый мир.
        public static void StartNewCoopGame()
        {
            PrepareNewCoopGame(); // Флаги/чистый кооп-сейв.
            SceneManager.LoadScene("LunarVan_Prototype"); // Локальная загрузка (соло/фолбэк); в сетевом коопе используется NetworkManager.SceneManager.LoadScene.
        }

        // v1.41: подготовка продолжения кооп-экспедиции хоста без локальной загрузки сцены.
        public static void PrepareContinueCoopGame()
        {
            if (!SaveSystem.HasSave(SaveBranch.Multiplayer)) { PrepareNewCoopGame(); return; } // Нет сейва — стартуем чистую.
            LoadOnStart = true; PendingBranch = SaveBranch.Multiplayer; PendingSlot = SaveSystem.CoopSlot; Time.timeScale = 1f; AudioListener.pause = false; // Флаги.
        }

        // v1.12: продолжение кооп-экспедиции хоста из Saves/Multiplayer/save_coop.json (если файла нет — новая кооп-экспедиция).
        public static void ContinueCoopGame()
        {
            PrepareContinueCoopGame(); // Флаги/ветка.
            SceneManager.LoadScene("LunarVan_Prototype"); // Локальная загрузка (хост применит save_coop.json).
        }

        // v1.41: подготовка клиента к перезагрузке сцены через NetworkManager.SceneManager (без локального SceneManager.LoadScene — иначе рассинхрон).
        public static void PrepareClientCoopRestart()
        {
            LoadOnStart = false; PendingBranch = SaveBranch.Multiplayer; PendingSlot = SaveSystem.CoopSlot; Time.timeScale = 1f; AudioListener.pause = false; // Клиент не грузит локальный сейв.
        }

        // v0.53: «Начать заново» — сбрасывает прогресс ТЕКУЩЕЙ ветки (соло или кооп-хост), не затрагивая вторую.
        public static void ResetProgressForRestart()
        {
            // v1.41: ориентируемся на факт активной сетевой сессии (IsListening), а не только на Role — иначе хост мог случайно уйти в одиночную ветку.
            bool coopHost = (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening) || (CoopNetwork.IsCoopActive && CoopNetwork.IsHost);
            LoadOnStart = false; // Новый мир, без применения сохранения.
            PendingBranch = coopHost ? SaveBranch.Multiplayer : SaveBranch.Singleplayer; // Ветка текущего режима.
            PendingSlot = coopHost ? SaveSystem.CoopSlot : SaveSystem.DefaultSlot; // Слот ветки.
            Time.timeScale = 1f; AudioListener.pause = false; // Снимаем паузу.
            SaveSystem.Delete(PendingBranch); // Сбрасываем сохранение только текущей ветки (кооп-рестарт не удаляет одиночку и наоборот).
        }

        // Перезапуск одиночной экспедиции с самого начала (кнопка «Начать заново» в меню паузы).
        public static void RestartExpedition()
        {
            ResetProgressForRestart(); // Сброс текущей ветки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Перезагрузка игровой сцены с начала.
        }

        // Выход в главное меню.
        public static void GoToMainMenu()
        {
            Time.timeScale = 1f; AudioListener.pause = false; // Снимаем паузу.
            CoopNetwork.Shutdown(); // v0.32: корректно закрываем кооп-сессию (сервер/клиент/префабы).
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Показываем курсор.
            SceneManager.LoadScene("MainMenu"); // Главное меню.
        }
    }
}
