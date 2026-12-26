using System.Collections; // IEnumerator для корутины слоя шлема.
using System.Collections.Generic; // List для деталей экипировки.
using UnityEngine; // Unity API: Transform, PrimitiveType, Quaternion.
using UnityEngine.Rendering; // ShadowCastingMode (голова локального игрока в режиме ShadowsOnly).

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
        Vector3 _armLBasePos, _armRBasePos; // Базовые позиции плечевых пивотов (для масштаба телосложения).
        bool _firstPerson; // Текущий режим отображения (true — камера в голове, голову прячем).
        float _walkPhase; // Фаза шага для покачивания рук и ног.
        float _smoothedSpeed; // Сглаженная скорость для амплитуды шага.
        // --- v0.26: кастомизация персонажа (профиль, гражданская одежда, причёска, лицо, никнейм) ---
        struct ScalePart { public Transform T; public Vector3 Pos; public Vector3 Scale; } // Деталь торса/одежды для масштабирования телосложения.
        readonly List<ScalePart> _torsoScaleParts = new List<ScalePart>(); // Торс, куртка, рюкзак, гражданские детали (масштаб X/Z по build).
        readonly List<Renderer> _topClothRenderers = new List<Renderer>(); // Базовые рукава/торс (цвет ткани/скафандра).
        readonly List<Renderer> _legClothRenderers = new List<Renderer>(); // Базовые бёдра/голени (цвет штанов).
        readonly List<GameObject>[] _hairVariants = new List<GameObject>[CharacterProfile.HairstyleCount]; // 5 3D-причёсок.
        readonly List<GameObject>[] _outfitDetails = new List<GameObject>[CharacterProfile.OutfitStyleCount]; // 4 комплекта гражданской одежды.
        readonly List<GameObject> _beardParts = new List<GameObject>(); // Детали бороды/усов.
        readonly List<GameObject> _visorParts = new List<GameObject>(); // Детали тактического визора.
        Transform _hairRoot; // Контейнер причёсок внутри головы без шлема.
        Material _skinMat, _hairMat, _clothTopMat, _legClothMat, _civilAccentMat; // Уникальные материалы персонажа (не трогают других).
        CharacterProfile _profile; // Текущий применённый профиль.
        public WorldBootstrap World; // Мир (для затухания ника в бурю); задаёт PlayerRig/сеть.

        public CharacterProfile AppliedProfile => _profile != null ? _profile.Clone() : null; // Применённый профиль (копия).
        public bool IsPreviewModel { get; private set; } // true — полная модель (превью/удалённый игрок), false — тело от первого лица.
        public PlayerNicknameTag NicknameTag { get; private set; } // 3D-никнейм TextMeshPro (у удалённых игроков).
        public float AppliedBuild { get; private set; } = 1f; // Применённый коэффициент телосложения 0.85..1.15.
        public float TorsoWidthScale => AppliedBuild; // Ширина торса/плеч (для тестов).
        public int AppliedHairstyle { get; private set; } // Активная причёска 0..4.
        public int AppliedFaceStyle { get; private set; } // Активное лицо/детали 0..3.
        public int AppliedOutfitStyle { get; private set; } // Активный гражданский комплект 0..3.
        public Color CurrentSkinColor => _skinMat != null ? _skinMat.color : Color.white; // Текущий цвет кожи.
        public Color CurrentHairColor => _hairMat != null ? _hairMat.color : Color.black; // Текущий цвет волос.
        public Color CurrentClothColor => _clothTopMat != null ? _clothTopMat.color : Color.white; // Текущий цвет гражданской ткани.
        public bool HairVisualActive { get { if (_hairRoot == null || _bareHeadRoot == null || !_bareHeadRoot.gameObject.activeSelf) return false; int i = Mathf.Clamp(AppliedHairstyle, 0, _hairVariants.Length - 1); for (int k = 0; k < _hairVariants[i].Count; k++) if (_hairVariants[i][k] != null && _hairVariants[i][k].activeSelf) return true; return false; } } // Видна ли выбранная причёска.
        public bool BeardVisualActive { get { for (int i = 0; i < _beardParts.Count; i++) if (_beardParts[i] != null && _beardParts[i].activeSelf) return true; return false; } } // Видна ли борода.
        public bool VisorVisualActive { get { for (int i = 0; i < _visorParts.Count; i++) if (_visorParts[i] != null && _visorParts[i].activeSelf) return true; return false; } } // Виден ли тактический визор.
        public bool CivilianOutfitActive { get { if (_eqJacket) return false; int s = Mathf.Clamp(AppliedOutfitStyle, 0, _outfitDetails.Length - 1); for (int i = 0; i < _outfitDetails[s].Count; i++) if (_outfitDetails[s][i] != null && _outfitDetails[s][i].activeSelf) return true; return false; } } // Видны ли детали выбранной гражданской одежды.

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
            IsPreviewModel = preview; // v0.26: полная модель (превью/удалённый игрок) или тело от первого лица.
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
            Material dark = RuntimeKit.Lit("CharDark", new Color(0.04f, 0.05f, 0.07f), 0.20f, 0.30f); // Тёмные детали лица/визора (v0.26).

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
            _headRoot.gameObject.SetActive(true); // v0.38: голова всегда включена (для локального 1-го лица renderers переводятся в ShadowsOnly, а не SetActive(false)).

            // --- Руки: плечевой пивот, верхняя часть, локтевой пивот, предплечье с манжетой и перчаткой ---
            (_armL, _elbowL) = BuildArm("ArmL", -1f, suit, suitDark, glove, accent, layer); // Левая рука.
            (_armR, _elbowR) = BuildArm("ArmR", 1f, suit, suitDark, glove, accent, layer); // Правая рука.
            _armLBase = Quaternion.Euler(0f, 0f, -6f); // Левая рука чуть отведена в сторону.
            _armRBase = Quaternion.Euler(0f, 0f, 6f); // Правая рука чуть отведена в сторону.
            _armL.localRotation = _armLBase; // Применяем базу.
            _armR.localRotation = _armRBase; // Применяем базу.
            _armLBasePos = _armL.localPosition; _armRBasePos = _armR.localPosition; // Запоминаем позиции плеч для телосложения (v0.26).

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
            BuildCustomization(suit, suitDark, accent, yellow, skin, hair, dark, layer); // v0.26: гражданская одежда, причёски, лицо, уникальные материалы.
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

        // v0.26: строит гражданскую одежду под скафандром, 5 причёсок, бороду/тактический визор и уникальные материалы персонажа.
        void BuildCustomization(Material suit, Material suitDark, Material accent, Material yellow, Material skin, Material hair, Material dark, int layer)
        {
            _profile = new CharacterProfile { nickname = "Пилот_01", build = 1f, skinTone = 0.5f, hairstyle = 0, hairColor = 0.2f, faceStyle = 0, outfitStyle = 0, clothColor = 0.55f }; // Базовый профиль до ApplyProfile.
            _skinMat = new Material(skin) { name = "CharSkinInstance" }; // Уникальный материал кожи (не влияет на других).
            _hairMat = new Material(hair) { name = "CharHairInstance" }; // Уникальный материал волос/бороды.
            _clothTopMat = new Material(suit) { name = "CharClothTopInstance" }; // Уникальный материал верха/рукавов.
            _legClothMat = new Material(suit) { name = "CharClothLegsInstance" }; // Уникальный материал брюк/ног.
            _civilAccentMat = new Material(accent) { name = "CharCivilAccentInstance" }; // Уникальный акцент гражданской одежды.
            // --- Базовые детали торса/куртки/рюкзака для масштаба телосложения X/Z ---
            void RegTorso(Transform t) { if (t != null) _torsoScaleParts.Add(new ScalePart { T = t, Pos = t.localPosition, Scale = t.localScale }); } // Регистрация детали.
            RegTorso(transform.Find("Torso")); RegTorso(transform.Find("Pelvis")); RegTorso(transform.Find("Belt")); RegTorso(transform.Find("Buckle")); // Базовый торс/пояс.
            for (int i = 0; i < _jacketParts.Count; i++) if (_jacketParts[i] != null) RegTorso(_jacketParts[i].transform); // Куртка-скафандр.
            for (int i = 0; i < _backpackParts.Count; i++) if (_backpackParts[i] != null) RegTorso(_backpackParts[i].transform); // Рюкзак.
            // --- Назначаем уникальные материалы базовым частям (торс/рукава/ноги/кожа) ---
            Renderer torsoR = transform.Find("Torso") != null ? transform.Find("Torso").GetComponent<Renderer>() : null; if (torsoR != null) { torsoR.sharedMaterial = _clothTopMat; _topClothRenderers.Add(torsoR); } // Торс — гражданская кофта/комбинезон.
            AssignLimbCloth(_armL, "ArmL", layer); AssignLimbCloth(_armR, "ArmR", layer); // Рукава/верх рук.
            AssignLegCloth(_legL, "LegL"); AssignLegCloth(_legR, "LegR"); // Брюки на базовых ногах.
            if (_bareHeadRoot != null) // Кожа головы/ушей.
            {
                foreach (Renderer r in _bareHeadRoot.GetComponentsInChildren<Renderer>(true)) if (r != null && (r.name == "HeadSkin" || r.name == "EarL" || r.name == "EarR")) r.sharedMaterial = _skinMat; // Уникальная кожа.
            }
            Transform oldHair = _bareHeadRoot != null ? _bareHeadRoot.Find("Hair") : null; if (oldHair != null) oldHair.gameObject.SetActive(false); // Старая общая причёска скрыта (используются 5 вариантов).
            // --- 5 сменных 3D-причёсок ---
            _hairRoot = RuntimeKit.Child("HairRoot", _bareHeadRoot, Vector3.zero); // Контейнер причёсок.
            for (int i = 0; i < _hairVariants.Length; i++) _hairVariants[i] = new List<GameObject>(); // Списки вариантов.
            GameObject H(int style, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Vector3? euler = null) // Хелпер причёски.
            {
                GameObject g = RuntimeKit.Primitive(type, name, _hairRoot, pos, scale, _hairMat, layer, false, 0.25f, euler); // Примитив с материалом волос.
                _hairVariants[style].Add(g); return g; // В вариант.
            }
            // 0 — Короткая стрижка.
            H(0, "Hair0_Cap", PrimitiveType.Sphere, new Vector3(0f, 0.285f, -0.02f), new Vector3(0.278f, 0.17f, 0.278f));
            H(0, "Hair0_Fringe", PrimitiveType.Cube, new Vector3(0f, 0.305f, 0.11f), new Vector3(0.21f, 0.055f, 0.07f), new Vector3(-10f, 0f, 0f));
            H(0, "Hair0_SideL", PrimitiveType.Cube, new Vector3(-0.126f, 0.22f, 0.0f), new Vector3(0.04f, 0.13f, 0.15f));
            H(0, "Hair0_SideR", PrimitiveType.Cube, new Vector3(0.126f, 0.22f, 0.0f), new Vector3(0.04f, 0.13f, 0.15f));
            // 1 — Ирокез.
            H(1, "Hair1_Base", PrimitiveType.Sphere, new Vector3(0f, 0.285f, -0.02f), new Vector3(0.27f, 0.085f, 0.27f));
            H(1, "Hair1_CrestBack", PrimitiveType.Cube, new Vector3(0f, 0.35f, -0.09f), new Vector3(0.07f, 0.16f, 0.10f), new Vector3(-18f, 0f, 0f));
            H(1, "Hair1_CrestMid", PrimitiveType.Cube, new Vector3(0f, 0.37f, -0.01f), new Vector3(0.075f, 0.19f, 0.10f));
            H(1, "Hair1_CrestFront", PrimitiveType.Cube, new Vector3(0f, 0.35f, 0.08f), new Vector3(0.07f, 0.15f, 0.10f), new Vector3(16f, 0f, 0f));
            // 2 — Пучок.
            H(2, "Hair2_Cap", PrimitiveType.Sphere, new Vector3(0f, 0.28f, -0.02f), new Vector3(0.275f, 0.16f, 0.275f));
            H(2, "Hair2_Bun", PrimitiveType.Sphere, new Vector3(0f, 0.27f, -0.155f), new Vector3(0.14f, 0.14f, 0.14f));
            H(2, "Hair2_Fringe", PrimitiveType.Cube, new Vector3(0f, 0.295f, 0.11f), new Vector3(0.19f, 0.05f, 0.06f));
            // 3 — Длинные волосы.
            H(3, "Hair3_Cap", PrimitiveType.Sphere, new Vector3(0f, 0.285f, -0.02f), new Vector3(0.28f, 0.17f, 0.28f));
            H(3, "Hair3_Back", PrimitiveType.Cube, new Vector3(0f, 0.15f, -0.115f), new Vector3(0.25f, 0.30f, 0.10f));
            H(3, "Hair3_LockL", PrimitiveType.Cube, new Vector3(-0.13f, 0.15f, -0.02f), new Vector3(0.055f, 0.25f, 0.10f));
            H(3, "Hair3_LockR", PrimitiveType.Cube, new Vector3(0.13f, 0.15f, -0.02f), new Vector3(0.055f, 0.25f, 0.10f));
            H(3, "Hair3_Fringe", PrimitiveType.Cube, new Vector3(0f, 0.30f, 0.11f), new Vector3(0.22f, 0.055f, 0.07f));
            // 4 — Бритый/короткая щетина.
            H(4, "Hair4_Stubble", PrimitiveType.Sphere, new Vector3(0f, 0.288f, -0.015f), new Vector3(0.272f, 0.075f, 0.272f));
            H(4, "Hair4_Front", PrimitiveType.Cube, new Vector3(0f, 0.297f, 0.105f), new Vector3(0.18f, 0.025f, 0.045f));
            // --- Лицо/детали: глаза и брови всегда, борода и тактический визор переключаются ---
            RuntimeKit.Primitive(PrimitiveType.Sphere, "EyeL", _bareHeadRoot, new Vector3(-0.055f, 0.215f, 0.135f), new Vector3(0.03f, 0.018f, 0.014f), dark, layer, false); // Левый глаз.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "EyeR", _bareHeadRoot, new Vector3(0.055f, 0.215f, 0.135f), new Vector3(0.03f, 0.018f, 0.014f), dark, layer, false); // Правый глаз.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BrowL", _bareHeadRoot, new Vector3(-0.055f, 0.248f, 0.136f), new Vector3(0.065f, 0.012f, 0.012f), _hairMat, layer, false, 0.2f, new Vector3(0f, 0f, 6f)); // Бровь слева.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BrowR", _bareHeadRoot, new Vector3(0.055f, 0.248f, 0.136f), new Vector3(0.065f, 0.012f, 0.012f), _hairMat, layer, false, 0.2f, new Vector3(0f, 0f, -6f)); // Бровь справа.
            _beardParts.Add(RuntimeKit.Primitive(PrimitiveType.Sphere, "Beard", _bareHeadRoot, new Vector3(0f, 0.105f, 0.105f), new Vector3(0.21f, 0.115f, 0.12f), _hairMat, layer, false)); // Борода.
            _beardParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "Mustache", _bareHeadRoot, new Vector3(0f, 0.162f, 0.142f), new Vector3(0.115f, 0.028f, 0.03f), _hairMat, layer, false)); // Усы.
            _beardParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "BeardSideL", _bareHeadRoot, new Vector3(-0.105f, 0.14f, 0.07f), new Vector3(0.045f, 0.12f, 0.08f), _hairMat, layer, false)); // Бакенбарда слева.
            _beardParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "BeardSideR", _bareHeadRoot, new Vector3(0.105f, 0.14f, 0.07f), new Vector3(0.045f, 0.12f, 0.08f), _hairMat, layer, false)); // Бакенбарда справа.
            Material visorMat = RuntimeKit.Lit("CharTacticalVisor", new Color(0.05f, 0.25f, 0.38f), 0.65f, 0.88f, new Color(0.08f, 0.55f, 0.9f)); // Тактический визор (свечение).
            _visorParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "TacticalVisor", _bareHeadRoot, new Vector3(0f, 0.228f, 0.146f), new Vector3(0.245f, 0.068f, 0.038f), visorMat, layer, false, 0.35f)); // Визорная лента.
            _visorParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "VisorFrameTop", _bareHeadRoot, new Vector3(0f, 0.266f, 0.14f), new Vector3(0.255f, 0.012f, 0.045f), dark, layer, false)); // Верхняя рамка.
            _visorParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "VisorFrameBottom", _bareHeadRoot, new Vector3(0f, 0.19f, 0.14f), new Vector3(0.255f, 0.012f, 0.045f), dark, layer, false)); // Нижняя рамка.
            _visorParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "VisorStrapL", _bareHeadRoot, new Vector3(-0.132f, 0.228f, 0.02f), new Vector3(0.022f, 0.045f, 0.17f), dark, layer, false)); // Крепление слева.
            _visorParts.Add(RuntimeKit.Primitive(PrimitiveType.Cube, "VisorStrapR", _bareHeadRoot, new Vector3(0.132f, 0.228f, 0.02f), new Vector3(0.022f, 0.045f, 0.17f), dark, layer, false)); // Крепление справа.
            // --- 4 гражданских комплекта одежды (детали на торсе, видны под снятым скафандром) ---
            for (int i = 0; i < _outfitDetails.Length; i++) _outfitDetails[i] = new List<GameObject>(); // Списки комплектов.
            GameObject C(int style, string name, Vector3 pos, Vector3 scale, bool accentPart = false, Vector3? euler = null) // Хелпер детали одежды.
            {
                GameObject g = RuntimeKit.Primitive(PrimitiveType.Cube, name, transform, pos, scale, accentPart ? _civilAccentMat : _clothTopMat, layer, false, 0.3f, euler); // Примитив.
                _outfitDetails[style].Add(g); _torsoScaleParts.Add(new ScalePart { T = g.transform, Pos = pos, Scale = scale }); return g; // В комплект и масштаб торса.
            }
            // 0 — Техник: бомбер с воротником, молнией и карманами.
            C(0, "Civ0_Hem", new Vector3(0f, 1.08f, 0f), new Vector3(0.55f, 0.07f, 0.35f), true);
            C(0, "Civ0_Collar", new Vector3(0f, 1.545f, 0f), new Vector3(0.37f, 0.075f, 0.31f), true);
            C(0, "Civ0_Zip", new Vector3(0f, 1.30f, 0.166f), new Vector3(0.032f, 0.42f, 0.016f), true);
            C(0, "Civ0_PocketL", new Vector3(-0.145f, 1.22f, 0.166f), new Vector3(0.12f, 0.085f, 0.02f));
            C(0, "Civ0_PocketR", new Vector3(0.145f, 1.22f, 0.166f), new Vector3(0.12f, 0.085f, 0.02f));
            C(0, "Civ0_SleevePatchL", new Vector3(-0.34f, 1.45f, 0.02f), new Vector3(0.06f, 0.08f, 0.20f), true);
            // 1 — Пилот: лётный комбинезон с нашивкой, молнией и подсумками.
            C(1, "Civ1_Collar", new Vector3(0f, 1.545f, 0f), new Vector3(0.36f, 0.065f, 0.30f), true);
            C(1, "Civ1_Zip", new Vector3(0f, 1.30f, 0.166f), new Vector3(0.028f, 0.42f, 0.015f), true);
            C(1, "Civ1_Badge", new Vector3(0.13f, 1.40f, 0.166f), new Vector3(0.12f, 0.075f, 0.018f), true);
            C(1, "Civ1_PouchL", new Vector3(-0.18f, 1.06f, 0.15f), new Vector3(0.11f, 0.08f, 0.05f), true);
            C(1, "Civ1_PouchR", new Vector3(0.18f, 1.06f, 0.15f), new Vector3(0.11f, 0.08f, 0.05f), true);
            // 2 — Инженер: рабочий жилет поверх рубашки и петля для инструмента.
            C(2, "Civ2_VestL", new Vector3(-0.155f, 1.30f, 0.158f), new Vector3(0.17f, 0.40f, 0.032f), true);
            C(2, "Civ2_VestR", new Vector3(0.155f, 1.30f, 0.158f), new Vector3(0.17f, 0.40f, 0.032f), true);
            C(2, "Civ2_VestBack", new Vector3(0f, 1.30f, -0.158f), new Vector3(0.36f, 0.40f, 0.03f), true);
            C(2, "Civ2_Collar", new Vector3(0f, 1.545f, 0f), new Vector3(0.36f, 0.07f, 0.30f), true);
            C(2, "Civ2_ToolLoop", new Vector3(-0.27f, 1.18f, 0.09f), new Vector3(0.036f, 0.15f, 0.06f), true);
            // 3 — Исследователь: худи с капюшоном, карманом-кенгуру и шнурками.
            C(3, "Civ3_Hood", new Vector3(0f, 1.50f, -0.16f), new Vector3(0.34f, 0.16f, 0.22f), true);
            C(3, "Civ3_Pocket", new Vector3(0f, 1.15f, 0.166f), new Vector3(0.27f, 0.13f, 0.026f), true);
            C(3, "Civ3_DrawL", new Vector3(-0.055f, 1.42f, 0.168f), new Vector3(0.016f, 0.13f, 0.016f), true);
            C(3, "Civ3_DrawR", new Vector3(0.055f, 1.42f, 0.168f), new Vector3(0.016f, 0.13f, 0.016f), true);
            C(3, "Civ3_CuffHem", new Vector3(0f, 1.08f, 0f), new Vector3(0.54f, 0.06f, 0.34f), true);
        }

        // Назначает рукавам (Upper/Forearm) уникальный материал верха и запоминает их.
        void AssignLimbCloth(Transform pivot, string prefix, int layer)
        {
            if (pivot == null) return; // Нет руки.
            Renderer[] rs = pivot.GetComponentsInChildren<Renderer>(true); // Все рендереры руки.
            for (int i = 0; i < rs.Length; i++) if (rs[i] != null && (rs[i].name == prefix + "Upper" || rs[i].name == prefix + "Forearm")) { rs[i].sharedMaterial = _clothTopMat; _topClothRenderers.Add(rs[i]); } // Рукав = гражданская ткань/скафандр.
        }

        // Назначает базовым бёдрам/голеням уникальный материал брюк и запоминает их.
        void AssignLegCloth(Transform leg, string prefix)
        {
            if (leg == null) return; // Нет ноги.
            Renderer[] rs = leg.GetComponentsInChildren<Renderer>(true); // Все рендереры ноги.
            for (int i = 0; i < rs.Length; i++) if (rs[i] != null && (rs[i].name == prefix + "Thigh" || rs[i].name == prefix + "Shin")) { rs[i].sharedMaterial = _legClothMat; _legClothRenderers.Add(rs[i]); } // Брюки.
        }

        // v0.26: применяет профиль персонажа (внешность, одежду, причёску, лицо) и при необходимости создаёт 3D-никнейм TextMeshPro.
        public void ApplyProfile(CharacterProfile profile, bool showNickname = false)
        {
            if (profile == null) return; // Нет профиля.
            _profile = profile.Clone(); _profile.Sanitize(); // Рабочая копия и нормализация.
            RefreshCustomizationVisual(); // Материалы/причёска/лицо/одежда/телосложение.
            if (showNickname && !string.IsNullOrEmpty(_profile.nickname)) // Нужен ник над головой (удалённый игрок).
            {
                if (NicknameTag == null) // Ещё не создан.
                {
                    GameObject tagGo = RuntimeKit.Child("NicknameTag", transform, new Vector3(0f, 2.12f, 0f)).gameObject; // Над головой.
                    NicknameTag = tagGo.AddComponent<PlayerNicknameTag>(); // Компонент билборда/затухания.
                }
                NicknameTag.World = World; NicknameTag.gameObject.SetActive(true); NicknameTag.Initialize(_profile.nickname, World); // Текст и мир.
            }
            else if (NicknameTag != null) NicknameTag.gameObject.SetActive(false); // Локальный/без ника — скрыт.
        }

        // Публично задаёт мир для затухания ника в бурю (вызывается PlayerRig после создания тела).
        public void SetWorld(WorldBootstrap world)
        {
            World = world; if (NicknameTag != null) NicknameTag.World = world; // Пробрасываем.
        }

        // Публично включает/выключает 3D-никнейм (например, при переключении вида/сети).
        public void SetNicknameVisible(bool visible)
        {
            if (NicknameTag != null) NicknameTag.gameObject.SetActive(visible && !string.IsNullOrEmpty(NicknameTag.Nickname) && !_firstPerson); // Показ с учётом первого лица.
        }

        // Пересчитывает визуал кастомизации под текущий профиль и надетую экипировку.
        void RefreshCustomizationVisual()
        {
            if (_profile == null) return; // Нет профиля.
            int hs = Mathf.Clamp(_profile.hairstyle, 0, CharacterProfile.HairstyleCount - 1); // Причёска.
            int fs = Mathf.Clamp(_profile.faceStyle, 0, CharacterProfile.FaceStyleCount - 1); // Лицо.
            int os = Mathf.Clamp(_profile.outfitStyle, 0, CharacterProfile.OutfitStyleCount - 1); // Одежда.
            AppliedHairstyle = hs; AppliedFaceStyle = fs; AppliedOutfitStyle = os; // Публично.
            // --- Телосложение (X/Z торса и плеч, 0.85..1.15; не трогаем корень/анимации/коллайдеры) ---
            float factor = Mathf.Clamp(_profile.build, CharacterProfile.BuildMin, CharacterProfile.BuildMax); AppliedBuild = factor; // Коэффициент.
            for (int i = 0; i < _torsoScaleParts.Count; i++) // По деталям торса/куртки/рюкзака/одежды.
            {
                ScalePart sp = _torsoScaleParts[i]; if (sp.T == null) continue; // Пропуск.
                sp.T.localPosition = new Vector3(sp.Pos.x * factor, sp.Pos.y, sp.Pos.z); // Раздвигаем плечи/торс по X.
                sp.T.localScale = new Vector3(sp.Scale.x * factor, sp.Scale.y, sp.Scale.z * factor); // Ширина/плотность по X/Z.
            }
            if (_armL != null) _armL.localPosition = new Vector3(_armLBasePos.x * factor, _armLBasePos.y, _armLBasePos.z); // Плечевой пивот слева.
            if (_armR != null) _armR.localPosition = new Vector3(_armRBasePos.x * factor, _armRBasePos.y, _armRBasePos.z); // Плечевой пивот справа.
            // --- Цвета: кожа, волосы, гражданская ткань/скафандр ---
            SetMatColor(_skinMat, _profile.SkinColor); // Оттенок кожи.
            SetMatColor(_hairMat, _profile.HairToneColor); // Цвет волос/бороды/бровей.
            SetMatColor(_clothTopMat, _eqJacket ? CharacterProfile.SuitSleeveColor : _profile.ClothTintColor); // Рукава: скафандр или гражданская кофта/комбинезон.
            SetMatColor(_legClothMat, _eqPants ? CharacterProfile.SuitPantsColor : _profile.ClothPantsColor); // Ноги: штаны скафандра или гражданские брюки.
            SetMatColor(_civilAccentMat, _profile.ClothAccentColor); // Акценты одежды.
            // --- Причёска: видна только без шлема (bareHead) и в выбранном варианте ---
            for (int i = 0; i < _hairVariants.Length; i++) // По вариантам.
            {
                bool on = !_eqHelmet && i == hs; // Выбранная и без шлема.
                for (int k = 0; k < _hairVariants[i].Count; k++) if (_hairVariants[i][k] != null) _hairVariants[i][k].SetActive(on); // Вкл/выкл.
            }
            // --- Лицо/детали: борода и/или тактический визор всегда включены по профилю (v0.38: под шлемом ничего не выключаем, кроме причёски) ---
            bool beard = (fs == 1 || fs == 3); bool visor = (fs == 2 || fs == 3); // Состав лица.
            SetParts(_beardParts, beard); SetParts(_visorParts, visor); // Переключаем группы.
            // --- Гражданская одежда (детали) видна только когда снят скафандр (jacket) ---
            for (int s = 0; s < _outfitDetails.Length; s++) // По комплектам.
            {
                bool on = !_eqJacket && s == os; // Активный комплект под снятой курткой.
                for (int k = 0; k < _outfitDetails[s].Count; k++) if (_outfitDetails[s][k] != null) _outfitDetails[s][k].SetActive(on); // Вкл/выкл.
            }
        }

        // Безопасно задаёт цвет материала (URP _BaseColor и запасной _Color).
        static void SetMatColor(Material m, Color c)
        {
            if (m == null) return; // Нет материала.
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); // URP Lit.
            if (m.HasProperty("_Color")) m.SetColor("_Color", c); // Запасной вариант.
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

        // Переключает вид «от первого лица» (локальный игрок): голова НЕ выключается — её рендереры переводятся в ShadowsOnly,
        // чтобы камера не видела голову изнутри, но тень сохранялась. Для остальных (false) рендереры головы обычные On.
        public void SetFirstPerson(bool firstPerson)
        {
            if (_firstPerson == firstPerson && _headRoot != null) { if (_headRoot.gameObject.activeSelf && _eqInit) ApplyHeadRendererMode(); return; } // Уже в нужном режиме — гарантируем режим рендереров.
            _firstPerson = firstPerson; // Запоминаем.
            ApplyEquipment(); // Обновляем видимость групп экипировки и режим рендереров головы.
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
            if (_headRoot != null) _headRoot.gameObject.SetActive(true); // v0.38: голова/лицо всегда включены (никогда не выключаем объект головы).
            if (_helmetRoot != null) _helmetRoot.gameObject.SetActive(_eqHelmet); // Шлем.
            if (_bareHeadRoot != null) _bareHeadRoot.gameObject.SetActive(true); // v0.38: голова и лицо всегда включены; причёска скрывается отдельно в RefreshCustomizationVisual.
            SetParts(_jacketParts, _eqJacket); // Куртка.
            SetParts(_pantsParts, _eqPants); // Штаны.
            SetParts(_shoesParts, _eqShoes); // Обувь.
            SetParts(_backpackParts, _eqBackpack); // Рюкзак с баллонами.
            RefreshCustomizationVisual(); // v0.26: гражданская одежда/причёска/лицо/цвета/телосложение под текущую экипировку.
            ApplyHeadRendererMode(); // v0.38: для локального 1-го лица renderers головы/шлема/причёски → ShadowsOnly (тень остаётся), для остальных — On.
            if (NicknameTag != null && _firstPerson) NicknameTag.gameObject.SetActive(false); // В первом лице ник над головой не нужен.
        }

        // v0.38: голова локального игрока не выключается: её рендереры (MeshRenderer/SkinnedMeshRenderer) переводятся в ShadowsOnly,
        // чтобы камера 1-го лица не видела голову изнутри, но тень от головы сохранялась; у удалённых игроков и в превью — обычный On.
        void ApplyHeadRendererMode()
        {
            if (_headRoot == null) return; // Нет головы.
            Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true); // Все рендереры головы/шлема/лица/причёски (включая временно скрытую причёску).
            for (int i = 0; i < rs.Length; i++) // По рендерерам.
            {
                if (rs[i] == null) continue; // Пропуск.
                rs[i].shadowCastingMode = _firstPerson ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On; // Локальный 1-й вид — только тень; остальные видят голову.
                rs[i].receiveShadows = true; // Тень на голове (для других камер).
            }
        }

        // Публично: все ли рендереры головы сейчас в режиме ShadowsOnly (для тестов локального 1-го лица).
        public bool HeadRenderersShadowsOnly
        {
            get
            {
                if (_headRoot == null) return false; // Нет головы.
                Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true); bool any = false; // Проверка.
                for (int i = 0; i < rs.Length; i++) { if (rs[i] == null) continue; any = true; if (rs[i].shadowCastingMode != ShadowCastingMode.ShadowsOnly) return false; } // Все должны быть ShadowsOnly.
                return any; // Хотя бы один рендерер.
            }
        }
        // Публично: все ли рендереры головы в обычном режиме On (видны камерам/друзьям/превью).
        public bool HeadRenderersVisibleOn
        {
            get
            {
                if (_headRoot == null) return false; // Нет головы.
                Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true); bool any = false; // Проверка.
                for (int i = 0; i < rs.Length; i++) { if (rs[i] == null) continue; any = true; if (rs[i].shadowCastingMode != ShadowCastingMode.On) return false; } // Все должны быть On.
                return any; // Хотя бы один рендерер.
            }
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
        public bool BareHeadVisualActive => _bareHeadRoot != null && _bareHeadRoot.gameObject.activeSelf && _headRoot != null && _headRoot.gameObject.activeInHierarchy; // v0.38: голова/лицо всегда включены (и под шлемом тоже, причёска скрывается отдельно).
        public bool HeadRootActive => _headRoot != null && _headRoot.gameObject.activeInHierarchy; // v0.38: объект головы всегда активен.
        public bool HeadVisibleToOthers => HeadRootActive && !_firstPerson; // Видна ли голова другим камерам/игрокам/превью (не ShadowsOnly).
        public bool JacketVisualActive => _jacketParts.Count > 0 && _jacketParts[0] != null && _jacketParts[0].activeSelf; // Видна ли куртка.
        public bool PantsVisualActive => _pantsParts.Count > 0 && _pantsParts[0] != null && _pantsParts[0].activeSelf; // Видны ли штаны.
        public bool ShoesVisualActive => _shoesParts.Count > 0 && _shoesParts[0] != null && _shoesParts[0].activeSelf; // Видна ли обувь.
        public bool BackpackVisualActive => _backpackParts.Count > 0 && _backpackParts[0] != null && _backpackParts[0].activeSelf; // Виден ли рюкзак.
        // --- v0.22: публичные ссылки/состояние Animator и кости руки для HandItemVisualizer ---
        public Animator AnimatorComponent => _animator; // Компонент Animator.
        public bool AnimatorReady => _animator != null && _animator.runtimeAnimatorController != null; // Назначен ли контроллер.
        public Transform RightHandSocket => _rightHandSocket; // Кость правой кисти для ThirdPersonHandSocket.
        // --- v0.35: слой анимации правой руки (Avatar Mask ArmR/ArmRElbow/HandSocket) поверх ходьбы/бега/прыжка ---
        public const int EquipLayerIndex = 1; // Индекс слоя RightArmEquip в PlayerLocomotion.
        public bool EquipLayerReady => AnimatorReady && _animator.layerCount > EquipLayerIndex; // Доступен ли слой руки.
        public void PlayEquipState(int stateHash, float normalizedTime = 0f) { if (!EquipLayerReady) return; _animator.Play(stateHash, EquipLayerIndex, normalizedTime); } // Жёсткий запуск состояния слоя с нужного кадра.
        public void SetEquipLayerWeight(float weight) { if (EquipLayerReady) _animator.SetLayerWeight(EquipLayerIndex, Mathf.Clamp01(weight)); } // 0 — рука следует Locomotion, 1 — поза удержания/перехода.
        public float EquipLayerWeight => EquipLayerReady ? _animator.GetLayerWeight(EquipLayerIndex) : 0f; // Текущий вес слоя (для тестов).
        // --- v0.36: слой анимации обеих рук для снятия/надевания шлема (Avatar Mask ArmL/ArmR) ---
        public const int HelmetLayerIndex = 2; // Индекс слоя HelmetHands в PlayerLocomotion.
        public bool HelmetLayerReady => AnimatorReady && _animator.layerCount > HelmetLayerIndex; // Доступен ли слой шлема.
        public void PlayHelmetState(int stateHash, float normalizedTime = 0f) { if (!HelmetLayerReady) return; _animator.Play(stateHash, HelmetLayerIndex, normalizedTime); } // Запуск состояния слоя шлема.
        public void SetHelmetLayerWeight(float weight) { if (HelmetLayerReady) _animator.SetLayerWeight(HelmetLayerIndex, Mathf.Clamp01(weight)); } // 0 — руки в базовой анимации, 1 — две руки заняты шлемом.
        public float HelmetLayerWeight => HelmetLayerReady ? _animator.GetLayerWeight(HelmetLayerIndex) : 0f; // Текущий вес слоя шлема (для тестов).
        Coroutine _helmetMotionRoutine; // Корутина визуальной анимации шлема у удалённого игрока.
        // Проигрывает HelmetRemove/HelmetWear в течение totalSeconds и выключает слой (используется для удалённых игроков по сети).
        public void PlayHelmetMotion(bool wear, float totalSeconds)
        {
            if (!HelmetLayerReady) return; // Слоя нет.
            if (_helmetMotionRoutine != null) StopCoroutine(_helmetMotionRoutine); // Жёсткий перезапуск без наложений.
            _helmetMotionRoutine = StartCoroutine(HelmetMotionRoutine(wear, Mathf.Max(0.05f, totalSeconds))); // Запуск.
        }
        IEnumerator HelmetMotionRoutine(bool wear, float totalSeconds)
        {
            SetHelmetLayerWeight(1f); // Активируем слой рук.
            PlayHelmetState(Animator.StringToHash(wear ? "HelmetWearTP" : "HelmetRemoveTP"), 0f); // Клип двумя руками для 3-го лица (у напарника полная модель).
            yield return new WaitForSeconds(totalSeconds); // Полная длительность.
            PlayHelmetState(Animator.StringToHash("HelmetIdle"), 0f); // Возврат в покой.
            SetHelmetLayerWeight(0f); // Слой выключен.
            _helmetMotionRoutine = null; // Готово.
        }
        // Досрочно выключает слой шлема (сброс/возрождение/выход из анимации).
        public void StopHelmetMotion()
        {
            if (_helmetMotionRoutine != null) { StopCoroutine(_helmetMotionRoutine); _helmetMotionRoutine = null; } // Стоп корутины.
            if (HelmetLayerReady) { PlayHelmetState(Animator.StringToHash("HelmetIdle"), 0f); SetHelmetLayerWeight(0f); } // Слой выключен.
        }
        public bool FirstPerson => _firstPerson; // Вид от первого лица (голова скрыта, тело и руки включены).
        public bool HeadHidden => _firstPerson && _headRoot != null && _headRoot.gameObject.activeInHierarchy; // v0.38: скрыта ли голова от локальной камеры 1-го лица (через ShadowsOnly, объект головы активен).
        public bool ArmsVisible => _armR != null && _armR.gameObject.activeInHierarchy && _armL != null && _armL.gameObject.activeInHierarchy; // Включены ли родные руки тела.
        public Transform RightArm => _armR; public Transform RightElbow => _elbowR; // Кости правой руки (для тестов анимации).
        public int JumpAnimCount { get; private set; } // Сколько раз отправлен триггер Jump.
        public int LandAnimCount { get; private set; } // Сколько раз отправлен триггер Land.
        public float LastVelocityX => _lastVelocityX; // Последний VelocityX.
        public float LastVelocityZ => _lastVelocityZ; // Последний VelocityZ.
    }
}
