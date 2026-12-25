using System.Collections.Generic; // List для проверок.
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

        // Пункт меню Unity: Lunar Van → Создать сцену прототипа.
        [MenuItem("Lunar Van/Создать сцену прототипа")]
        public static void CreateSceneMenu()
        {
            SetupLayers(); // Сначала слои.
            CreateScene(); // Потом сцена.
            RunSelfTest(); // И быстрый самотест математики/чанков.
        }

        // Точка входа для командной строки: Unity -batchmode -executeMethod LunarVan.EditorTools.PrototypeSetup.SetupAndTest.
        public static void SetupAndTest()
        {
            Debug.Log("[LunarVan] SetupAndTest: start"); // Метка старта в логе.
            SetupLayers(); // Настраиваем слои.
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
            tagManager.ApplyModifiedPropertiesWithoutUndo(); // Применяем.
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
            bootstrap.routeLength = 650f; // Демо-длина маршрута.
            // Настраиваем фон и базовые параметры сцены (окончательно небо строит WorldBootstrap в Start).
            RenderSettings.skybox = null; // Пока пусто — скайбокс создастся в игре.
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; // Плоский ambient.
            RenderSettings.ambientLight = new Color(0.17f, 0.19f, 0.24f); // Холодный свет.
            // Сохраняем сцену.
            System.IO.Directory.CreateDirectory("Assets/Scenes"); // Папка сцен.
            EditorSceneManager.SaveScene(scene, ScenePath); // Сохраняем файл сцены.
            AssetDatabase.Refresh(); // Обновляем базу ассетов.
            // Создаём сцену главного меню (она должна открываться первой).
            CreateMenuScene();
            // Build Settings: сначала MainMenu, затем сцена игры.
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene("Assets/Scenes/MainMenu.unity", true),
                new EditorBuildSettingsScene(ScenePath, true)
            }; // Ровно две сцены в нужном порядке.
            // Имена продукта/компании.
            PlayerSettings.companyName = "LunarVanTeam"; // Компания.
            PlayerSettings.productName = "LunarVan"; // Название продукта.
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
                int chunkCount = temp.GetComponentsInChildren<MeshFilter>(true).Length; // Сколько мешей построено.
                int colliderCount = temp.GetComponentsInChildren<MeshCollider>(true).Length; // Сколько коллайдеров.
                int routeIdx = terrain.RouteIndex(100f); // Точка дороги на 100 м.
                Vector3 rp = terrain.RoutePoints[routeIdx]; // Плановая точка.
                float roadFlat = Mathf.Abs(terrain.SurfaceHeight(rp.x, rp.z) - terrain.RouteRadiusAt(100f)); // Насколько ровно полотно на 100 м.
                float craters = terrain.BaseHeight(rp.x, rp.z) - terrain.SurfaceHeight(rp.x, rp.z); // Насколько дорога сглаживает рельеф (не обязана быть > 0).
                Debug.Log($"[LunarVan] SelfTest: len={len:0.0} m, flatSpan={span:0.0}, hStart={hStart:0.0}, chunks={chunkCount}, colliders={colliderCount}, roadFlat={roadFlat:0.000}"); // Диагностика.
                bool ok = len > 600f && span > 300f && chunkCount >= 9 && colliderCount >= 1 && roadFlat < 0.05f; // Проверки плоской Луны.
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
        [MenuItem("Lunar Van/Собрать Windows-билд")]
        public static void BuildWindows()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "..")); // Папка /Users/user/new (родитель проекта).
            string outDir = System.IO.Path.Combine(root, "Builds", "Windows"); // Куда собираем.
            System.IO.Directory.CreateDirectory(outDir); // Создаём папку.
            UnityEditor.Build.NamedBuildTarget standalone = UnityEditor.Build.NamedBuildTarget.Standalone; // Группа Standalone.
            PlayerSettings.SetScriptingBackend(standalone, ScriptingImplementation.Mono2x); // Windows Build Support (Mono) — без IL2CPP.
            PlayerSettings.SetApiCompatibilityLevel(standalone, ApiCompatibilityLevel.NET_Standard); // Совместимость .NET Standard.
            PlayerSettings.companyName = "LunarVanTeam"; // Компания.
            PlayerSettings.productName = "LunarVan"; // Имя продукта.
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed; // Оконный режим по умолчанию (удобно для проверки).
            PlayerSettings.defaultScreenWidth = 1600; // Ширина окна.
            PlayerSettings.defaultScreenHeight = 900; // Высота окна.
            PlayerSettings.resizableWindow = true; // Можно менять размер окна.
            PlayerSettings.runInBackground = true; // Не останавливать игру при потере фокуса.
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64); // Переключаем активную платформу.
            string exe = System.IO.Path.Combine(outDir, "LunarVan.exe"); // Путь к exe.
            UnityEditor.Build.Reporting.BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/MainMenu.unity", "Assets/Scenes/LunarVan_Prototype.unity" }, // Сцены в порядке запуска.
                locationPathName = exe, // Куда сохранить.
                target = BuildTarget.StandaloneWindows64, // Windows 64-bit.
                options = BuildOptions.None // Без dev-флагов.
            });
            Debug.Log($"[LunarVan] BUILD_WINDOWS_RESULT={report.summary.result} size={report.summary.totalSize} errors={report.summary.totalErrors} path={exe}"); // Итог в лог.
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) EditorApplication.Exit(3); // Ненулевой код при ошибке.
        }
    }
}
