using System; // Action.
using UnityEngine; // MonoBehaviour.
using UnityEngine.EventSystems; // Drag/drop interfaces.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>v0.41: обработчик Drag &amp; Drop для ячейки инвентаря/быстрого слота/экипировки.</summary>
    public class UiSlotDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler
    {
        public Action<PointerEventData> BeginAction; // Начало перетаскивания.
        public Action<PointerEventData> DragAction; // Движение с зажатой кнопкой.
        public Action<PointerEventData> EndAction; // Отпускание кнопки.
        public Action<PointerEventData> DropAction; // Сброс на эту ячейку.

        public void OnBeginDrag(PointerEventData eventData) => BeginAction?.Invoke(eventData); // Начало.
        public void OnDrag(PointerEventData eventData) => DragAction?.Invoke(eventData); // Движение.
        public void OnEndDrag(PointerEventData eventData) => EndAction?.Invoke(eventData); // Конец.
        public void OnDrop(PointerEventData eventData) => DropAction?.Invoke(eventData); // Дроп.
    }
}
