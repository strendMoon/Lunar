using UnityEngine;

namespace LunarVan
{
    /// <summary>
    /// v0.90: плавная синусоидальная левитация метеорита в главном меню — 3 секунды вверх, 3 секунды вниз.
    /// Смещение идёт вдоль вертикали камеры, амплитуда — «пара пикселей» на экране.
    /// </summary>
    public class MainMenuMeteorFloat : MonoBehaviour
    {
        public float PeriodSeconds = 6f; // Полный цикл: 3 с вверх + 3 с вниз.
        public float Amplitude = 0.04f; // Метры (при глубине ~16 м это ~2–3 пикселя на 1080p).
        public Camera ViewCamera; // Камера меню (ось «вверх» для покачивания).
        // v0.90: точное наведение на 30% пути от правого верхнего угла экрана к броневику при любом соотношении сторон.
        public Transform AimTarget; // Броневик (цель).
        public Vector3 AimFocusLocal; // Точка прицеливания в локальных координатах броневика.
        public float AimDepth = 16.5f; // Глубина метеорита от камеры (в метрах вперёд).
        public float PathFraction = 0.30f; // Доля пути от правого верхнего угла (1,1) к броневику.

        Vector3 _basePosition; // Базовая позиция.
        float _time; // Локальное время для детерминированного старта.

        void Awake() { _basePosition = transform.position; }
        void OnEnable() { _basePosition = transform.position; _time = 0f; }

        void Start()
        {
            if (ViewCamera != null && AimTarget != null)
            {
                Vector3 focus = AimTarget.TransformPoint(AimFocusLocal);
                Vector3 rvp = ViewCamera.WorldToViewportPoint(focus);
                float vx = 1f + PathFraction * (rvp.x - 1f);
                float vy = 1f + PathFraction * (rvp.y - 1f);
                Vector3 pos = ViewCamera.ViewportToWorldPoint(new Vector3(vx, vy, AimDepth));
                transform.position = pos;
                transform.rotation = Quaternion.LookRotation((focus - pos).normalized, ViewCamera.transform.up);
                _basePosition = pos;
            }
        }

        void Update()
        {
            if (PeriodSeconds <= 0.05f) return;
            _time += Time.deltaTime;
            Vector3 up = ViewCamera != null ? ViewCamera.transform.up : Vector3.up;
            // -cos(2πt/T): 0..3 c плавно вверх (-A → +A), 3..6 c плавно вниз (+A → -A).
            float wave = -Mathf.Cos((Mathf.PI * 2f * _time) / PeriodSeconds);
            transform.position = _basePosition + up * (wave * Amplitude);
        }
    }
}
