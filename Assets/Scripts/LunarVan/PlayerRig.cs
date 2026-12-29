using System; // Action, события.
using System.Collections; // IEnumerator для возрождения и затемнения.
using System.Collections.Generic; // IReadOnlyList для списка интерактивных точек салона.
using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Новый Input System.
using Unity.Netcode.Components; // v1.68: временное отключение NetworkTransform игрока в кресле.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Режим игрока: пешком, внутри фургона (стоит/ходит) или за рулём.</summary>
    public enum PlayerMode { OnFoot, InVan, Driving }

    /// <summary>
    /// Персонаж от первого лица: движение по сфере, вход в фургон и выход, шлем/HP, инвентарь, сканер, взаимодействия.
    /// </summary>
    [DefaultExecutionOrder(100)] // v1.68: камера/поворот игрока в LateUpdate ПОСЛЕ интерполяции кузова броневика (VanRig -100).
    public class PlayerRig : MonoBehaviour
    {
        // --- Ссылки ---
        public WorldBootstrap World; // Мир.
        public VanRig Van; // Фургон.
        public GameUI UI; // Интерфейс.
        public Inventory Inventory; // Личный инвентарь.
        public PlayerMode Mode { get; private set; } = PlayerMode.OnFoot; // Текущий режим.
        public Camera PlayerCamera => _camera; // Камера игрока (нужна тестам и внешним системам).

        // --- Параметры персонажа ---
        const float Height = 1.8f; // Рост.
        const float Radius = 0.35f; // Радиус капсулы.
        const float EyeHeight = 1.62f; // Высота глаз на открытом воздухе.
        public const float VanEyeHeight = 1.62f; // Высота глаз в салоне равна уличной — при входе камера не прыгает (потолок ~3.25, пол 0.95).
        const float WalkSpeed = 4.0f; // Ходьба, м/с.
        const float SprintSpeed = 5.6f; // Бег, м/с.
        const float Gravity = 8.5f; // Гравитация для персонажа (проще и привычнее лунной: без высоких «прыжков-полётов»).
        const float JumpSpeed = 4.2f; // Импульс прыжка (высота подъёма ~1,04 м, время в воздухе ~1 с).
        const float GroundFollowSmoothTime = 0.055f; // v1.38: сглаживание вертикального следования за рельефом на земле (без дёрганья на неровностях).
        const float GroundFollowMaxPenetration = 0.06f; // v1.38: допустимое проникновение ног под поверхность до мгновенного подъёма.
        const float LookSensitivity = 0.115f; // Чувствительность мыши.

        Camera _camera; // Камера игрока.
        AudioListener _listener; // Слушатель звука (всегда на камере игрока).
        Vector3 _lookForward = Vector3.forward; // Горизонтальное направление взгляда (в касательной плоскости).
        float _pitch; // Наклон головы вверх/вниз.
        Vector3 _velocity; // Сглаженная горизонтальная скорость (мировая).
        float _verticalSpeed; // Вертикальная скорость (вдоль нормали).
        Vector3 _groundSmoothVel; // v1.38: скорость SmoothDamp для плавного вертикального следования за землёй.
        bool _grounded; // Стоим ли на земле.
        Vector3 _vanLocal; // Локальная позиция ног внутри фургона.
        float _vanMoveSpeed; // Скорость шага в салоне (для анимации рук/ног тела).
        PlayerBody _body; // Видимое тело персонажа (руки, ноги, корпус при взгляде вниз; в рюкзаке — отдельная копия).
        public HealthSystem Health { get; private set; } // Система здоровья: кислород, радиация, фильтр, безопасная зона, гибель.
        public event Action<DamageCause> OnPlayerDied; // Событие гибели игрока (причина) — для внешних систем/тестов.
        public bool IsDead => _dead; // v1.15: игрок окончательно погиб в текущем забеге (респавна на чекпоинте нет).
        public bool IsDriving => Mode == PlayerMode.Driving; // v1.56: игрок за рулём (Space = рабочий тормоз, подъём из ragdoll отключён).
        public bool IsRespawning => _dead || _respawning; // Совместимость для систем, останавливающих шаги/анимации при гибели (v1.15: респавна нет, только финальная смерть).
        public bool IsGrounded => _grounded; // Стоит ли игрок на поверхности (для FootstepSystem).
        public FootstepSystem Footsteps { get; private set; } // Система шагов по поверхностям (реголит/металл/кабина).
        public HandItemVisualizer HandItems { get; private set; } // Предметы в руках от 1-го лица / для сети (v0.22).
        public PlayerBody Body => _body; // 3D-модель персонажа (для HandItemVisualizer/сети).
        public float MoveSpeed => Mode == PlayerMode.OnFoot ? _velocity.magnitude : _vanMoveSpeed; // Скорость для анимации/покачивания предмета.
        public bool IsSprinting => Mode == PlayerMode.OnFoot && _grounded && _velocity.magnitude > 4.4f; // Бег на Shift (для Animator/шагов).
        public int JumpCount { get; private set; } // Сколько прыжков совершено (для сети/тестов).
        public int LandCount { get; private set; } // Сколько приземлений (для сети/тестов).
        public SurfaceType LastLandingSurface { get; private set; } // Поверхность последнего приземления (звук по поверхности).
        public int MiningHitCount { get; private set; } // v0.23: сколько ударов/тиков нанесено по кристаллическим жилам.
        public CrystalVein LastMinedVein { get; private set; } // v0.23: последняя добытая жила.
        public bool MiningHeld { get; private set; } // v0.23: удерживается ли ЛКМ и активна ли добыча.
        bool _miningHoldSimulated; // v0.56: программное удержание ЛКМ (автотесты в batchmode, где нет реальной мыши).
        // v0.56: включить/выключить имитацию зажатой ЛКМ для добычи (используется PlayMode-тестом микровибрации резака).
        public void SetMiningHoldSimulated(bool held) { _miningHoldSimulated = held; }
        public bool LaserBeamActive => _miningFx != null && _miningFx.BeamVisible; // v0.23: виден ли лазерный луч резака.
        public bool MiningAimActive => _miningAimActive; // v0.80: активна ли точная наводка резака на точку попадания Raycast.
        public Vector3 MiningAimPoint => _miningAimPoint; // v0.80: мировая точка попадания луча из центра камеры.
        public int MiningSparksEmitted => _miningFx != null ? _miningFx.SparksEmitted : 0; // v0.23: счётчик искр инструмента.
        public DamageCause LastDeathCause { get; private set; } // Причина последней гибели.
        public int DeathCount => Health != null ? Health.DeathCount : 0; // Сколько раз игрок погиб.
        AudioSource _sfx; // Источник процедурных звуков игрока (удушье, радиация).
        AudioClip _suffClip, _radClip; // Клипы: удушье/вахум и щелчки Гейгера.
        internal float _hp = 100f; // Здоровье (основное хранилище для HealthSystem; internal — для тестов через рефлексию).
        internal bool _helmetOn = true; // Надет ли шлем (синхронизируется со слотом экипировки «Голова»).
        internal float _oxygen = 100f; // Заряд баллона кислорода (0..100%).
        internal int _filterHost; // Где активен фильтр от радиации: 0 — нет, 1 — прямое использование, 2 — в шлеме, 3 — в рюкзаке.
        internal float _filterCharge; // Остаток ресурса защиты фильтра (0..100%).
        bool _warnedOxygenLow, _warnedOxygenEmpty; // Предупреждения о низком/пустом кислороде (чтобы не спамить).
        public const float OxygenPerCrystal = 45f; // Сколько процентов кислорода даёт один кристалл при заправке.
        public float Oxygen => _oxygen; // Абсолютный заряд баллона 0..100.
        public float OxygenPercent => Mathf.Clamp01(_oxygen / 100f); // Доля заряда 0..1.
        public int FilterHost => _filterHost; // Где установлен фильтр (0/1/2/3).
        public float FilterCharge => _filterCharge; // Остаток ресурса фильтра 0..100.
        public bool FilterActive => _filterHost != 0 && _filterCharge > 0f; // Работает ли фильтр сейчас.
        public bool HelmetEquipped => true; // v1.20: шлем — неотъемлемая часть скафандра, всегда надет (визуальный слот «Голова»).
        public bool JacketEquipped => true; // v1.38: скафандр — неотъемлемая часть модели (как шлем), всегда надет.
        public bool BackpackEquipped => Inventory != null && EquipmentRules.IsBackpack(Inventory.EquippedId((int)EquipmentSlot.Backpack)); // Надет ли рюкзак с баллоном.
        bool _respawning; // Совместимость (в v1.15 не используется для респавна; всегда false).
        bool _dead; // v1.15: окончательная гибель в текущем забеге — ввод/движение/здоровье отключены до перезапуска экспедиции.
        public const float FallDamageThresholdSpeed = 13f; // v1.15: скорость удара о землю (м/с), ниже которой падение безопасно (совместимость/импульс ragdoll).
        public const float FallDamagePerMps = 7f; // v1.15: совместимость/импульс ragdoll (урон теперь строго по высоте).
        // v1.72: урон от падения считается строго по реальной разнице высот (fallStartY - landY), а не по airTime/скорости.
        public const float SafeFallHeight = 4.5f; // Безопасная высота падения, м (урон 0, ragdoll не включается).
        public const float FatalFallHeight = 15f; // Выше этой высоты — смертельное падение (100 HP, смерть).
        public const float FallDamagePerMeter = 9.5f; // Урон за каждый метр сверх безопасной высоты: RoundToInt((h - 4.5) * 9.5).
        float fallStartY; // v1.72: высота начала/верхней точки падения (обновляется максимумом, пока игрок в воздухе).
        bool isFalling; // v1.72: идёт ли трекинг падения (только на стороне владельца).
        public float FallStartY => fallStartY; // Для тестов/отладки.
        public bool IsFalling => isFalling; // Для тестов/отладки.
        public float LastFallHeight { get; private set; } // Последняя реальная высота падения (м).
        public int LastFallDamage { get; private set; } // Последний рассчитанный урон от падения.
        bool IsOwnerCharacter => World == null || World.Player == this; // v1.72: трекинг падения строго на стороне владельца (локальный PlayerRig).
        float _scanCooldown; // Остаток перезарядки сканера.
        readonly UnityEngine.InputSystem.Controls.KeyControl[] _quickDigitKeys = new UnityEngine.InputSystem.Controls.KeyControl[5]; // v1.11: кэш клавиш 1–5 (без new[] в HandleQuickSlots каждый кадр).
        bool _quickKeysInit; // Кэш клавиш инициализирован.
        float _footPromptTimer; // v1.11: таймер опроса подсказки мира (0.15 с) — без Raycast/строк в каждом кадре.
        Vector3 _spawnPos, _spawnUp, _spawnFwd; // Точка старта (для аварийного возврата).

        public const float VanFloor = 0.95f; // Высота пола салона в локальных координатах фургона.
        const float VanHalfWidth = 1.43f; // Половина доступной ширины расширенного салона (+0.25 м с каждой стороны).
        const float VanZMin = -2.60f; // Дальше назад — кухня/шкаф (не заходим).
        const float VanZMax = 2.80f; // Дальше вперёд — приборная панель.
        const float CabinPlayerRadius = 0.24f; // v1.37: радиус персонажа при скольжении по твёрдым коллайдерам салона (свободно проходит в проход ~0.65 м между креслами).
        bool _passengerSeated; // Сидит ли игрок на месте переднего пассажира (Raycast-E по креслу).
        HeadBobController _headBob; // v0.98: покачивание камеры от первого лица в такт шагам (выкл. в Idle/прыжке/кресле).
        bool _jumpAnimPending, _landAnimPending; // Одноразовые триггеры Animator Jump/Land (v0.22).
        MiningToolFx _miningFx; // v0.23: луч/искры/звук ручного инструмента добычи.
        float _mineTick; // v0.23: таймер следующего тика добычи.
        string _miningToolId = ""; // v0.23: id инструмента в руках во время добычи.
        Vector3 _miningAimPoint; Color _miningBeamColor = Color.cyan; bool _miningAimActive; // v0.80: точка попадания Raycast и цвет луча для прицеливания инструмента.
        public const float LaserAimMaxRange = 3f; // v1.38: максимальная длина луча лазерного резака строго 3 м.
        public const float HandToolAimMaxRange = 6.5f; // Дальность кирки/взгляда по жиле (не лазерный луч).
        public const float DriverMaxPitchUpDegrees = 75f; // v0.87: водитель свободно смотрит вверх на потолочную панель бронешторок (75° над горизонтом).
        public const float PassengerMaxPitchUpDegrees = 75f; // v0.87: передний пассажир/стоящий в салоне — тот же предел подъёма взгляда вверх 75°.
        public const float VanMaxPitchDownDegrees = 80f; // v0.87: предел взгляда вниз в салоне (без изменений).
        int _laserBeamSyncedFrame = -1; // v0.81: кадр последней синхронизации LineRenderer в LateUpdate.
        int LaserAimMask => (1 << Layers.Terrain) | (1 << Layers.Prop) | (1 << Layers.Van) | (1 << Layers.WheelBody); // v0.81: слои мира для центрального Raycast лазера.
        float _fuseHoldTime; // Удержание E на щитке предохранителей (сброс сбоев без ремкомплекта).
        const float FuseHoldSeconds = 1.2f; // Сколько держать E для сброса электроники.
        float _driveYaw; // Поворот головы водителя влево-вправо.
        float _drivePitch; // Наклон головы водителя вверх-вниз.
        // v1.21: вид от третьего лица (L) — пешком (орбитальная камера с коллизией) и в кресле водителя/пассажира (обзорная камера строго в салоне).
        public const float ThirdPersonDistance = 3.2f; // Дистанция орбитальной камеры пешком, м.
        public const float ThirdPersonHeightOffset = 1.6f; // Смещение точки орбиты/камеры по высоте от ног, м.
        public const float ThirdPersonPitchMin = -35f; // Нижний предел наклона камеры 3-го лица, градусы.
        public const float ThirdPersonPitchMax = 70f; // Верхний предел наклона камеры 3-го лица, градусы.
        public const float ThirdPersonCollisionRadius = 0.28f; // Радиус SphereCast камеры 3-го лица, м.
        public const float CabinOrbitRadius = 1.25f; // Малый радиус орбиты камеры в салоне (0.9–1.3 м).
        public static readonly Vector3 CabinOrbitCenterLocal = new Vector3(0f, 2.10f, 1.75f); // Центр вращения между передними креслами на высоте груди (v1.22: +0.14 м вместе с посадкой).
        public static readonly Vector3 CabinCameraBoundsMin = new Vector3(-1.30f, 1.18f, -2.25f); // Жёсткие внутренние границы салона (min).
        public static readonly Vector3 CabinCameraBoundsMax = new Vector3(1.30f, 3.08f, 2.58f); // Жёсткие внутренние границы салона (max).
        const float CabinDefaultPitch = -15f; // Стартовый наклон обзорной камеры в кресле.
        static float CabinDefaultYawFor(bool driving) => driving ? 225f : 135f; // Стартовый yaw: спереди-сбоку со стороны противоположного кресла — сидящий персонаж и руль хорошо видны.
        public static readonly Vector3 SeatedBodyRootLocal = new Vector3(-0.68f, 1.27f, 1.95f); // v1.29: визуальный корень водителя вслед за якорем (+0.03 вверх, +0.07 вперёд от v1.28).
        public static readonly Vector3 PassengerBodyRootLocal = VanRig.PassengerBodyRootLocalPosition; // v1.54: корень сидящего пассажира сдвинут вперёд (2.02) — спина/ранец не проваливаются в кресло.
        public const float DriverRootY = VanFloor + 0.14f; // v1.22: локальная высота посадки водителя поднята на +0.14 м.
        const float DriverEyeY = 2.89f; // v1.22/v1.28/v1.29: высота глаз водителя/пассажира (2.86 + 0.03) — база посадочной точки.
        bool _thirdPersonView; // Текущий вид: false — 1-е лицо (по умолчанию), true — 3-е лицо (L).
        Vector3 _bodyForward = Vector3.forward; // Горизонтальное направление корпуса (в 3-м лице плавно доворачивается к движению/прицелу).
        float _cabinYaw, _cabinPitch; // Орбита камеры в салоне (yaw 360°, pitch -35..+70).
        float _emoteUntil; // Короткий показ эмоции (клавиша Radio, по умолчанию B) — персонаж виден целиком в скафандре со шлемом.
        public bool EmoteActive => Time.time < _emoteUntil; // Активна ли эмоция (клавиша Radio, по умолчанию B).
        // --- v1.45: выброс активного предмета из руки удержанием Q (1.0 с, шкала под прицелом) ---
        public const float DropHoldSeconds = 1.0f; // Сколько держать Q для полного заряда броска.
        public const float MinThrowForce = 2.2f; // v1.50: минимальная сила броска (короткое нажатие Q — предмет падает рядом).
        public const float MaxThrowForce = 10.5f; // v1.50: максимальная сила броска при 100% заряда.
        public const float ThrowForwardSpeed = MaxThrowForce; // Совместимость с v1.48 (полный заряд).
        public const float ThrowUpImpulse = 1.5f; // v1.48: небольшой вертикальный импульс вверх при броске.
        float _dropHoldTime; // Накопленное время удержания Q (0..1 с).
        bool _dropHoldActive; // Идёт ли сейчас заряд броска (шкала видна).
        public bool DropHoldActive => _dropHoldActive; // Идёт ли удержание Q (для тестов/отладки).
        public float DropHoldProgress => _dropHoldActive ? Mathf.Clamp01(_dropHoldTime / DropHoldSeconds) : 0f; // Прогресс шкалы 0..1.
        // --- v1.65: кооп-реанимация погибшего напарника удержанием E рядом с телом ---
        public const float ReviveRadius = 2.5f; // Радиус появления подсказки/начала реанимации, м.
        public const float ReviveBreakRadius = 3.0f; // При отходе дальше 3.0 м прогресс сбрасывается.
        public const float ReviveHoldSeconds = 3.0f; // Время удержания E до 100%, сек.
        public const float ReviveAimDot = 0.20f; // Минимальное совпадение взгляда с направлением на тело (наводит взглядом).
        public const float ReviveHealthPercent = 0.40f; // Стартовое здоровье после воскрешения (40%).
        public const float ReviveOxygenPercent = 0.60f; // Стартовый кислород после воскрешения (60%).
        CoopPlayerNetwork _reviveTarget; float _reviveHoldTime; bool _reviveSuppressInteract; bool _reviveUiShown; // Цель/прогресс/подавление E/видимость подсказки.
        public bool RevivePromptVisible => _reviveUiShown; // Показана ли подсказка реанимации (для тестов/отладки).
        public float ReviveProgress01 => Mathf.Clamp01(_reviveHoldTime / ReviveHoldSeconds); // Прогресс шкалы реанимации 0..1.
        public CoopPlayerNetwork ReviveTarget => _reviveTarget; // Текущая цель реанимации (для тестов).
        public bool IsReviving => _reviveHoldTime > 0f; // Идёт ли удержание E (для тестов).
        // --- v1.46: комедийный Ragdoll (тряпичная кукла / падение сосиской) ---
        public bool IsRagdoll { get; private set; } // Активен ли ragdoll у локального игрока.
        public RagdollController Ragdoll => _ragdoll; // Контроллер 11 костей (для тестов/сети).
        public RagdollTrigger LastRagdollTrigger { get; private set; } // Причина текущего/последнего падения.
        public Vector3 RagdollImpulse { get; private set; } // Импульс, приложенный при входе в ragdoll (синхронизируется в коопе).
        public bool RagdollPromptVisible { get; private set; } // Показана ли подсказка «[Пробел] Встать» (после 2.0 с).
        public bool RagdollPromptShown { get; private set; } // Показывалась ли подсказка в текущем падении.
        public bool CanStandUpFromRagdoll => IsRagdoll && _ragdoll != null && _ragdoll.CanStandUp; // Прошло ли 2.0 с.
        RagdollController _ragdoll; // Ссылка на контроллер тела.
        CharacterController _controller; // Если на корне есть CharacterController — отключается на время ragdoll/кресла.
        // --- v1.68: жёсткая локальная привязка игрока в кресле к якорю внутри броневика ---
        Transform _seatAnchor; Vector3 _seatLocalOffset; NetworkTransform[] _seatDisabledNetTransforms; // Якорь кресла, локальное смещение, отключённые NetworkTransform.
        public bool IsInVehicle => Mode == PlayerMode.Driving || (Mode == PlayerMode.InVan && _passengerSeated); // Сидит в кресле водителя или пассажира.
        public bool IsAttachedToSeatAnchor => _seatAnchor != null; // Привязан ли transform к якорю кресла (локально внутри броневика).
        Vector3 _ragdollCamPos, _ragdollCamForward; Quaternion _ragdollCamRot; // Плавный обзор от 3-го лица над телом.
        public bool ThirdPersonView => _thirdPersonView; // Текущий вид (L).
        public bool ThirdPersonCabin => _thirdPersonView && IsSeated && Van != null; // 3-е лицо в кресле водителя/пассажира.
        public bool ThirdPersonOnFoot => (_thirdPersonView || EmoteActive) && Mode == PlayerMode.OnFoot; // 3-е лицо пешком.
        public bool ThirdPersonCameraActive => ThirdPersonOnFoot || ThirdPersonCabin; // Активна ли камера 3-го лица.
        public float ThirdPersonOrbitPitch => _pitch; // Текущий наклон орбиты пешком.
        public float CabinOrbitYaw => _cabinYaw; // Текущий yaw кабинной орбиты.
        public float CabinOrbitPitch => _cabinPitch; // Текущий pitch кабинной орбиты.
        public const float FirstPersonCameraForwardOffset = 0.16f; // v1.47: локальная камера 1-го лица вынесена вперёд по +Z на уровень глаз перед лицом.
        public const float FirstPersonTorsoBackPitchThreshold = 35f; // v1.47: при взгляде вниз (Pitch > 35°) туловище слегка отодвигается назад.
        public const float FirstPersonTorsoBackDistance = 0.12f; // v1.47: сдвиг туловища назад при взгляде вниз, м.
        Transform _firstPersonCameraAnchor; // v1.47: FirstPersonCameraAnchor (локальная точка камеры 1-го лица).
        float _firstPersonTorsoBack; // v1.47: текущий плавный сдвиг туловища назад 0..0.12 м.
        public Transform FirstPersonCameraAnchor => _firstPersonCameraAnchor; // Доступ для тестов/отладки.
        public float FirstPersonTorsoBack => _firstPersonTorsoBack; // Текущий сдвиг туловища назад (м).
        public void SetThirdPersonView(bool on) { bool was = _thirdPersonView; _thirdPersonView = on; if (on) { if (IsSeated) { _cabinYaw = CabinDefaultYawFor(Mode == PlayerMode.Driving); _cabinPitch = CabinDefaultPitch; } else if (Mode == PlayerMode.OnFoot) { _pitch = Mathf.Clamp(_pitch, ThirdPersonPitchMin, ThirdPersonPitchMax); _bodyForward = _lookForward.sqrMagnitude > 1e-4f ? _lookForward : transform.forward; } } ApplySeatCameraMode(); if (Mode == PlayerMode.Driving && !ThirdPersonCabin) { if (_body != null) { _body.SetFirstPerson(true); if (_body.gameObject.activeSelf) _body.gameObject.SetActive(false); } } UpdateCameraTransform(); if (UI != null && was != on) UI.Toast(on ? "Вид от третьего лица (L)" : "Вид от первого лица (L)", 1.5f); } // Переключение вида (L / тесты).
        // v1.21: выбор активной камеры для текущей позы (водитель: CockpitCamera в 1-м лице / камера игрока в 3-м; пассажир/пешком — камера игрока).
        void ApplySeatCameraMode()
        {
            if (Van == null) { if (_camera != null) _camera.enabled = true; return; }
            bool cabinThird = ThirdPersonCabin; // 3-е лицо в кресле.
            if (Mode == PlayerMode.Driving)
            {
                if (Van.CockpitCamera != null) Van.CockpitCamera.enabled = !cabinThird; // Руль/кабина: 1-е лицо — штатная CockpitCamera, 3-е — камера игрока.
                if (_camera != null) _camera.enabled = cabinThird;
                if (_listener != null) _listener.enabled = true;
            }
            else
            {
                if (Van.CockpitCamera != null) Van.CockpitCamera.enabled = false;
                if (_camera != null) _camera.enabled = true;
                if (_listener != null) _listener.enabled = true;
            }
        }

        // Создаёт игрока: корень, камеру, слушатель, компонент логики.
        public static PlayerRig Create(Transform parent, WorldBootstrap world, Inventory inventory)
        {
            GameObject root = new GameObject("Player"); // Корневой объект игрока (позиция = ноги).
            root.transform.SetParent(parent, false); // В контейнер.
            PlayerRig p = root.AddComponent<PlayerRig>(); // Логика.
            p.World = world; p.Inventory = inventory; p.UI = world.UI; // Ссылки.
            GameObject anchorGo = new GameObject("FirstPersonCameraAnchor"); // v1.47: локальная точка камеры 1-го лица перед глазами.
            anchorGo.transform.SetParent(root.transform, false); anchorGo.transform.localPosition = new Vector3(0f, EyeHeight, FirstPersonCameraForwardOffset); // +0.16 м вперёд по +Z.
            p._firstPersonCameraAnchor = anchorGo.transform; // Запоминаем.
            GameObject camGo = new GameObject("PlayerCamera"); // Камера.
            camGo.transform.SetParent(anchorGo.transform, false); // Дочерняя якорю 1-го лица.
            camGo.transform.localPosition = Vector3.zero; camGo.transform.localRotation = Quaternion.identity; // В точке якоря.
            Camera cam = camGo.AddComponent<Camera>(); // Компонент камеры.
            cam.fieldOfView = 78f; // Угол обзора.
            cam.nearClipPlane = 0.05f; // Ближняя плоскость.
            cam.farClipPlane = 16000f; // Дальняя — видеть небо и планеты.
            cam.depth = 1; // Основная камера.
            cam.cullingMask &= ~(1 << Layers.Preview); // Не рисуем служебную сцену предпросмотра из рюкзака.
            cam.useOcclusionCulling = true; // Occlusion Culling: отсечение скрытых за рельефом/объектами мешей (вместе с рантайм-окклюзией декора).
            p._camera = cam; // Запоминаем.
            p._listener = camGo.AddComponent<AudioListener>(); // Слушатель звука.
            p._body = PlayerBody.Create(root.transform, "CharacterBody", false); // Типовое тело от первого лица (голова скрыта).
            p._ragdoll = p._body.Ragdoll; p._controller = root.GetComponent<CharacterController>(); // v1.46: контроллер ragdoll и опциональный CharacterController.
            p._body.SetFirstPerson(true); // Включаем режим первого лица.
            p._body.SetWorld(world); // v0.26: мир для затухания ника в бурю.
            p._body.ApplyProfile(CharacterProfile.Current, false); // v0.26: внешность/одежда из профиля игрока (без ника над головой).
            p.InitHealthAndAudio(); // Система здоровья (HealthSystem) и процедурные звуки удушья/радиации.
            p.Footsteps = root.AddComponent<FootstepSystem>(); // Система шагов: Raycast вниз, 3 типа поверхностей, разброс тона 0.92–1.08.
            p.Footsteps.Initialize(p); // Локальный 2D-источник шагов (группа SFX) + API для удалённых игроков (3D).
            p._body.SetFootstepOwner(p.Footsteps); // v1.01: Animation Event OnFootstep на CharacterBody → FootstepSystem локального игрока.
            p._headBob = root.AddComponent<HeadBobController>(); p._headBob.Initialize(p, cam); // v0.98: Camera Head Bobbing в такт шагам.
            p.HandItems = root.AddComponent<HandItemVisualizer>(); // v0.22: 3D-предмет в руке от 1-го лица и сокет для 3-го лица.
            p.HandItems.InitializeLocal(p, cam, p._body); // FirstPersonHandSocket на камере, ThirdPersonHandSocket на кисти (выключен локально).
            p._miningFx = root.AddComponent<MiningToolFx>(); // v0.23: лазерный луч/искры/звук инструментов добычи (SFX-группа).
            p._miningFx.Initialize(p, cam); // Создаём эффекты инструмента.
            Cursor.lockState = CursorLockMode.Locked; // Прячем курсор и фиксируем его в центре.
            Cursor.visible = false; // Курсор не виден (UI управляется клавиатурой).
            return p; // Возвращаем игрока.
        }

        // v0.58: сборка игрока в Edit Mode для Editor-запекания префаба Assets/Prefabs/Player.prefab (без рантайм-мира/сети).
        public static GameObject BuildPrefabInEditor(Transform parent)
        {
            GameObject root = new GameObject("Player"); root.transform.SetParent(parent, false); // Корень (позиция = ноги).
            PlayerRig p = root.AddComponent<PlayerRig>(); // Логика.
            p.World = null; p.Inventory = new Inventory(); p.Inventory.EquipStarterGear(); p.UI = null; // Инвентарь со стартовым снаряжением (5 слотов экипировки).
            GameObject anchorGo = new GameObject("FirstPersonCameraAnchor"); anchorGo.transform.SetParent(root.transform, false); anchorGo.transform.localPosition = new Vector3(0f, EyeHeight, FirstPersonCameraForwardOffset); p._firstPersonCameraAnchor = anchorGo.transform; // v1.47: якорь камеры 1-го лица (+0.16 м вперёд).
            GameObject camGo = new GameObject("PlayerCamera"); camGo.transform.SetParent(anchorGo.transform, false); camGo.transform.localPosition = Vector3.zero; camGo.transform.localRotation = Quaternion.identity; // Камера в якоре.
            Camera cam = camGo.AddComponent<Camera>(); cam.fieldOfView = 78f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 16000f; cam.depth = 1; cam.cullingMask &= ~(1 << Layers.Preview); cam.useOcclusionCulling = true; // Параметры.
            p._camera = cam; p._listener = camGo.AddComponent<AudioListener>(); // Ссылки.
            p._body = PlayerBody.Create(root.transform, "CharacterBody", false); // Тело со скелетом/Animator/RightHandSocket.
            p._ragdoll = p._body.Ragdoll; p._controller = root.GetComponent<CharacterController>(); // v1.46: контроллер ragdoll (в Edit Mode скелет не строится, привяжется в Play Mode).
            p._body.SetWorld(null); p._body.SetFirstPerson(true); p._body.ApplyProfile(CharacterProfile.Current, false); // Первое лицо, профиль.
            try { p.InitHealthAndAudio(); } catch (Exception e) { Debug.LogWarning("[LunarBake] PlayerRig.InitHealthAndAudio пропущен в Edit Mode: " + e.Message); } // Здоровье/звук — если доступно.
            try { p.Footsteps = root.AddComponent<FootstepSystem>(); p.Footsteps.Initialize(p); } catch (Exception e) { Debug.LogWarning("[LunarBake] FootstepSystem пропущен в Edit Mode: " + e.Message); } // Шаги.
            if (p._body != null && p.Footsteps != null) p._body.SetFootstepOwner(p.Footsteps); // v1.01: Animation Event OnFootstep → FootstepSystem.
            try { p._headBob = root.AddComponent<HeadBobController>(); p._headBob.Initialize(p, cam); } catch (Exception e) { Debug.LogWarning("[LunarBake] HeadBobController пропущен в Edit Mode: " + e.Message); } // v0.98: покачивание камеры.
            p.HandItems = root.AddComponent<HandItemVisualizer>(); p.HandItems.InitializeLocal(p, cam, p._body); // Сокет правой руки и модель предмета.
            try { p._miningFx = root.AddComponent<MiningToolFx>(); p._miningFx.Initialize(p, cam); } catch (Exception e) { Debug.LogWarning("[LunarBake] MiningToolFx пропущен в Edit Mode: " + e.Message); } // Эффекты резака.
            try // v1.41: NetworkObject + клиент-авторитетный NetworkTransform + NetworkAnimator (Animator тела) + CoopPlayerNetwork.
            {
                root.AddComponent<Unity.Netcode.NetworkObject>();
                ClientNetworkTransform cnt = root.AddComponent<ClientNetworkTransform>(); cnt.AuthorityMode = Unity.Netcode.Components.NetworkTransform.AuthorityModes.Owner; cnt.Interpolate = true; cnt.InLocalSpace = false;
                Unity.Netcode.Components.NetworkAnimator na = root.AddComponent<Unity.Netcode.Components.NetworkAnimator>(); na.Animator = p._body != null ? p._body.AnimatorComponent : root.GetComponentInChildren<Animator>(true); na.AuthorityMode = Unity.Netcode.Components.NetworkAnimator.AuthorityModes.Owner;
                root.AddComponent<CoopPlayerNetwork>();
            } catch (Exception e) { Debug.LogWarning("[LunarBake] Сетевые компоненты Player.prefab пропущены в Edit Mode: " + e.Message); }
            return root; // Готовый объект для сохранения в префаб.
        }

        // Ставит игрока в стартовую точку.
        public void SpawnAt(Vector3 pos, Vector3 up, Vector3 forward)
        {
            Quaternion spawnFwdRot = Quaternion.LookRotation(LunarMath.Tangent(forward, up).sqrMagnitude > 0.0001f ? LunarMath.Tangent(forward, up).normalized : Vector3.forward, up); // v1.68: поза спавна.
            if (IsAttachedToSeatAnchor || transform.parent != null) DetachFromSeatAnchor(pos, spawnFwdRot); // v1.68: снимаем привязку к якорю кресла при новом спавне.
            Mode = PlayerMode.OnFoot; // Пешком.
            transform.position = pos; // Позиция ног.
            ResetFallTracking(); // v1.72: новый спавн — трекинг падения сброшен.
            _spawnPos = pos; _spawnUp = up; _spawnFwd = forward; // Запоминаем точку старта.
            _lookForward = LunarMath.Tangent(forward, up).normalized; // Направление взгляда вдоль дороги.
            if (_lookForward.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(_lookForward, up); // v0.94: корень/контроллер смотрит туда же, куда визуал (+Z), без рассинхрона для сети и сохранений.
            _pitch = 0f; _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; // Сбрасываем скорости.
            _passengerSeated = false; _fuseHoldTime = 0f; // Сброс посадки на кресло пассажира и удержания щитка.
            _jumpAnimPending = false; _landAnimPending = false; // Сброс триггеров анимации прыжка/приземления.
            _hp = 100f; _dead = false; _respawning = false; _oxygen = 100f; _filterHost = 0; _filterCharge = 0f; _warnedOxygenLow = false; _warnedOxygenEmpty = false;
            _thirdPersonView = false; _cabinYaw = 0f; _cabinPitch = 0f; _bodyForward = _lookForward; // v1.21: старт всегда с 1-го лица. // v1.15: новый забег/загрузка — игрок снова жив, полное здоровье, чистый баллон.
            RestoreDeathVisuals(); // v1.15: возвращаем тело/руки/шаги/эффекты после возможной гибели и снимаем блокировку ввода фургона.
            EnsureSuitOn(); // На новом месте гарантированно надеваем шлем/куртку/штаны/обувь/рюкзак, если они лежат в рюкзаке.
            _helmetOn = true; // v1.20: шлем всегда надет.
            _grounded = true; // Считаем, что стоим на земле; первый кадр притянет к поверхности.
            if (Physics.Raycast(pos + up * 2f, -up, out RaycastHit snapHit, 4f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) transform.position = snapHit.point + up * 0.03f; // Сразу ставим ноги на реальный меш рельефа (зазор строго по вертикали).
            if (Van != null) { Van.SetDrivingView(false); Van.InputEnabled = false; Van.SetParked(true); } // Выключаем вид из кабины, фургон на стоянке.
            if (Health != null) Health.ResetState(); // Сбрасываем радиацию/удушье/эффекты (новая экспедиция/старт).
            _camera.enabled = true; _listener.enabled = true; // Включаем камеру игрока.
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; // Курсор снова захвачен.
            UpdateCameraTransform(); // Ставим камеру.
            IsRagdoll = false; RagdollPromptShown = false; RagdollPromptVisible = false; LastRagdollTrigger = RagdollTrigger.None; RagdollImpulse = Vector3.zero; // v1.46: новый спавн — не в ragdoll.
            _firstPersonTorsoBack = 0f; if (_body != null) _body.SetFirstPersonEyeLocalZ(0.40f); // v1.47: сброс сдвига туловища/якоря камеры.
            if (UI != null) { UI.SetRagdollPrompt(false); UI.SetReviveProgress(0f, false); } // Прячем подсказку подъёма/шкалу реанимации.
            _reviveHoldTime = 0f; _reviveTarget = null; _reviveSuppressInteract = false; _reviveUiShown = false; // v1.65: сброс реанимации при новом спавне.
            if (_controller != null) _controller.enabled = true; // CharacterController снова активен.
        }

        // Возвращает нормаль планеты в текущей точке (без мира — собственная ось «вверх»).
        Vector3 Up => World != null && World.Planet != null ? LunarMath.Up(transform.position, World.Planet.Center) : (transform.up.sqrMagnitude > 0.01f ? transform.up.normalized : Vector3.up);

        // Маска препятствий для капсульного движения: земля, фургон, декор.
        int MoveMask => (1 << Layers.Terrain) | (1 << Layers.Van) | (1 << Layers.Prop) | (1 << Layers.WheelBody); // Всё, что может быть препятствием (v0.50: + колёса броневика).
        int ObstacleMask => (1 << Layers.Van) | (1 << Layers.Prop) | (1 << Layers.WheelBody); // Только твёрдые объекты (рельеф обрабатываем отдельно; v0.50: + колёса).

        // Главный цикл: модалки, ввод, перемещение, здоровье, подсказки.
        void Update()
        {
            if (World == null || World.Planet == null) return; // Мир ещё не готов.
            // v0.41: единый курсор по глобальному флагу UI — пока открыт рюкзак/верстак/карта/записка/пауза/экран поражения, курсор строго свободен и виден;
            // в режиме наблюдателя UI нет — курсор захватывается для орбитального обзора (SpectatorOrbitalCamera).
            GameUI.ApplyCursorState(GameUI.IsAnyUIOpen);
            if (UI != null) UI.SetDrivingCleanHud(Mode == PlayerMode.Driving); // v1.51: за рулём прячем прицел и все подсказки (чистое лобовое стекло).
            if (IsRagdoll) { ResetReviveInteraction(); if (PauseMenu.Instance == null || !PauseMenu.Instance.IsOpen) UpdateRagdoll(Time.deltaTime); return; } // v1.46: валяемся — только таймер 2.0 с, подсказка и подъём по Пробелу.
            if (_dead) { CancelDropHold(); ResetReviveInteraction(); return; } // v1.15: окончательная гибель — PlayerRig больше не управляется; экран поражения/орбитальный наблюдатель ведёт DeathSystem.
            if (_respawning) { CancelDropHold(); ResetReviveInteraction(); return; } // Совместимость.
            if (GameUI.IsAnyUIOpen) ResetReviveInteraction(); // v1.65: в открытом UI реанимация не идёт/шкала скрыта.
            if (WakeUpCutscene.BlocksGameplay || SummitFinaleCutscene.BlocksGameplay) // v1.23/v1.25: вступительная или финальная катсцена (и окно итогов) сами ведут камеру и тело; управление заблокировано.
            {
                CancelDropHold(); ResetReviveInteraction(); // v1.45/v1.65: в катсцене выброс/реанимация недоступны.
                UI.ShowPrompt(""); // Без подсказок.
                Vector3 cup = Up; Vector3 cp = transform.position; // Аккуратно прижимаем ноги к рельефу, чтобы после катсцены не было скачка камеры.
                if (TrySnapToGround(cp, cup, 1.6f, out Vector3 cgp, out Vector3 cgn) && Vector3.Angle(cgn, cup) <= 52f) { transform.position = cgp; _grounded = true; _verticalSpeed = 0f; }
                UpdateCameraTransform(); // Штатная поза камеры 1-го лица (её использует катсцена как конечную точку).
                return;
            }
            float dt = Time.deltaTime; // Шаг кадра.
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) // v1.14: меню открыто — ввод/обзор заблокированы, но физика гравитации продолжается (v1.67).
            {
                CancelDropHold(); ResetReviveInteraction(); // v1.45/v1.65: в паузе удержание Q/реанимация сбрасываются.
                UI.ShowPrompt(""); // Подсказка мира скрыта.
                if (Time.timeScale > 0f) // В коопе/настройках мир идёт в реальном времени — гравитация и здоровье продолжаются.
                {
                    UpdatePausedGravity(dt); // v1.67: не зависаем в воздухе при ESC в прыжке — только вертикальная гравитация, без ввода.
                    UpdateFallTracking(); // v1.72: приземление на паузе тоже считает высоту падения.
                    UpdateHealthAndStatus(dt); // Кислород/радиация/HP локального героя продолжают считаться.
                }
                return; // Ввод, движение и обзор не обрабатываем до закрытия меню.
            }
            if (_scanCooldown > 0f) _scanCooldown -= dt; // Тикает перезарядка сканера.

            // 1. Если открыта записка — E/Esc закрывают её, остальной ввод игнорируется.
            if (UI.NoteOpen) // Записка открыта.
            {
                CancelDropHold(); // v1.45: удержание Q сбрасывается.
                UI.ShowPrompt(""); // Прячем подсказку мира.
                if (KeyPressed(Keyboard.current != null ? Keyboard.current.eKey : null) || KeyPressed(Keyboard.current != null ? Keyboard.current.escapeKey : null)) UI.CloseNote(); // Закрыть.
                UpdateHealthAndStatus(dt); // Здоровье продолжает идти.
                return; // Ввод заблокирован.
            }
            // 1б. Окно крафта (верстак): E/Esc закрывает его в CraftingSystem.Update; здесь блокируем обзор, движение и другие действия.
            if (UI.CraftOpen)
            {
                CancelDropHold(); // v1.45: удержание Q сбрасывается.
                UI.ShowPrompt(""); // Прячем подсказку мира.
                UpdateHealthAndStatus(dt); // Здоровье идёт.
                return; // Ввод заблокирован до закрытия окна.
            }
            // 2. Орбитальная карта обрабатывается в WorldBootstrap; здесь только блокируем движение.
            if (UI.MapOpen) { CancelDropHold(); UI.ShowPrompt(""); UpdateHealthAndStatus(dt); return; }

            // 3. Инвентарь (v1.45): только клавиша действия «Инвентарь» (по умолчанию I; Tab больше не открывает рюкзак — он показывает сводку задач); Esc закрывает.
            if (GameSettings.Pressed(GameAction.Inventory)) // Клавиша «Инвентарь» из настроек (по умолчанию I).
            {
                if (Mode != PlayerMode.Driving) { UI.SetInventoryOpen(!UI.InventoryOpen); } // Открыть/закрыть (не за рулём).
                else UI.Toast("За рулём рюкзак не открывается — остановитесь и выйдите из-за руля"); // Подсказка водителю.
            }
            if (UI.InventoryOpen) // Если рюкзак открыт.
            {
                CancelDropHold(); // v1.45: в открытом рюкзаке выброс недоступен.
                if (KeyPressed(Keyboard.current?.escapeKey)) { if (UI.ContextMenuOpen) UI.CloseContextMenu(); else UI.SetInventoryOpen(false); } // v0.86: Esc сначала закрывает контекстное меню, затем рюкзак.
                UI.ShowPrompt(""); // Подсказка мира скрыта.
                UpdateHealthAndStatus(dt); // Здоровье идёт.
                return; // Движение заблокировано, пока открыт рюкзак.
            }

            // 3б. v1.45: выброс активного предмета из руки удержанием Q (1.0 с, шкала под прицелом).
            UpdateDropHold(dt);
            // v1.65: если взгляд наведён на тело погибшего напарника в радиусе — E удерживается на реанимацию, а не на подбор/двери.
            _reviveSuppressInteract = FindReviveTarget(out _, out _) != null;

            // 4. Выбор быстрого слота цифрами 1–5 (работает и пешком, и в фургоне, кроме рюкзака).
            HandleQuickSlots();
            // v1.21: L (KeyCode.L) — единое переключение 1-е/3-е лицо (пешком и в кресле водителя/пассажира; меню/рюкзак сюда не доходят).
            if (GameSettings.ViewTogglePressed()) SetThirdPersonView(!_thirdPersonView);
            // v1.20/v1.45: клавиша Radio (по умолчанию B, Q освобождена под выброс) вне фургона — эмоция: на 2.5 с персонаж показывается целиком в полном скафандре со шлемом.
            if (Mode == PlayerMode.OnFoot && GameSettings.Pressed(GameAction.Radio)) { _emoteUntil = Time.time + 2.5f; UpdateCameraTransform(); }

            // 4б. v0.23: добыча жил возможна только пешком; в салоне/за рулём инструмент убираем.
            if (Mode != PlayerMode.OnFoot) StopMining();

            // 5. Логика по режиму.
            if (Mode == PlayerMode.OnFoot) UpdateOnFoot(dt); // Пешком.
            else if (Mode == PlayerMode.InVan) UpdateInVan(dt); // В салоне.
            else UpdateDriving(dt); // За рулём.
            if (IsRagdoll) { ResetReviveInteraction(); return; } // v1.46: падение/попадание включило ragdoll — не трогаем тело/камеру штатным путём.

            UpdateBody(dt); // Поворачиваем и анимируем видимое тело (руки/ноги) под камеру.
            UpdateHealthAndStatus(dt); // Здоровье, урон/реген, статус HUD.
            UpdateFallTracking(); // v1.72: трекинг падения и урон строго по разнице высот (fallStartY - landY) только у владельца.
            if (!IsRagdoll && !_dead) UpdateReviveInteraction(dt); else ResetReviveInteraction(); // v1.65: подсказка/шкала реанимации и отправка RevivePlayerServerRpc.
        }

        // ================= v1.65: кооп-реанимация погибшего напарника (удержание E у тела) =================
        // Ищет ближайшего погибшего удалённого напарника (IsDead + Ragdoll) в радиусе 2.5 м (до 3.0 м при уже идущем удержании), на которого наведён взгляд.
        CoopPlayerNetwork FindReviveTarget(out float distance, out Vector3 aimPoint)
        {
            distance = 999f; aimPoint = Vector3.zero;
            if (_dead || IsRagdoll || Mode == PlayerMode.Driving || _camera == null) return null; // Только живой не за рулём.
            Vector3 up = Up; Vector3 selfCenter = transform.position + up * 0.9f; // Центр корпуса наблюдателя.
            Vector3 camPos = _camera.transform.position; Vector3 camFwd = _camera.transform.forward; // Взгляд камеры.
            CoopPlayerNetwork best = null; float bestScore = float.NegativeInfinity; float bestDist = 999f; Vector3 bestAim = Vector3.zero;
            foreach (CoopPlayerNetwork p in CoopNetwork.AllProxies) // Все удалённые игроки на этой машине (хост видит клиентов, клиент — хоста/других).
            {
                if (p == null || p.IsOwner) continue; // Себя не реанимируем.
                if (!p.RemoteDead) continue; // Только погибший (IsDead == true).
                PlayerBody b = p.RemoteBody; if (b == null || b.Ragdoll == null || !b.Ragdoll.IsRagdoll) continue; // Только тело в Ragdoll.
                Vector3 hips = b.Ragdoll.HipsPosition; // Кость таза Hips текущего тела.
                float dist = Vector3.Distance(selfCenter, hips); // Дистанция до тела.
                bool continuing = _reviveTarget == p && _reviveHoldTime > 0f; // Продолжаем уже начатое удержание — допускаем до 3.0 м.
                if (continuing ? dist > ReviveBreakRadius : dist > ReviveRadius) continue; // Радиус взаимодействия 2.5 м / сброс дальше 3.0 м.
                Vector3 aim = Vector3.Lerp(hips, b.Ragdoll.CenterPosition, 0.35f) + up * 0.10f; // Точка тела, на которую наводим взгляд.
                Vector3 to = aim - camPos; float mag = to.magnitude; if (mag < 0.001f) continue;
                float dot = Vector3.Dot(camFwd, to / mag); // Наведён ли взгляд на тело.
                if (dot < ReviveAimDot) continue;
                float score = dot - dist * 0.05f; // Ближе и точнее по центру — приоритетнее.
                if (score > bestScore) { bestScore = score; best = p; bestDist = dist; bestAim = aim; }
            }
            distance = bestDist; aimPoint = bestAim; return best;
        }

        void ResetReviveInteraction(bool clearPrompt = true)
        {
            if (_reviveHoldTime <= 0f && _reviveTarget == null && !_reviveSuppressInteract && !_reviveUiShown) return; // Уже сброшено.
            _reviveHoldTime = 0f; _reviveTarget = null; _reviveSuppressInteract = false; // Сброс удержания/цели.
            if (UI != null) { UI.SetReviveProgress(0f, false); if (clearPrompt && _reviveUiShown) UI.ShowPrompt(""); } // Прячем шкалу/подсказку.
            _reviveUiShown = false;
        }

        void UpdateReviveInteraction(float dt)
        {
            if (_dead || IsRagdoll || Mode == PlayerMode.Driving || UI == null) { ResetReviveInteraction(); return; }
            CoopPlayerNetwork target = FindReviveTarget(out float dist, out Vector3 aim); // Цель под прицелом рядом.
            if (target == null) { ResetReviveInteraction(false); return; } // Нет цели — прогресс сброшен (подсказку уже обновил режим движения).
            if (target != _reviveTarget) { _reviveTarget = target; _reviveHoldTime = 0f; } // Сменилась цель — начинаем заново.
            _reviveUiShown = true; // Подсказка реанимации активна.
            string key = GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact)); // Клавиша взаимодействия (по умолчанию E).
            UI.ShowPrompt($"[Удерживайте {key}] Вернуть к жизни {target.RemoteNickname}"); // Подсказка по ТЗ.
            bool held = GameSettings.Held(GameAction.Interact); // Удержание E (новый Input System / тестовое удержание).
            if (held) // Кнопка удерживается — плавно заполняем шкалу 3.0 с.
            {
                if (dist > ReviveBreakRadius) { _reviveHoldTime = 0f; } // Отошёл дальше 3.0 м — сброс.
                else
                {
                    _reviveHoldTime += Mathf.Max(0f, dt);
                    if (_reviveHoldTime >= ReviveHoldSeconds) // 100% — запрос серверу на синхронное воскрешение.
                    {
                        _reviveHoldTime = 0f;
                        if (CoopNetwork.Session != null) CoopNetwork.Session.RevivePlayerServerRpc(target.OwnerClientId);
                    }
                }
            }
            else _reviveHoldTime = 0f; // Отпустил E — прогресс мгновенно сбрасывается.
            UI.SetReviveProgress(ReviveProgress01, true); // Шкала-бар под центральным прицелом.
        }

        // v1.65: локальное воскрешение погибшего игрока (вызывается на машине владельца по ReviveClientRpc):
        // подъём в текущей точке тела (Raycast к земле), сброс флагов смерти/ragdoll, 40% HP, 60% O2, SFX скафандра,
        // отключение наблюдателя/баннера «ВЫ ПОГИБЛИ» и возврат камеры/управления в нормальный вид от 1-го лица.
        public bool ReviveFromCoop()
        {
            if (!_dead && !IsRagdoll && (_ragdoll == null || !_ragdoll.IsRagdoll)) return false; // Воскрешаем погибшего или лежащего в ragdoll (в т.ч. при сетевой синхронизации).
            Vector3 hips = _ragdoll != null && _ragdoll.IsRagdoll ? _ragdoll.HipsPosition : (_body != null ? _body.transform.position : transform.position); // Точка тела (таз Hips).
            Vector3 up = World != null && World.Planet != null ? LunarMath.Up(hips, World.Planet.Center) : Vector3.up; // Нормаль планеты.
            int groundMask = (1 << Layers.Terrain) | (1 << Layers.Step) | (1 << Layers.Van) | (1 << Layers.Prop) | (1 << Layers.WheelBody); // Твёрдые поверхности под телом.
            Vector3 target; // Новая позиция корня (ноги) — ровно в текущей точке тела с проверкой земли.
            if (Physics.Raycast(hips + up * 1.5f, -up, out RaycastHit hit, 9f, groundMask, QueryTriggerInteraction.Ignore)) target = hit.point + up * 0.04f; // На землю/пол, не проваливаясь.
            else if (World != null && World.Planet != null) target = new Vector3(hips.x, Mathf.Max(hips.y, World.Planet.SurfaceHeight(hips.x, hips.z) + 0.04f), hips.z); // Фолбэк — высота рельефа.
            else target = hips; // Крайний фолбэк.
            Vector3 look = LunarMath.Tangent(_lookForward, up); // Текущий взгляд в касательной плоскости.
            if (look.sqrMagnitude < 0.001f) look = LunarMath.Tangent(transform.forward, up); if (look.sqrMagnitude < 0.001f) look = LunarMath.Tangent(Vector3.forward, up); if (look.sqrMagnitude < 0.001f) look = Vector3.forward; // Защита от вырождения.
            look.Normalize();
            _dead = false; _respawning = false; LastDeathCause = DamageCause.None; // Сброс флагов смерти.
            ResetFallTracking(); // v1.72: воскрешение сбрасывает трекинг падения.
            _reviveHoldTime = 0f; _reviveTarget = null; _reviveSuppressInteract = false; _reviveUiShown = false; // Сброс реанимации.
            Mode = PlayerMode.OnFoot; _passengerSeated = false; _vanLocal = Vector3.zero; // Всегда поднимаемся на ноги.
            DetachFromSeatAnchor(target, Quaternion.LookRotation(look, up)); // v1.68: корень — в точке тела на земле и без привязки к якорю кресла.
            _lookForward = look; _bodyForward = look; _pitch = 0f; _thirdPersonView = false; _cabinYaw = 0f; _cabinPitch = 0f; // Нормальный вид от 1-го лица.
            // v1.71: мгновенно отключаем Ragdoll — все костные Rigidbody isKinematic = true, коллайдеры выключены, Animator включается.
            if (_ragdoll != null)
            {
                Rigidbody[] boneRbs = _ragdoll.BoneRigidbodies; if (boneRbs != null) for (int i = 0; i < boneRbs.Length; i++) if (boneRbs[i] != null) { boneRbs[i].linearVelocity = Vector3.zero; boneRbs[i].angularVelocity = Vector3.zero; boneRbs[i].isKinematic = true; boneRbs[i].detectCollisions = false; }
                Collider[] boneCols = _ragdoll.BoneColliders; if (boneCols != null) for (int i = 0; i < boneCols.Length; i++) if (boneCols[i] != null) boneCols[i].enabled = false;
                if (_ragdoll.IsRagdoll) _ragdoll.Exit(); // Возврат визуальных пивотов и Animator (ResumeAfterRagdoll).
            }
            IsRagdoll = false; RagdollPromptShown = false; RagdollPromptVisible = false; LastRagdollTrigger = RagdollTrigger.None; RagdollImpulse = Vector3.zero; // Флаги ragdoll.
            RestoreDeathVisuals(); // Возвращает тело/шаги/руки/эффекты/камеру/слушатель/CharacterController и блокировки ввода.
            if (_controller != null) _controller.enabled = true; // v1.71: CharacterController гарантированно включён.
            if (_body != null) { _body.gameObject.SetActive(true); _body.SetDrivingWheelIK(false, null, null); _body.SetRagdollActive(false); if (_body.AnimatorComponent != null) _body.AnimatorComponent.enabled = true; _body.SetFirstPerson(true); _body.transform.position = target; _body.transform.rotation = Quaternion.LookRotation(look, up); } // Тело в стойке, 1-й вид.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; _grounded = true; _groundSmoothVel = Vector3.zero; _jumpAnimPending = false; _landAnimPending = false; // Стоим на месте.
            _hp = HealthSystem.MaxHp * ReviveHealthPercent; _oxygen = 60f; _warnedOxygenLow = false; _warnedOxygenEmpty = false; // 40% HP и 60% кислорода.
            if (Health != null) { Health.NotifyRespawn(); } // Чистый статус радиации/удушья/эффектов.
            if (Van != null) { Van.SetDrivingView(false); Van.ControlBlocked = false; Van.InputEnabled = false; } // Игрок снова пеший; фургон не блокирован для других.
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) PauseMenu.Instance.Close(); // Снимаем паузу, если была открыта.
            if (UI != null) { UI.CloseAllModals(); UI.SetRagdollPrompt(false); UI.SetDropProgress(0f, false); UI.SetReviveProgress(0f, false); UI.ShowPrompt(""); UI.RefreshHotbar(); } // Чистый HUD.
            if (World != null && World.Death != null) World.Death.ResetAlive(); // Выключаем наблюдатель, экран поражения и верхний баннер «ВЫ ПОГИБЛИ».
            UpdateBody(0f); UpdateCameraTransform(); // Камера сразу в нормальном 1-м лице (LocalHeadHidden для IsOwner), тело в позе Idle.
            Sfx.PlayUi(SfxId.HermeticBeep, 0.9f); // SFX запуска систем скафандра (группа SFX).
            if (UI != null) UI.Toast("Скафандр перезапущен — вы снова в строю", 3f); // Уведомление.
            return true;
        }

        // v1.71: принудительное воскрешение/подъём из сети (ReviveOwnerClientRpc или IsDead true→false у владельца).
        // Идемпотентно: если игрок уже жив и стоит — только гарантированно снимаем наблюдатель/баннер/поражение и разблокируем ввод.
        public bool ForceReviveFromNetwork()
        {
            bool needs = _dead || IsRagdoll || (_ragdoll != null && _ragdoll.IsRagdoll); // Нужно поднимать тело?
            if (needs) return ReviveFromCoop(); // Полный локальный подъём (кости kinematic, 40% HP, 60% O2, 1-й вид, управление).
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) PauseMenu.Instance.Close(); // Снимаем паузу/настройки.
            if (UI != null) { UI.CloseAllModals(); UI.SetRagdollPrompt(false); UI.SetDropProgress(0f, false); UI.SetReviveProgress(0f, false); UI.ShowPrompt(""); } // Разблокируем ввод/модалки.
            if (World != null && World.Death != null) World.Death.ResetAlive(); // Наблюдатель/баннер «ВЫ ПОГИБЛИ»/экран поражения выключены.
            _dead = false; _respawning = false; // Флаги жизни сброшены.
            if (_controller != null) _controller.enabled = true; // CharacterController включён.
            if (_body != null && _body.AnimatorComponent != null) _body.AnimatorComponent.enabled = true; // Animator включён.
            if (_camera != null) _camera.enabled = true; // Локальная камера игрока.
            UpdateBody(0f); UpdateCameraTransform(); // Нормальный вид от 1-го лица (LocalHeadHidden для IsOwner).
            return true;
        }

        // v1.72: сброс трекинга падения (в машине, в воде, в ragdoll, при смерти/воскрешении/спавне).
        public void ResetFallTracking() { isFalling = false; fallStartY = transform.position.y; }
        bool IsInWaterNow() { return World != null && transform.position.y <= World.WaterLevel; } // Ниже уровня токсичного океана — трекинг сбрасывается.

        // v1.72: урон от падения строго по реальной разнице высот (fallStartY - transform.position.y), только на стороне владельца.
        // Пока игрок в воздухе, fallStartY поднимается до верхней точки траектории (прыжок вверх считается от апекса).
        void UpdateFallTracking()
        {
            if (!IsOwnerCharacter) { isFalling = false; return; } // Сервер/чужие прокси не считают «фантомный» полёт.
            if (_dead || IsRagdoll || _respawning || IsInVehicle || Mode != PlayerMode.OnFoot || IsInWaterNow()) { isFalling = false; return; } // Сброс в машине/воде/ragdoll/смерти/воскрешении.
            bool grounded = _controller != null && _controller.enabled ? _controller.isGrounded : _grounded; // CharacterController.isGrounded (или внутренний флаг проекта).
            if (!grounded) // В воздухе — запоминаем старт и верхнюю точку падения.
            {
                if (!isFalling) { isFalling = true; fallStartY = transform.position.y; }
                else fallStartY = Mathf.Max(fallStartY, transform.position.y);
                return;
            }
            if (!isFalling) return; // Приземлились, но падения не было.
            isFalling = false; // Коснулись земли.
            float fallHeight = fallStartY - transform.position.y; // Реальная высота падения, м.
            LastFallHeight = fallHeight;
            if (fallHeight <= SafeFallHeight) { LastFallDamage = 0; return; } // <= 4.5 м: урон 0, ragdoll не включается.
            bool fatal = fallHeight > FatalFallHeight; // > 15.0 м: смертельное падение.
            int damage = fatal ? 100 : Mathf.Max(1, Mathf.RoundToInt((fallHeight - SafeFallHeight) * FallDamagePerMeter)); // 4.5–15 м: (h-4.5)*9.5; выше 15 — 100.
            LastFallDamage = damage;
            if (CoopNetwork.IsCoopActive && CoopNetwork.Session != null) // Кооп: владелец отправляет урон на сервер (сервер снимает HP через NetworkVariable и синхронизирует Ragdoll/смерть всем).
            {
                CoopNetwork.Session.TakeFallDamageServerRpc(damage, true);
            }
            else ApplyFallImpactLocal(damage, true, fatal); // Одиночная игра: локально те же правила.
        }

        // v1.72: локальное применение урона от падения (вызывается в одиночке или по RPC от сервера на ПК владельца).
        public void ApplyFallImpactLocal(int damage, bool triggerRagdoll, bool fatal)
        {
            if (_dead) return; // Уже мёртв.
            LastFallDamage = Mathf.Clamp(damage, 0, 100);
            if (Health != null) { Health.ApplyFallImpact(damage, triggerRagdoll, fatal); return; } // Единый тракт урона/ragdoll/смерти.
            if (fatal) { _hp = 0f; OnHealthDepleted(DamageCause.Fall); return; } // Фолбэк без HealthSystem.
            _hp = Mathf.Clamp(_hp - Mathf.Clamp(damage, 0, 100), 0f, HealthSystem.MaxHp);
            if (_hp <= 0f) { OnHealthDepleted(DamageCause.Fall); return; }
            if (triggerRagdoll) NotifyFallDamage(LastFallDamage);
        }

        // v1.67: гравитация при открытом меню паузы/настроек (ESC в прыжке). Ввод/мышь/прыжок заблокированы, но вертикальная
        // скорость продолжает меняться, персонаж плавно приземляется через CharacterController.Move (или капсульный каст) и не висит в воздухе.
        void UpdatePausedGravity(float dt)
        {
            if (dt <= 0f || _dead || IsRagdoll || Mode != PlayerMode.OnFoot || _grounded) return; // Только живой пеший игрок в воздухе.
            if (_controller == null) _controller = GetComponent<CharacterController>(); // v1.67: если CharacterController добавлен извне — используем его для Move.
            Vector3 up = Up; // Нормаль планеты.
            _verticalSpeed -= Gravity * dt; // Гравитация продолжает действовать на паузе.
            Vector3 verticalMove = up * _verticalSpeed * dt; // Чисто вертикальное перемещение (без WASD/мыши/прыжка).
            bool landed = false; // Приземлились ли в этом кадре.
            if (_controller != null && _controller.enabled) // Если на корне есть CharacterController — двигаем строго через него.
            {
                _controller.Move(verticalMove); // v1.67: CharacterController.Move(new Vector3(0, verticalVelocity, 0) * dt) вдоль нормали планеты.
                Vector3 cp = transform.position; // Текущая позиция после Move.
                if (_verticalSpeed <= 0f && TryGroundContact(cp, up, 0.08f, out _, out _)) { _verticalSpeed = 0f; _grounded = true; _groundSmoothVel = Vector3.zero; landed = true; } // Коснулись земли.
            }
            else // Основной путь проекта (без CharacterController): капсульный каст по маске мира.
            {
                Vector3 p = transform.position; // Текущая позиция (ноги).
                MoveCapsule(ref p, verticalMove, up, MoveMask); // Вертикальное падение с учётом рельефа/фургона/декора.
                if (_verticalSpeed <= 0f && TryGroundContact(p, up, 0.08f, out Vector3 landPos, out _)) { p = landPos; _verticalSpeed = 0f; _grounded = true; _groundSmoothVel = Vector3.zero; landed = true; } // Посадка на поверхность.
                transform.position = p; // Применяем позицию.
            }
            if (landed) // Мягкая фиксация приземления (без ввода/анимации движения).
            {
                _velocity = Vector3.zero; _verticalSpeed = 0f; _landAnimPending = true; LandCount++; // Стоим на земле.
                if (Footsteps != null) { LastLandingSurface = Footsteps.DetectSurface(); Footsteps.PlayLanding(); } // Звук приземления.
            }
            UpdateCameraTransform(); // Камера следует за вертикальным падением, не оставляя персонажа «висеть».
            if (_body != null && Mode == PlayerMode.OnFoot && !IsRagdoll) UpdateBody(0f); // Тело в стойке/падении синхронно с корнем.
        }

        // Проверяет, была ли нажата клавиша в этом кадре (безопасно для null).
        static bool KeyPressed(UnityEngine.InputSystem.Controls.KeyControl key)
        {
            return key != null && key.wasPressedThisFrame; // Новый Input System: wasPressedThisFrame.
        }

        // Обрабатывает клавиши 1–5: выбор быстрого слота. v0.35: смена предмета запускает анимацию доставания из-за спины
        // (слой RightArmEquip), повторное нажатие той же цифры убирает предмет обратно в рюкзак тем же движением.
        void HandleQuickSlots()
        {
            Keyboard kb = Keyboard.current; if (kb == null) return; // Нет клавиатуры.
            if (!_quickKeysInit) { _quickDigitKeys[0] = kb.digit1Key; _quickDigitKeys[1] = kb.digit2Key; _quickDigitKeys[2] = kb.digit3Key; _quickDigitKeys[3] = kb.digit4Key; _quickDigitKeys[4] = kb.digit5Key; _quickKeysInit = true; } // v1.11: пять клавиш кэшируются один раз (без аллокации массива каждый кадр).
            for (int i = 0; i < 5; i++) // По слотам.
            {
                UnityEngine.InputSystem.Controls.KeyControl key = _quickDigitKeys[i]; // Кэшированный контрол.
                if (key != null && key.wasPressedThisFrame) // Нажата цифра.
                {
                    ItemStack s = Inventory.Quick[i]; // Что в слоте.
                    if (Inventory.SelectedQuick == i) // Повторное нажатие той же цифры.
                    {
                        if (HandItems != null && HandItems.ToggleStow()) // Убираем/достаём предмет из-за спины.
                            UI.Toast(HandItems.Stowed ? $"Убрано в рюкзак: {s.DisplayName}" : $"Достаём из рюкзака: {s.DisplayName}"); // Сообщение.
                        else UI.Toast($"Слот {i + 1} пуст"); // Убирать нечего.
                    }
                    else // Переключение на другой слот.
                    {
                        Inventory.SelectedQuick = i; // Выбираем слот.
                        if (HandItems != null) HandItems.RefreshNow(); // v0.35: перезапуск анимации доставания из-за спины.
                        UI.RefreshHotbar(); // Обновляем HUD.
                        UI.Toast(s != null ? $"Выбран слот {i + 1}: {s.DisplayName}" : $"Слот {i + 1} пуст"); // Сообщение.
                    }
                }
            }
        }

        // --- Режим «пешком» ---
        void UpdateOnFoot(float dt)
        {
            // Бесшовный вход в фургон: если игрок уже в проёме открытой двери (на площадке/в шаге от порога), входим ДО прилипания к рельефу —
            // снаружи рельеф Terrain может быть неровным (склон/уступ), и притягивание к земле не должно мешать шагу в салон.
            if (Van != null && Van.DoorOpenForEntry) // Дверь и ступени готовы.
            {
                Vector3 vlpDoor = Van.transform.InverseTransformPoint(transform.position); // Локальная позиция относительно фургона.
                if (vlpDoor.z > 0.34f && vlpDoor.z < 1.66f && vlpDoor.x > 0.45f && vlpDoor.x < 1.60f && vlpDoor.y > 0.68f && vlpDoor.y < 1.55f) // В проёме.
                {
                    EnterVan(); // Переходим в режим салона.
                    return; // Кадр закончен.
                }
            }
            Vector3 up = Up; // Нормаль планеты.
            bool thirdCamera = ThirdPersonOnFoot; // v1.21: 3-е лицо пешком (L; Q-эмоция тоже показывает персонажа целиком).
            // Мышь: в 1-м лице вращаем взгляд, в 3-м — орбиту камеры (yaw 360°, pitch -35..+70), корпус при этом не вращается.
            Vector2 md = GameSettings.ReadMouseDelta(); // Дельта мыши (единый контроллер).
            _lookForward = Quaternion.AngleAxis(GameSettings.MouseLookYawDelta(md.x), up) * _lookForward; // Поворот влево-вправо (единый контроллер).
            _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // Держим в касательной плоскости.
            if (thirdCamera) _pitch = Mathf.Clamp(_pitch + GameSettings.MouseLookPitchDelta(md.y), ThirdPersonPitchMin, ThirdPersonPitchMax); // v1.21: орбита -35..+70.
            else _pitch = Mathf.Clamp(_pitch + GameSettings.MouseLookPitchDelta(md.y), -85f, 85f); // v0.40: тот же знак инверсии, что и в креслах.
            // Горизонтальное движение относительно камеры (в 3-м лице — относительно горизонтального угла орбиты).
            Vector2 mv = ReadMove(); // WASD (с учётом переназначения).
            Vector3 fwd = _lookForward.sqrMagnitude > 0.0001f ? _lookForward.normalized : LunarMath.Tangent(_camera.transform.forward, up).normalized; // Куда смотрит камера (по горизонтали).
            Vector3 right = Vector3.Cross(up, fwd).normalized; // Вправо.
            Vector3 wish = fwd * mv.y + right * mv.x; // Желаемое направление.
            if (wish.sqrMagnitude > 1f) wish.Normalize(); // Диагональ не быстрее.
            // v1.21: в 3-м лице корпус плавно (Quaternion.Slerp) доворачивается по направлению движения относительно камеры;
            // при зажатой ЛКМ персонаж плавно доворачивается лицом на прицел (центральный луч экрана).
            if (thirdCamera)
            {
                bool aimHeld = _miningHoldSimulated || (Mouse.current != null && Mouse.current.leftButton != null && Mouse.current.leftButton.isPressed);
                Vector3 faceTarget = aimHeld ? fwd : (wish.sqrMagnitude > 0.0004f ? wish : Vector3.zero);
                if (faceTarget.sqrMagnitude > 0.0004f)
                {
                    Vector3 cur = LunarMath.Tangent(_bodyForward.sqrMagnitude > 0.0001f ? _bodyForward : transform.forward, up).normalized;
                    Vector3 tgt = LunarMath.Tangent(faceTarget, up).normalized;
                    if (cur.sqrMagnitude < 0.5f) cur = tgt;
                    if (tgt.sqrMagnitude > 0.5f)
                    {
                        float k = 1f - Mathf.Exp(-12f * dt);
                        Quaternion faceRot = Quaternion.Slerp(Quaternion.LookRotation(cur, up), Quaternion.LookRotation(tgt, up), k);
                        _bodyForward = LunarMath.Tangent(faceRot * Vector3.forward, up).normalized;
                    }
                }
            }
            float speed = GameSettings.Held(GameAction.Sprint) ? SprintSpeed : WalkSpeed; // Бег по назначенной клавише.
            Vector3 targetVel = wish * speed; // Целевая скорость.
            LunarStormManager storm = World != null ? World.StormManager : null; // Менеджер лунной бури.
            float windStr = 0f; // Сила ветра в точке игрока (0..1).
            if (storm != null) // Снаружи ветер заметно тормозит и сносит пешего игрока (у корпуса — ветровая тень).
            {
                windStr = storm.WindStrengthFor(transform.position); // Учитывает близость броневика.
                if (windStr > 0.01f) targetVel = targetVel * Mathf.Lerp(1f, 0.60f, windStr) + storm.WindDirection * (windStr * 2.4f); // Замедление + снос.
            }
            _velocity = LunarMath.Damp(_velocity, targetVel, _grounded ? 12f : 3f, dt); // На земле резче, в воздухе плавнее.
            if (mv.sqrMagnitude < 0.0001f && _grounded && windStr < 0.02f) _velocity = Vector3.zero; // Без ввода и без ветра игрок стоит на месте.
            _velocity = LunarMath.Tangent(_velocity, up); // Скорость всегда в касательной плоскости.
            Vector3 p = transform.position; // Текущая позиция (ноги).
            Vector3 oldP = p; // Запоминаем для отката, если впереди слишком крутой склон.
            // Шаг по горизонтали: сталкиваемся только с фургоном и декором, рельеф обрабатываем мягким следованием к земле ниже.
            MoveCapsule(ref p, _velocity * dt, up, ObstacleMask); // Не даём пройти сквозь фургон/камни.
            // Прыжок.
            bool landedThisFrame = false; // Приземлились ли в этом кадре.
            bool jumpedThisFrame = false; // Оттолкнулись ли в этом кадре.
            if (_grounded && GameSettings.Pressed(GameAction.Jump)) // Клавиша прыжка на земле.
            {
                _verticalSpeed = JumpSpeed; // Импульс вверх.
                _grounded = false; // Теперь в воздухе.
                _groundSmoothVel = Vector3.zero; // v1.38: сброс сглаживания земли.
                p += up * 0.05f; // Чуть отрываемся от поверхности, чтобы луч не «прилип» сразу.
                jumpedThisFrame = true; // Триггер анимации отрыва.
            }
            // v1.38: на земле плавно следуем за рельефом (SmoothDamp) — без покадрового жёсткого телепорта и дёрганья на неровностях,
            // но с защитой от проваливания под поверхность.
            if (_grounded)
            {
                if (TrySnapToGround(p, up, 1.1f, out Vector3 groundPos, out Vector3 groundNormal))
                {
                    if (Vector3.Angle(groundNormal, up) <= 52f)
                    {
                        float belowGround = Vector3.Dot(groundPos - p, up); // >0 — ноги ниже поверхности.
                        float aboveGround = Vector3.Dot(p - groundPos, up); // >0 — ноги выше поверхности.
                        if (belowGround > GroundFollowMaxPenetration) { p = groundPos; _groundSmoothVel = Vector3.zero; } // Сильное проникновение — сразу наверх.
                        else if (belowGround > 0.0005f || aboveGround > 0.0005f) p = Vector3.SmoothDamp(p, groundPos, ref _groundSmoothVel, GroundFollowSmoothTime, 25f, dt > 0f ? dt : Time.deltaTime); // Плавное сглаживание перепада.
                        else { p = groundPos; _groundSmoothVel = Vector3.zero; }
                        _verticalSpeed = 0f;
                    }
                    else // Слишком крутой склон — не пускаем дальше.
                    {
                        p = oldP; // Возвращаемся на старую позицию.
                        if (TrySnapToGround(p, up, 0.6f, out Vector3 prevPos, out _)) { p = prevPos; _groundSmoothVel = Vector3.zero; } // И прилипаем к земле там.
                        _velocity = Vector3.zero; // Гасим скорость.
                    }
                }
                else // Земли в пределах 1,1 м нет — сошли с уступа (дальше обычное падение, без «приклеивания» к земле).
                {
                    _grounded = false; // Переходим в полёт.
                    _verticalSpeed = 0f; // Начинаем падать с нулевой вертикальной скоростью.
                    _groundSmoothVel = Vector3.zero;
                }
            }
            // В воздухе — баллистика с капсульным кастом; посадка фиксируется только по фактическому касанию земли (без рывка с высоты 0.4 м).
            if (!_grounded)
            {
                _verticalSpeed -= Gravity * dt; // Гравитация.
                Vector3 verticalMove = up * _verticalSpeed * dt; // Перемещение по вертикали.
                MoveCapsule(ref p, verticalMove, up, MoveMask); // Не пролетаем сквозь рельеф/фургон/декор.
                if (_verticalSpeed <= 0f && TryGroundContact(p, up, 0.08f, out Vector3 landPos, out _)) // Капсула уже коснулась земли (в пределах пары см)?
                {
                    p = landPos; // Плавная посадка: доводим только остаточный зазор касания, а не телепортируем с высоты.
                    _verticalSpeed = 0f; // Гасим падение.
                    _groundSmoothVel = Vector3.zero;
                    _grounded = true; // Снова на земле.
                    landedThisFrame = true; // Триггер мягкого приземления.
                }
            }
            transform.position = p; // Применяем итоговую позицию.
            if (jumpedThisFrame) { _jumpAnimPending = true; JumpCount++; } // Animator Jump + счётчик.
            if (landedThisFrame) // Приземление: звук по текущей поверхности + Animator Land.
            {
                LandCount++; _landAnimPending = true; // Счётчики/триггер.
                LastLandingSurface = Footsteps != null ? Footsteps.DetectSurface() : SurfaceType.Regolith; // Поверхность под ногами.
                if (Footsteps != null) Footsteps.PlayLanding(); // Мягкий звук приземления по поверхности (SFX).
            }
            UpdateCameraTransform(); // Ставим камеру (направление взгляда уже обновлено мышью выше).
            // Бесшовный вход: подходим снаружи по ступеням к порогу, дверь уже открыта автоматически — шагаем внутрь без телепорта и клавиш.
            if (Van != null) // Если фургон есть.
            {
                Vector3 vlp = Van.transform.InverseTransformPoint(transform.position); // Локальная позиция игрока относительно фургона.
                bool inDoorwayZ = vlp.z > 0.34f && vlp.z < 1.66f; // Напротив реального дверного проёма.
                if (inDoorwayZ && vlp.x > 0.45f && vlp.x < 1.60f && vlp.y > 0.68f && vlp.y < 1.55f && Van.DoorOpenForEntry) // Шагнули с площадки в расширенный проём (x до 1.60)?
                {
                    EnterVan(); // Переходим в режим салона в той же точке (камера почти не смещается).
                    return; // Кадр закончен.
                }
                float dx = vlp.x, dz = vlp.z - 1.0f; // Смещение от центра ступеней.
                ArmorWindow aimedWindow = FindAimedWindow(); // Окно, на которое смотрит камера (Raycast по слою Window).
                FrontArmorShutter aimedFront = FindAimedFrontShutter(); // v0.24: лобовые бронешторки под прицелом.
                bool aimedDoor = FindAimedSideDoor(); // v0.76: нижняя панель/ручка входной двери — приоритетнее окна/шторки.
                bool interactPressedOut = GameSettings.Pressed(GameAction.Interact) && !_reviveSuppressInteract; // E в этом кадре (не во время реанимации напарника).
                string keyOut = GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact)); // Клавиша взаимодействия.
                if (aimedDoor) // v0.76: навели на саму дверь (нижняя панель/ручка) — открыть/закрыть дверь, а не шторку окна.
                {
                    if (Van.SideDoorClosed) // Дверь закрыта — открываем.
                    {
                        UI.ShowPrompt($"{keyOut} — открыть дверь"); if (interactPressedOut) { Van.ToggleDoorFromOutside(); UI.Toast("Дверь открывается, ступени выезжают…"); } // E.
                    }
                    else if (!Van.DoorOpenForEntry) UI.ShowPrompt("Дверь открывается, ступени выезжают…"); // Ждём раскрытия.
                    else // Дверь открыта — можно закрыть.
                    {
                        UI.ShowPrompt($"{keyOut} — закрыть дверь"); if (interactPressedOut) { Van.ToggleDoorFromOutside(); UI.Toast("Дверь закрывается, ступени убираются…"); } // E.
                    }
                    CurrentPrompt = ""; // Мирные взаимодействия не запускаем.
                }
                else if (aimedFront != null) // Приоритет: навели камеру на лобовое стекло/шторки и нажали E.
                {
                    if (interactPressedOut) aimedFront.Toggle(); // Плавно открыть/закрыть лобовые бронешторки (звук механизма в SFX).
                    UI.ShowPrompt(FrontShutterPromptText(aimedFront)); // Подсказка E.
                    CurrentPrompt = ""; // Мирные взаимодействия не запускаем.
                }
                else if (aimedWindow != null) // Приоритет: навели камеру на бронеокно и нажали E.
                {
                    if (interactPressedOut) aimedWindow.Toggle(); // Переключаем только это окно.
                    UI.ShowPrompt(WindowPromptText(aimedWindow)); // Подсказка для конкретного окна.
                    CurrentPrompt = ""; // Мирные взаимодействия не запускаем.
                }
                else if (dx > 1.0f && dx < 5.4f && Mathf.Abs(dz) < 1.35f && vlp.y > -3.2f && vlp.y < 3.5f) // Рядом с лестницей снаружи (допуск по высоте грунта).
                {
                    UI.ShowPrompt(""); // v0.34: старые дефолтные подсказки у ступеней удалены; интерактивные подсказки прицела работают отдельно.
                    CurrentPrompt = ""; // Мирные взаимодействия не показываем.
                }
                else // Обычный мир.
                {
                    _footPromptTimer -= dt; // v1.11: опрос подсказки мира 7 раз в секунду (0.15 с) — без Raycast и строк в каждом кадре.
                    if (_footPromptTimer <= 0f) { _footPromptTimer = 0.15f; string prompt = World.FootPrompt(transform.position, this, true); CurrentPrompt = prompt; UI.ShowPrompt(prompt); } // v0.77: предметы/осколки — строго по прицелу в точный коллайдер.
                    if (!_reviveSuppressInteract && GameSettings.Pressed(GameAction.Interact)) World.FootInteract(transform.position, this, true); // Взаимодействие.
                }
            }
            else // Фургона нет.
            {
                _footPromptTimer -= dt; // v1.11: тот же троттлинг 0.15 с.
                if (_footPromptTimer <= 0f) { _footPromptTimer = 0.15f; string prompt = World.FootPrompt(transform.position, this, true); CurrentPrompt = prompt; UI.ShowPrompt(prompt); } // v0.77: предметы/осколки — строго по прицелу.
                if (!_reviveSuppressInteract && GameSettings.Pressed(GameAction.Interact)) World.FootInteract(transform.position, this, true); // Взаимодействие.
            }
            // Сканер: ЛКМ, если выбран слот со сканером.
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame && Inventory.SelectedQuickItem() != null && Inventory.SelectedQuickItem().Id == "scanner") // Выбран сканер и нажата ЛКМ.
            {
                if (HandItems != null) HandItems.PlayUseAnimation(); // v0.22: анимация работы резака/сканера в руке.
                if (_scanCooldown <= 0f) { World.FireScanner(transform.position); _scanCooldown = 5f; } // Импульс раз в 5 секунд.
                else UI.Toast($"Сканер перезаряжается: {_scanCooldown:0.0} с"); // Ещё не готов.
            }
            UpdateMiningTool(dt); // v0.23: ЛКМ ручным инструментом (резак/кирка) по кристаллической жиле под прицелом.
            // Аварийный возврат к фургону (Backspace, фиксированная клавиша).
            if (Keyboard.current != null && Keyboard.current.backspaceKey.wasPressedThisFrame)
            {
                if (Van != null) // Если фургон есть.
                {
                    Vector3 d = Vector3.up; // Плоская Луна: нормаль — вверх.
                    Vector3 p2 = World.Planet.WorldPointFromWorld(Van.transform.position + Van.transform.right * 2.6f); // Точка справа от фургона.
                    transform.position = p2 + d * 0.08f; _verticalSpeed = 0f; _velocity = Vector3.zero; _grounded = true; // Ставим рядом и прижимаем к земле.
                    if (TrySnapToGround(transform.position, d, 1.5f, out Vector3 rp, out _)) transform.position = rp; // Прилипаем к рельефу.
                    UI.Toast("Аварийный возврат к фургону"); // Сообщение.
                }
            }
        }

        // ——— v0.23: добыча кристаллических жил ручным инструментом (ЛКМ) ———
        // Обновляет добычу: если выбран ручной инструмент и зажата ЛКМ, наводит луч и с интервалом наносит урон жиле под прицелом.
        void UpdateMiningTool(float dt)
        {
            ItemStack sel = Inventory != null ? Inventory.SelectedQuickItem() : null; // Активный слот.
            string toolId = sel != null ? sel.Id : ""; // id предмета в руках.
            if (!MiningTools.IsHandTool(toolId)) { StopMining(); _mineTick = 0f; _miningToolId = ""; return; } // Не инструмент — добыча выключена.
            bool held = (Mouse.current != null && Mouse.current.leftButton.isPressed) || _miningHoldSimulated; // ЛКМ зажата (или имитация в автотесте).
            if (!held) { StopMining(); _mineTick = 0f; return; } // Не держим — стоп.
            if (_miningToolId != toolId) { _miningToolId = toolId; _mineTick = 0f; } // Сменили инструмент.
            Color beam = toolId == MiningTools.ReinforcedCutter ? new Color(1f, 0.62f, 0.25f) : new Color(0.35f, 0.92f, 1f); // Цвет луча (усиленный — оранжевый).
            if (MiningTools.IsLaser(toolId)) // v0.81: при зажатой ЛКМ лазер всегда активен и бьёт из MuzzlePoint строго в центр прицела.
            {
                MiningHeld = true; _miningAimActive = true; _miningBeamColor = beam; // Активная резка/наводка.
                Vector3 aimPoint = CenterAimPoint(LaserAimMaxRange, LaserAimMask, out RaycastHit _); // hit.point под прицелом или ray.GetPoint(maxRange) в пустоту.
                _miningAimPoint = aimPoint; // Целевая точка луча/доворота.
                if (HandItems != null) HandItems.SetAimTarget(aimPoint); // Кисть/инструмент доворачивается точно в точку прицела.
                CrystalVein vein = FindAimedVein(LaserAimMaxRange, out _); // v1.38: жила строго под прицелом в пределах луча 3 м.
                bool onVein = vein != null && !vein.Depleted; // Есть ли жила под прицелом.
                if (HandItems != null) HandItems.SetMiningVibration(onVein); // Микровибрация — при реальной добыче жилы.
                if (_miningFx != null)
                {
                    _miningFx.ShowBeam(GetToolMuzzle(), aimPoint, beam); // Луч из дула в точку прицела (в LateUpdate пересчитаем строго по MuzzlePoint.position).
                    _miningFx.SetLaserLoop(true, toolId == MiningTools.ReinforcedCutter ? 1.12f : 1f); // Непрерывный звук лазера.
                    if (onVein) _miningFx.EmitSparks(aimPoint, 2, beam); // Искры в точке контакта с жилой.
                }
                if (onVein) // Пора нанести тик урона?
                {
                    _mineTick -= dt;
                    if (_mineTick <= 0f) { _mineTick = MiningTools.TickInterval(toolId); ApplyMiningHit(vein, aimPoint, toolId); }
                }
                else _mineTick = Mathf.Min(_mineTick, 0.05f); // Под прицелом не жила — луч всё равно светит в белую точку прицела, урона нет.
                return; // Лазерная ветка обработана.
            }
            // Нелазерный ручной инструмент (кирка): только по жиле под прицелом, без луча.
            _miningAimActive = false; if (HandItems != null) { HandItems.ClearAimTarget(); HandItems.SetMiningVibration(false); }
            if (_miningFx != null) { _miningFx.HideBeam(); _miningFx.SetLaserLoop(false); }
            CrystalVein target = FindAimedVein(HandToolAimMaxRange, out Vector3 hitPoint); // Жила под прицелом (Raycast).
            if (target == null || target.Depleted) { MiningHeld = false; _mineTick = Mathf.Min(_mineTick, 0.05f); return; } // Нет цели — урона нет.
            MiningHeld = true; // Добыча активна.
            _mineTick -= dt; // Тик урона.
            if (_mineTick <= 0f) { _mineTick = MiningTools.TickInterval(toolId); ApplyMiningHit(target, hitPoint, toolId); } // Урон/анимация.
        }

        // Публичный удар по жиле под прицелом (используется ЛКМ-логикой и тестами): Raycast от камеры, урон, луч, искры, звук, замах.
        public bool MineAimedVein(string toolId, float maxDistance = 6.5f)
        {
            if (!MiningTools.IsHandTool(toolId)) return false; // Не ручной инструмент.
            if (MiningTools.IsLaser(toolId)) maxDistance = Mathf.Min(maxDistance, LaserAimMaxRange); // v1.38: лазерный резак бьёт строго не дальше 3 м.
            CrystalVein vein = FindAimedVein(maxDistance, out Vector3 hitPoint); // Цель под прицелом.
            if (vein == null || vein.Depleted) return false; // Нет жилы.
            Color beam = toolId == MiningTools.ReinforcedCutter ? new Color(1f, 0.62f, 0.25f) : new Color(0.35f, 0.92f, 1f); // Цвет луча.
            if (MiningTools.IsLaser(toolId))
            {
                _miningAimActive = true; _miningAimPoint = hitPoint; _miningBeamColor = beam; if (HandItems != null) HandItems.SetAimTarget(hitPoint); // v0.80: наводка на точку попадания.
                if (_miningFx != null) { _miningFx.ShowBeam(GetToolMuzzle(), hitPoint, beam); _miningFx.EmitSparks(hitPoint, 6, beam); } // Луч/искры резака.
            }
            ApplyMiningHit(vein, hitPoint, toolId); // Удар.
            return true; // Успех.
        }

        // Raycast от камеры игрока по жилам: возвращает жилу и точку контакта (или null).
        public CrystalVein FindAimedVein(float maxDistance, out Vector3 hitPoint)
        {
            hitPoint = Vector3.zero; // По умолчанию.
            if (_camera == null || !_camera.enabled) return null; // Нужна активная камера.
            Ray ray = CenterAimRay(); // v0.81: центральный луч прицела: ViewportPointToRay(0.5, 0.5, 0) (Camera.main/камера игрока).
            int mask = (1 << Layers.Prop) | (1 << Layers.Terrain) | (1 << Layers.Van); // Жилы/декор (Prop), рельеф, броневик.
            if (!Physics.Raycast(ray, out RaycastHit hit, maxDistance, mask, QueryTriggerInteraction.Ignore)) return null; // Ничего не задели.
            CrystalVein vein = hit.collider != null ? hit.collider.GetComponentInParent<CrystalVein>() : null; // Жила?
            if (vein == null) return null; // Попали в другой объект.
            hitPoint = hit.point; // Точка контакта.
            return vein; // Цель.
        }

        // Наносит урон жиле: искры в точке контакта, звук инструмента (SFX), анимация замаха/работы в руке.
        void ApplyMiningHit(CrystalVein vein, Vector3 hitPoint, string toolId)
        {
            if (vein == null) return; // Защита.
            Ray aimRay = CenterAimRay(); Vector3 dir = (hitPoint - aimRay.origin).normalized; // v0.98: направление от базовой точки прицела (без качка).
            if (_miningFx != null) _miningFx.PlayImpact(hitPoint, toolId); // Звук попадания (3D, группа SFX).
            vein.ApplyHit(MiningTools.Damage(toolId), hitPoint, dir, MiningTools.BonusYield(toolId), toolId); // Урон/тряска/откол.
            if (HandItems != null) HandItems.PlayUseAnimation(); // Замах/работа инструмента (и счётчик для сети).
            MiningHitCount++; LastMinedVein = vein; // Статистика.
        }

        // v0.98: контроллер покачивания камеры (лениво находится и в материализованном префабе).
        HeadBobController GetHeadBob() { if (_headBob == null) _headBob = GetComponent<HeadBobController>(); return _headBob; }

        // v0.81/v0.98: центральный луч прицела строго из центра экрана БЕЗ смещения Head Bobbing (базовая поза камеры).
        public Ray CenterAimRay()
        {
            HeadBobController hb = GetHeadBob();
            if (_camera != null)
            {
                if (ThirdPersonCameraActive) return _camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)); // v1.21: в 3-м лице луч строго из центра экрана камеры игрока (без Head Bobbing).
                if (hb != null && hb.HasBasePose && hb.CameraComponent == _camera) return new Ray(hb.BasePosition, hb.BaseForward); // Прицел не зависит от качка/наклона камеры.
                return _camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            }
            Camera cam = Camera.main;
            if (cam != null) return cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            return new Ray(transform.position + Vector3.up * EyeHeight, transform.forward);
        }

        // v0.81: точка под прицелом: hit.point ближайшего препятствия в пределах maxRange или ray.GetPoint(maxRange), если луч уходит в пустоту.
        Vector3 CenterAimPoint(float maxRange, int mask, out RaycastHit hit)
        {
            Ray ray = CenterAimRay(); hit = default;
            if (Physics.Raycast(ray, out hit, maxRange, mask, QueryTriggerInteraction.Ignore)) return hit.point;
            return ray.GetPoint(maxRange);
        }

        // Точка вылета луча: строго дочерняя точка MuzzlePoint.position на кончике ствола/линзы инструмента (v0.81).
        Vector3 GetToolMuzzle()
        {
            if (HandItems != null && HandItems.HandSocket != null) return HandItems.MuzzlePointPosition;
            return _camera != null ? _camera.transform.position + _camera.transform.forward * 0.3f : transform.position + Vector3.up * 1.4f; // Запасной вариант.
        }

        // v0.81: вызывается из HandItemVisualizer.LateUpdate после доворота инструмента — синхронизирует LineRenderer.
        public void RefreshMiningBeamAfterAim()
        {
            if (!MiningHeld || !_miningAimActive || _miningFx == null || HandItems == null || !MiningTools.IsLaser(_miningToolId)) return;
            SyncLaserBeamToCrosshair();
        }

        // v1.38: вызывается из PlayerBody.LateUpdate после Pitch-доворота правой руки в 1-м лице — начало луча строго из обновлённого MuzzlePoint.
        public void OnFirstPersonArmPoseUpdated()
        {
            if (!MiningHeld || !_miningAimActive || _miningFx == null || HandItems == null || !MiningTools.IsLaser(_miningToolId)) return;
            SyncLaserBeamToCrosshair();
        }

        // v0.81: начальная точка LineRenderer — строго MuzzlePoint.position; конечная — строго hit.point центрального Raycast (или ray.GetPoint(maxRange) в пустоту).
        void SyncLaserBeamToCrosshair()
        {
            if (_miningFx == null || HandItems == null || !MiningTools.IsLaser(_miningToolId)) return;
            Ray ray = CenterAimRay(); // Центральный луч прицела.
            Vector3 end = Physics.Raycast(ray, out RaycastHit hit, LaserAimMaxRange, LaserAimMask, QueryTriggerInteraction.Ignore) ? hit.point : ray.GetPoint(LaserAimMaxRange);
            _miningAimPoint = end; // Актуальная точка прицела.
            HandItems.SetAimTarget(end); // Инструмент доворачивается точно в эту же точку.
            _miningFx.ShowBeam(HandItems.MuzzlePointPosition, end, _miningBeamColor); // Начало строго в MuzzlePoint.position, конец строго в hit.point/ray.GetPoint(maxRange).
            _laserBeamSyncedFrame = Time.frameCount;
        }

        // v0.81: страховка — если HandItemVisualizer.LateUpdate не синхронизировал луч (например, модели ещё нет), обновляем здесь.
        void LateUpdate()
        {
            if (IsRagdoll) // v1.46/v1.52: камера плавно облетает упавшее тело (3-е лицо), пока DeathSystem не переключил наблюдение за напарником.
            {
                bool spectating = _dead && World != null && World.Death != null && World.Death.IsSpectating; // В режиме наблюдателя камерой управляет SpectatorOrbitalCamera.
                if (!spectating) UpdateRagdollCamera(Time.deltaTime); // Своё тело (временное падение или труп до остановки).
                return;
            }
            // v1.66/v1.68: камера водителя и пассажира (и локальная привязка пассажира к якорю кресла) обновляются строго в LateUpdate
            // ПОСЛЕ интерполяции кузова VanRig.LateUpdate (order -100) и ДО камеры (этот скрипт order 100) — без тряски и рассинхрона.
            if (!_dead && Van != null && (Mode == PlayerMode.Driving || (Mode == PlayerMode.InVan && _passengerSeated)))
            {
                if (Mode == PlayerMode.InVan && _passengerSeated) // Пассажир в кресле.
                {
                    Vector3 up = Van.transform.up; // Верх фургона.
                    Vector3 bodyForward = LunarMath.Tangent(Van.transform.forward, up).normalized; if (bodyForward.sqrMagnitude < 0.001f) bodyForward = transform.forward; // Вперёд по кузову.
                    Quaternion bodyRot = Quaternion.LookRotation(bodyForward, up); // Ориентация тела/корня по кузову.
                    if (IsAttachedToSeatAnchor) // v1.68: жёсткая локальная привязка к PassengerSeatAnchor — без мировых пересчётов.
                    {
                        SnapLocalToSeatAnchor(); // transform.localPosition = _seatLocalOffset, localRotation = identity.
                        if (_body != null) { _body.transform.localPosition = Vector3.zero; _body.transform.localRotation = Quaternion.identity; } // Тело ровно в корне сиденья без лага.
                    }
                    else // Фолбэк без якоря (старые сцены).
                    {
                        transform.position = Van.transform.TransformPoint(_vanLocal); transform.rotation = bodyRot;
                        if (_body != null) { _body.transform.position = Van.transform.TransformPoint(PassengerBodyRootLocal); _body.transform.rotation = bodyRot; }
                    }
                    if (_camera != null && _camera.enabled) UpdateCameraTransform(); // Камера пассажира (1-е лицо — PassengerEyeAnchor, 3-е — орбита салона).
                    return;
                }
                if (IsAttachedToSeatAnchor) SnapLocalToSeatAnchor(); // Водитель в кресле: корень жёстко на DriverSeatAnchor.
                if (_camera != null && _camera.enabled) UpdateCameraTransform(); // 3-е лицо в кресле водителя — после поворота кузова; 1-е — CockpitCamera (ребёнок кузова).
                return;
            }
            if (!MiningHeld || !_miningAimActive || _miningFx == null || !MiningTools.IsLaser(_miningToolId)) return;
            if (_laserBeamSyncedFrame == Time.frameCount) return; // Уже обновлено в LateUpdate после доворота инструмента.
            SyncLaserBeamToCrosshair();
        }

        // Останавливает добычу: гасит луч и звук резака.
        void StopMining()
        {
            MiningHeld = false; _miningAimActive = false; // Флаг.
            if (_miningFx != null) { _miningFx.HideBeam(); _miningFx.SetLaserLoop(false); } // Эффекты выкл.
            if (HandItems != null) { HandItems.SetMiningVibration(false); HandItems.ClearAimTarget(); } // v0.56/0.81: гасим микровибрацию и точную наводку резака при отпускании ЛКМ/потере цели.
        }

        // Текущая подсказка (нужна, чтобы OnFoot не потерял её между кадрами).
        string CurrentPrompt = "";

        // v0.76: приоритетный Raycast по нижней панели/ручке входной двери (SideDoor, слой Interactable).
        // Отдельный триггер двери не пересекается с окном/шторкой (та строго в верхней области стекла), но проверяется ПЕРВЫМ.
        bool FindAimedSideDoor()
        {
            if (Van == null || _camera == null || !_camera.enabled || Van.SideDoorInteractCollider == null) return false; // Нужна активная камера и триггер двери.
            Ray ray = CenterAimRay(); // v0.98: прицел из базовой позы камеры (Head Bobbing не сбивает луч).
            RaycastHit[] hits = new RaycastHit[24]; // Буфер без лишних аллокаций.
            int n = Physics.RaycastNonAlloc(ray, hits, 6.5f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide); // Все попадания по интерактивному слою.
            for (int i = 0; i < n; i++) if (hits[i].collider == Van.SideDoorInteractCollider) return true; // Попали именно в триггер двери (нижняя панель/ручка).
            return false; // Дверь под прицелом не найдена.
        }

        // Raycast от камеры игрока по слою интерактивных бронеокон: возвращает конкретное окно под прицелом (или null).
        ArmorWindow FindAimedWindow()
        {
            if (Van == null || _camera == null || !_camera.enabled) return null; // Нужна активная камера игрока (OnFoot/InVan).
            Ray ray = CenterAimRay(); // v0.98: прицел из базовой позы камеры (Head Bobbing не сбивает луч).
            if (!Physics.Raycast(ray, out RaycastHit hit, 6.5f, 1 << Layers.Window, QueryTriggerInteraction.Collide)) return null; // Ничего не задели.
            return hit.collider != null ? hit.collider.GetComponentInParent<ArmorWindow>() : null; // Скрипт конкретного окна.
        }

        // Raycast по слою Window: возвращает лобовые бронешторки под прицелом (или null).
        FrontArmorShutter FindAimedFrontShutter()
        {
            if (Van == null || _camera == null || !_camera.enabled) return null; // Нужна активная камера игрока (OnFoot/InVan).
            Ray ray = CenterAimRay(); // v0.98: прицел из базовой позы камеры (Head Bobbing не сбивает луч).
            if (!Physics.Raycast(ray, out RaycastHit hit, 6.5f, 1 << Layers.Window, QueryTriggerInteraction.Collide)) return null; // Ничего не задели.
            return hit.collider != null ? hit.collider.GetComponentInParent<FrontArmorShutter>() : null; // Скрипт лобовых шторок.
        }

        // Подсказка для лобовых бронешторок под прицелом.
        static string FrontShutterPromptText(FrontArmorShutter f)
        {
            string key = GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact)); // Клавиша взаимодействия.
            return f.IsOpen ? $"{key} — закрыть лобовые бронешторки" : $"{key} — открыть лобовые бронешторки"; // Состояние и действие.
        }

        // Raycast от камеры игрока по слою верстака: возвращает верстак под прицелом (или null). Только внутри салона.
        Workbench FindAimedWorkbench()
        {
            if (Van == null || _camera == null || !_camera.enabled) return null; // Нужна активная камера игрока.
            Ray ray = CenterAimRay(); // v0.98: прицел из базовой позы камеры (Head Bobbing не сбивает луч).
            if (!Physics.Raycast(ray, out RaycastHit hit, 3.4f, 1 << Layers.Workbench, QueryTriggerInteraction.Collide)) return null; // Ничего не задели.
            return hit.collider != null ? hit.collider.GetComponentInParent<Workbench>() : null; // Маркер верстака.
        }

        // Подсказка для окна под прицелом: E открывает или закрывает именно его шторку.
        static string WindowPromptText(ArmorWindow w)
        {
            string key = GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact)); // Клавиша взаимодействия.
            return w.IsOpen ? $"{key} — закрыть бронешторку окна" : $"{key} — открыть бронешторку окна"; // Состояние конкретного окна.
        }

        // Бесшовный вход в фургон: персонаж остаётся примерно там, где шагнул в проём; направление взгляда сохраняется.
        void EnterVan()
        {
            if (Van == null || !Van.DoorOpenForEntry) return; // Нужны открытая дверь и выдвинутые ступени.
            Vector3 vlp = Van.transform.InverseTransformPoint(transform.position); // Где игрок находится относительно фургона в момент шага.
            Vector3 up = Van.transform.up; // Верх салона.
            Vector3 camFwd = _camera.transform.forward; // Текущее направление взгляда (чтобы не дёргать камеру).
            Mode = PlayerMode.InVan; // Режим «в салоне».
            Van.InputEnabled = false; Van.SetDrivingView(false); Van.SetParked(true); // Не за рулём, фургон стоит.
            if (_body != null) _body.SetRightArmEquipOverride(true); // v1.54: в салоне стоя предмет снова может быть в руке.
            if (HandItems != null) HandItems.SetVehicleWheelHidden(false); // v1.54: сброс скрытия предмета после кресла пассажира/водителя.
            // Сдвигаем внутрь ровно настолько, чтобы корень оказался за порогом (x ~0.85…1.12), Z сохраняем.
            _vanLocal = new Vector3(Mathf.Clamp(vlp.x - 0.22f, 0.65f, 1.12f), VanFloor, Mathf.Clamp(vlp.z, 0.42f, 1.58f)); // Локальная позиция в салоне (за порогом).
            ConstrainCabinPosition(); // v1.37: не даём войти внутрь пассажирского кресла/торпедо.
            _passengerSeated = false; // Вошли стоя.
            _lookForward = LunarMath.Tangent(camFwd, up).normalized; // Сохраняем горизонтальный взгляд.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van.transform.forward, up).normalized; // Запасной вариант — вперёд фургона.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _grounded = true; _vanMoveSpeed = 0f; // Сбрасываем скорости.
            _thirdPersonView = false; _cabinYaw = 0f; _cabinPitch = 0f; _bodyForward = _lookForward; ApplySeatCameraMode(); // v1.21: вход в салон — штатный 1-й лица.
            transform.position = Van.transform.TransformPoint(_vanLocal); // Корень в салоне (пол 0.95).
            _camera.enabled = true; _listener.enabled = true; // Камера игрока.
            UpdateCameraTransform(); // Камера (высота глаз та же, что снаружи — без рывка).
            // v0.34: старая дефолтная подсказка «Вы вошли в фургон. Идите к водительскому…» удалена (обучение ведёт TutorialManager, подсказки — ContextHintManager).
        }

        // Raycast по интерактивным точкам салона (кресла, энергоприёмник, щиток, тумблеры): слой Interactable.
        // v0.68: перебираем все попадания и берём ближайшую именно точку VanInteriorInteractable — случайный коллайдер на слое Interactable не перехватит прицел.
        VanInteriorInteractable FindAimedVanInteractable()
        {
            if (_camera == null || !_camera.enabled || Van == null) return null; // Нужна активная камера игрока.
            Ray ray = CenterAimRay(); // v0.98: прицел из базовой позы камеры (без Head Bobbing).
            RaycastHit[] hits = new RaycastHit[24]; // Буфер без лишних аллокаций.
            int n = Physics.RaycastNonAlloc(ray, hits, 3.4f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide); // Все попадания по интерактивному слою.
            VanInteriorInteractable best = null; float bestDist = float.MaxValue; // Ближайшая точка.
            for (int i = 0; i < n; i++) // По попаданиям.
            {
                VanInteriorInteractable it = hits[i].collider != null ? hits[i].collider.GetComponentInParent<VanInteriorInteractable>() : null; // Маркер точки.
                if (it != null && hits[i].distance < bestDist) { best = it; bestDist = hits[i].distance; } // Ближе — запоминаем.
            }
            return best; // Результат.
        }

        // Ближайший к прицелу/камере репитер/точка с данным типом (для подсказок/тестов).
        VanInteriorInteractable FindVanInteractable(VanInteractKind kind)
        {
            if (Van == null) return null; // Нет фургона.
            IReadOnlyList<VanInteriorInteractable> list = Van.InteriorInteractables; // Все точки.
            for (int i = 0; i < list.Count; i++) if (list[i] != null && list[i].Kind == kind) return list[i]; // Искомая.
            return null; // Не найдена.
        }

        // Перемещение и взаимодействие внутри салона: управление как снаружи — относительно направления камеры.
        void UpdateInVan(float dt)
        {
            Vector3 up = Van.transform.up; // «Верх» салона — верх фургона.
            Vector2 md = GameSettings.ReadMouseDelta(); // Дельта мыши (единый контроллер).
            if (ThirdPersonCabin) // v1.21: в 3-м лице в кресле мышь вращает орбиту строго внутри салона (yaw 360°, pitch -35..+70).
            {
                _cabinYaw += GameSettings.MouseLookYawDelta(md.x); if (_cabinYaw > 180f) _cabinYaw -= 360f; else if (_cabinYaw < -180f) _cabinYaw += 360f;
                _cabinPitch = Mathf.Clamp(_cabinPitch + GameSettings.MouseLookPitchDelta(md.y), ThirdPersonPitchMin, ThirdPersonPitchMax);
            }
            else
            {
                // Мышь: вращаем взгляд в плоскости пола и меняем наклон (как в режиме OnFoot).
                _lookForward = Quaternion.AngleAxis(GameSettings.MouseLookYawDelta(md.x), up) * _lookForward; // Поворот влево-вправо (единый контроллер).
                _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // Держим в плоскости пола.
                if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van.transform.forward, up).normalized; // Защита от вырождения.
                _pitch = Mathf.Clamp(_pitch + GameSettings.MouseLookPitchDelta(md.y), -VanMaxPitchDownDegrees, PassengerMaxPitchUpDegrees); // v0.87: вверх до 75° (потолочная консоль), вниз до 80°; инверсия мыши как пешком.
            }
            // WASD: вперёд — туда, куда смотрит камера; вправо — вправо относительно камеры (как снаружи, а не по осям фургона).
            Vector2 mv = ReadMove(); // WASD (с учётом переназначения).
            Vector3 fwd = LunarMath.Tangent(_lookForward, up).normalized; // Горизонтальное направление взгляда.
            Vector3 right = Vector3.Cross(up, fwd).normalized; // Вправо относительно взгляда.
            Vector3 wish = fwd * mv.y + right * mv.x; // Желаемое направление шага.
            if (wish.sqrMagnitude > 1f) wish.Normalize(); // Диагональ не быстрее.
            Vector3 localWish = Van.transform.InverseTransformDirection(wish); // Переводим в локальные оси фургона.
            float speed = GameSettings.Held(GameAction.Sprint) ? 3.0f : 2.2f; // Шаг/бег по салону.
            _vanMoveSpeed = wish.magnitude * speed; // Запоминаем скорость шага для анимации тела.
            _vanLocal.x += localWish.x * speed * dt; _vanLocal.z += localWish.z * speed * dt; // Двигаемся только по полу.
            ConstrainCabinPosition(); // v1.37: границы салона + твёрдые коллайдеры кресел/торпедо (скольжение, проход между креслами свободен).
            bool inDoorZ = _vanLocal.z > 0.34f && _vanLocal.z < 1.66f; // Напротив двери.
            bool canExit = inDoorZ && Van.DoorOpenForEntry; // Дверь открыта и ступени выдвинуты — можно выходить.
            // Выход: дверь открыта кнопкой изнутри, игрок дошёл вправо до проёма — бесшовно оказываемся на площадке.
            if (canExit && _vanLocal.x > 1.24f) { ExitVan(); return; } // Выход через открытую дверь.
            bool nearDriver = _vanLocal.x < -0.18f && _vanLocal.x > -1.15f && _vanLocal.z > 1.42f && _vanLocal.z < 2.62f; // У водительского сиденья (резервная зона). // v1.28: зона кресла сдвинута на 0.24 м назад.
            bool nearDoor = inDoorZ && _vanLocal.x > 0.10f; // Около двери (кнопка двери).
            // Если игрок сидит на пассажирском кресле — движение заблокировано, E возвращает на ноги.
            if (_passengerSeated) // v0.51: сидим справа впереди строго в зеркальной точке посадки PassengerSeatAnchor.
            {
                SnapPassengerToAnchor(); // Корень под сиденьем: камера 1-го лица — в PassengerEyeAnchor (реальный уровень глаз + 0.16 м вперёд перед визором).
                if (IsAttachedToSeatAnchor) SnapLocalToSeatAnchor(); // v1.68: жёстко привязан к PassengerSeatAnchor — мировую позицию в Update не пересчитываем.
                else transform.position = Van.transform.TransformPoint(_vanLocal); // Фолбэк без якоря: корень.
                if (HandItems != null) HandItems.SetVehicleWheelHidden(true); // v1.54: активный инструмент/предмет убран из руки, пока персонаж сидит в кресле пассажира.
                if (_body != null) _body.SetRightArmEquipOverride(false); // v1.54: поза Sitting — руки спокойно на бёдрах/подлокотниках из Seated, без позы удержания предмета и перекручивания предплечий.
                UpdateCameraTransform(); // Камера в точке глаз пассажира (без самопроизвольного смещения/наклона).
                if (GameSettings.Pressed(GameAction.Radio)) Van.CycleRadio(); // Радио.
                // v0.39: выход из кресла пассажира — строго F; E и ЛКМ в кресле работают с кнопками/тумблерами/монитором приборки и лобовыми шторками.
                CockpitInteractiveButton aimedCockpit = Van.FindAimedCockpitButton(_camera, 4f); // Кнопка/тумблер под центром экрана.
                FrontArmorShutter paxFront = FindAimedFrontShutter(); // v0.51: лобовые бронешторки под прицелом пассажира.
                if (aimedCockpit != null) // Навели на кнопку.
                {
                    UI.ShowPrompt(aimedCockpit.GetHint()); // Подсказка «[ЛКМ] ...».
                    if (!GameUI.IsAnyUIOpen) // v0.41: не мешаем открытым окнам.
                    {
                        bool click = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame; // ЛКМ.
                        bool interactE = GameSettings.Pressed(GameAction.Interact) && !_reviveSuppressInteract; // E (не во время реанимации).
                        if (click || interactE) aimedCockpit.Press(); // E или ЛКМ — нажать кнопку/тумблер/монитор; из кресла не высаживает.
                    }
                }
                else if (paxFront != null) // v0.51: пассажир может дотянуться прицелом до лобовых бронешторок и открыть/закрыть их.
                {
                    UI.ShowPrompt(FrontShutterPromptText(paxFront)); // Подсказка E.
                    if (!GameUI.IsAnyUIOpen) // Не мешаем открытым окнам.
                    {
                        bool click = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame; // ЛКМ.
                        bool interactE = GameSettings.Pressed(GameAction.Interact) && !_reviveSuppressInteract; // E (не во время реанимации).
                        if (click || interactE) paxFront.Toggle(); // Открыть/закрыть лобовые шторки, не вставая с кресла.
                    }
                }
                else UI.ShowPrompt($"F — встать с кресла пассажира · {GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Radio))} — радио · L — вид"); // v1.45: клавиша радио из настроек (по умолчанию B).
                if (GameSettings.SeatPressed()) // v1.21/v1.42: встаём строго по F; в коопе — через серверный запрос (NetworkVariable<ulong> PassengerClientId).
                {
                    if (Van.NetworkSyncActive) Van.NetSync.RequestLeaveSeat(VanSeatKind.Passenger); else StandUpFromPassenger(); // В сети ждём подтверждения сервера.
                }
                return; // Выходим из кадра.
            }
            transform.position = Van.transform.TransformPoint(_vanLocal); // Ставим корень игрока в салоне.
            UpdateCameraTransform(); // Камера = корень + 1.62 м вверх (или чуть ниже на кресле пассажира).
            // Клавиши в салоне.
            if (GameSettings.Pressed(GameAction.Radio)) Van.CycleRadio(); // Радио.
            string key = GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact)); // Клавиша взаимодействия.
            CockpitInteractiveButton standingCockpit = Van.FindAimedCockpitButton(_camera, 4f); // v0.68: кнопки/тумблеры приборки под прицелом пешком (как в креслах).
            ArmorWindow aimedWindow = FindAimedWindow(); // Окно под прицелом (Raycast от камеры игрока).
            FrontArmorShutter aimedFront = FindAimedFrontShutter(); // v0.24: лобовые бронешторки под прицелом.
            bool aimedDoor = FindAimedSideDoor(); // v0.76: нижняя панель/ручка входной двери — приоритетнее окна/шторки.
            Workbench aimedWorkbench = FindAimedWorkbench(); // Верстак под прицелом (Raycast по слою Workbench).
            VanInteriorInteractable aimedVan = FindAimedVanInteractable(); // Новая интерактивная точка салона под прицелом.
            bool interactPressed = GameSettings.Pressed(GameAction.Interact) && !_reviveSuppressInteract; // E нажата в этом кадре (не во время реанимации напарника).
            bool interactHeld = GameSettings.Held(GameAction.Interact) && !_reviveSuppressInteract; // E удерживается (для сброса на щитке; не во время реанимации).
            bool fuseAimed = aimedVan != null && aimedVan.Kind == VanInteractKind.FusePanel; // Смотрим на щиток предохранителей.
            if (!fuseAimed) _fuseHoldTime = 0f; // Ушли со щитка — сброс удержания.
            // v0.68: кнопки и тумблеры торпеды имеют приоритет над лобовым стеклом/шторками — пешком в салоне они нажимаются ЛКМ и E.
            if (standingCockpit != null) // Навели прицел на механическую кнопку/тумблер приборки.
            {
                UI.ShowPrompt(standingCockpit.GetHint()); // Подсказка «[ЛКМ] ...».
                if (!GameUI.IsAnyUIOpen) // Не мешаем открытым окнам.
                {
                    bool click = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame; // ЛКМ.
                    if (click || interactPressed) standingCockpit.Press(); // Нажатие/тумблер: анимация, клик SFX, LED, действие, сетевой счётчик.
                }
            }
            else if (aimedWorkbench != null) // Игрок навёл камеру на верстак.
            {
                UI.ShowPrompt($"{key} — открыть верстак: крафт и рецепты"); // Подсказка.
                if (interactPressed && World.Crafting != null) World.Crafting.Open(); // E открывает окно крафта (E/Esc закроют его).
            }
            else if (aimedDoor) // v0.76: прицел на нижней панели/ручке двери — управляем самой дверью, а не шторкой окна над ней.
            {
                if (Van.SideDoorClosed) // Закрыта — открыть.
                {
                    UI.ShowPrompt($"{key} — открыть дверь и выдвинуть ступени"); if (interactPressed) { Van.ToggleDoorFromInside(); UI.Toast("Дверь открывается, ступени выезжают…"); } // E.
                }
                else if (!Van.DoorOpenForEntry) UI.ShowPrompt("Дверь открывается, ступени выезжают…"); // Анимация.
                else // Открыта — закрыть.
                {
                    UI.ShowPrompt($"{key} — закрыть дверь · идите вправо, чтобы выйти"); if (interactPressed) { Van.ToggleDoorFromInside(); UI.Toast("Дверь закрывается, ступени убираются…"); } // E.
                }
            }
            else if (aimedWindow != null) // Игрок смотрит на конкретное боковое бронеокно (включая окно двери строго в верхней области стекла).
            {
                if (interactPressed) aimedWindow.Toggle(); // Открываем/закрываем только это окно.
                UI.ShowPrompt(WindowPromptText(aimedWindow)); // Подсказка именно про это окно.
            }
            else if (aimedVan != null) // Интерактивная точка салона (v0.17).
            {
                HandleVanInteractable(aimedVan, key, interactPressed, interactHeld, dt); // Кресла (посадка строго F), генератор, щиток, тумблеры.
            }
            else if (nearDriver) // У водительского сиденья (резервная зона, если луч не попал в триггер кресла).
            {
                if (Van.NetworkSyncActive && Van.NetSync.IsDriverSeatOccupiedByOther) UI.ShowPrompt("Место занято"); // v1.42: кресло занято другим игроком.
                else UI.ShowPrompt("[F] Сесть за руль"); // v0.39: посадка строго на F (вместо E).
                if (GameSettings.SeatPressed()) TryEnterDrivingSeat(); // Садимся строго по F (в коопе — запрос серверу).
            }
            else if (nearDoor) // У двери.
            {
                if (Van.SideDoorClosed) // Дверь закрыта.
                {
                    UI.ShowPrompt($"{key} — открыть дверь и выдвинуть ступени"); // Подсказка.
                    if (interactPressed) { Van.ToggleDoorFromInside(); UI.Toast("Дверь открывается, ступени выезжают…"); } // Открываем кнопкой.
                }
                else if (!Van.DoorOpenForEntry) // Дверь ещё едет.
                {
                    UI.ShowPrompt("Дверь открывается, ступени выезжают…"); // Ждём.
                }
                else // Дверь открыта и ступени выдвинуты.
                {
                    UI.ShowPrompt($"{key} — закрыть дверь · идите вправо, чтобы выйти"); // Подсказка.
                    if (interactPressed) { Van.ToggleDoorFromInside(); UI.Toast("Дверь закрывается, ступени убираются…"); } // Закрываем кнопкой.
                }
            }
            else if (aimedFront != null) // v0.24: игрок смотрит на лобовое стекло/лобовые бронешторки (не занят верстаком/окном/тумблером/дверью).
            {
                if (interactPressed) aimedFront.Toggle(); // Плавно открываем/закрываем лобовые шторки (звук механизма в SFX).
                UI.ShowPrompt(FrontShutterPromptText(aimedFront)); // Подсказка E.
            }
            else UI.ShowPrompt(""); // v0.34: общая дефолтная подсказка «WASD — ходить по салону…» удалена; подсказки показываются только при наведении на интерактивные объекты.
        }

        // Обрабатывает взаимодействие с интерактивной точкой салона (Raycast-E): кресла, генератор, щиток, тумблеры.
        void HandleVanInteractable(VanInteriorInteractable it, string key, bool pressed, bool held, float dt)
        {
            if (it == null || Van == null) return; // Нет цели.
            switch (it.Kind) // По типу точки.
            {
                case VanInteractKind.DriverSeat: // Водительское кресло.
                    if (Van.NetworkSyncActive && Van.NetSync.IsDriverSeatOccupiedByOther) UI.ShowPrompt("Место занято"); // v1.42: строгая подсказка при занятом кресле.
                    else UI.ShowPrompt("[F] Сесть за руль"); // v0.39: подсказка [F] вместо [E].
                    if (GameSettings.SeatPressed()) TryEnterDrivingSeat(); // Садимся за руль строго по F (E игнорируется); в коопе — ServerRpc.
                    break;
                case VanInteractKind.PassengerSeat: // Кресло переднего пассажира.
                    if (Van.NetworkSyncActive && Van.NetSync.IsPassengerSeatOccupiedByOther) UI.ShowPrompt("Место занято"); // v1.42: кресло занято другим.
                    else UI.ShowPrompt("[F] Сесть в кресло"); // v0.39: подсказка [F] вместо [E].
                    if (GameSettings.SeatPressed()) TrySitPassengerSeat(); // v0.51/v1.42: садимся строго по F в зеркальную точку PassengerSeatAnchor (в коопе — через сервер).
                    break;
                case VanInteractKind.ToggleHeadlights: // Тумблер внешних фар.
                    UI.ShowPrompt($"{key} — {(Van.HeadlightsOn ? "выключить" : "включить")} внешние фары"); // Подсказка.
                    if (pressed) { bool on = Van.ToggleHeadlights(); UI.Toast(on ? "Внешние фары включены" : "Внешние фары выключены"); } // Щелчок + переключение.
                    break;
                case VanInteractKind.ToggleInteriorLights: // Тумблер света салона.
                    UI.ShowPrompt($"{key} — {(Van.InteriorLightsOn ? "выключить" : "включить")} свет салона"); // Подсказка.
                    if (pressed) { bool on = Van.ToggleInteriorLights(); UI.Toast(on ? "Свет салона включён" : "Свет салона выключен"); } // Щелчок + переключение.
                    break;
                case VanInteractKind.Generator: // Кристальный энергоприёмник.
                    if (Van.Power == null) break; // Нет энергосистемы.
                    if (Van.Power.chargePercent >= 100f - 0.001f || Van.Power.chargePercent + Van.Power.PendingCharge >= 100f - 0.001f) // Батарея полна или уже полностью заряжается.
                    {
                        UI.ShowPrompt($"Энергоприёмник · батарея {Mathf.RoundToInt(Van.Power.chargePercent)}%" + (Van.Power.IsRechargeActive ? " (идёт плавная зарядка…)" : " (заряжена)")); // Подсказка.
                        if (pressed) UI.Toast(Van.Power.IsRechargeActive ? "Батарея уже заряжается до 100%" : "Батарея полностью заряжена"); // Тост.
                    }
                    else // v0.25: выбор источника — кристалл (плавно +22%) или энергоячейка (+65% мгновенно; если выбрана в слоте или нет кристаллов).
                    {
                        bool selectedCell = Inventory != null && Inventory.SelectedQuickItem() != null && Inventory.SelectedQuickItem().Id == "energy_cell"; // В руке/слоте энергоячейка.
                        bool hasCrystal = Inventory != null && Inventory.Count("crystal") > 0; // Есть кристаллы.
                        bool hasCell = Inventory != null && Inventory.Count("energy_cell") > 0; // Есть энергоячейки.
                        bool useCell = hasCell && (selectedCell || !hasCrystal); // Выбор источника.
                        if (useCell) // Зарядка энергоячейкой.
                        {
                            UI.ShowPrompt($"{key} — зарядить Энергоячейкой (+{Mathf.RoundToInt(Van.Power.energyCellChargePercent)}% мгновенно, сейчас {Mathf.RoundToInt(Van.Power.chargePercent)}%)"); // Подсказка.
                            if (pressed && Van.TryChargeFromEnergyCell(Inventory, out float addedCell)) UI.Toast($"Энергоячейка израсходована: батарея +{Mathf.RoundToInt(addedCell)}% (заряд {Mathf.RoundToInt(Van.Power.chargePercent)}%)"); // Мгновенная зарядка + звук.
                        }
                        else if (hasCrystal) // Базовая зарядка кристаллом (плавно).
                        {
                            UI.ShowPrompt($"{key} — зарядить батарею кристаллом (+{Mathf.RoundToInt(Van.Power.crystalChargePercent)}% плавно, сейчас {Mathf.RoundToInt(Van.Power.chargePercent)}%)" + (hasCell ? $" · выберите Энергоячейку в слоте для +{Mathf.RoundToInt(Van.Power.energyCellChargePercent)}%" : "")); // Подсказка.
                            if (pressed && Van.TryChargeFromCrystal(Inventory, out float added)) UI.Toast($"Кристалл израсходован: батарея плавно +{Mathf.RoundToInt(added)}% (заряд {Mathf.RoundToInt(Van.Power.chargePercent)}%)"); // Плавная зарядка + звук/свечение.
                        }
                        else // Нет ни кристаллов, ни энергоячеек.
                        {
                            UI.ShowPrompt($"{key} — нужен лунный кристалл или Энергоячейка (энергоприёмник: батарея {Mathf.RoundToInt(Van.Power.chargePercent)}%)"); // Подсказка.
                            if (pressed) UI.Toast("Нужен лунный кристалл (добудьте из жилы) или скрафченная на верстаке Энергоячейка"); // Тост.
                        }
                    }
                    break;
                case VanInteractKind.FusePanel: // Щиток предохранителей / диагностики.
                    bool hasKit = Inventory != null && Inventory.Count("repair_kit") > 0; // Есть ли скрафченный ремкомплект.
                    string quirkNote = Van.Power != null && Van.Power.QuirkActive ? " · активен сбой" : ""; // Статус сбоя.
                    if (hasKit) // Быстрый сброс ремкомплектом.
                    {
                        UI.ShowPrompt($"{key} — использовать ремкомплект и сбросить сбои{quirkNote}"); // Подсказка.
                        if (pressed && Inventory.Remove("repair_kit", 1)) { Van.ResetElectronics(); UI.Toast("Ремкомплект использован: сбои сброшены, электроника стабилизирована"); } // Сброс.
                    }
                    else // Сброс удержанием E 1–2 секунды.
                    {
                        float progress = Mathf.Clamp01(_fuseHoldTime / FuseHoldSeconds); // Прогресс удержания.
                        UI.ShowPrompt($"Удерживайте {key} {FuseHoldSeconds:0.0} с — сбросить сбои{quirkNote}" + (progress > 0.02f ? $" ({Mathf.RoundToInt(progress * 100f)}%)" : "")); // Подсказка.
                        if (held) // Кнопка удерживается.
                        {
                            _fuseHoldTime += dt; // Копим.
                            if (_fuseHoldTime >= FuseHoldSeconds) // Додержали.
                            {
                                _fuseHoldTime = 0f; Van.ResetElectronics(); UI.Toast("Сбои сброшены, электроника стабилизирована"); // Сброс + звук.
                            }
                        }
                        else _fuseHoldTime = Mathf.MoveTowards(_fuseHoldTime, 0f, dt * 2.5f); // Плавный сброс прогресса.
                    }
                    break;
            }
        }

        // Обновляет окно рюкзака (если открыто) и HUD после смены экипировки/кислорода/фильтра.
        public void RefreshEquipmentUI()
        {
            if (_body != null && Inventory != null) _body.SetEquipment(true, true, true, true, BackpackEquipped); // v1.38: скафандр всегда надет; сразу обновляем визуал рюкзака, даже пока открыт рюкзак.
            if (UI == null) return; // UI не готов.
            UI.RefreshHotbar(); // Быстрые слоты.
            if (UI.InventoryOpen) UI.RefreshInventoryUI(); // Открытый рюкзак (слоты экипировки, превью, шкала O₂).
        }

        // Герметична ли кабина для снятия/замены снаряжения: игрок внутри, дверь закрыта, во время бури все шторки закрыты.
        public bool CanRemoveGearNow()
        {
            bool inVan = Mode == PlayerMode.InVan || Mode == PlayerMode.Driving; // Игрок в броневике.
            if (Van == null || !inVan || !Van.SideDoorClosed) return false; // Нужна закрытая дверь изнутри.
            if (Van.OpenWindowCount > 0) return false; // v0.24: снимать снаряжение можно только когда закрыты все боковые и лобовые бронешторки.
            return true; // Герметичная кабина.
        }

        // Гарантированно надевает стартовый комплект из рюкзака (куртка/штаны/обувь/рюкзак); шлем (v1.20) постоянный.
        void EnsureSuitOn()
        {
            if (Inventory == null) return; // Нет инвентаря.
            Inventory.EquipPermanentHelmet(); // Слот «Голова» всегда шлем, копии шлема из рюкзака удалены.
            for (int slot = 1; slot < EquipmentRules.SlotCount; slot++) // По остальным слотам.
            {
                if (Inventory.Equipment[slot] != null) continue; // Уже надето.
                if (slot == (int)EquipmentSlot.Backpack) // Рюкзак: предпочитаем улучшенный баллон, если он есть, иначе базовый.
                {
                    int bi = Inventory.FindSlot("oxygen_tank"); if (bi < 0) bi = Inventory.FindSlot("o2_pack"); if (bi >= 0) Inventory.TryEquipFromSlot(bi, slot); // Надеваем.
                    continue; // Следующий слот.
                }
                string id = EquipmentRules.ExpectedId(slot); // id предмета для слота.
                int idx = Inventory.FindSlot(id); // Где лежит.
                if (idx >= 0) Inventory.TryEquipFromSlot(idx, slot); // Надеваем.
            }
        }

        // Надевает предмет из основной ячейки рюкзака в слот экипировки (вызывается кликом по слоту/ПКМ/кнопкой «Надеть»).
        public bool TryEquipFromInventory(int mainIndex, int equipSlot)
        {
            if (Inventory == null || equipSlot < 0 || equipSlot >= EquipmentRules.SlotCount) return false; // Защита.
            if (equipSlot == (int)EquipmentSlot.Head) { if (UI != null) UI.Toast("Шлем — несъёмная часть скафандра: слот «Голова» всегда надет"); return false; } // v1.20: шлем не снимается/не заменяется.
            if (mainIndex < 0 || mainIndex >= Inventory.SlotCount) return false; // Неверная ячейка.
            ItemStack from = Inventory.Slots[mainIndex]; // Что надеваем.
            if (from == null) return false; // Пусто.
            if (from.Id == "helmet") { if (UI != null) UI.Toast("Шлем — несъёмная часть скафандра"); return false; } // v1.20
            if (!EquipmentRules.Accepts(equipSlot, from.Id)) { UI.Toast($"«{from.DisplayName}» не подходит для слота «{EquipmentRules.SlotName(equipSlot)}»"); return false; } // Не тот тип.
            bool swapping = Inventory.Equipment[equipSlot] != null; // Слот занят — будет обмен.
            if (swapping && !CanRemoveGearNow()) { UI.Toast("Заменить снаряжение можно только в герметичной кабине броневика (дверь и все шторки закрыты)"); return false; } // Снимать можно только в герметичной кабине.
            if (!Inventory.TryEquipFromSlot(mainIndex, equipSlot)) return false; // Пробуем надеть (обмен местами).
            if (equipSlot == (int)EquipmentSlot.Backpack) // Сменили рюкзак.
            {
                if (_filterHost == 3) DiscardFilter("Фильтр отсоединён вместе с рюкзаком"); // Фильтр был в старом рюкзаке.
                _warnedOxygenLow = false; _warnedOxygenEmpty = false; // Сбрасываем предупреждения по кислороду.
            }
            UI.Toast(swapping ? $"Заменено: {from.DisplayName}" : $"Надето: {from.DisplayName}"); // Сообщение.
            RefreshEquipmentUI(); // Обновляем окно/превью.
            return true; // Успех.
        }

        // Снимает предмет экипировки в рюкзак (только в герметичной кабине; шлем/куртка обновляют визуал и логику).
        public bool TryUnequipEquipment(int equipSlot)
        {
            if (Inventory == null || equipSlot < 0 || equipSlot >= EquipmentRules.SlotCount) return false; // Защита.
            if (equipSlot == (int)EquipmentSlot.Head) { if (UI != null) UI.Toast("Шлем — несъёмная часть скафандра: его нельзя снять или выбросить"); return false; } // v1.20: слот «Голова» только визуальный.
            if (!CanRemoveGearNow()) { UI.Toast("Снять снаряжение можно только в герметичной кабине броневика (закройте дверь и все шторки)"); return false; } // Нельзя в вакууме/бурю.
            if (!Inventory.TryUnequip(equipSlot, out ItemStack removed)) { UI.Toast("В рюкзаке нет свободного места, чтобы снять предмет"); return false; } // Нет места.
            if (equipSlot == (int)EquipmentSlot.Backpack && _filterHost == 3) DiscardFilter("Фильтр отсоединён вместе со снаряжением"); // Фильтр был в снятом рюкзаке.
            UI.Toast($"Снято в рюкзак: {removed.DisplayName}"); // Сообщение.
            RefreshEquipmentUI(); // Обновляем окно/превью.
            return true; // Успех.
        }

        // Вставляет фильтр от радиации в связке со слотом Шлема (0) или Рюкзака (4): фильтр уходит из рюкзака и активируется.
        public bool TryInsertFilterIntoSlot(int equipSlot)
        {
            if (Inventory == null || (equipSlot != (int)EquipmentSlot.Head && equipSlot != (int)EquipmentSlot.Backpack)) { if (UI != null) UI.Toast("Фильтр вставляется только в шлем или рюкзак с баллоном"); return false; } // Только голова/рюкзак.
            if (equipSlot == (int)EquipmentSlot.Backpack && !EquipmentRules.IsBackpack(Inventory.EquippedId((int)EquipmentSlot.Backpack))) { UI.Toast("Сначала наденьте рюкзак с баллоном кислорода"); return false; } // Нужен рюкзак.
            if (equipSlot == (int)EquipmentSlot.Head && Inventory.EquippedId((int)EquipmentSlot.Head) != "helmet") { UI.Toast("Сначала наденьте шлем"); return false; } // Нужен шлем.
            if (FilterActive) { UI.Toast($"Фильтр уже активен (заряд {Mathf.RoundToInt(_filterCharge)}%)"); return false; } // Один активный фильтр.
            if (!Inventory.Remove("rad_filter", 1)) { UI.Toast("В рюкзаке нет фильтра от радиации (скрафтите его на верстаке)"); return false; } // Нет фильтра.
            _filterHost = equipSlot == (int)EquipmentSlot.Head ? 2 : 3; // Куда вставлен.
            _filterCharge = 100f; // Полный ресурс.
            UI.Toast(equipSlot == (int)EquipmentSlot.Head ? "Фильтр от радиации вставлен в шлем: ресурс защиты 100%" : "Фильтр от радиации вставлен в рюкзак: ресурс защиты 100%"); // Сообщение.
            RefreshEquipmentUI(); // Обновляем слоты.
            return true; // Успех.
        }

        // Активирует фильтр прямо из рюкзака (ПКМ / кнопка «Использовать фильтр»): ресурс расходуется при защите от радиации.
        public bool TryUseFilterDirect()
        {
            if (Inventory == null) return false; // Защита.
            if (FilterActive) { UI.Toast($"Фильтр уже активен (заряд {Mathf.RoundToInt(_filterCharge)}%)"); return false; } // Уже работает.
            if (!Inventory.Remove("rad_filter", 1)) { UI.Toast("В рюкзаке нет фильтра от радиации (скрафтите его на верстаке)"); return false; } // Нет фильтра.
            _filterHost = 1; _filterCharge = 100f; // Прямое использование.
            UI.Toast("Фильтр от радиации активирован (заряд 100%): нейтрализует радиацию, расходуя ресурс"); // Сообщение.
            RefreshEquipmentUI(); // Обновляем окно/HUD.
            return true; // Успех.
        }

        // Заправляет баллон кислорода одним кристаллом (+45%, кристалл расходуется). Работает при надетом рюкзаке с баллоном.
        public bool TryRefuelFromCrystal()
        {
            if (Inventory == null) return false; // Защита.
            if (!BackpackEquipped) { UI.Toast("Нужен надетый рюкзак с баллоном кислорода (слот 5)"); return false; } // Нет баллона.
            if (_oxygen >= 99.5f) { UI.Toast("Баллон уже полон"); return false; } // Полный.
            if (!Inventory.Remove("crystal", 1)) { UI.Toast("Нужен кристалл — ищите светящиеся друзы у обочин дороги"); return false; } // Нет кристалла.
            float before = _oxygen; // Было.
            _oxygen = Mathf.Min(100f, _oxygen + OxygenPerCrystal); // Заправляем.
            if (_oxygen > 25f) { _warnedOxygenLow = false; _warnedOxygenEmpty = false; } // Сбрасываем предупреждения.
            UI.Toast($"Баллон заправлен кристаллом: O₂ {Mathf.RoundToInt(before)}% → {Mathf.RoundToInt(_oxygen)}%"); // Сообщение.
            if (HandItems != null) HandItems.RefreshNow(true); // v0.35: израсходованный кристалл мгновенно исчезает из кисти.
            RefreshEquipmentUI(); // Обновляем шкалу в слоте и HUD.
            return true; // Успех.
        }

        // Действие с предметом из основной ячейки (контекстное меню ПКМ / клик по слоту экипировки): кристалл — заправка, фильтр — активация, снаряжение — надеть.
        // Возвращает true, если предмет ушёл из основной ячейки (выбор можно сбросить).
        public bool UseInventoryItem(int mainSlot, bool rightClick)
        {
            if (Inventory == null || mainSlot < 0 || mainSlot >= Inventory.SlotCount) return false; // Защита.
            ItemStack s = Inventory.Slots[mainSlot]; if (s == null) return false; // Пусто.
            ItemCatalog.Apply(s); // Канонический id.
            if (s.Id == "crystal") return TryRefuelFromSlot(false, mainSlot); // Кристалл → заправка баллона (ровно из этой ячейки).
            if (s.Id == "rad_filter") return TryUseFilterFromSlot(false, mainSlot); // Фильтр → прямое использование (ровно из этой ячейки).
            int equip = EquipmentRules.SlotForItem(s.Id); // Снаряжение?
            if (equip >= 0) return TryEquipFromInventory(mainSlot, equip); // Надеть в соответствующий слот.
            if (rightClick && UI != null) UI.Toast("Этот предмет нельзя использовать или надеть"); // Остальное не используется.
            return false; // Предмет остался в ячейке.
        }

        // v0.86: контекстное меню (ПКМ) — использование/надевание предмета из основной или быстрой ячейки.
        public bool UseInventorySlot(bool quick, int index)
        {
            if (Inventory == null) return false; // Нет инвентаря.
            if (quick)
            {
                if (index < 0 || index >= Inventory.QuickCount) return false; // Неверный слот.
                ItemStack s = Inventory.Quick[index]; if (s == null) return false; // Пусто.
                ItemCatalog.Apply(s); // Канонический id.
                if (s.Id == "crystal") return TryRefuelFromSlot(true, index); // Кристалл из быстрого слота — заправка баллона.
                if (s.Id == "rad_filter") return TryUseFilterFromSlot(true, index); // Фильтр из быстрого слота — активация.
                int equipQ = EquipmentRules.SlotForItem(s.Id); // Снаряжение в быстром слоте?
                if (equipQ >= 0) return TryEquipFromQuick(index, equipQ); // Надеть из быстрого слота.
                if (UI != null) UI.Toast("Этот предмет нельзя использовать или надеть");
                return false;
            }
            return UseInventoryItem(index, false); // Основная ячейка — прежняя логика (кристалл/фильтр/экипировка).
        }

        // v0.86: заправка баллона кристаллом из конкретной ячейки (основной/быстрый слот).
        bool TryRefuelFromSlot(bool quick, int index)
        {
            if (Inventory == null) return false;
            if (!BackpackEquipped) { UI.Toast("Нужен надетый рюкзак с баллоном кислорода (слот 5)"); return false; }
            if (_oxygen >= 99.5f) { UI.Toast("Баллон уже полон"); return false; }
            if (!RemoveOneFromSlot(quick, index, "crystal")) { UI.Toast("Нужен кристалл — ищите светящиеся друзы у обочин дороги"); return false; }
            float before = _oxygen; _oxygen = Mathf.Min(100f, _oxygen + OxygenPerCrystal);
            if (_oxygen > 25f) { _warnedOxygenLow = false; _warnedOxygenEmpty = false; }
            UI.Toast($"Баллон заправлен кристаллом: O₂ {Mathf.RoundToInt(before)}% → {Mathf.RoundToInt(_oxygen)}%");
            if (HandItems != null) HandItems.RefreshNow(true);
            RefreshEquipmentUI(); return true;
        }

        // v0.86: прямое использование фильтра от радиации из конкретной ячейки.
        bool TryUseFilterFromSlot(bool quick, int index)
        {
            if (Inventory == null) return false;
            if (FilterActive) { UI.Toast($"Фильтр уже активен (заряд {Mathf.RoundToInt(_filterCharge)}%)"); return false; }
            if (!RemoveOneFromSlot(quick, index, "rad_filter")) { UI.Toast("В рюкзаке нет фильтра от радиации (скрафтите его на верстаке)"); return false; }
            _filterHost = 1; _filterCharge = 100f;
            UI.Toast("Фильтр от радиации активирован (заряд 100%): нейтрализует радиацию, расходуя ресурс");
            RefreshEquipmentUI(); return true;
        }

        // v0.86: снимает 1 шт. конкретного предмета из указанной ячейки (для контекстных действий).
        bool RemoveOneFromSlot(bool quick, int index, string id)
        {
            if (Inventory == null) return false; // Нет инвентаря.
            ItemStack[] arr = quick ? Inventory.Quick : Inventory.Slots; // Массив слотов.
            if (index < 0 || index >= arr.Length) return false; // Неверный индекс.
            ItemStack s = arr[index]; if (s == null || s.Count <= 0) return false; // Пусто.
            ItemCatalog.Apply(s); // Канонический id.
            if (s.Id != ItemCatalog.NormalizeId(id)) return false; // Другой предмет.
            s.Count -= 1; if (s.Count <= 0) arr[index] = null; return true; // Списываем ровно 1 шт. из этой ячейки.
        }

        // v0.86: надеть снаряжение из быстрого слота (временно переносим в свободную ячейку рюкзака и надеваем штатной логикой).
        bool TryEquipFromQuick(int quickIndex, int equipSlot)
        {
            if (Inventory == null || quickIndex < 0 || quickIndex >= Inventory.QuickCount) return false;
            ItemStack q = Inventory.Quick[quickIndex]; if (q == null) return false;
            int free = -1; for (int i = 0; i < Inventory.SlotCount; i++) if (Inventory.Slots[i] == null) { free = i; break; }
            if (free < 0) { UI.Toast("В рюкзаке нет свободного места, чтобы снять предмет из быстрого слота"); return false; }
            Inventory.Quick[quickIndex] = null; Inventory.Slots[free] = q; // Переносим в рюкзак.
            if (TryEquipFromInventory(free, equipSlot)) return true; // Надеваем штатной логикой (включая анимацию шлема).
            if (Inventory.Quick[quickIndex] == null && Inventory.Slots[free] == q) { Inventory.Quick[quickIndex] = q; Inventory.Slots[free] = null; } // Не удалось — возвращаем обратно.
            return false;
        }

        // v0.86: направление и точка сброса предмета перед игроком в мире.
        Vector3 DropForward()
        {
            Vector3 f = _camera != null ? _camera.transform.forward : transform.forward; // Взгляд/вперёд.
            Vector3 flat = LunarMath.Tangent(f, Vector3.up); if (flat.sqrMagnitude < 0.001f) flat = transform.forward; // Горизонтальное направление.
            return flat.normalized; // Нормализовано.
        }
        Vector3 DropPointInFront(float distance = 1.25f)
        {
            // В салоне/за рулём предмет не должен проваливаться под пол броневика — кладём его на грунт снаружи у боковой двери.
            if ((Mode == PlayerMode.InVan || Mode == PlayerMode.Driving) && Van != null) return Van.transform.TransformPoint(new Vector3(2.8f, 0f, 1.0f));
            return transform.position + DropForward() * distance; // На поверхности — на 1,25 м перед игроком.
        }

        // v1.50: заряд броска Q — пока Q удерживается (есть предмет в активном слоте, окна UI закрыты), шкала плавно
        // заполняется за 1.0 с; сам бросок происходит СТРОГО в момент отпускания Q с силой Mathf.Lerp(MinThrowForce, MaxThrowForce, charge).
        void UpdateDropHold(float dt)
        {
            bool held = GameSettings.DropKeyHeld(); // Физическая Q (KeyCode.Q) или тестовое удержание.
            ItemStack active = Inventory != null ? Inventory.SelectedQuickItem() : null; // Предмет в активном слоте руки.
            bool canDrop = active != null && active.Count > 0 && active.Id != "helmet" && (HandItems == null || !HandItems.Stowed); // Есть что бросить из руки.
            if (held && canDrop) // Держим Q с предметом — только заряжаем шкалу, НЕ бросаем.
            {
                if (!_dropHoldActive) { _dropHoldActive = true; _dropHoldTime = 0f; } // Старт заряда.
                _dropHoldTime = Mathf.Min(_dropHoldTime + dt, DropHoldSeconds); // Копим до 1.0 с (дальше шкала стоит на 100%).
                if (UI != null) UI.SetDropProgress(Mathf.Clamp01(_dropHoldTime / DropHoldSeconds), true); // Шкала заряда под прицелом.
                return; // Ждём KeyUp(Q).
            }
            if (_dropHoldActive) // Q только что отпущена (или предмет исчез/начался UI — тогда CancelDropHold сбросил _dropHoldActive).
            {
                float charge = Mathf.Clamp01(_dropHoldTime / DropHoldSeconds); // Сила заряда 0..1.
                _dropHoldActive = false; _dropHoldTime = 0f; // Сброс удержания.
                if (UI != null) UI.SetDropProgress(0f, false); // Шкала под прицелом скрывается сразу.
                if (!held && canDrop) ThrowActiveHandItem(charge); // Бросок строго при отпускании Q с накопленной силой.
                return;
            }
            if (UI != null) UI.SetDropProgress(0f, false); // Шкала скрыта, если заряд не идёт.
        }

        // v1.45/v1.50: отменяет заряд Q и прячет шкалу (пауза, рюкзак, записка, карта, верстак, катсцена, гибель) — без броска.
        void CancelDropHold()
        {
            _dropHoldActive = false; _dropHoldTime = 0f; // Полный сброс заряда.
            if (UI != null) UI.SetDropProgress(0f, false); // Прячем шкалу.
        }

        // v1.45/v1.50: выбросить весь стак активного предмета из руки с силой chargePercent (0..1), строго по взгляду камеры.
        public bool ThrowActiveHandItem(float chargePercent)
        {
            if (Inventory == null) return false; // Нет инвентаря.
            int slot = Mathf.Clamp(Inventory.SelectedQuick, 0, Inventory.QuickCount - 1); // Активный слот быстрого доступа.
            ItemStack s = Inventory.Quick[slot]; // Предмет в руке.
            if (s == null || s.Count <= 0) return false; // Пусто.
            if (HandItems != null && HandItems.Stowed) return false; // Предмет убран за спину — в руке ничего нет.
            Vector3 pos = DropPointInFront(1.25f); // Точка выброса перед игроком (по горизонтали).
            Vector3 aimDir = _camera != null ? _camera.transform.forward : transform.forward; if (aimDir.sqrMagnitude < 0.0001f) aimDir = CenterAimRay().direction; aimDir.Normalize(); // v1.50: строго playerCamera.transform.forward (включая вверх/вниз).
            float charge = Mathf.Clamp01(chargePercent); // Заряд 0..1.
            float force = Mathf.Lerp(MinThrowForce, MaxThrowForce, charge); // v1.50: сила броска пропорциональна заполнению шкалы.
            Vector3 throwVelocity = aimDir * force + Vector3.up * ThrowUpImpulse; // Направление взгляда + небольшой подброс вверх 1.5 м/с.
            bool ok = DropInventorySlot(true, slot, true, throwVelocity); // Списываем весь стак из активного слота (слот очищается), бросаем в мире + сеть.
            if (UI != null) UI.SetDropProgress(0f, false); // Шкала под прицелом скрывается в момент выброса.
            if (ok) Sfx.PlaySpatial(SfxId.BeltLatch, pos, 0.72f, 0.82f, 1.0f, 18f, null, 0.05f); // Короткий звук выброса/падения предмета (SFX).
            return ok; // Результат.
        }

        // Совместимость: полный заряд (100%).
        public bool DropActiveHandItem() { return ThrowActiveHandItem(1f); }

        // v1.50: текущий заряд броска 0..1 (для тестов/отладки).
        public float DropCharge01 => _dropHoldActive ? Mathf.Clamp01(_dropHoldTime / DropHoldSeconds) : 0f;

        // v0.86: выбросить 1 шт. или весь стак из основной/быстрой ячейки перед игроком (3D-модель в мире + сеть Radmin VPN).
        // v1.46: необязательная скорость броска (Q) — предмет летит по баллистической дуге и сбивает игрока при попадании.
        public bool DropInventorySlot(bool quick, int index, bool all, Vector3 throwVelocity = default)
        {
            if (Inventory == null) return false; // Нет инвентаря.
            ItemStack[] arr = quick ? Inventory.Quick : Inventory.Slots; // Массив слотов.
            if (index < 0 || index >= arr.Length) return false;
            ItemStack s = arr[index]; if (s == null || s.Count <= 0) return false; // Пусто.
            ItemCatalog.Apply(s); // Канонический id/лимит.
            if (s.Id == "helmet") { if (UI != null) UI.Toast("Шлем — несъёмная часть скафандра"); return false; } // v1.20: шлем нельзя выбросить.
            int count = all ? s.Count : Mathf.Min(1, s.Count); if (count <= 0) return false; // Сколько выбрасываем.
            string id = s.Id, name = s.DisplayName; // Данные предмета до изменения стака.
            Vector3 fwd = DropForward(), pos = DropPointInFront(1.25f); // Точка перед игроком (или снаружи у двери, если игрок в броневике).
            s.Count -= count; if (s.Count <= 0) arr[index] = null; // Списываем из выбранной ячейки.
            int dropSlot = quick ? index : -1; long dropOwner = quick ? CoopNetwork.LocalOwnerId : -1; // v1.50: слот хотбара/владелец для возврата предмета при подборе.
            if (World != null) { if (throwVelocity.sqrMagnitude > 0.01f) World.ThrowPickupItem(id, name, count, pos, fwd, throwVelocity, dropSlot, dropOwner); else World.DropPickupItem(id, name, count, pos, fwd, dropSlot, dropOwner); } // v1.46/v1.50: бросок с полётом (Q) или обычный выброс.
            if (HandItems != null) HandItems.RefreshNow(true); // Если выбрасываемый предмет был в руке — обновляем модель.
            if (UI != null) UI.Toast($"Выброшено: {name} ×{count}"); // Сообщение.
            RefreshEquipmentUI(); // Обновляем HUD/открытый рюкзак.
            return true;
        }

        // v0.86: выбросить надетый предмет экипировки (только в герметичной кабине, как и снятие снаряжения).
        public bool DropEquipmentItem(int equipSlot, bool all)
        {
            if (Inventory == null || equipSlot < 0 || equipSlot >= EquipmentRules.SlotCount) return false;
            if (equipSlot == (int)EquipmentSlot.Head) { if (UI != null) UI.Toast("Шлем — несъёмная часть скафандра: его нельзя выбросить"); return false; } // v1.20
            ItemStack item = Inventory.Equipment[equipSlot]; if (item == null || item.Count <= 0) return false;
            if (!CanRemoveGearNow()) { UI.Toast("Выбросить снаряжение можно только в герметичной кабине броневика (закройте дверь и все шторки)"); return false; }
            ItemCatalog.Apply(item); int count = all ? item.Count : Mathf.Min(1, item.Count); string id = item.Id, name = item.DisplayName;
            Vector3 fwd = DropForward(), pos = DropPointInFront(1.25f);
            if (count >= item.Count) // Снимаем предмет со слота экипировки.
            {
                Inventory.Equipment[equipSlot] = null;
                if (equipSlot == (int)EquipmentSlot.Backpack && _filterHost == 3) DiscardFilter("Фильтр отсоединён вместе с рюкзаком");
            }
            else item.Count -= count;
            if (World != null) World.DropPickupItem(id, name, count, pos, fwd); // 3D-модель в мире + сеть.
            if (UI != null) UI.Toast($"Выброшено: {name} ×{count}");
            RefreshEquipmentUI(); return true;
        }

        // v0.86: разделить стак пополам в ближайший свободный слот рюкзака (контекстное меню ПКМ).
        public bool SplitInventorySlot(bool quick, int index)
        {
            if (Inventory == null) return false;
            ItemStack[] arr = quick ? Inventory.Quick : Inventory.Slots; // Массив слотов.
            if (index < 0 || index >= arr.Length) return false;
            ItemStack s = arr[index]; if (s == null) return false; ItemCatalog.Apply(s);
            if (s.Count < 2 || s.MaxStack <= 1) return false; // Делить нечего.
            if (!Inventory.TrySplitStack(quick, index, out int newSlot)) { if (UI != null) UI.Toast("Нет свободного места в рюкзаке для разделения стака"); return false; }
            if (UI != null) UI.Toast($"Стак разделён: {s.DisplayName} → ячейка {Mathf.Max(1, newSlot) + 1}"); // Сообщение (номер ячейки для игрока).
            if (HandItems != null) HandItems.RefreshNow(true); // Если стак в руке — обновить количество/модель.
            return true;
        }

        // Сбрасывает активный фильтр (выработал ресурс или отсоединён вместе со снаряжением).
        void DiscardFilter(string reason)
        {
            _filterHost = 0; _filterCharge = 0f; // Фильтр больше не работает.
            if (UI != null && !string.IsNullOrEmpty(reason)) UI.Toast(reason + ": фильтр израсходован"); // Сообщение.
        }

        // v1.42: попытка сесть за руль — в коопе строго через серверный ServerRpc (проверка занятости кресла).
        void TryEnterDrivingSeat()
        {
            if (Van == null) return; // Нет фургона.
            if (Van.NetworkSyncActive) { Van.NetSync.RequestSeat(VanSeatKind.Driver); return; } // Сеть: разрешение сервера → NetworkVariable<ulong> DriverClientId → EnterDriving.
            EnterDriving(); // Соло: сразу.
        }

        // v1.42: попытка сесть на пассажирское кресло — в коопе через ServerRpc/NetworkVariable<ulong> PassengerClientId.
        void TrySitPassengerSeat()
        {
            if (Van == null) return; // Нет фургона.
            if (Van.NetworkSyncActive) { Van.NetSync.RequestSeat(VanSeatKind.Passenger); return; } // Сеть: ждём разрешения сервера.
            SitPassenger(); UI.Toast("Вы сели на место переднего пассажира. F — встать."); // Соло: сразу.
        }

        // v1.42: встать с пассажирского кресла (локально/по подтверждению сервера).
        void StandUpFromPassenger()
        {
            _passengerSeated = false; _vanLocal = new Vector3(0.55f, VanFloor, 1.35f); ConstrainCabinPosition(); _thirdPersonView = false; _cabinYaw = 0f; _cabinPitch = 0f; _bodyForward = _lookForward; // v1.21: камера возвращается в штатный 1-й вид.
            if (Van != null) // v1.68: отвязываем от якоря кресла в мировую точку салона.
            {
                Vector3 up = Van.transform.up; Vector3 fwd = LunarMath.Tangent(Van.transform.forward, up).normalized; if (fwd.sqrMagnitude < 0.001f) fwd = _lookForward;
                DetachFromSeatAnchor(Van.transform.TransformPoint(_vanLocal), Quaternion.LookRotation(fwd, up));
            }
            if (_body != null) _body.SetRightArmEquipOverride(true); // v1.54: возвращаем слой удержания предмета (вне кресла пассажира).
            if (HandItems != null) { HandItems.SetVehicleWheelHidden(false); HandItems.RefreshNow(true); } // v1.54: предмет снова в руке после подъёма с кресла.
            UpdateCameraTransform(); // Камера в штатной точке стоя.
        }

        // v1.42: вызовы из VanNetworkSync.ApplyLocalSeatState после изменения серверных NetworkVariable кресел.
        public void NetworkEnterDriving()
        {
            if (Van == null || Mode == PlayerMode.Driving) return; // Уже за рулём.
            Van.SetNetworkRemote(false); // Локальная физика у водителя-владельца.
            EnterDriving(); // Штатный вход в режим вождения.
        }

        public void NetworkExitDriving()
        {
            if (Mode == PlayerMode.Driving) ExitDriving(); // Выход из-за руля (кресло освобождено/занято другим).
        }

        public void NetworkSitPassenger()
        {
            if (Van == null || Mode != PlayerMode.InVan || _passengerSeated) return; // Только из салона и если ещё не сидим.
            SitPassenger(); if (UI != null) UI.Toast("Вы сели на место переднего пассажира. F — встать."); // Штатная посадка.
        }

        public void NetworkStandPassenger()
        {
            if (Mode == PlayerMode.InVan && _passengerSeated) StandUpFromPassenger(); // Встаём с кресла пассажира.
        }

        // v1.68: временно отключает NetworkTransform/CharacterController и жёстко привязывает transform игрока в локальных
        // координатах к якорю кресла внутри броневика — пассажир/водитель двигаются строго за сглаженным кузовом без рассинхрона.
        public void AttachToSeatAnchor(Transform anchor, Vector3 localOffset)
        {
            if (anchor == null) return; // Нет якоря кресла.
            _seatAnchor = anchor; _seatLocalOffset = localOffset; // Запоминаем.
            transform.SetParent(anchor, false); // Локальная привязка к якорю внутри броневика.
            transform.localPosition = localOffset; transform.localRotation = Quaternion.identity; transform.localScale = Vector3.one; // Точная локальная поза.
            if (_controller == null) _controller = GetComponent<CharacterController>(); // v1.67: найти контроллер при необходимости.
            if (_controller != null) _controller.enabled = false; // CharacterController временно отключён в кресле.
            _seatDisabledNetTransforms = GetComponentsInChildren<NetworkTransform>(true); // Все NetworkTransform на игроке.
            for (int i = 0; i < _seatDisabledNetTransforms.Length; i++) if (_seatDisabledNetTransforms[i] != null) _seatDisabledNetTransforms[i].enabled = false; // NetworkTransform игрока отключён в кресле.
        }

        // v1.68: отвязывает transform от якоря кресла обратно в мир (при выходе из кресла/гибели/респавне), возвращает NetworkTransform/CharacterController.
        public void DetachFromSeatAnchor(Vector3 worldPos, Quaternion worldRot)
        {
            if (transform.parent != null) transform.SetParent(null, true); // Отвязываем от якоря/броневика.
            transform.position = worldPos; transform.rotation = worldRot; // Мировая поза.
            _seatAnchor = null; _seatLocalOffset = Vector3.zero; // Больше не привязан.
            if (_seatDisabledNetTransforms != null) { for (int i = 0; i < _seatDisabledNetTransforms.Length; i++) if (_seatDisabledNetTransforms[i] != null) _seatDisabledNetTransforms[i].enabled = true; _seatDisabledNetTransforms = null; } // Возвращаем NetworkTransform.
            if (_controller == null) _controller = GetComponent<CharacterController>(); // Контроллер.
            if (_controller != null && !_dead && !IsRagdoll) _controller.enabled = true; // CharacterController снова активен вне кресла.
        }

        void SnapLocalToSeatAnchor()
        {
            if (_seatAnchor == null) return; // Не привязан.
            if (transform.parent != _seatAnchor) transform.SetParent(_seatAnchor, false); // Держим родителя-якорь.
            transform.localPosition = _seatLocalOffset; transform.localRotation = Quaternion.identity; // Точная локальная поза.
        }

        // Сесть за руль (режим Driving).
        void EnterDriving()
        {
            // v1.56: при посадке за руль гарантированно сбрасываем ragdoll — за рулём Space работает как рабочий тормоз, а не подъём.
            if (IsRagdoll || (_ragdoll != null && _ragdoll.IsRagdoll))
            {
                if (_ragdoll != null && _ragdoll.IsRagdoll) _ragdoll.Exit(); // Физика костей выключена, визуал/Animator возвращены.
                IsRagdoll = false; RagdollPromptShown = false; RagdollPromptVisible = false; RagdollImpulse = Vector3.zero; RagdollPromptVisible = false; // Флаги ragdoll сброшены.
                if (_controller != null) _controller.enabled = true; // CharacterController (если есть) включён.
                if (_headBob != null) _headBob.enabled = true; if (Footsteps != null) Footsteps.enabled = true; // Шаги/покачивание в порядке.
                if (HandItems != null) { HandItems.enabled = true; HandItems.RefreshNow(true); } // Предмет в руке снова в работе.
                if (UI != null) UI.SetRagdollPrompt(false); // Подсказка «Встать» скрыта.
            }
            Mode = PlayerMode.Driving; // Режим «за рулём».
            _passengerSeated = false; // Встаём с пассажирского кресла, если сидели.
            _driveYaw = 0f; _drivePitch = 0f; // Сброс обзора.
            Van.CockpitCamera.transform.localRotation = Quaternion.Euler(7f, 0f, 0f); // Базовый взгляд водителя (чуть вниз, дорога видна).
            Van.SetDrivingView(true); // Камера из кабины и зеркала; дверь и ступени убираются.
            Van.InputEnabled = true; // Управление.
            Van.SetParked(false); // Снимаем фургон со стоянки — физика включается.
            // v1.68: жёсткая локальная привязка к DriverSeatAnchor (вместо мировых координат) + отключение NetworkTransform/CharacterController.
            AttachToSeatAnchor(Van.DriverSeatAnchor, new Vector3(0f, DriverRootY - VanRig.DriverSeatAnchorLocalPosition.y, 0f));
            if (!IsAttachedToSeatAnchor) transform.position = Van.transform.TransformPoint(new Vector3(-0.68f, DriverRootY, VanRig.DriverSeatAnchorLocalPosition.z)); // Фолбэк без якоря.
            if (HandItems != null) HandItems.SetVehicleWheelHidden(true); // Настоящие руки водителя держат руль — предмет в руке скрыт.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; // Сбрасываем скорость игрока.
            _camera.enabled = false; // Камера игрока выключается в 1-м лице (слушатель остаётся).
            _listener.enabled = true; // Слушатель.
            if (_thirdPersonView) { _cabinYaw = CabinDefaultYawFor(true); _cabinPitch = CabinDefaultPitch; } // v1.21: если включён 3-й вид — стартуем с обзорной кабиной.
            ApplySeatCameraMode(); UpdateCameraTransform(); // v1.21: 1-е лицо — CockpitCamera, 3-е — камера игрока в салоне.
            if (Van.NetSync != null) Van.NetSync.RefreshLocalAuthorityState(); // v1.42: водитель-владелец получает локальную физику/NetworkTransform.
            // v0.34: старая дефолтная подсказка «За рулём. W/S — газ и тормоз…» удалена.
        }

        // Выйти из-за руля обратно в салон (v0.39: строго F). На скорости фургон продолжает плавный накат по инерции.
        void ExitDriving()
        {
            float exitSpeed = Van != null ? Van.SpeedMps : 0f; // Скорость в момент выхода.
            Mode = PlayerMode.InVan; // Снова в салоне.
            _thirdPersonView = false; _cabinYaw = 0f; _cabinPitch = 0f; // v1.21: при выходе из кресла на F камера возвращается в штатный 1-й вид.
            Van.SetDrivingView(false); // Выключаем вид из кабины.
            if (_body != null) _body.SetDrivingWheelIK(false, null, null); // v1.22: выключаем IK рук на руле, Animator возвращает обычную позу.
            if (HandItems != null) HandItems.SetVehicleWheelHidden(false); // Возвращаем предмет в руку.
            Van.InputEnabled = false; // Управление фургоном недоступно.
            if (exitSpeed > 0.15f) Van.BeginCoast(); else Van.SetParked(true); // v0.40: на любой заметной скорости — плавный накат по инерции (без обнуления velocity и ручника); на месте — стоянка.
            _camera.enabled = true; // Включаем камеру игрока.
            _driveYaw = 0f; _drivePitch = 0f; // Сбрасываем обзор водителя.
            _vanLocal = new Vector3(-0.20f, VanFloor, 1.36f); // Встаём сразу за водительским сиденьем (v1.28: кресло отодвинуто, Z=1.36).
            ConstrainCabinPosition(); // v1.37: выталкиваем из габарита кресла в проход.
            Vector3 up = Van.transform.up; // Верх фургона.
            _lookForward = LunarMath.Tangent(Van.transform.forward, up).normalized; // Смотрим вперёд.
            _pitch = 0f; // Горизонт.
            DetachFromSeatAnchor(Van.transform.TransformPoint(_vanLocal), Quaternion.LookRotation(_lookForward, up)); // v1.68: отвязываем от якоря кресла в мировую точку салона.
            UpdateCameraTransform(); // Обновляем камеру.
            if (Van.NetSync != null) Van.NetSync.RefreshLocalAuthorityState(); // v1.42: кресло водителя освобождено — кузов ведёт NetworkTransform/сервер.
        }

        // Режим водителя: камера уже в фургоне, здесь — только клавиши выхода/карты/радио и подсказки.
        void UpdateDriving(float dt)
        {
            if (!IsAttachedToSeatAnchor) transform.position = Van.transform.TransformPoint(new Vector3(-0.68f, DriverRootY, VanRig.DriverSeatAnchorLocalPosition.z)); // v1.68: в кресле корень уже привязан к DriverSeatAnchor.
            _lookForward = LunarMath.Tangent(Van.transform.forward, Van.PlanetUp).normalized; // Направление фургона (не используется камерой кабины).
            Camera cock = Van.CockpitCamera; // Камера водителя (1-е лицо).
            bool cabinThird = ThirdPersonCabin; // v1.21: 3-е лицо в кресле водителя — обзорная камера строго внутри салона.
            // --- Обзор мышью: 1-е лицо — CockpitCamera; 3-е лицо — орбита в салоне (yaw 360°, pitch -35..+70). ---
            if (cabinThird)
            {
                if (Mouse.current != null && !GameUI.IsAnyUIOpen)
                {
                    Vector2 md = GameSettings.ReadMouseDelta();
                    _cabinYaw += GameSettings.MouseLookYawDelta(md.x); if (_cabinYaw > 180f) _cabinYaw -= 360f; else if (_cabinYaw < -180f) _cabinYaw += 360f;
                    _cabinPitch = Mathf.Clamp(_cabinPitch + GameSettings.MouseLookPitchDelta(md.y), ThirdPersonPitchMin, ThirdPersonPitchMax);
                }
            }
            else if (cock != null && Mouse.current != null && !GameUI.IsAnyUIOpen) // v0.41: можно осматриваться, только если не открыт UI.
            {
                Vector2 md = GameSettings.ReadMouseDelta(); // Дельта мыши (единый контроллер).
                _driveYaw = Mathf.Clamp(_driveYaw + GameSettings.MouseLookYawDelta(md.x), -80f, 80f); // Влево-вправо, не дальше ±80° (единый контроллер).
                _drivePitch = Mathf.Clamp(_drivePitch + GameSettings.MouseLookPitchDelta(md.y), -28f, 7f + DriverMaxPitchUpDegrees); // Наклон ограничен, настройка InvertMouse общая.
                cock.transform.localRotation = Quaternion.Euler(7f - _drivePitch, _driveYaw, 0f); // Наклоняем/поворачиваем камеру вокруг головы водителя.
            }
            // Клавиши вождения.
            if (GameSettings.Pressed(GameAction.Radio)) Van.CycleRadio(); // Радио.
            if (GameSettings.Pressed(GameAction.Map)) World.TryOpenMap(this); // Орбитальная карта.
            if (GameSettings.SeatPressed()) // v0.39/v1.21/v1.42: выйти из-за руля в салон — строго F; в коопе через сервер (NetworkVariable<ulong> DriverClientId).
            {
                if (Van.NetworkSyncActive) Van.NetSync.RequestLeaveSeat(VanSeatKind.Driver); else ExitDriving(); // В сети выйдем по подтверждению сервера.
                return; // Кадр закончен.
            }
            if (cabinThird)
            {
                ApplySeatCameraMode(); // Камера игрока включена, CockpitCamera выключена, руки на руле остаются активны (Van.DrivingViewActive).
                UpdateCameraTransform(); // Обзорная камера строго внутри салона.
            }
            else if (cock != null) // Камера кабины существует.
            {
                Vector3 sp = Vector3.zero, se = Vector3.zero; // По умолчанию без тряски.
                if (World != null && World.StormManager != null) { sp = World.StormManager.CameraShakePos; se = World.StormManager.CameraShakeEuler; } // Тряска от менеджера.
                cock.transform.localPosition = VanRig.DriverEyeAnchorLocalPosition + new Vector3(sp.x, sp.y, 0f) * 0.6f; // v1.28: камера водителя (чуть вперёд/вверх, 2.91, 1.96) + микротряска.
                cock.transform.localRotation = Quaternion.Euler(7f - _drivePitch, _driveYaw, 0f) * Quaternion.Euler(se * 0.65f); // Взгляд + лёгкий доворот.
            }
            // v1.37: за рулём взаимодействие полностью отключено — никаких Raycast-подсказок на E/кнопки, ЛКМ/E не нажимают кнопки торпедо.
            // v1.51: дорожная подсказка водителю удалена — за рулём экран лобового стекла остаётся чистым (без плашки и прицела).
        }

        // v0.21: кнопка/тумблер приборки под центром экрана активной камеры (для тестов/внешних систем).
        public CockpitInteractiveButton AimedCockpitButton(Camera cam)
        {
            if (Mode == PlayerMode.Driving) return null; // v1.37: за рулём Raycast-взаимодействие с кнопками отключено.
            return Van != null && cam != null ? Van.FindAimedCockpitButton(cam, 4f) : null; // Raycast по слоям Cockpit/Interactable (пешком/пассажир).
        }

        // v0.21: нажать кнопку/тумблер под центром экрана активной камеры (тот же путь, что и ЛКМ в UpdateDriving/пассажире).
        public bool TryClickAimedCockpitButton(Camera cam)
        {
            if (Mode == PlayerMode.Driving) return false; // v1.37: за рулём кнопки недоступны.
            CockpitInteractiveButton b = AimedCockpitButton(cam); // Цель.
            if (b == null) return false; // Ничего не наведено.
            b.Press(); // Нажатие: анимация, SFX-клик, LED, действие, счётчик сети.
            return true; // Нажато.
        }

        // Сидит ли игрок на месте переднего пассажира (для тестов/подсказок).
        public bool PassengerSeated => _passengerSeated;
        public bool IsPassenger => Mode == PlayerMode.InVan && _passengerSeated; // v1.54: сидит на пассажирском кресле (IsPassenger == true).
        public bool IsSeated => Mode == PlayerMode.Driving || (Mode == PlayerMode.InVan && _passengerSeated); // v0.95: сидит в кресле водителя или пассажира — Animator только Seated.

        // Бесшовный выход из фургона: только через открытую дверь, сразу на площадку у порога; направление взгляда сохраняется.
        void ExitVan()
        {
            if (Van == null || !Van.DoorOpenForEntry) return; // Через закрытую дверь/убранные ступени нельзя.
            Vector3 dir = Vector3.up; // Плоская Луна: нормаль — вверх.
            Vector3 camFwd = _camera.transform.forward; // Текущий взгляд.
            Mode = PlayerMode.OnFoot; // Пешком.
            Van.SetDrivingView(false); Van.InputEnabled = false; Van.SetParked(true); // Фургон остаётся на месте.
            _passengerSeated = false; // Выходим стоя.
            Vector3 outside = Van.transform.TransformPoint(new Vector3(VanRig.DoorLandingX, 0.98f, 1.0f)); // Площадка (порожек) на уровне пола (сдвинута с расширенной дверью).
            if (IsAttachedToSeatAnchor || transform.parent != null) DetachFromSeatAnchor(outside, Quaternion.LookRotation(LunarMath.Tangent(camFwd, dir).normalized, dir)); // v1.68: страховка от якоря кресла.
            transform.position = outside; // Ставим ноги на площадку.
            // Смотрим туда же, куда смотрели в салоне (обычно в сторону выхода), в плоскости планеты.
            _lookForward = LunarMath.Tangent(camFwd, dir).normalized; // Сохраняем направление взгляда.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van.transform.right, dir).normalized; // Запас — наружу от фургона.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _grounded = true; _vanMoveSpeed = 0f; // Скорости.
            _thirdPersonView = false; _cabinYaw = 0f; _cabinPitch = 0f; _bodyForward = _lookForward; ApplySeatCameraMode(); // v1.21: выход — штатный 1-й лица.
            if (_body != null) { _body.SetDrivingWheelIK(false, null, null); _body.SetRightArmEquipOverride(true); } if (HandItems != null) HandItems.SetVehicleWheelHidden(false); // v1.22/v1.54: сброс IK руля/скрытия предмета и слоя удержания.
            if (TrySnapToGround(transform.position, dir, 0.8f, out Vector3 snapped, out _)) transform.position = snapped; // Прилипаем к ступени-площадке.
            _camera.enabled = true; _listener.enabled = true; // Камера игрока.
            UpdateCameraTransform(); // Камера (высота глаз та же — переход бесшовный).
            UI.ShowPrompt(""); // v0.34: старая подсказка при выходе удалена.
        }

        // Чтение WASD: возвращает x = вправо-влево, y = вперёд-назад.
        Vector2 ReadMove()
        {
            float x = (GameSettings.Held(GameAction.Right) ? 1f : 0f) - (GameSettings.Held(GameAction.Left) ? 1f : 0f); // Вправо − влево.
            float y = (GameSettings.Held(GameAction.Forward) ? 1f : 0f) - (GameSettings.Held(GameAction.Back) ? 1f : 0f); // Вперёд − назад.
            return new Vector2(x, y); // Вектор ввода (GameSettings.Held сам проверяет клавиатуру и тестовый ввод).
        }

        // Двигает капсулу игрока с учётом столкновений: капсульный каст + скольжение по поверхности (до 3 итераций).
        void MoveCapsule(ref Vector3 pos, Vector3 move, Vector3 up, int mask)
        {
            for (int iter = 0; iter < 3; iter++) // До трёх итераций скольжения.
            {
                float dist = move.magnitude; // Длина остатка движения.
                if (dist < 1e-5f) break; // Двигать нечего.
                Vector3 dir = move / dist; // Единичное направление.
                Vector3 p1 = pos + up * (Radius + 0.02f); // Нижний центр капсулы.
                Vector3 p2 = pos + up * (Height - Radius - 0.02f); // Верхний центр капсулы.
                if (Physics.CapsuleCast(p1, p2, Radius, dir, out RaycastHit hit, dist + 0.03f, mask, QueryTriggerInteraction.Ignore)) // Если впереди препятствие.
                {
                    float safe = Mathf.Max(0f, hit.distance - 0.03f); // Сколько можно пройти до касания.
                    pos += dir * safe; // Проходим безопасную часть.
                    move -= dir * safe; // Остаток движения.
                    move = Vector3.ProjectOnPlane(move, hit.normal); // Скользим вдоль поверхности.
                }
                else // Препятствий нет.
                {
                    pos += move; // Проходим весь остаток.
                    break; // Готово.
                }
            }
            if (Vector3.Distance(pos, _spawnPos) > 20000f) pos = _spawnPos; // Защита от вылета за пределы мира.
        }

        // v1.37: удерживает персонажа в габаритах салона и не даёт проходить сквозь твёрдые коллайдеры кресел/торпедо.
        // Коллайдеры описаны точными XZ-габаритами префабов (Van.CabinObstacles); круг радиуса CabinPlayerRadius
        // плавно выталкивается из прямоугольников, поэтому вдоль препятствий можно скользить, а проход между креслами свободен.
        void ConstrainCabinPosition()
        {
            for (int iter = 0; iter < 3; iter++) // Несколько итераций для углов/стыков.
            {
                bool inDoorZ = _vanLocal.z > 0.34f && _vanLocal.z < 1.66f; // Напротив двери.
                bool canExit = inDoorZ && Van != null && Van.DoorOpenForEntry; // Дверь открыта и ступени выдвинуты.
                float maxX = inDoorZ ? (canExit ? 1.40f : 1.20f) : VanHalfWidth; // У закрытой двери дальше 1.20 не пускаем.
                _vanLocal.x = Mathf.Clamp(_vanLocal.x, -VanHalfWidth, maxX); // Границы по ширине.
                _vanLocal.z = Mathf.Clamp(_vanLocal.z, VanZMin, VanZMax); // Не заходим в кухню и панель.
                // Свободный центральный проход: не даём входить в габариты верстака (слева) и генератора/щитка (справа).
                if (_vanLocal.z > -2.15f && _vanLocal.z < -0.60f && _vanLocal.x < -0.92f) _vanLocal.x = -0.92f; // Верстак у левой стены.
                if (_vanLocal.z > -2.80f && _vanLocal.z < -0.82f && _vanLocal.x > 0.90f) _vanLocal.x = 0.90f; // Генератор/щиток у правой стены.
                bool pushed = false;
                if (Van != null)
                {
                    IReadOnlyList<VanRig.CabinObstacle> obstacles = Van.CabinObstacles; // Точные габариты кресел/торпедо.
                    for (int i = 0; i < obstacles.Count; i++)
                    {
                        VanRig.CabinObstacle o = obstacles[i];
                        if (o.MaxY <= VanFloor + 0.12f || o.MinY >= VanFloor + Height) continue; // Не пересекаемся по высоте.
                        float r = CabinPlayerRadius; float dx = _vanLocal.x - o.Center.x, dz = _vanLocal.z - o.Center.y; // Смещение от центра препятствия.
                        float qx = Mathf.Clamp(dx, -o.HalfExtents.x, o.HalfExtents.x), qz = Mathf.Clamp(dz, -o.HalfExtents.y, o.HalfExtents.y); // Ближайшая точка прямоугольника.
                        float ex = dx - qx, ez = dz - qz; float d2 = ex * ex + ez * ez; // Вектор от ближайшей точки к игроку.
                        if (d2 >= r * r) continue; // Не пересекаемся.
                        if (d2 > 1e-6f) { float d = Mathf.Sqrt(d2); float push = r - d; _vanLocal.x += ex / d * push; _vanLocal.z += ez / d * push; } // Выталкиваем по нормали (скольжение).
                        else // Центр круга внутри прямоугольника — выталкиваем по ближайшей грани.
                        {
                            float px = o.HalfExtents.x - Mathf.Abs(dx), pz = o.HalfExtents.y - Mathf.Abs(dz);
                            if (px < pz)
                            {
                                float side = Mathf.Abs(dx) < 1e-4f ? -Mathf.Sign(o.Center.x) : Mathf.Sign(dx); // Точно по центру — выталкиваем в центральный проход (к x=0).
                                _vanLocal.x = o.Center.x + side * (o.HalfExtents.x + r);
                            }
                            else
                            {
                                float side = Mathf.Abs(dz) < 1e-4f ? -1f : Mathf.Sign(dz); // Точно по центру — выталкиваем назад, в салон.
                                _vanLocal.z = o.Center.y + side * (o.HalfExtents.y + r);
                            }
                        }
                        pushed = true;
                    }
                }
                if (!pushed) break; // Стабильно — готово.
            }
            _vanLocal.y = VanFloor; // Ноги на полу.
        }

        // Ищет рельеф под ногами лучом сверху вниз. Если земля в пределах maxDist — возвращает точку на меше и нормаль.
        bool TrySnapToGround(Vector3 pos, Vector3 up, float maxDist, out Vector3 snapped, out Vector3 normal)
        {
            snapped = pos; normal = up; // По умолчанию ничего не меняем.
            Vector3 origin = pos + up * (maxDist + 0.25f); // Стартуем чуть выше максимальной дистанции.
            float rayLen = maxDist * 2f + 1.25f; // Луч проходит вниз до pos - (maxDist + 1.0).
            int groundMask = (1 << Layers.Terrain) | (1 << Layers.Step); // Земля и ступени фургона.
            if (!Physics.Raycast(origin, -up, out RaycastHit hit, rayLen, groundMask, QueryTriggerInteraction.Ignore)) return false; // Земли нет — возвращаем false.
            float heightAbove = Vector3.Dot(pos - hit.point, up); // Насколько ноги выше точки земли (минус — если ниже).
            if (heightAbove > maxDist + 0.15f) return false; // Земля слишком далеко внизу — не притягиваем.
            if (heightAbove < -1.5f) return false; // Слишком глубоко под землёй — не телепортируем (защита от ложных срабатываний).
            snapped = hit.point + up * 0.03f; // Ставим ноги на меш с зазором строго по вертикали (смещение вдоль наклонной нормали уводило бы персонажа с горки).
            normal = hit.normal; // Запоминаем нормаль (для проверки крутизны).
            return true; // Нашли землю.
        }

        // v1.38: точный контакт с землёй для приземления: принимает поверхность только в пределах maxAbove над ногами (без допуска +0.15 м),
        // чтобы не «примагничивать» игрока к земле за 0.4 м до касания.
        bool TryGroundContact(Vector3 pos, Vector3 up, float maxAbove, out Vector3 snapped, out Vector3 normal)
        {
            snapped = pos; normal = up;
            Vector3 origin = pos + up * (maxAbove + 0.5f);
            float rayLen = maxAbove + 1.25f;
            int groundMask = (1 << Layers.Terrain) | (1 << Layers.Step);
            if (!Physics.Raycast(origin, -up, out RaycastHit hit, rayLen, groundMask, QueryTriggerInteraction.Ignore)) return false;
            float heightAbove = Vector3.Dot(pos - hit.point, up);
            if (heightAbove > maxAbove || heightAbove < -0.75f) return false;
            snapped = hit.point + up * 0.03f; normal = hit.normal; return true;
        }

        // Снимок игрока для сохранения (в мультиплеере хост вызовет это для каждого игрока).
        public PlayerSave CapturePlayerSave(string id = "host", bool isHost = true)
        {
            PlayerSave ps = new PlayerSave(); // Новый снимок.
            ps.playerId = id; ps.isHost = isHost; // ID и признак хоста.
            CharacterProfile prof = CharacterProfile.Current; ps.profileId = prof != null ? prof.ProfileId : id; ps.nickname = prof != null ? prof.nickname : id; // v1.12: уникальный ID профиля и никнейм для кооп-сейва.
            ps.position = transform.position; // Позиция корня.
            ps.up = Mode == PlayerMode.OnFoot ? Up : Van.transform.up; // Локальная вертикаль.
            ps.lookForward = _lookForward; // Взгляд.
            ps.hp = _hp; ps.helmetOn = true; ps.mode = (int)Mode; // Состояние (v1.20: шлем всегда надет).
            ps.hasEquipment = true; ps.equipment = SaveSystem.PackEquipment(Inventory); ps.oxygen = _oxygen; ps.filterCharge = _filterCharge; ps.filterHost = _filterHost; ps.filterActive = FilterActive; // Экипировка и выживание.
            ps.radiation = Health != null ? Mathf.Clamp01(Health.RadiationLevel) : 0f; // Показатель радиации (v0.19).
            ps.selectedQuick = Inventory.SelectedQuick; // Выбранный слот.
            ps.slots = SaveSystem.PackInventory(Inventory); // Рюкзак.
            ps.quick = SaveSystem.PackQuick(Inventory); // Быстрые слоты.
            return ps; // Готово.
        }

        // Восстанавливает игрока из сохранения (после того как мир и фургон уже восстановлены).
        public void RestoreFromSave(PlayerSave ps, VanRig van)
        {
            if (ps == null) return; // Нечего восстанавливать.
            _dead = false; RestoreDeathVisuals(); // v1.15: загрузка/продолжение — игрок жив, визуал и системы восстановлены.
            _thirdPersonView = false; _cabinYaw = 0f; _cabinPitch = 0f; // v1.21: после загрузки — штатный 1-й вид.
            if (_body != null) { _body.SetDrivingWheelIK(false, null, null); _body.SetRightArmEquipOverride(true); } if (HandItems != null) HandItems.SetVehicleWheelHidden(false); // v1.22/v1.54: сброс перед применением режима.
            SaveSystem.UnpackInventory(Inventory, ps); // Инвентарь.
            UI.RefreshHotbar(); // Обновляем HUD.
            _hp = Mathf.Clamp(ps.hp, 1f, 100f); _helmetOn = true; _respawning = false; // HP; шлем всегда надет.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _pitch = 0f; // Сбрасываем скорости.
            Vector3 up = Vector3.up; // Плоская Луна: верх — всегда мировая вертикаль.
            Vector3 look = LunarMath.Tangent(ps.lookForward, up); // Горизонтальный взгляд.
            if (look.sqrMagnitude < 0.001f) look = LunarMath.Tangent(Vector3.forward, up); // Если вырожден — вперёд.
            look.Normalize(); // Нормируем.
            if (ps.mode == (int)PlayerMode.Driving && van != null) // Сохранены за рулём.
            {
                Mode = PlayerMode.Driving; // Режим вождения.
                van.SetDrivingView(true); van.InputEnabled = true; van.SetParked(false); // Камера кабины, ввод и активная физика.
                ApplySeatCameraMode(); _listener.enabled = true; // v1.21: 1-е лицо за рулём — CockpitCamera (камера игрока выключена).
                transform.position = van.transform.TransformPoint(new Vector3(-0.68f, DriverRootY, VanRig.DriverSeatAnchorLocalPosition.z)); // Корень в кабине (v1.22: +0.14 м).
                if (HandItems != null) HandItems.SetVehicleWheelHidden(true); // За рулём предмет в руке скрыт.
                _driveYaw = 0f; _drivePitch = 0f; // Сброс обзора.
                if (van.CockpitCamera != null) van.CockpitCamera.transform.localRotation = Quaternion.Euler(7f, 0f, 0f); // Базовый взгляд.
                _lookForward = look; // Взгляд.
            }
            else if (ps.mode == (int)PlayerMode.InVan && van != null) // Сохранены в салоне.
            {
                Mode = PlayerMode.InVan; // Режим салона.
                van.SetDrivingView(false); van.InputEnabled = false; van.SetParked(true); // Без вида из кабины, фургон на стоянке.
                _camera.enabled = true; _listener.enabled = true; // Камера игрока.
                Vector3 lp = van.transform.InverseTransformPoint(ps.position); // Локальная позиция из сохранения.
                lp.x = Mathf.Clamp(lp.x, -VanHalfWidth, 1.37f); lp.z = Mathf.Clamp(lp.z, VanZMin, VanZMax); lp.y = VanFloor; // Ограничиваем расширенным салоном.
                _passengerSeated = false; // После загрузки — стоя в салоне.
                _vanLocal = lp; // Запоминаем.
                ConstrainCabinPosition(); // v1.37: не оставляем игрока внутри кресла/торпедо.
                transform.position = van.transform.TransformPoint(_vanLocal); // Ставим корень.
                _lookForward = look; // Взгляд.
                UpdateCameraTransform(); // Камера.
            }
            else // Пешком.
            {
                SpawnAt(ps.position, up, look); // Спавним в сохранённой точке (сбрасывает камеру/HP/шлем).
                _hp = Mathf.Clamp(ps.hp, 1f, 100f); _helmetOn = true; // Возвращаем HP; шлем всегда надет.
                _grounded = true; _verticalSpeed = 0f; // Прижимаем к земле.
                if (Physics.Raycast(ps.position + up * 2f, -up, out RaycastHit hit, 4f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) transform.position = hit.point + up * 0.03f; // Прилипаем к рельефу (зазор по вертикали — без самопроизвольного сползания).
                _camera.enabled = true; _listener.enabled = true; // Камера игрока.
                UpdateCameraTransform(); // Камера.
            }
            // v0.19: восстанавливаем HP/экипировку/кислород/фильтр ПОСЛЕ SpawnAt, иначе SpawnAt сбрасывал O₂ на 100% и фильтр.
            _hp = Mathf.Clamp(ps.hp, 1f, 100f); _respawning = false; // HP из сохранения.
            RestoreEquipmentAndSurvival(ps); // 5 слотов экипировки, кислород, активный фильтр, RAD и шлем.
        }

        // Восстанавливает экипировку, кислород и фильтр из сохранения (старые сохранения без экипировки считаются стартовым комплектом).
        void RestoreEquipmentAndSurvival(PlayerSave ps)
        {
            if (ps.hasEquipment) // Новое сохранение: восстанавливаем слоты экипировки и ресурсы.
            {
                SaveSystem.UnpackEquipment(Inventory, ps); // 5 слотов экипировки (шлем принудительно в слоте «Голова»).
                Inventory.EquipPermanentHelmet(); _helmetOn = true; // v1.20: шлем всегда надет.
                _oxygen = Mathf.Clamp(ps.oxygen, 0f, 100f); // Кислород.
                _filterHost = Mathf.Clamp(ps.filterHost, 0, 3); _filterCharge = Mathf.Clamp(ps.filterCharge, 0f, 100f); // Фильтр.
                if (_filterHost != 0 && _filterCharge <= 0f) { _filterHost = 0; _filterCharge = 0f; } // Пустой фильтр не активен.
                if (_filterHost == 3 && !BackpackEquipped) { _filterHost = 0; _filterCharge = 0f; } // Нет рюкзака — фильтр снят (шлем постоянный, host 2 всегда валиден).
            }
            else // Старое сохранение: стартовый комплект уже надет, шлем постоянный, баллон полный.
            {
                Inventory.EquipPermanentHelmet(); _helmetOn = true;
                _oxygen = 100f; _filterHost = 0; _filterCharge = 0f; // Чистый баллон.
            }
            _warnedOxygenLow = false; _warnedOxygenEmpty = false; // Предупреждения.
            if (Health != null) { Health.ResetState(); Health.RestoreRadiation(ps.radiation); } // Сбрасываем эффекты и восстанавливаем сохранённый RAD (v0.19).
            RefreshEquipmentUI(); // Обновляем HUD/окно.
        }

        // Обновляет видимое тело: 1-е лицо — LocalHeadHidden (ShadowsOnly) и корпус позади камеры; 3-е лицо/кресло — полный скафандр со шлемом.
        void UpdateBody(float dt)
        {
            if (_body == null) return; // Тела нет (например, в старых сохранениях сцены).
            _body.SetCameraPitch(_pitch); // v1.38: правая рука/предмет в 1-м лице следуют вертикальному наклону камеры.
            Vector3 up = Mode == PlayerMode.OnFoot ? Up : Van.transform.up; // Нормаль опоры.
            Vector3 flat = LunarMath.Tangent(_lookForward, up); // Горизонтальное направление взгляда.
            if (flat.sqrMagnitude < 0.001f) flat = LunarMath.Tangent(Van != null ? Van.transform.forward : Vector3.forward, up); // Защита от вырождения.
            bool cabinThird = ThirdPersonCabin; // 3-е лицо в кресле водителя/пассажира.
            bool footThird = ThirdPersonOnFoot; // 3-е лицо пешком.
            if (Mode == PlayerMode.Driving)
            {
                // v1.22: тело водителя видно всегда (в 1-м лице голова/шлем скрыты LocalHeadHidden, видны настоящие руки на руле; в 3-м — полный скафандр).
                if (!_body.gameObject.activeSelf) _body.gameObject.SetActive(true);
                _body.SetFirstPerson(!cabinThird); // 1-е лицо — LocalHeadHidden (ShadowsOnly); 3-е лицо — голова/шлем видны.
                _body.SetEquipment(true, true, true, true, false); // v1.38: скафандр всегда надет; v1.29: за рулём объёмный рюкзак сзади снимается, чтобы не утопал в спинке кресла.
                Vector3 seatFwd = LunarMath.Tangent(Van.transform.forward, up).normalized;
                _body.transform.position = Van.transform.TransformPoint(SeatedBodyRootLocal);
                _body.transform.rotation = Quaternion.LookRotation(seatFwd, up);
                transform.rotation = Quaternion.LookRotation(seatFwd, up);
                // v1.22: two-bone IK настоящих рук космонавта к LeftHandGrip/RightHandGrip на вращающемся руле (вес 1.0).
                _body.SetDrivingWheelIK(Van.LeftHandGrip != null && Van.RightHandGrip != null, Van.LeftHandGrip, Van.RightHandGrip);
                _body.AnimateLocomotion(0f, 0f, 0f, true, false, false, false, dt, true, 0f);
                _jumpAnimPending = false; _landAnimPending = false;
                return;
            }
            if (!_body.gameObject.activeSelf) _body.gameObject.SetActive(true); // В пешем режиме и салоне тело видно.
            if (_body.WheelIKActive) _body.SetDrivingWheelIK(false, null, null); // v1.22: вне кресла водителя IK руля выключен.
            bool thirdPerson = footThird || cabinThird;
            _body.SetFirstPerson(!thirdPerson); // 3-е лицо — голова/шлем видны; 1-е лицо — LocalHeadHidden (ShadowsOnly).
            bool inSeatVisual = Mode == PlayerMode.InVan && _passengerSeated; // v1.29: пассажир в кресле — рюкзак тоже временно снимается сзади.
            _body.SetEquipment(true, true, true, true, BackpackEquipped && !inSeatVisual); // v1.38: скафандр всегда надет; визуал рюкзака (в кресле без рюкзака).
            bool firstPersonOnFoot = Mode == PlayerMode.OnFoot && !footThird; // v1.47: именно пеший вид от 1-го лица.
            float backTarget = firstPersonOnFoot && _pitch < -FirstPersonTorsoBackPitchThreshold ? FirstPersonTorsoBackDistance : 0f; // Взгляд вниз >35° (отрицательный _pitch) — туловище назад на 0.12 м.
            _firstPersonTorsoBack = Mathf.MoveTowards(_firstPersonTorsoBack, backTarget, Mathf.Max(0f, dt) * 1.6f); // Плавный сдвиг (~0.08 с).
            float eyeZ = 0.40f + (firstPersonOnFoot ? _firstPersonTorsoBack : 0f); // Точка глаз относительно корпуса: 0.40 + сдвиг туловища (якорь камеры +0.16 двигает и корпус, сохраняя обзор рук).
            _body.SetFirstPersonEyeLocalZ(eyeZ); // Точка вращения правой руки/предмета вокруг глаз совпадает с камерой.
            float anchorShift = firstPersonOnFoot ? FirstPersonCameraForwardOffset : 0f; // v1.47: якорь камеры/корпуса на 0.16 м вперёд по +Z.
            Vector3 bodyForward;
            if (Mode == PlayerMode.InVan && _passengerSeated) // v1.21/v1.54: пассажир в кресле (и 1-е, и 3-е лицо) — тело ровно на сиденье (PassengerBodyRootLocal), лицом вперёд; больше не на 0.40 м позади камеры.
            {
                bodyForward = LunarMath.Tangent(Van.transform.forward, up).normalized;
                _bodyForward = bodyForward;
                _body.transform.position = Van.transform.TransformPoint(PassengerBodyRootLocal);
            }
            else if (Mode == PlayerMode.OnFoot && footThird) // v1.21: 3-е лицо пешком — корпус в корне (ногах) и плавно повёрнут по движению/прицелу.
            {
                bodyForward = LunarMath.Tangent(_bodyForward.sqrMagnitude > 0.0001f ? _bodyForward : flat, up).normalized;
                if (bodyForward.sqrMagnitude < 0.001f) bodyForward = flat.normalized;
                _bodyForward = bodyForward;
                _body.transform.position = transform.position;
            }
            else // 1-е лицо: корпус на 0.40 м позади якоря камеры (+0.12 м назад при взгляде вниз >35°); якорь вынесен на 0.16 м вперёд по +Z.
            {
                bodyForward = flat.normalized;
                _bodyForward = bodyForward;
                _body.transform.position = transform.position + bodyForward * anchorShift - bodyForward * (0.40f + (firstPersonOnFoot ? _firstPersonTorsoBack : 0f));
            }
            _body.transform.rotation = Quaternion.LookRotation(bodyForward, up);
            transform.rotation = Quaternion.LookRotation(bodyForward, up); // Корень/контроллер (+Z) синхронизирован с корпусом — сеть и сохранения.
            // Animator Blend Tree (VelocityX/VelocityZ), спринт, прыжок/приземление и процедурный fallback.
            float vx = 0f, vz = 0f, animSpeed, planarSpeed; bool animGrounded = true, animSprint = false; bool seated = Mode == PlayerMode.InVan && _passengerSeated;
            if (Mode == PlayerMode.OnFoot)
            {
                animSpeed = _velocity.magnitude; planarSpeed = animSpeed; animGrounded = _grounded; animSprint = IsSprinting;
                if (animSpeed > 0.01f)
                {
                    Vector3 fwdDir = footThird ? bodyForward : LunarMath.Tangent(_lookForward, Up).normalized; // В 3-м лице анимация бега — вперёд по корпусу.
                    if (fwdDir.sqrMagnitude < 0.001f) fwdDir = flat.normalized;
                    Vector3 rightDir = Vector3.Cross(Up, fwdDir).normalized;
                    float mag = animSpeed <= 4.05f ? animSpeed / 4f : 1f + (animSpeed - 4f) / 1.6f; // Нормировка: ходьба 4 м/с → 1, бег 5.6 м/с → 2.
                    Vector3 vdir = _velocity.normalized;
                    vx = Vector3.Dot(vdir, rightDir) * mag; vz = Vector3.Dot(vdir, fwdDir) * mag;
                }
            }
            else if (seated) { animSpeed = 0f; planarSpeed = 0f; vx = 0f; vz = 0f; animGrounded = true; animSprint = false; } // Пассажир сидит — поза Seated.
            else { animSpeed = _vanMoveSpeed; planarSpeed = _vanMoveSpeed; vx = 0f; vz = Mathf.Clamp(_vanMoveSpeed / 2.2f, 0f, 1f); animGrounded = true; animSprint = false; } // В салоне стоя/идёт.
            _body.AnimateLocomotion(vx, vz, animSpeed, animGrounded, animSprint, _jumpAnimPending, _landAnimPending, dt, seated, planarSpeed);
            _jumpAnimPending = false; _landAnimPending = false;
        }

        // v0.51: посадка пассажира строго в зеркальную точку PassengerSeatAnchor (X = -driverAnchor.x, те же Y/Z, взгляд строго вперёд).
        void SnapPassengerToAnchor()
        {
            Vector3 anchorLocal = Van != null && Van.PassengerSeatAnchor != null ? Van.PassengerSeatAnchor.localPosition : VanRig.PassengerSeatAnchorLocalPosition; // v1.54: точка посадки пассажира (сдвинута вперёд, Z=2.02) в осях фургона.
            _vanLocal = anchorLocal - Vector3.up * VanEyeHeight; // Корень ниже на высоту глаз: камера (+VanEyeHeight) попадает ровно в анкор.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; // В кресле не двигаемся.
        }

        // v0.51: сесть на пассажирское кресло: позиция/высота камеры из PassengerSeatAnchor, начальный взгляд строго вперёд по оси фургона
        // (без кривого наклона от предыдущего положения), далее мышь свободно вращает обзор с общей настройкой инверсии.
        void SitPassenger()
        {
            _passengerSeated = true; // Сидим.
            AttachToSeatAnchor(Van != null ? Van.PassengerSeatAnchor : null, new Vector3(0f, -VanEyeHeight, 0f)); // v1.68: жёсткая локальная привязка к PassengerSeatAnchor (+ отключение NetworkTransform/CharacterController).
            SnapPassengerToAnchor(); // Зеркальная позиция (локальный _vanLocal для выхода/фолбэка).
            Vector3 up = Van != null ? Van.transform.up : Vector3.up; // Верх фургона.
            Vector3 fwd = Vector3.forward; // Локальный взгляд анкера (localRotation = identity → строго вперёд).
            if (Van != null && Van.PassengerSeatAnchor != null) fwd = Van.transform.TransformDirection(Van.PassengerSeatAnchor.localRotation * Vector3.forward); // Вперёд по ориентации анкера.
            _lookForward = LunarMath.Tangent(fwd, up).normalized; // Горизонтальный взгляд строго вперёд.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van != null ? Van.transform.forward : Vector3.forward, up).normalized; // Защита.
            _pitch = 0f; // Горизонт без наклона/крена.
            _bodyForward = _lookForward; _cabinYaw = CabinDefaultYawFor(false); _cabinPitch = CabinDefaultPitch; // v1.21: при 3-м виде — обзорная камера спереди-сверху.
        }

        // v1.21: SphereCast камеры 3-го лица от точки орбиты к желаемой позиции — не проваливается под землю и не уходит в стены/фургон.
        Vector3 ResolveOrbitCameraCollision(Vector3 origin, Vector3 desired, float radius, int mask, float minDistance)
        {
            Vector3 delta = desired - origin; float dist = delta.magnitude; if (dist < 0.001f) return desired;
            Vector3 dir = delta / dist;
            if (Physics.SphereCast(origin, radius, dir, out RaycastHit hit, dist, mask, QueryTriggerInteraction.Ignore))
                return origin + dir * Mathf.Clamp(hit.distance - 0.02f, Mathf.Min(0.05f, dist), dist); // Не проходим сквозь препятствие даже вплотную к персонажу.
            return desired;
        }

        // v1.21: орбитальная камера 3-го лица пешком: позади и выше (дистанция 3.2 м, высота 1.6 м), yaw 360°, pitch -35..+70.
        void ComputeThirdPersonFootCamera(Vector3 up)
        {
            Vector3 f = _lookForward.sqrMagnitude > 0.0001f ? _lookForward.normalized : transform.forward;
            Vector3 viewDir = (Quaternion.LookRotation(f, up) * Quaternion.Euler(-_pitch, 0f, 0f)) * Vector3.forward;
            Vector3 pivot = transform.position + up * ThirdPersonHeightOffset;
            Vector3 desired = pivot - viewDir * ThirdPersonDistance;
            Vector3 camPos = ResolveOrbitCameraCollision(pivot, desired, ThirdPersonCollisionRadius, MoveMask, 0.35f);
            _camera.transform.position = camPos;
            _camera.transform.rotation = Quaternion.LookRotation(viewDir.normalized, up); // Центральный луч = ViewportPointToRay(0.5,0.5).
        }

        // v1.21: обзорная камера 3-го лица в кресле водителя/пассажира строго внутри салона: орбита вокруг центра между креслами (радиус ~1.05 м),
        // SphereCast по внутренним препятствиям + жёсткий clamp позиции в локальном объёме кабины (крыша/стены/двери/пол).
        void ComputeThirdPersonCabinCamera()
        {
            Quaternion localView = Quaternion.Euler(-_cabinPitch, _cabinYaw, 0f);
            Vector3 viewDirLocal = localView * Vector3.forward;
            Vector3 desiredLocal = CabinOrbitCenterLocal - viewDirLocal * CabinOrbitRadius;
            Vector3 centerW = Van.transform.TransformPoint(CabinOrbitCenterLocal);
            Vector3 desiredW = Van.transform.TransformPoint(desiredLocal);
            Vector3 delta = desiredW - centerW; float dist = delta.magnitude;
            if (dist > 0.001f)
            {
                int interiorMask = (1 << Layers.Prop) | (1 << Layers.WheelBody); // Внутренние препятствия (внешний корпус не мешает старту из центра).
                if (Physics.SphereCast(centerW, 0.10f, delta / dist, out RaycastHit hit, dist, interiorMask, QueryTriggerInteraction.Ignore))
                {
                    float d = Mathf.Clamp(hit.distance - 0.02f, Mathf.Min(0.05f, dist), dist); desiredW = centerW + (delta / dist) * d;
                }
            }
            Vector3 local = Van.transform.InverseTransformPoint(desiredW);
            local.x = Mathf.Clamp(local.x, CabinCameraBoundsMin.x, CabinCameraBoundsMax.x);
            local.y = Mathf.Clamp(local.y, CabinCameraBoundsMin.y, CabinCameraBoundsMax.y);
            local.z = Mathf.Clamp(local.z, CabinCameraBoundsMin.z, CabinCameraBoundsMax.z);
            Vector3 camW = Van.transform.TransformPoint(local);
            _camera.transform.position = camW;
            Vector3 targetW = Van.transform.TransformPoint(CabinOrbitCenterLocal + new Vector3(0f, 0.05f, 0f));
            Vector3 look = targetW - camW; if (look.sqrMagnitude < 0.0001f) look = Van.transform.forward;
            _camera.transform.rotation = Quaternion.LookRotation(look.normalized, Van.transform.up); // Всегда смотрит в центр между креслами.
        }

        // Ставит камеру относительно корня игрока: 1-е лицо (снаружи/в салоне) или 3-е лицо (пешком/в кресле).
        void UpdateCameraTransform()
        {
            Vector3 up = Mode == PlayerMode.OnFoot ? Up : Van.transform.up; // Нормаль: планета или фургон.
            _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // Держим направление в касательной плоскости.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van != null ? Van.transform.forward : Vector3.forward, up).normalized; // Если выродилось — берём вперёд фургона.
            bool thirdFoot = ThirdPersonOnFoot; // v1.21: 3-е лицо пешком.
            bool thirdCabin = ThirdPersonCabin; // v1.21: 3-е лицо в кресле водителя/пассажира.
            if (thirdFoot) ComputeThirdPersonFootCamera(up);
            else if (thirdCabin) ComputeThirdPersonCabinCamera();
            else
            {
                float eye = Mode == PlayerMode.OnFoot ? EyeHeight : VanEyeHeight; // v0.51: в салоне/на кресле пассажира единая высота глаз 1.62 от корня.
                if (Mode != PlayerMode.OnFoot && _passengerSeated && Van != null) _camera.transform.position = Van.PassengerEyeAnchor != null ? Van.PassengerEyeAnchor.position : Van.transform.TransformPoint(VanRig.PassengerEyeAnchorLocalPosition); // v1.54: камера пассажира в PassengerEyeAnchor — реальный уровень глаз сидящего + 0.16 м вперёд перед визором шлема.
                else if (Mode == PlayerMode.OnFoot) _camera.transform.position = transform.position + up * eye + LunarMath.Tangent(_lookForward, up).normalized * FirstPersonCameraForwardOffset; // v1.47: камера 1-го лица на 0.16 м вперёд (уровень глаз перед лицом).
                else _camera.transform.position = transform.position + up * eye; // Позиция камеры в салоне/на кресле.
                _camera.transform.rotation = Quaternion.LookRotation(_lookForward, up) * Quaternion.Euler(-_pitch, 0f, 0f); // Ориентация: взгляд + наклон.
            }
            if (!ThirdPersonCameraActive && World != null && World.StormManager != null) // Лёгкая реалистичная тряска камеры от порывов бури (только 1-е лицо; в 3-м камера строго в коллизии/салоне).
            {
                Vector3 sp = World.StormManager.CameraShakePos; Vector3 se = World.StormManager.CameraShakeEuler; // Смещение и доворот.
                if (sp.sqrMagnitude > 0.0000001f || se.sqrMagnitude > 0.0000001f)
                {
                    _camera.transform.position += _camera.transform.right * sp.x + _camera.transform.up * sp.y; // Микросмещение в плоскости кадра.
                    _camera.transform.rotation *= Quaternion.Euler(se); // Микродоворот.
                }
            }
            HeadBobController hb = GetHeadBob(); if (hb != null && !ThirdPersonCameraActive) hb.ApplyToCamera(_camera); // Head Bobbing только в 1-м лице; прицел 3-го лица — строго ViewportPointToRay(0.5,0.5).
        }

        // Здоровье, кислород, радиация, фильтр и безопасная зона: делегируем в HealthSystem (он же обновляет HUD).
        void UpdateHealthAndStatus(float dt)
        {
            if (Health != null) Health.Tick(dt); // Вся логика выживания и HUD — в HealthSystem.
        }

        // Инициализация HealthSystem, событий гибели и звуков игрока (удушье, счётчик Гейгера) из AudioLibrary.
        void InitHealthAndAudio()
        {
            Health = new HealthSystem(this); // Система здоровья.
            Health.OnDied += cause => { LastDeathCause = cause; OnPlayerDied?.Invoke(cause); }; // Пробрасываем событие гибели.
            GameObject sfxGo = new GameObject("PlayerSfx"); // Объект звуков игрока.
            sfxGo.transform.SetParent(transform, false); // Дочерний игроку.
            _sfx = sfxGo.AddComponent<AudioSource>(); // Источник.
            _sfx.playOnAwake = false; _sfx.loop = false; _sfx.spatialBlend = 0f; _sfx.volume = 1f; // Двухмерный, слышен всегда.
            AudioManager.Route(_sfx, AudioChannel.Sfx); // Группа SFX (громкость — ползунком «Звуки и эффекты»).
            _suffClip = Sfx.GetSuffocation(); _radClip = Sfx.GetRadiationTick(); // v1.40: удушье + мягкий атмосферный звук урона от бури (storm_damage.wav).
        }

        // Звук удушья/вакуума: реальный CC0-клип из AudioLibrary (Assets/Audio/Vehicle/suffocation.ogg).
        public void PlaySuffocationCue(bool noO2)
        {
            if (_sfx == null || _suffClip == null) return; // Звук не готов.
            _sfx.PlayOneShot(_suffClip, noO2 ? 0.95f : 0.75f); // Громкость группы SFX задаёт микшер.
        }

        // v1.40: звук получения урона от бури: глухой удар песка/треск скафандра + предупреждающий импульс (Assets/Audio/Vehicle/storm_damage.wav).
        public void PlayRadiationTick()
        {
            if (_sfx == null || _radClip == null) return; // Звук не готов.
            _sfx.PlayOneShot(_radClip, 0.75f); // Мягкий атмосферный импульс; громкость группы SFX — из микшера.
        }

        // ================= v1.46: комедийный Ragdoll (тряпичная кукла / падение сосиской) =================
        // Вызывается HealthSystem после несмертельного урона от падения с высоты.
        public void NotifyFallDamage(float amount)
        {
            if (_dead || IsRagdoll || Mode != PlayerMode.OnFoot) return; // Только живой пеший герой.
            float impactSpeed = FallDamageThresholdSpeed + Mathf.Max(0f, amount - 5f) / FallDamagePerMps; // Оценка скорости удара о грунт по урону.
            Vector3 up = Up; Vector3 horizontal = LunarMath.Tangent(_velocity, up); // Направление падения/движения.
            Vector3 impulse = -up * Mathf.Lerp(3.5f, 6.5f, Mathf.InverseLerp(FallDamageThresholdSpeed, 24f, impactSpeed)) + horizontal * 0.9f; // Вниз и чуть вперёд по инерции.
            EnterRagdoll(RagdollTrigger.Fall, impulse); // Запускаем падение сосиской.
        }

        // Вызывается при попадании брошенного/тяжёлого физического объекта (ThrownPickupFlight / сканирование Rigidbody в RagdollController).
        public bool TryRagdollFromHit(Vector3 hitVelocity, float sourceMass = 1f)
        {
            if (_dead || IsRagdoll || Mode != PlayerMode.OnFoot || _ragdoll == null) return false; // Только живой пеший герой.
            float speed = hitVelocity.magnitude; // Скорость прилетевшего предмета.
            if (speed < RagdollController.HitRagdollSpeedThreshold) return false; // Слишком медленно — не сбивает.
            Vector3 dir = hitVelocity / Mathf.Max(speed, 0.001f); // Направление удара.
            float strength = Mathf.Clamp(speed * 0.65f, 3.5f, 10f) * (sourceMass > 6f ? 1.25f : 1f); // Сила импульса (тяжёлое — сильнее).
            return EnterRagdoll(RagdollTrigger.ItemHit, dir * strength + Vector3.up * 1.8f); // Импульс по направлению прилетевшего предмета + подброс.
        }

        // Включает режим ragdoll (несмертельное падение/попадание): отключает Animator/CharacterController/ввод, включает физику костей и 3-е лицо над телом.
        public bool EnterRagdoll(RagdollTrigger trigger, Vector3 impulse)
        {
            if (_dead || IsRagdoll || _ragdoll == null || _body == null) return false; // Уже в ragdoll/мёртв/нет контроллера.
            if (Mode != PlayerMode.OnFoot) return false; // Только пешком (в фургоне/кресле ragdoll не запускаем).
            return BeginRagdoll(trigger, impulse); // Общая часть входа в ragdoll.
        }

        // v1.52: общая точка входа в ragdoll для временных падений и гибели (гибель может случиться и в фургоне/за рулём — Mode уже переведён в OnFoot).
        bool BeginRagdoll(RagdollTrigger trigger, Vector3 impulse)
        {
            if (IsRagdoll || _ragdoll == null || _body == null) return false; // Нет контроллера/уже валяемся.
            IsRagdoll = true; LastRagdollTrigger = trigger; RagdollImpulse = impulse; RagdollPromptShown = false; RagdollPromptVisible = false; // Флаги и причина.
            ResetFallTracking(); // v1.72: ragdoll сбрасывает трекинг падения.
            StopMining(); CancelDropHold(); // Гасим добычу/удержание Q.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; _grounded = false; _groundSmoothVel = Vector3.zero; // Гасим движение.
            _jumpAnimPending = false; _landAnimPending = false; // Без триггеров анимации.
            if (_headBob != null) _headBob.enabled = false; // Покачивание головы выключено.
            if (Footsteps != null) Footsteps.enabled = false; // Шаги молчат.
            if (HandItems != null) HandItems.enabled = false; // Предмет в руке больше не анимируется (следует за костью руки).
            if (_controller != null) _controller.enabled = false; // CharacterController (если есть) выключен.
            _body.SetDrivingWheelIK(false, null, null); // IK руля не нужен.
            _body.SetFirstPerson(false); // Показываем шлем и скафандр целиком (снимаем LocalHeadHidden — камера теперь снаружи).
            _body.SetEquipment(true, true, true, true, BackpackEquipped); // Полный скафандр + рюкзак по экипировке.
            _ragdoll.Enter(impulse); // Физика костей + импульс в грудь/таз.
            _ragdoll.LastTrigger = trigger; // v1.52: причина после Enter (сам Enter сбрасывает LastTrigger).
            Vector3 up = Up; Vector3 flat = LunarMath.Tangent(_lookForward, up); if (flat.sqrMagnitude < 0.001f) flat = LunarMath.Tangent(transform.forward, up); if (flat.sqrMagnitude < 0.001f) flat = transform.forward; // Направление обзора до падения.
            _ragdollCamForward = flat.normalized; // Камера будет смотреть сзади-сбоку-сверху.
            _ragdollCamPos = _camera.transform.position; _ragdollCamRot = _camera.transform.rotation; // Плавный старт из текущей позы камеры (1-е лицо).
            ApplySeatCameraMode(); // Камера игрока активна (кабина водителя выключена).
            if (_camera != null) _camera.enabled = true; if (_listener != null) _listener.enabled = true; // Камера/слушатель активны.
            if (UI != null) { UI.SetDropProgress(0f, false); UI.SetRagdollPrompt(false); UI.ShowPrompt(""); } // Шкала выброса/подсказка скрыты.
            return true; // Успех.
        }

        // v1.52: мгновенно ставит камеру ragdoll в позицию обзора своего тела (возврат от наблюдателя/вход при гибели).
        public void SnapRagdollCameraToBody()
        {
            if (!IsRagdoll || _ragdoll == null || _camera == null) return; // Только когда тело реально валяется.
            UpdateRagdollCamera(0f, true); // Без сглаживания.
        }

        // Кадровая логика ragdoll: таймер 2.0 с, подсказка «[Пробел] Встать», подъём по Пробелу.
        // v1.52: при гибели (IsDead) подсказка и подъём строго отключены — тело просто докатывается в 3-м лице.
        void UpdateRagdoll(float dt)
        {
            if (_ragdoll == null || !IsRagdoll) return; // Уже встали/нет контроллера.
            _ragdoll.TickTimer(dt); // Тикает таймер 2.0 с и счётчик полной остановки тела.
            UI.ShowPrompt(""); // Мирная подсказка прицела не нужна.
            if (_dead) // Мёртв: окно подъёма отключено.
            {
                if (RagdollPromptVisible || RagdollPromptShown) { RagdollPromptVisible = false; RagdollPromptShown = false; if (UI != null) UI.SetRagdollPrompt(false); } // Гарантированно прячем подсказку.
                return; // Пробел не поднимает.
            }
            bool canStand = _ragdoll.CanStandUp; // Прошло ли 2.0 с.
            if (canStand) // Ровно через 2.0 с появляется подсказка внизу экрана.
            {
                if (!RagdollPromptVisible) { RagdollPromptVisible = true; RagdollPromptShown = true; if (UI != null) UI.SetRagdollPrompt(true, "[Пробел] Встать"); } // Показываем подсказку.
                if (_ragdoll.StandUpSpacePressed()) TryStandUpFromRagdoll(); // v1.56: Пробел — только когда IsRagdoll && !IsDead && !IsDriving.
            }
            else if (RagdollPromptVisible) { RagdollPromptVisible = false; if (UI != null) UI.SetRagdollPrompt(false); } // До 2.0 с подсказки нет.
        }

        // Плавная камера от 3-го лица вокруг упавшего тела (следит за тазом Hips): сзади-сбоку-сверху, с защитой от земли/стен через SphereCast.
        void UpdateRagdollCamera(float dt, bool snap = false)
        {
            if (_ragdoll == null || _camera == null) return; // Нет камеры/контроллера.
            Vector3 up = Up; // Нормаль планеты.
            Vector3 hips = _ragdoll.HipsPosition; // v1.52: основная точка слежения — таз Hips.
            Vector3 center = Vector3.Lerp(hips, _ragdoll.CenterPosition, 0.5f); // Чуть выше таза, к центру корпуса (стабильный обзор всего тела).
            Vector3 fwd = LunarMath.Tangent(_ragdollCamForward, up).normalized; if (fwd.sqrMagnitude < 0.001f) fwd = LunarMath.Tangent(transform.forward, up).normalized; // Направление взгляда до падения.
            Vector3 right = Vector3.Cross(up, fwd).normalized; // Вправо.
            Vector3 desired = center - fwd * 2.7f + up * 1.35f + right * 0.8f; // Точка обзора над телом (виден шлем и скафандр).
            Vector3 origin = hips + up * 0.3f; Vector3 delta = desired - origin; float dist = delta.magnitude; // От таза к желаемой точке камеры.
            if (dist > 0.01f && Physics.SphereCast(origin, 0.2f, delta / dist, out RaycastHit hit, dist, (1 << Layers.Terrain) | (1 << Layers.Van) | (1 << Layers.Prop), QueryTriggerInteraction.Ignore))
                desired = origin + delta / dist * Mathf.Max(0.7f, hit.distance - 0.05f); // Подтягиваем камеру ближе при препятствии (не входим в стены/рельеф).
            if (Physics.Raycast(desired + up * 3f, -up, out RaycastHit ground, 8f, (1 << Layers.Terrain) | (1 << Layers.Step) | (1 << Layers.Van), QueryTriggerInteraction.Ignore))
            {
                float minY = ground.point.y + 0.35f; if (desired.y < minY) desired.y = minY; // Не опускаемся под пол/грунт.
            }
            Vector3 lookTarget = center + up * 0.15f; Vector3 lookDir = lookTarget - desired; if (lookDir.sqrMagnitude < 0.0001f) lookDir = up; // Смотрим на тело.
            Quaternion lookRot = Quaternion.LookRotation(lookDir.normalized, up); // Итоговый поворот.
            if (snap || dt <= 0f) { _ragdollCamPos = desired; _ragdollCamRot = lookRot; } // Мгновенная установка (вход при гибели/возврат от наблюдателя).
            else
            {
                float k = 1f - Mathf.Exp(-6f * dt); // Плавное приближение (в т.ч. первый кадр из 1-го лица).
                _ragdollCamPos = Vector3.Lerp(_ragdollCamPos, desired, k); // Позиция.
                _ragdollCamRot = Quaternion.Slerp(_ragdollCamRot, lookRot, k); // Поворот.
            }
            _camera.transform.position = _ragdollCamPos; _camera.transform.rotation = _ragdollCamRot; // Применяем.
        }

        // Подъём на ноги по Пробелу (только после 2.0 с): корень переносится к тазу с проверкой земли, физика выключается, камера возвращается.
        public bool TryStandUpFromRagdoll()
        {
            if (_dead || IsDriving || !IsRagdoll || _ragdoll == null || !_ragdoll.CanStandUp) return false; // Нельзя встать раньше 2.0 с, после гибели или за рулём.
            Vector3 hips = _ragdoll.HipsPosition; // Позиция кости таза.
            Vector3 up = World != null && World.Planet != null ? LunarMath.Up(hips, World.Planet.Center) : Vector3.up; // Нормаль планеты.
            int groundMask = (1 << Layers.Terrain) | (1 << Layers.Step) | (1 << Layers.Van) | (1 << Layers.Prop) | (1 << Layers.WheelBody); // Твёрдые поверхности под тазом.
            Vector3 target; // Новая позиция корня (ноги).
            if (Physics.Raycast(hips + up * 1.5f, -up, out RaycastHit hit, 9f, groundMask, QueryTriggerInteraction.Ignore)) target = hit.point + up * 0.04f; // Ставим ровно на землю/пол, не проваливаясь.
            else if (World != null && World.Planet != null) target = new Vector3(hips.x, Mathf.Max(hips.y, World.Planet.SurfaceHeight(hips.x, hips.z) + 0.04f), hips.z); // Фолбэк — высота рельефа.
            else target = hips; // Крайний фолбэк.
            transform.position = target; // Корневой объект игрока — в позицию таза (по земле).
            _ragdoll.Exit(); // Все кости kinematic, коллайдеры выключены, визуал восстановлен, Animator → CrossFade Idle.
            IsRagdoll = false; RagdollPromptShown = false; RagdollPromptVisible = false; // Флаги.
            if (UI != null) UI.SetRagdollPrompt(false); // Прячем подсказку.
            if (_controller != null) _controller.enabled = true; // CharacterController (если есть) включён.
            if (_headBob != null) _headBob.enabled = true; // Покачивание головы.
            if (Footsteps != null) Footsteps.enabled = true; // Шаги.
            if (HandItems != null) { HandItems.enabled = true; HandItems.RefreshNow(true); } // Предмет в руке снова в работе.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; _grounded = true; _groundSmoothVel = Vector3.zero; // Стоим на месте.
            _lookForward = LunarMath.Tangent(_lookForward, up); if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(transform.forward, up).normalized; if (_lookForward.sqrMagnitude < 0.001f) _lookForward = transform.forward; // Взгляд в касательной плоскости.
            _bodyForward = _lookForward; // Корпус смотрит по взгляду.
            if (_body != null) { _body.transform.position = transform.position; _body.transform.rotation = Quaternion.LookRotation(_bodyForward, up); } // Тело — в корень игрока.
            UpdateBody(0f); // Сразу возвращаем 1-е лицо (или выбранный L режим) и позу Idle/стойку.
            UpdateCameraTransform(); // Камера снова от 1-го лица (или 3-го по L).
            Debug.Log("[Ragdoll] Игрок встал после падения: " + target.ToString("F2")); // Лог.
            return true; // Встали.
        }

        // v1.15/v1.52: вызывается HealthSystem при HP = 0 (или мгновенной гибели). Респавна на чекпоинте ОТКЛЮЧЁН.
        // При гибели локальное тело переводится в физический Ragdoll (IsDead = true, IsRagdoll = true, без подсказки «Встать»),
        // камера остаётся в 3-м лице и наблюдает, как тело падает/катится; DeathSystem показывает надпись «ВЫ ПОГИБЛИ»,
        // переключает наблюдение за напарниками по ЛКМ и открывает итоговое окно поражения после остановки тела / гибели всех.
        public void OnHealthDepleted(DamageCause cause)
        {
            if (_dead) return; // Уже мертв — повторно не обрабатываем.
            _dead = true; _respawning = false; LastDeathCause = cause; // Финальная гибель в текущем забеге.
            StopMining(); CancelDropHold(); _miningHoldSimulated = false; // Гасим добычу/удержание Q.
            ResetFallTracking(); // v1.72: смерть сбрасывает трекинг падения.
            _reviveHoldTime = 0f; _reviveTarget = null; _reviveSuppressInteract = false; _reviveUiShown = false; // v1.65: сброс реанимации при гибели.
            if (UI != null) UI.SetReviveProgress(0f, false); // Прячем шкалу реанимации.
            _pitch = 0f; // Гасим наклон взгляда.
            bool wasDriving = Mode == PlayerMode.Driving; // Погиб за рулём?
            bool wasPassenger = _passengerSeated; // Погиб на пассажирском кресле?
            if (Van != null && Van.NetworkSyncActive) // v1.42: освобождаем занятое кресло на сервере (другие игроки смогут сесть).
            {
                if (wasDriving) Van.NetSync.RequestLeaveSeat(VanSeatKind.Driver); // Освободить кресло водителя (владение вернётся серверу/стоянке).
                else if (wasPassenger) Van.NetSync.RequestLeaveSeat(VanSeatKind.Passenger); // Освободить кресло пассажира.
                if (wasDriving) Mode = PlayerMode.InVan; // Мёртвый водитель больше не «за рулём».
                _passengerSeated = false; // Мёртвый пассажир больше не сидит в кресле.
            }
            if (Van != null) // Фургон: убираем вид из кабины; если игрок был за рулём — блокируем ввод, но не телепортируем машину.
            {
                Van.SetDrivingView(false); // Выключаем камеру водителя.
                if (wasDriving) Van.ControlBlocked = true; else Van.InputEnabled = false; // Мёртвый водитель больше не управляет (физика фургона в коопе продолжается).
            }
            _passengerSeated = false; // Мёртвый пассажир больше не сидит в кресле.
            if (_headBob != null) _headBob.enabled = false; // Покачивание головы выключено.
            if (Footsteps != null) Footsteps.enabled = false; // Шаги мертвеца молчат.
            if (_miningFx != null) { _miningFx.HideBeam(); _miningFx.SetLaserLoop(false); _miningFx.enabled = false; } // Эффекты инструмента выключены.
            if (HandItems != null) HandItems.enabled = false; // Предмет в руке больше не анимируется.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; _groundSmoothVel = Vector3.zero; _grounded = false; // Гасим движение.
            _jumpAnimPending = false; _landAnimPending = false; // Без триггеров анимации.
            // v1.52: гибель в фургоне/за рулём — переносим корень к визуальному телу и переводим в пеший режим, чтобы работал ragdoll и 3-я камера.
            if (Mode != PlayerMode.OnFoot)
            {
                Vector3 deathPos = _body != null ? _body.transform.position : transform.position; Quaternion deathRot = _body != null ? _body.transform.rotation : transform.rotation; // Корень — в точку тела в салоне.
                if (IsAttachedToSeatAnchor || transform.parent != null) DetachFromSeatAnchor(deathPos, deathRot); else { transform.position = deathPos; transform.rotation = deathRot; } // v1.68: снимаем привязку к якорю кресла перед ragdoll.
                Mode = PlayerMode.OnFoot; _vanLocal = Vector3.zero; _passengerSeated = false; // Дальше — обычный пеший ragdoll.
            }
            if (!IsRagdoll) // Ещё не валяемся (обычная гибель стоя/в фургоне) — запускаем физический ragdoll с импульсом вниз.
            {
                Vector3 up = World != null && World.Planet != null ? LunarMath.Up(transform.position, World.Planet.Center) : Vector3.up; // Нормаль планеты.
                Vector3 deathImpulse = -up * 3.0f + LunarMath.Tangent(_lookForward, up) * 0.5f; // Мягкое оседание вниз с лёгким движением по инерции.
                BeginRagdoll(RagdollTrigger.Death, deathImpulse); // Тот же единый ragdoll, что и при временном падении.
            }
            else // v1.52: гибель во время временного ragdoll — просто помечаем тело мёртвым, физика продолжается.
            {
                LastRagdollTrigger = RagdollTrigger.Death; if (_ragdoll != null) _ragdoll.LastTrigger = RagdollTrigger.Death; // Причина.
                RagdollPromptVisible = false; RagdollPromptShown = false; // Окно подъёма отключено.
            }
            if (_controller != null) _controller.enabled = false; // v1.52: CharacterController строго выключен, пока тело в ragdoll.
            if (_body != null) { _body.gameObject.SetActive(true); _body.SetRagdollActive(true); } // Тело видно и управляется физикой ragdoll (без Animator).
            if (UI != null) { UI.SetDropProgress(0f, false); UI.SetRagdollPrompt(false); UI.ShowPrompt(""); } // HUD без подсказок.
            if (_camera != null) _camera.enabled = true; // Камера игрока — 3-й вид на своё падающее тело.
            if (_listener != null) _listener.enabled = true; // Слушатель звука остаётся (слышно мир/напарников).
            if (World != null) DeathSystem.NotifyLocalPlayerDied(World, this, cause); // v1.52: надпись «ВЫ ПОГИБЛИ», наблюдение и итоговое окно.
        }

        // v1.15: возвращает визуал/системы локального игрока после гибели при новом спавне/загрузке (в текущем забеге респавна нет).
        void RestoreDeathVisuals()
        {
            if (_body != null) _body.gameObject.SetActive(true); // Тело/руки.
            if (_headBob != null) _headBob.enabled = true; // Покачивание головы.
            if (Footsteps != null) Footsteps.enabled = true; // Шаги.
            if (HandItems != null) { HandItems.enabled = true; HandItems.SetVehicleWheelHidden(false); } // Предмет в руке.
            if (_body != null) _body.SetRightArmEquipOverride(true); // v1.54: слой удержания предмета снова активен после смерти/ragdoll.
            if (_miningFx != null) _miningFx.enabled = true; // Эффекты инструмента.
            if (_camera != null) _camera.enabled = true; // Камера игрока.
            if (_listener != null) _listener.enabled = true; // Слушатель.
            if (Van != null) Van.ControlBlocked = false; // Снимаем блокировку ввода фургона.
            if (_controller != null) _controller.enabled = true; // v1.46: CharacterController снова включён.
            if (_ragdoll != null && _ragdoll.IsRagdoll) _ragdoll.Exit(); // v1.46: страховка от незавершённого ragdoll.
            IsRagdoll = false; RagdollPromptShown = false; RagdollPromptVisible = false; // v1.46: сброс ragdoll-флагов.
            if (UI != null) UI.SetRagdollPrompt(false); // Прячем подсказку подъёма.
        }

        // ——— v0.22: сетевой снимок параметров Animator (VelocityX/Z, Sprint, IsGrounded, Jump/Land) и предмета в руках ———
        int _netLastJump = -1, _netLastLand = -1; // Последние полученные счётчики прыжков/приземлений/анимации шлема.

        public PlayerNetworkState CaptureNetworkState()
        {
            return new PlayerNetworkState // Снимок для хоста/клиентов (аналог NetworkAnimator + NetworkVariable предмета).
            {
                position = transform.position, rotation = transform.rotation, // Позиция/поворот.
                velocityX = _body != null ? _body.LastVelocityX : 0f, velocityZ = _body != null ? _body.LastVelocityZ : 0f, // Оси Blend Tree.
                sprint = IsSprinting, isGrounded = _grounded, seated = IsSeated, // Спринт/опора/сиденье (v0.95).
                jumpCounter = JumpCount, landCounter = LandCount, // Триггеры Jump/Land (по счётчикам).
                handItemId = HandItems != null ? HandItems.CurrentItemId : "", // Активный/целевой предмет в руках (SyncVar/NetworkVariable).
                handUseCounter = HandItems != null ? HandItems.UseCounter : 0, // Счётчик использования (анимация удара/работы).
                handEquipCounter = HandItems != null ? HandItems.EquipCounter : 0, // v0.35: счётчик переключения слота/доставания из-за спины.
                handHoldPose = HandItems != null ? (int)HandItems.HoldPose : 0, // v1.19: тип хвата в правой кисти для удалённого игрока.
                profile = CharacterProfile.Current.Clone(), profileSynced = true // v0.26: никнейм, внешность и одежда (CharacterProfile).
            };
        }

        // Применяет сетевой снимок (удалённый игрок/клиент): обновляет Animator-параметры и модель предмета в руке.
        public void ApplyNetworkState(PlayerNetworkState s)
        {
            transform.position = s.position; transform.rotation = s.rotation; // Позиция/поворот в мире.
            bool jump = _netLastJump >= 0 && s.jumpCounter > _netLastJump; // Новый прыжок.
            bool land = _netLastLand >= 0 && s.landCounter > _netLastLand; // Новое приземление.
            _netLastJump = s.jumpCounter; _netLastLand = s.landCounter; // Запоминаем счётчики.
            if (_body != null) _body.AnimateLocomotion(s.seated ? 0f : s.velocityX, s.seated ? 0f : s.velocityZ, s.seated ? 0f : Mathf.Max(Mathf.Abs(s.velocityX), Mathf.Abs(s.velocityZ)) * 4f, s.isGrounded, s.sprint, jump, land, Time.deltaTime, s.seated, s.seated ? 0f : Mathf.Max(Mathf.Abs(s.velocityX), Mathf.Abs(s.velocityZ)) * 4f); // Animator (v0.95: Seated + Speed).
            if (HandItems != null) HandItems.ApplyNetworkEquip(s.handItemId, s.handEquipCounter, s.handUseCounter, s.handHoldPose); // v0.35/v1.19: предмет + анимация с пояса + HoldPoseType по сети.
            if (jump) JumpCount = Mathf.Max(JumpCount, s.jumpCounter); // Счётчики для последующих снимков.
            if (land) { LandCount = Mathf.Max(LandCount, s.landCounter); if (Footsteps != null) FootstepSystem.PlayRemoteLanding(Body != null ? Body.transform : transform, LastLandingSurface); } // Звук приземления удалённого игрока.
            if (s.profileSynced && s.profile != null && _body != null) // v0.26: профиль (никнейм, внешность, одежда) применяется к телу.
            {
                bool remoteProxy = World == null || World.Player != this; // Удалённый игрок/клиент показывает 3D-ник над головой; локальный — нет.
                _body.ApplyProfile(s.profile, remoteProxy); // Применяем внешность/одежду/ник.
            }
        }

        // v0.26: публично применяет профиль к телу (локальный игрок/удалённый напарник/сетевой клиент).
        public void ApplyProfile(CharacterProfile profile, bool showNickname = false)
        {
            if (_body != null) _body.ApplyProfile(profile, showNickname); // Делегируем в PlayerBody.
        }
    }


    /// <summary>Сетевой снимок игрока v0.22: позиция, параметры Animator (VelocityX/Z, Sprint, IsGrounded, Jump/Land) и предмет в руках.</summary>
    [System.Serializable]
    public struct PlayerNetworkState
    {
        public Vector3 position; // Позиция корня.
        public Quaternion rotation; // Поворот.
        public float velocityX, velocityZ; // Оси Blend Tree (стрейф/вперёд-назад).
        public bool sprint; // Бег на Shift.
        public bool isGrounded; // На земле.
        public int jumpCounter; // Счётчик прыжков (триггер Jump).
        public int landCounter; // Счётчик приземлений (триггер Land).
        public bool seated; // v0.95: сидит в кресле (IsSeated в Animator).
        public string handItemId; // Активный/целевой предмет в руках (ID для HandItemVisualizer).
        public int handUseCounter; // Счётчик использования предмета (анимация удара/работы).
        public int handEquipCounter; // v0.35: счётчик переключения быстрого слота/анимации доставания из-за спины.
        public int handHoldPose; // v1.19: HoldPoseType в правой кисти (0 PistolGrip, 1 PalmHold, 2 CylinderGrip, 3 FlatHold).
        public CharacterProfile profile; // v0.26: никнейм, внешность и одежда игрока (SyncVar/NetworkVariable).
        public bool profileSynced; // v0.26: заполнено ли поле profile (совместимость со старыми снимками).
    }
}
