using System.Collections.Generic; // Dictionary/List.
using System.IO; // Directory/File.
using UnityEditor; // AssetDatabase, ModelImporter, PrefabUtility, MenuItem.
using UnityEngine; // GameObject, Material, Renderer, Bounds.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// v0.43: импорт стилизованной ретро-кабины LunarRover_Cockpit.fbx (Blender), создание материалов Cockpit*
    /// и сохранение префаба в Resources/Prototype/Vehicle/LunarRover_Cockpit.prefab для рантайм-биндера.
    /// </summary>
    public static class LunarCockpitAssetSetup
    {
        public const string ModelDir = "Assets/Models/Vehicle";
        public const string FbxPath = ModelDir + "/LunarRover_Cockpit.fbx";
        public const string OverheadFbxPath = ModelDir + "/OverheadShutterPanel.fbx";
        public const string MatDir = ModelDir + "/Materials";
        public const string PrefabDir = "Assets/Resources/Prototype/Vehicle";
        public const string PrefabPath = PrefabDir + "/LunarRover_Cockpit.prefab";
        public const string OverheadPrefabPath = PrefabDir + "/OverheadShutterPanel.prefab";
        // v0.60: расширенная палитра Cockpit* (наряду с базовыми 8 материалами v0.43).
        public static readonly string[] MaterialNames = {
            "CockpitMetalDark", "CockpitMetalMid", "CockpitPlasticBeige", "CockpitPlasticOlive", "CockpitSteel", "CockpitRubber",
            "CockpitAmberGlow", "CockpitAmberDim", "CockpitLeather", "CockpitLeatherWarm", "CockpitStitch", "CockpitChrome", "CockpitCopper",
            "CockpitDialFace", "CockpitInk", "CockpitNeedleRed", "CockpitGreenGlow", "CockpitRedGlow", "CockpitCyanGlow", "CockpitGlass",
            "CockpitWireBlack", "CockpitWireRed", "CockpitWireYellow", "CockpitKeyCap", "CockpitKeyGlow"
        };
        public static readonly string[] KeyPartNames = { "DashBody", "DashPanelFrame", "ConsoleFrame", "CrtHousing", "SteeringWheel" };
        public static readonly string[] OverheadPartNames = { "OverheadShutterPanel" };

        [MenuItem("Lunar Board/Кабина — импортировать LunarRover_Cockpit.fbx и собрать prefab")]
        public static void EnsureAssetsMenu()
        {
            EnsureAssets(); // Ручной запуск из меню.
        }

        // v0.60: полный апгрейд — импорт обоих FBX (кабина + потолочная панель), материалы, prefab, пере-запекание префаба/сцены.
        [MenuItem("Tools/Lunar Board/Upgrade Cockpit v0.60 (FBX → prefab → rebake)")]
        [MenuItem("Lunar Board/Upgrade Cockpit v0.60 (FBX → prefab → rebake)")]
        public static void UpgradeCockpitAndRebake()
        {
            EnsureAssets();
            if (File.Exists(OverheadFbxPath)) EnsureOverheadAssets();
            LunarBakeAll.BakeRoverPrefab(); // Подмена визуальных мешей в редактируемом префабе броневика.
            LunarBakeAll.BakeGameScene(); // И в материализованной игровой сцене.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("[LunarBoard] COCKPIT_V060_UPGRADE_OK fbx=cockpit+overhead prefab=rebuilt scene=rebaked");
        }

        // Вызывается из SetupAndTest / BuildWindows / CreateSceneMenu: импорт FBX, материалы, prefab, проверка габаритов.
        public static void EnsureAssets()
        {
            if (!File.Exists(FbxPath)) { Debug.LogError("[LunarBoard] LunarRover_Cockpit.fbx не найден: " + FbxPath + " — запустите Tools/Blender/generate_lunar_cockpit.py"); return; } // Нет FBX.
            Directory.CreateDirectory(MatDir); Directory.CreateDirectory(PrefabDir); // Папки.
            AssetDatabase.Refresh(); // Подхватываем FBX.
            AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate); // v0.63: принудительный реимпорт изменённого FBX (иначе batch-сессия могла собрать prefab из старого кэша).
            ModelImporter mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter; // Импортёр модели.
            if (mi != null)
            {
                bool dirty = false; // Нужна ли переимпортация.
                if (mi.animationType != ModelImporterAnimationType.None) { mi.animationType = ModelImporterAnimationType.None; dirty = true; } // Без анимации.
                if (mi.importAnimation) { mi.importAnimation = false; dirty = true; } // Без клипов.
                if (mi.importCameras) { mi.importCameras = false; dirty = true; } // Без камер.
                if (mi.importLights) { mi.importLights = false; dirty = true; } // Без источников света.
                if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; } // Материалы из FBX.
                if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); } // Переимпортируем.
            }
            Dictionary<string, Material> mats = EnsureMaterials(); // Материалы по именам.
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath); // Модель FBX.
            if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить FBX: " + FbxPath); return; } // Ошибка импорта.
            GameObject inst = Object.Instantiate(fbx); inst.name = "LunarRover_Cockpit"; inst.transform.position = Vector3.zero; inst.transform.rotation = Quaternion.identity; inst.transform.localScale = Vector3.one; // Временный экземпляр.
            int remapped = 0, renderers = 0; // Счётчики.
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true)) // Все рендереры FBX.
            {
                renderers++; // Считаем.
                string srcName = r.sharedMaterial != null ? r.sharedMaterial.name : ""; // Имя материала из FBX.
                string key = ResolveMatName(srcName); // Ищем наш материал по имени.
                if (!string.IsNullOrEmpty(key) && mats.TryGetValue(key, out Material m) && m != null) { r.sharedMaterial = m; remapped++; } // Назначаем чистый материал.
            }
            // Сброс локальных трансформов узлов в ноль: биндер сам прикрепит их к нужным пивотам.
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true)) { t.localPosition = Vector3.zero; t.localRotation = Quaternion.identity; t.localScale = Vector3.one; }
            PrefabUtility.SaveAsPrefabAsset(inst, PrefabPath); // Сохраняем prefab для Resources.Load.
            Object.DestroyImmediate(inst); // Убираем временный объект.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh(); // Фиксируем ассеты.
            LogModelInfo(mats); // Диагностика: габариты, ключевые узлы, материалы.
            Debug.Log($"[LunarBoard] LUNAR_COCKPIT_ASSETS_OK fbx={FbxPath} prefab={PrefabPath} renderers={renderers} remapped={remapped} materials={mats.Count}"); // Метка успеха.
            if (File.Exists(OverheadFbxPath)) EnsureOverheadAssets(); // v0.60: заодно собираем prefab потолочной панели 4×4 с поручнем.
        }

        // v0.60: импорт OverheadShutterPanel.fbx (потолочная панель 4×4 с поручнем) → prefab для рантайм-биндера.
        [MenuItem("Lunar Board/Кабина — импортировать OverheadShutterPanel.fbx и собрать prefab")]
        public static void EnsureOverheadAssets()
        {
            if (!File.Exists(OverheadFbxPath)) { Debug.LogWarning("[LunarBoard] OverheadShutterPanel.fbx не найден: " + OverheadFbxPath + " — запустите Tools/Blender/generate_overhead_panel.py"); return; }
            Directory.CreateDirectory(MatDir); Directory.CreateDirectory(PrefabDir);
            AssetDatabase.Refresh();
            ModelImporter mi = AssetImporter.GetAtPath(OverheadFbxPath) as ModelImporter;
            if (mi != null)
            {
                bool dirty = false;
                if (mi.animationType != ModelImporterAnimationType.None) { mi.animationType = ModelImporterAnimationType.None; dirty = true; }
                if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
                if (mi.importCameras) { mi.importCameras = false; dirty = true; }
                if (mi.importLights) { mi.importLights = false; dirty = true; }
                if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
                if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); }
            }
            Dictionary<string, Material> mats = EnsureMaterials();
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(OverheadFbxPath);
            if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить FBX: " + OverheadFbxPath); return; }
            GameObject inst = Object.Instantiate(fbx); inst.name = "OverheadShutterPanel"; inst.transform.position = Vector3.zero; inst.transform.rotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
            int remapped = 0, renderers = 0;
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                renderers++;
                string srcName = r.sharedMaterial != null ? r.sharedMaterial.name : "";
                string key = ResolveMatName(srcName);
                if (!string.IsNullOrEmpty(key) && mats.TryGetValue(key, out Material m) && m != null) { r.sharedMaterial = m; remapped++; }
            }
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true)) { t.localPosition = Vector3.zero; t.localRotation = Quaternion.identity; t.localScale = Vector3.one; }
            PrefabUtility.SaveAsPrefabAsset(inst, OverheadPrefabPath);
            Object.DestroyImmediate(inst);
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(OverheadPrefabPath); int meshes = 0; bool hasRoot = false; float maxVerts = 0f;
            if (prefab != null)
            {
                foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true)) { meshes++; MeshFilter mf = r.GetComponent<MeshFilter>(); if (mf != null && mf.sharedMesh != null) maxVerts = Mathf.Max(maxVerts, mf.sharedMesh.vertexCount); }
                hasRoot = FindDeep(prefab.transform, "OverheadShutterPanel") != null;
            }
            Debug.Log($"[LunarBoard] OVERHEAD_PANEL_ASSETS_OK fbx={OverheadFbxPath} prefab={OverheadPrefabPath} renderers={renderers} remapped={remapped} meshes={meshes} root={hasRoot} maxVerts={maxVerts:0} materials={mats.Count}");
        }

        static string ResolveMatName(string srcName)
        {
            if (string.IsNullOrEmpty(srcName)) return ""; // Пусто.
            foreach (string key in MaterialNames) if (srcName == key) return key; // Сначала точное совпадение.
            string best = ""; foreach (string key in MaterialNames) if (srcName.StartsWith(key) && key.Length > best.Length) best = key; // Затем самый длинный подходящий префикс.
            return best; // Найденный материал.
        }

        static Dictionary<string, Material> EnsureMaterials()
        {
            Dictionary<string, Material> d = new Dictionary<string, Material>(); // Результат.
            Shader lit = Shader.Find("Universal Render Pipeline/Lit"); if (lit == null) lit = Shader.Find("Standard"); // Шейдер.
            d["CockpitMetalDark"] = MakeMat("CockpitMetalDark", lit, new Color(0.050f, 0.060f, 0.065f), 0.38f, 0.44f, null); // Матовый тёмно-серый металл.
            d["CockpitMetalMid"] = MakeMat("CockpitMetalMid", lit, new Color(0.115f, 0.130f, 0.130f), 0.34f, 0.42f, null); // Серо-зелёный металл.
            d["CockpitPlasticBeige"] = MakeMat("CockpitPlasticBeige", lit, new Color(0.43f, 0.40f, 0.29f), 0.06f, 0.30f, null); // Потёртый бежево-оливковый пластик 80-х.
            d["CockpitPlasticOlive"] = MakeMat("CockpitPlasticOlive", lit, new Color(0.25f, 0.28f, 0.20f), 0.05f, 0.26f, null); // Тёмный оливковый пластик.
            d["CockpitSteel"] = MakeMat("CockpitSteel", lit, new Color(0.46f, 0.47f, 0.43f), 0.82f, 0.62f, null); // Матовая сталь.
            d["CockpitRubber"] = MakeMat("CockpitRubber", lit, new Color(0.022f, 0.025f, 0.027f), 0.0f, 0.08f, null); // Резина.
            d["CockpitAmberGlow"] = MakeMat("CockpitAmberGlow", lit, new Color(1.0f, 0.62f, 0.22f), 0.0f, 0.35f, new Color(1.9f, 0.95f, 0.28f)); // Яркая янтарная подсветка шкал.
            d["CockpitAmberDim"] = MakeMat("CockpitAmberDim", lit, new Color(0.85f, 0.42f, 0.12f), 0.05f, 0.42f, new Color(0.75f, 0.32f, 0.07f)); // Мягкая янтарная подсветка.
            // v0.60: расширенная палитра (кожа/строчка/хром/тёплые шкалы/светящиеся пиктограммы/провода/клавиши/стекло).
            d["CockpitLeather"] = MakeMat("CockpitLeather", lit, new Color(0.070f, 0.052f, 0.040f), 0.0f, 0.26f, null); // Тёмная фактурная кожа/винил торпедо.
            d["CockpitLeatherWarm"] = MakeMat("CockpitLeatherWarm", lit, new Color(0.185f, 0.125f, 0.070f), 0.0f, 0.30f, null); // Тёплая кожа козырька/поручня/брусков.
            d["CockpitStitch"] = MakeMat("CockpitStitch", lit, new Color(0.58f, 0.47f, 0.30f), 0.0f, 0.15f, null); // Нитяная строчка.
            d["CockpitChrome"] = MakeMat("CockpitChrome", lit, new Color(0.74f, 0.76f, 0.78f), 0.95f, 0.84f, null); // Полированный хром.
            d["CockpitCopper"] = MakeMat("CockpitCopper", lit, new Color(0.55f, 0.27f, 0.12f), 0.90f, 0.66f, null); // Медь.
            d["CockpitDialFace"] = MakeMat("CockpitDialFace", lit, new Color(0.80f, 0.74f, 0.56f), 0.0f, 0.52f, new Color(0.28f, 0.20f, 0.10f)); // Тёплое ламповое поле шкалы.
            d["CockpitInk"] = MakeMat("CockpitInk", lit, new Color(0.025f, 0.025f, 0.022f), 0.0f, 0.45f, null); // Тёмные риски/гравировка.
            d["CockpitNeedleRed"] = MakeMat("CockpitNeedleRed", lit, new Color(1.0f, 0.22f, 0.06f), 0.0f, 0.40f, new Color(1.0f, 0.16f, 0.04f)); // Светящаяся стрелка.
            d["CockpitGreenGlow"] = MakeMat("CockpitGreenGlow", lit, new Color(0.20f, 0.95f, 0.45f), 0.0f, 0.30f, new Color(0.16f, 1.55f, 0.50f)); // Зелёные лампы/пиктограммы.
            d["CockpitRedGlow"] = MakeMat("CockpitRedGlow", lit, new Color(1.0f, 0.12f, 0.07f), 0.0f, 0.30f, new Color(1.9f, 0.12f, 0.06f)); // Красные лампы/мастер-кнопка.
            d["CockpitCyanGlow"] = MakeMat("CockpitCyanGlow", lit, new Color(0.28f, 0.86f, 1.0f), 0.0f, 0.32f, new Color(0.2f, 0.95f, 1.65f)); // Бирюзовая подсветка клавиш.
            d["CockpitWireBlack"] = MakeMat("CockpitWireBlack", lit, new Color(0.014f, 0.015f, 0.017f), 0.0f, 0.42f, null); // Чёрный кабель.
            d["CockpitWireRed"] = MakeMat("CockpitWireRed", lit, new Color(0.48f, 0.075f, 0.05f), 0.0f, 0.48f, null); // Красный провод.
            d["CockpitWireYellow"] = MakeMat("CockpitWireYellow", lit, new Color(0.72f, 0.55f, 0.12f), 0.0f, 0.48f, null); // Жёлтый провод.
            d["CockpitKeyCap"] = MakeMat("CockpitKeyCap", lit, new Color(0.032f, 0.036f, 0.045f), 0.15f, 0.58f, null); // Матовый тёмный пластик клавиш.
            d["CockpitKeyGlow"] = MakeMat("CockpitKeyGlow", lit, new Color(1.0f, 0.76f, 0.42f), 0.0f, 0.35f, new Color(1.65f, 0.95f, 0.35f)); // Светящиеся пиктограммы клавиш.
            Material glassMat = MakeMat("CockpitGlass", lit, new Color(0.30f, 0.42f, 0.50f, 1f), 0.10f, 0.96f, null); // Прозрачное стекло шкал (URP Lit Transparent).
            if (glassMat.HasProperty("_Surface")) glassMat.SetFloat("_Surface", 1f);
            if (glassMat.HasProperty("_Blend")) glassMat.SetFloat("_Blend", 0f);
            if (glassMat.HasProperty("_SrcBlend")) glassMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (glassMat.HasProperty("_DstBlend")) glassMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (glassMat.HasProperty("_ZWrite")) glassMat.SetFloat("_ZWrite", 0f);
            glassMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); glassMat.SetOverrideTag("RenderType", "Transparent"); glassMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            if (glassMat.HasProperty("_BaseColor")) glassMat.SetColor("_BaseColor", new Color(0.45f, 0.62f, 0.78f, 0.16f));
            EditorUtility.SetDirty(glassMat);
            d["CockpitGlass"] = glassMat;
            return d; // Готово.
        }

        static Material MakeMat(string name, Shader sh, Color c, float metallic, float smoothness, Color? emission)
        {
            string path = MatDir + "/" + name + ".mat"; // Путь ассета.
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path); // Существующий.
            if (m == null) { m = new Material(sh) { name = name }; AssetDatabase.CreateAsset(m, path); } // Создаём.
            else if (m.shader != sh) m.shader = sh; // Шейдер.
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); // URP.
            if (m.HasProperty("_Color")) m.SetColor("_Color", c); // Запасной.
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic); // Металличность.
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness); // Гладкость.
            // v0.60: материалы кабины Cockpit* — авторская ретро-палитра без PBR-карт (иначе процедурный металл/пластик затемняет кремовый/кожаный тон).
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null); if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", null);
            if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", null); if (m.HasProperty("_MetallicGlossMap")) m.SetTexture("_MetallicGlossMap", null); if (m.HasProperty("_OcclusionMap")) m.SetTexture("_OcclusionMap", null);
            m.DisableKeyword("_NORMALMAP"); m.DisableKeyword("_METALLICSPECGLOSSMAP"); m.DisableKeyword("_OCCLUSIONMAP");
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION"); // Свечение.
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value); // Цвет.
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; // GI.
            }
            EditorUtility.SetDirty(m); // Сохраняем.
            return m; // Готово.
        }

        static void LogModelInfo(Dictionary<string, Material> mats)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath); if (prefab == null) { Debug.LogError("[LunarBoard] Prefab не сохранён: " + PrefabPath); return; } // Нет prefab.
            GameObject inst = Object.Instantiate(prefab); // Временный экземпляр для замеров.
            int meshCount = 0; Bounds b = new Bounds(Vector3.zero, Vector3.zero); bool has = false; // Габариты.
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true)) { if (r == null) continue; meshCount++; Bounds rb = new Bounds(r.transform.position, Vector3.zero); MeshFilter mf = r.GetComponent<MeshFilter>(); Mesh src = (r is MeshRenderer && mf != null) ? mf.sharedMesh : null; if (src != null) { rb = new Bounds(r.transform.TransformPoint(src.bounds.center), Vector3.zero); Vector3 min = src.bounds.min, max = src.bounds.max; for (int c = 0; c < 8; c++) rb.Encapsulate(r.transform.TransformPoint(new Vector3((c & 1) == 0 ? min.x : max.x, (c & 2) == 0 ? min.y : max.y, (c & 4) == 0 ? min.z : max.z))); } if (!has) { b = rb; has = true; } else b.Encapsulate(rb); }
            bool missing = false; foreach (string nm in KeyPartNames) if (FindDeep(inst.transform, nm) == null) { missing = true; Debug.LogWarning("[LunarBoard] В FBX кабины нет узла " + nm); } // Проверка ключевых узлов.
            Debug.Log($"[LunarBoard] LUNAR_COCKPIT_MODEL_INFO meshes={meshCount} boundsSize={b.size} boundsCenter={b.center} missing={missing} mats={mats.Count}"); // Диагностика.
            Object.DestroyImmediate(inst); // Уборка.
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null; // Нет корня.
            if (root.name == name) return root; // Совпадение.
            for (int i = 0; i < root.childCount; i++) { Transform r = FindDeep(root.GetChild(i), name); if (r != null) return r; } // Рекурсивно.
            return null; // Не найдено.
        }
    }
}
