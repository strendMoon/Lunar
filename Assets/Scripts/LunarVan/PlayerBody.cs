using System.Collections; // IEnumerator.
using System.Collections.Generic; // List/Dictionary.
using UnityEngine; // Unity API.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan
{
    /// <summary>
    /// v0.55: стилизованный член экипажа (Blender StylizedCrewMember.fbx) с сохранением всех систем:
    /// 5 слотов экипировки (шлем, скафандр, штаны, обувь, рюкзак), Animator (ходьба/бег/прыжок/доставание/шлем двумя руками),
    /// RightHandSocket, кастомизация (причёски, лицо/борода/визор, 4 гражданских комплекта, телосложение) и сеть.
    /// Логические пивоты ArmL/ArmLElbow/ArmR/ArmRElbow/HandSocket/LegL/LegLKnee/LegR/LegRKnee/HeadRoot/Torso совпадают
    /// с костями FBX и путями Animator Controller; визуальные части FBX крепятся к этим пивотам.
    /// </summary>
    public class PlayerBody : MonoBehaviour
    {
        Transform _torsoAnchor, _torsoVisual; // Логический пивот торса (масштаб телосложения) и визуал торса (компенсация масштаба).
        Transform _headRoot, _helmetRoot, _bareHeadRoot, _hairRoot; // Голова, шлем, лицо/причёска.
        Transform _armL, _armR, _elbowL, _elbowR, _rightHandSocket; // Руки и правая кисть (RightHandSocket).
        Transform _legL, _legR, _kneeL, _kneeR; // Ноги и колени.
        Animator _animator; // Animator (Blend Tree + слои RightArmEquip/HelmetHands).
        readonly List<GameObject> _jacketParts = new List<GameObject>(); // Скафандр-куртка (торс + рукава).
        readonly List<GameObject> _baseForearmParts = new List<GameObject>(); // v0.66: базовые рукава предплечий (скрываются под рукавами куртки, чтобы манжеты не пересекались).
        // v0.89: старое процедурное базовое тело (используется без скафандра/для кастомизации) скрывается под новыми GLB-частями скафандра.
        readonly List<GameObject> _baseTorsoParts = new List<GameObject>(); // BaseTorso
        readonly List<GameObject> _baseUpperArmParts = new List<GameObject>(); // ArmL_Upper, ArmR_Upper
        readonly List<GameObject> _baseLegParts = new List<GameObject>(); // LegL/R_Thigh, LegL/R_Shin
        readonly List<GameObject> _baseFootParts = new List<GameObject>(); // LegL/R_Foot
        readonly List<GameObject> _pantsParts = new List<GameObject>(); // Штаны скафандра.
        readonly List<GameObject> _shoesParts = new List<GameObject>(); // Ботинки скафандра.
        readonly List<GameObject> _backpackParts = new List<GameObject>(); // Рюкзак с баллонами.
        readonly List<GameObject>[] _hairVariants = new List<GameObject>[CharacterProfile.HairstyleCount]; // 5 причёсок.
        readonly List<GameObject>[] _outfitDetails = new List<GameObject>[CharacterProfile.OutfitStyleCount]; // 4 гражданских комплекта.
        readonly List<GameObject> _beardParts = new List<GameObject>(); // Борода/усы.
        readonly List<GameObject> _visorParts = new List<GameObject>(); // Тактический визор.
        struct ScalePart { public Transform T; public Vector3 Pos; public Vector3 Scale; } // Деталь, масштабируемая телосложением (гражданские комплекты/рюкзак).
        readonly List<ScalePart> _torsoScaleParts = new List<ScalePart>(); // Прямые дочерние объекты, масштабируемые по X/Z.
        bool _eqHelmet = true, _eqJacket = true, _eqPants = true, _eqShoes = true, _eqBackpack = true; bool _eqInit; // Экипировка.
        Quaternion _armLBase, _armRBase, _legLBase, _legRBase; // Базовые позы конечностей.
        Vector3 _armLBasePos, _armRBasePos; // Базовые позиции плеч.
        bool _firstPerson; // Режим первого лица (голова ShadowsOnly).
        float _walkPhase, _smoothedSpeed; // Процедурный fallback.
        Material _skinMat, _hairMat, _clothTopMat, _legClothMat, _civilAccentMat; // Уникальные материалы персонажа.
        readonly Dictionary<string, Material> _matMap = new Dictionary<string, Material>(); // Карта материалов FBX → материалы персонажа.
        CharacterProfile _profile; // Текущий профиль.
        int _jumpTriggers, _landTriggers; float _lastVelocityX, _lastVelocityZ; // Состояние Animator/сети.
        public WorldBootstrap World; // Мир (для затухания ника).
        public CharacterProfile AppliedProfile => _profile != null ? _profile.Clone() : null;
        public bool IsPreviewModel { get; private set; }
        public PlayerNicknameTag NicknameTag { get; private set; }
        public float AppliedBuild { get; private set; } = 1f;
        public float TorsoWidthScale => AppliedBuild;
        public int AppliedHairstyle { get; private set; }
        public int AppliedFaceStyle { get; private set; }
        public int AppliedOutfitStyle { get; private set; }
        public Color CurrentSkinColor => _skinMat != null ? _skinMat.color : Color.white;
        public Color CurrentHairColor => _hairMat != null ? _hairMat.color : Color.black;
        public Color CurrentClothColor => _clothTopMat != null ? _clothTopMat.color : Color.white;
        public bool HairVisualActive { get { if (_hairRoot == null || _bareHeadRoot == null || !_bareHeadRoot.gameObject.activeSelf) return false; int i = Mathf.Clamp(AppliedHairstyle, 0, _hairVariants.Length - 1); for (int k = 0; k < _hairVariants[i].Count; k++) if (_hairVariants[i][k] != null && _hairVariants[i][k].activeSelf) return true; return false; } }
        public bool BeardVisualActive { get { for (int i = 0; i < _beardParts.Count; i++) if (_beardParts[i] != null && _beardParts[i].activeSelf) return true; return false; } }
        public bool VisorVisualActive { get { for (int i = 0; i < _visorParts.Count; i++) if (_visorParts[i] != null && _visorParts[i].activeSelf) return true; return false; } }
        public bool CivilianOutfitActive { get { if (_eqJacket) return false; int s = Mathf.Clamp(AppliedOutfitStyle, 0, _outfitDetails.Length - 1); for (int i = 0; i < _outfitDetails[s].Count; i++) if (_outfitDetails[s][i] != null && _outfitDetails[s][i].activeSelf) return true; return false; } }
        public bool UsingStylizedModel { get; private set; } // v0.55: подключён ли FBX-визуал.

        public static PlayerBody Create(Transform parent, string name, bool preview, int layer = 0)
        {
            GameObject go = new GameObject(name); go.transform.SetParent(parent, false); // Корневой объект тела (позиция = ноги).
            PlayerBody body = go.AddComponent<PlayerBody>(); body.Build(preview, layer); // Собираем.
            if (layer != 0) RuntimeKit.SetLayer(go, layer); return body; // Слой (например, Preview=30).
        }

        // ---------------- Создание материалов и логических пивотов (совместимы с Animator/сетью) ----------------
        void Build(bool preview, int layer)
        {
            IsPreviewModel = preview;
            // v0.88: палитра по референсу — тёплый молочно-белый скафандр, safety orange, тёмно-синие полосы, графит, золотой визор.
            Material suit = RuntimeKit.Lit("CharSuit", new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.45f);
            Material suitDark = RuntimeKit.Lit("CharSuitDark", new Color(0.065f, 0.105f, 0.175f), 0.20f, 0.42f);
            Material accent = RuntimeKit.Lit("CharAccent", new Color(0.095f, 0.165f, 0.285f), 0.25f, 0.42f);
            Material yellow = RuntimeKit.Lit("CharHazard", new Color(0.84f, 0.66f, 0.24f), 0.35f, 0.40f, new Color(0.10f, 0.07f, 0.02f));
            Material glove = RuntimeKit.Lit("CharGlove", new Color(0.80f, 0.79f, 0.74f), 0.02f, 0.50f); // v0.89: светлая кисть по референсу.
            Material boot = RuntimeKit.Lit("CharBoot", new Color(0.70f, 0.70f, 0.67f), 0.05f, 0.48f);
            Material pack = RuntimeKit.Lit("CharPack", new Color(0.78f, 0.79f, 0.76f), 0.10f, 0.46f);
            Material visor = RuntimeKit.Lit("CharVisor", new Color(0.105f, 0.085f, 0.035f), 0.55f, 0.22f, new Color(0.05f, 0.035f, 0.01f)); // v0.89: бронзово-оливковый визор.
            Material led = RuntimeKit.Lit("CharLed", new Color(0.92f, 0.65f, 0.28f), 0f, 0.35f, new Color(0.65f, 0.38f, 0.10f));
            Material jacketMat = RuntimeKit.Lit("CharJacket", new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.52f);
            Material jacketTrim = RuntimeKit.Lit("CharJacketTrim", new Color(0.86f, 0.29f, 0.055f), 0.08f, 0.42f);
            Material pantsMat = RuntimeKit.Lit("CharPants", new Color(0.85f, 0.82f, 0.75f), 0.05f, 0.48f);
            Material skin = RuntimeKit.Lit("CharSkin", new Color(0.86f, 0.68f, 0.56f), 0.0f, 0.30f);
            Material hair = RuntimeKit.Lit("CharHair", new Color(0.16f, 0.12f, 0.10f), 0.0f, 0.25f);
            Material dark = RuntimeKit.Lit("CharDark", new Color(0.04f, 0.05f, 0.07f), 0.20f, 0.30f);
            Material eyeWhite = RuntimeKit.Lit("CharEyeWhite", new Color(0.95f, 0.95f, 0.92f), 0.0f, 0.55f);
            Material visorMat = RuntimeKit.Lit("CharTacticalVisor", new Color(0.05f, 0.25f, 0.38f), 0.65f, 0.88f, new Color(0.08f, 0.55f, 0.9f));
            // Уникальные экземпляры (цвета профиля не влияют на других персонажей).
            _skinMat = new Material(skin) { name = "CharSkinInstance" }; _hairMat = new Material(hair) { name = "CharHairInstance" };
            _clothTopMat = new Material(suit) { name = "CharClothTopInstance" }; _legClothMat = new Material(suit) { name = "CharClothLegsInstance" };
            _civilAccentMat = new Material(accent) { name = "CharCivilAccentInstance" };
            _matMap["CharSkin"] = _skinMat; _matMap["CharHair"] = _hairMat; _matMap["CharClothTop"] = _clothTopMat; _matMap["CharClothLegs"] = _legClothMat;
            _matMap["CharCivilAccent"] = _civilAccentMat; _matMap["CharGlove"] = glove; _matMap["CharBoot"] = boot; _matMap["CharSuitDark"] = suitDark;
            _matMap["CharAccent"] = accent; _matMap["CharHazard"] = yellow; _matMap["CharDark"] = dark; _matMap["CharEyeWhite"] = eyeWhite;
            _matMap["CharVisor"] = visor; _matMap["CharTacticalVisor"] = visorMat; _matMap["CharJacket"] = jacketMat; _matMap["CharJacketTrim"] = jacketTrim;
            _matMap["CharPants"] = pantsMat; _matMap["CharPack"] = pack; _matMap["CharLed"] = led; _matMap["CharSuit"] = suit;
            _profile = new CharacterProfile { nickname = "Пилот_01", build = 1f, skinTone = 0.5f, hairstyle = 0, hairColor = 0.2f, faceStyle = 0, outfitStyle = 0, clothColor = 0.55f };
            // --- Пивот торса: сохраняем базовые 0.52/0.46/0.32 для телосложения (тесты/анимации), визуал компенсирует масштаб ---
            _torsoAnchor = RuntimeKit.Child("Torso", transform, new Vector3(0f, 1.30f, 0f)); _torsoAnchor.localScale = new Vector3(0.52f, 0.46f, 0.32f);
            _torsoVisual = RuntimeKit.Child("TorsoVisual", _torsoAnchor, Vector3.zero); _torsoVisual.localScale = new Vector3(1f / 0.52f, 1f / 0.46f, 1f / 0.32f);
            // --- Руки/ноги: имена и позиции совпадают с Animator Controller и Avatar Mask ---
            _armL = RuntimeKit.Child("ArmL", transform, new Vector3(-0.35f, 1.45f, 0f)); _elbowL = RuntimeKit.Child("ArmLElbow", _armL, new Vector3(0f, -0.34f, 0f));
            _armR = RuntimeKit.Child("ArmR", transform, new Vector3(0.35f, 1.45f, 0f)); _elbowR = RuntimeKit.Child("ArmRElbow", _armR, new Vector3(0f, -0.34f, 0f));
            _legL = RuntimeKit.Child("LegL", transform, new Vector3(-0.14f, 0.95f, 0f)); _kneeL = RuntimeKit.Child("LegLKnee", _legL, new Vector3(0f, -0.45f, 0f));
            _legR = RuntimeKit.Child("LegR", transform, new Vector3(0.14f, 0.95f, 0f)); _kneeR = RuntimeKit.Child("LegRKnee", _legR, new Vector3(0f, -0.45f, 0f));
            _rightHandSocket = RuntimeKit.Child("HandSocket", _elbowR, new Vector3(0f, -0.38f, 0.07f)); _rightHandSocket.localRotation = Quaternion.Euler(-12f, -8f, 0f);
            _armLBase = Quaternion.Euler(0f, 0f, -6f); _armRBase = Quaternion.Euler(0f, 0f, 6f); _armL.localRotation = _armLBase; _armR.localRotation = _armRBase;
            _armLBasePos = _armL.localPosition; _armRBasePos = _armR.localPosition;
            _legLBase = Quaternion.Euler(0f, 0f, -2f); _legRBase = Quaternion.Euler(0f, 0f, 2f); _legL.localRotation = _legLBase; _legR.localRotation = _legRBase;
            // --- Голова: HeadRoot (пивот 1.55), HelmetGroup, BareHead, HairRoot ---
            _headRoot = RuntimeKit.Child("HeadRoot", transform, new Vector3(0f, 1.55f, 0f));
            _helmetRoot = RuntimeKit.Child("HelmetGroup", _headRoot, Vector3.zero);
            _bareHeadRoot = RuntimeKit.Child("BareHead", _headRoot, Vector3.zero);
            _hairRoot = RuntimeKit.Child("HairRoot", _bareHeadRoot, Vector3.zero);
            for (int i = 0; i < _hairVariants.Length; i++) _hairVariants[i] = new List<GameObject>();
            for (int i = 0; i < _outfitDetails.Length; i++) _outfitDetails[i] = new List<GameObject>();
            BuildStylizedVisuals(layer); // v0.55: FBX-части из StylizedCrewMember.
            _eqInit = false; ApplyEquipment(); // Применяем текущее состояние (всё надето).
            // Animator Controller (v0.22): Blend Tree + слои руки/шлема.
            _animator = gameObject.AddComponent<Animator>();
            RuntimeAnimatorController ctrl = Resources.Load<RuntimeAnimatorController>("Prototype/Anim/PlayerLocomotion");
            if (ctrl != null) { _animator.runtimeAnimatorController = ctrl; _animator.applyRootMotion = false; _animator.updateMode = AnimatorUpdateMode.Normal; _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; }
            else Debug.LogWarning("[LunarVan] Animator Controller Prototype/Anim/PlayerLocomotion не найден — используется процедурная анимация.");
        }

        // v0.55: загружает чистый префаб из FBX (Resources/Prototype/Character/StylizedCrewMember) и раскладывает части по логическим пивотам.
        bool BuildStylizedVisuals(int layer)
        {
            GameObject prefab = Resources.Load<GameObject>("Prototype/Character/StylizedCrewMember");
            if (prefab == null) { Debug.LogWarning("[LunarVan] StylizedCrewMember prefab не найден в Resources/Prototype/Character — тело без FBX-визуала."); return false; }
            GameObject inst = Instantiate(prefab, transform, false); inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
            MeshFilter[] filters = inst.GetComponentsInChildren<MeshFilter>(true);
            int attached = 0;
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i]; if (mf == null || mf.sharedMesh == null) continue; MeshRenderer mr = mf.GetComponent<MeshRenderer>(); if (mr == null) continue;
                string name = mf.gameObject.name;
                Transform parent = PartParent(name); if (parent == null) continue;
                int style = OutfitStyleOf(name); int hair = HairstyleOf(name);
                mf.transform.SetParent(parent, false); mf.transform.localPosition = Vector3.zero; mf.transform.localRotation = Quaternion.identity; mf.transform.localScale = Vector3.one;
                if (layer != 0) RuntimeKit.SetLayer(mf.gameObject, layer); else RuntimeKit.SetLayer(mf.gameObject, 0);
                Material[] src = mr.sharedMaterials; Material[] dst = new Material[src.Length];
                for (int m = 0; m < src.Length; m++) { string mn = src[m] != null ? src[m].name : ""; int dot = mn.IndexOf('.'); if (dot > 0) mn = mn.Substring(0, dot); dst[m] = _matMap.TryGetValue(mn, out Material mapped) ? mapped : src[m]; }
                mr.sharedMaterials = dst;
                mr.shadowCastingMode = ShadowCastingMode.On; mr.receiveShadows = true;
                // Раскладываем по спискам экипировки/кастомизации.
                if (hair >= 0) _hairVariants[hair].Add(mf.gameObject);
                if (style >= 0) _outfitDetails[style].Add(mf.gameObject);
                if (name == "Beard" || name == "Mustache" || name == "BeardSideL" || name == "BeardSideR") _beardParts.Add(mf.gameObject);
                if (name == "TacticalVisor" || name == "VisorFrameTop" || name == "VisorFrameBottom" || name == "VisorStrapL" || name == "VisorStrapR") _visorParts.Add(mf.gameObject);
                if (name == "JacketTorso" || name.StartsWith("JacketArm")) _jacketParts.Add(mf.gameObject);
                if (name == "ArmL_Forearm" || name == "ArmR_Forearm") _baseForearmParts.Add(mf.gameObject); // v0.66: базовое предплечье (без куртки).
                if (name == "BaseTorso") _baseTorsoParts.Add(mf.gameObject); // v0.89: базовый торс (скрыт под курткой).
                if (name == "ArmL_Upper" || name == "ArmR_Upper") _baseUpperArmParts.Add(mf.gameObject); // v0.89: базовые плечи (скрыты под рукавами).
                if (name == "LegL_Thigh" || name == "LegR_Thigh" || name == "LegL_Shin" || name == "LegR_Shin") _baseLegParts.Add(mf.gameObject); // v0.89: базовые ноги (скрыты под штанами).
                if (name == "LegL_Foot" || name == "LegR_Foot") _baseFootParts.Add(mf.gameObject); // v0.89: базовые ступни (скрыты под ботинками).
                if (name == "PantsThighL" || name == "PantsThighR" || name == "PantsShinL" || name == "PantsShinR") _pantsParts.Add(mf.gameObject);
                if (name == "SuitBootL" || name == "SuitBootR") _shoesParts.Add(mf.gameObject);
                if (name == "Backpack") _backpackParts.Add(mf.gameObject);
                if (style >= 0 || name == "Backpack") _torsoScaleParts.Add(new ScalePart { T = mf.transform, Pos = Vector3.zero, Scale = Vector3.one }); // Масштаб телосложения по X/Z.
                attached++;
            }
            RuntimeKit.DestroySafe(inst); UsingStylizedModel = attached > 0;
            if (!UsingStylizedModel) Debug.LogWarning("[LunarVan] StylizedCrewMember: ни одна часть не привязана.");
            return UsingStylizedModel;
        }

        // Куда крепится часть FBX (по имени) — строго к логическим пивотам Animator.
        Transform PartParent(string n)
        {
            if (n == "BaseTorso" || n == "JacketTorso") return _torsoVisual;
            if (n == "ArmL_Upper" || n == "JacketArmL_Upper") return _armL;
            if (n == "ArmR_Upper" || n == "JacketArmR_Upper") return _armR;
            if (n == "ArmL_Forearm" || n == "ArmL_Hand" || n == "JacketArmL_Forearm") return _elbowL;
            if (n == "ArmR_Forearm" || n == "ArmR_Hand" || n == "JacketArmR_Forearm") return _elbowR;
            if (n == "LegL_Thigh" || n == "PantsThighL") return _legL;
            if (n == "LegR_Thigh" || n == "PantsThighR") return _legR;
            if (n == "LegL_Shin" || n == "LegL_Foot" || n == "PantsShinL" || n == "SuitBootL") return _kneeL;
            if (n == "LegR_Shin" || n == "LegR_Foot" || n == "PantsShinR" || n == "SuitBootR") return _kneeR;
            if (n.StartsWith("Hair")) return _hairRoot;
            if (IsHelmetPart(n)) return _helmetRoot;
            if (n == "HeadSkin" || n.StartsWith("Eye") || n.StartsWith("Brow") || n.StartsWith("Beard") || n == "Mustache" || n.StartsWith("TacticalVisor") || n.StartsWith("VisorFrame") || n.StartsWith("VisorStrap")) return _bareHeadRoot;
            if (n.StartsWith("Civ") || n == "Backpack") return transform;
            return transform;
        }
        static bool IsHelmetPart(string n) { return n == "Helmet" || n == "HelmetCrest" || n == "HelmetJaw" || n == "HelmetEarL" || n == "HelmetEarR" || n == "HelmetVisorFrame" || n == "Visor" || n == "HelmetStripe" || n == "LampL" || n == "LampR" || n == "HelmetVentL" || n == "HelmetVentR" || n == "HelmetAntennaL" || n == "HelmetAntennaR"; }
        static int HairstyleOf(string n) { if (n.Length > 4 && n.StartsWith("Hair") && char.IsDigit(n[4])) return Mathf.Clamp(n[4] - '0', 0, CharacterProfile.HairstyleCount - 1); return -1; }
        static int OutfitStyleOf(string n) { if (n.Length > 3 && n.StartsWith("Civ") && char.IsDigit(n[3])) return Mathf.Clamp(n[3] - '0', 0, CharacterProfile.OutfitStyleCount - 1); return -1; }

        // v0.58: восстановление ссылок УЖЕ материализованной в сцене/префабе модели (после загрузки сцены/инстанса префаба):
        // находит логические пивоты, FBX-части, материалы-экземпляры и заново раскладывает их по спискам экипировки/кастомизации.
        public void RebindExisting(bool preview)
        {
            IsPreviewModel = preview; // Режим превью (слой Preview).
            _torsoAnchor = transform.Find("Torso"); _torsoVisual = _torsoAnchor != null ? _torsoAnchor.Find("TorsoVisual") : null; // Торс.
            _armL = transform.Find("ArmL"); _elbowL = _armL != null ? _armL.Find("ArmLElbow") : null; _armR = transform.Find("ArmR"); _elbowR = _armR != null ? _armR.Find("ArmRElbow") : null; _rightHandSocket = _elbowR != null ? _elbowR.Find("HandSocket") : null; // Руки/кисть.
            _legL = transform.Find("LegL"); _kneeL = _legL != null ? _legL.Find("LegLKnee") : null; _legR = transform.Find("LegR"); _kneeR = _legR != null ? _legR.Find("LegRKnee") : null; // Ноги.
            _headRoot = transform.Find("HeadRoot"); _helmetRoot = _headRoot != null ? _headRoot.Find("HelmetGroup") : null; _bareHeadRoot = _headRoot != null ? _headRoot.Find("BareHead") : null; _hairRoot = _bareHeadRoot != null ? _bareHeadRoot.Find("HairRoot") : null; // Голова.
            _armLBase = Quaternion.Euler(0f, 0f, -6f); _armRBase = Quaternion.Euler(0f, 0f, 6f); _armLBasePos = new Vector3(-0.35f, 1.45f, 0f); _armRBasePos = new Vector3(0.35f, 1.45f, 0f); // Базовые позы рук.
            _legLBase = Quaternion.Euler(0f, 0f, -2f); _legRBase = Quaternion.Euler(0f, 0f, 2f); // Базовые позы ног.
            _jacketParts.Clear(); _baseForearmParts.Clear(); _baseTorsoParts.Clear(); _baseUpperArmParts.Clear(); _baseLegParts.Clear(); _baseFootParts.Clear(); _pantsParts.Clear(); _shoesParts.Clear(); _backpackParts.Clear(); _beardParts.Clear(); _visorParts.Clear(); _torsoScaleParts.Clear(); // Чистим списки.
            for (int i = 0; i < _hairVariants.Length; i++) _hairVariants[i] = new List<GameObject>(); for (int i = 0; i < _outfitDetails.Length; i++) _outfitDetails[i] = new List<GameObject>(); // Причёски/комплекты.
            _matMap.Clear(); _skinMat = null; _hairMat = null; _clothTopMat = null; _legClothMat = null; _civilAccentMat = null; // Материалы.
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true)) // По всем рендерерам модели.
            {
                if (r == null) continue; Material[] mats = r.sharedMaterials; for (int m = 0; m < mats.Length; m++) // Материалы частей.
                {
                    Material mat = mats[m]; if (mat == null) continue; string mn = mat.name; // Имя материала.
                    if (mn == "CharSkinInstance") _skinMat = mat; else if (mn == "CharHairInstance") _hairMat = mat; else if (mn == "CharClothTopInstance") _clothTopMat = mat; else if (mn == "CharClothLegsInstance") _legClothMat = mat; else if (mn == "CharCivilAccentInstance") _civilAccentMat = mat; // Цветные экземпляры.
                    if (!_matMap.ContainsKey(mn) && !mn.EndsWith("Instance")) _matMap[mn] = mat; // Остальные материалы FBX → ключи Char*.
                }
                string name = r.gameObject.name; int style = OutfitStyleOf(name); int hair = HairstyleOf(name); // Категории части.
                if (hair >= 0) _hairVariants[hair].Add(r.gameObject); if (style >= 0) _outfitDetails[style].Add(r.gameObject); // Причёски/комплекты.
                if (name == "Beard" || name == "Mustache" || name == "BeardSideL" || name == "BeardSideR") _beardParts.Add(r.gameObject); // Борода/усы.
                if (name == "TacticalVisor" || name == "VisorFrameTop" || name == "VisorFrameBottom" || name == "VisorStrapL" || name == "VisorStrapR") _visorParts.Add(r.gameObject); // Визор.
                if (name == "JacketTorso" || name.StartsWith("JacketArm")) _jacketParts.Add(r.gameObject); // Куртка.
                if (name == "ArmL_Forearm" || name == "ArmR_Forearm") _baseForearmParts.Add(r.gameObject); // v0.89: базовые предплечья.
                if (name == "BaseTorso") _baseTorsoParts.Add(r.gameObject); // v0.89: базовый торс.
                if (name == "ArmL_Upper" || name == "ArmR_Upper") _baseUpperArmParts.Add(r.gameObject); // v0.89: базовые плечи.
                if (name == "LegL_Thigh" || name == "LegR_Thigh" || name == "LegL_Shin" || name == "LegR_Shin") _baseLegParts.Add(r.gameObject); // v0.89: базовые ноги.
                if (name == "LegL_Foot" || name == "LegR_Foot") _baseFootParts.Add(r.gameObject); // v0.89: базовые ступни.
                if (name == "PantsThighL" || name == "PantsThighR" || name == "PantsShinL" || name == "PantsShinR") _pantsParts.Add(r.gameObject); // Штаны.
                if (name == "SuitBootL" || name == "SuitBootR") _shoesParts.Add(r.gameObject); // Ботинки.
                if (name == "Backpack") _backpackParts.Add(r.gameObject); // Рюкзак.
                if (style >= 0 || name == "Backpack") _torsoScaleParts.Add(new ScalePart { T = r.transform, Pos = Vector3.zero, Scale = Vector3.one }); // Масштаб телосложения (базовые поза/масштаб).
            }
            UsingStylizedModel = _matMap.Count > 0 || _jacketParts.Count > 0 || _hairVariants[0].Count > 0; // Модель из FBX.
            _animator = GetComponent<Animator>(); _eqInit = false; _firstPerson = false; _profile = new CharacterProfile { nickname = "Пилот_01", build = 1f, skinTone = 0.5f, hairstyle = 0, hairColor = 0.2f, faceStyle = 0, outfitStyle = 0, clothColor = 0.55f }; // Animator и профиль по умолчанию.
        }

        public void ApplyProfile(CharacterProfile profile, bool showNickname = false)
        {
            if (profile == null) return; _profile = profile.Clone(); _profile.Sanitize(); RefreshCustomizationVisual();
            if (showNickname && !string.IsNullOrEmpty(_profile.nickname))
            {
                if (NicknameTag == null) { GameObject tagGo = RuntimeKit.Child("NicknameTag", transform, new Vector3(0f, 2.12f, 0f)).gameObject; NicknameTag = tagGo.AddComponent<PlayerNicknameTag>(); }
                NicknameTag.World = World; NicknameTag.gameObject.SetActive(true); NicknameTag.Initialize(_profile.nickname, World);
            }
            else if (NicknameTag != null) NicknameTag.gameObject.SetActive(false);
        }
        public void SetWorld(WorldBootstrap world) { World = world; if (NicknameTag != null) NicknameTag.World = world; }
        public void SetNicknameVisible(bool visible) { if (NicknameTag != null) NicknameTag.gameObject.SetActive(visible && !string.IsNullOrEmpty(NicknameTag.Nickname) && !_firstPerson); }

        void RefreshCustomizationVisual()
        {
            if (_profile == null) return;
            int hs = Mathf.Clamp(_profile.hairstyle, 0, CharacterProfile.HairstyleCount - 1); int fs = Mathf.Clamp(_profile.faceStyle, 0, CharacterProfile.FaceStyleCount - 1); int os = Mathf.Clamp(_profile.outfitStyle, 0, CharacterProfile.OutfitStyleCount - 1);
            AppliedHairstyle = hs; AppliedFaceStyle = fs; AppliedOutfitStyle = os;
            float factor = Mathf.Clamp(_profile.build, CharacterProfile.BuildMin, CharacterProfile.BuildMax); AppliedBuild = factor;
            if (_torsoAnchor != null) _torsoAnchor.localScale = new Vector3(0.52f * factor, 0.46f, 0.32f * factor); // Базовый пивот торса (совместимость с тестами).
            for (int i = 0; i < _torsoScaleParts.Count; i++) { ScalePart sp = _torsoScaleParts[i]; if (sp.T == null) continue; sp.T.localPosition = new Vector3(sp.Pos.x * factor, sp.Pos.y, sp.Pos.z); sp.T.localScale = new Vector3(sp.Scale.x * factor, sp.Scale.y, sp.Scale.z * factor); }
            if (_armL != null) _armL.localPosition = new Vector3(_armLBasePos.x * factor, _armLBasePos.y, _armLBasePos.z); if (_armR != null) _armR.localPosition = new Vector3(_armRBasePos.x * factor, _armRBasePos.y, _armRBasePos.z);
            SetMatColor(_skinMat, _profile.SkinColor); SetMatColor(_hairMat, _profile.HairToneColor);
            SetMatColor(_clothTopMat, _eqJacket ? CharacterProfile.SuitSleeveColor : _profile.ClothTintColor); SetMatColor(_legClothMat, _eqPants ? CharacterProfile.SuitPantsColor : _profile.ClothPantsColor); SetMatColor(_civilAccentMat, _profile.ClothAccentColor);
            for (int i = 0; i < _hairVariants.Length; i++) { bool on = !_eqHelmet && i == hs; for (int k = 0; k < _hairVariants[i].Count; k++) if (_hairVariants[i][k] != null) _hairVariants[i][k].SetActive(on); }
            bool beard = (fs == 1 || fs == 3); bool visor = (fs == 2 || fs == 3); SetParts(_beardParts, beard); SetParts(_visorParts, visor);
            for (int s = 0; s < _outfitDetails.Length; s++) { bool on = !_eqJacket && s == os; for (int k = 0; k < _outfitDetails[s].Count; k++) if (_outfitDetails[s][k] != null) _outfitDetails[s][k].SetActive(on); }
        }
        static void SetMatColor(Material m, Color c) { if (m == null) return; if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); if (m.HasProperty("_Color")) m.SetColor("_Color", c); }

        public void SetFirstPerson(bool firstPerson)
        {
            if (_firstPerson == firstPerson && _headRoot != null) { if (_headRoot.gameObject.activeSelf && _eqInit) ApplyHeadRendererMode(); return; }
            _firstPerson = firstPerson; ApplyEquipment();
        }
        public void SetEquipment(bool helmet, bool jacket, bool pants, bool shoes, bool backpack)
        {
            if (_eqInit && helmet == _eqHelmet && jacket == _eqJacket && pants == _eqPants && shoes == _eqShoes && backpack == _eqBackpack) return;
            _eqHelmet = helmet; _eqJacket = jacket; _eqPants = pants; _eqShoes = shoes; _eqBackpack = backpack; _eqInit = true; ApplyEquipment();
        }
        void ApplyEquipment()
        {
            if (_headRoot != null) _headRoot.gameObject.SetActive(true);
            if (_helmetRoot != null) _helmetRoot.gameObject.SetActive(_eqHelmet);
            if (_bareHeadRoot != null) _bareHeadRoot.gameObject.SetActive(true);
            SetParts(_jacketParts, _eqJacket); SetParts(_baseForearmParts, !_eqJacket); SetParts(_baseUpperArmParts, !_eqJacket); SetParts(_baseTorsoParts, !_eqJacket); // v0.89: под курткой скрыто всё старое базовое тело верха.
            SetParts(_pantsParts, _eqPants); SetParts(_baseLegParts, !_eqPants); SetParts(_shoesParts, _eqShoes); SetParts(_baseFootParts, !_eqShoes); SetParts(_backpackParts, _eqBackpack); // v0.89: под штанами/ботинками скрыты старые базовые ноги и ступни.
            RefreshCustomizationVisual(); ApplyHeadRendererMode();
            if (NicknameTag != null && _firstPerson) NicknameTag.gameObject.SetActive(false);
        }
        void ApplyHeadRendererMode()
        {
            if (_headRoot == null) return; Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++) { if (rs[i] == null) continue; rs[i].shadowCastingMode = _firstPerson ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On; rs[i].receiveShadows = true; }
        }
        public bool HeadRenderersShadowsOnly { get { if (_headRoot == null) return false; Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true); bool any = false; for (int i = 0; i < rs.Length; i++) { if (rs[i] == null) continue; any = true; if (rs[i].shadowCastingMode != ShadowCastingMode.ShadowsOnly) return false; } return any; } }
        public bool HeadRenderersVisibleOn { get { if (_headRoot == null) return false; Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true); bool any = false; for (int i = 0; i < rs.Length; i++) { if (rs[i] == null) continue; any = true; if (rs[i].shadowCastingMode != ShadowCastingMode.On) return false; } return any; } }
        static void SetParts(List<GameObject> parts, bool on) { for (int i = 0; i < parts.Count; i++) if (parts[i] != null && parts[i].activeSelf != on) parts[i].SetActive(on); }

        public bool SeatedVisual { get; private set; } // v0.95: активна ли сидячая поза (IsSeated в Animator).
        public float LastPlanarSpeed { get; private set; } // v0.95: фактическая скорость (м/с) для строгого выбора Idle/Walk/Run.

        // v0.95: seated=true — сидячая поза Seated (Idle/Walk/Run/Jump полностью выключаются, триггеры Jump/Land сбрасываются).
        // planarSpeed — фактическая скорость движения (м/с); если < 0, используется speed (совместимость со старыми вызовами).
        public void AnimateLocomotion(float velocityX, float velocityZ, float speed, bool grounded, bool sprint, bool justJumped, bool justLanded, float dt, bool seated = false, float planarSpeed = -1f)
        {
            _lastVelocityX = velocityX; _lastVelocityZ = velocityZ; SeatedVisual = seated;
            float sp = planarSpeed >= 0f ? planarSpeed : speed; LastPlanarSpeed = sp;
            if (AnimatorReady)
            {
                _animator.SetFloat("VelocityX", velocityX); _animator.SetFloat("VelocityZ", velocityZ);
                _animator.SetFloat("Speed", Mathf.Max(0f, sp)); _animator.SetBool("IsSeated", seated);
                _animator.SetBool("Sprint", seated ? false : sprint); _animator.SetBool("IsGrounded", seated ? true : grounded);
                if (seated) { _animator.ResetTrigger("Jump"); _animator.ResetTrigger("Land"); }
                else { if (justJumped) { _animator.SetTrigger("Jump"); _jumpTriggers++; JumpAnimCount++; } if (justLanded) { _animator.SetTrigger("Land"); _landTriggers++; LandAnimCount++; } }
                return;
            }
            if (!seated) AnimateProcedural(speed, grounded, dt);
        }
        public void Animate(float speed, bool grounded, float dt) { if (AnimatorReady) { AnimateLocomotion(0f, speed, speed, grounded, speed > 4.4f, false, false, dt, false, speed); return; } AnimateProcedural(speed, grounded, dt); }

        // v1.01: получатель Animation Event "OnFootstep" из клипов Walk*/Run* (Animator висит на CharacterBody/RemoteBody).
        FootstepSystem _footstepOwner; // Система шагов локального игрока (у удалённых/превью — null, шаги приходят по сети/не нужны).
        public void SetFootstepOwner(FootstepSystem footsteps) { _footstepOwner = footsteps; } // Назначает владельца шагов.
        public bool HasFootstepOwner => _footstepOwner != null; // Есть ли локальная система шагов.
        public void OnFootstep() { if (_footstepOwner != null) _footstepOwner.OnFootstep(); } // Вызывается Animation Event строго в кадр постановки стопы.
        void AnimateProcedural(float speed, bool grounded, float dt)
        {
            if (dt <= 0f) return; float target = Mathf.Clamp01(speed / 4.0f); _smoothedSpeed = Mathf.MoveTowards(_smoothedSpeed, target, dt * 6f);
            if (_smoothedSpeed > 0.01f) _walkPhase += dt * (5f + 4f * _smoothedSpeed) * (grounded ? 1f : 0.5f);
            float swing = Mathf.Sin(_walkPhase) * 28f * _smoothedSpeed * (grounded ? 1f : 0.45f); float armSwing = Mathf.Sin(_walkPhase) * 22f * _smoothedSpeed * (grounded ? 1f : 0.6f);
            if (_legL != null) _legL.localRotation = _legLBase * Quaternion.Euler(-swing, 0f, 0f); if (_legR != null) _legR.localRotation = _legRBase * Quaternion.Euler(swing, 0f, 0f);
            if (_armL != null) _armL.localRotation = _armLBase * Quaternion.Euler(armSwing, 0f, 0f); if (_armR != null) _armR.localRotation = _armRBase * Quaternion.Euler(-armSwing, 0f, 0f);
            if (!grounded) { if (_legL != null) _legL.localRotation = _legLBase * Quaternion.Euler(-10f, 0f, 0f); if (_legR != null) _legR.localRotation = _legRBase * Quaternion.Euler(12f, 0f, 0f); }
        }

        public bool HelmetVisualActive => _helmetRoot != null && _helmetRoot.gameObject.activeSelf;
        public bool BareHeadVisualActive => _bareHeadRoot != null && _bareHeadRoot.gameObject.activeSelf && _headRoot != null && _headRoot.gameObject.activeInHierarchy;
        public bool HeadRootActive => _headRoot != null && _headRoot.gameObject.activeInHierarchy;
        public bool HeadVisibleToOthers => HeadRootActive && !_firstPerson;
        public bool JacketVisualActive => _jacketParts.Count > 0 && _jacketParts[0] != null && _jacketParts[0].activeSelf;
        public bool PantsVisualActive => _pantsParts.Count > 0 && _pantsParts[0] != null && _pantsParts[0].activeSelf;
        public bool ShoesVisualActive => _shoesParts.Count > 0 && _shoesParts[0] != null && _shoesParts[0].activeSelf;
        public bool BackpackVisualActive => _backpackParts.Count > 0 && _backpackParts[0] != null && _backpackParts[0].activeSelf;
        public Animator AnimatorComponent => _animator; public bool AnimatorReady => _animator != null && _animator.runtimeAnimatorController != null; public Transform RightHandSocket => _rightHandSocket;
        public const int EquipLayerIndex = 1; public bool EquipLayerReady => AnimatorReady && _animator.layerCount > EquipLayerIndex;
        public void PlayEquipState(int stateHash, float normalizedTime = 0f) { if (!EquipLayerReady) return; _animator.Play(stateHash, EquipLayerIndex, normalizedTime); }
        public void SetEquipLayerWeight(float weight) { if (EquipLayerReady) _animator.SetLayerWeight(EquipLayerIndex, Mathf.Clamp01(weight)); }
        public float EquipLayerWeight => EquipLayerReady ? _animator.GetLayerWeight(EquipLayerIndex) : 0f;
        public const int HelmetLayerIndex = 2; public bool HelmetLayerReady => AnimatorReady && _animator.layerCount > HelmetLayerIndex;
        public void PlayHelmetState(int stateHash, float normalizedTime = 0f) { if (!HelmetLayerReady) return; _animator.Play(stateHash, HelmetLayerIndex, normalizedTime); }
        public void SetHelmetLayerWeight(float weight) { if (HelmetLayerReady) _animator.SetLayerWeight(HelmetLayerIndex, Mathf.Clamp01(weight)); }
        public float HelmetLayerWeight => HelmetLayerReady ? _animator.GetLayerWeight(HelmetLayerIndex) : 0f;
        Coroutine _helmetMotionRoutine;
        public void PlayHelmetMotion(bool wear, float totalSeconds)
        {
            if (!HelmetLayerReady) return; if (_helmetMotionRoutine != null) StopCoroutine(_helmetMotionRoutine);
            _helmetMotionRoutine = StartCoroutine(HelmetMotionRoutine(wear, Mathf.Max(0.05f, totalSeconds)));
        }
        IEnumerator HelmetMotionRoutine(bool wear, float totalSeconds)
        {
            SetHelmetLayerWeight(1f); PlayHelmetState(Animator.StringToHash(wear ? "HelmetWearTP" : "HelmetRemoveTP"), 0f);
            yield return new WaitForSeconds(totalSeconds); PlayHelmetState(Animator.StringToHash("HelmetIdle"), 0f); SetHelmetLayerWeight(0f); _helmetMotionRoutine = null;
        }
        public void StopHelmetMotion()
        {
            if (_helmetMotionRoutine != null) { StopCoroutine(_helmetMotionRoutine); _helmetMotionRoutine = null; }
            if (HelmetLayerReady) { PlayHelmetState(Animator.StringToHash("HelmetIdle"), 0f); SetHelmetLayerWeight(0f); }
        }
        public bool FirstPerson => _firstPerson; public bool HeadHidden => _firstPerson && _headRoot != null && _headRoot.gameObject.activeInHierarchy;
        public bool ArmsVisible => _armR != null && _armR.gameObject.activeInHierarchy && _armL != null && _armL.gameObject.activeInHierarchy;
        public Transform RightArm => _armR; public Transform RightElbow => _elbowR;
        public int JumpAnimCount { get; private set; } public int LandAnimCount { get; private set; }
        public float LastVelocityX => _lastVelocityX; public float LastVelocityZ => _lastVelocityZ;
    }
}
