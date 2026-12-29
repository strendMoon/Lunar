using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Состояние кооперативного подключения (Radmin VPN / LAN, прямое подключение по IPv4:порт).</summary>
    public enum CoopConnectionState { Offline, Hosting, Connecting, Connected, Error }
    public enum CoopRole { None, Host, Client }

    /// <summary>v0.86: выброшенный игроком предмет для сетевой синхронизации (хост → клиенты).</summary>
    [Serializable]
    public class DroppedPickupNet
    {
        public string key; // v0.86: стабильный ключ выброшенного предмета (не зависит от индекса в _pickups).
        public string id; // Канонический itemId.
        public string name; // Отображаемое название.
        public int count; // Количество в стаке (текущее оставшееся).
        public Vector3 pos; // Мировая точка сброса (X/Z; Y проецируется на рельеф).
        public Vector3 forward; // Ориентация визуала.
        public bool taken; // v0.86: предмет уже подобран кем-то (хост авторитетно сообщает).
        public int hotbarSlot = -1; // v1.50: слот хотбара, из которого выбросил владелец (-1 — не из хотбара).
        public long ownerClientId = -1; // v1.50: clientId владельца, выбросившего предмет (-1 — неизвестен).
    }

    /// <summary>Сериализуемый снимок состояния мира для синхронизации хост → клиенты (жилы, буровые, предметы, чекпоинты, почтоматы).</summary>
    [Serializable]
    public class CoopWorldSnapshot
    {
        public int[] takenPickups; // Индексы подобранных предметов/осколков.
        public int[] checkpoints; // Флаги чекпоинтов (1 — активен).
        public bool[] mailboxesRead; // Прочитанные почтоматы.
        public string miningJson; // MiningNetworkState в JSON (жилы + мини-буровые).
        public DroppedPickupNet[] droppedPickups; // v0.86: выброшенные из инвентаря предметы (порядок = индексы в _pickups).
        public DroppedPickupNet[] shards; // v1.43: приземлившиеся осколки кристаллических жил (стабильный ключ, позиция, количество, подобран).
    }

    /// <summary>
    /// Статический менеджер кооперативного режима поверх Unity Netcode for GameObjects (UnityTransport, порт 7777).
    /// Хост слушает 0.0.0.0 (все интерфейсы, включая Radmin VPN 26.x.x.x), клиенты подключаются по IPv4 хоста.
    /// Одиночная игра не создаёт NetworkManager и работает как раньше.
    /// </summary>
    public static class CoopNetwork
    {
        public const ushort DefaultPort = 7777; // Стандартный порт.
        public const int MaxPlayers = 4; // Хост + 3 клиента (слоты 1–4).
        public const string LastIpPrefKey = "lv_coop_last_ip"; // PlayerPrefs: последний введённый IP хоста.
        public const string SessionPrefabPath = "Prototype/Coop/CoopSession"; // Resources-префаб сетевой сессии.
        public const string PlayerPrefabPath = "Prototype/Coop/CoopPlayer"; // Resources-префаб сетевого игрока.
        public const string VanPrefabPath = "Prototype/Coop/CoopVan"; // v1.42: Resources-префаб сетевого броневика.
        public const string HostDisconnectedNotice = "Соединение разорвано: хост завершил сессию"; // v1.44: текст уведомления клиенту после отключения хоста.
        public static float ConnectTimeoutSeconds = 6f; // Таймаут «сервер не найден».

        public static NetworkManager Manager { get; private set; } // Сетевой менеджер NGO.
        public static UnityTransport Transport { get; private set; } // UnityTransport (UDP, IPv4, 0.0.0.0).
        public static CoopSessionNetwork Session { get; internal set; } // Сетевая сессия (спавнится хостом, DontDestroyOnLoad).
        public static VanNetworkSync VanSync { get; internal set; } // v1.42: сетевой броневик сессии (NetworkObject + NetworkTransform + NetworkVariables).
        public static WorldBootstrap World { get; internal set; } // Текущий мир (после загрузки сцены).
        public static CoopConnectionState State { get; private set; } = CoopConnectionState.Offline; // Состояние подключения.
        public static CoopRole Role { get; private set; } = CoopRole.None; // Роль: хост/клиент/нет.
        public static ushort Port { get; private set; } = DefaultPort; // Порт комнаты.
        public static string HostIp { get; private set; } = "127.0.0.1"; // IPv4 хоста (приоритетно Radmin VPN 26.x.x.x).
        public static string JoinAddress { get; private set; } = ""; // Адрес, к которому подключается клиент.
        public static string LastError { get; private set; } = ""; // Текст последней ошибки.
        public static string LastCopiedText { get; private set; } = ""; // Последний скопированный в буфер текст (для тестов).
        public static float StateChangedRealtime { get; private set; } // Время последнего изменения состояния.
        public static event Action StateChanged; // Подписка UI/тестов на смену состояния.
        public static string HostAddressText => $"{HostIp}:{Port}"; // Готовая строка «IP:порт».

        static GameObject _runtimeGo; // DontDestroyOnLoad-объект с NetworkManager/транспортом/раннером.
        static GameObject _sessionTemplate; // Шаблон сессии (неактивный), зарегистрированный как NetworkPrefab.
        static GameObject _playerTemplate; // Шаблон игрока (неактивный), зарегистрированный как NetworkPrefab.
        static GameObject _vanTemplate; // v1.42: шаблон сетевого броневика (NetworkObject + ClientNetworkTransform + VanNetworkSync).
        static bool _callbacksHooked; // Подписаны ли колбэки менеджера.
        static bool _shuttingDown; // Идёт штатное завершение — не показывать ошибку.
        static float _connectStartedAt; // Время начала подключения (unscaled).
        static bool _worldBound; // Был ли уже привязан мир к сессии.
        static bool _sceneHookHooked; // v1.41: подписан ли хук загрузки сцен (сброс привязки мира при сетевой перезагрузке).
        static string _pendingNetworkScene = ""; // v1.41: отложенная сетевая загрузка сцены (если предыдущий scene event ещё не завершён).
        static bool _pendingReturnToMainMenu; // v1.44: клиент потерял хоста — на следующем кадре остановить сеть и перейти в MainMenu.
        static int _returnToMainMenuFrame; // v1.44: кадр, с которого можно безопасно вызвать Shutdown/LoadScene.
        static bool _handlingHostLoss; // v1.44: защита от повторного входа в обработчик обрыва связи.
        public static string PendingMainMenuNotice { get; private set; } = ""; // v1.44: отложенное уведомление для окна в главном меню.
        static readonly Dictionary<ulong, CoopPlayerNetwork> _proxies = new Dictionary<ulong, CoopPlayerNetwork>(); // Сетевые префабы игроков (clientId → компонент) на этой машине.

        public static bool IsCoopActive => Role != CoopRole.None && State != CoopConnectionState.Offline && State != CoopConnectionState.Error; // Активна ли кооп-сессия.
        public static bool IsHost => Role == CoopRole.Host && (State == CoopConnectionState.Hosting || State == CoopConnectionState.Connected); // Хост.
        public static bool IsConnectedClient => Role == CoopRole.Client && State == CoopConnectionState.Connected; // Подключённый клиент.
        public static long LocalOwnerId => Manager != null && Manager.IsListening ? (long)Manager.LocalClientId : 0L; // v1.50: id владельца для возврата предмета в слот (0 — хост/соло).
        public static int ConnectedPlayerCount { get { try { return Manager != null && Manager.IsListening ? Manager.ConnectedClientsIds.Count : 0; } catch { return 0; } } } // Игроков в комнате.
        public static GameObject PlayerPrefab => _playerTemplate; // Шаблон для спавна игроков.

        // Находит локальный IPv4 для Radmin VPN: приоритетно интерфейс с адресом 26.x.x.x, иначе активный локальный IPv4.
        public static string GetLocalRadminIPv4()
        {
            string fallback = ""; // Запасной активный локальный IPv4.
            string preferred = ""; // Адрес Radmin VPN 26.x.x.x.
            try // Сетевые интерфейсы могут быть недоступны в песочнице — не падаем.
            {
                NetworkInterface[] ifaces = NetworkInterface.GetAllNetworkInterfaces(); // Все интерфейсы.
                for (int i = 0; i < ifaces.Length; i++) // По интерфейсам.
                {
                    NetworkInterface ni = ifaces[i]; if (ni == null) continue; // Пропуск.
                    if (ni.OperationalStatus != OperationalStatus.Up) continue; // Только активные.
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue; // Без loopback/туннелей.
                    UnicastIPAddressInformationCollection ips = ni.GetIPProperties().UnicastAddresses; // Адреса.
                    for (int k = 0; k < ips.Count; k++) // По адресам.
                    {
                        UnicastIPAddressInformation ua = ips[k]; if (ua == null || ua.Address == null) continue; // Пропуск.
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue; // Только IPv4.
                        string ip = ua.Address.ToString(); // Строка.
                        if (IPAddress.IsLoopback(ua.Address)) continue; // Loopback пропускаем.
                        if (ip.StartsWith("169.254.")) continue; // Link-local пропускаем.
                        if (ip.StartsWith("26.")) preferred = ip; // Radmin VPN (подсеть 26.x.x.x) — высший приоритет.
                        else if (fallback.Length == 0 && (ip.StartsWith("192.168.") || ip.StartsWith("10.") || ip.StartsWith("172.") || !ip.StartsWith("127."))) fallback = ip; // Активный локальный IPv4.
                    }
                }
            }
            catch { /* Нет доступа к интерфейсам — вернём 127.0.0.1. */ }
            if (!string.IsNullOrEmpty(preferred)) return preferred; // Radmin VPN найден.
            if (!string.IsNullOrEmpty(fallback)) return fallback; // Обычный LAN/Wi-Fi IPv4.
            return "127.0.0.1"; // Локальная заглушка (только этот же ПК).
        }

        // Разбирает адрес «IP» или «IP:порт» (порт по умолчанию 7777). Возвращает false при некорректном IPv4.
        public static bool ParseAddress(string input, out string ip, out ushort port)
        {
            ip = ""; port = DefaultPort; // По умолчанию.
            if (string.IsNullOrWhiteSpace(input)) return false; // Пусто.
            string s = input.Trim(); // Обрезаем пробелы.
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7); // Удобство вставки из браузера.
            int colon = s.LastIndexOf(':'); // Порт через двоеточие.
            if (colon > 0 && s.IndexOf(':') == colon) // Одно двоеточие — IPv4:порт.
            {
                string portStr = s.Substring(colon + 1); s = s.Substring(0, colon); // Разделяем.
                if (!ushort.TryParse(portStr, out port) || port == 0) return false; // Некорректный порт.
            }
            ip = s.Trim(); // IP.
            if (!IPAddress.TryParse(ip, out IPAddress addr) || addr.AddressFamily != AddressFamily.InterNetwork) return false; // Только IPv4.
            return true; // Успех.
        }

        // Сохраняет последний введённый IP в PlayerPrefs.
        public static void SaveLastAddress(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return; // Пустое не сохраняем.
            try { PlayerPrefs.SetString(LastIpPrefKey, input.Trim()); PlayerPrefs.Save(); } catch { /* PlayerPrefs может быть недоступен в тестах. */ }
        }

        // Последний сохранённый IP хоста (или пустая строка).
        public static string LoadLastAddress()
        {
            try { return PlayerPrefs.GetString(LastIpPrefKey, ""); } catch { return ""; }
        }

        // Копирует адрес хоста «IP:порт» в системный буфер обмена.
        public static string CopyHostAddress()
        {
            string text = HostAddressText; // Что копируем.
            try { GUIUtility.systemCopyBuffer = text; } catch { /* Буфер недоступен в headless-режиме. */ }
            LastCopiedText = text; // Запоминаем для тестов/UI.
            return text; // Готово.
        }

        static void SetState(CoopConnectionState s, string error = null)
        {
            State = s; LastError = error ?? ""; StateChangedRealtime = Time.unscaledTime; // Обновляем.
            if (s == CoopConnectionState.Connecting) _connectStartedAt = Time.unscaledTime; // Старт таймера.
            try { StateChanged?.Invoke(); } catch (Exception e) { Debug.LogWarning("[CoopNetwork] StateChanged handler error: " + e.Message); } // Уведомляем UI.
        }

        // Создаёт (один раз) постоянный NetworkManager с UnityTransport и регистрирует сетевые префабы.
        static bool EnsureManager()
        {
            if (Manager != null) return true; // Уже создан.
            _runtimeGo = new GameObject("CoopNetworkRuntime"); _runtimeGo.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(_runtimeGo); // Создаём неактивным, чтобы настроить NetworkConfig до Awake NGO.
            Manager = _runtimeGo.AddComponent<NetworkManager>(); // Менеджер NGO.
            Manager.NetworkConfig = new NetworkConfig(); // Конфигурация (в runtime-созданном менеджере сериализованное поле пустое).
            Transport = _runtimeGo.AddComponent<UnityTransport>(); // Транспорт UnityTransport (UDP).
            Transport.MaxPayloadSize = 64 * 1024; // Крупные снимки мира/экипировки (по умолчанию 6 КБ).
            Transport.MaxPacketQueueSize = 512; // Очередь пакетов под нагрузкой.
            Manager.NetworkConfig.NetworkTransport = Transport; // Привязываем транспорт.
            Manager.NetworkConfig.EnableSceneManagement = true; // v1.41: сетевая загрузка сцен через NetworkManager.SceneManager.LoadScene (перезапуск коопа синхронно у всех).
            Manager.NetworkConfig.ConnectionApproval = false; // Прямое подключение по IP (Radmin VPN), без ручного подтверждения.
            Manager.NetworkConfig.ClientConnectionBufferTimeout = 10; // Таймаут буфера подключения.
            Manager.NetworkConfig.TickRate = 60; // v1.73: частота сетевых тиков 60 Гц (мин. 45) — быстрый отклик в коопе.
            // Регистрируем префабы сессии и игрока (ассеты из Resources, собранные CoopAssetSetup с GlobalObjectIdHash).
            GameObject sessionPrefab = Resources.Load<GameObject>(SessionPrefabPath); // Префаб сессии.
            GameObject playerPrefab = Resources.Load<GameObject>(PlayerPrefabPath); // Префаб игрока.
            GameObject vanPrefab = Resources.Load<GameObject>(VanPrefabPath); // v1.42: префаб сетевого броневика.
            if (sessionPrefab == null || playerPrefab == null || vanPrefab == null) // Ассеты ещё не собраны.
            {
                Debug.LogError("[CoopNetwork] Не найдены сетевые префабы в Resources/Prototype/Coop — выполните Lunar Board → Пересобрать ассеты (CoopAssetSetup).");
                LastError = "Сетевые ассеты не собраны (Prototype/Coop)"; // Понятная ошибка.
                UnityEngine.Object.Destroy(_runtimeGo); _runtimeGo = null; Manager = null; Transport = null; // Откат.
                return false; // Не готово.
            }
            _sessionTemplate = sessionPrefab; _playerTemplate = playerPrefab; _vanTemplate = vanPrefab; // Активные prefab-ассеты (NGO инстанциирует их на клиентах — объект должен быть активным).
            Manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = sessionPrefab }); // Регистрируем сессию.
            Manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = playerPrefab }); // Регистрируем игрока.
            Manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = vanPrefab }); // Регистрируем броневик.
            if (!_callbacksHooked) // Колбэки подключения.
            {
                _callbacksHooked = true; // Флаг.
                Manager.OnClientConnectedCallback += OnClientConnected; // Клиент подключился.
                Manager.OnClientDisconnectCallback += OnClientDisconnected; // Клиент отключился.
                Manager.OnTransportFailure += OnTransportFailure; // Ошибка транспорта.
                Manager.OnClientStopped += OnClientStopped; // Клиент остановлен.
            }
            if (!_sceneHookHooked) { _sceneHookHooked = true; UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnUnitySceneLoaded; } // v1.41: сброс привязки мира при загрузке новой игровой сцены.
            _runtimeGo.AddComponent<CoopNetworkRunner>(); // Update-раннер (таймаут подключения, HUD).
            _runtimeGo.SetActive(true); // Активируем: Awake/OnEnable NetworkManager с готовым конфигом.
            return true; // Готово.
        }

        // Запуск хоста: локальный сервер + клиент на всех интерфейсах (0.0.0.0) с портом 7777.
        public static bool StartHost(ushort port = DefaultPort)
        {
            if (!EnsureManager()) return false; // Нет префабов/менеджера.
            if (Manager.IsListening) ShutdownInternal(false); // Закрываем прошлую сессию.
            _shuttingDown = false; // Разрешаем обработку событий.
            Port = port == 0 ? DefaultPort : port; // Порт.
            Manager.NetworkConfig.EnableSceneManagement = true; // v1.41: сцены грузятся через NGO SceneManager (единый перезапуск коопа).
            Transport.SetConnectionData("127.0.0.1", Port, "0.0.0.0"); // Слушаем все интерфейсы (Radmin VPN 26.x.x.x, LAN, Wi-Fi), локальный клиент — 127.0.0.1.
            bool ok = Manager.StartHost(); // StartHost(): сервер + локальный клиент.
            if (!ok) { LastError = "Не удалось запустить сервер (порт " + Port + " занят?)"; SetState(CoopConnectionState.Error, LastError); return false; } // Ошибка.
            Role = CoopRole.Host; HostIp = GetLocalRadminIPv4(); JoinAddress = HostIp; _worldBound = false; // Данные хоста.
            SetState(CoopConnectionState.Hosting); // Лобби хоста.
            SpawnSessionOnHost(); // Спавним сетевую сессию (DontDestroyOnLoad).
            Debug.Log($"[CoopNetwork] Host started: {HostAddressText} (listen 0.0.0.0:{Port}, detected {HostIp})"); // Лог.
            return Session != null; // Успех, если сессия создана.
        }

        // Запуск клиента: прямое подключение к IPv4:порт хоста (Radmin VPN).
        public static bool StartClient(string inputAddress, ushort explicitPort = 0)
        {
            if (!EnsureManager()) return false; // Нет префабов/менеджера.
            string ip; ushort parsedPort; // Разбор строки.
            if (!ParseAddress(inputAddress, out ip, out parsedPort)) { LastError = "Ошибка: неверный IP-адрес или порт"; SetState(CoopConnectionState.Error, LastError); return false; } // Некорректный ввод.
            if (explicitPort != 0) parsedPort = explicitPort; // Явный порт (для тестов/отладки).
            if (Manager.IsListening) ShutdownInternal(false); // Закрываем прошлую попытку.
            _shuttingDown = false; // Разрешаем события.
            Port = parsedPort; JoinAddress = ip; HostIp = ip; // Адрес хоста.
            SaveLastAddress(inputAddress); // Автосохранение последнего IP.
            Manager.NetworkConfig.EnableSceneManagement = true; // v1.41: клиент принимает сетевую загрузку сцены от хоста через NGO SceneManager.
            Transport.SetConnectionData(ip, Port, "0.0.0.0"); // Подключение к хосту по IPv4; слушаем локально любой интерфейс.
            Role = CoopRole.Client; _worldBound = false; // Роль.
            SetState(CoopConnectionState.Connecting, "Подключение..."); // Статус «Подключение...».
            bool ok = Manager.StartClient(); // StartClient().
            if (!ok) { Role = CoopRole.None; LastError = "Ошибка: не удалось начать подключение"; SetState(CoopConnectionState.Error, LastError); return false; } // Ошибка запуска.
            Debug.Log($"[CoopNetwork] Client connecting to {ip}:{Port}..."); // Лог.
            return true; // Попытка запущена.
        }

        static void OnClientConnected(ulong clientId)
        {
            if (Role != CoopRole.Client || Manager == null) return; // Только клиент.
            if (clientId != Manager.LocalClientId) return; // Событие своего подключения.
            if (State == CoopConnectionState.Connecting) SetState(CoopConnectionState.Connected); // Подключение успешно.
            Debug.Log("[CoopNetwork] Connected to host as clientId=" + clientId); // Лог.
            if (Session != null && Session.GameStarted && Manager != null && !Manager.NetworkConfig.EnableSceneManagement) OnGameStartCommand(); // Фолбэк без сетевого менеджера сцен.
        }

        static void OnClientDisconnected(ulong clientId)
        {
            if (_shuttingDown || Manager == null) return; // Штатное закрытие.
            if (Role == CoopRole.Client && clientId == Manager.LocalClientId) // Нас отключило.
            {
                if (State == CoopConnectionState.Connecting) // Не успели подключиться (ошибка в окне подключения, без редиректа).
                {
                    Role = CoopRole.None; Session = null; World = null; _worldBound = false; // Сброс.
                    DestroyVanObject(); // v1.42: убираем постоянный сетевой броневик при неудачном подключении.
                    SetState(CoopConnectionState.Error, "Ошибка: сервер не найден"); // Понятная ошибка.
                    Debug.LogWarning("[CoopNetwork] Client connection failed: server not found"); // Лог.
                    return; // Остаёмся в меню/окне подключения.
                }
                HandleHostConnectionLost(HostDisconnectedNotice); // v1.44: хост закрыл лобби/вышел/оборвалась связь → автоматически в главное меню с уведомлением.
                return; // Готово.
            }
            else if (Role == CoopRole.Host && Manager != null && Manager.IsServer) // Хост: клиент ушёл.
            {
                if (Session != null) Session.HandleClientDisconnected(clientId); // Убираем прокси игрока.
            }
        }

        // v1.44: единая обработка потери хоста подключённым клиентом (OnClientDisconnectCallback / OnClientStopped / OnTransportFailure).
        // Немедленно сбрасывает локальное состояние/курсор/время и планирует остановку сети + переход в MainMenu на следующем кадре.
        internal static void HandleHostConnectionLost(string notice = null)
        {
            if (_handlingHostLoss) return; // Уже обрабатываем (несколько колбэков подряд).
            if (Role != CoopRole.Client && Session == null && World == null) return; // Не клиент и не в сессии (например, хост/соло/повторный колбэк после сброса).
            _handlingHostLoss = true; // Защита от рекурсии.
            string message = string.IsNullOrEmpty(notice) ? HostDisconnectedNotice : notice; // Текст уведомления.
            Debug.LogWarning("[CoopNetwork] Host connection lost on client: " + message); // Лог.
            Role = CoopRole.None; Session = null; World = null; _worldBound = false; _pendingNetworkScene = ""; // Клиент больше не в сети.
            PendingMainMenuNotice = message; // Уведомление покажем в главном меню после перехода.
            LastError = message; // Для диагностики/логов.
            _pendingReturnToMainMenu = true; _returnToMainMenuFrame = Time.frameCount + 1; // Остановка сети и LoadScene("MainMenu") на следующем кадре (безопасно вне колбэка NGO).
            SetState(CoopConnectionState.Offline); // Состояние «не в сети» (без ошибки в лобби).
            LastError = message; // Для диагностики/логов.
            Time.timeScale = 1f; AudioListener.pause = false; // Снимаем возможную паузу времени/звука.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Освобождаем курсор мыши.
            _handlingHostLoss = false; // Разрешаем повторную обработку после сброса (повторные колбэки уже увидят Role=None и выйдут).
        }

        // v1.44: фактическая остановка клиентской сети и освобождение ресурсов перед переходом в главное меню (вызывается из TickRuntime).
        static void StopClientAndReturnToMainMenu()
        {
            Time.timeScale = 1f; AudioListener.pause = false; // Гарантированно снимаем паузу.
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Курсор виден.
            _shuttingDown = true; // Колбэки от Shutdown не считаем новой ошибкой.
            try { if (Manager != null && (Manager.IsListening || Manager.IsConnectedClient)) Manager.Shutdown(); } catch { /* Игнорируем при аварийном выходе. */ } // Останавливаем сетевое подключение (Shutdown).
            _shuttingDown = false; // Снова разрешаем обработку событий для будущих сессий.
            DestroySessionObject(); DestroyVanObject(); ClearProxies(); // Убираем сетевую сессию, броневик и прокси.
            Role = CoopRole.None; Session = null; World = null; _worldBound = false; _pendingNetworkScene = ""; // Чистое оффлайн-состояние.
            if (State != CoopConnectionState.Offline) SetState(CoopConnectionState.Offline); // Offline.
            Debug.Log("[CoopNetwork] Client shutdown complete → loading MainMenu"); // Лог.
            SceneManager.LoadScene("MainMenu"); // Автоматический переход в сцену Главного меню.
        }

        // v1.44: забирает отложенное уведомление для показа в главном меню (MainMenuController.Awake).
        public static string ConsumeMainMenuNotice()
        {
            string notice = PendingMainMenuNotice ?? ""; // Текст.
            PendingMainMenuNotice = ""; // Одноразово.
            return notice; // Готово.
        }

        // v1.44: ручная установка уведомления (для тестов/внешних сценариев).
        public static void SetMainMenuNotice(string notice) { PendingMainMenuNotice = notice ?? ""; }

        static void OnTransportFailure()
        {
            if (_shuttingDown || Role != CoopRole.Client) return; // Только клиент.
            if (State == CoopConnectionState.Connecting) // Ошибка на этапе подключения.
            {
                Role = CoopRole.None; Session = null; World = null; // Сброс.
                DestroyVanObject(); // v1.42: убираем постоянный сетевой броневик при сбое транспорта.
                SetState(CoopConnectionState.Error, "Ошибка: сервер не найден"); // Транспорт не смог подключиться.
                Debug.LogWarning("[CoopNetwork] Transport failure while connecting"); // Лог.
                return; // Остаёмся в окне подключения.
            }
            HandleHostConnectionLost(HostDisconnectedNotice); // v1.44: обрыв соединения у подключённого клиента → в главное меню с уведомлением.
        }

        static void OnClientStopped(bool wasHost)
        {
            if (_shuttingDown) return; // Штатное завершение.
            if (Role == CoopRole.Client && State == CoopConnectionState.Connecting) // Не подключились.
            {
                Role = CoopRole.None; Session = null; World = null; // Сброс.
                DestroyVanObject(); // v1.42: убираем постоянный сетевой броневик.
                SetState(CoopConnectionState.Error, "Ошибка: сервер не найден"); // Ошибка.
                return; // Остаёмся в окне подключения.
            }
            if (!wasHost && Role == CoopRole.Client) HandleHostConnectionLost(HostDisconnectedNotice); // v1.44: OnStopClient после обрыва/закрытия хоста → в главное меню.
        }

        // Отмена подключения / сброс ошибки из UI.
        public static void CancelConnect()
        {
            _pendingReturnToMainMenu = false; // v1.44: отмена ручная — редирект не нужен.
            if (Manager != null && Manager.IsListening) Manager.Shutdown(); // Останавливаем клиент/хост.
            DestroySessionObject(); DestroyVanObject(); ClearProxies(); // Уничтожаем сессию, броневик и префабы.
            Role = CoopRole.None; World = null; _worldBound = false; LastError = ""; // Сброс.
            SetState(CoopConnectionState.Offline); // Idle.
        }

        // Полное завершение кооп-режима (выход в главное меню/закрытие игры).
        public static void Shutdown()
        {
            _pendingReturnToMainMenu = false; PendingMainMenuNotice = ""; // v1.44: штатный выход не показывает уведомление об обрыве.
            if (Manager != null && Manager.IsListening) ShutdownInternal(true); // Останавливаем сеть.
            DestroySessionObject(); DestroyVanObject(); ClearProxies(); // Уничтожаем сессию, броневик и префабы.
            Role = CoopRole.None; Session = null; World = null; _worldBound = false; LastError = ""; JoinAddress = ""; // Сброс.
            SetState(CoopConnectionState.Offline); // Offline.
        }

        static void ShutdownInternal(bool notify)
        {
            _shuttingDown = true; // Не реагируем на колбэки отключения как на ошибку.
            try { if (Manager != null && Manager.IsListening) Manager.Shutdown(); } catch { /* Игнорируем при выходе. */ }
            DestroyVanObject(); // v1.42: убираем DontDestroyOnLoad-броневик прошлой сессии.
            _shuttingDown = false; // Снова разрешаем.
        }

        // v1.42: атомарное уничтожение сетевого броневика (DontDestroyOnLoad) при закрытии/смене сессии.
        static void DestroyVanObject()
        {
            VanNetworkSync v = VanSync; VanSync = null; // Сброс ссылки.
            if (v != null && v.gameObject != null) UnityEngine.Object.Destroy(v.gameObject); // Уничтожаем корень (и его визуал).
        }

        static void DestroySessionObject()
        {
            CoopSessionNetwork s = Session; Session = null; // Сброс ссылки.
            if (s != null && s.gameObject != null) UnityEngine.Object.Destroy(s.gameObject); // Уничтожаем объект сессии.
        }

        // Спавнит сессию на хосте (после StartHost); объект живёт между сценами.
        static void SpawnSessionOnHost()
        {
            if (Manager == null || !Manager.IsServer || _sessionTemplate == null) return; // Не готово.
            GameObject go = UnityEngine.Object.Instantiate(_sessionTemplate); go.name = "CoopSession"; go.SetActive(true); // Экземпляр.
            UnityEngine.Object.DontDestroyOnLoad(go); // Переживает загрузку сцены игры.
            NetworkObject no = go.GetComponent<NetworkObject>(); // Сетевой объект.
            if (no == null) { Debug.LogError("[CoopNetwork] На префабе CoopSession нет NetworkObject"); UnityEngine.Object.Destroy(go); return; } // Ошибка.
            no.Spawn(); // Спавним от сервера.
        }

        // v1.42: спавнит сетевой корень броневика (NetworkObject + ClientNetworkTransform + VanNetworkSync) до загрузки игровой сцены.
        // Клиенты получают CoopVan как NetworkPrefab (DontDestroyOnLoad) и собирают на нём локальный VanRig в WorldBootstrap.
        internal static bool EnsureNetworkVanSpawned()
        {
            if (Manager == null || !Manager.IsServer || !Manager.IsListening) return false; // Только сервер в активной сессии.
            if (VanSync != null) return true; // Уже заспавнен (переживает перезапуск экспедиции).
            if (_vanTemplate == null) return false; // Нет шаблона.
            GameObject go = UnityEngine.Object.Instantiate(_vanTemplate); go.name = "LunarHauler"; go.SetActive(true); // Экземпляр.
            UnityEngine.Object.DontDestroyOnLoad(go); // Переживает загрузку сцены.
            NetworkObject no = go.GetComponent<NetworkObject>(); // Сетевой объект.
            if (no == null) { Debug.LogError("[CoopNetwork] На префабе CoopVan нет NetworkObject"); UnityEngine.Object.Destroy(go); return false; } // Ошибка.
            no.Spawn(); // Владелец по умолчанию — сервер (0).
            return VanSync != null; // Успех, если OnNetworkSpawn зарегистрировал компонент.
        }

        internal static void NotifyVanAvailable(VanNetworkSync van)
        {
            if (van == null || van == VanSync) return; // Защита.
            VanSync = van; // Запоминаем текущий сетевой броневик.
            Debug.Log("[CoopNetwork] Network van available: owner=" + (van.IsOwner ? "local" : "remote") + ", server=" + van.IsServer); // Лог.
        }

        internal static void NotifyVanGone(VanNetworkSync van)
        {
            if (van != null && VanSync == van) VanSync = null; // Сброс ссылки.
        }

        // Вызывается из WorldBootstrap.Start после постройки мира: привязывает мир к активной кооп-сессии.
        public static void BindWorld(WorldBootstrap world)
        {
            World = world; // Запоминаем.
            if (world == null) return; // Нет мира.
            bool client = Role == CoopRole.Client; // Клиент?
            world.IsCoopClient = client; // Клиент не активирует чекпоинты сам.
            if (world.AutoSave != null) world.AutoSave.SetHostAuthority(!client); // Автосохранение (каждые 15 минут) — только хост.
            if (Session != null && !_worldBound) { _worldBound = true; Session.BindWorld(world); } // Привязываем сессию (если уже есть).
            if (client && Session != null && Session.GameStarted && Manager != null && !Manager.NetworkConfig.EnableSceneManagement && SceneManager.GetActiveScene().name != "LunarVan_Prototype") OnGameStartCommand(); // Фолбэк позднего входа без NetworkSceneManager.
            Debug.Log($"[CoopNetwork] World bound: role={Role}, isClient={client}, autoSaveHost={!client}"); // Лог.
        }

        // Вызывается из CoopSessionNetwork.OnNetworkSpawn (клиент мог получить сессию раньше мира или позже).
        internal static void NotifySessionAvailable(CoopSessionNetwork session)
        {
            Session = session; // Ссылка.
            if (World != null && !_worldBound) { _worldBound = true; session.BindWorld(World); } // Если мир уже построен — привязываем.
        }

        internal static void NotifySessionGone(CoopSessionNetwork session)
        {
            if (Session == session) { Session = null; _worldBound = false; } // Сброс.
        }

        // Хост нажал «Начать экспедицию»: команда клиентам загрузить игровую сцену и локальная загрузка.
        // v1.12: continueCoop=false — новая кооп-экспедиция (чистый save_coop.json, одиночный сейв не трогается); true — продолжить из save_coop.json.
        public static bool StartGameAsHost(bool continueCoop = false)
        {
            if (Role != CoopRole.Host || Manager == null || !Manager.IsServer || !Manager.IsListening) return false; // Только хост.
            if (continueCoop && !SaveSystem.HasSave(SaveBranch.Multiplayer)) continueCoop = false; // Нет кооп-сейва — стартуем новую экспедицию.
            if (Session == null) SpawnSessionOnHost(); // На всякий случай.
            if (Session == null) return false; // Не удалось.
            Session.MarkGameStarted(); // NetworkVariable GameStarted = true (клиенты узнают, что игра началась).
            if (continueCoop) GameSession.PrepareContinueCoopGame(); else GameSession.PrepareNewCoopGame(); // Флаги/сейв без локальной загрузки сцены.
            EnsureNetworkVanSpawned(); // v1.42: сетевой броневик спавнится до загрузки сцены и приходит клиентам вместе с NetworkPrefab.
            if (RequestNetworkSceneLoad("LunarVan_Prototype")) return true; // v1.41: сцену грузит NetworkManager.SceneManager для хоста и всех клиентов.
            // Фолбэк (если сетевой менеджер сцен недоступен): локальная загрузка хоста + RPC клиентам.
            if (continueCoop) GameSession.ContinueCoopGame(); else GameSession.StartNewCoopGame();
            if (Session != null) Session.StartGameClientRpc();
            return true; // Успех.
        }

        // v1.41: единая сетевая загрузка сцены через NetworkManager.SceneManager.LoadScene (хост → все подключённые клиенты остаются в комнате).
        static bool RequestNetworkSceneLoad(string sceneName)
        {
            _pendingNetworkScene = sceneName ?? "";
            bool started = TryFlushNetworkSceneLoad();
            return started || !string.IsNullOrEmpty(_pendingNetworkScene); // true — загрузка запущена или поставлена в очередь (SceneEventInProgress).
        }

        static bool TryFlushNetworkSceneLoad()
        {
            if (string.IsNullOrEmpty(_pendingNetworkScene)) return false;
            if (Manager == null || !Manager.IsListening || !Manager.IsServer) { _pendingNetworkScene = ""; return false; }
            if (Manager.NetworkConfig == null || !Manager.NetworkConfig.EnableSceneManagement || Manager.SceneManager == null) { _pendingNetworkScene = ""; return false; }
            SceneEventProgressStatus st = Manager.SceneManager.LoadScene(_pendingNetworkScene, LoadSceneMode.Single);
            if (st == SceneEventProgressStatus.Started) { Debug.Log("[CoopNetwork] NetworkManager.SceneManager.LoadScene('" + _pendingNetworkScene + "') started"); _pendingNetworkScene = ""; return true; }
            if (st == SceneEventProgressStatus.SceneEventInProgress) return false; // Повторим в следующем кадре.
            Debug.LogWarning("[CoopNetwork] NetworkManager.SceneManager.LoadScene('" + _pendingNetworkScene + "') failed: " + st);
            _pendingNetworkScene = "";
            return false;
        }

        static void OnUnitySceneLoaded(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            if (Role == CoopRole.None || !IsCoopActive) return; // Не кооп.
            if (scene.name != "LunarVan_Prototype") return; // Только игровая сцена.
            World = null; _worldBound = false; ClearProxies(); // Новый WorldBootstrap.Start заново привяжет мир и заспавнит сетевых игроков.
            if (Role == CoopRole.Client) GameSession.PrepareClientCoopRestart(); // v1.41: клиент не грузит локальный сейв и стартует без паузы (сцена пришла от NetworkSceneManager).
        }

        // v0.53/v1.41: хост нажал «Начать заново» (пауза/экран поражения) — сбрасываем мир/прокси и перезапускаем сцену для всей комнаты
        // строго через NetworkManager.SceneManager.LoadScene, сохраняя кооп-сессию и всех подключённых игроков.
        public static bool RestartExpeditionAsHost()
        {
            if (Manager == null || !Manager.IsListening || !Manager.IsServer) return false; // Только сервер/хост активной сетевой сессии.
            World = null; _worldBound = false; // Отвязываем старый мир (новый привяжется в WorldBootstrap.Start после загрузки).
            if (Session == null && _sessionTemplate != null) SpawnSessionOnHost(); // Страховка: сессия должна пережить перезапуск.
            if (Session != null) Session.RestartExpeditionForAll(); // Сброс состояния сессии + деспавн старых сетевых игроков на всех.
            else ClearProxies(); // Нет сессии — чистим прокси.
            EnsureNetworkVanSpawned(); // v1.42: броневик должен существовать (обычно переживает перезапуск).
            if (VanSync != null) VanSync.ServerResetForExpedition(); // Сброс кресел/дверей/шторок/света/радио/радара/движения и владения серверу.
            GameSession.ResetProgressForRestart(); // Сброс только кооп-ветки/сейва, без одиночной загрузки и без вылета в соло.
            if (!RequestNetworkSceneLoad("LunarVan_Prototype")) // Сетевой scene event для хоста и всех клиентов.
            {
                if (Manager != null && Manager.IsListening && Manager.IsServer && (Manager.SceneManager == null || !Manager.NetworkConfig.EnableSceneManagement))
                {
                    Debug.LogWarning("[CoopNetwork] NetworkSceneManager недоступен при перезапуске коопа — локальная перезагрузка хоста.");
                    GameSession.RestartExpedition();
                    if (Session != null) Session.FallbackRestartClientRpc();
                }
            }
            return true; // Готово.
        }

        // v1.41: клиент при сетевой перезагрузке сцены — только сбрасываем локальную привязку; саму сцену загружает NetworkManager.SceneManager.
        internal static void PrepareClientForExpeditionRestart()
        {
            World = null; _worldBound = false; // Новый мир привяжется в WorldBootstrap.Start.
            ClearProxies(); // Старые сетевые префабы игроков будут пересозданы после загрузки.
            GameSession.PrepareClientCoopRestart(); // LoadOnStart=false, ветка Multiplayer, timeScale=1 (без локального SceneManager.LoadScene).
        }

        internal static void ClearProxiesForReload() { ClearProxies(); } // Доступ для CoopSessionNetwork.
        public static void NotifyWorldChanged() { if (Session != null) Session.NotifyWorldChanged(); } // v0.86: ускорить отправку снимка мира после сброса предмета/изменения.

        // Клиент получил команду старта от хоста: грузим игровую сцену (один раз).
        internal static void OnGameStartCommand()
        {
            if (Role != CoopRole.Client) return; // Только клиент.
            if (SceneManager.GetActiveScene().name == "LunarVan_Prototype") return; // Уже в игре.
            GameSession.StartCoopGame(); // Загружаем прототип.
        }

        // Вызывается из CoopPlayerNetwork/CrystalVein/WorldBootstrap: клиент отправил удар по жиле.
        internal static void NotifyLocalVeinHit(CrystalVein vein, float damage, Vector3 hitPoint, Vector3 hitDir, bool bonusYield, string toolId)
        {
            if (vein == null || Session == null || !IsConnectedClient) return; // Только подключённый клиент.
            Session.SubmitVeinHitServerRpc(vein.VeinIndex, damage, hitPoint, hitDir, bonusYield, toolId ?? ""); // Сервер авторитетно применит урон.
        }

        // Клиент установил мини-буровую — сервер создаёт копию и разошлёт снимок мира.
        internal static void NotifyLocalDrillPlaced(CrystalDrill drill)
        {
            if (drill == null || Session == null || !IsConnectedClient) return; // Только клиент.
            Session.SubmitDrillServerRpc(JsonUtility.ToJson(drill.CaptureNetworkState())); // Отправляем состояние установки.
        }

        // v1.07: отправка сжатого μ-law голосового пакета (из CoopVoiceCapture): строго только в активной кооп-сессии (хост/клиент).
        internal static void SendVoiceChunk(byte[] encoded, int sampleRate)
        {
            if (!IsCoopActive || Session == null || encoded == null || encoded.Length == 0 || encoded.Length > CoopVoiceCodec.MaxPacketBytes) return; // Нет активной кооп-сессии/данных (в одиночной игре — тишина).
            if (Session.IsServer) Session.BroadcastVoiceFromHost(encoded, sampleRate); // v1.67: хост (IsServer) → ClientRpc всем клиентам напрямую.
            else if (IsConnectedClient) Session.SubmitVoiceServerRpc(encoded, sampleRate); // Клиент → серверу → остальным (Radmin VPN).
        }

        // v1.60: короткий сетевой сигнал конца фразы (PTT отпущена/VAD тишина) — слушатели мгновенно обнуляют буфер и останавливают AudioSource.
        internal static void SendVoiceStop()
        {
            if (!IsCoopActive || Session == null) return; // Нет активной кооп-сессии.
            if (Session.IsServer) Session.BroadcastVoiceStopFromHost(); // v1.67: хост (IsServer) → ClientRpc всем клиентам.
            else if (IsConnectedClient) Session.SubmitVoiceStopServerRpc(); // Клиент → серверу → остальным.
        }

        // Раннер (DontDestroyOnLoad): таймаут подключения и внутриигровой кооп-HUD с IP/копированием.
        internal static void TickRuntime()
        {
            if (_pendingReturnToMainMenu && Time.frameCount >= _returnToMainMenuFrame) // v1.44: клиент потерял хоста — останавливаем сеть и уходим в MainMenu.
            {
                _pendingReturnToMainMenu = false; // Однократно.
                StopClientAndReturnToMainMenu(); // Shutdown + Destroy + LoadScene("MainMenu").
                return; // Кадр завершён (сцена меню загружается).
            }
            if (Manager == null) return; // Нет менеджера.
            if (State == CoopConnectionState.Connecting && !_shuttingDown) // Ждём подключение.
            {
                if (Manager.IsConnectedClient && !Manager.IsServer && Manager.LocalClientId != 0) SetState(CoopConnectionState.Connected); // Подключились (страховка; у клиента id ≠ 0).
                else if (Time.unscaledTime - _connectStartedAt > ConnectTimeoutSeconds) // Таймаут.
                {
                    if (Manager.IsListening) { _shuttingDown = true; try { Manager.Shutdown(); } catch { } _shuttingDown = false; } // Останавливаем попытку.
                    Role = CoopRole.None; Session = null; World = null; // Сброс.
                    DestroyVanObject(); // v1.42: убираем постоянный сетевой броневик при таймауте подключения.
                    SetState(CoopConnectionState.Error, "Ошибка: сервер не найден"); // Понятная ошибка с кнопкой отмены.
                    Debug.LogWarning("[CoopNetwork] Connection timeout: server not found"); // Лог.
                }
            }
            if (!string.IsNullOrEmpty(_pendingNetworkScene) && Manager != null && Manager.IsListening && Manager.IsServer) TryFlushNetworkSceneLoad(); // v1.41: повтор отложенной сетевой загрузки сцены.
            if (Role == CoopRole.Client && State == CoopConnectionState.Connected && Session != null && Session.GameStarted && Manager != null && !Manager.NetworkConfig.EnableSceneManagement && SceneManager.GetActiveScene().name == "MainMenu") OnGameStartCommand(); // Фолбэк позднего входа без NetworkSceneManager.
        }

        static ulong ServerClientIdSafe() => 0UL; // ServerClientId в NGO равен 0.

        // Доступ для CoopSessionNetwork/CoopPlayerNetwork: список подключённых клиентов.
        internal static IReadOnlyList<ulong> ConnectedClientIds => Manager != null && Manager.IsListening ? Manager.ConnectedClientsIds : null;

        // Регистрация/поиск сетевых префабов игроков (для голоса, тестов и спавна).
        internal static void RegisterProxy(CoopPlayerNetwork p) { if (p != null) _proxies[p.OwnerClientId] = p; }
        internal static void UnregisterProxy(CoopPlayerNetwork p) { if (p != null && _proxies.TryGetValue(p.OwnerClientId, out CoopPlayerNetwork cur) && cur == p) _proxies.Remove(p.OwnerClientId); }
        public static CoopPlayerNetwork FindProxy(ulong clientId) { _proxies.TryGetValue(clientId, out CoopPlayerNetwork p); return p; }
        public static int ProxyCount => _proxies.Count;
        public static IEnumerable<CoopPlayerNetwork> AllProxies => _proxies.Values;
        static void ClearProxies() { _proxies.Clear(); }
    }

    /// <summary>DontDestroyOnLoad-раннер кооп-режима: таймаут подключения и обработка позднего входа клиента. v0.54: без плашки на игровом HUD.</summary>
    public class CoopNetworkRunner : MonoBehaviour
    {
        void Update()
        {
            CoopNetwork.TickRuntime(); // Логика подключения/таймаут/поздний вход. Кооп-статус и копирование IP теперь в меню паузы (PauseMenu.CoopInfoPanel).
        }
    }

    /// <summary>v0.54: устаревший внутриигровой кооп-HUD (больше не создаётся CoopNetworkRunner — блок перенесён в меню паузы PauseMenu).</summary>
    [System.Obsolete("v0.54: кооп-плашка перенесена в меню паузы (PauseMenu.CoopInfoPanel) и не создаётся на игровом HUD.")]
    public class CoopHud : MonoBehaviour
    {
        Canvas _canvas; Text _text; UnityEngine.UI.Button _copy; // Элементы.
        public Text StatusText => _text; // Для тестов.
        public UnityEngine.UI.Button CopyButton => _copy; // Для тестов.
        public static CoopHud Create()
        {
            GameObject go = new GameObject("CoopHud"); UnityEngine.Object.DontDestroyOnLoad(go); // Объект.
            CoopHud h = go.AddComponent<CoopHud>(); h.Build(); return h; // Строим.
        }
        void Build()
        {
            GameObject canvasGo = new GameObject("CoopHudCanvas", typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster)); canvasGo.transform.SetParent(transform, false); // Canvas.
            _canvas = canvasGo.GetComponent<Canvas>(); _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 250; // Поверх HUD, под паузой (300).
            UnityEngine.UI.CanvasScaler sc = canvasGo.GetComponent<UnityEngine.UI.CanvasScaler>(); sc.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f; // Масштаб.
            RectTransform panel = RuntimeKit.UiPanel("CoopHudPanel", canvasGo.transform, new Color(0.04f, 0.07f, 0.12f, 0.78f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(520f, 86f)); // Панель.
            _text = RuntimeKit.UiText("CoopHudText", panel, "", RuntimeKit.UiFont(), 16, new Color(0.86f, 0.92f, 1f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -44f), new Vector2(-16f, -8f)); // Текст.
            _copy = UiWidgets.MakeButton(panel, "СКОПИРОВАТЬ IP", 330f, 42f, 174f, 32f, () => { CoopNetwork.CopyHostAddress(); Refresh(); }, 13); // Кнопка копирования.
            Refresh(); // Первичное заполнение.
        }
        public void Refresh()
        {
            if (_text == null) return; // Нет UI.
            if (CoopNetwork.Role == CoopRole.Host) { _text.text = $"КООП · ВЫ ХОСТ · {CoopNetwork.HostAddressText} (Radmin VPN)\nИгроков: {CoopNetwork.ConnectedPlayerCount}/{CoopNetwork.MaxPlayers} · автосохранение у хоста"; _copy.gameObject.SetActive(true); } // Хост видит свой IP.
            else if (CoopNetwork.Role == CoopRole.Client) { _text.text = $"КООП · ПОДКЛЮЧЕНО К {CoopNetwork.JoinAddress}:{CoopNetwork.Port}\nИгроков: {CoopNetwork.ConnectedPlayerCount}/{CoopNetwork.MaxPlayers} · хост ведёт мир и бурю"; _copy.gameObject.SetActive(false); } // Клиент видит адрес хоста.
            else _text.text = ""; // Оффлайн.
        }
    }

    /// <summary>Сетевое состояние игрока (Owner → Server → все клиенты): мир/локальные координаты фургона, анимация, шаги, экипировка, предмет в руках.</summary>
    public struct PlayerSyncState : INetworkSerializable
    {
        public byte flags; // 1 inVan, 2 grounded, 4 sprint, 8 seated, 16 driving, 32 dead (v1.15).
        public Vector3 worldPos; public Quaternion worldRot; // Мировые координаты (World Space).
        public Vector3 vanLocalPos; public Quaternion vanLocalRot; // Локальные координаты относительно фургона (Parent Space).
        public float velocityX, velocityZ, speed; // Анимация ходьбы (Blend Tree).
        public int jumpCounter, landCounter, stepCounter, handUseCounter, equipmentMask; // Счётчики/экипировка (5 бит).
        public int handEquipCounter; // v0.35: счётчик переключения слота/анимации доставания предмета из-за спины.
        public byte surface; // Поверхность последнего шага (SurfaceType).
        public FixedString64Bytes handItemId; // Активный предмет в руках.
        public byte handHoldPose; // v1.19: HoldPoseType в правой кисти (0 PistolGrip, 1 PalmHold, 2 CylinderGrip, 3 FlatHold).

        public bool InVanSpace => (flags & 1) != 0; // Игрок в салоне/за рулём.
        public bool Grounded => (flags & 2) != 0; // На земле.
        public bool Sprint => (flags & 4) != 0; // Бег.
        public bool Seated => (flags & 8) != 0; // На пассажирском кресле.
        public bool Driving => (flags & 16) != 0; // За рулём.
        public bool Dead => (flags & 32) != 0; // v1.15: игрок окончательно погиб в текущем забеге (не цель для наблюдателя).

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref flags); serializer.SerializeValue(ref worldPos); serializer.SerializeValue(ref worldRot); // Флаги/мир.
            serializer.SerializeValue(ref vanLocalPos); serializer.SerializeValue(ref vanLocalRot); // Локально в фургоне.
            serializer.SerializeValue(ref velocityX); serializer.SerializeValue(ref velocityZ); serializer.SerializeValue(ref speed); // Анимация.
            serializer.SerializeValue(ref jumpCounter); serializer.SerializeValue(ref landCounter); serializer.SerializeValue(ref stepCounter); serializer.SerializeValue(ref handUseCounter); serializer.SerializeValue(ref equipmentMask); // Счётчики.
            serializer.SerializeValue(ref handEquipCounter); // v0.35: счётчик доставания/убирания предмета.
            serializer.SerializeValue(ref surface); serializer.SerializeValue(ref handItemId); serializer.SerializeValue(ref handHoldPose); // Поверхность/предмет/тип хвата (v1.19).
        }
    }

    /// <summary>Сетевое состояние броневика (водитель → сервер → остальные): позиция/поворот/скорости для плавной интерполяции у клиентов.</summary>
    public struct VehicleSyncState : INetworkSerializable
    {
        public byte flags; // 1 — припаркован/без водителя, 2 — водитель есть, 4 — v1.10 ручник затянут, 8 — v1.10 газ при затянутом ручнике.
        public ulong driverClientId; // Кто за рулём (клиент-водитель).
        public Vector3 position; public Quaternion rotation; // Кузов.
        public Vector3 linearVelocity, angularVelocity; // Скорости.
        public float steerSmooth; // v1.05: нормированный угол руля/передних колёс -1..1 (SteerSmoothNow / MaxSteerAngleDegrees) для синхронизации руля, рук и колёс.
        public float throttle; // v0.99: газ водителя (-1..1) для оборотов двигателя.
        public float engineLoad01; // v0.99: нагрузка/обороты двигателя 0..1 (одинаковые pitch/громкость у всех в коопе).
        public byte engineFlags; // v0.99: 1 — двигатель работает (холостой/газ), 2 — активен форсаж.
        public bool Parked => (flags & 1) != 0; // Стоит.
        public bool EngineRunning => (engineFlags & 1) != 0; // v0.99: двигатель работает.
        public bool EngineBoost => (engineFlags & 2) != 0; // v0.99: активен форсаж.
        public bool Handbrake => (flags & 4) != 0; // v1.10: ручник затянут (синхронизируется у всех в коопе).
        public bool HandbrakeThrottle => (flags & 8) != 0; // v1.10: водитель жмёт газ при затянутом ручнике (двигатель раскручивается у всех).
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref flags); serializer.SerializeValue(ref driverClientId); // Флаги/водитель.
            serializer.SerializeValue(ref position); serializer.SerializeValue(ref rotation); // Кузов.
            serializer.SerializeValue(ref linearVelocity); serializer.SerializeValue(ref angularVelocity); // Скорости.
            serializer.SerializeValue(ref steerSmooth); // Руль.
            serializer.SerializeValue(ref throttle); serializer.SerializeValue(ref engineLoad01); serializer.SerializeValue(ref engineFlags); // v0.99: звук двигателя.
        }
    }
}
