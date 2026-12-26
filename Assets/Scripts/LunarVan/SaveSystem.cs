using System; // Serializable, DateTime.
using System.Collections.Generic; // List.
using System.IO; // File, Directory, Path.
using UnityEngine; // JsonUtility, Application, SceneManager.
using UnityEngine.SceneManagement; // SceneManager.

namespace LunarVan // Пространство имён игры.
{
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

    /// <summary>Снимок одного игрока: позиция, состояние, инвентарь. В мультиплеере таких записей будет по одной на каждого игрока.</summary>
    [Serializable]
    public class PlayerSave
    {
        public string playerId = "host"; // ID игрока (позже — SteamID/сетевой ID).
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
        public List<ItemSave> equipment = new List<ItemSave>(); // 5 слотов экипировки (slot 0..4).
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

    /// <summary>Полное сохранение хоста.</summary>
    [Serializable]
    public class SaveData
    {
        public int version = 3; // Версия формата (v0.19: автосохранение, обучение, подсказки, буря, почтоматы).
        public string savedAt = ""; // Дата сохранения (для меню).
        public string saveReason = ""; // Причина сохранения: timer / checkpoint / manual / tutorial (v0.19).
        public bool isAutoSave; // Автосохранение (v0.19).
        public int seed; // Сид текущей планеты.
        public int expeditionIndex = 1; // Номер экспедиции.
        public List<PlayerSave> players = new List<PlayerSave>(); // Все игроки (в одиночной игре — один хост; задел под мультиплеер).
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

    /// <summary>Локальное сохранение и загрузка JSON. В мультиплеере файл пишет только хост.</summary>
    public static class SaveSystem
    {
        public const string DefaultSlot = "slot1"; // Основной слот.

        // Папка сохранений: Application.persistentDataPath/saves.
        public static string SavesFolder => Path.Combine(Application.persistentDataPath, "saves"); // Путь к папке.

        // Полный путь к файлу слота.
        public static string SlotPath(string slot = DefaultSlot) => Path.Combine(SavesFolder, slot + ".json"); // .../saves/slot1.json.

        // Есть ли сохранение.
        public static bool HasSave(string slot = DefaultSlot) => File.Exists(SlotPath(slot)); // Проверяем файл.

        // v0.53: удаляет файл сохранения слота (используется кнопкой «Начать заново» для сброса прогресса текущей сессии).
        public static bool Delete(string slot = DefaultSlot)
        {
            try
            {
                string path = SlotPath(slot); bool removed = false; // Путь и флаг.
                if (File.Exists(path)) { File.Delete(path); removed = true; } // Основной файл.
                string bak = path + ".bak"; if (File.Exists(bak)) { File.Delete(bak); removed = true; } // Резервная копия.
                string tmp = path + ".tmp"; if (File.Exists(tmp)) { File.Delete(tmp); removed = true; } // Временный файл.
                return removed; // Готово.
            }
            catch (Exception e) { Debug.LogWarning("[LunarVan] Не удалось удалить сохранение: " + e.Message); return false; } // Ошибка диска.
        }

        // Сохраняет данные атомарно: сначала во временный файл, затем заменяем основной.
        public static bool Save(SaveData data, string slot = DefaultSlot)
        {
            try
            {
                Directory.CreateDirectory(SavesFolder); // Создаём папку, если её нет.
                data.savedAt = DateTime.Now.ToString("dd.MM.yyyy HH:mm"); // Ставим дату.
                string json = JsonUtility.ToJson(data, true); // Красивый JSON.
                string path = SlotPath(slot); // Основной путь.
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

        // Пытается загрузить сохранение; при ошибке возвращает false.
        public static bool TryLoad(out SaveData data, string slot = DefaultSlot)
        {
            data = null; // По умолчанию пусто.
            try
            {
                string path = SlotPath(slot); // Путь.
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

        // Упаковывает инвентарь в список для сохранения.
        public static List<ItemSave> PackInventory(Inventory inv)
        {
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
            List<ItemSave> result = new List<ItemSave>(); // Результат.
            for (int i = 0; i < inv.Equipment.Length; i++) // По слотам экипировки.
            {
                ItemStack s = inv.Equipment[i]; if (s == null) continue; // Пустые пропускаем.
                result.Add(new ItemSave { slot = i, id = s.Id, name = s.DisplayName, count = s.Count, maxStack = s.MaxStack, resource = s.IsResource }); // Запись.
            }
            return result; // Готово.
        }

        // Восстанавливает 5 слотов экипировки из сохранения (сначала очищает текущие).
        public static void UnpackEquipment(Inventory inv, PlayerSave ps)
        {
            for (int i = 0; i < inv.Equipment.Length; i++) inv.Equipment[i] = null; // Очищаем слоты.
            if (ps == null || ps.equipment == null) return; // Нечего восстанавливать.
            foreach (ItemSave s in ps.equipment) // По записям.
            {
                if (s == null || s.slot < 0 || s.slot >= inv.Equipment.Length || string.IsNullOrEmpty(s.id)) continue; // Защита.
                inv.ForceEquip(s.slot, new ItemStack(s.id, s.name, Mathf.Max(1, s.count), Mathf.Max(1, s.maxStack), s.resource)); // Ставим предмет, если он подходит слоту.
            }
        }

        // Восстанавливает инвентарь из сохранения (сначала очищает текущий).
        public static void UnpackInventory(Inventory inv, PlayerSave ps)
        {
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
        }
    }

    /// <summary>Состояние между сценами: новую игру начинаем или продолжаем сохранение.</summary>
    public static class GameSession
    {
        public static bool LoadOnStart; // true — после загрузки сцены применить сохранение.
        public static string PendingSlot = SaveSystem.DefaultSlot; // Какой слот грузить.

        // Запуск новой одиночной игры.
        public static void StartNewGame()
        {
            LoadOnStart = false; // Без загрузки.
            Time.timeScale = 1f; // Сбрасываем паузу.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем игру.
        }

        // Продолжение последнего сохранения.
        public static void ContinueGame(string slot = SaveSystem.DefaultSlot)
        {
            LoadOnStart = true; // После старта применить сейв.
            PendingSlot = slot; // Слот.
            Time.timeScale = 1f; // Сбрасываем паузу.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем игру.
        }

        // v0.32: загрузка игровой сцены в кооперативе (хост после StartHost/кнопки «Начать экспедицию», клиент по команде хоста).
        public static void StartCoopGame()
        {
            LoadOnStart = false; // Сетевую экспедицию начинаем с чистого мира, без локального сохранения.
            Time.timeScale = 1f; // Сбрасываем паузу.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем игру.
        }

        // v0.53: «Начать заново» — сбрасывает прогресс текущей сессии (флаги загрузки, текущий сейв) и перезагружает игровую сцену с начала.
        public static void ResetProgressForRestart()
        {
            LoadOnStart = false; // Новый мир, без применения сохранения.
            PendingSlot = SaveSystem.DefaultSlot; // Основной слот.
            Time.timeScale = 1f; // Снимаем паузу.
            SaveSystem.Delete(SaveSystem.DefaultSlot); // Сбрасываем текущее сохранение экспедиции.
        }

        // Перезапуск одиночной экспедиции с самого начала (кнопка «Начать заново» в меню паузы).
        public static void RestartExpedition()
        {
            ResetProgressForRestart(); // Сброс текущей сессии.
            SceneManager.LoadScene("LunarVan_Prototype"); // Перезагрузка игровой сцены с начала.
        }

        // Выход в главное меню.
        public static void GoToMainMenu()
        {
            Time.timeScale = 1f; // Снимаем паузу.
            CoopNetwork.Shutdown(); // v0.32: корректно закрываем кооп-сессию (сервер/клиент/префабы).
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Показываем курсор.
            SceneManager.LoadScene("MainMenu"); // Главное меню.
        }
    }
}
