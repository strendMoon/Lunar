using System.Collections.Generic; // List для проверок.
using System.IO; // Пути/очистка/zip.
using System.IO.Compression; // ZipFile для упаковки Windows-билда.
using UnityEditor; // Редакторные API.
using UnityEditor.SceneManagement; // Создание/сохранение сцен.
using UnityEngine; // GameObject, Material и т. д.
using UnityEngine.SceneManagement; // Scene.

namespace LunarVan.EditorTools // Отдельное пространство имён редакторных скриптов.
{
    /// <summary>Создаёт сцену прототипа и настраивает слои. Запускается из меню или батником.</summary>
    public static class PrototypeSetup
    {
        const string ScenePath = "Assets/Scenes/LunarVan_Prototype.unity"; // Куда сохраняем сцену.
        public const string BuildVersion = "v1.16.0"; // v1.16.0: актуальная версия Windows-билда (имя zip-архива и документации).

        // Пункт меню Unity: Lunar Board → Создать сцену прототипа.
        [MenuItem("Lunar Board/Создать сцену прототипа")]
        public static void CreateSceneMenu()
        {
            SetupLayers(); // Сначала слои.
            CreateRecipeAssets(); // ScriptableObject-рецепты крафта (готовый набор в Resources/Prototype/Recipes).
            LunarVan.EditorTools.AudioMixerSetup.EnsureMixer(); // MainAudioMixer (SFX / Music / VoiceChat) в Resources/Audio.
            LunarVan.EditorTools.AudioAssetSetup.EnsureLibrary(); // Привязка реальных CC0-аудиофайлов к AudioLibrary.
            LunarVan.EditorTools.AnimatorAssetSetup.EnsureAnimatorAssets(); // Animator Controller персонажа (Blend Tree VelocityX/VelocityZ, Jump/Land, v0.22).
            LunarVan.EditorTools.TmpAssetSetup.EnsureSettings(); // TMP Settings + шейдеры для 3D-никнеймов (v0.26).
            LunarVan.EditorTools.CoopAssetSetup.EnsureAssets(); // v0.32: сетевые префабы кооператива (CoopSession/CoopPlayer) с GlobalObjectIdHash.
            LunarVan.EditorTools.LunarRoverAssetSetup.EnsureAssets(); // v0.37: детализированная модель броневика из FBX (Blender) → prefab в Resources/Prototype/Vehicle.
            LunarVan.EditorTools.LunarCockpitAssetSetup.EnsureAssets(); // v0.43: стилизованная ретро-кабина (торпедо/руль/ЭЛТ) из FBX → prefab в Resources/Prototype/Vehicle.
            LunarVan.EditorTools.LunarInteriorAssetSetup.EnsureAssets(); // v0.44: 6 ретро-модулей салона из Assets/Models/Vehicle/Interior → prefab в Resources/Prototype/Interior.
            LunarVan.EditorTools.LunarEnvironmentAssetSetup.EnsureAssets(); // v0.45: 6 стилизованных ретро-sci-fi ассетов карты из Assets/Models/Environment → prefab в Resources/Prototype/Environment.
            LunarVan.EditorTools.LaserCutterAssetSetup.EnsureAssets(); // v0.64: детализированный лазерный резак LaserCutter.fbx → prefab в Resources/Prototype/HandItems.
            LunarVan.EditorTools.LunarResourcesAssetSetup.EnsureAssets(); // v0.69: детализированные модели ресурсов/лута Resources/*.fbx → префабы и материалы Res* (GPU Instancing).
            LunarVan.EditorTools.LunarStormAssetSetup.EnsureAssets(); // v0.70: постоянные круглая текстура пыли и Unlit/Transparent/Soft Particles материалы бури.
            LunarVan.EditorTools.DriverArmAssetSetup.EnsureAssets(); // v0.66: руки водителя DriverHand/DriverSleeve из Blender → префабы для IK на руле.
            LunarVan.EditorTools.StylizedCrewAssetSetup.EnsureAssets(); // v0.55: стилизованный персонаж StylizedCrewMember.fbx (Blender, Armature+веса) → префаб в Resources/Prototype/Character.
            LunarVan.EditorTools.LunarTerrainAssetSetup.EnsureAssets(); // v0.27 (шаг 1 карты): запечённый Unity Terrain 2000×8000 м.
            CreateScene(); // Потом сцена.
            RunSelfTest(); // И быстрый самотест математики/чанков.
        }

        // Точка входа для командной строки: Unity -batchmode -executeMethod LunarVan.EditorTools.PrototypeSetup.SetupAndTest.
        public static void SetupAndTest()
        {
            Debug.Log("[LunarVan] SetupAndTest: start"); // Метка старта в логе.
            SetupLayers(); // Настраиваем слои.
            CreateRecipeAssets(); // Создаём/обновляем ScriptableObject-рецепты крафта.
            LunarVan.EditorTools.AudioMixerSetup.EnsureMixer(); // Создаём/проверяем MainAudioMixer (Master → SFX, Music, VoiceChat).
            LunarVan.EditorTools.AudioAssetSetup.EnsureLibrary(); // Назначаем реальные CC0-аудиофайлы в AudioLibrary.
            LunarVan.EditorTools.AnimatorAssetSetup.EnsureAnimatorAssets(); // Создаём/обновляем Animator Controller персонажа (v0.22).
            LunarVan.EditorTools.TmpAssetSetup.EnsureSettings(); // TMP Settings + шейдеры для 3D-никнеймов (v0.26).
            LunarVan.EditorTools.CoopAssetSetup.EnsureAssets(); // v0.32: сетевые префабы кооператива (CoopSession/CoopPlayer) с GlobalObjectIdHash.
            LunarVan.EditorTools.LunarRoverAssetSetup.EnsureAssets(); // v0.37: детализированная модель броневика из FBX (Blender) → prefab в Resources/Prototype/Vehicle.
            LunarVan.EditorTools.LunarCockpitAssetSetup.EnsureAssets(); // v0.43: стилизованная ретро-кабина (торпедо/руль/ЭЛТ) из FBX → prefab в Resources/Prototype/Vehicle.
            LunarVan.EditorTools.LunarInteriorAssetSetup.EnsureAssets(); // v0.44: 6 ретро-модулей салона из Assets/Models/Vehicle/Interior → prefab в Resources/Prototype/Interior.
            LunarVan.EditorTools.LunarEnvironmentAssetSetup.EnsureAssets(); // v0.45: 6 стилизованных ретро-sci-fi ассетов карты из Assets/Models/Environment → prefab в Resources/Prototype/Environment.
            LunarVan.EditorTools.LaserCutterAssetSetup.EnsureAssets(); // v0.64: детализированный лазерный резак LaserCutter.fbx → prefab в Resources/Prototype/HandItems.
            LunarVan.EditorTools.LunarResourcesAssetSetup.EnsureAssets(); // v0.69: детализированные модели ресурсов/лута Resources/*.fbx → префабы и материалы Res* (GPU Instancing).
            LunarVan.EditorTools.LunarStormAssetSetup.EnsureAssets(); // v0.70: постоянные круглая текстура пыли и Unlit/Transparent/Soft Particles материалы бури.
            LunarVan.EditorTools.DriverArmAssetSetup.EnsureAssets(); // v0.66: руки водителя DriverHand/DriverSleeve из Blender → префабы для IK на руле.
            LunarVan.EditorTools.StylizedCrewAssetSetup.EnsureAssets(); // v0.55: стилизованный персонаж StylizedCrewMember.fbx (Blender, Armature+веса) → префаб в Resources/Prototype/Character.
            LunarVan.EditorTools.LunarTerrainAssetSetup.EnsureAssets(); // v0.27 (шаг 1 карты): запечённый Unity Terrain 2000×8000 м.
            CreateScene(); // Создаём сцену.
            bool ok = RunSelfTest(); // Проверяем генерацию.
            Debug.Log(ok ? "[LunarVan] SETUP_AND_SELFTEST_OK" : "[LunarVan] SETUP_AND_SELFTEST_FAILED"); // Итог для парсера.
            if (!ok) EditorApplication.Exit(2); // Если самотест провален — ненулевой код выхода.
        }

        // Настраивает имена слоёв 6–11 в TagManager.asset.
        public static void SetupLayers()
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset"); // Файл настроек тегов/слоёв.
            if (assets == null || assets.Length == 0) return; // Если файла нет — выходим.
            SerializedObject tagManager = new SerializedObject(assets[0]); // Сериализованное представление.
            SerializedProperty layers = tagManager.FindProperty("layers"); // Массив слоёв.
            if (layers == null || !layers.isArray) return; // Проверка структуры.
            SetLayer(layers, Layers.Terrain, "Terrain"); // Слой 6.
            SetLayer(layers, Layers.Player, "Player"); // Слой 8.
            SetLayer(layers, Layers.Interactable, "Interactable"); // Слой 9.
            SetLayer(layers, Layers.Van, "Van"); // Слой 10.
            SetLayer(layers, Layers.Prop, "Prop"); // Слой 11.
            SetLayer(layers, Layers.Step, "Step"); // Слой 12 — ступени фургона.
            SetLayer(layers, Layers.Window, "Window"); // Слой 13 — интерактивные бронеокна (Raycast).
            SetLayer(layers, Layers.Workbench, "Workbench"); // Слой 14 — интерактивный верстак в броневике (Raycast).
            SetLayer(layers, Layers.Cockpit, "Cockpit"); // Слой 15 — механические кнопки приборной панели (ЛКМ-Raycast).
            SetLayer(layers, Layers.WheelBody, "WheelBody"); // Слой 16 (v0.50) — коллайдеры шин для пешего игрока.
            SetLayer(layers, Layers.StormParticles, "StormParticles"); // Слой 17 (v0.73) — частицы бури/молнии, не попадают в камеру ретро-радара.
            tagManager.ApplyModifiedPropertiesWithoutUndo(); // Применяем.
        }

        // Создаёт (или обновляет) набор ScriptableObject-рецептов крафта в Resources/Prototype/Recipes.
        // Двухуровневая цепочка: уровень 1 — компоненты из базовых ресурсов, уровень 2 — снаряжение из ресурсов и компонентов.
        [MenuItem("Lunar Board/Создать ассеты рецептов крафта")]
        public static void CreateRecipeAssets()
        {
            const string dir = "Assets/Resources/Prototype/Recipes"; // Папка ресурсов-рецептов.
            System.IO.Directory.CreateDirectory(dir); // Создаём папку при необходимости.
            System.IO.Directory.CreateDirectory("Assets/Resources/Prototype/Icons"); // Иконки новых предметов уже лежат здесь.
            // Единый список рецептов: id, название, польза, тир, иконка, количество, стак, ресурс?, ингредиенты (id, имя, кол-во).
            int order = 0; // Порядок карточек в каталоге.
            System.Action<string, string, string, string, RecipeTier, string, int, int, bool, CraftIngredient[]> make = (file, id, name, desc, tier, icon, count, maxStack, isRes, ings) =>
            {
                string path = dir + "/" + file + ".asset"; // Путь ассета.
                CraftingRecipe r = AssetDatabase.LoadAssetAtPath<CraftingRecipe>(path); // Уже есть?
                if (r == null) { r = ScriptableObject.CreateInstance<CraftingRecipe>(); AssetDatabase.CreateAsset(r, path); } // Создаём новый.
                r.Configure(id, name, desc, tier, icon, count, maxStack, isRes, ings); // Заполняем поля.
                order += 10; r.sortOrder = order; // Порядок в каталоге.
                EditorUtility.SetDirty(r); // Помечаем изменённым.
            };
            CraftIngredient I(string id, string name, int count) => new CraftIngredient { id = id, displayName = name, count = count }; // Хелпер ингредиента.
            // --- Уровень 1: компоненты (переработка базовых лунных ресурсов) ---
            make("Recipe_Alloy", "alloy", "Очищенный сплав", "Пластичный лунный сплав для корпусов, крепежа и снаряжения.", RecipeTier.Component, "alloy", 1, 50, true,
                new[] { I("metal_scrap", "Металлолом", 3), I("crystal", "Кристалл", 1) });
            make("Recipe_EnergyCell", "energy_cell", "Энергоячейка", "Компактный источник питания для приборов, маяков и батарей.", RecipeTier.Component, "energy_cell", 1, 50, true,
                new[] { I("crystal", "Кристалл", 2), I("electronics", "Электроника", 1) });
            make("Recipe_Sealant", "sealant", "Герметик", "Быстротвердеющая смесь для ремонта и защиты от радиации.", RecipeTier.Component, "sealant", 1, 50, true,
                new[] { I("ice", "Лёд", 2), I("polymer", "Полимеры", 1) });
            // --- Уровень 2: снаряжение экспедиции (из базовых ресурсов и скрафченных компонентов) ---
            make("Recipe_RepairKit", "repair_kit", "Ремкомплект для броневика", "Полевой ремонт брони и ходовой: экономит время в долгой дороге.", RecipeTier.Equipment, "repair_kit", 1, 50, false,
                new[] { I("alloy", "Очищенный сплав", 2), I("sealant", "Герметик", 1), I("metal_scrap", "Металлолом", 2) });
            make("Recipe_RadFilter", "rad_filter", "Фильтр от радиации", "Сменный фильтр вентиляции: нейтрализует радиацию в бурю, расходуя ресурс.", RecipeTier.Equipment, "rad_filter", 1, 50, false,
                new[] { I("alloy", "Очищенный сплав", 1), I("sealant", "Герметик", 1), I("electronics", "Электроника", 1), I("ice", "Лёд", 1) });
            make("Recipe_PowerBattery", "power_battery", "Усиленный аккумулятор", "Ёмкая батарея для приборов и орбитального модуля в долгой экспедиции.", RecipeTier.Equipment, "power_battery", 1, 50, false,
                new[] { I("energy_cell", "Энергоячейка", 2), I("alloy", "Очищенный сплав", 1), I("crystal", "Кристалл", 2) });
            make("Recipe_Beacon", "beacon", "Сигнальный маячок", "Радиомаяк для отметки стоянок и подачи сигнала бедствия.", RecipeTier.Equipment, "beacon", 1, 50, false,
                new[] { I("energy_cell", "Энергоячейка", 1), I("electronics", "Электроника", 1), I("alloy", "Очищенный сплав", 1) });
            make("Recipe_OxygenTank", "oxygen_tank", "Улучшенный баллон кислорода", "Большой запас дыхательной смеси для длительных выходов без фургона.", RecipeTier.Equipment, "oxygen_tank", 1, 1, false,
                new[] { I("alloy", "Очищенный сплав", 2), I("sealant", "Герметик", 2), I("ice", "Лёд", 1) });
            // --- v0.23: инструменты добычи кристаллических жил ---
            make("Recipe_LaserCutter", "laser_cutter", "Ручной лазерный резак", "Стартовый инструмент добычи кристаллов: удерживайте ЛКМ на жиле — резак плавит кристалл, откалывая осколки.", RecipeTier.Equipment, "laser_cutter", 1, 1, false,
                new[] { I("metal_scrap", "Металлолом", 2) });
            make("Recipe_ReinforcedCutter", "reinforced_cutter", "Усиленный лазерный резак", "Режет кристаллические жилы в 2 раза быстрее и выбивает в 2 раза больше осколков с одной жилы.", RecipeTier.Equipment, "reinforced_cutter", 1, 1, false,
                new[] { I("alloy", "Очищенный сплав", 1), I("crystal", "Кристалл", 1), I("energy_cell", "Энергоячейка", 1) });
            make("Recipe_MiniDrill", "minidrill", "Переносная мини-буровая установка", "Автономный бур: установите по E перед кристаллической жилой — он сам вгрызается в кристалл, пока не выработает жилу или заряд.", RecipeTier.Equipment, "minidrill", 1, 1, false,
                new[] { I("alloy", "Очищенный сплав", 2), I("energy_cell", "Энергоячейка", 2), I("crystal", "Кристалл", 1) });
            AssetDatabase.SaveAssets(); // Сохраняем ассеты на диск.
            AssetDatabase.Refresh(); // Обновляем базу.
            Debug.Log("[LunarVan] Recipe assets ready: 3 component + 8 equipment = 11 (Resources/Prototype/Recipes)"); // Лог.
        }

        // Записывает имя слоя по индексу, если элемент существует.
        static void SetLayer(SerializedProperty layers, int index, string name)
        {
            if (index < 0 || index >= layers.arraySize) return; // Индекс вне массива.
            SerializedProperty layer = layers.GetArrayElementAtIndex(index); // Элемент массива.
            if (layer != null) layer.stringValue = name; // Устанавливаем имя.
        }

        // Создаёт новую сцену с одним объектом WorldBootstrap и сохраняет её.
        public static void CreateScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); // Чистая сцена.
            GameObject root = new GameObject("WorldBootstrap"); // Единственный объект сцены.
            WorldBootstrap bootstrap = root.AddComponent<WorldBootstrap>(); // Добавляем загрузчик мира.
            bootstrap.startSeed = 1969; // Стартовый сид.
            bootstrap.planetRadius = 2400f; // Радиус Луны из ТЗ.
            bootstrap.routeLength = 1800f; // Длина большого маршрута экспедиции.
            // Настраиваем фон и базовые параметры сцены (окончательно небо строит WorldBootstrap в Start).
            RenderSettings.skybox = null; // Пока пусто — скайбокс создастся в игре.
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; // Плоский ambient.
            RenderSettings.ambientLight = new Color(0.17f, 0.19f, 0.24f); // Холодный свет.
            // Сохраняем сцену.
            System.IO.Directory.CreateDirectory("Assets/Scenes"); // Папка сцен.
            EditorSceneManager.SaveScene(scene, ScenePath); // Сохраняем файл сцены.
            AssetDatabase.Refresh(); // Обновляем базу ассетов.
            // v0.59: графический апгрейд — PBR-текстуры 1024×1024, SSAO/тени/HDR в URP-ассетах, PBR-слои Terrain (до запекания сцен/префабов).
            LunarGraphicsUpgrade.ApplyAll();
            // v0.58: материализуем MainMenu.unity, GameScene.unity и префабы LunarRover/Player (Tools → Lunar Board → Bake All Scenes & Prefabs).
            LunarBakeAll.BakeAllScenesAndPrefabs();
            // Build Settings: MainMenu → GameScene → резервная LunarVan_Prototype (рантайм-сцена для PlayMode-тестов/сборки).
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene("Assets/Scenes/MainMenu.unity", true),
                new EditorBuildSettingsScene("Assets/Scenes/GameScene.unity", true),
                new EditorBuildSettingsScene(ScenePath, true)
            }; // Все сцены проекта в правильном порядке.
            // Имена продукта/компании.
            PlayerSettings.companyName = "LunarVanTeam"; // Компания.
            PlayerSettings.productName = "Lunar Board"; // Название продукта.
            PlayerSettings.colorSpace = ColorSpace.Linear; // Линейное цветовое пространство.
            AssetDatabase.SaveAssets(); // Сохраняем ассеты.
            Debug.Log("[LunarVan] Scene created: " + ScenePath); // Лог.
        }


        // --- Автоматический скриншот Game view в GUI-редакторе (для визуальной проверки прототипа) ---
        const string CaptureKey = "LunarVan.CaptureScreenshot"; // Ключ SessionState.

        // Вызывается из командной строки БЕЗ -batchmode: открывает сцену и входит в Play Mode.
        public static void CaptureGameplayGui()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single); // Открываем сцену прототипа.
            SessionState.SetBool(CaptureKey, true); // Флаг: после перезагрузки домена надо снять скриншот и выйти.
            EditorApplication.EnterPlaymode(); // Входим в Play Mode.
        }

        // Вызывается Unity после каждой загрузки домена (в том числе после входа в Play Mode).
        [InitializeOnLoadMethod]
        static void CaptureHook()
        {
            if (!SessionState.GetBool(CaptureKey, false)) return; // Флаг не установлен — ничего не делаем.
            double start = -1.0; // Время фактического старта Play Mode.
            bool shot = false; // Сделан ли скриншот.
            EditorApplication.CallbackFunction tick = null; // Ссылка на делегат, чтобы отписаться.
            tick = () =>
            {
                if (!EditorApplication.isPlaying) return; // Ждём, пока Play Mode реально запустится.
                if (start < 0.0) start = EditorApplication.timeSinceStartup; // Запоминаем старт.
                double elapsed = EditorApplication.timeSinceStartup - start; // Сколько прошло.
                if (!shot && elapsed > 7.0) // Через 7 секунд после старта...
                {
                    shot = true; // Чтобы не снимать повторно.
                    string path = System.IO.Path.GetFullPath("Logs/gameplay_view.png"); // Абсолютный путь к скриншоту.
                    ScreenCapture.CaptureScreenshot(path); // Снимаем Game view.
                    Debug.Log("[LunarVan] Screenshot requested: " + path); // Лог.
                }
                if (elapsed > 10.0) // Через 10 секунд...
                {
                    EditorApplication.update -= tick; // Отписываемся.
                    SessionState.SetBool(CaptureKey, false); // Снимаем флаг.
                    EditorApplication.Exit(0); // Закрываем редактор.
                }
            };
            EditorApplication.update += tick; // Подписываемся на обновления редактора.
        }

        // Создаёт сцену главного меню с одним объектом MainMenuController.
        public static void CreateMenuScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); // Чистая сцена.
            GameObject root = new GameObject("MainMenu"); // Единственный объект.
            root.AddComponent<MainMenuController>(); // Логика меню сама строит фон и UI в Awake.
            RenderSettings.skybox = null; // Скайбокс создастся в рантайме.
            EditorSceneManager.SaveScene(scene, "Assets/Scenes/MainMenu.unity"); // Сохраняем.
        }

        // Самотест без запуска игры: строим маршрут, чанки у старта и проверяем ключевые инварианты.
        public static bool RunSelfTest()
        {
            GameObject temp = null; // Временный корень.
            try
            {
                Material mat = RuntimeKit.Lit("SelfTestMat", new Color(0.5f, 0.5f, 0.5f), 0f, 0.1f); // Тестовый материал.
                temp = new GameObject("SelfTestPlanet"); // Временный объект.
                PlanetTerrain terrain = new PlanetTerrain(temp.transform, 1969, 2400f, mat, mat); // Строим планету и маршрут.
                float len = terrain.RouteActualLength; // Длина маршрута.
                Vector3 p0 = terrain.RouteWorldAt(0f); // Старт.
                Vector3 pEnd = terrain.RouteWorldAt(len); // Финиш.
                float span = new Vector2(pEnd.x - p0.x, pEnd.z - p0.z).magnitude; // Протяжённость плоской трассы в плане.
                float hStart = terrain.SurfaceHeight(p0.x, p0.z); // Высота поверхности в старте.
                terrain.Refresh(p0); // Генерируем чанки вокруг старта.
                terrain.ProcessQueue(1000); // Сразу достраиваем очередь (для самотеста).
                int terrainCount = temp.GetComponentsInChildren<Terrain>(true).Length; // Сколько тайлов Unity Terrain построено.
                int colliderCount = temp.GetComponentsInChildren<TerrainCollider>(true).Length; // Сколько стандартных TerrainCollider.
                int legacyChunkMeshes = 0; foreach (MeshFilter mf in temp.GetComponentsInChildren<MeshFilter>(true)) if (mf.gameObject.name.StartsWith("Chunk_")) legacyChunkMeshes++; // Старых чанковых мешей быть не должно.
                int layerCount = terrain.TerrainLayers != null ? terrain.TerrainLayers.Length : 0; // Число слоёв реголита.
                int routeIdx = terrain.RouteIndex(100f); // Точка дороги на 100 м.
                Vector3 rp = terrain.RoutePoints[routeIdx]; // Плановая точка.
                float roadFlat = Mathf.Abs(terrain.SurfaceHeight(rp.x, rp.z) - terrain.RouteRadiusAt(100f)); // Насколько ровно полотно на 100 м.
                float craters = terrain.BaseHeight(rp.x, rp.z) - terrain.SurfaceHeight(rp.x, rp.z); // Насколько дорога сглаживает рельеф (не обязана быть > 0).
                Debug.Log($"[LunarVan] SelfTest: len={len:0.0} m, flatSpan={span:0.0}, hStart={hStart:0.0}, terrainTiles={terrainCount}, terrainColliders={colliderCount}, layers={layerCount}, legacyChunks={legacyChunkMeshes}, roadFlat={roadFlat:0.000}"); // Диагностика.
                bool ok = len > 600f && span > 300f && terrainCount == PlanetTerrain.TerrainTilesX * PlanetTerrain.TerrainTilesZ && colliderCount == terrainCount && layerCount >= 5 && legacyChunkMeshes == 0 && roadFlat < 0.05f; // Проверки Terrain (v0.27).
                terrain.Destroy(); // Убираем TerrainData/слои/текстуры (до DestroyImmediate временного корня).
                return ok; // Результат.
            }
            catch (System.Exception e) // Любое исключение — провал теста.
            {
                Debug.LogError("[LunarVan] SelfTest exception: " + e); // Пишем в лог.
                return false; // Провал.
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp); // Убираем временный объект.
            }
        }

        // Сборка Windows x64 (Mono). Запуск из меню или batchmode: -executeMethod LunarVan.EditorTools.PrototypeSetup.BuildWindows.
        [MenuItem("Lunar Board/Собрать Windows-билд")]
        public static void BuildWindows()
        {
            CreateRecipeAssets(); // Гарантируем наличие ScriptableObject-рецептов в сборке.
            LunarVan.EditorTools.AudioMixerSetup.EnsureMixer(); // Гарантируем наличие MainAudioMixer в Resources/Audio.
            LunarVan.EditorTools.AudioAssetSetup.EnsureLibrary(); // Гарантируем наличие и привязку AudioLibrary в Resources/Audio.
            LunarVan.EditorTools.AnimatorAssetSetup.EnsureAnimatorAssets(); // Гарантируем наличие Animator Controller и клипов в Resources/Prototype/Anim.
            LunarVan.EditorTools.TmpAssetSetup.EnsureSettings(); // TMP Settings + шейдеры для 3D-никнеймов (v0.26).
            LunarVan.EditorTools.CoopAssetSetup.EnsureAssets(); // v0.32: сетевые префабы кооператива (CoopSession/CoopPlayer) с GlobalObjectIdHash.
            LunarVan.EditorTools.LunarRoverAssetSetup.EnsureAssets(); // v0.37: детализированная модель броневика из FBX (Blender) → prefab в Resources/Prototype/Vehicle.
            LunarVan.EditorTools.LunarCockpitAssetSetup.EnsureAssets(); // v0.43: стилизованная ретро-кабина (торпедо/руль/ЭЛТ) из FBX → prefab в Resources/Prototype/Vehicle.
            LunarVan.EditorTools.LunarInteriorAssetSetup.EnsureAssets(); // v0.44: 6 ретро-модулей салона из Assets/Models/Vehicle/Interior → prefab в Resources/Prototype/Interior.
            LunarVan.EditorTools.LunarEnvironmentAssetSetup.EnsureAssets(); // v0.45: 6 стилизованных ретро-sci-fi ассетов карты из Assets/Models/Environment → prefab в Resources/Prototype/Environment.
            LunarVan.EditorTools.LaserCutterAssetSetup.EnsureAssets(); // v0.64: детализированный лазерный резак LaserCutter.fbx → prefab в Resources/Prototype/HandItems.
            LunarVan.EditorTools.LunarResourcesAssetSetup.EnsureAssets(); // v0.69: детализированные модели ресурсов/лута Resources/*.fbx → префабы и материалы Res* (GPU Instancing).
            LunarVan.EditorTools.LunarStormAssetSetup.EnsureAssets(); // v0.70: постоянные круглая текстура пыли и Unlit/Transparent/Soft Particles материалы бури.
            LunarVan.EditorTools.DriverArmAssetSetup.EnsureAssets(); // v0.66: руки водителя DriverHand/DriverSleeve из Blender → префабы для IK на руле.
            LunarVan.EditorTools.StylizedCrewAssetSetup.EnsureAssets(); // v0.55: стилизованный персонаж StylizedCrewMember.fbx (Blender, Armature+веса) → префаб в Resources/Prototype/Character.
            LunarVan.EditorTools.LunarTerrainAssetSetup.EnsureAssets(); // v0.27 (шаг 1 карты): запечённый Unity Terrain 2000×8000 м.
            LunarGraphicsUpgrade.ApplyAll(); // v0.59: графический апгрейд (PBR-текстуры/материалы/SSAO/тени/Terrain PBR-слои).
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "..")); // Папка /Users/user/new (родитель проекта).
            string outDir = System.IO.Path.Combine(root, "Builds", "Windows"); // Куда собираем.
            System.IO.Directory.CreateDirectory(outDir); // Создаём папку.
            CleanWindowsBuildFolder(outDir); // v0.41: чистый билд — удаляем старые артефакты (сохраняем README_WINDOWS.txt).
            UnityEditor.Build.NamedBuildTarget standalone = UnityEditor.Build.NamedBuildTarget.Standalone; // Группа Standalone.
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64); // Сначала переключаем активную платформу на Windows x64.
            PlayerSettings.SetScriptingBackend(standalone, ScriptingImplementation.Mono2x); // Windows Build Support (Mono) — без IL2CPP.
            PlayerSettings.SetApiCompatibilityLevel(standalone, ApiCompatibilityLevel.NET_Standard); // Совместимость .NET Standard.
            // v0.41: жёстко задаём архитектуру Windows-билда Intel/AMD 64-bit (x64), чтобы на Apple Silicon не собрался ARM64.
            // В Unity 6 архитектура Windows хранится в профиле платформы StandaloneWindows64 (ключ Architecture = "x64").
            string winPlatform = BuildPipeline.GetBuildTargetName(BuildTarget.StandaloneWindows64); // "StandaloneWindows64".
            string archBefore = EditorUserBuildSettings.GetPlatformSettings(winPlatform, "Architecture"); // Что было до правки (обычно ARM64 на Mac).
            EditorUserBuildSettings.SetPlatformSettings(winPlatform, "Architecture", "x64"); // Принудительно Intel/AMD x86_64.
            EditorUserBuildSettings.SetPlatformSettings("Standalone", "Architecture", "x64"); // Совместимость со старым ключом Standalone.
            string platformArchAfter = EditorUserBuildSettings.GetPlatformSettings(winPlatform, "Architecture"); // Проверяем, что применилось.
            Debug.Log($"[LunarVan] BUILD_ARCH target={BuildTarget.StandaloneWindows64} platform={winPlatform} architectureBefore={archBefore} architectureAfter={platformArchAfter} backend={PlayerSettings.GetScriptingBackend(standalone)}");
            PlayerSettings.companyName = "LunarVanTeam"; // Компания.
            PlayerSettings.productName = "Lunar Board"; // Имя продукта.
            LunarVan.EditorTools.AppIconSetup.Apply(); // v1.00: иконка приложения (AppIcon.png) для LunarVan.exe и проекта — перед каждой сборкой.
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed; // Оконный режим по умолчанию (удобно для проверки).
            PlayerSettings.defaultScreenWidth = 1600; // Ширина окна.
            PlayerSettings.defaultScreenHeight = 900; // Высота окна.
            PlayerSettings.resizableWindow = true; // Можно менять размер окна.
            PlayerSettings.runInBackground = true; // Не останавливать игру при потере фокуса.
            string exe = System.IO.Path.Combine(outDir, "LunarVan.exe"); // Путь к exe.
            UnityEditor.Build.Reporting.BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/MainMenu.unity", "Assets/Scenes/GameScene.unity", "Assets/Scenes/LunarVan_Prototype.unity" }, // v0.58: сцены в порядке запуска (MainMenu → материализованная GameScene → резервная LunarVan_Prototype).
                locationPathName = exe, // Куда сохранить.
                target = BuildTarget.StandaloneWindows64, // Windows 64-bit.
                options = BuildOptions.None // Без dev-флагов.
            });
            Debug.Log($"[LunarVan] BUILD_WINDOWS_RESULT={report.summary.result} size={report.summary.totalSize} errors={report.summary.totalErrors} path={exe}"); // Итог в лог.
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) { EditorApplication.Exit(3); return; } // Ненулевой код при ошибке.
            RemoveBackupFolders(outDir); // v0.41: убираем только *_BackUpThisFolder_ButDontShipItWithYourGame (сам билд остаётся).
            string zipPath = System.IO.Path.Combine(root, "Builds", $"LunarVan_Windows_x64_{BuildVersion}.zip"); // v0.41: версионированный архив.
            if (File.Exists(zipPath)) File.Delete(zipPath); // Пересоздаём архив.
            ZipFile.CreateFromDirectory(outDir, zipPath, System.IO.Compression.CompressionLevel.Optimal, false); // Упаковываем папку Windows в zip (без вложенной папки).
            long zipSize = new FileInfo(zipPath).Length; // Размер архива.
            Debug.Log($"[LunarVan] BUILD_WINDOWS_ZIP={zipPath} size={zipSize} version={BuildVersion}"); // Итог упаковки в лог.
        }

        // v0.41: очищает папку Windows-билда перед сборкой (README_WINDOWS.txt сохраняется для архива).
        static void CleanWindowsBuildFolder(string dir, bool keepReadmeOnly = true)
        {
            if (!Directory.Exists(dir)) return; // Нет папки — нечего чистить.
            foreach (string entry in Directory.GetFileSystemEntries(dir)) // Все файлы и папки внутри.
            {
                string name = System.IO.Path.GetFileName(entry); // Имя элемента.
                if (Directory.Exists(entry)) // Подпапки: чистим всё, кроме возможной вложенной документации.
                {
                    if (keepReadmeOnly) { try { Directory.Delete(entry, true); } catch (System.Exception e) { Debug.LogWarning($"[LunarVan] CleanWindowsBuildFolder: не удалось удалить {entry}: {e.Message}"); } }
                    else { try { Directory.Delete(entry, true); } catch (System.Exception e) { Debug.LogWarning($"[LunarVan] CleanWindowsBuildFolder: не удалось удалить {entry}: {e.Message}"); } }
                    continue;
                }
                if (keepReadmeOnly && string.Equals(name, "README_WINDOWS.txt", System.StringComparison.OrdinalIgnoreCase)) continue; // README оставляем.
                try { File.Delete(entry); } catch (System.Exception e) { Debug.LogWarning($"[LunarVan] CleanWindowsBuildFolder: не удалось удалить {entry}: {e.Message}"); } // Файл (exe, dll, pdb и т.д.).
            }
        }

        // v0.41: после сборки удаляет служебные бэкап-папки Unity, которые не нужно класть в zip.
        static void RemoveBackupFolders(string dir)
        {
            if (!Directory.Exists(dir)) return; // Нет папки.
            foreach (string sub in Directory.GetDirectories(dir)) // Подпапки билда.
            {
                string name = System.IO.Path.GetFileName(sub); // Имя.
                if (name.IndexOf("BackUpThisFolder", System.StringComparison.OrdinalIgnoreCase) < 0) continue; // Только бэкап-папки Unity.
                try { Directory.Delete(sub, true); Debug.Log($"[LunarVan] Удалена служебная папка бэкапа: {name}"); } catch (System.Exception e) { Debug.LogWarning($"[LunarVan] Не удалось удалить {sub}: {e.Message}"); }
            }
        }
    }
}
