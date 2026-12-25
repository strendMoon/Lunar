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
        CraftingPanel _panel; // Модальное окно.
        WorldBootstrap _world; // Мир (для тостов и UI).
        VanRig _van; // Броневик (верстак, звук).
        AudioSource _audio; // Источник звука сборки на верстаке.
        AudioClip _craftClip; // Процедурный клип «сборка + подтверждение».
        bool _crafting; // Идёт сборка.
        float _craftTimer, _craftDuration = 0.9f; // Таймер и длительность.
        int _openedFrame = -1; // Кадр открытия (чтобы E в том же кадре не закрыло окно).
        bool _dirty; // Нужно ли перерисовать окно.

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
                _craftClip = BuildCraftClip(); // Процедурный звук.
                _audio.clip = _craftClip; // Клип по умолчанию.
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
            _recipes.Add(M("alloy", "Очищенный сплав", "Пластичный лунный сплав для корпусов, крепежа и снаряжения.", RecipeTier.Component, "alloy", 20, true, 10, I("metal_scrap", "Металлолом", 3), I("crystal", "Кристалл", 1)));
            _recipes.Add(M("energy_cell", "Энергоячейка", "Компактный источник питания для приборов, маяков и батарей.", RecipeTier.Component, "energy_cell", 20, true, 20, I("crystal", "Кристалл", 2), I("electronics", "Электроника", 1)));
            _recipes.Add(M("sealant", "Герметик", "Быстротвердеющая смесь для ремонта и защиты от радиации.", RecipeTier.Component, "sealant", 20, true, 30, I("ice", "Лёд", 2), I("polymer", "Полимеры", 1)));
            _recipes.Add(M("repair_kit", "Ремкомплект для броневика", "Полевой ремонт брони и ходовой: экономит время в долгой дороге.", RecipeTier.Equipment, "repair_kit", 1, false, 40, I("alloy", "Очищенный сплав", 2), I("sealant", "Герметик", 1), I("metal_scrap", "Металлолом", 2)));
            _recipes.Add(M("rad_filter", "Фильтр от радиации", "Сменный фильтр вентиляции: нейтрализует радиацию в бурю, расходуя ресурс.", RecipeTier.Equipment, "rad_filter", 5, false, 50, I("alloy", "Очищенный сплав", 1), I("sealant", "Герметик", 1), I("electronics", "Электроника", 1), I("ice", "Лёд", 1)));
            _recipes.Add(M("power_battery", "Усиленный аккумулятор", "Ёмкая батарея для приборов и орбитального модуля в долгой экспедиции.", RecipeTier.Equipment, "power_battery", 1, false, 60, I("energy_cell", "Энергоячейка", 2), I("alloy", "Очищенный сплав", 1), I("crystal", "Кристалл", 2)));
            _recipes.Add(M("beacon", "Сигнальный маячок", "Радиомаяк для отметки стоянок и подачи сигнала бедствия.", RecipeTier.Equipment, "beacon", 1, false, 70, I("energy_cell", "Энергоячейка", 1), I("electronics", "Электроника", 1), I("alloy", "Очищенный сплав", 1)));
            _recipes.Add(M("oxygen_tank", "Улучшенный баллон кислорода", "Большой запас дыхательной смеси для длительных выходов без фургона.", RecipeTier.Equipment, "oxygen_tank", 1, false, 80, I("alloy", "Очищенный сплав", 2), I("sealant", "Герметик", 2), I("ice", "Лёд", 1)));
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
            Sfx.PlayUi(SfxId.CraftOpen, 0.5f); // Мягкий звук открытия терминала (локально, группа SFX).
            _panel.Show(); // Показываем окно и обновляем данные.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Курсор свободен для кликов по рецептам.
            _dirty = false; // Окно уже свежее.
        }

        // Закрывает окно верстака и возвращает захват курсора (управление камерой снова у игрока).
        public void Close()
        {
            if (_panel == null || !IsOpen) return; // Не открыто.
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) EscConsumedFrame = Time.frameCount; // Esc обработан здесь — пауза не откроется.
            Sfx.PlayUi(SfxId.CraftClose, 0.45f); // Звук закрытия терминала.
            _panel.Hide(); // Прячем окно.
            if (PauseMenu.Instance == null || !PauseMenu.Instance.IsOpen) // Если пауза не открыта поверх.
            {
                Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; // Возвращаем захват курсора.
            }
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
            if (_audio != null && _craftClip != null) { _audio.volume = 1f; _audio.PlayOneShot(_craftClip); } // Звук сборки (громкость — группа SFX микшера).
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

        // Процедурный звук сборки: три удара по металлу, гул и подтверждающий сигнал готовности (без внешних файлов).
        static AudioClip BuildCraftClip()
        {
            const int rate = 22050; // Частота.
            float dur = 0.95f; // Длительность.
            int n = Mathf.RoundToInt(rate * dur); // Сэмплов.
            float[] data = new float[n]; // Буфер.
            float[] hits = { 0.02f, 0.20f, 0.38f }; // Моменты ударов.
            float[] pitch = { 1.0f, 1.18f, 0.92f }; // Высота ударов.
            uint noise = 12345u; // Детерминированный шум.
            for (int i = 0; i < n; i++) // По сэмплам.
            {
                float t = (float)i / rate; // Время.
                float s = 0f; // Сигнал.
                if (t < 0.62f) s += Mathf.Sin(2f * Mathf.PI * 92f * t) * 0.10f * (1f - t / 0.62f); // Низкий гул инструмента.
                for (int h = 0; h < hits.Length; h++) // Удары.
                {
                    float dt = t - hits[h]; // Время после удара.
                    if (dt < 0f || dt > 0.22f) continue; // Вне окна.
                    float env = Mathf.Exp(-dt * 24f); // Затухание.
                    float f = pitch[h]; // Высота.
                    float tone = Mathf.Sin(2f * Mathf.PI * 760f * f * dt) + 0.55f * Mathf.Sin(2f * Mathf.PI * 1210f * f * dt) + 0.35f * Mathf.Sin(2f * Mathf.PI * 1930f * f * dt); // Металлический звон.
                    noise = noise * 1664525u + 1013904223u; float nz = ((noise >> 9) & 0xFFFF) / 32767.5f - 1f; // Шум.
                    s += env * (tone * 0.20f + nz * 0.5f * 0.35f * Mathf.Exp(-dt * 70f)); // Удар + короткий щелчок.
                }
                if (t >= 0.62f) // Подтверждение готовности: две ноты.
                {
                    float dt = t - 0.62f; // Время после сигнала.
                    float env = Mathf.Exp(-dt * 9f); // Затухание.
                    s += (Mathf.Sin(2f * Mathf.PI * 659.25f * dt) * 0.16f + Mathf.Sin(2f * Mathf.PI * 987.77f * Mathf.Max(0f, dt - 0.09f)) * (dt >= 0.09f ? 0.15f : 0f)) * env; // Соль-си.
                }
                data[i] = Mathf.Clamp(s * 0.85f, -0.95f, 0.95f); // Ограничитель.
            }
            AudioClip clip = AudioClip.Create("CraftAssembly", n, 1, rate, false); // Клип.
            clip.SetData(data, 0); // Заполняем.
            return clip; // Готово.
        }
    }
}
