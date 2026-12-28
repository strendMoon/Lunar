using UnityEngine; // MonoBehaviour, Collider.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Общий интерфейс взаимодействия по клавише E (предметы подбора, осколки и т.п.).</summary>
    public interface IInteractable
    {
        string InteractPrompt { get; } // Текст подсказки при наведении прицела.
        bool Interact(PlayerRig player); // Выполнить взаимодействие.
    }

    /// <summary>
    /// v1.48: компонент подбора предмета/осколка кристалла по E (кладётся на корень выпавшего осколка и выброшенного предмета).
    /// Хранит запись WorldPickup и сетевой ключ; WorldBootstrap.FindAimedPickup/FoodInteract используют его как единую точку подбора.
    /// </summary>
    public class PickupItem : MonoBehaviour, IInteractable
    {
        public WorldBootstrap World; // Мир-владелец.
        public WorldPickup Record; // Запись подбираемого предмета (Id/Count/NetKey).
        public string NetKey; // Стабильный сетевой ключ (drop_*/shard_*).

        public string InteractPrompt
        {
            get
            {
                if (Record == null) return "E — подобрать"; // Запись ещё не привязана.
                return "E — подобрать: " + Record.Name + (Record.Count > 1 ? $" ×{Record.Count}" : ""); // Тот же формат, что у обычных предметов.
            }
        }

        public bool Interact(PlayerRig player)
        {
            if (World == null || Record == null || Record.Taken) return false; // Нечего подбирать.
            return World.PickupRecordFromInteraction(Record, player); // Единая серверная/локальная логика подбора.
        }
    }
}
