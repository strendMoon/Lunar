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
        Transform _wheelTilt; // Наклонный узел рулевой колонки (в его локальных осях считаются точки хвата).
        Transform _driveArmsRoot; // Контейнер рук водителя на руле (виден только за рулём).
        readonly DriveArm[] _driveArms = new DriveArm[2]; // Левая и правая руки водителя.
        Camera _cockpitCamera; // Камера водителя.
        Camera[] _mirrorCameras = new Camera[3]; // Камеры зеркал.
        RenderTexture[] _mirrorTextures = new RenderTexture[3]; // Текстуры зеркал.
        Mesh[] _mirrorScreenMeshes = new Mesh[3]; // Меши экранов зеркал (с развёрнутыми по X UV).
        Material[] _mirrorScreenMats = new Material[3]; // Материалы экранов зеркал.

        // Рука водителя на руле: сегменты, кисть и состояние перехвата (hand-over-hand).
        class DriveArm
        {
            public Transform Upper, Forearm, Elbow, Cuff, Hand; // Верхняя часть, предплечье, локоть, манжета, кисть.
            public float Offset; // Текущее угловое смещение хвата от базового положения (для перехвата).
            public float ReGripFrom, ReGripTo, ReGripT, ReGripDur; // Анимация перехвата: от/к, прогресс 0..1, длительность.
        }
        bool _drivingViewActive; // Активен ли вид из кабины.
        public bool DrivingViewActive => _drivingViewActive; // Публичное чтение.

        // --- Радио ---
        AudioSource _radioSource; // Источник.
        readonly AudioClip[] _radioClips = new AudioClip[2]; // Тишина FM, Волна 666.
        int _radioStation; // 0 выкл, 1/2 станции.

        // Создаёт фургон: визуал, физику, ступени, зеркала, радио.
        public static VanRig Create(Transform parent, WorldBootstrap world, Vector3 worldPos, Vector3 up, Vector3 forward)
        {
            GameObject root = new GameObject("LunarHauler"); // Корневой объект (экспедиционный луноход «Полярный»).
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

        // Строит экспедиционный луноход «Полярный» — оригинальный дизайн (холодный серо-синий композит, графитовая броня, ледяные синие и жёлтые акценты).
        // Компоновка, проём, посадка, зеркала и камера сохранены — меняется только внешний вид и палитра, чтобы не повторять облик RV из RV There Yet.
        void BuildVisuals()
        {
            Transform visual = RuntimeKit.Child("Visual", transform, Vector3.zero); // Контейнер визуала.
            Material hull = RuntimeKit.Lit("HxHull", new Color(0.50f, 0.57f, 0.63f), 0.35f, 0.38f); // Холодный серо-синий композит корпуса.
            Material hullLight = RuntimeKit.Lit("HxHullLight", new Color(0.78f, 0.82f, 0.85f), 0.25f, 0.34f); // Светлые накладки.
            Material armor = RuntimeKit.Lit("HxArmor", new Color(0.13f, 0.16f, 0.20f), 0.45f, 0.32f); // Графитовая броня.
            Material accent = RuntimeKit.Lit("HxAccent", new Color(0.08f, 0.58f, 0.74f), 0.35f, 0.42f, new Color(0.04f, 0.28f, 0.38f)); // Ледяной синий акцент.
            Material yellow = RuntimeKit.Lit("HxHazard", new Color(0.96f, 0.72f, 0.16f), 0.15f, 0.35f, new Color(0.30f, 0.20f, 0.03f)); // Спасательный жёлтый.
            Material dark = RuntimeKit.Lit("HxDark", new Color(0.05f, 0.06f, 0.08f), 0.25f, 0.25f); // Пластик/резина.
            Material metal = RuntimeKit.Lit("HxMetal", new Color(0.66f, 0.70f, 0.74f), 0.70f, 0.42f); // Металл.
            Material interior = RuntimeKit.Lit("HxInterior", new Color(0.15f, 0.18f, 0.22f), 0.25f, 0.32f); // Тёмный композит салона.
            Material panel = RuntimeKit.Lit("HxPanel", new Color(0.60f, 0.65f, 0.68f), 0.30f, 0.36f); // Светлые панели салона.
            Material seatMat = RuntimeKit.Lit("HxSeat", new Color(0.08f, 0.34f, 0.43f), 0.05f, 0.28f); // Бирюзовые сиденья.
            Material glass = RuntimeKit.Lit("HxGlass", new Color(0.02f, 0.06f, 0.10f), 0.55f, 0.86f); // Тёмное стекло.
            Material warmLight = RuntimeKit.Lit("HxHeadlight", new Color(1f, 0.92f, 0.78f), 0f, 0.3f, new Color(1.7f, 1.25f, 0.75f)); // Тёплые белые фары.
            Material cyanGlow = RuntimeKit.Lit("HxLed", new Color(0.40f, 0.92f, 1f), 0f, 0.35f, new Color(0.45f, 1.3f, 1.7f)); // Светодиоды и подсветка.
            Material tailMat = RuntimeKit.Lit("HxTail", new Color(0.85f, 0.10f, 0.08f), 0f, 0.3f, new Color(1.0f, 0.05f, 0.03f)); // Задние фонари.
            Material solar = RuntimeKit.Lit("HxSolar", new Color(0.03f, 0.06f, 0.16f), 0.55f, 0.86f); // Солнечные панели.
            Material deck = RuntimeKit.Lit("HxDeck", new Color(0.12f, 0.14f, 0.17f), 0.25f, 0.25f); // Пол.

            // --- Несущий корпус: пол, крыша, борта ниже окон. Габариты и дверной проём z 0.17…1.83 — как раньше, механика не меняется ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Floor", visual, new Vector3(0f, 0.90f, -0.35f), new Vector3(2.56f, 0.10f, 7.5f), deck, Layers.Van, false); // Пол (верх на 0.95).
            RuntimeKit.Primitive(PrimitiveType.Cube, "Roof", visual, new Vector3(0f, 3.31f, -0.25f), new Vector3(2.72f, 0.12f, 7.7f), hull, Layers.Van, false); // Крыша (низ ~3.25).
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofArmor", visual, new Vector3(0f, 3.385f, -0.25f), new Vector3(2.50f, 0.035f, 7.3f), armor, Layers.Van, false); // Тёмная бронеплита поверх крыши.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LeftLower", visual, new Vector3(-1.33f, 1.40f, -0.25f), new Vector3(0.09f, 0.90f, 7.6f), hull, Layers.Van, false); // Левый борт ниже окон.
            // Правый борт ниже окон разбит на две части: между ними — реальный дверной проём, ничто не перекрывает вход.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightLowerFront", visual, new Vector3(1.33f, 1.40f, 2.69f), new Vector3(0.09f, 0.90f, 1.72f), hull, Layers.Van, false); // Правый борт впереди двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightLowerRear", visual, new Vector3(1.33f, 1.40f, -1.94f), new Vector3(0.09f, 0.90f, 4.22f), hull, Layers.Van, false); // Правый борт позади двери.

            // --- Бортовая броня и светящиеся линии: графитовый «подол», ледяная синяя полоса, светлая жилка ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorL", visual, new Vector3(-1.385f, 1.10f, -0.25f), new Vector3(0.03f, 0.28f, 7.5f), armor, Layers.Van, false); // Броня слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorRFront", visual, new Vector3(1.385f, 1.10f, 2.69f), new Vector3(0.03f, 0.28f, 1.72f), armor, Layers.Van, false); // Броня справа впереди двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ArmorRRear", visual, new Vector3(1.385f, 1.10f, -1.94f), new Vector3(0.03f, 0.28f, 4.22f), armor, Layers.Van, false); // Броня справа позади двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "AccentL", visual, new Vector3(-1.392f, 1.36f, -0.25f), new Vector3(0.028f, 0.075f, 7.42f), accent, Layers.Van, false); // Синяя полоса слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "AccentRFront", visual, new Vector3(1.392f, 1.36f, 2.69f), new Vector3(0.028f, 0.075f, 1.72f), accent, Layers.Van, false); // Синяя полоса справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "AccentRRear", visual, new Vector3(1.392f, 1.36f, -1.94f), new Vector3(0.028f, 0.075f, 4.22f), accent, Layers.Van, false); // Синяя полоса справа сзади.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TrimL", visual, new Vector3(-1.39f, 1.46f, -0.25f), new Vector3(0.024f, 0.028f, 7.3f), hullLight, Layers.Van, false); // Светлая жилка слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TrimRFront", visual, new Vector3(1.39f, 1.46f, 2.69f), new Vector3(0.024f, 0.028f, 1.72f), hullLight, Layers.Van, false); // Светлая жилка справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TrimRRear", visual, new Vector3(1.39f, 1.46f, -1.94f), new Vector3(0.024f, 0.028f, 4.22f), hullLight, Layers.Van, false); // Светлая жилка справа сзади.
            // Тёмные уплотнители под окнами.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SealL", visual, new Vector3(-1.382f, 1.855f, -0.25f), new Vector3(0.03f, 0.04f, 7.55f), armor, Layers.Van, false); // Уплотнитель слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SealRFront", visual, new Vector3(1.382f, 1.855f, 2.69f), new Vector3(0.03f, 0.04f, 1.72f), armor, Layers.Van, false); // Уплотнитель справа спереди.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SealRRear", visual, new Vector3(1.382f, 1.855f, -1.94f), new Vector3(0.03f, 0.04f, 4.22f), armor, Layers.Van, false); // Уплотнитель справа сзади.

            // Верхние балки крыши и стойки (геометрия окон и дверного проёма сохранена).
            RuntimeKit.Primitive(PrimitiveType.Cube, "LeftRoofRail", visual, new Vector3(-1.33f, 3.12f, -0.25f), new Vector3(0.09f, 0.16f, 7.6f), hull, Layers.Van, false); // Левая балка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RightRoofRail", visual, new Vector3(1.33f, 3.12f, -0.25f), new Vector3(0.09f, 0.16f, 7.6f), hull, Layers.Van, false); // Правая балка (над дверью тоже).
            float py = 2.52f, ph = 1.36f; // Центр и высота стоек (от 1.84 до 3.20).
            foreach (float side in new[] { -1.33f, 1.33f }) // Стойки слева и справа.
            {
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarA", visual, new Vector3(side, py, 3.52f), new Vector3(0.09f, ph, 0.16f), hull, Layers.Van, false); // Передняя.
                if (side < 0f) // Слева — три промежуточные/задние.
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarB_L", visual, new Vector3(side, py, 1.50f), new Vector3(0.09f, ph, 0.12f), hull, Layers.Van, false); // Средняя левая.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarC_L", visual, new Vector3(side, py, -1.25f), new Vector3(0.09f, ph, 0.12f), hull, Layers.Van, false); // Задняя левая.
                }
                else // Справа — стойки по краям дверного проёма и задняя.
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarDoorFront", visual, new Vector3(side, py, 1.88f), new Vector3(0.09f, ph, 0.10f), hull, Layers.Van, false); // Передний край двери.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarDoorRear", visual, new Vector3(side, py, 0.12f), new Vector3(0.09f, ph, 0.10f), hull, Layers.Van, false); // Задний край двери.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "PillarC_R", visual, new Vector3(side, py, -1.25f), new Vector3(0.09f, ph, 0.12f), hull, Layers.Van, false); // Задняя правая.
                }
                RuntimeKit.Primitive(PrimitiveType.Cube, "PillarD", visual, new Vector3(side, py, -3.97f), new Vector3(0.09f, ph, 0.16f), hull, Layers.Van, false); // Задняя угловая.
            }

            // --- Задняя часть: бронепанель с круглым иллюминатором-люком, вертикальные фонари, буфер и жёлтые маркеры ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearMain", visual, new Vector3(0f, 2.54f, -4.02f), new Vector3(2.62f, 1.36f, 0.09f), hull, Layers.Van, false); // Верхняя часть задней стенки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearLower", visual, new Vector3(0f, 1.36f, -4.02f), new Vector3(2.62f, 1.00f, 0.09f), armor, Layers.Van, false); // Нижняя бронеплита.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearHatch", visual, new Vector3(0f, 2.45f, -4.075f), new Vector3(1.05f, 1.05f, 0.055f), armor, Layers.Van, false); // Плита люка.
            Mesh rearHatchRing = BuildTorusMesh(0.40f, 0.045f, 28, 8); // Обод люка.
            HxTorus("RearHatchRing", visual, rearHatchRing, metal, new Vector3(0f, 2.45f, -4.11f), Vector3.zero); // Металлический обод.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "RearPorthole", visual, new Vector3(0f, 2.45f, -4.105f), new Vector3(0.64f, 0.03f, 0.64f), glass, Layers.Van, false, 0.8f, new Vector3(90f, 0f, 0f)); // Стекло иллюминатора.
            Mesh rearGlowRing = BuildTorusMesh(0.29f, 0.018f, 24, 8); // Световое кольцо люка.
            HxTorus("RearPortholeRing", visual, rearGlowRing, cyanGlow, new Vector3(0f, 2.45f, -4.14f), Vector3.zero); // Синее кольцо.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearHazardL", visual, new Vector3(-0.80f, 2.45f, -4.075f), new Vector3(0.07f, 0.82f, 0.02f), yellow, Layers.Van, false); // Жёлтая стойка слева от люка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearHazardR", visual, new Vector3(0.80f, 2.45f, -4.075f), new Vector3(0.07f, 0.82f, 0.02f), yellow, Layers.Van, false); // Жёлтая стойка справа от люка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailL", visual, new Vector3(-1.12f, 1.48f, -4.075f), new Vector3(0.11f, 0.56f, 0.04f), tailMat, Layers.Van, false); // Левый вертикальный фонарь.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TailR", visual, new Vector3(1.12f, 1.48f, -4.075f), new Vector3(0.11f, 0.56f, 0.04f), tailMat, Layers.Van, false); // Правый вертикальный фонарь.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearMarkerL", visual, new Vector3(-1.12f, 1.86f, -4.075f), new Vector3(0.11f, 0.07f, 0.03f), yellow, Layers.Van, false); // Верхний жёлтый маркер слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearMarkerR", visual, new Vector3(1.12f, 1.86f, -4.075f), new Vector3(0.11f, 0.07f, 0.03f), yellow, Layers.Van, false); // Верхний жёлтый маркер справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperRear", visual, new Vector3(0f, 0.92f, -4.24f), new Vector3(2.74f, 0.26f, 0.16f), armor, Layers.Van, false); // Задний силовой буфер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearBumperStripeL", visual, new Vector3(-0.72f, 0.92f, -4.33f), new Vector3(0.46f, 0.06f, 0.02f), yellow, Layers.Van, false); // Жёлтая полоса на буфере слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RearBumperStripeR", visual, new Vector3(0.72f, 0.92f, -4.33f), new Vector3(0.46f, 0.06f, 0.02f), yellow, Layers.Van, false); // Жёлтая полоса на буфере справа.

            // --- Передняя часть: тяжёлый «носовой» модуль, силовой бампер с трубчатым отбойником, круглые фары с синими кольцами и LED-балка ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "NoseLower", visual, new Vector3(0f, 1.28f, 3.94f), new Vector3(2.60f, 0.72f, 0.86f), armor, Layers.Van, false); // Нижняя графитовая часть носа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "NoseUpper", visual, new Vector3(0f, 1.80f, 3.84f), new Vector3(2.50f, 0.42f, 0.72f), hull, Layers.Van, false); // Верхняя часть носа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "NoseSlope", visual, new Vector3(0f, 2.03f, 3.86f), new Vector3(2.46f, 0.06f, 0.66f), hullLight, Layers.Van, false, 0.3f, new Vector3(-12f, 0f, 0f)); // Светлая наклонная накладка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BumperFront", visual, new Vector3(0f, 0.92f, 4.38f), new Vector3(2.74f, 0.28f, 0.22f), armor, Layers.Van, false); // Передний силовой буфер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TowHookL", visual, new Vector3(-0.86f, 0.92f, 4.50f), new Vector3(0.16f, 0.10f, 0.06f), yellow, Layers.Van, false); // Жёлтая буксирная проушина слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TowHookR", visual, new Vector3(0.86f, 0.92f, 4.50f), new Vector3(0.16f, 0.10f, 0.06f), yellow, Layers.Van, false); // Жёлтая буксирная проушина справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrontBumperStripe", visual, new Vector3(0f, 1.005f, 4.495f), new Vector3(1.30f, 0.03f, 0.02f), yellow, Layers.Van, false); // Тонкая жёлтая полоса буфера.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BullBarTop", visual, new Vector3(0f, 1.80f, 4.52f), new Vector3(0.10f, 1.28f, 0.10f), metal, Layers.Van, false, 0.45f, new Vector3(0f, 0f, 90f)); // Верхняя труба отбойника.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BullBarBottom", visual, new Vector3(0f, 1.24f, 4.52f), new Vector3(0.10f, 1.28f, 0.10f), metal, Layers.Van, false, 0.45f, new Vector3(0f, 0f, 90f)); // Нижняя труба отбойника.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BullBarPostL", visual, new Vector3(-0.62f, 1.52f, 4.50f), new Vector3(0.07f, 0.66f, 0.07f), metal, Layers.Van, false); // Вертикальная стойка отбойника слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BullBarPostR", visual, new Vector3(0.62f, 1.52f, 4.50f), new Vector3(0.07f, 0.66f, 0.07f), metal, Layers.Van, false); // Вертикальная стойка отбойника справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Grille", visual, new Vector3(0f, 1.64f, 4.37f), new Vector3(1.24f, 0.34f, 0.06f), dark, Layers.Van, false); // Тёмная решётка.
            for (int i = 0; i < 3; i++) // Три металлические ламели решётки.
                RuntimeKit.Primitive(PrimitiveType.Cube, "GrilleSlat" + i, visual, new Vector3(0f, 1.56f + i * 0.08f, 4.405f), new Vector3(1.08f, 0.026f, 0.03f), metal, Layers.Van, false); // Ламель.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "HeadlightL", visual, new Vector3(-0.95f, 1.64f, 4.37f), new Vector3(0.32f, 0.04f, 0.32f), warmLight, Layers.Van, false, 0.35f, new Vector3(90f, 0f, 0f)); // Левая круглая фара.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "HeadlightR", visual, new Vector3(0.95f, 1.64f, 4.37f), new Vector3(0.32f, 0.04f, 0.32f), warmLight, Layers.Van, false, 0.35f, new Vector3(90f, 0f, 0f)); // Правая круглая фара.
            Mesh lampRing = BuildTorusMesh(0.175f, 0.024f, 24, 8); // Кольцо вокруг фары.
            HxTorus("HeadlightRingL", visual, lampRing, cyanGlow, new Vector3(-0.95f, 1.64f, 4.42f), Vector3.zero); // Синее кольцо левой фары.
            HxTorus("HeadlightRingR", visual, lampRing, cyanGlow, new Vector3(0.95f, 1.64f, 4.42f), Vector3.zero); // Синее кольцо правой фары.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrontMarkerL", visual, new Vector3(-1.16f, 1.98f, 3.58f), new Vector3(0.14f, 0.055f, 0.04f), yellow, Layers.Van, false); // Жёлтый габарит слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FrontMarkerR", visual, new Vector3(1.16f, 1.98f, 3.58f), new Vector3(0.14f, 0.055f, 0.04f), yellow, Layers.Van, false); // Жёлтый габарит справа.
            // Светодиодная балка на крыше кабины (снаружи; камера водителя смотрит под неё).
            RuntimeKit.Primitive(PrimitiveType.Cube, "LightBarHousing", visual, new Vector3(0f, 3.38f, 3.56f), new Vector3(1.60f, 0.10f, 0.12f), armor, Layers.Van, false); // Корпус балки.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LightBarLed", visual, new Vector3(0f, 3.38f, 3.63f), new Vector3(1.36f, 0.045f, 0.035f), cyanGlow, Layers.Van, false); // Синие светодиоды.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LightBarLegL", visual, new Vector3(-0.72f, 3.31f, 3.56f), new Vector3(0.07f, 0.12f, 0.08f), armor, Layers.Van, false); // Кронштейн слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "LightBarLegR", visual, new Vector3(0.72f, 3.31f, 3.56f), new Vector3(0.07f, 0.12f, 0.08f), armor, Layers.Van, false); // Кронштейн справа.

            // --- Приборная панель (низкая — дорога хорошо видна) в холодной палитре, с синей подсветкой ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Dashboard", visual, new Vector3(0f, 2.02f, 3.08f), new Vector3(2.5f, 0.3f, 0.58f), interior, Layers.Van, false); // Панель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashTop", visual, new Vector3(0f, 2.19f, 3.0f), new Vector3(2.56f, 0.07f, 0.72f), armor, Layers.Van, false); // Верхняя накладка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashAmbient", visual, new Vector3(0f, 2.075f, 2.78f), new Vector3(2.15f, 0.022f, 0.022f), cyanGlow, Layers.Van, false); // Синяя линия подсветки панели.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashPanelR", visual, new Vector3(1.02f, 2.02f, 2.78f), new Vector3(0.42f, 0.17f, 0.05f), panel, Layers.Van, false); // Светлая накладка пассажирской стороны.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RadioBox", visual, new Vector3(0.42f, 2.04f, 2.78f), new Vector3(0.36f, 0.16f, 0.08f), armor, Layers.Van, false); // Радио.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RadioDisplay", visual, new Vector3(0.42f, 2.045f, 2.73f), new Vector3(0.22f, 0.06f, 0.012f), cyanGlow, Layers.Van, false); // Синий дисплей радио.
            RuntimeKit.Primitive(PrimitiveType.Cube, "GloveBox", visual, new Vector3(-0.95f, 2.0f, 2.76f), new Vector3(0.55f, 0.2f, 0.06f), panel, Layers.Van, false); // Светлый бардачок.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DashButtonRow", visual, new Vector3(0.42f, 1.93f, 2.74f), new Vector3(0.30f, 0.025f, 0.02f), yellow, Layers.Van, false); // Жёлтый ряд аварийных тумблеров.

            // --- Сиденья и жилой отсек: бирюзовые кресла, светлый композит, гравитационный столик, кухня-камбуз ---
            BuildSeat(visual, "DriverSeat", new Vector3(-0.68f, 1.28f, 2.05f), seatMat, armor); // Водитель.
            BuildSeat(visual, "PassengerSeat", new Vector3(0.68f, 1.28f, 2.05f), seatMat, armor); // Передний пассажир.
            BuildSeat(visual, "RearSeatLeft", new Vector3(-0.62f, 1.28f, -0.45f), seatMat, armor); // Заднее левое.
            BuildSeat(visual, "RearSeatRight", new Vector3(0.62f, 1.28f, -0.45f), seatMat, armor); // Заднее правое.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "TableLeg", visual, new Vector3(0f, 1.24f, -1.65f), new Vector3(0.16f, 0.30f, 0.16f), metal, Layers.Van, false); // Ножка стола.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TableTop", visual, new Vector3(0f, 1.56f, -1.65f), new Vector3(1.35f, 0.07f, 0.85f), panel, Layers.Van, false); // Светлая столешница.
            RuntimeKit.Primitive(PrimitiveType.Cube, "TableInset", visual, new Vector3(0f, 1.60f, -1.65f), new Vector3(1.2f, 0.012f, 0.72f), accent, Layers.Van, false); // Синяя вставка столешницы.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Kitchen", visual, new Vector3(-0.68f, 1.55f, -3.15f), new Vector3(1.08f, 1.2f, 0.85f), interior, Layers.Van, false); // Тумба камбуза.
            RuntimeKit.Primitive(PrimitiveType.Cube, "KitchenTop", visual, new Vector3(-0.68f, 2.17f, -3.15f), new Vector3(1.16f, 0.08f, 0.92f), HxCabinetTop(), Layers.Van, false); // Металлическая столешница камбуза.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Sink", visual, new Vector3(-0.85f, 2.215f, -3.12f), new Vector3(0.46f, 0.025f, 0.38f), metal, Layers.Van, false); // Раковина.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Stove", visual, new Vector3(-0.32f, 2.215f, -3.20f), new Vector3(0.36f, 0.025f, 0.32f), dark, Layers.Van, false); // Плитка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoCrate", visual, new Vector3(0.68f, 1.55f, -3.15f), new Vector3(0.95f, 1.2f, 0.85f), panel, Layers.Van, false); // Светлый шкаф-контейнер.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoLid", visual, new Vector3(0.68f, 2.17f, -3.15f), new Vector3(1.02f, 0.07f, 0.92f), accent, Layers.Van, false); // Синяя крышка-столешница.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoHandle", visual, new Vector3(0.68f, 1.55f, -2.71f), new Vector3(0.24f, 0.06f, 0.04f), metal, Layers.Van, false); // Ручка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CargoLatch", visual, new Vector3(0.68f, 1.76f, -2.70f), new Vector3(0.16f, 0.045f, 0.04f), yellow, Layers.Van, false); // Жёлтый замок-защёлка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinet", visual, new Vector3(-1.12f, 2.96f, -2.1f), new Vector3(0.36f, 0.42f, 2.4f), interior, Layers.Van, false); // Верхние шкафчики.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinetDoor1", visual, new Vector3(-0.93f, 2.96f, -1.55f), new Vector3(0.025f, 0.34f, 0.5f), panel, Layers.Van, false); // Светлая дверца.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinetDoor2", visual, new Vector3(-0.93f, 2.96f, -2.6f), new Vector3(0.025f, 0.34f, 0.5f), panel, Layers.Van, false); // Светлая дверца.
            RuntimeKit.Primitive(PrimitiveType.Cube, "UpperCabinetLed", visual, new Vector3(-0.93f, 2.74f, -2.1f), new Vector3(0.025f, 0.022f, 2.3f), cyanGlow, Layers.Van, false); // Синяя подсветка под шкафчиками.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CeilingLightL", visual, new Vector3(-0.55f, 3.235f, -0.8f), new Vector3(0.05f, 0.025f, 4.6f), cyanGlow, Layers.Van, false); // Потолочный светильник слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "CeilingLightR", visual, new Vector3(0.55f, 3.235f, -0.8f), new Vector3(0.05f, 0.025f, 4.6f), cyanGlow, Layers.Van, false); // Потолочный светильник справа.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Threshold", visual, new Vector3(1.29f, 0.97f, 1.0f), new Vector3(0.22f, 0.04f, 1.5f), metal, Layers.Van, false); // Металлический порожек.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorMat", visual, new Vector3(0.98f, 0.96f, 1.0f), new Vector3(0.5f, 0.015f, 1.2f), armor, Layers.Van, false); // Тёмный коврик.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorMatStripeL", visual, new Vector3(0.86f, 0.969f, 1.0f), new Vector3(0.05f, 0.008f, 1.14f), yellow, Layers.Van, false); // Жёлтая полоса коврика.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorMatStripeR", visual, new Vector3(1.10f, 0.969f, 1.0f), new Vector3(0.05f, 0.008f, 1.14f), yellow, Layers.Van, false); // Жёлтая полоса коврика.

            // --- Круглый руль как в обычной машине: гладкий тор + три спицы + жёлтая ступица; наклон к водителю 20° ---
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
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Hub", wheelPivot, new Vector3(0f, 0f, 0.01f), new Vector3(0.14f, 0.05f, 0.14f), yellow, Layers.Van, false, 0.3f, new Vector3(90f, 0f, 0f)); // Круглая жёлтая ступица (ось вдоль Z).
            RuntimeKit.Primitive(PrimitiveType.Cube, "SteeringColumn", visual, new Vector3(-0.68f, 2.23f, 2.88f), new Vector3(0.10f, 0.10f, 0.66f), armor, Layers.Van, false, 0.25f, new Vector3(-20f, 0f, 0f)); // Колонка от панели к рулю.
            _steeringWheel = wheelPivot; // Запоминаем пивот.
            _wheelTilt = wheelTilt; // Запоминаем наклонный узел (для расчёта хвата на ободе).
            BuildDriveArms(visual, seatMat, hullLight, yellow, armor); // Настоящие руки водителя на руле (видны только за рулём).

            // --- Боковая сдвижная дверь в новой палитре: светлый композит, графитовая броня, синяя полоса, жёлтый маркер ---
            Transform door = RuntimeKit.Child("SideDoor", visual, new Vector3(1.345f, 2.03f, 1.0f)); // Центр дверного проёма.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorLower", door, new Vector3(0f, -0.72f, 0f), new Vector3(0.08f, 0.60f, 1.66f), hull, Layers.Van, false); // Нижняя часть.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorArmor", door, new Vector3(0.052f, -0.84f, 0f), new Vector3(0.025f, 0.26f, 1.64f), armor, Layers.Van, false); // Графитовая броня двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorAccent", door, new Vector3(0.058f, -0.69f, 0f), new Vector3(0.024f, 0.075f, 1.60f), accent, Layers.Van, false); // Синяя полоса двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorTrim", door, new Vector3(0.058f, -0.58f, 0f), new Vector3(0.020f, 0.028f, 1.50f), hullLight, Layers.Van, false); // Светлая жилка двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorGlass", door, new Vector3(0f, 0.10f, 0f), new Vector3(0.05f, 0.92f, 1.32f), glass, Layers.Van, false); // Большое окно.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorGlassSill", door, new Vector3(0.045f, -0.37f, 0f), new Vector3(0.022f, 0.02f, 1.34f), cyanGlow, Layers.Van, false); // Синяя подсветка под окном.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorTop", door, new Vector3(0f, 0.93f, 0f), new Vector3(0.08f, 0.24f, 1.66f), hull, Layers.Van, false); // Верх.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorTopAccent", door, new Vector3(0.052f, 0.86f, 0f), new Vector3(0.024f, 0.05f, 1.58f), accent, Layers.Van, false); // Синяя полоса над окном.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorHandle", door, new Vector3(0.075f, -0.22f, -0.58f), new Vector3(0.05f, 0.07f, 0.26f), yellow, Layers.Van, false); // Жёлтая ручка двери.
            RuntimeKit.Primitive(PrimitiveType.Cube, "DoorHazard", door, new Vector3(0.06f, -0.56f, 0.64f), new Vector3(0.03f, 0.10f, 0.18f), yellow, Layers.Van, false); // Жёлтый маркер у кромки двери.
            _sideDoor = door; // Запоминаем.

            // --- Зеркала: салонное на ножке к верхней балке, боковые на кронштейнах к передним стойкам (геометрия сохранена) ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "WindshieldHeader", visual, new Vector3(0f, 3.14f, 3.53f), new Vector3(2.66f, 0.14f, 0.14f), hull, Layers.Van, false); // Балка между передними стойками.
            MirrorHousing(visual, "InteriorMirrorHousing", new Vector3(0f, 2.99f, 3.40f), new Vector3(0.48f, 0.14f, 0.05f)); // Салонное.
            RuntimeKit.Primitive(PrimitiveType.Cube, "InteriorMirrorBracket", visual, new Vector3(0f, 3.07f, 3.42f), new Vector3(0.06f, 0.16f, 0.06f), armor, Layers.Van, false); // Ножка от корпуса к балке.
            MirrorHousing(visual, "MirrorLeftHousing", new Vector3(-1.72f, 2.52f, 3.45f), new Vector3(0.32f, 0.22f, 0.06f)); // Левое.
            MirrorHousing(visual, "MirrorRightHousing", new Vector3(1.72f, 2.52f, 3.45f), new Vector3(0.32f, 0.22f, 0.06f)); // Правое.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorArmL", visual, new Vector3(-1.53f, 2.52f, 3.45f), new Vector3(0.36f, 0.05f, 0.06f), armor, Layers.Van, false); // Кронштейн левого к стойке.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MirrorArmR", visual, new Vector3(1.53f, 2.52f, 3.45f), new Vector3(0.36f, 0.05f, 0.06f), armor, Layers.Van, false); // Кронштейн правого.

            // --- Крыша: солнечные панели, центральная силовая балка, сенсорный купол и два орбитальных двигателя ---
            for (int side = -1; side <= 1; side += 2) // Левая и правая солнечные батареи.
            {
                float sx = side * 0.66f; // Центр панели по X.
                RuntimeKit.Primitive(PrimitiveType.Cube, "SolarFrame" + (side < 0 ? "L" : "R"), visual, new Vector3(sx, 3.405f, 0.10f), new Vector3(1.08f, 0.06f, 3.25f), armor, Layers.Van, false); // Рама панели.
                RuntimeKit.Primitive(PrimitiveType.Cube, "SolarPanel" + (side < 0 ? "L" : "R"), visual, new Vector3(sx, 3.445f, 0.10f), new Vector3(1.00f, 0.035f, 3.10f), solar, Layers.Van, false, 0.6f, new Vector3(0f, 0f, -side * 3f)); // Тёмно-синяя панель с лёгким наклоном.
                RuntimeKit.Primitive(PrimitiveType.Cube, "SolarLed" + (side < 0 ? "L" : "R"), visual, new Vector3(side * 0.20f, 3.472f, 0.10f), new Vector3(0.025f, 0.012f, 3.00f), cyanGlow, Layers.Van, false); // Синяя линия по внутреннему краю.
                for (int i = 0; i < 3; i++) // Три поперечины-сетки на панели.
                    RuntimeKit.Primitive(PrimitiveType.Cube, $"SolarGrid{(side < 0 ? "L" : "R")}{i}", visual, new Vector3(sx, 3.475f - i * 0.001f, -0.9f + i * 1.0f), new Vector3(0.96f, 0.012f, 0.03f), armor, Layers.Van, false); // Сетка панели.
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofSpine", visual, new Vector3(0f, 3.43f, 1.25f), new Vector3(0.26f, 0.10f, 2.35f), armor, Layers.Van, false); // Центральная балка между панелями.
            RuntimeKit.Primitive(PrimitiveType.Cube, "RoofSpineLed", visual, new Vector3(0f, 3.485f, 1.25f), new Vector3(0.045f, 0.015f, 2.05f), cyanGlow, Layers.Van, false); // Синяя линия на балке.
            // Сенсорный купол на короткой мачте (спереди справа).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "SensorBase", visual, new Vector3(0.80f, 3.405f, 2.70f), new Vector3(0.28f, 0.05f, 0.28f), armor, Layers.Van, false); // Основание датчика.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "SensorMast", visual, new Vector3(0.80f, 3.52f, 2.70f), new Vector3(0.07f, 0.18f, 0.07f), metal, Layers.Van, false); // Мачта.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "SensorOrb", visual, new Vector3(0.80f, 3.72f, 2.70f), new Vector3(0.34f, 0.26f, 0.34f), glass, Layers.Van, false, 0.8f); // Стеклянный купол сенсора.
            Mesh sensorRing = BuildTorusMesh(0.172f, 0.016f, 24, 8); // Кольцо вокруг купола.
            HxTorus("SensorOrbRing", visual, sensorRing, cyanGlow, new Vector3(0.80f, 3.72f, 2.70f), new Vector3(90f, 0f, 0f)); // Горизонтальное синее кольцо.
            // Орбитальный двигатель: две цилиндрические ёмкости с жёлтыми бандажами и соплами (вместо бака-коробки).
            RuntimeKit.Primitive(PrimitiveType.Cube, "OrbitalBase", visual, new Vector3(0f, 3.44f, -2.45f), new Vector3(1.55f, 0.12f, 1.55f), armor, Layers.Van, false); // Плита крепления двигателя.
            Mesh podBand = BuildTorusMesh(0.235f, 0.026f, 24, 8); // Бандаж на ёмкости.
            Mesh podGlow = BuildTorusMesh(0.155f, 0.020f, 24, 8); // Световое кольцо сопла.
            for (int side = -1; side <= 1; side += 2) // Две ёмкости слева и справа.
            {
                string s = side < 0 ? "L" : "R"; // Суффикс имени.
                float px = side * 0.42f; // Смещение по X.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "OrbitalTank" + s, visual, new Vector3(px, 3.64f, -2.42f), new Vector3(0.46f, 0.74f, 0.46f), hullLight, Layers.Van, false, 0.45f, new Vector3(90f, 0f, 0f)); // Цилиндрическая ёмкость вдоль Z.
                HxTorus("OrbitalBand" + s + "A", visual, podBand, yellow, new Vector3(px, 3.64f, -2.04f), Vector3.zero); // Жёлтый бандаж передний.
                HxTorus("OrbitalBand" + s + "B", visual, podBand, yellow, new Vector3(px, 3.64f, -2.80f), Vector3.zero); // Жёлтый бандаж задний.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Nozzle" + s, visual, new Vector3(px, 3.64f, -3.25f), new Vector3(0.36f, 0.16f, 0.36f), armor, Layers.Van, false, 0.5f, new Vector3(90f, 0f, 0f)); // Сопло.
                HxTorus("NozzleGlow" + s, visual, podGlow, cyanGlow, new Vector3(px, 3.64f, -3.42f), Vector3.zero); // Синее кольцо сопла.
            }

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
            _cockpitCamera.cullingMask &= ~(1 << Layers.Preview); // Служебную сцену предпросмотра не рисуем.
            _cockpitCamera.enabled = false; // Только за рулём.

            // --- Колёса: тёмная шина, металлический диск, светящееся синее кольцо и жёлтая ступица ---
            Mesh wheelRing = BuildTorusMesh(0.325f, 0.03f, 32, 8); // Кольцо диска (общее для всех колёс).
            for (int i = 0; i < 4; i++) // Четыре колеса.
            {
                Transform pivot = RuntimeKit.Child($"Wheel{i}", transform, _mounts[i] - new Vector3(0f, 0.45f, 0f)); // Пивот (позицию ставит LateUpdate).
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Tire", pivot, Vector3.zero, new Vector3(WheelRadius * 2f, 0.12f, WheelRadius * 2f), dark, Layers.Van, false, 0.15f, new Vector3(0f, 0f, 90f)); // Шина.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "RimDisc", pivot, Vector3.zero, new Vector3(0.72f, 0.14f, 0.72f), metal, Layers.Van, false, 0.5f, new Vector3(0f, 0f, 90f)); // Металлический диск.
                HxTorus("RimRingOut", pivot, wheelRing, cyanGlow, new Vector3(0.125f, 0f, 0f), new Vector3(0f, 90f, 0f)); // Синее кольцо снаружи.
                HxTorus("RimRingIn", pivot, wheelRing, cyanGlow, new Vector3(-0.125f, 0f, 0f), new Vector3(0f, 90f, 0f)); // Синее кольцо с внутренней стороны.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "HubCap", pivot, Vector3.zero, new Vector3(0.26f, 0.17f, 0.26f), yellow, Layers.Van, false, 0.35f, new Vector3(0f, 0f, 90f)); // Жёлтая ступица.
                _wheels[i] = pivot; // Запоминаем.
            }
            RuntimeKit.SetLayer(transform.gameObject, Layers.Van); // Всё на слой фургона.
            _cockpitCamera.gameObject.layer = 0; // Камере слой не важен.
        }

        // Создаёт две руки водителя (верхняя часть, предплечье, локоть, манжета, кисть) — они не привязаны жёстко к рулю, а каждый кадр ставятся IK по точкам хвата на ободе.
        void BuildDriveArms(Transform visual, Material sleeve, Material glove, Material cuff, Material joint)
        {
            _driveArmsRoot = RuntimeKit.Child("DriverArms", visual, Vector3.zero); // Контейнер рук в локальных координатах фургона.
            for (int i = 0; i < 2; i++) // Левая (0) и правая (1) руки.
            {
                string s = i == 0 ? "L" : "R"; // Суффикс имени.
                DriveArm a = new DriveArm(); // Новая рука.
                a.Upper = RuntimeKit.Primitive(PrimitiveType.Cylinder, "DriveUpper" + s, _driveArmsRoot, Vector3.zero, new Vector3(0.12f, 0.35f, 0.12f), sleeve, Layers.Van, false, 0.35f).transform; // Верхняя часть рукава.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "DriveUpperStripe" + s, a.Upper, Vector3.zero, new Vector3(1.05f, 0.34f, 1.05f), cuff, Layers.Van, false, 0.35f); // Цветная вставка-манжета на плече (дочерняя, масштабируется вместе с рукавом).
                a.Forearm = RuntimeKit.Primitive(PrimitiveType.Cylinder, "DriveForearm" + s, _driveArmsRoot, Vector3.zero, new Vector3(0.10f, 0.35f, 0.10f), sleeve, Layers.Van, false, 0.35f).transform; // Предплечье.
                a.Elbow = RuntimeKit.Primitive(PrimitiveType.Sphere, "DriveElbow" + s, _driveArmsRoot, Vector3.zero, new Vector3(0.135f, 0.13f, 0.135f), joint, Layers.Van, false, 0.3f).transform; // Локтевой сустав.
                a.Cuff = RuntimeKit.Primitive(PrimitiveType.Cylinder, "DriveCuff" + s, _driveArmsRoot, Vector3.zero, new Vector3(0.13f, 0.03f, 0.13f), cuff, Layers.Van, false, 0.4f).transform; // Жёлтая манжета у кисти.
                a.Hand = RuntimeKit.Primitive(PrimitiveType.Sphere, "DriveHand" + s, _driveArmsRoot, Vector3.zero, new Vector3(0.15f, 0.12f, 0.16f), glove, Layers.Van, false, 0.32f).transform; // Кисть в перчатке.
                _driveArms[i] = a; // Запоминаем руку.
            }
            _driveArmsRoot.gameObject.SetActive(false); // Пока водитель не за рулём — рук на руле не видно.
        }

        // Сбрасывает руки в исходный хват (10 и 2 часа) — вызывается при каждой посадке за руль.
        void ResetDriveArms()
        {
            for (int i = 0; i < _driveArms.Length; i++) // По обеим рукам.
            {
                DriveArm a = _driveArms[i]; // Текущая рука.
                if (a == null) continue; // Не создана.
                a.Offset = 0f; a.ReGripFrom = 0f; a.ReGripTo = 0f; a.ReGripT = 0f; a.ReGripDur = 0f; // Исходное состояние без перехвата.
            }
        }

        // Запускает перехват: кисть отпускает обод, по дуге переходит в новую точку и снова берётся за руль.
        static void StartReGrip(DriveArm a, float targetOffset)
        {
            a.ReGripFrom = a.Offset; // Откуда едем.
            a.ReGripTo = targetOffset; // Куда перехватываем.
            a.ReGripT = 0f; // Прогресс в начале.
            a.ReGripDur = 0.22f; // Длительность перехвата, с.
        }

        // Ставит цилиндрический сегмент руки между точками a и b (в локальных координатах фургона).
        static void SetArmSegment(Transform segment, Vector3 a, Vector3 b, float thickness)
        {
            if (segment == null) return; // Нет сегмента.
            Vector3 delta = b - a; // Вектор от начала к концу.
            float len = delta.magnitude; // Длина сегмента.
            if (len < 1e-4f) return; // Вырожденный случай.
            segment.localPosition = (a + b) * 0.5f; // Середина отрезка.
            segment.localRotation = Quaternion.FromToRotation(Vector3.up, delta / len); // Ось Y цилиндра — вдоль руки.
            segment.localScale = new Vector3(thickness, len * 0.5f + thickness * 0.35f, thickness); // Диаметр и половина длины (цилиндр Unity имеет высоту 2).
        }

        // Каждый кадр рассчитывает хват рук на ободе с перехватом (hand-over-hand) и двухзвенную IK рук от плеч к кистям.
        void UpdateDriveArms(float dt)
        {
            if (_driveArmsRoot == null || _wheelTilt == null || !_driveArmsRoot.gameObject.activeInHierarchy) return; // Руки видны только за рулём.
            const float phiDeg = 140f; // Полный угол поворота руля в градусах (совпадает с _steeringWheel.localRotation).
            const float gripRadius = 0.240f; // Радиус хвата на ободе (чуть снаружи центра обода).
            const float regripShift = 115f; // На сколько градусов кисть перехватывает при достижении предела.
            const float upperLen = 0.35f, foreLen = 0.35f; // Длины звеньев руки для IK.
            float spinDeg = -_steer * phiDeg; // Текущий угол поворота руля: вправо — по часовой стрелке (минус вокруг Z).
            for (int i = 0; i < 2; i++) // Левая и правая руки.
            {
                DriveArm a = _driveArms[i]; // Текущая рука.
                if (a == null || a.Hand == null) continue; // Не создана.
                float baseAngle = i == 0 ? 145f : 35f; // Исходный хват: левая на 10 часов, правая на 2 часа.
                float minAngle = i == 0 ? 70f : -25f; // Нижний предел угла хвата.
                float maxAngle = i == 0 ? 205f : 110f; // Верхний предел угла хвата.
                // 1) Анимация уже идущего перехвата.
                if (a.ReGripDur > 0f) // Перехват активен.
                {
                    a.ReGripT += dt / a.ReGripDur; // Прогресс.
                    if (a.ReGripT >= 1f) { a.ReGripT = 1f; a.ReGripDur = 0f; a.Offset = a.ReGripTo; } // Перехват завершён — кисть снова на ободе.
                    else { float k = a.ReGripT * a.ReGripT * (3f - 2f * a.ReGripT); a.Offset = Mathf.Lerp(a.ReGripFrom, a.ReGripTo, k); } // Плавная дуга.
                }
                else // Перехват не идёт — проверяем, не пора ли перехватить.
                {
                    float raw = baseAngle + spinDeg + a.Offset; // Текущий угол хвата на ободе.
                    if (raw > maxAngle) StartReGrip(a, a.Offset - regripShift); // Ключ ушёл слишком далеко — перехватываем ниже.
                    else if (raw < minAngle) StartReGrip(a, a.Offset + regripShift); // Ключ ушёл слишком далеко — перехватываем выше.
                }
                float angle = baseAngle + spinDeg + a.Offset; // Итоговый угол хвата.
                float lift = a.ReGripDur > 0f ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(a.ReGripT)) * 0.085f : 0f; // Во время перехвата кисть приподнимается к водителю (локальная -Z руля).
                float rad = angle * Mathf.Deg2Rad; // Угол в радианах.
                Vector3 rimLocal = new Vector3(Mathf.Cos(rad) * gripRadius, Mathf.Sin(rad) * gripRadius, -lift); // Точка на ободе в осях wheelTilt.
                Vector3 handPos = _driveArmsRoot.InverseTransformPoint(_wheelTilt.TransformPoint(rimLocal)); // Точка хвата в локальных осях контейнера рук (не мировых!).
                // 2) Плечо водителя (чуть ниже и позади камеры, по краям сиденья).
                Vector3 shoulder = new Vector3(-0.68f + (i == 0 ? -0.28f : 0.28f), 2.22f, 2.02f); // Левое/правое плечо.
                // 3) Двухзвенная IK: находим локоть, отведённый наружу и вниз.
                Vector3 toHand = handPos - shoulder; // Вектор плечо → кисть.
                float dist = toHand.magnitude; // Расстояние до кисти.
                float d = Mathf.Clamp(dist, Mathf.Abs(upperLen - foreLen) + 0.04f, upperLen + foreLen - 0.015f); // Ограничиваем достижимостью.
                Vector3 dir = toHand / Mathf.Max(dist, 1e-4f); // Единичное направление.
                float along = (upperLen * upperLen - foreLen * foreLen + d * d) / (2f * d); // Проекция локтя на направление.
                float height = Mathf.Sqrt(Mathf.Max(0f, upperLen * upperLen - along * along)); // Высота изгиба.
                Vector3 bend = new Vector3(i == 0 ? -0.75f : 0.75f, -0.65f, 0f); // Локти наружу и вниз.
                bend = Vector3.ProjectOnPlane(bend, dir); // Перпендикулярно направлению руки.
                if (bend.sqrMagnitude < 1e-4f) bend = Vector3.ProjectOnPlane(Vector3.down, dir); // Запасной вариант.
                bend.Normalize(); // Нормируем.
                Vector3 elbow = shoulder + dir * along + bend * height; // Позиция локтя.
                // 4) Ставим сегменты руки, локоть, манжету и кисть.
                SetArmSegment(a.Upper, shoulder, elbow, 0.12f); // Верхняя часть рукава.
                SetArmSegment(a.Forearm, elbow, handPos, 0.105f); // Предплечье.
                if (a.Elbow != null) { a.Elbow.localPosition = elbow; a.Elbow.localRotation = Quaternion.identity; } // Локтевой сустав.
                Vector3 foreDir = (handPos - elbow).normalized; // Направление предплечья.
                if (a.Cuff != null) { a.Cuff.localPosition = Vector3.Lerp(elbow, handPos, 0.82f); a.Cuff.localRotation = Quaternion.FromToRotation(Vector3.up, foreDir); a.Cuff.localScale = new Vector3(0.135f, 0.035f, 0.135f); } // Манжета у запястья.
                if (a.Hand != null) { Vector3 towardDriver = _driveArmsRoot.InverseTransformVector(_wheelTilt.TransformDirection(new Vector3(0f, 0f, -0.025f))); a.Hand.localPosition = handPos + towardDriver; a.Hand.rotation = _wheelTilt.rotation * Quaternion.Euler(0f, 0f, angle); a.Hand.localScale = new Vector3(0.15f, 0.12f, 0.16f); } // Кисть на ободе, развёрнута по касательной (мировой поворот руля).
            }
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
            Material stepMat = RuntimeKit.Lit("HxStepAlu", new Color(0.52f, 0.56f, 0.60f), 0.60f, 0.38f); // Холодный алюминий.
            Material gripMat = RuntimeKit.Lit("HxStepGrip", new Color(0.08f, 0.09f, 0.11f), 0.2f, 0.3f); // Тёмные противоскользящие полосы.
            Material noseMat = RuntimeKit.Lit("HxStepNose", new Color(0.96f, 0.72f, 0.16f), 0.15f, 0.35f, new Color(0.30f, 0.20f, 0.03f)); // Жёлтая спасательная кромка.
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
            float hidden = 1f - _stepsExtend; // 0 — лестница выдвинута, 1 — полностью убрана.
            float slide = 1.56f * hidden; // Убираем ступени глубже под кузов (порожек уходит к центру салона).
            float drop = 0.09f * hidden; // И опускаем их ниже уровня пола, чтобы убранный порожек не накладывался на пол (z-fighting).
            _stairsRoot.SetPositionAndRotation(transform.TransformPoint(new Vector3(-slide, -drop, 0f)), transform.rotation); // Позиция с учётом выдвижения и уборки.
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
        void BuildMirrors()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit"); // Unlit для экранов.
            if (unlit == null) unlit = Shader.Find("Sprites/Default"); // Запасной.
            Vector3[] camPos = { new Vector3(0f, 3.05f, -4.35f), new Vector3(-1.95f, 2.4f, -4.45f), new Vector3(1.95f, 2.4f, -4.45f) }; // Задняя, левая, правая.
            Vector3[] camEuler = { new Vector3(8f, 180f, 0f), new Vector3(8f, 202f, 0f), new Vector3(8f, 158f, 0f) }; // Назад.
            // Экраны стоят ровно на передних (обращённых к водителю) плоскостях корпусов зеркал.
            Vector3[] screenPos = { new Vector3(0f, 2.99f, 3.368f), new Vector3(-1.72f, 2.52f, 3.412f), new Vector3(1.72f, 2.52f, 3.412f) }; // Экраны (салонный — перед передней гранью корпуса 3.375, иначе корпус его закрывал).
            Vector2[] screenSize = { new Vector2(0.42f, 0.10f), new Vector2(0.26f, 0.16f), new Vector2(0.26f, 0.16f) }; // Ширина и высота экранов.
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
                cam.cullingMask &= ~(1 << Layers.Preview); // Служебную сцену предпросмотра не рисуем.
                cam.fieldOfView = i == 0 ? 62f : 70f; // Обзор.
                cam.nearClipPlane = 0.1f; cam.farClipPlane = 9000f; // Плоскости.
                cam.depth = -5; // Не влияет на основной рендер.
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
            if (_driveArmsRoot != null) _driveArmsRoot.gameObject.SetActive(active); // Руки на руле видны только за рулём.
            if (active) { _manualDoorOpen = false; SideDoorClosed = true; _doorHold = 0f; ResetDriveArms(); } // За рулём дверь и ступени убираются, руки в исходном хвате.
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
            UpdateDriveArms(Time.deltaTime); // Руки водителя на руле: хват, перехват и IK (после поворота руля в Update).
        }
    }
}
