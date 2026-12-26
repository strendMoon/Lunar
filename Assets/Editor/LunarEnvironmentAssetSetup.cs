using System.Collections.Generic; // Dictionary/List.
using System.IO; // Directory/File.
using UnityEditor; // AssetDatabase, ModelImporter, PrefabUtility, MenuItem.
using UnityEngine; // GameObject, Material, Renderer.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// v0.45: импорт 6 стилизованных ретро-sci-fi ассетов окружения из Assets/Models/Environment/*.fbx
    /// (AlienTree_01, AlienTree_02, CrystalVein_Cluster, RoadBeacon, PostTerminal, LootCrate),
    /// создание материалов Env* с GPU Instancing (enableInstancing = true) в Resources/Prototype/Environment/Materials
    /// и сохранение префабов в Resources/Prototype/Environment/*.prefab для точечной подмены примитивов карты.
    /// </summary>
    public static class LunarEnvironmentAssetSetup
    {
        public const string ModelDir = "Assets/Models/Environment"; // Исходные FBX (Blender).
        public const string MatDir = "Assets/Resources/Prototype/Environment/Materials"; // Материалы Env* (доступны в рантайме через Resources).
        public const string PrefabDir = "Assets/Resources/Prototype/Environment"; // Префабы ассетов окружения.
        public const string ResourceMatDir = "Prototype/Environment/Materials/"; // Путь материалов для Resources.Load.
        public const string ResourcePrefabDir = "Prototype/Environment/"; // Путь префабов для Resources.Load.
        public static readonly string[] ModelNames = { "AlienTree_01", "AlienTree_02", "CrystalVein_Cluster", "RoadBeacon", "PostTerminal", "LootCrate" };
        public static readonly string[] MaterialNames = {
            "EnvTreeBark", "EnvTreeCanopyA", "EnvTreeCanopyB", "EnvTreeGlowA", "EnvTreeGlowB",
            "EnvCrystalCyan", "EnvCrystalViolet", "EnvCrystalMagenta", "EnvCrystalAmber",
            "EnvRockDark", "EnvRockMid", "EnvMetalRust", "EnvMetalDark", "EnvMetalSteel",
            "EnvOrangeEnamel", "EnvOrangeDark", "EnvHazardYellow", "EnvLampAmber", "EnvLampCyan", "EnvLampRed",
            "EnvPlasticBeige", "EnvConcrete", "EnvRubber", "EnvScreenDark"
        };
        public static string PrefabPathOf(string model) { return PrefabDir + "/" + model + ".prefab"; } // Путь префаба ассета.

        [MenuItem("Lunar Board/Окружение — импортировать Environment/*.fbx и собрать префабы")]
        public static void EnsureAssetsMenu()
        {
            EnsureAssets(); // Ручной запуск из меню.
        }

        // Вызывается из SetupAndTest / BuildWindows / CreateSceneMenu.
        public static void EnsureAssets()
        {
            Directory.CreateDirectory(MatDir); Directory.CreateDirectory(PrefabDir); // Папки (внутри Resources — для рантайма).
            Dictionary<string, Material> mats = EnsureMaterials(); // Материалы Env* с GPU Instancing.
            foreach (string model in ModelNames) // По всем шести ассетам окружения.
            {
                string fbxPath = ModelDir + "/" + model + ".fbx"; // Исходный FBX.
                if (!File.Exists(fbxPath)) { Debug.LogError("[LunarBoard] Не найден FBX окружения: " + fbxPath + " — запустите Tools/Blender/generate_lunar_environment.py"); continue; } // Нет файла.
                AssetDatabase.Refresh(); // Подхватываем FBX.
                ModelImporter mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter; // Импортёр.
                if (mi != null)
                {
                    bool dirty = false; // Нужна переимпортация.
                    if (mi.animationType != ModelImporterAnimationType.None) { mi.animationType = ModelImporterAnimationType.None; dirty = true; }
                    if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
                    if (mi.importCameras) { mi.importCameras = false; dirty = true; }
                    if (mi.importLights) { mi.importLights = false; dirty = true; }
                    if (mi.importBlendShapes) { mi.importBlendShapes = false; dirty = true; }
                    if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
                    if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); }
                }
                GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath); // Модель.
                if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить FBX окружения: " + fbxPath); continue; } // Ошибка.
                GameObject inst = Object.Instantiate(fbx); inst.name = model; inst.transform.position = Vector3.zero; inst.transform.rotation = Quaternion.identity; inst.transform.localScale = Vector3.one; // Временный экземпляр (пивоты узлов RockBase/Core/Shard_*/Lamp сохраняются).
                int remapped = 0, renderers = 0; // Счётчики.
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true)) // Все рендереры.
                {
                    renderers++; // Считаем.
                    string srcName = r.sharedMaterial != null ? r.sharedMaterial.name : ""; // Имя материала из FBX.
                    string key = ResolveMatName(srcName); // Наш материал Env* по имени.
                    if (!string.IsNullOrEmpty(key) && mats.TryGetValue(key, out Material m) && m != null) { r.sharedMaterial = m; remapped++; } // Назначаем общий instanced-материал.
                }
                PrefabUtility.SaveAsPrefabAsset(inst, PrefabPathOf(model)); // Сохраняем префаб.
                Object.DestroyImmediate(inst); // Уборка.
                Debug.Log($"[LunarBoard] LUNAR_ENV_MODEL_OK model={model} renderers={renderers} remapped={remapped} prefab={PrefabPathOf(model)}"); // Лог.
            }
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh(); // Фиксируем ассеты.
            Debug.Log($"[LunarBoard] LUNAR_ENV_ASSETS_OK models={ModelNames.Length} materials={mats.Count} dir={PrefabDir}"); // Метка успеха.
        }

        static string ResolveMatName(string srcName)
        {
            if (string.IsNullOrEmpty(srcName)) return ""; // Пусто.
            string clean = srcName; int dot = clean.IndexOf('.'); if (dot > 0) clean = clean.Substring(0, dot); // Отсекаем возможный суффикс.
            foreach (string key in MaterialNames) if (clean == key) return key; // Точное совпадение.
            string best = ""; foreach (string key in MaterialNames) if (clean.StartsWith(key) && key.Length > best.Length) best = key; // Префикс.
            return best; // Результат.
        }

        static Dictionary<string, Material> EnsureMaterials()
        {
            Dictionary<string, Material> d = new Dictionary<string, Material>(); // Результат.
            Shader lit = Shader.Find("Universal Render Pipeline/Lit"); if (lit == null) lit = Shader.Find("Standard"); // Шейдер URP Lit.
            d["EnvTreeBark"] = MakeMat("EnvTreeBark", lit, new Color(0.10f, 0.09f, 0.15f), 0.00f, 0.22f, null);
            d["EnvTreeCanopyA"] = MakeMat("EnvTreeCanopyA", lit, new Color(0.12f, 0.48f, 0.54f), 0.05f, 0.35f, new Color(0.10f, 0.55f, 0.65f));
            d["EnvTreeCanopyB"] = MakeMat("EnvTreeCanopyB", lit, new Color(0.34f, 0.22f, 0.62f), 0.05f, 0.35f, new Color(0.42f, 0.20f, 0.85f));
            d["EnvTreeGlowA"] = MakeMat("EnvTreeGlowA", lit, new Color(0.45f, 0.92f, 1.00f), 0.00f, 0.40f, new Color(0.45f, 1.45f, 1.85f));
            d["EnvTreeGlowB"] = MakeMat("EnvTreeGlowB", lit, new Color(0.72f, 0.50f, 1.00f), 0.00f, 0.40f, new Color(0.90f, 0.48f, 1.75f));
            d["EnvCrystalCyan"] = MakeMat("EnvCrystalCyan", lit, new Color(0.22f, 0.85f, 1.00f), 0.10f, 0.55f, new Color(0.25f, 1.00f, 1.30f));
            d["EnvCrystalViolet"] = MakeMat("EnvCrystalViolet", lit, new Color(0.62f, 0.32f, 1.00f), 0.10f, 0.50f, new Color(0.55f, 0.25f, 1.20f));
            d["EnvCrystalMagenta"] = MakeMat("EnvCrystalMagenta", lit, new Color(1.00f, 0.34f, 0.72f), 0.10f, 0.50f, new Color(1.10f, 0.25f, 0.70f));
            d["EnvCrystalAmber"] = MakeMat("EnvCrystalAmber", lit, new Color(1.00f, 0.68f, 0.22f), 0.10f, 0.50f, new Color(1.10f, 0.65f, 0.20f));
            d["EnvRockDark"] = MakeMat("EnvRockDark", lit, new Color(0.15f, 0.13f, 0.22f), 0.15f, 0.24f, null);
            d["EnvRockMid"] = MakeMat("EnvRockMid", lit, new Color(0.27f, 0.23f, 0.35f), 0.12f, 0.22f, null);
            d["EnvMetalRust"] = MakeMat("EnvMetalRust", lit, new Color(0.42f, 0.24f, 0.14f), 0.35f, 0.24f, null);
            d["EnvMetalDark"] = MakeMat("EnvMetalDark", lit, new Color(0.10f, 0.11f, 0.14f), 0.45f, 0.30f, null);
            d["EnvMetalSteel"] = MakeMat("EnvMetalSteel", lit, new Color(0.42f, 0.44f, 0.47f), 0.60f, 0.36f, null);
            d["EnvOrangeEnamel"] = MakeMat("EnvOrangeEnamel", lit, new Color(0.86f, 0.32f, 0.08f), 0.15f, 0.45f, null);
            d["EnvOrangeDark"] = MakeMat("EnvOrangeDark", lit, new Color(0.55f, 0.20f, 0.06f), 0.15f, 0.40f, null);
            d["EnvHazardYellow"] = MakeMat("EnvHazardYellow", lit, new Color(0.80f, 0.58f, 0.18f), 0.20f, 0.30f, new Color(0.16f, 0.09f, 0.02f));
            d["EnvLampAmber"] = MakeMat("EnvLampAmber", lit, new Color(1.00f, 0.62f, 0.25f), 0.00f, 0.30f, new Color(2.00f, 0.95f, 0.25f));
            d["EnvLampCyan"] = MakeMat("EnvLampCyan", lit, new Color(0.40f, 0.92f, 1.00f), 0.00f, 0.35f, new Color(0.45f, 1.30f, 1.70f));
            d["EnvLampRed"] = MakeMat("EnvLampRed", lit, new Color(1.00f, 0.30f, 0.20f), 0.00f, 0.30f, new Color(1.30f, 0.28f, 0.14f));
            d["EnvPlasticBeige"] = MakeMat("EnvPlasticBeige", lit, new Color(0.55f, 0.50f, 0.38f), 0.05f, 0.30f, null);
            d["EnvConcrete"] = MakeMat("EnvConcrete", lit, new Color(0.40f, 0.38f, 0.36f), 0.05f, 0.22f, null);
            d["EnvRubber"] = MakeMat("EnvRubber", lit, new Color(0.03f, 0.03f, 0.035f), 0.00f, 0.08f, null);
            d["EnvScreenDark"] = MakeMat("EnvScreenDark", lit, new Color(0.02f, 0.05f, 0.06f), 0.15f, 0.60f, null);
            return d; // Готово.
        }

        static Material MakeMat(string name, Shader sh, Color c, float metallic, float smoothness, Color? emission)
        {
            string path = MatDir + "/" + name + ".mat"; // Путь.
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path); // Существующий.
            if (m == null) { m = new Material(sh) { name = name }; AssetDatabase.CreateAsset(m, path); } // Создаём.
            else if (m.shader != sh) m.shader = sh; // Шейдер.
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); // URP.
            if (m.HasProperty("_Color")) m.SetColor("_Color", c); // Запасной.
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic); // Металличность.
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness); // Гладкость.
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION"); // Свечение.
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value); // Цвет.
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; // GI.
            }
            else { m.DisableKeyword("_EMISSION"); } // Без свечения.
            m.enableInstancing = true; // GPU Instancing обязателен для всех ассетов окружения.
            EditorUtility.SetDirty(m); // Сохраняем.
            return m; // Готово.
        }
    }
}
