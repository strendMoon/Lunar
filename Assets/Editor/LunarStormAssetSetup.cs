using System.IO; // File/Directory.
using UnityEditor; // AssetDatabase, TextureImporter, MenuItem.
using UnityEngine; // Texture2D, Material, Shader, Color.

namespace LunarVan.EditorTools
{
    /// <summary>
    /// v0.70: постоянные ассеты погоды — мягкая круглая текстура пылевого облака (Radial Gradient, альфа плавно
    /// затухает до 0 на краях) и материалы слоёв бури/спокойной атмосферы на шейдере
    /// Universal Render Pipeline/Particles/Unlit (Surface = Transparent, Soft Particles, GPU Instancing).
    /// Постоянные .mat/.png нужны, чтобы прозрачный вариант шейдера и мягкие частицы гарантированно попали в билд
    /// (раньше runtime-материал со Shader.Find мог остаться без варианта _SURFACE_TYPE_TRANSPARENT и рисовал квадраты).
    /// </summary>
    public static class LunarStormAssetSetup
    {
        public const string Dir = "Assets/Resources/Prototype/Storm"; // Папка в Resources (доступна в рантайме и попадает в билд).
        public const string TexPath = Dir + "/StormDustSoft.png"; // Круглая мягкая текстура пыли.
        public const int TexSize = 256; // Разрешение текстуры.

        public struct MatDef { public string Name; public Color Tint; public bool Additive; public int QueueOffset; }
        public static readonly MatDef[] Materials = {
            new MatDef { Name = "StormFineDustMat", Tint = new Color(0.82f, 0.74f, 0.60f, 0.50f), Additive = false, QueueOffset = 10 }, // Мелкая песчаная взвесь.
            new MatDef { Name = "StormCloudMat", Tint = new Color(0.76f, 0.68f, 0.56f, 0.45f), Additive = false, QueueOffset = 5 }, // Крупные мягкие облака пыли.
            new MatDef { Name = "StormStreakMat", Tint = new Color(0.64f, 0.56f, 0.44f, 0.85f), Additive = false, QueueOffset = 12 }, // Позёмка/струи песка.
            new MatDef { Name = "StormHeadlightDustMat", Tint = new Color(1.00f, 0.90f, 0.72f, 0.55f), Additive = true, QueueOffset = 25 }, // Взвесь в лучах фар.
            new MatDef { Name = "StormSparksMat", Tint = new Color(0.72f, 0.90f, 1.00f, 0.95f), Additive = true, QueueOffset = 30 }, // Искры статики.
            new MatDef { Name = "CalmSporeMat", Tint = new Color(0.42f, 1.00f, 0.82f, 0.90f), Additive = false, QueueOffset = 15 }, // Споры спокойной погоды.
            new MatDef { Name = "CalmPollenDustMat", Tint = new Color(0.72f, 0.82f, 0.90f, 0.34f), Additive = false, QueueOffset = 15 } // Мягкая пыльца.
        };

        [MenuItem("Lunar Board/Погода — сгенерировать мягкую текстуру и материалы частиц")]
        public static void EnsureAssetsMenu() { EnsureAssets(); }

        public static void EnsureAssets()
        {
            Directory.CreateDirectory(Dir);
            Texture2D tex = EnsureTexture();
            if (tex == null) { Debug.LogError("[LunarBoard] Не удалось создать текстуру частиц погоды: " + TexPath); return; }
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) { Debug.LogError("[LunarBoard] Шейдер Universal Render Pipeline/Particles/Unlit не найден"); return; }
            for (int i = 0; i < Materials.Length; i++) EnsureMaterial(Materials[i], sh, tex);
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log($"[LunarBoard] LUNAR_STORM_ASSETS_OK texture={TexPath} ({TexSize}x{TexSize}) materials={Materials.Length} shader={sh.name}");
        }

        static Texture2D EnsureTexture()
        {
            bool exists = File.Exists(TexPath);
            // Текстура детерминированная; пересоздаём, если файла нет или его размер/формат устарел.
            if (!exists)
            {
                int n = TexSize; Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false); Color[] px = new Color[n * n];
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f; float r = Mathf.Sqrt(u * u + v * v);
                    float d = Mathf.Clamp01(1f - r); float baseA = d * d * (3f - 2f * d); // Плавный радиальный градиент (SmoothStep) до Alpha=0 на краю.
                    // Мягкая неоднородность пылевого облака (не квадрат и не идеальный блин): 2 октавы гладкого шума.
                    float n1 = Mathf.PerlinNoise((x + 0.5f) / n * 5.2f + 3.1f, (y + 0.5f) / n * 5.2f + 7.7f);
                    float n2 = Mathf.PerlinNoise((x + 0.5f) / n * 11.0f + 13.3f, (y + 0.5f) / n * 11.0f + 2.9f);
                    float wisp = 0.94f + 0.06f * Mathf.Clamp01(n1 * 0.7f + n2 * 0.3f); // Центр остаётся плотным (>0.92), середина ~0.47, край 0.
                    float a = Mathf.Clamp01(baseA * wisp);
                    if (d <= 0.0001f) a = 0f; // Углы/край строго прозрачны.
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
                t.SetPixels(px); t.Apply();
                File.WriteAllBytes(TexPath, t.EncodeToPNG());
                Object.DestroyImmediate(t);
            }
            AssetDatabase.ImportAsset(TexPath, ImportAssetOptions.ForceUpdate);
            TextureImporter ti = AssetImporter.GetAtPath(TexPath) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Default; ti.sRGBTexture = true; ti.alphaSource = TextureImporterAlphaSource.FromInput; ti.alphaIsTransparency = true;
                ti.isReadable = true; ti.mipmapEnabled = true; ti.wrapMode = TextureWrapMode.Clamp; ti.filterMode = FilterMode.Bilinear;
                ti.textureCompression = TextureImporterCompression.Uncompressed; ti.maxTextureSize = TexSize;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);
        }

        static void EnsureMaterial(MatDef def, Shader sh, Texture2D tex)
        {
            string path = Dir + "/" + def.Name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh) { name = def.Name }; AssetDatabase.CreateAsset(m, path); }
            else if (m.shader != sh) m.shader = sh;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", def.Tint);
            if (m.HasProperty("_Color")) m.SetColor("_Color", def.Tint);
            // Прозрачность URP (Surface = Transparent, Alpha Blending или Additive).
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", def.Additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", def.Additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", def.Additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", def.Additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
            if (m.HasProperty("_ReceiveFog")) m.SetFloat("_ReceiveFog", 1f);
            if (m.HasProperty("_ColorMode")) m.SetFloat("_ColorMode", 0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
            // Soft Particles: растворение у геометрии.
            const float softNear = 0.25f, softFar = 2.6f;
            if (m.HasProperty("_SoftParticlesEnabled")) m.SetFloat("_SoftParticlesEnabled", 1f);
            if (m.HasProperty("_SoftParticlesNearFadeDistance")) m.SetFloat("_SoftParticlesNearFadeDistance", softNear);
            if (m.HasProperty("_SoftParticlesFarFadeDistance")) m.SetFloat("_SoftParticlesFarFadeDistance", softFar);
            if (m.HasProperty("_SoftParticleFadeParams")) m.SetVector("_SoftParticleFadeParams", new Vector4(softNear, 1f / Mathf.Max(0.01f, softFar - softNear), 0f, 0f));
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.EnableKeyword("_SOFTPARTICLES_ON");
            m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHAPREMULTIPLY_ON"); m.DisableKeyword("_ALPHAMODULATE_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + def.QueueOffset;
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
        }
    }
}
