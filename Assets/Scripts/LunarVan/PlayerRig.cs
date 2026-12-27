using System; // Action, события.
using System.Collections; // IEnumerator для возрождения и затемнения.
using System.Collections.Generic; // IReadOnlyList для списка интерактивных точек салона.
using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Новый Input System.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Режим игрока: пешком, внутри фургона (стоит/ходит) или за рулём.</summary>
    public enum PlayerMode { OnFoot, InVan, Driving }

    /// <summary>
    /// Персонаж от первого лица: движение по сфере, вход в фургон и выход, шлем/HP, инвентарь, сканер, взаимодействия.
    /// </summary>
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
        const float VanEyeHeight = 1.62f; // Высота глаз в салоне равна уличной — при входе камера не прыгает (потолок ~3.25, пол 0.95).
        const float WalkSpeed = 4.0f; // Ходьба, м/с.
        const float SprintSpeed = 5.6f; // Бег, м/с.
        const float Gravity = 8.5f; // Гравитация для персонажа (проще и привычнее лунной: без высоких «прыжков-полётов»).
        const float JumpSpeed = 4.2f; // Импульс прыжка (высота подъёма ~1,04 м, время в воздухе ~1 с).
        const float LookSensitivity = 0.115f; // Чувствительность мыши.

        Camera _camera; // Камера игрока.
        AudioListener _listener; // Слушатель звука (всегда на камере игрока).
        Vector3 _lookForward = Vector3.forward; // Горизонтальное направление взгляда (в касательной плоскости).
        float _pitch; // Наклон головы вверх/вниз.
        Vector3 _velocity; // Сглаженная горизонтальная скорость (мировая).
        float _verticalSpeed; // Вертикальная скорость (вдоль нормали).
        bool _grounded; // Стоим ли на земле.
        Vector3 _vanLocal; // Локальная позиция ног внутри фургона.
        float _vanMoveSpeed; // Скорость шага в салоне (для анимации рук/ног тела).
        PlayerBody _body; // Видимое тело персонажа (руки, ноги, корпус при взгляде вниз; в рюкзаке — отдельная копия).
        public HealthSystem Health { get; private set; } // Система здоровья: кислород, радиация, фильтр, безопасная зона, гибель.
        public event Action<DamageCause> OnPlayerDied; // Событие гибели игрока (причина) — для внешних систем/тестов.
        public bool IsDead => _dead; // v1.15: игрок окончательно погиб в текущем забеге (респавна на чекпоинте нет).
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
        public bool HelmetEquipped => Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet"); // Надет ли шлем-предмет.
        // --- v0.36: двухручная анимация снятия/надевания шлема ---
        public const float HelmetAnimSeconds = 0.95f; // Полная длительность анимации шлема (как в AnimatorAssetSetup).
        public const float HelmetActionMoment = 0.60f; // Момент, когда руки у шлема и шлем меняет состояние (снимается/надевается).
        public bool isHelmetAnimating { get; private set; } // Жёсткий флаг занятости: повторные нажатия/клики игнорируются до полного завершения.
        public bool IsHelmetAnimating => isHelmetAnimating; // Алиас для C#-стиля.
        public int previousActiveSlotIndex { get; private set; } = -1; // Запомненный активный быстрый слот перед анимацией шлема (для автовозврата предмета).
        public bool HelmetTargetOn { get; private set; } // Цель текущей анимации: true — надеть, false — снять.
        public int HelmetAnimCounter { get; private set; } // Счётчик запусков анимации шлема (синхронизируется по сети).
        Coroutine _helmetRoutine; // Текущая корутина двухручной анимации шлема.
        int _helmetWearFromSlot = -1; // Основная ячейка рюкзака, из которой надевается шлем (для UI-клика).
        public bool JacketEquipped => Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Jacket, "jacket"); // Надета ли куртка.
        public bool BackpackEquipped => Inventory != null && EquipmentRules.IsBackpack(Inventory.EquippedId((int)EquipmentSlot.Backpack)); // Надет ли рюкзак с баллоном.
        bool _respawning; // Совместимость (в v1.15 не используется для респавна; всегда false).
        bool _dead; // v1.15: окончательная гибель в текущем забеге — ввод/движение/здоровье отключены до перезапуска экспедиции.
        public const float FallDamageThresholdSpeed = 13f; // v1.15: скорость удара о землю (м/с), ниже которой падение безопасно (≈10 м свободного падения).
        public const float FallDamagePerMps = 7f; // v1.15: урон за каждый м/с сверх порога (27 м/с ≈ 100 HP — гибель).
        float _scanCooldown; // Остаток перезарядки сканера.
        readonly UnityEngine.InputSystem.Controls.KeyControl[] _quickDigitKeys = new UnityEngine.InputSystem.Controls.KeyControl[5]; // v1.11: кэш клавиш 1–5 (без new[] в HandleQuickSlots каждый кадр).
        bool _quickKeysInit; // Кэш клавиш инициализирован.
        float _footPromptTimer; // v1.11: таймер опроса подсказки мира (0.15 с) — без Raycast/строк в каждом кадре.
        Vector3 _spawnPos, _spawnUp, _spawnFwd; // Точка старта (для аварийного возврата).

        const float VanFloor = 0.95f; // Высота пола салона в локальных координатах фургона.
        const float VanHalfWidth = 1.43f; // Половина доступной ширины расширенного салона (+0.25 м с каждой стороны).
        const float VanZMin = -2.60f; // Дальше назад — кухня/шкаф (не заходим).
        const float VanZMax = 2.80f; // Дальше вперёд — приборная панель.
        bool _passengerSeated; // Сидит ли игрок на месте переднего пассажира (Raycast-E по креслу).
        HeadBobController _headBob; // v0.98: покачивание камеры от первого лица в такт шагам (выкл. в Idle/прыжке/кресле).
        bool _jumpAnimPending, _landAnimPending; // Одноразовые триггеры Animator Jump/Land (v0.22).
        MiningToolFx _miningFx; // v0.23: луч/искры/звук ручного инструмента добычи.
        float _mineTick; // v0.23: таймер следующего тика добычи.
        string _miningToolId = ""; // v0.23: id инструмента в руках во время добычи.
        Vector3 _miningAimPoint; Color _miningBeamColor = Color.cyan; bool _miningAimActive; // v0.80: точка попадания Raycast и цвет луча для прицеливания инструмента.
        public const float LaserAimMaxRange = 60f; // v0.81: максимальная дальность луча резака по центральному лучу прицела, м.
        public const float DriverMaxPitchUpDegrees = 75f; // v0.87: водитель свободно смотрит вверх на потолочную панель бронешторок (75° над горизонтом).
        public const float PassengerMaxPitchUpDegrees = 75f; // v0.87: передний пассажир/стоящий в салоне — тот же предел подъёма взгляда вверх 75°.
        public const float VanMaxPitchDownDegrees = 80f; // v0.87: предел взгляда вниз в салоне (без изменений).
        int _laserBeamSyncedFrame = -1; // v0.81: кадр последней синхронизации LineRenderer в LateUpdate.
        int LaserAimMask => (1 << Layers.Terrain) | (1 << Layers.Prop) | (1 << Layers.Van) | (1 << Layers.WheelBody); // v0.81: слои мира для центрального Raycast лазера.
        float _fuseHoldTime; // Удержание E на щитке предохранителей (сброс сбоев без ремкомплекта).
        const float FuseHoldSeconds = 1.2f; // Сколько держать E для сброса электроники.
        float _driveYaw; // Поворот головы водителя влево-вправо.
        float _drivePitch; // Наклон головы водителя вверх-вниз.

        // Создаёт игрока: корень, камеру, слушатель, компонент логики.
        public static PlayerRig Create(Transform parent, WorldBootstrap world, Inventory inventory)
        {
            GameObject root = new GameObject("Player"); // Корневой объект игрока (позиция = ноги).
            root.transform.SetParent(parent, false); // В контейнер.
            PlayerRig p = root.AddComponent<PlayerRig>(); // Логика.
            p.World = world; p.Inventory = inventory; p.UI = world.UI; // Ссылки.
            GameObject camGo = new GameObject("PlayerCamera"); // Камера.
            camGo.transform.SetParent(root.transform, false); // Дочерняя игроку.
            camGo.transform.localPosition = new Vector3(0f, EyeHeight, 0f); // На высоте глаз.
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
            GameObject camGo = new GameObject("PlayerCamera"); camGo.transform.SetParent(root.transform, false); camGo.transform.localPosition = new Vector3(0f, EyeHeight, 0f); // Камера.
            Camera cam = camGo.AddComponent<Camera>(); cam.fieldOfView = 78f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 16000f; cam.depth = 1; cam.cullingMask &= ~(1 << Layers.Preview); cam.useOcclusionCulling = true; // Параметры.
            p._camera = cam; p._listener = camGo.AddComponent<AudioListener>(); // Ссылки.
            p._body = PlayerBody.Create(root.transform, "CharacterBody", false); // Тело со скелетом/Animator/RightHandSocket.
            p._body.SetWorld(null); p._body.SetFirstPerson(true); p._body.ApplyProfile(CharacterProfile.Current, false); // Первое лицо, профиль.
            try { p.InitHealthAndAudio(); } catch (Exception e) { Debug.LogWarning("[LunarBake] PlayerRig.InitHealthAndAudio пропущен в Edit Mode: " + e.Message); } // Здоровье/звук — если доступно.
            try { p.Footsteps = root.AddComponent<FootstepSystem>(); p.Footsteps.Initialize(p); } catch (Exception e) { Debug.LogWarning("[LunarBake] FootstepSystem пропущен в Edit Mode: " + e.Message); } // Шаги.
            if (p._body != null && p.Footsteps != null) p._body.SetFootstepOwner(p.Footsteps); // v1.01: Animation Event OnFootstep → FootstepSystem.
            try { p._headBob = root.AddComponent<HeadBobController>(); p._headBob.Initialize(p, cam); } catch (Exception e) { Debug.LogWarning("[LunarBake] HeadBobController пропущен в Edit Mode: " + e.Message); } // v0.98: покачивание камеры.
            p.HandItems = root.AddComponent<HandItemVisualizer>(); p.HandItems.InitializeLocal(p, cam, p._body); // Сокет правой руки и модель предмета.
            try { p._miningFx = root.AddComponent<MiningToolFx>(); p._miningFx.Initialize(p, cam); } catch (Exception e) { Debug.LogWarning("[LunarBake] MiningToolFx пропущен в Edit Mode: " + e.Message); } // Эффекты резака.
            try { root.AddComponent<Unity.Netcode.NetworkObject>(); root.AddComponent<CoopPlayerNetwork>(); } catch (Exception e) { Debug.LogWarning("[LunarBake] Сетевые компоненты Player.prefab пропущены в Edit Mode: " + e.Message); } // v0.58: NetworkObject + CoopPlayerNetwork для Radmin VPN.
            return root; // Готовый объект для сохранения в префаб.
        }

        // Ставит игрока в стартовую точку.
        public void SpawnAt(Vector3 pos, Vector3 up, Vector3 forward)
        {
            Mode = PlayerMode.OnFoot; // Пешком.
            transform.position = pos; // Позиция ног.
            _spawnPos = pos; _spawnUp = up; _spawnFwd = forward; // Запоминаем точку старта.
            _lookForward = LunarMath.Tangent(forward, up).normalized; // Направление взгляда вдоль дороги.
            if (_lookForward.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(_lookForward, up); // v0.94: корень/контроллер смотрит туда же, куда визуал (+Z), без рассинхрона для сети и сохранений.
            _pitch = 0f; _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; // Сбрасываем скорости.
            _passengerSeated = false; _fuseHoldTime = 0f; // Сброс посадки на кресло пассажира и удержания щитка.
            _jumpAnimPending = false; _landAnimPending = false; // Сброс триггеров анимации прыжка/приземления.
            _hp = 100f; _dead = false; _respawning = false; _oxygen = 100f; _filterHost = 0; _filterCharge = 0f; _warnedOxygenLow = false; _warnedOxygenEmpty = false; // v1.15: новый забег/загрузка — игрок снова жив, полное здоровье, чистый баллон.
            RestoreDeathVisuals(); // v1.15: возвращаем тело/руки/шаги/эффекты после возможной гибели и снимаем блокировку ввода фургона.
            EnsureSuitOn(); // На новом месте гарантированно надеваем шлем/куртку/штаны/обувь/рюкзак, если они лежат в рюкзаке.
            _helmetOn = HelmetEquipped; // Шлем надет, если он в слоте головы.
            _grounded = true; // Считаем, что стоим на земле; первый кадр притянет к поверхности.
            if (Physics.Raycast(pos + up * 2f, -up, out RaycastHit snapHit, 4f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) transform.position = snapHit.point + up * 0.03f; // Сразу ставим ноги на реальный меш рельефа (зазор строго по вертикали).
            if (Van != null) { Van.SetDrivingView(false); Van.InputEnabled = false; Van.SetParked(true); } // Выключаем вид из кабины, фургон на стоянке.
            if (Health != null) Health.ResetState(); // Сбрасываем радиацию/удушье/эффекты (новая экспедиция/старт).
            _camera.enabled = true; _listener.enabled = true; // Включаем камеру игрока.
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; // Курсор снова захвачен.
            UpdateCameraTransform(); // Ставим камеру.
        }

        // Возвращает нормаль планеты в текущей точке.
        Vector3 Up => LunarMath.Up(transform.position, World.Planet.Center);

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
            if (_dead) return; // v1.15: окончательная гибель — PlayerRig больше не управляется; экран поражения/орбитальный наблюдатель ведёт DeathSystem.
            if (_respawning) return; // Совместимость.
            float dt = Time.deltaTime; // Шаг кадра.
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) // v1.14: меню открыто — локальное управление персонажем и камерой заблокировано.
            {
                UI.ShowPrompt(""); // Подсказка мира скрыта.
                if (Time.timeScale > 0f) UpdateHealthAndStatus(dt); // В коопе мир идёт в реальном времени — кислород/радиация/HP локального героя продолжают считаться.
                return; // Ввод, движение и обзор не обрабатываем до закрытия меню.
            }
            if (_scanCooldown > 0f) _scanCooldown -= dt; // Тикает перезарядка сканера.

            // 1. Если открыта записка — E/Esc закрывают её, остальной ввод игнорируется.
            if (UI.NoteOpen) // Записка открыта.
            {
                UI.ShowPrompt(""); // Прячем подсказку мира.
                if (KeyPressed(Keyboard.current != null ? Keyboard.current.eKey : null) || KeyPressed(Keyboard.current != null ? Keyboard.current.escapeKey : null)) UI.CloseNote(); // Закрыть.
                UpdateHealthAndStatus(dt); // Здоровье продолжает идти.
                return; // Ввод заблокирован.
            }
            // 1б. Окно крафта (верстак): E/Esc закрывает его в CraftingSystem.Update; здесь блокируем обзор, движение и другие действия.
            if (UI.CraftOpen)
            {
                UI.ShowPrompt(""); // Прячем подсказку мира.
                UpdateHealthAndStatus(dt); // Здоровье идёт.
                return; // Ввод заблокирован до закрытия окна.
            }
            // 2. Орбитальная карта обрабатывается в WorldBootstrap; здесь только блокируем движение.
            if (UI.MapOpen) { UI.ShowPrompt(""); UpdateHealthAndStatus(dt); return; }

            // 3. Рюкзак: Tab/I открывает/закрывает (кроме водительского места); Esc закрывает.
            if (GameSettings.Pressed(GameAction.Inventory) || KeyPressed(Keyboard.current?.iKey)) // Клавиша «Рюкзак» из настроек или I.
            {
                if (Mode != PlayerMode.Driving) { UI.SetInventoryOpen(!UI.InventoryOpen); } // Открыть/закрыть (не за рулём).
                else UI.Toast("За рулём рюкзак не открывается — остановитесь и выйдите из-за руля"); // Подсказка водителю.
            }
            if (UI.InventoryOpen) // Если рюкзак открыт.
            {
                if (KeyPressed(Keyboard.current?.escapeKey)) { if (UI.ContextMenuOpen) UI.CloseContextMenu(); else UI.SetInventoryOpen(false); } // v0.86: Esc сначала закрывает контекстное меню, затем рюкзак.
                UI.ShowPrompt(""); // Подсказка мира скрыта.
                UpdateHealthAndStatus(dt); // Здоровье идёт.
                return; // Движение заблокировано, пока открыт рюкзак.
            }

            // 4. Выбор быстрого слота цифрами 1–5 (работает и пешком, и в фургоне, кроме рюкзака).
            HandleQuickSlots();

            // 4б. v0.23: добыча жил возможна только пешком; в салоне/за рулём инструмент убираем.
            if (Mode != PlayerMode.OnFoot) StopMining();

            // 5. Логика по режиму.
            if (Mode == PlayerMode.OnFoot) UpdateOnFoot(dt); // Пешком.
            else if (Mode == PlayerMode.InVan) UpdateInVan(dt); // В салоне.
            else UpdateDriving(dt); // За рулём.

            UpdateBody(dt); // Поворачиваем и анимируем видимое тело (руки/ноги) под камеру.
            UpdateHealthAndStatus(dt); // Здоровье, урон/реген, статус HUD.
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
            if (isHelmetAnimating) return; // v0.36: обе руки заняты шлемом — переключение слотов игнорируется до конца анимации.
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
            // Мышь: вращаем направление взгляда вокруг нормали и меняем наклон (единый контроллер GameSettings.MouseLook*).
            Vector2 md = GameSettings.ReadMouseDelta(); // Дельта мыши (единый контроллер).
            _lookForward = Quaternion.AngleAxis(GameSettings.MouseLookYawDelta(md.x), up) * _lookForward; // Поворот влево-вправо (единый контроллер).
            _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // Держим в касательной плоскости.
            _pitch = Mathf.Clamp(_pitch + GameSettings.MouseLookPitchDelta(md.y), -85f, 85f); // v0.40: тот же знак инверсии, что и в креслах (единый GameSettings.InvertMouse).
            // Горизонтальное движение.
            Vector2 mv = ReadMove(); // WASD (с учётом переназначения).
            Vector3 fwd = LunarMath.Tangent(_camera.transform.forward, up).normalized; // Куда смотрим (по горизонтали).
            Vector3 right = Vector3.Cross(up, fwd).normalized; // Вправо.
            Vector3 wish = fwd * mv.y + right * mv.x; // Желаемое направление.
            if (wish.sqrMagnitude > 1f) wish.Normalize(); // Диагональ не быстрее.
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
            // Шаг по горизонтали: сталкиваемся только с фургоном и декором, рельеф обрабатываем «прилипанием» к земле ниже.
            MoveCapsule(ref p, _velocity * dt, up, ObstacleMask); // Не даём пройти сквозь фургон/камни.
            // Прыжок.
            bool landedThisFrame = false; // Приземлились ли в этом кадре.
            bool jumpedThisFrame = false; // Оттолкнулись ли в этом кадре.
            if (_grounded && GameSettings.Pressed(GameAction.Jump)) // Клавиша прыжка на земле.
            {
                _verticalSpeed = JumpSpeed; // Импульс вверх.
                _grounded = false; // Теперь в воздухе.
                p += up * 0.05f; // Чуть отрываемся от поверхности, чтобы луч не «прилип» сразу.
                jumpedThisFrame = true; // Триггер анимации отрыва.
            }
            // Если мы на земле — притягиваем ноги к рельефу лучом сверху вниз. Это исключает проваливание.
            if (_grounded) // На земле.
            {
                if (TrySnapToGround(p, up, 1.1f, out Vector3 groundPos, out Vector3 groundNormal)) // Нашли землю под новой позицией?
                {
                    if (Vector3.Angle(groundNormal, up) <= 52f) // Склон не слишком крутой?
                    {
                        p = groundPos; // Ставим ноги точно на меш.
                        _verticalSpeed = 0f; // Вертикальная скорость погашена.
                    }
                    else // Слишком крутой склон — не пускаем дальше.
                    {
                        p = oldP; // Возвращаемся на старую позицию.
                        if (TrySnapToGround(p, up, 0.6f, out Vector3 prevPos, out _)) p = prevPos; // И прилипаем к земле там.
                        _velocity = Vector3.zero; // Гасим скорость.
                    }
                }
                else // Земли в пределах 1,1 м нет — сошли с уступа.
                {
                    _grounded = false; // Переходим в полёт.
                    _verticalSpeed = 0f; // Начинаем падать с нулевой вертикальной скоростью.
                }
            }
            // Если мы в воздухе — обычная баллистика с капсульным кастом и мягкой посадкой.
            float landingImpactSpeed = 0f; // v1.15: скорость удара о землю для урона от падения.
            if (!_grounded) // В воздухе.
            {
                _verticalSpeed -= Gravity * dt; // Гравитация.
                Vector3 verticalMove = up * _verticalSpeed * dt; // Перемещение по вертикали.
                MoveCapsule(ref p, verticalMove, up, MoveMask); // Не пролетаем сквозь рельеф/фургон/декор.
                if (_verticalSpeed <= 0f && TrySnapToGround(p, up, 0.4f, out Vector3 landPos, out _)) // Падаем и земля уже рядом?
                {
                    landingImpactSpeed = -_verticalSpeed; // v1.15: запоминаем скорость падения до обнуления.
                    p = landPos; // Приземляемся на меш.
                    _verticalSpeed = 0f; // Гасим падение.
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
                // v1.15: падение с высоты — урон/окончательная гибель при ударе о землю быстрее порога (обычный прыжок ~4,2 м/с безопасен).
                if (landingImpactSpeed > FallDamageThresholdSpeed && Health != null)
                {
                    float fallDamage = (landingImpactSpeed - FallDamageThresholdSpeed) * FallDamagePerMps + 5f; // Урон растёт с высотой падения.
                    Health.ApplyDirectDamage(DamageCause.Fall, fallDamage); // Прямой урон с причиной «падение с высоты».
                    if (_dead) return; // Гибель окончательна: камеру/экран поражения в этом кадре уже включает DeathSystem.
                }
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
                bool interactPressedOut = GameSettings.Pressed(GameAction.Interact); // E в этом кадре.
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
                    if (GameSettings.Pressed(GameAction.Interact)) World.FootInteract(transform.position, this, true); // Взаимодействие.
                }
            }
            else // Фургона нет.
            {
                _footPromptTimer -= dt; // v1.11: тот же троттлинг 0.15 с.
                if (_footPromptTimer <= 0f) { _footPromptTimer = 0.15f; string prompt = World.FootPrompt(transform.position, this, true); CurrentPrompt = prompt; UI.ShowPrompt(prompt); } // v0.77: предметы/осколки — строго по прицелу.
                if (GameSettings.Pressed(GameAction.Interact)) World.FootInteract(transform.position, this, true); // Взаимодействие.
            }
            // Сканер: ЛКМ, если выбран слот со сканером.
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame && Inventory.SelectedQuickItem() != null && Inventory.SelectedQuickItem().Id == "scanner") // Выбран сканер и нажата ЛКМ.
            {
                if (HandItems != null) HandItems.PlayUseAnimation(); // v0.22: анимация работы резака/сканера в руке.
                if (_scanCooldown <= 0f) { World.FireScanner(transform.position); _scanCooldown = 5f; } // Импульс раз в 5 секунд.
                else UI.Toast($"Сканер перезаряжается: {_scanCooldown:0.0} с"); // Ещё не готов.
            }
            UpdateMiningTool(dt); // v0.23: ЛКМ ручным инструментом (резак/кирка) по кристаллической жиле под прицелом.
            // Шлем: на открытом воздухе его можно только надеть (если снят), снять — нельзя.
            if (GameSettings.Pressed(GameAction.Helmet)) // Клавиша шлема.
            {
                if (isHelmetAnimating) { /* v0.36: идёт анимация — нажатие полностью игнорируется (без сброса/очереди). */ }
                else if (!_helmetOn) // Шлем снят — надеваем из рюкзака (надеть можно везде) двумя руками.
                {
                    bool hasHelmet = Inventory != null && (Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet") || Inventory.FindSlot("helmet") >= 0); // Шлем уже на голове (флаг) или лежит в рюкзаке.
                    if (hasHelmet) BeginHelmetTransition(true, -1, "Шлем надет. Дышим спокойно."); // v0.36: анимация надевания двумя руками.
                    else UI.Toast("Шлема нет в рюкзаке"); // Нет шлема.
                }
                else UI.Toast("Снять шлем можно только в салоне фургона при закрытой боковой двери и шторках"); // Снять снаружи нельзя.
            }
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
                CrystalVein vein = FindAimedVein(6.5f, out _); // Жила строго под прицелом (для урона/искр/вибрации).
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
            CrystalVein target = FindAimedVein(6.5f, out Vector3 hitPoint); // Жила под прицелом (Raycast).
            if (target == null || target.Depleted) { MiningHeld = false; _mineTick = Mathf.Min(_mineTick, 0.05f); return; } // Нет цели — урона нет.
            MiningHeld = true; // Добыча активна.
            _mineTick -= dt; // Тик урона.
            if (_mineTick <= 0f) { _mineTick = MiningTools.TickInterval(toolId); ApplyMiningHit(target, hitPoint, toolId); } // Урон/анимация.
        }

        // Публичный удар по жиле под прицелом (используется ЛКМ-логикой и тестами): Raycast от камеры, урон, луч, искры, звук, замах.
        public bool MineAimedVein(string toolId, float maxDistance = 6.5f)
        {
            if (!MiningTools.IsHandTool(toolId)) return false; // Не ручной инструмент.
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
            // Сдвигаем внутрь ровно настолько, чтобы корень оказался за порогом (x ~0.85…1.12), Z сохраняем.
            _vanLocal = new Vector3(Mathf.Clamp(vlp.x - 0.22f, 0.65f, 1.12f), VanFloor, Mathf.Clamp(vlp.z, 0.42f, 1.58f)); // Локальная позиция в салоне (за порогом).
            _passengerSeated = false; // Вошли стоя.
            _lookForward = LunarMath.Tangent(camFwd, up).normalized; // Сохраняем горизонтальный взгляд.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van.transform.forward, up).normalized; // Запасной вариант — вперёд фургона.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _grounded = true; _vanMoveSpeed = 0f; // Сбрасываем скорости.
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
            // Мышь: вращаем взгляд в плоскости пола и меняем наклон (как в режиме OnFoot).
            Vector2 md = GameSettings.ReadMouseDelta(); // Дельта мыши (единый контроллер).
            _lookForward = Quaternion.AngleAxis(GameSettings.MouseLookYawDelta(md.x), up) * _lookForward; // Поворот влево-вправо (единый контроллер).
            _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // Держим в плоскости пола.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van.transform.forward, up).normalized; // Защита от вырождения.
            _pitch = Mathf.Clamp(_pitch + GameSettings.MouseLookPitchDelta(md.y), -VanMaxPitchDownDegrees, PassengerMaxPitchUpDegrees); // v0.87: вверх до 75° (потолочная консоль), вниз до 80°; инверсия мыши как пешком.
            // WASD: вперёд — туда, куда смотрит камера; вправо — вправо относительно камеры (как снаружи, а не по осям фургона).
            Vector2 mv = ReadMove(); // WASD (с учётом переназначения).
            Vector3 fwd = LunarMath.Tangent(_lookForward, up).normalized; // Горизонтальное направление взгляда.
            Vector3 right = Vector3.Cross(up, fwd).normalized; // Вправо относительно взгляда.
            Vector3 wish = fwd * mv.y + right * mv.x; // Желаемое направление шага.
            if (wish.sqrMagnitude > 1f) wish.Normalize(); // Диагональ не быстрее.
            Vector3 localWish = Van.transform.InverseTransformDirection(wish); // Переводим в локальные оси фургона.
            float speed = GameSettings.Held(GameAction.Sprint) ? 3.0f : 2.2f; // Шаг/бег по салону.
            _vanMoveSpeed = wish.magnitude * speed; // Запоминаем скорость шага для анимации тела.
            _vanLocal += new Vector3(localWish.x, 0f, localWish.z) * (speed * dt); // Двигаемся только по полу.
            bool inDoorZ = _vanLocal.z > 0.34f && _vanLocal.z < 1.66f; // Напротив двери.
            bool canExit = inDoorZ && Van.DoorOpenForEntry; // Дверь открыта и ступени выдвинуты — можно выходить.
            float maxX = inDoorZ ? (canExit ? 1.40f : 1.20f) : VanHalfWidth; // У закрытой двери дальше 1.20 не пускаем.
            _vanLocal.x = Mathf.Clamp(_vanLocal.x, -VanHalfWidth, maxX); // Границы по ширине.
            _vanLocal.z = Mathf.Clamp(_vanLocal.z, VanZMin, VanZMax); // Не заходим в кухню и панель.
            // Свободный центральный проход: не даём входить в габариты верстака (слева) и генератора/щитка (справа).
            if (_vanLocal.z > -2.15f && _vanLocal.z < -0.60f && _vanLocal.x < -0.92f) _vanLocal.x = -0.92f; // Верстак у левой стены.
            if (_vanLocal.z > -2.80f && _vanLocal.z < -0.82f && _vanLocal.x > 0.90f) _vanLocal.x = 0.90f; // Генератор/щиток у правой стены.
            _vanLocal.y = VanFloor; // Ноги на полу.
            // Выход: дверь открыта кнопкой изнутри, игрок дошёл вправо до проёма — бесшовно оказываемся на площадке.
            if (canExit && _vanLocal.x > 1.24f) { ExitVan(); return; } // Выход через открытую дверь.
            bool nearDriver = _vanLocal.x < -0.18f && _vanLocal.x > -1.15f && _vanLocal.z > 1.66f && _vanLocal.z < 2.86f; // У водительского сиденья (резервная зона).
            bool nearDoor = inDoorZ && _vanLocal.x > 0.10f; // Около двери (кнопка двери).
            // Если игрок сидит на пассажирском кресле — движение заблокировано, E возвращает на ноги.
            if (_passengerSeated) // v0.51: сидим справа впереди строго в зеркальной точке посадки PassengerSeatAnchor.
            {
                SnapPassengerToAnchor(); // Корень под точкой глаз: камера ровно в PassengerSeatAnchor (высота/вынос как у водителя, X зеркальный).
                transform.position = Van.transform.TransformPoint(_vanLocal); // Корень.
                UpdateCameraTransform(); // Камера в точке глаз пассажира (без самопроизвольного смещения/наклона).
                if (GameSettings.Pressed(GameAction.Radio)) Van.CycleRadio(); // Радио.
                if (GameSettings.Pressed(GameAction.Helmet)) ToggleHelmetInVan(); // Шлем.
                // v0.39: выход из кресла пассажира — строго F; E и ЛКМ в кресле работают с кнопками/тумблерами/монитором приборки и лобовыми шторками.
                CockpitInteractiveButton aimedCockpit = Van.FindAimedCockpitButton(_camera, 4f); // Кнопка/тумблер под центром экрана.
                FrontArmorShutter paxFront = FindAimedFrontShutter(); // v0.51: лобовые бронешторки под прицелом пассажира.
                if (aimedCockpit != null) // Навели на кнопку.
                {
                    UI.ShowPrompt(aimedCockpit.GetHint()); // Подсказка «[ЛКМ] ...».
                    if (!GameUI.IsAnyUIOpen) // v0.41: не мешаем открытым окнам.
                    {
                        bool click = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame; // ЛКМ.
                        bool interactE = GameSettings.Pressed(GameAction.Interact); // E.
                        if (click || interactE) aimedCockpit.Press(); // E или ЛКМ — нажать кнопку/тумблер/монитор; из кресла не высаживает.
                    }
                }
                else if (paxFront != null) // v0.51: пассажир может дотянуться прицелом до лобовых бронешторок и открыть/закрыть их.
                {
                    UI.ShowPrompt(FrontShutterPromptText(paxFront)); // Подсказка E.
                    if (!GameUI.IsAnyUIOpen) // Не мешаем открытым окнам.
                    {
                        bool click = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame; // ЛКМ.
                        bool interactE = GameSettings.Pressed(GameAction.Interact); // E.
                        if (click || interactE) paxFront.Toggle(); // Открыть/закрыть лобовые шторки, не вставая с кресла.
                    }
                }
                else UI.ShowPrompt("F — встать с кресла пассажира · Q — радио · H — шлем"); // Обычная подсказка: выход только F.
                if (GameSettings.SeatPressed()) { _passengerSeated = false; _vanLocal = new Vector3(0.55f, VanFloor, 1.35f); } // Встаём в проход строго по F.
                return; // Выходим из кадра.
            }
            transform.position = Van.transform.TransformPoint(_vanLocal); // Ставим корень игрока в салоне.
            UpdateCameraTransform(); // Камера = корень + 1.62 м вверх (или чуть ниже на кресле пассажира).
            // Клавиши в салоне.
            if (GameSettings.Pressed(GameAction.Radio)) Van.CycleRadio(); // Радио.
            if (GameSettings.Pressed(GameAction.Helmet)) ToggleHelmetInVan(); // Шлем (снять — только при закрытой двери и шторках).
            string key = GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact)); // Клавиша взаимодействия.
            CockpitInteractiveButton standingCockpit = Van.FindAimedCockpitButton(_camera, 4f); // v0.68: кнопки/тумблеры приборки под прицелом пешком (как в креслах).
            ArmorWindow aimedWindow = FindAimedWindow(); // Окно под прицелом (Raycast от камеры игрока).
            FrontArmorShutter aimedFront = FindAimedFrontShutter(); // v0.24: лобовые бронешторки под прицелом.
            bool aimedDoor = FindAimedSideDoor(); // v0.76: нижняя панель/ручка входной двери — приоритетнее окна/шторки.
            Workbench aimedWorkbench = FindAimedWorkbench(); // Верстак под прицелом (Raycast по слою Workbench).
            VanInteriorInteractable aimedVan = FindAimedVanInteractable(); // Новая интерактивная точка салона под прицелом.
            bool interactPressed = GameSettings.Pressed(GameAction.Interact); // E нажата в этом кадре (взаимодействие с верстаком/окнами/щитком/тумблерами/генератором).
            bool interactHeld = GameSettings.Held(GameAction.Interact); // E удерживается (для сброса на щитке).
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
                UI.ShowPrompt("[F] Сесть за руль"); // v0.39: посадка строго на F (вместо E).
                if (GameSettings.SeatPressed()) EnterDriving(); // Садимся строго по F.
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
                    UI.ShowPrompt("[F] Сесть за руль"); // v0.39: подсказка [F] вместо [E].
                    if (GameSettings.SeatPressed()) EnterDriving(); // Садимся за руль строго по F (E игнорируется).
                    break;
                case VanInteractKind.PassengerSeat: // Кресло переднего пассажира.
                    UI.ShowPrompt("[F] Сесть в кресло"); // v0.39: подсказка [F] вместо [E].
                    if (GameSettings.SeatPressed()) { SitPassenger(); UI.Toast("Вы сели на место переднего пассажира. F — встать."); } // v0.51: садимся строго по F в зеркальную точку PassengerSeatAnchor, взгляд строго вперёд.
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
                    if (Van.Power.chargePercent >= 99.5f || Van.Power.chargePercent + Van.Power.PendingCharge >= 99.5f) // Батарея полна или уже полностью заряжается.
                    {
                        UI.ShowPrompt($"Энергоприёмник · батарея {Mathf.RoundToInt(Van.Power.chargePercent)}%" + (Van.Power.IsRechargeActive ? " (идёт плавная зарядка…)" : " (заряжена)")); // Подсказка.
                        if (pressed) UI.Toast(Van.Power.IsRechargeActive ? "Батарея уже заряжается до 100%" : "Батарея броневика уже полностью заряжена"); // Тост.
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

        // Снять или надеть шлем внутри фургона. Снять можно только в герметичной кабине (дверь и шторки закрыты); шлем убирается в рюкзак.
        // v0.36: запускает двухручную анимацию (флаг isHelmetAnimating блокирует повторные нажатия до полного завершения).
        void ToggleHelmetInVan()
        {
            if (isHelmetAnimating) return; // v0.36: анимация уже идёт — полностью игнорируем повторное нажатие (не сбрасываем/не перезапускаем).
            if (_helmetOn) // Шлем надет — хотим снять.
            {
                if (!Van.SideDoorClosed) { UI.Toast("Закройте боковую дверь, чтобы снять шлем"); return; } // Нельзя при открытой двери.
                if (Van.OpenWindowCount > 0) { UI.Toast("Закройте все бронешторки — боковые и лобовые (E), чтобы снять шлем: открытые шторки нарушают герметичность кабины."); return; } // v0.24: герметичность только при закрытых боковых и лобовых шторках.
                if (Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet") && !Inventory.HasAnySpace()) { UI.Toast("В рюкзаке нет места, чтобы снять шлем"); return; } // Нет места в рюкзаке.
                BeginHelmetTransition(false, -1, "Шлем снят и убран в рюкзак. В салоне с закрытой дверью безопасно; не выходите без шлема."); // v0.36: анимация снятия двумя руками.
            }
            else // Шлем снят — надеваем.
            {
                bool hasHelmet = Inventory != null && (Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet") || Inventory.FindSlot("helmet") >= 0); // Шлем в рюкзаке или уже в слоте головы.
                if (!hasHelmet) { UI.Toast("Шлема нет в рюкзаке"); return; } // Нечего надевать.
                BeginHelmetTransition(true, -1, "Шлем надет."); // v0.36: анимация надевания двумя руками.
            }
        }

        // v0.36: запускает двухручное снятие/надевание шлема. Повторный вызов во время анимации игнорируется.
        bool BeginHelmetTransition(bool wear, int fromSlot, string toast)
        {
            if (isHelmetAnimating) return false; // Жёсткая блокировка повторных нажатий/кликов.
            previousActiveSlotIndex = Inventory != null ? Inventory.SelectedQuick : -1; // Запоминаем активный слот с предметом в правой руке.
            _helmetWearFromSlot = fromSlot; // Откуда надеть (если клик из рюкзака).
            HelmetTargetOn = wear; // Цель анимации.
            if (HandItems != null) HandItems.SuspendForHelmet(); // Временно скрываем активный предмет — обе руки свободны.
            isHelmetAnimating = true; // Флаг занятости: все повторные H/клики по шлему игнорируются.
            HelmetAnimCounter++; // Счётчик для сетевой синхронизации анимации.
            _helmetWearToast = toast ?? (wear ? "Шлем надет." : "Шлем снят."); // Тост в момент смены состояния.
            if (_body != null) // Запуск клипа двумя руками поверх базовой анимации.
            {
                _body.SetHelmetLayerWeight(1f); // Слой HelmetHands активен.
                _body.PlayHelmetState(Animator.StringToHash(wear ? "HelmetWear" : "HelmetRemove"), 0f); // С нулевого кадра.
            }
            if (_helmetRoutine != null) StopCoroutine(_helmetRoutine); // На всякий случай (не должен быть активен из-за флага).
            _helmetRoutine = StartCoroutine(HelmetTransitionRoutine(wear)); // Фазы: подъём рук → смена шлема → опускание рук.
            return true; // Анимация запущена.
        }
        string _helmetWearToast = "Шлем надет."; // Текст сообщения по завершении смены шлема.

        // Фазы двухручной анимации шлема: 0.60 с руки у шлема (смена состояния) → 0.35 с руки опускаются → разблокировка и возврат предмета.
        System.Collections.IEnumerator HelmetTransitionRoutine(bool wear)
        {
            yield return new WaitForSeconds(HelmetActionMoment); // Руки поднялись к шлему/визору.
            ApplyHelmetStateChange(wear); // Шлем снимается/надевается: инвентарь, _helmetOn, визуал тела, HUD, превью, тост.
            yield return new WaitForSeconds(HelmetAnimSeconds - HelmetActionMoment); // Руки опускаются обратно (анимация доигрывает до конца).
            if (_body != null) { _body.PlayHelmetState(Animator.StringToHash("HelmetIdle"), 0f); _body.SetHelmetLayerWeight(0f); } // Слой шлема выключен.
            isHelmetAnimating = false; // Разблокировка только после полного завершения анимации.
            _helmetRoutine = null; // Корутина завершена.
            if (Inventory != null && previousActiveSlotIndex >= 0) Inventory.SelectedQuick = Mathf.Clamp(previousActiveSlotIndex, 0, Inventory.QuickCount - 1); // Возвращаем запомненный активный слот.
            if (HandItems != null) HandItems.RestoreAfterHelmet(); // Строго после завершения: предмет возвращается обратно в RightHandSocket (и синхронизируется по сети сменой handItemId).
            RefreshEquipmentUI(); // Обновляем HUD/рюкзак после возврата предмета/смены шлема.
        }

        // Применяет фактическую смену шлема в момент, когда руки у шлема (0.60 с от старта).
        void ApplyHelmetStateChange(bool wear)
        {
            if (wear) // Надеваем шлем.
            {
                if (Inventory != null && !Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet")) // Надеваем предмет из рюкзака (из выбранной ячейки или ищем).
                {
                    int hi = -1; // Ячейка со шлемом.
                    if (_helmetWearFromSlot >= 0 && _helmetWearFromSlot < Inventory.SlotCount && Inventory.Slots[_helmetWearFromSlot] != null && Inventory.Slots[_helmetWearFromSlot].Id == "helmet") hi = _helmetWearFromSlot; // Выбранная ячейка ещё содержит шлем.
                    else hi = Inventory.FindSlot("helmet"); // Иначе ищем шлем в рюкзаке.
                    if (hi >= 0) Inventory.TryEquipFromSlot(hi, (int)EquipmentSlot.Head); // Надеваем в слот «Голова».
                }
                _helmetOn = true; // Шлем надет.
                _helmetWearFromSlot = -1; // Сброс.
                if (UI != null) UI.Toast(_helmetWearToast); // Сообщение.
            }
            else // Снимаем шлем.
            {
                if (Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet")) // Шлем надет как предмет экипировки.
                    Inventory.TryUnequip((int)EquipmentSlot.Head, out _); // Убираем в рюкзак (место проверено до старта).
                _helmetOn = false; // Шлем снят.
                if (_filterHost == 2) DiscardFilter("Фильтр отсоединён вместе со шлемом"); // Фильтр был в снятом шлеме.
                if (UI != null) UI.Toast(_helmetWearToast); // Сообщение.
            }
            RefreshEquipmentUI(); // Обновляем окно рюкзака/превью/HUD и визуал шлема на теле (сеть получит equipmentMask).
        }

        // Обновляет окно рюкзака (если открыто) и HUD после смены экипировки/кислорода/фильтра.
        public void RefreshEquipmentUI()
        {
            if (_body != null && Inventory != null) _body.SetEquipment(_helmetOn, Inventory.HasEquipped((int)EquipmentSlot.Jacket, "jacket"), Inventory.HasEquipped((int)EquipmentSlot.Pants, "pants"),
                Inventory.HasEquipped((int)EquipmentSlot.Shoes, "shoes"), BackpackEquipped); // Сразу обновляем визуал тела (куртка/штаны/обувь/рюкзак), даже пока открыт рюкзак.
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

        // Гарантированно надевает стартовый комплект из рюкзака (шлем, куртку, штаны, обувь, рюкзак с баллоном), если слот пуст.
        void EnsureSuitOn()
        {
            if (Inventory == null) return; // Нет инвентаря.
            for (int slot = 0; slot < EquipmentRules.SlotCount; slot++) // По слотам.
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
            if (isHelmetAnimating) return false; // v0.36: во время анимации шлема любые клики по слотам экипировки игнорируются.
            if (mainIndex < 0 || mainIndex >= Inventory.SlotCount) return false; // Неверная ячейка.
            ItemStack from = Inventory.Slots[mainIndex]; // Что надеваем.
            if (from == null) return false; // Пусто.
            if (!EquipmentRules.Accepts(equipSlot, from.Id)) { UI.Toast($"«{from.DisplayName}» не подходит для слота «{EquipmentRules.SlotName(equipSlot)}»"); return false; } // Не тот тип.
            bool swapping = Inventory.Equipment[equipSlot] != null; // Слот занят — будет обмен.
            if (swapping && !CanRemoveGearNow()) { UI.Toast("Заменить снаряжение можно только в герметичной кабине броневика (дверь и все шторки закрыты)"); return false; } // Снимать можно только в герметичной кабине.
            if (equipSlot == (int)EquipmentSlot.Head && from.Id == "helmet") // v0.36: шлем надевается двумя руками (анимация), инвентарь меняется в момент у шлема.
            {
                if (_helmetOn && Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet")) { UI.Toast("Шлем уже надет"); return false; } // Уже надет.
                return BeginHelmetTransition(true, mainIndex, "Шлем надет."); // Запуск анимации; повторные клики игнорируются флагом isHelmetAnimating.
            }
            if (!Inventory.TryEquipFromSlot(mainIndex, equipSlot)) return false; // Пробуем надеть (обмен местами).
            if (equipSlot == (int)EquipmentSlot.Head) _helmetOn = Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet"); // Синхронизируем шлем.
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
            if (isHelmetAnimating) return false; // v0.36: во время анимации шлема повторные клики по слотам игнорируются.
            if (!CanRemoveGearNow()) { UI.Toast("Снять снаряжение можно только в герметичной кабине броневика (закройте дверь и все шторки)"); return false; } // Нельзя в вакууме/при разгерметизации.
            if (equipSlot == (int)EquipmentSlot.Head && Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet")) // v0.36: шлем снимается двумя руками (анимация).
            {
                if (!Inventory.HasAnySpace()) { UI.Toast("В рюкзаке нет свободного места, чтобы снять предмет"); return false; } // Нет места.
                return BeginHelmetTransition(false, -1, "Шлем снят и убран в рюкзак. В салоне с закрытой дверью безопасно; не выходите без шлема."); // Анимация снятия; инвентарь изменится в момент у шлема.
            }
            if (!Inventory.TryUnequip(equipSlot, out ItemStack removed)) { UI.Toast("В рюкзаке нет свободного места, чтобы снять предмет"); return false; } // Нет места.
            if (equipSlot == (int)EquipmentSlot.Head) _helmetOn = false; // Шлем снят.
            if ((equipSlot == (int)EquipmentSlot.Head && _filterHost == 2) || (equipSlot == (int)EquipmentSlot.Backpack && _filterHost == 3)) DiscardFilter("Фильтр отсоединён вместе со снаряжением"); // Фильтр был в снятом предмете.
            UI.Toast($"Снято в рюкзак: {removed.DisplayName}"); // Сообщение.
            RefreshEquipmentUI(); // Обновляем окно/превью.
            return true; // Успех.
        }

        // Вставляет фильтр от радиации в связке со слотом Шлема (0) или Рюкзака (4): фильтр уходит из рюкзака и активируется.
        public bool TryInsertFilterIntoSlot(int equipSlot)
        {
            if (isHelmetAnimating) return false; // v0.36: во время анимации шлема клики по слотам игнорируются.
            if (Inventory == null || (equipSlot != (int)EquipmentSlot.Head && equipSlot != (int)EquipmentSlot.Backpack)) { if (UI != null) UI.Toast("Фильтр вставляется только в шлем или рюкзак с баллоном"); return false; } // Только голова/рюкзак.
            if (equipSlot == (int)EquipmentSlot.Backpack && !EquipmentRules.IsBackpack(Inventory.EquippedId(4))) { UI.Toast("Сначала наденьте рюкзак с баллоном кислорода"); return false; } // Нужен рюкзак.
            if (equipSlot == (int)EquipmentSlot.Head && Inventory.EquippedId(0) != "helmet") { UI.Toast("Сначала наденьте шлем"); return false; } // Нужен шлем.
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
            if (isHelmetAnimating) return false; // v0.36: во время анимации шлема действия с предметами игнорируются.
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

        // v0.86: выбросить 1 шт. или весь стак из основной/быстрой ячейки перед игроком (3D-модель в мире + сеть Radmin VPN).
        public bool DropInventorySlot(bool quick, int index, bool all)
        {
            if (Inventory == null) return false; // Нет инвентаря.
            if (isHelmetAnimating) return false; // Анимация шлема занята.
            ItemStack[] arr = quick ? Inventory.Quick : Inventory.Slots; // Массив слотов.
            if (index < 0 || index >= arr.Length) return false;
            ItemStack s = arr[index]; if (s == null || s.Count <= 0) return false; // Пусто.
            ItemCatalog.Apply(s); // Канонический id/лимит.
            int count = all ? s.Count : Mathf.Min(1, s.Count); if (count <= 0) return false; // Сколько выбрасываем.
            string id = s.Id, name = s.DisplayName; // Данные предмета до изменения стака.
            Vector3 fwd = DropForward(), pos = DropPointInFront(1.25f); // Точка перед игроком (или снаружи у двери, если игрок в броневике).
            s.Count -= count; if (s.Count <= 0) arr[index] = null; // Списываем из выбранной ячейки.
            if (World != null) World.DropPickupItem(id, name, count, pos, fwd); // Спавн 3D-модели в мире + синхронизация кооп.
            if (HandItems != null) HandItems.RefreshNow(true); // Если выбрасываемый предмет был в руке — обновляем модель.
            if (UI != null) UI.Toast($"Выброшено: {name} ×{count}"); // Сообщение.
            RefreshEquipmentUI(); // Обновляем HUD/открытый рюкзак.
            return true;
        }

        // v0.86: выбросить надетый предмет экипировки (только в герметичной кабине, как и снятие снаряжения).
        public bool DropEquipmentItem(int equipSlot, bool all)
        {
            if (Inventory == null || equipSlot < 0 || equipSlot >= EquipmentRules.SlotCount) return false;
            if (isHelmetAnimating) return false;
            ItemStack item = Inventory.Equipment[equipSlot]; if (item == null || item.Count <= 0) return false;
            if (!CanRemoveGearNow()) { UI.Toast("Выбросить снаряжение можно только в герметичной кабине броневика (закройте дверь и все шторки)"); return false; }
            ItemCatalog.Apply(item); int count = all ? item.Count : Mathf.Min(1, item.Count); string id = item.Id, name = item.DisplayName;
            Vector3 fwd = DropForward(), pos = DropPointInFront(1.25f);
            if (count >= item.Count) // Снимаем предмет со слота экипировки.
            {
                Inventory.Equipment[equipSlot] = null;
                if (equipSlot == (int)EquipmentSlot.Head) { _helmetOn = false; if (_filterHost == 2) DiscardFilter("Фильтр отсоединён вместе со шлемом"); }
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

        // Сесть за руль (режим Driving).
        void EnterDriving()
        {
            Mode = PlayerMode.Driving; // Режим «за рулём».
            _passengerSeated = false; // Встаём с пассажирского кресла, если сидели.
            _driveYaw = 0f; _drivePitch = 0f; // Сброс обзора.
            Van.CockpitCamera.transform.localRotation = Quaternion.Euler(7f, 0f, 0f); // Базовый взгляд водителя (чуть вниз, дорога видна).
            Van.SetDrivingView(true); // Камера из кабины и зеркала; дверь и ступени убираются.
            Van.InputEnabled = true; // Управление.
            Van.SetParked(false); // Снимаем фургон со стоянки — физика включается.
            transform.position = Van.transform.TransformPoint(new Vector3(-0.68f, VanFloor, 2.12f)); // Корень игрока на водительском месте.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; // Сбрасываем скорость игрока.
            _camera.enabled = false; // Камера игрока выключается (слушатель остаётся).
            _listener.enabled = true; // Слушатель.
            // v0.34: старая дефолтная подсказка «За рулём. W/S — газ и тормоз…» удалена.
        }

        // Выйти из-за руля обратно в салон (v0.39: строго F). На скорости фургон продолжает плавный накат по инерции.
        void ExitDriving()
        {
            float exitSpeed = Van != null ? Van.SpeedMps : 0f; // Скорость в момент выхода.
            Mode = PlayerMode.InVan; // Снова в салоне.
            Van.SetDrivingView(false); // Выключаем вид из кабины.
            Van.InputEnabled = false; // Управление фургоном недоступно.
            if (exitSpeed > 0.15f) Van.BeginCoast(); else Van.SetParked(true); // v0.40: на любой заметной скорости — плавный накат по инерции (без обнуления velocity и ручника); на месте — стоянка.
            _camera.enabled = true; // Включаем камеру игрока.
            _driveYaw = 0f; _drivePitch = 0f; // Сбрасываем обзор водителя.
            _vanLocal = new Vector3(-0.20f, VanFloor, 1.60f); // Встаём сразу за водительским сиденьем (не в зоне посадки).
            Vector3 up = Van.transform.up; // Верх фургона.
            _lookForward = LunarMath.Tangent(Van.transform.forward, up).normalized; // Смотрим вперёд.
            _pitch = 0f; // Горизонт.
            transform.position = Van.transform.TransformPoint(_vanLocal); // Корень в салоне.
            UpdateCameraTransform(); // Обновляем камеру.
        }

        // Режим водителя: камера уже в фургоне, здесь — только клавиши выхода/карты/радио и подсказки.
        void UpdateDriving(float dt)
        {
            transform.position = Van.transform.TransformPoint(new Vector3(-0.68f, VanFloor, 2.12f)); // Корень игрока в кабине (для звука и триггеров).
            _lookForward = LunarMath.Tangent(Van.transform.forward, Van.PlanetUp).normalized; // Направление фургона (не используется камерой кабины).
            // --- Обзор из кабины мышью (без вылетов: все чтения защищены, углы ограничены) ---
            Camera cock = Van.CockpitCamera; // Камера водителя.
            if (cock != null && Mouse.current != null && !GameUI.IsAnyUIOpen) // v0.41: можно осматриваться, только если не открыт UI.
            {
                Vector2 md = GameSettings.ReadMouseDelta(); // Дельта мыши (единый контроллер).
                _driveYaw = Mathf.Clamp(_driveYaw + GameSettings.MouseLookYawDelta(md.x), -80f, 80f); // Влево-вправо, не дальше ±80° (единый контроллер).
                // v0.40: исправлена инверсия на водительском кресле — тот же знак, что пешком и на пассажирском:
                // камера водителя = Euler(7 - drivePitch, yaw, 0), поэтому неинвертированная мышь вверх (deltaY>0) уменьшает drivePitch → X растёт → взгляд вверх.
                // v0.87: камера водителя = Euler(7 - drivePitch); чтобы подъём взгляда доходил до 75° над горизонтом, верхний предел drivePitch = 7 + 75 = 82 (низ — 35° вниз).
                _drivePitch = Mathf.Clamp(_drivePitch + GameSettings.MouseLookPitchDelta(md.y), -28f, 7f + DriverMaxPitchUpDegrees); // Наклон ограничен, настройка InvertMouse общая.
                cock.transform.localRotation = Quaternion.Euler(7f - _drivePitch, _driveYaw, 0f); // Наклоняем/поворачиваем камеру вокруг головы водителя.
            }
            // Клавиши вождения.
            if (GameSettings.Pressed(GameAction.Radio)) Van.CycleRadio(); // Радио.
            if (GameSettings.Pressed(GameAction.Helmet)) ToggleHelmetInVan(); // Шлем (снять — только при закрытой двери).
            if (GameSettings.Pressed(GameAction.Map)) World.TryOpenMap(this); // Орбитальная карта.
            if (GameSettings.SeatPressed()) ExitDriving(); // v0.39: выйти из-за руля в салон — строго F (E в кресле не высаживает).
            // Лёгкая вибрация камеры водителя от порывов бури (аттенюирована в кабине) + базовые позиция/наклон.
            if (cock != null) // Камера кабины существует.
            {
                Vector3 sp = Vector3.zero, se = Vector3.zero; // По умолчанию без тряски.
                if (World != null && World.StormManager != null) { sp = World.StormManager.CameraShakePos; se = World.StormManager.CameraShakeEuler; } // Тряска от менеджера.
                cock.transform.localPosition = new Vector3(-0.68f, 2.72f, 2.12f) + new Vector3(sp.x, sp.y, 0f) * 0.6f; // Голова водителя + микротряска.
                cock.transform.localRotation = Quaternion.Euler(7f - _drivePitch, _driveYaw, 0f) * Quaternion.Euler(se * 0.65f); // Взгляд + лёгкий доворот.
            }
            // v0.21: водитель наводит центр экрана на механическую кнопку/тумблер и нажимает ЛКМ через Raycast.
            if (Mode == PlayerMode.Driving && !GameUI.IsAnyUIOpen) // v0.41: не мешаем открытым окнам.
            {
                CockpitInteractiveButton aimedCockpit = Van.FindAimedCockpitButton(cock, 4f); // Кнопка под прицелом.
                if (aimedCockpit != null) // Навели на кнопку.
                {
                    UI.ShowPrompt(aimedCockpit.GetHint()); // Аккуратная подсказка «[ЛКМ] ...».
                    bool click = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame; // ЛКМ.
                    bool interactE = GameSettings.Pressed(GameAction.Interact); // E.
                    if (click || interactE) aimedCockpit.Press(); // v0.39: E или ЛКМ нажимают только кнопку/тумблер/монитор; из-за руля не высаживают.
                }
                else UI.ShowPrompt(World.DrivingPrompt(this)); // Обычная подсказка водителю (F — выйти из-за руля).
            }
        }

        // v0.21: кнопка/тумблер приборки под центром экрана активной камеры (для тестов/внешних систем).
        public CockpitInteractiveButton AimedCockpitButton(Camera cam)
        {
            return Van != null && cam != null ? Van.FindAimedCockpitButton(cam, 4f) : null; // Raycast по слоям Cockpit/Interactable.
        }

        // v0.21: нажать кнопку/тумблер под центром экрана активной камеры (тот же путь, что и ЛКМ в UpdateDriving/пассажире).
        public bool TryClickAimedCockpitButton(Camera cam)
        {
            CockpitInteractiveButton b = AimedCockpitButton(cam); // Цель.
            if (b == null) return false; // Ничего не наведено.
            b.Press(); // Нажатие: анимация, SFX-клик, LED, действие, счётчик сети.
            return true; // Нажато.
        }

        // Сидит ли игрок на месте переднего пассажира (для тестов/подсказок).
        public bool PassengerSeated => _passengerSeated;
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
            transform.position = outside; // Ставим ноги на площадку.
            // Смотрим туда же, куда смотрели в салоне (обычно в сторону выхода), в плоскости планеты.
            _lookForward = LunarMath.Tangent(camFwd, dir).normalized; // Сохраняем направление взгляда.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van.transform.right, dir).normalized; // Запас — наружу от фургона.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _grounded = true; _vanMoveSpeed = 0f; // Скорости.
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

        // Снимок игрока для сохранения (в мультиплеере хост вызовет это для каждого игрока).
        public PlayerSave CapturePlayerSave(string id = "host", bool isHost = true)
        {
            PlayerSave ps = new PlayerSave(); // Новый снимок.
            ps.playerId = id; ps.isHost = isHost; // ID и признак хоста.
            CharacterProfile prof = CharacterProfile.Current; ps.profileId = prof != null ? prof.ProfileId : id; ps.nickname = prof != null ? prof.nickname : id; // v1.12: уникальный ID профиля и никнейм для кооп-сейва.
            ps.position = transform.position; // Позиция корня.
            ps.up = Mode == PlayerMode.OnFoot ? Up : Van.transform.up; // Локальная вертикаль.
            ps.lookForward = _lookForward; // Взгляд.
            ps.hp = _hp; ps.helmetOn = _helmetOn; ps.mode = (int)Mode; // Состояние.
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
            SaveSystem.UnpackInventory(Inventory, ps); // Инвентарь.
            UI.RefreshHotbar(); // Обновляем HUD.
            _hp = Mathf.Clamp(ps.hp, 1f, 100f); _helmetOn = ps.helmetOn; _respawning = false; // HP и шлем.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _pitch = 0f; // Сбрасываем скорости.
            Vector3 up = Vector3.up; // Плоская Луна: верх — всегда мировая вертикаль.
            Vector3 look = LunarMath.Tangent(ps.lookForward, up); // Горизонтальный взгляд.
            if (look.sqrMagnitude < 0.001f) look = LunarMath.Tangent(Vector3.forward, up); // Если вырожден — вперёд.
            look.Normalize(); // Нормируем.
            if (ps.mode == (int)PlayerMode.Driving && van != null) // Сохранены за рулём.
            {
                Mode = PlayerMode.Driving; // Режим вождения.
                van.SetDrivingView(true); van.InputEnabled = true; van.SetParked(false); // Камера кабины, ввод и активная физика.
                _camera.enabled = false; _listener.enabled = true; // Камера игрока выключена, слушатель работает.
                transform.position = van.transform.TransformPoint(new Vector3(-0.68f, VanFloor, 2.12f)); // Корень в кабине.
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
                transform.position = van.transform.TransformPoint(lp); // Ставим корень.
                _lookForward = look; // Взгляд.
                UpdateCameraTransform(); // Камера.
            }
            else // Пешком.
            {
                SpawnAt(ps.position, up, look); // Спавним в сохранённой точке (сбрасывает камеру/HP/шлем).
                _hp = Mathf.Clamp(ps.hp, 1f, 100f); _helmetOn = ps.helmetOn; // Возвращаем HP и шлем.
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
                SaveSystem.UnpackEquipment(Inventory, ps); // 5 слотов экипировки.
                _helmetOn = Inventory.HasEquipped((int)EquipmentSlot.Head, "helmet"); // Шлем = слот головы.
                _oxygen = Mathf.Clamp(ps.oxygen, 0f, 100f); // Кислород.
                _filterHost = Mathf.Clamp(ps.filterHost, 0, 3); _filterCharge = Mathf.Clamp(ps.filterCharge, 0f, 100f); // Фильтр.
                if (_filterHost != 0 && _filterCharge <= 0f) { _filterHost = 0; _filterCharge = 0f; } // Пустой фильтр не активен.
                if ((_filterHost == 2 && !_helmetOn) || (_filterHost == 3 && !BackpackEquipped)) { _filterHost = 0; _filterCharge = 0f; } // Нет носителя — фильтр снят.
            }
            else // Старое сохранение: стартовый комплект уже надет, шлем как в ps.helmetOn, баллон полный.
            {
                _oxygen = 100f; _filterHost = 0; _filterCharge = 0f; // Чистый баллон.
            }
            _warnedOxygenLow = false; _warnedOxygenEmpty = false; // Предупреждения.
            if (Health != null) { Health.ResetState(); Health.RestoreRadiation(ps.radiation); } // Сбрасываем эффекты и восстанавливаем сохранённый RAD (v0.19).
            RefreshEquipmentUI(); // Обновляем HUD/окно.
        }

        // Обновляет видимое тело: в Driving оно скрыто (там руки на руле), в остальных режимах повёрнуто по взгляду и анимировано.
        void UpdateBody(float dt)
        {
            if (_body == null) return; // Тела нет (например, в старых сохранениях сцены).
            Vector3 up = Mode == PlayerMode.OnFoot ? Up : Van.transform.up; // Нормаль опоры.
            Vector3 flat = LunarMath.Tangent(_lookForward, up); // Горизонтальное направление взгляда.
            if (flat.sqrMagnitude < 0.001f) flat = LunarMath.Tangent(Van != null ? Van.transform.forward : Vector3.forward, up); // Защита от вырождения.
            if (Mode == PlayerMode.Driving) // За рулём тело заменяют руки на руле.
            {
                if (flat.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(flat.normalized, up); // v0.94: корень следует за направлением взгляда/фургона (для сети и сохранений).
                _body.AnimateLocomotion(0f, 0f, 0f, true, false, false, false, dt, true, 0f); // v0.95: IsSeated=true — Idle/Walk/Run/Jump выключены, для удалённых игроков идёт Seated.
                if (_body.gameObject.activeSelf) _body.gameObject.SetActive(false); // Прячем тело.
                return; // Готово.
            }
            if (!_body.gameObject.activeSelf) _body.gameObject.SetActive(true); // В пешем режиме и салоне тело видно.
            _body.SetFirstPerson(true); // Голова скрыта, чтобы камера не оказалась внутри шлема.
            _body.SetEquipment(_helmetOn, Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Jacket, "jacket"), Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Pants, "pants"),
                Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Shoes, "shoes"), BackpackEquipped); // Визуал надетой экипировки (куртка/штаны/обувь/рюкзак).
            Vector3 bodyForward = flat.normalized; // Куда смотрит игрок.
            _body.transform.position = transform.position - bodyForward * (isHelmetAnimating ? 0.20f : 0.40f); // v0.36: на время анимации шлема тело на 0.20 м позади камеры (грудь за камерой, обе руки видны у визора); обычно 0.40 м.
            _body.transform.rotation = Quaternion.LookRotation(bodyForward, up); // Корпус развёрнут туда же, куда смотрит игрок.
            transform.rotation = Quaternion.LookRotation(bodyForward, up); // v0.94: корень/контроллер (+Z) синхронизирован с лицом/корпусом/носками — W всегда лицом вперёд, удалённые игроки и сохранения получают верный поворот.
            // v0.22: Animator Blend Tree (VelocityX/VelocityZ), спринт, прыжок/приземление и процедурный fallback.
            float vx = 0f, vz = 0f, animSpeed, planarSpeed; bool animGrounded = true, animSprint = false; bool seated = Mode == PlayerMode.InVan && _passengerSeated; // Параметры анимации.
            if (Mode == PlayerMode.OnFoot) // Пешком — скорость в локальных осях персонажа (вперёд/назад/стрейфы).
            {
                animSpeed = _velocity.magnitude; planarSpeed = animSpeed; animGrounded = _grounded; animSprint = IsSprinting; // Скорость/опора/бег.
                if (animSpeed > 0.01f) // Есть движение.
                {
                    float fwdSpeed = Vector3.Dot(_velocity, LunarMath.Tangent(_lookForward, Up).normalized); // Вперёд/назад.
                    Vector3 fwdDir = LunarMath.Tangent(_lookForward, Up).normalized; Vector3 rightDir = Vector3.Cross(Up, fwdDir).normalized; // Оси персонажа.
                    float mag = animSpeed <= 4.05f ? animSpeed / 4f : 1f + (animSpeed - 4f) / 1.6f; // Нормировка: ходьба 4 м/с → 1, бег 5.6 м/с → 2.
                    Vector3 vdir = _velocity.normalized; // Направление.
                    vx = Vector3.Dot(vdir, rightDir) * mag; vz = Vector3.Dot(vdir, fwdDir) * mag; // X — стрейфы, Z — вперёд/назад.
                }
            }
            else if (seated) // v0.95: пассажир сидит в кресле — только ровная поза Seated, без Idle/Walk/Run/Jump.
            {
                animSpeed = 0f; planarSpeed = 0f; vx = 0f; vz = 0f; animGrounded = true; animSprint = false;
            }
            else // В салоне стоя/идёт по салону.
            {
                animSpeed = _vanMoveSpeed; planarSpeed = _vanMoveSpeed; vx = 0f; vz = Mathf.Clamp(_vanMoveSpeed / 2.2f, 0f, 1f); // Вперёд по салону.
                animGrounded = true; animSprint = false; // Опора/без бега.
            }
            _body.AnimateLocomotion(vx, vz, animSpeed, animGrounded, animSprint, _jumpAnimPending, _landAnimPending, dt, seated, planarSpeed); // Animator/fallback (v0.95: Seated + Speed).
            _jumpAnimPending = false; _landAnimPending = false; // Триггеры одноразовые.
        }

        // v0.51: посадка пассажира строго в зеркальную точку PassengerSeatAnchor (X = -driverAnchor.x, те же Y/Z, взгляд строго вперёд).
        void SnapPassengerToAnchor()
        {
            Vector3 anchorLocal = Van != null && Van.PassengerSeatAnchor != null ? Van.PassengerSeatAnchor.localPosition : new Vector3(0.68f, 2.72f, 2.12f); // Точка глаз пассажира в осях фургона.
            _vanLocal = anchorLocal - Vector3.up * VanEyeHeight; // Корень ниже на высоту глаз: камера (+VanEyeHeight) попадает ровно в анкор.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; // В кресле не двигаемся.
        }

        // v0.51: сесть на пассажирское кресло: позиция/высота камеры из PassengerSeatAnchor, начальный взгляд строго вперёд по оси фургона
        // (без кривого наклона от предыдущего положения), далее мышь свободно вращает обзор с общей настройкой инверсии.
        void SitPassenger()
        {
            _passengerSeated = true; // Сидим.
            SnapPassengerToAnchor(); // Зеркальная позиция.
            Vector3 up = Van != null ? Van.transform.up : Vector3.up; // Верх фургона.
            Vector3 fwd = Vector3.forward; // Локальный взгляд анкера (localRotation = identity → строго вперёд).
            if (Van != null && Van.PassengerSeatAnchor != null) fwd = Van.transform.TransformDirection(Van.PassengerSeatAnchor.localRotation * Vector3.forward); // Вперёд по ориентации анкера.
            _lookForward = LunarMath.Tangent(fwd, up).normalized; // Горизонтальный взгляд строго вперёд.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van != null ? Van.transform.forward : Vector3.forward, up).normalized; // Защита.
            _pitch = 0f; // Горизонт без наклона/крена.
        }

        // Ставит камеру относительно корня игрока: снаружи выше, в салоне — ниже (потолок фургона).
        void UpdateCameraTransform()
        {
            Vector3 up = Mode == PlayerMode.OnFoot ? Up : Van.transform.up; // Нормаль: планета или фургон.
            _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // Держим направление в касательной плоскости.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van != null ? Van.transform.forward : Vector3.forward, up).normalized; // Если выродилось — берём вперёд фургона.
            float eye = Mode == PlayerMode.OnFoot ? EyeHeight : VanEyeHeight; // v0.51: в салоне/на кресле пассажира единая высота глаз 1.62 от корня (пассажир — ровно в анкоре).
            if (Mode != PlayerMode.OnFoot && _passengerSeated && Van != null && Van.PassengerSeatAnchor != null) _camera.transform.position = Van.PassengerSeatAnchor.position; // Пассажир: камера ровно в PassengerSeatAnchor.
            else _camera.transform.position = transform.position + up * eye; // Позиция камеры.
            _camera.transform.rotation = Quaternion.LookRotation(_lookForward, up) * Quaternion.Euler(-_pitch, 0f, 0f); // Ориентация: взгляд + наклон.
            if (World != null && World.StormManager != null) // Лёгкая реалистичная тряска камеры от порывов бури.
            {
                Vector3 sp = World.StormManager.CameraShakePos; Vector3 se = World.StormManager.CameraShakeEuler; // Смещение и доворот.
                if (sp.sqrMagnitude > 0.0000001f || se.sqrMagnitude > 0.0000001f)
                {
                    _camera.transform.position += _camera.transform.right * sp.x + _camera.transform.up * sp.y; // Микросмещение в плоскости кадра.
                    _camera.transform.rotation *= Quaternion.Euler(se); // Микродоворот.
                }
            }
            HeadBobController hb = GetHeadBob(); if (hb != null) hb.ApplyToCamera(_camera); // v0.98: мягкий Head Bobbing поверх базовой позы; прицел берёт BasePosition/BaseForward.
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
            _suffClip = Sfx.GetSuffocation(); _radClip = Sfx.GetRadiationTick(); // Реальные CC0-клипы из AudioLibrary.
        }

        // Звук удушья/вакуума: реальный CC0-клип из AudioLibrary (Assets/Audio/Vehicle/suffocation.ogg).
        public void PlaySuffocationCue(bool noO2)
        {
            if (_sfx == null || _suffClip == null) return; // Звук не готов.
            _sfx.PlayOneShot(_suffClip, noO2 ? 0.95f : 0.75f); // Громкость группы SFX задаёт микшер.
        }

        // Звук радиационного тика: реальный CC0-клип из AudioLibrary (Assets/Audio/Vehicle/radiation_tick.ogg).
        public void PlayRadiationTick()
        {
            if (_sfx == null || _radClip == null) return; // Звук не готов.
            _sfx.PlayOneShot(_radClip, 0.8f); // Тише удушья; громкость группы SFX — из микшера.
        }

        // v1.15: вызывается HealthSystem при HP = 0 (или мгновенной гибели). Респавн на чекпоинте ОТКЛЮЧЁН:
        // любая смерть окончательна в текущем забеге. Игрок помечается мёртвым, управление/визуал первого лица отключаются,
        // а DeathSystem решает: экран поражения (одиночка или все мертвы) либо орбитальный наблюдатель за живым напарником (кооп).
        public void OnHealthDepleted(DamageCause cause)
        {
            if (_dead) return; // Уже мертв — повторно не обрабатываем.
            _dead = true; _respawning = false; LastDeathCause = cause; // Финальная гибель в текущем забеге.
            if (_helmetRoutine != null) { StopCoroutine(_helmetRoutine); _helmetRoutine = null; } // Прерываем анимацию шлема.
            isHelmetAnimating = false; // Сбрасываем флаг занятости.
            if (_body != null) _body.StopHelmetMotion(); // Слой шлема выключен.
            if (HandItems != null) HandItems.RestoreAfterHelmet(); // Возвращаем временно скрытый предмет.
            StopMining(); // Гасим лазер/искры/звук добычи.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; _pitch = 0f; _miningHoldSimulated = false; // Гасим скорости/ввод.
            bool wasDriving = Mode == PlayerMode.Driving; // Погиб за рулём?
            if (Van != null) // Фургон: убираем вид из кабины; если игрок был за рулём — блокируем ввод, но не телепортируем машину.
            {
                Van.SetDrivingView(false); // Выключаем камеру водителя.
                if (wasDriving) Van.ControlBlocked = true; else Van.InputEnabled = false; // Мёртвый водитель больше не управляет (физика фургона в коопе продолжается).
            }
            if (_headBob != null) _headBob.enabled = false; // Покачивание головы выключено.
            if (Footsteps != null) Footsteps.enabled = false; // Шаги мертвеца молчат.
            if (_miningFx != null) { _miningFx.HideBeam(); _miningFx.SetLaserLoop(false); _miningFx.enabled = false; } // Эффекты инструмента выключены.
            if (HandItems != null) HandItems.enabled = false; // Предмет в руке больше не анимируется.
            if (_body != null) _body.gameObject.SetActive(false); // Скрываем тело/руки локального игрока (камера переходит наблюдателю или экрану поражения).
            if (_camera != null) _camera.enabled = true; // Камера игрока используется для обзора смерти/орбитального наблюдателя.
            if (_listener != null) _listener.enabled = true; // Слушатель звука остаётся (слышно мир/напарников).
            UpdateCameraTransform(); // Ставим камеру в точку гибели (фон экрана поражения); в коопе её перехватит SpectatorOrbitalCamera.
            DeathSystem.NotifyLocalPlayerDied(World, this, cause); // Экран поражения (соло/все мертвы) или орбитальный наблюдатель (кооп, есть живые).
        }

        // v1.15: возвращает визуал/системы локального игрока после гибели при новом спавне/загрузке (в текущем забеге респавна нет).
        void RestoreDeathVisuals()
        {
            if (_body != null) _body.gameObject.SetActive(true); // Тело/руки.
            if (_headBob != null) _headBob.enabled = true; // Покачивание головы.
            if (Footsteps != null) Footsteps.enabled = true; // Шаги.
            if (HandItems != null) HandItems.enabled = true; // Предмет в руке.
            if (_miningFx != null) _miningFx.enabled = true; // Эффекты инструмента.
            if (_camera != null) _camera.enabled = true; // Камера игрока.
            if (_listener != null) _listener.enabled = true; // Слушатель.
            if (Van != null) Van.ControlBlocked = false; // Снимаем блокировку ввода фургона.
        }

        // ——— v0.22: сетевой снимок параметров Animator (VelocityX/Z, Sprint, IsGrounded, Jump/Land) и предмета в руках ———
        int _netLastJump = -1, _netLastLand = -1, _netLastHelmetAnim = -1; // Последние полученные счётчики прыжков/приземлений/анимации шлема.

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
                helmetAnimCounter = HelmetAnimCounter, helmetAnimating = isHelmetAnimating, helmetTargetOn = HelmetTargetOn, // v0.36: синхронизация анимации шлема.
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
            if (s.helmetAnimCounter != _netLastHelmetAnim) // v0.36: анимация снятия/надевания шлема у удалённого игрока.
            {
                _netLastHelmetAnim = s.helmetAnimCounter; // Запоминаем счётчик.
                if (s.helmetAnimating && _body != null) { _body.PlayHelmetMotion(s.helmetTargetOn, HelmetAnimSeconds); if (HandItems != null) HandItems.ApplyNetworkHelmetStart(); } // Двумя руками + скрываем предмет на время анимации.
            }
            if (HandItems != null) HandItems.ApplyNetworkEquip(s.handItemId, s.handEquipCounter, s.handUseCounter); // v0.35: предмет + анимация доставания из-за спины/возврат после шлема по сети.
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
        public int helmetAnimCounter; // v0.36: счётчик запусков анимации снятия/надевания шлема.
        public bool helmetAnimating; // v0.36: идёт ли анимация шлема.
        public bool helmetTargetOn; // v0.36: цель анимации (true — надеть, false — снять).
        public CharacterProfile profile; // v0.26: никнейм, внешность и одежда игрока (SyncVar/NetworkVariable).
        public bool profileSynced; // v0.26: заполнено ли поле profile (совместимость со старыми снимками).
    }
}
