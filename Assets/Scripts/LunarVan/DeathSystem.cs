using System.Collections.Generic; // List (совместимость).
using Unity.Netcode; // NetworkManager.
using UnityEngine; // MonoBehaviour, Time, Cursor.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.15/v1.52: единый диспетчер гибели и наблюдения локального игрока.
    /// • При гибели тело уходит в физический Ragdoll (IsDead = true, IsRagdoll = true), окно поражения сразу НЕ открывается:
    ///   локальная камера остаётся в 3-м лице и наблюдает, как тело падает/катится до полной остановки.
    /// • Сверху по центру (15 px от верхнего края) показывается баннер «ВЫ ПОГИБЛИ» и подсказка «[ЛКМ] Наблюдать за напарником • [ESC] Меню».
    /// • Кооп: ЛКМ циклически переключает камеру «своё тело → живые напарники → своё тело» (SpectatorOrbitalCamera следит за напарником).
    /// • ESC в любой момент после смерти открывает меню паузы; рестарт в коопе доступен/виден только хосту, у клиентов — статус «Ожидание решения хоста».
    /// • Когда в коопе погибли все игроки (или в одиночке тело полностью остановилось) — через 2.5 секунды автоматически открывается
    ///   итоговое окно поражения с теми же правами рестарта только у хоста.
    /// </summary>
    public class DeathSystem : MonoBehaviour
    {
        public enum DeathViewMode { None = 0, Spectator = 1, Defeat = 2, Body = 3 } // Текущий режим (Body — обзор своего тела-ragdoll).
        public const float DefeatDelaySeconds = 2.5f; // v1.52: задержка перед автоматическим итоговым окном поражения, сек.
        public const float MaxSettleWaitSeconds = 8f; // v1.52: страховка для одиночки — если тело не остановилось за 8 с (падение в бездну/вода), считаем его остановившимся.
        public const float SpectatorHudTopPixels = 112f; // v1.52: HUD наблюдателя сдвинут ниже баннера «ВЫ ПОГИБЛИ».
        public static DeathSystem Instance { get; private set; } // Текущий диспетчер (один на мир).

        public DeathViewMode View { get; private set; } = DeathViewMode.None; // Текущий режим (None — игрок жив).
        DeathScreen _screen; // Экран поражения (строго 3 кнопки + настройки).
        SpectatorOrbitalCamera _spectator; // Орбитальная камера наблюдателя.
        public DeathScreen Screen => _screen; // Экран поражения (для UI/тестов).
        public SpectatorOrbitalCamera Spectator => _spectator; // Орбитальная камера наблюдателя (для тестов).
        public DamageCause LastDeathCause { get; private set; } = DamageCause.None; // Причина гибели локального игрока.
        public bool IsLocalDead => _player != null && _player.IsDead; // Локальный игрок мёртв.
        public bool IsSpectating => View == DeathViewMode.Spectator; // Активен орбитальный наблюдатель за напарником.
        public bool IsDefeat => View == DeathViewMode.Defeat; // Показан экран поражения.
        public bool IsObservingBody => View == DeathViewMode.Body; // v1.52: камера наблюдает своё тело-ragdoll в 3-м лице.
        public float DefeatTimer => _defeatTimer; // v1.52: накопленное время обратного отсчёта до окна поражения, сек.
        public bool DefeatCountdownActive => _defeatCountdown; // v1.52: идёт ли обратный отсчёт до окна поражения.
        public bool BodyStopped { get; private set; } // v1.52: тело после смерти полностью остановилось (одиночка).

        WorldBootstrap _world; // Мир.
        PlayerRig _player; // Локальный игрок.
        bool _handled; // Гибель уже обработана (закрыты модалки, выбран режим).
        float _defeatTimer; // v1.52: таймер 2.5 с до автоматического окна поражения.
        bool _defeatCountdown; // v1.52: таймер запущен.
        float _deadElapsed; // v1.52: время с момента гибели (страховка остановки тела в одиночке).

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
            ds.HandleLocalDeath(cause); // Гибель: ragdoll-обзор, баннер «ВЫ ПОГИБЛИ», затем итоговое окно.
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
                _spectator.SetHudTopOffset(SpectatorHudTopPixels); // v1.52: плашка наблюдателя ниже баннера «ВЫ ПОГИБЛИ».
            }
            ResetAlive(); // Игрок жив на старте — экран/наблюдатель/баннер скрыты.
        }

        // v1.52: кооп-режим (реальная сетевая сессия или внешние тестовые цели наблюдателя).
        bool IsCoopContext => PauseMenu.IsMultiplayerListening || (_spectator != null && _spectator.HasExternalTargets);
        // Рестарт доступен только хосту сети (в одиночке/вне сети — всегда).
        bool IsHostContext => !PauseMenu.IsMultiplayerListening || (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer);

        // Обработка гибели локального игрока: закрываем модалки/паузу, показываем своё тело-ragdoll и верхний баннер (без окна поражения).
        void HandleLocalDeath(DamageCause cause)
        {
            if (_handled) return; // Уже обработано.
            _handled = true; LastDeathCause = cause; // Запоминаем причину.
            if (_world != null && _world.UI != null) { _world.UI.CloseAllModals(); _world.UI.ShowPrompt(""); _world.UI.SetRagdollPrompt(false); _world.UI.SetDropProgress(0f, false); _world.UI.SetReviveProgress(0f, false); } // Закрываем рюкзак/верстак/записку/карту и подсказки.
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) PauseMenu.Instance.Close(); // Меню паузы не должно перекрывать смерть.
            _defeatTimer = 0f; _defeatCountdown = false; _deadElapsed = 0f; BodyStopped = false; // Сброс таймеров.
            if (_spectator != null) _spectator.SetHudTopOffset(SpectatorHudTopPixels); // Плашка наблюдателя под баннером.
            EnterBodyView(); // v1.52: наблюдаем своё падающее тело в 3-м лице; окно поражения не открываем.
        }

        void Update()
        {
            if (_world == null || _player == null) return; // Не готово.
            if (!_player.IsDead) // Игрок жив (новый спавн/загрузка/перелёт).
            {
                if (_handled || View != DeathViewMode.None) ResetAlive(); // Сбрасываем экран/наблюдателя/баннер.
                return; // Ничего не делаем.
            }
            if (!_handled) // Гибель пришла не через NotifyLocalPlayerDied (например, тест выставил HP=0 напрямую).
            {
                DamageCause cause = _player.LastDeathCause != DamageCause.None ? _player.LastDeathCause : (_player.Health != null ? _player.Health.LastDeathCause : DamageCause.None); // Причина.
                HandleLocalDeath(cause); // Обрабатываем.
                return; // Режим уже выбран.
            }
            if (View == DeathViewMode.Defeat) return; // Итоговое окно уже открыто — оно само обрабатывает кнопки/настройки.

            bool coop = IsCoopContext; // Кооп-контекст (реальная сеть или тестовые цели).
            bool pauseOpen = PauseMenu.Instance != null && PauseMenu.Instance.IsOpen; // Открыто меню паузы (ESC).
            if (coop)
            {
                bool hasLiving = _spectator != null && _spectator.HasLivingCoopTeammates(); // Есть ли ещё живые напарники (или подключённые клиенты, чьё состояние грузится).
                if (!hasLiving) // Все игроки в коопе погибли/отключились — наблюдаем своё тело и через 2.5 с открываем итоговое окно поражения.
                {
                    if (View == DeathViewMode.Spectator) EnterBodyView(); // Возвращаем камеру на своё тело.
                    TickDefeatCountdown(false); // В коопе мир идёт в реальном времени — отсчёт не останавливаем.
                    if (_defeatTimer >= DefeatDelaySeconds) { ShowDefeatScreen(); return; } // Автоматическое окно поражения.
                }
                else // Есть живые напарники — смерть не финальная для комнаты, ждём решения игрока (ЛКМ/ESC).
                {
                    _defeatTimer = 0f; _defeatCountdown = false; // Отсчёт не идёт.
                }
                if (!pauseOpen && !GameUI.IsAnyUIOpen) HandleDeathClick(hasLiving); // ЛКМ: своё тело → живые напарники по кругу → своё тело.
            }
            else // Одиночка: своё тело, ждём полной остановки ragdoll, затем 2.5 с до окна поражения.
            {
                if (View != DeathViewMode.Body) EnterBodyView(); // Только обзор своего тела.
                if (!pauseOpen) _deadElapsed += Time.unscaledDeltaTime; // Время с гибели (не идёт на паузе).
                if (!BodyStopped)
                {
                    RagdollController rag = _player.Ragdoll; // Контроллер ragdoll локального игрока.
                    if ((rag != null && rag.BodySettled) || _deadElapsed >= MaxSettleWaitSeconds) BodyStopped = true; // v1.52: тело полностью остановилось (или страховка по таймауту).
                }
                if (BodyStopped) TickDefeatCountdown(pauseOpen); // В одиночке отсчёт замирает, пока открыто меню паузы.
                if (_defeatTimer >= DefeatDelaySeconds) { ShowDefeatScreen(); return; } // Автоматическое окно поражения.
            }
        }

        // v1.52: накапливает 2.5 с до итогового окна поражения (в одиночке пауза замораживает отсчёт).
        void TickDefeatCountdown(bool frozen)
        {
            _defeatCountdown = true; // Отсчёт активен.
            if (!frozen) _defeatTimer += Time.unscaledDeltaTime; // Реальное время (не зависит от timeScale).
        }

        // v1.52: переводит камеру на обзор своего тела-ragdoll (3-е лицо) и показывает баннер «ВЫ ПОГИБЛИ» с подсказкой.
        void EnterBodyView()
        {
            if (_spectator != null && _spectator.IsActive) _spectator.Deactivate(); // Выключаем орбиту за напарником.
            bool coop = IsCoopContext; // Кооп-подсказка с ЛКМ.
            if (_screen != null) _screen.SetDeathBanner(true, coop); // Верхний баннер 15 px от края.
            bool changed = View != DeathViewMode.Body; // Была ли смена режима.
            View = DeathViewMode.Body; // Режим обзора своего тела.
            if (changed && _player != null) _player.SnapRagdollCameraToBody(); // Камера сразу за спиной/сбоку от упавшего тела.
        }

        // v1.52: клик ЛКМ после смерти — в коопе циклически переключает «своё тело → живые напарники → своё тело».
        void HandleDeathClick(bool hasLiving)
        {
            if (!GameSettings.LeftClickPressed()) return; // ЛКМ не нажата в этом кадре.
            if (View == DeathViewMode.Body) // Со своего тела — к первому живому напарнику.
            {
                if (!hasLiving || _spectator == null) return; // Живых напарников нет — наблюдать некого.
                _spectator.Activate(); // Включаем орбитального наблюдателя (первый живой напарник).
                _spectator.RefreshCameraNow(); // Сразу ставим камеру к цели (без кадра в старой точке).
                View = DeathViewMode.Spectator; // Режим наблюдателя.
            }
            else if (View == DeathViewMode.Spectator) // Повторный клик — следующий живой напарник, после последнего — своё тело.
            {
                _spectator.RefreshLivingTargets(); // Актуальный список живых.
                int n = _spectator.LivingTargetCount; // Сколько живых.
                if (n <= 1 || _spectator.TargetIndex + 1 >= n) EnterBodyView(); // Последний/единственный/никого — возвращаемся на своё тело.
                else _spectator.SwitchTarget(1); // Следующий живой напарник.
            }
        }

        // v1.52: итоговое окно поражения (3 кнопки). Рестарт активен и виден только хосту (в одиночке — игроку); у клиента статус «Ожидание решения хоста».
        void ShowDefeatScreen()
        {
            _defeatCountdown = false; // Отсчёт завершён.
            if (_spectator != null) _spectator.Deactivate(); // Наблюдатель выключен.
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) PauseMenu.Instance.Close(); // Меню паузы не остаётся под экраном поражения.
            bool coopView = IsCoopContext; // Показывать ли кооп-пояснение (включая тестовый внешний список целей).
            bool host = IsHostContext; // В коопе рестарт разрешён только хосту.
            if (_screen != null) _screen.Show(LastDeathCause, coopView, host); // Экран поражения: заголовок, причина, кнопки (Show скрывает баннер).
            View = DeathViewMode.Defeat; // Режим.
        }

        // Сброс в живое состояние (новая экспедиция/загрузка/перелёт): скрывает экран поражения, баннер и наблюдателя.
        public void ResetAlive()
        {
            _handled = false; LastDeathCause = DamageCause.None; View = DeathViewMode.None; // Флаги.
            _defeatTimer = 0f; _defeatCountdown = false; _deadElapsed = 0f; BodyStopped = false; // v1.52: таймеры/остановка тела.
            if (_screen != null) { if (_screen.IsShowing) _screen.Hide(); _screen.SetDeathBanner(false, false); } // Экран поражения и баннер.
            if (_spectator != null && _spectator.IsActive) _spectator.Deactivate(); // Наблюдатель.
        }

        // Вызывается WorldBootstrap.BuildExpedition после пересоздания мира/перелёта.
        public void OnWorldRebuilt()
        {
            if (_world != null) _player = _world.Player; // v1.52: игрок мог быть пересоздан вместе с миром.
            ResetAlive(); // Новая экспедиция — игрок жив (SpawnAt уже сбросил IsDead).
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null; // Ссылка.
        }
    }
}
