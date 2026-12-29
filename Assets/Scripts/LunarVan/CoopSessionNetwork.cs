using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Сетевая сессия кооперативной экспедиции (спавнится хостом, DontDestroyOnLoad). Ведёт:
    /// - синхронизацию мира хост → клиенты (жилы, буровые, подобранные предметы, чекпоинты, почтоматы);
    /// - единый серверный таймер 20-минутной бури;
    /// - системы броневика (заряд/тумблеры/сбои/шторки/кнопки/дверь/трап/гудок/форсаж) и движение кузова от водителя;
    /// - спавн отдельного сетевого префаба игрока на каждого подключившегося (свои камеры/слушатели у чужих отключены).
    /// </summary>
    public class CoopSessionNetwork : NetworkBehaviour
    {
        const float WorldSyncInterval = 0.75f; // Период снимков мира (жилы/предметы/чекпоинты/почтоматы).
        const float StormSyncInterval = 0.1f; // v1.43: период публикации таймера/фазы/активности бури в NetworkVariable.
        const float VehicleSystemsInterval = 0.15f; // Период синхронизации систем броневика.
        const float VehicleTransformInterval = 0.05f; // 20 Гц для движения кузова.
        const float ClientActionInterval = 0.25f; // Период проверки действий клиента (чекпоинты/подбор/почтоматы).

        NetworkVariable<bool> _gameStarted = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Игра началась (для поздних подключений).
        public bool GameStarted => _gameStarted.Value; // Публичное состояние.
        // ——— v1.43: сетевая синхронизация песчано-магнитной бури и фиксированной раскладки карты (сервер пишет, все читают) ———
        public readonly NetworkVariable<bool> StormActiveNet = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Активность пика бури.
        public readonly NetworkVariable<int> StormPhaseNet = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Фаза: 0 ясно, 1 предупреждение, 2 пик.
        public readonly NetworkVariable<float> StormExpeditionTimeNet = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Время экспедиции (таймер).
        public readonly NetworkVariable<float> StormNextStormAtNet = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Момент следующей бури.
        public readonly NetworkVariable<float> StormPeakStartNet = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Начало текущего/последнего пика.
        public readonly NetworkVariable<float> StormTimeLeftNet = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Остаток пика, сек.
        public readonly NetworkVariable<float> StormIntensityNet = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Радиационная интенсивность 0..1.
        public readonly NetworkVariable<float> StormVisualNet = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Визуальная интенсивность 0..1.
        public readonly NetworkVariable<int> MapLayoutHashNet = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Хэш фиксированной раскладки карты сервера.
        public bool MapLayoutVerified { get; private set; } // Совпал ли хэш раскладки у клиента.

        WorldBootstrap _world; // Текущий мир.
        bool _bound; // Мир привязан.
        bool _serverHooked; // Подписаны серверные колбэки.
        bool _clientReadySent; // Клиент сообщил серверу о готовности мира.
        float _worldTimer, _stormTimer, _vehSysTimer, _vehXformTimer, _clientActionTimer; // Таймеры.
        float _checkpointRequestCooldown; // Антиспам запросов чекпоинтов.
        string _lastWorldJson = "", _lastStormJson = "", _lastHostVehJson = "", _lastClientVehJson = ""; // Кэш последних снимков.
        bool _wasLocalDriver; // Локальный игрок только что был за рулём (нужен финальный снимок «припаркован»).
        // --- v1.23: синхронная вступительная микрокатсцена (WakeUpCutscene) для всех участников коопа ---
        public const double IntroLeadSeconds = 0.25; // Запас на доставку RPC до старта (в единицах серверного времени NGO).
        bool _introRequested; // Хост: локальный WakeUpCutscene запросил решение о вступлении.
        bool _introDecided; // Решение принято (хост/клиент).
        bool _introPlay; // Играть ли вступление.
        double _introStartServer; // Серверное время NGO начала вступления (общее для всех).
        double _introDuration = WakeUpCutscene.Duration; // Длительность вступления, с.
        float _introRequestRealtime; // Момент запроса (для таймаута ожидания готовности клиентов).
        readonly HashSet<ulong> _introReadyClients = new HashSet<ulong>(); // Клиенты, чей мир уже загружен (ClientReadyServerRpc).
        // --- v1.25: финальная катсцена вершины и синхронные итоги экспедиции ---
        bool _finaleStarted; double _finaleStartServer; float _finaleDuration; string _finaleSummaryJson = ""; // Расписание показа и итоговый JSON.
        readonly Dictionary<ulong, FinalePlayerStat> _clientRunStats = new Dictionary<ulong, FinalePlayerStat>(); // Вклад клиентов (кристаллы/пробы) для итогового окна.
        public string FinaleSummaryJson => _finaleSummaryJson; // Последние итоги от хоста (JSON).
        public bool FinaleStarted => _finaleStarted; // Финальная катсцена уже запущена хостом.
        public IEnumerable<KeyValuePair<ulong, FinalePlayerStat>> ClientRunStats => _clientRunStats; // Вклад клиентов (для BuildFinaleSummaryHost).
        readonly HashSet<int> _knownTaken = new HashSet<int>(); // Уже известные подобранные предметы (клиент).
        readonly HashSet<string> _knownTakenDropped = new HashSet<string>(); // v0.86: уже известные подобранные выброшенные предметы (по ключу).
        readonly HashSet<int> _knownRead = new HashSet<int>(); // Уже известные прочитанные почтоматы (клиент).
        // --- v1.12: инвентари/экипировка игроков в кооп-сейве (save_coop.json) и авто-восстановление при входе ---
        readonly Dictionary<ulong, string> _clientProfileIds = new Dictionary<ulong, string>(); // profileId клиента (на хосте).
        readonly Dictionary<ulong, string> _clientNicknames = new Dictionary<ulong, string>(); // никнейм клиента (на хосте).
        readonly Dictionary<ulong, PlayerSave> _clientVaults = new Dictionary<ulong, PlayerSave>(); // последние присланные инвентари клиентов (на хосте).
        readonly HashSet<ulong> _restoredClients = new HashSet<ulong>(); // кому уже отправлен сохранённый/стартовый набор.
        readonly HashSet<ulong> _clientVaultReady = new HashSet<ulong>(); // клиент подтвердил применение (ack) — его снимки обновляют ростер.
        readonly Dictionary<string, PlayerSave> _roster = new Dictionary<string, PlayerSave>(); // постоянный ростер гостей (profileId/никнейм → инвентарь+экипировка).
        bool _localVaultPending; string _localVaultJson = ""; bool _localVaultStarter; bool _localVaultAckPending; // Клиент: ожидающее применение vault-сообщение от хоста.
        public int CoopRosterCount => _roster.Count; // Гостей в кооп-ростере (для тестов/лога).
        public int ClientVaultRestoreCount { get; private set; } // Сколько гостей получили сохранённый инвентарь из save_coop.json.
        public int ClientVaultStarterCount { get; private set; } // Сколько новичков получили стартовый набор.
        public bool LocalVaultRestored { get; private set; } // Клиент: применён сохранённый инвентарь из кооп-сейва.
        public int LocalVaultApplyCount { get; private set; } // Клиент: сколько раз применялся vault от хоста.

        // ——— Жизненный цикл ———
        public override void OnNetworkSpawn()
        {
            CoopNetwork.NotifySessionAvailable(this); // Регистрируем сессию в статическом менеджере.
            if (IsServer) { _gameStarted.Value = false; HookServerCallbacks(); } // Хост.
            else HookNetworkWorldVariables(); // v1.43: подписки клиента на NetworkVariable бури/раскладки.
            if (CoopNetwork.World != null) BindWorld(CoopNetwork.World); // Мир уже загружен (клиент/хост после сцены).
        }

        void HookNetworkWorldVariables()
        {
            StormActiveNet.OnValueChanged += (_, __) => ApplyStormVariablesToWorld(); // Активность бури.
            StormPhaseNet.OnValueChanged += (_, __) => ApplyStormVariablesToWorld(); // Фаза.
            StormExpeditionTimeNet.OnValueChanged += (_, __) => ApplyStormVariablesToWorld(); // Таймер.
            StormNextStormAtNet.OnValueChanged += (_, __) => ApplyStormVariablesToWorld(); // Расписание.
            StormPeakStartNet.OnValueChanged += (_, __) => ApplyStormVariablesToWorld(); // Начало пика.
            StormTimeLeftNet.OnValueChanged += (_, __) => ApplyStormVariablesToWorld(); // Остаток.
            StormIntensityNet.OnValueChanged += (_, __) => ApplyStormVariablesToWorld(); // Интенсивность.
            StormVisualNet.OnValueChanged += (_, __) => ApplyStormVariablesToWorld(); // Визуал.
            MapLayoutHashNet.OnValueChanged += (_, __) => VerifyMapLayout(); // Сверка раскладки карты.
        }

        // v1.43: сервер публикует таймер/фазу/активность/интенсивность бури в NetworkVariable (вызывается периодически и мгновенно при запуске бури).
        public void PublishStormState(LunarStormManager sm, bool force = false)
        {
            if (!IsServer || sm == null) return; // Только сервер.
            bool active = sm.StormActive; if (force || StormActiveNet.Value != active) StormActiveNet.Value = active; // Активность.
            int phase = sm.StormPhase; if (force || StormPhaseNet.Value != phase) StormPhaseNet.Value = phase; // Фаза.
            float et = sm.ExpeditionTime; if (force || Mathf.Abs(StormExpeditionTimeNet.Value - et) > 0.001f) StormExpeditionTimeNet.Value = et; // Время экспедиции.
            float ns = sm.NextStormAt; if (force || Mathf.Abs(StormNextStormAtNet.Value - ns) > 0.001f) StormNextStormAtNet.Value = ns; // Следующая буря.
            float ps = sm.StormPeakStart; if (force || Mathf.Abs(StormPeakStartNet.Value - ps) > 0.001f) StormPeakStartNet.Value = ps; // Начало пика.
            float tl = sm.StormTimeLeft; if (force || Mathf.Abs(StormTimeLeftNet.Value - tl) > 0.001f) StormTimeLeftNet.Value = tl; // Остаток.
            float ins = sm.StormIntensity; if (force || Mathf.Abs(StormIntensityNet.Value - ins) > 0.001f) StormIntensityNet.Value = ins; // Интенсивность.
            float vis = sm.StormVisual; if (force || Mathf.Abs(StormVisualNet.Value - vis) > 0.001f) StormVisualNet.Value = vis; // Визуал.
        }

        // v1.43: мгновенная публикация бури (запуск по таймеру/тестовой кнопке/смена фазы) + уведомление клиентов.
        public void NotifyStormChangedNow(LunarStormManager sm)
        {
            if (!IsServer) return; // Только сервер.
            LunarStormManager storm = sm != null ? sm : (_world != null ? _world.StormManager : null); // Менеджер бури.
            if (storm != null) PublishStormState(storm, true); // Пишем NetworkVariable немедленно.
        }

        // v1.43: клиент применяет серверные NetworkVariable бури к локальному менеджеру (таймер/фаза/активность/интенсивность/визуал).
        public void ApplyStormVariablesToWorld()
        {
            if (IsServer || _world == null || _world.StormManager == null) return; // Только клиент с готовым миром.
            _world.StormManager.ApplyNetworkState(new LunarStormManager.StormNetworkState
            {
                expeditionTime = StormExpeditionTimeNet.Value, nextStormAt = StormNextStormAtNet.Value, stormPeakStart = StormPeakStartNet.Value,
                stormActive = StormActiveNet.Value, stormTimeLeft = StormTimeLeftNet.Value, stormIntensity = StormIntensityNet.Value, stormVisual = StormVisualNet.Value,
                phase = StormPhaseNet.Value
            });
        }

        // v1.43: запрос клиента на принудительный запуск бури (F9/тестовая кнопка у клиента) — решает и рассылает сервер.
        [Rpc(SendTo.Server)] public void RequestForceStormServerRpc(float seconds, RpcParams rpcParams = default)
        {
            if (!IsServer) return; // Только сервер.
            WorldBootstrap w = _world != null ? _world : CoopNetwork.World; if (w == null || w.StormManager == null) return; // Нет мира.
            w.StormManager.ServerForceStorm(seconds); // Сервер запускает пик и публикует NetworkVariable всем.
        }

        // v1.43: ускоренная публикация систем броневика (заправка у приёмника и т.п.).
        public void NotifyVehicleSystemsChanged()
        {
            if (!IsServer) return; // Только сервер.
            _vehSysTimer = 0f; _lastHostVehJson = ""; _lastHostVehJson = _lastHostVehJson ?? ""; // Следующий UpdateHost отправит актуальный снимок.
        }

        public void VerifyMapLayout()
        {
            if (IsServer || _world == null) return; // Только клиент с миром.
            int serverHash = MapLayoutHashNet.Value; if (serverHash == 0) return; // Сервер ещё не прислал.
            MapLayoutVerified = _world.WorldLayoutHash == serverHash; // Сверка.
            if (!MapLayoutVerified) Debug.LogError($"[CoopSession] Map layout mismatch: host={serverHash}, client={_world.WorldLayoutHash}"); // Диагностика.
            else Debug.Log($"[CoopSession] Static map layout verified: hash={serverHash}"); // Успех.
        }

        public override void OnNetworkDespawn()
        {
            UnhookServerCallbacks(); // Отписываемся.
            CoopNetwork.NotifySessionGone(this); // Сброс ссылки.
        }

        void OnDestroy() { UnhookServerCallbacks(); CoopNetwork.NotifySessionGone(this); } // Чистим при уничтожении.

        void HookServerCallbacks()
        {
            if (_serverHooked || NetworkManager == null) return; // Уже подписаны.
            _serverHooked = true; // Флаг.
            NetworkManager.OnClientConnectedCallback += OnServerClientConnected; // Новый клиент.
            NetworkManager.OnClientDisconnectCallback += OnServerClientDisconnected; // Клиент ушёл.
        }

        void UnhookServerCallbacks()
        {
            if (!_serverHooked || NetworkManager == null) return; // Не подписаны.
            _serverHooked = false; // Флаг.
            NetworkManager.OnClientConnectedCallback -= OnServerClientConnected; // Отписка.
            NetworkManager.OnClientDisconnectCallback -= OnServerClientDisconnected; // Отписка.
        }

        void OnServerClientConnected(ulong clientId)
        {
            if (!IsServer) return; // Только сервер.
            // Префаб клиента спавним в ClientReadyServerRpc, когда его сцена игры уже загружена (мир готов) — без гонки загрузки сцен.
        }

        void OnServerClientDisconnected(ulong clientId)
        {
            if (!IsServer) return; // Только сервер.
            CoopPlayerNetwork p = CoopNetwork.FindProxy(clientId); // Прокси клиента.
            if (p != null && p.gameObject != null) { CoopNetwork.UnregisterProxy(p); Destroy(p.gameObject); } // Убираем (NGO также уничтожит объект владельца).
            if (CoopNetwork.VanSync != null) CoopNetwork.VanSync.ServerReleaseSeatsOfClient(clientId); // v1.42: освобождаем кресла водителя/пассажира ушедшего игрока.
            // v1.12: живой снимок клиента убираем, но его инвентарь остаётся в _roster (для повторного входа и save_coop.json).
            _clientProfileIds.Remove(clientId); _clientNicknames.Remove(clientId); _clientVaults.Remove(clientId); _restoredClients.Remove(clientId); _clientVaultReady.Remove(clientId);
        }

        public void HandleClientDisconnected(ulong clientId) { OnServerClientDisconnected(clientId); } // Вызов из CoopNetwork.

        // Хост начинает экспедицию: помечаем состояние и командуем клиентам загрузить сцену.
        public void MarkGameStarted()
        {
            if (!IsServer) return; // Только сервер.
            _gameStarted.Value = true; // Для поздних подключений. v1.41: сцену всем грузит NetworkManager.SceneManager.LoadScene (без локального RPC-хака).
        }

        [Rpc(SendTo.NotServer)] public void StartGameClientRpc() { CoopNetwork.OnGameStartCommand(); } // Команда клиентам.

        // v0.53: хост перезапускает экспедицию для всей комнаты — сбрасывает кэши/прокси и командует клиентам перезагрузить сцену.
        public void RestartExpeditionForAll()
        {
            if (!IsServer) return; // Только сервер.
            _gameStarted.Value = true; // Игра остаётся начатой.
            _bound = false; _world = null; // v1.41: старый мир выгружается через NetworkSceneManager — не шлём снимки старого мира в переходный кадр.
            _lastWorldJson = ""; _lastStormJson = ""; _lastHostVehJson = ""; _lastClientVehJson = ""; // Сброс кэша снимков.
            StormActiveNet.Value = false; StormPhaseNet.Value = 0; StormExpeditionTimeNet.Value = 0f; StormNextStormAtNet.Value = 0f; StormPeakStartNet.Value = 0f; StormTimeLeftNet.Value = 0f; StormIntensityNet.Value = 0f; StormVisualNet.Value = 0f; // v1.43: буря сброшена до привязки нового мира.
            _worldTimer = _stormTimer = _vehSysTimer = _vehXformTimer = _clientActionTimer = 0f; // Таймеры.
            _knownTaken.Clear(); _knownTakenDropped.Clear(); _knownRead.Clear(); // Известные множества.
            _clientProfileIds.Clear(); _clientNicknames.Clear(); _clientVaults.Clear(); _restoredClients.Clear(); _clientVaultReady.Clear(); _roster.Clear(); _localVaultPending = false; // v1.12: новая кооп-экспедиция — чистый ростер инвентарей.
            _clientReadySent = false; // Клиенты заново пришлют готовность после загрузки свежего мира.
            List<CoopPlayerNetwork> old = new List<CoopPlayerNetwork>(); foreach (CoopPlayerNetwork p in CoopNetwork.AllProxies) if (p != null) old.Add(p); // Старые сетевые префабы игроков.
            for (int i = 0; i < old.Count; i++) // Убираем старые прокси (после загрузки хоста они будут заспавнены заново).
            {
                CoopPlayerNetwork p = old[i]; if (p == null) continue; // Пропуск.
                NetworkObject no = p.GetComponent<NetworkObject>(); // Сетевой объект.
                if (no != null && no.IsSpawned) { try { no.Despawn(true); } catch { Destroy(p.gameObject); } } else Destroy(p.gameObject); // Despawn/уничтожение.
            }
            CoopNetwork.ClearProxiesForReload(); // Чистим локальный словарь прокси.
            // v1.41: сцену для хоста и всех клиентов синхронно загружает NetworkManager.SceneManager.LoadScene (вызывает хост).
        }

        [Rpc(SendTo.NotServer)] public void RestartExpeditionClientRpc() { if (IsServer) return; CoopNetwork.PrepareClientForExpeditionRestart(); } // Совместимость: только сброс локальной привязки (сцену грузит NGO SceneManager).
        [Rpc(SendTo.NotServer)] public void FallbackRestartClientRpc() { if (IsServer) return; GameSession.StartCoopGame(); } // Крайний фолбэк, если NetworkSceneManager недоступен.

        // Привязка мира (вызывается после WorldBootstrap.Start на хосте и клиенте).
        public void BindWorld(WorldBootstrap world)
        {
            if (world == null) return; // Нет мира.
            if (_bound && _world == world) return; // Уже привязан к этому миру.
            _world = world; _bound = true; // Запоминаем.
            _introRequested = false; _introDecided = false; _introPlay = false; _introStartServer = 0.0; _introReadyClients.Clear(); // v1.23: новый мир — новое решение о вступлении.
            _finaleStarted = false; _finaleStartServer = 0.0; _finaleDuration = 0f; _finaleSummaryJson = ""; _clientRunStats.Clear(); // v1.25: новый мир — чистые итоги и финал.
            _knownTaken.Clear(); _knownTakenDropped.Clear(); _knownRead.Clear(); // Сброс известных множеств.
            _lastWorldJson = ""; _lastStormJson = ""; _lastHostVehJson = ""; _lastClientVehJson = ""; // Сброс кэша.
            if (IsServer) // Хост.
            {
                LoadCoopRosterFromSave(); // v1.12: подхватываем сохранённые инвентари гостей из save_coop.json (для продолжения экспедиции).
                SpawnProxy(NetworkManager.LocalClientId); // Свой префаб хоста; префабы клиентов появятся по ClientReadyServerRpc (их мир уже загружен).
                SendFullSyncToAll(); // Начальные снимки мира/бури/систем броневика для уже подключённых.
                MapLayoutHashNet.Value = world.WorldLayoutHash; // v1.43: публикуем хэш фиксированной раскладки карты.
                PublishStormState(world.StormManager, true); // v1.43: начальное состояние бури в NetworkVariable всем клиентам.
            }
            else // Клиент.
            {
                _clientReadySent = false; // Отправим готовность из Update (после завершения спавна).
                TryApplyPendingLocalVault(); // v1.12: если vault от хоста уже пришёл до привязки мира — применяем.
                ApplyStormVariablesToWorld(); // v1.43: применяем актуальные NetworkVariable бури от сервера.
                VerifyMapLayout(); // v1.43: сверяем фиксированную раскладку карты с хостом.
            }
        }

        void SpawnProxiesForAll()
        {
            SpawnProxy(NetworkManager.LocalClientId); // Свой префаб хоста.
        }

        void SpawnProxy(ulong clientId)
        {
            if (!IsServer) return; // Только сервер спавнит.
            if (CoopNetwork.FindProxy(clientId) != null) return; // Уже есть.
            GameObject prefab = CoopNetwork.PlayerPrefab; if (prefab == null) return; // Нет шаблона.
            GameObject go = Instantiate(prefab); go.name = $"CoopPlayer_{clientId}"; go.SetActive(true); // Экземпляр.
            DontDestroyOnLoad(go); // Переживает смену сцен/перелёты.
            NetworkObject no = go.GetComponent<NetworkObject>(); if (no == null) { Destroy(go); return; } // Нет NetworkObject.
            no.SpawnAsPlayerObject(clientId, false); // v1.41: спавн как PlayerObject клиента (NetworkObject + ClientNetworkTransform + NetworkAnimator + видимое тело).
        }

        // ——— v1.12: кооп-ростер инвентарей гостей (save_coop.json) и авто-восстановление при входе ———
        static string RosterKey(string profileId, string nickname)
        {
            if (!string.IsNullOrEmpty(profileId)) return "id:" + profileId; // Основной ключ — уникальный PlayerProfileId.
            if (!string.IsNullOrEmpty(nickname)) return "nick:" + nickname.Trim().ToLowerInvariant(); // Резервный ключ — никнейм.
            return ""; // Нет идентификации.
        }

        PlayerSave FindRosterVault(string profileId, string nickname)
        {
            PlayerSave s = null; // Результат.
            if (!string.IsNullOrEmpty(profileId) && _roster.TryGetValue("id:" + profileId, out s) && s != null) return s; // Точное совпадение по profileId.
            if (!string.IsNullOrEmpty(nickname) && _roster.TryGetValue("nick:" + nickname.Trim().ToLowerInvariant(), out s) && s != null) return s; // По никнейму.
            foreach (KeyValuePair<string, PlayerSave> kv in _roster) { PlayerSave p = kv.Value; if (p == null) continue; if (!string.IsNullOrEmpty(profileId) && p.profileId == profileId) return p; if (!string.IsNullOrEmpty(nickname) && string.Equals(p.nickname, nickname, StringComparison.OrdinalIgnoreCase)) return p; } // Резервный перебор.
            return null; // Не найден — друг зашёл впервые.
        }

        // Загружает ростер гостей из save_coop.json (только на хосте, при привязке мира).
        void LoadCoopRosterFromSave()
        {
            _roster.Clear(); _clientProfileIds.Clear(); _clientNicknames.Clear(); _clientVaults.Clear(); _restoredClients.Clear(); _clientVaultReady.Clear(); // Чистый ростер на новую экспедицию.
            if (SaveSystem.TryLoad(out SaveData d, SaveBranch.Multiplayer) && d != null && d.players != null) // Есть кооп-сейв (продолжение экспедиции).
            {
                for (int i = 0; i < d.players.Count; i++) // По игрокам сейва.
                {
                    PlayerSave ps = d.players[i]; if (ps == null || ps.isHost) continue; // Только гости (хост восстанавливается через ApplySaveData).
                    string key = RosterKey(ps.profileId, ps.nickname); if (key.Length == 0) continue; // Нет идентификации.
                    ps.isHost = false; _roster[key] = ps; // В ростер.
                }
            }
            Debug.Log($"[CoopSession] Coop roster (save_coop.json): guests={_roster.Count}, coopSave={SaveSystem.HasCoopSave}"); // Лог.
        }

        // Хост: клиент прислал свой профиль (CharacterProfile JSON) — запоминаем личность и пробуем восстановить инвентарь.
        public void OnClientProfileReceived(ulong clientId, string profileJson)
        {
            if (!IsServer || string.IsNullOrEmpty(profileJson)) return; // Только сервер.
            try
            {
                CharacterProfile p = JsonUtility.FromJson<CharacterProfile>(profileJson); if (p == null) return; // Разбор.
                p.Sanitize(); // Нормализация (в т.ч. profileId).
                _clientProfileIds[clientId] = p.ProfileId ?? ""; _clientNicknames[clientId] = p.nickname ?? ""; // Личность клиента.
                if (!_restoredClients.Contains(clientId)) TryRestoreClientVault(clientId); // Восстановление из save_coop.json или стартовый набор.
            }
            catch (Exception) { /* Повреждённый JSON профиля — ждём vault. */ }
        }

        // Хост: клиент прислал снимок своего инвентаря/экипировки (каждые ~1.5 с при изменении; ack=true — подтверждение применения restore).
        [Rpc(SendTo.Server)] public void SubmitVaultServerRpc(string json, bool ack, RpcParams rpcParams = default)
        {
            if (!IsServer || !_bound || string.IsNullOrEmpty(json)) return; // Только сервер.
            ulong sender = rpcParams.Receive.SenderClientId; // Кто прислал.
            PlayerSave v = null; try { v = JsonUtility.FromJson<PlayerSave>(json); } catch (Exception) { v = null; } if (v == null) return; // Разбор снимка.
            string pid = !string.IsNullOrEmpty(v.profileId) ? v.profileId : (_clientProfileIds.TryGetValue(sender, out string a) ? a : ""); // profileId.
            string nick = !string.IsNullOrEmpty(v.nickname) ? v.nickname : (_clientNicknames.TryGetValue(sender, out string b) ? b : ""); // Никнейм.
            if (string.IsNullOrEmpty(pid) && string.IsNullOrEmpty(nick)) return; // Личность ещё не известна.
            v.profileId = pid; v.nickname = nick; v.isHost = false; v.playerId = string.IsNullOrEmpty(pid) ? "guest" : pid; v.hasEquipment = true; // Канонические поля.
            _clientProfileIds[sender] = pid; if (!string.IsNullOrEmpty(nick)) _clientNicknames[sender] = nick; // Запоминаем личность.
            _clientVaults[sender] = v; // Живой снимок инвентаря клиента.
            if (!_restoredClients.Contains(sender)) { TryRestoreClientVault(sender); return; } // Ещё не восстанавливали — запускаем сопоставление.
            if (ack) _clientVaultReady.Add(sender); // Клиент подтвердил применение сохранённого/стартового набора.
            if (_clientVaultReady.Contains(sender)) { string key = RosterKey(pid, nick); if (key.Length > 0) _roster[key] = v; } // Только после ack обновляем ростер (защита от затирания сейва «стартовым» снимком в полёте).
        }

        // Хост: отправляет конкретному клиенту его сохранённый инвентарь/экипировку из save_coop.json либо стартовый набор (если он впервые).
        void TryRestoreClientVault(ulong clientId)
        {
            if (!IsServer || _restoredClients.Contains(clientId)) return; // Только сервер и один раз на подключение.
            string pid = _clientProfileIds.TryGetValue(clientId, out string a) ? a : ""; // profileId.
            string nick = _clientNicknames.TryGetValue(clientId, out string b) ? b : ""; // Никнейм.
            if (string.IsNullOrEmpty(pid) && string.IsNullOrEmpty(nick) && _clientVaults.TryGetValue(clientId, out PlayerSave lv) && lv != null) { pid = lv.profileId; nick = lv.nickname; } // Личность из первого vault.
            if (string.IsNullOrEmpty(pid) && string.IsNullOrEmpty(nick)) return; // Ждём профиль/первый vault.
            PlayerSave saved = FindRosterVault(pid, nick); // Сохранённый инвентарь гостя.
            _restoredClients.Add(clientId); _clientVaultReady.Remove(clientId); // Отметка «восстановление отправлено» (до ack снимки клиента ростер не меняют).
            if (saved != null) // Друг уже играл — возвращаем его рюкзак, быстрые слоты и экипировку.
            {
                ClientVaultRestoreCount++; ApplyVaultClientRpc(clientId, JsonUtility.ToJson(saved), false); // Персональная рассылка (клиент сверит свой LocalClientId).
                Debug.Log($"[CoopSession] Vault restored from save_coop.json for client {clientId} ({nick}/{pid}): slots={saved.slots?.Count ?? 0}, quick={saved.quick?.Count ?? 0}, equipment={saved.equipment?.Count ?? 0}"); // Лог.
            }
            else // Первый вход — стартовый набор.
            {
                ClientVaultStarterCount++; ApplyVaultClientRpc(clientId, "", true); // Стартовый набор.
                Debug.Log($"[CoopSession] Starter kit for new client {clientId} ({nick}/{pid})"); // Лог.
            }
        }

        // Сервер → клиентам: персональное сообщение о восстановлении инвентаря (применяет только targetClientId; ack в ответ — SubmitVaultServerRpc).
        [Rpc(SendTo.NotServer)] public void ApplyVaultClientRpc(ulong targetClientId, string json, bool starter)
        {
            if (IsServer) return; // Только клиенты.
            if (NetworkManager == null || NetworkManager.LocalClientId != targetClientId) return; // Чужое сообщение игнорируем.
            _localVaultJson = json ?? ""; _localVaultStarter = starter; _localVaultPending = true; // Ждёт применения (мир может ещё догружаться).
            TryApplyPendingLocalVault(); // Если мир уже готов — применяем сразу.
        }

        // Клиент: применяет сохранённый инвентарь/экипировку (или гарантирует стартовый набор) и помечает ack для следующего vault-снимка.
        void TryApplyPendingLocalVault()
        {
            if (!_localVaultPending || IsServer) return; // Нечего применять / только клиент.
            WorldBootstrap w = CoopNetwork.World; if (w == null || w.Player == null || w.Player.Inventory == null) return; // Ждём готовности мира.
            _localVaultPending = false; // Снимаем флаг.
            bool restored; ApplyVaultLocal(w, _localVaultJson, _localVaultStarter, out restored); // Применяем к локальному игроку (v1.12).
            LocalVaultRestored = restored; LocalVaultApplyCount++; _localVaultAckPending = true; // Подтверждение хосту (следующий SubmitVaultServerRpc с ack=true).
            Debug.Log($"[CoopSession] Local vault applied: starter={_localVaultStarter}, restored={LocalVaultRestored}, applyCount={LocalVaultApplyCount}"); // Лог.
        }

        // v1.12: статическое применение vault-сообщения хоста к инвентарю локального игрока (используется клиентом и тестами):
        // сохранённый сейв → рюкзак + быстрые слоты + экипировка; пустой/стартовый → гарантированный стартовый набор.
        public static bool ApplyVaultLocal(WorldBootstrap w, string json, bool starter, out bool restored)
        {
            restored = false; // По умолчанию — стартовый набор.
            if (w == null || w.Player == null || w.Player.Inventory == null) return false; // Нет мира/игрока.
            Inventory inv = w.Player.Inventory; // Инвентарь локального игрока.
            if (starter || string.IsNullOrEmpty(json)) inv.ResetToStarter(); // Первый вход — чистый стартовый набор от сервера (скафандр, сканер, мультитул, стартовые ресурсы).
            else // Сохранённый инвентарь из save_coop.json.
            {
                PlayerSave ps = null; try { ps = JsonUtility.FromJson<PlayerSave>(json); } catch (Exception) { ps = null; } // Разбор.
                if (ps != null) { SaveSystem.ApplyVault(inv, ps); restored = true; } // Рюкзак + быстрые слоты + экипировка.
            }
            if (w.UI != null) w.UI.RefreshHotbar(); if (w.Player.HandItems != null) w.Player.HandItems.RefreshNow(true); // HUD/рука.
            return true; // Применено.
        }

        // Клиент: забирает флаг подтверждения (вызывается из CoopPlayerNetwork перед отправкой vault-снимка).
        public bool ConsumeLocalVaultAck() { if (!_localVaultAckPending) return false; _localVaultAckPending = false; return true; }

        // Хост: добавляет в SaveData.players сохранённые инвентари/экипировку гостей (profileId/никнейм) — для save_coop.json.
        public void AppendRosterTo(List<PlayerSave> players)
        {
            if (!IsServer || players == null) return; // Только сервер.
            foreach (KeyValuePair<string, PlayerSave> kv in _roster) // По ростеру гостей.
            {
                PlayerSave v = kv.Value; if (v == null) continue; // Пропуск.
                if (string.IsNullOrEmpty(v.profileId) && string.IsNullOrEmpty(v.nickname)) continue; // Нет идентификации.
                v.isHost = false; v.playerId = string.IsNullOrEmpty(v.profileId) ? "guest" : v.profileId; players.Add(v); // Добавляем запись гостя.
            }
        }

        // ——— v1.23: синхронная вступительная микрокатсцена ———
        // Хост: запрос от локального WakeUpCutscene (play=true — новая экспедиция, false — продолжение из сохранения).
        public void HostRequestIntroCutscene(bool play)
        {
            if (!IsServer) return; // Только сервер.
            _introRequested = true; _introDecided = false; _introPlay = play; _introStartServer = 0.0; _introRequestRealtime = Time.unscaledTime; _introReadyClients.Clear(); // Сброс ожидания.
            if (!play) DecideIntro(false); // Продолжение из сохранения — вступления нет, сразу сообщаем клиентам.
        }

        // Хост: «Продолжить» без локального вступления — всем клиентам сразу решение «не играть».
        public void SkipIntroForAll() { HostRequestIntroCutscene(false); }

        // Хост: принимает окончательное решение и рассылает общее серверное время старта всем клиентам.
        void DecideIntro(bool play)
        {
            if (!IsServer) return; // Только сервер.
            _introDecided = true; _introPlay = play; _introDuration = WakeUpCutscene.Duration; // Фиксируем.
            _introStartServer = play && NetworkManager != null ? NetworkManager.ServerTime.Time + IntroLeadSeconds : 0.0; // Небольшой запас на доставку RPC.
            IntroCutsceneDecisionClientRpc(ulong.MaxValue, _introPlay, _introStartServer, _introDuration); // Всем клиентам (0 — признак broadcast).
            Debug.Log("[CoopSession] Intro cutscene decision: play=" + _introPlay + " startServer=" + _introStartServer.ToString("F2") + " duration=" + _introDuration); // Лог.
        }

        // Хост: ждём готовности уже подключённых клиентов (или таймаута), затем стартуем вступление синхронно у всех.
        void UpdateIntroHost()
        {
            if (!IsServer || !_introRequested || _introDecided) return; // Нечего решать.
            if (!_introPlay) { DecideIntro(false); return; } // Вступление не нужно.
            bool allReady = true; int clients = 0; // Проверяем всех клиентов, кроме хоста.
            if (NetworkManager != null)
            {
                foreach (ulong id in NetworkManager.ConnectedClientsIds)
                {
                    if (id == NetworkManager.LocalClientId) continue; // Хост.
                    clients++; if (!_introReadyClients.Contains(id)) allReady = false; // Клиент ещё не готов.
                }
            }
            if (clients == 0 || allReady || Time.unscaledTime - _introRequestRealtime > 3.0f) DecideIntro(true); // Стартуем (или по таймауту, чтобы не застрять).
        }

        // Клиент/хост: опубликованное решение о вступлении (используется WakeUpCutscene).
        public bool TryGetIntroSchedule(out bool decided, out bool play, out double startServer, out double duration)
        {
            decided = _introDecided; play = _introPlay; startServer = _introStartServer; duration = _introDuration; return _introDecided; // Снимок.
        }

        // Сервер → клиентам: решение о вступлении и общее серверное время начала. targetClientId == ulong.MaxValue — всем; иначе персонально (поздний вход).
        [Rpc(SendTo.NotServer)] public void IntroCutsceneDecisionClientRpc(ulong targetClientId, bool play, double startServer, double duration)
        {
            if (IsServer) return; // Только клиенты.
            if (targetClientId != ulong.MaxValue && (NetworkManager == null || NetworkManager.LocalClientId != targetClientId)) return; // Чужое персональное сообщение.
            _introDecided = true; _introPlay = play; _introStartServer = startServer; _introDuration = duration > 0.1 ? duration : WakeUpCutscene.Duration; // Запоминаем расписание.
            Debug.Log("[CoopSession] Intro cutscene schedule from host: play=" + play + " startServer=" + startServer.ToString("F2") + " dur=" + _introDuration + " localServerTime=" + (NetworkManager != null ? NetworkManager.ServerTime.Time.ToString("F2") : "n/a")); // Лог.
        }

        // ——— v1.26: синхронный пропуск активной радиопередачи/аудио по G для всех участников ———
        public void HostRadioSkip() // Хост (или одиночка через прямой вызов): локально остановить и разослать RPC всем клиентам.
        {
            if (!IsServer) return; RadioVoiceProcessor.SkipAllLocal(); PlayRadioSkipClientRpc(); // Сначала локальный пропуск (и досрочное завершение финала/итоги), затем RPC клиентам.
        }
        [Rpc(SendTo.Server)] public void RequestRadioSkipServerRpc(RpcParams rpcParams = default) // Любой клиент нажал G → ServerRpc хосту.
        {
            if (!IsServer) return; HostRadioSkip(); // Хост выполняет синхронный пропуск для всех.
        }
        [Rpc(SendTo.NotServer)] public void PlayRadioSkipClientRpc() // Хост → всем клиентам: остановить реплику/субтитры в тот же момент.
        {
            if (IsServer) return; RadioVoiceProcessor.SkipAllLocal();
        }

        // ——— v1.25: финальная катсцена вершины и синхронные итоги экспедиции ———
        public void BroadcastSummitFinale(double startServer, float duration) // Хост → всем клиентам: общее серверное время старта.
        {
            if (!IsServer) return; _finaleStarted = true; _finaleStartServer = startServer; _finaleDuration = duration; _finaleSummaryJson = "";
            StartSummitFinaleClientRpc(startServer, duration);
        }
        [Rpc(SendTo.NotServer)] public void StartSummitFinaleClientRpc(double startServer, float duration)
        {
            if (IsServer) return; _finaleStarted = true; _finaleStartServer = startServer; _finaleDuration = duration;
            if (CoopNetwork.World != null) CoopNetwork.World.StartSummitFinaleClient(startServer, duration); // Клиент запускает катсцену по общему времени.
        }
        [Rpc(SendTo.Server)] public void RequestSummitFinaleServerRpc(RpcParams rpcParams = default) // Клиент активировал терминал с квотой → хост запускает финал для всех.
        {
            if (!IsServer) return; WorldBootstrap w = _world != null ? _world : CoopNetwork.World; if (w == null) return;
            if (w.Van != null) { w.Van.FuelLoaded = true; ApplyVanFuelClientRpc(true); } // v1.43: топливо/терминал — серверное состояние для всех.
            w.BeginSummitFinaleHost(); // Синхронный запуск финала для всех.
        }
        public void BroadcastVanFuel(bool loaded) { if (IsServer) ApplyVanFuelClientRpc(loaded); } // v1.43: хост подтверждает заправку орбитального модуля всем.
        [Rpc(SendTo.NotServer)] public void ApplyVanFuelClientRpc(bool loaded) { if (IsServer || _world == null || _world.Van == null) return; _world.Van.FuelLoaded = loaded; }
        [Rpc(SendTo.Server)] public void SubmitRunStatsServerRpc(string nickname, int crystals, int samples, RpcParams rpcParams = default) // Вклад клиента в квоту.
        {
            if (!IsServer) return; ulong sender = rpcParams.Receive.SenderClientId; string nm = string.IsNullOrWhiteSpace(nickname) ? "Напарник" : nickname.Trim();
            _clientRunStats[sender] = new FinalePlayerStat { name = nm, crystals = Mathf.Max(0, crystals), samples = Mathf.Max(0, samples), host = false };
        }
        public void HostBroadcastFinaleSummary(FinaleSummaryData data) // Хост → всем: итоговые данные окна «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА».
        {
            if (!IsServer || data == null) return; _finaleSummaryJson = JsonUtility.ToJson(data); ShowFinaleSummaryClientRpc(_finaleSummaryJson);
        }
        [Rpc(SendTo.NotServer)] public void ShowFinaleSummaryClientRpc(string json)
        {
            if (IsServer) return; _finaleSummaryJson = json ?? ""; if (CoopNetwork.World != null) CoopNetwork.World.ApplyFinaleSummaryNetwork(_finaleSummaryJson);
        }

        // ——— v1.24: сюжетный радиоперехват на серпантине — всем участникам одновременно ———
        public void BroadcastClimbIntercept() { if (IsServer) PlayClimbInterceptClientRpc(); } // Хост → клиентам.
        [Rpc(SendTo.NotServer)] public void PlayClimbInterceptClientRpc() { if (IsServer) return; if (CoopNetwork.World != null) CoopNetwork.World.PlayClimbRadioInterceptNetwork(); } // Клиент запускает radio_intercept локально.

        // ——— RPC клиента → серверу: запросы действий и готовность ———
        [Rpc(SendTo.Server)] public void ClientReadyServerRpc(RpcParams rpcParams = default)
        {
            if (!IsServer || !_bound) return; // Только сервер с готовым миром.
            ulong sender = rpcParams.Receive.SenderClientId; // Кто прислал готовность.
            _introReadyClients.Add(sender); // v1.23: мир клиента готов — можно стартовать синхронное вступление.
            SpawnProxy(sender); // Спавним отдельный префаб игрока именно этому клиенту (его сцена уже загружена).
            SendFullSyncToAll(); // Клиент сразу получает актуальное состояние мира/бури/броневика.
            if (_introDecided) // v1.23: поздний вход/готовность после решения — сообщаем клиенту, играть ли вступление.
            {
                bool play = _introPlay && NetworkManager != null && (NetworkManager.ServerTime.Time < _introStartServer + _introDuration - 0.05);
                IntroCutsceneDecisionClientRpc(sender, play, _introStartServer, _introDuration); // Персонально этому клиенту.
            }
        }

        // ——— v1.43: серверный контроль подбора/выброса предметов, осколков, жил, буровых, почтоматов и чекпоинтов ———
        [Rpc(SendTo.Server)] public void RequestPickupServerRpc(int index, RpcParams rpcParams = default)
        {
            ServerHandlePickup(rpcParams.Receive.SenderClientId, index, "", true); // Совместимость со старым монитором (клиент уже добавил предмет локально).
        }

        [Rpc(SendTo.Server)] public void RequestPickupKeyServerRpc(int index, string key, RpcParams rpcParams = default)
        {
            ServerHandlePickup(rpcParams.Receive.SenderClientId, index, key, false); // v1.43: новый серверный подбор (с выдачей предмета).
        }

        // Серверная проверка подбора: предмет не подобран → помечаем у всех + выдаём предмет запросившему.
        public bool ServerHandlePickup(ulong sender, int index, string key, bool legacyNoGrant)
        {
            if (!IsServer || !_bound || _world == null) return false; // Только сервер с готовым миром.
            WorldPickup p = !string.IsNullOrEmpty(key) ? _world.FindDynamicPickup(key) : _world.GetStaticPickup(index); // Динамический по ключу или статический по индексу.
            if (p == null) { DenyPickup(sender, "Предмет недоступен"); return false; } // Не найден.
            if (p.Taken) { DenyPickup(sender, "Предмет уже подобран"); return false; } // Уже подобран другим игроком.
            string netKey = !string.IsNullOrEmpty(p.NetKey) ? p.NetKey : (p.DropKey ?? ""); // Стабильный ключ.
            _world.MarkPickupTakenNetwork(p.Index, netKey); // Авторитетно помечаем на сервере.
            ApplyPickupTakenClientRpc(p.Index, netKey); // Мгновенно скрываем у всех клиентов.
            if (!legacyNoGrant) // Новая схема: выдаём предмет запросившему после серверного разрешения.
            {
                int preferredSlot = p.OwnerClientId >= 0 && p.OwnerClientId == (long)sender ? p.HotbarSlotIndex : -1; // v1.50: владельцу — в исходный слот хотбара.
                if (sender == NetworkManager.LocalClientId) _world.ApplyLocalPickupGrant(p.Index, netKey, p.Id, p.Name, p.Count, p.MaxStack, p.Resource, preferredSlot); // Хост — локально.
                else GrantPickupClientRpc(sender, p.Index, netKey, p.Id, p.Name, p.Count, p.MaxStack, p.Resource, preferredSlot); // Клиенту адресно.
            }
            _worldTimer = 0f; // Снимок мира уйдёт в ближайшем кадре.
            return true; // Успех.
        }

        void DenyPickup(ulong sender, string message)
        {
            if (sender == NetworkManager.LocalClientId) { if (_world != null && _world.UI != null) _world.UI.Toast(message, 2f); return; }
            PickupDeniedClientRpc(sender, message);
        }

        [Rpc(SendTo.ClientsAndHost)] public void PickupDeniedClientRpc(ulong targetClientId, string message)
        {
            if (NetworkManager == null || NetworkManager.LocalClientId != targetClientId) return; // Только адресату.
            if (_world != null && _world.UI != null) _world.UI.Toast(message, 2f); // Сообщение.
        }

        [Rpc(SendTo.NotServer)] public void ApplyPickupTakenClientRpc(int index, string key)
        {
            if (IsServer || _world == null) return; // Только клиенты.
            _world.MarkPickupTakenNetwork(index, key); // Скрываем предмет у всех мгновенно.
            if (!string.IsNullOrEmpty(key)) _knownTakenDropped.Add(key); else _knownTaken.Add(index); // v1.43: синхронизируем известные множества, чтобы старый монитор не слал повторный запрос.
        }

        [Rpc(SendTo.ClientsAndHost)] public void GrantPickupClientRpc(ulong targetClientId, int index, string key, string id, string name, int count, int maxStack, bool resource, int preferredHotbarSlot = -1)
        {
            if (_world == null || NetworkManager.LocalClientId != targetClientId) return; // Только адресату.
            _world.ApplyLocalPickupGrant(index, key, id, name, count, maxStack, resource, preferredHotbarSlot); // v1.50: начисляем с возвратом в слот хотбара.
        }

        public void BroadcastPickupTaken(WorldPickup p)
        {
            if (!IsServer || p == null) return; // Только сервер.
            ApplyPickupTakenClientRpc(p.Index, !string.IsNullOrEmpty(p.NetKey) ? p.NetKey : (p.DropKey ?? "")); // Мгновенное скрытие у клиентов.
            _worldTimer = 0f; // Снимок мира.
        }

        // v0.86/v1.43: клиент выбросил предмет — сервер спавнит его и мгновенно рассылает всем (плюс снимок как резерв).
        [Rpc(SendTo.Server)] public void RequestDropPickupServerRpc(string id, string name, int count, Vector3 pos, Vector3 forward, int hotbarSlot = -1, string key = "", RpcParams rpcParams = default)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            ulong sender = rpcParams.Receive.SenderClientId; // v1.50: владелец выброшенного предмета — отправитель.
            string keyOverride = !string.IsNullOrEmpty(key) ? key : null; // v1.73: ключ клиентского предиктивного спавна — эхо-снимок не задублирует предмет.
            WorldPickup rec = _world.SpawnDroppedPickupLocal(id, name, count, pos, forward, keyOverride, default, hotbarSlot, (long)sender); // Спавним выброшенный предмет на сервере.
            if (rec != null) BroadcastDroppedPickup(rec); // Мгновенно создаём копию у всех клиентов.
            _worldTimer = 0f; // Снимок мира уйдёт в ближайшем кадре.
        }

        public void BroadcastDroppedPickup(WorldPickup rec)
        {
            if (!IsServer || rec == null) return; // Только сервер.
            SpawnDroppedPickupClientRpc(rec.DropKey ?? "", rec.Id ?? "", rec.Name ?? "", Mathf.Max(1, rec.Count), rec.Pos, rec.DropForward, rec.Taken, rec.HotbarSlotIndex, rec.OwnerClientId); // RPC всем клиентам (v1.50: слот/владелец).
        }

        // v1.46: клиент бросил предмет на Q — сервер спавнит с полётом и рассылает всем старт/скорость (одинаковая дуга и попадания).
        [Rpc(SendTo.Server)] public void RequestThrowPickupServerRpc(string id, string name, int count, Vector3 pos, Vector3 forward, Vector3 velocity, int hotbarSlot = -1, string key = "", RpcParams rpcParams = default)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            ulong sender = rpcParams.Receive.SenderClientId; // v1.50: владелец брошенного предмета — отправитель.
            string keyOverride = !string.IsNullOrEmpty(key) ? key : null; // v1.73: ключ клиентского предиктивного спавна — эхо-снимок не задублирует предмет.
            WorldPickup rec = _world.SpawnDroppedPickupLocal(id, name, count, pos, forward, keyOverride, velocity, hotbarSlot, (long)sender); // Спавним брошенный предмет с полётом.
            if (rec != null) BroadcastThrownPickup(rec, pos, forward, velocity); // Мгновенно запускаем полёт у всех клиентов.
            _worldTimer = 0f; // Снимок мира уйдёт в ближайшем кадре (позиция обновится при приземлении).
        }

        public void BroadcastThrownPickup(WorldPickup rec, Vector3 pos, Vector3 forward, Vector3 velocity)
        {
            if (!IsServer || rec == null) return; // Только сервер.
            SpawnThrownPickupClientRpc(rec.DropKey ?? "", rec.Id ?? "", rec.Name ?? "", Mathf.Max(1, rec.DroppedCount > 0 ? rec.DroppedCount : rec.Count), pos, forward, velocity, rec.HotbarSlotIndex, rec.OwnerClientId); // RPC всем клиентам (v1.50: слот/владелец).
        }

        [Rpc(SendTo.NotServer)] public void SpawnThrownPickupClientRpc(string key, string id, string name, int count, Vector3 pos, Vector3 forward, Vector3 velocity, int hotbarSlot = -1, long ownerClientId = -1)
        {
            if (IsServer || _world == null || string.IsNullOrEmpty(id)) return; // Только клиенты.
            _world.ApplyThrownPickupNetwork(key, id, name, count, pos, forward, velocity, hotbarSlot, ownerClientId); // Создаём предмет и запускаем тот же полёт.
        }

        [Rpc(SendTo.NotServer)] public void SpawnDroppedPickupClientRpc(string key, string id, string name, int count, Vector3 pos, Vector3 forward, bool taken, int hotbarSlot = -1, long ownerClientId = -1)
        {
            if (IsServer || _world == null || string.IsNullOrEmpty(id)) return; // Только клиенты.
            _world.ApplyDroppedPickupsNetwork(new[] { new DroppedPickupNet { key = key, id = id, name = name, count = count, pos = pos, forward = forward, taken = taken, hotbarSlot = hotbarSlot, ownerClientId = ownerClientId } }); // Создаём/обновляем по ключу.
        }

        // v0.86/v1.43: резервный запрос подбора выброшенного предмета по ключу (сервер контролирует).
        [Rpc(SendTo.Server)] public void RequestDropTakenServerRpc(string key, RpcParams rpcParams = default)
        {
            ServerHandlePickup(rpcParams.Receive.SenderClientId, -1, key, true); // Совместимость: клиент уже добавил локально.
        }

        // v1.43: осколки кристаллических жил — серверный спавн/приземление рассылаются всем (единая позиция/импульс/фиксация).
        public void BroadcastShardSpawned(string key, Vector3 pos, Quaternion rot, Vector3 scale, Vector3 linVel, Vector3 angVel, int count)
        {
            if (IsServer && !string.IsNullOrEmpty(key)) SpawnShardClientRpc(key, pos, rot, scale, linVel, angVel, count);
        }

        [Rpc(SendTo.NotServer)] public void SpawnShardClientRpc(string key, Vector3 pos, Quaternion rot, Vector3 scale, Vector3 linVel, Vector3 angVel, int count)
        {
            if (IsServer || _world == null || string.IsNullOrEmpty(key)) return; // Только клиенты.
            _world.SpawnRemoteShardFlying(key, pos, rot, scale, linVel, angVel, count); // Создаём летящий осколок.
        }

        public void BroadcastShardLanded(string key, Vector3 pos, int count)
        {
            if (IsServer && !string.IsNullOrEmpty(key)) LandShardClientRpc(key, pos, count);
        }

        [Rpc(SendTo.NotServer)] public void LandShardClientRpc(string key, Vector3 pos, int count)
        {
            if (IsServer || _world == null || string.IsNullOrEmpty(key)) return; // Только клиенты.
            _world.CompleteRemoteShardLanding(key, pos, count); // Фиксируем осколок в серверной точке и регистрируем подбор.
        }

        [Rpc(SendTo.Server)] public void RequestMailboxServerRpc(int index, RpcParams rpcParams = default)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            if (index < 0 || index >= _world.Mailboxes.Count) return; // Неверный индекс.
            _world.MarkMailboxReadNetwork(index); // Почтомат прочитан у всех.
            ApplyMailboxReadClientRpc(index); // Мгновенно обновляем у клиентов.
            _worldTimer = 0f; // Снимок мира.
        }

        public void BroadcastMailboxRead(int index)
        {
            if (IsServer) ApplyMailboxReadClientRpc(index); // Хост прочитал почтомат.
        }

        [Rpc(SendTo.NotServer)] public void ApplyMailboxReadClientRpc(int index)
        {
            if (IsServer || _world == null) return; // Только клиенты.
            _world.MarkMailboxReadNetwork(index); // Помечаем прочитанным у всех.
            _knownRead.Add(index); // v1.43: чтобы старый монитор не дублировал запрос.
        }

        [Rpc(SendTo.Server)] public void RequestCheckpointServerRpc(int index)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            int[] flags = _world.CaptureCheckpointFlags(); // Текущие флаги.
            int next = -1; for (int i = 0; i < flags.Length; i++) if (flags[i] == 0) { next = i; break; } // Следующий по порядку.
            if (index != next) return; // Активируем только следующий (защита от перескока).
            _world.ActivateCheckpointFromNetwork(index); // Штатная активация на хосте (тост + автосохранение чекпоинта).
            ApplyCheckpointClientRpc(index); // v1.43: мгновенно обновляем маяк у всех клиентов.
            _worldTimer = 0f; // Снимок мира.
        }

        public void BroadcastCheckpointActivated(int index)
        {
            if (IsServer) ApplyCheckpointClientRpc(index); // v1.43: хост активировал чекпоинт — сообщаем клиентам сразу.
        }

        [Rpc(SendTo.NotServer)] public void ApplyCheckpointClientRpc(int index)
        {
            if (IsServer || _world == null) return; // Только клиенты.
            _world.ActivateCheckpointFromNetwork(index, true); // Тихая активация (без повторного автосохранения/тоста).
        }

        static int[] MakeFlag(int[] flags, int index)
        {
            int[] copy = new int[flags.Length]; for (int i = 0; i < flags.Length; i++) copy[i] = flags[i]; // Копия.
            if (index >= 0 && index < copy.Length) copy[index] = 1; // Активируем нужный.
            return copy; // Готово.
        }

        [Rpc(SendTo.Server)] public void SubmitVeinHitServerRpc(int veinIndex, float damage, Vector3 hitPoint, Vector3 hitDir, bool bonusYield, string toolId)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            CrystalVein vein = _world.FindVeinByIndex(veinIndex); if (vein == null || vein.Depleted) return; // Жила.
            string tool = toolId ?? ""; // Инструмент.
            float serverDamage = MiningTools.IsHandTool(tool) ? MiningTools.Damage(tool) : Mathf.Clamp(damage, 0f, 10f); // v1.43: урон считает сервер по инструменту.
            bool bonus = MiningTools.IsHandTool(tool) ? MiningTools.BonusYield(tool) : bonusYield; // Бонусный выход — по инструменту.
            vein.ApplyHit(serverDamage, hitPoint, hitDir, bonus, tool); // Авторитетно применяем удар/откол (сервер создаёт осколки и рассылает RPC).
            _worldTimer = 0f; // Снимок мира клиентам.
        }

        [Rpc(SendTo.Server)] public void SubmitDrillServerRpc(string drillJson)
        {
            if (!IsServer || !_bound || _world == null || string.IsNullOrEmpty(drillJson)) return; // Только сервер.
            CrystalDrillNetworkState ds = JsonUtility.FromJson<CrystalDrillNetworkState>(drillJson); // Состояние установки клиента.
            _world.ApplyMiningNetworkState(new MiningNetworkState { veins = null, drills = new[] { ds } }); // Создаём/обновляем удалённую копию у хоста.
            _worldTimer = 0f; // Снимок мира.
        }

        // v1.43: клиент устанавливает мини-буровую — сервер создаёт авторитетную установку (сама симулирует и шлёт состояние).
        [Rpc(SendTo.Server)] public void RequestPlaceDrillServerRpc(int veinIndex, Vector3 playerPos, RpcParams rpcParams = default)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            CrystalVein vein = _world.FindVeinByIndex(veinIndex); if (vein == null || vein.Depleted) return; // Жила.
            _world.SpawnDrillAt(vein, playerPos); // Серверная буровая (IsRemote=false) — бурит и рассылает состояние снимками.
            _worldTimer = 0f; // Снимок мира уйдёт в ближайшем кадре.
        }

        [Rpc(SendTo.Server)] public void SubmitVehicleSystemsServerRpc(string json)
        {
            if (!IsServer || !_bound || _world == null || _world.Van == null || string.IsNullOrEmpty(json)) return; // Только сервер.
            VanRig.VehicleNetworkState st = JsonUtility.FromJson<VanRig.VehicleNetworkState>(json); // Системы броневика от клиента (заряд/тумблеры/сбой/шторки/кнопки/дверь/гудок).
            _world.Van.ApplyVehicleNetworkState(st, false); // v1.74: применяем на хосте без перезаписи заряда (он в BatteryCharge NetworkVariable).
            _lastHostVehJson = json; // Запоминаем.
            ApplyVehicleSystemsClientRpc(json); // Рассылаем всем клиентам.
        }

        [Rpc(SendTo.Server)] public void SubmitVehicleTransformServerRpc(VehicleSyncState state)
        {
            if (!IsServer || !_bound || _world == null || _world.Van == null) return; // Только сервер.
            if (_world.Van.NetworkSyncActive) return; // v1.42: движением кузова управляет NetworkTransform (владелец-водитель), старый снимок не нужен.
            // Если за рулём сам хост — он авторитетен и игнорирует чужие снимки движения.
            bool hostDriving = _world.Player != null && _world.Player.Mode == PlayerMode.Driving && _world.Van.InputEnabled;
            if (hostDriving && state.driverClientId != NetworkManager.LocalClientId) return; // Хост за рулём.
            ApplyVehicleTransformClientRpc(state); // Реле всем (включая хоста-пассажира и остальных клиентов).
        }

        // ——— v1.07: голосовой чат (μ-law 8 бит, 16 кГц моно, 40 мс пакеты = 640 байт): клиент → сервер → остальным; хост слышит клиента, клиенты слышат хоста ———
        [Rpc(SendTo.Server)] public void SubmitVoiceServerRpc(byte[] encoded, int sampleRate, RpcParams rpcParams = default)
        {
            if (!IsServer || encoded == null || encoded.Length == 0 || encoded.Length > CoopVoiceCodec.MaxPacketBytes) return; // Только сервер/корректный пакет.
            ulong sender = rpcParams.Receive.SenderClientId; // Кто говорит.
            CoopPlayerNetwork sp = CoopNetwork.FindProxy(sender); if (sp != null && sp.Voice != null) sp.Voice.PushPcm(encoded, sampleRate); // Хост слышит клиента (3D от его персонажа).
            ApplyVoiceClientRpc(sender, encoded, sampleRate); // Остальные клиенты слышат говорящего.
        }

        [Rpc(SendTo.NotServer)] public void ApplyVoiceClientRpc(ulong senderId, byte[] encoded, int sampleRate)
        {
            if (IsServer || encoded == null || encoded.Length == 0 || encoded.Length > CoopVoiceCodec.MaxPacketBytes) return; // Только клиент/корректный пакет.
            if (senderId == NetworkManager.LocalClientId) return; // Свой голос не проигрываем.
            CoopPlayerNetwork sp = CoopNetwork.FindProxy(senderId); if (sp != null && sp.Voice != null) sp.Voice.PushPcm(encoded, sampleRate); // Голос удалённого игрока в его 3D-источник (группа VoiceChat); работает и в режиме наблюдателя после смерти.
        }

        public void BroadcastVoiceFromHost(byte[] encoded, int sampleRate)
        {
            if (!IsServer || encoded == null || encoded.Length == 0 || encoded.Length > CoopVoiceCodec.MaxPacketBytes) return; // Только хост/корректный пакет.
            ApplyVoiceClientRpc(NetworkManager.LocalClientId, encoded, sampleRate); // Клиентам.
        }

        // v1.60: сигнал конца фразы (StopTalking): клиент → сервер → остальным; хост → клиентам. Слушатели мгновенно чистят буфер.
        [Rpc(SendTo.Server)] public void SubmitVoiceStopServerRpc(RpcParams rpcParams = default)
        {
            if (!IsServer) return; // Только сервер.
            ulong sender = rpcParams.Receive.SenderClientId; // Кто закончил фразу.
            CoopPlayerNetwork sp = CoopNetwork.FindProxy(sender); if (sp != null && sp.Voice != null) sp.Voice.StopTalking(); // Хост слышит клиента — обнуляем его канал.
            ApplyVoiceStopClientRpc(sender); // Остальные клиенты.
        }

        [Rpc(SendTo.NotServer)] public void ApplyVoiceStopClientRpc(ulong senderId)
        {
            if (IsServer || senderId == NetworkManager.LocalClientId) return; // Только клиенты/не свой голос.
            CoopPlayerNetwork sp = CoopNetwork.FindProxy(senderId); if (sp != null && sp.Voice != null) sp.Voice.StopTalking(); // Мгновенная тишина у слушателя.
        }

        public void BroadcastVoiceStopFromHost()
        {
            if (!IsServer) return; // Только хост.
            ApplyVoiceStopClientRpc(NetworkManager.LocalClientId); // Клиентам.
        }

        // ——— v1.72: урон от падения (строго по высоте) — владелец → сервер → NetworkVariable HP + синхронный Ragdoll/смерть всем ———
        // Владелец упавшего персонажа отправляет рассчитанный урон: 4.5–15 м — (h-4.5)*9.5 HP + временный ragdoll; >15 м — 100 HP (смерть).
        [Rpc(SendTo.Server)] public void TakeFallDamageServerRpc(int damage, bool triggerRagdoll, RpcParams rpcParams = default)
        {
            if (!IsServer) return; // Только сервер принимает.
            ulong sender = rpcParams.Receive.SenderClientId; // Владелец упавшего персонажа (OwnerClientId).
            NetworkManager nm = NetworkManager.Singleton; if (nm == null) return;
            int dmg = Mathf.Clamp(damage, 0, 100); // Урон 0..100.
            CoopPlayerNetwork proxy = CoopNetwork.FindProxy(sender); // Сетевой прокси упавшего на сервере/хосте.
            bool fatal = dmg >= 100; // 100 HP = смерть (высота > 15 м).
            if (proxy != null) // Сервер снимает HP через NetworkVariable<float> HealthNet (WritePermission.Server).
            {
                float cur = proxy.HealthNet.Value; float next = fatal ? 0f : Mathf.Max(0f, cur - dmg); proxy.HealthNet.Value = next;
                if (next <= 0f) fatal = true; // HP кончилось — смерть.
            }
            bool hostTarget = sender == nm.LocalClientId; // Упал сам хост/сервер?
            if (hostTarget) // Локальный PlayerRig хоста.
            {
                WorldBootstrap w = CoopNetwork.World != null ? CoopNetwork.World : _world; PlayerRig pl = w != null ? w.Player : null;
                if (pl != null) { pl.ApplyFallImpactLocal(dmg, triggerRagdoll, fatal); if (proxy != null) proxy.ForceSyncOwnerState(); }
            }
            else if (proxy != null) proxy.ApplyRemoteFallImpact(triggerRagdoll, fatal); // Упал клиент: на сервере/хосте синхронно поднимаем/роняем его прокси.
            ApplyFallDamageClientRpc(sender, dmg, triggerRagdoll, fatal); // Всем клиентам: владелец — локально, остальные — ragdoll прокси.
        }

        // Сервер → всем клиентам: применить урон от падения целевому игроку (на его ПК — локально, у остальных — ragdoll/смерть прокси).
        [Rpc(SendTo.NotServer)] public void ApplyFallDamageClientRpc(ulong targetClientId, int damage, bool triggerRagdoll, bool fatal)
        {
            if (IsServer) return; // Только клиенты.
            NetworkManager nm = NetworkManager.Singleton; if (nm == null) return;
            if (nm.LocalClientId == targetClientId) // Это ПК упавшего игрока (владелец).
            {
                CoopPlayerNetwork own = CoopNetwork.FindProxy(targetClientId);
                WorldBootstrap w = CoopNetwork.World != null ? CoopNetwork.World : _world; PlayerRig pl = w != null ? w.Player : null;
                if (pl != null) { pl.ApplyFallImpactLocal(damage, triggerRagdoll, fatal); if (own != null) own.ForceSyncOwnerState(); }
                return;
            }
            CoopPlayerNetwork remote = CoopNetwork.FindProxy(targetClientId); if (remote != null) remote.ApplyRemoteFallImpact(triggerRagdoll, fatal); // Остальные наблюдатели — синхронный ragdoll/смерть.
        }

        // ——— v1.65/v1.71: кооп-реанимация погибшего напарника (как клиента, так и хоста) удержанием E у тела ———
        // Клиент/хост-напарник завершил 3.0 с удержания E и просит сервер воскресить targetClientId (OwnerClientId цели).
        [Rpc(SendTo.Server)] public void RevivePlayerServerRpc(ulong targetClientId, RpcParams rpcParams = default)
        {
            ReviveServerRpc(targetClientId); // Единая серверная точка воскрешения.
        }

        // v1.71: серверное воскрешение — проверка цели, подъём на сервере/хосте, реле всем и ОБЯЗАТЕЛЬНЫЙ точечный ReviveOwnerClientRpc владельцу через ClientRpcParams.
        [Rpc(SendTo.Server)] public void ReviveServerRpc(ulong targetClientId, RpcParams rpcParams = default)
        {
            if (!IsServer) return; // Только сервер принимает запрос.
            if (!IsReviveTargetDead(targetClientId)) return; // Воскрешаем только погибшего участника.
            NetworkManager nm = NetworkManager.Singleton; if (nm == null) return; // Нет сети.
            ulong ownerClientId = targetClientId; // Для player-object владелец = targetClientId (OwnerClientId).
            if (ownerClientId == nm.LocalClientId) // Цель — сам хост/сервер: локальный подъём PlayerRig.
            {
                ReviveLocalOwnerOnThisMachine(ownerClientId);
            }
            else // Цель — клиент: на сервере/хосте поднимаем его удалённый прокси.
            {
                CoopPlayerNetwork srvTarget = CoopNetwork.FindProxy(ownerClientId);
                if (srvTarget != null && srvTarget.TryGetRevivePose(out Vector3 pos, out Quaternion rot))
                {
                    srvTarget.ApplyRemoteRevive(pos, rot);
                    Sfx.PlaySpatial(SfxId.HermeticBeep, pos + Vector3.up, 0.85f, 1.0f, 2f, 30f);
                }
            }
            ReviveClientRpc(ownerClientId); // Остальным участникам (и хосту) — синхронный подъём прокси/локального тела.
            if (ownerClientId != nm.LocalClientId) // v1.71: адресный ClientRpc строго владельцу (OwnerClientId) через ClientRpcParams.
            {
                ClientRpcParams sendToOwner = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new ulong[] { ownerClientId } } };
                ReviveOwnerClientRpc(ownerClientId, sendToOwner);
            }
        }

        // v1.71: таргетированный ClientRpc владельцу воскрешаемого игрока (ClientRpcParams.TargetClientIds = OwnerClientId).
        // Гарантированно исполняется на ПК воскрешаемого Клиента: локальный PlayerRig встаёт, ragdoll выключается, управление разблокируется.
        [ClientRpc] public void ReviveOwnerClientRpc(ulong targetClientId, ClientRpcParams clientRpcParams = default)
        {
            if (IsServer) return; // Только клиент-владелец (хост обрабатывает себя локально в ReviveServerRpc).
            NetworkManager nm = NetworkManager.Singleton; if (nm == null) return;
            if (nm.LocalClientId != targetClientId) return; // Строго адресат — владелец цели.
            ReviveLocalOwnerOnThisMachine(targetClientId); // Локальное воскрешение на ПК Клиента.
            CoopPlayerNetwork ownerProxy = CoopNetwork.FindProxy(targetClientId); // Свой сетевой прокси.
            if (ownerProxy != null) ownerProxy.ForceSyncOwnerState(); // IsDeadNet/IsRagdollNet = false немедленно всем.
        }

        // Проверка на сервере: действительно ли участник targetClientId сейчас мёртв (хост — локальный PlayerRig, клиент — его прокси).
        bool IsReviveTargetDead(ulong targetClientId)
        {
            NetworkManager nm = NetworkManager.Singleton; // Менеджер сети.
            if (nm != null && nm.LocalClientId == targetClientId) { WorldBootstrap w = CoopNetwork.World != null ? CoopNetwork.World : _world; return w != null && w.Player != null && w.Player.IsDead; } // Цель — сам хост/сервер.
            CoopPlayerNetwork p = CoopNetwork.FindProxy(targetClientId); return p != null && p.RemoteDead; // Цель — клиент (его сетевой прокси мёртв).
        }

        // v1.71: локальное воскрешение на машине владельца (хост или клиент) — PlayerRig.ForceReviveFromNetwork + публикация состояния.
        void ReviveLocalOwnerOnThisMachine(ulong ownerClientId)
        {
            NetworkManager nm = NetworkManager.Singleton; if (nm == null || nm.LocalClientId != ownerClientId) return; // Только машина владельца.
            WorldBootstrap w = CoopNetwork.World != null ? CoopNetwork.World : _world; PlayerRig player = w != null ? w.Player : null;
            if (player == null) return; // Мир/игрок ещё не готовы.
            player.ForceReviveFromNetwork(); // v1.71: локальный подъём (кости kinematic, коллайдеры off, Animator/CharacterController on, 1-й вид, наблюдатель/баннер/поражение off, ввод разблокирован).
            CoopPlayerNetwork target = CoopNetwork.FindProxy(ownerClientId); if (target != null) target.ForceSyncOwnerState(); // IsDeadNet/IsRagdollNet=false всем.
        }

        // Синхронное воскрешение: на машине цели поднимается локальный PlayerRig, на всех остальных машинах мгновенно поднимается удалённый прокси, плюс SFX скафандра.
        [Rpc(SendTo.ClientsAndHost)] public void ReviveClientRpc(ulong targetClientId)
        {
            NetworkManager nm = NetworkManager.Singleton; // Менеджер сети.
            CoopPlayerNetwork target = CoopNetwork.FindProxy(targetClientId); // Прокси цели на этой машине.
            bool isLocalTarget = nm != null && nm.LocalClientId == targetClientId; // Этот игрок — владелец цели?
            if (isLocalTarget) // Локальный владелец воскрешает своё тело (идемпотентно с таргетированным ReviveOwnerClientRpc).
            {
                ReviveLocalOwnerOnThisMachine(targetClientId);
                return;
            }
            if (target == null) return; // Прокси цели ещё не заспавнен/уже удалён.
            if (target.TryGetRevivePose(out Vector3 pos, out Quaternion rot)) // Точка подъёма из текущего ragdoll цели на этой машине.
            {
                target.ApplyRemoteRevive(pos, rot); // Мгновенно поднимаем удалённое тело.
                Sfx.PlaySpatial(SfxId.HermeticBeep, pos + Vector3.up, 0.85f, 1.0f, 2f, 30f); // SFX запуска систем скафандра в точке тела.
            }
        }

        // ——— RPC сервер → клиент: снимки состояния ———
        [Rpc(SendTo.ClientsAndHost)] public void ApplyVehicleTransformClientRpc(VehicleSyncState state)
        {
            if (_world == null || _world.Van == null) return; // Нет мира/фургона.
            if (_world.Van.NetworkSyncActive) return; // v1.42: позиция/поворот кузова синхронизируются ClientNetworkTransform.
            bool localDriving = _world.Player != null && _world.Player.Mode == PlayerMode.Driving && _world.Van.InputEnabled; // Локальный водитель — авторитет.
            if (state.driverClientId == NetworkManager.LocalClientId && localDriving) return; // Свой эхо-снимок водителя игнорируем.
            if (IsServer && localDriving) return; // Хост за рулём игнорирует чужие снимки.
            _world.Van.ApplyRemoteVehicleTransform(state.position, state.rotation, state.linearVelocity, state.angularVelocity, state.steerSmooth, state.Parked, state.throttle, state.engineLoad01, state.engineFlags, state.Handbrake, state.HandbrakeThrottle); // Плавная интерполяция/парковка + v0.99: обороты/форсаж + v1.10: ручник и газ на ручнике.
        }

        [Rpc(SendTo.NotServer)] public void ApplyVehicleSystemsClientRpc(string json)
        {
            if (IsServer || _world == null || _world.Van == null || string.IsNullOrEmpty(json)) return; // Только клиент.
            if (json == _lastClientVehJson) return; // Уже такое состояние (не гоняем лишний раз).
            _lastClientVehJson = json; // Запоминаем (эхо своих изменений не отправляем обратно).
            VanRig.VehicleNetworkState st = JsonUtility.FromJson<VanRig.VehicleNetworkState>(json); // Системы.
            _world.Van.ApplyVehicleNetworkState(st, false); // v1.74: шторки/тумблеры/сбои/кнопки/дверь/трап/гудок/форсаж; заряд — только из BatteryCharge NetworkVariable.
        }

        [Rpc(SendTo.NotServer)] public void ApplyWorldClientRpc(string packedJson)
        {
            if (IsServer || _world == null || string.IsNullOrEmpty(packedJson)) return; // Только клиент.
            string json = UnpackWorldSnapshot(packedJson); if (string.IsNullOrEmpty(json)) return; // v1.41: распаковка сжатого снимка мира.
            CoopWorldSnapshot snap = JsonUtility.FromJson<CoopWorldSnapshot>(json); if (snap == null) return; // Снимок.
            if (!string.IsNullOrEmpty(snap.miningJson)) // Жилы/буровые.
            {
                MiningNetworkState mining = JsonUtility.FromJson<MiningNetworkState>(snap.miningJson); // Разбор.
                _world.ApplyMiningNetworkState(mining); // Применяем прочность/стадии/осколки/буровые.
            }
            _world.ApplyCheckpointFlags(snap.checkpoints); // Чекпоинты.
            _world.ApplyMailboxReadFlags(snap.mailboxesRead); // Почтоматы.
            _world.ApplyShardsNetwork(snap.shards); // v1.43: приземлившиеся осколки жил по стабильным ключам.
            _world.ApplyDroppedPickupsNetwork(snap.droppedPickups); // v0.86: создаём/обновляем выброшенные предметы по стабильным ключам (с признаком «подобран»).
            _world.ApplyTakenPickupIndices(snap.takenPickups); // Подобранные обычные предметы (в v1.43 — только статические индексы).
            // Синхронизируем локальные множества, чтобы клиент не отправлял запросы по уже применённым объектам.
            _knownTaken.Clear(); int[] taken = _world.CaptureTakenPickupIndices(); for (int i = 0; i < taken.Length; i++) _knownTaken.Add(taken[i]); // Предметы.
            _knownTakenDropped.Clear(); string[] takenDrops = _world.CaptureTakenDroppedKeys(); for (int i = 0; i < takenDrops.Length; i++) _knownTakenDropped.Add(takenDrops[i]); // Выброшенные предметы.
            _knownRead.Clear(); List<int> read = _world.CaptureReadMailboxIndices(); for (int i = 0; i < read.Count; i++) _knownRead.Add(read[i]); // Почтоматы.
        }

        [Rpc(SendTo.NotServer)] public void ApplyStormClientRpc(string json)
        {
            if (IsServer || _world == null || _world.StormManager == null || string.IsNullOrEmpty(json)) return; // Только клиент.
            LunarStormManager.StormNetworkState st = JsonUtility.FromJson<LunarStormManager.StormNetworkState>(json); // Снимок таймера бури.
            _world.StormManager.ApplyNetworkState(st); // Единый таймер 20-минутной бури у всех игроков.
        }

        // ——— Кадровая логика ———
        void Update()
        {
            if (!_bound || _world == null) return; // Мир не привязан.
            if (NetworkManager == null || !NetworkManager.IsListening) return; // Сеть не активна.
            if (Time.timeScale <= 0f && PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) return; // На паузе сетевые снимки не шлём.
            float dt = Time.unscaledDeltaTime; // Реальное время.
            if (IsServer) UpdateHost(dt); else { UpdateClient(dt); TryApplyPendingLocalVault(); } // Сервер/клиент; v1.12: клиент применяет vault от хоста, как только мир готов.
            UpdateLocalDriverTransform(dt); // Водитель (хост или клиент) шлёт движение кузова.
        }

        void UpdateHost(float dt)
        {
            UpdateIntroHost(); // v1.23: синхронный старт вступления, как только все клиенты готовы.
            if (_world == null) return; // Нет мира.
            // Мир: жилы, буровые, предметы, чекпоинты, почтоматы.
            _worldTimer -= dt; if (_worldTimer <= 0f) { _worldTimer = WorldSyncInterval; string json = BuildWorldJson(); if (json != _lastWorldJson) { _lastWorldJson = json; ApplyWorldClientRpc(PackWorldSnapshot(json)); } }
            // Буря: v1.43 — таймер/фаза/активность/интенсивность публикуются в серверные NetworkVariable (клиенты применяют мгновенно).
            _stormTimer -= dt; if (_stormTimer <= 0f && _world.StormManager != null) { _stormTimer = StormSyncInterval; PublishStormState(_world.StormManager); }
            // Системы броневика: хост — авторитетный владелец, рассылает изменения.
            _vehSysTimer -= dt; if (_vehSysTimer <= 0f && _world.Van != null)
            {
                _vehSysTimer = VehicleSystemsInterval; string json = JsonUtility.ToJson(_world.Van.CaptureVehicleNetworkState()); // Текущие системы.
                if (json != _lastHostVehJson) { _lastHostVehJson = json; ApplyVehicleSystemsClientRpc(json); } // Изменилось — клиентам.
            }
        }

        void UpdateClient(float dt)
        {
            if (!IsServer && !_clientReadySent) { _clientReadySent = true; ClientReadyServerRpc(); } // Сообщаем серверу о готовности мира.
            // Системы броневика: клиент отправляет изменения хосту (шторки/тумблеры/заряд/сбой/кнопки/дверь/гудок).
            _vehSysTimer -= dt; if (_vehSysTimer <= 0f && _world.Van != null)
            {
                _vehSysTimer = VehicleSystemsInterval; string json = JsonUtility.ToJson(_world.Van.CaptureVehicleNetworkState()); // Локальные системы.
                if (json != _lastClientVehJson) { _lastClientVehJson = json; SubmitVehicleSystemsServerRpc(json); } // Отправляем хосту.
            }
            // Действия клиента: чекпоинты, подбор предметов, почтоматы.
            _clientActionTimer -= dt; if (_clientActionTimer > 0f) return; // Периодичность.
            _clientActionTimer = ClientActionInterval; // Следующий тик.
            int[] taken = _world.CaptureTakenPickupIndices(); // Подобранные локально (обычные предметы).
            for (int i = 0; i < taken.Length; i++) if (!_knownTaken.Contains(taken[i])) { _knownTaken.Add(taken[i]); RequestPickupServerRpc(taken[i]); } // Новые — хосту.
            string[] takenDrops = _world.CaptureTakenDroppedKeys(); // v0.86: подобранные локально выброшенные предметы.
            for (int i = 0; i < takenDrops.Length; i++) if (!string.IsNullOrEmpty(takenDrops[i]) && !_knownTakenDropped.Contains(takenDrops[i])) { _knownTakenDropped.Add(takenDrops[i]); RequestDropTakenServerRpc(takenDrops[i]); } // Новые — хосту по ключу.
            List<int> read = _world.CaptureReadMailboxIndices(); // Прочитанные почтоматы.
            for (int i = 0; i < read.Count; i++) if (!_knownRead.Contains(read[i])) { _knownRead.Add(read[i]); RequestMailboxServerRpc(read[i]); } // Новые — хосту.
            _checkpointRequestCooldown -= ClientActionInterval; // Кулдаун запросов чекпоинта.
            if (_checkpointRequestCooldown <= 0f && _world.Player != null) // Пора проверить чекпоинт.
            {
                Vector3 pos = _world.Player.transform.position; // Игрок.
                if (_world.TryGetNearbyNextCheckpoint(pos, 11.5f, out int next)) { _checkpointRequestCooldown = 1f; RequestCheckpointServerRpc(next); } // Рядом — просим хост активировать.
                else if (_world.Van != null && _world.TryGetNearbyNextCheckpoint(_world.Van.transform.position, 11.5f, out next)) { _checkpointRequestCooldown = 1f; RequestCheckpointServerRpc(next); } // Или фургон рядом.
                else _checkpointRequestCooldown = 0.25f; // Проверим чуть позже.
            }
        }

        public void NotifyWorldChanged() { if (IsServer) _worldTimer = 0f; } // v0.86: принудительный внеочередной снимок мира хоста.

        // v1.41: снимок мира может превышать лимит RPC-буфера NGO (64 КБ) — сжимаем GZip+Base64 перед отправкой.
        static string PackWorldSnapshot(string json)
        {
            if (string.IsNullOrEmpty(json)) return "";
            try
            {
                byte[] raw = Encoding.UTF8.GetBytes(json);
                using (MemoryStream ms = new MemoryStream())
                {
                    using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress, true)) gz.Write(raw, 0, raw.Length);
                    return Convert.ToBase64String(ms.ToArray());
                }
            }
            catch { return json; } // Фолбэк: отправим как есть (если сжатие недоступно).
        }

        static string UnpackWorldSnapshot(string packed)
        {
            if (string.IsNullOrEmpty(packed)) return "";
            if (packed[0] == '{') return packed; // Совместимость с несжатым JSON.
            try
            {
                byte[] data = Convert.FromBase64String(packed);
                using (MemoryStream input = new MemoryStream(data))
                using (GZipStream gz = new GZipStream(input, CompressionMode.Decompress))
                using (MemoryStream output = new MemoryStream())
                {
                    gz.CopyTo(output); return Encoding.UTF8.GetString(output.ToArray());
                }
            }
            catch { return ""; }
        }

        string BuildWorldJson()
        {
            CoopWorldSnapshot snap = new CoopWorldSnapshot // Снимок мира.
            {
                takenPickups = _world.CaptureTakenPickupIndices(), // Подобранные предметы.
                checkpoints = _world.CaptureCheckpointFlags(), // Чекпоинты.
                mailboxesRead = _world.CaptureMailboxReadFlags(), // Почтоматы.
                miningJson = JsonUtility.ToJson(_world.CaptureMiningNetworkState()), // Жилы/буровые.
                droppedPickups = _world.CaptureDroppedPickupsNetwork(), // v0.86: выброшенные из инвентаря предметы.
                shards = _world.CaptureShardsNetwork() // v1.43: приземлившиеся осколки жил.
            };
            return JsonUtility.ToJson(snap); // JSON.
        }

        void SendFullSyncToAll()
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            _lastWorldJson = BuildWorldJson(); ApplyWorldClientRpc(PackWorldSnapshot(_lastWorldJson)); // Мир (v1.41: сжатый снимок).
            if (_world.StormManager != null) PublishStormState(_world.StormManager, true); // v1.43: буря — через NetworkVariable. Старый JSON-RPC оставлен только для совместимости.
            if (_world.Van != null) { _lastHostVehJson = JsonUtility.ToJson(_world.Van.CaptureVehicleNetworkState()); ApplyVehicleSystemsClientRpc(_lastHostVehJson); } // Системы броневика.
            _lastStormJson = ""; _lastWorldJson = ""; _lastHostVehJson = _lastHostVehJson ?? ""; // Следующие изменения уйдут по таймеру.
        }

        // Водитель (хост или клиент) отправляет движение кузова; при выходе из-за руля — финальный «припаркован».
        void UpdateLocalDriverTransform(float dt)
        {
            if (_world == null || _world.Player == null || _world.Van == null) return; // Нет мира.
            if (_world.Van.NetworkSyncActive) return; // v1.42: состояние вождения отправляет VanNetworkSync (NetworkVariable + ServerRpc), движение кузова — ClientNetworkTransform.
            bool driving = _world.Player.Mode == PlayerMode.Driving && _world.Van.InputEnabled; // Локальный игрок за рулём.
            if (driving)
            {
                _vehXformTimer -= dt; if (_vehXformTimer > 0f) return; // 20 Гц.
                _vehXformTimer = VehicleTransformInterval; // Следующий тик.
                VehicleSyncState st = BuildLocalVehicleState(false); // Состояние движения.
                if (IsServer) { ApplyVehicleTransformClientRpc(st); _lastHostVehJson = _lastHostVehJson ?? ""; } // Хост-водитель рассылает напрямую.
                else SubmitVehicleTransformServerRpc(st); // Клиент-водитель шлёт серверу.
                _wasLocalDriver = true; // Запоминаем.
            }
            else if (_wasLocalDriver) // Только что вышел из-за руля — финальный снимок.
            {
                _wasLocalDriver = false; _vehXformTimer = 0f; // Сброс.
                VehicleSyncState st = BuildLocalVehicleState(true); // Припаркован.
                if (IsServer) ApplyVehicleTransformClientRpc(st); else SubmitVehicleTransformServerRpc(st); // Рассылка.
            }
        }

        // v1.10: флаги снимка броневика: 1 — припаркован, 2 — водитель есть, 4 — ручник затянут, 8 — газ на затянутом ручнике.
        public static byte BuildVehicleFlags(bool parked, bool handbrakeOn, bool handbrakeThrottle)
        {
            return (byte)((parked ? 1 : 0) | (parked ? 0 : 2) | (handbrakeOn ? 4 : 0) | (handbrakeThrottle ? 8 : 0)); // Битовая маска VehicleSyncState.flags.
        }

        VehicleSyncState BuildLocalVehicleState(bool parked)
        {
            Rigidbody rb = _world.Van.GetComponent<Rigidbody>(); // Физика кузова.
            Vector3 lv = rb != null ? rb.linearVelocity : Vector3.zero; Vector3 av = rb != null ? rb.angularVelocity : Vector3.zero; // Скорости.
            VehicleSyncState st = new VehicleSyncState // Снимок.
            {
                flags = BuildVehicleFlags(parked, _world.Van.HandbrakeOn, _world.Van.HandbrakeThrottleHeld), driverClientId = NetworkManager != null ? NetworkManager.LocalClientId : 0UL, // v1.10: биты 4/8 — ручник затянут / газ на ручнике.
                position = _world.Van.transform.position, rotation = _world.Van.transform.rotation, linearVelocity = lv, angularVelocity = av, steerSmooth = Mathf.Clamp(_world.Van.SteerSmoothNow / VanRig.MaxSteerAngleDegrees, -1f, 1f), // v1.05: руль передаётся нормированным (-1..1), как ожидает ApplyRemoteVehicleTransform.
                throttle = parked ? 0f : _world.Van.EngineThrottleInput, // v0.99: газ водителя для оборотов у всех игроков.
                engineLoad01 = parked ? 0f : _world.Van.EngineAudioLoad01, // v0.99: нагрузка/обороты двигателя (v1.10: включает раскрутку на ручнике).
                engineFlags = (byte)(parked ? 0 : ((_world.Van.EngineRunning || _world.Van.EngineAudioRunning ? 1 : 0) | (_world.Van.BoostActive ? 2 : 0))) // v0.99: работает / форсаж.
            };
            return st; // Готово.
        }
    }
}
