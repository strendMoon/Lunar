using System.Collections.Generic; // HashSet.
using UnityEngine; // MonoBehaviour, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Умные контекстные микро-подсказки «Бортового ассистента»: показываются один раз за сессию (5–6 секунд)
    /// и сохраняются в списке shownHints (SaveData v0.19).
    /// Триггеры: первый подобранный кристалл, кислород/батарея ниже 25%, фаза предупреждения о 20-минутной буре,
    /// сбой электроники броневика.
    /// </summary>
    public class ContextHintManager : MonoBehaviour
    {
        public const string HintFirstCrystal = "first_crystal"; // Первый кристалл.
        public const string HintLowOxygen = "low_oxygen"; // Кислород ниже 25%.
        public const string HintLowBattery = "low_battery"; // Батарея броневика ниже 25%.
        public const string HintStormWarning = "storm_warning"; // Началась фаза предупреждения о буре.
        public const string HintQuirkFuse = "quirk_fuse"; // Сбой электроники → щиток предохранителей.

        public const float HintDurationSeconds = 5.5f; // Длительность микро-подсказки (5–6 секунд).

        public int ShownCount { get; private set; } // Сколько уникальных подсказок показано за сессию.
        public string LastShownId { get; private set; } = ""; // id последней показанной подсказки.

        WorldBootstrap _world; // Мир.
        readonly HashSet<string> _shown = new HashSet<string>(); // Показанные подсказки (зеркало world.ShownHints).

        // Инициализация из WorldBootstrap.Start (после загрузки сохранения).
        public void Initialize(WorldBootstrap world)
        {
            _world = world; // Запоминаем мир.
            SyncFromWorld(); // Берём уже показанные подсказки из сессии/сохранения.
        }

        // Синхронизирует локальный список с world.ShownHints (после загрузки сохранения).
        public void OnSaveApplied() => SyncFromWorld();

        void SyncFromWorld()
        {
            _shown.Clear(); // Пересобираем.
            if (_world != null) foreach (string id in _world.ShownHints) _shown.Add(id); // Из сессии.
            ShownCount = _shown.Count; // Счётчик.
            LastShownId = ""; // Сбрасываем последнюю.
        }

        // Показывалась ли подсказка с данным id в этой сессии.
        public bool HasShown(string id) => !string.IsNullOrEmpty(id) && (_shown.Contains(id) || (_world != null && _world.ShownHints.Contains(id)));

        // Уведомление от WorldBootstrap при подборе предмета: первый кристалл → подсказка о заправке.
        public void NotifyPickedUp(string itemId)
        {
            if (itemId != "crystal") return; // Интересует только кристалл.
            ShowHint(HintFirstCrystal, "Кристалл подобран. Заправьте баллон кислорода в рюкзаке (выберите кристалл → «ЗАПРАВИТЬ БАЛЛОН», +45%) или зарядите батарею броневика у кристального энергоприёмника в салоне (E, +35%).");
        }

        // Показывает подсказку один раз за сессию. Возвращает true, если она реально показана впервые.
        public bool ShowHint(string id, string text)
        {
            if (_world == null || string.IsNullOrEmpty(id) || HasShown(id)) return false; // Уже показывали — молчим.
            _shown.Add(id); _world.ShownHints.Add(id); ShownCount = _shown.Count; LastShownId = id; // Запоминаем в сессии (сохранится в shownHints).
            if (_world.UI != null) _world.UI.ShowAssistantHint(id, text, HintDurationSeconds); // Панель «Бортовой ассистент» на 5.5 с.
            return true; // Показано впервые.
        }

        // Каждый кадр проверяет игровые триггеры (каждая подсказка — строго один раз за сессию).
        void Update()
        {
            if (_world == null || _world.Player == null) return; // Мир не готов.
            if (_world.IsLaunching) return; // Во время перелёта не беспокоим.
            // 1. Кислород ниже 25%.
            if (!HasShown(HintLowOxygen) && _world.Player.OxygenPercent < 0.25f)
                ShowHint(HintLowOxygen, "Кислород ниже 25%. Соберите светящиеся кристаллы вдоль колеи и в боковых точках интереса, затем заправьте баллон в рюкзаке (ПКМ / «ЗАПРАВИТЬ БАЛЛОН»).");
            // 2. Заряд батареи броневика ниже 25%.
            if (!HasShown(HintLowBattery) && _world.Van != null && _world.Van.Power != null && _world.Van.Power.chargePercent < 25f)
                ShowHint(HintLowBattery, "Заряд батареи броневика ниже 25%. Соберите кристаллы и зарядите батарею у кристального энергоприёмника в салоне (E, +35%).");
            // 3. Началась фаза предупреждения о 20-минутной буре.
            if (!HasShown(HintStormWarning) && _world.StormWarning && !_world.StormActive)
                ShowHint(HintStormWarning, $"ВНИМАНИЕ: через ~{Mathf.CeilToInt(_world.SecondsUntilStorm)} с начнётся лунная буря! Вернитесь в броневик, закройте все металлические бронешторки на окнах (E) или активируйте Фильтр от радиации.");
            // 4. Сбой электроники броневика.
            if (!HasShown(HintQuirkFuse) && _world.Van != null && _world.Van.Power != null && _world.Van.Power.QuirkActive)
                ShowHint(HintQuirkFuse, "Сбой электроники броневика. Проверьте щиток предохранителей в салоне: удерживайте E 1.2 с для сброса или используйте ремкомплект.");
        }
    }
}
