using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using LunarVan;

namespace LunarVan.EditorTools
{
    /// <summary>
    /// v0.59: Tools → Lunar Board → Apply Graphics Upgrade.
    /// Генерирует процедурные PBR-текстуры 1024×1024 (Albedo/Normal/Metallic-Smoothness/AO), подключает их к материалам
    /// броневика/салона/скафандра/одежды/визора, пересобирает PBR-слои Terrain (Albedo+Normal+Mask 1024), настраивает
    /// SSAO в PC_Renderer.asset и тени/тени карты в PC_RPAsset.asset. Только графика — логика/коллайдеры/UI/сеть не меняются.
    /// </summary>
    public static class LunarGraphicsUpgrade
    {
        public const string PbrDir = "Assets/Resources/Prototype/PBR";
        public const string PbrResDir = "Prototype/PBR/";
        public const int TexSize = 1024;

        [MenuItem("Tools/Lunar Board/Apply Graphics Upgrade", priority = 20)]
        [MenuItem("Lunar Board/Apply Graphics Upgrade", priority = 20)]
        public static void ApplyAll()
        {
            float t0 = Time.realtimeSinceStartup;
            EnsurePbrTextures(false); // PBR-карты 1024×1024 (если ещё не сгенерированы).
            ApplyPbrToMaterialAssets(); // Материалы персонажа/броневика/салона.
            ConfigureUrpAssets(); // SSAO, тени/каскады/HDR.
            EnsureTerrainPbrLayers(); // Пересборка Terrain-слоёв с Normal Map/Mask 1024.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log($"[LunarGraphics] GRAPHICS_UPGRADE_OK in {(Time.realtimeSinceStartup - t0):0.0}s: pbr={CountTextures()}, terrainPbr={TerrainHasNormals()}, ssao={SsaoConfigured()}");
        }

        [MenuItem("Tools/Lunar Board/Regenerate PBR Textures (force)", priority = 21)]
        public static void ForceRegenerate()
        {
            EnsurePbrTextures(true); ApplyPbrToMaterialAssets(); AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("[LunarGraphics] PBR textures regenerated: " + CountTextures());
        }

        static int CountTextures() { return Directory.Exists(PbrDir) ? Directory.GetFiles(PbrDir, "PBR_*.png").Length : 0; }

        // --- 1. Процедурные PBR-текстуры 1024×1024 (бесшовные): IndMetal, Rubber, DashPlastic, Fabric, VisorGlass ---
        public static void EnsurePbrTextures(bool force)
        {
            Directory.CreateDirectory(PbrDir);
            string[] names = { "IndMetal", "Rubber", "DashPlastic", "Fabric", "VisorGlass", "Bark", "Rock", "Organic", "Crystal" }; // v0.64: +4 профиля окружения.
            for (int i = 0; i < names.Length; i++) // По профилям.
            {
                string n = names[i]; // Имя.
                bool complete = File.Exists(PbrDir + "/PBR_" + n + "_Albedo.png") && File.Exists(PbrDir + "/PBR_" + n + "_Normal.png") && File.Exists(PbrDir + "/PBR_" + n + "_Mask.png") && File.Exists(PbrDir + "/PBR_" + n + "_AO.png"); // Все 4 карты на диске.
                if (complete && !force) continue; // Уже сгенерированы.
                GenerateSet(n, i); // Генерируем PNG.
                AssetDatabase.ImportAsset(PbrDir + "/PBR_" + n + "_Albedo.png", ImportAssetOptions.ForceUpdate); // Импорт.
                ConfigureTextureImporter(n, "Albedo", false); ConfigureTextureImporter(n, "Normal", true); ConfigureTextureImporter(n, "Mask", false); ConfigureTextureImporter(n, "AO", false); // Настройки импорта.
                Debug.Log("[LunarGraphics] PBR set generated: " + n + " (" + TexSize + "×" + TexSize + " ×4 maps)"); // Лог.
            }
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh(); PbrTextures.ClearCache(); // Сброс рантайм-кэша (на случай если уже загружался).
        }

        static void ConfigureTextureImporter(string set, string map, bool isNormal)
        {
            string path = PbrDir + "/PBR_" + set + "_" + map + ".png"; TextureImporter imp = AssetImporter.GetAtPath(path) as TextureImporter; if (imp == null) return; // Импортер.
            imp.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default; // NormalMap для нормалей.
            imp.sRGBTexture = (!isNormal && map == "Albedo"); // sRGB только для альбедо.
            imp.alphaSource = map == "Mask" ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None; // Альфа в маске металл/глянец.
            imp.mipmapEnabled = true; imp.wrapMode = TextureWrapMode.Repeat; imp.filterMode = FilterMode.Trilinear; imp.anisoLevel = 8; imp.maxTextureSize = TexSize; // Параметры.
            imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.SaveAndReimport(); // Сжатие/применение.
        }

        // Процедурная генерация набора из 4 карт: Albedo (RGB), Normal (RGB), Mask (R=metallic, G=AO, A=smoothness), AO (G=occ).
        static void GenerateSet(string name, int kind)
        {
            int N = TexSize; float[] H = new float[N * N]; float[] MR = new float[N * N], MG = new float[N * N], MB = new float[N * N], Metal = new float[N * N], Smooth = new float[N * N]; // Буферы.
            for (int y = 0; y < N; y++) // По Y.
            {
                float v = (y + 0.5f) / N; // 0..1.
                for (int x = 0; x < N; x++) // По X.
                {
                    float u = (x + 0.5f) / N; int i = y * N + x; float h = 0.5f, r = 0.85f, g = 0.85f, b = 0.85f, met = 0f, sm = 0.3f; // Значения по умолчанию.
                    if (kind == 0) // IndMetal: крашеный индустриальный металл — панели, швы, заклёпки, царапины, потёртости.
                    {
                        float pu = u * 4f, pv = v * 4f; float fx = pu - Mathf.Floor(pu), fy = pv - Mathf.Floor(pv); // 4×4 панели.
                        float seam = Mathf.Max(1f - LunarMath.Smooth(0f, 0.035f, Mathf.Min(fx, 1f - fx)), 1f - LunarMath.Smooth(0f, 0.035f, Mathf.Min(fy, 1f - fy))); // Швы панелей.
                        float ru = fx - 0.5f, rv = fy - 0.5f; // Локальные координаты панели.
                        float rivet = 0f; // Заклёпки в 4 углах панели.
                        for (int cx = 0; cx < 2; cx++) for (int cy = 0; cy < 2; cy++) { float dx = ru - (cx == 0 ? -0.38f : 0.38f), dy = rv - (cy == 0 ? -0.38f : 0.38f); float d = Mathf.Sqrt(dx * dx + dy * dy); rivet = Mathf.Max(rivet, 1f - LunarMath.Smooth(0.035f, 0.055f, d)); }
                        float n1 = Fbm(u, v, 4, 4, 11), n2 = Fbm(u, v, 16, 3, 23), n3 = Fbm(u, v, 64, 2, 37), n4 = Hash01(x, y, 5); // Шумы.
                        float scratch = Mathf.Pow(1f - Mathf.Abs(Fbm(u * 1.0f, v * 1.0f, 96, 2, 71) * 2f - 1f), 14f) * Mathf.Clamp01(n1 * 1.5f); // Тонкие микро-царапины.
                        float wear = LunarMath.Smooth(0.58f, 0.80f, n1 * 0.6f + n2 * 0.4f); // Потёртости краски.
                        float dent = Fbm(u, v, 8, 3, 91); // Вмятины.
                        h = 0.52f + rivet * 0.30f - seam * 0.38f + scratch * 0.05f + dent * 0.05f + (n4 - 0.5f) * 0.025f; // Карта высот.
                        float alb = 0.80f + (n2 - 0.5f) * 0.16f + wear * 0.14f + scratch * 0.10f - seam * 0.26f; if (rivet > 0.05f) alb += rivet * 0.16f; // Альбедо-множитель.
                        float stain = LunarMath.Smooth(0.62f, 0.82f, Fbm(u + 0.13f, v + 0.37f, 6, 3, 55)); alb -= stain * 0.14f; // Масляные пятна.
                        r = alb * 0.95f; g = alb * 0.99f; b = alb * 1.05f; // Холодный стальной оттенок.
                        met = Mathf.Clamp01(0.52f + wear * 0.34f + scratch * 0.32f + rivet * 0.30f - seam * 0.25f); // Металличность: краска ниже, потёртости/заклёпки выше.
                        sm = Mathf.Clamp01(0.40f + wear * 0.20f + scratch * 0.25f + rivet * 0.12f - seam * 0.22f - stain * 0.12f); // Глянец: краска/потёртости/царапины.
                    }
                    else if (kind == 1) // Rubber: резиновые уплотнители — рёбра, микрорельеф, матовость.
                    {
                        float rib = Mathf.Abs(Mathf.Sin(v * Mathf.PI * 16f + Mathf.Sin(u * Mathf.PI * 2f) * 0.35f)); // Поперечные рёбра уплотнителя.
                        float n1 = Fbm(u, v, 16, 3, 101), n2 = Fbm(u, v, 64, 2, 113), n3 = Hash01(x, y, 7); // Шумы.
                        h = 0.45f + rib * 0.26f + n1 * 0.08f + (n3 - 0.5f) * 0.04f; // Высота.
                        float alb = 0.80f + rib * 0.10f + (n2 - 0.5f) * 0.12f; r = alb * 0.98f; g = alb * 0.98f; b = alb * 1.0f; // Тёмная резина.
                        met = 0.02f; sm = Mathf.Clamp01(0.14f + rib * 0.06f + n2 * 0.05f); // Матовый.
                    }
                    else if (kind == 2) // DashPlastic: матовый пластик торпедо — мелкое зерно, лёгкая шлифовка.
                    {
                        float n1 = Fbm(u, v, 24, 3, 131), n2 = Fbm(u, v, 96, 2, 149), n3 = Hash01(x, y, 9); // Шумы.
                        float brush = Mathf.Sin(v * Mathf.PI * 220f + Fbm(u, v, 8, 2, 151) * 6f) * 0.5f + 0.5f; // Лёгкая шлифовка.
                        float speck = LunarMath.Smooth(0.86f, 0.97f, n3); // Крупка.
                        h = 0.5f + (n3 - 0.5f) * 0.06f + n2 * 0.06f + brush * 0.03f + speck * 0.05f; // Высота.
                        float alb = 0.84f + (n2 - 0.5f) * 0.10f + (n3 - 0.5f) * 0.06f + speck * 0.06f; r = alb * 0.98f; g = alb; b = alb * 1.02f; // Нейтральный пластик.
                        met = 0.0f; sm = Mathf.Clamp01(0.28f + (n2 - 0.5f) * 0.10f - speck * 0.05f); // Матовый с мягким бликом.
                    }
                    else if (kind == 3) // Fabric v0.78: плотная нейлоновая/кевларовая ткань скафандра — частое переплетение нитей, саржа, рипстоп-швы с двойной строчкой.
                    {
                        float T = 128f; float cu = u * T, cv = v * T; // 128 нитей по основе и утку (бесшовно, целая частота).
                        float fu = cu - Mathf.Floor(cu), fv = cv - Mathf.Floor(cv); // Локальные координаты ячейки ткани.
                        float warp = Mathf.Sin(fu * Mathf.PI), weft = Mathf.Sin(fv * Mathf.PI); // Профиль нитей основы/утка.
                        float over = ((Mathf.FloorToInt(cu) + Mathf.FloorToInt(cv)) & 1) == 0 ? 1f : 0f; // Классическое переплетение 1×1.
                        float weave = over > 0.5f ? (warp * 0.72f + weft * 0.28f) : (warp * 0.28f + weft * 0.72f); // Ткацкий рисунок.
                        float twill = Mathf.Sin((u + v) * Mathf.PI * 2f * 64f) * 0.5f + 0.5f; // Диагональная саржа (кевлар/нейлон).
                        float wob = Fbm(u, v, 16, 2, 179) - 0.5f; float yarn = Mathf.Sin((u * 64f + wob * 1.6f) * Mathf.PI * 2f) * 0.5f + 0.5f; // Слегка волнистые пучки нитей.
                        float du = Mathf.Abs(u * 8f - Mathf.Round(u * 8f)), dv = Mathf.Abs(v * 8f - Mathf.Round(v * 8f)); // Рипстоп-сетка 8×8.
                        float seamU = 1f - LunarMath.Smooth(0.007f, 0.020f, du), seamV = 1f - LunarMath.Smooth(0.007f, 0.020f, dv); // Усиленные швы-ленты.
                        float dd = Mathf.Abs(((u + v) * 2f) - Mathf.Round((u + v) * 2f)) * 0.5f; float seamD = 1f - LunarMath.Smooth(0.006f, 0.018f, dd); // Диагональные швы панелей.
                        float seam = Mathf.Max(Mathf.Max(seamU, seamV), seamD * 0.85f); // Общий рельеф швов.
                        float stitch = (Mathf.Pow(Mathf.Abs(Mathf.Sin(u * 192f * Mathf.PI)), 3f) * seamU + Mathf.Pow(Mathf.Abs(Mathf.Sin(v * 192f * Mathf.PI)), 3f) * seamV) * 0.8f; // Строчка вдоль швов.
                        float fuzz = Fbm(u, v, 128, 2, 173), n1 = Fbm(u, v, 8, 3, 181); // Микро-ворс и мягкие замины.
                        float crease = LunarMath.Smooth(0.56f, 0.80f, Fbm(u + 0.31f, v + 0.17f, 6, 3, 191)); // Мягкие потёртости/заломы ткани.
                        h = 0.36f + weave * 0.21f + twill * 0.05f + yarn * 0.05f + seam * 0.22f + stitch * 0.07f + (fuzz - 0.5f) * 0.06f + n1 * 0.05f; // Плотный микрорельеф ткани.
                        float alb = 0.74f + weave * 0.15f + twill * 0.04f + yarn * 0.05f + seam * 0.15f + stitch * 0.05f + (n1 - 0.5f) * 0.10f + (fuzz - 0.5f) * 0.05f + crease * 0.04f; // Нейтральная ткань (цвет задаёт материал).
                        r = alb * 0.99f; g = alb; b = alb * 1.02f; // Лёгкий холодный оттенок нейлона.
                        met = 0.0f; sm = Mathf.Clamp01(0.20f + weave * 0.12f + yarn * 0.05f + seam * 0.13f + stitch * 0.05f + crease * 0.03f); // Полуматовая ткань с бликом на нитях и швах.
                    }
                    else if (kind == 5) // Bark: фактурная кора — продольные волокна, борозды, чешуйки и лишайник.
                    {
                        float warp = Fbm(u, v, 6, 3, 211); float grainV = Mathf.Sin((u * 16f + (warp - 0.5f) * 2.2f) * Mathf.PI * 2f) * 0.5f + 0.5f; // Продольные волокна (целая частота по u — бесшовно).
                        float fiber = Mathf.Pow(grainV, 1.6f); float n1 = Fbm(u, v, 8, 3, 223), n2 = Fbm(u, v, 48, 2, 227), n3 = Hash01(x, y, 13); // Шумы.
                        float crack = Mathf.Pow(1f - Mathf.Abs(Fbm(u, v, 24, 2, 229) * 2f - 1f), 10f) * 0.6f; float knot = LunarMath.Smooth(0.78f, 0.96f, Fbm(u, v, 6, 2, 231)); // Трещины/сучки.
                        h = 0.34f + fiber * 0.28f + n1 * 0.14f + n2 * 0.10f - crack * 0.18f + knot * 0.12f + (n3 - 0.5f) * 0.03f; // Рельеф коры.
                        float alb = 0.80f + (n1 - 0.5f) * 0.20f + fiber * 0.12f - crack * 0.30f - knot * 0.08f + (n2 - 0.5f) * 0.10f; // Альбедо-множитель.
                        r = alb * 0.96f; g = alb * 0.93f; b = alb * 0.90f; met = 0.0f; sm = Mathf.Clamp01(0.16f + fiber * 0.08f - crack * 0.06f); // Матовая кора.
                    }
                    else if (kind == 6) // Rock: слоистая обточенная порода — слои, поры, трещины, минеральная крошка.
                    {
                        float warp = Fbm(u, v, 4, 3, 241); float strata = Mathf.Sin((v * 6f + (warp - 0.5f) * 1.2f) * Mathf.PI * 2f) * 0.5f + 0.5f; // Слои породы (бесшовно).
                        float n1 = Fbm(u, v, 8, 4, 251), n2 = Fbm(u, v, 32, 3, 257), n3 = Fbm(u, v, 96, 2, 263), hsh = Hash01(x, y, 17); // Шумы.
                        float crack = Mathf.Pow(1f - Mathf.Abs(Fbm(u, v, 20, 2, 269) * 2f - 1f), 12f); // Тонкие трещины.
                        float pit = LunarMath.Smooth(0.82f, 0.96f, hsh) * LunarMath.Smooth(0.45f, 0.7f, n2); // Поры/каверны.
                        h = 0.34f + strata * 0.18f + n1 * 0.20f + n2 * 0.14f + n3 * 0.08f - crack * 0.16f - pit * 0.15f; // Рельеф.
                        float alb = 0.82f + (n1 - 0.5f) * 0.18f + (strata - 0.5f) * 0.14f + (n2 - 0.5f) * 0.12f - crack * 0.32f - pit * 0.18f; // Альбедо.
                        r = alb * 0.98f; g = alb * 0.97f; b = alb * 1.00f; met = Mathf.Clamp01(0.05f + crack * 0.12f + hsh * 0.08f); sm = Mathf.Clamp01(0.14f + n2 * 0.10f - crack * 0.06f); // Камень.
                    }
                    else if (kind == 7) // Organic: биолюминесцентная органика — прожилки, поры, мелкие крапинки.
                    {
                        float n1 = Fbm(u, v, 6, 3, 271), n2 = Fbm(u, v, 24, 3, 277), n3 = Fbm(u, v, 96, 2, 281), hsh = Hash01(x, y, 19); // Шумы.
                        float vein = Mathf.Pow(1f - Mathf.Abs(Fbm(u, v, 10, 3, 283) * 2f - 1f), 6f); // Сеть прожилок.
                        float pore = LunarMath.Smooth(0.78f, 0.94f, hsh); // Поры/споры.
                        h = 0.44f + vein * 0.20f + n1 * 0.14f + n2 * 0.10f + n3 * 0.06f + pore * 0.06f; // Рельеф органики.
                        float alb = 0.82f + (n1 - 0.5f) * 0.14f + (vein - 0.3f) * 0.16f + (n2 - 0.5f) * 0.10f - pore * 0.08f; // Альбедо.
                        r = alb * 0.97f; g = alb * 1.0f; b = alb * 0.99f; met = 0.0f; sm = Mathf.Clamp01(0.28f + vein * 0.12f + n2 * 0.06f); // Мягкий глянец.
                    }
                    else if (kind == 8) // Crystal: гранёные кристаллы — сколы, внутренние трещины, морозная огранка.
                    {
                        float n1 = Fbm(u, v, 4, 3, 291), n2 = Fbm(u, v, 18, 3, 293), n3 = Fbm(u, v, 64, 2, 307); // Шумы.
                        float facet = Mathf.Abs(Fbm(u * 1.0f, v * 1.0f, 10, 3, 311) * 2f - 1f); float ridge = Mathf.Pow(1f - facet, 5f); // Гранёные сколы/трещины.
                        float frost = Mathf.Pow(1f - Mathf.Abs(Fbm(u, v, 48, 2, 313) * 2f - 1f), 9f); // Морозные прожилки.
                        h = 0.40f + ridge * 0.26f + frost * 0.12f + n1 * 0.12f + n2 * 0.10f + n3 * 0.05f; // Рельеф кристалла.
                        float alb = 0.86f + (n1 - 0.5f) * 0.12f + ridge * 0.14f + frost * 0.10f + (n2 - 0.5f) * 0.08f; // Альбедо-множитель.
                        r = alb * 0.96f; g = alb * 1.0f; b = alb * 1.05f; met = Mathf.Clamp01(0.10f + ridge * 0.18f); sm = Mathf.Clamp01(0.48f + ridge * 0.18f + frost * 0.12f); // Стеклянистый блеск.
                    }
                    else // VisorGlass: глянцевое стекло визора — лёгкие разводы, пыль по краям, микроцарапины.
                    {
                        float n1 = Fbm(u, v, 6, 3, 191), n2 = Fbm(u, v, 48, 2, 197); float dust = LunarMath.Smooth(0.28f, 0.0f, Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v))); // Пыль у краёв.
                        float streak = Mathf.Pow(1f - Mathf.Abs(Fbm(u, v, 32, 2, 199) * 2f - 1f), 10f) * 0.5f; // Микроцарапины.
                        h = 0.5f + n1 * 0.03f + streak * 0.02f + dust * 0.02f; // Почти гладкое.
                        float alb = 0.72f + n1 * 0.12f + dust * 0.08f + streak * 0.10f; r = alb * 0.72f; g = alb * 0.86f; b = alb * 1.08f; // Холодный сине-стальной оттенок.
                        met = Mathf.Clamp01(0.30f - dust * 0.18f); sm = Mathf.Clamp01(0.94f - dust * 0.35f - streak * 0.05f); // Глянцевое стекло (пыль матовая).
                    }
                    MR[i] = r; MG[i] = g; MB[i] = b; Metal[i] = met; Smooth[i] = sm; H[i] = h; // Сохраняем.
                }
            }
            // Карты Normal и AO из высот.
            Color[] albPx = new Color[N * N], nrmPx = new Color[N * N], maskPx = new Color[N * N], aoPx = new Color[N * N]; float strength = kind == 0 ? 9f : (kind == 1 ? 11f : (kind == 2 ? 4.5f : (kind == 3 ? 13f : (kind == 5 ? 11f : (kind == 6 ? 11f : (kind == 7 ? 7f : (kind == 8 ? 9f : 2f))))))); // Сила нормалей (v0.78: Fabric 13 — рельеф плетения/швов).
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                int i = y * N + x; int xm = (x + N - 1) % N, xp = (x + 1) % N, ym = (y + N - 1) % N, yp = (y + 1) % N; // Соседи.
                float dx = (H[y * N + xp] - H[y * N + xm]) * strength, dy = (H[yp * N + x] - H[ym * N + x]) * strength; Vector3 n = new Vector3(-dx, -dy, 1f).normalized; // Нормаль.
                nrmPx[i] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f); // Кодирование.
                float avg = (H[y * N + xp] + H[y * N + xm] + H[yp * N + x] + H[ym * N + x] + H[ym * N + xm] + H[yp * N + xp] + H[ym * N + xp] + H[yp * N + xm]) * 0.125f; // Среднее окружение.
                float ao = Mathf.Clamp01(0.86f + (H[i] - avg) * (kind == 1 ? 7f : ((kind == 5 || kind == 6 || kind == 8) ? 6.5f : 5.5f)) + (H[i] - 0.45f) * 0.18f); // AO.
                albPx[i] = new Color(Mathf.Clamp01(MR[i]), Mathf.Clamp01(MG[i]), Mathf.Clamp01(MB[i]), 1f); // Альбедо.
                maskPx[i] = new Color(Mathf.Clamp01(Metal[i]), ao, 0f, Mathf.Clamp01(Smooth[i] * (0.75f + ao * 0.25f))); // R=metallic, G=AO, A=smoothness.
                aoPx[i] = new Color(ao, ao, ao, 1f); // Отдельная карта Occlusion.
            }
            SavePng(PbrDir + "/PBR_" + name + "_Albedo.png", N, albPx, false); SavePng(PbrDir + "/PBR_" + name + "_Normal.png", N, nrmPx, true); SavePng(PbrDir + "/PBR_" + name + "_Mask.png", N, maskPx, true); SavePng(PbrDir + "/PBR_" + name + "_AO.png", N, aoPx, true); // Пишем PNG.
        }

        static void SavePng(string path, int N, Color[] px, bool linear)
        {
            Texture2D tex = new Texture2D(N, N, TextureFormat.RGBA32, false, linear); tex.SetPixels(px); tex.Apply(false); // Временная текстура.
            byte[] png = tex.EncodeToPNG(); UnityEngine.Object.DestroyImmediate(tex); if (File.Exists(path)) File.Delete(path); File.WriteAllBytes(path, png); // PNG на диск.
        }

        // --- Бесшовный шум (быстрый value noise с обёрткой периода) ---
        static float Hash01(int x, int y, int seed)
        {
            unchecked { uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177); h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16; return (h & 0xFFFFFFu) / 16777215f; }
        }
        static float ValueNoise(float u, float v, int period, int seed)
        {
            float x = u * period, y = v * period; int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y); float fx = x - x0, fy = y - y0; fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); // Сглаживание.
            int xa = ((x0 % period) + period) % period, xb = (xa + 1) % period, ya = ((y0 % period) + period) % period, yb = (ya + 1) % period; // Обёртка периода (бесшовность).
            float a = Hash01(xa, ya, seed), b = Hash01(xb, ya, seed), c = Hash01(xa, yb, seed), d = Hash01(xb, yb, seed); // Узлы.
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy); // Билинейное смешивание.
        }
        static float Fbm(float u, float v, int period, int octaves, int seed)
        {
            float sum = 0f, amp = 0.5f, norm = 0f; int p = period; // Накопители.
            for (int o = 0; o < octaves; o++) { sum += ValueNoise(u, v, p, seed + o * 131) * amp; norm += amp; amp *= 0.5f; p *= 2; } // Октавы.
            return sum / norm; // 0..1.
        }

        // --- 2. Применение PBR к ассетам материалов (персонаж/броневик/салон/окружение) ---
        public static void ApplyPbrToMaterialAssets()
        {
            int applied = 0, total = 0; HashSet<string> seen = new HashSet<string>(); // Счётчики (уникальные материалы).
            string[] dirs = { "Assets/Resources/Prototype/Character/Materials", "Assets/Resources/Prototype/Vehicle", "Assets/Resources/Prototype/Interior", "Assets/Resources/Prototype/Environment", "Assets/Resources/Prototype/Resources", "Assets/Models/Vehicle/Materials" }; // Папки материалов (v0.69: + ресурсы/лут Res*).
            foreach (string dir in dirs) // По папкам.
            {
                if (!Directory.Exists(dir)) continue; // Нет папки.
                foreach (string file in Directory.GetFiles(dir, "*.mat", SearchOption.AllDirectories)) // Все .mat.
                {
                    string path = file.Replace('\\', '/'); if (!seen.Add(path)) continue; // Уникальность.
                    Material m = AssetDatabase.LoadAssetAtPath<Material>(path); if (m == null) continue; total++; // Материал.
                    PbrTextures.Profile p = ProfileByName(m.name); // Профиль по имени.
                    if (p == PbrTextures.Profile.None) continue; // Не наш материал.
                    if (PbrTextures.ApplyProfile(m, p)) { EditorUtility.SetDirty(m); applied++; } // Применяем карты.
                }
            }
            AssetDatabase.SaveAssets(); // Сохраняем.
            Debug.Log($"[LunarGraphics] PBR material assets: applied={applied}/{total}"); // Лог.
        }

        static PbrTextures.Profile ProfileByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return PbrTextures.Profile.None; // Пусто.
            string n = name.ToLowerInvariant(); // Низкий регистр.
            if (n.StartsWith("cockpit")) return PbrTextures.Profile.None; // v0.60: материалы детализированной кабины Cockpit* — собственная ретро-палитра (без PBR-текстур).
            if (n.StartsWith("env") || n.StartsWith("dress") || n.StartsWith("hand") || n.StartsWith("res")) return PbrTextures.ProfileFor(name); // v0.69: окружение/карта/резак/ресурсы — профили Bark/Rock/Organic/Crystal/IndMetal/Rubber/пластик.
            if (n.StartsWith("char")) return PbrTextures.ProfileFor(name); // Материалы персонажа — по тем же правилам, что в рантайме.
            if (n.Contains("glow") || n.Contains("emiss") || n.Contains("lamp") || n.Contains("led") || n.Contains("light") || n.Contains("headlight") || n.Contains("screen") || n.Contains("radar") || n.Contains("screenmat")) return PbrTextures.Profile.None; // Светящиеся/экранные — без PBR.
            if (n.Contains("glass") || n.Contains("visor")) return PbrTextures.Profile.VisorGlass; // Стекло/визор.
            if (n.Contains("rubber") || n.Contains("tire") || n.Contains("seal") || n.Contains("gasket")) return PbrTextures.Profile.Rubber; // Резина.
            if (n.Contains("plastic") || n.Contains("dark") || n.Contains("rubber") || n.Contains("beige") || n.Contains("olive") || n.Contains("interior") || n.Contains("dash")) return PbrTextures.Profile.DashPlastic; // Пластик торпедо/салона.
            if (n.Contains("metal") || n.Contains("steel") || n.Contains("hull") || n.Contains("armor") || n.Contains("plate") || n.Contains("frame") || n.Contains("cockpit") || n.Contains("copper") || n.Contains("chrome") || n.Contains("bolt") || n.Contains("weld")) return PbrTextures.Profile.IndMetal; // Крашеный металл.
            return PbrTextures.Profile.None; // Прочее не трогаем.
        }

        // --- 3. URP: SSAO в PC_Renderer.asset + тени/HDR в PC_RPAsset.asset ---
        public static void ConfigureUrpAssets()
        {
            const string rendererPath = "Assets/Settings/PC_Renderer.asset", rpPath = "Assets/Settings/PC_RPAsset.asset"; // Файлы URP.
            // SSAO: находим sub-ассет ScreenSpaceAmbientOcclusion и настраиваем через SerializedObject.
            UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath(rendererPath); // Все объекты файла рендерера.
            bool ssao = false; // Нашли/настроили.
            foreach (UnityEngine.Object o in subs) // По объектам.
            {
                if (o == null || o.GetType().Name != "ScreenSpaceAmbientOcclusion") continue; // Только SSAO.
                SerializedObject so = new SerializedObject(o); // Сериализованное представление.
                SetProp(so, "m_Active", true); SetProp(so, "m_Settings.Intensity", 0.9f); SetProp(so, "m_Settings.Radius", 0.5f); SetProp(so, "m_Settings.DirectLightingStrength", 0.32f); SetProp(so, "m_Settings.Downsample", false); SetProp(so, "m_Settings.AfterOpaque", false); SetProp(so, "m_Settings.Samples", 2); SetProp(so, "m_Settings.BlurQuality", 1); SetProp(so, "m_Settings.Falloff", 100f); SetProp(so, "m_Settings.Source", 1); SetProp(so, "m_Settings.NormalSamples", 1); SetProp(so, "m_Settings.AOMethod", 0);
                so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(o); ssao = true; // Применяем.
            }
            // URP Asset: тени 2048/4096 по качеству (дефолт ассета — 4096/4 каскада/мягкие тени), HDR, доп. тени.
            UnityEngine.Object rp = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(rpPath); // Ассет URP.
            if (rp != null) { SerializedObject so = new SerializedObject(rp); SetProp(so, "m_MainLightShadowmapResolution", 4096); SetProp(so, "m_AdditionalLightsShadowmapResolution", 2048); SetProp(so, "m_ShadowDistance", 260f); SetProp(so, "m_ShadowCascadeCount", 4); SetProp(so, "m_SoftShadowsSupported", true); SetProp(so, "m_SupportsHDR", true); SetProp(so, "m_RequireDepthTexture", true); SetProp(so, "m_RequireOpaqueTexture", true); so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(rp); } // Настройки.
            AssetDatabase.SaveAssets(); // Сохраняем.
            Debug.Log($"[LunarGraphics] URP configured: SSAO={(ssao ? "High default (Intensity 0.9, Radius 0.5)" : "feature not found")}, PC_RPAsset shadows=4096 max / cascade 4 / soft / HDR");
        }

        static bool SsaoConfigured()
        {
            UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath("Assets/Settings/PC_Renderer.asset"); foreach (UnityEngine.Object o in subs) if (o != null && o.GetType().Name == "ScreenSpaceAmbientOcclusion") return true; return false; // Есть ли фича.
        }

        static void SetProp(SerializedObject so, string path, object value)
        {
            SerializedProperty p = so.FindProperty(path); if (p == null) return; // Нет свойства.
            switch (p.propertyType) // По типу.
            {
                case SerializedPropertyType.Boolean: p.boolValue = Convert.ToBoolean(value); break; // Bool.
                case SerializedPropertyType.Integer: p.intValue = Convert.ToInt32(value); break; // Int/enum.
                case SerializedPropertyType.Enum: p.enumValueIndex = Convert.ToInt32(value); break; // Enum.
                case SerializedPropertyType.Float: p.floatValue = Convert.ToSingle(value); break; // Float.
            }
        }

        // --- 4. Terrain: пересборка слоёв с PBR (Albedo + Normal + Mask 1024×1024) ---
        public static void EnsureTerrainPbrLayers()
        {
            if (TerrainHasNormals()) return; // Уже PBR-слои.
            Debug.Log("[LunarGraphics] Terrain layers have no PBR normal maps — rebaking 6 PBR layers (1024×1024) + 16 tiles...");
            LunarTerrainAssetSetup.ForceBake(); // Пересборка Terrain-ассетов с новыми LunarTerrainBuilder.CreateLayersAssets (PBR).
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        }

        static bool TerrainHasNormals()
        {
            TerrainLayer l = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/Resources/Prototype/Terrain/Layers/Lunar_RegolithBase.terrainlayer"); // Эталонный слой.
            return l != null && l.normalMapTexture != null && l.diffuseTexture != null && l.diffuseTexture.width >= 1024; // Есть Normal Map и 1024 альбедо.
        }
    }
}
