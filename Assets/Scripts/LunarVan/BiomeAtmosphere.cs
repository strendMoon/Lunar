using UnityEngine; // Color, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.65: палитра спокойной атмосферы по биомам (оттенок тумана/дымки, ambient и солнца) и цветов спор/пыльцы.
    /// Плавно смешивается на границах секций (те же 180 м, что и у рельефа PlanetTerrain) — при переезде из биома в биом
    /// меняется оттенок дымки и освещения, не ломая базовые константы спокойного тумана и бурю.
    /// </summary>
    public static class BiomeAtmosphere
    {
        // Порядок: CrystalForest, IndustrialCanyon, RiftBridges, GeyserPlateau.
        static readonly Color[] FogColors = { new Color(0.22f, 0.34f, 0.44f), new Color(0.40f, 0.34f, 0.30f), new Color(0.29f, 0.25f, 0.47f), new Color(0.28f, 0.40f, 0.38f) };
        static readonly Color[] AmbientColors = { new Color(0.08f, 0.13f, 0.17f), new Color(0.15f, 0.11f, 0.09f), new Color(0.11f, 0.09f, 0.20f), new Color(0.09f, 0.15f, 0.13f) };
        static readonly Color[] SunColors = { new Color(1.00f, 0.68f, 0.48f), new Color(1.05f, 0.64f, 0.40f), new Color(0.94f, 0.64f, 0.62f), new Color(1.02f, 0.72f, 0.42f) };
        static readonly Color[] SporeColors = { new Color(0.36f, 1.00f, 0.86f), new Color(1.00f, 0.68f, 0.30f), new Color(0.64f, 0.46f, 1.00f), new Color(0.42f, 1.00f, 0.62f) };
        static readonly Color[] DustColors = { new Color(0.55f, 0.84f, 0.86f), new Color(0.88f, 0.76f, 0.58f), new Color(0.70f, 0.68f, 0.96f), new Color(0.62f, 0.88f, 0.74f) };

        static Color Blend(float s, Color[] byType)
        {
            float boundary = Mathf.Round(s / PlanetTerrain.SectionLength) * PlanetTerrain.SectionLength; // Ближайшая граница секций.
            int sec = Mathf.Clamp(Mathf.FloorToInt(s / PlanetTerrain.SectionLength), 0, 7); // Текущая секция (8 секций маршрута).
            if (boundary > 0f && boundary < 8f * PlanetTerrain.SectionLength - 1f && Mathf.Abs(s - boundary) < PlanetTerrain.BiomeBlendHalfWidth) // Полоса перехода.
            {
                int before = Mathf.Clamp(Mathf.RoundToInt(boundary / PlanetTerrain.SectionLength) - 1, 0, 7); int after = Mathf.Clamp(before + 1, 0, 7); // Соседние секции.
                float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-PlanetTerrain.BiomeBlendHalfWidth, PlanetTerrain.BiomeBlendHalfWidth, s - boundary)); // Вес перехода.
                return Color.Lerp(byType[(int)PlanetTerrain.BiomeOrderAt(before)], byType[(int)PlanetTerrain.BiomeOrderAt(after)], w); // Плавная смесь.
            }
            return byType[(int)PlanetTerrain.BiomeOrderAt(sec)]; // Однородный биом.
        }

        public static Color FogColor(PlanetTerrain planet, float s) => Blend(s, FogColors); // Оттенок спокойной дымки.
        public static Color AmbientColor(PlanetTerrain planet, float s) => Blend(s, AmbientColors); // Тёмный цветовой ambient биома.
        public static Color SunColor(PlanetTerrain planet, float s) => Blend(s, SunColors); // Тёплый оттенок солнца биома.
        public static Color SporeColor(PlanetTerrain planet, float s) => Blend(s, SporeColors); // Светящиеся споры/пыльца.
        public static Color DustColor(PlanetTerrain planet, float s) => Blend(s, DustColors); // Мягкая взвесь.
        // Подмешивает оттенок спокойной дымки биома к базовому цвету тумана (в бурю вес 0 — цвет бури не меняется).
        public static Color TintCalmFog(PlanetTerrain planet, Vector3 focus, Color baseFog, float visual01)
        {
            if (planet == null) return baseFog; // Нет мира.
            float calm = 1f - Mathf.Clamp01(visual01); if (calm <= 0.01f) return baseFog; // В бурю не вмешиваемся.
            float s = planet.NearestRouteArc(focus); Color target = FogColor(planet, s); // Целевой оттенок биома.
            return Color.Lerp(baseFog, target, calm * calm); // Плавно к спокойному оттенку биома.
        }
    }
}
