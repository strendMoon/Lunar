using System.Collections.Generic; // List.
using Unity.Netcode; // NetworkManager.
using UnityEngine; // MonoBehaviour, Time, Cursor.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.15: единый диспетчер окончательной гибели локального игрока.
    /// • Одиночная игра: сразу экран поражения (3 кнопки), респавна на чекпоинте нет.
    /// • Кооператив (NetworkManager.Singleton.IsListening): пока жив хотя бы один напарник — орбитальный наблюдатель (SpectatorOrbitalCamera)
    ///   с плашкой «РЕЖИМ НАБЛЮДЕНИЯ • Напарник: [Ник]»; когда погибают все — экран поражения (перезапуск только у хоста).
    /// </summary>
    public class DeathSystem : MonoBehaviour
    {
        public enum DeathViewMode { None = 0, Spectator = 1, Defeat = 2 } // Текущий режим погибшего игрока.
        public static DeathSystem Instance { get; private set; } // Текущий диспетчер (один на мир).

        public DeathViewMode View { get; private set; } = DeathViewMode.None; // Текущий режим (None — игрок жив).
        DeathScreen _screen; // Экран поражения (строго 3 кнопки + настройки).
        SpectatorOrbitalCamera _spectator; // Орбитальная камера наблюдателя.
        public DeathScreen Screen => _screen; // Экран поражения (для UI/тестов).
        public SpectatorOrbitalCamera Spectator => _spectator; // Орбитальная камера наблюдателя (для тестов).
        public DamageCause LastDeathCause { get; private set; } = DamageCause.None; // Причина гибели локального игрока.
        public bool IsLocalDead => _player != null && _player.IsDead; // Локальный игрок мёртв.
        public bool IsSpectating => View == DeathViewMode.Spectator; // Активен орбитальный наблюдатель.
        public bool IsDefeat => View == DeathViewMode.Defeat; // Показан экран поражения.

        WorldBootstrap _world; // Мир.
        PlayerRig _player; // Локальный игрок.
        bool _handled; // Гибель уже обработана (закрыты модалки, выбран режим).

        // v1.15: точка входа из PlayerRig.OnHealthDepleted (гарантирует существование диспетчера даже в тестовых сценах).
        public static void NotifyLocalPlayerDied(WorldBootstrap world, PlayerRig player, DamageCause cause)
        {
            if (world == null || player == null) return; // Защита.
            DeathSystem ds = world.Death; // Диспетчер мира.
            if (ds == null) // Ещё не создан (например, мир собран вручную в тесте/редакторе).
            {
                ds = world.gameObject.AddComponent<DeathSystem>(); // Создаём.
                ds.Initialize(world); // Инициализируем UI/наблюдателя.
                world.Death = ds; // Сохраняем в мир.
            }
            ds.HandleLocalDeath(cause); // Финальная гибель.
        }

        // Инициализация: создаёт экран поражения и добавляет SpectatorOrbitalCamera на камеру игрока.
        public void Initialize(WorldBootstrap world)
        {
            Instance = this; _world = world; _player = world != null ? world.Player : null; // Ссылки.
            if (_screen == null) _screen = DeathScreen.Create(); // Экран поражения (строго 3 кнопки).
            if (_player != null && _player.PlayerCamera != null) // Камера игрока станет орбитальной для наблюдателя.
            {
                _spectator = _player.PlayerCamera.gameObject.GetComponent<SpectatorOrbitalCamera>(); // Уже есть?
                if (_spectator == null) _spectator = _player.PlayerCamera.gameObject.AddComponent<SpectatorOrbitalCamera>(); // Добавляем компонент.
                _spectator.Initialize(world, _player); // HUD плашки + ссылки.
            }
            ResetAlive(); // Игрок жив на старте — экран/наблюдатель скрыты.
        }

        // Обработка гибели локального игрока: закрываем модалки/паузу и выбираем режим (наблюдатель или экран поражения).
        void HandleLocalDeath(DamageCause cause)
        {
            if (_handled) return; // Уже обработано.
            _handled = true; LastDeathCause = cause; // Запоминаем причину.
            if (_world != null && _world.UI != null) _world.UI.CloseAllModals(); // Закрываем рюкзак/верстак/записку/карту.
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) PauseMenu.Instance.Close(); // Меню паузы не должно перекрывать смерть.
            Evaluate(true); // Немедленно выбираем: орбитальный наблюдатель (кооп, есть живые) или экран поражения.
        }

        void Update()
        {
            if (_world == null || _player == null) return; // Не готово.
            if (!_player.IsDead) // Игрок жив (новый спавн/загрузка/перелёт).
            {
                if (_handled || View != DeathViewMode.None) ResetAlive(); // Сбрасываем экран/наблюдателя.
                return; // Ничего не делаем.
            }
            if (!_handled) // Гибель пришла не через NotifyLocalPlayerDied (например, тест выставил HP=0 напрямую).
            {
                DamageCause cause = _player.LastDeathCause != DamageCause.None ? _player.LastDeathCause : (_player.Health != null ? _player.Health.LastDeathCause : DamageCause.None); // Причина.
                HandleLocalDeath(cause); // Обрабатываем.
                return; // Режим уже выбран.
            }
            Evaluate(false); // Живые напарники могли погибнуть/отключиться/подключиться — актуализируем режим.
        }

        // Выбирает между орбитальным наблюдателем и экраном поражения.
        void Evaluate(bool force)
        {
            // v1.41: пока в сетевой сессии есть живой напарник (или подключённый клиент, чьё состояние ещё догружается) —
            // только орбитальный наблюдатель; экран поражения не показываем преждевременно, даже если удалённый прокси ещё не построен.
            bool hasLivingMate = _spectator != null && _spectator.HasLivingCoopTeammates();
            bool hasLiving = _spectator != null && _spectator.RefreshLivingTargets(); // Есть ли уже готовая цель для орбиты.
            if (hasLivingMate || hasLiving) // Кооп: есть за кем наблюдать / живой экипаж ещё в сессии.
            {
                if (View != DeathViewMode.Spectator || force) // Переход в наблюдателя.
                {
                    if (_screen != null && _screen.IsShowing) _screen.Hide(); // Прячем экран поражения, если был показан.
                    _spectator.Activate(); // Включаем орбитальную камеру + плашку (камера ждёт первую цель, если состояние напарника ещё в пути).
                    View = DeathViewMode.Spectator; // Режим.
                }
            }
            else // Одиночка или все игроки в коопе погибли/отключились.
            {
                if (View != DeathViewMode.Defeat || force) // Показываем экран поражения.
                {
                    if (_spectator != null) _spectator.Deactivate(); // Выключаем наблюдателя/HUD.
                    if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) PauseMenu.Instance.Close(); // Меню паузы не должно оставаться под экраном поражения.
                    bool coop = PauseMenu.IsMultiplayerListening; // Сетевая сессия (кооп/мультиплеер).
                    bool host = !coop || (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer); // В коопе перезапуск разрешён только хосту.
                    if (_screen != null) _screen.Show(LastDeathCause, coop, host); // Экран поражения: заголовок, причина, 3 кнопки.
                    View = DeathViewMode.Defeat; // Режим.
                }
            }
        }

        // Сброс в живое состояние (новая экспедиция/загрузка/перелёт): скрывает экран поражения и наблюдателя.
        public void ResetAlive()
        {
            _handled = false; LastDeathCause = DamageCause.None; View = DeathViewMode.None; // Флаги.
            if (_screen != null && _screen.IsShowing) _screen.Hide(); // Экран поражения.
            if (_spectator != null && _spectator.IsActive) _spectator.Deactivate(); // Наблюдатель.
        }

        // Вызывается WorldBootstrap.BuildExpedition после пересоздания мира/перелёта.
        public void OnWorldRebuilt()
        {
            _world = _player != null ? _world : null; // Ссылка на мир остаётся.
            ResetAlive(); // Новая экспедиция — игрок жив (SpawnAt уже сбросил IsDead).
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null; // Ссылка.
        }
    }
}
