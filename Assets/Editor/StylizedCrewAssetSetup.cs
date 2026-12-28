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
            "CharJacketTrim", "CharPants", "CharPack", "CharLed", "CharSuit", "CharCivilAccent",
            // v1.17.3: чистые слоты покраски скафандра (4 основных цвета кастомизации + акценты + визор + лампа).
            "Mat_Helmet_Body", "Mat_Helmet_Visor", "Mat_Suit_Jacket", "Mat_Suit_Pants", "Mat_Suit_Boots",
            "Mat_Suit_Accents", "Mat_Suit_Accents_Dark", "Mat_Suit_Accents_Light", "Mat_Helmet_Lamp"
        };

        [MenuItem("Lunar Board/Персонаж — импортировать StylizedCrewMember.fbx и собрать prefab")]
        public static void EnsureAssetsMenu() { EnsureAssets(); }

        // v1.29: плавные нормали (Shade Smooth) — усредняем геометрические нормали граней по всем вершинам с одинаковой позицией
        // (даже если они разбиты по UV/материальным швам). Полигональная геометрия не меняется, но тени/блики ложатся гладко.
        static Vector3[] BuildSmoothNormals(Vector3[] verts, Mesh mesh)
        {
            Vector3[] acc = new Vector3[verts.Length]; // Накопитель нормалей по вершинам.
            Dictionary<(int, int, int), Vector3> byPos = new Dictionary<(int, int, int), Vector3>(); // Суммарные нормали по позициям (0.1 мм).
            System.Func<Vector3, (int, int, int)> keyOf = v => (Mathf.RoundToInt(v.x * 10000f), Mathf.RoundToInt(v.y * 10000f), Mathf.RoundToInt(v.z * 10000f));
            for (int si = 0; si < mesh.subMeshCount; si++)
            {
                int[] tris = mesh.GetTriangles(si);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = tris[t], b = tris[t + 1], c = tris[t + 2]; if (a < 0 || b < 0 || c < 0 || a >= verts.Length || b >= verts.Length || c >= verts.Length) continue;
                    Vector3 fn = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]); if (fn.sqrMagnitude < 1e-16f) continue; // Площадь × 2, направление грани.
                    Vector3 va = verts[a], vb = verts[b], vc = verts[c]; // Позиции.
                    if (!va.Equals(vb) && !va.Equals(vc)) { var k = keyOf(va); byPos.TryGetValue(k, out Vector3 s0); byPos[k] = s0 + fn; }
                    if (!vb.Equals(va) && !vb.Equals(vc)) { var k = keyOf(vb); byPos.TryGetValue(k, out Vector3 s1); byPos[k] = s1 + fn; }
                    if (!vc.Equals(va) && !vc.Equals(vb)) { var k = keyOf(vc); byPos.TryGetValue(k, out Vector3 s2); byPos[k] = s2 + fn; }
                }
            }
            for (int i = 0; i < verts.Length; i++) { byPos.TryGetValue(keyOf(verts[i]), out Vector3 n); acc[i] = n.sqrMagnitude > 1e-12f ? n.normalized : Vector3.up; }
            return acc;
        }

        // v1.29b: гладкие веса скафандра SuitBody (9 костей: 0 Torso, 1 ArmL, 2 ArmLElbow, 3 ArmR, 4 ArmRElbow,
        // 5 LegL, 6 LegLKnee, 7 LegR, 8 LegRKnee). Всё — непрерывные функции координат вершин в позе покоя.
        static float SuitRamp(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        // v1.30: связные компоненты SuitBody, относящиеся к рукавам (торс+рукава — отдельные оболочки; у рукава
        // внутренняя кромка у локтя/плеча заходит в зону |x|≈0.25–0.31, поэтому по одной координате X её не отделить
        // от торса. Помечаем весь рукавной компонент: bbox выходит за габарит торса (|x|>0.36), а по Y он выше 0.8).
        static bool[] ComputeSuitArmVertices(Vector3[] verts, Mesh mesh)
        {
            int n = verts.Length; int[] par = new int[n]; for (int i = 0; i < n; i++) par[i] = i;
            System.Func<int, int> find = null; find = x => { while (par[x] != x) { par[x] = par[par[x]]; x = par[x]; } return x; };
            for (int si = 0; si < mesh.subMeshCount; si++)
            {
                int[] tr = mesh.GetTriangles(si);
                for (int t = 0; t + 2 < tr.Length; t += 3)
                {
                    int a = find(tr[t]), b = find(tr[t + 1]), c = find(tr[t + 2]);
                    if (b != a) par[b] = a; if (c != a) par[c] = a;
                }
            }
            float[] minX = new float[n], maxX = new float[n], maxY = new float[n]; bool[] seen = new bool[n];
            for (int i = 0; i < n; i++) { int r = find(i); Vector3 v = verts[i]; if (!seen[r]) { seen[r] = true; minX[r] = maxX[r] = v.x; maxY[r] = v.y; } else { if (v.x < minX[r]) minX[r] = v.x; if (v.x > maxX[r]) maxX[r] = v.x; if (v.y > maxY[r]) maxY[r] = v.y; } }
            bool[] arm = new bool[n];
            for (int i = 0; i < n; i++) { int r = find(i); arm[i] = maxY[r] > 0.78f && (minX[r] < -0.36f || maxX[r] > 0.36f); }
            return arm;
        }
        // v1.31: гладкие веса SuitBody (11 костей: 0 Torso, 1 ArmL, 2 ArmLElbow, 3 ArmR, 4 ArmRElbow, 5 LegL,
        // 6 LegLKnee, 7 LegR, 8 LegRKnee, 9 HandL, 10 HandR). Кольцо запястья (манжета/уплотнитель) — 50% Forearm + 50% Hand.
        static BoneWeight ComputeSuitSkinWeight(Vector3 p, bool armComponent)
        {
            float armW = armComponent ? 1f : 0f;
            float legW = (1f - SuitRamp(0.94f, 1.04f, p.y)) * (1f - armW);
            float torsoW = Mathf.Max(0f, 1f - armW - legW);
            float forearmW = 1f - SuitRamp(1.03f, 1.19f, p.y);
            float wristHandW = 0.5f * (1f - SuitRamp(0.885f, 0.99f, p.y)); // 0.5 у запястья (y<=0.885) -> 0 к предплечью.
            float shinW = 1f - SuitRamp(0.43f, 0.57f, p.y);
            float legLeft = 1f - SuitRamp(-0.06f, 0.06f, p.x);
            float[] w = new float[11];
            w[0] = torsoW;
            if (p.x < 0f) { w[1] = armW * (1f - forearmW); w[2] = armW * forearmW * (1f - wristHandW); w[9] = armW * forearmW * wristHandW; }
            else { w[3] = armW * (1f - forearmW); w[4] = armW * forearmW * (1f - wristHandW); w[10] = armW * forearmW * wristHandW; }
            w[5] = legW * legLeft * (1f - shinW); w[6] = legW * legLeft * shinW;
            w[7] = legW * (1f - legLeft) * (1f - shinW); w[8] = legW * (1f - legLeft) * shinW;
            int i0 = -1, i1 = -1, i2 = -1, i3 = -1;
            for (int k = 0; k < 11; k++)
            {
                float x = w[k]; if (x <= 1e-5f) continue;
                if (i0 < 0 || x > w[i0]) { i3 = i2; i2 = i1; i1 = i0; i0 = k; }
                else if (i1 < 0 || x > w[i1]) { i3 = i2; i2 = i1; i1 = k; }
                else if (i2 < 0 || x > w[i2]) { i3 = i2; i2 = k; }
                else if (i3 < 0 || x > w[i3]) i3 = k;
            }
            BoneWeight o = new BoneWeight(); float sum = 0f;
            if (i0 >= 0) sum += w[i0]; if (i1 >= 0) sum += w[i1]; if (i2 >= 0) sum += w[i2]; if (i3 >= 0) sum += w[i3];
            if (sum < 1e-5f) { o.boneIndex0 = 0; o.weight0 = 1f; return o; }
            if (i0 >= 0) { o.boneIndex0 = i0; o.weight0 = w[i0] / sum; }
            if (i1 >= 0) { o.boneIndex1 = i1; o.weight1 = w[i1] / sum; }
            if (i2 >= 0) { o.boneIndex2 = i2; o.weight2 = w[i2] / sum; }
            if (i3 >= 0) { o.boneIndex3 = i3; o.weight3 = w[i3] / sum; }
            return o;
        }
        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null; if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++) { Transform f = FindDeep(root.GetChild(i), name); if (f != null) return f; }
            return null;
        }

        public static void EnsureAssets()
        {
            if (!File.Exists(FbxPath)) { Debug.LogError("[LunarBoard] StylizedCrewMember.fbx не найден: " + FbxPath + " — запустите Tools/Blender/generate_stylized_crew.py"); return; }
            Directory.CreateDirectory(MatDir); Directory.CreateDirectory(PrefabDir);
            AssetDatabase.Refresh();
            ModelImporter mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (mi != null)
            {
                bool dirty = false;
                // v1.17.1: Generic-импорт с кожей (скиннинг) — нужен только чтобы Unity отдал SkinnedMeshRenderer и корректные
                // позиции костей пальцев. Humanoid/Avatar НЕ используется (он перестраивал скелет и ломал тело).
                if (mi.animationType != ModelImporterAnimationType.Human) { mi.animationType = ModelImporterAnimationType.Human; dirty = true; }
                if (mi.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel) { mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel; dirty = true; }
                if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
                if (mi.importCameras) { mi.importCameras = false; dirty = true; }
                if (mi.importLights) { mi.importLights = false; dirty = true; }
                if (mi.importBlendShapes) { mi.importBlendShapes = false; dirty = true; }
                if (!mi.isReadable) { mi.isReadable = true; dirty = true; }
                if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
                // v1.29: плавное сглаживание нормалей (Shade Smooth) на шлеме/костюме — убираем рубленные полигональные грани.
                // Импорт FBX: Normals = Calculate (AreaWeighted, угол сглаживания 180°), исходный FBX не меняется.
                if (mi.importNormals != ModelImporterNormals.Calculate) { mi.importNormals = ModelImporterNormals.Calculate; dirty = true; }
                if (mi.normalCalculationMode != ModelImporterNormalCalculationMode.AreaWeighted) { mi.normalCalculationMode = ModelImporterNormalCalculationMode.AreaWeighted; dirty = true; }
                if (mi.normalSmoothingSource != ModelImporterNormalSmoothingSource.FromAngle) { mi.normalSmoothingSource = ModelImporterNormalSmoothingSource.FromAngle; dirty = true; }
                if (mi.normalSmoothingAngle < 179.5f) { mi.normalSmoothingAngle = 180f; dirty = true; }
                if (!mi.weldVertices) { mi.weldVertices = true; dirty = true; }
                if (dirty) { mi.SaveAndReimport(); AssetDatabase.Refresh(); }
                // v1.33: Humanoid-аватар Unity. Авто-маппинг по нестандартным именам не находит кости, поэтому явно
                // назначаем стандартные Humanoid-кости (Hips→Spine→Chest→Neck→Head, руки, ноги, стопы, 30 фаланг пальцев).
                mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
                if (mi != null && mi.animationType == ModelImporterAnimationType.Human)
                {
                    HumanDescription hd = mi.humanDescription;
                    bool mapped = hd.human != null && hd.human.Length > 0;
                    if (mapped) { bool hasHips = false; for (int i = 0; i < hd.human.Length; i++) if (hd.human[i].humanName == "Hips" && !string.IsNullOrEmpty(hd.human[i].boneName)) { hasHips = true; break; } mapped = hasHips; }
                    if (!mapped)
                    {
                        GameObject srcGo = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
                        if (srcGo != null)
                        {
                            HashSet<string> names = new HashSet<string>(); Transform[] allT = srcGo.GetComponentsInChildren<Transform>(true); for (int i = 0; i < allT.Length; i++) names.Add(allT[i].name);
                            List<HumanBone> hb = new List<HumanBone>();
                            string[] traitNames = HumanTrait.BoneName;
                            for (int i = 0; i < traitNames.Length; i++) { string hn = traitNames[i]; string bn = hn.Replace(" ", ""); if (names.Contains(bn)) hb.Add(new HumanBone { humanName = hn, boneName = bn, limit = new HumanLimit { useDefaultValues = true } }); }
                            if (hb.Count > 0)
                            {
                                hd.human = hb.ToArray(); hd.rootMotionBoneName = "Hips"; hd.hasTranslationDoF = false;
                                List<SkeletonBone> sk = new List<SkeletonBone>(); for (int i = 0; i < allT.Length; i++) sk.Add(new SkeletonBone { name = allT[i].name, position = allT[i].localPosition, rotation = allT[i].localRotation, scale = allT[i].localScale }); hd.skeleton = sk.ToArray();
                                mi.humanDescription = hd; mi.SaveAndReimport(); AssetDatabase.Refresh();
                            }
                        }
                    }
                }
            }
            Dictionary<string, Material> mats = EnsureMaterials();
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (fbx == null) { Debug.LogError("[LunarBoard] Не удалось загрузить FBX: " + FbxPath); return; }
            GameObject inst = Object.Instantiate(fbx); inst.name = "StylizedCrewMemberSource"; inst.transform.position = Vector3.zero; // Сохраняем импортный поворот корня FBX (иначе оси Y/Z меняются местами).
            GameObject root = new GameObject("StylizedCrewMember"); root.transform.position = Vector3.zero; root.transform.rotation = Quaternion.identity; root.transform.localScale = Vector3.one;
            Directory.CreateDirectory(PrefabDir + "/Meshes");
            HashSet<string> used = new HashSet<string>();
            int parts = 0, remapped = 0, skinnedHands = 0, skinnedFingerBones = 0, skinnedSuits = 0; float minY = 99f, maxY = -99f;
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                Mesh srcMesh = null; Material[] srcMats = r.sharedMaterials;
                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer; MeshFilter mf = r.GetComponent<MeshFilter>();
                if (smr != null) srcMesh = smr.sharedMesh; else if (mf != null) srcMesh = mf.sharedMesh;
                if (srcMesh == null || srcMesh.vertexCount == 0) continue;
                Matrix4x4 m = r.transform.localToWorldMatrix; // Мировые координаты персонажа (корень FBX в нуле, без сброса поворота).
                string srcName0 = r.gameObject.name;
                bool isSuitBody = srcName0 == "SuitBody"; // v1.17.3c: единый скафандр (торс+рукава+штаны) — SMR с 9 костями, вершины в осях CharacterBody.
                Vector3 pivot = isSuitBody ? Vector3.zero : r.transform.position;
                string partName = srcName0; if (used.Contains(partName)) partName = partName + "_" + parts; used.Add(partName);
                GameObject go = new GameObject(partName); go.transform.SetParent(root.transform, false);
                go.transform.localPosition = pivot; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
                // Запекаем вершины в локальные координаты вокруг пивота части (ось Y — вверх, Z — вперёд, как в Unity).
                Vector3[] sv = srcMesh.vertices; Vector3[] dv = new Vector3[sv.Length];
                Matrix4x4 nm = m.inverse.transpose;
                for (int vi = 0; vi < sv.Length; vi++) dv[vi] = m.MultiplyPoint3x4(sv[vi]) - pivot;
                Mesh copy = new Mesh { name = partName + "_Mesh" };
                copy.vertices = dv;
                Vector2[] su = srcMesh.uv; if (su != null && su.Length == sv.Length) copy.uv = su;
                Color[] sc = srcMesh.colors; if (sc != null && sc.Length == sv.Length) copy.colors = sc;
                copy.subMeshCount = srcMesh.subMeshCount;
                for (int si = 0; si < srcMesh.subMeshCount; si++) copy.SetTriangles(srcMesh.GetTriangles(si), si);
                copy.normals = BuildSmoothNormals(dv, copy); // v1.29: Shade Smooth — плавные усреднённые нормали по совпадающим позициям (шлем/костюм без рубленых граней).
                copy.RecalculateBounds();
                // v1.17.1: ТОЛЬКО кисти (ArmL_Hand / ArmR_Hand) становятся SkinnedMeshRenderer с цепочками фаланг пальцев
                // (HandL/HandR → Proximal → Intermediate → Distal). Остальные 96 частей тела (торс, голова, плечи, руки,
                // ноги, обувь) собираются СТРОГО исходным кодом — плоские MeshRenderer'ы, веса тела не пересчитываются.
                bool handSkinned = false; int fingerBoneCount = 0; Transform[] handBones = null; Transform handRootBone = null;
                if (smr != null && (partName == "ArmL_Hand" || partName == "ArmR_Hand") && srcMesh.bindposes != null && srcMesh.boneWeights != null
                    && srcMesh.boneWeights.Length == sv.Length && smr.bones != null && smr.bones.Length == srcMesh.bindposes.Length && smr.bones.Length > 0)
                {
                    bool isLeft = partName.StartsWith("ArmL");
                    string handBoneName = isLeft ? "HandL" : "HandR"; // имя логической кости в префабе (Animator/PlayerBody)
                    string fbHandBoneName = isLeft ? "LeftHand" : "RightHand"; // стандартное имя Humanoid-кости в FBX
                    string[] fNames = { "Thumb", "Index", "Middle", "Ring", "Little" }; string[] fSegs = { "Proximal", "Intermediate", "Distal" };
                    string[] boneNames = new string[smr.bones.Length]; for (int bi = 0; bi < boneNames.Length; bi++) boneNames[bi] = smr.bones[bi] != null ? smr.bones[bi].name : "";
                    Dictionary<string, Transform> built = new Dictionary<string, Transform>(); Dictionary<string, Vector3> builtPos = new Dictionary<string, Vector3>();
                    System.Func<string, int> indexOf = (nm) => { for (int bi = 0; bi < boneNames.Length; bi++) if (boneNames[bi] == nm) return bi; return -1; };
                    int hi = indexOf(fbHandBoneName);
                    if (hi >= 0)
                    {
                        // v1.29d: кисть в Play Mode висит на логическом пивоте ArmLElbow (PlayerBody), который в позе покоя
                        // повёрнут на базовый угол плеча (±6°) вокруг плеча и смещён относительно статического FBX-локтя.
                        // Поэтому кости кисти/пальцев ставим в систему координат go-объекта через E_rest^-1: тогда в покое
                        // перчатка стоит заподлицо с рукавом, а вращения пальцев/кисти в IK идут вокруг ИХ ЖЕ точек на
                        // статической сетке (а не вокруг смещённых центров, из-за чего пальцы жмыхало).
                        Matrix4x4 restArm = isLeft ? Matrix4x4.TRS(new Vector3(-0.35f, 1.45f, 0f), Quaternion.Euler(0f, 0f, -6f), Vector3.one)
                                                   : Matrix4x4.TRS(new Vector3(0.35f, 1.45f, 0f), Quaternion.Euler(0f, 0f, 6f), Vector3.one);
                        Matrix4x4 restElbow = restArm * Matrix4x4.Translate(new Vector3(0f, -0.34f, 0f));
                        Matrix4x4 restElbowInv = restElbow.inverse;
                        Vector3 hl = restElbowInv.MultiplyPoint3x4(smr.bones[hi].position); // Статическая мировая позиция кости → go-локальные координаты.
                        GameObject hg = new GameObject(handBoneName); Transform ht = hg.transform; ht.SetParent(go.transform, false); ht.localPosition = hl; ht.localRotation = Quaternion.identity; ht.localScale = Vector3.one;
                        built[handBoneName] = ht; builtPos[handBoneName] = hl; handRootBone = ht;
                        for (int seg = 0; seg < 3; seg++) for (int f = 0; f < 5; f++)
                        {
                            string bn = (isLeft ? "Left" : "Right") + fNames[f] + fSegs[seg];
                            int bix = indexOf(bn); if (bix < 0) continue;
                            Vector3 lp = restElbowInv.MultiplyPoint3x4(smr.bones[bix].position); // Та же система координат, что и у HandL.
                            string parName = seg == 0 ? handBoneName : (isLeft ? "Left" : "Right") + fNames[f] + fSegs[seg - 1];
                            if (!built.ContainsKey(parName)) continue;
                            GameObject bg = new GameObject(bn); Transform bt = bg.transform; bt.SetParent(built[parName], false);
                            bt.localPosition = lp - builtPos[parName]; bt.localRotation = Quaternion.identity; bt.localScale = Vector3.one;
                            built[bn] = bt; builtPos[bn] = lp; fingerBoneCount++;
                        }
                        if (fingerBoneCount == 15)
                        {
                            Matrix4x4 handAdjust = restElbowInv * Matrix4x4.Translate(pivot); // E_rest^-1 * T(pivot).
                            handBones = new Transform[smr.bones.Length]; Matrix4x4[] newBind = new Matrix4x4[smr.bones.Length];
                            for (int bi = 0; bi < smr.bones.Length; bi++)
                            {
                                string n = boneNames[bi];
                                if (built.ContainsKey(n)) { handBones[bi] = built[n]; newBind[bi] = Matrix4x4.Translate(-builtPos[n]) * handAdjust; }
                                else { handBones[bi] = go.transform; newBind[bi] = handAdjust; } // Кость локтя / прочие → корень части (пивот).
                            }
                            copy.boneWeights = srcMesh.boneWeights; copy.bindposes = newBind; handSkinned = true;
                        }
                        else { foreach (Transform ch in go.GetComponentsInChildren<Transform>(true)) if (ch != go.transform) Object.DestroyImmediate(ch.gameObject); }
                    }
                }
                // v1.17.3c: SuitBody — скиненный скафандр (торс + рукава + штаны) на 9 логических костях.
                bool suitSkinned = false; Transform[] suitBones = null;
                if (isSuitBody && smr != null && srcMesh.boneWeights != null && srcMesh.boneWeights.Length == sv.Length && smr.bones != null)
                {
                    string[] order = { "Torso", "ArmL", "ArmLElbow", "ArmR", "ArmRElbow", "LegL", "LegLKnee", "LegR", "LegRKnee", "SuitHandL", "SuitHandR" };
                    // v1.29b: веса SuitBody пересчитываются аналитически по позе покоя. Исходные веса FBX после сварки/сглаживания
                    // в Blender были загрязнены (торс на рукавах/штанах, соседние вершины с противоположными весами) — при посадке
                    // это рвало скафандр. Новые веса — гладкие функции координат вершины: одинаковые позиции получают одинаковые
                    // веса, переходы в суставах (плечо/локоть/бедро/колено) плавные, без скачков и «чужих» костей.
                    BoneWeight[] nw = new BoneWeight[dv.Length]; bool[] armComp = ComputeSuitArmVertices(dv, copy);
                    for (int vi = 0; vi < nw.Length; vi++) nw[vi] = ComputeSuitSkinWeight(dv[vi], armComp[vi]);
                    // Rest-позы логических пивотов PlayerBody (CharacterBody space; согласовано с Build/RebindExisting).
                    Matrix4x4 tTorso = Matrix4x4.Translate(new Vector3(0f, 1.30f, 0f));
                    Matrix4x4 tArmL = Matrix4x4.TRS(new Vector3(-0.35f, 1.45f, 0f), Quaternion.Euler(0f, 0f, -6f), Vector3.one);
                    Matrix4x4 tElbowL = tArmL * Matrix4x4.Translate(new Vector3(0f, -0.34f, 0f));
                    Matrix4x4 tArmR = Matrix4x4.TRS(new Vector3(0.35f, 1.45f, 0f), Quaternion.Euler(0f, 0f, 6f), Vector3.one);
                    Matrix4x4 tElbowR = tArmR * Matrix4x4.Translate(new Vector3(0f, -0.34f, 0f));
                    Matrix4x4 tLegL = Matrix4x4.TRS(new Vector3(-0.14f, 0.95f, 0f), Quaternion.Euler(0f, 0f, -2f), Vector3.one);
                    Matrix4x4 tKneeL = tLegL * Matrix4x4.Translate(new Vector3(0f, -0.45f, 0f));
                    Matrix4x4 tLegR = Matrix4x4.TRS(new Vector3(0.14f, 0.95f, 0f), Quaternion.Euler(0f, 0f, 2f), Vector3.one);
                    Matrix4x4 tKneeR = tLegR * Matrix4x4.Translate(new Vector3(0f, -0.45f, 0f));
                    // v1.31: кости кистей в скелете SuitBody — для кольца запястья с весом 50% HandL/HandR.
                    Transform hlNode = FindDeep(inst.transform, "LeftHand"); Transform hrNode = FindDeep(inst.transform, "RightHand");
                    Vector3 handLPos = hlNode != null ? hlNode.position : new Vector3(-0.462f, 0.868f, 0.03f);
                    Vector3 handRPos = hrNode != null ? hrNode.position : new Vector3(0.462f, 0.868f, 0.03f);
                    Matrix4x4 tHandL = Matrix4x4.TRS(handLPos, tElbowL.rotation, Vector3.one);
                    Matrix4x4 tHandR = Matrix4x4.TRS(handRPos, tElbowR.rotation, Vector3.one);
                    Matrix4x4[] rest = { tTorso, tArmL, tElbowL, tArmR, tElbowR, tLegL, tKneeL, tLegR, tKneeR, tHandL, tHandR };
                    Matrix4x4[] suitBind = new Matrix4x4[order.Length]; suitBones = new Transform[order.Length];
                    for (int bi = 0; bi < order.Length; bi++)
                    {
                        suitBind[bi] = rest[bi].inverse;
                        GameObject bg = new GameObject(order[bi]); Transform bt = bg.transform; bt.SetParent(go.transform, false);
                        bt.localPosition = new Vector3(rest[bi].m03, rest[bi].m13, rest[bi].m23); bt.localRotation = Quaternion.identity; bt.localScale = Vector3.one; suitBones[bi] = bt;
                    }
                    copy.boneWeights = nw; copy.bindposes = suitBind; suitSkinned = true;
                }
                string meshAssetPath = PrefabDir + "/Meshes/" + partName + ".asset";
                AssetDatabase.DeleteAsset(meshAssetPath);
                AssetDatabase.CreateAsset(copy, meshAssetPath);
                Material[] mapped = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    string key = ResolveMatName(srcMats[i] != null ? srcMats[i].name : "");
                    if (!string.IsNullOrEmpty(key) && mats.TryGetValue(key, out Material mm) && mm != null) { mapped[i] = mm; remapped++; } else mapped[i] = srcMats[i];
                }
                if (suitSkinned)
                {
                    SkinnedMeshRenderer ssmr = go.AddComponent<SkinnedMeshRenderer>(); ssmr.sharedMesh = copy; ssmr.sharedMaterials = mapped;
                    ssmr.bones = suitBones; ssmr.rootBone = go.transform; ssmr.localBounds = copy.bounds; ssmr.updateWhenOffscreen = false; skinnedSuits++;
                }
                else if (handSkinned)
                {
                    SkinnedMeshRenderer nsmr = go.AddComponent<SkinnedMeshRenderer>(); nsmr.sharedMesh = copy; nsmr.sharedMaterials = mapped;
                    nsmr.bones = handBones; nsmr.rootBone = handRootBone; nsmr.localBounds = copy.bounds; nsmr.updateWhenOffscreen = false;
                    skinnedHands++; skinnedFingerBones += fingerBoneCount;
                }
                else
                {
                    MeshFilter nmf = go.AddComponent<MeshFilter>(); nmf.sharedMesh = copy;
                    MeshRenderer nmr = go.AddComponent<MeshRenderer>(); nmr.sharedMaterials = mapped;
                }
                go.layer = 0;
                Bounds lb = copy.bounds; minY = Mathf.Min(minY, pivot.y + lb.min.y); maxY = Mathf.Max(maxY, pivot.y + lb.max.y);
                parts++;
            }
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(inst); Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log($"[LunarBoard] STYLIZED_CREW_ASSETS_OK parts={parts} remapped={remapped} mats={mats.Count} y=[{minY:0.00}..{maxY:0.00}] skinnedHands={skinnedHands} fingerBones={skinnedFingerBones} skinnedSuits={skinnedSuits} prefab={PrefabPath}");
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
            // v1.17.3: материалы чистых слотов скафандра (базовые цвета; реальные цвета кастомизации задаёт PlayerBody через профиль).
            d["Mat_Helmet_Body"] = MakeMat("Mat_Helmet_Body", lit, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.44f, null);
            d["Mat_Helmet_Visor"] = MakeMat("Mat_Helmet_Visor", lit, new Color(0.035f, 0.07f, 0.095f), 0.45f, 0.14f, new Color(0.015f, 0.035f, 0.055f));
            d["Mat_Helmet_Lamp"] = MakeMat("Mat_Helmet_Lamp", lit, new Color(0.95f, 0.88f, 0.70f), 0.0f, 0.30f, new Color(0.9f, 0.8f, 0.55f));
            d["Mat_Suit_Jacket"] = MakeMat("Mat_Suit_Jacket", lit, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.47f, null);
            d["Mat_Suit_Pants"] = MakeMat("Mat_Suit_Pants", lit, new Color(0.85f, 0.82f, 0.75f), 0.05f, 0.47f, null);
            d["Mat_Suit_Boots"] = MakeMat("Mat_Suit_Boots", lit, new Color(0.64f, 0.64f, 0.62f), 0.06f, 0.44f, null);
            d["Mat_Suit_Accents"] = MakeMat("Mat_Suit_Accents", lit, new Color(0.86f, 0.29f, 0.055f), 0.08f, 0.42f, null);
            d["Mat_Suit_Accents_Dark"] = MakeMat("Mat_Suit_Accents_Dark", lit, new Color(0.065f, 0.105f, 0.175f), 0.20f, 0.42f, null);
            d["Mat_Suit_Accents_Light"] = MakeMat("Mat_Suit_Accents_Light", lit, new Color(0.78f, 0.79f, 0.76f), 0.10f, 0.46f, null);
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
