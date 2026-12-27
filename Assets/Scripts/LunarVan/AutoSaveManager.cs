using UnityEngine; // MonoBehaviour, Time, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Автосохранение прогресса текущей игровой сессии в JSON (Application.persistentDataPath/saves/slot1.json)
    /// каждые 15 минут реального времени (900 секунд) и при активации чекпоинтов.
    /// В мультиплеере запись выполняет только хост/сервер (IsHostAuthority); клиенты автосохранение не пишут.
    /// При срабатывании показывает ненавязчивую надпись «Автосохранение...» на 2–3 секунды без паузы и фризов.
    /// </summary>
    public class AutoSaveManager : MonoBehaviour
    {
        public const float DefaultAutoSaveIntervalSeconds = 900f; // 15 минут реального времени.

        [Header("Автосохранение")]
        [Tooltip("Интервал автосохранения в секундах реального времени (900 = 15 минут).")]
        public float autoSaveIntervalSeconds = DefaultAutoSaveIntervalSeconds; // 900 с.
        [Tooltip("Длительность индикатора «Автосохранение...» на экране, сек (2–3 с).")]
        public float indicatorSeconds = 2.6f; // Ненавязчивая надпись 2.6 с.
        [Tooltip("Включено ли автосохранение.")]
        public bool autoSaveEnabled = true; // Можно временно отключить.

        // --- Публичное состояние (для UI, сети и тестов) ---
        public bool IsHostAuthority { get; private set; } = true; // В мультиплеере автосохранение пишет только хост/сервер.
        public float SecondsUntilNextAutoSave => Mathf.Max(0f, _timer); // Остаток до следующего автосохранения по таймеру, сек.
        public int AutoSaveCount { get; private set; } // Сколько раз сработало автосохранение по 15-минутному таймеру.
        public int CheckpointSaveCount { get; private set; } // Сколько автосохранений выполнено на чекпоинтах.
        public int TotalSaveCount { get; private set; } // Всего успешных записей через AutoSaveManager.
        public int BlockedNonHostSaves { get; private set; } // Сколько попыток сохранения отклонено на клиенте (не хост).
        public int FailedSaveCount { get; private set; } // Сколько записей не удалось.
        public string LastSavePath { get; private set; } = ""; // Последний файл сохранения.
        public SaveBranch LastSaveBranch { get; private set; } = SaveBranch.Singleplayer; // v1.12: ветка последнего сохранения.
        public string LastSaveReason { get; private set; } = ""; // Причина последней записи: timer / checkpoint / manual / tutorial.
        public float LastSaveRealtime { get; private set; } // Time.unscaledTime последней записи.

        WorldBootstrap _world; // Мир.
        float _timer = DefaultAutoSaveIntervalSeconds; // Остаток до следующего автосохранения.

        // Инициализация (вызывается из WorldBootstrap.Start после загрузки/старта сессии).
        public void Initialize(WorldBootstrap world)
        {
            _world = world; // Запоминаем мир.
            IsHostAuthority = true; // Локальный запуск — хост/сервер.
            ResetTimer(); // Первое автосохранение через 15 минут.
        }

        // Устанавливает, является ли этот клиент хостом/сервером (для мультиплеера).
        public void SetHostAuthority(bool isHost)
        {
            IsHostAuthority = isHost; // Только хост пишет сохранение сессии.
        }

        // Сбрасывает 15-минутный таймер (новая экспедиция/загрузка сохранения).
        public void ResetTimer()
        {
            _timer = Mathf.Max(1f, autoSaveIntervalSeconds); // 900 секунд по умолчанию.
        }

        // Главный тик: реальное время (unscaled), без паузы и фризов; во время ролика перелёта не пишем.
        void Update()
        {
            if (_world == null || !autoSaveEnabled) return; // Не инициализировано/выключено.
            if (_world.IsLaunching) return; // Во время взлёта/перелёта сохранение не делаем.
            Tick(Time.unscaledDeltaTime); // 15 минут реального времени.
        }

        // Продвигает таймер автосохранения на deltaSeconds (публичный для тестов/внешних систем).
        public void Tick(float deltaSeconds)
        {
            if (_world == null || !autoSaveEnabled || deltaSeconds <= 0f) return; // Защита.
            _timer -= deltaSeconds; // Идём к следующей записи.
            while (_timer <= 0f) // Если наступило время (или тест промотал 900 с).
            {
                _timer += Mathf.Max(1f, autoSaveIntervalSeconds); // Следующий интервал.
                SaveNow("timer"); // Автосохранение по таймеру + индикатор «Автосохранение...».
            }
        }

        // Выполняет сохранение сессии в JSON (slot1) на хосте/сервере. Возвращает true при успехе.
        public bool SaveNow(string reason = "manual", bool showIndicator = true)
        {
            if (_world == null || _world.Player == null || _world.Van == null) return false; // Мир ещё не готов.
            if (!IsHostAuthority) { BlockedNonHostSaves++; return false; } // В мультиплеере сохраняет только хост/сервер.
            if (_world.IsLaunching) return false; // Во время перелёта не сохраняем.
            SaveData data = _world.CreateSaveData(); // Полный снимок сессии (игрок, фургон, чекпоинты, почтоматы, буря, обучение, подсказки; в коопе — инвентари всех игроков).
            data.saveReason = reason ?? ""; // Причина записи.
            data.isAutoSave = reason == "timer" || reason == "checkpoint"; // Автосохранение (таймер/чекпоинт).
            // v1.12: ветка сохранения — одиночная (save_solo.json) или кооперативная (save_coop.json); в коопе пишет только хост (IsHostAuthority).
            SaveBranch branch = CoopNetwork.IsCoopActive ? SaveBranch.Multiplayer : SaveBranch.Singleplayer;
            bool ok = SaveSystem.Save(data, branch); // Атомарная запись JSON в Saves/Singleplayer или Saves/Multiplayer.
            if (!ok) { FailedSaveCount++; return false; } // Ошибка диска — счётчик и false.
            LastSaveBranch = branch; LastSavePath = SaveSystem.SlotPath(branch); LastSaveReason = data.saveReason; LastSaveRealtime = Time.unscaledTime; // Диагностика.
            TotalSaveCount++; // Общий счётчик.
            if (reason == "timer") AutoSaveCount++; // Автосохранение по 15-минутному таймеру.
            else if (reason == "checkpoint") CheckpointSaveCount++; // Автосохранение на чекпоинте.
            if (showIndicator && _world.UI != null) _world.UI.ShowAutoSaveIndicator("Автосохранение...", Mathf.Clamp(indicatorSeconds, 2f, 3f)); // Надпись в углу на 2–3 с.
            return true; // Успех.
        }
    }
}
