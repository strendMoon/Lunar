using System.Collections.Generic; // Dictionary/List.
using System.IO; // Directory/File.
using UnityEditor; // AssetDatabase, ModelImporter, PrefabUtility, MenuItem.
using UnityEngine; // GameObject, Material, Renderer.

namespace LunarVan.EditorTools
{
    /// <summary>
    /// v0.69: импорт детализированных моделей ресурсов и лута из Assets/Models/Resources/*.fbx (Blender):
    /// CrystalVein, CrystalShard, TechScrap, EnergyCell, AirFilter, Cassette, LootCrate, ProbeWreck,
    /// а также IceChunk, PlankBundle, PolymerRoll (чтобы вдоль трассы не осталось примитивных ресурсов).
    /// Создаёт материалы Res* (URP Lit + PBR Normal/Mask/AO + Emission + GPU Instancing) и префабы
    /// в Resources/Prototype/Resources для спавнеров, инвентаря/рук и обломков POI.
    /// </summary>
    public static class LunarResourcesAssetSetup
    {
        public const string ModelDir = "Assets/Models/Resources"; // Исходные FBX (Blender).
        public const string PrefabDir = "Assets/Resources/Prototype/Resources"; // Префабы в Resources.
        public const string MatDir = PrefabDir + "/Materials"; // Материалы Res*.
        public static readonly string[] ModelNames = {
            "CrystalVein", "CrystalShard", "TechScrap", "EnergyCell", "AirFilter", "Cassette", "LootCrate", "ProbeWreck",
            "IceChunk", "PlankBundle", "PolymerRoll"
        };
        public static readonly string[] MaterialNames = {
            "ResCrystalTeal", "ResCrystalViolet", "ResCrystalGlass", "ResCrystalFracture", "ResCrystalDeep",
            "ResIceBlue", "ResIceGlass", "ResRockDark", "ResRockMid",
            "ResMetalRust", "ResMetalDark", "ResMetalSteel", "ResCopper", "ResGoldFoil",
            "ResCircuitGreen", "ResCircuitGold", "ResRubber", "ResPlasticBeige", "ResPlasticDark",
            "ResOrangeEnamel", "ResOrangeDark", "ResHazardYellow",
            "ResLampAmber", "ResLampCyan", "ResLampRed", "ResLampGreen", "ResScreenDark",
            "ResSolarBlue", "ResBatteryTeal", "ResBatteryDark", "ResTapeBrown", "ResLabelCream",
            "ResGlassDark", "ResWood", "ResPolymerBlue"
        };

        [MenuItem("Lunar Board/Ресурсы — импортировать Resources/*.fbx и собрать префабы")]
        public static void EnsureAssetsMenu() { EnsureAssets(); }

        public static void EnsureAssets()
        {
            Directory.CreateDirectory(PrefabDir); Directory.CreateDirectory(MatDir);
            Dictionary<string, Material> mats = EnsureMaterials();
            foreach (string model in ModelNames)
            {
                string fbxPath = ModelDir + "/" + model + ".fbx";
                if (!File.Exists(fbxPath)) { Debug.LogError("[LunarBoard] Не найден FBX ресурса: " + fbxPath + " — запустите Tools/Blender/generate_lunar_resources.py"); continue; }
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
                    if (mi.importBlendShapes) { mi.importBlendShapes = false; dirty = true; }
                    if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
                    if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); }
                }
                GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить FBX ресурса: " + fbxPath); continue; }
                GameObject inst = Object.Instantiate(fbx); inst.name = model; inst.transform.position = Vector3.zero; inst.transform.rotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
                int remapped = 0, renderers = 0, missing = 0;
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    renderers++;
                    Material[] shared = r.sharedMaterials;
                    for (int k = 0; k < shared.Length; k++)
                    {
                        Material src = shared[k]; if (src == null) continue;
                        string clean = src.name; int dot = clean.IndexOf('.'); if (dot > 0) clean = clean.Substring(0, dot);
                        Material m = null;
                        if (mats.TryGetValue(clean, out Material exact)) m = exact;
                        else
                        {
                            string best = ""; foreach (KeyValuePair<string, Material> kv in mats) if (clean.StartsWith(kv.Key) && kv.Key.Length > best.Length) { best = kv.Key; m = kv.Value; }
                        }
                        if (m != null) { shared[k] = m; remapped++; } else missing++;
                    }
                    r.sharedMaterials = shared;
                }
                string prefabPath = PrefabDir + "/" + model + ".prefab";
                if (File.Exists(prefabPath)) AssetDatabase.DeleteAsset(prefabPath);
                PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
                Object.DestroyImmediate(inst);
                Debug.Log($"[LunarBoard] LUNAR_RES_MODEL_OK model={model} renderers={renderers} remapped={remapped} missing={missing} prefab={prefabPath}");
            }
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log($"[LunarBoard] LUNAR_RES_ASSETS_OK models={ModelNames.Length} materials={mats.Count} dir={PrefabDir}");
        }

        static Dictionary<string, Material> EnsureMaterials()
        {
            Dictionary<string, Material> d = new Dictionary<string, Material>();
            Shader lit = Shader.Find("Universal Render Pipeline/Lit"); if (lit == null) lit = Shader.Find("Standard");
            d["ResCrystalTeal"] = MakeMat("ResCrystalTeal", lit, new Color(0.12f, 0.78f, 0.88f), 0.05f, 0.55f, new Color(0.25f, 1.55f, 1.80f));
            d["ResCrystalViolet"] = MakeMat("ResCrystalViolet", lit, new Color(0.50f, 0.24f, 0.92f), 0.05f, 0.52f, new Color(0.95f, 0.38f, 1.85f));
            d["ResCrystalFracture"] = MakeMat("ResCrystalFracture", lit, new Color(0.05f, 0.17f, 0.20f), 0.20f, 0.38f, new Color(0.05f, 0.55f, 0.68f));
            d["ResCrystalDeep"] = MakeMat("ResCrystalDeep", lit, new Color(0.08f, 0.28f, 0.36f), 0.10f, 0.40f, new Color(0.08f, 0.78f, 0.96f));
            Material cg = MakeMat("ResCrystalGlass", lit, new Color(0.35f, 0.90f, 1.00f, 0.34f), 0.05f, 0.70f, new Color(0.32f, 1.15f, 1.50f));
            SetupTransparent(cg); d["ResCrystalGlass"] = cg;
            d["ResIceBlue"] = MakeMat("ResIceBlue", lit, new Color(0.45f, 0.78f, 0.92f), 0.05f, 0.48f, new Color(0.12f, 0.42f, 0.62f));
            Material ig = MakeMat("ResIceGlass", lit, new Color(0.60f, 0.88f, 1.00f, 0.38f), 0.03f, 0.72f, new Color(0.16f, 0.50f, 0.78f));
            SetupTransparent(ig); d["ResIceGlass"] = ig;
            d["ResRockDark"] = MakeMat("ResRockDark", lit, new Color(0.18f, 0.16f, 0.25f), 0.12f, 0.30f, null);
            d["ResRockMid"] = MakeMat("ResRockMid", lit, new Color(0.30f, 0.27f, 0.38f), 0.10f, 0.30f, null);
            d["ResMetalRust"] = MakeMat("ResMetalRust", lit, new Color(0.44f, 0.25f, 0.15f), 0.38f, 0.34f, null);
            d["ResMetalDark"] = MakeMat("ResMetalDark", lit, new Color(0.10f, 0.11f, 0.14f), 0.48f, 0.40f, null);
            d["ResMetalSteel"] = MakeMat("ResMetalSteel", lit, new Color(0.43f, 0.45f, 0.48f), 0.62f, 0.38f, null);
            d["ResCopper"] = MakeMat("ResCopper", lit, new Color(0.76f, 0.36f, 0.16f), 0.82f, 0.40f, null);
            d["ResGoldFoil"] = MakeMat("ResGoldFoil", lit, new Color(0.76f, 0.56f, 0.18f), 0.72f, 0.36f, null);
            d["ResCircuitGreen"] = MakeMat("ResCircuitGreen", lit, new Color(0.04f, 0.24f, 0.15f), 0.22f, 0.42f, null);
            d["ResCircuitGold"] = MakeMat("ResCircuitGold", lit, new Color(0.85f, 0.65f, 0.22f), 0.78f, 0.38f, null);
            d["ResRubber"] = MakeMat("ResRubber", lit, new Color(0.03f, 0.03f, 0.035f), 0.00f, 0.12f, null);
            d["ResPlasticBeige"] = MakeMat("ResPlasticBeige", lit, new Color(0.62f, 0.58f, 0.48f), 0.05f, 0.34f, null);
            d["ResPlasticDark"] = MakeMat("ResPlasticDark", lit, new Color(0.07f, 0.08f, 0.10f), 0.10f, 0.38f, null);
            d["ResOrangeEnamel"] = MakeMat("ResOrangeEnamel", lit, new Color(0.88f, 0.34f, 0.08f), 0.15f, 0.42f, null);
            d["ResOrangeDark"] = MakeMat("ResOrangeDark", lit, new Color(0.55f, 0.20f, 0.06f), 0.15f, 0.42f, null);
            d["ResHazardYellow"] = MakeMat("ResHazardYellow", lit, new Color(0.82f, 0.60f, 0.18f), 0.20f, 0.36f, new Color(0.14f, 0.08f, 0.02f));
            d["ResLampAmber"] = MakeMat("ResLampAmber", lit, new Color(1.00f, 0.62f, 0.25f), 0.00f, 0.28f, new Color(2.20f, 1.00f, 0.25f));
            d["ResLampCyan"] = MakeMat("ResLampCyan", lit, new Color(0.40f, 0.92f, 1.00f), 0.00f, 0.28f, new Color(0.45f, 1.35f, 1.80f));
            d["ResLampRed"] = MakeMat("ResLampRed", lit, new Color(1.00f, 0.30f, 0.20f), 0.00f, 0.28f, new Color(1.35f, 0.28f, 0.14f));
            d["ResLampGreen"] = MakeMat("ResLampGreen", lit, new Color(0.30f, 1.00f, 0.50f), 0.00f, 0.28f, new Color(0.25f, 1.40f, 0.55f));
            d["ResScreenDark"] = MakeMat("ResScreenDark", lit, new Color(0.02f, 0.05f, 0.06f), 0.15f, 0.55f, null);
            d["ResSolarBlue"] = MakeMat("ResSolarBlue", lit, new Color(0.04f, 0.12f, 0.36f), 0.45f, 0.55f, new Color(0.02f, 0.08f, 0.22f));
            d["ResBatteryTeal"] = MakeMat("ResBatteryTeal", lit, new Color(0.08f, 0.42f, 0.48f), 0.35f, 0.44f, null);
            d["ResBatteryDark"] = MakeMat("ResBatteryDark", lit, new Color(0.08f, 0.10f, 0.13f), 0.30f, 0.36f, null);
            d["ResTapeBrown"] = MakeMat("ResTapeBrown", lit, new Color(0.20f, 0.11f, 0.06f), 0.00f, 0.36f, null);
            d["ResLabelCream"] = MakeMat("ResLabelCream", lit, new Color(0.85f, 0.80f, 0.65f), 0.00f, 0.32f, null);
            d["ResGlassDark"] = MakeMat("ResGlassDark", lit, new Color(0.03f, 0.06f, 0.08f), 0.10f, 0.72f, null);
            d["ResWood"] = MakeMat("ResWood", lit, new Color(0.48f, 0.30f, 0.14f), 0.00f, 0.32f, null);
            d["ResPolymerBlue"] = MakeMat("ResPolymerBlue", lit, new Color(0.12f, 0.42f, 0.68f), 0.05f, 0.38f, null);
            foreach (KeyValuePair<string, Material> kv in d) if (kv.Value != null) { PbrTextures.Apply(kv.Value, kv.Key); kv.Value.enableInstancing = true; EditorUtility.SetDirty(kv.Value); }
            return d;
        }

        static void SetupTransparent(Material m)
        {
            if (m == null) return;
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f); m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.enableInstancing = true;
        }

        static Material MakeMat(string name, Shader sh, Color c, float metallic, float smoothness, Color? emission)
        {
            string path = MatDir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh) { name = name }; AssetDatabase.CreateAsset(m, path); }
            else if (m.shader != sh) m.shader = sh;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission;
            }
            else { m.DisableKeyword("_EMISSION"); }
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
