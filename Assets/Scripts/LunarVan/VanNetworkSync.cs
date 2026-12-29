using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Тип кресла броневика для сетевых запросов посадки.</summary>
    public enum VanSeatKind
    {
        Driver = 0, // Водительское кресло.
        Passenger = 1 // Кресло переднего пассажира.
    }

    /// <summary>
    /// v1.42: серверная сетевая синхронизация броневика и бортовых систем (NetworkObject + ClientNetworkTransform + NetworkVariable + ServerRpc).
    /// • Движение/поворот кузова идёт через NetworkTransform (владелец = водитель, по умолчанию сервер), с интерполяцией у остальных.
    /// • Кресла водителя и пассажира заблокированы NetworkVariable&lt;ulong&gt; DriverClientId / PassengerClientId (сервер проверяет занятость).
    /// • Двери, бронешторки (6 боковых + дверная + лобовые), фары, свет салона, радио, радар/ночное видение — серверные NetworkVariable&lt;bool&gt;,
    ///   любые запросы клиентов идут через ServerRpc и мгновенно применяются у всех участников.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-150)] // v1.66: обновление сетевого режима до VanRig.Update (-100) и LateUpdate-интерполяции.
    public class VanNetworkSync : NetworkBehaviour
    {
        public const ulong EmptyClientId = ulong.MaxValue; // Пустое кресло.
        public const int SideWindowCount = 6; // Шесть боковых бронеокон.
        public const int DoorWindowIndex = 6; // Индекс дверной шторки в оконных запросах.
        public const int FrontShutterIndex = 7; // Индекс лобовых бронешторок в оконных запросах.
        const float DrivingSendInterval = 0.05f; // 20 Гц — руль/газ/обороты для удалённых наблюдателей.
        const float PoseSendInterval = 1f / 30f; // v1.73: строго 30 Гц — снимки позиции/поворота/скорости кузова по Unreliable.

        // ——— Блокировка кресел (сервер пишет, все читают) ———
        public readonly NetworkVariable<ulong> DriverClientId = new NetworkVariable<ulong>(EmptyClientId, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<ulong> PassengerClientId = new NetworkVariable<ulong>(EmptyClientId, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // ——— Дверь, ступени, бронешторки ———
        public readonly NetworkVariable<bool> DoorClosed = new NetworkVariable<bool>(true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> FrontShutterOpen = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> DoorWindowOpen = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> Window1Open = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> Window2Open = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> Window3Open = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> Window4Open = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> Window5Open = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> Window6Open = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        // ——— Фары, свет салона, магнитофон/радио, радар/ночное видение ———
        public readonly NetworkVariable<bool> HeadlightsOn = new NetworkVariable<bool>(true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> InteriorLightsOn = new NetworkVariable<bool>(true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> RadioOn = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> RadioStation = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> RadarScreenOn = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> WorkbenchCrafting = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // v1.43: анимация сборки на верстаке (серверная).
        public readonly NetworkVariable<float> BatteryCharge = new NetworkVariable<float>(100f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // v1.74: единый серверный заряд батареи броневика 0..100% (клиенты читают, перезатирание снимками исключено).
        // ——— Состояние вождения для удалённых колёс/руля/звука (сервер ретранслирует) ———
        public readonly NetworkVariable<float> SteerNormalized = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> ThrottleInput = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> SpeedMps = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> EngineLoad01 = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<byte> EngineFlags = new NetworkVariable<byte>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> HandbrakeOnNet = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> HandbrakeThrottleNet = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public VanRig Van { get; private set; } // Локальный броневик, к которому привязан сетевой объект.
        public bool IsNetworkActive => IsSpawned && NetworkManager != null && NetworkManager.IsListening; // Сеть активна.
        public bool IsServerSide => IsNetworkActive && IsServer; // Сервер (хост).
        public bool IsLocalDriverAuthority => IsNetworkActive && IsOwner && DriverClientId.Value == LocalClientId; // Локальный владелец-водитель.
        public bool IsDriverOwner => IsLocalDriverAuthority; // v1.66: чёткое разделение — физика только у водителя-владельца, у остальных (!IsDriverOwner) кинематический кузов и интерполяция.
        public ulong LocalClientId => NetworkManager != null ? NetworkManager.LocalClientId : 0UL; // Локальный clientId.
        public bool DriverSeatOccupied => DriverClientId.Value != EmptyClientId; // Кресло водителя занято.
        public bool PassengerSeatOccupied => PassengerClientId.Value != EmptyClientId; // Кресло пассажира занято.
        public bool IsDriverSeatOccupiedByOther => DriverSeatOccupied && DriverClientId.Value != LocalClientId; // Занято другим игроком.
        public bool IsPassengerSeatOccupiedByOther => PassengerSeatOccupied && PassengerClientId.Value != LocalClientId; // Занято другим игроком.

        bool _hooked; // Подписки на NetworkVariable.
        float _driveSendTimer; // Таймер отправки состояния вождения.
        float _poseSendTimer; // v1.66: таймер отправки снимков позы кузова.
        uint _poseSeqOut; // v1.66: исходящий номер снимка позы (защита от переупорядочивания).
        bool _serverPoseValid; Vector3 _serverPosePos; Quaternion _serverPoseRot; // v1.66: последняя позиция кузова на сервере (финальный снимок при выходе водителя).

        // v1.68: гарантирует на корне броневика только NetworkObject + VanNetworkSync; стандартный NetworkTransform удаляется (конфликтует с ручным сглаживанием).
        public static VanNetworkSync EnsureOn(GameObject root)
        {
            if (root == null) return null; // Нет объекта.
            if (root.GetComponent<NetworkObject>() == null) root.AddComponent<NetworkObject>(); // NetworkObject.
            NetworkTransform[] legacyTransforms = root.GetComponents<NetworkTransform>(); // Все стандартные NetworkTransform (в т.ч. ClientNetworkTransform).
            for (int i = 0; i < legacyTransforms.Length; i++) if (legacyTransforms[i] != null) { legacyTransforms[i].enabled = false; if (Application.isPlaying) Object.Destroy(legacyTransforms[i]); else Object.DestroyImmediate(legacyTransforms[i]); } // Убираем конфликтующий компонент.
            VanNetworkSync sync = root.GetComponent<VanNetworkSync>(); // Компонент синхронизации.
            if (sync == null) sync = root.AddComponent<VanNetworkSync>(); // Создаём при отсутствии.
            return sync; // Готово.
        }

        // v1.68: удаляет оставшийся стандартный NetworkTransform с корневого объекта броневика (старые префабы/сцены).
        void RemoveConflictingNetworkTransform()
        {
            NetworkTransform[] legacy = GetComponents<NetworkTransform>(); // NetworkTransform/ClientNetworkTransform.
            for (int i = 0; i < legacy.Length; i++) if (legacy[i] != null) { legacy[i].enabled = false; if (Application.isPlaying) Destroy(legacy[i]); else DestroyImmediate(legacy[i]); } // Отключаем и удаляем.
        }

        // v1.66: отключаем встроенную синхронизацию позиции/поворота/масштаба у ClientNetworkTransform —
        // водитель-владелец шлёт снимки позы (позиция/поворот/скорость), а не-водители плавно интерполируют их в VanRig.
        void DisableBuiltInTransformSync()
        {
            ClientNetworkTransform cnt = GetComponent<ClientNetworkTransform>(); if (cnt == null) return; // Нет встроенного трансформа.
            cnt.SyncPositionX = false; cnt.SyncPositionY = false; cnt.SyncPositionZ = false; // Позицию ведёт наш снимок позы.
            cnt.SyncRotAngleX = false; cnt.SyncRotAngleY = false; cnt.SyncRotAngleZ = false; // Поворот ведёт наш снимок позы.
            cnt.SyncScaleX = false; cnt.SyncScaleY = false; cnt.SyncScaleZ = false; // Масштаб кузова не меняется.
            cnt.Interpolate = false; // Никакой двойной интерполяции NetworkTransform поверх нашей.
        }

        public override void OnNetworkSpawn()
        {
            CoopNetwork.NotifyVanAvailable(this); // Регистрируем в статическом менеджере.
            if (transform.parent == null) DontDestroyOnLoad(gameObject); // Переживает сетевую загрузку сцен/перезапуск экспедиции.
            RemoveConflictingNetworkTransform(); // v1.68: убираем стандартный NetworkTransform с корня броневика.
            HookVariables(); // Подписываемся на изменения NetworkVariable.
            Van = GetComponent<VanRig>(); // Если визуал уже собран на этом корне.
            if (Van != null) { BindVan(Van); } // Привязываем и применяем начальное состояние.
            else { ApplyLocalSeatState(); RefreshLocalAuthorityState(); } // Ждём BindVan после сборки мира.
        }

        public override void OnNetworkDespawn()
        {
            CoopNetwork.NotifyVanGone(this); // Снимаем регистрацию.
            Van = null; // Ссылка на разрушаемый/освобождаемый броневик больше не нужна.
        }

        void OnDestroy()
        {
            CoopNetwork.NotifyVanGone(this); // Страховка при уничтожении без Despawn.
        }

        public override void OnGainedOwnership()
        {
            RefreshLocalAuthorityState(); // Водитель-клиент получил владение — локальная физика.
        }

        public override void OnLostOwnership()
        {
            RefreshLocalAuthorityState(); // Владение ушло — кузов ведёт NetworkTransform.
        }

        // Привязка к локальному VanRig (после сборки мира/визуала на сетевом корне).
        public void BindVan(VanRig van)
        {
            Van = van; // Запоминаем.
            if (Van == null) return; // Защита.
            Van.SetNetworkSync(this); // Сообщаем броневику о наличии сетевой синхронизации.
            RemoveConflictingNetworkTransform(); // v1.68: без стандартного NetworkTransform.
            HookVariables(); // Подписки (идемпотентно).
            if (Van.Power != null) // v1.74: синхронизируем начальный заряд батареи.
            {
                if (IsServerSide) Van.Power.SyncBatteryToNetwork(); // Сервер публикует текущий заряд в BatteryCharge.
                else Van.ApplyBatteryChargeFromNetwork(BatteryCharge.Value); // Клиент сразу отображает серверный заряд.
            }
            ApplyAllToVan(true); // Применяем текущие серверные значения (двери/шторки/свет/радио/радар/кресла).
        }

        void HookVariables()
        {
            if (_hooked) return; _hooked = true; // Один раз.
            DriverClientId.OnValueChanged += (_, __) => { ApplyLocalSeatState(); RefreshLocalAuthorityState(); };
            PassengerClientId.OnValueChanged += (_, __) => { ApplyLocalSeatState(); };
            DoorClosed.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyDoorStateFromNetwork(v); };
            FrontShutterOpen.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyArmorWindowStateFromNetwork(FrontShutterIndex, v, true); };
            DoorWindowOpen.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyArmorWindowStateFromNetwork(DoorWindowIndex, v, true); };
            Window1Open.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyArmorWindowStateFromNetwork(0, v, true); };
            Window2Open.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyArmorWindowStateFromNetwork(1, v, true); };
            Window3Open.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyArmorWindowStateFromNetwork(2, v, true); };
            Window4Open.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyArmorWindowStateFromNetwork(3, v, true); };
            Window5Open.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyArmorWindowStateFromNetwork(4, v, true); };
            Window6Open.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyArmorWindowStateFromNetwork(5, v, true); };
            HeadlightsOn.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyHeadlightsStateFromNetwork(v, true); };
            InteriorLightsOn.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyInteriorLightsStateFromNetwork(v, true); };
            RadioStation.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyRadioStateFromNetwork(v, true); };
            RadioOn.OnValueChanged += (_, v) => { if (Van != null && v != (RadioStation.Value != 0)) Van.ApplyRadioStateFromNetwork(RadioStation.Value, true); };
            RadarScreenOn.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyRadarStateFromNetwork(v, true); };
            WorkbenchCrafting.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyWorkbenchCraftingFromNetwork(v); };
            BatteryCharge.OnValueChanged += (_, v) => { if (Van != null) Van.ApplyBatteryChargeFromNetwork(v); }; // v1.74: мгновенное обновление датчика на торпеде и HUD у хоста и клиентов.
            SteerNormalized.OnValueChanged += (_, __) => OnDrivingVariableChanged();
            ThrottleInput.OnValueChanged += (_, __) => OnDrivingVariableChanged();
            SpeedMps.OnValueChanged += (_, __) => OnDrivingVariableChanged();
            EngineLoad01.OnValueChanged += (_, __) => OnDrivingVariableChanged();
            EngineFlags.OnValueChanged += (_, __) => OnDrivingVariableChanged();
            HandbrakeOnNet.OnValueChanged += (_, __) => OnDrivingVariableChanged();
            HandbrakeThrottleNet.OnValueChanged += (_, __) => OnDrivingVariableChanged();
        }

        void OnDrivingVariableChanged()
        {
            if (Van == null || !IsNetworkActive) return; // Нет броневика/сети.
            if (IsLocalDriverAuthority) return; // Локальный водитель сам ведёт физику — эхо не применяем.
            ApplyDrivingToVan(); // Удалённый водитель/пассажир/наблюдатель — обновляем руль/колёса/звук.
        }

        void ApplyDrivingToVan()
        {
            if (Van == null) return; // Защита.
            Van.ApplyRemoteDrivingState(SteerNormalized.Value, ThrottleInput.Value, SpeedMps.Value, EngineLoad01.Value, EngineFlags.Value, HandbrakeOnNet.Value, HandbrakeThrottleNet.Value);
        }

        // ——— Общие применения состояния ———
        public void ApplyAllToVan(bool initial)
        {
            if (Van == null || !IsNetworkActive) return; // Только в активной сети с собранным броневиком.
            Van.ApplyDoorStateFromNetwork(DoorClosed.Value); // Дверь/трап.
            ApplySystemStateToVan(!initial); // Шторки/фары/свет/радио/радар (без звука на первичной синхронизации).
            if (!IsLocalDriverAuthority) ApplyDrivingToVan(); // Руль/газ/колёса/звук удалённого водителя.
            ApplyLocalSeatState(); // Если локальный игрок уже назначен в кресло (например, после перезапуска).
            RefreshLocalAuthorityState(); // Локальная физика только у водителя-владельца.
        }

        // Повторно применяет серверные системы (используется после устаревшего снимка VehicleNetworkState, чтобы он не затирал NetworkVariable).
        public void ApplySystemStateToVan(bool playSound)
        {
            if (Van == null || !IsNetworkActive) return; // Защита.
            Van.ApplyDoorStateFromNetwork(DoorClosed.Value); // Дверь.
            for (int i = 0; i < SideWindowCount; i++) Van.ApplyArmorWindowStateFromNetwork(i, GetWindowOpen(i), playSound); // Боковые шторки.
            Van.ApplyArmorWindowStateFromNetwork(DoorWindowIndex, DoorWindowOpen.Value, playSound); // Шторка двери.
            Van.ApplyArmorWindowStateFromNetwork(FrontShutterIndex, FrontShutterOpen.Value, playSound); // Лобовые шторки.
            Van.ApplyHeadlightsStateFromNetwork(HeadlightsOn.Value, playSound); // Фары.
            Van.ApplyInteriorLightsStateFromNetwork(InteriorLightsOn.Value, playSound); // Свет салона.
            Van.ApplyRadioStateFromNetwork(RadioStation.Value, false); // Радио.
            Van.ApplyRadarStateFromNetwork(RadarScreenOn.Value, playSound); // Радар/ночное видение.
            Van.ApplyWorkbenchCraftingFromNetwork(WorkbenchCrafting.Value); // Верстак.
            Van.ApplyBatteryChargeFromNetwork(BatteryCharge.Value); // v1.74: заряд батареи — из единой серверной NetworkVariable.
        }

        // v1.42/v1.66: телепорт кузова — сбрасываем буфер интерполяции у не-водителей и (если едем) рассылаем мгновенный снимок позы.
        public void NotifyTeleported(Vector3 pos, Quaternion rot)
        {
            if (!IsNetworkActive) return; // Вне сети нечего синхронизировать.
            if (Van != null) Van.ResetRemotePose(pos, rot); // Мгновенно фиксируем точку у всех (без плавного переезда через карту).
            ulong drv = DriverClientId.Value; // Текущий водитель.
            if (drv != EmptyClientId && Van != null)
            {
                if (IsServerSide && drv == LocalClientId) BroadcastVehiclePoseFromHost(pos, rot, Vector3.zero, Vector3.zero, 0f, 0f, true); // Хост-водитель.
                else if (!IsServerSide && drv == LocalClientId) SubmitVehiclePoseServerRpc(pos, rot, Vector3.zero, Vector3.zero, 0f, 0f, true); // Клиент-водитель.
            }
        }

        // ——— Кресла: локальная реакция на серверные NetworkVariable ———
        public void ApplyLocalSeatState()
        {
            if (Van == null || !IsNetworkActive || NetworkManager == null) return; // Нет сети/броневика.
            WorldBootstrap world = Van.World != null ? Van.World : CoopNetwork.World; // Мир броневика.
            PlayerRig pl = world != null ? world.Player : null; // Локальный игрок.
            if (pl == null) return; // Мир/игрок ещё не готов (повторно применится при BindVan/следующем изменении).
            if (pl.IsDead) return; // Мёртвый игрок не садится/не встаёт (кресло освобождает сервер).
            ulong local = LocalClientId; // Наш clientId.
            bool wantDriver = DriverClientId.Value == local; // Назначены водителем.
            bool wantPassenger = PassengerClientId.Value == local; // Назначены пассажиром.
            if (wantDriver) // Мы за рулём.
            {
                if (pl.Mode != PlayerMode.Driving) pl.NetworkEnterDriving(); // Войти в режим вождения (только после разрешения сервера).
            }
            else if (wantPassenger) // Мы на пассажирском кресле.
            {
                if (pl.Mode == PlayerMode.Driving) pl.NetworkExitDriving(); // Сначала выйти из-за руля (если был).
                if (pl.Mode == PlayerMode.InVan) pl.NetworkSitPassenger(); // Сесть в кресло пассажира.
            }
            else // Мы не в креслах.
            {
                if (pl.Mode == PlayerMode.Driving) pl.NetworkExitDriving(); // Кресло водителя освободили/занял другой — выходим из-за руля.
                if (pl.PassengerSeated) pl.NetworkStandPassenger(); // Кресло пассажира освободили — встаём.
            }
        }

        // Включает локальную физику только у владельца-водителя; у остальных кузов ведёт NetworkTransform (кинематический).
        public void RefreshLocalAuthorityState()
        {
            if (Van == null) return; // Нет броневика.
            if (!IsNetworkActive) { Van.SetNetworkRemote(false); return; } // Вне сети (соло) — обычное локальное управление.
            WorldBootstrap world = Van.World != null ? Van.World : CoopNetwork.World; // Мир.
            PlayerRig pl = world != null ? world.Player : null; // Локальный игрок.
            bool localDriver = IsDriverOwner && pl != null && pl.Mode == PlayerMode.Driving && !pl.IsDead; // v1.66: физика строго у водителя-владельца (IsDriverOwner).
            Van.SetNetworkRemote(!localDriver); // Не-водитель (!IsDriverOwner): кинематический кузов + плавная интерполяция снимков позы.
            if (!localDriver) Van.EnforceRemoteKinematic(); // v1.66: жёстко rb.isKinematic = true у пассажиров/наблюдателей (локальная физика не борется с сетью).
        }

        // ——— Запросы посадки (клиент → сервер), строгая проверка занятости ———
        public void RequestSeat(VanSeatKind seat) { if (IsNetworkActive) RequestSeatServerRpc((int)seat); } // Запрос посадки в кресло.
        public void RequestLeaveSeat(VanSeatKind seat) { if (IsNetworkActive) RequestLeaveSeatServerRpc((int)seat); } // Запрос выхода из кресла.

        [Rpc(SendTo.Server)] public void RequestSeatServerRpc(int seat, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            HandleSeatRequest(rpcParams.Receive.SenderClientId, seat); // Проверка/выдача кресла.
        }

        // Серверная проверка посадки: если кресло занято другим игроком — строгий отказ («Место занято»).
        public bool HandleSeatRequest(ulong clientId, int seat)
        {
            if (!IsNetworkActive || !IsServer) return false; // Только сервер.
            if (seat == (int)VanSeatKind.Driver) // Водительское кресло.
            {
                if (DriverClientId.Value == clientId) { EnsureOwnership(clientId); return true; } // Уже за рулём — идемпотентно.
                if (DriverClientId.Value != EmptyClientId) // Занято другим игроком.
                {
                    DenySeat(clientId, seat, "Место занято"); return false; // Строгий запрет одновременной посадки за руль.
                }
                if (PassengerClientId.Value == clientId) PassengerClientId.Value = EmptyClientId; // Пересаживается с пассажирского кресла — освобождает его.
                EnsureOwnership(clientId); // Сначала передаём владение NetworkTransform водителю.
                DriverClientId.Value = clientId; // Закрепляем кресло за игроком (NetworkVariable<ulong>).
                if (Van != null) Van.ServerPrepareDriverSeat(); // Закрываем дверь/сбрасываем ручной режим стоянки.
                return true; // Разрешено.
            }
            if (seat == (int)VanSeatKind.Passenger) // Пассажирское кресло.
            {
                if (PassengerClientId.Value == clientId) return true; // Уже сидит — идемпотентно.
                if (PassengerClientId.Value != EmptyClientId) // Занято другим игроком.
                {
                    DenySeat(clientId, seat, "Место занято"); return false; // Строгий запрет.
                }
                if (DriverClientId.Value == clientId) // Водитель не может одновременно занять пассажирское кресло.
                {
                    DenySeat(clientId, seat, "Сначала выйдите из-за руля"); return false; // Пояснение.
                }
                PassengerClientId.Value = clientId; // Закрепляем пассажирское кресло.
                return true; // Разрешено.
            }
            return false; // Неизвестное кресло.
        }

        void EnsureOwnership(ulong clientId)
        {
            if (!IsServer || NetworkObject == null || !NetworkObject.IsSpawned) return; // Только сервер на заспавненном объекте.
            if (NetworkObject.OwnerClientId != clientId) NetworkObject.ChangeOwnership(clientId); // Владелец NetworkTransform = водитель.
        }

        void DenySeat(ulong clientId, int seat, string message)
        {
            if (clientId == LocalClientId) { ShowSeatDenied(message); return; } // Хост — локально.
            SeatDeniedClientRpc(clientId, seat, message); // Клиенту — адресно.
        }

        void ShowSeatDenied(string message)
        {
            WorldBootstrap w = Van != null && Van.World != null ? Van.World : CoopNetwork.World; // Мир.
            if (w != null && w.UI != null) w.UI.Toast(message, 2.2f); // Всплывающее сообщение.
        }

        [Rpc(SendTo.ClientsAndHost)] public void SeatDeniedClientRpc(ulong targetClientId, int seat, string message)
        {
            if (!IsNetworkActive || NetworkManager == null || NetworkManager.LocalClientId != targetClientId) return; // Только адресату.
            ShowSeatDenied(message); // «Место занято».
        }

        [Rpc(SendTo.Server)] public void RequestLeaveSeatServerRpc(int seat, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            ReleaseSeat(rpcParams.Receive.SenderClientId, seat, true); // Освобождаем кресло.
        }

        // Освобождает кресло на сервере (выход, гибель, отключение). Возвращает владение водителя серверу.
        public void ReleaseSeat(ulong clientId, int seat, bool transferOwnership)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            if (seat == (int)VanSeatKind.Driver && DriverClientId.Value == clientId) // Водитель выходит.
            {
                if (Van != null) { _serverPosePos = Van.transform.position; _serverPoseRot = Van.transform.rotation; _serverPoseValid = true; } // v1.66: финальная точка кузова.
                DriverClientId.Value = EmptyClientId; // Сначала снимаем кресло (клиент выходит из режима вождения).
                SetDrivingState(0f, 0f, 0f, 0f, 0, HandbrakeOnNet.Value, false); // Гасим руль/газ/обороты.
                if (_serverPoseValid) // v1.66: финальный снимок с нулевой скоростью — кузов плавно останавливается у всех, без рывка.
                {
                    ApplyVehiclePoseClientRpc(_serverPosePos, _serverPoseRot, Vector3.zero, Vector3.zero, 0f, 0f, ++_poseSeqOut, false);
                    if (Van != null) Van.ApplyRemoteVehiclePose(_serverPosePos, _serverPoseRot, Vector3.zero, Vector3.zero, 0f, 0f, false);
                }
                if (transferOwnership && NetworkObject != null && NetworkObject.IsSpawned && NetworkObject.OwnerClientId != NetworkManager.ServerClientId) NetworkObject.ChangeOwnership(NetworkManager.ServerClientId); // Владение — серверу (стоянка).
            }
            else if (seat == (int)VanSeatKind.Passenger && PassengerClientId.Value == clientId) // Пассажир выходит.
            {
                PassengerClientId.Value = EmptyClientId; // Освобождаем кресло.
            }
        }

        // Освобождает все кресла игрока (при отключении/гибели).
        public void ServerReleaseSeatsOfClient(ulong clientId)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            if (PassengerClientId.Value == clientId) PassengerClientId.Value = EmptyClientId; // Пассажирское.
            if (DriverClientId.Value == clientId) ReleaseSeat(clientId, (int)VanSeatKind.Driver, true); // Водительское + владение серверу.
        }

        // ——— Запросы бортовых систем (клиент → сервер), сервер пишет NetworkVariable ———
        [Rpc(SendTo.Server)] public void RequestToggleDoorServerRpc(bool fromInside, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer || Van == null) return; // Только сервер.
            if (fromInside) Van.ToggleDoorFromInside(); else Van.ToggleDoorFromOutside(); // Серверный путь меняет NetworkVariable.
        }

        [Rpc(SendTo.Server)] public void RequestSetWindowServerRpc(int index, bool open, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            ServerSetWindowOpen(index, open); // Меняем серверную NetworkVariable<bool>.
        }

        [Rpc(SendTo.Server)] public void RequestToggleWindowServerRpc(int index, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            ServerSetWindowOpen(index, !GetWindowOpen(index)); // Инверсия на сервере.
        }

        [Rpc(SendTo.Server)] public void RequestSetAllWindowsServerRpc(bool open, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            bool includeFront = !open || DriverClientId.Value == EmptyClientId; // Лобовые не поднимаем за рулём (v1.37); закрывать можно всегда.
            ServerSetAllWindows(open, includeFront); // Все шторки одним изменением.
        }

        [Rpc(SendTo.Server)] public void RequestToggleLightServerRpc(int which, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer || Van == null) return; // Только сервер.
            if (which == 0) Van.ToggleHeadlights(); else Van.ToggleInteriorLights(); // Серверный путь меняет NetworkVariable.
        }

        [Rpc(SendTo.Server)] public void RequestCycleRadioServerRpc(RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer || Van == null) return; // Только сервер.
            Van.CycleRadio(); // Серверный путь меняет RadioStation/RadioOn.
        }

        [Rpc(SendTo.Server)] public void RequestToggleRadarServerRpc(RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer || Van == null) return; // Только сервер.
            Van.ToggleRadarScreen(); // Серверный путь меняет RadarScreenOn.
        }

        [Rpc(SendTo.Server)] public void RequestSetRadarServerRpc(bool on, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            ServerSetRadarScreen(on); // Серверная NetworkVariable<bool> с проверкой заряда.
        }

        [Rpc(SendTo.Server)] public void RequestSetWorkbenchCraftingServerRpc(bool active, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            ServerSetWorkbenchCrafting(active); // Серверная NetworkVariable<bool>.
        }

        public void ServerSetWorkbenchCrafting(bool active)
        {
            if (IsServerSide && WorkbenchCrafting.Value != active) WorkbenchCrafting.Value = active; // Анимация верстака у всех.
        }

        // v1.43/v1.74: запрос клиента на заправку энергоприёмника (кристалл/энергоячейка).
        // Порядок строго серверный: сначала проверка BatteryCharge < 100 и начисление заряда, затем (после подтверждения) списание предмета на ПК владельца.
        [Rpc(SendTo.Server)] public void RequestChargeGeneratorServerRpc(int kind, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer || Van == null || Van.Power == null) return; // Только сервер.
            ulong sender = rpcParams.Receive.SenderClientId; // Кто просит заправку.
            bool hadPending = Van.Power.IsRechargeActive; // Идёт ли уже плавная зарядка.
            float added = Van.Power.ServerAddCharge(kind); // kind 1 — кристалл, 2 — энергоячейка (сначала проверка и начисление).
            if (added <= 0f) // Батарея уже полна/места нет — предмет не списываем, показываем подсказку.
            {
                string msg = hadPending ? "Батарея уже заряжается до 100%" : "Батарея полностью заряжена"; // Причина отказа.
                ChargeGeneratorResultClientRpc(sender, false, kind, 0f, Van.Power.RechargeCounter, msg); // Адресный ответ инициатору.
                return; // Кристалл/ячейка остаются в инвентаре.
            }
            Van.UpdateVehicleSystemsPublic(); // Обновить визуал/индикаторы на сервере.
            if (CoopNetwork.Session != null) CoopNetwork.Session.NotifyVehicleSystemsChanged(); // Немедленно разослать состояние энергосистемы всем.
            ChargeGeneratorResultClientRpc(sender, true, kind, added, Van.Power.RechargeCounter, ""); // Успех: клиент спишет предмет уже после начисления.
        }

        // v1.74: серверный результат заправки энергоприёмника (адресно инициатору).
        // Успех — списание кристалла/энергоячейки из инвентаря и звук/анимация приёмника только после реального начисления процента.
        [Rpc(SendTo.ClientsAndHost)] public void ChargeGeneratorResultClientRpc(ulong targetClientId, bool success, int kind, float added, int rechargeCounter, string message)
        {
            if (NetworkManager == null || NetworkManager.LocalClientId != targetClientId) return; // Только адресату.
            WorldBootstrap w = Van != null && Van.World != null ? Van.World : CoopNetwork.World; if (w == null) return; // Нет мира.
            if (!success) // Отказ сервера (100%/идёт зарядка) — предмет не тратим, показываем подсказку.
            {
                if (w.UI != null) w.UI.Toast(string.IsNullOrEmpty(message) ? "Батарея полностью заряжена" : message, 2.6f); // Подсказка.
                if (w.Player != null && w.Van != null && w.Van.Power != null) w.Van.Power.CancelRemoteChargeRequest(); // Снимаем ожидание запроса.
                return; // Кристалл/ячейка остаются в руках/инвентаре.
            }
            string itemId = kind == 2 ? "energy_cell" : "crystal"; // Что списываем после успешного начисления.
            if (w.Player != null && w.Player.Inventory != null && w.Player.Inventory.Remove(itemId, 1)) // Списываем предмет только сейчас.
            {
                if (w.Player.HandItems != null) w.Player.HandItems.RefreshNow(true); // Обновляем модель в руке.
            }
            if (w.Van != null && w.Van.Power != null) // Звук/свечение приёмника и снятие ожидания запроса.
            {
                w.Van.Power.ApplyRemoteRechargeFeedback(kind, rechargeCounter); // Мгновенный отклик у инициатора (снимок позже не задублирует звук).
                w.Van.Power.CancelRemoteChargeRequest(); // Запрос завершён.
            }
            if (w.UI != null) // Сообщение инициатору.
            {
                float nowPct = w.Van != null && w.Van.Power != null ? w.Van.Power.chargePercent : 0f; // Текущий заряд из NetworkVariable.
                w.UI.Toast(kind == 2 ? $"Энергоячейка израсходована: батарея +{Mathf.RoundToInt(added)}% (заряд {Mathf.RoundToInt(nowPct)}%)" : $"Кристалл израсходован: батарея плавно +{Mathf.RoundToInt(added)}% (заряд {Mathf.RoundToInt(nowPct)}%)", 3f); // Тост.
            }
        }

        // v1.74: серверная запись заряда батареи в единую NetworkVariable (0..100%).
        public void ServerSetBatteryCharge(float value)
        {
            if (!IsServerSide) return; // Только сервер.
            float v = Mathf.Clamp(value, 0f, 100f); // 0..100%.
            if (Mathf.Abs(BatteryCharge.Value - v) > 0.00005f) BatteryCharge.Value = v; // Обновляем при изменении.
        }

        // ——— Серверные сеттеры систем ———
        public void ServerSetDoorClosed(bool closed) { if (IsServerSide && DoorClosed.Value != closed) DoorClosed.Value = closed; } // Дверь.
        public void ServerSetHeadlights(bool on) { if (IsServerSide && HeadlightsOn.Value != on) HeadlightsOn.Value = on; } // Фары.
        public void ServerSetInteriorLights(bool on) { if (IsServerSide && InteriorLightsOn.Value != on) InteriorLightsOn.Value = on; } // Свет салона.
        public void ServerSetRadioStation(int station)
        {
            if (!IsServerSide) return; // Только сервер.
            int st = ((station % 3) + 3) % 3; // 0 выкл, 1/2 станции.
            if (RadioStation.Value != st) RadioStation.Value = st; // Станция.
            bool on = st != 0; // Включено ли радио.
            if (RadioOn.Value != on) RadioOn.Value = on; // Флаг включения.
        }
        public bool ServerSetRadarScreen(bool on)
        {
            if (!IsServerSide) return false; // Только сервер.
            if (on && Van != null && Van.Power != null && !Van.Power.HasPower) on = false; // Без заряда радар не включается.
            if (RadarScreenOn.Value != on) RadarScreenOn.Value = on; // Экран радара/ночного видения.
            return on; // Фактическое состояние.
        }
        public void ServerSetRadarScreenRaw(bool on) { if (IsServerSide && RadarScreenOn.Value != on) RadarScreenOn.Value = on; } // Принудительное погасание (разряд) без проверки.

        public bool GetWindowOpen(int index)
        {
            switch (index)
            {
                case 0: return Window1Open.Value; case 1: return Window2Open.Value; case 2: return Window3Open.Value;
                case 3: return Window4Open.Value; case 4: return Window5Open.Value; case 5: return Window6Open.Value;
                case DoorWindowIndex: return DoorWindowOpen.Value; case FrontShutterIndex: return FrontShutterOpen.Value;
                default: return false;
            }
        }

        void SetWindowVariable(int index, bool open)
        {
            switch (index)
            {
                case 0: if (Window1Open.Value != open) Window1Open.Value = open; break;
                case 1: if (Window2Open.Value != open) Window2Open.Value = open; break;
                case 2: if (Window3Open.Value != open) Window3Open.Value = open; break;
                case 3: if (Window4Open.Value != open) Window4Open.Value = open; break;
                case 4: if (Window5Open.Value != open) Window5Open.Value = open; break;
                case 5: if (Window6Open.Value != open) Window6Open.Value = open; break;
                case DoorWindowIndex: if (DoorWindowOpen.Value != open) DoorWindowOpen.Value = open; break;
                case FrontShutterIndex: if (FrontShutterOpen.Value != open) FrontShutterOpen.Value = open; break;
            }
        }

        public bool ServerSetWindowOpen(int index, bool open)
        {
            if (!IsServerSide || index < 0 || index > FrontShutterIndex) return false; // Только сервер/валидный индекс.
            if (GetWindowOpen(index) == open) return true; // Уже в нужном состоянии.
            SetWindowVariable(index, open); // Серверная NetworkVariable<bool> мгновенно уходит всем.
            return true; // Успех.
        }

        public int ServerSetAllWindows(bool open, bool includeFront)
        {
            if (!IsServerSide) return 0; // Только сервер.
            int changed = 0; // Сколько шторок изменилось.
            for (int i = 0; i < SideWindowCount; i++) if (GetWindowOpen(i) != open) { SetWindowVariable(i, open); changed++; } // Боковые.
            if (DoorWindowOpen.Value != open) { DoorWindowOpen.Value = open; changed++; } // Дверная.
            if (includeFront && FrontShutterOpen.Value != open) { FrontShutterOpen.Value = open; changed++; } // Лобовые.
            return changed; // Результат.
        }

        // ——— Серверный сброс при новом запуске/перезапуске экспедиции ———
        public void ServerResetForExpedition()
        {
            if (!IsServerSide) return; // Только сервер.
            DriverClientId.Value = EmptyClientId; PassengerClientId.Value = EmptyClientId; // Кресла свободны.
            DoorClosed.Value = true; FrontShutterOpen.Value = false; DoorWindowOpen.Value = false; // Дверь/шторки.
            if (Window1Open.Value) Window1Open.Value = false; if (Window2Open.Value) Window2Open.Value = false; if (Window3Open.Value) Window3Open.Value = false;
            if (Window4Open.Value) Window4Open.Value = false; if (Window5Open.Value) Window5Open.Value = false; if (Window6Open.Value) Window6Open.Value = false;
            HeadlightsOn.Value = true; InteriorLightsOn.Value = true; // Фары/свет салона.
            RadioStation.Value = 0; RadioOn.Value = false; // Радио выключено.
            RadarScreenOn.Value = false; // Радар/ночное видение выключены.
            WorkbenchCrafting.Value = false; // Верстак в покое.
            ServerSetBatteryCharge(100f); // v1.74: батарея новой экспедиции — 100%.
            SetDrivingState(0f, 0f, 0f, 0f, 0, false, false); // Движение сброшено.
            if (NetworkObject != null && NetworkObject.IsSpawned && NetworkObject.OwnerClientId != NetworkManager.ServerClientId) NetworkObject.ChangeOwnership(NetworkManager.ServerClientId); // Владение — серверу.
        }

        // ——— Состояние вождения: водитель → сервер → NetworkVariable → удалённые ———
        void SetDrivingState(float steer, float throttle, float speed, float load01, byte flags, bool handbrake, bool handbrakeThrottle)
        {
            if (!IsServerSide) return; // Только сервер пишет NetworkVariable.
            float s = Mathf.Clamp(steer, -1f, 1f), th = Mathf.Clamp(throttle, -1f, 1f), sp = Mathf.Max(0f, speed), ld = Mathf.Clamp01(load01);
            if (!Mathf.Approximately(SteerNormalized.Value, s)) SteerNormalized.Value = s; // Руль.
            if (!Mathf.Approximately(ThrottleInput.Value, th)) ThrottleInput.Value = th; // Газ.
            if (!Mathf.Approximately(SpeedMps.Value, sp)) SpeedMps.Value = sp; // Скорость для колёс/звука.
            if (!Mathf.Approximately(EngineLoad01.Value, ld)) EngineLoad01.Value = ld; // Нагрузка двигателя.
            if (EngineFlags.Value != flags) EngineFlags.Value = flags; // Работа/форсаж.
            if (HandbrakeOnNet.Value != handbrake) HandbrakeOnNet.Value = handbrake; // Ручник.
            if (HandbrakeThrottleNet.Value != handbrakeThrottle) HandbrakeThrottleNet.Value = handbrakeThrottle; // Газ на ручнике.
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)] public void SubmitDrivingStateServerRpc(float steer, float throttle, float speed, float load01, byte flags, bool handbrake, bool handbrakeThrottle, RpcParams rpcParams = default) // v1.73: быстрый канал без подтверждений (следующий тик через 50 мс повторит состояние).
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            if (DriverClientId.Value != rpcParams.Receive.SenderClientId) return; // Принимаем только от текущего водителя.
            SetDrivingState(steer, throttle, speed, load01, flags, handbrake, handbrakeThrottle); // Ретрансляция через NetworkVariable.
        }

        // ——— v1.66: снимки позы кузова (позиция/поворот/скорость) от водителя-владельца ———
        // Клиент-водитель → сервер (unreliable, 30 Гц); сервер применяет у себя (если сам не за рулём) и ретранслирует клиентам.
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)] public void SubmitVehiclePoseServerRpc(Vector3 pos, Quaternion rot, Vector3 linVel, Vector3 angVel, float steer, float speed, bool snap = false, RpcParams rpcParams = default)
        {
            if (!IsNetworkActive || !IsServer) return; // Только сервер.
            ulong sender = rpcParams.Receive.SenderClientId; // Кто прислал.
            if (DriverClientId.Value != sender) return; // Принимаем только от текущего водителя.
            _serverPoseValid = true; _serverPosePos = pos; _serverPoseRot = rot; // Кэш последней позы на сервере.
            if (Van != null && !IsDriverOwner) Van.ApplyRemoteVehiclePose(pos, rot, linVel, angVel, steer, speed, snap); // Хост не за рулём — плавно интерполирует кузов.
            ApplyVehiclePoseClientRpc(pos, rot, linVel, angVel, steer, speed, ++_poseSeqOut, snap); // Остальным клиентам (водитель игнорирует свой эхо-снимок).
        }

        // Сервер → клиентам: снимок позы кузова для плавной интерполяции у пассажиров и наблюдателей.
        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)] public void ApplyVehiclePoseClientRpc(Vector3 pos, Quaternion rot, Vector3 linVel, Vector3 angVel, float steer, float speed, uint seq, bool snap = false)
        {
            if (!IsNetworkActive || IsServerSide || Van == null) return; // Только клиенты.
            if (IsDriverOwner) return; // Водитель-владелец сам ведёт физику — эхо не применяем.
            Van.ApplyRemoteVehiclePose(pos, rot, linVel, angVel, steer, speed, snap, seq); // Плавная интерполяция позиции/поворота + колёса/руль по скорости.
        }

        void SendLocalVehiclePose()
        {
            if (Van == null) return; // Нет броневика.
            Vector3 pos = Van.transform.position; Quaternion rot = Van.transform.rotation; // Текущая поза кузова.
            Vector3 linVel = Van.BodyLinearVelocity; Vector3 angVel = Van.BodyAngularVelocity; // Скорости Rigidbody водителя.
            float steer = Mathf.Clamp(Van.SteerSmoothNow / VanRig.MaxSteerAngleDegrees, -1f, 1f); // Фактический угол колёс.
            float speed = linVel.magnitude; // Модуль скорости.
            if (IsServerSide) BroadcastVehiclePoseFromHost(pos, rot, linVel, angVel, steer, speed, false); // Хост-водитель → клиентам.
            else SubmitVehiclePoseServerRpc(pos, rot, linVel, angVel, steer, speed, false); // Клиент-водитель → серверу → всем.
        }

        // Хост-водитель: кэшируем позу и рассылаем клиентам снимок (включая финальный snap при телепорте/остановке).
        void BroadcastVehiclePoseFromHost(Vector3 pos, Quaternion rot, Vector3 linVel, Vector3 angVel, float steer, float speed, bool snap)
        {
            if (!IsServerSide) return; // Только сервер.
            _serverPoseValid = true; _serverPosePos = pos; _serverPoseRot = rot; // Кэш для финального снимка.
            ApplyVehiclePoseClientRpc(pos, rot, linVel, angVel, steer, speed, ++_poseSeqOut, snap); // Всем клиентам.
        }

        void Update()
        {
            if (!IsNetworkActive || Van == null) return; // Нет активной сессии/броневика.
            RefreshLocalAuthorityState(); // Постоянно держим локальную физику только у водителя-владельца.
            bool localDriver = IsDriverOwner && Van.World != null && Van.World.Player != null && Van.World.Player.Mode == PlayerMode.Driving && !Van.World.Player.IsDead; // v1.66: строго водитель-владелец.
            if (!localDriver) // Пассажиры/наблюдатели: физика выключена, кузов ведёт наша интерполяция.
            {
                Van.EnforceRemoteKinematic(); _poseSendTimer = 0f; return; // Ничего не отправляем.
            }
            _poseSendTimer -= Time.unscaledDeltaTime; // v1.66: ~30 Гц снимки позиции/поворота/скорости.
            if (_poseSendTimer <= 0f) { _poseSendTimer = PoseSendInterval; SendLocalVehiclePose(); } // Отправка снимка позы.
            _driveSendTimer -= Time.unscaledDeltaTime; if (_driveSendTimer > 0f) return; // 20 Гц.
            _driveSendTimer = DrivingSendInterval; // Следующий тик.
            float steer = Mathf.Clamp(Van.SteerSmoothNow / VanRig.MaxSteerAngleDegrees, -1f, 1f); // Фактический угол передних колёс -1..1 (идентичен у всех).
            float throttle = Van.EngineThrottleInput; // Газ.
            float speed = Van.SpeedMps; // Скорость.
            float load = Van.EngineAudioLoad01; // Обороты/нагрузка.
            byte flags = (byte)(((Van.EngineRunning || Van.EngineAudioRunning) ? 1 : 0) | (Van.BoostActive ? 2 : 0)); // Двигатель/форсаж.
            bool hb = Van.HandbrakeOn; bool hbT = Van.HandbrakeThrottleHeld; // Ручник и газ на ручнике.
            if (IsServerSide) SetDrivingState(steer, throttle, speed, load, flags, hb, hbT); // Хост-водитель пишет напрямую.
            else SubmitDrivingStateServerRpc(steer, throttle, speed, load, flags, hb, hbT); // Клиент-водитель шлёт серверу.
        }
    }
}
