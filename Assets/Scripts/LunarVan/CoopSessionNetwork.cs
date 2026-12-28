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
            // v1.12: живой снимок клиента убираем, но его инвентарь остаётся в _roster (для повторного входа и save_coop.json).
            _clientProfileIds.Remove(clientId); _clientNicknames.Remove(clientId); _clientVaults.Remove(clientId); _restoredClients.Remove(clientId); _clientVaultReady.Remove(clientId);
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
            RestartExpeditionClientRpc(); // Команда клиентам загрузить свежую сцену.
        }

        [Rpc(SendTo.NotServer)] public void RestartExpeditionClientRpc() { if (IsServer) return; CoopNetwork.PrepareClientForExpeditionRestart(); } // Клиент: свежая сцена, сессия та же.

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
            }
            else // Клиент.
            {
                _clientReadySent = false; // Отправим готовность из Update (после завершения спавна).
                TryApplyPendingLocalVault(); // v1.12: если vault от хоста уже пришёл до привязки мира — применяем.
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
            if (!IsServer) return; if (CoopNetwork.World != null) CoopNetwork.World.BeginSummitFinaleHost();
        }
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

        [Rpc(SendTo.Server)] public void RequestPickupServerRpc(int index)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            _world.MarkPickupTakenNetwork(index); // Авторитетно помечаем предмет подобранным.
            _worldTimer = 0f; // Снимок мира уйдёт в ближайшем кадре.
        }

        // v0.86: клиент выбросил предмет из инвентаря — хост авторитетно спавнит его в мире и рассылает снимком всем (Radmin VPN/кооп).
        [Rpc(SendTo.Server)] public void RequestDropPickupServerRpc(string id, string name, int count, Vector3 pos, Vector3 forward)
        {
            if (!IsServer || !_bound || _world == null) return; // Только сервер.
            _world.SpawnDroppedPickupLocal(id, name, count, pos, forward); // Спавним выброшенный предмет на хосте (уникальный ключ уйдёт клиентам в снимке).
            _worldTimer = 0f; // Снимок мира уйдёт в ближайшем кадре.
        }

        // v0.86: клиент подобрал выброшенный предмет — хост авторитетно помечает его подобранным по стабильному ключу.
        [Rpc(SendTo.Server)] public void RequestDropTakenServerRpc(string key)
        {
            if (!IsServer || !_bound || _world == null || string.IsNullOrEmpty(key)) return; // Только сервер.
            _world.MarkDroppedPickupTakenNetwork(key); // Отмечаем у хоста по ключу (индексы _pickups могли разойтись из-за осколков).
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

        // ——— RPC сервер → клиентам: снимки состояния ———
        [Rpc(SendTo.ClientsAndHost)] public void ApplyVehicleTransformClientRpc(VehicleSyncState state)
        {
            if (_world == null || _world.Van == null) return; // Нет мира/фургона.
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
            _world.ApplyDroppedPickupsNetwork(snap.droppedPickups); // v0.86: создаём/обновляем выброшенные предметы по стабильным ключам (с признаком «подобран»).
            _world.ApplyTakenPickupIndices(snap.takenPickups); // Подобранные обычные предметы (выброшенные идут отдельно по ключам).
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

        string BuildWorldJson()
        {
            CoopWorldSnapshot snap = new CoopWorldSnapshot // Снимок мира.
            {
                takenPickups = _world.CaptureTakenPickupIndices(), // Подобранные предметы.
                checkpoints = _world.CaptureCheckpointFlags(), // Чекпоинты.
                mailboxesRead = _world.CaptureMailboxReadFlags(), // Почтоматы.
                miningJson = JsonUtility.ToJson(_world.CaptureMiningNetworkState()), // Жилы/буровые.
                droppedPickups = _world.CaptureDroppedPickupsNetwork() // v0.86: выброшенные из инвентаря предметы.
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
