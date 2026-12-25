using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Новый Input System: Keyboard.current, а не устаревший Input.GetKey.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Фургон: low-poly модель из примитивов, физика на четырёх лучевых колёсах, салон, боковая дверь,
    /// камера водителя от первого лица, зеркала-экраны и радио.
    /// </summary>
    public class VanRig : MonoBehaviour
    {
        // --- Ссылки и состояние ---
        public WorldBootstrap World; // Ссылка на мир (нужна для центра планеты и UI).
        public bool InputEnabled; // Разрешён ли ввод с клавиатуры (только когда игрок за рулём и не открыт UI).
        public bool LaunchLocked; // Блокировка управления на время взлёта/полёта.
        public bool SideDoorClosed { get; private set; } = true; // Закрыта ли боковая сдвижная дверь.
        public bool FuelLoaded; // Заправлен ли орбитальный модуль (выдаётся на финальном чекпоинте).
        public bool OrbitalModuleInstalled = true; // В прототипе модуль уже стоит на крыше; в продакшене крафтится.
        public float SpeedMps => _rb != null ? _rb.linearVelocity.magnitude : 0f; // Текущая скорость в м/с.
        public Camera CockpitCamera => _cockpitCamera; // Камера из кабины (для переключения в PlayerRig).
        public Vector3 PlanetUp => LunarMath.Up(transform.position, World.Planet.Center); // Локальная вертикаль в точке фургона.

        // --- Физика ---
        Rigidbody _rb; // Твёрдое тело фургона.
        readonly Transform[] _wheels = new Transform[4]; // Визуальные колёса (пивоты).
        readonly Vector3[] _mounts = { new Vector3(-0.98f, 0.80f, 2.25f), new Vector3(0.98f, 0.80f, 2.25f), new Vector3(-0.98f, 0.80f, -2.15f), new Vector3(0.98f, 0.80f, -2.15f) }; // Точки крепления подвески большого фургона.
        readonly bool[] _grounded = new bool[4]; // Касается ли колесо земли.
        readonly float[] _spin = new float[4]; // Накопленный угол вращения колёс для анимации.
        float _throttle, _steer, _handbrake; // Текущий ввод: газ, руль, ручник.
        float _steerSmooth; // Сглаженный угол поворота передних колёс в градусах.
        float _resetHold; // Сколько секунд игрок держит R (для переворота на колёса).
        float _lastGroundedTime; // Время последнего касания земли (для помощи рулю).
        const float WheelRadius = 0.52f; // Радиус колеса большого фургона, м.
        const float SuspensionRest = 1.0f; // Максимальная длина луча подвески (от крепления до низа колеса).
        const float SpringStiffness = 9000f; // Жёсткость пружины (Н/м).
        const float SpringDamper = 2400f; // Демпфер подвески (подобран так, чтобы фургон не раскачивался).
        const float DriveForce = 9000f; // Суммарная сила тяги (Н).
        const float LateralGrip = 4200f; // Боковое сцепление (Н на 1 м/с боковой скорости).
        const float AlignTorque = 90000f; // Момент, выравнивающий крышу фургона по нормали планеты.
        const float AlignDamping = 14000f; // Гашение колебаний наклона.
        const float Downforce = 3000f; // Прижимная сила (лунные прижимные двигатели).
        const float MaxSpeed = 18f; // Максимальная скорость вперёд, м/с.
        const float MaxReverse = 6f; // Максимальная скорость назад.
        const float Gravity = 2.45f; // Гравитация Луны в прототипе, м/с².

        // --- Салон, дверь, камера ---
        Transform _sideDoor; // Сдвижная дверь (отдельный объект, ездит по Z).
        float _doorOpen; // 0 — закрыта, 1 — открыта.
        Transform _steeringWheel; // Рулевое колесо с «руками».
        Camera _cockpitCamera; // Камера водителя (первое лицо).
        Camera[] _mirrorCameras = new Camera[3]; // Камеры зеркал: заднее, левое, правое.
        RenderTexture[] _mirrorTextures = new RenderTexture[3]; // Текстуры зеркал.
        bool _drivingViewActive; // Включён ли вид из кабины.
        public bool DrivingViewActive => _drivingViewActive; // Публичное чтение.

        // --- Радио ---
        AudioSource _radioSource; // Источник звука радио.
        readonly AudioClip[] _radioClips = new AudioClip[2]; // [0] Тишина FM, [1] Волна 666.
        int _radioStation; // 0 — выкл, 1 — Тишина FM, 2 — Волна 666.

        // Создаёт фургон: геометрию, физику, камеру, зеркала и радио.
        public static VanRig Create(Transform parent, WorldBootstrap world, Vector3 worldPos, Vector3 up, Vector3 forward)
        {
            GameObject root = new GameObject("LunarVan"); // Корневой объект фургона.
            root.transform.SetParent(parent, false); // В общий контейнер.
            root.transform.position = worldPos; // Ставим в мировую точку.
            root.transform.rotation = Quaternion.LookRotation(forward, up); // Ориентируем: вперёд — forward, верх — нормаль планеты.
            root.layer = Layers.Van; // Слой фургона.
            VanRig van = root.AddComponent<VanRig>(); // Добавляем логику.
            van.World = world; // Ссылка на мир.
            van.BuildVisuals(); // Строим кузов, салон, колёса, камеру.
            van.BuildPhysics(); // Добавляем Rigidbody и коллайдер.
            van.BuildMirrors(); // Создаём зеркала-экраны.
            van.BuildRadio(); // Создаём радио.
            return van; // Возвращаем готовый фургон.
        }

        // Строит визуальную часть фургона из примитивов (low-poly) и расставляет колёса.
        void BuildVisuals()
        {
            Transform visual = RuntimeKit.Child("Visual", transform, Vector3.zero); // Контейнер визуала.
            Material body = RuntimeKit.Lit("VanBody", new Color(0.90f, 0.87f, 0.80f), 0.05f, 0.32f); // Кремовый кузов.
            Material bodyOrange = RuntimeKit.Lit("VanOrange", new Color(0.88f, 0.44f, 0.18f), 0.05f, 0.3f); // Оранжевые акценты.
            Material dark = RuntimeKit.Lit("VanDark", new Color(0.10f, 0.11f, 0.13f), 0.25f, 0.25f); // Тёмный пластик/резина.
            Material metal = RuntimeKit.Lit("VanMetal", new Color(0.52f, 0.55f, 0.58f), 0.65f, 0.42f); // Металл.
            Material interior = RuntimeKit.Lit("VanInterior", new Color(0.22f, 0.19f, 0.16f), 0.0f, 0.2f); // Тёмный интерьер.
            Material seatMat = RuntimeKit.Lit("VanSeat", new Color(0.20f, 0.30f, 0.40f), 0.0f, 0.2f); // Сиденья — синие.
            Material glass = RuntimeKit.Lit("VanGlass", new Color(0.05f, 0.10f, 0.16f), 0.2f, 0.8f); // Тёмное «стекло» для декора.
            Material lightMat = RuntimeKit.Lit("VanHeadlight", new Color(1f, 0.86f, 0.55f), 0f, 0.3f, new Color(1.6f, 1.25f, 0.7f)); // Светящиеся фары.
            Material tailMat = RuntimeKit.Lit("VanTail", new Color(0.8f, 0.12f, 0.08f), 0f, 0.3f, new Color(0.9f, 0.06f, 0.03f)); // Задние фонари.
            Material deck = RuntimeKit.Lit("VanDeck", new Color(0.16f, 0.17f, 0.19f), 0.15f, 0.2f); // Пол.

            // Пол, крыша, нижние борта большого фургона (ширина ~2,4 м, длина ~6,5 м, высота салона ~2 м).
            RuntimeKit.Primitive(PrimitiveType.Cube, "Floor", visual, new Vector3(0f, 0.72f, -0.05f), new Vector3(2.28f, 0.08f, 6.2f), deck, Layers.Van, false); // Пол салона.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Roof", visual, new Vector3(0f, 2.82f, -0.05f), new Vector3(2.45f, 0.09f, 6.35f), body, Layers.Van, false); // Крыша.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LeftLower", visual, new Vector3(-1.18f, 1.08f, -0.05f), new Vector3(0.08f, 0.72f, 6.25f), body, Layers.Van, false); // Левый борт ниже окон.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightLower", visual, new Vector3(1.18f, 1.08f, -0.05f), new Vector3(0.08f, 0.72f, 6.25f), body, Layers.Van, false); // Правый борт ниже окон.
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrangeStripeL", visual, new Vector3(-1.23f, 1.08f, -0.05f), new Vector3(0.025f, 0.14f, 6.0f), bodyOrange, Layers.Van, false); // Оранжевая полоса слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrangeStripeRFront", visual, new Vector3(1.23f, 1.08f, 2.35f), new Vector3(0.025f, 0.14f, 1.25f), bodyOrange, Layers.Van, false); // Оранжевая полоса справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrangeStripeRRear", visual, new Vector3(1.23f, 1.08f, -2.25f), new Vector3(0.025f, 0.14f, 1.8f), bodyOrange, Layers.Van, false); // Оранжевая полоса справа сзади.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LeftRoofRail", visual, new Vector3(-1.18f, 2.72f, -0.05f), new Vector3(0.08f, 0.12f, 6.3f), body, Layers.Van, false); // Верхняя балка слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightRoofRailFront", visual, new Vector3(1.18f, 2.72f, 2.38f), new Vector3(0.08f, 0.12f, 1.25f), body, Layers.Van, false); // Верхняя балка справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightRoofRailRear", visual, new Vector3(1.18f, 2.72f, -2.15f), new Vector3(0.08f, 0.12f, 1.95f), body, Layers.Van, false); // Верхняя балка справа сзади.

            // Стойки окон: слева A/B/C/D, справа A/C/D (средняя стойка справа не нужна — там проём двери).
            float pillarY = 2.08f, pillarH = 1.28f; // Центр и высота стоек.
            foreach (float side in new[] { -1.18f, 1.18f }) // Левая и правая стороны.
            {
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarA", visual, new Vector3(side, pillarY, 2.95f), new Vector3(0.09f, pillarH, 0.14f), body, Layers.Van, false); // Передняя.
                if (side < 0f) RuntimeKit.Primitive(PrimitiveType.Cube, "PillarB", visual, new Vector3(side, pillarY, 0.35f), new Vector3(0.09f, pillarH, 0.12f), body, Layers.Van, false); // Средняя только слева.
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarC", visual, new Vector3(side, pillarY, -1.35f), new Vector3(0.09f, pillarH, 0.12f), body, Layers.Van, false); // Задняя средняя.
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarD", visual, new Vector3(side, pillarY, -3.05f), new Vector3(0.09f, pillarH, 0.14f), body, Layers.Van, false); // Задняя угловая.
            }
            // Задняя стенка с окном и фонарями.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearWallTop", visual, new Vector3(0f, 2.6f, -3.15f), new Vector3(2.28f, 0.35f, 0.08f), body, Layers.Van, false); // Верх.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearWallBottom", visual, new Vector3(0f, 1.07f, -3.15f), new Vector3(2.28f, 0.7f, 0.08f), body, Layers.Van, false); // Низ.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearDoorGlass", visual, new Vector3(0f, 1.92f, -3.155f), new Vector3(2.05f, 0.92f, 0.035f), glass, Layers.Van, false); // Тёмное «стекло» задних дверей.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailL", visual, new Vector3(-0.92f, 1.0f, -3.19f), new Vector3(0.22f, 0.24f, 0.03f), tailMat, Layers.Van, false); // Левый фонарь.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailR", visual, new Vector3(0.92f, 1.0f, -3.19f), new Vector3(0.22f, 0.24f, 0.03f), tailMat, Layers.Van, false); // Правый фонарь.

            // Передняя часть: капот, бампер, решётка, фары, панель под лобовым стеклом.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Hood", visual, new Vector3(0f, 1.25f, 3.35f), new Vector3(2.3f, 0.85f, 0.72f), body, Layers.Van, false); // Капот.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrontPanel", visual, new Vector3(0f, 1.7f, 2.98f), new Vector3(2.15f, 0.52f, 0.12f), body, Layers.Van, false); // Панель под лобовым.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperFront", visual, new Vector3(0f, 0.78f, 3.74f), new Vector3(2.48f, 0.2f, 0.18f), dark, Layers.Van, false); // Передний бампер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperRear", visual, new Vector3(0f, 0.78f, -3.24f), new Vector3(2.48f, 0.18f, 0.16f), dark, Layers.Van, false); // Задний бампер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Grille", visual, new Vector3(0f, 1.28f, 3.72f), new Vector3(0.9f, 0.25f, 0.05f), dark, Layers.Van, false); // Решётка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HeadlightL", visual, new Vector3(-0.86f, 1.28f, 3.72f), new Vector3(0.26f, 0.22f, 0.05f), lightMat, Layers.Van, false); // Левая фара.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HeadlightR", visual, new Vector3(0.86f, 1.28f, 3.72f), new Vector3(0.26f, 0.22f, 0.05f), lightMat, Layers.Van, false); // Правая фара.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Dashboard", visual, new Vector3(0f, 1.62f, 2.42f), new Vector3(2.2f, 0.24f, 0.5f), interior, Layers.Van, false); // Приборная панель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashTop", visual, new Vector3(0f, 1.76f, 2.34f), new Vector3(2.25f, 0.07f, 0.62f), dark, Layers.Van, false); // Верхняя накладка панели.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RadioBox", visual, new Vector3(0.35f, 1.66f, 2.14f), new Vector3(0.32f, 0.14f, 0.07f), dark, Layers.Van, false); // Корпус радио.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RadioDisplay", visual, new Vector3(0.35f, 1.665f, 2.10f), new Vector3(0.2f, 0.055f, 0.012f), lightMat, Layers.Van, false); // Дисплей радио.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Wiper", visual, new Vector3(-0.55f, 2.02f, 2.92f), new Vector3(0.65f, 0.025f, 0.025f), dark, Layers.Van, false, 0.25f, new Vector3(0f, 0f, 12f)); // Дворник.

            // Четыре сиденья: водитель, передний пассажир и два задних кресла — всего 4 места, как в ТЗ.
            BuildSeat(visual, "DriverSeat", new Vector3(-0.65f, 1.0f, 1.5f), seatMat, interior); // Водитель.
            BuildSeat(visual, "PassengerSeat", new Vector3(0.65f, 1.0f, 1.5f), seatMat, interior); // Передний пассажир.
            BuildSeat(visual, "RearSeatLeft", new Vector3(-0.55f, 1.0f, -0.75f), seatMat, interior); // Заднее левое.
            BuildSeat(visual, "RearSeatRight", new Vector3(0.55f, 1.0f, -0.75f), seatMat, interior); // Заднее правое.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Workbench", visual, new Vector3(-0.55f, 1.15f, -2.45f), new Vector3(0.9f, 0.84f, 0.62f), metal, Layers.Van, false); // Верстак в грузовом отсеке.
            RuntimeKit.Primitive(PrimitiveType.Cube, "WorkbenchTop", visual, new Vector3(-0.55f, 1.6f, -2.45f), new Vector3(0.98f, 0.07f, 0.7f), bodyOrange, Layers.Van, false); // Столешница верстака.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoCrate", visual, new Vector3(0.6f, 1.1f, -2.45f), new Vector3(0.78f, 0.74f, 0.68f), bodyOrange, Layers.Van, false); // Ящик.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoCrateLid", visual, new Vector3(0.6f, 1.5f, -2.45f), new Vector3(0.84f, 0.05f, 0.74f), dark, Layers.Van, false); // Крышка ящика.

            // Рулевое колесо с «руками» водителя.
            Transform wheel = RuntimeKit.Child("SteeringWheel", visual, new Vector3(-0.65f, 1.78f, 2.05f), Quaternion.Euler(90f, 0f, 0f)); // Руль перед водителем.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Rim", wheel, Vector3.zero, new Vector3(0.42f, 0.03f, 0.42f), dark, Layers.Van, false); // Обод.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SpokeV", wheel, Vector3.zero, new Vector3(0.04f, 0.42f, 0.045f), metal, Layers.Van, false); // Вертикальная спица.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SpokeH", wheel, Vector3.zero, new Vector3(0.40f, 0.04f, 0.045f), metal, Layers.Van, false); // Горизонтальная спица.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Hub", wheel, new Vector3(0f, 0f, -0.025f), new Vector3(0.12f, 0.12f, 0.08f), bodyOrange, Layers.Van, false); // Ступица.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GloveL", wheel, new Vector3(-0.20f, 0.09f, -0.04f), new Vector3(0.085f, 0.12f, 0.065f), body, Layers.Van, false); // Левая перчатка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GloveR", wheel, new Vector3(0.20f, 0.09f, -0.04f), new Vector3(0.085f, 0.12f, 0.065f), body, Layers.Van, false); // Правая перчатка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SleeveL", wheel, new Vector3(-0.27f, -0.14f, -0.10f), new Vector3(0.09f, 0.38f, 0.075f), bodyOrange, Layers.Van, false, 0.3f, new Vector3(0f, 0f, -26f)); // Левый рукав.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SleeveR", wheel, new Vector3(0.27f, -0.14f, -0.10f), new Vector3(0.09f, 0.38f, 0.075f), bodyOrange, Layers.Van, false, 0.3f, new Vector3(0f, 0f, 26f)); // Правый рукав.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SteeringColumn", visual, new Vector3(-0.65f, 1.66f, 2.28f), new Vector3(0.1f, 0.1f, 0.36f), dark, Layers.Van, false); // Рулевая колонка.
            _steeringWheel = wheel; // Запоминаем руль.

            // Боковая сдвижная дверь (правый борт): большой проём 1,6 × 1,85 м.
            Transform door = RuntimeKit.Child("SideDoor", visual, new Vector3(1.18f, 1.74f, 0.85f)); // Центр дверного проёма.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorLower", door, new Vector3(0f, -0.45f, 0f), new Vector3(0.075f, 0.98f, 1.58f), body, Layers.Van, false); // Нижняя половина.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorGlass", door, new Vector3(0f, 0.31f, 0f), new Vector3(0.045f, 0.58f, 1.2f), glass, Layers.Van, false); // Окно двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorTop", door, new Vector3(0f, 0.76f, 0f), new Vector3(0.075f, 0.2f, 1.58f), body, Layers.Van, false); // Верхняя перекладина.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorStripe", door, new Vector3(0.045f, -0.45f, 0f), new Vector3(0.02f, 0.14f, 1.5f), bodyOrange, Layers.Van, false); // Полоса на двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorHandle", door, new Vector3(0.065f, -0.05f, -0.5f), new Vector3(0.045f, 0.06f, 0.24f), dark, Layers.Van, false); // Ручка.
            _sideDoor = door; // Запоминаем дверь.

            // Зеркала: салонное и два боковых.
            MirrorHousing(visual, "InteriorMirrorHousing", new Vector3(0f, 2.4f, 2.62f), new Vector3(0.42f, 0.12f, 0.035f)); // Салонное.
            MirrorHousing(visual, "MirrorLeftHousing", new Vector3(-1.42f, 1.86f, 2.42f), new Vector3(0.26f, 0.17f, 0.04f)); // Левое.
            MirrorHousing(visual, "MirrorRightHousing", new Vector3(1.42f, 1.86f, 2.42f), new Vector3(0.26f, 0.17f, 0.04f)); // Правое.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorArmL", visual, new Vector3(-1.3f, 1.86f, 2.46f), new Vector3(0.16f, 0.035f, 0.035f), dark, Layers.Van, false); // Кронштейн левого.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorArmR", visual, new Vector3(1.3f, 1.86f, 2.46f), new Vector3(0.16f, 0.035f, 0.035f), dark, Layers.Van, false); // Кронштейн правого.

            // Орбитальный модуль на крыше: бак и два сопла.
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrbitalTank", visual, new Vector3(0f, 3.03f, -2.05f), new Vector3(1.5f, 0.26f, 1.3f), bodyOrange, Layers.Van, false); // Бак.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "NozzleL", visual, new Vector3(-0.65f, 2.95f, -2.95f), new Vector3(0.4f, 0.26f, 0.4f), metal, Layers.Van, false, 0.3f, new Vector3(90f, 0f, 0f)); // Левое сопло.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "NozzleR", visual, new Vector3(0.65f, 2.95f, -2.95f), new Vector3(0.4f, 0.26f, 0.4f), metal, Layers.Van, false, 0.3f, new Vector3(90f, 0f, 0f)); // Правое сопло.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofRackL", visual, new Vector3(-1.0f, 2.95f, -2.0f), new Vector3(0.06f, 0.06f, 1.6f), dark, Layers.Van, false); // Левая направляющая.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofRackR", visual, new Vector3(1.0f, 2.95f, -2.0f), new Vector3(0.06f, 0.06f, 1.6f), dark, Layers.Van, false); // Правая направляющая.

            // Камера водителя: первый ряд, левое сиденье, взгляд вперёд. Только первое лицо.
            GameObject camGo = new GameObject("CockpitCamera"); // Объект камеры.
            camGo.transform.SetParent(transform, false); // Дочерний фургону.
            camGo.transform.localPosition = new Vector3(-0.65f, 2.03f, 1.42f); // Голова водителя.
            camGo.transform.localRotation = Quaternion.Euler(5f, 0f, 0f); // Лёгкий наклон вниз.
            _cockpitCamera = camGo.AddComponent<Camera>(); // Компонент камеры.
            _cockpitCamera.fieldOfView = 78f; // Угол обзора.
            _cockpitCamera.nearClipPlane = 0.05f; // Ближняя плоскость.
            _cockpitCamera.farClipPlane = 16000f; // Дальняя.
            _cockpitCamera.depth = 2; // Рендерим после основной камеры при переключении.
            _cockpitCamera.enabled = false; // Включается только за рулём.

            // Колёса: большие, радиус 0,52 м.
            for (int i = 0; i < 4; i++) // Четыре колеса.
            {
                Transform pivot = RuntimeKit.Child($"Wheel{i}", transform, _mounts[i] - new Vector3(0f, 0.4f, 0f)); // Временная позиция, LateUpdate поставит точно.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Tire", pivot, Vector3.zero, new Vector3(WheelRadius * 2f, 0.10f, WheelRadius * 2f), dark, Layers.Van, false, 0.15f, new Vector3(0f, 0f, 90f)); // Шина.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Hub", pivot, Vector3.zero, new Vector3(WheelRadius * 1.08f, 0.105f, WheelRadius * 1.08f), metal, Layers.Van, false, 0.4f, new Vector3(0f, 0f, 90f)); // Ступица.
                RuntimeKit.Primitive(PrimitiveType.Cube, "HubCap", pivot, new Vector3(0f, 0f, 0f), new Vector3(0.22f, WheelRadius * 1.2f, 0.22f), bodyOrange, Layers.Van, false); // Оранжевая накладка.
                _wheels[i] = pivot; // Запоминаем пивот.
            }
            RuntimeKit.SetLayer(transform.gameObject, Layers.Van); // Все объекты — на слой фургона.
            _cockpitCamera.gameObject.layer = 0; // Камере слой не важен.
        }

        // Создаёт сиденье: основание и спинка.
        void BuildSeat(Transform parent, string name, Vector3 basePos, Material seatMat, Material frameMat)
        {
            Transform seat = RuntimeKit.Child(name, parent, basePos); // Контейнер сиденья.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Base", seat, new Vector3(0f, 0f, 0f), new Vector3(0.64f, 0.2f, 0.62f), seatMat, Layers.Van, false); // Подушка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Back", seat, new Vector3(0f, 0.44f, -0.29f), new Vector3(0.64f, 0.74f, 0.16f), seatMat, Layers.Van, false, 0.2f, new Vector3(-8f, 0f, 0f)); // Спинка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Frame", seat, new Vector3(0f, -0.22f, 0f), new Vector3(0.52f, 0.24f, 0.52f), frameMat, Layers.Van, false); // Основание.
        }

        // Создаёт корпус зеркала (сам экран появится в BuildMirrors).
        void MirrorHousing(Transform parent, string name, Vector3 pos, Vector3 size)
        {
            RuntimeKit.Primitive(PrimitiveType.Cube, name, parent, pos, size, RuntimeKit.Lit("MirrorHousing", new Color(0.08f, 0.09f, 0.11f), 0.2f, 0.3f), Layers.Van, false); // Тёмный корпус.
        }

        // Добавляет физику: Rigidbody и коробчатый коллайдер кузова (колёса — лучи, без коллайдеров).
        void BuildPhysics()
        {
            _rb = gameObject.AddComponent<Rigidbody>(); // Добавляем Rigidbody.
            _rb.mass = 2200f; // Масса большого фургона в кг.
            _rb.useGravity = false; // Гравитацию считаем сами (к центру планеты).
            _rb.linearDamping = 0.05f; // Небольшое сопротивление воздуха (тормозит бесконечный разгон).
            _rb.angularDamping = 1.2f; // Гасим лишнее вращение.
            _rb.interpolation = RigidbodyInterpolation.Interpolate; // Плавная интерполяция между физическими кадрами.
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; // Чтобы не проскакивать препятствия.
            BoxCollider box = gameObject.AddComponent<BoxCollider>(); // Коллайдер кузова.
            box.center = new Vector3(0f, 1.55f, 0f); // Центр по высоте (низ коллайдера ~0.43 м над землёй).
            box.size = new Vector3(2.45f, 2.25f, 6.6f); // Габариты большого кузова.
            gameObject.layer = Layers.Van; // Слой фургона.
        }

        // Создаёт три зеркала-экрана: заднее, левое, правое. Камеры рендерят в маленькие RenderTexture.
        void BuildMirrors()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); // Простой unlit-шейдер для экранов.
            if (unlit == null) unlit = Shader.Find("Sprites/Default"); // Запасной вариант.
            // Позиции и повороты камер зеркал в локальных координатах фургона.
            Vector3[] camPos = { new Vector3(0f, 2.5f, -3.4f), new Vector3(-1.65f, 1.9f, -3.6f), new Vector3(1.65f, 1.9f, -3.6f) }; // Задняя, левая, правая.
            Vector3[] camEuler = { new Vector3(6f, 180f, 0f), new Vector3(6f, 202f, 0f), new Vector3(6f, 158f, 0f) }; // Смотрят назад (и чуть в сторону).
            Vector3[] screenPos = { new Vector3(0f, 2.4f, 2.60f), new Vector3(-1.425f, 1.86f, 2.40f), new Vector3(1.425f, 1.86f, 2.40f) }; // Экраны на месте зеркал.
            Vector3[] screenScale = { new Vector3(0.36f, 0.09f, 0.02f), new Vector3(0.21f, 0.125f, 0.022f), new Vector3(0.21f, 0.125f, 0.022f) }; // Размеры экранов.
            for (int i = 0; i < 3; i++) // Три зеркала.
            {
                RenderTexture rt = new RenderTexture(256, 144, 16, RenderTextureFormat.Default); // Маленькая текстура 256×144 — дёшево для ПК.
                rt.name = $"MirrorRT{i}"; // Имя для отладки.
                rt.wrapMode = TextureWrapMode.Clamp; // Без повторов.
                rt.Create(); // Создаём ресурс.
                _mirrorTextures[i] = rt; // Запоминаем.
                GameObject camGo = new GameObject($"MirrorCamera{i}"); // Объект камеры зеркала.
                camGo.transform.SetParent(transform, false); // Внутри фургона.
                camGo.transform.localPosition = camPos[i]; // Позиция камеры.
                camGo.transform.localEulerAngles = camEuler[i]; // Направление.
                Camera cam = camGo.AddComponent<Camera>(); // Камера.
                cam.targetTexture = rt; // Рендерим в текстуру.
                cam.fieldOfView = i == 0 ? 62f : 70f; // Угол обзора.
                cam.nearClipPlane = 0.1f; cam.farClipPlane = 9000f; // Плоскости отсечения.
                cam.depth = -5; // Не влияет на основной рендер.
                cam.enabled = false; // Включаем только при виде из кабины.
                _mirrorCameras[i] = cam; // Запоминаем.
                Material mat = new Material(unlit) { name = $"MirrorScreen{i}" }; // Материал экрана.
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", rt); // URP Unlit: основная текстура.
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", rt); // Запасное свойство.
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white); // Белый цвет, чтобы не искажать картинку.
                RuntimeKit.Primitive(PrimitiveType.Cube, $"MirrorScreen{i}", transform, screenPos[i], screenScale[i], mat, Layers.Van, false); // Экран-куб (виден с любой стороны).
            }
        }

        // Создаёт синтезированные аудиоклипы и источник звука для радио.
        void BuildRadio()
        {
            _radioSource = gameObject.AddComponent<AudioSource>(); // Источник звука на фургоне.
            _radioSource.spatialBlend = 0.25f; // Слегка объёмный звук, но в основном слышен в салоне.
            _radioSource.loop = true; // Зацикливаем треки.
            _radioSource.playOnAwake = false; // Не играем сразу.
            _radioSource.volume = 0.0f; // Изначально выключено.
            _radioClips[0] = RadioSynth.BuildTishinaFm(); // Синтезируем «Тишину FM».
            _radioClips[1] = RadioSynth.BuildWave666(); // Синтезируем «Волну 666».
        }

        // Переключает радиостанцию: Выкл → Тишина FM → Волна 666 → Выкл.
        public void CycleRadio()
        {
            _radioStation = (_radioStation + 1) % 3; // Следующая станция по кругу.
            if (_radioStation == 0) // Выключено.
            {
                _radioSource.Stop(); // Останавливаем воспроизведение.
                World.UI.Toast("Радио выключено"); // Сообщаем игроку.
                return; // Выходим.
            }
            _radioSource.clip = _radioClips[_radioStation - 1]; // Выбираем клип.
            _radioSource.volume = _radioStation == 1 ? 0.32f : 0.42f; // «Волна 666» чуть громче.
            _radioSource.Play(); // Играем.
            World.UI.Toast(_radioStation == 1 ? "Тишина FM · ночная дорога, термос, ещё немного проедем" : "Волна 666 · глубина, киты, давление…"); // Атмосферный текст.
        }

        // Пытается открыть/закрыть боковую дверь. Возвращает true, если действие выполнено.
        public bool TrySetSideDoor(bool closed)
        {
            if (closed == SideDoorClosed) return true; // Уже в нужном состоянии.
            SideDoorClosed = closed; // Дверь открывается/закрывается всегда, независимо от скорости — решает игрок.
            return true; // Успех.
        }

        // Включает/выключает вид из кабины и зеркала; вызывается из PlayerRig при посадке/выходе.
        public void SetDrivingView(bool active)
        {
            _drivingViewActive = active; // Запоминаем.
            if (_cockpitCamera != null) _cockpitCamera.enabled = active; // Камера водителя.
            for (int i = 0; i < _mirrorCameras.Length; i++) if (_mirrorCameras[i] != null) _mirrorCameras[i].enabled = active; // Камеры зеркал.
        }

        // Сбрасывает фургон в новую точку посадки (после перелёта или при старте).
        public void Teleport(Vector3 pos, Vector3 up, Vector3 forward)
        {
            Quaternion rot = Quaternion.LookRotation(forward, up); // Целевой поворот по нормали планеты.
            _rb.isKinematic = true; // Временно выключаем физику, чтобы точно поставить объект.
            _rb.position = pos; _rb.rotation = rot; // Синхронизируем физическое тело с новой позой.
            transform.position = pos; // И визуальный трансформ.
            transform.rotation = rot;
            _rb.linearVelocity = Vector3.zero; // Обнуляем скорости.
            _rb.angularVelocity = Vector3.zero; // И вращение.
            Physics.SyncTransforms(); // Принудительно применяем позу для коллайдеров/лучей.
            _rb.isKinematic = false; // Включаем физику обратно.
            _rb.position = pos; _rb.rotation = rot; // Ещё раз фиксируем позу, чтобы интерполяция не вернула старую.
            LaunchLocked = false; // Снимаем блокировку.
            InputEnabled = false; // Ввод включит PlayerRig при посадке.
        }

        // Ставит фургон на колёса, если он перевернулся (вызывается по удержанию R).
        void SelfRight()
        {
            Vector3 up = PlanetUp; // Нормаль планеты.
            Vector3 forward = LunarMath.Tangent(transform.forward, up); // Текущее направление вперёд в касательной плоскости.
            if (forward.sqrMagnitude < 0.01f) forward = LunarMath.Tangent(transform.right, up); // Если смотрим строго вверх — берём право.
            forward.Normalize(); // Нормируем.
            _rb.isKinematic = true; // Замораживаем физику на время установки.
            transform.rotation = Quaternion.LookRotation(forward, up); // Ровно ставим кузов.
            transform.position += up * 1.2f; // Приподнимаем, чтобы не зацепиться за рельеф.
            _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; // Обнуляем скорости.
            _rb.isKinematic = false; // Возвращаем физику.
            World.UI.Toast("Фургон поставлен на колёса"); // Сообщение.
        }

        // Каждый кадр: читаем ввод, анимируем дверь/колёса/руль/зеркала.
        void Update()
        {
            if (World == null || _rb == null) return; // Мир ещё не готов.
            if (Time.timeScale <= 0f || (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen)) return; // Пауза — не читаем ввод и не двигаем визуал.
            // --- Ввод с клавиатуры (новый Input System) ---
            float targetThrottle = 0f, targetSteer = 0f, handbrake = 0f; // Целевые значения.
            if (InputEnabled && !LaunchLocked && Keyboard.current != null) // Если управление разрешено и не взлёт.
            {
                if (GameSettings.Held(GameAction.Forward)) targetThrottle += 1f; // Вперёд.
                if (GameSettings.Held(GameAction.Back)) targetThrottle -= 1f; // Тормоз/назад.
                if (GameSettings.Held(GameAction.Right)) targetSteer += 1f; // Вправо.
                if (GameSettings.Held(GameAction.Left)) targetSteer -= 1f; // Влево.
                if (GameSettings.Held(GameAction.Jump)) handbrake = 1f; // Ручник (та же клавиша, что прыжок).
                if (GameSettings.Held(GameAction.SelfRight)) // Удержание для переворота.
                {
                    _resetHold += Time.deltaTime; // Копим время удержания.
                    if (_resetHold >= 1.2f) { _resetHold = 0f; SelfRight(); } // Держали 1.2 с — ставим на колёса.
                }
                else _resetHold = 0f; // Отпустили — сбрасываем.
            }
            _throttle = LunarMath.Damp(_throttle, targetThrottle, 6f, Time.deltaTime); // Плавно сглаживаем газ.
            _steer = LunarMath.Damp(_steer, targetSteer, 8f, Time.deltaTime); // И руль.
            _handbrake = handbrake; // Ручник дискретный.

            // --- Дверь: открывается/закрывается всегда по желанию игрока, без авто-закрытия ---
            _doorOpen = LunarMath.Damp(_doorOpen, SideDoorClosed ? 0f : 1f, 9f, Time.deltaTime); // Плавно едем к 0 или 1.
            if (_sideDoor != null) // Если дверь построена.
            {
                Vector3 lp = _sideDoor.localPosition; // Текущая локальная позиция.
                lp.z = 0.85f - 1.55f * _doorOpen; // Сдвигаем большую дверь назад по Z на 1.55 м при полном открытии.
                _sideDoor.localPosition = lp; // Применяем.
            }

            // --- Руль: поворачиваем вместе с вводом ---
            if (_steeringWheel != null) _steeringWheel.localRotation = Quaternion.Euler(90f, 0f, -_steer * 130f); // Вращение вокруг оси руля.
            // --- Зеркала: включаем только при активном виде из кабины (уже включены в SetDrivingView) ---
            // --- Радио: слегка приглушаем, когда не в фургоне ---
            if (_radioSource != null && _radioSource.isPlaying) // Если радио играет.
            {
                bool near = Vector3.Distance(World.Player.transform.position, transform.position) < 14f; // Игрок рядом с фургоном.
                float targetVol = (!near ? 0.08f : (_radioStation == 1 ? 0.32f : 0.42f)) * Mathf.Clamp01(GameSettings.MusicVolume); // Вдали тише, громкость из настроек.
                _radioSource.volume = LunarMath.Damp(_radioSource.volume, targetVol, 4f, Time.deltaTime); // Плавно меняем громкость.
            }
        }

        // Физический шаг: гравитация, подвеска, тяга, сцепление, стабилизация.
        void FixedUpdate()
        {
            if (_rb == null || World == null || World.Planet == null || LaunchLocked || _rb.isKinematic) return; // Если физика отключена — выходим.
            Vector3 up = LunarMath.Up(transform.position, World.Planet.Center); // Нормаль планеты под фургоном.
            float dt = Time.fixedDeltaTime; // Шаг физики.
            _rb.AddForce(-up * Gravity * _rb.mass, ForceMode.Force); // Гравитация к центру планеты.
            _rb.AddForce(-up * Downforce, ForceMode.Force); // Прижимная сила.
            // Стабилизация: выравниваем локальный «верх» по нормали и гасим колебания наклона, не мешая повороту вокруг up.
            Vector3 tiltAxis = Vector3.Cross(transform.up, up); // Ось, вокруг которой нужно повернуть кузов.
            Vector3 tiltAngular = _rb.angularVelocity - Vector3.Project(_rb.angularVelocity, up); // Угловая скорость наклона (без рыскания).
            _rb.AddTorque(tiltAxis * AlignTorque - tiltAngular * AlignDamping, ForceMode.Force); // Пружина + демпфер по наклону.
            Vector3 fwd = LunarMath.Tangent(transform.forward, up).normalized; // Направление вперёд в касательной плоскости.
            Vector3 right = Vector3.Cross(up, fwd).normalized; // Правое направление.
            float forwardSpeed = Vector3.Dot(_rb.linearVelocity, fwd); // Скорость вдоль кузова.
            int groundedCount = 0; // Сколько колёс на земле.
            _steerSmooth = Mathf.Lerp(_steerSmooth, _steer * 28f, 1f - Mathf.Exp(-8f * dt)); // Сглаживаем угол поворота колёс.
            for (int i = 0; i < 4; i++) // По всем колёсам.
            {
                Vector3 mount = transform.TransformPoint(_mounts[i]); // Мировая точка крепления.
                _grounded[i] = Physics.Raycast(mount, -up, out RaycastHit hit, SuspensionRest, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore); // Луч вниз ищем только по земле.
                if (!_grounded[i]) continue; // В воздухе колесо не работает.
                groundedCount++; // Ещё одно колесо на земле.
                float compression = SuspensionRest - hit.distance; // Насколько сжата пружина (0..~0.4).
                float springVel = Vector3.Dot(_rb.GetPointVelocity(mount), -up); // Скорость сжатия.
                float springForce = Mathf.Max(0f, compression * SpringStiffness + springVel * SpringDamper); // Сила пружины + демпфер: при сжатии springVel>0 и демпфер сопротивляется (гасит прыжки).
                _rb.AddForceAtPosition(up * springForce, mount, ForceMode.Force); // Толкаем кузов вверх в точке крепления.
                Vector3 contactVel = _rb.GetPointVelocity(hit.point); // Скорость кузова в точке контакта.
                bool front = i < 2; // Первые два колеса — передние.
                float angle = front ? _steerSmooth : 0f; // Передние поворачиваются, задние нет.
                Vector3 wheelForward = Quaternion.AngleAxis(angle, up) * fwd; // Направление качения колеса.
                Vector3 wheelRight = Vector3.Cross(up, wheelForward).normalized; // Поперечная ось колеса.
                float fwdSpeed = Vector3.Dot(contactVel, wheelForward); // Скорость вдоль колеса.
                float latSpeed = Vector3.Dot(contactVel, wheelRight); // Боковая скорость.
                float drive = 0f; // Сила тяги на это колесо.
                if (_throttle > 0.01f && forwardSpeed < MaxSpeed) drive = _throttle * DriveForce * 0.25f; // Вперёд, если не превысили максимум.
                else if (_throttle < -0.01f && forwardSpeed > -MaxReverse) drive = _throttle * DriveForce * 0.18f; // Назад медленнее.
                // Торможение/накат: если газа нет — мягко тормозим, ручник тормозит сильнее.
                float brake = Mathf.Abs(_throttle) < 0.05f ? 900f : 0f; // Накат.
                if (_handbrake > 0.5f) brake = 5200f; // Ручник.
                float longForce = drive - Mathf.Sign(fwdSpeed) * Mathf.Min(Mathf.Abs(fwdSpeed) * 600f, brake); // Продольная сила: тяга минус сопротивление/тормоз.
                _rb.AddForceAtPosition(wheelForward * longForce, hit.point, ForceMode.Force); // Прикладываем в пятно контакта.
                float lateralForce = -latSpeed * LateralGrip; // Боковое трение тянет против скольжения.
                lateralForce = Mathf.Clamp(lateralForce, -14000f, 14000f); // Ограничиваем, чтобы не «взорвать» физику.
                _rb.AddForceAtPosition(wheelRight * lateralForce, hit.point, ForceMode.Force); // Прикладываем боковую силу.
                // Вращение колеса для анимации: угловая скорость = линейная / радиус.
                _spin[i] += fwdSpeed / WheelRadius * dt; // Накапливаем угол (рад).
            }
            // Помощь рулю: небольшой момент вокруг нормали, чтобы фургон охотнее поворачивал на низкой гравитации.
            if (groundedCount > 0) // Только когда есть сцепление.
            {
                float speedFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / 3f); // На месте не крутимся.
                _rb.AddTorque(up * (_steer * (forwardSpeed >= -0.1f ? 1f : -1f) * speedFactor * 5200f), ForceMode.Force); // Момент рыскания.
            }
        }

        // После физики обновляем визуальные колёса: ставим их в точку контакта + радиус и крутим.
        void LateUpdate()
        {
            if (World == null || World.Planet == null || _rb == null) return; // Мир не готов.
            Vector3 up = LunarMath.Up(transform.position, World.Planet.Center); // Нормаль планеты.
            Vector3 fwd = LunarMath.Tangent(transform.forward, up).normalized; // Передний вектор.
            for (int i = 0; i < 4; i++) // По колёсам.
            {
                if (_wheels[i] == null) continue; // На всякий случай.
                Vector3 mount = transform.TransformPoint(_mounts[i]); // Точка крепления.
                Vector3 wheelForward = Quaternion.AngleAxis(i < 2 ? _steerSmooth : 0f, up) * fwd; // Направление передних колёс.
                if (_grounded[i] && Physics.Raycast(mount, -up, out RaycastHit hit, SuspensionRest, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) // Если колесо на земле.
                {
                    _wheels[i].position = hit.point + up * WheelRadius; // Центр колеса — на радиусе над землёй.
                }
                else // В воздухе.
                {
                    _wheels[i].position = mount - up * (SuspensionRest - WheelRadius); // Просто висит на максимальном отбое.
                }
                _wheels[i].rotation = Quaternion.LookRotation(wheelForward, up) * Quaternion.Euler(_spin[i] * Mathf.Rad2Deg, 0f, 0f); // Ориентация + вращение вокруг оси.
            }
        }
    }
}
