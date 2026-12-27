using System.Collections.Generic; // Dictionary.
using System.IO; // Directory/File.
using UnityEditor; // AssetDatabase, ModelImporter, PrefabUtility, MenuItem.
using UnityEngine; // GameObject, Material, Renderer.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// v0.64/v0.82: импорт инструментов из Blender (Assets/Models/Tools): промышленный резак LaserCutter.fbx (Мультитул/Резак)
    /// и отдельный Гео-сканер GeoScanner.fbx (Сканер) → префабы в Resources/Prototype/HandItems.
    /// Материалы — общие Env*-ассеты (PBR Normal Map + GPU Instancing) из Resources/Prototype/Environment/Materials.
    /// </summary>
    public static class LaserCutterAssetSetup
    {
        public const string FbxPath = "Assets/Models/Tools/LaserCutter.fbx";
        public const string GeoScannerFbxPath = "Assets/Models/Tools/GeoScanner.fbx"; // v0.82: отдельная модель Гео-сканера.
        public const string PrefabDir = "Assets/Resources/Prototype/HandItems";
        public const string PrefabPath = PrefabDir + "/LaserCutter.prefab";
        public const string GeoScannerPrefabPath = PrefabDir + "/GeoScanner.prefab";
        public const string EnvMatDir = "Assets/Resources/Prototype/Environment/Materials";

        [MenuItem("Lunar Board/Инструменты — импортировать LaserCutter.fbx + GeoScanner.fbx и собрать prefab")]
        public static void EnsureAssetsMenu() { EnsureAssets(); }

        public static void EnsureAssets()
        {
            // v0.82: два разных инструмента в руке — Мультитул/Резак (LaserCutter) и Гео-сканер (GeoScanner).
            EnsurePrefab(FbxPath, PrefabPath, "LaserCutter", "LUNAR_LASER_ASSETS_OK", "generate_laser_cutter.py");
            EnsurePrefab(GeoScannerFbxPath, GeoScannerPrefabPath, "GeoScanner", "LUNAR_GEOSCANNER_ASSETS_OK", "generate_geoscanner.py");
        }

        static void EnsurePrefab(string fbxPath, string prefabPath, string rootName, string logTag, string generatorScript)
        {
            if (!File.Exists(fbxPath)) { Debug.LogWarning("[LunarBoard] " + rootName + ".fbx не найден: " + fbxPath + " — запустите Tools/Blender/" + generatorScript + " (остаётся примитив-фолбэк)"); return; }
            Directory.CreateDirectory(PrefabDir);
            AssetDatabase.Refresh();
            AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
            ModelImporter mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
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
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить " + rootName + ".fbx"); return; }
            Dictionary<string, Material> mats = new Dictionary<string, Material>();
            if (AssetDatabase.IsValidFolder(EnvMatDir))
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { EnvMatDir }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid); Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (m != null) { mats[m.name] = m; m.enableInstancing = true; }
                }
            }
            GameObject inst = Object.Instantiate(fbx); inst.name = rootName; inst.transform.position = Vector3.zero; inst.transform.rotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
            int remapped = 0, renderers = 0;
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                renderers++;
                Material src = r.sharedMaterial; if (src == null) continue;
                string clean = src.name; int dot = clean.IndexOf('.'); if (dot > 0) clean = clean.Substring(0, dot);
                Material m = null;
                if (mats.TryGetValue(clean, out Material exact)) m = exact;
                else { string best = ""; foreach (KeyValuePair<string, Material> kv in mats) if (clean.StartsWith(kv.Key) && kv.Key.Length > best.Length) { best = kv.Key; m = kv.Value; } }
                if (m != null) { r.sharedMaterial = m; remapped++; }
            }
            if (File.Exists(prefabPath)) AssetDatabase.DeleteAsset(prefabPath);
            PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
            Object.DestroyImmediate(inst);
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log($"[LunarBoard] {logTag} fbx={fbxPath} prefab={prefabPath} renderers={renderers} remapped={remapped}");
        }
    }
}
