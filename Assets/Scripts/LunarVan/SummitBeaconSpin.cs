using UnityEngine; // MonoBehaviour, Transform, Time.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.13: медленное вращение лучей огромного маяка финальной станции эвакуации на вершине (чистый визуал, без физики).
    /// </summary>
    public class SummitBeaconSpin : MonoBehaviour
    {
        public float DegreesPerSecond = 22f; // Скорость вращения вокруг вертикальной оси.
        public float TiltDegrees = -11f; // Лёгкий наклон оси вращения для «сканирующего» луча.

        void Update()
        {
            transform.Rotate(Vector3.up, DegreesPerSecond * Time.deltaTime, Space.Self); // Равномерное вращение лучей.
        }

        void OnEnable()
        {
            if (Mathf.Abs(TiltDegrees) > 0.01f) transform.localRotation = Quaternion.Euler(TiltDegrees, 0f, 0f); // Стартовый наклон.
        }
    }
}
