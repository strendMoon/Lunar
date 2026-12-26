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
            Material suit = RuntimeKit.Lit("CharSuit", new Color(0.62f, 0.68f, 0.72f), 0.15f, 0.32f);
            Material suitDark = RuntimeKit.Lit("CharSuitDark", new Color(0.13f, 0.16f, 0.20f), 0.30f, 0.30f);
            Material accent = RuntimeKit.Lit("CharAccent", new Color(0.08f, 0.58f, 0.74f), 0.35f, 0.42f, new Color(0.04f, 0.28f, 0.38f));
            Material yellow = RuntimeKit.Lit("CharHazard", new Color(0.96f, 0.72f, 0.16f), 0.15f, 0.35f, new Color(0.30f, 0.20f, 0.03f));
            Material glove = RuntimeKit.Lit("CharGlove", new Color(0.20f, 0.23f, 0.27f), 0.20f, 0.30f);
            Material boot = RuntimeKit.Lit("CharBoot", new Color(0.13f, 0.15f, 0.19f), 0.08f, 0.34f);
            Material pack = RuntimeKit.Lit("CharPack", new Color(0.33f, 0.38f, 0.43f), 0.35f, 0.36f);
            Material visor = RuntimeKit.Lit("CharVisor", new Color(0.02f, 0.06f, 0.12f), 0.70f, 0.90f, new Color(0.03f, 0.12f, 0.20f));
            Material led = RuntimeKit.Lit("CharLed", new Color(0.40f, 0.92f, 1f), 0f, 0.35f, new Color(0.45f, 1.3f, 1.7f));
            Material jacketMat = RuntimeKit.Lit("CharJacket", new Color(0.20f, 0.31f, 0.40f), 0.28f, 0.34f);
            Material jacketTrim = RuntimeKit.Lit("CharJacketTrim", new Color(0.94f, 0.52f, 0.22f), 0.15f, 0.35f);
            Material pantsMat = RuntimeKit.Lit("CharPants", new Color(0.17f, 0.23f, 0.34f), 0.20f, 0.32f);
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
                if (name == "PantsThighL" || name == "PantsThighR" || name == "PantsShinL" || name == "PantsShinR") _pantsParts.Add(mf.gameObject);
                if (name == "SuitBootL" || name == "SuitBootR") _shoesParts.Add(mf.gameObject);
                if (name == "Backpack") _backpackParts.Add(mf.gameObject);
                if (style >= 0 || name == "Backpack") _torsoScaleParts.Add(new ScalePart { T = mf.transform, Pos = Vector3.zero, Scale = Vector3.one }); // Масштаб телосложения по X/Z.
                attached++;
            }
            Destroy(inst); UsingStylizedModel = attached > 0;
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
            SetParts(_jacketParts, _eqJacket); SetParts(_pantsParts, _eqPants); SetParts(_shoesParts, _eqShoes); SetParts(_backpackParts, _eqBackpack);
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

        public void AnimateLocomotion(float velocityX, float velocityZ, float speed, bool grounded, bool sprint, bool justJumped, bool justLanded, float dt)
        {
            _lastVelocityX = velocityX; _lastVelocityZ = velocityZ;
            if (AnimatorReady) { _animator.SetFloat("VelocityX", velocityX); _animator.SetFloat("VelocityZ", velocityZ); _animator.SetBool("Sprint", sprint); _animator.SetBool("IsGrounded", grounded); if (justJumped) { _animator.SetTrigger("Jump"); _jumpTriggers++; JumpAnimCount++; } if (justLanded) { _animator.SetTrigger("Land"); _landTriggers++; LandAnimCount++; } return; }
            AnimateProcedural(speed, grounded, dt);
        }
        public void Animate(float speed, bool grounded, float dt) { if (AnimatorReady) { AnimateLocomotion(0f, speed, speed, grounded, speed > 4.4f, false, false, dt); return; } AnimateProcedural(speed, grounded, dt); }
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
