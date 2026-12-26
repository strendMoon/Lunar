using UnityEngine; // MonoBehaviour, Renderer, Material, Camera, RenderSettings, Color, Mathf.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.57: купол непроглядной мглы лунной (полярной) бури вокруг основной камеры игрока.
    /// На пике бури рисуется после непрозрачных объектов (очередь Geometry+500) с ZTest LEqual: всё, что дальше радиуса купола
    /// (небо, звёзды, планеты, туманности, солнце, дальний горизонт), заливается цветом RenderSettings.fogColor — яркий горизонт
    /// не просвечивает сквозь туман ни в салоне, ни на улице. Ближние объекты (салон, броневик в 2–3 м, рельеф под ногами)
    /// остаются видны и дополнительно тонируются плотным Exp2-туманом. В спокойную погоду и в фазе приближения купол выключен.
    /// Вспомогательная камера радара (farClip 22 м) купол не видит — он за пределами её дальней плоскости.
    /// </summary>
    public class StormFogDome : MonoBehaviour
    {
        public float Radius = 1400f; // Радиус купола вокруг камеры (м).
        public float Alpha { get; private set; } // Текущая непрозрачность купола 0..1.
        public bool DomeVisible => Alpha > 0.001f; // Виден ли купол в текущем кадре.
        public Color DomeColor { get; private set; } = LunarStormManager.StormFogColorPeak; // Текущий цвет купола (в тон туману).
        public Camera FollowCamera { get; private set; } // Камера, за которой следует купол.

        WorldBootstrap _world; // Мир-владелец.
        Material _mat; // Материал купола.
        Renderer _renderer; // Рендерер сферы.
        static readonly int ColorId = Shader.PropertyToID("_Color"); // ID цвета.
        static readonly int AlphaId = Shader.PropertyToID("_Alpha"); // ID прозрачности.

        // Инициализация (вызывается из WorldBootstrap.BuildSky).
        public void Initialize(WorldBootstrap world, Material mat)
        {
            _world = world; _mat = mat; _renderer = GetComponent<Renderer>(); // Ссылки.
            if (_renderer != null) { _renderer.shadowCastingMode = ShadowCastingMode.Off; _renderer.receiveShadows = false; _renderer.enabled = false; } // Без теней; включается по мере нарастания бури.
            if (_mat != null) { _mat.SetColor(ColorId, LunarStormManager.StormFogColorPeak); _mat.SetFloat(AlphaId, 0f); } // Стартовое состояние.
        }

        void LateUpdate()
        {
            LunarStormManager sm = _world != null ? _world.StormManager : null; // Менеджер бури.
            float visual = sm != null ? Mathf.Clamp01(sm.StormVisual) : 0f; // Визуальная интенсивность 0..1.
            Alpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.30f, 0.68f, visual)); // Плавно проявляется к пику (на пике = 1).
            Color c = RenderSettings.fog ? RenderSettings.fogColor : LunarStormManager.StormFogColorPeak; c.a = 1f; DomeColor = c; // Цвет в тон туману.
            if (_renderer != null) _renderer.enabled = Alpha >= 0.98f; // Купол (с записью глубины) включается только на плотной фазе бури, в спокойную погоду/приближение не рисуется.
            if (_mat != null) { _mat.SetColor(ColorId, DomeColor); _mat.SetFloat(AlphaId, Alpha); } // Передаём цвет/альфу.
            Camera cam = PlayerNicknameTag.FindFaceCamera(); // Основная камера на экран (игрок/кабина/пассажир; не радар/превью/зеркало).
            if (cam != null) FollowCamera = cam; // Запоминаем.
            if (FollowCamera != null) transform.position = FollowCamera.transform.position; // Купол всегда вокруг основной камеры игрока.
            transform.localRotation = Quaternion.identity; // Сфера не вращается.
            transform.localScale = Vector3.one * (Radius * 2f); // Масштаб (сфера Unity диаметром 1 → диаметр 2R).
        }
    }
}
