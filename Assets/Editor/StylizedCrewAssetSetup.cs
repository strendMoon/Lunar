using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace LunarVan.EditorTools
{
    /// <summary>
    /// v0.55: импорт стилизованного персонажа StylizedCrewMember.fbx (Blender, Armature + веса) и сборка чистого
    /// префаба Resources/Prototype/Character/StylizedCrewMember.prefab (плоский список частей с мешами вокруг пивотов).
    /// Материалы Char* лежат в Resources/Prototype/Character/Materials и ремапятся в PlayerBody на уникальные экземпляры.
    /// </summary>
    public static class StylizedCrewAssetSetup
    {
        public const string ModelDir = "Assets/Models/Character";
        public const string FbxPath = ModelDir + "/StylizedCrewMember.fbx";
        public const string MatDir = "Assets/Resources/Prototype/Character/Materials";
        public const string PrefabDir = "Assets/Resources/Prototype/Character";
        public const string PrefabPath = PrefabDir + "/StylizedCrewMember.prefab";
        public static readonly string[] MaterialNames = {
            "CharSkin", "CharHair", "CharClothTop", "CharClothLegs", "CharGlove", "CharBoot", "CharSuitDark",
            "CharAccent", "CharHazard", "CharDark", "CharEyeWhite", "CharVisor", "CharTacticalVisor", "CharJacket",
            "CharJacketTrim", "CharPants", "CharPack", "CharLed", "CharSuit", "CharCivilAccent"
        };

        [MenuItem("Lunar Board/Персонаж — импортировать StylizedCrewMember.fbx и собрать prefab")]
        public static void EnsureAssetsMenu() { EnsureAssets(); }

        public static void EnsureAssets()
        {
            if (!File.Exists(FbxPath)) { Debug.LogError("[LunarBoard] StylizedCrewMember.fbx не найден: " + FbxPath + " — запустите Tools/Blender/generate_stylized_crew.py"); return; }
            Directory.CreateDirectory(MatDir); Directory.CreateDirectory(PrefabDir);
            AssetDatabase.Refresh();
            ModelImporter mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (mi != null)
            {
                bool dirty = false;
                if (mi.animationType != ModelImporterAnimationType.None) { mi.animationType = ModelImporterAnimationType.None; dirty = true; }
                if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
                if (mi.importCameras) { mi.importCameras = false; dirty = true; }
                if (mi.importLights) { mi.importLights = false; dirty = true; }
                if (mi.importBlendShapes) { mi.importBlendShapes = false; dirty = true; }
                if (!mi.isReadable) { mi.isReadable = true; dirty = true; }
                if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
                if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); }
            }
            Dictionary<string, Material> mats = EnsureMaterials();
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить FBX: " + FbxPath); return; }
            GameObject inst = Object.Instantiate(fbx); inst.name = "StylizedCrewMemberSource"; inst.transform.position = Vector3.zero; // Сохраняем импортный поворот корня FBX (иначе оси Y/Z меняются местами).
            GameObject root = new GameObject("StylizedCrewMember"); root.transform.position = Vector3.zero; root.transform.rotation = Quaternion.identity; root.transform.localScale = Vector3.one;
            Directory.CreateDirectory(PrefabDir + "/Meshes");
            HashSet<string> used = new HashSet<string>();
            int parts = 0, remapped = 0; float minY = 99f, maxY = -99f;
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                Mesh srcMesh = null; Material[] srcMats = r.sharedMaterials;
                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer; MeshFilter mf = r.GetComponent<MeshFilter>();
                if (smr != null) srcMesh = smr.sharedMesh; else if (mf != null) srcMesh = mf.sharedMesh;
                if (srcMesh == null || srcMesh.vertexCount == 0) continue;
                Matrix4x4 m = r.transform.localToWorldMatrix; // Мировые координаты персонажа (корень FBX в нуле, без сброса поворота).
                Vector3 pivot = r.transform.position;
                string partName = r.gameObject.name; if (used.Contains(partName)) partName = partName + "_" + parts; used.Add(partName);
                GameObject go = new GameObject(partName); go.transform.SetParent(root.transform, false);
                go.transform.localPosition = pivot; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
                // Запекаем вершины в локальные координаты вокруг пивота части (ось Y — вверх, Z — вперёд, как в Unity).
                Vector3[] sv = srcMesh.vertices; Vector3[] dv = new Vector3[sv.Length];
                Matrix4x4 nm = m.inverse.transpose;
                for (int vi = 0; vi < sv.Length; vi++) dv[vi] = m.MultiplyPoint3x4(sv[vi]) - pivot;
                Mesh copy = new Mesh { name = partName + "_Mesh" };
                copy.vertices = dv;
                Vector3[] sn = srcMesh.normals; if (sn != null && sn.Length == sv.Length) { Vector3[] dn = new Vector3[sn.Length]; for (int vi = 0; vi < sn.Length; vi++) dn[vi] = nm.MultiplyVector(sn[vi]).normalized; copy.normals = dn; }
                Vector2[] su = srcMesh.uv; if (su != null && su.Length == sv.Length) copy.uv = su;
                Color[] sc = srcMesh.colors; if (sc != null && sc.Length == sv.Length) copy.colors = sc;
                copy.subMeshCount = srcMesh.subMeshCount;
                for (int si = 0; si < srcMesh.subMeshCount; si++) copy.SetTriangles(srcMesh.GetTriangles(si), si);
                copy.RecalculateBounds();
                string meshAssetPath = PrefabDir + "/Meshes/" + partName + ".asset";
                AssetDatabase.DeleteAsset(meshAssetPath);
                AssetDatabase.CreateAsset(copy, meshAssetPath);
                MeshFilter nmf = go.AddComponent<MeshFilter>(); nmf.sharedMesh = copy;
                MeshRenderer nmr = go.AddComponent<MeshRenderer>();
                Material[] mapped = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    string key = ResolveMatName(srcMats[i] != null ? srcMats[i].name : "");
                    if (!string.IsNullOrEmpty(key) && mats.TryGetValue(key, out Material mm) && mm != null) { mapped[i] = mm; remapped++; } else mapped[i] = srcMats[i];
                }
                nmr.sharedMaterials = mapped;
                go.layer = 0;
                Bounds lb = copy.bounds; minY = Mathf.Min(minY, pivot.y + lb.min.y); maxY = Mathf.Max(maxY, pivot.y + lb.max.y);
                parts++;
            }
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(inst); Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log($"[LunarBoard] STYLIZED_CREW_ASSETS_OK parts={parts} remapped={remapped} mats={mats.Count} y=[{minY:0.00}..{maxY:0.00}] prefab={PrefabPath}");
        }


        static string ResolveMatName(string srcName)
        {
            if (string.IsNullOrEmpty(srcName)) return "";
            string clean = srcName; int dot = clean.IndexOf('.'); if (dot > 0) clean = clean.Substring(0, dot);
            foreach (string key in MaterialNames) if (clean == key) return key;
            string best = ""; foreach (string key in MaterialNames) if (clean.StartsWith(key) && key.Length > best.Length) best = key;
            return best;
        }

        static Dictionary<string, Material> EnsureMaterials()
        {
            Dictionary<string, Material> d = new Dictionary<string, Material>();
            Shader lit = Shader.Find("Universal Render Pipeline/Lit"); if (lit == null) lit = Shader.Find("Standard");
            d["CharSkin"] = MakeMat("CharSkin", lit, new Color(0.86f, 0.68f, 0.56f), 0.0f, 0.42f, null);
            d["CharHair"] = MakeMat("CharHair", lit, new Color(0.16f, 0.12f, 0.10f), 0.0f, 0.30f, null);
            // v0.88: палитра low-poly астронавта по референсу.
            d["CharClothTop"] = MakeMat("CharClothTop", lit, new Color(0.82f, 0.79f, 0.72f), 0.05f, 0.45f, null);
            d["CharClothLegs"] = MakeMat("CharClothLegs", lit, new Color(0.78f, 0.76f, 0.70f), 0.05f, 0.45f, null);
            d["CharGlove"] = MakeMat("CharGlove", lit, new Color(0.80f, 0.79f, 0.74f), 0.02f, 0.50f, null); // v0.89: светлая кисть по референсу.
            d["CharBoot"] = MakeMat("CharBoot", lit, new Color(0.70f, 0.70f, 0.67f), 0.05f, 0.48f, null);
            d["CharSuitDark"] = MakeMat("CharSuitDark", lit, new Color(0.065f, 0.105f, 0.175f), 0.20f, 0.42f, null);
            d["CharAccent"] = MakeMat("CharAccent", lit, new Color(0.095f, 0.165f, 0.285f), 0.25f, 0.42f, null);
            d["CharHazard"] = MakeMat("CharHazard", lit, new Color(0.84f, 0.66f, 0.24f), 0.35f, 0.40f, new Color(0.10f, 0.07f, 0.02f));
            d["CharDark"] = MakeMat("CharDark", lit, new Color(0.045f, 0.05f, 0.06f), 0.20f, 0.40f, null);
            d["CharEyeWhite"] = MakeMat("CharEyeWhite", lit, new Color(0.95f, 0.95f, 0.92f), 0.0f, 0.55f, null);
            d["CharVisor"] = MakeMat("CharVisor", lit, new Color(0.105f, 0.085f, 0.035f), 0.55f, 0.22f, new Color(0.05f, 0.035f, 0.01f)); // v0.89: бронзово-оливковый визор.
            d["CharTacticalVisor"] = MakeMat("CharTacticalVisor", lit, new Color(0.05f, 0.25f, 0.38f), 0.55f, 0.88f, new Color(0.08f, 0.55f, 0.9f));
            d["CharJacket"] = MakeMat("CharJacket", lit, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.52f, null);
            d["CharJacketTrim"] = MakeMat("CharJacketTrim", lit, new Color(0.86f, 0.29f, 0.055f), 0.08f, 0.42f, null);
            d["CharPants"] = MakeMat("CharPants", lit, new Color(0.85f, 0.82f, 0.75f), 0.05f, 0.48f, null);
            d["CharPack"] = MakeMat("CharPack", lit, new Color(0.78f, 0.79f, 0.76f), 0.10f, 0.46f, null);
            d["CharLed"] = MakeMat("CharLed", lit, new Color(0.92f, 0.65f, 0.28f), 0.0f, 0.35f, new Color(0.65f, 0.38f, 0.10f));
            d["CharSuit"] = MakeMat("CharSuit", lit, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.45f, null);
            d["CharCivilAccent"] = MakeMat("CharCivilAccent", lit, new Color(0.095f, 0.165f, 0.285f), 0.20f, 0.42f, null);
            return d;
        }

        static Material MakeMat(string name, Shader sh, Color c, float metallic, float smoothness, Color? emission)
        {
            string path = MatDir + "/" + name + ".mat"; Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh) { name = name }; AssetDatabase.CreateAsset(m, path); } else if (m.shader != sh) m.shader = sh;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic); if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue) { m.EnableKeyword("_EMISSION"); if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; }
            EditorUtility.SetDirty(m); return m;
        }
    }
}
