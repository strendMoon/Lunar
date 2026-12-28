using System.Collections.Generic; // Dictionary/List.
using System.IO; // Directory/File.
using UnityEditor; // AssetDatabase, ModelImporter, PrefabUtility, MenuItem.
using UnityEngine; // GameObject, Material, Renderer, Bounds.
using UnityEngine.Rendering; // BlendMode, RenderQueue.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// v0.37: импорт детализированной модели броневика LunarRover_Exterior.fbx (Blender), создание материалов по именам
    /// и сохранение визуального prefab-а в Resources/Prototype/Vehicle/LunarRover_Exterior.prefab для подключения к броневику.
    /// </summary>
    public static class LunarRoverAssetSetup
    {
        public const string ModelDir = "Assets/Models/Vehicle";
        public const string FbxPath = ModelDir + "/LunarRover_Exterior.fbx";
        public const string MatDir = ModelDir + "/Materials";
        public const string PrefabDir = "Assets/Resources/Prototype/Vehicle";
        public const string PrefabPath = PrefabDir + "/LunarRover_Exterior.prefab";
        public static readonly string[] MaterialNames = { "RoverArmor", "RoverArmorDark", "RoverArmorLight", "RoverSteel", "RoverBolt", "RoverChassisDark", "RoverRubber", "RoverGlass", "RoverHeadlight", "RoverAccent", "RoverHazard", "RoverTail" };
        public static readonly string[] KeyPartNames = { "Body", "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR", "SideDoor", "Shutter_0", "Shutter_1", "Shutter_2", "Shutter_3", "Shutter_4", "Shutter_5", "Step1", "Step2", "Step3" };

        [MenuItem("Lunar Board/Броневик — импортировать LunarRover_Exterior.fbx и собрать prefab")]
        public static void EnsureAssetsMenu()
        {
            EnsureAssets(); // Ручной запуск из меню.
        }

        // v0.62: пересборка prefab экстерьера из обновлённого FBX с сохранением PBR-текстур и параметров материалов.
        // Только визуальный prefab Resources/Prototype/Vehicle/LunarRover_Exterior (сцена/интерьер не перезапекаются).
        [MenuItem("Lunar Board/Броневик — пересобрать prefab и PBR (v0.62)")]
        public static void RebuildExteriorV062()
        {
            AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate); // Свежий импорт FBX.
            EnsureAssets(); // Материалы (существующие PBR не перезаписываются) + prefab Resources/Prototype/Vehicle/LunarRover_Exterior.prefab.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("[LunarBoard] LUNAR_ROVER_V062_REBUILD_OK");
        }

        // Вызывается из SetupAndTest / BuildWindows / CreateSceneMenu: импорт FBX, материалы, prefab, проверка габаритов.
        public static void EnsureAssets()
        {
            if (!File.Exists(FbxPath)) { Debug.LogError("[LunarBoard] LunarRover_Exterior.fbx не найден: " + FbxPath + " — запустите Tools/Blender/generate_lunar_rover.py"); return; } // Нет FBX.
            Directory.CreateDirectory(MatDir); Directory.CreateDirectory(PrefabDir); // Папки.
            AssetDatabase.Refresh(); // Подхватываем FBX.
            ModelImporter mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter; // Импортёр модели.
            if (mi != null)
            {
                bool dirty = false; // Нужна ли переимпортация.
                if (mi.animationType != ModelImporterAnimationType.None) { mi.animationType = ModelImporterAnimationType.None; dirty = true; } // Без анимации.
                if (mi.importAnimation) { mi.importAnimation = false; dirty = true; } // Без клипов.
                if (mi.importCameras) { mi.importCameras = false; dirty = true; } // Без камер.
                if (mi.importLights) { mi.importLights = false; dirty = true; } // Без источников света.
                if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; } // Материалы из FBX.
                if (!mi.isReadable) { mi.isReadable = true; dirty = true; } // v0.52: доступ к вершинам/треугольникам для разрезания FBX-двери на створки в рантайме.
                if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); } // Переимпортируем.
            }
            Dictionary<string, Material> mats = EnsureMaterials(); // Материалы по цветам.
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath); // Модель FBX.
            if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить FBX: " + FbxPath); return; } // Ошибка импорта.
            GameObject inst = Object.Instantiate(fbx); inst.name = "LunarRover_Exterior"; inst.transform.position = Vector3.zero; inst.transform.rotation = Quaternion.identity; inst.transform.localScale = Vector3.one; // Временный экземпляр.
            int remapped = 0, renderers = 0; // Счётчики.
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true)) // Все рендереры FBX.
            {
                renderers++; // Считаем.
                string srcName = r.sharedMaterial != null ? r.sharedMaterial.name : ""; // Имя материала из FBX.
                string key = ResolveMatName(srcName); // Ищем наш материал по имени.
                if (!string.IsNullOrEmpty(key) && mats.TryGetValue(key, out Material m) && m != null) { r.sharedMaterial = m; remapped++; } // Назначаем чистый материал.
                if (r is MeshRenderer mr) mr.shadowCastingMode = ShadowCastingMode.On; // Тени.
            }
            PrefabUtility.SaveAsPrefabAsset(inst, PrefabPath); // Сохраняем prefab для Resources.Load.
            Object.DestroyImmediate(inst); // Убираем временный объект.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh(); // Фиксируем ассеты.
            LogModelInfo(mats); // Диагностика: габариты, ключевые узлы, материалы.
            Debug.Log($"[LunarBoard] LUNAR_ROVER_ASSETS_OK fbx={FbxPath} prefab={PrefabPath} renderers={renderers} remapped={remapped} materials={mats.Count}"); // Метка успеха.
        }

        static string ResolveMatName(string srcName)
        {
            if (string.IsNullOrEmpty(srcName)) return ""; // Пусто.
            foreach (string key in MaterialNames) if (srcName == key) return key; // Сначала точное совпадение.
            string best = ""; foreach (string key in MaterialNames) if (srcName.StartsWith(key) && key.Length > best.Length) best = key; // Затем самый длинный подходящий префикс (RoverArmorDark важнее RoverArmor).
            return best; // Найденный материал.
        }

        static Dictionary<string, Material> EnsureMaterials()
        {
            Dictionary<string, Material> d = new Dictionary<string, Material>(); // Результат.
            Shader lit = Shader.Find("Universal Render Pipeline/Lit"); if (lit == null) lit = Shader.Find("Standard"); // Шейдер.
            // v0.42: палитра ретро-универсала — выцветший матовый бирюзово-серый кузов, кремово-оливковая крыша, тёплый янтарь.
            d["RoverArmor"] = MakeMat("RoverArmor", lit, new Color(0.30f, 0.43f, 0.41f), 0.16f, 0.28f, null); // Матовый бирюзово-серый кузов.
            d["RoverArmorDark"] = MakeMat("RoverArmorDark", lit, new Color(0.055f, 0.080f, 0.080f), 0.24f, 0.34f, null); // Тёмный графитово-зелёный низ/решётка.
            d["RoverArmorLight"] = MakeMat("RoverArmorLight", lit, new Color(0.62f, 0.64f, 0.56f), 0.12f, 0.38f, null); // Тёплый кремово-оливковый верх/крыша/ящики.
            d["RoverSteel"] = MakeMat("RoverSteel", lit, new Color(0.55f, 0.57f, 0.56f), 0.82f, 0.58f, null); // Матовый хром/сталь.
            d["RoverBolt"] = MakeMat("RoverBolt", lit, new Color(0.64f, 0.66f, 0.64f), 0.80f, 0.58f, null); // Светлая сталь молдингов (не болты-точки).
            d["RoverChassisDark"] = MakeMat("RoverChassisDark", lit, new Color(0.025f, 0.032f, 0.036f), 0.22f, 0.22f, null); // Шасси/протектор/колёсные ниши.
            d["RoverRubber"] = MakeMat("RoverRubber", lit, new Color(0.022f, 0.025f, 0.028f), 0.0f, 0.06f, null); // Мягкая матовая резина шин.
            d["RoverGlass"] = MakeGlass("RoverGlass", new Color(0.62f, 0.78f, 0.86f, 0.10f)); // v1.37: заметно прозрачнее (alpha 0.10 вместо 0.30), лёгкий холодный оттенок не затемняет обзор.
            d["RoverHeadlight"] = MakeMat("RoverHeadlight", lit, new Color(1.0f, 0.90f, 0.70f), 0.0f, 0.25f, new Color(2.2f, 1.45f, 0.72f)); // v0.65: 4 тёплые круглые фары — ярче emission, чтобы линзы читались как 4 светящихся круга без объёмного столба.
            d["RoverAccent"] = MakeMat("RoverAccent", lit, new Color(0.90f, 0.40f, 0.09f), 0.12f, 0.45f, new Color(0.05f, 0.018f, 0.0f)); // Янтарно-оранжевая полоса вдоль борта.
            d["RoverHazard"] = MakeMat("RoverHazard", lit, new Color(0.97f, 0.66f, 0.16f), 0.08f, 0.45f, new Color(0.32f, 0.18f, 0.02f)); // Тёплые янтарные маркеры.
            d["RoverTail"] = MakeMat("RoverTail", lit, new Color(0.82f, 0.09f, 0.07f), 0.0f, 0.3f, new Color(0.85f, 0.05f, 0.03f)); // Задние фонари.
            return d; // Готово.
        }

        static Material MakeMat(string name, Shader sh, Color c, float metallic, float smoothness, Color? emission)
        {
            string path = MatDir + "/" + name + ".mat"; // Путь ассета.
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path); // Существующий.
            if (m == null) { m = new Material(sh) { name = name }; AssetDatabase.CreateAsset(m, path); } // Создаём.
            else if (m.shader != sh) { m.shader = sh; EditorUtility.SetDirty(m); } // Шейдер.
            // v0.62: существующий материал с PBR-картой (v0.59) не перезаписываем — сохраняем его цвета/металличность/глянец/эмиссию.
            bool pbrPreserve = m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null; // Уже настроен PBR-профиль.
            if (!pbrPreserve)
            {
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); // URP.
                if (m.HasProperty("_Color")) m.SetColor("_Color", c); // Запасной.
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic); // Металличность.
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness); // Гладкость.
                if (emission.HasValue)
                {
                    if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value); // Цвет свечения.
                    m.EnableKeyword("_EMISSION"); // Свечение (URP Lit).
                    EnsureSerializedKeyword(m, "_EMISSION", true); // v0.65: гарантированно сохраняем ключ _EMISSION в m_ValidKeywords (иначе линзы фар не светятся в сборке/сцене).
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; // GI.
                }
                else { m.DisableKeyword("_EMISSION"); EnsureSerializedKeyword(m, "_EMISSION", false); } // Без свечения.
                EditorUtility.SetDirty(m); // Сохраняем изменения.
            }
            return m; // Готово.
        }

        // v0.65: надёжно правит m_ValidKeywords материала через SerializedObject (EnableKeyword в batch-редакторе не всегда сериализуется).
        static void EnsureSerializedKeyword(Material m, string keyword, bool on)
        {
            if (m == null) return; // Нет материала.
            SerializedObject so = new SerializedObject(m); // Сериализованное представление.
            SerializedProperty arr = so.FindProperty("m_ValidKeywords"); // Список валидных ключей.
            if (arr == null || !arr.isArray) return; // Нет свойства.
            bool has = false; for (int i = 0; i < arr.arraySize; i++) if (arr.GetArrayElementAtIndex(i).stringValue == keyword) { has = true; break; } // Уже есть?
            if (on && !has) { arr.InsertArrayElementAtIndex(arr.arraySize); arr.GetArrayElementAtIndex(arr.arraySize - 1).stringValue = keyword; so.ApplyModifiedPropertiesWithoutUndo(); } // Добавляем.
            else if (!on && has) { for (int i = arr.arraySize - 1; i >= 0; i--) if (arr.GetArrayElementAtIndex(i).stringValue == keyword) arr.DeleteArrayElementAtIndex(i); so.ApplyModifiedPropertiesWithoutUndo(); } // Удаляем.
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

        static void LogModelInfo(Dictionary<string, Material> mats)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath); if (prefab == null) { Debug.LogError("[LunarBoard] Prefab не сохранён: " + PrefabPath); return; } // Нет prefab.
            GameObject inst = Object.Instantiate(prefab); // Временный экземпляр для замеров.
            Bounds b = new Bounds(Vector3.zero, Vector3.zero); bool has = false; int meshCount = 0; // Габариты.
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true)) { if (r == null) continue; if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds); meshCount++; } // Объединяем.
            bool missing = false; foreach (string nm in KeyPartNames) if (inst.transform.Find(nm) == null && FindDeep(inst.transform, nm) == null) { missing = true; Debug.LogWarning("[LunarBoard] В FBX нет узла " + nm); } // Проверка узлов.
            Transform wfl = FindDeep(inst.transform, "Wheel_FL"); Transform door = FindDeep(inst.transform, "SideDoor"); Transform body = FindDeep(inst.transform, "Body"); // Ключевые узлы.
            Debug.Log($"[LunarBoard] LUNAR_ROVER_MODEL_INFO meshes={meshCount} boundsSize={b.size} boundsCenter={b.center} missing={missing} body={(body != null ? body.localPosition.ToString() : "null")} wheelFL={(wfl != null ? wfl.localPosition.ToString() : "null")} door={(door != null ? door.localPosition.ToString() : "null")} mats={mats.Count}"); // Лог.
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
