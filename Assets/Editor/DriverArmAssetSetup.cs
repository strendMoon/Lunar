using System.Collections.Generic; // Dictionary.
using System.IO; // File/Directory.
using UnityEditor; // AssetDatabase, ModelImporter, PrefabUtility, MenuItem.
using UnityEngine; // GameObject, Material, Renderer.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// v0.66: импорт Blender-моделей рук водителя (DriverHand.fbx — тактическая перчатка с 5 пальцами,
    /// обхватывающая обод руля; DriverSleeve.fbx — гладкий рукав для IK-сегментов) → префабы в Resources/Prototype/Vehicle.
    /// Материалы ремапятся на общие Char* (PBR Normal Map) и затем переопределяются в VanRig.BuildDriveArms.
    /// </summary>
    public static class DriverArmAssetSetup
    {
        public const string ModelDir = "Assets/Models/Character";
        public const string PrefabDir = "Assets/Resources/Prototype/Vehicle";
        public const string CharMatDir = "Assets/Resources/Prototype/Character/Materials";
        static readonly string[] Models = { "DriverHand", "DriverSleeve" };

        [MenuItem("Lunar Board/Руки водителя — импортировать DriverHand/DriverSleeve.fbx и собрать префабы")]
        public static void EnsureAssetsMenu() { EnsureAssets(); }

        public static void EnsureAssets()
        {
            Directory.CreateDirectory(PrefabDir);
            Dictionary<string, Material> mats = new Dictionary<string, Material>();
            foreach (string g in AssetDatabase.FindAssets("t:Material", new[] { CharMatDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g); Material m = AssetDatabase.LoadAssetAtPath<Material>(p); if (m != null) mats[m.name] = m;
            }
            foreach (string model in Models)
            {
                string fbxPath = ModelDir + "/" + model + ".fbx"; if (!File.Exists(fbxPath)) { Debug.LogWarning("[LunarBoard] Нет FBX рук водителя: " + fbxPath + " — запустите Tools/Blender/generate_driver_arms.py"); continue; }
                AssetDatabase.Refresh(); AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
                ModelImporter mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (mi != null)
                {
                    bool dirty = false;
                    if (mi.animationType != ModelImporterAnimationType.None) { mi.animationType = ModelImporterAnimationType.None; dirty = true; }
                    if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
                    if (mi.importCameras) { mi.importCameras = false; dirty = true; }
                    if (mi.importLights) { mi.importLights = false; dirty = true; }
                    if (mi.importBlendShapes) { mi.importBlendShapes = false; dirty = true; }
                    if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
                    if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); }
                }
                GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath); if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить " + fbxPath); continue; }
                GameObject inst = Object.Instantiate(fbx); inst.name = model; inst.transform.position = Vector3.zero; inst.transform.rotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
                int remapped = 0, renderers = 0;
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    renderers++; string src = r.sharedMaterial != null ? r.sharedMaterial.name : "";
                    Material target = null;
                    if (src.StartsWith("DriverGlove") || src.StartsWith("PalmPad")) target = Mat(mats, "CharGlove");
                    else if (src.StartsWith("DriverSuit") || src.StartsWith("SleeveFolds")) target = Mat(mats, "CharJacket");
                    else if (src.StartsWith("DriverTrim") || src.StartsWith("CuffAccent")) target = Mat(mats, "CharHazard");
                    else target = Mat(mats, "CharSuitDark");
                    if (target != null) { r.sharedMaterial = target; remapped++; }
                }
                string prefabPath = PrefabDir + "/" + model + ".prefab";
                if (File.Exists(prefabPath)) AssetDatabase.DeleteAsset(prefabPath);
                PrefabUtility.SaveAsPrefabAsset(inst, prefabPath); Object.DestroyImmediate(inst);
                Debug.Log($"[LunarBoard] LUNAR_DRIVER_ARM_MODEL_OK model={model} renderers={renderers} remapped={remapped} prefab={prefabPath}");
            }
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("[LunarBoard] LUNAR_DRIVER_ARMS_ASSETS_OK models=" + Models.Length + " dir=" + PrefabDir);
        }

        static Material Mat(Dictionary<string, Material> d, string name) { d.TryGetValue(name, out Material m); return m; }
    }
}
