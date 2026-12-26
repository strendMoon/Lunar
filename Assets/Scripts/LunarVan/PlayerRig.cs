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
        public bool IsRespawning => _respawning; // Идёт ли сейчас смерть/возрождение.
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
        bool _respawning; // Идёт ли возрождение (ввод заблокирован).
        float _scanCooldown; // Остаток перезарядки сканера.
        Vector3 _spawnPos, _spawnUp, _spawnFwd; // Точка старта (для аварийного возврата).

        const float VanFloor = 0.95f; // Высота пола салона в локальных координатах фургона.
        const float VanHalfWidth = 1.43f; // Половина доступной ширины расширенного салона (+0.25 м с каждой стороны).
        const float VanZMin = -2.60f; // Дальше назад — кухня/шкаф (не заходим).
        const float VanZMax = 2.80f; // Дальше вперёд — приборная панель.
        bool _passengerSeated; // Сидит ли игрок на месте переднего пассажира (Raycast-E по креслу).
        bool _jumpAnimPending, _landAnimPending; // Одноразовые триггеры Animator Jump/Land (v0.22).
        MiningToolFx _miningFx; // v0.23: луч/искры/звук ручного инструмента добычи.
        float _mineTick; // v0.23: таймер следующего тика добычи.
        string _miningToolId = ""; // v0.23: id инструмента в руках во время добычи.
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
            p.HandItems = root.AddComponent<HandItemVisualizer>(); // v0.22: 3D-предмет в руке от 1-го лица и сокет для 3-го лица.
            p.HandItems.InitializeLocal(p, cam, p._body); // FirstPersonHandSocket на камере, ThirdPersonHandSocket на кисти (выключен локально).
            p._miningFx = root.AddComponent<MiningToolFx>(); // v0.23: лазерный луч/искры/звук инструментов добычи (SFX-группа).
            p._miningFx.Initialize(p, cam); // Создаём эффекты инструмента.
            Cursor.lockState = CursorLockMode.Locked; // Прячем курсор и фиксируем его в центре.
            Cursor.visible = false; // Курсор не виден (UI управляется клавиатурой).
            return p; // Возвращаем игрока.
        }

        // Ставит игрока в стартовую точку.
        public void SpawnAt(Vector3 pos, Vector3 up, Vector3 forward)
        {
            Mode = PlayerMode.OnFoot; // Пешком.
            transform.position = pos; // Позиция ног.
            _spawnPos = pos; _spawnUp = up; _spawnFwd = forward; // Запоминаем точку старта.
            _lookForward = LunarMath.Tangent(forward, up).normalized; // Направление взгляда вдоль дороги.
            _pitch = 0f; _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; // Сбрасываем скорости.
            _passengerSeated = false; _fuseHoldTime = 0f; // Сброс посадки на кресло пассажира и удержания щитка.
            _jumpAnimPending = false; _landAnimPending = false; // Сброс триггеров анимации прыжка/приземления.
            _hp = 100f; _respawning = false; _oxygen = 100f; _filterHost = 0; _filterCharge = 0f; _warnedOxygenLow = false; _warnedOxygenEmpty = false; // Полное здоровье, чистый баллон, фильтра нет.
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
            if (World == null || World.Planet == null || _respawning) return; // Мир ещё не готов или игрок без сознания.
            // v0.41: единый курсор по глобальному флагу UI — пока открыт рюкзак/верстак/карта/записка/пауза, курсор строго свободен и виден;
            // камера и машина не перезаписывают CursorLockMode.Locked каждый кадр.
            GameUI.ApplyCursorState(GameUI.IsAnyUIOpen);
            if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) return; // Пауза открыта — игровой ввод не обрабатываем.
            float dt = Time.deltaTime; // Шаг кадра.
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
                if (KeyPressed(Keyboard.current?.escapeKey)) UI.SetInventoryOpen(false); // Esc закрывает.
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
            if (Keyboard.current == null) return; // Нет клавиатуры.
            var keys = new[] { Keyboard.current.digit1Key, Keyboard.current.digit2Key, Keyboard.current.digit3Key, Keyboard.current.digit4Key, Keyboard.current.digit5Key }; // Пять клавиш.
            for (int i = 0; i < keys.Length; i++) // По слотам.
            {
                if (keys[i] != null && keys[i].wasPressedThisFrame) // Нажата цифра.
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
            if (!_grounded) // В воздухе.
            {
                _verticalSpeed -= Gravity * dt; // Гравитация.
                Vector3 verticalMove = up * _verticalSpeed * dt; // Перемещение по вертикали.
                MoveCapsule(ref p, verticalMove, up, MoveMask); // Не пролетаем сквозь рельеф/фургон/декор.
                if (_verticalSpeed <= 0f && TrySnapToGround(p, up, 0.4f, out Vector3 landPos, out _)) // Падаем и земля уже рядом?
                {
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
                if (aimedFront != null) // Приоритет: навели камеру на лобовое стекло/шторки и нажали E.
                {
                    if (GameSettings.Pressed(GameAction.Interact)) aimedFront.Toggle(); // Плавно открыть/закрыть лобовые бронешторки (звук механизма в SFX).
                    UI.ShowPrompt(FrontShutterPromptText(aimedFront)); // Подсказка E.
                    CurrentPrompt = ""; // Мирные взаимодействия не запускаем.
                }
                else if (aimedWindow != null) // Приоритет: навели камеру на бронеокно и нажали E.
                {
                    if (GameSettings.Pressed(GameAction.Interact)) aimedWindow.Toggle(); // Переключаем только это окно.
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
                    string prompt = World.FootPrompt(transform.position); // Подсказка мира.
                    CurrentPrompt = prompt; // Запоминаем.
                    UI.ShowPrompt(prompt); // Показываем.
                    if (GameSettings.Pressed(GameAction.Interact)) World.FootInteract(transform.position, this); // Взаимодействие.
                }
            }
            else // Фургона нет.
            {
                string prompt = World.FootPrompt(transform.position); // Подсказка мира.
                CurrentPrompt = prompt; // Запоминаем.
                UI.ShowPrompt(prompt); // Показываем.
                if (GameSettings.Pressed(GameAction.Interact)) World.FootInteract(transform.position, this); // Взаимодействие.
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
            CrystalVein vein = FindAimedVein(6.5f, out Vector3 hitPoint); // Жила под прицелом (Raycast).
            if (vein == null || vein.Depleted) { StopMining(); _mineTick = Mathf.Min(_mineTick, 0.05f); return; } // Нет цели — гасим луч/звук.
            MiningHeld = true; // Добыча активна.
            Color beam = toolId == MiningTools.ReinforcedCutter ? new Color(1f, 0.62f, 0.25f) : new Color(0.35f, 0.92f, 1f); // Цвет луча (усиленный — оранжевый).
            if (MiningTools.IsLaser(toolId)) // Лазерный резак: луч до точки попадания + искры + непрерывный звук.
            {
                if (_miningFx != null) { _miningFx.ShowBeam(GetToolMuzzle(), hitPoint, beam); _miningFx.SetLaserLoop(true, toolId == MiningTools.ReinforcedCutter ? 1.12f : 1f); _miningFx.EmitSparks(hitPoint, 2, beam); } // Эффекты.
                if (HandItems != null) HandItems.SetMiningVibration(true); // v0.56: мягкая микровибрация руки/резака (≤ 0.0035 м / 0.85°), камера не трясётся.
            }
            else if (_miningFx != null) { _miningFx.HideBeam(); _miningFx.SetLaserLoop(false); } // Кирка — без луча (замах в HandItemVisualizer).
            _mineTick -= dt; // Тик урона.
            if (_mineTick <= 0f) // Пора нанести удар/тик.
            {
                _mineTick = MiningTools.TickInterval(toolId); // Интервал инструмента.
                ApplyMiningHit(vein, hitPoint, toolId); // Урон жиле + искры/звук/анимация.
            }
        }

        // Публичный удар по жиле под прицелом (используется ЛКМ-логикой и тестами): Raycast от камеры, урон, луч, искры, звук, замах.
        public bool MineAimedVein(string toolId, float maxDistance = 6.5f)
        {
            if (!MiningTools.IsHandTool(toolId)) return false; // Не ручной инструмент.
            CrystalVein vein = FindAimedVein(maxDistance, out Vector3 hitPoint); // Цель под прицелом.
            if (vein == null || vein.Depleted) return false; // Нет жилы.
            Color beam = toolId == MiningTools.ReinforcedCutter ? new Color(1f, 0.62f, 0.25f) : new Color(0.35f, 0.92f, 1f); // Цвет луча.
            if (_miningFx != null && MiningTools.IsLaser(toolId)) { _miningFx.ShowBeam(GetToolMuzzle(), hitPoint, beam); _miningFx.EmitSparks(hitPoint, 6, beam); } // Луч/искры резака.
            ApplyMiningHit(vein, hitPoint, toolId); // Удар.
            return true; // Успех.
        }

        // Raycast от камеры игрока по жилам: возвращает жилу и точку контакта (или null).
        public CrystalVein FindAimedVein(float maxDistance, out Vector3 hitPoint)
        {
            hitPoint = Vector3.zero; // По умолчанию.
            if (_camera == null || !_camera.enabled) return null; // Нужна активная камера.
            Ray ray = new Ray(_camera.transform.position, _camera.transform.forward); // Луч взгляда.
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
            Vector3 dir = _camera != null ? (hitPoint - _camera.transform.position).normalized : Vector3.down; // Направление удара.
            if (_miningFx != null) _miningFx.PlayImpact(hitPoint, toolId); // Звук попадания (3D, группа SFX).
            vein.ApplyHit(MiningTools.Damage(toolId), hitPoint, dir, MiningTools.BonusYield(toolId), toolId); // Урон/тряска/откол.
            if (HandItems != null) HandItems.PlayUseAnimation(); // Замах/работа инструмента (и счётчик для сети).
            MiningHitCount++; LastMinedVein = vein; // Статистика.
        }

        // Точка вылета луча: дуло/линза инструмента в руке от первого лица (или камера).
        Vector3 GetToolMuzzle()
        {
            if (HandItems != null && HandItems.HandSocket != null) return HandItems.HandSocket.position + HandItems.HandSocket.forward * 0.28f; // v0.35: из единого сокета в правой кисти.
            return _camera != null ? _camera.transform.position + _camera.transform.forward * 0.3f : transform.position + Vector3.up * 1.4f; // Запасной вариант.
        }

        // Останавливает добычу: гасит луч и звук резака.
        void StopMining()
        {
            MiningHeld = false; // Флаг.
            if (_miningFx != null) { _miningFx.HideBeam(); _miningFx.SetLaserLoop(false); } // Эффекты выкл.
            if (HandItems != null) HandItems.SetMiningVibration(false); // v0.56: гасим микровибрацию резака при отпускании ЛКМ/потере цели.
        }

        // Текущая подсказка (нужна, чтобы OnFoot не потерял её между кадрами).
        string CurrentPrompt = "";

        // Raycast от камеры игрока по слою интерактивных бронеокон: возвращает конкретное окно под прицелом (или null).
        ArmorWindow FindAimedWindow()
        {
            if (Van == null || _camera == null || !_camera.enabled) return null; // Нужна активная камера игрока (OnFoot/InVan).
            Ray ray = new Ray(_camera.transform.position, _camera.transform.forward); // Луч из глаз по направлению взгляда.
            if (!Physics.Raycast(ray, out RaycastHit hit, 6.5f, 1 << Layers.Window, QueryTriggerInteraction.Collide)) return null; // Ничего не задели.
            return hit.collider != null ? hit.collider.GetComponentInParent<ArmorWindow>() : null; // Скрипт конкретного окна.
        }

        // Raycast по слою Window: возвращает лобовые бронешторки под прицелом (или null).
        FrontArmorShutter FindAimedFrontShutter()
        {
            if (Van == null || _camera == null || !_camera.enabled) return null; // Нужна активная камера игрока (OnFoot/InVan).
            Ray ray = new Ray(_camera.transform.position, _camera.transform.forward); // Луч из глаз по направлению взгляда.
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
            Ray ray = new Ray(_camera.transform.position, _camera.transform.forward); // Луч из глаз по направлению взгляда.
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
        VanInteriorInteractable FindAimedVanInteractable()
        {
            if (_camera == null || !_camera.enabled || Van == null) return null; // Нужна активная камера игрока.
            Ray ray = new Ray(_camera.transform.position, _camera.transform.forward); // Луч из глаз.
            if (!Physics.Raycast(ray, out RaycastHit hit, 3.4f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide)) return null; // Ничего не задели.
            return hit.collider != null ? hit.collider.GetComponentInParent<VanInteriorInteractable>() : null; // Маркер точки.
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
            _pitch = Mathf.Clamp(_pitch + GameSettings.MouseLookPitchDelta(md.y), -80f, 80f); // v0.40: салон/пассажирское кресло используют ту же инверсию мыши, что и пешком.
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
            ArmorWindow aimedWindow = FindAimedWindow(); // Окно под прицелом (Raycast от камеры игрока).
            FrontArmorShutter aimedFront = FindAimedFrontShutter(); // v0.24: лобовые бронешторки под прицелом.
            Workbench aimedWorkbench = FindAimedWorkbench(); // Верстак под прицелом (Raycast по слою Workbench).
            VanInteriorInteractable aimedVan = FindAimedVanInteractable(); // Новая интерактивная точка салона под прицелом.
            bool interactPressed = GameSettings.Pressed(GameAction.Interact); // E нажата в этом кадре (взаимодействие с верстаком/окнами/щитком/тумблерами/генератором).
            bool interactHeld = GameSettings.Held(GameAction.Interact); // E удерживается (для сброса на щитке).
            bool fuseAimed = aimedVan != null && aimedVan.Kind == VanInteractKind.FusePanel; // Смотрим на щиток предохранителей.
            if (!fuseAimed) _fuseHoldTime = 0f; // Ушли со щитка — сброс удержания.
            // Взаимодействие: верстак → окно крафта; окно → шторка; точка салона (кресло/генератор/щиток/тумблер) → действие; сиденье/дверь — резерв.
            if (aimedWorkbench != null) // Игрок навёл камеру на верстак.
            {
                UI.ShowPrompt($"{key} — открыть верстак: крафт и рецепты"); // Подсказка.
                if (interactPressed && World.Crafting != null) World.Crafting.Open(); // E открывает окно крафта (E/Esc закроют его).
            }
            else if (aimedWindow != null) // Игрок смотрит на конкретное боковое бронеокно.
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

        // Действие с предметом из основной ячейки (ПКМ или контекстная кнопка): кристалл — заправка, фильтр — активация, снаряжение — надеть.
        // Возвращает true, если предмет ушёл из основной ячейки (выбор можно сбросить).
        public bool UseInventoryItem(int mainSlot, bool rightClick)
        {
            if (Inventory == null || mainSlot < 0 || mainSlot >= Inventory.SlotCount) return false; // Защита.
            ItemStack s = Inventory.Slots[mainSlot]; if (s == null) return false; // Пусто.
            if (s.Id == "crystal") return TryRefuelFromCrystal(); // Кристалл → заправка баллона.
            if (s.Id == "rad_filter") return TryUseFilterDirect(); // Фильтр → прямое использование.
            int equip = EquipmentRules.SlotForItem(s.Id); // Снаряжение?
            if (equip >= 0) return TryEquipFromInventory(mainSlot, equip); // Надеть в соответствующий слот.
            if (rightClick && UI != null) UI.Toast("Этот предмет нельзя использовать или надеть"); // Остальное не используется.
            return false; // Предмет остался в ячейке.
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
                _drivePitch = Mathf.Clamp(_drivePitch + GameSettings.MouseLookPitchDelta(md.y), -28f, 35f); // Наклон ограничен, настройка InvertMouse общая.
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
            if (Mode == PlayerMode.Driving) // За рулём тело заменяют руки на руле.
            {
                if (_body.gameObject.activeSelf) _body.gameObject.SetActive(false); // Прячем тело.
                return; // Готово.
            }
            if (!_body.gameObject.activeSelf) _body.gameObject.SetActive(true); // В пешем режиме и салоне тело видно.
            Vector3 up = Mode == PlayerMode.OnFoot ? Up : Van.transform.up; // Нормаль опоры.
            Vector3 flat = LunarMath.Tangent(_lookForward, up); // Горизонтальное направление взгляда.
            if (flat.sqrMagnitude < 0.001f) flat = LunarMath.Tangent(Van != null ? Van.transform.forward : Vector3.forward, up); // Защита от вырождения.
            _body.SetFirstPerson(true); // Голова скрыта, чтобы камера не оказалась внутри шлема.
            _body.SetEquipment(_helmetOn, Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Jacket, "jacket"), Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Pants, "pants"),
                Inventory != null && Inventory.HasEquipped((int)EquipmentSlot.Shoes, "shoes"), BackpackEquipped); // Визуал надетой экипировки (куртка/штаны/обувь/рюкзак).
            Vector3 bodyForward = flat.normalized; // Куда смотрит игрок.
            _body.transform.position = transform.position - bodyForward * (isHelmetAnimating ? 0.20f : 0.40f); // v0.36: на время анимации шлема тело на 0.20 м позади камеры (грудь за камерой, обе руки видны у визора); обычно 0.40 м.
            _body.transform.rotation = Quaternion.LookRotation(bodyForward, up); // Корпус развёрнут туда же, куда смотрит игрок.
            // v0.22: Animator Blend Tree (VelocityX/VelocityZ), спринт, прыжок/приземление и процедурный fallback.
            float vx = 0f, vz = 0f, animSpeed; bool animGrounded = true, animSprint = false; // Параметры анимации.
            if (Mode == PlayerMode.OnFoot) // Пешком — скорость в локальных осях персонажа (вперёд/назад/стрейфы).
            {
                animSpeed = _velocity.magnitude; animGrounded = _grounded; animSprint = IsSprinting; // Скорость/опора/бег.
                if (animSpeed > 0.01f) // Есть движение.
                {
                    float fwdSpeed = Vector3.Dot(_velocity, LunarMath.Tangent(_lookForward, Up).normalized); // Вперёд/назад.
                    Vector3 fwdDir = LunarMath.Tangent(_lookForward, Up).normalized; Vector3 rightDir = Vector3.Cross(Up, fwdDir).normalized; // Оси персонажа.
                    float mag = animSpeed <= 4.05f ? animSpeed / 4f : 1f + (animSpeed - 4f) / 1.6f; // Нормировка: ходьба 4 м/с → 1, бег 5.6 м/с → 2.
                    Vector3 vdir = _velocity.normalized; // Направление.
                    vx = Vector3.Dot(vdir, rightDir) * mag; vz = Vector3.Dot(vdir, fwdDir) * mag; // X — стрейфы, Z — вперёд/назад.
                }
            }
            else // В салоне (или за рулём — тело скрыто): ходьба по салону.
            {
                animSpeed = _vanMoveSpeed; vx = 0f; vz = Mathf.Clamp(_vanMoveSpeed / 2.2f, 0f, 1f); // Вперёд по салону.
                animGrounded = true; animSprint = false; // Опора/без бега.
            }
            _body.AnimateLocomotion(vx, vz, animSpeed, animGrounded, animSprint, _jumpAnimPending, _landAnimPending, dt); // Animator/fallback.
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

        // Вызывается HealthSystem при падении HP до 0: запускает респаун (один раз).
        public void OnHealthDepleted(DamageCause cause)
        {
            if (_respawning) return; // Уже идёт смерть/респаун.
            StartCoroutine(RespawnRoutine(cause)); // Затемнение, возрождение на чекпоинте/у фургона, проявление.
        }

        // Возрождение после гибели: затемнение, 50 HP, полный баллон, скафандр надет; точка — последний активированный чекпоинт,
        // а если его нет — рядом с броневиком (запасной вариант — стартовая точка).
        IEnumerator RespawnRoutine(DamageCause cause)
        {
            if (_helmetRoutine != null) { StopCoroutine(_helmetRoutine); _helmetRoutine = null; } // v0.36: прерываем анимацию шлема при гибели.
            isHelmetAnimating = false; // Сбрасываем флаг занятости.
            if (_body != null) _body.StopHelmetMotion(); // Слой шлема выключен.
            if (HandItems != null) HandItems.RestoreAfterHelmet(); // Возвращаем временно скрытый предмет.
            _respawning = true; // Блокируем ввод.
            LastDeathCause = cause; // Причина гибели.
            string deathText = cause == DamageCause.Radiation ? "Вы погибли от радиации…" : (cause == DamageCause.Vacuum ? "Скафандр разгерметизирован…" : "Вы потеряли сознание от нехватки кислорода…"); // Текст по причине.
            if (UI != null) UI.Toast(deathText, 4f); // Сообщение о гибели.
            yield return UI.FadeTo(1f, 0.9f); // Плавно затемняем экран.
            yield return new WaitForSecondsRealtime(0.8f); // Небольшая пауза.
            _hp = 50f; _oxygen = 100f; _filterHost = 0; _filterCharge = 0f; _warnedOxygenLow = false; _warnedOxygenEmpty = false; // 50 HP, полный баллон, фильтр сброшен.
            EnsureSuitOn(); // Надеваем шлем/куртку/штаны/обувь/рюкзак из рюкзака.
            _helmetOn = HelmetEquipped; // Шлем надет, если он в слоте.
            Mode = PlayerMode.OnFoot; // Возрождаемся пешком.
            if (Van != null) { Van.SetDrivingView(false); Van.InputEnabled = false; Van.SetParked(true); } // Фургон остаётся на стоянке.
            _velocity = Vector3.zero; _verticalSpeed = 0f; _vanMoveSpeed = 0f; _pitch = 0f; _grounded = true; // Гасим скорости.
            Vector3 pos = _spawnPos, fwd = _spawnFwd; // Точка и направление взгляда (запасной вариант — старт).
            bool atCheckpoint = World != null && World.TryGetCheckpointRespawn(out pos, out fwd); // Последний активированный чекпоинт.
            if (!atCheckpoint && Van != null) // Нет чекпоинта — возрождаемся рядом с броневиком справа.
            {
                Vector3 right = LunarMath.Tangent(Van.transform.right, Vector3.up).normalized; // Вправо от фургона.
                Vector3 wp = Van.transform.position + right * 2.8f; // Точка рядом с фургоном.
                float wy = World != null && World.Planet != null ? World.Planet.SurfaceHeight(wp.x, wp.z) : wp.y; // Высота рельефа.
                pos = new Vector3(wp.x, wy + 0.08f, wp.z); fwd = LunarMath.Tangent(Van.transform.forward, Vector3.up).normalized; atCheckpoint = false; // Данные для спавна.
            }
            else if (!atCheckpoint) { pos = _spawnPos; fwd = _spawnFwd; } // Запасной вариант — стартовая точка.
            transform.position = pos; // Ставим игрока.
            _lookForward = fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward; // Взгляд вдоль дороги/от фургона.
            _camera.enabled = true; _listener.enabled = true; // Камера игрока.
            if (World != null && World.Planet != null) { World.Planet.Refresh(transform.position); UpdateCameraTransform(); } // Чанки вокруг новой точки и камера.
            if (Health != null) Health.NotifyRespawn(); // Сброс радиации/удушья/эффектов (счётчик смертей сохраняется).
            _helmetOn = HelmetEquipped || _helmetOn; // Шлем снова надет.
            yield return UI.FadeTo(0f, 1.0f); // Плавно проявляем экран.
            _respawning = false; // Разрешаем ввод.
            UI.Toast(atCheckpoint ? "Возрождение на последнем чекпоинте. HP 50, баллон заправлен." : "Возрождение рядом с фургоном. HP 50, баллон заправлен.", 4f); // Пояснение.
        }

        // ——— v0.22: сетевой снимок параметров Animator (VelocityX/Z, Sprint, IsGrounded, Jump/Land) и предмета в руках ———
        int _netLastJump = -1, _netLastLand = -1, _netLastHelmetAnim = -1; // Последние полученные счётчики прыжков/приземлений/анимации шлема.

        public PlayerNetworkState CaptureNetworkState()
        {
            return new PlayerNetworkState // Снимок для хоста/клиентов (аналог NetworkAnimator + NetworkVariable предмета).
            {
                position = transform.position, rotation = transform.rotation, // Позиция/поворот.
                velocityX = _body != null ? _body.LastVelocityX : 0f, velocityZ = _body != null ? _body.LastVelocityZ : 0f, // Оси Blend Tree.
                sprint = IsSprinting, isGrounded = _grounded, // Спринт/опора.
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
            if (_body != null) _body.AnimateLocomotion(s.velocityX, s.velocityZ, Mathf.Max(Mathf.Abs(s.velocityX), Mathf.Abs(s.velocityZ)) * 4f, s.isGrounded, s.sprint, jump, land, Time.deltaTime); // Animator.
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
