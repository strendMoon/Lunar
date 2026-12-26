using System;
using System.Collections.Generic;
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
        const float StormSyncInterval = 0.5f; // Период синхронизации таймера бури.
        const float VehicleSystemsInterval = 0.15f; // Период синхронизации систем броневика.
        const float VehicleTransformInterval = 0.05f; // 20 Гц для движения кузова.
        const float ClientActionInterval = 0.25f; // Период проверки действий клиента (чекпоинты/подбор/почтоматы).

        NetworkVariable<bool> _gameStarted = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // Игра началась (для поздних подключений).
        public bool GameStarted => _gameStarted.Value; // Публичное состояние.

        WorldBootstrap _world; // Текущий мир.
        bool _bound; // Мир привязан.
        bool _serverHooked; // Подписаны серверные колбэки.
        bool _clientReadySent; // Клиент сообщил серверу о готовности мира.
        float _worldTimer, _stormTimer, _vehSysTimer, _vehXformTimer, _clientActionTimer; // Таймеры.
        float _checkpointRequestCooldown; // Антиспам запросов чекпоинтов.
        string _lastWorldJson = "", _lastStormJson = "", _lastHostVehJson = "", _lastClientVehJson = ""; // Кэш последних снимков.
        bool _wasLocalDriver; // Локальный игрок только что был за рулём (нужен финальный снимок «припаркован»).
        readonly HashSet<int> _knownTaken = new HashSet<int>(); // Уже известные подобранные предметы (клиент).
        readonly HashSet<int> _knownRead = new HashSet<int>(); // Уже известные прочитанные почтоматы (клиент).

        // ——— Жизненный цикл ———
        public override void OnNetworkSpawn()
        {
            CoopNetwork.NotifySessionAvailable(this); // Регистрируем сессию в статическом менеджере.
            if (IsServer) { _gameStarted.Value = false; HookServerCallbacks(); } // Хост.
            if (CoopNetwork.World != null) BindWorld(CoopNetwork.World); // Мир уже загружен (клиент/хост после сцены).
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
        }

        public void HandleClientDisconnected(ulong clientId) { OnServerClientDisconnected(clientId); } // Вызов из CoopNetwork.

        // Хост начинает экспедицию: помечаем состояние и командуем клиентам загрузить сцену.
        public void MarkGameStarted()
        {
            if (!IsServer) return; // Только сервер.
            _gameStarted.Value = true; // Для поздних подключений.
            StartGameClientRpc(); // Клиенты грузят сцену.
        }

        [Rpc(SendTo.NotServer)] public void StartGameClientRpc() { CoopNetwork.OnGameStartCommand(); } // Команда клиентам.

        // v0.53: хост перезапускает экспедицию для всей комнаты — сбрасывает кэши/прокси и командует клиентам перезагрузить сцену.
        public void RestartExpeditionForAll()
        {
            if (!IsServer) return; // Только сервер.
            _gameStarted.Value = true; // Игра остаётся начатой.
            _lastWorldJson = ""; _lastStormJson = ""; _lastHostVehJson = ""; _lastClientVehJson = ""; // Сброс кэша снимков.
            _worldTimer = _stormTimer = _vehSysTimer = _vehXformTimer = _clientActionTimer = 0f; // Таймеры.
            _knownTaken.Clear(); _knownRead.Clear(); // Известные множества.
            _clientReadySent = false; // Клиенты заново пришлют готовность после загрузки свежего мира.
            List<CoopPlayerNetwork> old = new List<CoopPlayerNetwork>(); foreach (CoopPlayerNetwork p in CoopNetwork.AllProxies) if (p != null) old.Add(p); // Старые сетевые префабы игроков.
            for (int i = 0; i < old.Count; i++) // Убираем старые прокси (после загрузки хоста они будут заспавнены заново).
            {
                CoopPlayerNetwork p = old[i]; if (p == null) continue; // Пропуск.
                NetworkObject no = p.GetComponent<NetworkObject>(); // Сетевой объект.
                if (no != null && no.IsSpawned) { try { no.Despawn(true); } catch { Destroy(p.gameObject); } } else Destroy(p.gameObject); // Despawn/уничтожение.
            }
            CoopNetwork.ClearProxiesForReload(); // Чистим локальный словарь прокси.
            RestartExpeditionClientRpc(); // Команда клиентам загрузить свежую сцену.
        }

        [Rpc(SendTo.NotServer)] public void RestartExpeditionClientRpc() { if (IsServer) return; CoopNetwork.PrepareClientForExpeditionRestart(); } // Клиент: свежая сцена, сессия та же.

        // Привязка мира (вызывается после WorldBootstrap.Start на хосте и клиенте).
        public void BindWorld(WorldBootstrap world)
        {
            if (world == null) return; // Нет мира.
            if (_bound && _world == world) return; // Уже привязан к этому миру.
            _world = world; _bound = true; // Запоминаем.
            _knownTaken.Clear(); _knownRead.Clear(); // Сброс известных множеств.
            _lastWorldJson = ""; _lastStormJson = ""; _lastHostVehJson = ""; _lastClientVehJson = ""; // Сброс кэша.
            if (IsServer) // Хост.
            {
                SpawnProxy(NetworkManager.LocalClientId); // Свой префаб хоста; префабы клиентов появятся по ClientReadyServerRpc (их мир уже загружен).
                SendFullSyncToAll(); // Начальные снимки мира/бури/систем броневика для уже подключённых.
            }
            else // Клиент.
            {
                _clientReadySent = false; // Отправим готовность из Update (после завершения спавна).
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
            no.SpawnWithOwnership(clientId, false); // Спавн с владельцем-клиентом (его префаб).
        }

        // ——— RPC клиента → серверу: запросы действий и готовность ———
        [Rpc(SendTo.Server)] public void ClientReadyServerRpc(RpcParams rpcParams = default)
        {
            if (!IsServer || !_bound) return; // Только сервер с готовым миром.
            ulong sender = rpcParams.Receive.SenderClientId; // Кто прислал готовность.
            SpawnProxy(sender); // Спавним отдельный префаб игрока именно этому клиенту (его сцена уже загружена).
            SendFullSyncToAll(); // Клиент сразу получает актуальное состояние мира/бури/броневика.
        }

        [Rpc(SendTo.Server)] public void RequestPickupServerRpc(int index)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            _world.MarkPickupTakenNetwork(index); // Авторитетно помечаем предмет подобранным.
            _worldTimer = 0f; // Снимок мира уйдёт в ближайшем кадре.
        }

        [Rpc(SendTo.Server)] public void RequestMailboxServerRpc(int index)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            _world.MarkMailboxReadNetwork(index); // Почтомат прочитан у всех.
            _worldTimer = 0f; // Снимок мира.
        }

        [Rpc(SendTo.Server)] public void RequestCheckpointServerRpc(int index)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            int[] flags = _world.CaptureCheckpointFlags(); // Текущие флаги.
            int next = -1; for (int i = 0; i < flags.Length; i++) if (flags[i] == 0) { next = i; break; } // Следующий по порядку.
            if (index != next) return; // Активируем только следующий (защита от перескока).
            _world.ActivateCheckpointFromNetwork(index); // Штатная активация на хосте (тост + автосохранение чекпоинта).
            _worldTimer = 0f; // Снимок мира.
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
            vein.ApplyHit(damage, hitPoint, hitDir, bonusYield, toolId ?? ""); // Авторитетно применяем удар/откол (хост создаёт осколки).
            _worldTimer = 0f; // Снимок мира клиентам.
        }

        [Rpc(SendTo.Server)] public void SubmitDrillServerRpc(string drillJson)
        {
            if (!IsServer || !_bound || _world == null || string.IsNullOrEmpty(drillJson)) return; // Только сервер.
            CrystalDrillNetworkState ds = JsonUtility.FromJson<CrystalDrillNetworkState>(drillJson); // Состояние установки клиента.
            _world.ApplyMiningNetworkState(new MiningNetworkState { veins = null, drills = new[] { ds } }); // Создаём/обновляем удалённую копию у хоста.
            _worldTimer = 0f; // Снимок мира.
        }

        [Rpc(SendTo.Server)] public void SubmitVehicleSystemsServerRpc(string json)
        {
            if (!IsServer || !_bound || _world == null || _world.Van == null || string.IsNullOrEmpty(json)) return; // Только сервер.
            VanRig.VehicleNetworkState st = JsonUtility.FromJson<VanRig.VehicleNetworkState>(json); // Системы броневика от клиента (заряд/тумблеры/сбой/шторки/кнопки/дверь/гудок).
            _world.Van.ApplyVehicleNetworkState(st); // Применяем на хосте.
            _lastHostVehJson = json; // Запоминаем.
            ApplyVehicleSystemsClientRpc(json); // Рассылаем всем клиентам.
        }

        [Rpc(SendTo.Server)] public void SubmitVehicleTransformServerRpc(VehicleSyncState state)
        {
            if (!IsServer || !_bound || _world == null || _world.Van == null) return; // Только сервер.
            // Если за рулём сам хост — он авторитетен и игнорирует чужие снимки движения.
            bool hostDriving = _world.Player != null && _world.Player.Mode == PlayerMode.Driving && _world.Van.InputEnabled;
            if (hostDriving && state.driverClientId != NetworkManager.LocalClientId) return; // Хост за рулём.
            ApplyVehicleTransformClientRpc(state); // Реле всем (включая хоста-пассажира и остальных клиентов).
        }

        // ——— Голосовой чат (PCM 16 кГц): клиент → сервер → остальным; хост слышит клиента, клиенты слышат хоста ———
        [Rpc(SendTo.Server)] public void SubmitVoiceServerRpc(float[] samples, int sampleRate, RpcParams rpcParams = default)
        {
            if (!IsServer || samples == null || samples.Length == 0) return; // Только сервер/непустой пакет.
            ulong sender = rpcParams.Receive.SenderClientId; // Кто говорит.
            CoopPlayerNetwork sp = CoopNetwork.FindProxy(sender); if (sp != null && sp.Voice != null) sp.Voice.PushPcm(samples, sampleRate); // Хост слышит клиента.
            ApplyVoiceClientRpc(sender, samples, sampleRate); // Остальные клиенты слышат говорящего.
        }

        [Rpc(SendTo.NotServer)] public void ApplyVoiceClientRpc(ulong senderId, float[] samples, int sampleRate)
        {
            if (IsServer || samples == null || samples.Length == 0) return; // Только клиент.
            if (senderId == NetworkManager.LocalClientId) return; // Свой голос не проигрываем.
            CoopPlayerNetwork sp = CoopNetwork.FindProxy(senderId); if (sp != null && sp.Voice != null) sp.Voice.PushPcm(samples, sampleRate); // Голос удалённого игрока в его 3D-источник (группа VoiceChat).
        }

        public void BroadcastVoiceFromHost(float[] samples, int sampleRate)
        {
            if (!IsServer || samples == null || samples.Length == 0) return; // Только хост.
            ApplyVoiceClientRpc(NetworkManager.LocalClientId, samples, sampleRate); // Клиентам.
        }

        // ——— RPC сервер → клиентам: снимки состояния ———
        [Rpc(SendTo.ClientsAndHost)] public void ApplyVehicleTransformClientRpc(VehicleSyncState state)
        {
            if (_world == null || _world.Van == null) return; // Нет мира/фургона.
            bool localDriving = _world.Player != null && _world.Player.Mode == PlayerMode.Driving && _world.Van.InputEnabled; // Локальный водитель — авторитет.
            if (state.driverClientId == NetworkManager.LocalClientId && localDriving) return; // Свой эхо-снимок водителя игнорируем.
            if (IsServer && localDriving) return; // Хост за рулём игнорирует чужие снимки.
            _world.Van.ApplyRemoteVehicleTransform(state.position, state.rotation, state.linearVelocity, state.angularVelocity, state.steerSmooth, state.Parked); // Плавная интерполяция/парковка.
        }

        [Rpc(SendTo.NotServer)] public void ApplyVehicleSystemsClientRpc(string json)
        {
            if (IsServer || _world == null || _world.Van == null || string.IsNullOrEmpty(json)) return; // Только клиент.
            if (json == _lastClientVehJson) return; // Уже такое состояние (не гоняем лишний раз).
            _lastClientVehJson = json; // Запоминаем (эхо своих изменений не отправляем обратно).
            VanRig.VehicleNetworkState st = JsonUtility.FromJson<VanRig.VehicleNetworkState>(json); // Системы.
            _world.Van.ApplyVehicleNetworkState(st); // Шторки/тумблеры/заряд/сбои/кнопки/дверь/трап/гудок/форсаж.
        }

        [Rpc(SendTo.NotServer)] public void ApplyWorldClientRpc(string json)
        {
            if (IsServer || _world == null || string.IsNullOrEmpty(json)) return; // Только клиент.
            CoopWorldSnapshot snap = JsonUtility.FromJson<CoopWorldSnapshot>(json); if (snap == null) return; // Снимок.
            if (!string.IsNullOrEmpty(snap.miningJson)) // Жилы/буровые.
            {
                MiningNetworkState mining = JsonUtility.FromJson<MiningNetworkState>(snap.miningJson); // Разбор.
                _world.ApplyMiningNetworkState(mining); // Применяем прочность/стадии/осколки/буровые.
            }
            _world.ApplyCheckpointFlags(snap.checkpoints); // Чекпоинты.
            _world.ApplyMailboxReadFlags(snap.mailboxesRead); // Почтоматы.
            _world.ApplyTakenPickupIndices(snap.takenPickups); // Подобранные предметы.
            // Синхронизируем локальные множества, чтобы клиент не отправлял запросы по уже применённым объектам.
            _knownTaken.Clear(); int[] taken = _world.CaptureTakenPickupIndices(); for (int i = 0; i < taken.Length; i++) _knownTaken.Add(taken[i]); // Предметы.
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
            if (IsServer) UpdateHost(dt); else UpdateClient(dt); // Сервер/клиент.
            UpdateLocalDriverTransform(dt); // Водитель (хост или клиент) шлёт движение кузова.
        }

        void UpdateHost(float dt)
        {
            if (_world == null) return; // Нет мира.
            // Мир: жилы, буровые, предметы, чекпоинты, почтоматы.
            _worldTimer -= dt; if (_worldTimer <= 0f) { _worldTimer = WorldSyncInterval; string json = BuildWorldJson(); if (json != _lastWorldJson) { _lastWorldJson = json; ApplyWorldClientRpc(json); } }
            // Буря: единый таймер (20 минут) и фаза у всех.
            _stormTimer -= dt; if (_stormTimer <= 0f && _world.StormManager != null) { _stormTimer = StormSyncInterval; string json = JsonUtility.ToJson(_world.StormManager.CaptureNetworkState()); if (json != _lastStormJson || true) { _lastStormJson = json; ApplyStormClientRpc(json); } }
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
            int[] taken = _world.CaptureTakenPickupIndices(); // Подобранные локально.
            for (int i = 0; i < taken.Length; i++) if (!_knownTaken.Contains(taken[i])) { _knownTaken.Add(taken[i]); RequestPickupServerRpc(taken[i]); } // Новые — хосту.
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

        string BuildWorldJson()
        {
            CoopWorldSnapshot snap = new CoopWorldSnapshot // Снимок мира.
            {
                takenPickups = _world.CaptureTakenPickupIndices(), // Подобранные предметы.
                checkpoints = _world.CaptureCheckpointFlags(), // Чекпоинты.
                mailboxesRead = _world.CaptureMailboxReadFlags(), // Почтоматы.
                miningJson = JsonUtility.ToJson(_world.CaptureMiningNetworkState()) // Жилы/буровые.
            };
            return JsonUtility.ToJson(snap); // JSON.
        }

        void SendFullSyncToAll()
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            _lastWorldJson = BuildWorldJson(); ApplyWorldClientRpc(_lastWorldJson); // Мир.
            if (_world.StormManager != null) { _lastStormJson = JsonUtility.ToJson(_world.StormManager.CaptureNetworkState()); ApplyStormClientRpc(_lastStormJson); } // Буря.
            if (_world.Van != null) { _lastHostVehJson = JsonUtility.ToJson(_world.Van.CaptureVehicleNetworkState()); ApplyVehicleSystemsClientRpc(_lastHostVehJson); } // Системы броневика.
            _lastStormJson = ""; _lastWorldJson = ""; _lastHostVehJson = _lastHostVehJson ?? ""; // Следующие изменения уйдут по таймеру.
        }

        // Водитель (хост или клиент) отправляет движение кузова; при выходе из-за руля — финальный «припаркован».
        void UpdateLocalDriverTransform(float dt)
        {
            if (_world == null || _world.Player == null || _world.Van == null) return; // Нет мира.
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

        VehicleSyncState BuildLocalVehicleState(bool parked)
        {
            Rigidbody rb = _world.Van.GetComponent<Rigidbody>(); // Физика кузова.
            Vector3 lv = rb != null ? rb.linearVelocity : Vector3.zero; Vector3 av = rb != null ? rb.angularVelocity : Vector3.zero; // Скорости.
            VehicleSyncState st = new VehicleSyncState // Снимок.
            {
                flags = (byte)((parked ? 1 : 0) | (parked ? 0 : 2)), driverClientId = NetworkManager != null ? NetworkManager.LocalClientId : 0UL,
                position = _world.Van.transform.position, rotation = _world.Van.transform.rotation, linearVelocity = lv, angularVelocity = av, steerSmooth = _world.Van.SteerSmoothNow
            };
            return st; // Готово.
        }
    }
}
