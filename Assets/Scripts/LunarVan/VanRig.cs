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
    public class VanRig : MonoBehaviour
    {
        // --- Публичные ссылки/состояние ---
        public WorldBootstrap World; // Мир.
        public bool InputEnabled; // Разрешён ввод вождения.
        public bool LaunchLocked; // Блокировка на время взлёта.
        public bool SideDoorClosed { get; private set; } = true; // Закрыта ли сдвижная дверь (авто-логика).
        public bool FuelLoaded; // Заправлен ли орбитальный модуль.
        public bool OrbitalModuleInstalled = true; // Модуль установлен (в прототипе сразу).
        public float SpeedMps => _rb != null ? _rb.linearVelocity.magnitude : 0f; // Скорость.
        public Camera CockpitCamera => _cockpitCamera; // Камера водителя.
        public Vector3 PlanetUp => LunarMath.Up(transform.position, World.Planet.Center); // Нормаль планеты.

        // --- Физика ---
        Rigidbody _rb; // Твёрдое тело.
        readonly Transform[] _wheels = new Transform[4]; // Визуальные колёса.
        readonly Vector3[] _mounts = { new Vector3(-1.08f, 0.92f, 2.70f), new Vector3(1.08f, 0.92f, 2.70f), new Vector3(-1.08f, 0.92f, -2.55f), new Vector3(1.08f, 0.92f, -2.55f) }; // Точки подвески большого RV.
        readonly bool[] _grounded = new bool[4]; // Касание земли.
        readonly float[] _spin = new float[4]; // Угол вращения колёс.
        float _throttle, _steer, _handbrake; // Ввод.
        float _steerSmooth; // Сглаженный угол передних колёс.
        float _resetHold; // Удержание R.
        const float WheelRadius = 0.58f; // Радиус колеса.
        const float SuspensionRest = 1.22f; // Максимальная длина луча подвески.
        const float SpringStiffness = 11000f; // Жёсткость пружины.
        const float SpringDamper = 3600f; // Демпфер (гасит колебания).
        const float DriveForce = 28000f; // Суммарная тяга (делится на 4 колеса; уверенный разгон тяжёлого RV).
        const float LateralGrip = 9000f; // Боковое сцепление.
        const float AlignTorque = 160000f; // Выравнивание по нормали.
        const float AlignDamping = 22000f; // Гашение наклона.
        const float Downforce = 4500f; // Прижимная сила.
        const float MaxSpeed = 18f; // Максимальная скорость.
        const float MaxReverse = 6f; // Задний ход.
        const float Gravity = 2.45f; // Гравитация Луны.

        // --- Дверь, ступени, камера, зеркала ---
        Transform _sideDoor; // Сдвижная дверь.
        Transform _stairsRoot; // Отдельный корень ступеней (не под Rigidbody, чтобы коллайдеры были статичными).
        readonly System.Collections.Generic.List<Collider> _stepColliders = new System.Collections.Generic.List<Collider>(); // Коллайдеры ступеней (включаются только когда ступени выдвинуты).
        float _stepsExtend; // 0 — ступени убраны под фургон, 1 — выдвинуты.
        bool _stepCollidersOn; // Включены ли сейчас коллайдеры ступеней.
        bool _manualDoorOpen; // Дверь открыта кнопкой изнутри (тогда ступени выезжают и снаружи никто не нужен).
        float _manualAwayTimer; // Таймер авто-закрытия двери, открытой изнутри, если игрок отошёл.
        bool _parked; // Фургон припаркован (физика заморожена, чтобы не уезжал сам).
        float _doorOpen; // 0 закрыта, 1 открыта.
        float _doorHold; // Таймер авто-закрытия.
        Transform _steeringWheel; // Пивот руля (вращается вокруг локальной Z).
        Camera _cockpitCamera; // Камера водителя.
        Camera[] _mirrorCameras = new Camera[3]; // Камеры зеркал.
        RenderTexture[] _mirrorTextures = new RenderTexture[3]; // Текстуры зеркал.
        bool _drivingViewActive; // Активен ли вид из кабины.
        public bool DrivingViewActive => _drivingViewActive; // Публичное чтение.

        // --- Радио ---
        AudioSource _radioSource; // Источник.
        readonly AudioClip[] _radioClips = new AudioClip[2]; // Тишина FM, Волна 666.
        int _radioStation; // 0 выкл, 1/2 станции.

        // Создаёт фургон: визуал, физику, ступени, зеркала, радио.
        public static VanRig Create(Transform parent, WorldBootstrap world, Vector3 worldPos, Vector3 up, Vector3 forward)
        {
            GameObject root = new GameObject("LunarRV"); // Корневой объект.
            root.transform.SetParent(parent, false); // В Actors.
            root.transform.position = worldPos; // Позиция.
            root.transform.rotation = Quaternion.LookRotation(forward, up); // Ориентация по нормали.
            root.layer = Layers.Van; // Слой.
            VanRig van = root.AddComponent<VanRig>(); // Логика.
            van.World = world; // Мир.
            van.BuildVisuals(); // Кузов и салон.
            van.BuildPhysics(); // Rigidbody + коллайдер.
            van.BuildStairs(); // Ступени (отдельный объект, слой Step).
            van.BuildMirrors(); // Зеркала.
            van.BuildRadio(); // Радио.
            van.SyncStairs(); // Ступени на место.
            van.SetParked(true); // Сразу паркуем: без водителя фургон стоит как вкопанный.
            return van; // Готово.
        }

        // Строит большой жилой фургон из примитивов.
        void BuildVisuals()
        {
            Transform visual = RuntimeKit.Child("Visual", transform, Vector3.zero); // Контейнер визуала.
            Material body = RuntimeKit.Lit("RvBody", new Color(0.89f, 0.84f, 0.74f), 0.05f, 0.3f); // Тёплый кремовый кузов (как у кемпера).
            Material orange = RuntimeKit.Lit("RvOrange", new Color(0.82f, 0.36f, 0.15f), 0.05f, 0.3f); // Оранжево-красная полоса.
            Material rust = RuntimeKit.Lit("RvRust", new Color(0.52f, 0.22f, 0.12f), 0.05f, 0.25f); // Тонкая тёмная полоса.
            Material dark = RuntimeKit.Lit("RvDark", new Color(0.09f, 0.10f, 0.12f), 0.25f, 0.25f); // Пластик/резина.
            Material metal = RuntimeKit.Lit("RvMetal", new Color(0.55f, 0.58f, 0.61f), 0.65f, 0.4f); // Металл.
            Material interior = RuntimeKit.Lit("RvInterior", new Color(0.31f, 0.25f, 0.19f), 0.0f, 0.22f); // Дерево/тёмный интерьер.
            Material seatMat = RuntimeKit.Lit("RvSeat", new Color(0.30f, 0.38f, 0.29f), 0.0f, 0.2f); // Зелёные сиденья (походный вайб).
            Material glass = RuntimeKit.Lit("RvGlass", new Color(0.05f, 0.10f, 0.16f), 0.2f, 0.8f); // Тёмное «стекло» декора.
            Material lightMat = RuntimeKit.Lit("RvHeadlight", new Color(1f, 0.86f, 0.55f), 0f, 0.3f, new Color(1.6f, 1.25f, 0.7f)); // Фары.
            Material tailMat = RuntimeKit.Lit("RvTail", new Color(0.8f, 0.12f, 0.08f), 0f, 0.3f, new Color(0.9f, 0.06f, 0.03f)); // Задние фонари.
            Material deck = RuntimeKit.Lit("RvDeck", new Color(0.20f, 0.17f, 0.14f), 0.1f, 0.2f); // Пол.
            Material cream2 = RuntimeKit.Lit("RvCream2", new Color(0.78f, 0.72f, 0.60f), 0.05f, 0.3f); // Второй оттенок.

            // --- Пол, крыша, борта: ширина ~2,7 м, длина ~8,2 м, высота салона ~2,3 м ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Floor", visual, new Vector3(0f, 0.90f, -0.35f), new Vector3(2.56f, 0.10f, 7.5f), deck, Layers.Van, false); // Пол (верх на 0.95).
            RuntimeKit.Primitive(PrimitiveType.Cube, "Roof", visual, new Vector3(0f, 3.31f, -0.25f), new Vector3(2.72f, 0.12f, 7.7f), body, Layers.Van, false); // Крыша (низ ~3.25).
            RuntimeKit.Primitive(PrimitiveType.Cube, "LeftLower", visual, new Vector3(-1.33f, 1.40f, -0.25f), new Vector3(0.09f, 0.90f, 7.6f), body, Layers.Van, false); // Левый борт ниже окон.
            // Правый борт ниже окон разбит на две части: между ними — реальный дверной проём (z 0.17…1.83), ничто не перекрывает вход.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightLowerFront", visual, new Vector3(1.33f, 1.40f, 2.69f), new Vector3(0.09f, 0.90f, 1.72f), body, Layers.Van, false); // Правый борт впереди двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightLowerRear", visual, new Vector3(1.33f, 1.40f, -1.94f), new Vector3(0.09f, 0.90f, 4.22f), body, Layers.Van, false); // Правый борт позади двери.
            // Две цветные полосы по бортам (как у кемпера).
            RuntimeKit.Primitive(PrimitiveType.Cube, "StripeOrangeL", visual, new Vector3(-1.385f, 1.40f, -0.25f), new Vector3(0.025f, 0.26f, 7.5f), orange, Layers.Van, false); // Оранжевая слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "StripeOrangeRFront", visual, new Vector3(1.385f, 1.40f, 2.69f), new Vector3(0.025f, 0.26f, 1.72f), orange, Layers.Van, false); // Оранжевая справа впереди двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "StripeOrangeRRear", visual, new Vector3(1.385f, 1.40f, -1.94f), new Vector3(0.025f, 0.26f, 4.22f), orange, Layers.Van, false); // Оранжевая справа позади двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "StripeRustL", visual, new Vector3(-1.385f, 1.67f, -0.25f), new Vector3(0.025f, 0.08f, 7.5f), rust, Layers.Van, false); // Тонкая тёмная слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "StripeRustRFront", visual, new Vector3(1.385f, 1.67f, 2.69f), new Vector3(0.025f, 0.08f, 1.72f), rust, Layers.Van, false); // Тонкая тёмная справа впереди двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "StripeRustRRear", visual, new Vector3(1.385f, 1.67f, -1.94f), new Vector3(0.025f, 0.08f, 4.22f), rust, Layers.Van, false); // Тонкая тёмная справа позади двери.
            // Верхние балки крыши и стойки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LeftRoofRail", visual, new Vector3(-1.33f, 3.12f, -0.25f), new Vector3(0.09f, 0.16f, 7.6f), body, Layers.Van, false); // Левая балка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightRoofRail", visual, new Vector3(1.33f, 3.12f, -0.25f), new Vector3(0.09f, 0.16f, 7.6f), body, Layers.Van, false); // Правая балка (над дверью тоже).
            float py = 2.52f, ph = 1.36f; // Центр и высота стоек (от 1.84 до 3.20).
            foreach (float side in new[] { -1.33f, 1.33f }) // Стойки слева и справа.
            {
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarA", visual, new Vector3(side, py, 3.52f), new Vector3(0.09f, ph, 0.16f), body, Layers.Van, false); // Передняя.
                if (side < 0f) // Слева — три промежуточные/задние.
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarB_L", visual, new Vector3(side, py, 1.50f), new Vector3(0.09f, ph, 0.12f), body, Layers.Van, false);
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarC_L", visual, new Vector3(side, py, -1.25f), new Vector3(0.09f, ph, 0.12f), body, Layers.Van, false);
                }
                else // Справа — стойки по краям дверного проёма (z=1.76 и z=0.24) и задняя.
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarDoorFront", visual, new Vector3(side, py, 1.88f), new Vector3(0.09f, ph, 0.10f), body, Layers.Van, false);
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarDoorRear", visual, new Vector3(side, py, 0.12f), new Vector3(0.09f, ph, 0.10f), body, Layers.Van, false);
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarC_R", visual, new Vector3(side, py, -1.25f), new Vector3(0.09f, ph, 0.12f), body, Layers.Van, false);
                }
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarD", visual, new Vector3(side, py, -3.97f), new Vector3(0.09f, ph, 0.16f), body, Layers.Van, false); // Задняя угловая.
            }
            // --- Задняя стенка с окном, фонарями и лестницей ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearTop", visual, new Vector3(0f, 2.98f, -4.02f), new Vector3(2.6f, 0.42f, 0.09f), body, Layers.Van, false); // Верх.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearBottom", visual, new Vector3(0f, 1.4f, -4.02f), new Vector3(2.6f, 0.9f, 0.09f), body, Layers.Van, false); // Низ.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearGlass", visual, new Vector3(0f, 2.32f, -4.03f), new Vector3(2.25f, 0.92f, 0.04f), glass, Layers.Van, false); // Заднее стекло.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearPanel", visual, new Vector3(0f, 1.95f, -4.03f), new Vector3(2.35f, 0.28f, 0.035f), rust, Layers.Van, false); // Полоса на задней двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailL", visual, new Vector3(-1.06f, 1.3f, -4.08f), new Vector3(0.24f, 0.26f, 0.035f), tailMat, Layers.Van, false); // Левый фонарь.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailR", visual, new Vector3(1.06f, 1.3f, -4.08f), new Vector3(0.24f, 0.26f, 0.035f), tailMat, Layers.Van, false); // Правый фонарь.
            // Задняя лестница (декоративная).
            RuntimeKit.Primitive(PrimitiveType.Cube, "LadderRailL", visual, new Vector3(0.92f, 2.2f, -4.12f), new Vector3(0.05f, 2.3f, 0.05f), metal, Layers.Van, false); // Левая направляющая.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LadderRailR", visual, new Vector3(1.22f, 2.2f, -4.12f), new Vector3(0.05f, 2.3f, 0.05f), metal, Layers.Van, false); // Правая.
            for (int i = 0; i < 7; i++) RuntimeKit.Primitive(PrimitiveType.Cube, "LadderRung" + i, visual, new Vector3(1.07f, 1.25f + i * 0.3f, -4.13f), new Vector3(0.32f, 0.04f, 0.04f), metal, Layers.Van, false); // Перекладины.

            // --- Капот и передняя часть ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Hood", visual, new Vector3(0f, 1.45f, 3.92f), new Vector3(2.55f, 0.9f, 0.85f), body, Layers.Van, false); // Большой капот.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HoodTop", visual, new Vector3(0f, 1.92f, 3.8f), new Vector3(2.5f, 0.06f, 0.5f), cream2, Layers.Van, false); // Накладка капота.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrontPanel", visual, new Vector3(0f, 2.0f, 3.52f), new Vector3(2.5f, 0.32f, 0.13f), body, Layers.Van, false); // Панель под лобовым.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperFront", visual, new Vector3(0f, 0.88f, 4.38f), new Vector3(2.72f, 0.22f, 0.2f), dark, Layers.Van, false); // Передний бампер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperRear", visual, new Vector3(0f, 0.88f, -4.14f), new Vector3(2.72f, 0.2f, 0.18f), dark, Layers.Van, false); // Задний бампер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Grille", visual, new Vector3(0f, 1.5f, 4.36f), new Vector3(1.0f, 0.28f, 0.05f), dark, Layers.Van, false); // Решётка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GrilleBar", visual, new Vector3(0f, 1.5f, 4.39f), new Vector3(0.9f, 0.05f, 0.03f), metal, Layers.Van, false); // Хромированная вставка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HeadlightL", visual, new Vector3(-0.96f, 1.5f, 4.36f), new Vector3(0.28f, 0.24f, 0.055f), lightMat, Layers.Van, false); // Левая фара.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HeadlightR", visual, new Vector3(0.96f, 1.5f, 4.36f), new Vector3(0.28f, 0.24f, 0.055f), lightMat, Layers.Van, false); // Правая фара.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WiperL", visual, new Vector3(-0.62f, 2.19f, 3.44f), new Vector3(0.7f, 0.03f, 0.03f), dark, Layers.Van, false, 0.25f, new Vector3(0f, 0f, 10f)); // Дворник.
            // Оранжевые габариты на крыше кабины.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MarkerL", visual, new Vector3(-0.95f, 3.2f, 3.62f), new Vector3(0.14f, 0.08f, 0.06f), lightMat, Layers.Van, false); // Левый.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MarkerR", visual, new Vector3(0.95f, 3.2f, 3.62f), new Vector3(0.14f, 0.08f, 0.06f), lightMat, Layers.Van, false); // Правый.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MarkerC", visual, new Vector3(0f, 3.2f, 3.62f), new Vector3(0.14f, 0.08f, 0.06f), lightMat, Layers.Van, false); // Центральный.

            // --- Приборная панель (низкая, чтобы водитель высоко видел дорогу) ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Dashboard", visual, new Vector3(0f, 2.02f, 3.08f), new Vector3(2.5f, 0.3f, 0.58f), interior, Layers.Van, false); // Панель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashTop", visual, new Vector3(0f, 2.19f, 3.0f), new Vector3(2.56f, 0.07f, 0.72f), dark, Layers.Van, false); // Верхняя накладка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RadioBox", visual, new Vector3(0.42f, 2.04f, 2.78f), new Vector3(0.36f, 0.16f, 0.08f), dark, Layers.Van, false); // Радио.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RadioDisplay", visual, new Vector3(0.42f, 2.045f, 2.73f), new Vector3(0.22f, 0.06f, 0.012f), lightMat, Layers.Van, false); // Дисплей.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GloveBox", visual, new Vector3(-0.95f, 2.0f, 2.76f), new Vector3(0.55f, 0.2f, 0.06f), interior, Layers.Van, false); // Бардачок.

            // --- Сиденья и жилая часть ---
            BuildSeat(visual, "DriverSeat", new Vector3(-0.68f, 1.28f, 2.05f), seatMat, interior); // Водитель.
            BuildSeat(visual, "PassengerSeat", new Vector3(0.68f, 1.28f, 2.05f), seatMat, interior); // Передний пассажир.
            BuildSeat(visual, "RearSeatLeft", new Vector3(-0.62f, 1.28f, -0.45f), seatMat, interior); // Заднее левое.
            BuildSeat(visual, "RearSeatRight", new Vector3(0.62f, 1.28f, -0.45f), seatMat, interior); // Заднее правое.
            // Столик между задними сиденьями и кухней (жилой отсек).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "TableLeg", visual, new Vector3(0f, 1.24f, -1.65f), new Vector3(0.16f, 0.30f, 0.16f), metal, Layers.Van, false); // Ножка стола.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TableTop", visual, new Vector3(0f, 1.56f, -1.65f), new Vector3(1.35f, 0.07f, 0.85f), cream2, Layers.Van, false); // Столешница.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TableStripe", visual, new Vector3(0f, 1.60f, -1.65f), new Vector3(1.2f, 0.012f, 0.72f), orange, Layers.Van, false); // Оранжевая вставка.
            // Кухня/верстак слева сзади и грузовой ящик справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Kitchen", visual, new Vector3(-0.68f, 1.55f, -3.15f), new Vector3(1.08f, 1.2f, 0.85f), interior, Layers.Van, false); // Тумба кухни.
            RuntimeKit.Primitive(PrimitiveType.Cube, "KitchenTop", visual, new Vector3(-0.68f, 2.17f, -3.15f), new Vector3(1.16f, 0.08f, 0.92f), bodyOrangeTop(), Layers.Van, false); // Столешница кухни.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Sink", visual, new Vector3(-0.85f, 2.215f, -3.12f), new Vector3(0.46f, 0.025f, 0.38f), metal, Layers.Van, false); // Раковина.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Stove", visual, new Vector3(-0.32f, 2.215f, -3.20f), new Vector3(0.36f, 0.025f, 0.32f), dark, Layers.Van, false); // Плитка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoCrate", visual, new Vector3(0.68f, 1.55f, -3.15f), new Vector3(0.95f, 1.2f, 0.85f), body, Layers.Van, false); // Шкаф-ящик.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoLid", visual, new Vector3(0.68f, 2.17f, -3.15f), new Vector3(1.02f, 0.07f, 0.92f), orange, Layers.Van, false); // Крышка/столешница.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoHandle", visual, new Vector3(0.68f, 1.55f, -2.71f), new Vector3(0.24f, 0.06f, 0.04f), metal, Layers.Van, false); // Ручка.
            // Верхние шкафчики вдоль левого борта (жилой вайб).
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinet", visual, new Vector3(-1.12f, 2.96f, -2.1f), new Vector3(0.36f, 0.42f, 2.4f), interior, Layers.Van, false); // Шкафчики.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinetDoor1", visual, new Vector3(-0.93f, 2.96f, -1.55f), new Vector3(0.025f, 0.34f, 0.5f), cream2, Layers.Van, false); // Дверца.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinetDoor2", visual, new Vector3(-0.93f, 2.96f, -2.6f), new Vector3(0.025f, 0.34f, 0.5f), cream2, Layers.Van, false); // Дверца.
            // Коврик у входа и порожек.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Threshold", visual, new Vector3(1.29f, 0.97f, 1.0f), new Vector3(0.22f, 0.04f, 1.5f), metal, Layers.Van, false); // Металлический порожек.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorMat", visual, new Vector3(0.98f, 0.96f, 1.0f), new Vector3(0.5f, 0.015f, 1.2f), rust, Layers.Van, false); // Коврик.

            // --- Рулевое колесо: пивот с идентичным поворотом, чтобы знак вращения был однозначным ---
            // Простое круглое рулевое колесо, как в обычной машине: гладкий тор-обод + три спицы + круглая ступица.
            // Наклоняем плоскость руля к водителю (верх чуть дальше от глаз), внутри наклонного узла пивот вращается вокруг локальной Z.
            Transform wheelTilt = RuntimeKit.Child("SteeringTilt", visual, new Vector3(-0.68f, 2.30f, 2.52f), Quaternion.Euler(-20f, 0f, 0f)); // Наклон рулевой колонки.
            Transform wheelPivot = RuntimeKit.Child("SteeringWheel", wheelTilt, Vector3.zero); // Пивот вращения руля (ось Z).
            const float wr = 0.23f; // Радиус обода (диаметр 46 см).
            GameObject rimGo = RuntimeKit.MeshObject("Rim", wheelPivot, BuildTorusMesh(wr, 0.028f, 36, 10), dark, Layers.Van, false); // Гладкий круглый обод.
            Renderer rimR = rimGo.GetComponent<Renderer>(); if (rimR != null) rimR.shadowCastingMode = ShadowCastingMode.On; // Тень от руля.
            for (int k = 0; k < 3; k++) // Три спицы.
            {
                float a = Mathf.PI * 0.5f + k * Mathf.PI * 2f / 3f; // Углы спиц (одна вверх, две вниз-вбок).
                Vector3 pos = new Vector3(Mathf.Cos(a) * wr * 0.5f, Mathf.Sin(a) * wr * 0.5f, 0f); // Середина спицы.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Spoke" + k, wheelPivot, pos, new Vector3(wr * 0.92f, 0.035f, 0.035f), metal, Layers.Van, false, 0.3f, new Vector3(0f, 0f, a * Mathf.Rad2Deg)); // Спица от ступицы к ободу.
            }
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Hub", wheelPivot, new Vector3(0f, 0f, 0.01f), new Vector3(0.14f, 0.05f, 0.14f), orange, Layers.Van, false, 0.3f, new Vector3(90f, 0f, 0f)); // Круглая ступица (ось вдоль Z).
            // Перчатки и рукава — дети руля, поэтому поворачиваются вместе с ним.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GloveL", wheelPivot, new Vector3(-0.18f, 0.14f, 0.035f), new Vector3(0.10f, 0.13f, 0.085f), body, Layers.Van, false); // Левая перчатка на ободе.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GloveR", wheelPivot, new Vector3(0.18f, 0.14f, 0.035f), new Vector3(0.10f, 0.13f, 0.085f), body, Layers.Van, false); // Правая перчатка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SleeveL", wheelPivot, new Vector3(-0.25f, -0.06f, -0.02f), new Vector3(0.10f, 0.42f, 0.09f), orange, Layers.Van, false, 0.3f, new Vector3(0f, 0f, -18f)); // Левый рукав вниз.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SleeveR", wheelPivot, new Vector3(0.25f, -0.06f, -0.02f), new Vector3(0.10f, 0.42f, 0.09f), orange, Layers.Van, false, 0.3f, new Vector3(0f, 0f, 18f)); // Правый рукав.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SteeringColumn", visual, new Vector3(-0.68f, 2.23f, 2.88f), new Vector3(0.10f, 0.10f, 0.66f), dark, Layers.Van, false, 0.25f, new Vector3(-20f, 0f, 0f)); // Колонка от панели к рулю.
            _steeringWheel = wheelPivot; // Запоминаем пивот.

            // --- Боковая сдвижная дверь (авто-открытие при подходе/выходе) ---
            Transform door = RuntimeKit.Child("SideDoor", visual, new Vector3(1.345f, 2.03f, 1.0f)); // Центр дверного проёма.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorLower", door, new Vector3(0f, -0.72f, 0f), new Vector3(0.08f, 0.60f, 1.66f), body, Layers.Van, false); // Нижняя часть.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorStripeO", door, new Vector3(0.05f, -0.63f, 0f), new Vector3(0.02f, 0.26f, 1.6f), orange, Layers.Van, false); // Оранжевая полоса.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorGlass", door, new Vector3(0f, 0.10f, 0f), new Vector3(0.05f, 0.92f, 1.32f), glass, Layers.Van, false); // Большое окно.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorTop", door, new Vector3(0f, 0.93f, 0f), new Vector3(0.08f, 0.24f, 1.66f), body, Layers.Van, false); // Верх.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorHandle", door, new Vector3(0.075f, -0.22f, -0.58f), new Vector3(0.05f, 0.07f, 0.26f), dark, Layers.Van, false); // Ручка.
            _sideDoor = door; // Запоминаем.

            // --- Зеркала: салонное и боковые ---
            // Верхняя балка лобового стекла: к ней крепится салонное зеркало (раньше оно висело в воздухе).
            RuntimeKit.Primitive(PrimitiveType.Cube, "WindshieldHeader", visual, new Vector3(0f, 3.14f, 3.53f), new Vector3(2.66f, 0.14f, 0.14f), body, Layers.Van, false); // Балка между передними стойками.
            // Салонное зеркало: корпус + ножка, реально примыкающая к балке.
            MirrorHousing(visual, "InteriorMirrorHousing", new Vector3(0f, 2.99f, 3.40f), new Vector3(0.48f, 0.14f, 0.05f)); // Салонное.
            RuntimeKit.Primitive(PrimitiveType.Cube, "InteriorMirrorBracket", visual, new Vector3(0f, 3.07f, 3.42f), new Vector3(0.06f, 0.16f, 0.06f), dark, Layers.Van, false); // Ножка от корпуса к балке.
            // Боковые зеркала на кронштейнах, закреплённых на передних стойках кузова.
            MirrorHousing(visual, "MirrorLeftHousing", new Vector3(-1.72f, 2.52f, 3.45f), new Vector3(0.32f, 0.22f, 0.06f)); // Левое.
            MirrorHousing(visual, "MirrorRightHousing", new Vector3(1.72f, 2.52f, 3.45f), new Vector3(0.32f, 0.22f, 0.06f)); // Правое.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorArmL", visual, new Vector3(-1.53f, 2.52f, 3.45f), new Vector3(0.36f, 0.05f, 0.06f), dark, Layers.Van, false); // Кронштейн левого к стойке.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorArmR", visual, new Vector3(1.53f, 2.52f, 3.45f), new Vector3(0.36f, 0.05f, 0.06f), dark, Layers.Van, false); // Кронштейн правого.

            // --- Крыша: багажник, ящик, маркиза, орбитальный модуль ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofRackL", visual, new Vector3(-1.05f, 3.46f, -0.1f), new Vector3(0.07f, 0.07f, 5.8f), dark, Layers.Van, false); // Левая направляющая.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofRackR", visual, new Vector3(1.05f, 3.46f, -0.1f), new Vector3(0.07f, 0.07f, 5.8f), dark, Layers.Van, false); // Правая.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofCrate", visual, new Vector3(-0.45f, 3.62f, 1.1f), new Vector3(1.0f, 0.32f, 1.3f), cream2, Layers.Van, false); // Дорожный ящик на крыше.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofCrateLid", visual, new Vector3(-0.45f, 3.80f, 1.1f), new Vector3(1.06f, 0.05f, 1.36f), dark, Layers.Van, false); // Крышка ящика.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Awning", visual, new Vector3(1.52f, 3.12f, -0.9f), new Vector3(0.16f, 0.16f, 4.6f), orange, Layers.Van, false); // Скатанная маркиза над дверью.
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrbitalTank", visual, new Vector3(0f, 3.62f, -2.45f), new Vector3(1.7f, 0.28f, 1.4f), orange, Layers.Van, false); // Бак орбитального модуля.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "NozzleL", visual, new Vector3(-0.72f, 3.5f, -3.5f), new Vector3(0.46f, 0.3f, 0.46f), metal, Layers.Van, false, 0.3f, new Vector3(90f, 0f, 0f)); // Левое сопло.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "NozzleR", visual, new Vector3(0.72f, 3.5f, -3.5f), new Vector3(0.46f, 0.3f, 0.46f), metal, Layers.Van, false, 0.3f, new Vector3(90f, 0f, 0f)); // Правое сопло.

            // --- Камера водителя: высоко, над приборной панелью, дорога хорошо видна ---
            GameObject camGo = new GameObject("CockpitCamera"); // Камера.
            camGo.transform.SetParent(transform, false); // Дочерняя.
            camGo.transform.localPosition = new Vector3(-0.68f, 2.72f, 2.12f); // Голова водителя (ближе к рулю).
            camGo.transform.localRotation = Quaternion.Euler(7f, 0f, 0f); // Лёгкий взгляд вниз на приборы.
            _cockpitCamera = camGo.AddComponent<Camera>(); // Камера.
            _cockpitCamera.fieldOfView = 78f; // Обзор.
            _cockpitCamera.nearClipPlane = 0.05f; // Ближняя плоскость.
            _cockpitCamera.farClipPlane = 16000f; // Дальняя.
            _cockpitCamera.depth = 2; // Поверх основной при переключении.
            _cockpitCamera.enabled = false; // Только за рулём.

            // --- Колёса ---
            for (int i = 0; i < 4; i++) // Четыре колеса.
            {
                Transform pivot = RuntimeKit.Child($"Wheel{i}", transform, _mounts[i] - new Vector3(0f, 0.45f, 0f)); // Пивот (позицию ставит LateUpdate).
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Tire", pivot, Vector3.zero, new Vector3(WheelRadius * 2f, 0.12f, WheelRadius * 2f), dark, Layers.Van, false, 0.15f, new Vector3(0f, 0f, 90f)); // Шина.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Hub", pivot, Vector3.zero, new Vector3(WheelRadius * 1.08f, 0.125f, WheelRadius * 1.08f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 0f, 90f)); // Ступица.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HubCap", pivot, new Vector3(0f, 0f, 0f), new Vector3(0.25f, WheelRadius * 1.2f, 0.25f), orange, Layers.Van, false); // Оранжевая накладка.
                _wheels[i] = pivot; // Запоминаем.
            }
            RuntimeKit.SetLayer(transform.gameObject, Layers.Van); // Всё на слой фургона.
            _cockpitCamera.gameObject.layer = 0; // Камере слой не важен.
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

        // Материал столешницы кухни (оранжево-коричневый).
        static Material bodyOrangeTop()
        {
            return RuntimeKit.Lit("RvCounterTop", new Color(0.66f, 0.44f, 0.26f), 0.1f, 0.3f); // Тёплое дерево.
        }

        // Сиденье: подушка, спинка, основание.
        void BuildSeat(Transform parent, string name, Vector3 basePos, Material seatMat, Material frameMat)
        {
            Transform seat = RuntimeKit.Child(name, parent, basePos); // Контейнер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Base", seat, Vector3.zero, new Vector3(0.70f, 0.24f, 0.68f), seatMat, Layers.Van, false); // Подушка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Back", seat, new Vector3(0f, 0.48f, -0.31f), new Vector3(0.70f, 0.80f, 0.18f), seatMat, Layers.Van, false, 0.2f, new Vector3(-8f, 0f, 0f)); // Спинка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Frame", seat, new Vector3(0f, -0.23f, 0f), new Vector3(0.56f, 0.28f, 0.56f), frameMat, Layers.Van, false); // Основание.
        }

        // Корпус зеркала.
        void MirrorHousing(Transform parent, string name, Vector3 pos, Vector3 size)
        {
            RuntimeKit.Primitive(PrimitiveType.Cube, name, parent, pos, size, RuntimeKit.Lit("RvMirrorHousing", new Color(0.08f, 0.09f, 0.11f), 0.2f, 0.3f), Layers.Van, false); // Тёмный корпус.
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
            // Левая часть кузова (от левого борта до внутренней границы двери): x -1.36…0.58.
            BoxCollider left = gameObject.AddComponent<BoxCollider>(); // Основной объём.
            left.center = new Vector3(-0.39f, 1.94f, 0.10f); left.size = new Vector3(1.94f, 2.50f, 8.45f); // Центр и размер.
            // Правый борт впереди двери: z 1.88…4.325.
            BoxCollider front = gameObject.AddComponent<BoxCollider>(); // Передняя правая часть.
            front.center = new Vector3(0.97f, 1.94f, 3.1025f); front.size = new Vector3(0.78f, 2.50f, 2.445f); // Центр и размер.
            // Правый борт позади двери: z -4.125…0.12.
            BoxCollider rear = gameObject.AddComponent<BoxCollider>(); // Задняя правая часть.
            rear.center = new Vector3(0.97f, 1.94f, -2.0025f); rear.size = new Vector3(0.78f, 2.50f, 4.245f); // Центр и размер.
            // Нижний порог под дверью (до уровня пола 0.92): сквозь него не проваливаемся.
            BoxCollider sill = gameObject.AddComponent<BoxCollider>(); // Порог.
            sill.center = new Vector3(0.97f, 0.805f, 1.00f); sill.size = new Vector3(0.78f, 0.23f, 1.76f); // Центр и размер.
            // Верхняя перемычка над дверью (выше 2.85 — игрок ростом 1.8 м проходит свободно).
            BoxCollider header = gameObject.AddComponent<BoxCollider>(); // Перемычка.
            header.center = new Vector3(0.97f, 3.02f, 1.00f); header.size = new Vector3(0.78f, 0.34f, 1.76f); // Центр и размер.
            gameObject.layer = Layers.Van; // Слой.
        }

        // Простая выдвижная лестница сбоку у двери (как у кемпера): тонкие ступени-пластины на лёгком каркасе.
        // Вся лестница — отдельный объект VanStairs (не ребёнок Rigidbody), слой Step; выезжает сдвигом по X вместе с дверью.
        void BuildStairs()
        {
            _stairsRoot = RuntimeKit.Empty("VanStairs", transform.parent).transform; // Отдельный корень в Actors.
            _stepColliders.Clear(); // Список коллайдеров ступеней.
            Material stepMat = RuntimeKit.Lit("RvStepAlu", new Color(0.50f, 0.53f, 0.56f), 0.6f, 0.35f); // Светлый алюминий.
            Material gripMat = RuntimeKit.Lit("RvStepGrip", new Color(0.10f, 0.11f, 0.13f), 0.2f, 0.3f); // Тёмные противоскользящие полосы.
            Material noseMat = RuntimeKit.Lit("RvStepNose", new Color(0.95f, 0.55f, 0.18f), 0.1f, 0.3f, new Color(0.45f, 0.22f, 0.05f)); // Оранжевая кромка.
            const float stepZ = 1.0f; // Центр ступеней по Z — напротив двери.
            // Площадка-порожек на уровне пола (верх 0.95) и три ступени с равным шагом ~0,27 м до грунта (грунт в локальных координатах ~ -0.13).
            AddStep("Landing", 1.46f, 0.95f, 0.34f, 1.30f, 0.05f, stepZ, stepMat, gripMat, noseMat); // Площадка у двери.
            AddStep("Step1", 1.80f, 0.68f, 0.32f, 1.26f, 0.045f, stepZ, stepMat, gripMat, noseMat); // Верхняя ступень.
            AddStep("Step2", 2.14f, 0.41f, 0.32f, 1.22f, 0.045f, stepZ, stepMat, gripMat, noseMat); // Средняя ступень.
            AddStep("Step3", 2.48f, 0.14f, 0.32f, 1.18f, 0.045f, stepZ, stepMat, gripMat, noseMat); // Нижняя ступень.
            // Две тонкие наклонные направляющие по бокам лестницы (декор, без коллайдеров).
            for (int side = 0; side < 2; side++) // Левая и правая направляющие.
            {
                float z = side == 0 ? stepZ - 0.56f : stepZ + 0.56f; // По краям ступеней.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Rail" + side, _stairsRoot, new Vector3(1.97f, 0.50f, z), new Vector3(1.46f, 0.05f, 0.05f), stepMat, Layers.Step, false, 0.4f, new Vector3(0f, 0f, -32f)); // Наклонная направляющая.
                RuntimeKit.Primitive(PrimitiveType.Cube, "RailTop" + side, _stairsRoot, new Vector3(1.40f, 0.86f, z), new Vector3(0.10f, 0.16f, 0.05f), stepMat, Layers.Step, false); // Крепление к кузову.
            }
        }

        // Одна ступень: тонкая металлическая пластина с тёмными полосами и оранжевой кромкой; коллайдер — только сама пластина.
        void AddStep(string name, float x, float topY, float widthX, float widthZ, float thickness, float z, Material stepMat, Material gripMat, Material noseMat)
        {
            GameObject plate = RuntimeKit.Primitive(PrimitiveType.Cube, name, _stairsRoot, new Vector3(x, topY - thickness * 0.5f, z), new Vector3(widthX, thickness, widthZ), stepMat, Layers.Step, true); // Пластина с коллайдером.
            Collider col = plate.GetComponent<Collider>(); // Коллайдер пластины.
            if (col != null) { col.enabled = false; _stepColliders.Add(col); } // Прячем коллайдер, пока лестница убрана.
            for (int i = -1; i <= 1; i++) // Три противоскользящие полосы вдоль Z.
                RuntimeKit.Primitive(PrimitiveType.Cube, name + "_Grip" + (i + 1), _stairsRoot, new Vector3(x + i * 0.075f, topY + 0.008f, z), new Vector3(0.028f, 0.012f, widthZ * 0.84f), gripMat, Layers.Step, false); // Полоса.
            RuntimeKit.Primitive(PrimitiveType.Cube, name + "_Nose", _stairsRoot, new Vector3(x + widthX * 0.5f - 0.025f, topY + 0.008f, z), new Vector3(0.05f, 0.016f, widthZ), noseMat, Layers.Step, false); // Оранжевая кромка с внешней стороны.
        }

        // Синхронизирует ступени с фургоном и плавно выдвигает/убирает их: 0 — убраны под кузов, 1 — выдвинуты.
        void SyncStairs()
        {
            if (_stairsRoot == null) return; // Нет ступеней.
            float slide = 1.48f * (1f - _stepsExtend); // На сколько метров ступени убраны внутрь (в сторону кузова).
            _stairsRoot.SetPositionAndRotation(transform.TransformPoint(new Vector3(-slide, 0f, 0f)), transform.rotation); // Позиция с учётом выдвижения.
            bool on = _stepsExtend > 0.82f; // Коллайдеры включаем только у полностью выдвинутой лестницы.
            if (on != _stepCollidersOn) // Состояние изменилось?
            {
                _stepCollidersOn = on; // Запоминаем.
                for (int i = 0; i < _stepColliders.Count; i++) if (_stepColliders[i] != null) _stepColliders[i].enabled = on; // Вкл/выкл коллайдеры.
            }
        }

        // --- Дверь и ступени: снаружи открываются сами при подходе; изнутри — только по кнопке E; закрываются автоматически, ступени едут вместе с дверью ---
        void UpdateAutoDoor(float dt)
        {
            bool exteriorApproach = false; // Игрок снаружи подходит к ступеням.
            bool inside = false; // Игрок в салоне.
            if (!LaunchLocked && World != null && World.Player != null) // Не на взлёте и игрок есть.
            {
                PlayerRig pl = World.Player; // Игрок.
                Vector3 lp = transform.InverseTransformPoint(pl.transform.position); // Локальная позиция относительно фургона.
                bool inDoorZ = lp.z > 0.05f && lp.z < 1.95f; // Напротив дверного проёма.
                if (pl.Mode == PlayerMode.OnFoot) // Снаружи.
                    exteriorApproach = inDoorZ && lp.x > 1.05f && lp.x < 5.4f && lp.y > -0.8f && lp.y < 2.8f; // Подходит к ступеням/двери.
                else if (pl.Mode == PlayerMode.InVan) // В салоне.
                    inside = true; // Запоминаем.
            }
            // Снаружи дверь открывается автоматически; из салона — только если её открыли кнопкой (_manualDoorOpen).
            bool wantOpen = exteriorApproach || (inside && _manualDoorOpen);
            if (wantOpen) // Нужно открыть.
            {
                _doorHold = 0f; // Сбрасываем таймер закрытия.
                if (SideDoorClosed) SideDoorClosed = false; // Открываем (ступени поедут вместе с дверью).
            }
            else if (!SideDoorClosed) // Открыта, но больше не нужна.
            {
                _doorHold += dt; // Копим время.
                if (_doorHold >= 0.65f) { SideDoorClosed = true; _manualDoorOpen = false; _doorHold = 0f; } // Закрываем и сбрасываем ручной режим.
            }
            else _doorHold = 0f; // Дверь закрыта — таймер не нужен.
        }

        // Кнопка двери из салона: открыть (и выдвинуть ступени) или закрыть (и убрать ступени).
        public void ToggleDoorFromInside()
        {
            _manualDoorOpen = !_manualDoorOpen; // Переключаем ручной режим.
            SideDoorClosed = !_manualDoorOpen; // Открыта, если ручной режим включён.
            _doorHold = 0f; // Сброс таймера.
        }

        // Можно ли сейчас физически войти/выйти: дверь открыта и ступени уже выдвинуты.
        public bool DoorOpenForEntry => !SideDoorClosed && _doorOpen > 0.55f && _stepsExtend > 0.82f; // Готовность прохода.

        // Совместимость с сохранением/загрузкой и телепортом: принудительно задать состояние двери.
        public bool TrySetSideDoor(bool closed)
        {
            SideDoorClosed = closed; // Желаемое состояние двери.
            _manualDoorOpen = !closed; // Открытую дверь считаем открытой вручную (закроется, когда игрок уйдёт или сядет за руль).
            _doorHold = 0f; // Сброс таймера.
            return true; // Успех.
        }

        // Мирра изображений: три камеры смотрят назад и рисуют в маленькие RenderTexture на экранах зеркал.
        void BuildMirrors()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); // Unlit для экранов.
            if (unlit == null) unlit = Shader.Find("Sprites/Default"); // Запасной.
            Vector3[] camPos = { new Vector3(0f, 3.05f, -4.35f), new Vector3(-1.95f, 2.4f, -4.45f), new Vector3(1.95f, 2.4f, -4.45f) }; // Задняя, левая, правая.
            Vector3[] camEuler = { new Vector3(8f, 180f, 0f), new Vector3(8f, 202f, 0f), new Vector3(8f, 158f, 0f) }; // Назад.
            // Экраны стоят ровно на передних (обращённых к водителю) плоскостях корпусов зеркал.
            Vector3[] screenPos = { new Vector3(0f, 2.99f, 3.388f), new Vector3(-1.72f, 2.52f, 3.412f), new Vector3(1.72f, 2.52f, 3.412f) }; // Экраны.
            Vector3[] screenScale = { new Vector3(0.42f, 0.10f, 0.02f), new Vector3(0.26f, 0.16f, 0.024f), new Vector3(0.26f, 0.16f, 0.024f) }; // Размеры.
            for (int i = 0; i < 3; i++) // Три зеркала.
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
                cam.fieldOfView = i == 0 ? 62f : 70f; // Обзор.
                cam.nearClipPlane = 0.1f; cam.farClipPlane = 9000f; // Плоскости.
                cam.depth = -5; // Не влияет на основной рендер.
                cam.enabled = false; // Только при виде из кабины.
                _mirrorCameras[i] = cam; // Запоминаем.
                Material mat = new Material(unlit) { name = $"MirrorScreen{i}" }; // Материал экрана.
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", rt); // URP Unlit.
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", rt); // Запасное.
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white); // Белый.
                RuntimeKit.Primitive(PrimitiveType.Cube, $"MirrorScreen{i}", transform, screenPos[i], screenScale[i], mat, Layers.Van, false); // Экран.
            }
        }

        // Радио: источник звука и два синтезированных клипа.
        void BuildRadio()
        {
            _radioSource = gameObject.AddComponent<AudioSource>(); // Источник.
            _radioSource.spatialBlend = 0.25f; // Слегка объёмный.
            _radioSource.loop = true; // Зациклено.
            _radioSource.playOnAwake = false; // Не играть сразу.
            _radioSource.volume = 0f; // Тихо.
            _radioClips[0] = RadioSynth.BuildTishinaFm(); // Тишина FM.
            _radioClips[1] = RadioSynth.BuildWave666(); // Волна 666.
        }

        // Переключает станцию: Выкл → Тишина FM → Волна 666 → Выкл.
        public void CycleRadio()
        {
            _radioStation = (_radioStation + 1) % 3; // Следующая.
            if (_radioStation == 0) // Выкл.
            {
                _radioSource.Stop(); // Стоп.
                if (World != null && World.UI != null) World.UI.Toast("Радио выключено"); // Сообщение.
                return; // Выход.
            }
            _radioSource.clip = _radioClips[_radioStation - 1]; // Клип.
            _radioSource.volume = (_radioStation == 1 ? 0.32f : 0.42f) * Mathf.Clamp01(GameSettings.MusicVolume); // Громкость из настроек.
            _radioSource.Play(); // Играем.
            if (World != null && World.UI != null) World.UI.Toast(_radioStation == 1 ? "Тишина FM · ночная дорога, термос, ещё немного проедем" : "Волна 666 · глубина, киты, давление…"); // Текст.
        }

        // Включает/выключает вид из кабины и зеркала.
        public void SetDrivingView(bool active)
        {
            _drivingViewActive = active; // Флаг.
            if (_cockpitCamera != null) _cockpitCamera.enabled = active; // Камера водителя.
            for (int i = 0; i < _mirrorCameras.Length; i++) if (_mirrorCameras[i] != null) _mirrorCameras[i].enabled = active; // Зеркала.
            if (active) { _manualDoorOpen = false; SideDoorClosed = true; _doorHold = 0f; } // За рулём дверь и ступени убираются.
        }

        // Парковка: без водителя фургон — кинематический статичный объект (не уезжает и не дрожит от гравитации/склона).
        public void SetParked(bool parked)
        {
            _parked = parked; // Запоминаем состояние.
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
            if (parked) { _throttle = 0f; _steer = 0f; _handbrake = 0f; _steerSmooth = 0f; } // Сбрасываем ввод и руль.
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
            SetParked(true); // Без водителя фургон стоит на месте (isKinematic = true).
            _doorOpen = 0f; _stepsExtend = 0f; _doorHold = 0f; _manualDoorOpen = false; // Дверь и ступени убраны.
            SideDoorClosed = true; // Дверь закрыта.
            SyncStairs(); // Ступени следуют за фургоном.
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
            if (Time.timeScale <= 0f || (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen)) return; // Пауза.
            float dt = Time.deltaTime; // Шаг.
            // Синхронизация стоянки: без активного ввода фургон заморожен, с вводом — физика включается.
            if (!LaunchLocked) { bool shouldPark = !InputEnabled; if (shouldPark != _parked) SetParked(shouldPark); } // Авто-парковка.
            UpdateAutoDoor(dt); // Автоматическая дверь и ступени.
            float targetThrottle = 0f, targetSteer = 0f, handbrake = 0f; // Ввод.
            if (InputEnabled && !LaunchLocked && !_parked && Keyboard.current != null) // Вождение.
            {
                if (GameSettings.Held(GameAction.Forward)) targetThrottle += 1f; // Газ.
                if (GameSettings.Held(GameAction.Back)) targetThrottle -= 1f; // Тормоз/назад.
                if (GameSettings.Held(GameAction.Right)) targetSteer += 1f; // Вправо.
                if (GameSettings.Held(GameAction.Left)) targetSteer -= 1f; // Влево.
                if (GameSettings.Held(GameAction.Jump)) handbrake = 1f; // Ручник.
                if (GameSettings.Held(GameAction.SelfRight)) // Поставить на колёса (удержание).
                {
                    _resetHold += dt; // Копим.
                    if (_resetHold >= 1.2f) { _resetHold = 0f; SelfRight(); } // Сработало.
                }
                else _resetHold = 0f; // Сброс.
            }
            _throttle = LunarMath.Damp(_throttle, targetThrottle, 6f, dt); // Сглаживание газа.
            _steer = LunarMath.Damp(_steer, targetSteer, 8f, dt); // Сглаживание руля.
            _handbrake = handbrake; // Ручник.

            // Дверь плавно едет по направляющей (открыта — сдвинута назад на 1.55 м), ступени выезжают/убираются синхронно с ней.
            _doorOpen = LunarMath.Damp(_doorOpen, SideDoorClosed ? 0f : 1f, 9f, dt); // Плавно.
            if (_sideDoor != null) _sideDoor.localPosition = new Vector3(1.345f, 2.03f, 1.0f - 1.55f * _doorOpen); // Позиция двери.
            _stepsExtend = LunarMath.Damp(_stepsExtend, SideDoorClosed ? 0f : 1f, 7f, dt); // Выдвижение ступеней вместе с дверью.
            SyncStairs(); // Применяем выдвижение и коллайдеры ступеней.

            // Руль: вправо (D, _steer>0) — по часовой стрелке, влево — против. Ось Z пивота смотрит вперёд.
            if (_steeringWheel != null) _steeringWheel.localRotation = Quaternion.Euler(0f, 0f, -_steer * 140f); // Знак как в реальном авто.

            // Радио: тише, если игрок далеко от фургона.
            if (_radioSource != null && _radioSource.isPlaying && World.Player != null) // Играет.
            {
                bool near = Vector3.Distance(World.Player.transform.position, transform.position) < 18f; // Рядом?
                float targetVol = (!near ? 0.06f : (_radioStation == 1 ? 0.32f : 0.42f)) * Mathf.Clamp01(GameSettings.MusicVolume); // Громкость.
                _radioSource.volume = LunarMath.Damp(_radioSource.volume, targetVol, 4f, dt); // Плавно.
            }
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
            float forwardSpeed = Vector3.Dot(_rb.linearVelocity, fwd); // Скорость вперёд.
            int groundedCount = 0; // Колёс на земле.
            _steerSmooth = Mathf.Lerp(_steerSmooth, _steer * 28f, 1f - Mathf.Exp(-8f * dt)); // Сглаживание угла.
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
                if (_throttle > 0.01f && forwardSpeed < MaxSpeed) drive = _throttle * DriveForce * 0.25f; // Вперёд (четверть общей тяги на колесо).
                else if (_throttle < -0.01f && forwardSpeed > -MaxReverse) drive = _throttle * DriveForce * 0.65f * 0.25f; // Назад (четверть от 65% тяги).
                float brake = Mathf.Abs(_throttle) < 0.05f ? 5200f : 0f; // Накат.
                if (_handbrake > 0.5f) brake = 40000f; // Ручник.
                float longForce = drive - Mathf.Sign(fwdSpeed) * Mathf.Min(Mathf.Abs(fwdSpeed) * 1400f, brake); // Продольная сила.
                _rb.AddForceAtPosition(wheelForward * longForce, hit.point, ForceMode.Force); // Тяга/тормоз.
                float lateralForce = Mathf.Clamp(-latSpeed * LateralGrip, -36000f, 36000f); // Боковое трение.
                _rb.AddForceAtPosition(wheelRight * lateralForce, hit.point, ForceMode.Force); // Боковая сила.
                _spin[i] += fwdSpeed / WheelRadius * dt; // Вращение колеса.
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
            SyncStairs(); // Ступени всегда следуют за фургоном.
            Vector3 up = LunarMath.Up(transform.position, World.Planet.Center); // Нормаль.
            Vector3 fwd = LunarMath.Tangent(transform.forward, up).normalized; // Вперёд.
            for (int i = 0; i < 4; i++) // Колёса.
            {
                if (_wheels[i] == null) continue; // Нет колеса.
                Vector3 mount = transform.TransformPoint(_mounts[i]); // Крепление.
                Vector3 wheelForward = Quaternion.AngleAxis(i < 2 ? _steerSmooth : 0f, up) * fwd; // Направление.
                if (_grounded[i] && Physics.Raycast(mount, -up, out RaycastHit hit, SuspensionRest, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) // На земле.
                    _wheels[i].position = hit.point + up * WheelRadius; // Центр колеса над землёй.
                else // В воздухе.
                    _wheels[i].position = mount - up * (SuspensionRest - WheelRadius); // На отбое.
                _wheels[i].rotation = Quaternion.LookRotation(wheelForward, up) * Quaternion.Euler(_spin[i] * Mathf.Rad2Deg, 0f, 0f); // Вращение.
            }
        }
    }
}
