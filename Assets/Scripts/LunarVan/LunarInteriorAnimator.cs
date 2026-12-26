using UnityEngine; // MonoBehaviour, Transform, Quaternion, Mathf, Vector2.
using UnityEngine.InputSystem; // Mouse.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.44: лёгкая анимация модулей салона из FBX: открывание крышки кассетного отсека при включённом радио,
    /// вращение 3D-рукоятки CrankHandle динамо-машины при кручении мышкой (E/ЛКМ + движение мыши, глядя на блок).
    /// </summary>
    public class LunarInteriorAnimator : MonoBehaviour
    {
        public VanRig Van; // Броневик.
        public Transform CassetteDoor; // Пивот крышки кассетного отсека.
        public Transform CrankHandle; // Пивот 3D-рукоятки динамо-машины.
        public Transform DynamoCrankRoot; // Корень настенного блока динамо (для наведения).
        public float DoorOpen01 { get; private set; } // 0 закрыто … 1 открыто.
        public float DoorAngleDeg => DoorOpen01 * 68f; // Фактический угол крышки.
        public float CrankAngleDeg { get; private set; } // Угол поворота рукоятки (градусы вокруг локальной X).

        void Update()
        {
            if (Van == null) return; // Нет владельца.
            // Крышка кассетного отсека плавно открывается, когда радио включено (Q переключает станции).
            float target = Van.RadioStation != 0 ? 1f : 0f; // Цель.
            DoorOpen01 = Mathf.MoveTowards(DoorOpen01, target, Time.deltaTime * 1.8f); // Плавно.
            if (CassetteDoor != null) CassetteDoor.localRotation = Quaternion.Euler(0f, 0f, -DoorOpen01 * 68f); // Откидывается вниз/наружу.

            // Рукоятка динамо: вращается, когда игрок в салоне смотрит на блок и крутит мышью, удерживая E или ЛКМ.
            float delta = 0f; // Приращение угла за кадр.
            PlayerRig pl = Van.World != null ? Van.World.Player : null; // Локальный игрок.
            if (pl != null && !GameUI.IsAnyUIOpen && (pl.Mode == PlayerMode.InVan || pl.Mode == PlayerMode.Driving) && DynamoCrankRoot != null && CrankHandle != null)
            {
                Camera cam = pl.PlayerCamera; // Камера игрока.
                if (cam != null)
                {
                    Vector3 to = DynamoCrankRoot.position - cam.transform.position; float dist = to.magnitude; // Направление/дистанция.
                    bool aimed = dist > 0.05f && dist < 3.0f && Vector3.Dot(cam.transform.forward, to / dist) > 0.84f; // Смотрит на блок.
                    bool holding = GameSettings.Held(GameAction.Interact) || (Mouse.current != null && Mouse.current.leftButton.isPressed); // E или ЛКМ.
                    if (aimed && holding)
                    {
                        Vector2 md = GameSettings.ReadMouseDelta(); // Дельта мыши.
                        delta = (Mathf.Abs(md.x) > Mathf.Abs(md.y) ? md.x : md.y) * 1.25f; // Кручение мышью.
                    }
                }
            }
            if (Mathf.Abs(delta) > 0.0001f) CrankAngleDeg += delta; // Накапливаем угол.
            if (CrankHandle != null) CrankHandle.localRotation = Quaternion.Euler(CrankAngleDeg, 0f, 0f); // Вращаем дочернюю рукоятку вокруг оси X.
        }

        // Программный поворот рукоятки (для тестов/сети/будущих механик).
        public void SpinCrank(float degrees)
        {
            CrankAngleDeg += degrees; // Накапливаем.
            if (CrankHandle != null) CrankHandle.localRotation = Quaternion.Euler(CrankAngleDeg, 0f, 0f); // Применяем.
        }
    }
}
