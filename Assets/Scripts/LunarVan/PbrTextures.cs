using System.Collections.Generic; // Dictionary.
using UnityEngine; // Material, Texture2D, Color, Shader.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.59: библиотека процедурных PBR-текстур (Albedo/Normal/Metallic-Smoothness/Occlusion), сгенерированных Editor-скриптом
    /// LunarGraphicsUpgrade в Resources/Prototype/PBR. Применяет карты к URP Lit-материалам (RuntimeKit.Lit, материалы FBX/персонажа),
    /// сохраняя базовый цвет-тон материала. Только визуал: логика, коллайдеры, UI и сеть не затрагиваются.
    /// </summary>
    public static class PbrTextures
    {
        public const string ResourceDir = "Prototype/PBR/"; // Папка PBR-текстур в Resources.
        public enum Profile { None = 0, IndMetal = 1, Rubber = 2, DashPlastic = 3, Fabric = 4, VisorGlass = 5, Bark = 6, Rock = 7, Organic = 8, Crystal = 9 } // Профили поверхностей (v0.64: добавлены Bark/Rock/Organic/Crystal для окружения).

        public class Set { public Texture2D Albedo, Normal, Mask, Ao; public float Tiling; public float Brightness; public float NormalScale; } // Набор карт профиля.
        static readonly Dictionary<Profile, Set> _sets = new Dictionary<Profile, Set>(); // Кэш загруженных наборов.
        static readonly Dictionary<string, Profile> _profileByKey = new Dictionary<string, Profile>(); // Кэш классификации ключей.

        // Имена файлов профилей (совпадают с генератором LunarGraphicsUpgrade).
        static string SetName(Profile p) { switch (p) { case Profile.IndMetal: return "IndMetal"; case Profile.Rubber: return "Rubber"; case Profile.DashPlastic: return "DashPlastic"; case Profile.Fabric: return "Fabric"; case Profile.VisorGlass: return "VisorGlass"; case Profile.Bark: return "Bark"; case Profile.Rock: return "Rock"; case Profile.Organic: return "Organic"; case Profile.Crystal: return "Crystal"; default: return ""; } }

        // Загружает набор карт профиля из Resources (лениво, с кэшем).
        public static Set Load(Profile p)
        {
            if (p == Profile.None) return null; // Нет профиля.
            if (_sets.TryGetValue(p, out Set s)) return s; // Уже загружен.
            string n = SetName(p); // Имя набора.
            s = new Set // Загружаем PNG как Texture2D (Normal — импортирован как NormalMap, Mask/AO — линейные).
            {
                Albedo = Resources.Load<Texture2D>(ResourceDir + "PBR_" + n + "_Albedo"),
                Normal = Resources.Load<Texture2D>(ResourceDir + "PBR_" + n + "_Normal"),
                Mask = Resources.Load<Texture2D>(ResourceDir + "PBR_" + n + "_Mask"),
                Ao = Resources.Load<Texture2D>(ResourceDir + "PBR_" + n + "_AO"),
                Tiling = p == Profile.Fabric ? 2.2f : (p == Profile.Bark ? 1.6f : (p == Profile.Rock ? 1.2f : (p == Profile.Organic ? 1.4f : (p == Profile.Crystal ? 1.0f : (p == Profile.Rubber ? 1.5f : 1.0f))))),
                Brightness = p == Profile.Fabric ? 1.12f : (p == Profile.IndMetal ? 1.12f : (p == Profile.DashPlastic ? 1.1f : (p == Profile.Bark ? 0.98f : (p == Profile.Rock ? 1.02f : (p == Profile.Organic ? 1.0f : (p == Profile.Crystal ? 1.12f : (p == Profile.Rubber ? 1.25f : 1.05f))))))),
                NormalScale = p == Profile.Rubber ? 1.3f : (p == Profile.Bark ? 1.35f : (p == Profile.Rock ? 1.45f : (p == Profile.Organic ? 1.15f : (p == Profile.Crystal ? 1.25f : (p == Profile.Fabric ? 1.15f : (p == Profile.VisorGlass ? 0.25f : 1.0f))))))
            };
            if (s.Albedo == null && s.Normal == null && s.Mask == null) s = null; // Текстур ещё нет (до запуска Editor-скрипта) — работаем без PBR.
            _sets[p] = s; return s; // Кэш.
        }

        // Классификация материала по ключу/имени: только броневик/салон/скафандр/одежда/визор (остальной мир не трогаем).
        public static Profile ProfileFor(string key)
        {
            if (string.IsNullOrEmpty(key)) return Profile.None; // Пусто.
            if (_profileByKey.TryGetValue(key, out Profile cached)) return cached; // Кэш.
            string k = key; Profile p = Profile.None; // Результат.
            if (k.StartsWith("Ar")) // Материалы броневика/кабины (VanRig/Cockpit/Interior).
            {
                if (k.StartsWith("ArGlass")) p = Profile.VisorGlass; // Стёкла.
                else if (k == "ArTire") p = Profile.Rubber; // Резина.
                else if (k == "ArInterior" || k == "ArPanel" || k == "ArDark") p = Profile.DashPlastic; // Пластик торпедо/салона.
                else if (k == "ArSeat") p = Profile.Fabric; // Обивка сидений.
                else if (k == "ArHeadlight" || k == "ArLed" || k == "ArTail" || k.StartsWith("ArLamp") || k == "ArGlow" || k == "ArLightGlow") p = Profile.None; // Светящиеся элементы без PBR.
                else p = Profile.IndMetal; // Крашеный индустриальный металл (Hull/Plate/Armor/Light/Accent/Hazard/Metal/Bolt/Weld).
            }
            else if (k.StartsWith("Char")) // Скафандр, одежда, визор, перчатки/ботинки.
            {
                if (k == "CharSkin" || k == "CharEyeWhite" || k == "CharLed" || k == "CharDark") p = Profile.None; // Кожа/глаза/светодиоды/тёмный пластик без карт.
                else if (k.Contains("Visor")) p = Profile.VisorGlass; // Глянцевый визор шлема/тактический визор.
                else if (k == "CharGlove" || k == "CharBoot") p = Profile.Rubber; // Перчатки/ботинки.
                else if (k == "CharJacketTrim" || k.Contains("Accent") || k.Contains("Hazard") || k == "CharMetal") p = Profile.IndMetal; // Металлические застёжки/фурнитура.
                else if (k == "CharJacket" || k == "CharPants" || k == "CharSuit" || k == "CharSuitDark" || k == "CharPack" || k.Contains("Cloth") || k.Contains("Fabric")) p = Profile.Fabric; // Плотная ткань скафандра/гражданской одежды.
                else p = Profile.None; // Остальное.
            }
            else if (k.StartsWith("Env") || k.StartsWith("Dress") || k.StartsWith("Hand") || k.StartsWith("Laser") || k.StartsWith("Res")) // v0.69: окружение/карта/резак + ресурсы/лут.
            {
                string n = k.ToLowerInvariant(); // Имя в нижнем регистре.
                if (n.Contains("crystalglass") || n.Contains("iceglass")) p = Profile.None; // Прозрачные грани кристалла/льда — без PBR Albédo (только материал-стекло).
                else if (n.Contains("crystal") || n.Contains("ice")) p = Profile.Crystal; // Кристаллы/лёд: нормали трещин/граней.
                else if (n.Contains("lamp") || n.Contains("glow") || n.Contains("led") || n.Contains("screen")) p = Profile.None; // Светящиеся элементы без PBR.
                else if (n.Contains("bark") || n.Contains("trunk") || n.Contains("root") || n.Contains("wood")) p = Profile.Bark; // Кора/древесина.
                else if (n.Contains("leaf") || n.Contains("canopy") || n.Contains("bush") || n.Contains("spore") || n.Contains("organic") || n.Contains("foliage") || n.Contains("fern") || n.Contains("coral") || n.Contains("moss") || n.Contains("mushroom")) p = Profile.Organic; // Биолюминесцентная органика/кроны/папоротники/кораллы.
                else if (n.Contains("rock") || n.Contains("stone") || n.Contains("concrete")) p = Profile.Rock; // Скалы/бетон.
                else if (n.Contains("rubber") || n.Contains("tire") || n.Contains("tape")) p = Profile.Rubber; // Резина/лента.
                else if (n.Contains("plastic") || n.Contains("beige") || n.Contains("battery") || n.Contains("polymer") || n.Contains("label")) p = Profile.DashPlastic; // Пластик/корпуса/этикетки.
                else if (n.Contains("metal") || n.Contains("steel") || n.Contains("rust") || n.Contains("orange") || n.Contains("hazard") || n.Contains("enamel") || n.Contains("bolt") || n.Contains("copper") || n.Contains("gold") || n.Contains("circuit") || n.Contains("solar")) p = Profile.IndMetal; // Металл/эмаль/медь/платы/солнечные панели.
                else p = Profile.None; // Остальное без PBR.
            }
            _profileByKey[key] = p; return p; // Кэш.
        }

        // Применяет PBR-карты к материалу (URP Lit) по ключу. colorTint — базовый цвет материала (сохраняется как оттенок).
        public static bool Apply(Material m, string key)
        {
            if (m == null || m.shader == null) return false; // Нет материала.
            if (!m.shader.name.Contains("Universal Render Pipeline/Lit")) return false; // Только URP Lit (TerrainLit/частицы/скибокс не трогаем).
            Profile p = ProfileFor(key); if (p == Profile.None) return false; // Профиль не назначен.
            return ApplyProfile(m, p); // Применяем набор.
        }

        // Применяет конкретный профиль к URP Lit-материалу (используется и Editor-ом для ассетов материалов).
        public static bool ApplyProfile(Material m, Profile p)
        {
            if (m == null || m.shader == null || !m.shader.name.Contains("Universal Render Pipeline/Lit")) return false; // Только URP Lit.
            Set s = Load(p); if (s == null) return false; // Нет текстур.
            Color baseColor = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white; // Исходный цвет-тон.
            float metallic = m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f; // Исходные параметры (для совместимости).
            float smooth = m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : 0.5f; // Глянец.
            bool freshAlbedo = s.Albedo != null && m.GetTexture("_BaseMap") != s.Albedo; // Набор ещё не применён к материалу (повторный BuildWindows не умножает яркость снова).
            if (s.Albedo != null) { m.SetTexture("_BaseMap", s.Albedo); m.SetTexture("_MainTex", s.Albedo); m.SetTextureScale("_BaseMap", Vector2.one * s.Tiling); m.SetTextureScale("_MainTex", Vector2.one * s.Tiling); m.SetColor("_BaseColor", freshAlbedo ? new Color(Mathf.Clamp01(baseColor.r * s.Brightness), Mathf.Clamp01(baseColor.g * s.Brightness), Mathf.Clamp01(baseColor.b * s.Brightness), baseColor.a) : baseColor); } // Альбедо-текстура с сохранением оттенка (идемпотентно).
            if (s.Normal != null) { m.SetTexture("_BumpMap", s.Normal); m.SetFloat("_BumpScale", s.NormalScale); m.EnableKeyword("_NORMALMAP"); } // Normal Map.
            if (s.Mask != null) { m.SetTexture("_MetallicGlossMap", s.Mask); m.SetFloat("_Metallic", 1f); m.SetFloat("_Smoothness", 1f); m.EnableKeyword("_METALLICSPECGLOSSMAP"); } // Раздельные Metallic (R) и Smoothness (A) из карты.
            if (s.Ao != null) { m.SetTexture("_OcclusionMap", s.Ao); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_OCCLUSIONMAP"); } // Occlusion (G).
            m.SetFloat("_Surface", 0f); // Непрозрачный.
            if (m.HasProperty("_WorkflowMode")) m.SetFloat("_WorkflowMode", 1f); // Metallic workflow.
            return true; // Применено.
        }

        // Сбрасывает кэш (например, после Editor-генерации текстур в том же процессе).
        public static void ClearCache() { _sets.Clear(); _profileByKey.Clear(); }
    }
}
