using UnityEngine; // MonoBehaviour, Renderer, MaterialPropertyBlock.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Тусклое мигание эмиссии аварийного маячка (через MaterialPropertyBlock, без копирования материалов).</summary>
    public class PulseGlow : MonoBehaviour
    {
        public Renderer Target; // Рендерер лампы.
        public Color Color = new Color(1f, 0.45f, 0.20f, 1f); // Базовый цвет свечения.
        public float MinIntensity = 0.15f; // Минимальная яркость (тускло).
        public float MaxIntensity = 0.85f; // Максимальная яркость (всё равно ненавязчиво).
        public float Speed = 1.7f; // Скорость мигания.
        public float Phase; // Индивидуальная фаза.
        MaterialPropertyBlock _mpb; // Блок свойств.
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor"); // Id свойства эмиссии.

        void Awake()
        {
            if (Target == null) Target = GetComponent<Renderer>(); // По умолчанию — рендерер этого объекта.
            _mpb = new MaterialPropertyBlock(); // Свой блок свойств.
        }

        void Update()
        {
            if (Target == null || !Target.enabled) return; // v1.11: нет рендерера или он скрыт LOD/качеством — не тратим кадр.
            if (_mpb == null) _mpb = new MaterialPropertyBlock(); // Защита.
            float wave = 0.5f + 0.5f * Mathf.Sin(Time.time * Speed + Phase); // Плавный сигнал 0..1.
            wave = wave * wave * wave; // Редкие тусклые вспышки (не раздражает).
            // v1.11: без GetPropertyBlock каждый кадр — блок свойств хранит только EmissionColor (нативный вызов SetPropertyBlock один).
            _mpb.SetColor(EmissionId, Color * Mathf.Lerp(MinIntensity, MaxIntensity, wave)); // Эмиссия.
            Target.SetPropertyBlock(_mpb); // Применяем.
        }
    }
}
