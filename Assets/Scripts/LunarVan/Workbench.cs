using UnityEngine; // MonoBehaviour.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Маркер интерактивного верстака: висит на корпусе броневика и находится Raycast-ом по слою Workbench.</summary>
    public class Workbench : MonoBehaviour
    {
        // Точка, куда целится игрок при наведении (центр столешницы/экрана).
        public Vector3 AimPoint => transform.TransformPoint(AimLocalOffset); // Мировая точка прицеливания.
        public Vector3 AimLocalOffset = new Vector3(-0.10f, 0.92f, 0.2f); // Локальное смещение точки прицеливания от корня верстака.
    }
}
