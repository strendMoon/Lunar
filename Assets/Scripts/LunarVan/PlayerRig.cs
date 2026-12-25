using System.Collections; // IEnumerator для возрождения и затемнения.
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
        const float VanEyeHeight = 1.55f; // Высота глаз внутри фургона (просторный салон).
        const float WalkSpeed = 4.0f; // Ходьба, м/с.
        const float SprintSpeed = 5.6f; // Бег, м/с.
        const float Gravity = 2.45f; // Гравитация Луны для персонажа.
        const float JumpSpeed = 3.4f; // Импульс прыжка (подъём ~2,3 м).
        const float LookSensitivity = 0.115f; // Чувствительность мыши.

        Camera _camera; // Камера игрока.
        AudioListener _listener; // Слушатель звука (всегда на камере игрока).
        Vector3 _lookForward = Vector3.forward; // Горизонтальное направление взгляда (в касательной плоскости).
        float _pitch; // Наклон головы вверх/вниз.
        Vector3 _velocity; // Сглаженная горизонтальная скорость (мировая).
        float _verticalSpeed; // Вертикальная скорость (вдоль нормали).
        bool _grounded; // Стоим ли на земле.
        Vector3 _vanLocal; // Локальная позиция ног внутри фургона.
        float _hp = 100f; // Здоровье.
        bool _helmetOn = true; // Надет ли шлем.
        bool _respawning; // Идёт ли возрождение (ввод заблокирован).
        float _scanCooldown; // Остаток перезарядки сканера.
        Vector3 _spawnPos, _spawnUp, _spawnFwd; // Точка старта (для аварийного возврата).

        const float VanFloor = 0.76f; // Высота пола салона в локальных координатах фургона.
        const float VanHalfWidth = 1.02f; // Половина доступной ширины салона для ходьбы.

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
            p._camera = cam; // Запоминаем.
            p._listener = camGo.AddComponent<AudioListener>(); // Слушатель звука.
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
            _pitch = 0f; _velocity = Vector3.zero; _verticalSpeed = 0f; // Сбрасываем скорости.
            _hp = 100f; _helmetOn = true; _respawning = false; // Полное здоровье, шлем надет.
            _grounded = true; // Считаем, что стоим на земле; первый кадр притянет к поверхности.
            if (Physics.Raycast(pos + up * 2f, -up, out RaycastHit snapHit, 4f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) transform.position = snapHit.point + snapHit.normal * 0.03f; // Сразу ставим ноги на реальный меш рельефа.
            if (Van != null) { Van.SetDrivingView(false); Van.InputEnabled = false; } // Выключаем вид из кабины.
            _camera.enabled = true; _listener.enabled = true; // Включаем камеру игрока.
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; // Курсор снова захвачен.
            UpdateCameraTransform(); // Ставим камеру.
        }

        // Возвращает нормаль планеты в текущей точке.
        Vector3 Up => LunarMath.Up(transform.position, World.Planet.Center);

        // Маска препятствий для капсульного движения: земля, фургон, декор.
        int MoveMask => (1 << Layers.Terrain) | (1 << Layers.Van) | (1 << Layers.Prop); // Всё, что может быть препятствием.
        int ObstacleMask => (1 << Layers.Van) | (1 << Layers.Prop); // Только твёрдые объекты (рельеф обрабатываем отдельно).

        // Главный цикл: модалки, ввод, перемещение, здоровье, подсказки.
        void Update()
        {
            if (World == null || World.Planet == null || _respawning) return; // Мир ещё не готов или игрок без сознания.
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

            // 5. Логика по режиму.
            if (Mode == PlayerMode.OnFoot) UpdateOnFoot(dt); // Пешком.
            else if (Mode == PlayerMode.InVan) UpdateInVan(dt); // В салоне.
            else UpdateDriving(dt); // За рулём.

            UpdateHealthAndStatus(dt); // Здоровье, урон/реген, статус HUD.
        }

        // Проверяет, была ли нажата клавиша в этом кадре (безопасно для null).
        static bool KeyPressed(UnityEngine.InputSystem.Controls.KeyControl key)
        {
            return key != null && key.wasPressedThisFrame; // Новый Input System: wasPressedThisFrame.
        }

        // Обрабатывает клавиши 1–5: выбор быстрого слота.
        void HandleQuickSlots()
        {
            if (Keyboard.current == null) return; // Нет клавиатуры.
            var keys = new[] { Keyboard.current.digit1Key, Keyboard.current.digit2Key, Keyboard.current.digit3Key, Keyboard.current.digit4Key, Keyboard.current.digit5Key }; // Пять клавиш.
            for (int i = 0; i < keys.Length; i++) // По слотам.
            {
                if (keys[i] != null && keys[i].wasPressedThisFrame) // Нажата цифра.
                {
                    Inventory.SelectedQuick = i; // Выбираем слот.
                    UI.RefreshHotbar(); // Обновляем HUD.
                    ItemStack s = Inventory.Quick[i]; // Что в слоте.
                    UI.Toast(s != null ? $"Выбран слот {i + 1}: {s.DisplayName}" : $"Слот {i + 1} пуст"); // Сообщение.
                }
            }
        }

        // --- Режим «пешком» ---
        void UpdateOnFoot(float dt)
        {
            Vector3 up = Up; // Нормаль планеты.
            float sens = GameSettings.MouseSensitivity; // Чувствительность из настроек.
            bool invert = GameSettings.InvertMouse; // Инверсия оси Y из настроек.
            // Мышь: вращаем направление взгляда вокруг нормали и меняем наклон.
            Vector2 md = Mouse.current != null ? Mouse.current.delta.ReadValue() : Vector2.zero; // Дельта мыши.
            _lookForward = Quaternion.AngleAxis(md.x * sens, up) * _lookForward; // Поворот влево-вправо.
            _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // Держим в касательной плоскости.
            _pitch = Mathf.Clamp(_pitch - (invert ? -1f : 1f) * md.y * sens, -85f, 85f); // Наклон (вверх-вниз), ограничен.
            // Горизонтальное движение.
            Vector2 mv = ReadMove(); // WASD (с учётом переназначения).
            Vector3 fwd = LunarMath.Tangent(_camera.transform.forward, up).normalized; // Куда смотрим (по горизонтали).
            Vector3 right = Vector3.Cross(up, fwd).normalized; // Вправо.
            Vector3 wish = fwd * mv.y + right * mv.x; // Желаемое направление.
            if (wish.sqrMagnitude > 1f) wish.Normalize(); // Диагональ не быстрее.
            float speed = GameSettings.Held(GameAction.Sprint) ? SprintSpeed : WalkSpeed; // Бег по назначенной клавише.
            Vector3 targetVel = wish * speed; // Целевая скорость.
            _velocity = LunarMath.Damp(_velocity, targetVel, _grounded ? 12f : 3f, dt); // На земле резче, в воздухе плавнее.
            _velocity = LunarMath.Tangent(_velocity, up); // Скорость всегда в касательной плоскости.
            Vector3 p = transform.position; // Текущая позиция (ноги).
            Vector3 oldP = p; // Запоминаем для отката, если впереди слишком крутой склон.
            // Шаг по горизонтали: сталкиваемся только с фургоном и декором, рельеф обрабатываем «прилипанием» к земле ниже.
            MoveCapsule(ref p, _velocity * dt, up, ObstacleMask); // Не даём пройти сквозь фургон/камни.
            // Прыжок.
            if (_grounded && GameSettings.Pressed(GameAction.Jump)) // Клавиша прыжка на земле.
            {
                _verticalSpeed = JumpSpeed; // Импульс вверх.
                _grounded = false; // Теперь в воздухе.
                p += up * 0.05f; // Чуть отрываемся от поверхности, чтобы луч не «прилип» сразу.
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
                }
            }
            transform.position = p; // Применяем итоговую позицию.
            UpdateCameraTransform(); // Ставим камеру (направление взгляда уже обновлено мышью выше).
            // Взаимодействия: сначала фургон, потом мир.
            if (HandleOnFootVan()) { UI.ShowPrompt(CurrentPrompt); } // Если рядом фургон — его подсказка.
            else // Иначе — объекты мира.
            {
                string prompt = World.FootPrompt(transform.position); // Подсказка мира.
                CurrentPrompt = prompt; // Запоминаем.
                UI.ShowPrompt(prompt); // Показываем.
                if (GameSettings.Pressed(GameAction.Interact)) World.FootInteract(transform.position, this); // Взаимодействие.
            }
            // Сканер: ЛКМ, если выбран слот со сканером.
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame && Inventory.SelectedQuickItem() != null && Inventory.SelectedQuickItem().Id == "scanner") // Выбран сканер и нажата ЛКМ.
            {
                if (_scanCooldown <= 0f) { World.FireScanner(transform.position); _scanCooldown = 5f; } // Импульс раз в 5 секунд.
                else UI.Toast($"Сканер перезаряжается: {_scanCooldown:0.0} с"); // Ещё не готов.
            }
            // Шлем: на открытом воздухе его можно только надеть (если снят), снять — нельзя.
            if (GameSettings.Pressed(GameAction.Helmet)) // Клавиша шлема.
            {
                if (!_helmetOn) { _helmetOn = true; UI.Toast("Шлем надет. Дышим спокойно."); } // Надеть можно везде.
                else UI.Toast("Снять шлем можно только в салоне фургона при закрытой боковой двери"); // Снять снаружи нельзя.
            }
            // Аварийный возврат к фургону (Backspace, фиксированная клавиша).
            if (Keyboard.current != null && Keyboard.current.backspaceKey.wasPressedThisFrame)
            {
                if (Van != null) // Если фургон есть.
                {
                    Vector3 d = (Van.transform.position - World.Planet.Center).normalized; // Нормаль под фургоном.
                    Vector3 p2 = World.Planet.WorldPointFromWorld(Van.transform.position + Van.transform.right * 2.6f); // Точка справа от фургона.
                    transform.position = p2 + d * 0.08f; _verticalSpeed = 0f; _velocity = Vector3.zero; _grounded = true; // Ставим рядом и прижимаем к земле.
                    if (TrySnapToGround(transform.position, d, 1.5f, out Vector3 rp, out _)) transform.position = rp; // Прилипаем к рельефу.
                    UI.Toast("Аварийный возврат к фургону"); // Сообщение.
                }
            }
        }

        // Текущая подсказка (нужна, чтобы OnFoot не потерял её между кадрами).
        string CurrentPrompt = "";

        // Проверяет близость к боковой двери фургона; возвращает true, если игрок рядом с дверью.
        bool TryGetVanDoor(out float localX, out float localZ)
        {
            Vector3 lp = Van.transform.InverseTransformPoint(transform.position); // Мировая позиция игрока → локальные координаты фургона.
            localX = lp.x; localZ = lp.z; // Запоминаем X и Z.
            return lp.x > 0.8f && lp.x < 4.1f && lp.z > -0.35f && lp.z < 2.05f && Mathf.Abs(lp.y) < 4.5f; // Игрок снаружи у правого борта, около двери.
        }

        // Взаимодействие с фургоном снаружи: открыть дверь, войти, закрыть дверь.
        bool HandleOnFootVan()
        {
            if (Van == null) return false; // Фургона нет.
            if (!TryGetVanDoor(out _, out _)) return false; // Не у двери.
            bool ePressed = GameSettings.Pressed(GameAction.Interact); // Клавиша взаимодействия.
            bool gPressed = GameSettings.Pressed(GameAction.Door); // Клавиша двери.
            if (Van.SideDoorClosed) // Дверь закрыта.
            {
                CurrentPrompt = "E — открыть боковую дверь фургона"; // Подсказка.
                if (ePressed) Van.TrySetSideDoor(false); // Открываем.
            }
            else // Дверь открыта.
            {
                CurrentPrompt = "E — войти в фургон · G — закрыть дверь"; // Подсказка.
                if (gPressed) Van.TrySetSideDoor(true); // Закрыть.
                if (ePressed) EnterVan(); // Войти.
            }
            return true; // Мы обработали подсказку.
        }

        // Войти в фургон (режим InVan, пешком по салону).
        void EnterVan()
        {
            if (Van == null || Van.SideDoorClosed) return; // Нельзя войти через закрытую дверь.
            Mode = PlayerMode.InVan; // Режим «в салоне».
            Van.InputEnabled = false; Van.SetDrivingView(false); // Не за рулём.
            _vanLocal = new Vector3(0.82f, VanFloor, 0.95f); // Встаём у входа в просторный салон.
            Vector3 up = Van.PlanetUp; // Нормаль фургона.
            _lookForward = LunarMath.Tangent(Van.transform.forward, up).normalized; // Смотрим вперёд.
            _pitch = 0f; _velocity = Vector3.zero; _verticalSpeed = 0f; // Сбрасываем скорости.
            _camera.enabled = true; _listener.enabled = true; // Камера игрока.
            UI.Toast("Вы в салоне. E у водительского сиденья — сесть за руль. G у двери — закрыть/открыть."); // Подсказка.
        }

        // Перемещение и взаимодействие внутри салона.
        void UpdateInVan(float dt)
        {
            Vector3 up = Van.transform.up; // «Верх» салона — верх фургона.
            Vector2 md = Mouse.current != null ? Mouse.current.delta.ReadValue() : Vector2.zero; // Мышь.
            _lookForward = Quaternion.AngleAxis(md.x * GameSettings.MouseSensitivity, up) * _lookForward; // Поворот взгляда.
            _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // В плоскости салона.
            _pitch = Mathf.Clamp(_pitch - (GameSettings.InvertMouse ? -1f : 1f) * md.y * GameSettings.MouseSensitivity, -80f, 80f); // Наклон с учётом инверсии.
            Vector2 mv = ReadMove(); // WASD.
            Vector3 fwd = LunarMath.Tangent(Van.transform.forward, up).normalized; // Вперёд фургона (для движения).
            Vector3 right = Van.transform.right; // Вправо.
            Vector3 wish = fwd * mv.y + right * mv.x; // Направление шага.
            if (wish.sqrMagnitude > 1f) wish.Normalize(); // Нормализуем диагональ.
            Vector3 localMove = Van.transform.InverseTransformDirection(wish) * (2.2f * dt); // Локальное перемещение (2,2 м/с).
            _vanLocal += new Vector3(localMove.x, 0f, localMove.z); // Двигаемся только по полу.
            _vanLocal.x = Mathf.Clamp(_vanLocal.x, -VanHalfWidth, VanHalfWidth); // Не выходим за борта.
            _vanLocal.z = Mathf.Clamp(_vanLocal.z, -2.05f, 1.92f); // Не упираемся в панель/заднюю стенку.
            _vanLocal.y = VanFloor; // Ноги на полу.
            transform.position = Van.transform.TransformPoint(_vanLocal); // Ставим корень игрока в салоне.
            UpdateCameraTransform(); // Камера = корень + 0.9 м вверх (см. UpdateCameraTransform).
            // Клавиши в салоне.
            if (GameSettings.Pressed(GameAction.Radio)) Van.CycleRadio(); // Радио.
            if (GameSettings.Pressed(GameAction.Helmet)) ToggleHelmetInVan(); // Шлем (снять — только при закрытой двери).
            // Взаимодействие у двери: клавиша двери — закрыть/открыть, клавиша взаимодействия — открыть или выйти.
            bool nearDoor = _vanLocal.x > 0.45f && _vanLocal.z > 0.0f && _vanLocal.z < 1.8f; // Игрок в зоне боковой двери.
            bool nearDriver = _vanLocal.x < -0.18f && _vanLocal.z > 1.0f && _vanLocal.z < 2.05f; // Игрок у водительского сиденья.
            if (nearDoor && GameSettings.Pressed(GameAction.Door)) Van.TrySetSideDoor(!Van.SideDoorClosed); // Переключить дверь.
            if (nearDriver) // У водительского сиденья.
            {
                UI.ShowPrompt($"{GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact))} — сесть за руль"); // Подсказка.
                if (GameSettings.Pressed(GameAction.Interact)) EnterDriving(); // Садимся.
            }
            else if (nearDoor) // У двери.
            {
                if (Van.SideDoorClosed) // Дверь закрыта.
                {
                    UI.ShowPrompt($"{GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact))} — открыть боковую дверь"); // Подсказка.
                    if (GameSettings.Pressed(GameAction.Interact)) Van.TrySetSideDoor(false); // Открыть.
                }
                else // Дверь открыта.
                {
                    UI.ShowPrompt($"{GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Interact))} — выйти из фургона · {GameSettings.KeyLabel(GameSettings.KeyFor(GameAction.Door))} — закрыть дверь"); // Подсказка.
                    if (GameSettings.Pressed(GameAction.Interact)) ExitVan(); // Выйти.
                }
            }
            else UI.ShowPrompt("WASD — ходить по салону · дверь и шлем — по назначенным клавишам · Q — радио"); // Общая подсказка.
        }

        // Снять или надеть шлем внутри фургона. Снять можно только при закрытой боковой двери.
        void ToggleHelmetInVan()
        {
            if (_helmetOn) // Шлем надет — хотим снять.
            {
                if (!Van.SideDoorClosed) { UI.Toast("Закройте боковую дверь, чтобы снять шлем"); return; } // Нельзя при открытой двери.
                _helmetOn = false; // Снимаем.
                UI.Toast("Шлем снят. В салоне с закрытой дверью безопасно; не открывайте дверь и не выходите без шлема."); // Предупреждение.
            }
            else // Шлем снят — надеваем.
            {
                _helmetOn = true; // Надеваем.
                UI.Toast("Шлем надет."); // Сообщение.
            }
        }

        // Сесть за руль (режим Driving).
        void EnterDriving()
        {
            Mode = PlayerMode.Driving; // Режим «за рулём».
            Van.SetDrivingView(true); // Включаем камеру из кабины и зеркала.
            Van.InputEnabled = true; // Разрешаем управление.
            _camera.enabled = false; // Камера игрока выключается (остаётся слушатель).
            _listener.enabled = true; // Слушатель оставляем, чтобы радио было слышно.
            UI.Toast("За рулём. W/S — газ и тормоз, A/D — руль, Q — радио, M — карта у финальной площадки, E — выйти на остановке."); // Подсказка.
        }

        // Выйти из-за руля обратно в салон.
        void ExitDriving()
        {
            Mode = PlayerMode.InVan; // Снова в салоне.
            Van.SetDrivingView(false); // Выключаем вид из кабины.
            Van.InputEnabled = false; // Управление фургоном недоступно.
            _camera.enabled = true; // Включаем камеру игрока.
            _vanLocal = new Vector3(-0.15f, VanFloor, 1.1f); // Встаём рядом с водительским сиденьем.
            Vector3 up = Van.transform.up; // Верх фургона.
            _lookForward = LunarMath.Tangent(Van.transform.forward, up).normalized; // Смотрим вперёд.
            _pitch = 0f; // Горизонт.
            UpdateCameraTransform(); // Обновляем камеру.
        }

        // Режим водителя: камера уже в фургоне, здесь — только клавиши выхода/карты/радио и подсказки.
        void UpdateDriving(float dt)
        {
            transform.position = Van.transform.TransformPoint(new Vector3(-0.65f, VanFloor, 1.5f)); // Держим корень игрока в кабине (для звука и триггеров).
            _lookForward = LunarMath.Tangent(Van.transform.forward, Van.PlanetUp).normalized; // Взгляд вперёд по фургону.
            if (GameSettings.Pressed(GameAction.Radio)) Van.CycleRadio(); // Радио.
            if (GameSettings.Pressed(GameAction.Helmet)) ToggleHelmetInVan(); // Шлем (можно и за рулём, если дверь закрыта).
            if (GameSettings.Pressed(GameAction.Map)) World.TryOpenMap(this); // Орбитальная карта у финальной площадки.
            // Выйти из-за руля можно в любой момент, даже на ходу: игрок просто перемещается в салон.
            if (GameSettings.Pressed(GameAction.Interact)) ExitDriving(); // Выход из-за руля в салон.
            // Подсказка: если игрок не открыл карту, показываем статус у финальной площадки или общую.
            if (!UI.MapOpen && !UI.InventoryOpen) UI.ShowPrompt(World.DrivingPrompt(this)); // Текст формирует мир.
        }

        // Выйти из фургона наружу (только при открытой двери).
        void ExitVan()
        {
            if (Van.SideDoorClosed) return; // Через закрытую дверь нельзя.
            Mode = PlayerMode.OnFoot; // Пешком.
            Van.SetDrivingView(false); Van.InputEnabled = false; // Выключаем салонные режимы.
            Vector3 dir = (Van.transform.position - World.Planet.Center).normalized; // Нормаль под фургоном.
            Vector3 outside = Van.transform.TransformPoint(new Vector3(2.25f, 0f, 0.9f)); // Точка справа от двери большого фургона.
            transform.position = World.Planet.WorldPointFromWorld(outside) + dir * 0.08f; // Ставим ноги на грунт.
            _lookForward = LunarMath.Tangent(Van.transform.forward, dir).normalized; // Смотрим вперёд по ходу фургона.
            _pitch = 0f; _velocity = Vector3.zero; _verticalSpeed = 0f; _grounded = true; // Сбрасываем скорости.
            _camera.enabled = true; _listener.enabled = true; // Камера игрока.
            UpdateCameraTransform(); // Применяем позицию камеры.
        }

        // Чтение WASD: возвращает x = вправо-влево, y = вперёд-назад.
        Vector2 ReadMove()
        {
            if (Keyboard.current == null) return Vector2.zero; // Нет клавиатуры.
            float x = (GameSettings.Held(GameAction.Right) ? 1f : 0f) - (GameSettings.Held(GameAction.Left) ? 1f : 0f); // Вправо − влево.
            float y = (GameSettings.Held(GameAction.Forward) ? 1f : 0f) - (GameSettings.Held(GameAction.Back) ? 1f : 0f); // Вперёд − назад.
            return new Vector2(x, y); // Вектор ввода.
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
            if (!Physics.Raycast(origin, -up, out RaycastHit hit, rayLen, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) return false; // Земли нет — возвращаем false.
            float heightAbove = Vector3.Dot(pos - hit.point, up); // Насколько ноги выше точки земли (минус — если ниже).
            if (heightAbove > maxDist + 0.15f) return false; // Земля слишком далеко внизу — не притягиваем.
            if (heightAbove < -1.5f) return false; // Слишком глубоко под землёй — не телепортируем (защита от ложных срабатываний).
            snapped = hit.point + hit.normal * 0.03f; // Ставим ноги на меш с небольшим зазором.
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
            Vector3 up = ps.up.sqrMagnitude > 0.01f ? ps.up.normalized : (ps.position - World.Planet.Center).normalized; // Нормаль.
            Vector3 look = LunarMath.Tangent(ps.lookForward, up); // Горизонтальный взгляд.
            if (look.sqrMagnitude < 0.001f) look = LunarMath.Tangent(Vector3.forward, up); // Если вырожден — вперёд.
            look.Normalize(); // Нормируем.
            if (ps.mode == (int)PlayerMode.Driving && van != null) // Сохранены за рулём.
            {
                Mode = PlayerMode.Driving; // Режим вождения.
                van.SetDrivingView(true); van.InputEnabled = true; // Камера кабины и ввод.
                _camera.enabled = false; _listener.enabled = true; // Камера игрока выключена, слушатель работает.
                transform.position = van.transform.TransformPoint(new Vector3(-0.65f, VanFloor, 1.5f)); // Корень в кабине.
                _lookForward = look; // Взгляд.
            }
            else if (ps.mode == (int)PlayerMode.InVan && van != null) // Сохранены в салоне.
            {
                Mode = PlayerMode.InVan; // Режим салона.
                van.SetDrivingView(false); van.InputEnabled = false; // Без вида из кабины.
                _camera.enabled = true; _listener.enabled = true; // Камера игрока.
                Vector3 lp = van.transform.InverseTransformPoint(ps.position); // Локальная позиция из сохранения.
                lp.x = Mathf.Clamp(lp.x, -VanHalfWidth, VanHalfWidth); lp.z = Mathf.Clamp(lp.z, -2.05f, 1.92f); lp.y = VanFloor; // Ограничиваем салоном.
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
                if (Physics.Raycast(ps.position + up * 2f, -up, out RaycastHit hit, 4f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) transform.position = hit.point + hit.normal * 0.03f; // Прилипаем к рельефу.
                _camera.enabled = true; _listener.enabled = true; // Камера игрока.
                UpdateCameraTransform(); // Камера.
            }
        }

        // Ставит камеру относительно корня игрока: снаружи выше, в салоне — ниже (потолок фургона).
        void UpdateCameraTransform()
        {
            Vector3 up = Mode == PlayerMode.OnFoot ? Up : Van.transform.up; // Нормаль: планета или фургон.
            _lookForward = LunarMath.Tangent(_lookForward, up).normalized; // Держим направление в касательной плоскости.
            if (_lookForward.sqrMagnitude < 0.001f) _lookForward = LunarMath.Tangent(Van != null ? Van.transform.forward : Vector3.forward, up).normalized; // Если выродилось — берём вперёд фургона.
            float eye = Mode == PlayerMode.OnFoot ? EyeHeight : VanEyeHeight; // Высота глаз.
            _camera.transform.position = transform.position + up * eye; // Позиция камеры.
            _camera.transform.rotation = Quaternion.LookRotation(_lookForward, up) * Quaternion.Euler(-_pitch, 0f, 0f); // Ориентация: взгляд + наклон.
        }

        // Здоровье, урон от вакуума, реген в безопасной зоне и строка статуса.
        void UpdateHealthAndStatus(float dt)
        {
            if (UI == null || World == null || World.Planet == null) return; // Не готово.
            bool inVan = Mode == PlayerMode.InVan || Mode == PlayerMode.Driving; // Внутри фургона?
            bool doorClosed = Van != null && Van.SideDoorClosed; // Закрыта ли боковая дверь.
            bool sealedInside = inVan && doorClosed; // Герметичная безопасная зона.
            bool exposed = !_helmetOn && !sealedInside; // Нет шлема и мы не в герметичном салоне → вакуум.
            if (exposed) _hp -= 2f * dt; // Урон 2 HP/сек.
            else if (sealedInside && _hp < 100f) _hp = Mathf.Min(100f, _hp + 2f * dt); // В безопасной зоне +2 HP/сек.
            _hp = Mathf.Clamp(_hp, 0f, 100f); // HP всегда в [0..100].
            UI.SetStatus(_hp, _helmetOn, inVan, doorClosed); // Обновляем строку статуса.
            if (_hp <= 0f && !_respawning) StartCoroutine(RespawnRoutine()); // Если здоровье кончилось — возрождение.
        }

        // Возрождение: затемнение, перенос в фургон, 50 HP, шлем надет, затемнение убирается.
        IEnumerator RespawnRoutine()
        {
            _respawning = true; // Блокируем ввод.
            UI.Toast("Вы потеряли сознание…"); // Сообщение.
            yield return UI.FadeTo(1f, 0.9f); // Плавно затемняем экран.
            yield return new WaitForSecondsRealtime(0.8f); // Небольшая пауза.
            _hp = 50f; _helmetOn = true; // 50 HP и шлем надет.
            if (Van != null) // Если фургон есть — приходим в себя в салоне.
            {
                Mode = PlayerMode.InVan; // Режим салона.
                Van.SetDrivingView(false); Van.InputEnabled = false; // Не за рулём.
                _vanLocal = new Vector3(0.5f, VanFloor, 0.6f); // Около двери, но внутри.
                _lookForward = LunarMath.Tangent(Van.transform.forward, Van.transform.up).normalized; // Смотрим вперёд.
                _pitch = 0f; // Горизонт.
                _camera.enabled = true; _listener.enabled = true; // Камера игрока.
                transform.position = Van.transform.TransformPoint(_vanLocal); // Корень в салоне.
                UpdateCameraTransform(); // Камера.
            }
            else // Если фургона почему-то нет — на точку старта.
            {
                Mode = PlayerMode.OnFoot; // Пешком.
                transform.position = _spawnPos; // Стартовая точка.
                _lookForward = _spawnFwd; // Стартовый взгляд.
                _camera.enabled = true; // Камера.
            }
            yield return UI.FadeTo(0f, 1.0f); // Плавно проявляем экран.
            _respawning = false; // Разрешаем ввод.
            UI.Toast("Вы пришли в себя в фургоне. HP 50. В салоне с закрытой дверью здоровье восстанавливается."); // Пояснение.
        }
    }
}
