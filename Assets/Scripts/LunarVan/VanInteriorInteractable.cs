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
        public Vector3 LeverOnEuler = new Vector3(30f, 0f, 0f); // v0.67: поворот рычажка во включённом положении (+30° вверх/наружу от нормали панели).
        public Vector3 LeverOffEuler = new Vector3(-30f, 0f, 0f); // v0.67: поворот рычажка в выключенном положении (-30° вниз/наружу от нормали панели).
        public float LeverFlipSeconds = 0.14f; // v0.67: длительность плавного перещёлкивания рычажка.
        Vector3 _leverTarget; float _leverFromX, _leverToX, _leverT = 1f; bool _leverInit, _leverHasDesired, _leverDesiredOn; // Состояние плавной анимации.
        public Renderer Led; // Светодиод рядом с тумблером/точкой.
        public Material LedOnMat; // Материал светодиода «включено».
        public Material LedOffMat; // Материал светодиода «выключено».

        public Vector3 AimPoint => transform.TransformPoint(AimLocalOffset); // Мировая точка прицеливания.

        // Обновляет физическое положение рычажка и цвет светодиода по состоянию.
        // v0.67: первое применение и режим редактора — мгновенно; в игре переключение плавно перещёлкивается за LeverFlipSeconds.
        public void RefreshVisual(bool on)
        {
            Vector3 target = on ? LeverOnEuler : LeverOffEuler; // Целевой угол (±30° относительно нормали панели).
            _leverTarget = target; // Запоминаем цель.
            if (Lever != null)
            {
                bool sameDesired = _leverInit && _leverHasDesired && _leverDesiredOn == on; // Состояние уже задано (RefreshVisual вызывается каждый кадр из VanRig — не перезапускаем анимацию).
                if (!_leverInit || !Application.isPlaying) { Lever.localEulerAngles = target; _leverFromX = _leverToX = target.x; _leverT = 1f; _leverInit = true; } // Мгновенно (старт/запекание).
                else if (!sameDesired) { float cur = Lever.localEulerAngles.x; _leverFromX = cur; _leverToX = Mathf.DeltaAngle(cur, target.x) + cur; _leverT = 0f; } // Плавный переход от текущего угла к целевому только при смене состояния.
                _leverDesiredOn = on; _leverHasDesired = true; // Запоминаем желаемое состояние.
            }
            if (Led != null) { Material m = on ? LedOnMat : LedOffMat; if (m != null) Led.sharedMaterial = m; } // Светодиод.
        }

        // v0.67: плавное перещёлкивание рычажка (SmoothStep по X, Y/Z — из целевого эйлера).
        void Update()
        {
            if (Lever == null || _leverT >= 1f) return; // Анимация не активна.
            float dt = Mathf.Max(0f, Time.deltaTime); _leverT = Mathf.Min(1f, _leverT + dt / Mathf.Max(0.03f, LeverFlipSeconds)); // Прогресс 0..1.
            float k = _leverT * _leverT * (3f - 2f * _leverT); // Плавное ускорение/торможение.
            float x = Mathf.LerpAngle(_leverFromX, _leverToX, k); // Угол вокруг оси шарнира (X).
            Lever.localEulerAngles = new Vector3(x, _leverTarget.y, _leverTarget.z); // Применяем (стержень и наконечник всегда снаружи панели).
        }
    }
}
