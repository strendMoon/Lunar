using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using LunarVan;

namespace LunarVan.EditorTools
{
    /// <summary>
    /// v0.58: Tools → Lunar Board → Bake All Scenes &amp; Prefabs.
    /// В Edit Mode материализует скрытую рантайм-генерацию в полноценные редактируемые сцены и префабы:
    ///   • Assets/Scenes/MainMenu.unity — 3D-фон, Canvas, все кнопки/панели (комната, подключение, настройки, персонаж с 3D-пьедесталом);
    ///   • Assets/Scenes/GameScene.unity — свет, небо, Terrain, чекпоинты, почтоматы, окружение, HUD Canvas, броневик и игрок;
    ///   • Assets/Prefabs/LunarRover.prefab — броневик целиком (кузов, колёса, дверь, ступени, шторки, торпедо, кнопки, радар, верстак, реактор, динамо, радио, щиток);
    ///   • Assets/Prefabs/Player.prefab — игрок со скелетом, Animator, сокетом правой руки, 5 слотами экипажа и сетевыми компонентами.
    /// Runtime-скрипты (MainMenuController и др.) привязываются к уже существующим объектам сцены и не спавнят дубли.
    /// </summary>
    public static class LunarBakeAll
    {
        public const string MainMenuPath = "Assets/Scenes/MainMenu.unity";
        public const string GameScenePath = "Assets/Scenes/GameScene.unity";
        public const string PrefabDir = "Assets/Prefabs";
        public const string RoverPrefabPath = PrefabDir + "/LunarRover.prefab";
        public const string PlayerPrefabPath = PrefabDir + "/Player.prefab";

        // Пункт меню Unity: Tools → Lunar Board → Bake All Scenes & Prefabs (и дубль в старом меню Lunar Board).
        [MenuItem("Tools/Lunar Board/Bake All Scenes & Prefabs", priority = 0)]
        [MenuItem("Lunar Board/Bake All Scenes & Prefabs", priority = 0)]
        public static void BakeAll()
        {
            PrototypeSetup.SetupLayers(); // Слои (Van/Player/Step/Preview и т.д.).
            PrototypeSetup.CreateRecipeAssets(); // Рецепты крафта (нужны миру).
            StylizedCrewAssetSetup.EnsureAssets(); // v0.66: пересборка префаба стилизованного персонажа с новыми руками/перчатками.
            LunarGraphicsUpgrade.ApplyAll(); // v0.59: PBR-текстуры/материалы/SSAO/тени/Terrain PBR-слои до запекания.
            LunarEnvironmentAssetSetup.EnsureAssets(); // v0.64: пересборка Env*-префабов (деревья/кусты/кристаллы/маячки/почтоматы/ящики) с PBR.
            LaserCutterAssetSetup.EnsureAssets(); // v0.64: prefab лазерного резака из Blender.
            LunarVan.EditorTools.LunarResourcesAssetSetup.EnsureAssets(); // v0.69: детализированные модели ресурсов/лута Resources/*.fbx → префабы и материалы Res* (GPU Instancing).
            LunarVan.EditorTools.LunarStormAssetSetup.EnsureAssets(); // v0.70: постоянные круглая текстура пыли и Unlit/Transparent/Soft Particles материалы бури.
            BakeAllScenesAndPrefabs(); // Материализация всех сцен и префабов.
            ValidateBaked(); // Проверка наличия сцен/префабов и Build Settings.
            AssetDatabase.SaveAssets(); // Сохраняем всё.
            Debug.Log("[LunarVan] BAKE_ALL_OK"); // Метка для парсера.
        }

        // Вызывается из PrototypeSetup.CreateScene() при SetupAndTest/создании сцен — держит Materialized-артефакты актуальными.
        public static void BakeAllScenesAndPrefabs()
        {
            Directory.CreateDirectory("Assets/Scenes"); Directory.CreateDirectory(PrefabDir);
            float t0 = Time.realtimeSinceStartup;
            BakeMainMenu(); // Полная материализация главного меню.
            BakeRoverPrefab(); // Префаб броневика.
            BakePlayerPrefab(); // Префаб игрока.
            CoopAssetSetup.EnsureAssets(); // v1.41: сетевые префабы CoopPlayer/CoopSession с NetworkTransform/NetworkAnimator/видимым телом.
            BakeGameScene(); // Материализованная игровая сцена.
            EnsureBuildSettings(); // File → Build Settings: MainMenu, GameScene, LunarVan_Prototype.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log($"[LunarVan] BAKE_ALL_DONE in {(Time.realtimeSinceStartup - t0):0.0}s: MainMenu={new FileInfo(MainMenuPath).Length}B, GameScene={new FileInfo(GameScenePath).Length}B, Rover={new FileInfo(RoverPrefabPath).Length}B, Player={new FileInfo(PlayerPrefabPath).Length}B");
        }

        // --- 1. Главное меню: материализуем фон, Canvas, все панели и 3D-превью персонажа в MainMenu.unity ---
        public static void BakeMainMenu()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject root = new GameObject("MainMenu"); MainMenuController menu = root.AddComponent<MainMenuController>(); // Корень меню.
            menu.BakeSceneInEditor(); // Строит 3D-фон/Canvas/панели/превью в Edit Mode.
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene, MainMenuPath); // Сохраняем сцену.
            int tr = 0; foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) tr++; // Счётчик объектов.
            Debug.Log($"[LunarBake] MainMenu materialized: transforms={tr}, buttons={root.GetComponentsInChildren<UnityEngine.UI.Button>(true).Length}, texts={root.GetComponentsInChildren<UnityEngine.UI.Text>(true).Length}");
        }

        // --- 2. Префаб броневика: вызываем те же билдеры VanRig, что и в рантайме, и сохраняем prefab-ассет ---
        public static void BakeRoverPrefab()
        {
            GameObject root = new GameObject("LunarRover"); root.layer = Layers.Van; // Корень префаба.
            VanRig van = root.AddComponent<VanRig>(); // Компонент броневика.
            try
            {
                VanRig.CreateOn(root, null, Vector3.zero, Vector3.up, Vector3.forward, true); // v0.58: сборка в Edit Mode (без дублирования постоянного объекта).
                PrefabUtility.SaveAsPrefabAsset(root, RoverPrefabPath); // Сохраняем редактируемый префаб.
                int tr = 0; foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) tr++;
                Debug.Log($"[LunarBake] LunarRover.prefab saved: children={tr}, colliders={root.GetComponentsInChildren<Collider>(true).Length}, cameras={root.GetComponentsInChildren<Camera>(true).Length}");
            }
            catch (Exception e) { Debug.LogError("[LunarBake] Rover prefab failed: " + e); }
            UnityEngine.Object.DestroyImmediate(root); // Убираем временный объект из сцены.
        }

        // --- 3. Префаб игрока: скелет/Animator/сокет правой руки/5 слотов/сетевые компоненты ---
        public static void BakePlayerPrefab()
        {
            GameObject holder = new GameObject("BakeActors"); // Временный контейнер.
            try
            {
                GameObject prefab = PlayerRig.BuildPrefabInEditor(holder.transform); // v0.58: та же сборка PlayerRig.Create, но в Edit Mode.
                if (prefab != null) // Получилось.
                {
                    PrefabUtility.SaveAsPrefabAsset(prefab, PlayerPrefabPath); // Сохраняем редактируемый префаб.
                    int tr = 0; foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true)) tr++;
                    PlayerBody pb = prefab.GetComponentInChildren<PlayerBody>(true); PlayerRig pr = prefab.GetComponent<PlayerRig>(); // Компоненты для отчёта.
                    Debug.Log($"[LunarBake] Player.prefab saved: children={tr}, body={(pb != null)}, animator={(pb != null && pb.AnimatorComponent != null)}, socket={(pr != null && pr.HandItems != null && pr.HandItems.HandSocket != null)}, network={prefab.GetComponent<Unity.Netcode.NetworkObject>() != null && prefab.GetComponent<CoopPlayerNetwork>() != null}");
                }
            }
            catch (Exception e) { Debug.LogError("[LunarBake] Player prefab failed: " + e); }
            UnityEngine.Object.DestroyImmediate(holder);
        }

        // --- 4. Игровая сцена: запускаем ту же сборку мира в Edit Mode и сохраняем всю иерархию в GameScene.unity ---
        public static void BakeGameScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject root = new GameObject("WorldBootstrap"); WorldBootstrap wb = root.AddComponent<WorldBootstrap>(); // Корень мира.
            wb.startSeed = 1969; wb.planetRadius = 2400f; wb.routeLength = 1800f; wb.materializedScene = true; // Параметры + метка снимка (при Play снимок очищается, чтобы не было дублей).
            try
            {
                MethodInfo start = typeof(WorldBootstrap).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic); // Та же точка сборки, что в игре.
                start.Invoke(wb, null);
            }
            catch (Exception e) { Debug.LogError("[LunarBake] GameScene build failed: " + (e.InnerException ?? e)); }
            // Сохраняем материализованную иерархию (Terrain, свет, чекпоинты, почтоматы, окружение, HUD, броневик, игрок).
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene, GameScenePath);
            int tr = 0, canv = 0, terrains = 0; foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) tr++;
            canv = root.GetComponentsInChildren<Canvas>(true).Length; terrains = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include).Length;
            Debug.Log($"[LunarBake] GameScene materialized: transforms={tr}, terrains={terrains}, canvases={canv}, file={new FileInfo(GameScenePath).Length}B");
        }

        // --- Build Settings: порядок MainMenu → GameScene → LunarVan_Prototype (резервная рантайм-сцена для тестов/сборки) ---
        public static void EnsureBuildSettings()
        {
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MainMenuPath, true),
                new EditorBuildSettingsScene(GameScenePath, true),
                new EditorBuildSettingsScene("Assets/Scenes/LunarVan_Prototype.unity", true)
            };
        }

        // Проверка артефактов запекания и Build Settings (лог для отчёта/тестов).
        public static void ValidateBaked()
        {
            ValidateMenu(); ValidateGame(); ValidatePrefabs(); ValidateBuildSettings();
        }

        public static void ValidateMenu()
        {
            Scene scene = EditorSceneManager.OpenScene(MainMenuPath, OpenSceneMode.Additive);
            try
            {
                MainMenuController menu = UnityEngine.Object.FindFirstObjectByType<MainMenuController>(FindObjectsInactive.Include);
                int buttons = 0, texts = 0, canvases = 0, previewBodies = 0;
                foreach (MainMenuController m in UnityEngine.Object.FindObjectsByType<MainMenuController>(FindObjectsInactive.Include)) { if (m != null && m.gameObject.scene == scene) { menu = m; break; } }
                foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include)) if (c.gameObject.scene == scene) canvases++;
                foreach (UnityEngine.UI.Button b in UnityEngine.Object.FindObjectsByType<UnityEngine.UI.Button>(FindObjectsInactive.Include)) if (b.gameObject.scene == scene) buttons++;
                foreach (UnityEngine.UI.Text t in UnityEngine.Object.FindObjectsByType<UnityEngine.UI.Text>(FindObjectsInactive.Include)) if (t.gameObject.scene == scene) texts++;
                foreach (PlayerBody pb in UnityEngine.Object.FindObjectsByType<PlayerBody>(FindObjectsInactive.Include)) if (pb.gameObject.scene == scene) previewBodies++;
                Debug.Log($"[LunarBake] VALIDATE MainMenu: menu={(menu != null)}, canvases={canvases}, buttons={buttons}, texts={texts}, previewBodies={previewBodies}");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        public static void ValidateGame()
        {
            Scene scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);
            try
            {
                int van = 0, player = 0, ui = 0, canv = 0, terrains = 0, mailboxes = 0, checkpoints = 0;
                foreach (VanRig v in UnityEngine.Object.FindObjectsByType<VanRig>(FindObjectsInactive.Include)) if (v.gameObject.scene == scene) van++;
                foreach (PlayerRig p in UnityEngine.Object.FindObjectsByType<PlayerRig>(FindObjectsInactive.Include)) if (p.gameObject.scene == scene) player++;
                foreach (GameUI u in UnityEngine.Object.FindObjectsByType<GameUI>(FindObjectsInactive.Include)) if (u.gameObject.scene == scene) ui++;
                foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include)) if (c.gameObject.scene == scene) canv++;
                foreach (Terrain t in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include)) if (t.gameObject.scene == scene) terrains++;
                Debug.Log($"[LunarBake] VALIDATE GameScene: van={van}, player={player}, ui={ui}, canvases={canv}, terrains={terrains}, rootObjects={scene.GetRootGameObjects().Length}");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        public static void ValidatePrefabs()
        {
            GameObject rover = AssetDatabase.LoadAssetAtPath<GameObject>(RoverPrefabPath); GameObject player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            Debug.Log($"[LunarBake] VALIDATE Prefabs: rover={(rover != null ? rover.GetComponentsInChildren<Transform>(true).Length + " transforms" : "MISSING")}, player={(player != null ? player.GetComponentsInChildren<Transform>(true).Length + " transforms" : "MISSING")}");
        }

        public static void ValidateBuildSettings()
        {
            string s = ""; bool menu = false, game = false, proto = false;
            foreach (EditorBuildSettingsScene e in EditorBuildSettings.scenes) { s += e.path + (e.enabled ? "[on] " : "[off] "); if (e.path == MainMenuPath) menu = true; if (e.path == GameScenePath) game = true; if (e.path == "Assets/Scenes/LunarVan_Prototype.unity") proto = true; }
            Debug.Log($"[LunarBake] VALIDATE BuildSettings: menu={menu}, game={game}, prototype={proto}, scenes=[{s.Trim()}]");
        }

        // Диагностическая точка входа для командной строки: только префабы (быстрая итерация).
        public static void BakePrefabsOnly() { Directory.CreateDirectory(PrefabDir); BakeRoverPrefab(); BakePlayerPrefab(); AssetDatabase.SaveAssets(); }
    }
}
