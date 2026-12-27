using System.Collections.Generic; // List.
using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Keyboard (Esc).

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Система крафта: загружает ScriptableObject-рецепты из Resources/Prototype/Recipes, открывает окно верстака,
    /// проверяет и списывает ресурсы из инвентаря, проигрывает звук и анимацию сборки и выдаёт готовый предмет.
    /// </summary>
    public class CraftingSystem : MonoBehaviour
    {
        // --- Публичное состояние (для UI, игрока и тестов) ---
        public Inventory Inventory { get; private set; } // Инвентарь игрока.
        public IReadOnlyList<CraftingRecipe> Recipes => _recipes; // Все рецепты (отсортированы: компоненты, затем снаряжение).
        public CraftingRecipe Selected { get; private set; } // Выбранный в каталоге рецепт.
        public CraftingRecipe ActiveRecipe { get; private set; } // Рецепт, который собирается прямо сейчас (или null).
        public bool IsOpen => _panel != null && _panel.IsOpen; // Открыто ли окно крафта.
        public bool CraftingInProgress => _crafting; // Идёт ли анимация сборки.
        public float Progress01 => _crafting && _craftDuration > 0f ? Mathf.Clamp01(_craftTimer / _craftDuration) : 0f; // Прогресс сборки 0..1.
        public CraftingRecipe LastCrafted { get; private set; } // Последний успешно скрафченный предмет.
        public int CraftedCount { get; private set; } // Сколько предметов скрафчено за игру.
        public float CraftDuration => _craftDuration; // Длительность сборки, сек.
        public static int EscConsumedFrame = -1; // Кадр, в котором Esc был обработан окном крафта (чтобы пауза не открылась тем же нажатием).

        readonly List<CraftingRecipe> _recipes = new List<CraftingRecipe>(); // Загруженные рецепты.
        readonly Dictionary<string, CraftingRecipe> _recipeById = new Dictionary<string, CraftingRecipe>(); // v0.48: быстрый поиск рецепта по id (для правил разбора).
        readonly List<SalvageOutput> _lastSalvageOutputs = new List<SalvageOutput>(); // v0.48: материалы последнего разбора.
        CraftingPanel _panel; // Модальное окно.
        WorldBootstrap _world; // Мир (для тостов и UI).
        VanRig _van; // Броневик (верстак, звук).
        AudioSource _audio; // Источник звука сборки на верстаке.
        AudioClip _craftClip; // Реальный CC0-клип «сборка + подтверждение» из AudioLibrary.
        AudioClip _salvageClip; // v0.48: механический клип разбора (тяжёлый механизм, группа SFX).
        bool _crafting; // Идёт сборка.
        float _craftTimer, _craftDuration = 0.9f; // Таймер и длительность.
        int _openedFrame = -1; // Кадр открытия (чтобы E в том же кадре не закрыло окно).
        bool _dirty; // Нужно ли перерисовать окно.

        // v0.48: публичное состояние вкладки «Разбор» (для UI, игрока и тестов).
        public string SelectedSalvageId { get; private set; } // Выбранный в списке разбора предмет.
        public int SalvagedCount { get; private set; } // Сколько предметов разобрано за игру.
        public int SalvageSoundCount { get; private set; } // Сколько раз проигран механический звук разбора.
        public string LastSalvagedId { get; private set; } // Последний разобранный предмет.
        public IReadOnlyList<SalvageOutput> LastSalvageOutputs => _lastSalvageOutputs; // Материалы последнего разбора.
        public int ScrapSalvageCounter => _scrapSalvageCounter; // Счётчик цикла переработки металлолома.
        int _scrapSalvageCounter; // Сколько единиц металлолома уже переработано (цикл сплав → проводка → пыль).

        // Инициализация: вызывается из WorldBootstrap после создания UI и фургона (и заново после перелёта).
        public void Initialize(WorldBootstrap world, Inventory inventory, GameUI ui, VanRig van)
        {
            _world = world; Inventory = inventory; _van = van; // Ссылки.
            LoadRecipes(); // ScriptableObject-рецепты из Resources.
            if (ui != null) // Создаём окно под Canvas UI.
            {
                GameObject go = new GameObject("CraftingUI"); // Объект окна.
                go.transform.SetParent(ui.transform, false); // Дочерний UI (чтобы жил вместе с ним).
                _panel = go.AddComponent<CraftingPanel>(); // Компонент окна.
                _panel.Build(this); // Строим интерфейс.
                ui.Crafting = _panel; // GameUI видит состояние окна (CraftOpen) и закрывает его при перелёте.
            }
            // Звук сборки: источник на верстаке (движется вместе с фургоном).
            if (_van != null && _van.WorkbenchTransform != null) // Есть верстак.
            {
                GameObject audioGo = new GameObject("WorkbenchAudio"); // Объект звука.
                audioGo.transform.SetParent(_van.WorkbenchTransform, false); // На верстак.
                _audio = audioGo.AddComponent<AudioSource>(); // Источник.
                _audio.playOnAwake = false; _audio.loop = false; _audio.spatialBlend = 0f; _audio.volume = 1f; // Двухмерный, слышен в салоне.
                AudioManager.Route(_audio, AudioChannel.Sfx); // Группа SFX (верстак/сборка).
                _craftClip = Sfx.GetOne(SfxId.CraftAssembly); // Реальный CC0-клип сборки из AudioLibrary.
                _audio.clip = _craftClip; // Клип по умолчанию.
                _salvageClip = Sfx.GetOne(SfxId.FrontShutter); // v0.48: механический звук разбора (тяжёлый привод/механизм), тот же SFX-канал.
                if (_salvageClip == null) _salvageClip = _craftClip; // Запасной клип, если механический не назначен.
                Debug.Log($"[LunarVan] Верстак: звук разбора = {(_salvageClip != null ? _salvageClip.name : "нет")}, группа = {(_audio.outputAudioMixerGroup != null ? _audio.outputAudioMixerGroup.name : "нет")}"); // Лог.
            }
            if (_recipes.Count > 0) Selected = _recipes[0]; // По умолчанию выбран первый рецепт (компонент).
        }

        // Загружает все CraftingRecipe из Resources/Prototype/Recipes; если ассетов нет — создаёт встроенный набор-заглушку.
        void LoadRecipes()
        {
            _recipes.Clear(); // Чистим.
            CraftingRecipe[] loaded = Resources.LoadAll<CraftingRecipe>("Prototype/Recipes"); // Все ассеты-рецепты.
            if (loaded != null) for (int i = 0; i < loaded.Length; i++) if (loaded[i] != null) _recipes.Add(loaded[i]); // Собираем.
            if (_recipes.Count == 0) // Ассеты ещё не созданы (например, запуск без редакторной подготовки).
            {
                Debug.LogWarning("[LunarVan] Рецепты не найдены в Resources/Prototype/Recipes — создаю встроенный набор."); // Предупреждение.
                CreateRuntimeFallbackRecipes(); // Резервный набор.
            }
            _recipes.Sort((a, b) => { int t = a.tier.CompareTo(b.tier); return t != 0 ? t : a.sortOrder.CompareTo(b.sortOrder); }); // Сортировка: компоненты → снаряжение.
            _recipeById.Clear(); for (int i = 0; i < _recipes.Count; i++) if (_recipes[i] != null && !string.IsNullOrEmpty(_recipes[i].recipeId)) _recipeById[_recipes[i].recipeId] = _recipes[i]; // v0.48: карта id → рецепт.
        }

        // Резервные рецепты в памяти (если ассеты не собраны); совпадают с редакторным набором.
        void CreateRuntimeFallbackRecipes()
        {
            CraftIngredient I(string id, string name, int count) => new CraftIngredient { id = id, displayName = name, count = count }; // Хелпер.
            CraftingRecipe M(string id, string name, string desc, RecipeTier tier, string icon, int maxStack, bool res, int order, params CraftIngredient[] ings) // Создание в памяти.
            {
                CraftingRecipe r = ScriptableObject.CreateInstance<CraftingRecipe>(); // Экземпляр.
                r.Configure(id, name, desc, tier, icon, 1, maxStack, res, ings); r.sortOrder = order; r.name = id; // Поля.
                return r; // Готово.
            }
            _recipes.Add(M("alloy", "Очищенный сплав", "Пластичный лунный сплав для корпусов, крепежа и снаряжения.", RecipeTier.Component, "alloy", 50, true, 10, I("metal_scrap", "Металлолом", 3), I("crystal", "Кристалл", 1)));
            _recipes.Add(M("energy_cell", "Энергоячейка", "Компактный источник питания для приборов, маяков и батарей.", RecipeTier.Component, "energy_cell", 50, true, 20, I("crystal", "Кристалл", 2), I("electronics", "Электроника", 1)));
            _recipes.Add(M("sealant", "Герметик", "Быстротвердеющая смесь для ремонта и защиты от радиации.", RecipeTier.Component, "sealant", 50, true, 30, I("ice", "Лёд", 2), I("polymer", "Полимеры", 1)));
            _recipes.Add(M("repair_kit", "Ремкомплект для броневика", "Полевой ремонт брони и ходовой: экономит время в долгой дороге.", RecipeTier.Equipment, "repair_kit", 50, false, 40, I("alloy", "Очищенный сплав", 2), I("sealant", "Герметик", 1), I("metal_scrap", "Металлолом", 2)));
            _recipes.Add(M("rad_filter", "Фильтр от радиации", "Сменный фильтр вентиляции: нейтрализует радиацию в бурю, расходуя ресурс.", RecipeTier.Equipment, "rad_filter", 50, false, 50, I("alloy", "Очищенный сплав", 1), I("sealant", "Герметик", 1), I("electronics", "Электроника", 1), I("ice", "Лёд", 1)));
            _recipes.Add(M("power_battery", "Усиленный аккумулятор", "Ёмкая батарея для приборов и орбитального модуля в долгой экспедиции.", RecipeTier.Equipment, "power_battery", 50, false, 60, I("energy_cell", "Энергоячейка", 2), I("alloy", "Очищенный сплав", 1), I("crystal", "Кристалл", 2)));
            _recipes.Add(M("beacon", "Сигнальный маячок", "Радиомаяк для отметки стоянок и подачи сигнала бедствия.", RecipeTier.Equipment, "beacon", 50, false, 70, I("energy_cell", "Энергоячейка", 1), I("electronics", "Электроника", 1), I("alloy", "Очищенный сплав", 1)));
            _recipes.Add(M("oxygen_tank", "Улучшенный баллон кислорода", "Большой запас дыхательной смеси для длительных выходов без фургона.", RecipeTier.Equipment, "oxygen_tank", 1, false, 80, I("alloy", "Очищенный сплав", 2), I("sealant", "Герметик", 2), I("ice", "Лёд", 1)));
            _recipes.Add(M("laser_cutter", "Ручной лазерный резак", "Стартовый инструмент добычи кристаллов: удерживайте ЛКМ на жиле — резак плавит кристалл, откалывая осколки.", RecipeTier.Equipment, "laser_cutter", 1, false, 90, I("metal_scrap", "Металлолом", 2)));
            _recipes.Add(M("reinforced_cutter", "Усиленный лазерный резак", "Режет кристаллические жилы в 2 раза быстрее и выбивает в 2 раза больше осколков с одной жилы.", RecipeTier.Equipment, "reinforced_cutter", 1, false, 100, I("alloy", "Очищенный сплав", 1), I("crystal", "Кристалл", 1), I("energy_cell", "Энергоячейка", 1)));
            _recipes.Add(M("minidrill", "Переносная мини-буровая установка", "Автономный бур: установите по E перед кристаллической жилой — он сам вгрызается в кристалл, пока не выработает жилу или заряд.", RecipeTier.Equipment, "minidrill", 1, false, 110, I("alloy", "Очищенный сплав", 2), I("energy_cell", "Энергоячейка", 2), I("crystal", "Кристалл", 1)));
        }

        // Рецепты одного уровня в порядке сортировки (для каталога).
        public List<CraftingRecipe> RecipesOfTier(RecipeTier tier)
        {
            List<CraftingRecipe> list = new List<CraftingRecipe>(); // Результат.
            for (int i = 0; i < _recipes.Count; i++) if (_recipes[i].tier == tier) list.Add(_recipes[i]); // Фильтр по уровню.
            return list; // Готово.
        }

        // Сколько рецептов можно скрафтить прямо сейчас (хватает ресурсов).
        public int CountAffordable()
        {
            if (Inventory == null) return 0; // Нет инвентаря.
            int n = 0; // Счётчик.
            for (int i = 0; i < _recipes.Count; i++) if (Inventory.CanAfford(_recipes[i])) n++; // Проверяем каждый.
            return n; // Итого.
        }

        // Открывает окно верстака: освобождает курсор, блокирует обзор/движение игрока (PlayerRig видит UI.CraftOpen).
        public void Open()
        {
            if (_panel == null || IsOpen) return; // Не построено/уже открыто.
            if (_world != null && _world.UI != null) // Если открыт рюкзак/записка/карта — закрываем их.
            {
                if (_world.UI.InventoryOpen) _world.UI.SetInventoryOpen(false); // Рюкзак.
                if (_world.UI.NoteOpen) _world.UI.CloseNote(); // Записка.
                if (_world.UI.MapOpen) _world.UI.CloseMap(); // Карта.
            }
            _openedFrame = Time.frameCount; // Запоминаем кадр открытия.
            PauseMenu.EnsureRealtimePlayback(); // v1.14: верстак — оверлей поверх живого мира; в коопе никогда не ставит Time.timeScale=0 и не глушит звуки.
            Sfx.PlayUi(SfxId.CraftOpen, 0.5f); // Мягкий звук открытия терминала (локально, группа SFX).
            _panel.Show(); // Показываем окно и обновляем данные.
            GameUI.ApplyCursorState(true); // v0.41: курсор свободен для кликов по рецептам.
            _dirty = false; // Окно уже свежее.
        }

        // Закрывает окно верстака и возвращает захват курсора (управление камерой снова у игрока).
        public void Close()
        {
            if (_panel == null || !IsOpen) return; // Не открыто.
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) EscConsumedFrame = Time.frameCount; // Esc обработан здесь — пауза не откроется.
            Sfx.PlayUi(SfxId.CraftClose, 0.45f); // Звук закрытия терминала.
            _panel.Hide(); // Прячем окно.
            if (!GameUI.IsAnyUIOpen) GameUI.ApplyCursorState(false); // v0.41: захватываем курсор только если не открыт другой UI.
            if (_world != null && _world.UI != null) // Освежаем HUD и рюкзак.
            {
                _world.UI.RefreshHotbar(); // Быстрые слоты.
                _world.UI.RefreshInventoryUI(); // Рюкзак (если откроют — данные свежие).
            }
            _dirty = false; // Перерисовывать скрытое окно не нужно.
        }

        // Принудительно закрывает окно без возврата курсора (перелёт/смена экспедиции).
        public void ForceClose()
        {
            if (_panel != null) _panel.Hide(); // Просто скрываем.
            _dirty = false; // Сброс.
        }

        // Выбирает рецепт в каталоге (вызывается кликом по карточке или тестом).
        public void Select(CraftingRecipe recipe)
        {
            if (recipe == null) return; // Защита.
            Selected = recipe; // Запоминаем.
            _dirty = true; // Перерисовать.
            if (_panel != null && IsOpen) { _dirty = false; _panel.RefreshUI(); } // Сразу обновляем открытое окно.
        }

        // Запускает сборку выбранного рецепта (кнопка «СКРАФТИТЬ»).
        public bool StartCraftSelected()
        {
            Sfx.PlayUi(SfxId.UiClick, 0.5f); // Щелчок кнопки «Скрафтить».
            if (Selected == null) { if (_world != null && _world.UI != null) _world.UI.Toast("Выберите рецепт в каталоге"); return false; } // Нет рецепта.
            return StartCraft(Selected); // Собираем.
        }

        // Проверяет ресурсы и место, списывает ингредиенты, запускает звук/анимацию; результат выдаётся по завершении сборки.
        public bool StartCraft(CraftingRecipe recipe)
        {
            if (recipe == null || Inventory == null) return false; // Защита.
            if (_crafting) { if (_world != null && _world.UI != null) _world.UI.Toast("Верстак уже собирает предмет — подождите"); return false; } // Уже идёт сборка.
            if (!Inventory.CanAfford(recipe)) // Не хватает ресурсов.
            {
                if (_world != null && _world.UI != null) _world.UI.Toast($"Не хватает ресурсов для «{recipe.displayName}»"); // Сообщение.
                _dirty = true; return false; // Отказ.
            }
            if (!Inventory.HasSpaceFor(recipe.recipeId, recipe.resultCount, recipe.resultMaxStack)) // Нет места в рюкзаке.
            {
                if (_world != null && _world.UI != null) _world.UI.Toast("Рюкзак полон — освободите место для результата"); // Сообщение.
                _dirty = true; return false; // Отказ.
            }
            for (int i = 0; i < recipe.ingredients.Length; i++) // Списываем ингредиенты.
            {
                CraftIngredient ing = recipe.ingredients[i]; // Ингредиент.
                if (!Inventory.Remove(ing.id, ing.count)) { Debug.LogError("[LunarVan] Крафт: не удалось списать " + ing.id); return false; } // Списываем (должно хватить — проверено выше).
            }
            _crafting = true; _craftTimer = 0f; _craftDuration = 0.9f; ActiveRecipe = recipe; // Запускаем сборку на 0.9 с.
            if (_van != null) _van.SetWorkbenchCrafting(true); // Анимация верстака (свечение/искры на панели).
            if (_audio != null && _craftClip != null) { _audio.pitch = 1f; _audio.volume = 1f; _audio.PlayOneShot(_craftClip); } // Звук сборки (громкость — группа SFX микшера).
            Selected = recipe; // Выбранный = собираемый.
            _dirty = true; // Обновить окно.
            if (_world != null && _world.UI != null) _world.UI.RefreshHotbar(); // Индикаторы HUD.
            return true; // Успешно запущено.
        }

        // Завершение сборки: добавляет готовый предмет в инвентарь и сообщает игроку.
        void FinishCraft()
        {
            CraftingRecipe r = ActiveRecipe; // Что собирали.
            _crafting = false; ActiveRecipe = null; _craftTimer = 0f; _craftDuration = 0.9f; // Сброс состояния.
            if (_van != null) _van.SetWorkbenchCrafting(false); // Выключаем анимацию верстака.
            if (r == null) return; // Защита.
            int left = Inventory.Add(r.recipeId, r.displayName, r.resultCount, r.resultMaxStack, r.resultIsResource); // Кладём результат.
            if (left < r.resultCount) // Что-то поместилось.
            {
                int added = r.resultCount - left; // Сколько добавили.
                LastCrafted = r; CraftedCount += added; // Запоминаем.
                if (_world != null && _world.UI != null) _world.UI.Toast($"Скрафчено: {r.displayName} ×{added}" + (left > 0 ? $" (не поместилось {left})" : ""), 3.5f); // Сообщение.
            }
            if (_world != null && _world.UI != null) { _world.UI.RefreshHotbar(); _world.UI.RefreshInventoryUI(); } // Обновляем HUD/рюкзак.
            _dirty = true; // Перерисовать окно (если открыто).
        }

        // =====================================================================================
        // v0.48: вкладка «Разбор» — утилизация скрафченных предметов, расходников и техно-хлама
        // =====================================================================================
        // Все доступные для разбора предметы из инвентаря (основные + быстрые слоты), включая заблокированные (с причиной).
        public List<SalvageEntry> BuildSalvageEntries()
        {
            List<SalvageEntry> list = new List<SalvageEntry>(); // Результат.
            if (Inventory == null) return list; // Нет инвентаря.
            Dictionary<string, int> counts = new Dictionary<string, int>(); Dictionary<string, string> names = new Dictionary<string, string>(); // id → количество/название.
            for (int i = 0; i < Inventory.SlotCount; i++) { ItemStack s = Inventory.Slots[i]; if (s == null || s.Count <= 0) continue; counts[s.Id] = (counts.TryGetValue(s.Id, out int c) ? c : 0) + s.Count; names[s.Id] = s.DisplayName; } // Рюкзак.
            for (int i = 0; i < Inventory.QuickCount; i++) { ItemStack s = Inventory.Quick[i]; if (s == null || s.Count <= 0) continue; counts[s.Id] = (counts.TryGetValue(s.Id, out int c2) ? c2 : 0) + s.Count; names[s.Id] = s.DisplayName; } // Быстрые слоты.
            foreach (KeyValuePair<string, int> kv in counts) // По видам предметов.
            {
                SalvageEntry e = SalvageRules.Build(kv.Key, names.TryGetValue(kv.Key, out string nm) ? nm : null, kv.Value, _recipeById, _scrapSalvageCounter); // Правило разбора.
                if (e != null) list.Add(e); // Добавляем (blocked тоже показываем с причиной).
            }
            list.Sort((a, b) => { int o = a.Order.CompareTo(b.Order); return o != 0 ? o : string.CompareOrdinal(a.Id, b.Id); }); // Детерминированный порядок: техно-хлам → крафт → заблокированные.
            return list; // Готово.
        }

        // Держит выбранный для разбора предмет актуальным (если его разобрали/он закончился — выбирает следующий доступный).
        public void EnsureSalvageSelection(List<SalvageEntry> entries)
        {
            if (entries == null) entries = BuildSalvageEntries(); // Список.
            for (int i = 0; i < entries.Count; i++) if (entries[i].Id == SelectedSalvageId) return; // Текущий выбор ещё в списке.
            SalvageEntry pick = null; for (int i = 0; i < entries.Count; i++) if (!entries[i].Blocked) { pick = entries[i]; break; } // Первый доступный.
            if (pick == null && entries.Count > 0) pick = entries[0]; // Иначе первый заблокированный (с причиной).
            SelectedSalvageId = pick != null ? pick.Id : null; // Запоминаем.
        }

        // Выбирает предмет в списке разбора (клик по карточке или тест).
        public void SelectSalvage(string id)
        {
            if (string.IsNullOrEmpty(id)) return; // Защита.
            SelectedSalvageId = id; _dirty = true; // Запоминаем.
            if (_panel != null && IsOpen) { _dirty = false; _panel.RefreshUI(); } // Сразу обновляем окно.
        }

        // Проверяет, можно ли разобрать выбранный предмет; reason — причина отказа для UI/тоста.
        public bool CanSalvageSelected(out string reason)
        {
            reason = ""; // По умолчанию можно.
            if (Inventory == null) { reason = "Нет инвентаря"; return false; } // Защита.
            List<SalvageEntry> entries = BuildSalvageEntries(); EnsureSalvageSelection(entries); // Актуальный список/выбор.
            SalvageEntry e = null; for (int i = 0; i < entries.Count; i++) if (entries[i].Id == SelectedSalvageId) { e = entries[i]; break; } // Выбранный.
            if (e == null) { reason = "Предмет не выбран"; return false; } // Нет выбора.
            if (e.Blocked) { reason = e.BlockReason; return false; } // Критически важный/стартовый предмет.
            if (_crafting) { reason = "Верстак занят сборкой — дождитесь окончания"; return false; } // Идёт сборка.
            if (e.Outputs == null || e.Outputs.Count == 0) { reason = "Нет материалов для возврата"; return false; } // Нечего вернуть.
            if (!CanReceiveSalvageOutputs(Inventory, e.Id, e.Outputs)) { reason = "В рюкзаке нет места под материалы разбора"; return false; } // Нет места.
            return true; // Можно разобрать.
        }

        // Разбирает выбранный предмет: удаляет 1 шт., возвращает 50–70% базовых материалов, играет механический звук (SFX).
        public bool SalvageSelected()
        {
            Sfx.PlayUi(SfxId.UiClick, 0.5f); // Щелчок кнопки «Разобрать».
            if (Inventory == null) return false; // Защита.
            List<SalvageEntry> entries = BuildSalvageEntries(); EnsureSalvageSelection(entries); // Актуальный список.
            SalvageEntry e = null; for (int i = 0; i < entries.Count; i++) if (entries[i].Id == SelectedSalvageId) { e = entries[i]; break; } // Выбранный.
            if (e == null) { Toast("Выберите предмет в списке разбора"); return false; } // Нет выбора.
            if (e.Blocked) { Toast("Нельзя разобрать: " + e.BlockReason); RefreshOpenPanel(); return false; } // Запрет (стартовый резак/скафандр и т.п.).
            if (_crafting) { Toast("Верстак занят сборкой — дождитесь окончания"); return false; } // Занято.
            if (e.Outputs == null || e.Outputs.Count == 0) return false; // Нечего вернуть.
            if (Inventory.Count(e.Id) <= 0) { Toast("Предмета больше нет в инвентаре"); RefreshOpenPanel(); return false; } // Уже нет.
            if (!CanReceiveSalvageOutputs(Inventory, e.Id, e.Outputs)) { Toast("В рюкзаке нет места под материалы разбора"); RefreshOpenPanel(); return false; } // Нет места.
            if (!Inventory.Remove(e.Id, 1)) return false; // Удаляем 1 предмет.
            List<SalvageOutput> granted = new List<SalvageOutput>(); // Что реально вернули.
            for (int i = 0; i < e.Outputs.Count; i++) // Выдаём материалы.
            {
                SalvageOutput o = e.Outputs[i]; int maxStack = SalvageRules.MaxStackOf(o.Id, _recipeById); // Стак материала.
                int left = Inventory.Add(o.Id, o.Name, o.Count, maxStack, true); int added = o.Count - Mathf.Max(0, left); // Кладём в рюкзак.
                if (added > 0) granted.Add(new SalvageOutput { Id = o.Id, Name = o.Name, Count = added }); // Учитываем возврат.
            }
            if (e.Id == "metal_scrap") _scrapSalvageCounter++; // Сдвигаем цикл переработки металлолома (сплав → проводка → пыль).
            SalvagedCount++; LastSalvagedId = e.Id; _lastSalvageOutputs.Clear(); _lastSalvageOutputs.AddRange(granted); // Статистика.
            PlaySalvageSound(); // Механический звук разбора через группу SFX.
            EnsureSalvageSelection(null); // Если предмет закончился — выбираем следующий.
            if (_world != null && _world.UI != null) // Обновляем HUD/рюкзак и сообщаем игроку.
            {
                _world.UI.Toast($"Разобрано: {e.Name} → {FormatSalvageOutputs(granted)}", 3.5f); // Тост с возвратом.
                _world.UI.RefreshHotbar(); _world.UI.RefreshInventoryUI(); // Инвентарь/быстрые слоты.
            }
            RefreshOpenPanel(); // Перерисовываем окно верстака.
            return granted.Count > 0; // Успех (что-то вернулось).
        }

        // Проверяет, поместятся ли материалы разбора в основные слоты после удаления 1 предмета (симуляция Inventory.Add).
        bool CanReceiveSalvageOutputs(Inventory inv, string itemId, List<SalvageOutput> outputs)
        {
            if (inv == null || outputs == null || outputs.Count == 0) return true; // Нечего класть.
            inv.Normalize(); // v0.83: схлопываем разорванные стаки перед симуляцией добавления.
            int n = Inventory.SlotCount; string[] ids = new string[n]; int[] counts = new int[n]; int[] maxs = new int[n]; // Копия основных слотов.
            for (int i = 0; i < n; i++) { ItemStack s = inv.Slots[i]; if (s != null) { ids[i] = s.Id; counts[i] = s.Count; maxs[i] = s.MaxStack; } } // Копируем.
            bool removed = false; // Удаление 1 предмета идёт сначала из основных слотов (как в Inventory.Remove).
            for (int i = 0; i < n && !removed; i++) if (ids[i] == itemId && counts[i] > 0) { counts[i]--; if (counts[i] <= 0) { ids[i] = null; counts[i] = 0; } removed = true; } // Освобождаем/уменьшаем стак.
            for (int k = 0; k < outputs.Count; k++) // По материалам возврата.
            {
                SalvageOutput o = outputs[k]; int left = o.Count; int max = SalvageRules.MaxStackOf(o.Id, _recipeById); // Сколько положить.
                for (int i = 0; i < n && left > 0; i++) // Досыпаем в существующие стаки (как Inventory.Add).
                {
                    if (ids[i] != o.Id || maxs[i] <= 1 || counts[i] >= maxs[i]) continue; // Не тот/полный.
                    int can = Mathf.Min(maxs[i] - counts[i], left); counts[i] += can; left -= can; // Досыпаем.
                }
                for (int i = 0; i < n && left > 0; i++) // Новые стаки в пустые ячейки.
                {
                    if (ids[i] != null) continue; // Занято.
                    int can = Mathf.Min(max, left); ids[i] = o.Id; counts[i] = can; maxs[i] = max; left -= can; // Кладём.
                }
                if (left > 0) return false; // Не поместилось.
            }
            return true; // Всё поместится.
        }

        // Механический звук разбора: AudioSource верстака, маршрутизированный в группу SFX MainAudioMixer.
        void PlaySalvageSound()
        {
            if (_audio == null) return; // Нет источника.
            AudioClip clip = _salvageClip != null ? _salvageClip : _craftClip; if (clip == null) return; // Нет клипа.
            _audio.pitch = 0.92f + ((SalvagedCount % 3) * 0.05f); // Небольшая вариация тона механизма.
            _audio.volume = 0.95f; _audio.PlayOneShot(clip, 0.95f); // Играем в группе SFX.
            SalvageSoundCount++; // Счётчик для тестов/лога.
        }

        static string FormatSalvageOutputs(List<SalvageOutput> outputs)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(); // Строка.
            if (outputs != null) for (int i = 0; i < outputs.Count; i++) { if (outputs[i] == null) continue; if (sb.Length > 0) sb.Append(", "); sb.Append(outputs[i].Name).Append(" ×").Append(outputs[i].Count); } // «Металлолом ×5, Кристалл ×1».
            return sb.Length > 0 ? sb.ToString() : "—"; // Итог.
        }

        void Toast(string text) { if (_world != null && _world.UI != null) _world.UI.Toast(text, 3.5f); } // Короткий тост.
        void RefreshOpenPanel() { _dirty = true; if (_panel != null && IsOpen) { _dirty = false; _panel.RefreshUI(); } } // Обновить окно, если открыто.

        // Каждый кадр: прогресс сборки, закрытие окна по E/Esc, обновление интерфейса.
        void Update()
        {
            if (_panel == null) return; // Не инициализировано.
            if (_crafting) // Идёт сборка (даже если окно закрыли — предмет всё равно будет готов).
            {
                _craftTimer += Time.unscaledDeltaTime; // Реальное время.
                if (_craftTimer >= _craftDuration) FinishCraft(); // Завершаем и выдаём предмет.
                else if (IsOpen) { _panel.RefreshUI(); _dirty = false; } // Полоса прогресса в окне.
            }
            if (!IsOpen) return; // Окно закрыто.
            // Закрытие: E (то же взаимодействие) или Esc; в кадр открытия не закрываем.
            bool ePressed = GameSettings.Pressed(GameAction.Interact); // E.
            bool escPressed = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame; // Esc.
            if (Time.frameCount != _openedFrame && (ePressed || escPressed)) { Close(); return; } // Закрываем и возвращаем камеру.
            if (_dirty) { _dirty = false; _panel.RefreshUI(); } // Отложенное обновление.
        }

    }
}
