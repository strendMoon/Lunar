using System; // Action.
using UnityEngine; // MonoBehaviour.
using UnityEngine.EventSystems; // IPointerClickHandler, PointerEventData.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Обработчик правого клика (ПКМ) по UI-элементу: используется для быстрого использования/заправки/надевания.</summary>
    public class UiRightClick : MonoBehaviour, IPointerClickHandler
    {
        public Action OnRightClick; // Что вызвать при ПКМ.

        // Вызывается uGUI при клике по элементу.
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button == PointerEventData.InputButton.Right) OnRightClick?.Invoke(); // Только правая кнопка.
        }
    }
}
