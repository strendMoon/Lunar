using UnityEngine; // MonoBehaviour, Material, Camera, RenderSettings, Shader.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Атмосферная дымка у горизонта (v0.29-dev): огромная сфера вокруг активной камеры с шейдером LunarVan/HorizonHaze.
    /// Рисуется только там, где нет геометрии (ZTest LEqual), и плавно смешивает звёздное небо у горизонта с цветом
    /// спокойного тумана — дальний горизонт и хребты периметра мягко растворяются в дымке, без резкой линии на фоне космоса.
    /// v0.72: в бурю дымка не гаснет, а перекрашивается в цвет песчаной мглы (RenderSettings.fogColor), уплотняется и поднимается выше —
    /// горизонт и яркое небо полностью тонут в песчаной пурге и в салоне, и снаружи.
    /// </summary>
    public class HorizonHaze : MonoBehaviour
    {
        public float HorizonAlpha = 0.94f; // Плотность дымки у самого горизонта.
        public float FadeEnd = 0.42f; // Синус угла возвышения, где дымка полностью растворяется (≈25°).
        Material _mat; // Материал сферы дымки.
        float _baseAlpha; // Базовая плотность.
        float _baseFadeEnd; // Базовый конец градиента (спокойная погода).
        public Color HazeColor { get; private set; } = LunarStormManager.CalmFogColor; // v0.72: текущий цвет дымки (в бурю — песчаная мгла).
        public float HazeAlphaNow { get; private set; } = 0.94f; // v0.72: текущая непрозрачность у горизонта.
        public float HazeFadeEndNow { get; private set; } = 0.42f; // v0.72: текущий верхний край градиента (sin угла).
        float _strength = 1f; // Множитель силы дымки от пресета качества (Low 0.35 … Ultra 1.15).
        public float Strength => _strength; // Текущая сила (для тестов/отладки).
        public void SetStrength(float strength) { _strength = Mathf.Clamp(strength, 0f, 1.25f); } // Устанавливает силу дымки (только визуал).
        static readonly int ColorId = Shader.PropertyToID("_Color"); // ID цвета.
        static readonly int AlphaId = Shader.PropertyToID("_HorizonAlpha"); // ID плотности.
        static readonly int FadeStartId = Shader.PropertyToID("_FadeStart"); // ID начала спада.
        static readonly int FadeEndId = Shader.PropertyToID("_FadeEnd"); // ID конца спада.

        // Инициализация материалом и параметрами градиента.
        public void Initialize(Material mat)
        {
            _mat = mat; _baseAlpha = HorizonAlpha; _baseFadeEnd = FadeEnd; // Запоминаем.
            if (_mat != null) { _mat.SetFloat(FadeStartId, 0f); _mat.SetFloat(FadeEndId, FadeEnd); } // Градиент от горизонта вверх.
        }

        void LateUpdate()
        {
            Camera cam = PlayerNicknameTag.FindFaceCamera(); // Активная камера на экран (не зеркало/радар/превью).
            if (cam != null) transform.position = cam.transform.position; // Сфера всегда вокруг камеры.
            if (_mat == null) return; // Нет материала.
            float density = RenderSettings.fog ? RenderSettings.fogDensity : 0f; // Плотность тумана.
            float calm = 1f - Mathf.Clamp01(Mathf.InverseLerp(0.02f, 0.10f, density)); // В спокойную погоду — 1, в бурю плавно 0.
            float storm = Mathf.Clamp01(Mathf.InverseLerp(0.08f, 0.22f, density)); // v0.72: 1 на пике бури (density 0.24) — дымка становится плотной песчаной.
            Color c = RenderSettings.fog ? RenderSettings.fogColor : LunarStormManager.CalmFogColor; c.a = 1f; // Цвет в тон туману (в бурю — песчаная мгла 0.24/0.19/0.14).
            float alphaFactor = Mathf.Lerp(calm, 1f, storm); // В бурю дымка не гаснет, а держит горизонт.
            float strength = Mathf.Lerp(_strength, Mathf.Max(_strength, 1f), storm); // В бурю плотность не режется низким пресетом качества.
            float fadeEnd = Mathf.Lerp(_baseFadeEnd, 0.78f, storm); // В бурю песчаная дымка поднимается почти до зенита (~51°), скрывая голубое небо.
            HazeColor = c; HazeAlphaNow = _baseAlpha * strength * alphaFactor; HazeFadeEndNow = fadeEnd; // Диагностика/тесты.
            _mat.SetColor(ColorId, c); _mat.SetFloat(AlphaId, HazeAlphaNow); _mat.SetFloat(FadeEndId, fadeEnd); // Применяем (в спокойную погоду сила зависит от пресета качества).
        }
    }
}
