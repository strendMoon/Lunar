using System.Collections.Generic; // Dictionary/List.
using System.IO; // Directory/File.
using UnityEditor; // AssetDatabase, ModelImporter, PrefabUtility, MenuItem.
using UnityEngine; // GameObject, Material, Renderer, Bounds.
using UnityEngine.Rendering; // BlendMode, RenderQueue.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// v0.44: импорт 6 стилизованных ретро-индустриальных модулей салона из Assets/Models/Vehicle/Interior/*.fbx,
    /// создание материалов Interior* и сохранение префабов в Resources/Prototype/Interior/*.prefab.
    /// </summary>
    public static class LunarInteriorAssetSetup
    {
        public const string ModelDir = "Assets/Models/Vehicle/Interior";
        public const string MatDir = "Assets/Models/Vehicle/Materials";
        public const string PrefabDir = "Assets/Resources/Prototype/Interior";
        public static readonly string[] ModelNames = { "Workbench", "CrystalReactor", "DynamoCrank", "CassetteDeck", "FuseBox", "PilotSeat" };
        public static readonly string[] MaterialNames = {
            "InteriorMetalDark", "InteriorMetalMid", "InteriorSteel", "InteriorPlasticBeige", "InteriorPlasticOlive",
            "InteriorRubber", "InteriorCopper", "InteriorGlass", "InteriorScreenWarm", "InteriorAmberGlow",
            "InteriorAmberDim", "InteriorHazardYellow", "InteriorSeatVinyl", "InteriorSeatRib", "InteriorDialDark", "InteriorRed"
        };
        public static string PrefabPathOf(string model) { return PrefabDir + "/" + model + ".prefab"; } // Путь префаба модуля.

        [MenuItem("Lunar Board/Салон — импортировать Interior/*.fbx и собрать префабы")]
        public static void EnsureAssetsMenu()
        {
            EnsureAssets(); // Ручной запуск из меню.
        }

        // Вызывается из SetupAndTest / BuildWindows / CreateSceneMenu.
        public static void EnsureAssets()
        {
            Directory.CreateDirectory(MatDir); Directory.CreateDirectory(PrefabDir); // Папки.
            Dictionary<string, Material> mats = EnsureMaterials(); // Материалы Interior*.
            foreach (string model in ModelNames) // По всем шести модулям.
            {
                string fbxPath = ModelDir + "/" + model + ".fbx"; // Исходный FBX.
                if (!File.Exists(fbxPath)) { Debug.LogError("[LunarBoard] Не найден FBX модуля салона: " + fbxPath + " — запустите Tools/Blender/generate_lunar_interior.py"); continue; } // Нет файла.
                AssetDatabase.Refresh(); // Подхватываем FBX.
                // v0.61: если FBX новее префаба (модели перегенерированы в Blender) — принудительно переимпортируем FBX.
                string prefabPathEarly = PrefabPathOf(model); // Путь префаба.
                if (!File.Exists(prefabPathEarly) || File.GetLastWriteTimeUtc(fbxPath) > File.GetLastWriteTimeUtc(prefabPathEarly)) { AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate); AssetDatabase.Refresh(); }
                ModelImporter mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter; // Импортёр.
                if (mi != null)
                {
                    bool dirty = false; // Нужна переимпортация.
                    if (mi.animationType != ModelImporterAnimationType.None) { mi.animationType = ModelImporterAnimationType.None; dirty = true; }
                    if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
                    if (mi.importCameras) { mi.importCameras = false; dirty = true; }
                    if (mi.importLights) { mi.importLights = false; dirty = true; }
                    if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
                    if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); }
                }
                GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath); // Модель.
                if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить FBX: " + fbxPath); continue; } // Ошибка.
                GameObject inst = Object.Instantiate(fbx); inst.name = model; inst.transform.position = Vector3.zero; inst.transform.rotation = Quaternion.identity; inst.transform.localScale = Vector3.one; // Временный экземпляр.
                int remapped = 0, renderers = 0; // Счётчики.
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true)) // Все рендереры.
                {
                    renderers++; // Считаем.
                    string srcName = r.sharedMaterial != null ? r.sharedMaterial.name : ""; // Имя материала.
                    string key = ResolveMatName(srcName); // Наш материал по имени.
                    if (!string.IsNullOrEmpty(key) && mats.TryGetValue(key, out Material m) && m != null) { r.sharedMaterial = m; remapped++; } // Назначаем.
                }
                // ВАЖНО: локальные трансформы узлов НЕ сбрасываем — у DynamoCrank.fbx/CassetteDeck.fbx есть дочерние пивоты
                // CrankHandle и CassetteDoor, которые должны сохранить свои позиции для вращения/открытия.
                PrefabUtility.SaveAsPrefabAsset(inst, PrefabPathOf(model)); // Сохраняем префаб.
                Object.DestroyImmediate(inst); // Уборка.
                Debug.Log($"[LunarBoard] LUNAR_INTERIOR_MODEL_OK model={model} renderers={renderers} remapped={remapped} prefab={PrefabPathOf(model)}"); // Лог.
            }
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh(); // Фиксируем ассеты.
            Debug.Log($"[LunarBoard] LUNAR_INTERIOR_ASSETS_OK models={ModelNames.Length} materials={mats.Count} dir={PrefabDir}"); // Метка успеха.
        }

        static string ResolveMatName(string srcName)
        {
            if (string.IsNullOrEmpty(srcName)) return ""; // Пусто.
            foreach (string key in MaterialNames) if (srcName == key) return key; // Точное совпадение.
            string best = ""; foreach (string key in MaterialNames) if (srcName.StartsWith(key) && key.Length > best.Length) best = key; // Префикс.
            return best; // Результат.
        }

        static Dictionary<string, Material> EnsureMaterials()
        {
            Dictionary<string, Material> d = new Dictionary<string, Material>(); // Результат.
            Shader lit = Shader.Find("Universal Render Pipeline/Lit"); if (lit == null) lit = Shader.Find("Standard"); // Шейдер.
            d["InteriorMetalDark"] = MakeMat("InteriorMetalDark", lit, new Color(0.055f, 0.060f, 0.065f), 0.40f, 0.44f, null);
            d["InteriorMetalMid"] = MakeMat("InteriorMetalMid", lit, new Color(0.115f, 0.135f, 0.135f), 0.34f, 0.44f, null);
            d["InteriorSteel"] = MakeMat("InteriorSteel", lit, new Color(0.50f, 0.52f, 0.50f), 0.82f, 0.64f, null);
            d["InteriorPlasticBeige"] = MakeMat("InteriorPlasticBeige", lit, new Color(0.42f, 0.39f, 0.28f), 0.06f, 0.30f, null);
            d["InteriorPlasticOlive"] = MakeMat("InteriorPlasticOlive", lit, new Color(0.24f, 0.28f, 0.19f), 0.05f, 0.26f, null);
            d["InteriorRubber"] = MakeMat("InteriorRubber", lit, new Color(0.022f, 0.025f, 0.027f), 0.0f, 0.08f, null);
            d["InteriorCopper"] = MakeMat("InteriorCopper", lit, new Color(0.74f, 0.34f, 0.12f), 0.85f, 0.70f, null);
            d["InteriorGlass"] = MakeGlass("InteriorGlass", new Color(0.35f, 0.56f, 0.62f, 0.28f));
            d["InteriorScreenWarm"] = MakeMat("InteriorScreenWarm", lit, new Color(0.95f, 0.55f, 0.20f), 0.0f, 0.35f, new Color(2.0f, 0.95f, 0.28f));
            d["InteriorAmberGlow"] = MakeMat("InteriorAmberGlow", lit, new Color(1.0f, 0.66f, 0.22f), 0.0f, 0.35f, new Color(1.8f, 0.85f, 0.22f));
            d["InteriorAmberDim"] = MakeMat("InteriorAmberDim", lit, new Color(0.78f, 0.38f, 0.10f), 0.05f, 0.42f, new Color(0.65f, 0.25f, 0.05f));
            d["InteriorHazardYellow"] = MakeMat("InteriorHazardYellow", lit, new Color(0.95f, 0.70f, 0.16f), 0.12f, 0.40f, new Color(0.18f, 0.10f, 0.02f));
            d["InteriorSeatVinyl"] = MakeMat("InteriorSeatVinyl", lit, new Color(0.10f, 0.25f, 0.26f), 0.05f, 0.22f, null);
            d["InteriorSeatRib"] = MakeMat("InteriorSeatRib", lit, new Color(0.15f, 0.34f, 0.34f), 0.05f, 0.28f, null);
            d["InteriorDialDark"] = MakeMat("InteriorDialDark", lit, new Color(0.025f, 0.035f, 0.040f), 0.15f, 0.45f, null);
            d["InteriorRed"] = MakeMat("InteriorRed", lit, new Color(0.75f, 0.10f, 0.08f), 0.05f, 0.35f, new Color(0.35f, 0.04f, 0.02f));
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
            EditorUtility.SetDirty(m); // Сохраняем.
            return m; // Готово.
        }

        static Material MakeGlass(string name, Color c)
        {
            string path = MatDir + "/" + name + ".mat"; // Путь.
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); if (unlit == null) unlit = Shader.Find("Sprites/Default"); // Unlit.
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path); // Существующий.
            if (m == null) { m = new Material(unlit) { name = name }; AssetDatabase.CreateAsset(m, path); } else if (m.shader != unlit) m.shader = unlit; // Создаём/обновляем.
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); if (m.HasProperty("_Color")) m.SetColor("_Color", c); // Цвет.
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f); // Transparent.
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f); // Alpha.
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); // Смешивание.
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f); // Без записи глубины.
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = (int)RenderQueue.Transparent; // Прозрачный.
            m.SetShaderPassEnabled("DepthOnly", false); m.SetShaderPassEnabled("DepthNormals", false); // Без Depth-проходов.
            EditorUtility.SetDirty(m); return m; // Готово.
        }
    }
}
