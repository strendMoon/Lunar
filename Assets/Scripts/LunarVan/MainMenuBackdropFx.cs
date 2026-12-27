using UnityEngine;
using UnityEngine.Rendering;

namespace LunarVan
{
    /// <summary>
    /// v0.90: «живой» фон главного меню — медленное вращение Земли, мерцание лавовых трещин и красного света метеорита.
    /// </summary>
    public class MainMenuBackdropFx : MonoBehaviour
    {
        public Transform Earth; // Земля (медленно вращается вокруг оси Y).
        public float EarthSpinDegPerSec = 1.15f;
        public Light MeteorLight; // Красный Point Light метеорита.
        public Renderer MeteorRenderer; // Рендерер метеорита (пульс Emission лавы через MaterialPropertyBlock).
        public Color LavaEmissionMin = new Color(4.2f, 0.45f, 0.07f, 1f);
        public Color LavaEmissionMax = new Color(6.2f, 0.82f, 0.18f, 1f);

        float _baseLightIntensity = 3.4f; // Базовая интенсивность Point Light.
        float _time; // Локальное время.
        MaterialPropertyBlock _mpb; // Блок свойств для пульса лавы.
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        void Awake()
        {
            if (MeteorLight != null) _baseLightIntensity = MeteorLight.intensity;
            _mpb = new MaterialPropertyBlock();
        }

        void OnEnable()
        {
            if (MeteorLight != null && _baseLightIntensity <= 0.001f) _baseLightIntensity = MeteorLight.intensity;
            _time = 0f;
        }

        void Update()
        {
            _time += Time.deltaTime;
            float dt = Time.deltaTime;
            if (Earth != null) Earth.Rotate(Vector3.up, EarthSpinDegPerSec * dt, Space.World);
            if (MeteorLight != null)
            {
                float flicker = 0.86f + 0.10f * Mathf.Sin(_time * 8.7f) + 0.06f * Mathf.Sin(_time * 17.3f + 0.7f);
                MeteorLight.intensity = _baseLightIntensity * flicker;
            }
            if (MeteorRenderer != null)
            {
                if (_mpb == null) _mpb = new MaterialPropertyBlock();
                float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 5.2f + 1.1f);
                float fine = 0.5f + 0.5f * Mathf.Sin(_time * 13.7f);
                Color c = Color.Lerp(LavaEmissionMin, LavaEmissionMax, Mathf.Clamp01(pulse * 0.7f + fine * 0.3f));
                MeteorRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionId, c);
                MeteorRenderer.SetPropertyBlock(_mpb);
            }
        }
    }
}
