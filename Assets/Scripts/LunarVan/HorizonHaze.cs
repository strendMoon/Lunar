using UnityEngine; // MonoBehaviour, Material, Camera, RenderSettings, Shader.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Атмосферная дымка у горизонта (v0.29-dev): огромная сфера вокруг активной камеры с шейдером LunarVan/HorizonHaze.
    /// Рисуется только там, где нет геометрии (ZTest LEqual), и плавно смешивает звёздное небо у горизонта с цветом
    /// спокойного тумана — дальний горизонт и хребты периметра мягко растворяются в дымке, без резкой линии на фоне космоса.
    /// В бурю дымка гаснет (плотный туман бури сам перекрывает горизонт).
    /// </summary>
    public class HorizonHaze : MonoBehaviour
    {
        public float HorizonAlpha = 0.94f; // Плотность дымки у самого горизонта.
        public float FadeEnd = 0.42f; // Синус угла возвышения, где дымка полностью растворяется (≈25°).
        Material _mat; // Материал сферы дымки.
        float _baseAlpha; // Базовая плотность.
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
            _mat = mat; _baseAlpha = HorizonAlpha; // Запоминаем.
            if (_mat != null) { _mat.SetFloat(FadeStartId, 0f); _mat.SetFloat(FadeEndId, FadeEnd); } // Градиент от горизонта вверх.
        }

        void LateUpdate()
        {
            Camera cam = PlayerNicknameTag.FindFaceCamera(); // Активная камера на экран (не зеркало/радар/превью).
            if (cam != null) transform.position = cam.transform.position; // Сфера всегда вокруг камеры.
            if (_mat == null) return; // Нет материала.
            float density = RenderSettings.fog ? RenderSettings.fogDensity : 0f; // Плотность тумана.
            float calm = 1f - Mathf.Clamp01(Mathf.InverseLerp(0.02f, 0.10f, density)); // В спокойную погоду — 1, в бурю плавно 0.
            Color c = RenderSettings.fog ? RenderSettings.fogColor : LunarStormManager.CalmFogColor; c.a = 1f; // Цвет в тон туману.
            _mat.SetColor(ColorId, c); _mat.SetFloat(AlphaId, _baseAlpha * _strength * calm); // Применяем (сила дымки зависит от пресета качества).
        }
    }
}
