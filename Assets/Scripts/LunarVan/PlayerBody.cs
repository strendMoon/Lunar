using UnityEngine; // Unity API: Transform, PrimitiveType, Quaternion.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Типовой персонаж-космонавт из примитивов (без кастомизации): используется как тело игрока от первого лица
    /// (видны ноги, руки и корпус при взгляде вниз) и как модель для предпросмотра в рюкзаке.
    /// </summary>
    public class PlayerBody : MonoBehaviour
    {
        Transform _headRoot; // Голова с шлемом (скрывается в виде от первого лица, чтобы не перекрывать камеру).
        Transform _armL, _armR, _elbowL, _elbowR; // Руки: плечевые и локтевые пивоты.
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
            Material suit = RuntimeKit.Lit("CharSuit", new Color(0.62f, 0.68f, 0.72f), 0.15f, 0.32f); // Светлый серо-голубой комбинезон.
            Material suitDark = RuntimeKit.Lit("CharSuitDark", new Color(0.13f, 0.16f, 0.20f), 0.30f, 0.30f); // Графитовые вставки.
            Material accent = RuntimeKit.Lit("CharAccent", new Color(0.08f, 0.58f, 0.74f), 0.35f, 0.42f, new Color(0.04f, 0.28f, 0.38f)); // Бирюзовый акцент.
            Material yellow = RuntimeKit.Lit("CharHazard", new Color(0.96f, 0.72f, 0.16f), 0.15f, 0.35f, new Color(0.30f, 0.20f, 0.03f)); // Жёлтый акцент.
            Material glove = RuntimeKit.Lit("CharGlove", new Color(0.20f, 0.23f, 0.27f), 0.20f, 0.30f); // Тёмные перчатки.
            Material pack = RuntimeKit.Lit("CharPack", new Color(0.33f, 0.38f, 0.43f), 0.35f, 0.36f); // Рюкзак жизнеобеспечения.
            Material visor = RuntimeKit.Lit("CharVisor", new Color(0.02f, 0.06f, 0.12f), 0.70f, 0.90f, new Color(0.03f, 0.12f, 0.20f)); // Тёмное стекло визора.
            Material led = RuntimeKit.Lit("CharLed", new Color(0.40f, 0.92f, 1f), 0f, 0.35f, new Color(0.45f, 1.3f, 1.7f)); // Светодиоды.

            // --- Таз, пояс, корпус, нагрудная панель и рюкзак ---
            RuntimeKit.Primitive(PrimitiveType.Cube, "Pelvis", transform, new Vector3(0f, 0.98f, 0f), new Vector3(0.42f, 0.22f, 0.28f), suitDark, layer, false); // Таз.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Belt", transform, new Vector3(0f, 1.06f, 0f), new Vector3(0.46f, 0.08f, 0.31f), suitDark, layer, false); // Пояс.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Buckle", transform, new Vector3(0f, 1.06f, 0.165f), new Vector3(0.10f, 0.055f, 0.025f), yellow, layer, false); // Жёлтая пряжка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Torso", transform, new Vector3(0f, 1.30f, 0f), new Vector3(0.52f, 0.46f, 0.32f), suit, layer, false); // Корпус.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ChestPlate", transform, new Vector3(0f, 1.33f, 0.17f), new Vector3(0.36f, 0.26f, 0.06f), suitDark, layer, false); // Нагрудная панель.
            RuntimeKit.Primitive(PrimitiveType.Cube, "ChestStripe", transform, new Vector3(0f, 1.33f, 0.205f), new Vector3(0.26f, 0.055f, 0.018f), accent, layer, false); // Бирюзовая полоса.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Backpack", transform, new Vector3(0f, 1.32f, -0.26f), new Vector3(0.44f, 0.50f, 0.22f), pack, layer, false); // Рюкзак.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BackpackLed", transform, new Vector3(0f, 1.47f, -0.375f), new Vector3(0.26f, 0.035f, 0.015f), led, layer, false); // Синяя полоска на рюкзаке.
            for (int side = -1; side <= 1; side += 2) // Два баллона жизнеобеспечения за спиной.
            {
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "Tank" + (side < 0 ? "L" : "R"), transform, new Vector3(side * 0.14f, 1.27f, -0.385f), new Vector3(0.11f, 0.28f, 0.11f), suitDark, layer, false, 0.35f); // Баллон.
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "TankCap" + (side < 0 ? "L" : "R"), transform, new Vector3(side * 0.14f, 1.555f, -0.385f), new Vector3(0.105f, 0.025f, 0.105f), yellow, layer, false, 0.35f); // Жёлтый колпачок.
            }

            // --- Голова в шлеме: скрывается в виде от первого лица, видна в предпросмотре рюкзака ---
            _headRoot = RuntimeKit.Child("HeadRoot", transform, new Vector3(0f, 1.55f, 0f)); // Контейнер головы.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "NeckRing", _headRoot, new Vector3(0f, 0.01f, 0f), new Vector3(0.32f, 0.035f, 0.32f), suitDark, layer, false, 0.35f); // Воротник-кольцо.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Neck", _headRoot, new Vector3(0f, 0.04f, 0f), new Vector3(0.16f, 0.07f, 0.16f), suitDark, layer, false); // Шея.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "Helmet", _headRoot, new Vector3(0f, 0.20f, 0f), new Vector3(0.34f, 0.36f, 0.35f), suit, layer, false, 0.45f); // Шлем.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "Visor", _headRoot, new Vector3(0f, 0.20f, 0.13f), new Vector3(0.26f, 0.20f, 0.14f), visor, layer, false, 0.85f); // Визор.
            RuntimeKit.Primitive(PrimitiveType.Cube, "HelmetStripe", _headRoot, new Vector3(0f, 0.365f, 0.02f), new Vector3(0.10f, 0.022f, 0.30f), yellow, layer, false); // Жёлтая полоса сверху шлема.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "LampL", _headRoot, new Vector3(-0.17f, 0.31f, 0.05f), new Vector3(0.075f, 0.06f, 0.075f), led, layer, false); // Фонарь слева.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "LampR", _headRoot, new Vector3(0.17f, 0.31f, 0.05f), new Vector3(0.075f, 0.06f, 0.075f), led, layer, false); // Фонарь справа.
            _headRoot.gameObject.SetActive(preview); // В рюкзаке модель полная (со шлемом); в мире PlayerRig скроет голову для вида от первого лица.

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
            if (_headRoot != null) _headRoot.gameObject.SetActive(!firstPerson); // Голова видна только не в первом лице.
        }

        // Анимирует руки и ноги в такт ходьбе: speed — скорость перемещения, grounded — стоим ли на опоре, dt — шаг времени.
        public void Animate(float speed, bool grounded, float dt)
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
    }
}
