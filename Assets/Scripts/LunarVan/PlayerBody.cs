using System.Collections.Generic; // List для деталей экипировки.
using UnityEngine; // Unity API: Transform, PrimitiveType, Quaternion.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Типовой персонаж-космонавт из примитивов: используется как тело игрока от первого лица
    /// (видны ноги, руки и корпус при взгляде вниз) и как модель для предпросмотра в рюкзаке.
    /// Визуал частей экипировки (шлем, куртка, штаны, ботинки, рюкзак с баллонами) переключается методом SetEquipment.
    /// </summary>
    public class PlayerBody : MonoBehaviour
    {
        Transform _headRoot; // Контейнер головы (скрывается в виде от первого лица, чтобы не перекрывать камеру).
        Transform _helmetRoot, _bareHeadRoot; // Группы внутри головы: шлем и «голова без шлема» (для превью).
        readonly List<GameObject> _jacketParts = new List<GameObject>(); // Детали куртки-скафандра.
        readonly List<GameObject> _pantsParts = new List<GameObject>(); // Детали штанов.
        readonly List<GameObject> _shoesParts = new List<GameObject>(); // Детали обуви.
        readonly List<GameObject> _backpackParts = new List<GameObject>(); // Детали рюкзака с баллонами.
        bool _eqHelmet = true, _eqJacket = true, _eqPants = true, _eqShoes = true, _eqBackpack = true; // Текущее состояние экипировки.
        bool _eqInit; // Применялись ли уже настройки экипировки.
        Transform _armL, _armR, _elbowL, _elbowR; // Руки: плечевые и локтевые пивоты.
        Transform _rightHandSocket; // Кость правой кисти (ThirdPersonHandSocket крепится сюда, v0.22).
        Animator _animator; // Animator персонажа (Blend Tree VelocityX/VelocityZ + Jump/Land, v0.22).
        int _jumpTriggers, _landTriggers; // Счётчики отправленных триггеров (для тестов/отладки).
        float _lastVelocityX, _lastVelocityZ; // Последние переданные параметры скорости (для сети/тестов).
        Transform _legL, _legR, _kneeL, _kneeR; // Ноги: тазобедренные и коленные пивоты.
        Quaternion _armLBase, _armRBase, _legLBase, _legRBase; // Базовые позы конечностей (лёгкий разворот в стороны).
        bool _firstPerson; // Текущий режим отображения (true — камера в голове, голову прячем).
        float _walkPhase; // Фаза шага для покачивания рук и ног.
        float _smoothedSpeed; // Сглаженная скорость для амплитуды шага.

        // Создаёт модель персонажа: parent — куда прицепить, name — имя объекта, preview — полная модель для рюкзака, layer — слой отрисовки.
        public static PlayerBody Create(Transform parent, string name, bool preview, int layer = 0)
        {
            GameObject go = new GameObject(name); // Корневой объект тела (позиция = ноги).
            go.transform.SetParent(parent, false); // В родителя без сдвига.
            PlayerBody body = go.AddComponent<PlayerBody>(); // Компонент-логика.
            body.Build(preview, layer); // Собираем геометрию.
            if (layer != 0) RuntimeKit.SetLayer(go, layer); // При необходимости переносим всё дерево на слой (например, Preview=30).
            return body; // Готово.
        }

        // Строит типового космонавта: светлый комбинезон, тёмные вставки, бирюзовые и жёлтые акценты, шлем со стеклом.
        void Build(bool preview, int layer)
        {
            Material suit = RuntimeKit.Lit("CharSuit", new Color(0.62f, 0.68f, 0.72f), 0.15f, 0.32f); // Светлый серо-голубой комбинезон (базовый слой).
            Material suitDark = RuntimeKit.Lit("CharSuitDark", new Color(0.13f, 0.16f, 0.20f), 0.30f, 0.30f); // Графитовые вставки.
            Material accent = RuntimeKit.Lit("CharAccent", new Color(0.08f, 0.58f, 0.74f), 0.35f, 0.42f, new Color(0.04f, 0.28f, 0.38f)); // Бирюзовый акцент.
            Material yellow = RuntimeKit.Lit("CharHazard", new Color(0.96f, 0.72f, 0.16f), 0.15f, 0.35f, new Color(0.30f, 0.20f, 0.03f)); // Жёлтый акцент.
            Material glove = RuntimeKit.Lit("CharGlove", new Color(0.20f, 0.23f, 0.27f), 0.20f, 0.30f); // Тёмные перчатки.
            Material pack = RuntimeKit.Lit("CharPack", new Color(0.33f, 0.38f, 0.43f), 0.35f, 0.36f); // Рюкзак жизнеобеспечения.
            Material visor = RuntimeKit.Lit("CharVisor", new Color(0.02f, 0.06f, 0.12f), 0.70f, 0.90f, new Color(0.03f, 0.12f, 0.20f)); // Тёмное стекло визора.
            Material led = RuntimeKit.Lit("CharLed", new Color(0.40f, 0.92f, 1f), 0f, 0.35f, new Color(0.45f, 1.3f, 1.7f)); // Светодиоды.
            Material jacketMat = RuntimeKit.Lit("CharJacket", new Color(0.20f, 0.31f, 0.40f), 0.28f, 0.34f); // Куртка-скафандр (тёмный бронекомпозит).
            Material jacketTrim = RuntimeKit.Lit("CharJacketTrim", new Color(0.94f, 0.52f, 0.22f), 0.15f, 0.35f); // Оранжевая отделка куртки.
            Material pantsMat = RuntimeKit.Lit("CharPants", new Color(0.17f, 0.23f, 0.34f), 0.20f, 0.32f); // Штаны скафандра.
            Material skin = RuntimeKit.Lit("CharSkin", new Color(0.86f, 0.68f, 0.56f), 0.0f, 0.30f); // Лицо без шлема (для превью).
            Material hair = RuntimeKit.Lit("CharHair", new Color(0.16f, 0.12f, 0.10f), 0.0f, 0.25f); // Волосы.

            // --- Таз, пояс, корпус (базовый комбинезон) ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Pelvis", transform, new Vector3(0f, 0.98f, 0f), new Vector3(0.42f, 0.22f, 0.28f), suitDark, layer, false); // Таз.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Belt", transform, new Vector3(0f, 1.06f, 0f), new Vector3(0.46f, 0.08f, 0.31f), suitDark, layer, false); // Пояс.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Buckle", transform, new Vector3(0f, 1.06f, 0.165f), new Vector3(0.10f, 0.055f, 0.025f), yellow, layer, false); // Жёлтая пряжка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Torso", transform, new Vector3(0f, 1.30f, 0f), new Vector3(0.52f, 0.46f, 0.32f), suit, layer, false); // Корпус (базовый комбинезон).

            // --- Куртка-скафандр (снимается в герметичной кабине): внешняя оболочка, нагрудная панель, полоса, воротник ---
            _jacketParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "JacketShell", transform, new Vector3(0f, 1.30f, 0f), new Vector3(0.565f, 0.50f, 0.37f), jacketMat, layer, false)); // Внешняя оболочка куртки.
            _jacketParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "JacketHem", transform, new Vector3(0f, 1.065f, 0f), new Vector3(0.585f, 0.055f, 0.385f), suitDark, layer, false)); // Нижний пояс куртки.
            _jacketParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "JacketCollar", transform, new Vector3(0f, 1.555f, 0f), new Vector3(0.36f, 0.075f, 0.30f), suitDark, layer, false)); // Воротник.
            _jacketParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "ChestPlate", transform, new Vector3(0f, 1.33f, 0.195f), new Vector3(0.38f, 0.27f, 0.055f), suitDark, layer, false)); // Нагрудная панель.
            _jacketParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "ChestStripe", transform, new Vector3(0f, 1.33f, 0.228f), new Vector3(0.27f, 0.055f, 0.018f), accent, layer, false)); // Бирюзовая полоса.
            _jacketParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "JacketZip", transform, new Vector3(0f, 1.30f, 0.232f), new Vector3(0.035f, 0.44f, 0.014f), jacketTrim, layer, false)); // Оранжевая молния по центру.
            for (int side = -1; side <= 1; side += 2) // Наплечники и боковые карманы куртки.
            {
                _jacketParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "JacketShoulder" + (side < 0 ? "L" : "R"), transform, new Vector3(side * 0.36f, 1.50f, 0f), new Vector3(0.22f, 0.13f, 0.26f), jacketMat, layer, false, 0.3f)); // Наплечник.
                _jacketParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "JacketPocket" + (side < 0 ? "L" : "R"), transform, new Vector3(side * 0.29f, 1.13f, 0.11f), new Vector3(0.12f, 0.12f, 0.16f), jacketTrim, layer, false)); // Карман.
            }

            // --- Рюкзак жизнеобеспечения с двумя баллонами (снимается вместе со слотом рюкзака) ---
            _backpackParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "Backpack", transform, new Vector3(0f, 1.32f, -0.26f), new Vector3(0.44f, 0.50f, 0.22f), pack, layer, false)); // Рюкзак.
            _backpackParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "BackpackLed", transform, new Vector3(0f, 1.47f, -0.375f), new Vector3(0.26f, 0.035f, 0.015f), led, layer, false)); // Синяя полоска на рюкзаке.
            for (int side = -1; side <= 1; side += 2) // Два баллона жизнеобеспечения за спиной.
            {
                _backpackParts.Add(RuntimeKit.Primitive(PrimitiveType.Cylinder, "Tank" + (side < 0 ? "L" : "R"), transform, new Vector3(side * 0.14f, 1.27f, -0.385f), new Vector3(0.11f, 0.28f, 0.11f), suitDark, layer, false, 0.35f)); // Баллон.
                _backpackParts.Add(RuntimeKit.Primitive(PrimitiveType.Cylinder, "TankCap" + (side < 0 ? "L" : "R"), transform, new Vector3(side * 0.14f, 1.555f, -0.385f), new Vector3(0.105f, 0.025f, 0.105f), yellow, layer, false, 0.35f)); // Жёлтый колпачок баллона.
            }

            // --- Голова: шея + группа шлема + «голова без шлема» (для превью, когда шлем снят) ---
            _headRoot = RuntimeKit.Child("HeadRoot", transform, new Vector3(0f, 1.55f, 0f)); // Контейнер головы.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "NeckRing", _headRoot, new Vector3(0f, 0.01f, 0f), new Vector3(0.32f, 0.035f, 0.32f), suitDark, layer, false, 0.35f); // Воротник-кольцо (часть комбинезона).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Neck", _headRoot, new Vector3(0f, 0.04f, 0f), new Vector3(0.16f, 0.07f, 0.16f), suitDark, layer, false); // Шея.
            _helmetRoot = RuntimeKit.Child("HelmetGroup", _headRoot, Vector3.zero); // Группа шлема (видна, когда надет шлем).
            RuntimeKit.Primitive(PrimitiveType.Sphere, "Helmet", _helmetRoot, new Vector3(0f, 0.20f, 0f), new Vector3(0.34f, 0.36f, 0.35f), suit, layer, false, 0.45f); // Шлем.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "Visor", _helmetRoot, new Vector3(0f, 0.20f, 0.13f), new Vector3(0.26f, 0.20f, 0.14f), visor, layer, false, 0.85f); // Визор.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HelmetStripe", _helmetRoot, new Vector3(0f, 0.365f, 0.02f), new Vector3(0.10f, 0.022f, 0.30f), yellow, layer, false); // Жёлтая полоса сверху шлема.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "LampL", _helmetRoot, new Vector3(-0.17f, 0.31f, 0.05f), new Vector3(0.075f, 0.06f, 0.075f), led, layer, false); // Фонарь слева.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "LampR", _helmetRoot, new Vector3(0.17f, 0.31f, 0.05f), new Vector3(0.075f, 0.06f, 0.075f), led, layer, false); // Фонарь справа.
            _bareHeadRoot = RuntimeKit.Child("BareHead", _headRoot, Vector3.zero); // Голова без шлема (видна в превью, если шлем снят).
            RuntimeKit.Primitive(PrimitiveType.Sphere, "HeadSkin", _bareHeadRoot, new Vector3(0f, 0.19f, 0.01f), new Vector3(0.26f, 0.30f, 0.27f), skin, layer, false, 0.35f); // Лицо.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "Hair", _bareHeadRoot, new Vector3(0f, 0.28f, -0.02f), new Vector3(0.275f, 0.18f, 0.275f), hair, layer, false); // Волосы.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "EarL", _bareHeadRoot, new Vector3(-0.13f, 0.19f, 0.0f), new Vector3(0.055f, 0.08f, 0.06f), skin, layer, false); // Ухо слева.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "EarR", _bareHeadRoot, new Vector3(0.13f, 0.19f, 0.0f), new Vector3(0.055f, 0.08f, 0.06f), skin, layer, false); // Ухо справа.
            _firstPerson = false; // По умолчанию полная модель (превью); PlayerRig включит первый вид.
            _headRoot.gameObject.SetActive(preview); // В рюкзаке модель полная; в мире PlayerRig скроет голову для вида от первого лица.

            // --- Руки: плечевой пивот, верхняя часть, локтевой пивот, предплечье с манжетой и перчаткой ---
            (_armL, _elbowL) = BuildArm("ArmL", -1f, suit, suitDark, glove, accent, layer); // Левая рука.
            (_armR, _elbowR) = BuildArm("ArmR", 1f, suit, suitDark, glove, accent, layer); // Правая рука.
            _armLBase = Quaternion.Euler(0f, 0f, -6f); // Левая рука чуть отведена в сторону.
            _armRBase = Quaternion.Euler(0f, 0f, 6f); // Правая рука чуть отведена в сторону.
            _armL.localRotation = _armLBase; // Применяем базу.
            _armR.localRotation = _armRBase; // Применяем базу.

            // --- Ноги: тазобедренный пивот, бедро, колено, голень и ботинок ---
            (_legL, _kneeL) = BuildLeg("LegL", -1f, suit, suitDark, accent, yellow, layer); // Левая нога.
            (_legR, _kneeR) = BuildLeg("LegR", 1f, suit, suitDark, accent, yellow, layer); // Правая нога.
            _legLBase = Quaternion.Euler(0f, 0f, -2f); // Левая нога чуть в сторону.
            _legRBase = Quaternion.Euler(0f, 0f, 2f); // Правая нога чуть в сторону.
            _legL.localRotation = _legLBase; // Применяем базу.
            _legR.localRotation = _legRBase; // Применяем базу.
            // Штаны (съёмные накладки на бёдра и голени) и ботинки (съёмные детали) — крепятся к пивотам ног, чтобы двигаться при ходьбе.
            BuildLegEquipment(_legL, _kneeL, "L", pantsMat, jacketTrim, layer); // Штаны и ботинки левой ноги.
            BuildLegEquipment(_legR, _kneeR, "R", pantsMat, jacketTrim, layer); // Штаны и ботинки правой ноги.
            _rightHandSocket = RuntimeKit.Child("HandSocket", _elbowR, new Vector3(0f, -0.38f, 0.07f)); // Кость правой кисти для 3D-предмета в руке.
            _rightHandSocket.localRotation = Quaternion.Euler(-12f, -8f, 0f); // Предмет направлен вперёд/чуть вверх.
            _eqInit = false; // Экипировка применится при первом вызове SetEquipment (или сразу — все детали включены).
            ApplyEquipment(); // Применяем текущее состояние (всё надето).
            // Animator Controller (v0.22): Blend Tree движения + Jump/Land. Если ассет не найден — остаётся процедурный fallback Animate.
            _animator = gameObject.AddComponent<Animator>(); // Компонент Animator.
            RuntimeAnimatorController ctrl = Resources.Load<RuntimeAnimatorController>("Prototype/Anim/PlayerLocomotion"); // Контроллер из Resources.
            if (ctrl != null) { _animator.runtimeAnimatorController = ctrl; _animator.applyRootMotion = false; _animator.updateMode = AnimatorUpdateMode.Normal; _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; } // Подключаем контроллер.
            else Debug.LogWarning("[LunarVan] Animator Controller Prototype/Anim/PlayerLocomotion не найден — используется процедурная анимация."); // Диагностика.
        }

        // Добавляет съёмные детали штанов и запоминает ботинки для конкретной ноги (крепятся к пивотам, чтобы двигаться при ходьбе).
        void BuildLegEquipment(Transform hip, Transform knee, string side, Material pantsMat, Material jacketTrim, int layer)
        {
            _pantsParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "PantsThigh" + side, hip, new Vector3(0f, -0.225f, 0f), new Vector3(0.215f, 0.44f, 0.215f), pantsMat, layer, false)); // Штанина (бедро).
            _pantsParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "PantsShin" + side, knee, new Vector3(0f, -0.22f, 0f), new Vector3(0.185f, 0.42f, 0.185f), pantsMat, layer, false)); // Штанина (голень).
            _pantsParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "PantsStripe" + side, hip, new Vector3(0f, -0.225f, 0.111f), new Vector3(0.05f, 0.36f, 0.012f), jacketTrim, layer, false)); // Оранжевая полоса-лампас.
            Transform boot = knee.Find("Leg" + side + "Boot"); // Ботинок (создан в BuildLeg).
            Transform toe = knee.Find("Leg" + side + "BootToe"); // Носок ботинка.
            if (boot != null) _shoesParts.Add(boot.gameObject); // Запоминаем ботинок.
            if (toe != null) _shoesParts.Add(toe.gameObject); // Запоминаем носок.
        }

        // Строит руку и возвращает (плечевой пивот, локтевой пивот).
        (Transform pivot, Transform elbow) BuildArm(string n, float side, Material suit, Material suitDark, Material glove, Material accent, int layer)
        {
            Transform pivot = RuntimeKit.Child(n, transform, new Vector3(side * 0.35f, 1.45f, 0f)); // Плечевой сустав.
            RuntimeKit.Primitive(PrimitiveType.Sphere, n + "Shoulder", pivot, new Vector3(0f, 0.01f, 0f), new Vector3(0.20f, 0.17f, 0.22f), suitDark, layer, false); // Наплечник.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, n + "Upper", pivot, new Vector3(0f, -0.17f, 0f), new Vector3(0.15f, 0.17f, 0.15f), suit, layer, false, 0.32f); // Верхняя часть руки (длина 0,34).
            Transform elbow = RuntimeKit.Child(n + "Elbow", pivot, new Vector3(0f, -0.34f, 0f)); // Локтевой сустав.
            RuntimeKit.Primitive(PrimitiveType.Sphere, n + "ElbowCap", elbow, Vector3.zero, new Vector3(0.16f, 0.15f, 0.16f), suitDark, layer, false); // Локоть.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, n + "Forearm", elbow, new Vector3(0f, -0.16f, 0.02f), new Vector3(0.13f, 0.16f, 0.13f), suit, layer, false, 0.32f); // Предплечье.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, n + "Cuff", elbow, new Vector3(0f, -0.285f, 0.035f), new Vector3(0.15f, 0.03f, 0.15f), accent, layer, false, 0.40f); // Бирюзовая манжета.
            RuntimeKit.Primitive(PrimitiveType.Sphere, n + "Glove", elbow, new Vector3(0f, -0.36f, 0.04f), new Vector3(0.15f, 0.15f, 0.17f), glove, layer, false, 0.30f); // Перчатка.
            return (pivot, elbow); // Возвращаем пивоты.
        }

        // Строит ногу и возвращает (тазобедренный пивот, коленный пивот).
        (Transform pivot, Transform knee) BuildLeg(string n, float side, Material suit, Material suitDark, Material accent, Material yellow, int layer)
        {
            Transform pivot = RuntimeKit.Child(n, transform, new Vector3(side * 0.14f, 0.95f, 0f)); // Тазобедренный сустав.
            RuntimeKit.Primitive(PrimitiveType.Sphere, n + "Hip", pivot, Vector3.zero, new Vector3(0.20f, 0.18f, 0.22f), suitDark, layer, false); // Бедренный шарнир.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, n + "Thigh", pivot, new Vector3(0f, -0.225f, 0f), new Vector3(0.20f, 0.225f, 0.20f), suit, layer, false, 0.32f); // Бедро (длина 0,45).
            Transform knee = RuntimeKit.Child(n + "Knee", pivot, new Vector3(0f, -0.45f, 0f)); // Коленный сустав.
            RuntimeKit.Primitive(PrimitiveType.Cube, n + "KneePad", knee, new Vector3(0f, 0f, 0.085f), new Vector3(0.16f, 0.12f, 0.07f), accent, layer, false); // Бирюзовая наколенник-накладка.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, n + "Shin", knee, new Vector3(0f, -0.22f, 0f), new Vector3(0.17f, 0.22f, 0.17f), suit, layer, false, 0.32f); // Голень (длина 0,44).
            RuntimeKit.Primitive(PrimitiveType.Cube, n + "Boot", knee, new Vector3(0f, -0.43f, 0.055f), new Vector3(0.20f, 0.14f, 0.32f), suitDark, layer, false); // Ботинок.
            RuntimeKit.Primitive(PrimitiveType.Cube, n + "BootToe", knee, new Vector3(0f, -0.455f, 0.18f), new Vector3(0.18f, 0.035f, 0.08f), yellow, layer, false); // Жёлтый носок ботинка.
            return (pivot, knee); // Возвращаем пивоты.
        }

        // Переключает вид «от первого лица»: в нём прячем голову, чтобы камера не оказалась внутри шлема.
        public void SetFirstPerson(bool firstPerson)
        {
            if (_firstPerson == firstPerson && _headRoot != null) return; // Уже в нужном режиме.
            _firstPerson = firstPerson; // Запоминаем.
            ApplyEquipment(); // Обновляем видимость головы и групп экипировки.
        }

        // Задаёт, какие части экипировки визуально надеты (шлем, куртка, штаны, обувь, рюкзак с баллонами).
        public void SetEquipment(bool helmet, bool jacket, bool pants, bool shoes, bool backpack)
        {
            if (_eqInit && helmet == _eqHelmet && jacket == _eqJacket && pants == _eqPants && shoes == _eqShoes && backpack == _eqBackpack) return; // Ничего не изменилось.
            _eqHelmet = helmet; _eqJacket = jacket; _eqPants = pants; _eqShoes = shoes; _eqBackpack = backpack; _eqInit = true; // Запоминаем.
            ApplyEquipment(); // Применяем к деталям модели.
        }

        // Применяет текущее состояние экипировки к видимости групп и деталей.
        void ApplyEquipment()
        {
            if (_headRoot != null) _headRoot.gameObject.SetActive(!_firstPerson); // Голова видна только не в первом лице.
            if (_helmetRoot != null) _helmetRoot.gameObject.SetActive(_eqHelmet); // Шлем.
            if (_bareHeadRoot != null) _bareHeadRoot.gameObject.SetActive(!_eqHelmet); // Голова без шлема (в превью).
            SetParts(_jacketParts, _eqJacket); // Куртка.
            SetParts(_pantsParts, _eqPants); // Штаны.
            SetParts(_shoesParts, _eqShoes); // Обувь.
            SetParts(_backpackParts, _eqBackpack); // Рюкзак с баллонами.
        }

        // Включает/выключает список деталей экипировки.
        static void SetParts(List<GameObject> parts, bool on)
        {
            for (int i = 0; i < parts.Count; i++) if (parts[i] != null && parts[i].activeSelf != on) parts[i].SetActive(on); // Переключаем только при изменении.
        }

        // v0.22: обновляет Animator (VelocityX/VelocityZ, Sprint, IsGrounded, Jump/Land) и/или процедурный fallback.
        public void AnimateLocomotion(float velocityX, float velocityZ, float speed, bool grounded, bool sprint, bool justJumped, bool justLanded, float dt)
        {
            _lastVelocityX = velocityX; _lastVelocityZ = velocityZ; // Запоминаем параметры для сети/тестов.
            if (AnimatorReady) // Animator Controller доступен — он ведёт позы конечностей.
            {
                _animator.SetFloat("VelocityX", velocityX); _animator.SetFloat("VelocityZ", velocityZ); // Оси Blend Tree.
                _animator.SetBool("Sprint", sprint); _animator.SetBool("IsGrounded", grounded); // Спринт и опора.
                if (justJumped) { _animator.SetTrigger("Jump"); _jumpTriggers++; JumpAnimCount++; } // Триггер отрыва/полёта.
                if (justLanded) { _animator.SetTrigger("Land"); _landTriggers++; LandAnimCount++; } // Мягкое приземление.
                return; // Не перезаписываем позы процедурно (иначе «деревянный» конфликт с Animator).
            }
            AnimateProcedural(speed, grounded, dt); // Fallback без контроллера.
        }

        // Совместимый метод: анимирует процедурно (используется, если Animator Controller не назначен).
        public void Animate(float speed, bool grounded, float dt)
        {
            if (AnimatorReady) { AnimateLocomotion(0f, speed, speed, grounded, speed > 4.4f, false, false, dt); return; } // Через Animator.
            AnimateProcedural(speed, grounded, dt); // Процедурный fallback.
        }

        // Процедурная анимация рук/ног (fallback и для моделей без контроллера).
        void AnimateProcedural(float speed, bool grounded, float dt)
        {
            if (dt <= 0f) return; // На паузе ничего не меняем.
            float target = Mathf.Clamp01(speed / 4.0f); // Нормируем скорость к ходьбе 4 м/с.
            _smoothedSpeed = Mathf.MoveTowards(_smoothedSpeed, target, dt * 6f); // Плавно меняем амплитуду.
            if (_smoothedSpeed > 0.01f) _walkPhase += dt * (5f + 4f * _smoothedSpeed) * (grounded ? 1f : 0.5f); // Фаза шага.
            float swing = Mathf.Sin(_walkPhase) * 28f * _smoothedSpeed * (grounded ? 1f : 0.45f); // Амплитуда ног.
            float armSwing = Mathf.Sin(_walkPhase) * 22f * _smoothedSpeed * (grounded ? 1f : 0.6f); // Амплитуда рук.
            if (_legL != null) _legL.localRotation = _legLBase * Quaternion.Euler(-swing, 0f, 0f); // Левая нога вперёд-назад.
            if (_legR != null) _legR.localRotation = _legRBase * Quaternion.Euler(swing, 0f, 0f); // Правая нога в противофазе.
            if (_armL != null) _armL.localRotation = _armLBase * Quaternion.Euler(armSwing, 0f, 0f); // Левая рука в противофазе левой ноге.
            if (_armR != null) _armR.localRotation = _armRBase * Quaternion.Euler(-armSwing, 0f, 0f); // Правая рука в противофазе правой ноге.
            if (!grounded) // В прыжке слегка поджимаем ноги.
            {
                if (_legL != null) _legL.localRotation = _legLBase * Quaternion.Euler(-10f, 0f, 0f); // Левая чуть вперёд.
                if (_legR != null) _legR.localRotation = _legRBase * Quaternion.Euler(12f, 0f, 0f); // Правая чуть назад.
            }
        }

        // Публичные ссылки для тестов/диагностики визуала экипировки.
        public bool HelmetVisualActive => _helmetRoot != null && _helmetRoot.gameObject.activeSelf; // Виден ли шлем.
        public bool BareHeadVisualActive => _bareHeadRoot != null && _bareHeadRoot.gameObject.activeSelf && _headRoot != null && _headRoot.gameObject.activeSelf; // Видна ли голова без шлема.
        public bool JacketVisualActive => _jacketParts.Count > 0 && _jacketParts[0] != null && _jacketParts[0].activeSelf; // Видна ли куртка.
        public bool PantsVisualActive => _pantsParts.Count > 0 && _pantsParts[0] != null && _pantsParts[0].activeSelf; // Видны ли штаны.
        public bool ShoesVisualActive => _shoesParts.Count > 0 && _shoesParts[0] != null && _shoesParts[0].activeSelf; // Видна ли обувь.
        public bool BackpackVisualActive => _backpackParts.Count > 0 && _backpackParts[0] != null && _backpackParts[0].activeSelf; // Виден ли рюкзак.
        // --- v0.22: публичные ссылки/состояние Animator и кости руки для HandItemVisualizer ---
        public Animator AnimatorComponent => _animator; // Компонент Animator.
        public bool AnimatorReady => _animator != null && _animator.runtimeAnimatorController != null; // Назначен ли контроллер.
        public Transform RightHandSocket => _rightHandSocket; // Кость правой кисти для ThirdPersonHandSocket.
        public int JumpAnimCount { get; private set; } // Сколько раз отправлен триггер Jump.
        public int LandAnimCount { get; private set; } // Сколько раз отправлен триггер Land.
        public float LastVelocityX => _lastVelocityX; // Последний VelocityX.
        public float LastVelocityZ => _lastVelocityZ; // Последний VelocityZ.
    }
}
