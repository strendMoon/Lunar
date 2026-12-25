using UnityEngine; // MonoBehaviour, Vector3, Transform.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Тип интерактивной точки внутри салона броневика (Raycast по E).</summary>
    public enum VanInteractKind
    {
        DriverSeat = 0, // Водительское кресло (слева).
        PassengerSeat = 1, // Кресло переднего пассажира (справа).
        Generator = 2, // Кристальный энергоприёмник.
        FusePanel = 3, // Щиток предохранителей / диагностики.
        ToggleHeadlights = 4, // Тумблер внешних фар на приборке.
        ToggleInteriorLights = 5 // Тумблер внутреннего освещения на приборке.
    }

    /// <summary>
    /// Триггер-маркер интерактивной точки салона: слой Interactable, прицеливание Raycast из камеры игрока,
    /// подсказка и действие по E обрабатываются в PlayerRig/VanRig. Не влияет на физику кузова.
    /// </summary>
    [DisallowMultipleComponent]
    public class VanInteriorInteractable : MonoBehaviour
    {
        public VanRig Van; // Броневик-владелец.
        public VanInteractKind Kind; // Тип точки.
        public Vector3 AimLocalOffset = Vector3.zero; // Смещение точки прицеливания в локальных координатах триггера.
        public Transform Lever; // Физический рычажок тумблера (поворачивается вкл/выкл).
        public Vector3 LeverOnEuler = new Vector3(-28f, 0f, 0f); // Поворот рычажка во включённом положении.
        public Vector3 LeverOffEuler = new Vector3(28f, 0f, 0f); // Поворот рычажка в выключенном положении.
        public Renderer Led; // Светодиод рядом с тумблером/точкой.
        public Material LedOnMat; // Материал светодиода «включено».
        public Material LedOffMat; // Материал светодиода «выключено».

        public Vector3 AimPoint => transform.TransformPoint(AimLocalOffset); // Мировая точка прицеливания.

        // Обновляет физическое положение рычажка и цвет светодиода по состоянию.
        public void RefreshVisual(bool on)
        {
            if (Lever != null) Lever.localEulerAngles = on ? LeverOnEuler : LeverOffEuler; // Рычажок.
            if (Led != null) { Material m = on ? LedOnMat : LedOffMat; if (m != null) Led.sharedMaterial = m; } // Светодиод.
        }
    }
}
