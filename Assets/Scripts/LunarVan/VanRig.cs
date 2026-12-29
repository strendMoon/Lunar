using System.Collections.Generic; // List/IReadOnlyList для бронеокон.
using Unity.Netcode; // v1.42: NetworkManager (прокси игроков в авто-двери на сервере).
using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Keyboard.current.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Большой жилой фургон (в духе RV из RV There Yet): шасси на лучевой подвеске, просторный салон,
    /// открытая боковая дверь со ступенями (вход/выход без клавиш), камера водителя от первого лица с обзором мышью,
    /// зеркала-экраны и радио. Конструкция собрана из примитивов; модели RV There Yet не копируются.
    /// </summary>
    [DefaultExecutionOrder(-100)] // v1.66: сетевая интерполяция кузова в LateUpdate выполняется до камеры пассажира (PlayerRig.LateUpdate).
    public class VanRig : MonoBehaviour
    {
        // --- Публичные ссылки/состояние ---
        public WorldBootstrap World; // Мир.
        public bool InputEnabled; // Разрешён ввод вождения.
        public bool DriverAtWheel => World != null && World.Player != null && World.Player.Mode == PlayerMode.Driving; // v1.37: локальный игрок сидит за рулём.
        public bool ControlBlocked; // v1.14: локальный ввод заблокирован меню (кооп-пауза) без парковки/остановки физики фургона.
        public bool LaunchLocked; // Блокировка на время взлёта.
        public bool SideDoorClosed { get; private set; } = true; // Закрыта ли сдвижная дверь (авто-логика).
        public bool FuelLoaded; // Заправлен ли орбитальный модуль.
        public bool OrbitalModuleInstalled = true; // Модуль установлен (в прототипе сразу).
        public float SpeedMps => _rb != null ? _rb.linearVelocity.magnitude : 0f; // Скорость.
        public Vector3 BodyLinearVelocity => _rb != null ? _rb.linearVelocity : Vector3.zero; // v1.66: линейная скорость Rigidbody водителя (для сети).
        public Vector3 BodyAngularVelocity => _rb != null ? _rb.angularVelocity : Vector3.zero; // v1.66: угловая скорость Rigidbody водителя (для сети).
        public float SteerSmoothNow => _steerSmooth; // Сглаженный угол передних колёс, градусы (для сети — нормируется при отправке).
        public float SteerInputNow => _steer; // v1.05: нормированный ввод руля -1..1 после сглаживания (синхронно ведёт руль и руки).
        public bool RemoteDriven => _remoteDriven; // Управляется сетевым снимком водителя (не локальным вводом).
        public VanNetworkSync NetSync { get; private set; } // v1.42: сетевой компонент броневика (NetworkObject/NetworkTransform/NetworkVariable).
        public bool NetworkSyncActive => NetSync != null && NetSync.IsNetworkActive; // v1.42: активна ли серверная синхронизация (кооп-сессия).
        public bool NetworkIsServer => NetworkSyncActive && NetSync.IsServerSide; // v1.42: мы сервер/хост.
        internal void SetNetworkSync(VanNetworkSync sync) { NetSync = sync; } // v1.42: привязка из VanNetworkSync.BindVan.
        // v1.10: ручник и физика восхождения (для HUD/сети/тестов).
        public bool HandbrakeOn => _handbrakeLatched; // Ручник затянут.
        // v1.56: рабочий тормоз (удержание Space/KeyCode.Space за рулём) — действует на все 4 колеса, не конфликтует с ragdoll/прыжком.
        public const float ServiceBrakeForceMax = 32000f; // Суммарная тормозная сила рабочего тормоза, Н (4 × 8000 Н).
        public bool ServiceBrakeHeld => _serviceBrakeHeld; // Удерживается ли Space (рабочий тормоз активен).
        public float BrakeInput => _serviceBrakeHeld ? 1f : 0f; // 0..1 — ввод рабочего тормоза (для HUD/тестов/сети).
        public bool HandbrakeThrottleHeld => _handbrakeLatched && (RemoteDriven ? _remoteHandbrakeThrottle : (InputEnabled && !_parked && Mathf.Abs(_throttle) > 0.06f)); // Газ на затянутом ручнике (колёса стоят, двигатель раскручивается).
        public float Uphill01 { get; private set; } // v1.10: нормированный подъём впереди 0..1 (1 = уклон ≥10%).
        public float CurrentTorqueBoost { get; private set; } = 1f; // v1.10: применённый множитель низкооборотистого момента × подъём.
        public float CurrentGripMu { get; private set; } = 1f; // v1.10: текущее продольное сцепление шин (Forward Friction).
        public AudioSource HandbrakeSource => _handbrakeSource; // v1.10: 3D-источник трещотки ручника (SFX).
        // --- v1.13: проезд по мостам (тряска кабины, гул и скрип деревянно-металлических пролётов) ---
        public bool OnBridge { get; private set; } // Фургон сейчас на мосту.
        public int CurrentBridgeIndex { get; private set; } = -1; // Номер моста (−1 — не на мосту).
        public float BridgeShakeAmount { get; private set; } // Текущая сила тряски 0..1 (для камеры/тестов).
        public int BridgeCreakPlays { get; private set; } // Сколько раз проигран скрип моста (диагностика/тесты).
        public AudioSource BridgeRumbleSource => _bridgeRumbleSource; // 3D-петля гула моста (SFX).
        public AudioSource BridgeCreakSource => _bridgeCreakSource; // 3D-источник скрипа (SFX).
        public int HandbrakeSoundPlays { get; private set; } // v1.10: сколько раз проиграна трещотка (тесты).
        public Camera CockpitCamera => _cockpitCamera; // Камера водителя.
        // v0.51/v1.54: точки посадки водителя и переднего пассажира. DriverSeatAnchor — эталон (строго вперёд);
        // PassengerSeatAnchor — зеркальный по X и сдвинут вперёд (Z=2.02), чтобы спина/рюкзак не проваливались в спинку кресла; localRotation = identity.
        // PassengerEyeAnchor — реальная точка глаз/камеры сидящего пассажира (высота глаз 1.07 м от корня + 0.16 м вперёд перед визором).
        public const float DashboardDetailScale = 1.06f; // v1.37: мелкие детали приборки/консоли (кнопки, шкалы, тумблеры) чуть крупнее — читаются солиднее.
        public const float SeatBackShift = 0.24f; // v1.28: кресла водителя/пассажира отодвинуты назад от торпедо на 0.24 м (в диапазоне 0.22–0.28).
        public static readonly Vector3 DriverSeatAnchorLocalPosition = new Vector3(-0.68f, 2.89f, 1.95f); // v1.29: точка посадки/глаз водителя: +0.03 вверх и +0.07 вперёд от v1.28 (2.86, 1.88) — рюкзак и бёдра не проваливаются в спинку/подушку.
        public static readonly Vector3 DriverSeatLocalPosition = new Vector3(-0.68f, 1.345f, 1.81f); // v1.28: корень водительского кресла (PilotSeat) на полу 0.96; Z 2.05 − 0.24 = 1.81.
        public static readonly Vector3 PassengerSeatLocalPosition = new Vector3(0.68f, 1.345f, 1.81f); // v1.28: зеркально водительскому (X=+0.68, Z=1.81) — проход между креслами сохранён.
        public static readonly Vector3 DriverEyeAnchorOffset = new Vector3(0f, 0.05f, 0.08f); // v1.28: камера водителя чуть вперёд (+0.08 м) и вверх (+0.05 м) перед воротником скафандра.
        public static readonly Vector3 DriverEyeAnchorLocalPosition = DriverSeatAnchorLocalPosition + DriverEyeAnchorOffset; // v1.28: (-0.68, 2.91, 1.96) — точка глаз/камеры водителя (CockpitCamera).
        // v1.54: пассажирское кресло. Точка посадки сдвинута на +0.07 м вперёд относительно зеркала водителя (Z=2.02), чтобы спина и рюкзак
        // не проваливались в спинку кресла. Реальная высота глаз сидящего персонажа = 1.07 м от корня (Seated: HeadRoot 0.999 + 0.07),
        // а камера 1-го лица вынесена на 0.16 м вперёд по +Z перед визором шлема (PassengerEyeAnchor).
        public const float PassengerCameraForwardOffset = 0.16f; // Вынос камеры пассажира вперёд по +Z перед визором, м.
        public const float SeatedEyeHeight = 1.07f; // Высота глаз сидящего персонажа относительно корня тела, м (как в клипе Seated).
        public static readonly Vector3 PassengerBodyRootLocalPosition = new Vector3(0.68f, 1.27f, 2.02f); // Корень сидящего тела пассажира в осях фургона (сдвинут вперёд, спина/ранец не в спинке).
        public static readonly Vector3 PassengerSeatAnchorLocalPosition = new Vector3(0.68f, 2.89f, 2.02f); // Точка посадки пассажира (корень = anchor - up*VanEyeHeight = 1.27).
        public static readonly Vector3 PassengerEyeAnchorOffset = new Vector3(0f, SeatedEyeHeight, PassengerCameraForwardOffset); // Смещение камеры от корня сидящего тела: вверх на уровень глаз и вперёд 0.16 м.
        public static readonly Vector3 PassengerEyeAnchorLocalPosition = PassengerBodyRootLocalPosition + PassengerEyeAnchorOffset; // (0.68, 2.34, 2.18) — реальная точка глаз/камеры пассажира.
        public Transform DriverSeatAnchor => _driverSeatAnchor; // Точка посадки/глаз водителя (эталон).
        public Transform DriverEyeAnchor => _driverEyeAnchor; // v1.28: точка камеры водителя (чуть вперёд/вверх от посадочной точки, перед воротником).
        public Transform PassengerSeatAnchor => _passengerSeatAnchor; // Точка посадки пассажира (сдвинута вперёд v1.54).
        public Transform PassengerEyeAnchor => _passengerEyeAnchor; // v1.54: реальная точка глаз/камеры пассажира перед визором шлема.
        public Light[] Headlights => _headlights; // v0.65: четыре реальных Spot Light в круглых фарах на решётке — пробиваются сквозь пыльную бурю.
        public Vector3 PlanetUp => LunarMath.Up(transform.position, World.Planet.Center); // Нормаль планеты.

        // --- Физика ---
        Rigidbody _rb; // Твёрдое тело.
        readonly Transform[] _wheels = new Transform[4]; // Визуальные колёса.
        // v0.50: коллайдеры переднего капота/крыльев/бампера и шин (пеший игрок больше не проходит сквозь них).
        // Габариты сняты с детализированного FBX-кузова: капот/крылья/бампер x ±1.84, z 3.50…5.01, y 0.87…2.04;
        // нижняя грань 0.84 — на уровне бампера/рамы, z≥3.50 — с зазором от шины (сфера колеса заканчивается на z≈3.48).
        public static readonly Vector3 HoodColliderCenter = new Vector3(0f, 1.45f, 4.255f); // Центр коллайдера передней части.
        public static readonly Vector3 HoodColliderSize = new Vector3(3.68f, 1.22f, 1.51f); // Ширина 3.68, высота 1.22, длина 1.51.
        public const float WheelBodyRadius = 0.78f; // Радиус сферы коллайдера шины (визуальная шина FBX ~0.79 м).
        readonly SphereCollider[] _wheelBodyColliders = new SphereCollider[4]; // Сферические коллайдеры шин (слой WheelBody).
        BoxCollider _hoodCollider; // Отдельный BoxCollider капота/крыльев/переднего бампера.
        public BoxCollider HoodCollider => _hoodCollider; // Коллайдер передней части (для тестов/отладки).
        public SphereCollider[] WheelBodyColliders => _wheelBodyColliders; // Коллайдеры шин FL/FR/RL/RR (для тестов/отладки).
        // v1.37: твёрдые коллайдеры кресел и торпедо внутри салона. Габариты сняты с рендереров префабов; в PlayerRig персонаж
        // скользит по этим препятствиям, сохраняя свободный проход между водительским и пассажирским креслами.
        public struct CabinObstacle { public Vector2 Center; public Vector2 HalfExtents; public float MinY, MaxY; }
        readonly List<CabinObstacle> _cabinObstacles = new List<CabinObstacle>();
        public IReadOnlyList<CabinObstacle> CabinObstacles => _cabinObstacles; // Габариты препятствий в локальных осях фургона (XZ-проекция).
        readonly List<BoxCollider> _cabinSolidColliders = new List<BoxCollider>();
        public IReadOnlyList<BoxCollider> CabinSolidColliders => _cabinSolidColliders; // Твёрдые BoxCollider кресел/торпедо (не триггеры, слой CabinSolid).
        public const float HalfWiden = 0.25f; // Расширение борта в каждую сторону по X (итого +0.5 м).
        public const float DoorLandingX = 1.71f; // X центра порожка/площадки у двери после расширения кузова.
        // v0.33: колея расширена ещё на +0.25 м в каждую сторону (суммарно +0.50 м к базовой), чтобы при вывороте шины не заходили в кузов.
        public const float MountHalfTrackX = 1.58f; // Локальный |X| точек подвески/лучей (было 1.33).
        readonly Vector3[] _mounts = { new Vector3(-MountHalfTrackX, 0.92f, 2.70f), new Vector3(MountHalfTrackX, 0.92f, 2.70f), new Vector3(-MountHalfTrackX, 0.92f, -2.55f), new Vector3(MountHalfTrackX, 0.92f, -2.55f) }; // Точки подвески большого RV (колея +0.25 м наружу с каждой стороны).
        readonly bool[] _grounded = new bool[4]; // Касание земли.
        readonly float[] _spin = new float[4]; // Угол вращения колёс.
        float _throttle, _steer; // Ввод.
        bool _handbrakeLatched; // v1.10: ручник затянут (защёлка, переключается P; сохраняется после выхода водителя).
        bool _remoteHandbrakeThrottle; // v1.10: удалённый водитель жмёт газ при затянутом ручнике (для звука/состояния).
        bool _serviceBrakeHeld; // v1.56: Space удерживается водителем — рабочий тормоз на все колёса.
        float _handbrakeSoundCooldown; // v1.10: антидребезг звука трещотки.
        float _steerSmooth; // Сглаженный угол передних колёс.
        bool _steerReturning; // v1.06: клавиши поворота отпущены — руль и колёса плавно возвращаются в 0°.
        float _resetHold; // Удержание R.
        const float WheelRadius = 0.72f; // Радиус огромных колёс (визуал; физика подвески от радиуса не зависит).
        const float WheelOutset = 0.54f; // Насколько колесо вынесено наружу от точки луча подвески (открытая подвеска).
        public const float WheelCenterX = MountHalfTrackX + WheelOutset; // Итоговый |X| центра колеса: 2.12 м (было 1.87).
        public const float MaxSteerAngleDegrees = 25f; // v0.33: максимальный угол поворота передних колёс (было 28°; 25–30° без задевания арок/стенок).
        public const float FenderCenterY = 0.74f; // v0.33: арка приподнята (было 0.60) под верхнюю точку сжатия подвески.
        public const float FenderArcRadius = 0.94f; // Радиус дуги арки (было 0.87) — зазор до шины при полном сжатии.
        public const float FenderWidthX = 1.08f; // Ширина накладки арки по X (было 0.74) — перекрывает шину на полном вывороте.
        public const float SuspensionMaxWheelLocalY = 0.86f; // Визуальный предел подъёма центра колеса в локальных осях кузова (антипровал в арку/пол).
        const float SuspensionRest = 1.22f; // Максимальная длина луча подвески.
        const float SpringStiffness = 11000f; // Жёсткость пружины.
        const float SpringDamper = 3600f; // Демпфер (гасит колебания).
        const float DriveForce = 28000f; // Суммарная тяга (делится на 4 колеса; уверенный разгон тяжёлого RV; v1.05: сохранена для уверенной тяги в горку).
        const float LateralGrip = 9000f; // Боковое сцепление.
        // v1.10: уверенная тяга в горку без буксования (низкооборотистый момент + продольное сцепление шин на подъёмах).
        public const float LowRpmTorqueBoost = 1.40f; // +40% крутящего момента на малой скорости (|v| ≤ 1.5 м/с), плавно до 1.0 к 6 м/с.
        public const float UphillTorqueBoost = 1.25f; // Дополнительно до +25% тяги на подъёме (уклон 10%).
        public const float ForwardFrictionBase = 1.90f; // Продольное сцепление шин (Forward Friction) на ровной дороге (μ).
        public const float ForwardFrictionHillBoost = 0.90f; // Прибавка продольного сцепления на подъёме (до μ = 2.80 на уклоне 10%).
        public const float HillHoldDamping = 9000f; // Подхват на подъёме без газа: гасит скатывание назад на малой скорости, Н/(м/с).
        public const float HillHoldForceMax = 6000f; // Предел подхвата, Н.
        // v1.10: механический ручник (аналог brakeTorque на задние/все колёса; суммарная тормозная сила 22 кН ≈ 0.75g).
        public const float HandbrakeForceMax = 22000f; // Суммарная тормозная сила ручника, Н (22 кН ≈ 7.3 м/с² на 3000 кг — плавно, но уверенно).
        public const float HandbrakeRearShare = 0.32f; // Доля на каждое заднее колесо (2 × 0.32 = 64%).
        public const float HandbrakeFrontShare = 0.18f; // Доля на каждое переднее (2 × 0.18 = 36%; всего 100%).
        public const float HandbrakeStaticLockSpeed = 0.35f; // Ниже этой скорости — статическая фиксация на склоне (без дрожи).
        public const float HandbrakeStaticDamping = 20000f; // Жёсткость удержания на месте, Н/(м/с).
        const float AlignTorque = 160000f; // Выравнивание по нормали.
        const float AlignDamping = 22000f; // Гашение наклона.
        const float Downforce = 4500f; // Прижимная сила.
        public const float MaxSpeed = 14.4f; // v1.05: максимальная скорость снижена на 20% (было 18 м/с × 0.8 = 14.4 м/с).
        public const float BoostMaxSpeedMultiplier = 1.18f; // v1.05: форсаж поднимает предел в 1.18 раза (14.4 × 1.18 = 16.992 м/с = прежние 21.24 × 0.8).
        public const float SteerInputDamping = 4f; // v1.05: отклик руля на A/D и возврат в центр замедлены на 50% (было 8f → 4f).
        public const float FrontWheelSteerLerpRate = 4f; // v1.05: скорость интерполяции угла передних колёс замедлена на 50% (было 8f → 4f).
        public const float SteerReturnSeconds = 1.0f; // v1.06: автовозврат руля от полного выворота до центра за 1.0 с (0.9–1.2 с; ~1.3× быстрее активного поворота).
        public const float SteerReturnSpeed = 1f / SteerReturnSeconds; // v1.06: нормированная скорость возврата (1/с); MoveTowards без overshoot вокруг центра.
        public const float FrontWheelReturnSpeedDeg = MaxSteerAngleDegrees * SteerReturnSpeed; // v1.06: возврат передних колёс 25°/с — ровно 1.0 с от 25° до 0°.
        const float MaxReverse = 6f; // Задний ход.
        const float Gravity = 2.45f; // Гравитация Луны.

        // --- Дверь, ступени, камера, зеркала ---
        Transform _sideDoor; // Неподвижный корень дверного проёма (v0.52: больше не сдвигается вбок).
        BoxCollider _sideDoorInteractCollider; // v0.76: триггер нижней панели/ручки двери (SideDoor) для приоритетного Raycast-E.
        float _outsideOpenHold; // v0.76: короткое удержание двери открытой после E снаружи (пока игрок подходит).
        bool _holdClosedOutside; // v0.76: игрок закрыл дверь по E снаружи — не даём авто-двери сразу открыть её снова.
        Transform _upperDoorPanel, _lowerDoorPanel; // v0.52: верхняя/нижняя шарнирные створки складной двери.
        BoxCollider _upperDoorCollider, _lowerDoorCollider; // v0.52: коллайдеры створок (твёрдые в закрытом состоянии).
        Transform _stairsRoot; // Отдельный корень ступеней (не под Rigidbody, чтобы коллайдеры были статичными).
        readonly System.Collections.Generic.List<Collider> _stepColliders = new System.Collections.Generic.List<Collider>(); // Коллайдеры ступеней (включаются только когда ступени выдвинуты).
        float _stepsExtend; // 0 — ступени убраны под фургон, 1 — выдвинуты.
        readonly Transform[] _stepRoots = new Transform[3]; // Независимые ступени: [0] верхняя, [1] средняя, [2] нижняя.
        readonly Vector3[] _stepDeployed = new Vector3[3]; // Локальные позиции ступеней в разложенном виде.
        readonly Vector3[] _stepFolded = new Vector3[3]; // Локальные позиции ступеней в сложенном каскаде под порожком.
        readonly float[] _stepT = new float[3]; // Прогресс каждой ступени 0..1 (своя плавная интерполяция).
        float _stairsPhase; // Общая фаза трапа 0 (сложен) .. 1 (разложен); ступени идут с задержками от неё.
        Transform _landingRoot; // Неподвижный порожек на уровне пола у двери.
        readonly Transform[] _railSections = new Transform[6]; // Телескопические боковые направляющие: 2 стороны × 3 секции.
        readonly Vector3[] _railDeployed = new Vector3[6]; // Позиции секций направляющих в разложенном виде.
        readonly Vector3[] _railFolded = new Vector3[6]; // Позиции секций в сложенном виде под порожком.
        static readonly float[] StairStarts = { 0.00f, 0.25f, 0.52f }; // Фазы начала движения ступеней 1/2/3 при раскладывании.
        static readonly float[] StairEnds = { 0.44f, 0.73f, 1.00f }; // Фазы окончания движения ступеней 1/2/3.
        bool _manualDoorOpen; // Дверь открыта кнопкой изнутри (тогда ступени выезжают и снаружи никто не нужен).
        float _manualAwayTimer; // Таймер авто-закрытия двери, открытой изнутри, если игрок отошёл.
        bool _parked; // Фургон припаркован (физика заморожена, чтобы не уезжал сам).
        bool _coasting; // v0.39: плавный накат по инерции после выхода водителя из-за руля на скорости (до полной остановки).
        public bool Coasting => _coasting; // Идёт ли накат по инерции (для тестов/подсказок).
        // v0.32: удалённое управление движением (клиенты-не-водители плавно интерполируют кузов от водителя).
        bool _remoteDriven; Vector3 _remoteTargetPos; Quaternion _remoteTargetRot; Vector3 _remoteLinVel; float _remoteSteer; // Цели интерполяции.
        bool _networkRemote; // v1.42/v1.66: мы не водитель-владелец — кинематический кузов + плавная интерполяция сетевых снимков позы.
        // --- v1.66: буфер снимков позы кузова и плавная интерполяция для пассажиров/наблюдателей ---
        struct RemotePoseSnapshot { public Vector3 Pos; public Quaternion Rot; public Vector3 LinVel; public Vector3 AngVel; public float Steer; public float Speed; public float Time; }
        readonly List<RemotePoseSnapshot> _remotePoses = new List<RemotePoseSnapshot>(16); // Буфер последних снимков (локальное время приёма).
        bool _hasRemotePose; Vector3 _remotePoseCurrentPos; Quaternion _remotePoseCurrentRot; Vector3 _remotePoseSmoothVel; float _remotePoseSpeed; uint _lastRemotePoseSeq; bool _hasRemotePoseSeq; // Текущее интерполированное состояние.
        public const float RemotePoseInterpolationDelay = 0.06f; // v1.73: буфер интерполяции 0.05–0.07 с (при пинге 25 мс без секундного шлейфа).
        public const float RemotePoseMaxExtrapolation = 0.10f; // v1.73: лёгкая экстраполяция по скорости при пропуске пакета, сек.
        public const float RemotePoseMaxDistance = 30f; // Дальше — мгновенный snap (телепорт/новый спавн).
        public float RemotePoseSmoothTime = 0.06f; // v1.73: время сглаживания SmoothDamp позиции кузова 0.05–0.07 с.
        Quaternion _remotePoseTargetRot = Quaternion.identity; // v1.68: целевой поворот (считается в Update, применяется Slerp в LateUpdate).
        public bool RemotePoseReady => _networkRemote && _hasRemotePose; // v1.66: интерполяция активна (для тестов).
        public int RemotePoseBufferCount => _remotePoses.Count; // Сколько снимков в буфере (для тестов).
        public Vector3 RemotePoseVelocity => _remotePoseSmoothVel; // Текущая сглаженная скорость интерполяции (для тестов).
        float _remoteThrottle; byte _remoteEngineFlags; float _remoteEngineLoad; // v0.99: газ/работа/форсаж/нагрузка двигателя удалённого водителя (кооп).
        float _doorOpen; // 0 закрыта, 1 открыта.
        float _doorHold; // Таймер авто-закрытия.
        Transform _steeringWheel; // Пивот руля (вращается вокруг локальной Z).
        Transform _steeringColumn; // v0.74: удлинённый кожух рулевой колонки до новой ступицы.
        Transform _wheelTilt; // Наклонный узел рулевой колонки (в его локальных осях считаются точки хвата).
        // --- Бронированные окна и открытая подвеска ---
        readonly List<ArmorWindow> _armorWindows = new List<ArmorWindow>(); // Все интерактивные боковые окна (по 3 на борт).
        FrontArmorShutter _frontShutter; // v0.24: подвижные бронешторки лобового стекла.
        ArmorWindow _doorWindow; // v0.49: бронешторка окна входной боковой двери (движется вместе с дверью, включена в герметичность и сеть).
        RearViewMonitor _rearViewMonitor; // v0.49: компактный ретро-монитор камеры заднего вида в правом верхнем углу кабины.
        CockpitRadarScreen _radarScreen; // v0.24: ретро-экран «Радар / Ночное видение» на приборке.
        public IReadOnlyList<ArmorWindow> ArmorWindows => _armorWindows; // Публичный доступ к боковым окнам (тесты/радиация).
        public ArmorWindow DoorWindow => _doorWindow; // v0.49: окно-шторка входной двери.
        public bool DoorWindowOpen => _doorWindow != null && _doorWindow.IsOpen; // Открыта ли шторка окна двери.
        // v0.52: складная двухсекционная боковая дверь-гармошка (UpperDoorPanel на верхней петле + LowerDoorPanel на центральной).
        public const float DoorPanelHeight = 1.04f; // Высота каждой створки (половина двери 2.08 м).
        public const float DoorPanelWidth = 1.66f; // Ширина двери по Z (проём 1.66 м).
        public const float DoorPanelThickness = 0.16f; // Толщина блокирующего коллайдера створки по X.
        // v0.76: триггер окна/шторки двери — строго область стекла верхней створки (world y 2.05..2.81), не заходит на нижнюю панель (до 2.04).
        public const float DoorWindowColliderCenterY = 0.27f; // Относительно DoorArmorWindow (world y 2.16): центр стекла 2.43.
        public const float DoorWindowColliderHeight = 0.76f; // Высота по стеклу (local y −0.11..0.65 → world 2.05..2.81).
        public const float DoorWindowColliderWidth = 1.60f; // Ширина по стеклу двери (local z ±0.80).
        public const float DoorSplitLocalY = 0.01f; // Горизонтальная линия раздела ровно пополам (центр FBX-двери по Y, local -1.03…1.05).
        public const float DoorTopHingeLocalY = DoorSplitLocalY + DoorPanelHeight; // Верхняя петля у потолка проёма (local +1.05).
        public const float UpperDoorOpenAngle = 88f; // Поворот верхней створки наружу/вверх (козырёк ~85–90°).
        public const float LowerDoorFoldAngle = -170f; // Складывание нижней створки на центральной петле в обратную сторону.
        public const float DoorFoldSeconds = 0.95f; // Длительность открытия двери — синхронно с раскладыванием 3 ступеней (0.95 с).
        public Transform UpperDoorPanel => _upperDoorPanel; // Верхняя створка (шарнир у потолка дверного проёма).
        public Transform LowerDoorPanel => _lowerDoorPanel; // Нижняя створка (шарнир по центру с нижним краем верхней).
        public BoxCollider UpperDoorCollider => _upperDoorCollider; // Твёрдый коллайдер верхней створки (отключается при открытии).
        public BoxCollider LowerDoorCollider => _lowerDoorCollider; // Твёрдый коллайдер нижней створки (отключается при открытии).
        public float DoorOpenAmount => _doorOpen; // 0 — закрыта (единая плоскость), 1 — сложена в верхний козырёк.
        public RearViewMonitor RearView => _rearViewMonitor; // v0.49: монитор камеры заднего вида.
        public bool RearViewMonitorOn => _rearViewMonitor != null && _rearViewMonitor.IsOn; // Работает ли монитор (есть питание).
        public Camera RearViewCamera => _rearViewMonitor != null ? _rearViewMonitor.Camera : null; // Камера на корме.
        public RenderTexture RearViewRenderTexture => _rearViewMonitor != null ? _rearViewMonitor.RenderTexture : null; // RT монитора.
        public Transform RearViewMonitorRoot => _rearViewMonitor != null ? _rearViewMonitor.MonitorRoot : null; // Корень монитора в кабине.
        public FrontArmorShutter FrontShutter => _frontShutter; // Лобовые бронешторки (v0.24).
        public bool FrontShutterOpen => _frontShutter != null && _frontShutter.IsOpen; // Открыты ли лобовые шторки.
        public float FrontShutterOpenAmount => _frontShutter != null ? _frontShutter.OpenAmount : 0f; // Степень подъёма 0..1.
        public Transform FrontShutterTransform => _frontShutter != null ? _frontShutter.Moving : null; // Подвижный контейнер створок.
        public CockpitRadarScreen RadarScreen => _radarScreen; // Компонент ретро-экрана радара (v0.24).
        public bool RadarScreenOn => _radarScreen != null && _radarScreen.IsOn; // Включён ли экран радара.
        public Camera RadarCamera => _radarScreen != null ? _radarScreen.RadarCamera : null; // Камера радара на бампере.
        public RenderTexture RadarRenderTexture => _radarScreen != null ? _radarScreen.RenderTexture : null; // RT 320×240 Bilinear.
        public Transform RadarMonitorRoot => _radarScreen != null ? _radarScreen.MonitorRoot : null; // Корень монитора на приборке.
        public int WindowCount => _armorWindows.Count + (_frontShutter != null ? 1 : 0) + (_doorWindow != null ? 1 : 0); // Всего шторок: 6 боковых + дверная + лобовая система (v0.49).
        public int OpenWindowCount { get { int n = 0; for (int i = 0; i < _armorWindows.Count; i++) if (_armorWindows[i] != null && _armorWindows[i].IsOpen) n++; if (_frontShutter != null && _frontShutter.IsOpen) n++; if (_doorWindow != null && _doorWindow.IsOpen) n++; return n; } } // Сколько шторок открыто (боковые + дверная + лобовые).
        public int ClosedWindowCount => WindowCount - OpenWindowCount; // Сколько закрыто.
        public float WindowRadiationFraction => WindowCount > 0 ? (float)OpenWindowCount / WindowCount : 0f; // Доля радиации через открытые шторки (0..1), включая дверную и лобовые (v0.49).
        // v0.49: внутренний коллайдер-триггер салона для Particle Triggers бури (Inside = Kill) и Bounds-фильтра пыли.
        public BoxCollider StormCabinTrigger { get; private set; } // Триггер объёма салона (слой Default, не влияет на физику/шаги).
        public static readonly Vector3 StormCabinLocalCenter = new Vector3(0f, 2.05f, -0.35f); // Центр салона в локальных осях броневика.
        public static readonly Vector3 StormCabinLocalSize = new Vector3(3.02f, 2.16f, 7.20f); // Габариты салона (x ±1.51, y 0.97…3.13, z −3.95…3.25).
        Transform _visual; // Корень визуала броневика (сюда подключается детализированная модель FBX, v0.37).
        public LunarRoverExteriorBinder Exterior { get; private set; } // v0.37: привязка детализированной модели кузова/колёс/двери/ступеней/шторок (FBX Blender).
        Transform _suspensionRoot; // Контейнер видимой открытой подвески.
        readonly Transform[] _axleArm = new Transform[4]; // Верхние рычаги/полуоси к колёсам.
        readonly Transform[] _lowerArm = new Transform[4]; // Нижние рычаги подвески.
        readonly Transform[] _shockBody = new Transform[4]; // Корпуса амортизаторов (жёлтые).
        readonly Transform[] _shockRod = new Transform[4]; // Штоки амортизаторов.
        readonly Transform[] _shockRings = new Transform[12]; // Пружинные кольца на амортизаторах (по 3 на колесо).
        Mesh _shockRingMesh; // Общий меш кольца пружины.
        Camera _cockpitCamera; // Камера водителя.
        Transform _driverSeatAnchor, _passengerSeatAnchor, _driverEyeAnchor, _passengerEyeAnchor; // v0.51: точки посадки/глаз водителя и пассажира; v1.28/v1.54: + точки камер. водителя.
        readonly Light[] _headlights = new Light[4]; // v0.65: 4 круглые фары (внешняя/внутренняя слева и справа) — реальные Spot Lights из линз FBX-решётки.
        // Локальные координаты центров 4 круглых фар FBX-модели (Hull_Headlights: x ±1.245 / ±0.845, y 1.50, линза z≈4.94) — свет строго из линз.
        static readonly Vector3[] HeadlightLensLocalPositions = { new Vector3(-1.245f, 1.50f, 4.955f), new Vector3(-0.845f, 1.50f, 4.955f), new Vector3(0.845f, 1.50f, 4.955f), new Vector3(1.245f, 1.50f, 4.955f) };
        Camera[] _mirrorCameras = new Camera[3]; // Камеры зеркал.
        RenderTexture[] _mirrorTextures = new RenderTexture[3]; // Текстуры зеркал.
        Mesh[] _mirrorScreenMeshes = new Mesh[3]; // Меши экранов зеркал (с развёрнутыми по X UV).
        Material[] _mirrorScreenMats = new Material[3]; // Материалы экранов зеркал.

        public Transform LeftHandGrip { get; private set; } // v1.22: точка хвата левой руки на вращающемся руле (дочерняя SteeringWheel).
        public Transform RightHandGrip { get; private set; } // v1.22: точка хвата правой руки на вращающемся руле.
        bool _drivingViewActive; // Активен ли вид из кабины.
        public bool DrivingViewActive => _drivingViewActive; // Публичное чтение.

        // --- Верстак (крафт-терминал) внутри кабины ---
        Transform _workbenchRoot; // Корень 3D-модели верстака (дочерний корпусу броневика — движется вместе с машиной).
        Workbench _workbench; // Компонент-маркер для Raycast-взаимодействия.
        Light _wbLight; // Локальная подсветка верстака.
        GameObject _wbSparkGo; // Светящаяся «искра» анимации сборки.
        bool _wbCrafting; // Идёт ли анимация сборки.
        float _wbCraftT; // Время анимации сборки.
        float _wbBaseIntensity = 0.85f; // Базовая яркость подсветки верстака.
        Material _wbScreenMat; // Материал экрана (для лёгкой пульсации emission при сборке).
        public Transform WorkbenchTransform => _workbenchRoot; // Корень верстака (для звука и тестов).
        public Workbench Workbench => _workbench; // Маркер верстака.

        // --- Энергосистема, приборная панель, энергоприёмник, щиток и сбои (v0.17) ---
        public VehiclePowerSystem Power { get; private set; } // Энергосистема броневика (заряд/расход/кристаллы/сбои).
        public Transform DashboardRoot => _dashboardRoot; // Корень интерактивной приборной панели.
        public Transform CenterConsoleRoot => _centerConsoleRoot; // v0.43: корень центральной консоли с кнопками.
        public LunarCockpitBinder Cockpit { get; private set; } // v0.43: рантайм-биндер стилизованной ретро-кабины из FBX.
        public LunarInteriorBinder InteriorModules { get; private set; } // v0.44: рантайм-биндер 6 модулей салона из FBX.
        public Transform CassetteDeckRoot => InteriorModules != null ? InteriorModules.CassetteDeckRoot : null; // Кассетный плеер на стене.
        public Transform DynamoCrankRoot => InteriorModules != null ? InteriorModules.DynamoCrankRoot : null; // Блок ручной динамо.
        public Transform CrankHandle => InteriorModules != null ? InteriorModules.CrankHandle : null; // Дочерняя 3D-рукоятка динамо.
        public int RadioStation => _radioStation; // v0.44: текущая станция радио (0 выкл, 1/2 включено).
        public Transform SteeringWheelTransform => _steeringWheel; // Пивот руля (v0.20: эргономика водительского места).
        public Transform SideDoorTransform => _sideDoor; // v0.76: корень боковой двери (нижняя панель + ручка).
        public BoxCollider SideDoorInteractCollider => _sideDoorInteractCollider; // v0.76: триггер нижней панели/ручки двери (слой Interactable).
        public Transform SteeringTiltTransform => _wheelTilt; // Наклонный узел рулевой колонки.
        public Transform SteeringColumnTransform => _steeringColumn; // v0.74: удлинённый кожух колонки (дотянут до смещённой ступицы).
        public const float DashboardTiltDegrees = 50f; // Наклон приборной панели по локальной X (45–60°, лицом к водителю).
        public const float DashboardPanelWidth = 1.00f; // Ширина лицевой панели, м.
        public const float DashboardPanelHeight = 0.22f; // Высота лицевой панели, м.
        public const float SteeringWheelY = 2.12f; // v0.74: руль приподнят на +0.04 м (зазор над нижним бортиком торпедо 3–5 см).
        public const float SteeringWheelZ = 2.52f; // v0.74: узел руля сдвинут к водителю по локальной -Z на 0.08 м (было 2.60).
        public const float SteeringWheelTiltDegrees = 20f; // Наклон плоскости руля к водителю.
        public const float SteeringWheelRadius = 0.23f; // Радиус обода руля.
        public const float SteeringColumnBaseY = 1.90f, SteeringColumnBaseZ = 3.08f; // Ось рулевой колонки в FBX кабины (для стыковки удлинителя).
        public const float SteeringColumnFbxLength = 0.90f; // Длина штатной колонки FBX (цилиндр 0.90 м).
        public Transform GeneratorTransform => _generatorRoot; // Корень кристального энергоприёмника.
        public Transform FusePanelTransform => _fusePanelRoot; // Корень щитка предохранителей/диагностики.
        public bool HeadlightsOn => Power != null && Power.HeadlightsOn; // Тумблер внешних фар.
        public bool InteriorLightsOn => Power != null && Power.InteriorLightsOn; // Тумблер света салона.
        public bool CabinHermetic => OpenWindowCount == 0; // Все бронешторки закрыты — кабина герметична.
        public float CabinPowerLeak => Power != null ? Power.CabinProtectionLeak : 0f; // Утечка радиации при разряде батареи.
        public float GeneratorGlow => Power != null ? Power.GeneratorGlow : 0f; // Подсветка приёмника после зарядки.
        public Vector3 GeneratorLocalAnchor => _generatorRoot != null ? _generatorRoot.localPosition + new Vector3(-0.22f, 0.62f, 0f) : new Vector3(1.05f, 1.57f, -1.35f); // Точка звука/подсветки приёмника.
        public IReadOnlyList<VanInteriorInteractable> InteriorInteractables => _interactables; // Все интерактивные точки салона (для тестов).
        public VanInteriorInteractable ToggleHeadlightsInteractable => _toggleHeadlights; // Тумблер фар.
        public VanInteriorInteractable ToggleInteriorInteractable => _toggleInterior; // Тумблер света салона.
        public VanInteriorInteractable GeneratorInteractable => _generatorInteractable; // Энергоприёмник.
        public VanInteriorInteractable FusePanelInteractable => _fusePanelInteractable; // Щиток предохранителей.
        public Renderer HermeticLed => _hermeticLed; // Светодиод герметичности (для тестов).
        public Renderer LowBatteryLed => _lowBatteryLed; // v0.25: индикатор низкого заряда батареи (для тестов).
        public Renderer EmergencyDashStrip => _emergencyDashStrip; // v0.25: тусклая аварийная подсветка приборки (для тестов).
        public Light EmergencyDashLight => _emergencyDashLight; // v0.25: аварийный источник света приборки (для тестов).
        public bool LowBatteryWarningActive => Power != null && Power.chargePercent <= Power.lowBatteryWarningPercent + 0.001f; // v0.25: заряд <=20%.
        public bool LowBatteryBlinkOn { get; private set; } // v0.25: текущая фаза мигания индикатора низкого заряда.
        public bool EmergencyDashActive => Power != null && !Power.HasPower; // v0.25: батарея 0% — горит только тусклая аварийная подсветка приборки.
        public bool EngineStalled => Power != null && Power.EngineLocked; // v0.25: двигатель заглушен/заблокирован при 0%.
        public bool EngineRunning => Power != null && !Power.EngineLocked && InputEnabled && !_parked && !LaunchLocked; // v0.25: двигатель реально работает.
        public bool EngineLocked => EngineStalled; // Псевдоним для тестов/сети.
        public float EngineLoad01 => Power != null ? Power.EngineLoad01 : 0f; // v0.25: нагрузка двигателя 0..1 (для тестов/UI).
        public float EngineDrainPerSecond => Power != null ? Power.EngineDrainPerSecond : 0f; // v0.25: расход двигателя, %/с.
        public float LastDriveDrainPerSecond => Power != null ? Power.LastDrainPerSecond : 0f; // v0.25: суммарный расход, %/с.
        public Renderer GeneratorCoreRenderer => _generatorCore; // Кристалл приёмника (для тестов).
        public Renderer FuseLed => _fuseLed; // Светодиод щитка (для тестов).
        public Light[] InteriorLights => _interiorLights.ToArray(); // Лампы салона.
        public float HermeticAlarmPhase => _hermeticAlarmTimer; // Фаза мигания/писка тревоги (для тестов).
        public float GeigerLevel => _geigerLevel; // Текущее показание детектора радиации/бури 0..1.
        public float GeigerNeedleAngle => _geigerAngle; // Угол стрелки (для тестов).
        public Transform GeigerNeedleTransform => _geigerNeedle; // Стрелка детектора.
        public Transform HeadlightToggleLever => _toggleHeadlights != null ? _toggleHeadlights.Lever : null; // Рычажок тумблера фар.
        public Transform InteriorToggleLever => _toggleInterior != null ? _toggleInterior.Lever : null; // Рычажок тумблера света.
        public Transform WorkbenchRoot => _workbenchRoot; // Псевдоним для тестов планировки.
        // --- v0.21: механические кнопки/тумблеры (ЛКМ-Raycast), форсаж и гудок ---
        public IReadOnlyList<CockpitInteractiveButton> CockpitButtons => _cockpitButtons; // Все механические кнопки приборки, консоли и потолочной панели.
        public Transform OverheadShutterRoot => Cockpit != null && Cockpit.OverheadInstance != null ? Cockpit.OverheadInstance.transform : null; // v0.87: корень установленной потолочной панели.
        public const float BoostChargeCost = 8f; // Сколько % заряда батареи тратит форсаж.
        public const float BoostDurationSeconds = 2.5f; // Длительность импульса тяги, с.
        public const float BoostCooldownSeconds = 5f; // Перезарядка форсажа, с.
        public const float BoostMinChargePercent = 20f; // Минимальный заряд для включения форсажа, %.
        public const float BoostThrustMultiplier = 1.75f; // Множитель тяги при форсаже.
        public bool BoostActive => _boostTimeLeft > 0f; // Активен ли форсаж сейчас.
        public float BoostTimeLeft => _boostTimeLeft; // Остаток импульса, с.
        public float BoostCooldownLeft => _boostCooldownLeft; // Остаток перезарядки, с.
        public int BoostCount { get; private set; } // Сколько раз включали форсаж.
        public int HornCount => _hornCounter; // Счётчик гудков (синхронизируется по сети).
        public bool HornSounding => _hornTimeLeft > 0f; // Звучит ли гудок сейчас.
        public float HornTimeLeft => _hornTimeLeft; // Остаток гудка, с.
        public AudioSource HornSource => _hornSource; // 3D-источник гудка (для тестов/отладки).

        Transform _dashboardRoot, _centerConsoleRoot, _generatorRoot, _fusePanelRoot; // Корни новых модулей.
        readonly List<CockpitInteractiveButton> _cockpitButtons = new List<CockpitInteractiveButton>(); // Кнопки/тумблеры v0.21.
        readonly List<CockpitInteractiveButton> _overheadShutterButtons = new List<CockpitInteractiveButton>(); // v0.87: 10 кнопок потолочной панели бронешторок.
        public const int OverheadShutterButtonCount = 10; // v0.87: 6 боковых + лобовое + дверь + 2 мастер-кнопки.
        public IReadOnlyList<CockpitInteractiveButton> OverheadShutterButtons => _overheadShutterButtons; // v0.87: кнопки потолочной панели (для тестов/отладки).
        float _boostTimeLeft, _boostCooldownLeft; // Таймеры форсажа.
        AudioSource _hornSource; AudioClip _hornClip; int _hornCounter; float _hornTimeLeft; // 3D-гудок и его сетевой счётчик.
        readonly List<VanInteriorInteractable> _interactables = new List<VanInteriorInteractable>(); // Интерактивные точки салона.
        VanInteriorInteractable _toggleHeadlights, _toggleInterior, _generatorInteractable, _fusePanelInteractable; // Ключевые точки.
        readonly List<Light> _interiorLights = new List<Light>(); // Лампы внутреннего освещения.
        readonly List<Renderer> _ceilingStrips = new List<Renderer>(); // Потолочные светящиеся полосы (для мерцания).
        Material _cabinGlowMat; // Отдельный материал потолочных полос (мерцание через MaterialPropertyBlock).
        float _lastCabinStripK = -1f; // v1.11: последняя применённая яркость потолочных полос (кэш против лишних SetPropertyBlock каждый кадр).
        MaterialPropertyBlock _cabinMpb; // Блок свойств для мерцания.
        Renderer _hermeticLed, _passengerHermeticLed, _passengerPowerLed; Renderer _fuseLed, _generatorCore; Light _generatorLight; // Индикаторы и подсветка.
        Renderer _lowBatteryLed, _emergencyDashStrip; Light _emergencyDashLight; // v0.25: мигающий индикатор низкого заряда и тусклая аварийная подсветка приборки.
        Material _lowBatteryOnMat, _lowBatteryOffMat, _emergencyDashOnMat, _emergencyDashOffMat; // Материалы индикатора/аварийной подсветки (v0.25).
        float _geigerAngle; // Текущий угол стрелки детектора.
        Vector3 _generatorCoreBaseScale = Vector3.one; // Базовый масштаб кристалла приёмника.
        PulseGlow _hermeticPulse; // Пульс светодиода герметичности.
        Material _hermeticOnMat, _hermeticOffMat, _fuseOkMat, _fuseBadMat; // Материалы индикаторов.
        Transform _geigerNeedle; // Стрелка детектора.
        readonly List<Renderer> _chargeSegments = new List<Renderer>(); // Сегменты индикатора заряда батареи.
        Material _chargeFullMat, _chargeMidMat, _chargeLowMat, _chargeOffMat; // Материалы сегментов.
        Material _generatorCoreMat, _generatorCoreOffMat; // Материалы кристалла приёмника.
        float _hermeticAlarmTimer; // Таймер мигания/писка при открытых шторках.
        float _geigerLevel; // 0..1 показание детектора.
        float _geigerTickTimer; // Таймер треска Гейгера.
        int _quirkWindowIndex = -1; // Окно, приоткрытое сбоем.
        bool _quirkWasOpen; // Было ли окно открыто до сбоя.
        float _cabinFlicker; // Текущий коэффициент мерцания света салона.
        float _headlightFlicker; // Текущий коэффициент мерцания фар при сбое.
        float _detectorRng; // Детерминированный шум для треска Гейгера.

        // --- Звук броневика (группа SFX, кроме радио — группа Music) ---
        AudioSource _engineSource, _stairsSource; // Двигатель, сервопривод трапа (звук трения/шорканья колёс удалён v1.70).
        AudioClip _engineClip, _stairsClip; // Клипы из AudioLibrary.
        AudioSource _handbrakeSource; AudioClip _handbrakeClip; // v1.10: механическая трещотка ручника (3D, SFX).
        AudioSource _bridgeRumbleSource, _bridgeCreakSource; AudioClip _bridgeRumbleClip, _bridgeCreakClip; float _bridgeCreakTimer; bool _bridgeCameraOffsetApplied; // v1.13: гул/скрип и тряска камеры на мостах.
        float _prevStepsExtend; bool _stairsWasMoving; // Для запуска звука сервопривода при начале движения ступеней.
        public AudioSource EngineSource => _engineSource; // Двигатель (SFX, 3D).
        // --- v0.99: основной звук двигателя (Assets/Audio/Vehicle/EngineLoop/sound_machine_loop.wav, Crossfade Loop), обороты и шумоизоляция кабины ---
        public const float EngineIdlePitch = 0.92f; // Холостой ход: ровное урчание (0.90–0.95).
        public const float EngineDrivePitchMax = 1.42f; // Разгон на полном газу/скорости: 1.35–1.45.
        public const float EngineBoostPitch = 1.60f; // Форсаж: кратковременный подъём до 1.60.
        public const float EngineIdleVolume = 0.65f; // Базовая громкость холостого хода (65%).
        public const float EngineDriveVolumeMax = 0.95f; // Громкость при разгоне (до 95%).
        public const float EngineBoostVolume = 1.0f; // Форсаж: +мощность (100%).
        public const float EngineOpenCutoffHz = 22000f; // Снаружи: LowPass полностью открыт.
        public const float EngineCabinCutoffHz = 650f; // Герметичная кабина (дверь + все шторки закрыты): глухой рокот 550–750 Гц.
        public const float EngineCabinBrightCutoffHz = 2500f; // В салоне при открытой двери/шторках: звонче, до ~2500 Гц.
        public const float EngineCabinVolumeScale = 0.468f; // v1.40: 60% от прежних 0.78 — громкость двигателя в герметичной кабине снижена на 40% (комфортно для голосового чата/диалогов).
        public const float EngineCabinOpenVolumeScale = 0.54f; // v1.40: 60% от прежних 0.90 — в салоне с открытой дверью/шторками.
        public const float EngineFilterFadeSeconds = 0.9f; // Плавность перехода частоты среза между улицей/салоном.
        public const float EnginePitchLerpUpRate = 4.5f; // Скорость роста оборотов (1/с, экспоненциальное сглаживание).
        public const float EnginePitchLerpDownRate = 2.6f; // Скорость сброса оборотов к холостым.
        public const float EngineVolumeLerpUpRate = 2.6f; // Скорость нарастания громкости.
        public const float EngineVolumeLerpDownRate = 2.2f; // Скорость затухания (заглушен/разряжена батарея): плавно до нуля ~2 с.
        public const float EngineAudioSpeedNorm = 12f; // Скорость, соответствующая speedN = 1 для оборотов.
        AudioLowPassFilter _engineLowPass; // v0.99: шумоизоляция салона (LowPass на источнике двигателя).
        float _enginePitch = EngineIdlePitch; // Сглаженный pitch.
        float _engineVolume; // Сглаженная базовая громкость (до приглушения салоном), 0..1.
        float _engineVolMult = 1f; // Множитель громкости салона (1 снаружи, 0.90/0.78 внутри).
        float _engineCutoff = EngineOpenCutoffHz; // Текущая частота среза LowPass, Гц.
        public AudioLowPassFilter EngineLowPass => _engineLowPass; // LowPass источника двигателя (для тестов/отладки).
        public float EngineAudioPitch => _enginePitch; // Текущий сглаженный pitch двигателя.
        public float EngineAudioBaseVolume => _engineVolume; // Базовая громкость (65% холостой, 95% разгон, 100% форсаж) без приглушения салоном.
        public float EngineAudioVolume => _engineSource != null ? _engineSource.volume : 0f; // Фактическая громкость источника с учётом салона.
        public float EngineAudioCutoffHz => _engineCutoff; // Текущая частота среза LowPass, Гц.
        public float EngineCabinVolumeScaleNow => _engineVolMult; // Текущий множитель громкости салона.
        public bool EngineCabinInside { get; private set; } // Игрок сейчас в салоне (InVan/Driving).
        public bool EngineCabinSealed { get; private set; } // Кабина герметична: игрок внутри, дверь и все шторки закрыты.
        public bool EngineAudioMuffled => EngineCabinSealed; // Глухой режим двигателя (550–750 Гц).
        public bool EngineAudioRunning { get; private set; } // Звук двигателя сейчас активен (двигатель заведён и не заглушен).
        public bool EngineAudioBoost { get; private set; } // Обороты подняты форсажем (1.60).
        public float EngineAudioLoad01 { get; private set; } // Текущая нагрузка/обороты 0..1 (синхронизируется по сети).
        public float EngineThrottleInput => _remoteDriven ? _remoteThrottle : _throttle; // Газ водителя (локальный или удалённый) для сети.
        public AudioSource StairsSource => _stairsSource; // Сервопривод трапа (SFX, 3D).
        public AudioSource RadioSource => _radioSource; // Радио (Music).

        // --- Радио ---
        AudioSource _radioSource; // Источник.
        readonly AudioClip[] _radioClips = new AudioClip[2]; // Тишина FM, Волна 666.
        int _radioStation; // 0 выкл, 1/2 станции.
        // v0.44: см. публичное свойство RadioStation ниже (для анимации кассетного плеера).

        // Создаёт фургон: визуал, физику, ступени, зеркала, радио.
        public static VanRig Create(Transform parent, WorldBootstrap world, Vector3 worldPos, Vector3 up, Vector3 forward)
        {
            GameObject root = new GameObject("LunarHauler"); // Корневой объект (экспедиционный луноход «Полярный»).
            root.transform.SetParent(parent, false); // В Actors.
            root.layer = Layers.Van; // Слой.
            VanRig van = root.AddComponent<VanRig>(); // Логика.
            BuildVanOn(van, root, world, worldPos, up, forward); // v0.58: общая сборка (рантайм и Edit Mode prefab).
            return van; // Готово.
        }

        // v0.58: сборка броневика на УЖЕ существующем объекте root (используется и Create(), и Editor-запеканием префаба LunarRover.prefab).
        public static VanRig CreateOn(GameObject root, WorldBootstrap world, Vector3 worldPos, Vector3 up, Vector3 forward, bool editorBake = false)
        {
            root.layer = Layers.Van; // Слой.
            VanRig van = root.GetComponent<VanRig>(); if (van == null) van = root.AddComponent<VanRig>(); // Логика.
            BuildVanOn(van, root, world, worldPos, up, forward, editorBake); // Сборка.
            return van; // Готово.
        }

        static void BuildVanOn(VanRig van, GameObject root, WorldBootstrap world, Vector3 worldPos, Vector3 up, Vector3 forward, bool editorBake = false)
        {
            VanNetworkSync sync = VanNetworkSync.EnsureOn(root); // v1.42: NetworkObject + ClientNetworkTransform + VanNetworkSync на корне броневика.
            van.NetSync = sync; // Ссылка на сетевой компонент.
            root.transform.position = worldPos; // Позиция.
            root.transform.rotation = Quaternion.LookRotation(forward, up); // Ориентация по нормали.
            van.World = world; // Мир.
            van.BuildVisuals(); // Кузов и салон (расширенный +0.5 м, 2 передних кресла, модули, приборка).
            van.BuildReflectionProbes(); // v0.59: Realtime Reflection Probes салона (Box Projection) и экстерьера (отражения для стекла/визора/хрома).
            van.BuildVehicleSystems(); // Энергосистема, тумблеры, индикаторы и подписки на сбои.
            van.BuildPhysics(); // Rigidbody + коллайдер.
            van.BuildStairs(); // Ступени (отдельный объект, слой Step).
            van.BuildMirrors(); // Боковые зеркала (задний вид выводится на ретро-монитор в кабине).
            van.BuildRearViewMonitor(); // v0.49: ретро-монитор камеры заднего вида в правом верхнем углу кабины (питание VehiclePowerSystem).
            van.BuildRadio(); // Радио (группа Music).
            van.BuildVehicleAudio(); // Двигатель, подвеска и сервопривод трапа (группа SFX).
            van.BuildInteriorTrigger(); // Триггер «внутри кабины» для определения поверхности шагов (Raycast вниз).
            van.BuildStormCabinTrigger(); // v0.49: внутренний коллайдер-триггер салона для защиты от частиц бури.
            van.SyncStairs(); // Ступени на место.
            van.BindExteriorModel(); // v0.37: подключаем детализированную модель из FBX к существующим пивотам/коллайдерам/скриптам (ступени уже синхронизированы).
            van.BuildWheelBodyColliders(); // v0.50: сферические коллайдеры шин Wheel_FL/FR/RL/RR на слое WheelBody (сталкиваются с пешим игроком, игнорируют кузов/рельеф).
            van.BindCockpitModel(); // v0.43: стилизованная ретро-торпеда/руль/ЭЛТ-корпус из FBX поверх старых примитивов (интерактив сохранён).
            van.BuildOverheadShutterControls(); // v0.87: 10 интерактивных кнопок на потолочной панели бронешторок (коллайдеры слоя Cockpit, LED, ЛКМ/E, сеть).
            van.BindInteriorModules(); // v0.44: 6 стилизованных модулей салона (верстак, генератор, динамо, кассета, щиток, кресла).
            van.BuildCabinColliders(); // v1.37: точные твёрдые коллайдеры кресел и торпедо по габаритам их префабов.
            van.SetParked(true); // Сразу паркуем: без водителя фургон стоит как вкопанный.
        }

        // v1.42: при уничтожении броневика убираем его отдельный корень ступеней (создаётся вне корня, чтобы не входить в Rigidbody).
        void OnDestroy()
        {
            if (_stairsRoot != null) Destroy(_stairsRoot.gameObject);
        }

        // Строит тяжёлый индустриальный лунный броневик с закрытым корпусом: массивное шасси, высокая бронекабина,
        // грубые сварные швы, выступающие колёсные арки, открытая подвеска с амортизаторами, огромные колёса с протектором,
        // защищённое лобовое остекление, крупные зеркала и 6 бронеокон со своими шторками (по 3 на борт).
        // Компоновка салона, боковая дверь, ступени, руль, камера, зеркала и физика сохранены без изменений логики.
        // v0.59: Reflection Probes (только визуал): внутри салона — Box Projection 2.6×1.9×5.2 м вокруг приборки/кресел,
        // снаружи у броневика — большая кубическая карта (небо/рельеф/фары). Рендерятся периодически из GraphicsPolish.
        void BuildReflectionProbes()
        {
            if (transform.Find("ReflectionProbe_Cabin") == null) // Ещё не созданы (защита от повторного вызова).
            {
                GraphicsPolish.CreateProbe(transform, "ReflectionProbe_Cabin", new Vector3(0f, 2.28f, 0.45f), new Vector3(2.75f, 1.95f, 5.3f), true, true, 1.15f, 0.22f); // Салон: тёплый свет приборки/ламп в отражениях стекла и визора.
                GraphicsPolish.CreateProbe(transform, "ReflectionProbe_Exterior", new Vector3(0f, 2.7f, 0.2f), new Vector3(18f, 10f, 18f), false, false, 0.9f); // Снаружи у броневика: небо/рельеф/фары.
            }
        }

        void BuildVisuals()
        {
            Transform visual = RuntimeKit.Child("Visual", transform, Vector3.zero); // Контейнер визуала.
            _visual = visual; // v0.37: запоминаем корень визуала для подключения FBX-модели.
            Material hull = RuntimeKit.Lit("ArHull", new Color(0.42f, 0.48f, 0.52f), 0.35f, 0.34f); // Основные бронеплиты кабины (совпадает с дверью).
            Material plate = RuntimeKit.Lit("ArPlate", new Color(0.27f, 0.31f, 0.35f), 0.45f, 0.32f); // Стальные плиты.
            Material armor = RuntimeKit.Lit("ArArmor", new Color(0.12f, 0.15f, 0.18f), 0.45f, 0.30f); // Тяжёлая графитовая броня.
            Material hullLight = RuntimeKit.Lit("ArLight", new Color(0.62f, 0.67f, 0.70f), 0.25f, 0.36f); // Светлые панели/накладки.
            Material accent = RuntimeKit.Lit("ArAccent", new Color(0.08f, 0.58f, 0.74f), 0.35f, 0.42f, new Color(0.04f, 0.28f, 0.38f)); // Ледяной синий акцент.
            Material yellow = RuntimeKit.Lit("ArHazard", new Color(0.96f, 0.72f, 0.16f), 0.15f, 0.35f, new Color(0.30f, 0.20f, 0.03f)); // Спасательный жёлтый.
            Material dark = RuntimeKit.Lit("ArDark", new Color(0.05f, 0.06f, 0.08f), 0.25f, 0.25f); // Пластик/тёмный металл.
            Material tireMat = RuntimeKit.Lit("ArTire", new Color(0.035f, 0.04f, 0.045f), 0.0f, 0.12f); // Резина шин.
            Material metal = RuntimeKit.Lit("ArMetal", new Color(0.52f, 0.56f, 0.60f), 0.70f, 0.42f); // Металл.
            Material bolt = RuntimeKit.Lit("ArBolt", new Color(0.68f, 0.71f, 0.74f), 0.75f, 0.45f); // Болты/заклёпки.
            Material weld = RuntimeKit.Lit("ArWeld", new Color(0.55f, 0.57f, 0.58f), 0.60f, 0.26f); // Грубые сварные швы.
            Material interior = RuntimeKit.Lit("ArInterior", new Color(0.15f, 0.18f, 0.22f), 0.25f, 0.32f); // Тёмный композит салона.
            Material panel = RuntimeKit.Lit("ArPanel", new Color(0.60f, 0.65f, 0.68f), 0.30f, 0.36f); // Светлые панели салона.
            Material seatMat = RuntimeKit.Lit("ArSeat", new Color(0.08f, 0.34f, 0.43f), 0.05f, 0.28f); // Бирюзовые сиденья.
            Material glass = RuntimeKit.Glass("ArGlass", new Color(0.62f, 0.78f, 0.86f), 0.08f); // v1.37: заметно прозрачнее (alpha 0.16 → 0.08).
            Material glassFront = RuntimeKit.Glass("ArGlassFront", new Color(0.68f, 0.82f, 0.90f), 0.04f); // v1.37: лобовое стекло почти без затемнения (alpha 0.07 → 0.04).
            Material warmLight = RuntimeKit.Lit("ArHeadlight", new Color(1f, 0.92f, 0.78f), 0f, 0.3f, new Color(1.7f, 1.25f, 0.75f)); // Тёплые белые фары.
            Material cyanGlow = RuntimeKit.Lit("ArLed", new Color(0.40f, 0.92f, 1f), 0f, 0.35f, new Color(0.45f, 1.3f, 1.7f)); // Светодиоды и подсветка.
            Material tailMat = RuntimeKit.Lit("ArTail", new Color(0.85f, 0.10f, 0.08f), 0f, 0.3f, new Color(1.0f, 0.05f, 0.03f)); // Задние фонари.
            Material deck = RuntimeKit.Lit("ArDeck", new Color(0.12f, 0.14f, 0.17f), 0.25f, 0.25f); // Пол.
            Material lampClosed = RuntimeKit.Lit("ArLampClosed", new Color(0.85f, 0.12f, 0.08f), 0f, 0.3f, new Color(1.2f, 0.08f, 0.04f)); // Красный индикатор закрытой шторки.
            Material lampOpen = RuntimeKit.Lit("ArLampOpen", new Color(0.25f, 0.95f, 0.50f), 0f, 0.3f, new Color(0.2f, 1.1f, 0.5f)); // Зелёный индикатор открытой шторки.

            // --- Несущий закрытый корпус: пол, крыша, борта ниже окон (проём двери z 0.17…1.83 не тронут) ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Floor", visual, new Vector3(0f, 0.90f, -0.35f), new Vector3(3.06f, 0.10f, 7.5f), deck, Layers.Van, false); // Пол (верх на 0.95), ширина +0.5 м.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Roof", visual, new Vector3(0f, 3.31f, -0.25f), new Vector3(3.22f, 0.12f, 7.7f), hull, Layers.Van, false); // Крыша (низ ~3.25), ширина +0.5 м.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofArmor", visual, new Vector3(0f, 3.385f, -0.25f), new Vector3(3.06f, 0.04f, 7.4f), armor, Layers.Van, false); // Бронеплита поверх крыши.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LeftLower", visual, new Vector3(-1.58f, 1.40f, -0.25f), new Vector3(0.09f, 0.90f, 7.6f), hull, Layers.Van, false); // Левый борт ниже окон (+0.25 м наружу).
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightLowerFront", visual, new Vector3(1.58f, 1.40f, 2.69f), new Vector3(0.09f, 0.90f, 1.72f), hull, Layers.Van, false); // Правый борт впереди двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightLowerRear", visual, new Vector3(1.58f, 1.40f, -1.94f), new Vector3(0.09f, 0.90f, 4.22f), hull, Layers.Van, false); // Правый борт позади двери.
            // Броня, ледяные полосы и светлые жилки по бортам (в стиле двери).
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorL", visual, new Vector3(-1.635f, 1.10f, -0.25f), new Vector3(0.03f, 0.28f, 7.5f), armor, Layers.Van, false); // Броня слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorRFront", visual, new Vector3(1.635f, 1.10f, 2.69f), new Vector3(0.03f, 0.28f, 1.72f), armor, Layers.Van, false); // Броня справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorRRear", visual, new Vector3(1.635f, 1.10f, -1.94f), new Vector3(0.03f, 0.28f, 4.22f), armor, Layers.Van, false); // Броня справа сзади.
            RuntimeKit.Primitive(PrimitiveType.Cube, "AccentL", visual, new Vector3(-1.642f, 1.36f, -0.25f), new Vector3(0.028f, 0.075f, 7.42f), accent, Layers.Van, false); // Синяя полоса слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "AccentRFront", visual, new Vector3(1.642f, 1.36f, 2.69f), new Vector3(0.028f, 0.075f, 1.72f), accent, Layers.Van, false); // Синяя полоса справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "AccentRRear", visual, new Vector3(1.642f, 1.36f, -1.94f), new Vector3(0.028f, 0.075f, 4.22f), accent, Layers.Van, false); // Синяя полоса справа сзади.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TrimL", visual, new Vector3(-1.64f, 1.46f, -0.25f), new Vector3(0.024f, 0.028f, 7.3f), hullLight, Layers.Van, false); // Светлая жилка слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TrimRFront", visual, new Vector3(1.64f, 1.46f, 2.69f), new Vector3(0.024f, 0.028f, 1.72f), hullLight, Layers.Van, false); // Светлая жилка справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TrimRRear", visual, new Vector3(1.64f, 1.46f, -1.94f), new Vector3(0.024f, 0.028f, 4.22f), hullLight, Layers.Van, false); // Светлая жилка справа сзади.
            // Подоконные и надоконные бронепояса: закрывают корпус вокруг стёкол (окна — y 1.98…2.76).
            RuntimeKit.Primitive(PrimitiveType.Cube, "SillL", visual, new Vector3(-1.58f, 1.915f, -0.25f), new Vector3(0.10f, 0.13f, 7.6f), plate, Layers.Van, false); // Подоконник слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SillRFront", visual, new Vector3(1.58f, 1.915f, 2.74f), new Vector3(0.10f, 0.13f, 1.62f), plate, Layers.Van, false); // Подоконник справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SillRRear", visual, new Vector3(1.58f, 1.915f, -1.99f), new Vector3(0.10f, 0.13f, 4.12f), plate, Layers.Van, false); // Подоконник справа сзади.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HeaderL", visual, new Vector3(-1.58f, 2.90f, -0.25f), new Vector3(0.10f, 0.28f, 7.6f), plate, Layers.Van, false); // Надоконная балка слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HeaderRFront", visual, new Vector3(1.58f, 2.90f, 2.74f), new Vector3(0.10f, 0.28f, 1.62f), plate, Layers.Van, false); // Надоконная балка справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HeaderRRear", visual, new Vector3(1.58f, 2.90f, -1.99f), new Vector3(0.10f, 0.28f, 4.12f), plate, Layers.Van, false); // Надоконная балка справа сзади.

            // Грубые сварные швы по стыкам бронеплит (выступающие полосы + редкие «капли»).
            WeldLine(visual, "SideWeldL", new Vector3(-1.642f, 1.865f, -0.25f), new Vector3(0.035f, 0.04f, 7.45f), Vector3.zero, weld); // Шов по низу подоконника слева.
            WeldLine(visual, "SideWeldRFront", new Vector3(1.642f, 1.865f, 2.74f), new Vector3(0.035f, 0.04f, 1.55f), Vector3.zero, weld); // Шов справа спереди.
            WeldLine(visual, "SideWeldRRear", new Vector3(1.642f, 1.865f, -1.99f), new Vector3(0.035f, 0.04f, 4.05f), Vector3.zero, weld); // Шов справа сзади.
            WeldLine(visual, "ArmorSeamL", new Vector3(-1.654f, 1.24f, -0.25f), new Vector3(0.025f, 0.035f, 7.4f), Vector3.zero, weld); // Горизонтальный шов на броне слева.
            WeldLine(visual, "ArmorSeamRFront", new Vector3(1.654f, 1.24f, 2.69f), new Vector3(0.025f, 0.035f, 1.66f), Vector3.zero, weld); // Шов на броне справа спереди.
            WeldLine(visual, "ArmorSeamRRear", new Vector3(1.654f, 1.24f, -1.94f), new Vector3(0.025f, 0.035f, 4.16f), Vector3.zero, weld); // Шов на броне справа сзади.
            for (int side = -1; side <= 1; side += 2) // Вертикальные сварные швы на броне и стойках.
            {
                float sx = side * 1.646f; // Плоскость борта (расширена на +0.25 м).
                foreach (float z in new[] { -3.55f, -2.05f, -0.55f, 0.95f, 1.72f, 4.10f }) // Несколько поперечных швов.
                {
                    if (side > 0f && z > 0.10f && z < 1.90f) continue; // Не залепляем дверной проём.
                    WeldLine(visual, "SeamV", new Vector3(sx, 1.56f, z), new Vector3(0.035f, 0.62f, 0.035f), Vector3.zero, weld); // Вертикальный шов.
                }
            }

            // Стойки каркаса (позиции сохранены — окна и дверь встают между ними).
            RuntimeKit.Primitive(PrimitiveType.Cube, "LeftRoofRail", visual, new Vector3(-1.58f, 3.12f, -0.25f), new Vector3(0.10f, 0.16f, 7.6f), hull, Layers.Van, false); // Левая балка крыши.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightRoofRail", visual, new Vector3(1.58f, 3.12f, -0.25f), new Vector3(0.10f, 0.16f, 7.6f), hull, Layers.Van, false); // Правая балка крыши.
            float py = 2.52f, ph = 1.36f; // Центр и высота стоек.
            foreach (float side in new[] { -1.58f, 1.58f }) // Стойки слева и справа (расширенный каркас).
            {
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarA", visual, new Vector3(side, py, 3.52f), new Vector3(0.10f, ph, 0.16f), plate, Layers.Van, false); // Передняя.
                if (side < 0f) // Левая сторона.
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarB_L", visual, new Vector3(side, py, 1.50f), new Vector3(0.10f, ph, 0.12f), plate, Layers.Van, false); // Средняя.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarC_L", visual, new Vector3(side, py, -1.25f), new Vector3(0.10f, ph, 0.12f), plate, Layers.Van, false); // Задняя.
                }
                else // Правая сторона.
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarDoorFront", visual, new Vector3(side, py, 1.88f), new Vector3(0.10f, ph, 0.10f), plate, Layers.Van, false); // Край двери передний.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarDoorRear", visual, new Vector3(side, py, 0.12f), new Vector3(0.10f, ph, 0.10f), plate, Layers.Van, false); // Край двери задний.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarC_R", visual, new Vector3(side, py, -1.25f), new Vector3(0.10f, ph, 0.12f), plate, Layers.Van, false); // Задняя.
                }
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarD", visual, new Vector3(side, py, -3.97f), new Vector3(0.10f, ph, 0.16f), plate, Layers.Van, false); // Задняя угловая.
            }

            // --- Корма: тяжёлая броня, герметичная кормовая дверь-плита, жалюзи, фонари, буфер и сцепка ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearMain", visual, new Vector3(0f, 2.54f, -4.02f), new Vector3(3.16f, 1.36f, 0.10f), plate, Layers.Van, false); // Верхняя часть кормы (+0.5 м).
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearLower", visual, new Vector3(0f, 1.36f, -4.02f), new Vector3(3.16f, 1.00f, 0.10f), armor, Layers.Van, false); // Нижняя бронеплита.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearDoorPanel", visual, new Vector3(0f, 1.93f, -4.085f), new Vector3(1.92f, 1.98f, 0.075f), hull, Layers.Van, false); // Бронеплита кормовой двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearDoorTop", visual, new Vector3(0f, 2.94f, -4.115f), new Vector3(2.04f, 0.07f, 0.08f), weld, Layers.Van, false); // Верхний сварной шов двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearDoorBottom", visual, new Vector3(0f, 0.92f, -4.115f), new Vector3(2.04f, 0.07f, 0.08f), weld, Layers.Van, false); // Нижний сварной шов.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearDoorEdgeL", visual, new Vector3(-0.98f, 1.93f, -4.115f), new Vector3(0.07f, 2.02f, 0.08f), weld, Layers.Van, false); // Левый шов.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearDoorEdgeR", visual, new Vector3(0.98f, 1.93f, -4.115f), new Vector3(0.07f, 2.02f, 0.08f), weld, Layers.Van, false); // Правый шов.
            for (int k = 0; k < 2; k++) // Две тяжёлые петли.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RearHinge" + k, visual, new Vector3(-1.05f, 1.30f + k * 1.15f, -4.13f), new Vector3(0.13f, 0.30f, 0.09f), armor, Layers.Van, false); // Петля.
            for (int k = 0; k < 4; k++) // Болты по периметру двери.
            {
                AddBolt(visual, "RearBoltL" + k, new Vector3(-0.85f, 1.12f + k * 0.55f, -4.135f), new Vector3(90f, 0f, 0f), 0.07f, bolt); // Слева.
                AddBolt(visual, "RearBoltR" + k, new Vector3(0.85f, 1.12f + k * 0.55f, -4.135f), new Vector3(90f, 0f, 0f), 0.07f, bolt); // Справа.
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearViewSlit", visual, new Vector3(0f, 2.62f, -4.13f), new Vector3(1.42f, 0.16f, 0.025f), RuntimeKit.Glass("ArGlassRear", new Color(0.62f, 0.78f, 0.86f), 0.10f), Layers.Van, false); // Узкая смотровая щель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearViewFrameTop", visual, new Vector3(0f, 2.725f, -4.14f), new Vector3(1.54f, 0.055f, 0.075f), armor, Layers.Van, false); // Козырёк щели.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearViewFrameBot", visual, new Vector3(0f, 2.515f, -4.14f), new Vector3(1.54f, 0.055f, 0.075f), armor, Layers.Van, false); // Нижняя рамка.
            for (int k = 0; k < 5; k++) // Жалюзи вентиляции на двери.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RearVent" + k, visual, new Vector3(0f, 1.22f + k * 0.095f, -4.14f), new Vector3(1.48f, 0.045f, 0.055f), armor, Layers.Van, false, 0.3f, new Vector3(22f, 0f, 0f)); // Наклонная ламель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearHazardL", visual, new Vector3(-1.23f, 1.20f, -4.08f), new Vector3(0.30f, 0.11f, 0.025f), yellow, Layers.Van, false); // Жёлтая полоса слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearHazardR", visual, new Vector3(1.23f, 1.20f, -4.08f), new Vector3(0.30f, 0.11f, 0.025f), yellow, Layers.Van, false); // Жёлтая полоса справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailL", visual, new Vector3(-1.43f, 1.62f, -4.085f), new Vector3(0.12f, 0.56f, 0.05f), tailMat, Layers.Van, false); // Левый фонарь.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailR", visual, new Vector3(1.43f, 1.62f, -4.085f), new Vector3(0.12f, 0.56f, 0.05f), tailMat, Layers.Van, false); // Правый фонарь.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailGuardL", visual, new Vector3(-1.43f, 1.62f, -4.12f), new Vector3(0.035f, 0.62f, 0.035f), armor, Layers.Van, false); // Защитная планка фонаря слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailGuardR", visual, new Vector3(1.43f, 1.62f, -4.12f), new Vector3(0.035f, 0.62f, 0.035f), armor, Layers.Van, false); // Защитная планка фонаря справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearMarkerL", visual, new Vector3(-1.43f, 2.02f, -4.085f), new Vector3(0.12f, 0.07f, 0.035f), yellow, Layers.Van, false); // Верхний маркер слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearMarkerR", visual, new Vector3(1.43f, 2.02f, -4.085f), new Vector3(0.12f, 0.07f, 0.035f), yellow, Layers.Van, false); // Верхний маркер справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearRoofGrille", visual, new Vector3(0f, 3.03f, -4.06f), new Vector3(2.30f, 0.22f, 0.10f), armor, Layers.Van, false); // Короб жалюзи под крышей.
            for (int k = 0; k < 3; k++) // Три ламели кормового воздухозаборника.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RearRoofSlat" + k, visual, new Vector3(0f, 2.98f + k * 0.06f, -4.125f), new Vector3(2.12f, 0.028f, 0.04f), metal, Layers.Van, false); // Ламель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperRear", visual, new Vector3(0f, 0.94f, -4.26f), new Vector3(3.30f, 0.30f, 0.22f), armor, Layers.Van, false); // Задний силовой буфер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearHitch", visual, new Vector3(0f, 0.74f, -4.42f), new Vector3(0.28f, 0.22f, 0.26f), plate, Layers.Van, false); // Тягово-сцепное устройство.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "RearHitchPin", visual, new Vector3(0f, 0.74f, -4.50f), new Vector3(0.12f, 0.17f, 0.12f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 0f, 90f)); // Палец сцепки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearBumperStripeL", visual, new Vector3(-1.03f, 0.94f, -4.38f), new Vector3(0.42f, 0.07f, 0.025f), yellow, Layers.Van, false); // Жёлтая полоса буфера слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearBumperStripeR", visual, new Vector3(1.03f, 0.94f, -4.38f), new Vector3(0.42f, 0.07f, 0.025f), yellow, Layers.Van, false); // Жёлтая полоса буфера справа.

            // --- Передняя часть: тяжёлый нос, силовой бампер с лебёдкой, фары в бронекольцах и защищённое лобовое остекление ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "NoseLower", visual, new Vector3(0f, 1.30f, 3.94f), new Vector3(3.14f, 0.76f, 0.88f), armor, Layers.Van, false); // Нижняя часть носа (+0.5 м).
            RuntimeKit.Primitive(PrimitiveType.Cube, "NoseUpper", visual, new Vector3(0f, 1.82f, 3.84f), new Vector3(3.06f, 0.44f, 0.74f), hull, Layers.Van, false); // Верхняя часть носа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "NoseTop", visual, new Vector3(0f, 2.085f, 3.86f), new Vector3(3.02f, 0.07f, 0.72f), plate, Layers.Van, false, 0.3f, new Vector3(-9f, 0f, 0f)); // Наклонная бронеплита капота.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperFront", visual, new Vector3(0f, 0.92f, 4.42f), new Vector3(3.32f, 0.34f, 0.30f), armor, Layers.Van, false); // Передний силовой буфер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperSkid", visual, new Vector3(0f, 0.72f, 4.40f), new Vector3(3.20f, 0.10f, 0.34f), plate, Layers.Van, false, 0.3f, new Vector3(12f, 0f, 0f)); // Наклонная защитная плита снизу.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TowHookL", visual, new Vector3(-1.23f, 0.92f, 4.585f), new Vector3(0.18f, 0.12f, 0.08f), yellow, Layers.Van, false); // Жёлтая буксирная проушина слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TowHookR", visual, new Vector3(1.23f, 0.92f, 4.585f), new Vector3(0.18f, 0.12f, 0.08f), yellow, Layers.Van, false); // Жёлтая буксирная проушина справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperStripeL", visual, new Vector3(-0.77f, 0.80f, 4.575f), new Vector3(0.34f, 0.07f, 0.02f), yellow, Layers.Van, false); // Жёлтая полоса буфера слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperStripeR", visual, new Vector3(0.77f, 0.80f, 4.575f), new Vector3(0.34f, 0.07f, 0.02f), yellow, Layers.Van, false); // Жёлтая полоса буфера справа.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "WinchDrum", visual, new Vector3(0f, 1.18f, 4.48f), new Vector3(0.26f, 0.40f, 0.26f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 0f, 90f)); // Барабан лебёдки.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "WinchCable", visual, new Vector3(0f, 1.18f, 4.48f), new Vector3(0.20f, 0.42f, 0.20f), dark, Layers.Van, false, 0.2f, new Vector3(0f, 0f, 90f)); // Намотка троса.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WinchBracketL", visual, new Vector3(-0.44f, 1.18f, 4.48f), new Vector3(0.08f, 0.30f, 0.26f), armor, Layers.Van, false); // Кронштейн лебёдки слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WinchBracketR", visual, new Vector3(0.44f, 1.18f, 4.48f), new Vector3(0.08f, 0.30f, 0.26f), armor, Layers.Van, false); // Кронштейн справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Grille", visual, new Vector3(0f, 1.74f, 4.40f), new Vector3(1.40f, 0.36f, 0.08f), dark, Layers.Van, false); // Решётка радиатора.
            for (int k = 0; k < 4; k++) // Четыре ламели решётки.
                RuntimeKit.Primitive(PrimitiveType.Cube, "GrilleSlat" + k, visual, new Vector3(0f, 1.63f + k * 0.075f, 4.445f), new Vector3(1.28f, 0.028f, 0.04f), metal, Layers.Van, false); // Ламель.
            Mesh lampRing = BuildTorusMesh(0.19f, 0.028f, 24, 8); // Бронекольцо фары.
            for (int side = -1; side <= 1; side += 2) // Фары и их защита слева/справа.
            {
                string s = side < 0 ? "L" : "R"; // Суффикс.
                float hx = side * 1.25f; // X фары (расширенный кузов).
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Headlight" + s, visual, new Vector3(hx, 1.74f, 4.40f), new Vector3(0.34f, 0.04f, 0.34f), warmLight, Layers.Van, false, 0.35f, new Vector3(90f, 0f, 0f)); // Круглая фара.
                HxTorus("HeadlightRing" + s, visual, lampRing, cyanGlow, new Vector3(hx, 1.74f, 4.45f), Vector3.zero); // Синее кольцо.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HeadlightGuardV" + s, visual, new Vector3(hx - 0.09f, 1.74f, 4.47f), new Vector3(0.035f, 0.36f, 0.035f), armor, Layers.Van, false); // Вертикальный прут защиты.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HeadlightGuardV2" + s, visual, new Vector3(hx + 0.09f, 1.74f, 4.47f), new Vector3(0.035f, 0.36f, 0.035f), armor, Layers.Van, false); // Второй прут.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HeadlightGuardH" + s, visual, new Vector3(hx, 1.74f, 4.48f), new Vector3(0.38f, 0.035f, 0.035f), armor, Layers.Van, false); // Горизонтальный прут.
            }
            // v0.65: 4 реальных Spot Light строго из линз 4 круглых фар на решётке (внешние/внутренние слева и справа).
            // Тёплый янтарно-белый свет, угол 60° (в пределах 55–65°), лёгкий наклон вниз — капот не засвечивается,
            // а объёмные конусы-столбы (VolumetricBeam) полностью отключены (см. GraphicsPolish).
            for (int li = 0; li < HeadlightLensLocalPositions.Length; li++)
            {
                Vector3 lp = HeadlightLensLocalPositions[li]; bool outward = li == 0 || li == 3; // Внешние/внутренние.
                GameObject hlGo = new GameObject((outward ? (li == 0 ? "HeadlightBeamLOuter" : "HeadlightBeamROuter") : (li == 1 ? "HeadlightBeamLInner" : "HeadlightBeamRInner"))); // Имя источника.
                hlGo.transform.SetParent(visual, false); // Дочерний кузову (не скрывается биндером экстерьера).
                hlGo.transform.localPosition = lp; // Точно в центре линзы FBX (z чуть перед стеклом).
                hlGo.transform.localRotation = Quaternion.Euler(3.5f, Mathf.Sign(lp.x) * 1.2f, 0f); // Вперёд на дорогу, чуть вниз; без засветки капота.
                Light hl = hlGo.AddComponent<Light>(); // Компонент света.
                hl.type = LightType.Spot; hl.color = new Color(1f, 0.90f, 0.74f); hl.intensity = 2.6f; // Тёплый янтарно-белый свет.
                hl.range = 32f; hl.spotAngle = 60f; hl.innerSpotAngle = 33f; hl.shadows = LightShadows.None; // Угол 55–65°, мягкий конус без теней.
                _headlights[li] = hl; // Запоминаем (порядок: L-внешняя, L-внутренняя, R-внутренняя, R-внешняя).
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrontMarkerL", visual, new Vector3(-1.44f, 2.02f, 3.60f), new Vector3(0.14f, 0.06f, 0.05f), yellow, Layers.Van, false); // Жёлтый габарит слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrontMarkerR", visual, new Vector3(1.44f, 2.02f, 3.60f), new Vector3(0.14f, 0.06f, 0.05f), yellow, Layers.Van, false); // Жёлтый габарит справа.
            // Сварные швы на носу и капоте.
            WeldLine(visual, "NoseSeamTop", new Vector3(0f, 2.045f, 3.47f), new Vector3(3.0f, 0.04f, 0.035f), Vector3.zero, weld); // Шов под лобовым.
            WeldLine(visual, "NoseSeamL", new Vector3(-1.25f, 1.96f, 4.215f), new Vector3(0.04f, 0.36f, 0.035f), Vector3.zero, weld); // Вертикальный шов капота слева.
            WeldLine(visual, "NoseSeamR", new Vector3(1.25f, 1.96f, 4.215f), new Vector3(0.04f, 0.36f, 0.035f), Vector3.zero, weld); // Вертикальный шов капота справа.
            // Защищённое лобовое остекление: тяжёлая рама, центральная стойка, прозрачные стёкла и бронекозырёк.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WindshieldHeader", visual, new Vector3(0f, 3.14f, 3.53f), new Vector3(3.18f, 0.16f, 0.16f), armor, Layers.Van, false); // Верхняя балка лобового.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WindshieldBottom", visual, new Vector3(0f, 2.10f, 3.50f), new Vector3(3.08f, 0.10f, 0.14f), armor, Layers.Van, false); // Нижняя балка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WindshieldMullion", visual, new Vector3(0f, 2.62f, 3.50f), new Vector3(0.10f, 1.02f, 0.12f), armor, Layers.Van, false); // Центральная броневая стойка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WindshieldVisor", visual, new Vector3(0f, 3.075f, 3.62f), new Vector3(2.92f, 0.055f, 0.20f), armor, Layers.Van, false, 0.3f, new Vector3(-12f, 0f, 0f)); // Бронекозырёк.
            GlassPane(visual, "WindshieldGlassL", new Vector3(-0.905f, 2.62f, 3.52f), new Vector3(1.41f, 0.94f, 0.022f), glassFront); // Левое лобовое стекло.
            GlassPane(visual, "WindshieldGlassR", new Vector3(0.905f, 2.62f, 3.52f), new Vector3(1.41f, 0.94f, 0.022f), glassFront); // Правое лобовое стекло.
            for (int k = -3; k <= 3; k++) AddBolt(visual, "WindshieldBolt" + k, new Vector3(k * 0.42f, 2.10f, 3.575f), new Vector3(90f, 0f, 0f), 0.065f, bolt); // Болты нижней балки.
            BuildFrontArmorShutter(visual, armor, plate, yellow, bolt, weld, lampClosed, lampOpen); // v0.24: подвижные бронешторки лобового стекла (по умолчанию закрыты).

            // --- Приборная панель (низкая — дорога видна), синяя подсветка, светлые панели (расширена под новую кабину) ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Dashboard", visual, new Vector3(0f, 2.02f, 3.08f), new Vector3(3.0f, 0.3f, 0.58f), interior, Layers.Van, false); // Панель (+0.5 м).
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashTop", visual, new Vector3(0f, 2.19f, 3.0f), new Vector3(3.06f, 0.07f, 0.72f), armor, Layers.Van, false); // Верхняя накладка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashAmbient", visual, new Vector3(0f, 2.075f, 2.78f), new Vector3(2.65f, 0.022f, 0.022f), cyanGlow, Layers.Van, false); // Синяя линия подсветки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashPanelR", visual, new Vector3(1.27f, 2.02f, 2.78f), new Vector3(0.42f, 0.17f, 0.05f), panel, Layers.Van, false); // Светлая накладка пассажира.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RadioBox", visual, new Vector3(0.64f, 2.04f, 2.78f), new Vector3(0.36f, 0.16f, 0.08f), armor, Layers.Van, false); // Радио (сдвинуто правее приборной панели).
            RuntimeKit.Primitive(PrimitiveType.Cube, "RadioDisplay", visual, new Vector3(0.64f, 2.045f, 2.73f), new Vector3(0.22f, 0.06f, 0.012f), cyanGlow, Layers.Van, false); // Синий дисплей радио.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GloveBox", visual, new Vector3(-1.20f, 2.0f, 2.76f), new Vector3(0.55f, 0.2f, 0.06f), panel, Layers.Van, false); // Светлый бардачок.
            // Интерактивная физическая приборная панель: герметичность, детектор радиации/бури, заряд батареи, тумблеры фар и света.
            BuildDashboard(visual, armor, panel, metal, accent, cyanGlow, yellow, dark);
            BuildCockpitConsole(visual, armor, panel, metal, accent, cyanGlow, yellow, dark); // v0.21: центральная консоль с механическими кнопками (дверь, герметизация, сброс, форсаж, клаксон).
            BuildRadarMonitor(armor, panel, metal, accent, cyanGlow, yellow, dark); // v0.24: ретро-экран «Радар / Ночное видение» на наклонённой приборке.
            // Тумблеры и индикаторы на приборке (строятся внутри BuildDashboard).

            // --- Только ДВА передних кресла: водительское слева и пассажирское справа; задние сиденья и стол убраны ---
            BuildSeat(visual, "DriverSeat", DriverSeatLocalPosition, seatMat, armor, VanInteractKind.DriverSeat); // Водитель (слева, x=-0.68).
            BuildSeat(visual, "PassengerSeat", PassengerSeatLocalPosition, seatMat, armor, VanInteractKind.PassengerSeat); // v0.51: передний пассажир строго симметрично (x=+0.68) — центр кресла совпадает с PassengerSeatAnchor.
            BuildSeatAnchors(); // v0.51: DriverSeatAnchor (эталон) и зеркальный PassengerSeatAnchor для посадки/камеры пассажира.
            // Рабочая зона: пол размечен под свободное перемещение и модули; камбуз и грузовой шкаф сдвинуты к бортам.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WorkspaceMat", visual, new Vector3(0f, 0.956f, -1.35f), new Vector3(1.55f, 0.012f, 2.45f), dark, Layers.Van, false); // Нескользящее покрытие рабочей зоны.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WorkspaceMatStripeL", visual, new Vector3(-0.74f, 0.963f, -1.35f), new Vector3(0.045f, 0.008f, 2.35f), accent, Layers.Van, false); // Синяя направляющая слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WorkspaceMatStripeR", visual, new Vector3(0.74f, 0.963f, -1.35f), new Vector3(0.045f, 0.008f, 2.35f), accent, Layers.Van, false); // Синяя направляющая справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Kitchen", visual, new Vector3(-1.00f, 1.565f, -3.15f), new Vector3(1.05f, 1.2f, 0.85f), interior, Layers.Van, false); // Тумба камбуза у левого борта.
            RuntimeKit.Primitive(PrimitiveType.Cube, "KitchenTop", visual, new Vector3(-1.00f, 2.18f, -3.15f), new Vector3(1.13f, 0.08f, 0.92f), HxCabinetTop(), Layers.Van, false); // Металлическая столешница камбуза.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Sink", visual, new Vector3(-1.17f, 2.225f, -3.12f), new Vector3(0.46f, 0.025f, 0.38f), metal, Layers.Van, false); // Раковина.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Stove", visual, new Vector3(-0.64f, 2.225f, -3.20f), new Vector3(0.36f, 0.025f, 0.32f), dark, Layers.Van, false); // Плитка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoCrate", visual, new Vector3(1.04f, 1.565f, -3.15f), new Vector3(0.92f, 1.2f, 0.85f), panel, Layers.Van, false); // Светлый шкаф-контейнер у правого борта.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoLid", visual, new Vector3(1.04f, 2.18f, -3.15f), new Vector3(0.99f, 0.07f, 0.92f), accent, Layers.Van, false); // Синяя крышка-столешница.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoHandle", visual, new Vector3(1.04f, 1.56f, -2.71f), new Vector3(0.24f, 0.06f, 0.04f), metal, Layers.Van, false); // Ручка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoLatch", visual, new Vector3(1.04f, 1.77f, -2.70f), new Vector3(0.16f, 0.045f, 0.04f), yellow, Layers.Van, false); // Жёлтый замок.
            // Верстак-терминал встроен вдоль ЛЕВОЙ стены за водителем (не перекрывает окна и оставляет широкий центральный проход).
            BuildWorkbench(visual, armor, panel, metal, accent, cyanGlow, yellow, dark);
            // Кристальный энергоприёмник и щиток предохранителей — вдоль правой стены за дверью, заподлицо с полом и стеной.
            BuildGenerator(visual, armor, panel, metal, accent, cyanGlow, yellow, dark, hullLight);
            BuildFusePanel(visual, armor, panel, metal, accent, cyanGlow, yellow, dark);
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinet", visual, new Vector3(-1.32f, 3.00f, -2.1f), new Vector3(0.36f, 0.42f, 2.4f), interior, Layers.Van, false); // Верхние шкафчики над верстаком.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinetDoor1", visual, new Vector3(-1.13f, 3.00f, -1.55f), new Vector3(0.025f, 0.34f, 0.5f), panel, Layers.Van, false); // Светлая дверца.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinetDoor2", visual, new Vector3(-1.13f, 3.00f, -2.6f), new Vector3(0.025f, 0.34f, 0.5f), panel, Layers.Van, false); // Светлая дверца.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinetLed", visual, new Vector3(-1.13f, 2.78f, -2.1f), new Vector3(0.025f, 0.022f, 2.3f), cyanGlow, Layers.Van, false); // Синяя подсветка.
            // Внутреннее освещение салона (управляется тумблером на приборке; мерцает при сбое).
            _cabinGlowMat = RuntimeKit.Lit("ArCabinGlow", new Color(0.45f, 0.86f, 0.95f), 0f, 0.35f, new Color(0.55f, 1.2f, 1.45f)); // Отдельный материал потолочных полос.
            _ceilingStrips.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "CeilingLightL", visual, new Vector3(-0.75f, 3.235f, -0.8f), new Vector3(0.05f, 0.025f, 4.6f), _cabinGlowMat, Layers.Van, false).GetComponent<Renderer>()); // Потолочный светильник слева.
            _ceilingStrips.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "CeilingLightR", visual, new Vector3(0.75f, 3.235f, -0.8f), new Vector3(0.05f, 0.025f, 4.6f), _cabinGlowMat, Layers.Van, false).GetComponent<Renderer>()); // Потолочный светильник справа.
            BuildInteriorLights(visual);
            RuntimeKit.Primitive(PrimitiveType.Cube, "Threshold", visual, new Vector3(1.54f, 0.97f, 1.0f), new Vector3(0.22f, 0.04f, 1.5f), metal, Layers.Van, false); // Металлический порожек у расширенной двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorMat", visual, new Vector3(1.23f, 0.96f, 1.0f), new Vector3(0.5f, 0.015f, 1.2f), armor, Layers.Van, false); // Тёмный коврик.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorMatStripeL", visual, new Vector3(1.11f, 0.969f, 1.0f), new Vector3(0.05f, 0.008f, 1.14f), yellow, Layers.Van, false); // Жёлтая полоса коврика.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorMatStripeR", visual, new Vector3(1.35f, 0.969f, 1.0f), new Vector3(0.05f, 0.008f, 1.14f), yellow, Layers.Van, false); // Жёлтая полоса коврика.

            // --- Круглый руль: гладкий тор, три спицы, жёлтая ступица; наклон к водителю 20°, руки водителя через IK ---
            // v0.74: руль сдвинут к водителю по -Z (2.60→2.52) и приподнят (+Y 2.08→2.12), чтобы нижний обод не утопал в бортике торпедо.
            Transform wheelTilt = RuntimeKit.Child("SteeringTilt", visual, new Vector3(-0.68f, SteeringWheelY, SteeringWheelZ), Quaternion.Euler(SteeringWheelTiltDegrees, 0f, 0f)); // v0.74: чёткий зазор 3–5 см над нижним бортиком торпедо.
            Transform wheelPivot = RuntimeKit.Child("SteeringWheel", wheelTilt, Vector3.zero); // Пивот вращения руля (ось Z).
            const float wr = SteeringWheelRadius; // Радиус обода.
            GameObject rimGo = RuntimeKit.MeshObject("Rim", wheelPivot, BuildTorusMesh(wr, 0.028f, 36, 10), dark, Layers.Van, false); // Гладкий круглый обод.
            Renderer rimR = rimGo.GetComponent<Renderer>(); if (rimR != null) rimR.shadowCastingMode = ShadowCastingMode.On; // Тень от руля.
            for (int k = 0; k < 3; k++) // Три спицы.
            {
                float a = Mathf.PI * 0.5f + k * Mathf.PI * 2f / 3f; // Углы спиц.
                Vector3 pos = new Vector3(Mathf.Cos(a) * wr * 0.5f, Mathf.Sin(a) * wr * 0.5f, 0f); // Середина спицы.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Spoke" + k, wheelPivot, pos, new Vector3(wr * 0.92f, 0.035f, 0.035f), metal, Layers.Van, false, 0.3f, new Vector3(0f, 0f, a * Mathf.Rad2Deg)); // Спица.
            }
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Hub", wheelPivot, new Vector3(0f, 0f, 0.01f), new Vector3(0.14f, 0.05f, 0.14f), yellow, Layers.Van, false, 0.3f, new Vector3(90f, 0f, 0f)); // Жёлтая ступица.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SteeringColumn", visual, new Vector3(-0.68f, 1.96f, 3.00f), new Vector3(0.10f, 0.10f, 0.82f), armor, Layers.Van, false, 0.25f, new Vector3(SteeringWheelTiltDegrees, 0f, 0f)); // Старая примитивная колонка (скрывается binder'ом при подключении FBX-кабины).
            _steeringWheel = wheelPivot; // Пивот руля.
            _wheelTilt = wheelTilt; // Наклонный узел для хвата.
            BuildSteeringColumnExtension(visual, wheelTilt); // v0.74: кожух колонки дотянут от FBX-торпедо до новой ступицы руля.
            BuildSteeringGripTargets(wheelPivot); // v1.22: точки хвата LeftHandGrip/RightHandGrip — дочерние к вращающемуся рулю (для настоящих рук космонавта).

            // --- v0.52: складная двухсекционная боковая дверь-гармошка (UpperDoorPanel + LowerDoorPanel) ---
            // SideDoor — неподвижный корень проёма (старый сдвиг вбок по Z удалён). Верхняя створка висит на верхней петле у потолка
            // проёма, нижняя — дочерняя ей на центральной петле (ровно середина двери). FBX-меш двери режется пополам в binder'е.
            Transform door = RuntimeKit.Child("SideDoor", visual, new Vector3(1.595f, 2.03f, 1.0f)); // Неподвижный центр дверного проёма.
            _sideDoor = door; // Запоминаем корень проёма (позиция больше не меняется).
            // v0.76: триггер самой входной двери — строго нижняя половина под стеклом + дверная ручка (world y 1.00..2.04, z 0.15..1.85).
            // Слой Interactable назначается после общего SetLayer(Van) в конце BuildVisuals; окно/шторка — отдельный слой Window выше линии среза.
            BoxCollider doorInteractCol = door.gameObject.AddComponent<BoxCollider>(); // Триггер только для Raycast-E.
            doorInteractCol.center = new Vector3(0.06f, -0.51f, 0f); // Центр нижней панели (чуть наружу к ручке).
            doorInteractCol.size = new Vector3(0.28f, DoorPanelHeight, DoorPanelWidth + 0.04f); // Нижняя половина 1.04 м × ширина двери 1.70 м, включая ручку.
            doorInteractCol.isTrigger = true; // Не влияет на физику/проход.
            _sideDoorInteractCollider = doorInteractCol; // Запоминаем для приоритетного Raycast.
            Transform upper = RuntimeKit.Child("UpperDoorPanel", door, new Vector3(0f, DoorTopHingeLocalY, 0f)); // Верхняя створка: шарнир у потолка (local y=+1.05).
            _upperDoorPanel = upper; // Верхняя створка.
            Transform lower = RuntimeKit.Child("LowerDoorPanel", upper, new Vector3(0f, -DoorPanelHeight, 0f)); // Нижняя створка: центральная петля (local y=SideDoor 0.01).
            _lowerDoorPanel = lower; // Нижняя створка.
            // Fallback-заглушки створок (скрываются при подключении FBX-модели, если модель недоступна — дверь остаётся видимой).
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorFallbackUpper", upper, new Vector3(0.02f, -DoorPanelHeight * 0.5f, 0f), new Vector3(0.06f, DoorPanelHeight, DoorPanelWidth), hull, Layers.Van, false); // Заглушка верхней створки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorFallbackLower", lower, new Vector3(0.02f, -DoorPanelHeight * 0.5f, 0f), new Vector3(0.06f, DoorPanelHeight, DoorPanelWidth), armor, Layers.Van, false); // Заглушка нижней створки.
            // Отдельные твёрдые BoxCollider на обеих створках (закрытая дверь — единая плоскость без щелей; при открытии отключаются).
            BoxCollider upperCol = upper.gameObject.AddComponent<BoxCollider>(); upperCol.center = new Vector3(0.02f, -DoorPanelHeight * 0.5f, 0f); upperCol.size = new Vector3(DoorPanelThickness, DoorPanelHeight, DoorPanelWidth); upperCol.isTrigger = false; _upperDoorCollider = upperCol; // Верхняя половина прохода.
            BoxCollider lowerCol = lower.gameObject.AddComponent<BoxCollider>(); lowerCol.center = new Vector3(0.02f, -DoorPanelHeight * 0.5f, 0f); lowerCol.size = new Vector3(DoorPanelThickness, DoorPanelHeight, DoorPanelWidth); lowerCol.isTrigger = false; _lowerDoorCollider = lowerCol; // Нижняя половина прохода.
            BuildDoorArmorWindow(upper, armor, plate, hull, yellow, bolt, lampClosed, lampOpen); // v0.49: бронешторка окна двери (теперь дочерняя верхней створке и складывается вместе с ней; в закрытой двери — на прежнем месте).

            // --- Крупные боковые зеркала заднего вида на мощных кронштейнах к передним стойкам (v0.49: салонное зеркало заменено ретро-монитором камеры заднего вида) ---
            MirrorHousing(visual, "MirrorLeftHousing", new Vector3(-2.07f, 2.62f, 3.44f), new Vector3(0.50f, 0.32f, 0.07f)); // Крупное левое зеркало.
            MirrorHousing(visual, "MirrorRightHousing", new Vector3(2.07f, 2.62f, 3.44f), new Vector3(0.50f, 0.32f, 0.07f)); // Крупное правое зеркало.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorArmL", visual, new Vector3(-1.81f, 2.62f, 3.44f), new Vector3(0.52f, 0.08f, 0.08f), armor, Layers.Van, false); // Верхний кронштейн левого.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorArmR", visual, new Vector3(1.81f, 2.62f, 3.44f), new Vector3(0.52f, 0.08f, 0.08f), armor, Layers.Van, false); // Верхний кронштейн правого.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorBraceL", visual, new Vector3(-1.78f, 2.42f, 3.44f), new Vector3(0.36f, 0.055f, 0.055f), armor, Layers.Van, false, 0.3f, new Vector3(0f, 0f, 24f)); // Нижняя растяжка левого.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorBraceR", visual, new Vector3(1.78f, 2.42f, 3.44f), new Vector3(0.36f, 0.055f, 0.055f), armor, Layers.Van, false, 0.3f, new Vector3(0f, 0f, -24f)); // Нижняя растяжка правого.

            // --- Крыша: закрытая бронепалуба, рёбра, орбитальный двигатель с соплами, выхлопные трубы, маяк и антенна (люка нет) ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofDeck", visual, new Vector3(0f, 3.45f, -0.75f), new Vector3(2.46f, 0.14f, 4.7f), armor, Layers.Van, false); // Бронепалуба.
            for (int k = 0; k < 5; k++) // Пять поперечных рёбер жёсткости.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RoofRib" + k, visual, new Vector3(0f, 3.46f, -2.55f + k * 0.92f), new Vector3(2.60f, 0.075f, 0.11f), plate, Layers.Van, false); // Ребро.
            WeldLine(visual, "RoofWeldL", new Vector3(-1.205f, 3.455f, -0.75f), new Vector3(0.035f, 0.04f, 4.55f), Vector3.zero, weld); // Сварной шов слева.
            WeldLine(visual, "RoofWeldR", new Vector3(1.205f, 3.455f, -0.75f), new Vector3(0.035f, 0.04f, 4.55f), Vector3.zero, weld); // Сварной шов справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrbitalPack", visual, new Vector3(0f, 3.63f, -2.45f), new Vector3(2.25f, 0.42f, 1.35f), plate, Layers.Van, false); // Кормовой орбитальный двигатель (закрытый блок).
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrbitalPackTop", visual, new Vector3(0f, 3.86f, -2.45f), new Vector3(2.00f, 0.06f, 1.10f), armor, Layers.Van, false); // Верхняя бронекрышка двигателя.
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrbitalPackStripeL", visual, new Vector3(-1.135f, 3.63f, -2.45f), new Vector3(0.02f, 0.12f, 1.20f), yellow, Layers.Van, false); // Жёлтая полоса слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrbitalPackStripeR", visual, new Vector3(1.135f, 3.63f, -2.45f), new Vector3(0.02f, 0.12f, 1.20f), yellow, Layers.Van, false); // Жёлтая полоса справа.
            Mesh nozzleGlow = BuildTorusMesh(0.20f, 0.032f, 24, 8); // Световое кольцо сопла.
            for (int side = -1; side <= 1; side += 2) // Два сопла орбитального двигателя.
            {
                string s = side < 0 ? "L" : "R"; // Суффикс.
                float nx = side * 0.62f; // X сопла.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Nozzle" + s, visual, new Vector3(nx, 3.62f, -3.32f), new Vector3(0.52f, 0.30f, 0.52f), armor, Layers.Van, false, 0.45f, new Vector3(90f, 0f, 0f)); // Корпус сопла.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "NozzleInner" + s, visual, new Vector3(nx, 3.62f, -3.47f), new Vector3(0.38f, 0.22f, 0.38f), dark, Layers.Van, false, 0.4f, new Vector3(90f, 0f, 0f)); // Тёмное сопло.
                HxTorus("NozzleGlow" + s, visual, nozzleGlow, cyanGlow, new Vector3(nx, 3.62f, -3.63f), Vector3.zero); // Синее кольцо.
            }
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "ExhaustL", visual, new Vector3(-1.17f, 3.64f, 1.75f), new Vector3(0.24f, 0.32f, 0.24f), armor, Layers.Van, false, 0.4f); // Выхлопная труба слева.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "ExhaustR", visual, new Vector3(1.17f, 3.64f, 1.75f), new Vector3(0.24f, 0.32f, 0.24f), armor, Layers.Van, false, 0.4f); // Выхлопная труба справа.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "ExhaustCapL", visual, new Vector3(-1.17f, 3.885f, 1.75f), new Vector3(0.31f, 0.04f, 0.31f), plate, Layers.Van, false, 0.4f); // Раструб слева.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "ExhaustCapR", visual, new Vector3(1.17f, 3.885f, 1.75f), new Vector3(0.31f, 0.04f, 0.31f), plate, Layers.Van, false, 0.4f); // Раструб справа.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "RoofBeaconBase", visual, new Vector3(1.07f, 3.46f, 2.65f), new Vector3(0.24f, 0.06f, 0.24f), armor, Layers.Van, false); // Основание маяка.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "RoofBeacon", visual, new Vector3(1.07f, 3.60f, 2.65f), new Vector3(0.18f, 0.16f, 0.18f), RuntimeKit.Lit("ArBeacon", new Color(1f, 0.72f, 0.20f), 0f, 0.3f, new Color(1.8f, 0.95f, 0.2f)), Layers.Van, false); // Маяк.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "AntennaMast", visual, new Vector3(-1.17f, 3.72f, 2.55f), new Vector3(0.035f, 0.42f, 0.035f), metal, Layers.Van, false, 0.4f); // Антенна.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "AntennaTip", visual, new Vector3(-1.17f, 4.15f, 2.55f), new Vector3(0.07f, 0.07f, 0.07f), tailMat, Layers.Van, false); // Красный огонёк антенны.

            // --- Интерактивные бронеокна вдоль боковых стоек: 3 слева + 3 справа, у каждого своя шторка, коллайдер и скрипт ArmorWindow ---
            BuildArmorWindow(visual, -1f, 2.20f, 1.28f, 0, armor, plate, hull, yellow, glass, bolt, weld, lampClosed, lampOpen); // Левое переднее (v0.42: компактнее под скошенную стойку A).
            BuildArmorWindow(visual, -1f, 0.125f, 2.63f, 1, armor, plate, hull, yellow, glass, bolt, weld, lampClosed, lampOpen); // Левое среднее.
            BuildArmorWindow(visual, -1f, -2.60f, 2.58f, 2, armor, plate, hull, yellow, glass, bolt, weld, lampClosed, lampOpen); // Левое заднее.
            BuildArmorWindow(visual, 1f, 2.38f, 0.84f, 3, armor, plate, hull, yellow, glass, bolt, weld, lampClosed, lampOpen); // Правое переднее (v0.42: компактнее под скошенную стойку A).
            BuildArmorWindow(visual, 1f, -0.56f, 1.26f, 4, armor, plate, hull, yellow, glass, bolt, weld, lampClosed, lampOpen); // Правое за дверью.
            BuildArmorWindow(visual, 1f, -2.60f, 2.58f, 5, armor, plate, hull, yellow, glass, bolt, weld, lampClosed, lampOpen); // Правое заднее.

            // --- Камера водителя: высота и положение прежние, дорога хорошо видна сквозь прозрачное лобовое стекло ---
            GameObject camGo = new GameObject("CockpitCamera"); // Камера.
            camGo.transform.SetParent(transform, false); // Дочерняя.
            camGo.transform.localPosition = DriverEyeAnchorLocalPosition; // v1.28: голова/камера водителя (2.91, 1.96) — впереди воротника скафандра.
            camGo.transform.localRotation = Quaternion.Euler(7f, 0f, 0f); // Лёгкий взгляд вниз на приборы.
            _cockpitCamera = camGo.AddComponent<Camera>(); // Камера.
            _cockpitCamera.fieldOfView = 78f; // Обзор.
            _cockpitCamera.nearClipPlane = 0.05f; // Ближняя плоскость.
            _cockpitCamera.farClipPlane = 16000f; // Дальняя.
            _cockpitCamera.depth = 2; // Поверх основной при переключении.
            _cockpitCamera.cullingMask &= ~(1 << Layers.Preview); // Служебную сцену предпросмотра не рисуем.
            _cockpitCamera.useOcclusionCulling = true; // Occlusion Culling для вида из кабины.
            _cockpitCamera.enabled = false; // Только за рулём.

            // --- Огромные колёса с глубоким протектором, выступающие арки и открытая подвеска (рычаги + амортизаторы) ---
            _suspensionRoot = RuntimeKit.Child("Suspension", visual, Vector3.zero); // Контейнер видимой подвески.
            _shockRingMesh = BuildTorusMesh(0.075f, 0.022f, 20, 6); // Кольцо пружины амортизатора.
            Mesh wheelRing = BuildTorusMesh(0.385f, 0.024f, 32, 8); // Синее кольцо диска.
            Mesh sidewallRing = BuildTorusMesh(0.555f, 0.055f, 32, 8); // Кольцо боковины шины.
            for (int i = 0; i < 4; i++) // Четыре колеса.
            {
                float sideSign = _mounts[i].x < 0f ? -1f : 1f; // Сторона колеса (-1 слева, +1 справа).
                float wz = _mounts[i].z; // Z колеса.
                Vector3 restLocal = new Vector3(sideSign * WheelCenterX, 0.58f, wz); // Приблизительная локальная позиция (точную ставит LateUpdate).
                Transform pivot = RuntimeKit.Child($"Wheel{i}", transform, restLocal); // Пивот колеса (мировую позицию ставит LateUpdate).
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Tire", pivot, Vector3.zero, new Vector3(WheelRadius * 2f, 0.26f, WheelRadius * 2f), tireMat, Layers.Van, false, 0.12f, new Vector3(0f, 0f, 90f)); // Огромная дутая шина (ширина 0,52 м).
                HxTorus("SidewallOut", pivot, sidewallRing, dark, new Vector3(sideSign * 0.265f, 0f, 0f), new Vector3(0f, 90f, 0f)); // Боковина снаружи.
                HxTorus("SidewallIn", pivot, sidewallRing, dark, new Vector3(-sideSign * 0.265f, 0f, 0f), new Vector3(0f, 90f, 0f)); // Боковина изнутри.
                for (int k = 0; k < 20; k++) // Глубокий протектор: 20 грунтозацепов по окружности в шахматном порядке.
                {
                    float a = k * Mathf.PI * 2f / 20f; // Угол зацепа.
                    float xOff = k % 2 == 0 ? -0.105f : 0.105f; // Шахматное смещение поперёк шины.
                    Vector3 lp = new Vector3(xOff, Mathf.Cos(a) * (WheelRadius - 0.004f), Mathf.Sin(a) * (WheelRadius - 0.004f)); // Точка на окружности шины.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Tread" + k, pivot, lp, new Vector3(0.235f, 0.085f, 0.155f), dark, Layers.Van, false, 0.15f, new Vector3(a * Mathf.Rad2Deg, 0f, 0f)); // Грунтозацеп.
                }
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "RimDiscOut", pivot, new Vector3(sideSign * 0.27f, 0f, 0f), new Vector3(0.84f, 0.035f, 0.84f), metal, Layers.Van, false, 0.5f, new Vector3(0f, 0f, 90f)); // Металлический диск снаружи (выступает из шины).
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "RimDiscIn", pivot, new Vector3(-sideSign * 0.27f, 0f, 0f), new Vector3(0.84f, 0.035f, 0.84f), metal, Layers.Van, false, 0.5f, new Vector3(0f, 0f, 90f)); // Диск с внутренней стороны.
                HxTorus("RimRingOut", pivot, wheelRing, cyanGlow, new Vector3(sideSign * 0.312f, 0f, 0f), new Vector3(0f, 90f, 0f)); // Синее кольцо снаружи.
                HxTorus("RimRingIn", pivot, wheelRing, cyanGlow, new Vector3(-sideSign * 0.312f, 0f, 0f), new Vector3(0f, 90f, 0f)); // Синее кольцо изнутри.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "HubCap", pivot, Vector3.zero, new Vector3(0.34f, 0.36f, 0.34f), yellow, Layers.Van, false, 0.35f, new Vector3(0f, 0f, 90f)); // Жёлтая ступица (сквозная, видна с обеих сторон).
                for (int k = 0; k < 6; k++) // Шесть болтов крепления колеса на внешней стороне.
                {
                    float a = k * Mathf.PI * 2f / 6f; // Угол болта.
                    RuntimeKit.Primitive(PrimitiveType.Cylinder, "Lug" + k, pivot, new Vector3(sideSign * 0.31f, Mathf.Cos(a) * 0.255f, Mathf.Sin(a) * 0.255f), new Vector3(0.065f, 0.028f, 0.065f), bolt, Layers.Van, false, 0.4f, new Vector3(0f, 0f, 90f)); // Болт на внешнем диске.
                }
                _wheels[i] = pivot; // Запоминаем колесо.
                BuildFender(visual, sideSign, wz, armor, plate, yellow, bolt, weld); // Выступающая колёсная арка.
                BuildSuspension(sideSign, wz, i, armor, plate, metal, yellow); // Открытая подвеска: рычаги и амортизатор.
            }

            SetVanLayerRecursive(transform.gameObject, Layers.Van, true); // v1.69: слой фургона только для его собственных объектов (не для игроков внутри салона).
            for (int i = 0; i < _armorWindows.Count; i++) // Возвращаем окнам и шторкам их интерактивный слой (SetLayer выше всё перекрасил в Van).
            {
                _armorWindows[i].gameObject.layer = Layers.Window; // Корень окна (коллайдер + скрипт).
                if (_armorWindows[i].Shutter != null) _armorWindows[i].Shutter.gameObject.layer = Layers.Window; // Подвижная шторка (свой коллайдер).
            }
            if (_frontShutter != null) _frontShutter.gameObject.layer = Layers.Window; // v0.24: лобовые бронешторки — слой Window для Raycast/E.
            if (_doorWindow != null) { _doorWindow.gameObject.layer = Layers.Window; if (_doorWindow.Shutter != null) _doorWindow.Shutter.gameObject.layer = Layers.Window; } // v0.49: дверная бронешторка — слой Window для Raycast/E.
            if (_sideDoor != null) _sideDoor.gameObject.layer = Layers.Interactable; // v0.76: корневой триггер двери (нижняя панель/ручка) — слой Interactable, приоритетнее окна при Raycast-E.
            if (_workbenchRoot != null) _workbenchRoot.gameObject.layer = Layers.Workbench; // Возвращаем верстаку его интерактивный слой (SetLayer выше перекрасил всё в Van).
            for (int i = 0; i < _interactables.Count; i++) if (_interactables[i] != null) _interactables[i].gameObject.layer = Layers.Interactable; // Интерактивные точки салона: кресла, генератор, щиток, тумблеры.
            for (int i = 0; i < _cockpitButtons.Count; i++) if (_cockpitButtons[i] != null && _cockpitButtons[i].LinkedInteractable == null) _cockpitButtons[i].gameObject.layer = Layers.Cockpit; // Механические кнопки центральной консоли — слой Cockpit (ЛКМ-Raycast); существующие тумблеры остаются на Interactable (E + ЛКМ).
            _cockpitCamera.gameObject.layer = 0; // Камере слой не важен.
        }

        // v0.51: точки посадки/глаз водителя (эталон) и пассажира. Пассажирская — строго зеркальная по X и с теми же Y/Z,
        // обе смотрят строго вперёд (localRotation = Quaternion.identity) — пассажир сидит ровно по центру своего кресла.
        void BuildSeatAnchors()
        {
            _driverSeatAnchor = RuntimeKit.Child("DriverSeatAnchor", transform, DriverSeatAnchorLocalPosition); // Эталон — точка глаз водителя.
            _driverSeatAnchor.localRotation = Quaternion.identity; // Строго вперёд.
            _passengerSeatAnchor = RuntimeKit.Child("PassengerSeatAnchor", transform, PassengerSeatAnchorLocalPosition); // v1.54: точка посадки пассажира сдвинута вперёд (+0.07 м к зеркалу водителя) — спина/ранец не в спинке кресла.
            _passengerSeatAnchor.localRotation = Quaternion.identity; // Смотрит строго вперёд, без наклона/крена.
            _driverEyeAnchor = RuntimeKit.Child("DriverEyeAnchor", transform, DriverEyeAnchorLocalPosition); // v1.28: камера водителя: +0.08 м вперёд и +0.05 м вверх от посадочной точки, перед воротником.
            _driverEyeAnchor.localRotation = Quaternion.identity; // Строго вперёд.
            _passengerEyeAnchor = RuntimeKit.Child("PassengerEyeAnchor", transform, PassengerEyeAnchorLocalPosition); // v1.54: реальный уровень глаз сидящего пассажира (1.27+1.07) и +0.16 м вперёд перед визором.
            _passengerEyeAnchor.localRotation = Quaternion.identity; // Строго вперёд.
        }

        // Грубый сварной шов: выступающая полоса + «капли» металла вдоль неё (декор, без коллайдеров).
        void WeldLine(Transform parent, string name, Vector3 pos, Vector3 size, Vector3 euler, Material weld)
        {
            Transform line = RuntimeKit.Child(name, parent, pos, Quaternion.Euler(euler)); // Контейнер шва.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Bead", line, Vector3.zero, size, weld, Layers.Van, false, 0.25f); // Основная полоса шва.
            // Определяем ось, вдоль которой вытянут шов, и диаметр капель по двум поперечным размерам.
            int axis = 2; float len = size.z; float dropSize = Mathf.Max(size.x, size.y); // По умолчанию вдоль Z.
            if (size.y >= size.x && size.y >= size.z) { axis = 1; len = size.y; dropSize = Mathf.Max(size.x, size.z); } // Вдоль Y.
            else if (size.x >= size.y && size.x >= size.z) { axis = 0; len = size.x; dropSize = Mathf.Max(size.y, size.z); } // Вдоль X.
            float step = 0.17f; // Шаг капель.
            int count = Mathf.Max(1, Mathf.FloorToInt(len / step)); // Сколько капель.
            for (int i = 0; i < count; i++) // Капли вдоль шва.
            {
                float t = ((i + 0.5f) / count - 0.5f) * len; // Смещение вдоль шва.
                Vector3 lp = axis == 2 ? new Vector3(size.x * 0.55f, 0f, t) : (axis == 1 ? new Vector3(size.x * 0.55f, t, 0f) : new Vector3(t, 0f, size.z * 0.4f)); // Позиция капли на поверхности шва.
                float s = (i % 2 == 0) ? 1f : 0.75f; // Чередуем размер, чтобы шов был «грубым».
                RuntimeKit.Primitive(PrimitiveType.Sphere, "Drop" + i, line, lp, Vector3.one * (dropSize * 0.95f * s), weld, Layers.Van, false, 0.2f); // Капля металла (маленькая).
            }
        }

        // Болт/заклёпка: короткий цилиндр, ось которого задаётся поворотом (по умолчанию ось Y).
        void AddBolt(Transform parent, string name, Vector3 pos, Vector3 euler, float diameter, Material mat)
        {
            RuntimeKit.Primitive(PrimitiveType.Cylinder, name, parent, pos, new Vector3(diameter, diameter * 0.35f, diameter), mat, Layers.Van, false, 0.45f, euler); // Головка болта.
        }

        // Создаёт прозрачную стеклянную панель (не отбрасывает и не принимает тени, чтобы не темнила обзор изнутри).
        GameObject GlassPane(Transform parent, string name, Vector3 pos, Vector3 size, Material glass, Vector3? euler = null)
        {
            GameObject go = RuntimeKit.Primitive(PrimitiveType.Cube, name, parent, pos, size, glass, Layers.Van, false, 0.6f, euler); // Стеклянный куб.
            Renderer r = go.GetComponent<Renderer>(); // Рендерер.
            if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; } // Без теней.
            return go; // Готово.
        }

        // v0.24: подвижные металлические бронешторки лобового стекла — две створки в едином индустриальном стиле.
        // По умолчанию опущены и закрывают оба лобовых стекла; при открытии плавно уезжают вверх и складываются в кожух под козырьком крыши.
        void BuildFrontArmorShutter(Transform visual, Material armor, Material plate, Material yellow, Material bolt, Material weld, Material lampClosed, Material lampOpen)
        {
            GameObject rootGo = new GameObject("FrontArmorShutter"); // Корень (фиксированный коллайдер для E + компонент).
            rootGo.transform.SetParent(visual, false); // Дочерний кузову.
            rootGo.transform.localPosition = new Vector3(0f, 2.62f, 3.455f); // Центр лобового стекла, чуть ближе к салону, чем стекло (z=3.52).
            FrontArmorShutter fs = rootGo.AddComponent<FrontArmorShutter>(); // Компонент анимации/состояния.
            Transform moving = RuntimeKit.Child("ShutterLeaves", rootGo.transform, Vector3.zero); // Подвижный контейнер двух створок.
            // v0.49: створки увеличены так, чтобы в закрытом состоянии на 100% перекрывать всё лобовое стекло (2.80×1.32 м в плоскости)
            // без щелей по краям, снизу и в центре: каждая плита 1.56×1.46 м, центры ±0.74 м (перекрытие в центре ±0.04 м),
            // запас по бокам 0.12 м, сверху/снизу по 0.07 м относительно стёкол.
            for (int side = -1; side <= 1; side += 2) // Левая и правая створки.
            {
                Transform leaf = RuntimeKit.Child(side < 0 ? "LeafL" : "LeafR", moving, new Vector3(side * 0.74f, 0f, 0f)); // Створка.
                RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorPlate", leaf, Vector3.zero, new Vector3(1.56f, 1.46f, 0.06f), armor, Layers.Van, false, 0.3f); // Основная бронеплита 1.56×1.46 м (полное перекрытие стекла).
                RuntimeKit.Primitive(PrimitiveType.Cube, "RibTop", leaf, new Vector3(0f, 0.60f, -0.042f), new Vector3(1.40f, 0.075f, 0.03f), plate, Layers.Van, false, 0.34f); // Верхнее ребро жёсткости (со стороны салона, −Z).
                RuntimeKit.Primitive(PrimitiveType.Cube, "RibBottom", leaf, new Vector3(0f, -0.60f, -0.042f), new Vector3(1.40f, 0.075f, 0.03f), plate, Layers.Van, false, 0.34f); // Нижнее ребро.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RibMid", leaf, new Vector3(0f, 0.15f, -0.042f), new Vector3(1.40f, 0.05f, 0.028f), plate, Layers.Van, false, 0.34f); // Среднее ребро.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RibVOuter", leaf, new Vector3(side * 0.57f, 0f, -0.043f), new Vector3(0.06f, 1.36f, 0.03f), plate, Layers.Van, false, 0.34f); // Вертикальное ребро снаружи.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RibVInner", leaf, new Vector3(-side * 0.57f, 0f, -0.043f), new Vector3(0.06f, 1.36f, 0.03f), plate, Layers.Van, false, 0.34f); // Вертикальное ребро у центральной стойки.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HazardStripe", leaf, new Vector3(-side * 0.68f, 0f, -0.046f), new Vector3(0.055f, 1.26f, 0.016f), yellow, Layers.Van, false); // Жёлтая полоса-маркер у края.
                for (int k = 0; k < 3; k++) // Горизонтальные ламели-жалюзи в нижней половине створки.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Louver" + k, leaf, new Vector3(0f, -0.38f + k * 0.105f, -0.06f), new Vector3(1.02f, 0.028f, 0.032f), RuntimeKit.Lit("ArMetal", new Color(0.52f, 0.56f, 0.60f), 0.70f, 0.42f), Layers.Van, false, 0.35f, new Vector3(24f, 0f, 0f)); // Наклонная ламель.
                RuntimeKit.Primitive(PrimitiveType.Cube, "GrabHandle", leaf, new Vector3(0f, -0.48f, -0.082f), new Vector3(0.34f, 0.045f, 0.035f), bolt, Layers.Van, false, 0.4f); // Скоба для руки.
                for (int k = 0; k < 4; k++) // Угловые болты крепления бронеплиты.
                {
                    float bx = k % 2 == 0 ? -0.67f : 0.67f; // X болта.
                    float by = k < 2 ? 0.58f : -0.58f; // Y болта.
                    AddBolt(leaf, "Bolt" + k, new Vector3(bx, by, -0.052f), new Vector3(90f, 0f, 0f), 0.072f, bolt); // Болт (ось Z).
                }
                // v0.42: без декоративных болтов и «капель сварки» на створках — чистые панели.
            }
            // Тяжёлый бронекожух/козырёк над лобовым стеклом: в него поднимаются и складываются створки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ShutterHood", visual, new Vector3(0f, 3.355f, 3.44f), new Vector3(3.16f, 0.45f, 0.34f), armor, Layers.Van, false, 0.3f); // Короб-укрытие над стеклом.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ShutterHoodCap", visual, new Vector3(0f, 3.59f, 3.42f), new Vector3(3.22f, 0.055f, 0.38f), plate, Layers.Van, false, 0.34f); // Верхняя бронекрышка кожуха.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ShutterHoodStripe", visual, new Vector3(0f, 3.185f, 3.275f), new Vector3(2.56f, 0.028f, 0.016f), yellow, Layers.Van, false); // Жёлтая полоса на кромке кожуха (видна из салона).
            for (int k = -2; k <= 2; k++) AddBolt(visual, "ShutterHoodBolt" + k, new Vector3(k * 0.62f, 3.44f, 3.262f), new Vector3(90f, 0f, 0f), 0.07f, bolt); // Болты кожуха со стороны салона.
            // Коллайдер всей зоны лобового стекла (триггер, слой Window): наводиться и нажимать E можно и по открытому стеклу.
            rootGo.layer = Layers.Window; // Слой интерактивных шторок/окон.
            BoxCollider rc = rootGo.AddComponent<BoxCollider>(); // Триггер для Raycast-E.
            // v0.68: коллайдер строго по плоскости стекла/створок (тонкий 6 см), не выступает в салон и не перехватывает прицел у торпеды.
            rc.isTrigger = true; rc.center = Vector3.zero; rc.size = new Vector3(3.10f, 1.46f, 0.06f); // Плоскость всей площади лобового стекла (+ запас 0.15/0.07 м).
            Vector3 closedLocal = Vector3.zero; // Закрыто: створки на месте (центр 2.62).
            Vector3 openLocal = new Vector3(0f, 0.88f, 0.03f); // Открыто: створки подняты под козырёк и подтянуты в кожух.
            fs.OpenScale = new Vector3(1f, 0.07f, 1f); // При подъёме створки складываются в кожух (не торчат над крышей).
            fs.Init(this, moving, closedLocal, openLocal); // Инициализация: по умолчанию закрыты.
            fs.LampClosed = lampClosed; fs.LampOpen = lampOpen; // Материалы индикатора (резерв для кожуха).
            _frontShutter = fs; // Запоминаем.
        }

        // Создаёт одно интерактивное бронеокно: прозрачное стекло, раму, верхний бронекороб и подвижную шторку со своим коллайдером и ArmorWindow.
        void BuildArmorWindow(Transform visual, float side, float zCenter, float width, int index, Material armor, Material plate, Material hull,
            Material yellow, Material glass, Material bolt, Material weld, Material lampClosed, Material lampOpen)
        {
            GameObject rootGo = new GameObject($"ArmorWindow_{index}"); // Корень окна (с коллайдером и скриптом).
            rootGo.transform.SetParent(visual, false); // В визуал фургона.
            rootGo.transform.localPosition = new Vector3(side * 1.61f, 2.37f, zCenter); // Центр окна на расширенном борту (+0.25 м, y 1.98…2.76).
            ArmorWindow aw = rootGo.AddComponent<ArmorWindow>(); // Независимый скрипт окна.
            GlassPane(rootGo.transform, "Glass", Vector3.zero, new Vector3(0.022f, 0.78f, width - 0.02f), glass); // Прозрачное стекло.
            // Тяжёлая рама вокруг стекла.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrameTop", rootGo.transform, new Vector3(0f, 0.405f, 0f), new Vector3(0.075f, 0.06f, width + 0.08f), plate, Layers.Van, false, 0.35f); // Верхняя перемычка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrameBottom", rootGo.transform, new Vector3(0f, -0.405f, 0f), new Vector3(0.075f, 0.06f, width + 0.08f), plate, Layers.Van, false, 0.35f); // Нижняя перемычка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrameFront", rootGo.transform, new Vector3(0f, 0f, width * 0.5f + 0.015f), new Vector3(0.075f, 0.86f, 0.055f), armor, Layers.Van, false, 0.35f); // Передняя стойка рамы.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrameRear", rootGo.transform, new Vector3(0f, 0f, -width * 0.5f - 0.015f), new Vector3(0.075f, 0.86f, 0.055f), armor, Layers.Van, false, 0.35f); // Задняя стойка рамы.
            // Бронекороб над окном: в него поднимается шторка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Housing", rootGo.transform, new Vector3(side * 0.035f, 0.66f, 0f), new Vector3(0.19f, 0.64f, width + 0.22f), armor, Layers.Van, false, 0.32f); // Короб-укрытие шторки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HousingCap", rootGo.transform, new Vector3(side * 0.045f, 1.0f, 0f), new Vector3(0.23f, 0.055f, width + 0.26f), plate, Layers.Van, false, 0.34f); // Верхняя бронекрышка короба.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HousingStripe", rootGo.transform, new Vector3(side * 0.134f, 0.46f, 0f), new Vector3(0.014f, 0.06f, width * 0.86f), yellow, Layers.Van, false); // Жёлтая полоса на коробе.
            // v0.42: убраны декоративные болты-точки и «капли сварки» с короба/рамы окон — чистые крупные панели без точек на крыше и бортах.
            // Подвижная бронешторка (отдельный объект со своим коллайдером и позициями closed/open).
            Vector3 closedLocal = new Vector3(side * 0.062f, 0f, 0f); // Закрытое положение (поверх стекла).
            Vector3 openLocal = new Vector3(side * 0.062f, 0.74f, 0f); // Открытое положение (поднята в короб).
            Transform shutter = RuntimeKit.Child("Shutter", rootGo.transform, closedLocal); // Контейнер шторки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorPlate", shutter, Vector3.zero, new Vector3(0.05f, 0.86f, width + 0.02f), armor, Layers.Van, false, 0.3f); // Основная бронеплита.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RibTop", shutter, new Vector3(side * 0.032f, 0.25f, 0f), new Vector3(0.024f, 0.06f, width * 0.92f), plate, Layers.Van, false, 0.34f); // Верхнее ребро жёсткости.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RibBottom", shutter, new Vector3(side * 0.032f, -0.25f, 0f), new Vector3(0.024f, 0.06f, width * 0.92f), plate, Layers.Van, false, 0.34f); // Нижнее ребро.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RibCenter", shutter, new Vector3(side * 0.034f, 0f, 0f), new Vector3(0.028f, 0.80f, 0.07f), plate, Layers.Van, false, 0.34f); // Центральная стойка шторки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HazardL", shutter, new Vector3(side * 0.034f, 0f, -width * 0.31f), new Vector3(0.02f, 0.72f, 0.07f), yellow, Layers.Van, false); // Жёлтая полоса слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HazardR", shutter, new Vector3(side * 0.034f, 0f, width * 0.31f), new Vector3(0.02f, 0.72f, 0.07f), yellow, Layers.Van, false); // Жёлтая полоса справа.
            WeldLine(shutter, "WeldL", new Vector3(side * 0.032f, 0f, -width * 0.16f), new Vector3(0.024f, 0.78f, 0.028f), Vector3.zero, weld); // Вертикальный шов слева.
            WeldLine(shutter, "WeldR", new Vector3(side * 0.032f, 0f, width * 0.16f), new Vector3(0.024f, 0.78f, 0.028f), Vector3.zero, weld); // Вертикальный шов справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LockBracket", shutter, new Vector3(side * 0.045f, -0.29f, width * 0.37f), new Vector3(0.045f, 0.14f, 0.12f), yellow, Layers.Van, false); // Жёлтый замок-защёлка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GrabHandle", shutter, new Vector3(side * 0.05f, -0.36f, -width * 0.10f), new Vector3(0.04f, 0.05f, 0.34f), bolt, Layers.Van, false, 0.4f); // Скоба для руки.
            for (int k = 0; k < 4; k++) // Угловые болты шторки.
            {
                float by = k < 2 ? 0.35f : -0.35f; // Верх/низ.
                float bz = k % 2 == 0 ? -width * 0.41f : width * 0.41f; // Лево/право.
                AddBolt(shutter, "ShutterBolt" + k, new Vector3(side * 0.045f, by, bz), new Vector3(0f, 0f, 90f), 0.075f, bolt); // Болт.
            }
            BoxCollider sc = shutter.gameObject.AddComponent<BoxCollider>(); // Отдельный коллайдер шторки.
            sc.center = Vector3.zero; sc.size = new Vector3(0.14f, 0.86f, width + 0.02f); sc.isTrigger = true; // Триггер (не влияет на физику).
            // Индикатор состояния на коробе.
            GameObject lampGo = RuntimeKit.Primitive(PrimitiveType.Sphere, "StateLamp", rootGo.transform, new Vector3(side * 0.146f, 0.36f, width * 0.44f), new Vector3(0.075f, 0.075f, 0.075f), lampClosed, Layers.Van, false, 0.4f); // Лампа.
            Renderer lampR = lampGo.GetComponent<Renderer>(); // Рендерер лампы.
            // Коллайдер всего окна (по нему тоже можно попасть Raycast'ом, даже когда шторка поднята).
            BoxCollider rc = rootGo.AddComponent<BoxCollider>(); // Коллайдер окна.
            rc.center = new Vector3(side * 0.03f, 0f, 0f); rc.size = new Vector3(0.22f, 1.04f, width + 0.14f); rc.isTrigger = true; // Триггер (только для взаимодействия).
            aw.Init(this, index, shutter, closedLocal, openLocal); // Состояние: закрыто, шторка на месте.
            aw.Lamp = lampR; aw.LampClosed = lampClosed; aw.LampOpen = lampOpen; aw.RefreshLamp(); // Индикатор.
            _armorWindows.Add(aw); // В общий список окон.
        }

        // v0.49: подвижная металлическая бронешторка на окне входной боковой двери (по аналогии с боковыми окнами).
        // Корень DoorArmorWindow — дочерний SideDoor (едет вместе с дверью), слой Window (Raycast + E), отдельные коллайдеры-триггеры,
        // индикатор состояния и ArmorWindow (индекс 6). Учитывается в WindowCount/OpenWindowCount/WindowRadiationFraction,
        // закрывается кнопкой «Аварийная герметизация» и синхронизируется по сети (VehicleNetworkState.doorWindowOpen).
        void BuildDoorArmorWindow(Transform upperPanel, Material armor, Material plate, Material hull, Material yellow, Material bolt, Material lampClosed, Material lampOpen)
        {
            GameObject rootGo = new GameObject("DoorArmorWindow"); // Корень окна двери (с коллайдером и скриптом ArmorWindow).
            rootGo.transform.SetParent(upperPanel, false); // v0.52: дочерний UpperDoorPanel — складывается/поднимается вместе с верхней створкой.
            rootGo.transform.localPosition = new Vector3(0.058f, 0.13f - DoorTopHingeLocalY, 0f); // В закрытой двери мировая local-позиция прежняя: y=2.03+0.13=2.16.
            ArmorWindow aw = rootGo.AddComponent<ArmorWindow>(); // Независимый скрипт окна (открытие/закрытие по E, анимация, индикатор).
            // Бронекороб-укрытие над окном двери (в него поднимается и складывается шторка при открытии).
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorShutterHousing", rootGo.transform, new Vector3(0.017f, 0.63f, 0f), new Vector3(0.10f, 0.22f, 1.54f), armor, Layers.Van, false, 0.3f); // Короб-укрытие.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorShutterHousingCap", rootGo.transform, new Vector3(0.024f, 0.745f, 0f), new Vector3(0.12f, 0.03f, 1.58f), plate, Layers.Van, false, 0.3f); // Бронекрышка короба.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorShutterHousingStripe", rootGo.transform, new Vector3(0.069f, 0.60f, 0f), new Vector3(0.012f, 0.035f, 1.38f), yellow, Layers.Van, false); // Жёлтая полоса на коробе.
            // Подвижная бронешторка (отдельный объект со своим коллайдером и позициями closed/open).
            Vector3 closedLocal = new Vector3(0.020f, 0f, 0f); // Закрыто: плита 1.02×1.50 м поверх стекла (полное перекрытие с запасом по краям).
            Vector3 openLocal = new Vector3(0.020f, 0.63f, 0f); // Открыто: шторка поднята в короб над окном и подтянута по высоте (ShutterOpenScale).
            Transform shutter = RuntimeKit.Child("Shutter", rootGo.transform, closedLocal); // Контейнер шторки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorPlate", shutter, Vector3.zero, new Vector3(0.05f, 1.02f, 1.50f), armor, Layers.Van, false, 0.3f); // Основная бронеплита.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RibTop", shutter, new Vector3(0.032f, 0.36f, 0f), new Vector3(0.024f, 0.06f, 1.36f), plate, Layers.Van, false, 0.34f); // Верхнее ребро жёсткости.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RibBottom", shutter, new Vector3(0.032f, -0.36f, 0f), new Vector3(0.024f, 0.06f, 1.36f), plate, Layers.Van, false, 0.34f); // Нижнее ребро.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RibCenter", shutter, new Vector3(0.034f, 0f, 0f), new Vector3(0.028f, 0.94f, 0.07f), plate, Layers.Van, false, 0.34f); // Центральная стойка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HazardL", shutter, new Vector3(0.034f, 0f, -0.62f), new Vector3(0.02f, 0.86f, 0.06f), yellow, Layers.Van, false); // Жёлтая полоса слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HazardR", shutter, new Vector3(0.034f, 0f, 0.62f), new Vector3(0.02f, 0.86f, 0.06f), yellow, Layers.Van, false); // Жёлтая полоса справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LockBracket", shutter, new Vector3(0.045f, -0.37f, 0.56f), new Vector3(0.045f, 0.14f, 0.12f), yellow, Layers.Van, false); // Замок-защёлка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GrabHandle", shutter, new Vector3(0.05f, -0.45f, -0.16f), new Vector3(0.04f, 0.05f, 0.34f), bolt, Layers.Van, false, 0.4f); // Скоба для руки.
            BoxCollider sc = shutter.gameObject.AddComponent<BoxCollider>(); // Отдельный коллайдер шторки.
            // v0.76: строго область стекла двери (центр +0.27 = world 2.43, высота 0.76, ширина 1.60) — не спускается на нижнюю панель.
            sc.center = new Vector3(0f, DoorWindowColliderCenterY, 0f); sc.size = new Vector3(0.14f, DoorWindowColliderHeight, DoorWindowColliderWidth); sc.isTrigger = true; // Триггер (не влияет на физику).
            // Индикатор состояния на коробе.
            GameObject lampGo = RuntimeKit.Primitive(PrimitiveType.Sphere, "DoorStateLamp", rootGo.transform, new Vector3(0.072f, 0.63f, 0.60f), new Vector3(0.065f, 0.065f, 0.065f), lampClosed, Layers.Van, false, 0.4f); // Лампа.
            Renderer lampR = lampGo.GetComponent<Renderer>(); // Рендерер лампы.
            // v0.76: коллайдер окна двери (триггер, слой Window) — строго по стеклу верхней створки: world y 2.05..2.81, никогда не ниже линии среза 2.04.
            BoxCollider rc = rootGo.AddComponent<BoxCollider>(); // Коллайдер окна.
            rc.center = new Vector3(0.03f, DoorWindowColliderCenterY, 0f); rc.size = new Vector3(0.20f, DoorWindowColliderHeight, DoorWindowColliderWidth); rc.isTrigger = true; // Триггер только для взаимодействия по стеклу/шторке.
            aw.Init(this, 6, shutter, closedLocal, openLocal); // Состояние: закрыто, шторка на месте.
            aw.ShutterOpenScale = new Vector3(1f, 0.16f, 1f); // При открытии шторка складывается в короб над окном.
            aw.Lamp = lampR; aw.LampClosed = lampClosed; aw.LampOpen = lampOpen; aw.RefreshLamp(); // Индикатор.
            _doorWindow = aw; // Запоминаем окно двери (в общий список ArmorWindows не входит — там 6 боковых окон).
        }

        // v0.49: внутренний коллайдер-триггер салона (слой Default) для модуля Triggers частиц бури и Bounds-фильтра пыли.
        // Не участвует в физике/шагах/рейкастах взаимодействий (слой 0, isTrigger).
        void BuildStormCabinTrigger()
        {
            GameObject go = new GameObject("CabinStormTrigger"); // Объект-триггер.
            go.transform.SetParent(transform, false); // Дочерний корпусу (движется с броневиком).
            go.transform.localPosition = StormCabinLocalCenter; // Центр салона.
            go.layer = 0; // Нейтральный слой: не попадает в маски шагов/взаимодействий (Layers.Van/Window/...).
            BoxCollider bc = go.AddComponent<BoxCollider>(); // Коллайдер-коробка.
            bc.isTrigger = true; bc.center = Vector3.zero; bc.size = StormCabinLocalSize; // Объём салона.
            StormCabinTrigger = bc; // Публичный доступ для Particle Trigger / StormCabinShield / тестов.
        }

        // Выступающая колёсная арка из сегментов тяжёлой брони с болтами и жёлтой накладкой сверху.
        void BuildFender(Transform visual, float side, float wheelZ, Material armor, Material plate, Material yellow, Material bolt, Material weld)
        {
            Transform fender = RuntimeKit.Child("Fender_" + (side < 0 ? "L" : "R") + "_" + wheelZ, visual, Vector3.zero); // Контейнер арки.
            float cx = side * (WheelCenterX + 0.02f); // Центр арки по X: чуть наружу от центра расширенного колеса (2.14).
            float cy = FenderCenterY; // Приподнятый центр арки (под верхний ход подвески).
            float radius = FenderArcRadius; // Увеличенный радиус арки (зазор до шины при сжатии).
            float outerBoltX = cx + side * (FenderWidthX * 0.5f - 0.015f); // Болты на внешней кромке расширенной накладки.
            for (int k = -3; k <= 3; k++) // Семь сегментов дуги от -75° до +75°.
            {
                float deg = k * 25f; // Угол сегмента.
                float rad = deg * Mathf.Deg2Rad; // Радианы.
                Vector3 pos = new Vector3(cx, cy + Mathf.Cos(rad) * radius, wheelZ + Mathf.Sin(rad) * radius); // Точка на дуге.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Arch" + (k + 3), fender, pos, new Vector3(FenderWidthX, 0.08f, 0.45f), armor, Layers.Van, false, 0.3f, new Vector3(deg, 0f, 0f)); // Расширенный сегмент брони.
                AddBolt(fender, "ArchBoltA" + (k + 3), new Vector3(outerBoltX, pos.y, pos.z - 0.11f), new Vector3(0f, 0f, 90f), 0.085f, bolt); // Болт 1.
                AddBolt(fender, "ArchBoltB" + (k + 3), new Vector3(outerBoltX, pos.y, pos.z + 0.11f), new Vector3(0f, 0f, 90f), 0.085f, bolt); // Болт 2.
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArchTopPlate", fender, new Vector3(cx, cy + radius + 0.06f, wheelZ), new Vector3(FenderWidthX - 0.14f, 0.035f, 1.08f), plate, Layers.Van, false, 0.35f); // Расширенная верхняя броненакладка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArchTopHazard", fender, new Vector3(cx + side * 0.07f, cy + radius + 0.085f, wheelZ), new Vector3(0.58f, 0.018f, 0.16f), yellow, Layers.Van, false); // Жёлтая полоса сверху.
            WeldLine(fender, "ArchWeldL", new Vector3(cx, cy + radius + 0.04f, wheelZ - 0.56f), new Vector3(FenderWidthX - 0.22f, 0.03f, 0.035f), Vector3.zero, weld); // Сварной шов спереди арки.
            WeldLine(fender, "ArchWeldR", new Vector3(cx, cy + radius + 0.04f, wheelZ + 0.56f), new Vector3(FenderWidthX - 0.22f, 0.03f, 0.035f), Vector3.zero, weld); // Сварной шов сзади.
        }

        // Создаёт визуальные элементы открытой подвески для колеса: верхний и нижний рычаги, жёлтый амортизатор со штоком и кольцами.
        void BuildSuspension(float side, float wheelZ, int index, Material armor, Material plate, Material metal, Material yellow)
        {
            _axleArm[index] = RuntimeKit.Primitive(PrimitiveType.Cylinder, "AxleArm" + index, _suspensionRoot, Vector3.zero, new Vector3(0.11f, 0.35f, 0.11f), armor, Layers.Van, false, 0.36f).transform; // Верхний рычаг/полуось.
            _lowerArm[index] = RuntimeKit.Primitive(PrimitiveType.Cylinder, "LowerArm" + index, _suspensionRoot, Vector3.zero, new Vector3(0.075f, 0.35f, 0.075f), plate, Layers.Van, false, 0.36f).transform; // Нижний рычаг.
            _shockBody[index] = RuntimeKit.Primitive(PrimitiveType.Cylinder, "ShockBody" + index, _suspensionRoot, Vector3.zero, new Vector3(0.115f, 0.30f, 0.115f), yellow, Layers.Van, false, 0.4f).transform; // Жёлтый корпус амортизатора.
            _shockRod[index] = RuntimeKit.Primitive(PrimitiveType.Cylinder, "ShockRod" + index, _suspensionRoot, Vector3.zero, new Vector3(0.055f, 0.30f, 0.055f), metal, Layers.Van, false, 0.5f).transform; // Шток амортизатора.
            for (int k = 0; k < 3; k++) // Три кольца пружины на корпусе амортизатора.
                _shockRings[index * 3 + k] = HxTorus("ShockRing" + index + "_" + k, _suspensionRoot, _shockRingMesh, plate, Vector3.zero, Vector3.zero).transform; // Кольцо.
        }

        // Каждый кадр ставит рычаги и амортизаторы по фактическому положению колёс (колёса двигаются подвеской в LateUpdate).
        void UpdateSuspension()
        {
            if (_suspensionRoot == null) return; // Подвески нет.
            for (int i = 0; i < 4; i++) // По всем колёсам.
            {
                if (_wheels[i] == null) continue; // Нет колеса.
                float side = _mounts[i].x < 0f ? -1f : 1f; // Сторона.
                float z = _mounts[i].z; // Z колеса.
                float trail = z > 0f ? -1f : 1f; // Рычаги смотрят назад у передних колёс и вперёд у задних (открытая подвеска).
                Vector3 wc = transform.InverseTransformPoint(_wheels[i].position); // Центр колеса в локальных осях фургона.
                Vector3 armPivot = new Vector3(side * 1.65f, 0.88f, z + trail * 0.74f); // Шарнир верхнего рычага на расширенном борту.
                Vector3 hub = wc + new Vector3(0f, -0.02f, 0f); // Точка крепления к ступице.
                SetArmSegment(_axleArm[i], armPivot, hub, 0.11f); // Верхний рычаг.
                Vector3 lowerPivot = new Vector3(side * 1.67f, 0.60f, z + trail * 0.84f); // Шарнир нижнего рычага.
                Vector3 lowerHub = wc + new Vector3(0f, -0.18f, 0f); // Нижняя точка ступицы.
                SetArmSegment(_lowerArm[i], lowerPivot, lowerHub, 0.075f); // Нижний рычаг.
                Vector3 upper = new Vector3(side * 1.65f, 1.60f, z + trail * 0.86f); // Верхнее крепление амортизатора (вынесено за габарит шины).
                Vector3 lower = Vector3.Lerp(hub, armPivot, 0.35f) + Vector3.up * 0.08f; // Нижнее крепление на рычаге.
                Vector3 mid = Vector3.Lerp(upper, lower, 0.56f); // Стык корпуса и штока.
                SetArmSegment(_shockBody[i], upper, mid, 0.115f); // Корпус амортизатора.
                SetArmSegment(_shockRod[i], mid, lower, 0.055f); // Шток.
                Vector3 dir = (lower - upper).normalized; // Ось амортизатора.
                Quaternion ringRot = dir.sqrMagnitude > 0.001f ? Quaternion.FromToRotation(Vector3.forward, dir) : Quaternion.identity; // Ориентация колец вдоль оси.
                for (int k = 0; k < 3; k++) // Кольца пружины.
                {
                    Transform ring = _shockRings[i * 3 + k]; // Текущее кольцо.
                    if (ring == null) continue; // Нет кольца.
                    ring.localPosition = Vector3.Lerp(upper, mid, 0.18f + k * 0.30f); // Позиция вдоль корпуса.
                    ring.localRotation = ringRot; // Ось кольца вдоль амортизатора.
                }
            }
        }

        // v0.74: удлиняет видимый кожух рулевой колонки от штатной FBX-колонки (DashBody) до новой ступицы смещённого руля.
        // Цилиндр идёт по оси «торпедо → водитель» (наклон 20°), перекрывает старую колонку и входит в вал ступицы без зазора.
        void BuildSteeringColumnExtension(Transform visual, Transform wheelTilt)
        {
            Material sleeveMat = RuntimeKit.Lit("CockpitColumnSleeve", new Color(0.05f, 0.06f, 0.065f), 0.38f, 0.44f); // В тон CockpitMetalDark FBX-колонки.
            float tiltRad = SteeringWheelTiltDegrees * Mathf.Deg2Rad; // Наклон колонки/руля.
            Vector3 towardDriver = new Vector3(0f, Mathf.Sin(tiltRad), -Mathf.Cos(tiltRad)); // Ось колонки от торпедо к водителю.
            Vector3 basePos = new Vector3(-0.68f, SteeringColumnBaseY, SteeringColumnBaseZ); // Центр штатной FBX-колонки.
            Vector3 oldTip = basePos + towardDriver * (SteeringColumnFbxLength * 0.5f); // Передний торец штатной колонки.
            Vector3 anchor = basePos + towardDriver * 0.30f; // Начало удлинителя внутри старого кожуха (перекрытие ~15 см).
            Vector3 hubBack = wheelTilt.localPosition + wheelTilt.localRotation * new Vector3(0f, 0f, 0.080f); // Вал ступицы со стороны торпедо.
            Vector3 delta = hubBack - anchor; float len = delta.magnitude; // Длина нового кожуха.
            if (len < 0.001f) return; // Вырожденный случай.
            GameObject ext = RuntimeKit.Primitive(PrimitiveType.Cylinder, "SteeringColumnExtension", visual, (anchor + hubBack) * 0.5f, new Vector3(0.122f, len * 0.5f, 0.122f), sleeveMat, Layers.Van, false); // Цилиндр-кожух (D=0.122 м).
            ext.transform.localRotation = Quaternion.FromToRotation(Vector3.up, delta / len); // Ось цилиндра вдоль колонки.
            _steeringColumn = ext.transform; // Ссылка для тестов/отладки.
            GameObject collar = RuntimeKit.Primitive(PrimitiveType.Cylinder, "SteeringColumnCollar", visual, oldTip + towardDriver * 0.012f, new Vector3(0.136f, 0.024f, 0.136f), sleeveMat, Layers.Van, false); // Муфта-стык поверх старого торца.
            collar.transform.localRotation = Quaternion.FromToRotation(Vector3.up, towardDriver); // Вдоль оси колонки.
        }

        // v1.22: целевые точки хвата настоящих рук космонавта — дочерние объекты вращающегося меша руля (SteeringWheel / wheelPivot).
        // Локальные оси совпадают с рулём: X/Y — плоскость обода, Z — ось руля; при повороте руля точки вращаются вместе с ободом.
        void BuildSteeringGripTargets(Transform wheelPivot)
        {
            const float gripRadius = SteeringWheelRadius + 0.040f; // v1.29: строго на внешний обод (0.23 + 0.028 трубы + запас перчатки ≈ 0.270) — кисти разведены шире, не упираются в ступицу.
            const float towardDriverZ = -0.025f; // Смещение к водителю от плоскости обода (ладонь ложится на внешний обод сбоку).
            // v1.29: хват строго по бокам внешнего обода — «9 часов» (левый край) и «3 часа» (правый край).
            LeftHandGrip = RuntimeKit.Child("LeftHandGrip", wheelPivot, new Vector3(-gripRadius, 0f, towardDriverZ)); // Левая рука (9 часов).
            RightHandGrip = RuntimeKit.Child("RightHandGrip", wheelPivot, new Vector3(gripRadius, 0f, towardDriverZ)); // Правая рука (3 часа).
            // v1.29: локальные оси точек хвата задают естественный хват внешнего обода сбоку:
            // базис LookRotation(up, back) — большой палец вверх вдоль обода, ладонь внутрь к центру, запястье к водителю;
            // поворот вокруг вертикали руля (yaw ±22°) разворачивает кисти внутрь (пальцы обхватывают внешний круг сбоку),
            // наклон вокруг оси руля (pitch −28°) приподнимает кисть, чтобы она продолжала линию предплечья без залома в запястье.
            Quaternion baseRot = Quaternion.LookRotation(Vector3.up, Vector3.back);
            // v1.30: ладонь смотрит внутрь к ступице, большой палец — вверх вдоль обода, четыре пальца уходят вперёд
            // (к торпедо) и обхватывают обод с тыльной, обращённой к приборной панели стороны; без наклона кисти,
            // который раньше разворачивал пальцы по диагонали и ломал хват.
            // v1.30b: лёгкий наклон кисти к линии предплечья (локти внизу у корпуса) — пальцы обхватывают обод с обратной
            // стороны, большой палец на ободе; без сильного наклона v1.29, который разворачивал пальцы по диагонали.
            LeftHandGrip.localRotation = Quaternion.AngleAxis(14f, Vector3.up) * Quaternion.AngleAxis(-22f, Vector3.right) * baseRot;
            RightHandGrip.localRotation = Quaternion.AngleAxis(-14f, Vector3.up) * Quaternion.AngleAxis(-22f, Vector3.right) * baseRot;
            LeftHandGrip.localScale = Vector3.one; RightHandGrip.localScale = Vector3.one;
        }

        // Ставит цилиндрический сегмент руки между точками a и b (в локальных координатах фургона).
        static void SetArmSegment(Transform segment, Vector3 a, Vector3 b, float thickness, bool unitMesh = false)
        {
            if (segment == null) return; // Нет сегмента.
            Vector3 delta = b - a; // Вектор от начала к концу.
            float len = delta.magnitude; // Длина сегмента.
            if (len < 1e-4f) return; // Вырожденный случай.
            segment.localPosition = (a + b) * 0.5f; // Середина отрезка.
            segment.localRotation = Quaternion.FromToRotation(Vector3.up, delta / len); // Ось Y рукава — вдоль руки.
            segment.localScale = unitMesh ? new Vector3(thickness, len, thickness) : new Vector3(thickness, len * 0.5f + thickness * 0.35f, thickness); // v0.66: единичный меш рукава (длина 1, диаметр 1) vs Unity-цилиндр (высота 2).
        }

        // Строит гладкий тор (обод руля) в плоскости XY с осью Z: majorR — радиус обода, tubeR — толщина, segU/segV — сегменты.
        static Mesh BuildTorusMesh(float majorR, float tubeR, int segU, int segV)
        {
            int vCount = (segU + 1) * (segV + 1); // Число вершин сетки.
            Vector3[] verts = new Vector3[vCount]; // Позиции.
            Vector3[] normals = new Vector3[vCount]; // Нормали (гладкое затенение).
            Vector2[] uvs = new Vector2[vCount]; // UV.
            int[] tris = new int[segU * segV * 6]; // Два треугольника на ячейку.
            int vi = 0; // Индекс вершины.
            for (int i = 0; i <= segU; i++) // По большому кругу.
            {
                float u = i / (float)segU * Mathf.PI * 2f; // Угол вдоль обода.
                float cu = Mathf.Cos(u), su = Mathf.Sin(u); // Косинус/синус.
                for (int j = 0; j <= segV; j++) // По сечению трубки.
                {
                    float v = j / (float)segV * Mathf.PI * 2f; // Угол вокруг трубки.
                    float cv = Mathf.Cos(v), sv = Mathf.Sin(v); // Косинус/синус.
                    float r = majorR + tubeR * cv; // Радиус точки от центра тора.
                    verts[vi] = new Vector3(r * cu, r * su, tubeR * sv); // Точка на торе.
                    normals[vi] = new Vector3(cv * cu, cv * su, sv); // Нормаль.
                    uvs[vi] = new Vector2(i / (float)segU, j / (float)segV); // UV.
                    vi++; // Следующая вершина.
                }
            }
            int ti = 0; // Индекс треугольника.
            for (int i = 0; i < segU; i++) // Ячейки по большому кругу.
            {
                for (int j = 0; j < segV; j++) // Ячейки по сечению.
                {
                    int a = i * (segV + 1) + j; // Вершина 0.
                    int b = (i + 1) * (segV + 1) + j; // Вершина 1.
                    int c = (i + 1) * (segV + 1) + j + 1; // Вершина 2.
                    int d = i * (segV + 1) + j + 1; // Вершина 3.
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = c; // Первый треугольник.
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = d; // Второй треугольник.
                }
            }
            Mesh mesh = new Mesh { name = "SteeringRimTorus" }; // Новый меш.
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uvs; mesh.triangles = tris; // Заполняем.
            mesh.RecalculateBounds(); // Границы.
            return mesh; // Готово.
        }

        // Создаёт объект-тор с мешем в локальной позиции/ориентации родителя (ободы, кольца, бандажи).
        GameObject HxTorus(string name, Transform parent, Mesh mesh, Material mat, Vector3 localPos, Vector3 localEuler)
        {
            GameObject go = RuntimeKit.MeshObject(name, parent, mesh, mat, Layers.Van, false); // Объект с готовым мешем.
            go.transform.localPosition = localPos; // Локальная позиция.
            go.transform.localEulerAngles = localEuler; // Локальный поворот.
            return go; // Готово.
        }

        // Материал столешницы камбуза (холодный металлизированный композит, без «дерева»).
        static Material HxCabinetTop()
        {
            return RuntimeKit.Lit("HxCounterTop", new Color(0.52f, 0.58f, 0.62f), 0.55f, 0.45f); // Серо-синий композит.
        }

        // Строит компактный индустриальный верстак-терминал в салоне: тумба с ящиками, столешница, щит с инструментами,
        // монитор с подсветкой, клавиатура, инструменты и лампа. Всё привязано к корпусу (дочерний объект visual) и движется с фургоном.
        void BuildWorkbench(Transform visual, Material armor, Material panel, Material metal, Material accent, Material cyanGlow, Material yellow, Material dark)
        {
            Material wbBody = RuntimeKit.Lit("WbBody", new Color(0.15f, 0.19f, 0.24f), 0.35f, 0.34f); // Корпус тумбы.
            Material wbTop = RuntimeKit.Lit("WbTop", new Color(0.36f, 0.42f, 0.48f), 0.55f, 0.42f); // Металлическая столешница.
            Material wbDrawer = RuntimeKit.Lit("WbDrawer", new Color(0.24f, 0.29f, 0.35f), 0.40f, 0.34f); // Фасады ящиков.
            Material wbScreen = RuntimeKit.Lit("WbScreen", new Color(0.10f, 0.52f, 0.72f), 0f, 0.4f, new Color(0.22f, 1.0f, 1.45f)); // Светящийся экран терминала.
            Material wbGlyph = RuntimeKit.Lit("WbGlyph", new Color(0.85f, 0.98f, 1f), 0f, 0.3f, new Color(0.9f, 1.5f, 1.8f)); // Строки на экране.
            Material wbAmber = RuntimeKit.Lit("WbAmber", new Color(0.95f, 0.66f, 0.24f), 0.1f, 0.35f, new Color(0.55f, 0.32f, 0.08f)); // Янтарные клавиши/канистра.
            Material wbRed = RuntimeKit.Lit("WbRed", new Color(0.82f, 0.22f, 0.14f), 0.15f, 0.35f); // Красные рукоятки инструментов.
            Material wbGreen = RuntimeKit.Lit("WbGreen", new Color(0.25f, 0.85f, 0.55f), 0.1f, 0.35f, new Color(0.12f, 0.55f, 0.3f)); // Зелёный индикатор.
            Material wbSpark = RuntimeKit.Lit("WbSpark", new Color(1f, 0.78f, 0.35f), 0f, 0.3f, new Color(2.6f, 1.4f, 0.4f)); // Искра сборки.
            // Корень верстака: встроен вдоль ЛЕВОЙ стены за водителем (x≈-1.30), лицом в центр; по высоте ниже оконных шторок.
            // Отрицательный масштаб по X разворачивает готовую модель лицом в салон (к центру), по Y 0.82 — компактнее под подоконником.
            Transform root = RuntimeKit.Child("Workbench", visual, new Vector3(-1.30f, 0.965f, -1.38f)); // Привязан к корпусу (visual) — едет вместе с броневиком; стоит на полу 0.96.
            root.localScale = new Vector3(-1f, 0.78f, 1f); // Зеркалим по X к центру салона, сжимаем по высоте под окно (верх 1.98 < подоконника 1.98).
            _workbenchRoot = root; // Запоминаем.
            // --- Тумба, ножки, ящики ---
            for (int sx = -1; sx <= 1; sx += 2) for (int sz = -1; sz <= 1; sz += 2) // Четыре опоры.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Leg", root, new Vector3(sx * 0.19f, 0.06f, sz * 0.54f), new Vector3(0.07f, 0.12f, 0.07f), dark, Layers.Van, false); // Ножка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Cabinet", root, new Vector3(0f, 0.44f, 0f), new Vector3(0.46f, 0.64f, 1.16f), wbBody, Layers.Van, false); // Тумба.
            RuntimeKit.Primitive(PrimitiveType.Cube, "KickPlate", root, new Vector3(-0.225f, 0.15f, 0f), new Vector3(0.02f, 0.12f, 1.12f), dark, Layers.Van, false); // Цоколь.
            for (int d = 0; d < 3; d++) // Три ящика с ручками (лицом в салон, local −X).
            {
                float dy = 0.27f + d * 0.21f; // Высота ящика.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DrawerFront" + d, root, new Vector3(-0.243f, dy, -0.24f), new Vector3(0.03f, 0.17f, 0.54f), wbDrawer, Layers.Van, false); // Фасад.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DrawerHandle" + d, root, new Vector3(-0.27f, dy + 0.02f, -0.24f), new Vector3(0.03f, 0.03f, 0.24f), metal, Layers.Van, false); // Ручка.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DrawerTag" + d, root, new Vector3(-0.26f, dy - 0.04f, -0.44f), new Vector3(0.012f, 0.045f, 0.07f), yellow, Layers.Van, false); // Жёлтая бирка.
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "ShelfRecess", root, new Vector3(-0.235f, 0.50f, 0.30f), new Vector3(0.02f, 0.42f, 0.40f), dark, Layers.Van, false); // Ниша-полка справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ShelfCanister", root, new Vector3(-0.22f, 0.42f, 0.34f), new Vector3(0.10f, 0.20f, 0.14f), wbAmber, Layers.Van, false); // Янтарная канистра.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ShelfLed", root, new Vector3(-0.255f, 0.68f, 0.30f), new Vector3(0.012f, 0.02f, 0.34f), cyanGlow, Layers.Van, false); // Синяя подсветка полки.
            // --- Столешница и передняя кромка ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Top", root, new Vector3(0f, 0.80f, 0f), new Vector3(0.54f, 0.06f, 1.24f), wbTop, Layers.Van, false); // Столешница.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TopEdge", root, new Vector3(-0.272f, 0.80f, 0f), new Vector3(0.012f, 0.045f, 1.22f), accent, Layers.Van, false); // Синяя кромка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TopHazardL", root, new Vector3(-0.274f, 0.80f, -0.56f), new Vector3(0.014f, 0.05f, 0.08f), yellow, Layers.Van, false); // Жёлтый маркер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TopHazardR", root, new Vector3(-0.274f, 0.80f, 0.56f), new Vector3(0.014f, 0.05f, 0.08f), yellow, Layers.Van, false); // Жёлтый маркер.
            // --- Задний щит с инструментами и экраном (со стороны стены) ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Backboard", root, new Vector3(0.235f, 1.00f, 0f), new Vector3(0.04f, 0.36f, 1.20f), wbBody, Layers.Van, false); // Щит.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BackTopLed", root, new Vector3(0.205f, 1.20f, 0f), new Vector3(0.02f, 0.02f, 1.16f), cyanGlow, Layers.Van, false); // Синяя линия сверху щита.
            // Монитор терминала (левая половина щита, лицом в салон −X): тяжёлая рамка, светящийся экран, строки, стойка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MonitorFrame", root, new Vector3(0.20f, 1.02f, -0.22f), new Vector3(0.06f, 0.36f, 0.54f), armor, Layers.Van, false, 0.2f); // Рамка монитора.
            _wbScreenMat = wbScreen; // Запоминаем материал экрана (для пульсации при сборке).
            RuntimeKit.Primitive(PrimitiveType.Cube, "MonitorScreen", root, new Vector3(0.167f, 1.02f, -0.22f), new Vector3(0.012f, 0.28f, 0.44f), wbScreen, Layers.Van, false); // Экран (яркая бирюзовая подсветка).
            for (int g = 0; g < 4; g++) // Строки интерфейса на экране.
                RuntimeKit.Primitive(PrimitiveType.Cube, "MonitorGlyph" + g, root, new Vector3(0.158f, 1.12f - g * 0.06f, -0.29f + (g % 2) * 0.05f), new Vector3(0.006f, 0.022f, 0.20f - g * 0.025f), wbGlyph, Layers.Van, false); // Строка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MonitorStand", root, new Vector3(0.215f, 0.875f, -0.22f), new Vector3(0.05f, 0.09f, 0.16f), armor, Layers.Van, false); // Стойка монитора.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MonitorLed", root, new Vector3(0.158f, 0.875f, -0.44f), new Vector3(0.01f, 0.02f, 0.02f), wbGreen, Layers.Van, false); // Зелёный индикатор питания.
            // Инструменты на щите (правая половина): гаечный ключ, молоток, отвёртка, плоскогубцы.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolWrenchShaft", root, new Vector3(0.205f, 1.03f, 0.14f), new Vector3(0.025f, 0.26f, 0.05f), metal, Layers.Van, false, 0.4f); // Стержень ключа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolWrenchHeadTop", root, new Vector3(0.205f, 1.17f, 0.14f), new Vector3(0.03f, 0.07f, 0.11f), metal, Layers.Van, false, 0.4f); // Зев ключа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolWrenchHeadBottom", root, new Vector3(0.205f, 0.89f, 0.14f), new Vector3(0.03f, 0.06f, 0.09f), metal, Layers.Van, false, 0.4f); // Второй зев.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolHammerHandle", root, new Vector3(0.205f, 1.00f, 0.30f), new Vector3(0.028f, 0.32f, 0.045f), wbAmber, Layers.Van, false, 0.4f); // Рукоять молотка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolHammerHead", root, new Vector3(0.195f, 1.17f, 0.30f), new Vector3(0.07f, 0.08f, 0.17f), metal, Layers.Van, false, 0.4f); // Головка молотка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolScrewdriverHandle", root, new Vector3(0.20f, 1.08f, 0.44f), new Vector3(0.04f, 0.13f, 0.065f), wbRed, Layers.Van, false, 0.4f); // Рукоять отвёртки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolScrewdriverShaft", root, new Vector3(0.20f, 0.965f, 0.44f), new Vector3(0.016f, 0.16f, 0.022f), metal, Layers.Van, false, 0.4f); // Жало отвёртки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolPliersL", root, new Vector3(0.205f, 1.02f, 0.54f), new Vector3(0.025f, 0.24f, 0.035f), wbRed, Layers.Van, false, 0.4f, new Vector3(7f, 0f, 0f)); // Губка плоскогубцев.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ToolPliersR", root, new Vector3(0.205f, 1.02f, 0.57f), new Vector3(0.025f, 0.24f, 0.035f), wbRed, Layers.Van, false, 0.4f, new Vector3(-7f, 0f, 0f)); // Вторая губка.
            for (int p = 0; p < 4; p++) RuntimeKit.Primitive(PrimitiveType.Sphere, "Peg" + p, root, new Vector3(0.185f, 1.14f - p * 0.085f, 0.36f), new Vector3(0.03f, 0.03f, 0.03f), metal, Layers.Van, false); // Крючки-держатели.
            // --- Клавиатура, лоток с деталями и инструменты на столешнице ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Keyboard", root, new Vector3(-0.07f, 0.842f, -0.20f), new Vector3(0.22f, 0.025f, 0.44f), dark, Layers.Van, false); // Основание клавиатуры.
            for (int row = 0; row < 3; row++) for (int col = 0; col < 6; col++) // Клавиши.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Key", root, new Vector3(-0.085f + row * 0.045f, 0.862f, -0.36f + col * 0.062f), new Vector3(0.03f, 0.015f, 0.045f), wbAmber, Layers.Van, false); // Янтарная клавиша.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Tray", root, new Vector3(0.02f, 0.84f, 0.12f), new Vector3(0.24f, 0.025f, 0.22f), armor, Layers.Van, false); // Лоток для деталей.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TrayCrystalA", root, new Vector3(0.00f, 0.875f, 0.08f), new Vector3(0.05f, 0.09f, 0.05f), cyanGlow, Layers.Van, false, 0.4f, new Vector3(0f, 30f, 12f)); // Кристалл в лотке.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TrayCrystalB", root, new Vector3(0.06f, 0.87f, 0.16f), new Vector3(0.04f, 0.07f, 0.04f), wbAmber, Layers.Van, false, 0.4f, new Vector3(10f, 15f, -14f)); // Второй кристалл.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LooseWrench", root, new Vector3(-0.08f, 0.845f, 0.34f), new Vector3(0.035f, 0.035f, 0.26f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 18f, 0f)); // Ключ на столе.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LooseWrenchHead", root, new Vector3(-0.12f, 0.847f, 0.46f), new Vector3(0.075f, 0.032f, 0.075f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 18f, 0f)); // Головка ключа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LooseScrewdriverHandle", root, new Vector3(-0.02f, 0.85f, 0.48f), new Vector3(0.045f, 0.04f, 0.12f), wbRed, Layers.Van, false, 0.4f, new Vector3(0f, -24f, 0f)); // Отвёртка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LooseScrewdriverShaft", root, new Vector3(-0.06f, 0.85f, 0.36f), new Vector3(0.02f, 0.02f, 0.18f), metal, Layers.Van, false, 0.4f, new Vector3(0f, -24f, 0f)); // Жало.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UnderTopLed", root, new Vector3(-0.262f, 0.748f, 0f), new Vector3(0.014f, 0.022f, 1.0f), cyanGlow, Layers.Van, false); // Подсветка под столешницей.
            // --- Анимация сборки: искра над столешницей + локальный свет ---
            GameObject spark = RuntimeKit.Primitive(PrimitiveType.Sphere, "CraftSpark", root, new Vector3(-0.22f, 0.96f, -0.10f), new Vector3(0.01f, 0.01f, 0.01f), wbSpark, Layers.Van, false); // Искра (скрыта в покое).
            spark.SetActive(false); _wbSparkGo = spark; // Запоминаем.
            GameObject lightGo = new GameObject("WorkbenchLight"); // Лампа верстака.
            lightGo.transform.SetParent(root, false); // На верстак (едет с фургоном).
            lightGo.transform.localPosition = new Vector3(-0.26f, 0.42f, 0f); // Над столешницей, чуть в стороне от экрана.
            _wbLight = lightGo.AddComponent<Light>(); // Компонент Light.
            _wbLight.type = LightType.Point; _wbLight.range = 2.4f; _wbLight.intensity = _wbBaseIntensity; _wbLight.color = new Color(0.55f, 0.88f, 1f); _wbLight.shadows = LightShadows.None; // Мягкая бирюзовая подсветка.
            // --- Интерактивный collider и маркер (слой Workbench — только для Raycast) ---
            root.gameObject.layer = Layers.Workbench; // Слой взаимодействия.
            BoxCollider bc = root.gameObject.AddComponent<BoxCollider>(); // Коллайдер-триггер для наведения камеры.
            bc.center = new Vector3(0f, 0.70f, 0f); bc.size = new Vector3(0.66f, 1.42f, 1.34f); bc.isTrigger = true; // Габарит верстака.
            _workbench = root.gameObject.AddComponent<Workbench>(); // Маркер.
            _workbench.AimLocalOffset = new Vector3(-0.12f, 1.12f, -0.16f); // Точка прицеливания (экран/столешница) — с учётом масштаба 0.82.
            // Дочерние коллайдеры не нужны; слой Workbench назначен только корню.
        }

        // Включает/выключает анимацию сборки на верстаке (вызывает CraftingSystem на время крафта).
        public void SetWorkbenchCrafting(bool active)
        {
            if (NetworkSyncActive) // v1.43: в коопе состояние верстака — серверная NetworkVariable<bool> + ServerRpc.
            {
                if (NetSync.IsServerSide) NetSync.ServerSetWorkbenchCrafting(active); else NetSync.RequestSetWorkbenchCraftingServerRpc(active);
                return;
            }
            ApplyWorkbenchCraftingFromNetwork(active); // Соло/локально.
        }

        // v1.43: локальное применение состояния верстака (соло или по NetworkVariable у всех).
        public void ApplyWorkbenchCraftingFromNetwork(bool active)
        {
            _wbCrafting = active; _wbCraftT = 0f; // Состояние и таймер.
            if (_wbSparkGo != null) _wbSparkGo.SetActive(active); // Искра видна только во время сборки.
            if (!active && _wbLight != null) _wbLight.intensity = _wbBaseIntensity; // Возвращаем базовую яркость.
        }

        // v1.43: публичное обновление визуала энергосистемы (вызывается VanNetworkSync после серверной зарядки).
        public void UpdateVehicleSystemsPublic() { UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); }

        // Анимация верстака во время сборки: мерцающая искра над столешницей и пульсация света.
        void UpdateWorkbenchAnimation(float dt)
        {
            if (!_wbCrafting) return; // Сборка не идёт.
            _wbCraftT += dt; // Время.
            float pulse = 0.5f + 0.5f * Mathf.Sin(_wbCraftT * 26f); // Быстрое мерцание.
            if (_wbSparkGo != null) // Искра.
            {
                float sc = 0.10f + 0.15f * pulse; // Размер.
                _wbSparkGo.transform.localScale = new Vector3(sc, sc, sc); // Масштаб.
                _wbSparkGo.transform.localPosition = new Vector3(-0.24f + 0.05f * Mathf.Sin(_wbCraftT * 17f), 0.95f + 0.12f * pulse, -0.12f + 0.32f * Mathf.Sin(_wbCraftT * 9f)); // Метался над столешницей.
            }
            if (_wbLight != null) _wbLight.intensity = _wbBaseIntensity + 1.3f * pulse; // Свет пульсирует.
        }

        // ——— Интерактивная физическая приборная панель (v0.17): герметичность, детектор радиации/бури, заряд, тумблеры ———
        void BuildDashboard(Transform visual, Material armor, Material panel, Material metal, Material accent, Material cyanGlow, Material yellow, Material dark)
        {
            _hermeticOnMat = RuntimeKit.Lit("DashHermeticOn", new Color(0.18f, 0.95f, 0.42f), 0f, 0.3f, new Color(0.18f, 1.7f, 0.52f)); // Зелёный «герметично».
            _hermeticOffMat = RuntimeKit.Lit("DashHermeticOff", new Color(1f, 0.16f, 0.12f), 0f, 0.3f, new Color(1.9f, 0.12f, 0.08f)); // Красный «открыта шторка».
            _fuseOkMat = RuntimeKit.Lit("DashFuseOk", new Color(0.25f, 0.95f, 0.55f), 0f, 0.3f, new Color(0.2f, 1.2f, 0.55f)); // Щиток в норме.
            _fuseBadMat = RuntimeKit.Lit("DashFuseBad", new Color(1f, 0.55f, 0.16f), 0f, 0.3f, new Color(1.5f, 0.55f, 0.1f)); // Сбой электроники.
            _chargeFullMat = RuntimeKit.Lit("DashChargeFull", new Color(0.25f, 0.95f, 0.65f), 0f, 0.3f, new Color(0.2f, 1.3f, 0.7f)); // Заряд > 50%.
            _chargeMidMat = RuntimeKit.Lit("DashChargeMid", new Color(1f, 0.78f, 0.25f), 0f, 0.3f, new Color(1.2f, 0.75f, 0.16f)); // Заряд 20–50%.
            _chargeLowMat = RuntimeKit.Lit("DashChargeLow", new Color(1f, 0.25f, 0.18f), 0f, 0.3f, new Color(1.5f, 0.2f, 0.12f)); // Заряд < 20%.
            _chargeOffMat = RuntimeKit.Lit("DashChargeOff", new Color(0.08f, 0.10f, 0.13f), 0.2f, 0.25f); // Погасший сегмент.
            _lowBatteryOnMat = RuntimeKit.Lit("DashLowBatteryOn", new Color(1f, 0.20f, 0.08f), 0f, 0.3f, new Color(2.5f, 0.25f, 0.06f)); // v0.25: яркий красно-оранжевый индикатор низкого заряда.
            _lowBatteryOffMat = RuntimeKit.Lit("DashLowBatteryOff", new Color(0.10f, 0.05f, 0.04f), 0.15f, 0.2f, new Color(0.02f, 0.005f, 0.003f)); // Погасший индикатор низкого заряда.
            _emergencyDashOnMat = RuntimeKit.Lit("DashEmergencyOn", new Color(0.62f, 0.15f, 0.06f), 0f, 0.25f, new Color(0.52f, 0.10f, 0.03f)); // v0.25: тусклая аварийная подсветка приборки при 0%.
            _emergencyDashOffMat = RuntimeKit.Lit("DashEmergencyOff", new Color(0.06f, 0.05f, 0.05f), 0.15f, 0.2f, new Color(0.01f, 0.01f, 0.01f)); // Выключенная аварийная полоса.
            _generatorCoreMat = RuntimeKit.Lit("GenCoreOn", new Color(0.45f, 0.92f, 1f), 0.1f, 0.5f, new Color(0.45f, 1.4f, 1.9f)); // Кристалл приёмника (зарядка).
            _generatorCoreOffMat = RuntimeKit.Lit("GenCoreOff", new Color(0.20f, 0.25f, 0.42f), 0.2f, 0.45f, new Color(0.08f, 0.12f, 0.25f)); // Кристалл в покое.

            // v0.20: приборная панель поднята и наклонена по локальной X на 50° вверх/к лицу водителя (плоскость больше не «лежит»)).
            // Корень: перед водителем (x=-0.38), нижний край опирается на торпедо, верхний — выше дуги руля, но ниже кромки лобового стекла.
            _dashboardRoot = RuntimeKit.Child("DashboardPanel", visual, new Vector3(-0.50f, 2.28f, 2.80f), Quaternion.Euler(DashboardTiltDegrees, 0f, 0f)); // Наклонённая приборная панель.
            _dashboardRoot.localScale = Vector3.one * DashboardDetailScale; // v1.37: мелкие детали приборки (кнопки, шкалы, тумблеры) чуть крупнее.
            RuntimeKit.Primitive(PrimitiveType.Cube, "PanelPlate", _dashboardRoot, new Vector3(0f, 0f, 0.012f), new Vector3(DashboardPanelWidth, DashboardPanelHeight, 0.03f), dark, Layers.Van, false, 0.3f); // Тёмная лицевая пластина 1.00×0.22 м.
            RuntimeKit.Primitive(PrimitiveType.Cube, "PanelAccent", _dashboardRoot, new Vector3(0f, 0.102f, 0.004f), new Vector3(DashboardPanelWidth - 0.02f, 0.012f, 0.012f), accent, Layers.Van, false); // Синяя кромка панели.
            // Опорные кронштейны от торпедо к нижней кромке панели (чтобы щиток не выглядел висящим в воздухе).
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashBracketL", visual, new Vector3(-0.90f, 2.21f, 2.72f), new Vector3(0.08f, 0.10f, 0.14f), armor, Layers.Van, false, 0.3f, new Vector3(18f, 0f, 0f)); // Левый кронштейн.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashBracketR", visual, new Vector3(-0.10f, 2.21f, 2.72f), new Vector3(0.08f, 0.10f, 0.14f), armor, Layers.Van, false, 0.3f, new Vector3(18f, 0f, 0f)); // Правый кронштейн.

            // --- Индикатор герметичности (гермозамок): зелёный ровный / красный мигающий + писк ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "HermeticPanel", _dashboardRoot, new Vector3(-0.38f, 0f, -0.012f), new Vector3(0.16f, 0.115f, 0.02f), armor, Layers.Van, false, 0.3f); // Подложка индикатора.
            GameObject hl = RuntimeKit.Primitive(PrimitiveType.Sphere, "HermeticLed", _dashboardRoot, new Vector3(-0.425f, 0.005f, -0.035f), new Vector3(0.052f, 0.052f, 0.03f), _hermeticOnMat, Layers.Van, false, 0.4f); // Светодиод герметичности.
            _hermeticLed = hl.GetComponent<Renderer>(); // Запоминаем.
            _hermeticPulse = hl.AddComponent<PulseGlow>(); _hermeticPulse.Target = _hermeticLed; _hermeticPulse.Color = new Color(0.25f, 1f, 0.45f); _hermeticPulse.MinIntensity = 0.85f; _hermeticPulse.MaxIntensity = 1f; _hermeticPulse.Speed = 0.2f; // Ровное зелёное свечение.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HermeticBarA", _dashboardRoot, new Vector3(-0.36f, 0.025f, -0.026f), new Vector3(0.075f, 0.018f, 0.01f), _hermeticOnMat, Layers.Van, false); // Зелёная полоска-дублёр.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HermeticBarB", _dashboardRoot, new Vector3(-0.36f, -0.015f, -0.026f), new Vector3(0.075f, 0.018f, 0.01f), _hermeticOffMat, Layers.Van, false); // Красная полоска-дублёр.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HermeticLabelBar", _dashboardRoot, new Vector3(-0.38f, -0.047f, -0.024f), new Vector3(0.11f, 0.008f, 0.008f), yellow, Layers.Van, false); // Жёлтая метка-подпись.

            // --- Бортовой детектор радиации и бури: шкала со стрелкой и треском Гейгера ---
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "GeigerDial", _dashboardRoot, new Vector3(-0.21f, 0f, -0.008f), new Vector3(0.135f, 0.008f, 0.135f), panel, Layers.Van, false, 0.35f, new Vector3(90f, 0f, 0f)); // Круглая шкала.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "GeigerFace", _dashboardRoot, new Vector3(-0.21f, 0f, -0.019f), new Vector3(0.112f, 0.006f, 0.112f), dark, Layers.Van, false, 0.3f, new Vector3(90f, 0f, 0f)); // Тёмное поле шкалы.
            for (int k = -2; k <= 2; k++) // Пять рисок шкалы по дуге.
            {
                float ang = k * 26f * Mathf.Deg2Rad; // Угол риски.
                RuntimeKit.Primitive(PrimitiveType.Cube, "GeigerTick" + k, _dashboardRoot, new Vector3(-0.21f + Mathf.Sin(ang) * 0.047f, Mathf.Cos(ang) * 0.047f, -0.026f), new Vector3(0.008f, 0.018f, 0.006f), k >= 1 ? _hermeticOffMat : yellow, Layers.Van, false, 0.3f, new Vector3(0f, 0f, -k * 26f)); // Риска.
            }
            Transform needlePivot = RuntimeKit.Child("GeigerNeedle", _dashboardRoot, new Vector3(-0.21f, -0.005f, -0.032f)); // Пивот стрелки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "NeedleBlade", needlePivot, new Vector3(0f, 0.032f, 0f), new Vector3(0.009f, 0.072f, 0.006f), yellow, Layers.Van, false, 0.35f); // Стрелка.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "NeedleHub", _dashboardRoot, new Vector3(-0.21f, -0.005f, -0.035f), new Vector3(0.022f, 0.022f, 0.016f), metal, Layers.Van, false); // Ось стрелки.
            _geigerNeedle = needlePivot; // Запоминаем.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GeigerLabelBar", _dashboardRoot, new Vector3(-0.21f, -0.062f, -0.024f), new Vector3(0.10f, 0.008f, 0.008f), cyanGlow, Layers.Van, false); // Бирюзовая метка детектора.

            // --- Индикатор заряда батареи: 5 сегментов ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "ChargeBack", _dashboardRoot, new Vector3(-0.02f, 0f, -0.012f), new Vector3(0.25f, 0.075f, 0.02f), armor, Layers.Van, false); // Подложка шкалы заряда.
            for (int i = 0; i < 5; i++) // Пять сегментов.
            {
                GameObject seg = RuntimeKit.Primitive(PrimitiveType.Cube, "ChargeSeg" + i, _dashboardRoot, new Vector3(-0.118f + i * 0.049f, 0f, -0.026f), new Vector3(0.038f, 0.046f, 0.012f), _chargeFullMat, Layers.Van, false); // Сегмент.
                _chargeSegments.Add(seg.GetComponent<Renderer>()); // Запоминаем.
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "ChargeLabelBar", _dashboardRoot, new Vector3(-0.02f, -0.055f, -0.024f), new Vector3(0.16f, 0.008f, 0.008f), accent, Layers.Van, false); // Синяя метка батареи.
            // v0.25: отдельный мигающий индикатор низкого заряда (<=20%) рядом со шкалой батареи.
            GameObject lowLed = RuntimeKit.Primitive(PrimitiveType.Sphere, "LowBatteryLed", _dashboardRoot, new Vector3(-0.132f, 0.055f, -0.03f), new Vector3(0.026f, 0.026f, 0.014f), _lowBatteryOffMat, Layers.Van, false, 0.4f); // Индикатор низкого заряда.
            _lowBatteryLed = lowLed.GetComponent<Renderer>(); // Запоминаем.
            // v0.25: тусклая аварийная подсветка приборки при полной разрядке (0%).
            GameObject emStrip = RuntimeKit.Primitive(PrimitiveType.Cube, "DashEmergencyStrip", _dashboardRoot, new Vector3(0f, -0.102f, -0.024f), new Vector3(0.96f, 0.010f, 0.010f), _emergencyDashOffMat, Layers.Van, false); // Аварийная полоса внизу панели.
            _emergencyDashStrip = emStrip.GetComponent<Renderer>(); // Запоминаем.
            GameObject emLightGo = new GameObject("EmergencyDashLight"); // Аварийный источник света приборки.
            emLightGo.transform.SetParent(_dashboardRoot, false); emLightGo.transform.localPosition = new Vector3(0f, -0.01f, -0.16f); // Перед панелью, к водителю.
            _emergencyDashLight = emLightGo.AddComponent<Light>(); _emergencyDashLight.type = LightType.Point; _emergencyDashLight.color = new Color(1f, 0.32f, 0.14f); _emergencyDashLight.range = 1.35f; _emergencyDashLight.intensity = 0f; _emergencyDashLight.shadows = LightShadows.None; _emergencyDashLight.enabled = false; // Тусклый красно-янтарный свет.

            // --- Физические тумблеры: внешние фары и внутреннее освещение (Raycast E, щелчок в SFX) ---
            _toggleHeadlights = BuildDashboardToggle("ToggleHeadlights", new Vector3(0.205f, 0.0f, -0.012f), VanInteractKind.ToggleHeadlights, armor, yellow, metal, cyanGlow, dark); // Тумблер фар.
            _toggleInterior = BuildDashboardToggle("ToggleInteriorLights", new Vector3(0.375f, 0.0f, -0.012f), VanInteractKind.ToggleInteriorLights, armor, yellow, metal, cyanGlow, dark); // Тумблер света салона.
            // v0.21: существующие тумблеры становятся универсальными CockpitInteractiveButton (ЛКМ-Raycast из кресла + прежний E).
            if (_toggleHeadlights != null)
            {
                CockpitInteractiveButton hb = _toggleHeadlights.gameObject.AddComponent<CockpitInteractiveButton>(); // Компонент кнопки.
                hb.Configure(this, CockpitButtonId.Headlights, CockpitButtonMode.ToggleLever, "[ЛКМ] Внешние фары", "ФАРЫ", null, Vector3.zero, _toggleHeadlights.Led, _toggleHeadlights.LedOnMat, _toggleHeadlights.LedOffMat, _toggleHeadlights); // Настройка.
                _cockpitButtons.Add(hb); // В общий список.
            }
            if (_toggleInterior != null)
            {
                CockpitInteractiveButton ib = _toggleInterior.gameObject.AddComponent<CockpitInteractiveButton>(); // Компонент кнопки.
                ib.Configure(this, CockpitButtonId.InteriorLights, CockpitButtonMode.ToggleLever, "[ЛКМ] Свет в салоне", "САЛОН", null, Vector3.zero, _toggleInterior.Led, _toggleInterior.LedOnMat, _toggleInterior.LedOffMat, _toggleInterior); // Настройка.
                _cockpitButtons.Add(ib); // В общий список.
            }
            AddCockpitLabel(_dashboardRoot, "LabelHeadlights", "ФАРЫ", new Vector3(0.205f, -0.078f, -0.026f), 0.0072f, new Color(0.90f, 0.88f, 0.78f, 1f)); // Подпись тумблера фар.
            AddCockpitLabel(_dashboardRoot, "LabelInterior", "САЛОН", new Vector3(0.375f, -0.078f, -0.026f), 0.0072f, new Color(0.90f, 0.88f, 0.78f, 1f)); // Подпись тумблера света салона.

            // --- Пассажирский репитер (справа на торпедо): те же ключевые индикаторы в зоне видимости пассажира ---
            Transform pax = RuntimeKit.Child("PassengerDisplay", visual, new Vector3(1.26f, 2.07f, 2.745f)); // Панель пассажира (на светлой накладке справа).
            RuntimeKit.Primitive(PrimitiveType.Cube, "PaxPlate", pax, new Vector3(0f, 0f, 0.012f), new Vector3(0.24f, 0.10f, 0.025f), dark, Layers.Van, false, 0.3f); // Подложка.
            _passengerHermeticLed = RuntimeKit.Primitive(PrimitiveType.Sphere, "PaxHermeticLed", pax, new Vector3(-0.065f, 0.015f, -0.022f), new Vector3(0.038f, 0.038f, 0.02f), _hermeticOnMat, Layers.Van, false, 0.35f).GetComponent<Renderer>(); // Дубль герметичности.
            _passengerPowerLed = RuntimeKit.Primitive(PrimitiveType.Cube, "PaxPowerLed", pax, new Vector3(0.055f, 0.012f, -0.02f), new Vector3(0.10f, 0.028f, 0.01f), _chargeFullMat, Layers.Van, false, 0.3f).GetComponent<Renderer>(); // Дубль заряда.
            RuntimeKit.Primitive(PrimitiveType.Cube, "PaxAccent", pax, new Vector3(0f, -0.036f, 0.006f), new Vector3(0.20f, 0.008f, 0.008f), accent, Layers.Van, false); // Синяя метка.
        }

        // ——— v0.21: центральная консоль с механическими кнопками (ЛКМ-Raycast из кресла водителя/пассажира) ———
        void BuildCockpitConsole(Transform visual, Material armor, Material panel, Material metal, Material accent, Material cyanGlow, Material yellow, Material dark)
        {
            // Панель центральной консоли: тот же наклон 50°, что и у водительской приборки (эргономика v0.20 сохранена).
            Transform console = RuntimeKit.Child("CenterConsolePanel", visual, new Vector3(0.45f, 2.28f, 2.80f), Quaternion.Euler(DashboardTiltDegrees, 0f, 0f)); // Наклонённая центральная консоль.
            _centerConsoleRoot = console; // v0.43: запоминаем корень для привязки рамки кнопок из FBX.
            console.localScale = Vector3.one * DashboardDetailScale; // v1.37: мелкие детали центральной консоли чуть крупнее (вместе с коллайдерами кнопок).
            RuntimeKit.Primitive(PrimitiveType.Cube, "ConsolePlate", console, new Vector3(0f, 0f, 0.012f), new Vector3(0.84f, 0.22f, 0.03f), dark, Layers.Van, false, 0.3f); // Тёмная лицевая пластина 0.84×0.22 м.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ConsoleAccent", console, new Vector3(0f, 0.102f, 0.004f), new Vector3(0.82f, 0.012f, 0.012f), accent, Layers.Van, false); // Акцентная линия.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ConsoleBracketL", visual, new Vector3(0.09f, 2.21f, 2.72f), new Vector3(0.08f, 0.10f, 0.14f), armor, Layers.Van, false, 0.3f, new Vector3(18f, 0f, 0f)); // Левый кронштейн.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ConsoleBracketR", visual, new Vector3(0.81f, 2.21f, 2.72f), new Vector3(0.08f, 0.10f, 0.14f), armor, Layers.Van, false, 0.3f, new Vector3(18f, 0f, 0f)); // Правый кронштейн.
            AddCockpitLabel(console, "ConsoleTitle", "ЦЕНТРАЛЬНАЯ КОНСОЛЬ", new Vector3(0f, 0.082f, -0.026f), 0.0046f, new Color(0.42f, 0.86f, 1f, 1f)); // Заголовок консоли.
            // Материалы кнопок и светодиодов (Lit кэширует по имени).
            Material btnBase = RuntimeKit.Lit("CockpitBtnBase", new Color(0.10f, 0.12f, 0.16f), 0.35f, 0.3f); // Тёмный корпус/безель.
            Material btnDoor = RuntimeKit.Lit("CockpitBtnDoor", new Color(0.95f, 0.72f, 0.20f), 0.25f, 0.35f); // Жёлтая кнопка двери.
            Material btnRed = RuntimeKit.Lit("CockpitBtnRed", new Color(0.80f, 0.10f, 0.08f), 0.15f, 0.42f, new Color(0.45f, 0.03f, 0.02f)); // Красная кнопка герметизации.
            Material btnReset = RuntimeKit.Lit("CockpitBtnReset", new Color(0.22f, 0.72f, 0.86f), 0.2f, 0.4f, new Color(0.10f, 0.3f, 0.4f)); // Бирюзовая кнопка сброса.
            Material btnBoost = RuntimeKit.Lit("CockpitBtnBoost", new Color(0.18f, 0.32f, 0.82f), 0.2f, 0.4f, new Color(0.08f, 0.14f, 0.45f)); // Синяя кнопка форсажа.
            Material btnHorn = RuntimeKit.Lit("CockpitBtnHorn", new Color(0.88f, 0.80f, 0.42f), 0.2f, 0.4f); // Светло-жёлтая кнопка гудка.
            Material ledOn = RuntimeKit.Lit("CockpitLedOn", new Color(0.25f, 0.95f, 0.58f), 0f, 0.3f, new Color(0.2f, 1.3f, 0.7f)); // Зелёный LED.
            Material ledOff = RuntimeKit.Lit("CockpitLedOff", new Color(0.08f, 0.10f, 0.13f), 0.15f, 0.2f, new Color(0.02f, 0.03f, 0.04f)); // Погасший LED.
            Material ledRed = RuntimeKit.Lit("CockpitLedRed", new Color(1f, 0.18f, 0.12f), 0f, 0.3f, new Color(1.6f, 0.12f, 0.08f)); // Красный LED тревоги/открытых шторок.
            Material ledAmber = RuntimeKit.Lit("CockpitLedAmber", new Color(1f, 0.62f, 0.18f), 0f, 0.3f, new Color(1.4f, 0.6f, 0.12f)); // Янтарный LED ожидания/сбоя.
            Material ledCyan = RuntimeKit.Lit("CockpitLedCyan", new Color(0.38f, 0.85f, 1f), 0f, 0.3f, new Color(0.25f, 0.9f, 1.3f)); // Голубой LED форсажа/гудка.
            // v0.87: четыре ходовые кнопки нижней консоли — дверь/трап, сброс электроники, форсаж, клаксон.
            // Управление бронешторками (включая мастер-кнопку «Задраить все») перенесено на потолочную панель OverheadShutterPanel.
            BuildCockpitConsoleButton(console, CockpitButtonId.SideDoor, "ДВЕРЬ\nТРАП", new Vector3(-0.30f, 0.025f, -0.047f), btnDoor, btnBase, metal, ledOn, ledOff, "[ЛКМ] Боковая дверь и трап", 0.062f);
            BuildCockpitConsoleButton(console, CockpitButtonId.ResetElectronics, "СБРОС\nЭЛЕКТР.", new Vector3(0f, 0.025f, -0.047f), btnReset, btnBase, metal, ledOn, ledAmber, "[ЛКМ] Сброс электроники / перезапуск", 0.062f);
            BuildCockpitConsoleButton(console, CockpitButtonId.Boost, "ФОРСАЖ\nИМПУЛЬС", new Vector3(0.15f, 0.025f, -0.047f), btnBoost, btnBase, metal, ledCyan, ledOff, "[ЛКМ] Форсаж / импульс", 0.062f);
            BuildCockpitConsoleButton(console, CockpitButtonId.Horn, "ЗВУК\nКЛАКСОН", new Vector3(0.30f, 0.025f, -0.047f), btnHorn, btnBase, metal, ledAmber, ledOff, "[ЛКМ] Звуковой сигнал (клаксон)", 0.066f);
            // Заглушка на месте старой легенды «ГЕРМЕТ. ОКНА» (x=-0.15) — чтобы на нижней торпеде не осталось дублирующего управления шторками.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ConsoleShutterLegendBlank", console, new Vector3(-0.15f, -0.060f, -0.056f), new Vector3(0.102f, 0.050f, 0.012f), RuntimeKit.Lit("CockpitRubber", new Color(0.022f, 0.025f, 0.027f), 0.0f, 0.5f), Layers.Van, false, 0.3f);
        }

        // Создаёт одну механическую кнопку центральной консоли со своим коллайдером (слой Cockpit), светодиодом и подписью.
        CockpitInteractiveButton BuildCockpitConsoleButton(Transform console, CockpitButtonId id, string labelText, Vector3 localPos, Material capMat, Material bezelMat, Material ringMat,
            Material ledOn, Material ledOff, string hint, float diameter)
        {
            Transform root = RuntimeKit.Child("CockpitButton_" + id, console, localPos); // Корень кнопки.
            // v0.63: компактный соосный пирог без параллакса-«блинов»: все диски по центру root, с малой разницей глубин.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Bezel", root, new Vector3(0f, 0f, 0.002f), new Vector3(diameter + 0.034f, 0.005f, diameter + 0.034f), bezelMat, Layers.Van, false, 0.35f, new Vector3(90f, 0f, 0f)); // Корпус-безель (front z=-0.003).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Ring", root, new Vector3(0f, 0f, -0.003f), new Vector3(diameter + 0.012f, 0.004f, diameter + 0.012f), ringMat, Layers.Van, false, 0.35f, new Vector3(90f, 0f, 0f)); // Тонкое соосное кольцо (front z=-0.007).
            GameObject cap = RuntimeKit.Primitive(PrimitiveType.Cylinder, "Cap", root, new Vector3(0f, 0f, -0.007f), new Vector3(diameter, 0.008f, diameter), capMat, Layers.Van, false, 0.35f, new Vector3(90f, 0f, 0f)); // Подвижная кнопка (front z=-0.015).
            float ledX = 0.345f * (diameter + 0.034f); // Светодиод сидит на ободке безеля (45° вверх-влево), а не висит в воздухе.
            GameObject ledGo = RuntimeKit.Primitive(PrimitiveType.Sphere, "Led", root, new Vector3(-ledX, ledX, -0.008f), new Vector3(0.017f, 0.017f, 0.010f), ledOff, Layers.Van, false, 0.4f); // Светодиод на кромке ободка.
            Renderer ledR = ledGo.GetComponent<Renderer>(); // Рендерер LED.
            if (ledR != null) ledR.enabled = false; // v0.63: шарики-светодиоды у кнопок скрыты (остаются для логики/материалов, но не торчат на панели).
            AddCockpitLabel(root, "Label", labelText, new Vector3(0f, -0.079f, -0.026f), 0.0072f, new Color(0.90f, 0.88f, 0.78f, 1f)); // Подпись функции.
            BoxCollider bc = root.gameObject.AddComponent<BoxCollider>(); // Собственный коллайдер кнопки.
            // v0.68: коллайдер с запасом по ширине/высоте и выносом вперёд над поверхностью панели (-Z), чтобы прицел пешком из прохода надёжно цеплял кнопку.
            // Глубина 5.0 см: передняя грань ~3.5 см впереди корпуса кнопки, задняя — на 1.5 см глубже него (устойчиво к обзору сбоку и без перекрытия соседних кнопок).
            bc.isTrigger = true; bc.center = new Vector3(0f, -0.003f, -0.010f); bc.size = new Vector3(diameter + 0.040f, diameter + 0.046f, 0.050f); // Габарит кнопки с выносом вперёд.
            root.gameObject.layer = Layers.Cockpit; // Слой механических кнопок.
            CockpitInteractiveButton b = root.gameObject.AddComponent<CockpitInteractiveButton>(); // Универсальный компонент.
            b.Configure(this, id, CockpitButtonMode.PushButton, hint, labelText.Replace("\n", " "), cap.transform, new Vector3(0f, 0f, 0.004f), ledR, ledOn, ledOff); // v1.37: ход 4 мм — колпачок не входит в плоскость кольца/безеля (без z-fighting/лишних полигонов).
            _cockpitButtons.Add(b); // В список кнопок для сети/визуала.
            return b; // Готово.
        }

        // v0.24: ретро-монитор «Радар / Ночное видение» на наклонённой приборной панели перед водителем.
        // Кабинет в стиле ЭЛТ, экран-плоскость, козырёк, стрелка-компас и кнопка питания на корпусе (ЛКМ-Raycast).
        void BuildRadarMonitor(Material armor, Material panel, Material metal, Material accent, Material cyanGlow, Material yellow, Material dark)
        {
            Material bezel = RuntimeKit.Lit("RadarBezel", new Color(0.07f, 0.08f, 0.10f), 0.35f, 0.28f); // Тёмный безель ЭЛТ.
            Material caseMat = RuntimeKit.Lit("RadarCase", new Color(0.21f, 0.23f, 0.26f), 0.45f, 0.30f); // Серый металлический корпус.
            Material vent = RuntimeKit.Lit("RadarVent", new Color(0.03f, 0.04f, 0.05f), 0.25f, 0.2f); // Тёмные вентиляционные щели.
            Material btnCap = RuntimeKit.Lit("RadarBtnCap", new Color(0.95f, 0.72f, 0.20f), 0.25f, 0.35f); // Жёлтая кнопка питания (в стиле кабины).
            Material btnBase = RuntimeKit.Lit("CockpitBtnBase", new Color(0.10f, 0.12f, 0.16f), 0.35f, 0.3f); // Тёмный безель кнопки (как у консоли).
            Material ledOn = RuntimeKit.Lit("CockpitLedOn", new Color(0.25f, 0.95f, 0.58f), 0f, 0.3f, new Color(0.2f, 1.3f, 0.7f)); // Зелёный LED включённого экрана.
            Material ledOff = RuntimeKit.Lit("CockpitLedOff", new Color(0.08f, 0.10f, 0.13f), 0.15f, 0.2f, new Color(0.02f, 0.03f, 0.04f)); // Погасший LED.
            Material arrowMat = RuntimeKit.Lit("RadarArrow", new Color(1f, 0.80f, 0.28f), 0f, 0.35f, new Color(1.8f, 1.05f, 0.25f)); // Янтарная светящаяся стрелка компаса.
            Transform monitor = RuntimeKit.Child("RadarMonitor", _dashboardRoot, new Vector3(-0.695f, 0.182f, -0.075f)); // v0.63: радар/камера бури перенесены влево на свободное место торпедо (offset -0.74 по X, как CrtHousing).
            // Корпус ЭЛТ-монитора и кронштейны к панели.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Cabinet", monitor, new Vector3(0f, 0f, 0.03f), new Vector3(0.36f, 0.23f, 0.11f), caseMat, Layers.Van, false, 0.3f); // Корпус.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BackCover", monitor, new Vector3(0f, 0f, 0.10f), new Vector3(0.26f, 0.17f, 0.07f), dark, Layers.Van, false, 0.25f); // Выпуклая задняя часть ЭЛТ.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Bezel", monitor, new Vector3(-0.01f, 0.012f, -0.035f), new Vector3(0.34f, 0.21f, 0.018f), bezel, Layers.Van, false, 0.28f); // Лицевой безель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ScreenRecess", monitor, new Vector3(-0.02f, 0.012f, -0.046f), new Vector3(0.272f, 0.204f, 0.012f), vent, Layers.Van, false, 0.2f); // Тёмное углубление под экран.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Hood", monitor, new Vector3(-0.02f, 0.132f, -0.058f), new Vector3(0.31f, 0.020f, 0.09f), bezel, Layers.Van, false, 0.28f); // Козырёк над экраном.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BracketL", monitor, new Vector3(-0.11f, -0.112f, 0.045f), new Vector3(0.035f, 0.06f, 0.075f), armor, Layers.Van, false, 0.3f); // Левый кронштейн.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BracketR", monitor, new Vector3(0.11f, -0.112f, 0.045f), new Vector3(0.035f, 0.06f, 0.075f), armor, Layers.Van, false, 0.3f); // Правый кронштейн.
            for (int k = 0; k < 4; k++) RuntimeKit.Primitive(PrimitiveType.Cube, "Vent" + k, monitor, new Vector3(0.128f, -0.045f - k * 0.016f, -0.040f), new Vector3(0.055f, 0.007f, 0.012f), vent, Layers.Van, false); // Щели вентиляции под кнопкой.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ChinLed", monitor, new Vector3(-0.135f, -0.092f, -0.046f), new Vector3(0.03f, 0.009f, 0.01f), cyanGlow, Layers.Van, false); // Бирюзовый индикатор питания корпуса.
            // Экран-плоскость (UV без разворота: камера радара смотрит вперёд, как и водитель).
            GameObject quad = RuntimeKit.MeshObject("Screen", monitor, BuildRadarQuadMesh(0.253f, 0.19f), dark, Layers.Van, false); // Плоскость 4:3.
            quad.transform.localPosition = new Vector3(-0.02f, 0.012f, -0.0525f); // Чуть перед углублением, лицом к водителю (−Z).
            Renderer quadR = quad.GetComponent<Renderer>(); if (quadR != null) { quadR.shadowCastingMode = ShadowCastingMode.Off; quadR.receiveShadows = false; } // Без теней.
            // v1.37: стрелка-компас на чекпоинт и центральная точка убраны — на экране датчика дороги чистое изображение с камеры.
            // Подпись состояния на козырьке монитора.
            TextMesh statusLabel = AddCockpitLabel(monitor, "RadarStatus", "РАДАР · ВЫКЛ", new Vector3(-0.02f, 0.151f, -0.060f), 0.0040f, new Color(1f, 0.76f, 0.36f, 1f)); // v0.73: статус/FPS в тон спокойному янтарному экрану.
            // Кнопка питания на корпусе монитора (ЛКМ-Raycast, слой Cockpit, LED, клик SFX, сетевой счётчик нажатий).
            CockpitInteractiveButton powerBtn = BuildCockpitConsoleButton(monitor, CockpitButtonId.RadarPower, "РАДАР", new Vector3(0.132f, 0.035f, -0.056f), btnCap, btnBase, metal, ledOn, ledOff, "[ЛКМ] Экран радара / ночное видение", 0.042f);
            // Компонент ретро-экрана: RT 320×240 Bilinear, камера перед бампером, обход тумана, янтарный шейдер, компас, 16 FPS.
            _radarScreen = monitor.gameObject.AddComponent<CockpitRadarScreen>();
            _radarScreen.Setup(this, monitor, quad.transform, quadR, null, statusLabel, powerBtn); // v1.37: без стрелки/точки поверх изображения.
        }

        // Меш плоскости ретро-экрана: нормаль к водителю (−Z), обычные (не зеркальные) UV.
        static Mesh BuildRadarQuadMesh(float width, float height)
        {
            float hw = width * 0.5f, hh = height * 0.5f; // Половины сторон.
            Mesh mesh = new Mesh { name = "RadarScreenQuad" }; // Меш.
            mesh.vertices = new[] { new Vector3(-hw, -hh, 0f), new Vector3(hw, -hh, 0f), new Vector3(-hw, hh, 0f), new Vector3(hw, hh, 0f) }; // Углы.
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) }; // Прямые UV: лево/право как у водителя.
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back }; // Нормаль к водителю.
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 }; // Два треугольника.
            mesh.RecalculateBounds(); // Границы.
            return mesh; // Готово.
        }

        // Добавляет 3D-подпись (TextMesh) в плоскости панели; используется для подписей кнопок и тумблеров.
        TextMesh AddCockpitLabel(Transform parent, string name, string text, Vector3 localPos, float characterSize, Color color)
        {
            GameObject go = new GameObject(name); // Объект подписи.
            go.transform.SetParent(parent, false); // Дочерний панели.
            go.transform.localPosition = localPos; go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); go.transform.localScale = new Vector3(-1f, 1f, 1f); // Лицом к водителю и без зеркального текста (TextMesh смотрит по +Z).
            TextMesh tm = go.AddComponent<TextMesh>(); // 3D-текст.
            tm.font = RuntimeKit.UiFont(); tm.fontSize = 48; tm.characterSize = characterSize; // Шрифт и размер.
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.lineSpacing = 0.9f; // По центру.
            tm.color = color; tm.text = text; // Текст и цвет.
            MeshRenderer mr = go.GetComponent<MeshRenderer>(); // Рендерер 3D-текста.
            if (mr != null) // Настраиваем материал, совместимый с URP-камерой (стандартный GUI/Text Shader в SRP может быть невидим).
            {
                mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false; // Без теней.
                Shader sh = Shader.Find("Sprites/Default"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit"); // Прозрачный шейдер с поддержкой текстуры шрифта.
                if (sh != null && tm.font != null && tm.font.material != null) // Если шейдер и атлас шрифта доступны.
                {
                    Material m = new Material(sh) { name = "CockpitLabelMat" }; // Материал подписи.
                    if (m.HasProperty("_MainTex")) m.mainTexture = tm.font.material.mainTexture; // Атлас шрифта.
                    if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white); // Цвет берём из вершины (tm.color).
                    mr.sharedMaterial = m; // Применяем.
                }
            }
            go.layer = Layers.Van; // Слой фургона.
            return tm; // Возвращаем компонент подписи (для обновления статуса радара и тестов).
        }

        // Создаёт физический тумблер на приборке: основание, шарнир в нижнем основании, рычажок с жёлтым наконечником,
        // светодиод (скрыт) и триггер Raycast-E. v0.67: рычаг выходит вдоль нормали панели (-Z) из нижнего шарнира
        // на лицевой поверхности и качается ±30° вверх/вниз — стержень и жёлтый наконечник всегда снаружи панели.
        VanInteriorInteractable BuildDashboardToggle(string name, Vector3 localPos, VanInteractKind kind, Material armor, Material yellow, Material metal, Material ledOn, Material dark)
        {
            Transform root = RuntimeKit.Child(name, _dashboardRoot, localPos); // Корень тумблера (лицевая поверхность панели — плоскость z≈-0.0245).
            RuntimeKit.Primitive(PrimitiveType.Cube, "Base", root, new Vector3(0f, 0f, 0f), new Vector3(0.095f, 0.115f, 0.025f), armor, Layers.Van, false, 0.3f); // Основание (передняя грань z=-0.0245).
            RuntimeKit.Primitive(PrimitiveType.Cube, "GuardL", root, new Vector3(-0.052f, 0f, -0.016f), new Vector3(0.014f, 0.085f, 0.035f), dark, Layers.Van, false); // Левый ограничитель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GuardR", root, new Vector3(0.052f, 0f, -0.016f), new Vector3(0.014f, 0.085f, 0.035f), dark, Layers.Van, false); // Правый ограничитель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Stripe", root, new Vector3(0f, -0.048f, -0.016f), new Vector3(0.075f, 0.010f, 0.010f), yellow, Layers.Van, false); // Жёлтая метка.
            // v0.67: ось вращения строго у нижнего основания (шарнир на лицевой поверхности панели, не по центру стержня).
            Vector3 hingeLocal = new Vector3(0f, -0.050f, -0.030f); // Низ основания (y≈-0.050 из полувысоты 0.0575) + поверхность панели/z чуть наружу.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Hinge", root, new Vector3(0f, -0.050f, -0.028f), new Vector3(0.034f, 0.016f, 0.034f), dark, Layers.Van, false, 0.35f, new Vector3(0f, 0f, 90f)); // Ось шарнира поперёк (локальная X).
            Transform lever = RuntimeKit.Child("Lever", root, hingeLocal); // Пивот рычажка — нижнее основание/шарнир на поверхности панели.
            // Стержень выходит вдоль наружной нормали панели (-Z) из шарнира; начало утоплено в шарнир на 2 мм, конец на 7 см наружу.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Stem", lever, new Vector3(0f, 0f, -0.036f), new Vector3(0.022f, 0.034f, 0.022f), metal, Layers.Van, false, 0.4f, new Vector3(90f, 0f, 0f)); // Стержень вдоль -Z (ось цилиндра Y→-Z).
            RuntimeKit.Primitive(PrimitiveType.Cube, "StemCollar", lever, new Vector3(0f, 0f, -0.010f), new Vector3(0.030f, 0.030f, 0.020f), dark, Layers.Van, false, 0.35f); // Утолщение у шарнира (скрывает стык).
            GameObject knob = RuntimeKit.Primitive(PrimitiveType.Sphere, "Knob", lever, new Vector3(0f, 0f, -0.082f), new Vector3(0.040f, 0.040f, 0.040f), yellow, Layers.Van, false, 0.35f); // Жёлтый наконечник на конце рычага.
            if (knob != null) knob.name = "Knob"; // Имя для наглядности.
            Renderer led = RuntimeKit.Primitive(PrimitiveType.Sphere, "Led", root, new Vector3(0f, 0.062f, -0.018f), new Vector3(0.022f, 0.022f, 0.012f), ledOn, Layers.Van, false, 0.35f).GetComponent<Renderer>(); // Светодиод (скрыт с v0.63).
            if (led != null) led.enabled = false; // Шарик-светодиод у тумблеров скрыт (логика/материалы сохраняются).
            // v0.68: триггер тумблера увеличен и вынесен вперёд (-Z) на стержень с жёлтым наконечником — пеший прицел точно цепляет рычаг.
            VanInteriorInteractable it = MakeInteractable(root, kind, new Vector3(0f, -0.008f, -0.055f), new Vector3(0.155f, 0.225f, 0.135f), new Vector3(0f, 0.02f, -0.02f), lever, led, ledOn, _chargeOffMat); // Триггер и маркер.
            it.LeverOnEuler = new Vector3(30f, 0f, 0f); it.LeverOffEuler = new Vector3(-30f, 0f, 0f); // v0.67: ±30° относительно нормали панели: вкл — вверх/наружу (+Y/-Z), выкл — вниз/наружу (-Y/-Z).
            it.RefreshVisual(true); // Начальное положение «включено» (мгновенно при сборке).
            return it; // Готово.
        }

        // ——— Кристальный энергоприёмник (генератор) у правой стены: зарядка батареи от лунного кристалла ———
        void BuildGenerator(Transform visual, Material armor, Material panel, Material metal, Material accent, Material cyanGlow, Material yellow, Material dark, Material hullLight)
        {
            Transform root = RuntimeKit.Child("CrystalEnergyReceiver", visual, new Vector3(1.16f, 0.95f, -1.35f), Quaternion.Euler(0f, 90f, 0f)); // Корень генератора: стоит на полу, прижат к правому борту, гнездом и экраном в проход (-X).
            root.localScale = new Vector3(1f, 1f, 0.88f); // v0.63: компактнее по глубине (ось Z→мировой X после поворота 90°), торец заподлицо со стеной, проход шире.
            _generatorRoot = root; // Запоминаем.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Base", root, new Vector3(0f, 0.07f, 0f), new Vector3(0.50f, 0.14f, 0.60f), dark, Layers.Van, false, 0.3f); // Цоколь на полу (заподлицо со стеной).
            RuntimeKit.Primitive(PrimitiveType.Cube, "Body", root, new Vector3(0.03f, 0.47f, 0f), new Vector3(0.42f, 0.70f, 0.62f), armor, Layers.Van, false, 0.32f); // Корпус.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BodyPanel", root, new Vector3(0.03f, 0.47f, -0.315f), new Vector3(0.34f, 0.54f, 0.025f), panel, Layers.Van, false, 0.3f); // Светлая панель спереди (к салону).
            RuntimeKit.Primitive(PrimitiveType.Cube, "BackPlate", root, new Vector3(0f, 0.47f, 0.30f), new Vector3(0.62f, 0.66f, 0.025f), metal, Layers.Van, false, 0.4f); // Задняя плита заподлицо с правой стеной (после поворота корня).
            RuntimeKit.Primitive(PrimitiveType.Cube, "Stripes", root, new Vector3(-0.185f, 0.78f, 0f), new Vector3(0.015f, 0.06f, 0.52f), yellow, Layers.Van, false); // Жёлтая полоса.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Handle", root, new Vector3(-0.20f, 0.66f, 0.22f), new Vector3(0.035f, 0.05f, 0.18f), metal, Layers.Van, false, 0.4f); // Ручка-поручень.
            // Гнездо кристалла на передней грани (обращено в салон, -Z) — видно и доступно с прохода.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "SocketRing", root, new Vector3(0f, 0.50f, -0.33f), new Vector3(0.26f, 0.035f, 0.26f), dark, Layers.Van, false, 0.35f, new Vector3(90f, 0f, 0f)); // Кольцо гнезда.
            GameObject core = RuntimeKit.Primitive(PrimitiveType.Cube, "CrystalCore", root, new Vector3(0f, 0.52f, -0.365f), new Vector3(0.105f, 0.28f, 0.105f), _generatorCoreOffMat, Layers.Van, false, 0.5f, new Vector3(8f, 25f, 10f)); // Кристалл-приёмник.
            _generatorCore = core.GetComponent<Renderer>(); _generatorCoreBaseScale = core.transform.localScale; // Запоминаем.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CoreClampA", root, new Vector3(-0.085f, 0.52f, -0.35f), new Vector3(0.035f, 0.20f, 0.055f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 0f, 16f)); // Прижим слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CoreClampB", root, new Vector3(0.085f, 0.52f, -0.35f), new Vector3(0.035f, 0.20f, 0.055f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 0f, -16f)); // Прижим справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ScreenFrame", root, new Vector3(0f, 0.78f, -0.335f), new Vector3(0.28f, 0.14f, 0.03f), armor, Layers.Van, false, 0.3f); // Рамка экрана диагностики.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Screen", root, new Vector3(0f, 0.78f, -0.355f), new Vector3(0.22f, 0.085f, 0.012f), cyanGlow, Layers.Van, false); // Экран заряда/статуса.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ScreenGlyphA", root, new Vector3(-0.03f, 0.80f, -0.365f), new Vector3(0.13f, 0.012f, 0.006f), panel, Layers.Van, false); // Строка экрана.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ScreenGlyphB", root, new Vector3(0.02f, 0.765f, -0.365f), new Vector3(0.10f, 0.010f, 0.006f), panel, Layers.Van, false); // Вторая строка.
            // Кабели-шины к полу и стене (выровнены по поверхностям, без висящих в воздухе деталей).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "CableA", root, new Vector3(0.17f, 0.28f, 0.27f), new Vector3(0.055f, 0.28f, 0.055f), dark, Layers.Van, false, 0.4f); // Вертикальный кабель к полу.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "CableB", root, new Vector3(0.17f, 0.28f, -0.27f), new Vector3(0.055f, 0.28f, 0.055f), accent, Layers.Van, false, 0.4f); // Второй кабель.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PipeTop", root, new Vector3(0.10f, 0.84f, 0.20f), new Vector3(0.06f, 0.18f, 0.06f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 0f, 90f)); // Патрубок к стене.
            GameObject gl = new GameObject("GeneratorLight"); // Локальная подсветка приёмника.
            gl.transform.SetParent(root, false); gl.transform.localPosition = new Vector3(-0.22f, 0.56f, -0.42f); // Перед гнездом.
            _generatorLight = gl.AddComponent<Light>(); _generatorLight.type = LightType.Point; _generatorLight.range = 2.6f; _generatorLight.intensity = 0.45f; _generatorLight.color = new Color(0.45f, 0.85f, 1f); _generatorLight.shadows = LightShadows.None; // Мягкое свечение кристалла.
            _generatorInteractable = MakeInteractable(root, VanInteractKind.Generator, new Vector3(-0.06f, 0.55f, -0.10f), new Vector3(0.62f, 1.18f, 0.94f), new Vector3(-0.12f, 0.55f, -0.42f), null, null, null, null); // Триггер взаимодействия.
        }

        // ——— Щиток предохранителей / диагностики на правой стене (за генератором, заподлицо) ———
        void BuildFusePanel(Transform visual, Material armor, Material panel, Material metal, Material accent, Material cyanGlow, Material yellow, Material dark)
        {
            Transform root = RuntimeKit.Child("FuseDiagnosticsPanel", visual, new Vector3(1.48f, 1.69f, -2.35f)); // Корень щитка: прижат к правой стене (x=1.535), ниже подоконника.
            root.localScale = new Vector3(1f, 0.88f, 1f); // v0.63: компактнее по высоте (щиток в зоне 1.21…1.94, ниже окна и выше порога).
            _fusePanelRoot = root; // Запоминаем.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Box", root, new Vector3(0.01f, 0f, 0f), new Vector3(0.09f, 0.50f, 0.46f), armor, Layers.Van, false, 0.32f); // Корпус щитка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Face", root, new Vector3(-0.04f, 0f, 0f), new Vector3(0.025f, 0.42f, 0.38f), panel, Layers.Van, false, 0.3f); // Лицевая панель (смотрит в салон, -X).
            RuntimeKit.Primitive(PrimitiveType.Cube, "FaceAccent", root, new Vector3(-0.055f, 0.17f, 0f), new Vector3(0.012f, 0.022f, 0.34f), yellow, Layers.Van, false); // Жёлтая полоса-предупреждение.
            for (int k = 0; k < 4; k++) // Ряд предохранителей-автоматов.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Breaker" + k, root, new Vector3(-0.06f, 0.08f - k * 0.065f, 0.09f), new Vector3(0.035f, 0.045f, 0.085f), (k % 2 == 0) ? metal : dark, Layers.Van, false, 0.35f); // Автомат.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BreakerRowBase", root, new Vector3(-0.052f, 0.015f, 0.09f), new Vector3(0.014f, 0.27f, 0.13f), dark, Layers.Van, false); // Основание ряда.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DiagScreen", root, new Vector3(-0.056f, -0.06f, -0.08f), new Vector3(0.012f, 0.15f, 0.17f), cyanGlow, Layers.Van, false); // Мини-экран диагностики.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DiagLineA", root, new Vector3(-0.064f, -0.035f, -0.08f), new Vector3(0.006f, 0.016f, 0.12f), panel, Layers.Van, false); // Строка диагностики.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DiagLineB", root, new Vector3(-0.064f, -0.075f, -0.08f), new Vector3(0.006f, 0.016f, 0.09f), accent, Layers.Van, false); // Вторая строка.
            GameObject fl = RuntimeKit.Primitive(PrimitiveType.Sphere, "FuseLed", root, new Vector3(-0.058f, 0.17f, -0.15f), new Vector3(0.055f, 0.055f, 0.03f), _fuseOkMat, Layers.Van, false, 0.35f); // Индикатор состояния электроники.
            _fuseLed = fl.GetComponent<Renderer>(); // Запоминаем.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ResetLever", root, new Vector3(-0.07f, -0.15f, 0.11f), new Vector3(0.025f, 0.10f, 0.05f), yellow, Layers.Van, false, 0.35f, new Vector3(0f, 0f, -18f)); // Рычаг сброса.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HingeTop", root, new Vector3(0.01f, 0.25f, 0.0f), new Vector3(0.10f, 0.03f, 0.46f), metal, Layers.Van, false, 0.4f); // Верхняя петля.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HingeBottom", root, new Vector3(0.01f, -0.25f, 0.0f), new Vector3(0.10f, 0.03f, 0.46f), metal, Layers.Van, false, 0.4f); // Нижняя петля.
            _fusePanelInteractable = MakeInteractable(root, VanInteractKind.FusePanel, new Vector3(0f, 0f, 0f), new Vector3(0.24f, 0.58f, 0.54f), new Vector3(-0.09f, 0f, 0f), null, null, null, null); // Триггер взаимодействия.
        }

        // Внутреннее освещение салона: три потолочные лампы + светящиеся полосы (гаснут/мерцают по питанию и сбоям).
        void BuildInteriorLights(Transform visual)
        {
            float[] zs = { -2.35f, -0.55f, 1.15f }; // Три зоны: рабочая, центральная, кабина.
            for (int i = 0; i < zs.Length; i++) // По зонам.
            {
                GameObject go = new GameObject("InteriorLight" + i); // Лампа.
                go.transform.SetParent(visual, false); // Дочерняя кузову (едет с фургоном).
                go.transform.localPosition = new Vector3(i == 2 ? -0.35f : 0f, 3.04f, zs[i]); // Под потолком.
                Light l = go.AddComponent<Light>(); l.type = LightType.Point; l.range = 5.6f; l.intensity = 1.0f; l.color = new Color(0.80f, 0.92f, 1f); l.shadows = LightShadows.None; // Мягкий холодный свет.
                _interiorLights.Add(l); // В список.
            }
        }

        // Создаёт триггер-маркер интерактивной точки салона (слой Interactable назначается в конце BuildVisuals).
        VanInteriorInteractable MakeInteractable(Transform root, VanInteractKind kind, Vector3 boxCenter, Vector3 boxSize, Vector3 aimLocal, Transform lever, Renderer led, Material ledOnMat, Material ledOffMat)
        {
            root.gameObject.layer = Layers.Interactable; // Слой взаимодействия (позже восстановится после SetLayer).
            BoxCollider bc = root.gameObject.AddComponent<BoxCollider>(); // Триггер для Raycast.
            bc.center = boxCenter; bc.size = boxSize; bc.isTrigger = true; // Размеры.
            VanInteriorInteractable it = root.gameObject.AddComponent<VanInteriorInteractable>(); // Компонент-маркер.
            it.Van = this; it.Kind = kind; it.AimLocalOffset = aimLocal; it.Lever = lever; it.Led = led; it.LedOnMat = ledOnMat; it.LedOffMat = ledOffMat; // Параметры.
            _interactables.Add(it); // В список.
            return it; // Готово.
        }

        // ——— Инициализация энергосистемы, подписок на сбои и визуала приборки (v0.17) ———
        void BuildVehicleSystems()
        {
            _cabinMpb = new MaterialPropertyBlock(); // Блок свойств для мерцания полос.
            Power = gameObject.AddComponent<VehiclePowerSystem>(); // Энергосистема на корпусе броневика.
            Power.Initialize(this); // Полный заряд, тумблеры включены.
            Power.OnQuirkStarted += OnPowerQuirkStarted; // Реакция на сбой.
            Power.OnQuirkCleared += OnPowerQuirkCleared; // Восстановление после сбоя.
            Power.OnCrystalCharged += OnCrystalCharged; // Эффект зарядки.
            UpdateVehicleSystems(0f); // Начальное положение тумблеров/индикаторов/ламп.
            UpdateCockpitButtonVisuals(); // v0.21: начальные светодиоды механических кнопок.
        }

        // Реакция на начало сбоя: приоткрываем одну случайную закрытую бронешторку (остальные сбои — в UpdateVehicleSystems).
        void OnPowerQuirkStarted(VehicleQuirk q)
        {
            _quirkWindowIndex = -1; _quirkWasOpen = false; // Сброс прошлой записи.
            if (q != VehicleQuirk.ShutterOpen || _armorWindows.Count == 0) return; // Только сбой шторки.
            if (NetworkSyncActive && !NetworkIsServer) return; // v1.42: у клиентов шторку откроет серверная NetworkVariable<bool>.
            int pick = -1; // Ищем закрытое окно.
            int start = UnityEngine.Random.Range(0, _armorWindows.Count); // Случайное стартовое окно.
            for (int k = 0; k < _armorWindows.Count; k++) // По кругу.
            {
                int idx = (start + k) % _armorWindows.Count; // Индекс.
                if (_armorWindows[idx] != null && !_armorWindows[idx].IsOpen) { pick = idx; break; } // Первое закрытое.
            }
            if (pick < 0) return; // Все уже открыты — нечего открывать.
            _quirkWindowIndex = pick; _quirkWasOpen = _armorWindows[pick].IsOpen; // Запоминаем.
            if (NetworkSyncActive) NetSync.ServerSetWindowOpen(pick, true); // v1.42: серверная NetworkVariable<bool> — шторка откроется у всех.
            else _armorWindows[pick].SetOpen(true); // Соло: штатная механика бронешторки.
        }

        // Реакция на снятие/завершение сбоя: возвращаем шторку, открытую сбоем.
        void OnPowerQuirkCleared()
        {
            if (NetworkSyncActive && !NetworkIsServer) { _quirkWindowIndex = -1; _quirkWasOpen = false; return; } // v1.42: у клиентов закрытие придёт с сервера.
            if (_quirkWindowIndex >= 0 && _quirkWindowIndex < _armorWindows.Count) // Была шторка.
            {
                ArmorWindow aw = _armorWindows[_quirkWindowIndex]; // Окно.
                if (aw != null && !_quirkWasOpen && aw.IsOpen) { if (NetworkSyncActive) NetSync.ServerSetWindowOpen(_quirkWindowIndex, false); else aw.SetOpen(false); } // Закрываем обратно (если игрок не открыл её сам ещё раз).
            }
            _quirkWindowIndex = -1; _quirkWasOpen = false; // Сброс.
        }

        // Реакция на зарядку от кристалла (звук играет VehiclePowerSystem, здесь — визуальный импульс).
        void OnCrystalCharged()
        {
            if (_generatorRoot != null) // Вспышка у приёмника.
            {
                // Дополнительный короткий звуковой/визуальный акцент уже проигран в TryChargeFromCrystal.
            }
        }

        // Публичное переключение тумблера внешних фар (Raycast-E на приборке). Возвращает новое состояние.
        public bool ToggleHeadlights()
        {
            if (Power == null) return false; // Нет энергосистемы.
            if (NetworkSyncActive) // v1.42: серверная NetworkVariable<bool> HeadlightsOn + ServerRpc от клиента.
            {
                bool target = !NetSync.HeadlightsOn.Value; // Новое состояние.
                ApplyHeadlightsStateFromNetwork(target, true); // v1.73: мгновенный локальный отклик (щелчок/визуал) до ответа сервера.
                if (NetSync.IsServerSide) { NetSync.ServerSetHeadlights(target); return target; } // Хост пишет NetworkVariable.
                NetSync.RequestToggleLightServerRpc(0); // Клиент просит сервер.
                return target; // Ожидаемое состояние.
            }
            Power.HeadlightsOn = !Power.HeadlightsOn; // Переключаем.
            Sfx.PlaySpatial(SfxId.ToggleClick, _dashboardRoot != null ? _dashboardRoot.position : transform.position, 0.65f, 1f, 0.6f, 10f, transform); // Щелчок тумблера (SFX).
            if (Power.HeadlightsOn && !Power.HasPower && World != null && World.UI != null) World.UI.Toast("Батарея разряжена — фары не зажгутся. Зарядите от кристалла у энергоприёмника.", 4f); // Предупреждение.
            UpdateVehicleSystems(0f); // Сразу обновляем визуал.
            return Power.HeadlightsOn; // Новое состояние.
        }

        // Публичное переключение тумблера внутреннего света салона.
        public bool ToggleInteriorLights()
        {
            if (Power == null) return false; // Нет системы.
            if (NetworkSyncActive) // v1.42: серверная NetworkVariable<bool> InteriorLightsOn + ServerRpc от клиента.
            {
                bool target = !NetSync.InteriorLightsOn.Value; // Новое состояние.
                ApplyInteriorLightsStateFromNetwork(target, true); // v1.73: мгновенный локальный отклик (щелчок/визуал) до ответа сервера.
                if (NetSync.IsServerSide) { NetSync.ServerSetInteriorLights(target); return target; } // Хост пишет NetworkVariable.
                NetSync.RequestToggleLightServerRpc(1); // Клиент просит сервер.
                return target; // Ожидаемое состояние.
            }
            Power.InteriorLightsOn = !Power.InteriorLightsOn; // Переключаем.
            Sfx.PlaySpatial(SfxId.ToggleClick, _dashboardRoot != null ? _dashboardRoot.position : transform.position, 0.65f, 1f, 0.6f, 10f, transform); // Щелчок (SFX).
            UpdateVehicleSystems(0f); // Обновляем.
            return Power.InteriorLightsOn; // Новое состояние.
        }

        // Зарядка от лунного кристалла у энергоприёмника (E): плавно +22% за ~1.2 с.
        // v1.74: в коопе клиент только отправляет запрос (без списания кристалла); сервер проверяет BatteryCharge < 100,
        // начисляет заряд и присылает результат, после чего клиент списывает кристалл из инвентаря и запускает звук/анимацию.
        public bool TryChargeFromCrystal(Inventory inv, out float added)
        {
            added = 0f; // Прирост.
            if (Power == null) return false; // Нет системы.
            if (Power.chargePercent >= 100f - 0.001f) // Батарея уже на 100% — кристалл не тратим.
            {
                if (World != null && World.UI != null) World.UI.Toast("Батарея полностью заряжена", 2.6f); // Подсказка.
                return false; // Отказ.
            }
            if (NetworkSyncActive)
            {
                if (!NetSync.IsServerSide)
                {
                    if (inv == null || inv.Count("crystal") <= 0) return false; // Нужен кристалл в инвентаре.
                    if (Power.chargePercent + Power.PendingCharge >= 100f - 0.001f) { if (World != null && World.UI != null) World.UI.Toast(Power.IsRechargeActive ? "Батарея уже заряжается до 100%" : "Батарея полностью заряжена", 2.6f); return false; } // Заряд уже запланирован до 100%.
                    if (Power.RemoteChargeRequestPending) return false; // Предыдущий запрос ещё обрабатывается.
                    Power.BeginRemoteChargeRequest(); // Ждём ответ сервера (кристалл пока НЕ списываем).
                    NetSync.RequestChargeGeneratorServerRpc(1); // Сервер проверит заряд, начислит и ответит ChargeGeneratorResultClientRpc.
                    return false; // Тост об успехе покажет ответ сервера после реального начисления.
                }
                if (Power.TryChargeFromCrystal(inv, out added)) { UpdateVehicleSystems(0f); if (World != null && World.UI != null) World.UI.SetVanBattery(Power.chargePercent); if (CoopNetwork.Session != null) CoopNetwork.Session.NotifyVehicleSystemsChanged(); return true; } // Хост/сервер: заряд начислен, кристалл списан.
                return false; // Отказ (полная батарея/нет кристалла).
            }
            if (Power.TryChargeFromCrystal(inv, out added)) { UpdateVehicleSystems(0f); if (World != null && World.UI != null) World.UI.SetVanBattery(Power.chargePercent); return true; } // Успех (соло).
            return false; // Нет кристалла/полная батарея.
        }

        // v0.25/v1.74: зарядка от скрафченной энергоячейки у энергоприёмника (E): мгновенно +65%, тот же серверный порядок проверки/начисления/списания.
        public bool TryChargeFromEnergyCell(Inventory inv, out float added)
        {
            added = 0f; // Прирост.
            if (Power == null) return false; // Нет системы.
            if (Power.chargePercent >= 100f - 0.001f) // Батарея уже на 100%.
            {
                if (World != null && World.UI != null) World.UI.Toast("Батарея полностью заряжена", 2.6f); // Подсказка.
                return false;
            }
            if (NetworkSyncActive)
            {
                if (!NetSync.IsServerSide)
                {
                    if (inv == null || inv.Count("energy_cell") <= 0) return false; // Нужна энергоячейка.
                    if (Power.RemoteChargeRequestPending) return false; // Предыдущий запрос ещё обрабатывается.
                    Power.BeginRemoteChargeRequest(); // Ждём ответ сервера (ячейку пока НЕ списываем).
                    NetSync.RequestChargeGeneratorServerRpc(2); // Сервер проверит заряд, начислит и ответит.
                    return false; // Тост покажет ответ сервера.
                }
                if (Power.TryChargeFromEnergyCell(inv, out added)) { UpdateVehicleSystems(0f); if (World != null && World.UI != null) World.UI.SetVanBattery(Power.chargePercent); if (CoopNetwork.Session != null) CoopNetwork.Session.NotifyVehicleSystemsChanged(); return true; }
                return false;
            }
            if (Power.TryChargeFromEnergyCell(inv, out added)) { UpdateVehicleSystems(0f); if (World != null && World.UI != null) World.UI.SetVanBattery(Power.chargePercent); return true; } // Успех (соло).
            return false; // Нет энергоячейки/полная батарея.
        }

        // v1.74: вызывается из VanNetworkSync при изменении BatteryCharge (OnValueChanged) у хоста и клиентов.
        // Мгновенно обновляет датчик заряда на торпеде и индикатор в HUD.
        public void ApplyBatteryChargeFromNetwork(float value)
        {
            RefreshBatteryIndicators(value); // Сегменты торпеды/пассажирский LED/аварийная подсветка + HUD.
        }

        // Сброс сбоев на щитке предохранителей (удержание E 1–2 с или ремкомплект).
        public void ResetElectronics()
        {
            if (Power == null) return; // Нет системы.
            Power.ResetQuirks(); // Снять сбой, дать иммунитет.
            Sfx.PlaySpatial(SfxId.FuseReset, _fusePanelRoot != null ? _fusePanelRoot.position : transform.position, 0.8f, 1f, 0.6f, 12f, transform); // Звук сброса (SFX).
            UpdateVehicleSystems(0f); // Обновляем индикаторы.
        }

        // ——— v0.21: механические кнопки/тумблеры, форсаж и гудок ———

        // Возвращает кнопку по её функции (или null).
        public CockpitInteractiveButton GetCockpitButton(CockpitButtonId id)
        {
            for (int i = 0; i < _cockpitButtons.Count; i++) if (_cockpitButtons[i] != null && _cockpitButtons[i].Id == id) return _cockpitButtons[i]; // Ищем по id.
            return null; // Не найдена.
        }

        // Raycast из камеры водителя/пассажира/пешехода в салоне: находит механическую кнопку/тумблер под центром экрана (слои Cockpit + Interactable).
        // v0.68: слой Window (стёкла/шторки) и корпус Van в маску не входят; не-кнопочные коллайдеры в маске пропускаются,
        // поэтому луч всегда возвращает именно ближайшую кнопку/рычаг под прицелом, даже если за ней стекло.
        public CockpitInteractiveButton FindAimedCockpitButton(Camera cam, float maxDist = 4f)
        {
            if (cam == null || DriverAtWheel) return null; // v1.37: за рулём Raycast-взаимодействие с кнопками полностью отключено.
            Ray ray = new Ray(cam.transform.position, cam.transform.forward); // Луч из глаз.
            int mask = (1 << Layers.Cockpit) | (1 << Layers.Interactable); // Механические кнопки консоли + существующие тумблеры приборки.
            RaycastHit[] hits = new RaycastHit[32]; // Буфер без лишних аллокаций.
            int n = Physics.RaycastNonAlloc(ray, hits, Mathf.Max(0.5f, maxDist), mask, QueryTriggerInteraction.Collide); // Все попадания.
            CockpitInteractiveButton best = null; float bestDist = float.MaxValue; // Ближайшая кнопка.
            for (int i = 0; i < n; i++) // По попаданиям.
            {
                CockpitInteractiveButton b = hits[i].collider != null ? hits[i].collider.GetComponentInParent<CockpitInteractiveButton>() : null; // Компонент кнопки.
                if (b != null && hits[i].distance < bestDist) { best = b; bestDist = hits[i].distance; } // Ближе — запоминаем.
            }
            return best; // Результат.
        }

        // Выполняет функцию механической кнопки/тумблера (локальное нажатие ЛКМ).
        public void ExecuteCockpitButton(CockpitInteractiveButton button)
        {
            if (button == null || DriverAtWheel) return; // v1.37: за рулём кнопки торпедо/потолка не выполняют действий.
            switch (button.Id) // По функции.
            {
                case CockpitButtonId.Headlights: // Внешние фары (расходуют заряд через VehiclePowerSystem).
                    bool h = ToggleHeadlights(); // Штатный тумблер: рычажок, LED, клик SFX, расход энергии.
                    if (World != null && World.UI != null) World.UI.Toast(h ? "Внешние фары включены" : "Внешние фары выключены", 2f); // Сообщение.
                    break;
                case CockpitButtonId.InteriorLights: // Свет в салоне.
                    bool i = ToggleInteriorLights(); // Штатный тумблер: свет, LED, клик SFX.
                    if (World != null && World.UI != null) World.UI.Toast(i ? "Свет салона включён" : "Свет салона выключен", 2f); // Сообщение.
                    break;
                case CockpitButtonId.SideDoor: // Боковая дверь и трап (можно из-за руля).
                    PlayCockpitClick(button, false); // Механический клик.
                    ToggleDoorFromInside(); // Открыть/закрыть дверь и выдвинуть/убрать ступени.
                    if (World != null && World.UI != null) World.UI.Toast(SideDoorClosed ? "Боковая дверь и трап закрываются" : "Боковая дверь и трап открываются", 2.2f); // Сообщение.
                    break;
                case CockpitButtonId.EmergencySeal: // «Задраить все» (аварийная герметизация) — потолочная панель.
                    PlayCockpitClick(button, false); // Клик.
                    EmergencySealAllWindows(); // Синхронно закрыть все открытые бронешторки.
                    break;
                case CockpitButtonId.OpenAllShutters: // «Открыть все» — потолочная панель.
                    PlayCockpitClick(button, false); // Клик.
                    OpenAllShutters(); // Синхронно открыть все бронешторки.
                    break;
                case CockpitButtonId.ArmorWindow1: PlayCockpitClick(button, false); ToggleArmorWindow(0); break; // Боковая шторка 1.
                case CockpitButtonId.ArmorWindow2: PlayCockpitClick(button, false); ToggleArmorWindow(1); break; // Боковая шторка 2.
                case CockpitButtonId.ArmorWindow3: PlayCockpitClick(button, false); ToggleArmorWindow(2); break; // Боковая шторка 3.
                case CockpitButtonId.ArmorWindow4: PlayCockpitClick(button, false); ToggleArmorWindow(3); break; // Боковая шторка 4.
                case CockpitButtonId.ArmorWindow5: PlayCockpitClick(button, false); ToggleArmorWindow(4); break; // Боковая шторка 5.
                case CockpitButtonId.ArmorWindow6: PlayCockpitClick(button, false); ToggleArmorWindow(5); break; // Боковая шторка 6.
                case CockpitButtonId.FrontShutter: if (DriverAtWheel) break; PlayCockpitClick(button, false); ToggleFrontShutter(); break; // v1.37: за рулём лобовая шторка заблокирована.
                case CockpitButtonId.DoorShutter: PlayCockpitClick(button, false); ToggleDoorShutter(); break; // Шторка окна двери.
                case CockpitButtonId.ResetElectronics: // Сброс электроники / перезапуск.
                    PlayCockpitClick(button, false); // Клик.
                    ResetElectronics(); // Штатный сброс сбоев (иммунитет + звук щитка).
                    if (World != null && World.UI != null) World.UI.Toast("Сброс электроники: сбои устранены", 2.2f); // Сообщение.
                    break;
                case CockpitButtonId.Boost: // Форсаж / импульс.
                    PlayCockpitClick(button, false); // Клик.
                    TryActivateBoost(); // Расходует заряд и даёт кратковременный импульс тяги.
                    break;
                case CockpitButtonId.Horn: // Звуковой сигнал (клаксон).
                    PlayCockpitClick(button, false); // Клик кнопки.
                    PlayHorn(true); // Громкий 3D-гудок (счётчик синхронизируется по сети).
                    break;
                case CockpitButtonId.RadarPower: // v0.24: питание ретро-экрана «Радар / Ночное видение».
                    PlayCockpitClick(button, false); // Клик кнопки (SFX).
                    ToggleRadarScreen(); // Вкл/выкл экран (расходует заряд батареи в VehiclePowerSystem).
                    break;
            }
            UpdateCockpitButtonVisuals(); // Сразу обновляем LED кнопок.
        }

        // Проигрывает механический клик кнопки через группу SFX (3D в точке кнопки); remote — при сетевом нажатии.
        public void PlayCockpitClick(CockpitInteractiveButton button, bool remote)
        {
            Vector3 pos = button != null ? button.transform.position : (_dashboardRoot != null ? _dashboardRoot.position : transform.position); // Позиция кнопки.
            Sfx.PlaySpatial(SfxId.ToggleClick, pos, remote ? 0.55f : 0.65f, 1f, 0.5f, 10f, transform, 0.05f); // Чёткий механический клик в группе SFX.
        }

        // Красная кнопка «Аварийная герметизация»: синхронно закрывает все открытые металлические бронешторки — боковые и лобовые (v0.24).
        public int EmergencySealAllWindows()
        {
            if (NetworkSyncActive) // v1.42: в коопе через серверные NetworkVariable<bool> (все шторки мгновенно закрываются у всех).
            {
                int predicted = 0; // Сколько открытых шторок будет закрыто.
                for (int i = 0; i < VanNetworkSync.SideWindowCount; i++) if (NetSync.GetWindowOpen(i)) predicted++; // Боковые.
                if (NetSync.DoorWindowOpen.Value) predicted++; // Дверная.
                if (NetSync.FrontShutterOpen.Value) predicted++; // Лобовые.
                for (int i = 0; i < _armorWindows.Count; i++) if (_armorWindows[i] != null && _armorWindows[i].IsOpen) _armorWindows[i].SetOpen(false, true); // v1.73: мгновенно закрываем шторки локально.
                if (_frontShutter != null && _frontShutter.IsOpen) _frontShutter.SetOpen(false, true, true); // Лобовые (как сервер: force).
                if (_doorWindow != null && _doorWindow.IsOpen) _doorWindow.SetOpen(false, true); // Дверная.
                UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // Гермозамок/LED сразу.
                if (NetSync.IsServerSide) NetSync.ServerSetAllWindows(false, true); else NetSync.RequestSetAllWindowsServerRpc(false); // Сервер закрывает все и рассылает NetworkVariable.
                if (World != null && World.UI != null) World.UI.Toast(predicted > 0 ? $"АВАРИЙНАЯ ГЕРМЕТИЗАЦИЯ: закрыто шторок — {predicted}" : "Аварийная герметизация: все бронешторки уже закрыты", 2.5f); // Сообщение.
                return predicted; // Число закрытых шторок.
            }
            int closed = 0; // Сколько шторок реально закрыли.
            for (int i = 0; i < _armorWindows.Count; i++) // По всем боковым бронеокнам.
            {
                ArmorWindow aw = _armorWindows[i]; if (aw == null) continue; // Пропуск.
                if (aw.IsOpen) { aw.SetOpen(false); closed++; } // Закрываем открытые (анимация синхронная, звук шторки в SFX).
            }
            if (_frontShutter != null && !DriverAtWheel && _frontShutter.IsOpen) { _frontShutter.SetOpen(false, true); closed++; } // v0.24/v1.37: лобовые бронешторки опускаются, кроме режима вождения.
            else if (_frontShutter != null && closed > 0) _frontShutter.RefreshLamp(); // Лобовые уже закрыты — гермозамок всё равно обновится ниже.
            if (_doorWindow != null && _doorWindow.IsOpen) { _doorWindow.SetOpen(false); closed++; } // v0.49: шторка окна входной двери тоже закрывается.
            if (World != null && World.UI != null) World.UI.Toast(closed > 0 ? $"АВАРИЙНАЯ ГЕРМЕТИЗАЦИЯ: закрыто шторок — {closed}" : "Аварийная герметизация: все бронешторки уже закрыты", 2.5f); // Сообщение.
            UpdateVehicleSystems(0f); // Сразу обновляем гермозамок/индикаторы.
            UpdateCockpitButtonVisuals(); // LED кнопок (в т.ч. герметизации).
            return closed; // Число закрытых шторок.
        }

        // v1.37: точные твёрдые коллайдеры внутри салона — кресла водителя/пассажира и торпедо.
        // Габариты снимаются с АКТИВНЫХ рендереров префабов (PilotSeat, DashBody, приборная панель/консоль), поэтому коллайдеры
        // строго совпадают с видимой геометрией. Слой CabinSolid не пересекается с внешними масками движения/рейкастов.
        void BuildCabinColliders()
        {
            _cabinObstacles.Clear(); _cabinSolidColliders.Clear(); // Пересборка (новая планета/перелёт).
            if (_visual == null) return;
            AddCabinSeatCollider(_visual.Find("DriverSeat"), "DriverSeatSolidCollider");
            AddCabinSeatCollider(_visual.Find("PassengerSeat"), "PassengerSeatSolidCollider");
            List<Renderer> dashRends = new List<Renderer>(); // Геометрия торпедо.
            if (Cockpit != null) CollectPrefabRenderers(Cockpit.DashBody, dashRends); // FBX-корпус торпедо.
            CollectPrefabRenderers(_dashboardRoot, dashRends); // Приборная панель + рамка/ЭЛТ.
            CollectPrefabRenderers(_centerConsoleRoot, dashRends); // Центральная консоль + рамка.
            CollectPrefabRenderers(_visual.Find("PassengerDisplay"), dashRends); // Панель пассажира.
            AddCabinBoxCollider(transform, "DashboardSolidCollider", dashRends, transform); // Коллайдер торпедо в осях фургона.
        }

        // Твёрдый BoxCollider кресла: дочерний креслу, локальные габариты = объединённые габариты мешей PilotSeat.
        void AddCabinSeatCollider(Transform seat, string name)
        {
            if (seat == null) return;
            List<Renderer> rends = new List<Renderer>(); CollectPrefabRenderers(seat, rends); // Только видимая геометрия префаба кресла.
            if (rends.Count == 0) return;
            Bounds lb = ComputePrefabLocalBounds(rends, seat); // В локальных осях кресла.
            if (lb.size.x < 0.05f || lb.size.z < 0.05f || lb.size.y < 0.05f) return;
            GameObject go = RuntimeKit.Child(name, seat, lb.center).gameObject; // Дочерний креслу (едет вместе с фургоном).
            go.layer = Layers.CabinSolid; // Отдельный слой твёрдых препятствий салона.
            BoxCollider bc = go.AddComponent<BoxCollider>(); bc.center = Vector3.zero; bc.size = lb.size; bc.isTrigger = false; // Твёрдый, не триггер.
            Vector3 vanCenter = transform.InverseTransformPoint(seat.TransformPoint(lb.center)); // Центр в осях фургона.
            _cabinSolidColliders.Add(bc);
            _cabinObstacles.Add(new CabinObstacle { Center = new Vector2(vanCenter.x, vanCenter.z), HalfExtents = new Vector2(lb.size.x * 0.5f, lb.size.z * 0.5f), MinY = vanCenter.y - lb.size.y * 0.5f, MaxY = vanCenter.y + lb.size.y * 0.5f });
        }

        // Твёрдый BoxCollider торпедо: дочерний корню фургона, габариты = объединённые габариты мешей торпедо в осях фургона.
        void AddCabinBoxCollider(Transform parent, string name, List<Renderer> rends, Transform space)
        {
            if (rends == null || rends.Count == 0) return;
            Bounds lb = ComputePrefabLocalBounds(rends, space); // В осях space (корень фургона).
            if (lb.size.x < 0.05f || lb.size.z < 0.05f || lb.size.y < 0.05f) return;
            GameObject go = RuntimeKit.Child(name, parent, lb.center).gameObject;
            go.layer = Layers.CabinSolid;
            BoxCollider bc = go.AddComponent<BoxCollider>(); bc.center = Vector3.zero; bc.size = lb.size; bc.isTrigger = false;
            _cabinSolidColliders.Add(bc);
            _cabinObstacles.Add(new CabinObstacle { Center = new Vector2(lb.center.x, lb.center.z), HalfExtents = new Vector2(lb.size.x * 0.5f, lb.size.z * 0.5f), MinY = lb.center.y - lb.size.y * 0.5f, MaxY = lb.center.y + lb.size.y * 0.5f });
        }

        // Собирает активные меш-рендереры префаба (без скрытых legacy-примитивов, частиц, линий и TextMesh).
        static void CollectPrefabRenderers(Transform root, List<Renderer> output)
        {
            if (root == null || output == null) return;
            Renderer[] rs = root.GetComponentsInChildren<Renderer>(false); // Только активные.
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i]; if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || output.Contains(r)) continue;
                MeshFilter mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue; // Только геометрия префаба.
                output.Add(r);
            }
        }

        // Объединённые габариты мешей в локальных осях space (по 8 углам mesh.bounds каждого рендерера).
        static Bounds ComputePrefabLocalBounds(List<Renderer> rends, Transform space)
        {
            bool has = false; Bounds result = new Bounds(Vector3.zero, Vector3.zero);
            for (int i = 0; i < rends.Count; i++)
            {
                Renderer r = rends[i]; if (r == null) continue;
                MeshFilter mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds; Matrix4x4 m = r.transform.localToWorldMatrix; Matrix4x4 toLocal = space.worldToLocalMatrix * m;
                Vector3 min = mb.min, max = mb.max;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 localCorner = new Vector3((c & 1) == 0 ? min.x : max.x, (c & 2) == 0 ? min.y : max.y, (c & 4) == 0 ? min.z : max.z);
                    Vector3 lp = toLocal.MultiplyPoint3x4(localCorner);
                    if (!has) { result = new Bounds(lp, Vector3.zero); has = true; } else result.Encapsulate(lp);
                }
            }
            return result;
        }

        // v0.87/v1.42: переключает конкретную бронешторку (0..5 — боковые, 6 — окно двери, 7 — лобовые).
        // В кооперативе запрос уходит на сервер (ServerRpc), сервер меняет NetworkVariable<bool>, значение мгновенно применяется у всех.
        public bool ToggleArmorWindow(int index)
        {
            if (index == VanNetworkSync.DoorWindowIndex) return ToggleDoorShutter(); // Дверная шторка.
            if (index == VanNetworkSync.FrontShutterIndex) { ToggleFrontShutter(); return true; } // Лобовые бронешторки.
            if (index < 0 || index >= _armorWindows.Count) return false; // Неверный индекс.
            ArmorWindow aw = _armorWindows[index]; if (aw == null) return false; // Нет окна.
            if (NetworkSyncActive) // Сетевая серверная синхронизация.
            {
                bool target = !NetSync.GetWindowOpen(index); // Новое состояние.
                aw.SetOpen(target, true); UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // v1.73: мгновенная локальная анимация/звук шторки до ответа сервера.
                if (NetSync.IsServerSide) NetSync.ServerSetWindowOpen(index, target); // Хост пишет NetworkVariable напрямую.
                else NetSync.RequestSetWindowServerRpc(index, target); // Клиент просит сервер.
                if (World != null && World.UI != null) World.UI.Toast($"Бронешторка {index + 1}: {(target ? "открыта" : "закрыта")}", 1.8f); // Короткое сообщение инициатору.
                return true; // Успех.
            }
            aw.SetOpen(!aw.IsOpen, true); // Соло: штатное переключение с анимацией и звуком SFX.
            if (World != null && World.UI != null) World.UI.Toast($"Бронешторка {index + 1}: {(aw.IsOpen ? "открыта" : "закрыта")}", 1.8f); // Короткое сообщение.
            UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // Гермозамок и LED потолочной панели сразу.
            return true; // Успех.
        }

        // v0.87/v1.42: переключает бронешторку окна входной двери (индекс 6) — в коопе через серверную NetworkVariable<bool>.
        public bool ToggleDoorShutter()
        {
            if (_doorWindow == null) return false; // Нет дверной шторки.
            if (NetworkSyncActive)
            {
                bool target = !NetSync.DoorWindowOpen.Value; // Новое состояние.
                _doorWindow.SetOpen(target, true); UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // v1.73: мгновенный локальный отклик шторки двери до ответа сервера.
                if (NetSync.IsServerSide) NetSync.ServerSetWindowOpen(VanNetworkSync.DoorWindowIndex, target); else NetSync.RequestSetWindowServerRpc(VanNetworkSync.DoorWindowIndex, target);
                if (World != null && World.UI != null) World.UI.Toast(target ? "Бронешторка двери открыта" : "Бронешторка двери закрыта", 1.8f);
                return true;
            }
            _doorWindow.SetOpen(!_doorWindow.IsOpen, true); // Штатное переключение (анимация/звук SFX).
            if (World != null && World.UI != null) World.UI.Toast(_doorWindow.IsOpen ? "Бронешторка двери открыта" : "Бронешторка двери закрыта", 1.8f); // Сообщение.
            UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // Индикаторы и LED.
            return true; // Успех.
        }

        // v0.87/v1.42: мастер-кнопка «Открыть все» — синхронно поднимает все боковые, лобовые и дверную бронешторки.
        public int OpenAllShutters()
        {
            if (NetworkSyncActive)
            {
                int predicted = 0; for (int i = 0; i < VanNetworkSync.SideWindowCount; i++) if (!NetSync.GetWindowOpen(i)) predicted++; // Боковые.
                if (!NetSync.DoorWindowOpen.Value) predicted++; // Дверная.
                bool canFront = NetSync.DriverClientId.Value == VanNetworkSync.EmptyClientId; // Лобовые не поднимаем, пока за рулём водитель (v1.37).
                if (canFront && !NetSync.FrontShutterOpen.Value) predicted++; // Лобовые.
                for (int i = 0; i < _armorWindows.Count; i++) if (_armorWindows[i] != null && !_armorWindows[i].IsOpen) _armorWindows[i].SetOpen(true, true); // v1.73: мгновенно поднимаем шторки локально.
                if (canFront && _frontShutter != null && !_frontShutter.IsOpen) _frontShutter.SetOpen(true, true, true); // Лобовые.
                if (_doorWindow != null && !_doorWindow.IsOpen) _doorWindow.SetOpen(true, true); // Дверная.
                UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // Гермозамок/LED сразу.
                if (NetSync.IsServerSide) NetSync.ServerSetAllWindows(true, canFront); else NetSync.RequestSetAllWindowsServerRpc(true); // Сервер меняет все NetworkVariable<bool>.
                if (World != null && World.UI != null) World.UI.Toast(predicted > 0 ? $"ОТКРЫТО БРОНЕШТОРОК: {predicted}" : "Все бронешторки уже открыты", 2.5f); // Сообщение.
                return predicted; // Число открытых шторок.
            }
            int opened = 0; // Сколько шторок реально открыли.
            for (int i = 0; i < _armorWindows.Count; i++) // Все боковые окна.
            {
                ArmorWindow aw = _armorWindows[i]; if (aw == null) continue; // Пропуск.
                if (!aw.IsOpen) { aw.SetOpen(true); opened++; } // Поднимаем открытые.
            }
            if (_frontShutter != null && !DriverAtWheel && !_frontShutter.IsOpen) { _frontShutter.SetOpen(true, true); opened++; } // v1.37: лобовые шторки не поднимаются за рулём.
            if (_doorWindow != null && !_doorWindow.IsOpen) { _doorWindow.SetOpen(true); opened++; } // Дверная шторка.
            if (World != null && World.UI != null) World.UI.Toast(opened > 0 ? $"ОТКРЫТО БРОНЕШТОРОК: {opened}" : "Все бронешторки уже открыты", 2.5f); // Сообщение.
            UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // Гермозамок и LED.
            return opened; // Число открытых шторок.
        }

        // v0.24/v1.42: переключает лобовые бронешторки (E при наведении на лобовое стекло/шторки из салона или снаружи).
        public void ToggleFrontShutter()
        {
            if (_frontShutter == null || DriverAtWheel) return; // v1.37: за рулём опускание/поднятие лобовой бронешторки заблокировано.
            if (NetworkSyncActive)
            {
                bool target = !NetSync.FrontShutterOpen.Value; // Новое состояние.
                _frontShutter.SetOpen(target, true, true); // v1.73: мгновенная локальная анимация/звук лобовых шторок до ответа сервера.
                if (NetSync.IsServerSide) NetSync.ServerSetWindowOpen(VanNetworkSync.FrontShutterIndex, target); else NetSync.RequestSetWindowServerRpc(VanNetworkSync.FrontShutterIndex, target);
                if (World != null && World.UI != null) World.UI.Toast(target ? "Лобовые бронешторки открыты — обзор свободен" : "Лобовые бронешторки закрыты — кабина защищена", 2.2f);
                return;
            }
            _frontShutter.SetOpen(!_frontShutter.IsOpen, true); // Инверсия с анимацией и звуком механизма (SFX).
            if (World != null && World.UI != null) World.UI.Toast(_frontShutter.IsOpen ? "Лобовые бронешторки открыты — обзор свободен" : "Лобовые бронешторки закрыты — кабина защищена", 2.2f); // Сообщение.
        }

        // v0.24: принудительно задаёт состояние лобовых бронешторок (сеть/загрузка/тесты).
        public void SetFrontShutterOpen(bool open, bool playSound = true)
        {
            if (NetworkSyncActive)
            {
                if (NetSync.IsServerSide) NetSync.ServerSetWindowOpen(VanNetworkSync.FrontShutterIndex, open); else NetSync.RequestSetWindowServerRpc(VanNetworkSync.FrontShutterIndex, open); // Через серверную NetworkVariable<bool>.
                return;
            }
            if (_frontShutter != null && !DriverAtWheel) _frontShutter.SetOpen(open, playSound); // v1.37: за рулём состояние лобовой шторки не меняется (сеть/загрузка идут через ApplyVehicleNetworkState).
        }

        // Вызывается компонентом лобовых шторок при смене состояния: мгновенно обновляет гермозамок и LED кнопок.
        public void OnFrontShutterChanged()
        {
            UpdateVehicleSystems(0f); // Гермозамок/пульс/индикаторы.
            UpdateCockpitButtonVisuals(); // LED кнопки аварийной герметизации.
        }

        // v0.24/v1.42: переключает питание ретро-экрана «Радар / Ночное видение» (кнопка на корпусе монитора / код).
        public bool ToggleRadarScreen()
        {
            if (_radarScreen == null) return false; // Нет экрана.
            if (NetworkSyncActive)
            {
                bool target = !NetSync.RadarScreenOn.Value; // Новое состояние.
                if (target && Power != null && !Power.HasPower) // v1.73: без заряда экран не включится — не показываем ложное включение.
                {
                    if (World != null && World.UI != null) World.UI.Toast("Батарея разряжена — экран радара не включится. Зарядите от кристалла у энергоприёмника.", 3f);
                    return false;
                }
                _radarScreen.SetOn(target, true, true, false); UpdateCockpitButtonVisuals(); // v1.73: мгновенный локальный отклик (экран/щелчок реле) до ответа сервера.
                if (NetSync.IsServerSide) return NetSync.ServerSetRadarScreen(target); // Хост пишет NetworkVariable (с проверкой заряда).
                NetSync.RequestToggleRadarServerRpc(); // Клиент просит сервер.
                return target; // Ожидаемое состояние (подтвердится NetworkVariable).
            }
            bool on = _radarScreen.Toggle(); // Инверсия; при отсутствии заряда не включится.
            UpdateCockpitButtonVisuals(); // LED кнопки радара.
            return on; // Новое состояние.
        }

        // v0.24: применяет состояние экрана радара (сеть/загрузка).
        public void SetRadarScreenOn(bool on, bool playSound = false, bool fromNetwork = false)
        {
            if (NetworkSyncActive && !fromNetwork) // Внешний вызов в коопе — через серверную NetworkVariable<bool>.
            {
                if (NetSync.IsServerSide) NetSync.ServerSetRadarScreen(on); else NetSync.RequestSetRadarServerRpc(on);
                return;
            }
            if (_radarScreen != null) _radarScreen.SetOn(on, playSound, fromNetwork, false); // Без лишнего тоста при сети.
            UpdateCockpitButtonVisuals(); // LED кнопки.
        }

        // Вызывается компонентом экрана радара при включении/выключении/погасании.
        public void OnRadarScreenChanged()
        {
            UpdateCockpitButtonVisuals(); // LED кнопки питания радара.
            UpdateVehicleSystems(0f); // Обновить индикаторы приборки.
            // v1.42: если на сервере экран погас сам (разряд батареи) — синхронизируем NetworkVariable<bool>.
            if (NetworkIsServer && NetSync != null && _radarScreen != null && NetSync.RadarScreenOn.Value != _radarScreen.IsOn) NetSync.ServerSetRadarScreenRaw(_radarScreen.IsOn);
        }

        // ——— v1.42: применение серверных NetworkVariable к локальному броневику (вызывается VanNetworkSync у всех) ———
        public void ApplyDoorStateFromNetwork(bool closed)
        {
            SideDoorClosed = closed; // Дверь/трап.
            if (!NetworkIsServer && closed) { _manualDoorOpen = false; _doorHold = 0f; } // Клиент не держит ручной режим после закрытия.
            UpdateCockpitButtonVisuals(); // LED кнопки двери.
        }

        public void ApplyArmorWindowStateFromNetwork(int index, bool open, bool playSound)
        {
            if (index >= 0 && index < _armorWindows.Count) // Боковое окно.
            {
                ArmorWindow aw = _armorWindows[index]; if (aw != null) aw.SetOpen(open, playSound); // Плавная анимация/индикатор.
            }
            else if (index == VanNetworkSync.DoorWindowIndex && _doorWindow != null) _doorWindow.SetOpen(open, playSound); // Дверная шторка.
            else if (index == VanNetworkSync.FrontShutterIndex && _frontShutter != null) _frontShutter.SetOpen(open, playSound, true); // Лобовые (force — сетевое состояние авторитетно).
            UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // Гермозамок/LED сразу.
        }

        public void ApplyHeadlightsStateFromNetwork(bool on, bool playSound)
        {
            if (Power == null) return; // Нет энергосистемы.
            bool changed = Power.HeadlightsOn != on; Power.HeadlightsOn = on; // Тумблер.
            if (changed && playSound) Sfx.PlaySpatial(SfxId.ToggleClick, _dashboardRoot != null ? _dashboardRoot.position : transform.position, 0.65f, 1f, 0.6f, 10f, transform); // Щелчок тумблера.
            if (on && !Power.HasPower && World != null && World.UI != null) World.UI.Toast("Батарея разряжена — фары не зажгутся. Зарядите от кристалла у энергоприёмника.", 4f); // Предупреждение.
            UpdateVehicleSystems(0f); // Сразу обновляем визуал.
        }

        public void ApplyInteriorLightsStateFromNetwork(bool on, bool playSound)
        {
            if (Power == null) return; // Нет системы.
            bool changed = Power.InteriorLightsOn != on; Power.InteriorLightsOn = on; // Тумблер.
            if (changed && playSound) Sfx.PlaySpatial(SfxId.ToggleClick, _dashboardRoot != null ? _dashboardRoot.position : transform.position, 0.65f, 1f, 0.6f, 10f, transform); // Щелчок (SFX).
            UpdateVehicleSystems(0f); // Обновляем.
        }

        public void ApplyRadioStateFromNetwork(int station, bool playSound)
        {
            int st = ((station % 3) + 3) % 3; // 0 выкл, 1/2 станции.
            _radioStation = st; // Состояние.
            if (_radioSource == null) return; // Нет источника.
            if (st == 0) // Выключено.
            {
                if (_radioSource.isPlaying) _radioSource.Stop(); // Стоп.
                return;
            }
            AudioClip clip = _radioClips[st - 1]; // Клип станции.
            if (clip == null) return; // Нет клипа.
            if (_radioSource.clip != clip) _radioSource.clip = clip; // Назначаем клип.
            _radioSource.volume = st == 1 ? 0.32f : 0.42f; // Базовая громкость (группа Music).
            if (!_radioSource.isPlaying) _radioSource.Play(); // Играем (у всех участников одновременно).
        }

        public void ApplyRadarStateFromNetwork(bool on, bool playSound)
        {
            if (_radarScreen == null) return; // Нет экрана.
            if (_radarScreen.IsOn == on) { UpdateCockpitButtonVisuals(); return; } // Уже в нужном состоянии.
            if (_radarScreen.SetOn(on, playSound, true, false)) { if (playSound && World != null && World.UI != null) World.UI.Toast("Ретро-экран «Радар / Ночное видение» включён", 2.0f); } // Включаем/выключаем экран и камеру радара.
            else if (playSound && World != null && World.UI != null) World.UI.Toast("Батарея разряжена — экран радара не включится.", 3f);
            UpdateCockpitButtonVisuals(); // LED кнопки.
        }

        // v1.42: сервер закрывает дверь/сбрасывает ручной режим при посадке водителя за руль.
        public void ServerPrepareDriverSeat()
        {
            if (!NetworkIsServer) return; // Только сервер.
            _manualDoorOpen = false; _doorHold = 0f; // Ручной режим двери сброшен.
            if (NetSync != null) NetSync.ServerSetDoorClosed(true); // Дверь и ступени убираются у всех.
        }

        // Кнопка «Форсаж / импульс»: если заряда достаточно и нет перезарядки — тратит заряд и включает кратковременный импульс тяги.
        public bool TryActivateBoost()
        {
            if (Power == null) return false; // Нет энергосистемы.
            if (_boostCooldownLeft > 0f) { if (World != null && World.UI != null) World.UI.Toast($"Форсаж перезаряжается ({Mathf.CeilToInt(_boostCooldownLeft)} с)", 2f); return false; } // Перезарядка.
            if (Power.chargePercent + 0.001f < BoostMinChargePercent) { if (World != null && World.UI != null) World.UI.Toast($"Для форсажа нужно не менее {BoostMinChargePercent:0}% заряда батареи", 2.5f); return false; } // Мало заряда.
            if (!Power.TrySpendCharge(BoostChargeCost)) { if (World != null && World.UI != null) World.UI.Toast("Недостаточно заряда батареи для форсажа", 2f); return false; } // Списываем заряд.
            _boostTimeLeft = BoostDurationSeconds; _boostCooldownLeft = BoostCooldownSeconds; BoostCount++; // Включаем импульс и перезарядку.
            Sfx.PlaySpatial(SfxId.FuseReset, _dashboardRoot != null ? _dashboardRoot.position : transform.position, 0.75f, 1.25f, 1f, 16f, transform, 0.02f); // Звук энергетического импульса (SFX, 3D).
            if (World != null && World.UI != null) World.UI.Toast($"ФОРСАЖ: импульс тяги! Заряд −{BoostChargeCost:0}%", 2.5f); // Сообщение.
            UpdateCockpitButtonVisuals(); // LED форсажа.
            return true; // Успех.
        }

        // Громкий индустриальный гудок броневика (3D, группа SFX). countLocal = true — локальное нажатие (увеличивает сетевой счётчик).
        public bool PlayHorn(bool countLocal)
        {
            if (_hornSource == null || _hornClip == null) return false; // Звук не готов.
            if (countLocal) _hornCounter++; // Счётчик для сети.
            _hornTimeLeft = _hornClip.length / Mathf.Max(0.1f, _hornSource.pitch); // Длительность звучания.
            _hornSource.Stop(); _hornSource.Play(); // Громкий 3D-гудок.
            UpdateCockpitButtonVisuals(); // LED гудка.
            return true; // Прозвучал.
        }

        // Обновляет светодиоды всех механических кнопок по фактическому состоянию систем машины.
        public void UpdateCockpitButtonVisuals()
        {
            for (int i = 0; i < _cockpitButtons.Count; i++) // По всем кнопкам.
            {
                CockpitInteractiveButton b = _cockpitButtons[i]; if (b == null) continue; // Пропуск.
                bool on = false; // Состояние LED.
                switch (b.Id) // По функции.
                {
                    case CockpitButtonId.Headlights: on = Power != null && Power.HeadlightsOn; break; // Фары.
                    case CockpitButtonId.InteriorLights: on = Power != null && Power.InteriorLightsOn; break; // Свет салона.
                    case CockpitButtonId.SideDoor: on = !SideDoorClosed; break; // Дверь/трап открыты.
                    case CockpitButtonId.EmergencySeal: on = CabinHermetic; break; // Все шторки закрыты (герметично).
                    case CockpitButtonId.ResetElectronics: on = Power != null && !Power.QuirkActive; break; // Электроника в норме.
                    case CockpitButtonId.Boost: on = BoostActive; break; // Форсаж активен.
                    case CockpitButtonId.Horn: on = HornSounding; break; // Гудок звучит.
                    case CockpitButtonId.RadarPower: on = RadarScreenOn; break; // v0.24: ретро-экран радара включён.
                    // v0.87: LED потолочной панели бронешторок: зелёный — открыто/выполнено, красный — закрыто/не все.
                    case CockpitButtonId.ArmorWindow1: on = _armorWindows.Count > 0 && _armorWindows[0] != null && _armorWindows[0].IsOpen; break;
                    case CockpitButtonId.ArmorWindow2: on = _armorWindows.Count > 1 && _armorWindows[1] != null && _armorWindows[1].IsOpen; break;
                    case CockpitButtonId.ArmorWindow3: on = _armorWindows.Count > 2 && _armorWindows[2] != null && _armorWindows[2].IsOpen; break;
                    case CockpitButtonId.ArmorWindow4: on = _armorWindows.Count > 3 && _armorWindows[3] != null && _armorWindows[3].IsOpen; break;
                    case CockpitButtonId.ArmorWindow5: on = _armorWindows.Count > 4 && _armorWindows[4] != null && _armorWindows[4].IsOpen; break;
                    case CockpitButtonId.ArmorWindow6: on = _armorWindows.Count > 5 && _armorWindows[5] != null && _armorWindows[5].IsOpen; break;
                    case CockpitButtonId.FrontShutter: on = FrontShutterOpen; break;
                    case CockpitButtonId.DoorShutter: on = DoorWindowOpen; break;
                    case CockpitButtonId.OpenAllShutters: on = WindowCount > 0 && OpenWindowCount >= WindowCount; break; // Все шторки открыты.
                }
                b.SetLed(on); // Применяем материал LED.
            }
        }

        // Сетевая/сохранённая структура состояния бортовых систем (энергия, тумблеры, сбои, бронешторки, кнопки, дверь, форсаж, гудок).
        [System.Serializable]
        public struct VehicleNetworkState
        {
            public VehiclePowerSystem.PowerNetworkState power; // Энергосистема и сбои.
            public bool[] windowsOpen; // Состояния бронешторок (индивидуальная механика окон).
            public bool cockpitSynced; // Заполнены ли поля v0.21 (для совместимости со старыми снимками).
            public bool sideDoorClosed; // Состояние боковой двери/трапа (v0.21).
            public int[] buttonPressCounters; // Счётчики нажатий механических кнопок (анимация/клик по сети, v0.21).
            public float boostTimeLeft; // Остаток форсажа, с (v0.21).
            public float boostCooldownLeft; // Остаток перезарядки форсажа, с (v0.21).
            public int boostCount; // Счётчик включений форсажа (v0.21).
            public int hornCounter; // Счётчик гудков для сетевого проигрывания (v0.21).
            public bool v024Synced; // Заполнены ли поля v0.24 (для совместимости со старыми снимками).
            public bool frontShutterOpen; // Открыты ли лобовые бронешторки (v0.24).
            public bool radarScreenOn; // Включён ли ретро-экран «Радар / Ночное видение» (v0.24).
            public bool v049Synced; // v0.49: заполнены ли поля дверной бронешторки (совместимость со старыми снимками).
            public bool doorWindowOpen; // v0.49: открыта ли шторка окна входной боковой двери.
        }

        // Снимок состояния бортовых систем для хоста/сети/сохранения.
        public VehicleNetworkState CaptureVehicleNetworkState()
        {
            bool[] w = new bool[_armorWindows.Count]; for (int i = 0; i < w.Length; i++) w[i] = _armorWindows[i] != null && _armorWindows[i].IsOpen; // Шторки.
            int[] presses = new int[_cockpitButtons.Count]; for (int i = 0; i < presses.Length; i++) presses[i] = _cockpitButtons[i] != null ? _cockpitButtons[i].PressCount : 0; // Счётчики кнопок.
            return new VehicleNetworkState
            {
                power = Power != null ? Power.CaptureState() : default, windowsOpen = w, // Энергия и шторки (как в v0.17).
                cockpitSynced = true, sideDoorClosed = SideDoorClosed, buttonPressCounters = presses, // Дверь и кнопки (v0.21).
                boostTimeLeft = _boostTimeLeft, boostCooldownLeft = _boostCooldownLeft, boostCount = BoostCount, hornCounter = _hornCounter, // Форсаж и гудок (v0.21).
                v024Synced = true, frontShutterOpen = FrontShutterOpen, radarScreenOn = RadarScreenOn, // Лобовые шторки и экран радара (v0.24).
                v049Synced = true, doorWindowOpen = DoorWindowOpen // v0.49: шторка окна входной двери.
            }; // Снимок.
        }

        // Применяет состояние с хоста/из сохранения (синхронизация заряда/сбоев/кнопок/форсажа/гудка).
        // v1.42: в активной кооп-сессии двери/шторки/фары/свет/радар/радио ведёт серверная VanNetworkSync (NetworkVariable), старый снимок их не затирает.
        public void ApplyVehicleNetworkState(VehicleNetworkState state, bool applyBattery = true)
        {
            bool net = NetworkSyncActive; // Активна ли новая серверная синхронизация.
            if (Power != null)
            {
                Power.ApplyState(state.power, applyBattery); // Сбой/заправка; в сети заряд берётся из BatteryCharge (applyBattery=false для снимков).
                if (net && NetSync != null) { Power.HeadlightsOn = NetSync.HeadlightsOn.Value; Power.InteriorLightsOn = NetSync.InteriorLightsOn.Value; } // Тумблеры — из NetworkVariable<bool>.
            }
            _quirkWindowIndex = -1; _quirkWasOpen = false; // Сбрасываем запись квирка (состояние пришло с хоста).
            if (!net)
            {
                if (state.windowsOpen != null) // Шторки (соло/старый снимок).
                {
                    for (int i = 0; i < _armorWindows.Count && i < state.windowsOpen.Length; i++) if (_armorWindows[i] != null) _armorWindows[i].SetOpen(state.windowsOpen[i], false); // Применяем.
                }
            }
            if (state.cockpitSynced) // Поля v0.21 (старые снимки без флага не трогают новые системы).
            {
                if (!net) TrySetSideDoor(state.sideDoorClosed); // Дверь/трап (в сети — только NetworkVariable<bool> DoorClosed).
                if (state.buttonPressCounters != null) // Счётчики нажатий кнопок → анимация и клик у клиентов/пассажира.
                {
                    for (int i = 0; i < _cockpitButtons.Count && i < state.buttonPressCounters.Length; i++) // По кнопкам.
                        if (_cockpitButtons[i] != null) _cockpitButtons[i].ApplyNetworkState(state.buttonPressCounters[i], true); // Применяем счётчик (при увеличении — анимация+клик).
                }
                _boostTimeLeft = Mathf.Max(0f, state.boostTimeLeft); _boostCooldownLeft = Mathf.Max(0f, state.boostCooldownLeft); BoostCount = state.boostCount; // Форсаж.
                if (state.hornCounter > _hornCounter) { _hornCounter = state.hornCounter; PlayHorn(false); } // Новый гудок с хоста — проигрываем 3D-звук.
                else _hornCounter = state.hornCounter; // Синхронизируем счётчик.
            }
            if (!net) // Соло/старый снимок: поля v0.24/v0.49.
            {
                if (state.v024Synced) // v0.24: положение лобовых бронешторок и питание ретро-экрана радара.
                {
                    if (_frontShutter != null && _frontShutter.IsOpen != state.frontShutterOpen) _frontShutter.SetOpen(state.frontShutterOpen, false, true); // Плавно догонит цель, без звука у клиента (force — синхронизация/загрузка разрешена).
                    if (_radarScreen != null) _radarScreen.SetOn(state.radarScreenOn, false, true, false); // Включает/выключает экран и камеру радара.
                }
                if (state.v049Synced) // v0.49: шторка окна входной двери синхронизируется с хостом (Radmin VPN).
                {
                    if (_doorWindow != null && _doorWindow.IsOpen != state.doorWindowOpen) _doorWindow.SetOpen(state.doorWindowOpen, false); // Плавно догонит цель.
                }
            }
            else if (NetSync != null) NetSync.ApplySystemStateToVan(false); // v1.42: переподтверждаем серверные NetworkVariable (двери/шторки/фары/свет/радио/радар).
            UpdateVehicleSystems(0f); // Обновляем визуал/индикаторы.
            UpdateCockpitButtonVisuals(); // Светодиоды кнопок.
        }

        // Сильный удар машины о скалы/декорации → шанс мелкого сбоя электроники.
        void OnCollisionEnter(Collision collision)
        {
            if (Power == null) return; // Нет системы.
            float speed = collision != null ? collision.relativeVelocity.magnitude : 0f; // Скорость удара.
            if (speed > 0.01f) Power.NotifyHardImpact(speed); // Проверяем порог и шанс.
        }

        // Публичная проверка сильного удара (для внешних систем/тестов): возвращает true, если сбой сработал.
        public bool NotifyHardImpact(float impactSpeed)
        {
            return Power != null && Power.NotifyHardImpact(impactSpeed); // Делегируем.
        }

        // v0.25: оценка крутизны подъёма вдоль направления движения (0 — ровно/спуск, 1 — крутой подъём >=25%).
        float ComputeUphill01(float forwardSpeed)
        {
            if (World == null || World.Planet == null) return 0f; // Нет рельефа.
            Vector3 p = transform.position; Vector3 f = transform.forward; f.y = 0f; // Горизонтальное направление кузова.
            if (f.sqrMagnitude < 0.0001f) return 0f; // Защита от вырождения.
            f.Normalize(); // Нормализуем.
            float hAhead = World.Planet.SurfaceHeight(p.x + f.x * 3f, p.z + f.z * 3f); // Высота через 3 м впереди.
            float hBehind = World.Planet.SurfaceHeight(p.x - f.x * 3f, p.z - f.z * 3f); // Высота через 3 м позади.
            float grade = (hAhead - hBehind) / 6f; // Уклон (подъём на метр пути).
            float dir = Mathf.Abs(forwardSpeed) > 0.2f ? Mathf.Sign(forwardSpeed) : ((Mathf.Abs(_throttle) > 0.05f ? Mathf.Sign(_throttle) : 1f)); // Куда едем/собираемся ехать.
            float climb = grade * dir; // >0 — в горку.
            return Mathf.Clamp01(climb / 0.25f); // 25% уклона = максимум.
        }

        // Каждый кадр: энергосистема, лампы, фары, приборка, генератор, щиток, треск Гейгера и писк герметичности.
        void UpdateVehicleSystems(float dt)
        {
            if (Power == null) return; // Не инициализировано.
            LunarStormManager sm = World != null ? World.StormManager : null; // Менеджер бури.
            bool stormActive = sm != null && sm.StormActive; // Пик бури.
            float stormVisual = sm != null ? sm.StormVisual : 0f; // Визуальная интенсивность бури.
            // v0.25: передаём энергосистеме текущую нагрузку двигателя (газ, скорость, подъём, зажигание) до расчёта расхода.
            float forwardSpeed = 0f; // Скорость вдоль кузова.
            if (_rb != null) { Vector3 upNow = PlanetUp; Vector3 fwdNow = LunarMath.Tangent(transform.forward, upNow).normalized; if (fwdNow.sqrMagnitude > 0.001f) forwardSpeed = Vector3.Dot(_rb.linearVelocity, fwdNow); } // Проекция скорости.
            float uphill01 = ComputeUphill01(forwardSpeed); // Крутизна подъёма 0..1.
            bool engineOn = InputEnabled && !_parked && !LaunchLocked && !Power.EngineLocked; // Двигатель работает только за рулём и при заряде > 0.
            Power.SetDriveState(_throttle, forwardSpeed, MaxSpeed, uphill01, engineOn); // Нагрузка/расход двигателя.
            if (dt > 0f) Power.Tick(dt, stormActive, stormVisual); // Расход/сбои/таймеры.
            // --- Мерцание света салона при сбое ---
            _cabinFlicker = 1f; // Обычно ровный свет.
            if (Power.ActiveQuirk == VehicleQuirk.InteriorFlicker) // Сбой мерцания.
            {
                float t = Time.unscaledTime * 31f + Mathf.Sin(Time.unscaledTime * 9.1f) * 2.4f; // Быстрая ломаная фаза.
                _cabinFlicker = Mathf.Sin(t) > -0.15f ? 0.95f : 0.12f; // Рваное мерцание с короткими провалами.
            }
            // --- Внутреннее освещение: 3 лампы + потолочные полосы ---
            float interior = Mathf.Clamp01(Power.InteriorFactor * _cabinFlicker); // Итоговый множитель.
            for (int i = 0; i < _interiorLights.Count; i++) // Лампы.
            {
                Light l = _interiorLights[i]; if (l == null) continue; // Пропуск.
                float intensity = 1.05f * interior; // Яркость.
                l.intensity = intensity; bool on = intensity > 0.02f; if (l.enabled != on) l.enabled = on; // Вкл/выкл.
            }
            if (_ceilingStrips.Count > 0 && Mathf.Abs(interior - _lastCabinStripK) > 0.004f) // Светящиеся полосы (v1.11: обновляем только при заметном изменении яркости — без SetPropertyBlock каждый кадр).
            {
                _lastCabinStripK = interior; // Кэш яркости.
                Color baseEm = new Color(0.55f, 1.2f, 1.45f, 1f); Color baseCol = new Color(0.45f, 0.86f, 0.95f, 1f); float k = Mathf.Clamp01(0.06f + 0.94f * interior); // Множитель.
                for (int i = 0; i < _ceilingStrips.Count; i++) // По полосам.
                {
                    Renderer r = _ceilingStrips[i]; if (r == null) continue; // Пропуск.
                    r.GetPropertyBlock(_cabinMpb); _cabinMpb.SetColor("_EmissionColor", baseEm * k); _cabinMpb.SetColor("_BaseColor", baseCol * k); r.SetPropertyBlock(_cabinMpb); // Эмиссия без копии материала.
                }
            }
            // --- Внешние фары: тумблер + заряд + временный сбой + буря ---
            _headlightFlicker = 1f; // Обычно ровно.
            if (Power.ActiveQuirk == VehicleQuirk.HeadlightDrop) // Просадка фар.
            {
                float t = Time.unscaledTime * 27f; // Быстрое дрожание.
                _headlightFlicker = 0.65f + 0.35f * Mathf.PerlinNoise(t, 5.1f); // Нестабильная мощность.
            }
            float headFactor = Mathf.Clamp01(Power.HeadlightFactor * _headlightFlicker); // Итоговый множитель фар.
            for (int i = 0; i < _headlights.Length; i++) // По фарам.
            {
                Light hl = _headlights[i]; if (hl == null) continue; // Пропуск.
                float baseIntensity = Mathf.Lerp(2.6f, 6.2f, Mathf.Clamp01(stormVisual)); // В бурю мощнее.
                hl.intensity = baseIntensity * headFactor; // С учётом питания/сбоя.
                hl.range = Mathf.Lerp(32f, 46f, Mathf.Clamp01(stormVisual)); // Дальность.
                bool on = headFactor > 0.02f; if (hl.enabled != on) hl.enabled = on; // Вкл/выкл.
            }
            // --- Тумблеры и индикаторы на приборке ---
            if (_toggleHeadlights != null) _toggleHeadlights.RefreshVisual(Power.HeadlightsOn); // Рычажок фар + LED.
            if (_toggleInterior != null) _toggleInterior.RefreshVisual(Power.InteriorLightsOn); // Рычажок света + LED.
            bool hermetic = CabinHermetic; // Все ли бронешторки закрыты.
            if (hermetic) // Герметично — ровный зелёный.
            {
                _hermeticAlarmTimer = 0f; // Сброс таймера писка.
                if (_hermeticLed != null) { _hermeticLed.sharedMaterial = _hermeticOnMat; } // Зелёный LED.
                if (_passengerHermeticLed != null) _passengerHermeticLed.sharedMaterial = _hermeticOnMat; // Дубль пассажира.
                if (_hermeticPulse != null) { _hermeticPulse.Color = new Color(0.25f, 1f, 0.45f); _hermeticPulse.MinIntensity = 0.80f; _hermeticPulse.MaxIntensity = 1.0f; _hermeticPulse.Speed = 1.0f; } // Спокойное свечение.
            }
            else // Открыта хотя бы одна шторка — красный мигающий LED + тихий периодический писк.
            {
                if (_hermeticLed != null) _hermeticLed.sharedMaterial = _hermeticOffMat; // Красный LED.
                if (_passengerHermeticLed != null) _passengerHermeticLed.sharedMaterial = _hermeticOffMat; // Дубль.
                if (_hermeticPulse != null) { _hermeticPulse.Color = new Color(1f, 0.18f, 0.12f); _hermeticPulse.MinIntensity = 0.05f; _hermeticPulse.MaxIntensity = 1.0f; _hermeticPulse.Speed = 7.5f; } // Тревожное мигание.
                if (dt > 0f) _hermeticAlarmTimer += dt; // Копим время.
                if (_hermeticAlarmTimer >= 1.6f) // Тихий писк раз в 1.6 с.
                {
                    _hermeticAlarmTimer = 0f; // Сброс.
                    if (_dashboardRoot != null) Sfx.PlaySpatial(SfxId.HermeticBeep, _dashboardRoot.position, 0.16f, 1f, 0.5f, 7f, transform, 0.02f); // Писк в SFX (3D на приборке).
                }
            }
            // --- Детектор радиации и бури: стрелка + треск Гейгера ---
            float approach = sm != null ? sm.Approach01 : 0f; // Фаза приближения 20-минутной бури.
            float outsideRad = World != null && World.Player != null && World.Player.Health != null ? World.Player.Health.RadiationRaw : 0f; // Текущий фон снаружи/в салоне.
            _geigerLevel = Mathf.Clamp01(Mathf.Max(0.025f, Mathf.Max(approach * 0.5f, stormVisual * 0.7f), outsideRad)); // Показание: реагирует уже при приближении бури.
            _geigerAngle = Mathf.Lerp(62f, -62f, _geigerLevel); // Угол стрелки (влево — спокойно, вправо — опасно).
            if (_geigerNeedle != null) _geigerNeedle.localRotation = Quaternion.Euler(0f, 0f, _geigerAngle); // Поворачиваем стрелку.
            if (_geigerLevel > 0.08f && dt > 0f) // Треск счётчика Гейгера.
            {
                _geigerTickTimer -= dt; // Тикает.
                if (_geigerTickTimer <= 0f) // Пора щёлкнуть.
                {
                    _geigerTickTimer = Mathf.Lerp(0.55f, 0.085f, _geigerLevel) * UnityEngine.Random.Range(0.72f, 1.28f); // Частота растёт с фоном.
                    _detectorRng = Mathf.Repeat(_detectorRng + 0.37f, 1f); // Дешёвый разброс.
                    if (_dashboardRoot != null) Sfx.PlaySpatial(SfxId.GeigerTick, _dashboardRoot.position, Mathf.Lerp(0.045f, 0.17f, _geigerLevel), UnityEngine.Random.Range(0.9f, 1.1f), 0.5f, 6f, transform, 0.05f); // Лёгкий треск (SFX, 3D).
                }
            }
            else _geigerTickTimer = 0.25f; // В покое редкий фон.
            // --- Индикатор заряда батареи: 5 сегментов + пассажирский дубль + мигающий LowBatteryLed (v0.25) + аварийная подсветка при 0% + HUD ---
            RefreshBatteryIndicators(Power.chargePercent); // v1.74: вынесено в отдельный метод (вызывается также из BatteryCharge.OnValueChanged).
            // --- Генератор (кристальный энергоприёмник) и щиток ---
            float genGlow = Mathf.Clamp01(Power.GeneratorGlow); // 0..1 после зарядки.
            if (_generatorCore != null) // Кристалл приёмника.
            {
                _generatorCore.sharedMaterial = genGlow > 0.02f ? _generatorCoreMat : _generatorCoreOffMat; // Светится при зарядке.
                float s = 1f + 0.12f * genGlow + 0.025f * Mathf.Sin(Time.unscaledTime * 4f); // Лёгкая пульсация.
                _generatorCore.transform.localScale = _generatorCoreBaseScale * s; // Масштаб.
            }
            if (_generatorLight != null) // Подсветка приёмника.
            {
                _generatorLight.intensity = 0.38f + genGlow * 2.3f + 0.04f * Mathf.Sin(Time.unscaledTime * 3f); // Ярче при зарядке.
                _generatorLight.enabled = Power.HasPower || genGlow > 0.05f; // При наличии заряда/вспышки.
            }
            if (_fuseLed != null) // Индикатор щитка: зелёный в норме, янтарный при сбое.
            {
                _fuseLed.sharedMaterial = Power.QuirkActive ? _fuseBadMat : _fuseOkMat; // Цвет.
            }
        }

        // v1.74: мгновенное обновление датчика батареи на торпеде, пассажирского LED, аварийной подсветки и индикатора HUD.
        void RefreshBatteryIndicators(float chargeValue)
        {
            if (Power == null) return; // Нет энергосистемы.
            float charge = Mathf.Clamp(chargeValue, 0f, 100f); // Заряд 0..100%.
            bool lowBattery = charge <= Power.lowBatteryWarningPercent + 0.001f; // Заряд <= 20% — предупреждение.
            LowBatteryBlinkOn = lowBattery && Mathf.Repeat(Time.unscaledTime * 2.4f, 1f) < 0.55f; // Мигание ~2.4 Гц с паузами.
            if (_lowBatteryLed != null) _lowBatteryLed.sharedMaterial = LowBatteryBlinkOn ? _lowBatteryOnMat : _lowBatteryOffMat; // Отдельный индикатор низкого заряда.
            bool dead = charge <= 0.01f; // Батарея 0% — двигатель заглушен.
            if (_emergencyDashLight != null) { bool on = dead; _emergencyDashLight.enabled = on; _emergencyDashLight.intensity = on ? 0.32f : 0f; } // Тусклый аварийный свет приборки.
            if (_emergencyDashStrip != null) _emergencyDashStrip.sharedMaterial = dead ? _emergencyDashOnMat : _emergencyDashOffMat; // Аварийная полоса.
            int litSeg = Mathf.Clamp(Mathf.CeilToInt(charge / 20f), 0, _chargeSegments.Count); // Сколько сегментов горит.
            Material chargeMat = charge > 50f ? _chargeFullMat : (charge > 20f ? _chargeMidMat : _chargeLowMat); // Цвет по уровню.
            if (lowBattery) chargeMat = LowBatteryBlinkOn ? _chargeLowMat : _chargeOffMat; // v0.25: сегменты тоже мигают при <=20%.
            for (int i = 0; i < _chargeSegments.Count; i++) // По сегментам.
            {
                Renderer r = _chargeSegments[i]; if (r == null) continue; // Пропуск.
                r.sharedMaterial = i < litSeg ? chargeMat : _chargeOffMat; // Вкл/выкл.
            }
            if (_passengerPowerLed != null) _passengerPowerLed.sharedMaterial = chargeMat; // Дубль у пассажира.
            if (World != null && World.UI != null) World.UI.SetVanBattery(charge); // v1.74: индикатор заряда в HUD (мгновенно у хоста и клиентов).
        }

        // Сиденье: подушка, спинка, основание.
        void BuildSeat(Transform parent, string name, Vector3 basePos, Material seatMat, Material frameMat, VanInteractKind kind)
        {
            Transform seat = RuntimeKit.Child(name, parent, basePos); // Контейнер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Base", seat, Vector3.zero, new Vector3(0.70f, 0.24f, 0.68f), seatMat, Layers.Van, false); // Подушка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Back", seat, new Vector3(0f, 0.48f, -0.31f), new Vector3(0.70f, 0.80f, 0.18f), seatMat, Layers.Van, false, 0.2f, new Vector3(-8f, 0f, 0f)); // Спинка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Frame", seat, new Vector3(0f, -0.23f, 0f), new Vector3(0.56f, 0.28f, 0.56f), frameMat, Layers.Van, false); // Основание.
            // Интерактивная точка кресла: Raycast-E (сесть за руль / на место пассажира).
            BoxCollider sc = seat.gameObject.AddComponent<BoxCollider>(); // Триггер кресла.
            sc.center = new Vector3(0f, 0.22f, 0.08f); sc.size = new Vector3(0.78f, 1.22f, 0.82f); sc.isTrigger = true; // Габарит для наведения.
            VanInteriorInteractable it = seat.gameObject.AddComponent<VanInteriorInteractable>(); // Маркер взаимодействия.
            it.Van = this; it.Kind = kind; it.AimLocalOffset = new Vector3(0f, 0.42f, 0.10f); // Параметры.
            _interactables.Add(it); // В список.
        }

        // Корпус зеркала.
        void MirrorHousing(Transform parent, string name, Vector3 pos, Vector3 size)
        {
            RuntimeKit.Primitive(PrimitiveType.Cube, name, parent, pos, size, RuntimeKit.Lit("HxMirrorHousing", new Color(0.06f, 0.07f, 0.09f), 0.2f, 0.3f), Layers.Van, false); // Тёмный корпус.
        }

        // Физика: масса 3000 кг; коллайдеры разбиты так, чтобы дверной проём справа был реально открыт для прохода.
        void BuildPhysics()
        {
            _rb = gameObject.AddComponent<Rigidbody>(); // Rigidbody.
            _rb.mass = 3000f; // Масса жилого RV.
            _rb.useGravity = false; // Гравитацию считаем сами.
            _rb.linearDamping = 0.05f; // Сопротивление.
            _rb.angularDamping = 1.6f; // Гашение вращения.
            _rb.interpolation = RigidbodyInterpolation.Interpolate; // Интерполяция.
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; // Не проскакивать препятствия.
            _rb.centerOfMass = new Vector3(0f, 1.0f, 0f); // Центр масс низко — устойчивее.
            // Левая часть кузова (от левого борта до внутренней границы двери): x -1.61…0.83 (расширено на +0.5 м).
            BoxCollider left = gameObject.AddComponent<BoxCollider>(); // Основной объём.
            left.center = new Vector3(-0.39f, 1.94f, 0.10f); left.size = new Vector3(2.44f, 2.50f, 8.45f); // Центр и размер (+0.5 м к ширине).
            // Правый борт впереди двери: x 0.83…1.61, z 1.88…4.325.
            BoxCollider front = gameObject.AddComponent<BoxCollider>(); // Передняя правая часть.
            front.center = new Vector3(1.22f, 1.94f, 3.1025f); front.size = new Vector3(0.78f, 2.50f, 2.445f); // Центр и размер (сдвинуто на +0.25).
            // Правый борт позади двери: x 0.83…1.61, z -4.125…0.12.
            BoxCollider rear = gameObject.AddComponent<BoxCollider>(); // Задняя правая часть.
            rear.center = new Vector3(1.22f, 1.94f, -2.0025f); rear.size = new Vector3(0.78f, 2.50f, 4.245f); // Центр и размер.
            // Нижний порог под дверью (до уровня пола 0.92): сквозь него не проваливаемся.
            BoxCollider sill = gameObject.AddComponent<BoxCollider>(); // Порог.
            sill.center = new Vector3(1.22f, 0.805f, 1.00f); sill.size = new Vector3(0.78f, 0.23f, 1.76f); // Центр и размер.
            // Верхняя перемычка над дверью (выше 2.85 — игрок ростом 1.8 м проходит свободно).
            BoxCollider header = gameObject.AddComponent<BoxCollider>(); // Перемычка.
            header.center = new Vector3(1.22f, 3.02f, 1.00f); header.size = new Vector3(0.78f, 0.34f, 1.76f); // Центр и размер.
            // v0.50: отдельный коллайдер длинного переднего капота, крыльев и бампера нового FBX-кузова (x ±1.84, z 3.50…5.01).
            // Старые корневые коллайдеры заканчивались на z=4.325 — передний свес капота/бампера оставался без физики.
            // Нижняя грань 0.84 — на уровне бампера/рамы (не цепляет землю на кочках); z≥3.50 — без пересечения с шинами (слой WheelBody).
            BoxCollider hood = gameObject.AddComponent<BoxCollider>(); // Передняя часть кузова.
            hood.center = HoodColliderCenter; hood.size = HoodColliderSize; hood.isTrigger = false; _hoodCollider = hood; // Точные габариты капота/крыльев/бампера.
            gameObject.layer = Layers.Van; // Слой.
        }

        // v0.50: на каждый визуальный узел колеса (Wheel_FL / Wheel_FR / Wheel_RL / Wheel_RR) — лёгкий SphereCollider по шине
        // на отдельном слое WheelBody. Сталкивается с пешим игроком (CharacterController/капсульный каст), но игнорирует
        // кузов броневика, его коллайдеры/подвеску, рельеф, ступени и декор (Physics.IgnoreLayerCollision) — ходовая не ломается.
        void BuildWheelBodyColliders()
        {
            LunarRoverExteriorBinder bind = GetComponent<LunarRoverExteriorBinder>(); // Привязанная FBX-модель (узлы колёс Wheel_*).
            for (int i = 0; i < 4; i++) // FL, FR, RL, RR.
            {
                if (_wheels[i] == null) continue; // Нет пивота колеса.
                Transform node = bind != null && bind.WheelModels[i] != null ? bind.WheelModels[i] : _wheels[i]; // Визуальный узел колеса (или пивот-запасной вариант).
                SphereCollider sc = node.GetComponent<SphereCollider>(); if (sc == null) sc = node.gameObject.AddComponent<SphereCollider>(); // Примитивный коллайдер шины.
                sc.center = Vector3.zero; sc.radius = WheelBodyRadius; sc.isTrigger = false; // Сфера по шине (радиус 0.78 м), не триггер.
                RuntimeKit.SetLayer(node.gameObject, Layers.WheelBody); // Отдельный слой WheelBody (пивоты/кузов остаются на Van).
                _wheelBodyColliders[i] = sc; // Запоминаем.
            }
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Player, false); // С пешим игроком шины сталкиваются.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Van, true); // Кузов/коллайдеры машины и её ходовой игнорируют шины.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.WheelBody, true); // Колёса не сталкиваются друг с другом.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Terrain, true); // Не цепляют рельеф (подвеска — на лучах, не на физике коллайдеров).
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Prop, true); // Не цепляют декор.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Step, true); // Не цепляют ступени/трап.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Interactable, true); // Интерактив салона.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Window, true); // Бронеокна/шторки.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Workbench, true); // Верстак.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Cockpit, true); // Кнопки приборной панели.
            Physics.IgnoreLayerCollision(Layers.WheelBody, Layers.Preview, true); // Служебная сцена предпросмотра.
            Physics.SyncTransforms(); // Сразу синхронизируем коллайдеры с пивотами колёс.
        }

        // Выдвижной трап сбоку у двери: неподвижный порожек на уровне пола + три независимые ступени (свои Transform и коллайдеры),
        // складывающиеся каскадом под порожком, и две телескопические боковые направляющие (3 секции каждая).
        void BuildStairs()
        {
            _stairsRoot = RuntimeKit.Empty("VanStairs", transform.parent).transform; // Отдельный корень ступеней (слой Step).
            // v1.42: у постоянного сетевого броневика (DontDestroyOnLoad) ступени тоже должны пережить перезапуск сцены.
            if (transform.parent == null && gameObject.scene.name == "DontDestroyOnLoad") UnityEngine.Object.DontDestroyOnLoad(_stairsRoot.gameObject);
            _stepColliders.Clear(); // Список коллайдеров: [0] порожек, [1] верхняя, [2] средняя, [3] нижняя ступень.
            Material stepMat = RuntimeKit.Lit("HxStepAlu", new Color(0.52f, 0.56f, 0.60f), 0.60f, 0.38f); // Холодный алюминий.
            Material gripMat = RuntimeKit.Lit("HxStepGrip", new Color(0.08f, 0.09f, 0.11f), 0.2f, 0.3f); // Тёмные противоскользящие полосы.
            Material noseMat = RuntimeKit.Lit("HxStepNose", new Color(0.96f, 0.72f, 0.16f), 0.15f, 0.35f, new Color(0.30f, 0.20f, 0.03f)); // Жёлтая спасательная кромка.
            const float stepZ = 1.0f; // Центр ступеней по Z — напротив двери.
            // Неподвижный порожек на уровне пола (верх 0.95): остаётся у двери всегда и задаёт «крышу» для сложенного каскада.
            _landingRoot = BuildStepSection("Landing", _stairsRoot, new Vector3(DoorLandingX, 0.925f, stepZ), 0.34f, 0.05f, 1.30f, stepMat, gripMat, noseMat, out Collider landingCol); // [0] коллайдер порожка (сдвинут вместе с расширенной дверью).
            _stepColliders.Add(landingCol); // [0] коллайдер порожка.
            // Три независимые ступени: разложенные позиции (верх 0.68 / 0.41 / 0.14) и сложенный каскад под порожком.
            string[] names = { "Step1", "Step2", "Step3" }; // Имена объектов: верхняя, средняя, нижняя.
            float[] widthsX = { 0.32f, 0.32f, 0.32f }; // Ширина ступеней по X (сохранена).
            float[] widthsZ = { 1.26f, 1.22f, 1.18f }; // Ширина ступеней по Z (сохранена).
            const float thickness = 0.045f; // Толщина ступеней.
            Vector3[] deployed = // Разложенное положение (центры пластин): шаг ~0.27 м вниз до грунта.
            {
                new Vector3(DoorLandingX + 0.34f, 0.68f - thickness * 0.5f, stepZ), // Верхняя ступень (верх 0.68).
                new Vector3(DoorLandingX + 0.68f, 0.41f - thickness * 0.5f, stepZ), // Средняя ступень (верх 0.41).
                new Vector3(DoorLandingX + 1.02f, 0.14f - thickness * 0.5f, stepZ)  // Нижняя ступень (верх 0.14).
            };
            Vector3[] folded = // Сложенный каскад под порожком: три отдельные пластины с зазором 1.5 см, чуть утоплены друг за другом.
            {
                new Vector3(DoorLandingX, 0.8625f, stepZ), // Верхняя — прямо под порожком (низ порожка 0.90, зазор 1.5 см).
                new Vector3(DoorLandingX - 0.02f, 0.8025f, stepZ), // Средняя — на 4 см ниже и на 2 см ближе к корпусу.
                new Vector3(DoorLandingX - 0.04f, 0.7425f, stepZ)  // Нижняя — ещё ниже и ближе к корпусу.
            };
            for (int i = 0; i < 3; i++) // Создаём три независимые ступени.
            {
                _stepDeployed[i] = deployed[i]; // Запоминаем разложенную позицию.
                _stepFolded[i] = folded[i]; // Запоминаем сложенную позицию.
                _stepT[i] = 0f; // Изначально сложены.
                _stepRoots[i] = BuildStepSection(names[i], _stairsRoot, folded[i], widthsX[i], thickness, widthsZ[i], stepMat, gripMat, noseMat, out Collider col); // Свой Transform + BoxCollider.
                _stepColliders.Add(col); // [1] Step1, [2] Step2, [3] Step3.
            }
            // Две телескопические боковые направляющие: по 3 вложенные секции, которые выдвигаются вместе со ступенями.
            float railLen = 0.56f; // Длина одной секции направляющей.
            for (int side = 0; side < 2; side++) // Левая и правая направляющие.
            {
                float z = side == 0 ? stepZ - 0.70f : stepZ + 0.70f; // По краям ступеней (вне их ширины, чтобы не пересекались в сложенном виде).
                for (int k = 0; k < 3; k++) // Три секции: наружная, средняя, внутренняя.
                {
                    int idx = side * 3 + k; // Индекс секции.
                    _railFolded[idx] = new Vector3(DoorLandingX - 0.06f + k * 0.02f, 0.868f - k * 0.04f, z); // Сложены стопкой под порожком.
                    float s = 0.27f + k * 0.46f; // Положение вдоль наклонной линии трапа (0.27 / 0.73 / 1.19 из 1.46 м).
                    _railDeployed[idx] = new Vector3(DoorLandingX - 0.11f + 0.84805f * s, 0.89f - 0.52992f * s, z); // Наклонная линия A→B (угол -32°, как у прежних направляющих).
                    Transform sec = RuntimeKit.Child($"Rail{side}_{k}", _stairsRoot, _railFolded[idx], Quaternion.identity); // Секция-контейнер.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Tube", sec, Vector3.zero, new Vector3(railLen, 0.045f, 0.045f), stepMat, Layers.Step, false, 0.4f); // Алюминиевая труба секции.
                    if (k == 2) RuntimeKit.Primitive(PrimitiveType.Cube, "Tip", sec, new Vector3(railLen * 0.5f - 0.03f, 0f, 0f), new Vector3(0.045f, 0.05f, 0.05f), noseMat, Layers.Step, false); // Жёлтый наконечник внутренней секции.
                    _railSections[idx] = sec; // Запоминаем секцию.
                }
            }
        }

        // Создаёт одну секцию ступени/порожка: пустой корень со своим BoxCollider, пластина, полосы и жёлтая кромка — как в прежнем виде.
        Transform BuildStepSection(string name, Transform parent, Vector3 localPosition, float widthX, float thickness, float widthZ,
            Material stepMat, Material gripMat, Material noseMat, out Collider collider)
        {
            Transform root = RuntimeKit.Child(name, parent, localPosition); // Собственный Transform секции.
            root.gameObject.layer = Layers.Step; // Слой ступеней.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Plate", root, Vector3.zero, new Vector3(widthX, thickness, widthZ), stepMat, Layers.Step, false, 0.35f); // Пластина ступени.
            float gripY = thickness * 0.5f + 0.008f; // Высота полос/кромки над верхней плоскостью пластины.
            for (int i = -1; i <= 1; i++) // Три противоскользящие полосы вдоль Z.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Grip" + (i + 1), root, new Vector3(i * 0.075f, gripY, 0f), new Vector3(0.028f, 0.012f, widthZ * 0.84f), gripMat, Layers.Step, false); // Полоса.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Nose", root, new Vector3(widthX * 0.5f - 0.025f, gripY, 0f), new Vector3(0.05f, 0.016f, widthZ), noseMat, Layers.Step, false); // Жёлтая кромка с внешней стороны.
            BoxCollider bc = root.gameObject.AddComponent<BoxCollider>(); // Свой отдельный коллайдер секции.
            bc.center = Vector3.zero; bc.size = new Vector3(widthX, thickness, widthZ); bc.isTrigger = false; // Точно по пластине.
            collider = bc; // Возвращаем коллайдер.
            return root; // Готово.
        }

        // Плавная кривая одной ступени в зависимости от общей фазы трапа (0..1): окно [start..end] со SmoothStep.
        static float StairWindow(float phase, int index)
        {
            float t = Mathf.InverseLerp(StairStarts[index], StairEnds[index], phase); // Локальный прогресс 0..1 в своём окне задержки.
            return Mathf.SmoothStep(0f, 1f, t); // Плавный механический ход с мягким началом и остановкой.
        }

        // Последовательная анимация трапа: при открытии Step1 → Step2 → Step3, при закрытии Step3 → Step2 → Step1.
        void UpdateStairsAnimation(float dt)
        {
            float target = SideDoorClosed ? 0f : 1f; // Куда движется трап: 0 — сложен, 1 — разложен.
            if (!Mathf.Approximately(_stairsPhase, target)) // Если ещё не в целевом положении.
            {
                float duration = target > _stairsPhase ? 0.95f : 0.85f; // Полное раскладывание 0.95 с, складывание 0.85 с.
                _stairsPhase = Mathf.MoveTowards(_stairsPhase, target, dt / duration); // Линейная общая фаза, ступени сглаживаются окнами.
            }
            float sum = 0f; // Сумма прогрессов для общей совместимой переменной _stepsExtend.
            for (int i = 0; i < 3; i++) // По трём ступеням.
            {
                _stepT[i] = StairWindow(_stairsPhase, i); // Своя плавная интерполяция каждой ступени.
                sum += _stepT[i]; // Копим.
            }
            _stepsExtend = sum / 3f; // 0 — все сложены, 1 — все разложены (используется тестами/совместимостью).
        }

        // Применяет текущее положение ступеней/направляющих и включает коллайдеры готовых секций; корень трапа всегда следует за фургоном.
        void SyncStairs()
        {
            if (_stairsRoot == null) return; // Нет трапа.
            _stairsRoot.SetPositionAndRotation(transform.position, transform.rotation); // Корень строго на фургоне (без монолитного сдвига внутрь).
            for (int i = 0; i < 3; i++) // Независимые ступени.
            {
                if (_stepRoots[i] == null) continue; // Нет ступени.
                _stepRoots[i].localPosition = Vector3.Lerp(_stepFolded[i], _stepDeployed[i], _stepT[i]); // Плавная интерполяция каждая по своей кривой.
            }
            Quaternion deployRot = Quaternion.Euler(0f, 0f, -32f); // Наклон направляющих в разложенном виде.
            for (int side = 0; side < 2; side++) // Телескопические направляющие.
            {
                for (int k = 0; k < 3; k++) // Три секции на сторону.
                {
                    Transform rail = _railSections[side * 3 + k]; // Секция.
                    if (rail == null) continue; // Нет секции.
                    float e = StairWindow(_stairsPhase, k); // Своя задержка: наружная → средняя → внутренняя.
                    rail.localPosition = Vector3.Lerp(_railFolded[side * 3 + k], _railDeployed[side * 3 + k], e); // Выезд по линии трапа.
                    rail.localRotation = Quaternion.Slerp(Quaternion.identity, deployRot, e); // Одновременно наклоняется вдоль трапа.
                }
            }
            // Коллайдеры: порожек и каждая ступень включаются, только когда эта секция уже разложилась (чтобы не стоять на полпути).
            SetStepCollider(0, _stepT[0] > 0.86f); // Порожек — вместе с верхней ступенью.
            SetStepCollider(1, _stepT[0] > 0.86f); // Верхняя ступень.
            SetStepCollider(2, _stepT[1] > 0.86f); // Средняя ступень.
            SetStepCollider(3, _stepT[2] > 0.86f); // Нижняя ступень.
        }

        // Включает/выключает коллайдер секции трапа по индексу (0 — порожек, 1..3 — ступени).
        void SetStepCollider(int index, bool on)
        {
            if (index < 0 || index >= _stepColliders.Count) return; // Нет такого коллайдера.
            Collider c = _stepColliders[index]; // Коллайдер.
            if (c != null && c.enabled != on) c.enabled = on; // Меняем только при необходимости.
        }

        // v0.52: применяет складную анимацию двери-гармошки. Верхняя створка вращается вокруг верхней петли у потолка наружу/вверх
        // на ~88° (защитный козырёк), нижняя на центральной петле складывается в обратную сторону на ~-170° относительно верхней
        // и уходит вместе с ней вверх «бутербродом» в верхнюю часть проёма. Закрытие плавно раскладывает обе створки в единую плоскость.
        void ApplySideDoorFold()
        {
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_doorOpen)); // Плавная кривая раскрытия/складывания.
            if (_upperDoorPanel != null) _upperDoorPanel.localRotation = Quaternion.Euler(0f, 0f, UpperDoorOpenAngle * k); // Верхняя створка: +88° вокруг Z (наружу +X и вверх).
            if (_lowerDoorPanel != null) _lowerDoorPanel.localRotation = Quaternion.Euler(0f, 0f, LowerDoorFoldAngle * k); // Нижняя: -170° относительно верхней (итог −82°, складывается к верхней).
            bool solid = _doorOpen < 0.8f; // Пока дверь не сложена — проём перекрыт; при полном открытии коллайдеры отключены (свободный проход).
            if (_upperDoorCollider != null) _upperDoorCollider.enabled = solid; // Верхняя половина.
            if (_lowerDoorCollider != null) _lowerDoorCollider.enabled = solid; // Нижняя половина.
        }

        // --- Дверь и ступени: снаружи открываются сами при подходе; изнутри — только по кнопке E; закрываются автоматически, ступени едут вместе с дверью ---
        void UpdateAutoDoor(float dt)
        {
            if (NetworkSyncActive && !NetworkIsServer) return; // v1.42: дверь/ступени ведёт серверная NetworkVariable<bool> DoorClosed.
            bool exteriorApproach = false; // Игрок снаружи подходит к ступеням.
            bool inside = false; // Игрок в салоне.
            if (!LaunchLocked && World != null && World.Player != null) // Не на взлёте и игрок есть.
            {
                PlayerRig pl = World.Player; // Игрок.
                Vector3 lp = transform.InverseTransformPoint(pl.transform.position); // Локальная позиция относительно фургона.
                bool inDoorZ = lp.z > 0.05f && lp.z < 1.95f; // Напротив дверного проёма.
                if (pl.Mode == PlayerMode.OnFoot) // Снаружи.
                    exteriorApproach = inDoorZ && lp.x > 1.05f && lp.x < 5.4f && lp.y > -3.2f && lp.y < 3.5f; // Подходит к ступеням/двери (допуск по высоте — грунт у дороги может быть ниже фургона).
                else if (pl.Mode == PlayerMode.InVan || pl.Mode == PlayerMode.Driving) // В салоне (включая водителя за рулём — v0.21: кнопка двери с приборки).
                    inside = true; // Запоминаем.
            }
            // v1.42: на сервере учитываем и удалённых игроков (их прокси), чтобы дверь автоматически открывалась перед клиентами.
            if (NetworkSyncActive && CoopNetwork.Manager != null)
            {
                NetworkManager mgr = CoopNetwork.Manager; // Сетевой менеджер.
                System.Collections.Generic.IEnumerable<CoopPlayerNetwork> proxies = CoopNetwork.AllProxies; // Прокси игроков на хосте.
                if (proxies != null)
                {
                    foreach (CoopPlayerNetwork p in proxies)
                    {
                        if (p == null || p.OwnerClientId == mgr.LocalClientId) continue; // Свой локальный игрок уже учтён.
                        if (p.RemoteInVanSpace) { inside = true; continue; } // Напарник в салоне/за рулём.
                        if (!p.HasRemoteState) continue; // Ещё нет позиции.
                        Vector3 lp = transform.InverseTransformPoint(p.transform.position); // Локальная позиция прокси.
                        if (lp.z > 0.05f && lp.z < 1.95f && lp.x > 1.05f && lp.x < 5.4f && lp.y > -3.2f && lp.y < 3.5f) exteriorApproach = true; // Клиент подходит к двери снаружи.
                    }
                }
            }
            // v0.76: ручное E снаружи — короткое удержание открытой (пока подходим) и запрет авто-открытия после ручного закрытия.
            if (_outsideOpenHold > 0f) _outsideOpenHold = Mathf.Max(0f, _outsideOpenHold - dt); // Тикает удержание открытой двери снаружи.
            if (inside) { _outsideOpenHold = 0f; _holdClosedOutside = false; } // Внутри авто-логика снаружи не действует.
            else if (_holdClosedOutside && !exteriorApproach) _holdClosedOutside = false; // Игрок отошёл — снимаем запрет ручного закрытия.
            bool manualOpenHold = _outsideOpenHold > 0f; // Дверь открыта по E снаружи и ещё держится открытой.
            bool forceClosedByPlayer = _holdClosedOutside && exteriorApproach; // Игрок закрыл дверь по E, стоя у входа — авто не спорит с ним.
            // Снаружи дверь открывается автоматически; из салона — только если её открыли кнопкой (_manualDoorOpen); E снаружи — по ручному флагу/удержанию.
            bool wantOpen = !forceClosedByPlayer && (exteriorApproach || (inside && _manualDoorOpen) || manualOpenHold);
            if (wantOpen) // Нужно открыть.
            {
                _doorHold = 0f; // Сбрасываем таймер закрытия.
                if (SideDoorClosed) { if (NetworkSyncActive) NetSync.ServerSetDoorClosed(false); else SideDoorClosed = false; } // Открываем (ступени поедут вместе с дверью).
            }
            else if (!SideDoorClosed) // Открыта, но больше не нужна.
            {
                _doorHold += dt; // Копим время.
                if (_doorHold >= 0.65f) { _manualDoorOpen = false; _doorHold = 0f; if (NetworkSyncActive) NetSync.ServerSetDoorClosed(true); else SideDoorClosed = true; } // Закрываем и сбрасываем ручной режим.
            }
            else _doorHold = 0f; // Дверь закрыта — таймер не нужен.
        }

        // v0.76/v1.42: E-взаимодействие с нижней панелью/ручкой двери снаружи. В коопе — ServerRpc → NetworkVariable<bool> DoorClosed.
        public void ToggleDoorFromOutside()
        {
            if (NetworkSyncActive && !NetSync.IsServerSide) // v1.73: мгновенная локальная анимация двери/трапа до подтверждения сервера.
            {
                if (SideDoorClosed) { SideDoorClosed = false; _manualDoorOpen = false; _outsideOpenHold = 2.5f; _holdClosedOutside = false; _doorHold = 0f; } // Открываем локально.
                else { SideDoorClosed = true; _manualDoorOpen = false; _outsideOpenHold = 0f; _holdClosedOutside = true; _doorHold = 0f; } // Закрываем локально.
                UpdateCockpitButtonVisuals(); // LED кнопки двери сразу.
                NetSync.RequestToggleDoorServerRpc(false); return; // Клиент просит сервер.
            }
            if (SideDoorClosed) // Открываем.
            {
                if (NetworkSyncActive) NetSync.ServerSetDoorClosed(false); else SideDoorClosed = false; // Дверь открыта у всех.
                _manualDoorOpen = false; _outsideOpenHold = 2.5f; _holdClosedOutside = false; _doorHold = 0f; // Держим открытой, пока игрок подходит.
            }
            else // Закрываем.
            {
                if (NetworkSyncActive) NetSync.ServerSetDoorClosed(true); else SideDoorClosed = true; // Дверь закрыта у всех.
                _manualDoorOpen = false; _outsideOpenHold = 0f; _holdClosedOutside = true; _doorHold = 0f; // Запрещаем авто-открытие, пока игрок стоит у двери.
            }
        }

        // Кнопка двери из салона: открыть (и выдвинуть ступени) или закрыть (и убрать ступени). В коопе — через сервер.
        public void ToggleDoorFromInside()
        {
            if (NetworkSyncActive && !NetSync.IsServerSide) // v1.73: мгновенная локальная анимация двери/трапа до подтверждения сервера.
            {
                _manualDoorOpen = !_manualDoorOpen; SideDoorClosed = !_manualDoorOpen; _doorHold = 0f; UpdateCockpitButtonVisuals(); // Локальное предсказание.
                NetSync.RequestToggleDoorServerRpc(true); return; // Клиент просит сервер.
            }
            _manualDoorOpen = !_manualDoorOpen; // Переключаем ручной режим.
            if (NetworkSyncActive) NetSync.ServerSetDoorClosed(!_manualDoorOpen); else SideDoorClosed = !_manualDoorOpen; // Открыта, если ручной режим включён.
            _doorHold = 0f; // Сброс таймера.
        }

        // Можно ли сейчас физически войти/выйти: дверь открыта и ступени уже выдвинуты.
        public bool DoorOpenForEntry => !SideDoorClosed && _doorOpen > 0.55f && _stepT[0] > 0.94f && _stepT[1] > 0.94f && _stepT[2] > 0.94f; // Готовность прохода: дверь открыта и все три ступени разложены.

        // Совместимость с сохранением/загрузкой и телепортом: принудительно задать состояние двери.
        public bool TrySetSideDoor(bool closed)
        {
            if (NetworkSyncActive && !NetSync.IsServerSide) return true; // v1.42: клиент получает состояние двери из NetworkVariable<bool>.
            if (NetworkSyncActive) NetSync.ServerSetDoorClosed(closed); else SideDoorClosed = closed; // Желаемое состояние двери.
            _manualDoorOpen = !closed; // Открытую дверь считаем открытой вручную (закроется, когда игрок уйдёт или сядет за руль).
            _doorHold = 0f; _outsideOpenHold = 0f; _holdClosedOutside = false; // v0.76: сброс ручных таймеров снаружи.
            return true; // Успех.
        }

        // Строит плоский экран зеркала в плоскости XY, обращённый к водителю (-Z), с ГОРИЗОНТАЛЬНО РАЗВЁРНУТЫМИ UV.
        // Камера зеркала смотрит назад, и без разворота UV картинка в зеркале была бы зеркальной по горизонтали (левое/правое наоборот).
        static Mesh BuildMirrorQuadMesh(float width, float height)
        {
            float hw = width * 0.5f, hh = height * 0.5f; // Половины ширины и высоты.
            Mesh mesh = new Mesh { name = "MirrorQuadFlipped" }; // Новый меш.
            mesh.vertices = new[] { new Vector3(-hw, -hh, 0f), new Vector3(hw, -hh, 0f), new Vector3(-hw, hh, 0f), new Vector3(hw, hh, 0f) }; // Четыре угла (низ-лево, низ-право, верх-лево, верх-право).
            mesh.uv = new[] { new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) }; // UV по X развёрнуты: левый край экрана берёт правый край текстуры.
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back }; // Нормаль к водителю (-Z).
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 }; // Два треугольника (лицевая сторона видна из кабины).
            mesh.RecalculateBounds(); // Границы.
            return mesh; // Готово.
        }

        // Зеркала заднего вида: три камеры смотрят назад и рисуют в RenderTexture на экранах; экраны с развёрнутыми UV дают правильную (не зеркальную) картину.
        // v0.37: подключает детализированную внешнюю модель (FBX Blender) к существующим узлам броневика: кузов, 4 колеса, дверь,
        // 3 секции лестницы, 6 боковых бронешторок. Сохраняет Rigidbody, коллайдеры, триггеры, дверь/ступени, шторки, подвеску и сеть.
        void BindExteriorModel()
        {
            Exterior = LunarRoverExteriorBinder.Bind(this, _visual, _wheels, _sideDoor, _stepRoots, _armorWindows); // Привязка (при отсутствии модели — безопасный откат к примитивам).
        }

        // v0.44: подключает стилизованные модули салона из FBX, сохраняя коллайдеры/интерактив и свободный проход по центру.
        void BindInteriorModules()
        {
            InteriorModules = LunarInteriorBinder.Bind(this, _visual); // Безопасный откат, если префабы не собраны.
        }

        // v0.43: подключает стилизованную ретро-кабину (торпеда, приборная/центральная консоль, ЭЛТ-корпус, руль) из FBX.
        void BindCockpitModel()
        {
            Transform monitor = _radarScreen != null ? _radarScreen.MonitorRoot : null; // Корень существующего ретро-монитора (Screen/CompassArrow/кнопка питания).
            Cockpit = LunarCockpitBinder.Bind(this, _visual, _dashboardRoot, _centerConsoleRoot, _steeringWheel, monitor); // Безопасный откат при отсутствии prefab.
        }

        // ——— v0.87: потолочная панель бронешторок (10 кнопок: 6 боковых, лобовое, дверь, «Задраить все», «Открыть все») ———
        // Модель OverheadShutterPanel — сгруппированные по материалам меши, поэтому интерактивные кнопки, коллайдеры, LED и подписи
        // создаются поверх неё в её локальных осях. Коллайдеры — только у самих кнопок (слой Cockpit, вынесены вперёд над панелью),
        // сплошного коллайдера корпуса нет: прицел из кресел и пешком всегда цепляет конкретную кнопку.
        void BuildOverheadShutterControls()
        {
            Transform panel = OverheadShutterRoot; // Установленный экземпляр OverheadShutterPanel (дочерний Visual).
            if (panel == null || panel.Find("OverheadShutterButtons") != null) return; // Панели нет или кнопки уже построены.
            Transform root = RuntimeKit.Child("OverheadShutterButtons", panel, Vector3.zero); // Контейнер кнопок в локальных осях панели.
            Material keyPlate = RuntimeKit.Lit("CockpitKeyCap", new Color(0.032f, 0.036f, 0.045f), 0.15f, 0.58f); // Тёмный колпачок-табло под цифру (в тон CockpitKeyCap модели).
            Material masterOpenMat = RuntimeKit.Lit("CockpitAmberGlow", new Color(1.0f, 0.62f, 0.22f), 0f, 0.35f, new Color(1.9f, 0.95f, 0.28f)); // Янтарная мастер-кнопка «Открыть все».
            Material masterCloseMat = RuntimeKit.Lit("CockpitRedGlow", new Color(1.0f, 0.12f, 0.07f), 0f, 0.30f, new Color(1.9f, 0.12f, 0.06f)); // Красная мастер-кнопка «Задраить все».
            Material ledGreen = RuntimeKit.Lit("CockpitGreenGlow", new Color(0.20f, 0.95f, 0.45f), 0f, 0.30f, new Color(0.16f, 1.55f, 0.50f)); // Зелёный LED (шторка открыта / всё открыто / всё закрыто).
            Material ledRed = RuntimeKit.Lit("CockpitRedGlow", new Color(1.0f, 0.12f, 0.07f), 0f, 0.30f, new Color(1.9f, 0.12f, 0.06f)); // Красный LED (шторка закрыта / не все).
            float keyZ = -0.0905f; // Плоскость лицевых колпачков клавиш модели (чуть впереди иконок, чтобы новые табло их перекрыли).
            Vector3[] keyPositions =
            {
                new Vector3(-0.795f, 0.052f, keyZ), new Vector3(-0.675f, 0.052f, keyZ), // левый блок: верхний ряд — окна 1, 2
                new Vector3(-0.795f, -0.050f, keyZ), new Vector3(-0.675f, -0.050f, keyZ), // левый блок: нижний ряд — окна 3, 4
                new Vector3(0.675f, 0.052f, keyZ), new Vector3(0.795f, 0.052f, keyZ), // правый блок: верхний ряд — окна 5, 6
                new Vector3(0.675f, -0.050f, keyZ), new Vector3(0.795f, -0.050f, keyZ) // правый блок: нижний ряд — лобовое, дверь
            };
            CockpitButtonId[] windowIds = { CockpitButtonId.ArmorWindow1, CockpitButtonId.ArmorWindow2, CockpitButtonId.ArmorWindow3, CockpitButtonId.ArmorWindow4, CockpitButtonId.ArmorWindow5, CockpitButtonId.ArmorWindow6 };
            for (int i = 0; i < windowIds.Length; i++) // Шесть индивидуальных боковых бронешторок с цифрами 1..6.
            {
                AddOverheadShutterButton(root, windowIds[i], (i + 1).ToString(), $"[ЛКМ] Бронешторка {i + 1} — открыть/закрыть", keyPositions[i], new Vector2(0.094f, 0.086f),
                    keyPlate, null, ledGreen, ledRed, 0.0062f, new Vector3(0f, 0f, -0.0055f), new Vector3(0.028f, -0.022f, -0.0045f), false);
            }
            AddOverheadShutterButton(root, CockpitButtonId.FrontShutter, "ЛОБ", "[ЛКМ] Лобовые бронешторки — открыть/закрыть", keyPositions[6], new Vector2(0.094f, 0.086f),
                keyPlate, null, ledGreen, ledRed, 0.0050f, new Vector3(0f, 0f, -0.0055f), new Vector3(0.028f, -0.022f, -0.0045f), false);
            AddOverheadShutterButton(root, CockpitButtonId.DoorShutter, "ДВЕРЬ", "[ЛКМ] Бронешторка входной двери — открыть/закрыть", keyPositions[7], new Vector2(0.094f, 0.086f),
                keyPlate, null, ledGreen, ledRed, 0.0038f, new Vector3(0f, 0f, -0.0055f), new Vector3(0.028f, -0.022f, -0.0045f), false);
            // Две мастер-кнопки в защитных скобах по краям панели: слева янтарная «Открыть все», справа красная «Задраить все».
            AddOverheadShutterButton(root, CockpitButtonId.OpenAllShutters, "ОТКРЫТЬ ВСЕ", "[ЛКМ] Открыть все бронешторки", new Vector3(-0.918f, -0.004f, -0.095f), new Vector2(0.120f, 0.190f),
                keyPlate, masterOpenMat, ledGreen, ledRed, 0.0040f, new Vector3(0f, -0.123f, -0.0045f), new Vector3(0f, 0.100f, -0.004f), true);
            AddOverheadShutterButton(root, CockpitButtonId.EmergencySeal, "ЗАДРАИТЬ ВСЕ", "[ЛКМ] Аварийная герметизация — задраить все бронешторки", new Vector3(0.918f, -0.004f, -0.095f), new Vector2(0.120f, 0.190f),
                keyPlate, masterCloseMat, ledGreen, ledRed, 0.0040f, new Vector3(0f, -0.123f, -0.0045f), new Vector3(0f, 0.100f, -0.004f), true);
            UpdateCockpitButtonVisuals(); // Начальные LED: все шторки закрыты — красные; гермозамок зелёный.
        }

        // Создаёт одну кнопку потолочной панели: корневой BoxCollider-триггер на слое Cockpit (вынесен вперёд), визуальный отклик, LED и TextMesh-подпись.
        CockpitInteractiveButton AddOverheadShutterButton(Transform parent, CockpitButtonId id, string label, string hint, Vector3 localPos, Vector2 size,
            Material keyPlateMat, Material masterMat, Material ledGreen, Material ledRed, float labelSize, Vector3 labelPos, Vector3 ledPos, bool master)
        {
            Transform root = RuntimeKit.Child("OverheadShutter_" + id, parent, localPos); // Корень кнопки в осях панели (лицо -Z).
            root.gameObject.layer = Layers.Cockpit; // Интерактивный слой кнопок.
            BoxCollider bc = root.gameObject.AddComponent<BoxCollider>(); // Собственный коллайдер кнопки (не корпуса панели).
            float depth = master ? 0.065f : 0.060f; // Глубина с выносом вперёд над панелью.
            bc.isTrigger = true; bc.center = new Vector3(0f, 0f, -0.030f); bc.size = new Vector3(size.x, size.y, depth); // Передняя грань на ~6–7 см впереди плоскости модели.
            Transform pressPart = null; // Подвижная часть для анимации нажатия.
            if (!master) // Плоское тёмное табло-колпачок с цифрой/названием, перекрывающее старую декоративную пиктограмму клавиши.
            {
                GameObject plate = RuntimeKit.Primitive(PrimitiveType.Cube, "KeyPlate", root, new Vector3(0f, 0f, -0.0015f), new Vector3(0.084f, 0.074f, 0.004f), keyPlateMat, Layers.Cockpit, false);
                Renderer pr = plate.GetComponent<Renderer>(); if (pr != null) pr.shadowCastingMode = ShadowCastingMode.Off; // Без тени.
                pressPart = plate.transform;
            }
            TextMesh labelMesh = AddCockpitLabel(root, "Label", label, labelPos, labelSize, new Color(0.96f, 0.92f, 0.78f, 1f)); // Чёткая подпись «1..6», «ЛОБ», «ДВЕРЬ», мастер-кнопки.
            if (master) pressPart = labelMesh.transform; // У мастер-кнопок родной светящийся купол остаётся на месте; подпись слегка утапливается при нажатии.
            GameObject ledGo = RuntimeKit.Primitive(PrimitiveType.Sphere, "Led", root, ledPos, new Vector3(0.013f, 0.013f, 0.009f), ledRed, Layers.Cockpit, false); // Статусный LED (красный/зелёный).
            Renderer ledR = ledGo.GetComponent<Renderer>(); if (ledR != null) ledR.shadowCastingMode = ShadowCastingMode.Off;
            CockpitInteractiveButton b = root.gameObject.AddComponent<CockpitInteractiveButton>(); // Универсальный компонент кнопки.
            b.Configure(this, id, CockpitButtonMode.PushButton, hint, label.Replace("\n", " "), pressPart, new Vector3(0f, 0f, master ? 0.003f : 0.002f), ledR, ledGreen, ledRed); // Настройка.
            RuntimeKit.SetLayer(root.gameObject, Layers.Cockpit); // Вся кнопка (табло/подпись/LED) на интерактивном слое Cockpit.
            _overheadShutterButtons.Add(b); _cockpitButtons.Add(b); // В общие списки (поиск по ID и сеть).
            return b;
        }

        void BuildMirrors()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); // Unlit для экранов.
            if (unlit == null) unlit = Shader.Find("Sprites/Default"); // Запасной.
            Vector3[] camPos = { new Vector3(0f, 3.05f, -4.35f), new Vector3(-1.95f, 2.4f, -4.45f), new Vector3(1.95f, 2.4f, -4.45f) }; // Задняя, левая, правая.
            Vector3[] camEuler = { new Vector3(8f, 180f, 0f), new Vector3(8f, 202f, 0f), new Vector3(8f, 158f, 0f) }; // Назад.
            // Экраны стоят ровно на передних (обращённых к водителю) плоскостях корпусов зеркал.
            Vector3[] screenPos = { new Vector3(0f, 3.00f, 3.364f), new Vector3(-1.82f, 2.62f, 3.399f), new Vector3(1.82f, 2.62f, 3.399f) }; // Экраны крупных зеркал перед передними гранями корпусов.
            Vector2[] screenSize = { new Vector2(0.56f, 0.14f), new Vector2(0.42f, 0.24f), new Vector2(0.42f, 0.24f) }; // Ширина и высота экранов.
            // v0.49: салонное зеркало заменено ретро-монитором камеры заднего вида (BuildRearViewMonitor заполняет слот 0:
            // _mirrorCameras[0]/_mirrorTextures[0]/_mirrorScreenMeshes[0]/_mirrorScreenMats[0]). Здесь создаются только 2 боковых зеркала (1 и 2).
            for (int i = 1; i < 3; i++) // Два боковых зеркала.
            {
                RenderTexture rt = new RenderTexture(256, 144, 16, RenderTextureFormat.Default); // Текстура.
                rt.name = $"MirrorRT{i}"; rt.wrapMode = TextureWrapMode.Clamp; rt.Create(); // Параметры.
                _mirrorTextures[i] = rt; // Запоминаем.
                GameObject camGo = new GameObject($"MirrorCamera{i}"); // Камера.
                camGo.transform.SetParent(transform, false); // Внутри фургона.
                camGo.transform.localPosition = camPos[i]; // Позиция.
                camGo.transform.localEulerAngles = camEuler[i]; // Направление.
                Camera cam = camGo.AddComponent<Camera>(); // Камера.
                cam.targetTexture = rt; // В текстуру.
                cam.cullingMask &= ~(1 << Layers.Preview); // Служебную сцену предпросмотра не рисуем.
                cam.fieldOfView = i == 0 ? 62f : 70f; // Обзор.
                cam.nearClipPlane = 0.1f; cam.farClipPlane = 9000f; // Плоскости.
                cam.depth = -5; // Не влияет на основной рендер.
                cam.useOcclusionCulling = true; // Зеркала тоже используют Occlusion Culling.
                cam.enabled = false; // Только при виде из кабины.
                _mirrorCameras[i] = cam; // Запоминаем.
                Material mat = new Material(unlit) { name = $"MirrorScreen{i}" }; // Материал экрана.
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", rt); // URP Unlit.
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", rt); // Запасное.
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white); // Белый.
                Mesh mesh = BuildMirrorQuadMesh(screenSize[i].x, screenSize[i].y); // Меш с развёрнутыми по X UV.
                _mirrorScreenMeshes[i] = mesh; // Запоминаем для тестов.
                _mirrorScreenMats[i] = mat; // Запоминаем материал.
                GameObject screen = RuntimeKit.MeshObject($"MirrorScreen{i}", transform, mesh, mat, Layers.Van, false); // Экран-плоскость.
                screen.transform.localPosition = screenPos[i]; // Позиция на корпусе зеркала.
                screen.transform.localRotation = Quaternion.identity; // Плоскость XY, нормаль -Z (к водителю).
                Renderer sr = screen.GetComponent<Renderer>(); // Рендерер.
                if (sr != null) { sr.shadowCastingMode = ShadowCastingMode.Off; sr.receiveShadows = false; } // Экран не отбрасывает и не принимает тени.
            }
        }

        // v0.49: компактный ретро-монитор камеры заднего вида в правом верхнем углу кабины над торпедой (рядом с козырьком крыши).
        // Заменяет бесполезное салонное зеркало (глухой задний отсек без окна). Вспомогательная камера закреплена на корме
        // (взгляд назад с наклоном вниз ~48°, широкий угол): видны дорога, сцепка и напарники позади; изображение через RenderTexture
        // 256×144 (Point, 20 FPS) выводится на экранчик. Работает только при заряде VehiclePowerSystem (как монитор радара).
        void BuildRearViewMonitor()
        {
            Vector3 monitorPos = new Vector3(1.06f, 2.66f, 2.68f); // Справа у стойки A над торпедой (внутри стекла), не пересекается с потолочной панелью по центру крыши.
            Vector3 driverEye = DriverEyeAnchorLocalPosition; // v1.28: глаза водителя (позиция CockpitCamera/DriverEyeAnchor).
            Quaternion monitorRot = Quaternion.LookRotation((monitorPos - driverEye).normalized, Vector3.up); // Экран (нормаль -Z) развёрнут к водителю.
            Transform monitor = RuntimeKit.Child("CabinRearMonitor", _visual, monitorPos, monitorRot); // Корень монитора в кабине (имя не совпадает с LegacyPrefixes).
            Material caseMat = RuntimeKit.Lit("RearMonCase", new Color(0.11f, 0.13f, 0.16f), 0.45f, 0.30f); // Металлический корпус.
            Material bezel = RuntimeKit.Lit("RearMonBezel", new Color(0.045f, 0.055f, 0.075f), 0.35f, 0.28f); // Тёмный безель.
            Material accent = RuntimeKit.Lit("RearMonAccent", new Color(0.90f, 0.42f, 0.10f), 0.15f, 0.40f); // Янтарно-оранжевая ретро-полоса.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Case", monitor, new Vector3(0f, 0f, 0.028f), new Vector3(0.30f, 0.20f, 0.075f), caseMat, Layers.Van, false, 0.30f); // Компактный корпус.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Bezel", monitor, new Vector3(0f, 0.008f, -0.020f), new Vector3(0.29f, 0.185f, 0.022f), bezel, Layers.Van, false, 0.28f); // Лицевой безель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ScreenRecess", monitor, new Vector3(0f, 0.008f, -0.031f), new Vector3(0.252f, 0.148f, 0.010f), bezel, Layers.Van, false, 0.2f); // Углубление под экран.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Hood", monitor, new Vector3(0f, 0.104f, -0.040f), new Vector3(0.26f, 0.018f, 0.08f), bezel, Layers.Van, false, 0.28f); // Козырёк от бликов.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BracketTop", monitor, new Vector3(0f, 0.145f, 0.020f), new Vector3(0.05f, 0.12f, 0.05f), caseMat, Layers.Van, false, 0.3f); // Кронштейн к козырьку крыши.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BracketSide", monitor, new Vector3(0.158f, 0.03f, 0.020f), new Vector3(0.03f, 0.07f, 0.06f), caseMat, Layers.Van, false, 0.3f); // Боковой кронштейн к стойке.
            RuntimeKit.Primitive(PrimitiveType.Cube, "AccentStripe", monitor, new Vector3(0f, -0.080f, -0.034f), new Vector3(0.20f, 0.012f, 0.010f), accent, Layers.Van, false); // Ретро-полоса на подбородке.
            // Экран-плоскость 16:9 с развёрнутыми по X UV (картинка зеркальная, как в зеркале заднего вида) — нормаль -Z к водителю.
            Mesh screenMesh = BuildMirrorQuadMesh(0.24f, 0.135f); // Меш экрана.
            GameObject quad = RuntimeKit.MeshObject("Screen", monitor, screenMesh, caseMat, Layers.Van, false); // Плоскость экрана.
            quad.transform.localPosition = new Vector3(0f, 0.008f, -0.0375f); // Перед углублением, лицом к водителю.
            Renderer quadR = quad.GetComponent<Renderer>(); if (quadR != null) { quadR.shadowCastingMode = ShadowCastingMode.Off; quadR.receiveShadows = false; } // Без теней.
            TextMesh statusLabel = AddCockpitLabel(monitor, "RearViewStatus", "ЗАДНИЙ ВИД", new Vector3(0f, 0.087f, -0.040f), 0.0032f, new Color(0.52f, 0.92f, 1f, 1f)); // Подпись состояния.
            // --- RenderTexture 256×144 (Point — пиксельный ретро-монитор) и материал экрана ---
            RenderTexture rt = new RenderTexture(RearViewMonitor.TextureWidth, RearViewMonitor.TextureHeight, 16, RenderTextureFormat.ARGB32); // Текстура камеры.
            rt.name = "RearViewRT"; rt.filterMode = FilterMode.Point; rt.wrapMode = TextureWrapMode.Clamp; rt.useMipMap = false; rt.autoGenerateMips = false; rt.antiAliasing = 1; rt.Create(); // Параметры.
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); if (unlit == null) unlit = Shader.Find("Sprites/Default"); // Unlit для экрана.
            Material mat = new Material(unlit) { name = "RearViewScreenMat" }; // Материал экрана.
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", rt); // URP Unlit.
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", rt); // Запасное.
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white); // Белый.
            if (quadR != null) quadR.sharedMaterial = mat; // Назначаем экрану.
            // --- Вспомогательная камера на корме: назад с наклоном вниз ~48°, широкий угол (дорога, сцепка и напарники сзади) ---
            GameObject camGo = new GameObject("RearViewCamera"); // Объект камеры.
            camGo.transform.SetParent(transform, false); // Дочерняя корпусу (едет вместе с броневиком), вне визуала/кузова.
            camGo.transform.localPosition = new Vector3(0f, 2.86f, -4.32f); // На корме, у верхнего кожуха камеры FBX (y≈2.93), позади задней двери.
            camGo.transform.localRotation = Quaternion.Euler(38f, 180f, 0f); // Взгляд назад (−Z) с наклоном вниз 38°.
            camGo.layer = 0; // Служебный слой.
            Camera cam = camGo.AddComponent<Camera>(); // Камера.
            cam.enabled = false; // Рендерим вручную с частотой 20 FPS (Camera.Render) — без автопоказа каждый кадр.
            cam.targetTexture = rt; // В текстуру монитора.
            cam.fieldOfView = 92f; cam.nearClipPlane = 0.08f; cam.farClipPlane = 120f; // Широкий угол: видны дорога, сцепка и бегущие сзади напарники.
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.025f, 0.032f, 0.05f, 1f); // Тёмный фон.
            cam.depth = -5; cam.allowHDR = false; cam.allowMSAA = false; cam.useOcclusionCulling = false; // Дешёвый рендер.
            cam.cullingMask = ~(1 << Layers.Preview); // Всё, кроме служебной сцены предпросмотра (видны рельеф, декор, напарники, сцепка).
            // --- Компонент монитора: питание VehiclePowerSystem, RT, 20 FPS ---
            RearViewMonitor rv = monitor.gameObject.AddComponent<RearViewMonitor>(); // Компонент.
            rv.Setup(this, monitor, quad.transform, quadR, rt, cam, mat, statusLabel); // Инициализация.
            _rearViewMonitor = rv; // Запоминаем.
            _mirrorCameras[0] = cam; _mirrorTextures[0] = rt; _mirrorScreenMeshes[0] = screenMesh; _mirrorScreenMats[0] = mat; // Совместимость со старыми тестами зеркал (слот 0 — задний обзор).
            // Небольшой защитный корпус камеры на корме (визуал, не начинается с LegacyPrefixes).
            RuntimeKit.Primitive(PrimitiveType.Cube, "BackupCameraPod", _visual, new Vector3(0f, 2.35f, -4.20f), new Vector3(0.16f, 0.12f, 0.10f), caseMat, Layers.Van, false, 0.3f); // Кожух камеры.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "BackupCameraLens", _visual, new Vector3(0f, 2.35f, -4.255f), new Vector3(0.07f, 0.07f, 0.05f), bezel, Layers.Van, false); // Объектив.
        }

        // Радио: источник звука (группа Music) и два реальных CC0-трека из AudioLibrary.
        void BuildRadio()
        {
            _radioSource = gameObject.AddComponent<AudioSource>(); // Источник.
            _radioSource.spatialBlend = 0.25f; // Слегка объёмный.
            _radioSource.loop = true; // Зациклено.
            _radioSource.playOnAwake = false; // Не играть сразу.
            _radioSource.volume = 0f; // Тихо.
            AudioManager.Route(_radioSource, AudioChannel.Music); // Радио/эмбиент — группа Music (ползунок «Музыка / радио»).
            _radioClips[0] = Sfx.GetRadioClip(0); // Тишина FM — CC0-трек из AudioLibrary (Assets/Audio/Music/radio_tishina.ogg).
            _radioClips[1] = Sfx.GetRadioClip(1); // Волна 666 — CC0-трек из AudioLibrary (Assets/Audio/Music/radio_wave666.ogg).
        }

        // Создаёт 3D-источники звука броневика (группа SFX): двигатель, подвеска, сервопривод трапа.
        void BuildVehicleAudio()
        {
            // v1.04: полностью удаляем любые устаревшие/дублирующие источники старого двигателя (например, из старых префабов/сцен) —
            // в броневике остаётся единственный источник EngineAudio с новым треком EngineLoop (Assets/Audio/Vehicle/EngineLoop/sound_machine_loop.wav).
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform oldEngine = transform.GetChild(i); if (oldEngine == null) continue;
                string on = oldEngine.name;
                if (on == "EngineAudio" || on == "SuspensionAudio" || on == "TireFrictionAudio" || on == "WheelAudio" || on == "TireAudio" || on == "SkidAudio" || on == "GravelAudio" || on == "RubberAudio" || on == "RoverAudioController")
                {
                    if (Application.isPlaying) Destroy(oldEngine.gameObject); else DestroyImmediate(oldEngine.gameObject); // v1.70: удаляем старые/дублирующие источники (двигатель пересоздаётся ниже; звук трения/скольжения колёс удалён навсегда).
                }
            }
            _engineClip = Sfx.GetOne(SfxId.EngineLoop); _stairsClip = Sfx.GetOne(SfxId.StairsServo); // Реальные клипы из AudioLibrary (EngineLoop → sound_machine_loop.wav).
            _engineSource = MakeVehicleLoop("EngineAudio", new Vector3(0f, 0.8f, 2.2f), _engineClip, 4f, 50f); // v0.99/v1.04: единственный двигатель под капотом (передняя часть), 3D (spatialBlend = 1.0), loop = true (бесшовный Crossfade Loop).
            _engineSource.spatialBlend = 1f; _engineSource.loop = true; _engineSource.pitch = EngineIdlePitch; _engineSource.volume = 0f; // 3D, бесконечная петля, старт с холостых оборотов (громкость 0 до запуска).
            _engineLowPass = _engineSource.gameObject.AddComponent<AudioLowPassFilter>(); // v0.99: шумоизоляция салона — срез высоких частот на источнике двигателя.
            _engineLowPass.cutoffFrequency = EngineOpenCutoffHz; _engineLowPass.lowpassResonanceQ = 1.0f; _engineLowPass.enabled = false; // Снаружи фильтр полностью открыт (22000 Гц), выключен до входа в салон.
            _enginePitch = EngineIdlePitch; _engineVolume = 0f; _engineVolMult = 1f; _engineCutoff = EngineOpenCutoffHz; // Начальное состояние.
            if (_engineSource != null && _engineClip != null && !_engineSource.isPlaying) _engineSource.Play(); // Бесшовная петля работает всегда; слышимость задаёт громкость.
            GameObject stairsGo = new GameObject("StairsAudio"); // Источник сервопривода трапа.
            stairsGo.transform.SetParent(transform, false); // Дочерний корпусу (едет вместе с фургоном).
            stairsGo.transform.localPosition = new Vector3(1.45f, 1.45f, 1.0f); // У двери/трапа.
            _stairsSource = stairsGo.AddComponent<AudioSource>(); // Источник.
            _stairsSource.playOnAwake = false; _stairsSource.loop = false; _stairsSource.spatialBlend = 1f; _stairsSource.rolloffMode = AudioRolloffMode.Logarithmic; _stairsSource.minDistance = 1.5f; _stairsSource.maxDistance = 26f; _stairsSource.dopplerLevel = 0f; // 3D.
            _stairsSource.clip = _stairsClip; _stairsSource.volume = 0.55f; // Клип и громкость.
            AudioManager.Route(_stairsSource, AudioChannel.Sfx); // Группа SFX.
            _prevStepsExtend = _stepsExtend; _stairsWasMoving = false; // Начальное состояние ступеней.
            // v0.21: громкий индустриальный гудок (3D, слышен друзьям в коопе; группа SFX).
            _hornClip = Sfx.GetOne(SfxId.Horn); // Реальный CC0-клип (Assets/Audio/Vehicle/horn.wav).
            GameObject hornGo = new GameObject("HornAudio"); // Источник гудка.
            hornGo.transform.SetParent(transform, false); // Дочерний корпусу.
            hornGo.transform.localPosition = new Vector3(0f, 2.10f, 3.55f); // Передняя часть кабины.
            _hornSource = hornGo.AddComponent<AudioSource>(); // Компонент.
            _hornSource.playOnAwake = false; _hornSource.loop = false; _hornSource.spatialBlend = 1f; // Полностью 3D.
            _hornSource.rolloffMode = AudioRolloffMode.Logarithmic; _hornSource.minDistance = 4f; _hornSource.maxDistance = 60f; _hornSource.dopplerLevel = 0f; // Слышно далеко вокруг броневика.
            _hornSource.clip = _hornClip; _hornSource.volume = 0.95f; _hornSource.pitch = 0.62f; // Низкий громкий индустриальный тон.
            AudioManager.Route(_hornSource, AudioChannel.Sfx); // Группа SFX микшера MainAudioMixer.
            // v1.10: механическая трещотка ручника (3D у рычага, группа SFX).
            _handbrakeClip = Sfx.GetOne(SfxId.HandbrakeRatchet); // Клип трещотки (Assets/Audio/Vehicle/handbrake_ratchet.wav).
            GameObject hbGo = new GameObject("HandbrakeAudio"); // Источник трещотки.
            hbGo.transform.SetParent(transform, false); // Дочерний корпусу.
            hbGo.transform.localPosition = new Vector3(-0.25f, 1.15f, 1.95f); // У ручного тормоза между креслами.
            _handbrakeSource = hbGo.AddComponent<AudioSource>(); // Компонент.
            _handbrakeSource.playOnAwake = false; _handbrakeSource.loop = false; _handbrakeSource.spatialBlend = 1f; _handbrakeSource.rolloffMode = AudioRolloffMode.Logarithmic; _handbrakeSource.minDistance = 1.8f; _handbrakeSource.maxDistance = 32f; _handbrakeSource.dopplerLevel = 0f; // 3D.
            _handbrakeSource.clip = _handbrakeClip; _handbrakeSource.volume = 0.85f; // Громкость (масштабируется PlayOneShot).
            AudioManager.Route(_handbrakeSource, AudioChannel.Sfx); // Группа SFX.
            // v1.13: гул и скрип мостов (3D, SFX): петля гула/дребезга настила + одноразовые скрипы при проезде.
            _bridgeRumbleClip = Sfx.GetOne(SfxId.BridgeRumble); _bridgeCreakClip = Sfx.GetOne(SfxId.BridgeCreak); // Клипы (Assets/Audio/Vehicle/bridge_rumble.wav / bridge_creak.wav).
            _bridgeRumbleSource = MakeVehicleLoop("BridgeRumbleAudio", new Vector3(0f, 0.35f, 0f), _bridgeRumbleClip, 3f, 42f); // Петля под днищем.
            _bridgeRumbleSource.volume = 0f; _bridgeRumbleSource.pitch = 1f; // Тихо вне моста.
            _bridgeCreakSource = MakeVehicleLoop("BridgeCreakAudio", new Vector3(0f, 0.6f, 0.5f), _bridgeCreakClip, 2.5f, 38f); // Источник скрипа (играем PlayOneShot, петля выключена).
            if (_bridgeCreakSource != null) { _bridgeCreakSource.loop = false; _bridgeCreakSource.volume = 0f; if (_bridgeCreakClip != null) _bridgeCreakSource.Stop(); _bridgeCreakSource.enabled = false; } // v1.37: звук проезда по мосту полностью отключён.
            if (_bridgeRumbleSource != null) { _bridgeRumbleSource.volume = 0f; _bridgeRumbleSource.Stop(); _bridgeRumbleSource.enabled = false; } // v1.37: гул моста отключён.
        }

        // v1.10: переключает механический ручник (P за рулём или снимок из сети) и проигрывает звук трещотки.
        public void ToggleHandbrake(bool engage)
        {
            if (_handbrakeLatched == engage) return; // Уже в этом положении.
            _handbrakeLatched = engage; // Защёлка ручника.
            _handbrakeSoundCooldown = 0.06f; // Антидребезг (сетевые снимки 20 Гц не спамят звуком).
            if (_handbrakeSource != null && _handbrakeClip != null) // Механический звук из группы SFX.
            {
                _handbrakeSource.pitch = engage ? 0.96f : 1.22f; // Затягивание — низкая трещотка; отпускание — короче и выше.
                _handbrakeSource.PlayOneShot(_handbrakeClip, engage ? 0.85f : 0.50f); // Трещотка.
                HandbrakeSoundPlays++; // Счётчик для тестов.
            }
        }

        // Создаёт зацикленный 3D-источник звука броневика (группа SFX).
        AudioSource MakeVehicleLoop(string name, Vector3 localPos, AudioClip clip, float minDist, float maxDist)
        {
            GameObject go = new GameObject(name); // Объект.
            go.transform.SetParent(transform, false); // Дочерний корпусу.
            go.transform.localPosition = localPos; // Локальная позиция.
            AudioSource s = go.AddComponent<AudioSource>(); // Источник.
            s.playOnAwake = false; s.loop = true; s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Logarithmic; s.minDistance = minDist; s.maxDistance = maxDist; s.dopplerLevel = 0f; // 3D вокруг машины.
            s.clip = clip; s.volume = 0f; // Громкость задаётся в Update.
            AudioManager.Route(s, AudioChannel.Sfx); // Группа SFX.
            if (clip != null) s.Play(); // Запускаем петлю (громкость 0 в покое).
            return s; // Готово.
        }

        // Триггер внутри кабины (тонкая коробка чуть выше пола): Raycast вниз из FootstepSystem попадает в него первым → поверхность «кабина».
        void BuildInteriorTrigger()
        {
            GameObject go = new GameObject("VanInteriorTrigger"); // Объект-триггер.
            go.transform.SetParent(transform, false); // Дочерний корпусу (движется с фургоном).
            go.transform.localPosition = new Vector3(0f, 1.0f, -0.5f); // Чуть выше пола салона (пол 0.95).
            go.layer = Layers.Van; // Слой фургона (Raycast шагов с QueryTriggerInteraction.Collide).
            BoxCollider bc = go.AddComponent<BoxCollider>(); // Триггер-коробка.
            bc.isTrigger = true; bc.center = Vector3.zero; bc.size = new Vector3(2.8f, 0.08f, 5.4f); // Габариты расширенного салона (безопасная гермозона/поверхность шагов).
        }

        // Переключает станцию: Выкл → Тишина FM → Волна 666 → Выкл.
        public void CycleRadio()
        {
            if (NetworkSyncActive) // v1.42: серверная NetworkVariable<int> RadioStation + NetworkVariable<bool> RadioOn + ServerRpc.
            {
                int predicted = (_radioStation + 1) % 3; // Следующая станция (для локального тоста инициатору).
                ApplyRadioStateFromNetwork(predicted, false); // v1.73: мгновенно переключаем/запускаем станцию локально до ответа сервера.
                if (!NetSync.IsServerSide) { NetSync.RequestCycleRadioServerRpc(); } // Клиент просит сервер.
                else NetSync.ServerSetRadioStation(predicted); // Хост переключает станцию для всех.
                if (World != null && World.UI != null) World.UI.Toast(predicted == 0 ? "Радио выключено" : (predicted == 1 ? "Тишина FM · ночная дорога, термос, ещё немного проедем" : "Волна 666 · глубина, киты, давление…")); // Сообщение.
                return; // Синхронизация — через NetworkVariable.
            }
            _radioStation = (_radioStation + 1) % 3; // Следующая.
            if (_radioStation == 0) // Выкл.
            {
                _radioSource.Stop(); // Стоп.
                if (World != null && World.UI != null) World.UI.Toast("Радио выключено"); // Сообщение.
                return; // Выход.
            }
            _radioSource.clip = _radioClips[_radioStation - 1]; // Клип.
            _radioSource.volume = _radioStation == 1 ? 0.32f : 0.42f; // Базовая громкость; ползунок «Музыка / радио» управляет группой Music в микшере.
            _radioSource.Play(); // Играем.
            if (World != null && World.UI != null) World.UI.Toast(_radioStation == 1 ? "Тишина FM · ночная дорога, термос, ещё немного проедем" : "Волна 666 · глубина, киты, давление…"); // Текст.
        }

        // Включает/выключает вид из кабины и зеркала.
        public void SetDrivingView(bool active)
        {
            _drivingViewActive = active; // Флаг.
            if (_cockpitCamera != null) _cockpitCamera.enabled = active; // Камера водителя.
            for (int i = 1; i < _mirrorCameras.Length; i++) if (_mirrorCameras[i] != null) _mirrorCameras[i].enabled = active; // Боковые зеркала (v0.49: индекс 0 — камера заднего вида, рендерится вручную RearViewMonitor).
            if (active) // За рулём дверь и ступени убираются.
            {
                _manualDoorOpen = false; _doorHold = 0f; // Ручной режим сброшен.
                if (NetworkSyncActive) { if (NetSync.IsServerSide) NetSync.ServerSetDoorClosed(true); } // v1.42: в коопе дверь закрывает серверная NetworkVariable (клиент получает значение).
                else SideDoorClosed = true; // Соло.
            }
        }

        // v1.69: выставление слоя броневика по иерархии с ЖЁСТКИМ пропуском игроков/сетевых тел внутри салона —
        // вход пешком в кузов не должен менять слой/скрывать рендереры напарника.
        static void SetVanLayerRecursive(GameObject go, int layer, bool isRoot)
        {
            if (go == null) return; // Защита.
            if (!isRoot && (go.GetComponent<PlayerBody>() != null || go.GetComponent<CoopPlayerNetwork>() != null || go.GetComponent<PlayerRig>() != null)) return; // Игроков внутри броневика не трогаем.
            go.layer = layer; // Слой фургона.
            Transform t = go.transform; for (int i = 0; i < t.childCount; i++) SetVanLayerRecursive(t.GetChild(i).gameObject, layer, false); // Дети.
        }

        // v1.42: переключение между локальной физикой (водитель-владелец) и сетевым кузовом (NetworkTransform у остальных).
        public void SetNetworkRemote(bool remote)
        {
            if (_networkRemote == remote) { if (remote) EnforceRemoteKinematic(); return; } // Уже в нужном режиме (страховка: кинематический кузов).
            _networkRemote = remote; // Запоминаем.
            if (remote) // !IsDriverOwner: кинематический кузов, физика/ввод полностью выключены.
            {
                _remoteDriven = true; // Ветка удалённого движения в Update.
                if (_rb != null && !_parked) SetParked(true); // Кинематический кузов.
                EnforceRemoteKinematic(); // v1.66: rb.isKinematic = true и нулевые скорости.
            }
            else // Локальная физика (водитель-владелец или соло).
            {
                _remoteDriven = false; _remoteThrottle = 0f; _remoteEngineLoad = 0f; _remoteEngineFlags = 0; // Локальные газ/обороты.
                _remotePoses.Clear(); _hasRemotePose = false; _hasRemotePoseSeq = false; _remotePoseSmoothVel = Vector3.zero; // Чистый буфер интерполяции.
            }
        }

        // v1.66: жёстко переводит кузов не-водителя в кинематический режим — локальная физика не борется с сетевыми координатами.
        public void EnforceRemoteKinematic()
        {
            if (_rb == null) return; // Физика ещё не создана.
            if (!_rb.isKinematic) { _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; _rb.isKinematic = true; } // Отключаем динамику.
            if (_rb.detectCollisions) _rb.detectCollisions = true; // Коллайдеры кузова остаются для Raycast/промптов (кинематический объект не двигается физикой).
        }

        // v1.42: применение синхронизированного состояния вождения (руль/газ/скорость/обороты/ручник) к удалённому кузову.
        public void ApplyRemoteDrivingState(float steer, float throttle, float speed, float engineLoad01, byte engineFlags, bool handbrake, bool handbrakeThrottle)
        {
            if (_rb == null) return; // Физика ещё не создана.
            if (!_networkRemote) SetNetworkRemote(true); // Удалённый режим (NetworkTransform двигает transform).
            _remoteSteer = Mathf.Clamp(steer, -1f, 1f); // Руль -1..1.
            _remoteThrottle = Mathf.Clamp(throttle, -1f, 1f); // Газ.
            _remoteEngineLoad = Mathf.Clamp01(engineLoad01); // Нагрузка/обороты.
            _remoteEngineFlags = engineFlags; // Двигатель/форсаж.
            if (_remoteLinVel.sqrMagnitude < 0.0001f) _remoteLinVel = transform.forward * Mathf.Max(0f, speed); // Скорость для вращения колёс/звука (если снимок позы ещё не пришёл).
            _remoteHandbrakeThrottle = handbrakeThrottle; // Газ на ручнике.
            if (_handbrakeLatched != handbrake) ToggleHandbrake(handbrake); // Ручник синхронизирован у всех.
            if (!_parked) SetParked(true); // Кинематический кузов.
            EnforceRemoteKinematic(); // v1.66: физика у не-водителя всегда выключена.
        }

        // v1.66: приём снимка позы кузова от водителя-владельца (вызывается из VanNetworkSync.ApplyVehiclePoseClientRpc/сервера).
        // Снимок кладётся в буфер; LateUpdate плавно интерполирует позицию (SmoothDamp/Lerp) и поворот (Slerp) с учётом скорости.
        public void ApplyRemoteVehiclePose(Vector3 pos, Quaternion rot, Vector3 linVel, Vector3 angVel, float steer, float speed, bool snap = false, uint seq = 0)
        {
            if (_rb == null) return; // Физика ещё не создана.
            if (!_networkRemote) SetNetworkRemote(true); // !IsDriverOwner: кинематический кузов и удалённый режим.
            EnforceRemoteKinematic(); // Принудительно isKinematic = true.
            if (!_parked) SetParked(true); // Без локальной физики/гравитации.
            if (!snap && _hasRemotePoseSeq && seq != 0 && seq <= _lastRemotePoseSeq) return; // Устаревший/переупорядоченный снимок (unreliable).
            if (seq != 0) { _lastRemotePoseSeq = seq; _hasRemotePoseSeq = true; } // Запоминаем номер последнего принятого снимка.
            _remoteSteer = Mathf.Clamp(steer, -1f, 1f); // Руль -1..1.
            _remoteLinVel = linVel.sqrMagnitude > 0.0001f ? linVel : transform.forward * Mathf.Max(0f, speed); // Вектор скорости для колёс/звука.
            _remotePoseSpeed = Mathf.Max(0f, speed); // Модуль скорости.
            _remoteTargetPos = pos; _remoteTargetRot = rot; // Актуальная цель (для совместимости/диагностики).
            float now = Time.unscaledTime; // Локальная метка приёма (не требует синхронизации часов).
            RemotePoseSnapshot snapData = new RemotePoseSnapshot { Pos = pos, Rot = rot, LinVel = linVel, AngVel = angVel, Steer = _remoteSteer, Speed = _remotePoseSpeed, Time = now };
            bool first = !_hasRemotePose || _remotePoses.Count == 0; // Первый снимок — мгновенный snap без переезда.
            bool far = (transform.position - pos).sqrMagnitude > RemotePoseMaxDistance * RemotePoseMaxDistance; // Дальний телепорт.
            if (first || snap || far) // Мгновенная установка (спавн/телепорт/первый снимок).
            {
                _remotePoses.Clear(); _remotePoses.Add(snapData); _hasRemotePose = true; // Буфер из одного снимка.
                _remotePoseCurrentPos = pos; _remotePoseCurrentRot = rot; _remotePoseTargetRot = rot; _remotePoseSmoothVel = Vector3.zero; // Текущее состояние = снимок.
                transform.position = pos; transform.rotation = rot; // Визуал.
                if (_rb != null) { _rb.isKinematic = true; _rb.position = pos; _rb.rotation = rot; _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; } // Кинематический кузов на месте.
                return;
            }
            _remotePoses.Add(snapData); // В буфер интерполяции.
            while (_remotePoses.Count > 16) _remotePoses.RemoveAt(0); // Ограничиваем размер буфера.
        }

        // v1.66: сброс буфера интерполяции при телепорте кузова (старт/перелёт/загрузка).
        public void ResetRemotePose(Vector3 pos, Quaternion rot)
        {
            _remotePoses.Clear(); _hasRemotePose = false; _hasRemotePoseSeq = false; _remotePoseSmoothVel = Vector3.zero; // Чистый буфер.
            _remotePoseCurrentPos = pos; _remotePoseCurrentRot = rot; _remotePoseTargetRot = rot; _remoteTargetPos = pos; _remoteTargetRot = rot; // Текущая точка.
            if (_networkRemote) // У не-водителя фиксируем кузов мгновенно.
            {
                RemotePoseSnapshot s = new RemotePoseSnapshot { Pos = pos, Rot = rot, LinVel = Vector3.zero, AngVel = Vector3.zero, Steer = 0f, Speed = 0f, Time = Time.unscaledTime };
                _remotePoses.Add(s); _hasRemotePose = true; transform.position = pos; transform.rotation = rot; EnforceRemoteKinematic(); // Snap.
                if (_rb != null) { _rb.isKinematic = true; _rb.position = pos; _rb.rotation = rot; _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; } // Физика выключена.
            }
        }

        // v1.68: расчёт целевой позиции/поворота кузова по буферу снимков с учётом скорости (лёгкая экстраполяция).
        void SampleRemotePose(float now, out Vector3 targetPos, out Quaternion targetRot)
        {
            float renderTime = now - RemotePoseInterpolationDelay; // Время отображения с задержкой-буфером (сглаживает джиттер сети).
            int last = _remotePoses.Count - 1; // Индекс последнего снимка.
            if (renderTime <= _remotePoses[0].Time) // Ещё до первого снимка буфера — стоим в первой точке.
            {
                targetPos = _remotePoses[0].Pos; targetRot = _remotePoses[0].Rot;
            }
            else if (renderTime >= _remotePoses[last].Time) // Буфер исчерпан — лёгкая экстраполяция по скорости (не дольше RemotePoseMaxExtrapolation).
            {
                RemotePoseSnapshot lastPose = _remotePoses[last]; float ahead = Mathf.Min(RemotePoseMaxExtrapolation, renderTime - lastPose.Time);
                targetPos = lastPose.Pos + lastPose.LinVel * ahead; // Продолжение движения по скорости.
                float angSpeed = lastPose.AngVel.magnitude; // Угловая скорость.
                targetRot = angSpeed > 0.0001f ? Quaternion.AngleAxis(angSpeed * Mathf.Rad2Deg * ahead, lastPose.AngVel / angSpeed) * lastPose.Rot : lastPose.Rot; // Поворот по угловой скорости.
            }
            else // Между двумя снимками — плавная интерполяция по времени.
            {
                int i = 0; while (i < last && _remotePoses[i + 1].Time <= renderTime) i++; // Сегмент [i, i+1].
                RemotePoseSnapshot a = _remotePoses[i]; RemotePoseSnapshot b = _remotePoses[Mathf.Min(i + 1, last)]; // Соседние снимки.
                float span = Mathf.Max(0.0001f, b.Time - a.Time); float t = Mathf.Clamp01((renderTime - a.Time) / span); // Доля внутри тика.
                targetPos = Vector3.Lerp(a.Pos, b.Pos, t) + Vector3.Lerp(a.LinVel, b.LinVel, t) * ((t - 0.5f) * span * 0.35f); // Lerp позиции с лёгкой поправкой по скорости.
                targetRot = Quaternion.Slerp(a.Rot, b.Rot, t); // Плавный поворот.
            }
            while (_remotePoses.Count > 2 && _remotePoses[1].Time < renderTime - 0.25f) _remotePoses.RemoveAt(0); // Чистим устаревшие снимки.
        }

        // v1.68: интерполяция ПОЗИЦИИ кузова у пассажиров/наблюдателей — строго в Update() (SmoothDamp 0.09 с, rb.isKinematic = true).
        void UpdateRemoteVehiclePosition(float dt)
        {
            if (!_networkRemote || !_hasRemotePose || _remotePoses.Count == 0) return; // Нет данных/не удалённый режим.
            EnforceRemoteKinematic(); // Физика не-водителя всегда выключена.
            float step = Mathf.Max(0.0001f, dt); // Безопасный шаг.
            SampleRemotePose(Time.unscaledTime, out Vector3 targetPos, out Quaternion targetRot); // Цель по буферу снимков.
            _remotePoseTargetRot = targetRot; // Поворот применим в LateUpdate (после камеры/физики кадра).
            Vector3 nextPos = Vector3.SmoothDamp(_remotePoseCurrentPos, targetPos, ref _remotePoseSmoothVel, Mathf.Max(0.05f, Mathf.Clamp(RemotePoseSmoothTime, 0.05f, 0.07f)), Mathf.Infinity, step);
            if ((nextPos - targetPos).sqrMagnitude > 9f) { nextPos = targetPos; _remotePoseSmoothVel = Vector3.zero; } // Защита от далёкого скачка.
            _remotePoseCurrentPos = nextPos; transform.position = _remotePoseCurrentPos; // Позиция кузова уже обновлена в этом кадре.
            if (_rb != null) { _rb.isKinematic = true; _rb.position = _remotePoseCurrentPos; } // Кинематический Rigidbody следует за визуалом.
        }

        // v1.68: интерполяция ПОВОРОТА кузова (Slerp) — строго в LateUpdate() после Update-позиции и до камеры игрока (order 100).
        void UpdateRemoteVehicleRotation(float dt)
        {
            if (!_networkRemote || !_hasRemotePose || _remotePoses.Count == 0) return; // Нет данных/не удалённый режим.
            EnforceRemoteKinematic(); // Контроль кинематики.
            float step = Mathf.Max(0.0001f, dt); // Безопасный шаг.
            _remotePoseCurrentRot = Quaternion.Slerp(_remotePoseCurrentRot, _remotePoseTargetRot, 1f - Mathf.Exp(-28f * step)); // Плавный доворот кузова.
            transform.rotation = _remotePoseCurrentRot; // Применяем поворот в LateUpdate.
            if (_rb != null) { _rb.isKinematic = true; _rb.rotation = _remotePoseCurrentRot; } // Кинематический Rigidbody следует за визуалом.
        }

        // v1.42: сброс локальных систем броневика при перезапуске экспедиции (сетевой корень переживает загрузку сцены).
        public void PrepareForNewExpedition()
        {
            InputEnabled = false; ControlBlocked = false; LaunchLocked = false; // Ввод/блокировки.
            _remoteDriven = false; _networkRemote = false; _remoteThrottle = 0f; _remoteEngineLoad = 0f; _remoteEngineFlags = 0; _remoteSteer = 0f; _remoteHandbrakeThrottle = false; // Удалённое управление.
            _throttle = 0f; _steer = 0f; _steerSmooth = 0f; _steerReturning = true; _resetHold = 0f; // Ввод/руль.
            _boostTimeLeft = 0f; _boostCooldownLeft = 0f; BoostCount = 0; // Форсаж.
            _hornCounter = 0; _hornTimeLeft = 0f; if (_hornSource != null) _hornSource.Stop(); // Гудок.
            _radioStation = 0; if (_radioSource != null) { _radioSource.Stop(); _radioSource.clip = null; } // Радио выключено.
            if (_radarScreen != null) _radarScreen.SetOn(false, false, true, false); // Радар/ночное видение выключены.
            ApplyWorkbenchCraftingFromNetwork(false); // Верстак в покое.
            if (_frontShutter != null) _frontShutter.SetOpenImmediate(false); // Лобовые шторки закрыты.
            for (int i = 0; i < _armorWindows.Count; i++) if (_armorWindows[i] != null) _armorWindows[i].ResetImmediate(false); // Боковые шторки закрыты.
            if (_doorWindow != null) _doorWindow.ResetImmediate(false); // Дверная шторка закрыта.
            if (Power != null) Power.CancelRemoteChargeRequest(); // v1.74: сброс ожидания ответа сервера на заправку.
            _manualDoorOpen = false; _outsideOpenHold = 0f; _holdClosedOutside = false; _doorHold = 0f; // Дверь/трап.
            _quirkWindowIndex = -1; _quirkWasOpen = false; // Сбойная шторка.
            _handbrakeLatched = false; _handbrakeSoundCooldown = 0f; if (_handbrakeSource != null) _handbrakeSource.Stop(); // Ручник.
            if (Power != null) Power.ResetForNewExpedition(); // Энергосистема/сбои/тумблеры.
            UpdateVehicleSystems(0f); UpdateCockpitButtonVisuals(); // Индикаторы/LED.
        }

        // v0.32: применение движения кузова от водителя (хост или клиент за рулём) с плавной интерполяцией у остальных.
        public void ApplyRemoteVehicleTransform(Vector3 pos, Quaternion rot, Vector3 linVel, Vector3 angVel, float steer, bool parked, float remoteThrottle = 0f, float remoteEngineLoad01 = 0f, byte remoteEngineFlags = 0, bool handbrake = false, bool handbrakeThrottle = false)
        {
            if (NetworkSyncActive) return; // v1.42: в коопе движением кузова управляет только NetworkTransform.
            if (_rb == null) return; // Физика ещё не создана.
            _remoteTargetPos = pos; _remoteTargetRot = rot; _remoteLinVel = linVel; _remoteSteer = steer; // Цели.
            if (parked) // Водитель вышел/припаркован — фиксируем конечную точку и останавливаем интерполяцию.
            {
                _remoteDriven = false; InputEnabled = false; // Локальный ввод выключен.
                _remoteThrottle = 0f; _remoteEngineLoad = 0f; _remoteEngineFlags = 0; // v0.99: двигатель удалённого водителя заглушен — звук плавно затухает до нуля.
                _rb.isKinematic = true; _rb.position = pos; _rb.rotation = rot; _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; // Физика.
                transform.position = pos; transform.rotation = rot; // Визуал.
                SetParked(true); _steer = 0f; _steerSmooth = 0f; _throttle = 0f; // Стоим.
                _remoteHandbrakeThrottle = handbrakeThrottle; // v1.10: газ на ручнике у удалённого водителя.
                if (_handbrakeLatched != handbrake) ToggleHandbrake(handbrake); // v1.10: состояние ручника из сети (и звук трещотки у всех).
                return; // Готово.
            }
            _remoteDriven = true; InputEnabled = false; // Движение ведёт водитель по сети.
            _remoteThrottle = remoteThrottle; _remoteEngineLoad = Mathf.Clamp01(remoteEngineLoad01); _remoteEngineFlags = remoteEngineFlags; // v0.99: газ, нагрузка и флаги двигателя (работает/форсаж) для синхронных оборотов.
            _remoteHandbrakeThrottle = handbrakeThrottle; // v1.10: газ на ручнике у удалённого водителя.
            if (_handbrakeLatched != handbrake) ToggleHandbrake(handbrake); // v1.10: ручник синхронизирован у всех игроков.
            if (!_parked) SetParked(true); // Кинематический кузов (без локальной физики/гравитации).
            if ((transform.position - pos).sqrMagnitude > 400f) { _rb.position = pos; _rb.rotation = rot; transform.position = pos; transform.rotation = rot; } // Дальний телепорт — мгновенно.
        }

        // Парковка: без водителя фургон — кинематический статичный объект (не уезжает и не дрожит от гравитации/склона).
        // v0.39: начать плавный накат по инерции после выхода из-за руля на скорости (ввод водителя снят, физика и импульс сохранены).
        public void BeginCoast()
        {
            if (_rb == null) return; // Нет физики.
            SetParked(false); // Разморозить тело, сохранив текущие linearVelocity/angularVelocity (без гашения).
            _coasting = true; InputEnabled = false; // Водителя нет, инерция продолжает катить броневик.
            _throttle = 0f; _steer = 0f; // Педали/руль отпущены — работает штатный накат (brake 5200 в FixedUpdate); затянутый ручник продолжает тормозить и держит на склоне.
        }

        public void SetParked(bool parked)
        {
            _parked = parked; _coasting = false; // Запоминаем состояние; парковка/возврат в строй сбрасывают накат.
            if (_rb != null) // Если физика уже создана.
            {
                if (parked) // Ставим на стоянку.
                {
                    _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; // Гасим скорости.
                    _rb.isKinematic = true; // Замораживаем физику.
                }
                else // Готовим к движению.
                {
                    _rb.isKinematic = false; // Размораживаем.
                    _rb.WakeUp(); // Будим тело.
                }
            }
            if (parked) { _throttle = 0f; _steer = 0f; _steerSmooth = 0f; _boostTimeLeft = 0f; if (_hornSource != null) _hornSource.Stop(); _hornTimeLeft = 0f; } // Сбрасываем ввод, руль, форсаж и гудок; затянутый ручник остаётся затянутым (v1.10).
        }

        // Телепорт фургона в точку (старт/посадка/загрузка): синхронизирует Rigidbody, Transform и ступени.
        public void Teleport(Vector3 pos, Vector3 up, Vector3 forward)
        {
            Quaternion rot = Quaternion.LookRotation(forward, up); // Поворот.
            _rb.isKinematic = true; // Заморозка на время переноса.
            _rb.position = pos; _rb.rotation = rot; // Физическое тело.
            transform.position = pos; transform.rotation = rot; // Визуал.
            _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; // Скорости.
            Physics.SyncTransforms(); // Синхронизация коллайдеров.
            LaunchLocked = false; // Снимаем блокировку.
            InputEnabled = false; // Ввод включит PlayerRig при посадке.
            ControlBlocked = false; // Сбрасываем блокировку меню и звук двигателя.
            if (NetworkSyncActive && _networkRemote) { _remoteDriven = true; _remoteThrottle = 0f; _remoteEngineLoad = 0f; _remoteEngineFlags = 0; } // v1.42: у не-водителя кузов дальше ведёт NetworkTransform.
            else { _remoteDriven = false; _networkRemote = false; _remoteThrottle = 0f; _remoteEngineLoad = 0f; _remoteEngineFlags = 0; } // Локальный/соло режим.
            _handbrakeLatched = false; _remoteHandbrakeThrottle = false; _handbrakeSoundCooldown = 0f; if (_handbrakeSource != null) _handbrakeSource.Stop(); // v1.10: на новом месте ручник отпущен.
            SetParked(true); // Без водителя фургон стоит на месте (isKinematic = true).
            _doorOpen = 0f; _stepsExtend = 0f; _doorHold = 0f; _manualDoorOpen = false; _outsideOpenHold = 0f; _holdClosedOutside = false; // Дверь и ступени убраны.
            _stairsPhase = 0f; for (int i = 0; i < 3; i++) _stepT[i] = 0f; // Трап полностью сложен (все ступени в каскаде под порожком).
            if (!NetworkSyncActive || NetworkIsServer) SideDoorClosed = true; // Дверь закрыта (у клиента состояние приходит из NetworkVariable<bool>).
            if (_sideDoor != null) { _sideDoor.localPosition = new Vector3(1.595f, 2.03f, 1.0f); _sideDoor.localRotation = Quaternion.identity; } // v0.52: корень проёма неподвижен.
            ApplySideDoorFold(); // Складная дверь мгновенно в закрытой плоскости, коллайдеры створок включены.
            SyncStairs(); // Ступени следуют за фургоном.
            ResetBridgeCrossing(); // v1.13: сброс гула/скрипа/тряски моста на новом месте.
            if (NetworkSyncActive) ResetRemotePose(pos, rot); // v1.66: сброс буфера интерполяции позы кузова при телепорте.
            if (NetSync != null && NetworkSyncActive) NetSync.NotifyTeleported(pos, rot); // v1.42/v1.66: мгновенный snap/снимок позы для всех участников.
        }

        // Ставит фургон на колёса по удержанию R.
        void SelfRight()
        {
            Vector3 up = PlanetUp; // Нормаль.
            Vector3 forward = LunarMath.Tangent(transform.forward, up); // Вперёд в касательной плоскости.
            if (forward.sqrMagnitude < 0.01f) forward = LunarMath.Tangent(transform.right, up); // Запас.
            forward.Normalize(); // Нормируем.
            _rb.isKinematic = true; // Заморозка.
            transform.rotation = Quaternion.LookRotation(forward, up); // Выравнивание.
            transform.position += up * 1.6f; // Приподнимаем.
            _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; // Скорости.
            _rb.isKinematic = false; // Разморозка (мы за рулём).
            _parked = false; // Фургон снова управляемый.
            Physics.SyncTransforms(); // Синхронизация коллайдеров.
            if (World != null && World.UI != null) World.UI.Toast("Фургон поставлен на колёса"); // Сообщение.
        }

        // Каждый кадр: авто-дверь, ввод, анимация двери/руля/радио.
        void Update()
        {
            if (World == null || _rb == null) return; // Не готово.
            if (Time.timeScale <= 0f) return; // v1.14: полная пауза только в одиночке (в коопе время 1f, мир и физика фургона продолжаются под меню).
            _serviceBrakeHeld = false; // v1.56: по умолчанию рабочий тормоз отпущен; активируется только в блоке ввода водителя ниже.
            float dt = Time.deltaTime; // Шаг.
            // v0.32: кузов ведёт водитель (хост/клиент), остальные плавно интерполируют позицию/поворот и крутят колёса.
            if (_remoteDriven) // Удалённое движение.
            {
                if (!_parked) SetParked(true); // Кинематический кузов.
                if (_networkRemote) { EnforceRemoteKinematic(); UpdateRemoteVehiclePosition(dt); } // v1.68: у не-водителя rb.isKinematic = true; позиция кузова интерполируется в Update.
                float k = 1f - Mathf.Exp(-14f * dt); // Плавность интерполяции.
                if (!_networkRemote) // v0.32: старый режим ручной интерполяции по снимку (соло/фолбэк).
                {
                    Vector3 np = Vector3.Lerp(transform.position, _remoteTargetPos, k); Quaternion nr = Quaternion.Slerp(transform.rotation, _remoteTargetRot, k); // Цели.
                    transform.position = np; transform.rotation = nr; _rb.position = np; _rb.rotation = nr; // Кузов и физическое тело.
                } // v1.66: в сети позицию/поворот кузова плавно интерполирует UpdateRemoteVehiclePose() в LateUpdate (перед камерой пассажира).
                _steer = Mathf.Lerp(_steer, _remoteSteer, k); _steerSmooth = _steer * MaxSteerAngleDegrees; _throttle = 0f; // v1.05: _remoteSteer — нормированный руль -1..1 из сети; руль/руки/колёса синхронны (25°). Ручник приходит флагом сети (v1.10).
                if (_steeringWheel != null) _steeringWheel.localRotation = Quaternion.Euler(0f, 0f, -_steer * 140f); // Визуал руля (плавно по сети).
                float spd = _remoteLinVel.magnitude; for (int wi = 0; wi < 4; wi++) _spin[wi] += (spd / WheelRadius) * dt; // Вращение колёс плавно по полученной скорости (рад; LateUpdate переводит в градусы).
                _doorOpen = Mathf.MoveTowards(_doorOpen, SideDoorClosed ? 0f : 1f, dt / DoorFoldSeconds); // v1.42: створки двери синхронно складываются/раскрываются и у удалённых игроков.
                ApplySideDoorFold(); // Повороты створок вокруг петель + коллайдеры.
                UpdateAutoDoor(dt); UpdateStairsAnimation(dt); SyncStairs(); UpdateWorkbenchAnimation(dt); // Дверь/трап/верстак (состояния из сети).
                UpdateVehicleSystems(dt); UpdateCockpitButtonVisuals(); // Приборка/свет/индикаторы.
                UpdateVehicleAudio(dt); // v0.99: звук двигателя/подвески удалённого водителя синхронизирован (обороты, громкость, форсаж, шумоизоляция у локального слушателя).
                return; // Локальный ввод/физика не участвуют.
            }
            // Синхронизация стоянки: без активного ввода фургон заморожен, с вводом — физика включается.
            // v0.39: при накате по инерции после выхода из-за руля физика остаётся активной, пока скорость > 0.35 м/с.
            if (!LaunchLocked) { bool shouldPark = !InputEnabled; if (_coasting) { if (SpeedMps > 0.12f) shouldPark = false; else { _coasting = false; shouldPark = true; } } if (shouldPark != _parked) SetParked(shouldPark); } // v0.40: авто-парковка/накат (едем по инерции, пока скорость > 0.12 м/с).
            UpdateAutoDoor(dt); // Автоматическая дверь и ступени.
            float targetThrottle = 0f, targetSteer = 0f; // Ввод.
            if (InputEnabled && !ControlBlocked && !LaunchLocked && !_parked) // Вождение (игрок за рулём); v1.14: ControlBlocked — меню коопа блокирует только ввод.
            {
                if (GameSettings.Held(GameAction.Forward)) targetThrottle += 1f; // Газ.
                if (GameSettings.Held(GameAction.Back)) targetThrottle -= 1f; // Тормоз/назад.
                if (GameSettings.Held(GameAction.Right)) targetSteer += 1f; // Вправо.
                if (GameSettings.Held(GameAction.Left)) targetSteer -= 1f; // Влево.
                if (GameSettings.HandbrakePressed()) ToggleHandbrake(!_handbrakeLatched); // v1.10: P (KeyCode.P, русская «З») — ручник вкл/выкл, только за рулём.
                _serviceBrakeHeld = GameSettings.SpaceHeld(); // v1.56: удержание Space (KeyCode.Space) — рабочий тормоз на все колёса; KeyDown из ragdoll сюда не попадает (за рулём IsDriving == true).
                if (GameSettings.Held(GameAction.SelfRight)) // Поставить на колёса (удержание).
                {
                    _resetHold += dt; // Копим.
                    if (_resetHold >= 1.2f) { _resetHold = 0f; SelfRight(); } // Сработало.
                }
                else _resetHold = 0f; // Сброс.
            }
            _throttle = LunarMath.Damp(_throttle, targetThrottle, 6f, dt); // Сглаживание газа.
            // v1.06: активный поворот (A/D) — прежнее сглаживание 4f; при отпускании обеих клавиш (Horizontal == 0) — плавный равномерный автовозврат в 0° через MoveTowards без колебаний.
            _steerReturning = Mathf.Abs(targetSteer) < 0.001f;
            if (_steerReturning) _steer = Mathf.MoveTowards(_steer, 0f, SteerReturnSpeed * dt);
            else _steer = LunarMath.Damp(_steer, targetSteer, SteerInputDamping, dt); // v1.05: сглаживание руля в 2 раза медленнее (4f вместо 8f).

            // v0.52: дверь-гармошка плавно складывается/раскладывается синхронно со ступенями (0.95 с); старый сдвиг вбок удалён.
            _doorOpen = Mathf.MoveTowards(_doorOpen, SideDoorClosed ? 0f : 1f, dt / DoorFoldSeconds); // 0 — плоскость, 1 — сложена в козырёк.
            ApplySideDoorFold(); // Повороты створок вокруг петель + коллайдеры (твёрдые закрыто / отключены открыто).
            UpdateStairsAnimation(dt); // Последовательное раскладывание/складывание ступеней (Step1→Step2→Step3 / обратно).
            SyncStairs(); // Применяем позиции ступеней/направляющих и коллайдеры секций.
            UpdateWorkbenchAnimation(dt); // Анимация сборки на верстаке (искра и пульсация света).
            // v0.21: таймеры форсажа и гудка.
            if (_boostTimeLeft > 0f) _boostTimeLeft = Mathf.Max(0f, _boostTimeLeft - dt); // Длительность импульса.
            if (Power != null && Power.EngineLocked) _boostTimeLeft = 0f; // v0.25: при 0% заряда форсаж невозможен (двигатель заглушен).
            if (_boostCooldownLeft > 0f) _boostCooldownLeft = Mathf.Max(0f, _boostCooldownLeft - dt); // Перезарядка.
            if (_hornTimeLeft > 0f) _hornTimeLeft = Mathf.Max(0f, _hornTimeLeft - dt); // Звучит гудок.
            UpdateVehicleSystems(dt); // Энергосистема, приборка, индикаторы, фары, свет салона, генератор, щиток и сбои.
            UpdateCockpitButtonVisuals(); // v0.21: светодиоды механических кнопок по состоянию систем.

            // Руль: вправо (D, _steer>0) — по часовой стрелке, влево — против. Ось Z пивота смотрит вперёд.
            if (_steeringWheel != null) _steeringWheel.localRotation = Quaternion.Euler(0f, 0f, -_steer * 140f); // Знак как в реальном авто.

            // Радио: тише, если игрок далеко от фургона.
            if (_radioSource != null && _radioSource.isPlaying && World.Player != null) // Играет.
            {
                bool near = Vector3.Distance(World.Player.transform.position, transform.position) < 18f; // Рядом?
                float targetVol = !near ? 0.06f : (_radioStation == 1 ? 0.32f : 0.42f); // Базовая громкость (музыка регулируется группой Music).
                _radioSource.volume = LunarMath.Damp(_radioSource.volume, targetVol, 4f, dt); // Плавно.
            }
            UpdateVehicleAudio(dt); // Двигатель, подвеска и сервопривод трапа (группа SFX).
        }

        // v0.99: звук двигателя/подвески (3D, SFX). Обороты и громкость плавно следуют за газом, скоростью и форсажем (Mathf.Lerp);
        // при заглушенном двигателе/разряженной батарее громкость плавно уходит в ноль. LowPass на источнике двигателя плавно приглушает звук в салоне.
        void UpdateVehicleAudio(float dt)
        {
            float step = Mathf.Max(0f, dt); // Безопасный шаг времени.
            bool stalled = Power != null && Power.EngineLocked; // v0.25: двигатель заглушен при 0% заряда.
            bool remote = _remoteDriven; // Кузов ведёт удалённый водитель (кооп).
            bool engineOn = remote ? (((_remoteEngineFlags & 1) != 0) && !stalled) : EngineRunning; // Двигатель реально работает (холостой/газ/форсаж).
            bool boosting = engineOn && (remote ? ((_remoteEngineFlags & 2) != 0) : BoostActive); // Активный форсаж (заглушенный двигатель не форсируется).
            float throttle = remote ? _remoteThrottle : (InputEnabled && !_parked && !LaunchLocked ? _throttle : 0f); // Газ водителя.
            float throttleN = Mathf.Clamp01(Mathf.Abs(throttle)); // 0..1.
            float speed = remote ? _remoteLinVel.magnitude : SpeedMps; // Скорость броневика.
            float speedN = Mathf.Clamp01(speed / EngineAudioSpeedNorm); // 0..1 (12 м/с — максимум оборотов по скорости).
            float load; // Нагрузка/обороты 0..1.
            if (remote) load = Mathf.Clamp01(_remoteEngineLoad); // У удалённого водителя берём синхронизированную нагрузку (одинаковые обороты у всех).
            else load = engineOn ? Mathf.Clamp01(throttleN * (0.75f + 0.25f * speedN) + 0.12f * speedN) : 0f; // Газ — основной фактор, скорость — добавка; без газа обороты падают к холостым.
            // v1.10: газ при затянутом ручнике — колёса заблокированы, но двигатель раскручивается (pitch/громкость растут, слышно и в коопе).
            if (engineOn && _handbrakeLatched && throttleN > 0.05f) load = Mathf.Max(load, 0.82f + 0.18f * throttleN);
            EngineAudioLoad01 = load; // Для сети/тестов.
            EngineAudioRunning = engineOn; EngineAudioBoost = boosting; // Публичное состояние.
            // Целевые обороты: холостой ход 0.92 → разгон до 1.42 (при газе/скорости) → форсаж 1.60. Заглушен — сбрасываются к холостым, громкость к нулю.
            float drivePitch = Mathf.Lerp(EngineIdlePitch, EngineDrivePitchMax, load); // 0.92..1.42.
            float targetPitch = !engineOn ? EngineIdlePitch : (boosting ? EngineBoostPitch : drivePitch); // 1.60 на форсаже.
            float driveVolume = Mathf.Lerp(EngineIdleVolume, EngineDriveVolumeMax, load); // 0.65..0.95.
            float targetVolume = !engineOn ? 0f : (boosting ? EngineBoostVolume : driveVolume); // 100% на форсаже; 0 — заглушен/разряжена батарея.
            if (step > 0f) // Плавное сглаживание через Mathf.Lerp (экспоненциальный коэффициент, независим от FPS).
            {
                float pk = 1f - Mathf.Exp(-(targetPitch > _enginePitch ? EnginePitchLerpUpRate : EnginePitchLerpDownRate) * step);
                _enginePitch = Mathf.Lerp(_enginePitch, targetPitch, pk); // Обороты плавно растут/падают.
                float vk = 1f - Mathf.Exp(-(targetVolume > _engineVolume ? EngineVolumeLerpUpRate : EngineVolumeLerpDownRate) * step);
                _engineVolume = Mathf.Lerp(_engineVolume, targetVolume, vk); // Громкость плавно растёт/затухает.
            }
            else { _enginePitch = targetPitch; _engineVolume = targetVolume; } // Нулевой шаг (сеть/инициализация) — без сглаживания.
            if (targetPitch == EngineIdlePitch && Mathf.Abs(_enginePitch - EngineIdlePitch) < 0.0005f) _enginePitch = EngineIdlePitch; // Точное прибытие на холостые.
            if (targetVolume <= 0.0001f && _engineVolume < 0.001f) _engineVolume = 0f; // Полная тишина при заглушенном двигателе.

            // --- v0.99: шумоизоляция салона (AudioLowPassFilter) ---
            PlayerRig pl = World != null ? World.Player : null; // Локальный слушатель.
            bool inside = pl != null && (pl.Mode == PlayerMode.InVan || pl.Mode == PlayerMode.Driving); // Игрок в салоне броневика.
            bool sealedCabin = inside && SideDoorClosed && OpenWindowCount == 0; // Дверь и все шторки закрыты — герметичная кабина.
            float targetCutoff = !inside ? EngineOpenCutoffHz : (sealedCabin ? EngineCabinCutoffHz : EngineCabinBrightCutoffHz); // 22000 снаружи / 650 в герметичной кабине / 2500 при открытой двери или шторках.
            float targetMult = !inside ? 1f : (sealedCabin ? EngineCabinVolumeScale : EngineCabinOpenVolumeScale); // v1.40: в салоне 60% от прежней громкости (на 40% тише).
            if (step > 0f) // Плавный переход частоты среза в логарифмической шкале (0.9 с на полный диапазон 22000 → 650).
            {
                float logRange = Mathf.Log(EngineOpenCutoffHz) - Mathf.Log(EngineCabinCutoffHz); // Полный диапазон в лог-единицах.
                float curLog = Mathf.Log(Mathf.Max(1f, _engineCutoff)); float tgtLog = Mathf.Log(targetCutoff); // Текущая/целевая частота в лог-шкале.
                curLog = Mathf.MoveTowards(curLog, tgtLog, logRange / EngineFilterFadeSeconds * step); // Плавно, без скачков.
                _engineCutoff = Mathf.Clamp(Mathf.Exp(curLog), 50f, EngineOpenCutoffHz); // Обратно в Гц.
                if (Mathf.Abs(_engineCutoff - targetCutoff) < 1f) _engineCutoff = targetCutoff; // Точное прибытие.
                _engineVolMult = Mathf.Lerp(_engineVolMult, targetMult, 1f - Mathf.Exp(-3.2f * step)); // Плавное приглушение громкости.
            }
            else { _engineCutoff = targetCutoff; _engineVolMult = targetMult; }
            if (Mathf.Abs(_engineVolMult - targetMult) < 0.001f) _engineVolMult = targetMult; // Точное прибытие множителя.
            EngineCabinInside = inside; EngineCabinSealed = sealedCabin; // Состояние для тестов/отладки.
            if (_engineLowPass != null) // Фильтр низких частот на источнике двигателя.
            {
                _engineLowPass.cutoffFrequency = Mathf.Clamp(_engineCutoff, 50f, EngineOpenCutoffHz); // Текущая частота среза (снаружи ровно 22000).
                _engineLowPass.lowpassResonanceQ = 1.0f; // Без резонанса — мягкий бас в кабине.
                _engineLowPass.enabled = inside || _engineCutoff < EngineOpenCutoffHz - 1f; // Снаружи/вне салона после восстановления фильтр полностью открыт (выключен).
            }
            if (_engineSource != null) // Применяем обороты и громкость к 3D-источнику под капотом.
            {
                _engineSource.pitch = Mathf.Clamp(_enginePitch, 0.5f, 2f); // Обороты (0.92..1.60).
                _engineSource.volume = Mathf.Clamp01(_engineVolume * _engineVolMult); // Громкость с учётом салона.
            }

            float steps = _stepsExtend; // Текущее выдвижение трапа.
            bool moving = Mathf.Abs(steps - _prevStepsExtend) > 0.0004f; // Ступени/дверь в движении.
            if (moving && !_stairsWasMoving && _stairsSource != null && _stairsClip != null) // Начало движения — запускаем сервопривод.
                _stairsSource.PlayOneShot(_stairsClip, 0.55f); // Звук выдвижения/складывания трапа (3D, SFX).
            _stairsWasMoving = moving; _prevStepsExtend = steps; // Запоминаем.
            UpdateBridgeCrossing(step, speed); // v1.13: мост под колёсами — тряска камеры, гул настила и скрипы.
        }

        // v1.13: обновляет состояние проезда по мосту: скорость, гул, периодические скрипы, силу тряски камеры.
        // Публичный вход EvaluationBridgeCrossing используется и в Update, и в тестах (без физики).
        void UpdateBridgeCrossing(float step, float speed)
        {
            bool on = EvaluateBridgeCrossing(transform.position, speed, step); // Вычисляем и применяем звук/тряску.
            if (on && step <= 0f) { /* нулевой шаг — только оценка */ } // Заглушка для ясности.
        }

        // v1.37: проезд по мосту больше не трясёт камеру/машину и не сопровождается звуком (гул/скрип полностью отключены).
        // Метод оставлен для совместимости: обновляет только публичные OnBridge/CurrentBridgeIndex и возвращает факт нахождения на мосту.
        public bool EvaluateBridgeCrossing(Vector3 pos, float speed, float dt)
        {
            int idx = -1; float s = 0f, lat = 0f; // Результат запроса.
            bool on = World != null && World.Planet != null && World.Planet.TryGetBridgeAtWorld(pos, out idx, out s, out lat); // На мосту?
            OnBridge = on; CurrentBridgeIndex = on ? idx : -1; // Публичное состояние.
            BridgeShakeAmount = 0f; _bridgeCreakTimer = 0f; // Никакой тряски/скрипа.
            if (_bridgeRumbleSource != null) { _bridgeRumbleSource.volume = 0f; if (_bridgeRumbleSource.isPlaying) _bridgeRumbleSource.Stop(); } // Гул моста выключен.
            if (_bridgeCreakSource != null) { _bridgeCreakSource.volume = 0f; if (_bridgeCreakSource.isPlaying) _bridgeCreakSource.Stop(); } // Скрип моста выключен.
            return on; // Результат.
        }

        // Сброс состояния моста при телепорте/возврате на чекпоинт.
        void ResetBridgeCrossing()
        {
            OnBridge = false; CurrentBridgeIndex = -1; BridgeShakeAmount = 0f; _bridgeCreakTimer = 0f; // Сброс.
            if (_bridgeRumbleSource != null) { _bridgeRumbleSource.volume = 0f; _bridgeRumbleSource.Stop(); } // Тишина.
            if (_bridgeCreakSource != null) { _bridgeCreakSource.volume = 0f; _bridgeCreakSource.Stop(); } // Тишина.
            if (_bridgeCameraOffsetApplied && _cockpitCamera != null) { _cockpitCamera.transform.localPosition = DriverEyeAnchorLocalPosition; _bridgeCameraOffsetApplied = false; } // Камера на место.
        }

        // Физика: гравитация, подвеска, тяга, сцепление, стабилизация.
        void FixedUpdate()
        {
            if (_rb == null || World == null || World.Planet == null || LaunchLocked || _parked || _rb.isKinematic) return; // Нельзя (на стоянке физика выключена).
            Vector3 up = LunarMath.Up(transform.position, World.Planet.Center); // Нормаль.
            float dt = Time.fixedDeltaTime; // Шаг.
            _rb.AddForce(-up * Gravity * _rb.mass, ForceMode.Force); // Гравитация.
            _rb.AddForce(-up * Downforce, ForceMode.Force); // Прижим.
            Vector3 tiltAxis = Vector3.Cross(transform.up, up); // Ось выравнивания.
            Vector3 tiltAngular = _rb.angularVelocity - Vector3.Project(_rb.angularVelocity, up); // Наклонная угловая скорость.
            _rb.AddTorque(tiltAxis * AlignTorque - tiltAngular * AlignDamping, ForceMode.Force); // Выравнивание + демпфер.
            Vector3 fwd = LunarMath.Tangent(transform.forward, up).normalized; // Вперёд.
            Vector3 right = Vector3.Cross(up, fwd).normalized; // Вправо.
            // --- Порывы лунной бури: ветер сносит тяжёлый броневик и легко покачивает кузов на подвеске ---
            if (World != null && World.StormManager != null) // Менеджер бури доступен.
            {
                float sv = World.StormManager.StormVisual; float gust = World.StormManager.Gust01; // Визуальная сила и порыв.
                if (sv > 0.05f) // Буря ощутима.
                {
                    Vector3 wind = World.StormManager.WindDirection; // Горизонтальный ветер.
                    _rb.AddForceAtPosition(wind * (sv * (800f + 2200f * gust)), transform.position + up * 2.0f, ForceMode.Force); // Боковой порыв в крышу — лёгкий крен.
                    float roll = Mathf.Sin(Time.time * 1.35f + Mathf.Sin(Time.time * 0.41f) * 2f) * 620f * sv * (0.4f + 0.6f * gust); // Покачивание подвески.
                    _rb.AddTorque(fwd * roll, ForceMode.Force); // Лёгкий крен вокруг продольной оси.
                }
            }
            float forwardSpeed = Vector3.Dot(_rb.linearVelocity, fwd); // Скорость вперёд.
            bool stalled = Power != null && Power.EngineLocked; // v0.25: при 0% заряда двигатель заглушен — тяга отсутствует, машина тормозит до остановки.
            bool hb = _handbrakeLatched; // v1.10: ручник затянут (работает и без водителя — на склоне держит).
            bool sb = _serviceBrakeHeld; // v1.56: рабочий тормоз (Space удерживается водителем) — тормозит все 4 колеса.
            // v1.10: уклон дороги впереди (перепад высот на 7 м) → 0..1; 1 = подъём 10%+ (серпантин Горы).
            float gradeAhead = (World.Planet.SurfaceHeight(transform.position.x + fwd.x * 3.5f, transform.position.z + fwd.z * 3.5f) - World.Planet.SurfaceHeight(transform.position.x - fwd.x * 3.5f, transform.position.z - fwd.z * 3.5f)) / 7f;
            float uphill01 = Mathf.Clamp01(gradeAhead / 0.10f); Uphill01 = uphill01; // Для тестов/лога.
            // Низкооборотистый момент: +40% на малой скорости (|v| ≤ 1.5 м/с), плавно до 1.0 к 6 м/с; плюс подъёмная прибавка до +25%.
            float lowRpm01 = 1f - Mathf.Clamp01((Mathf.Abs(forwardSpeed) - 1.5f) / 4.5f); // 1 → 0.
            float torqueBoost = 1f + (LowRpmTorqueBoost - 1f) * lowRpm01 + (UphillTorqueBoost - 1f) * uphill01; CurrentTorqueBoost = torqueBoost; // Текущий множитель момента.
            float gripMu = ForwardFrictionBase + ForwardFrictionHillBoost * uphill01; CurrentGripMu = gripMu; // Продольное сцепление шин (Forward Friction) на подъёме выше (до 2.8 на 10%).
            int groundedCount = 0; // Колёс на земле.
            float steerTargetDeg = _steer * MaxSteerAngleDegrees; // Целевой угол передних колёс (25° на полном вывороте).
            // v1.06: при отпускании A/D колёса возвращаются в 0° синхронно с рулём — MoveTowards 25°/с, ровно за 1.0 с без перерегулирования.
            _steerSmooth = _steerReturning ? Mathf.MoveTowards(_steerSmooth, steerTargetDeg, FrontWheelReturnSpeedDeg * dt) : Mathf.Lerp(_steerSmooth, steerTargetDeg, 1f - Mathf.Exp(-FrontWheelSteerLerpRate * dt)); // v1.05/v1.06.
            for (int i = 0; i < 4; i++) // Колёса.
            {
                Vector3 mount = transform.TransformPoint(_mounts[i]); // Точка крепления.
                _grounded[i] = Physics.Raycast(mount, -up, out RaycastHit hit, SuspensionRest, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore); // Луч вниз.
                if (!_grounded[i]) continue; // В воздухе.
                groundedCount++; // На земле.
                float compression = SuspensionRest - hit.distance; // Сжатие.
                float springVel = Vector3.Dot(_rb.GetPointVelocity(mount), -up); // Скорость сжатия.
                float springForce = Mathf.Max(0f, compression * SpringStiffness + springVel * SpringDamper); // Пружина + демпфер (правильный знак — без раскачки).
                _rb.AddForceAtPosition(up * springForce, mount, ForceMode.Force); // Вверх.
                Vector3 contactVel = _rb.GetPointVelocity(hit.point); // Скорость в пятне контакта.
                float angle = i < 2 ? _steerSmooth : 0f; // Передние поворачиваются.
                Vector3 wheelForward = Quaternion.AngleAxis(angle, up) * fwd; // Направление колеса.
                Vector3 wheelRight = Vector3.Cross(up, wheelForward).normalized; // Поперечная ось.
                float fwdSpeed = Vector3.Dot(contactVel, wheelForward); // Продольная скорость.
                float latSpeed = Vector3.Dot(contactVel, wheelRight); // Боковая скорость.
                float drive = 0f; // Тяга.
                bool boosting = BoostActive && !stalled; // v0.21: активен ли форсаж (заглушенный двигатель не форсируется).
                float maxForward = boosting ? MaxSpeed * BoostMaxSpeedMultiplier : MaxSpeed; // v1.05: форсаж пропорционально ×0.8 от прежнего предела (16.992 м/с).
                if (!stalled && !hb && !sb) // v0.25: при 0% заряда двигатель не тянет. v1.10/v1.56: на ручнике/рабочем тормозе тяга отключена — тормоз уверенно гасит скорость.
                {
                    if (_throttle > 0.01f && forwardSpeed < maxForward) drive = _throttle * DriveForce * torqueBoost * (boosting ? BoostThrustMultiplier : 1f) * 0.25f; // Вперёд (низкооборотистый момент × подъём × форсаж).
                    else if (_throttle < -0.01f && forwardSpeed > -MaxReverse) drive = _throttle * DriveForce * 0.65f * 0.25f; // Назад (четверть от 65% тяги).
                    if (boosting && _throttle > -0.05f && forwardSpeed < maxForward) drive += DriveForce * 0.35f * torqueBoost * 0.25f; // Дополнительный импульс тяги на подъёме.
                }
                float brake = Mathf.Abs(_throttle) < 0.05f ? 5200f : 0f; // Накат.
                if (stalled) brake = Mathf.Max(brake, 12000f); // Заглушенный двигатель: усиленное торможение до полной остановки (в т.ч. на уклоне).
                float longForce = drive - Mathf.Sign(fwdSpeed) * Mathf.Min(Mathf.Abs(fwdSpeed) * 1400f, brake); // Продольная сила.
                if (drive != 0f) // v1.10: предел продольного сцепления (Forward Friction) — момент не уходит в буксование, а полностью реализуется в тягу.
                {
                    float normalLoad = Mathf.Max(springForce, 300f); // Нормальная нагрузка на колесо (пружина).
                    float maxLong = gripMu * normalLoad; // Максимальная продольная сила сцепления.
                    longForce = Mathf.Clamp(longForce, -maxLong, maxLong); // Тяга в пределах сцепления.
                }
                if (hb || sb) // v1.10/v1.56: ручник и рабочий тормоз (Space) — торможение колёсами + статическая фиксация на склоне.
                {
                    float share; float hbMax; // Доля колеса и предел тормозной силы, Н.
                    if (sb) { share = 0.25f; hbMax = ServiceBrakeForceMax * share; } // v1.56: рабочий тормоз — ровно на все 4 колеса (по 25%).
                    else { share = i >= 2 ? HandbrakeRearShare : HandbrakeFrontShare; hbMax = HandbrakeForceMax * share; } // Ручник: задние 64%, передние 36%.
                    if (sb && hb) hbMax = Mathf.Max(hbMax, HandbrakeForceMax * (i >= 2 ? HandbrakeRearShare : HandbrakeFrontShare)); // Оба активны — берём сильнейшее.
                    float gAlongForward = Vector3.Dot(-up * Gravity * _rb.mass, wheelForward); // Скатывающая составляющая вдоль оси колеса.
                    if (Mathf.Abs(fwdSpeed) >= HandbrakeStaticLockSpeed) longForce += -Mathf.Sign(fwdSpeed) * hbMax; // Колёса заблокированы: полное торможение до остановки (плавно, без «стоп-кадра»).
                    else longForce += Mathf.Clamp(-gAlongForward * share - fwdSpeed * HandbrakeStaticDamping * share, -hbMax, hbMax); // Статическая фиксация: гасит остаток скорости и удерживает на любом склоне.
                }
                _rb.AddForceAtPosition(wheelForward * longForce, hit.point, ForceMode.Force); // Тяга/тормоз.
                float lateralForce = Mathf.Clamp(-latSpeed * LateralGrip, -36000f, 36000f); // Боковое трение.
                _rb.AddForceAtPosition(wheelRight * lateralForce, hit.point, ForceMode.Force); // Боковая сила.
                if (!hb && !sb) _spin[i] += fwdSpeed / WheelRadius * dt; // Вращение колеса (на ручнике/рабочем тормозе колёса заблокированы).
            }
            // v1.10: подхват на подъёме без газа и без ручника — гасит скатывание назад на малой скорости (старт на серпантине).
            if (!hb && !sb && !stalled && InputEnabled && groundedCount > 0 && Mathf.Abs(_throttle) < 0.05f && Mathf.Abs(forwardSpeed) < 0.9f)
            {
                float holdF = Mathf.Clamp(-forwardSpeed * HillHoldDamping, -HillHoldForceMax, HillHoldForceMax); // Вязкий подхват: не даёт откатиться, но и не тянет вперёд.
                if (Mathf.Abs(holdF) > 0.5f) _rb.AddForce(fwd * holdF, ForceMode.Force);
            }
            if (groundedCount > 0) // Помощь рулю.
            {
                float speedFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / 1.5f); // На месте не крутимся.
                _rb.AddTorque(up * (_steer * (forwardSpeed >= -0.1f ? 1f : -1f) * speedFactor * 42000f), ForceMode.Force); // Момент рыскания.
            }
        }

        // После физики: визуал колёс и синхронизация ступеней.
        void LateUpdate()
        {
            if (World == null || World.Planet == null || _rb == null) return; // Не готово.
            UpdateRemoteVehicleRotation(Time.unscaledDeltaTime); // v1.68: поворот кузова (Slerp) в LateUpdate ДО камеры водителя/пассажира (PlayerRig order 100).
            SyncStairs(); // Ступени всегда следуют за фургоном.
            Vector3 up = LunarMath.Up(transform.position, World.Planet.Center); // Нормаль.
            Vector3 fwd = LunarMath.Tangent(transform.forward, up).normalized; // Вперёд.
            for (int i = 0; i < 4; i++) // Колёса.
            {
                if (_wheels[i] == null) continue; // Нет колеса.
                Vector3 mount = transform.TransformPoint(_mounts[i]); // Крепление.
                Vector3 wheelForward = Quaternion.AngleAxis(i < 2 ? _steerSmooth : 0f, up) * fwd; // Направление.
                float wheelSide = _mounts[i].x < 0f ? -1f : 1f; // Сторона колеса.
                Vector3 outset = transform.right * (wheelSide * WheelOutset); // Колесо вынесено наружу для открытой подвески и арок.
                Vector3 wheelPos; // Позиция центра колеса.
                if (_grounded[i] && Physics.Raycast(mount, -up, out RaycastHit hit, SuspensionRest, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) // На земле.
                    wheelPos = hit.point + up * WheelRadius + outset; // Центр огромного колеса над землёй, снаружи борта.
                else // В воздухе.
                    wheelPos = mount - up * (SuspensionRest - WheelRadius) + outset; // На отбое подвески.
                // v0.33: визуальный предел сжатия подвески вверх — на кочках шина не проваливается в приподнятую арку и пол кабины (физика не меняется).
                Vector3 wheelLocal = transform.InverseTransformPoint(wheelPos); // В локальных осях кузова.
                if (wheelLocal.y > SuspensionMaxWheelLocalY) { wheelLocal.y = SuspensionMaxWheelLocalY; wheelPos = transform.TransformPoint(wheelLocal); } // Ограничиваем верхнюю точку хода.
                _wheels[i].position = wheelPos; // Ставим колесо (визуальный меш синхронизирован с точкой подвески/GetWorldPose).
                _wheels[i].rotation = Quaternion.LookRotation(wheelForward, up) * Quaternion.Euler(_spin[i] * Mathf.Rad2Deg, 0f, 0f); // Вращение колеса (ограниченный угол руля).
            }
            UpdateSuspension(); // Рычаги и амортизаторы следуют за фактическим положением колёс.
            // v1.37: тряска камеры на мосту убрана; только страховочный возврат камеры, если старое смещение где-то осталось.
            if (_cockpitCamera != null && _bridgeCameraOffsetApplied)
            {
                _cockpitCamera.transform.localPosition = DriverEyeAnchorLocalPosition; _bridgeCameraOffsetApplied = false;
            }
        }
    }
}
