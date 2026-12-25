using UnityEngine; // MonoBehaviour.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Плавное парение аномальных камней над поверхностью (чистый визуал, без влияния на физику дороги).</summary>
    public class FloatBob : MonoBehaviour
    {
        public float Amplitude = 0.28f; // Амплитуда покачивания по вертикали, м.
        public float Speed = 0.55f; // Скорость покачивания.
        public float Spin = 6f; // Медленное вращение вокруг оси, град/с.
        public float Phase; // Индивидуальная фаза.
        Vector3 _basePos; // Базовая позиция.
        Quaternion _baseRot; // Базовый поворот.
        bool _ready; // Запомнили ли базу.

        void Start()
        {
            _basePos = transform.position; // Стартовая позиция.
            _baseRot = transform.rotation; // Стартовый поворот.
            _ready = true; // Готово.
        }

        void Update()
        {
            if (!_ready) return; // Ещё не стартовали (объект мог быть выключен).
            float t = Time.time * Speed + Phase; // Фаза времени.
            transform.position = _basePos + Vector3.up * (Mathf.Sin(t) * Amplitude); // Плавное покачивание.
            transform.rotation = _baseRot * Quaternion.AngleAxis(Mathf.Sin(t * 0.43f) * Spin, Vector3.up); // Медленное вращение.
        }
    }
}
