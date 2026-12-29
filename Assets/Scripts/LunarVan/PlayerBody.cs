using System; // StringComparison.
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
    [DefaultExecutionOrder(10000)] // v1.22: двухзвенный IK рук на руле выполняется в LateUpdate после Animator и HandItemVisualizer.
    public class PlayerBody : MonoBehaviour
    {
        Transform _torsoAnchor, _torsoVisual; // Логический пивот торса (масштаб телосложения) и визуал торса (компенсация масштаба).
        Transform _headRoot, _helmetRoot, _bareHeadRoot, _hairRoot; // Голова, шлем, лицо/причёска.
        Transform _armL, _armR, _elbowL, _elbowR, _rightHandSocket; // Руки и правая кисть (RightHandSocket).
        Transform _legL, _legR, _kneeL, _kneeR; // Ноги и колени.
        Animator _animator; // Animator (Blend Tree + слой UpperBodyEquip).
        readonly List<GameObject> _jacketParts = new List<GameObject>(); // Скафандр-куртка (торс + рукава).
        readonly List<GameObject> _pantsParts = new List<GameObject>(); // Штаны скафандра.
        readonly List<GameObject> _shoesParts = new List<GameObject>(); // Ботинки скафандра.
        readonly List<GameObject> _backpackParts = new List<GameObject>(); // Рюкзак с баллонами.
        readonly List<GameObject>[] _hairVariants = new List<GameObject>[CharacterProfile.HairstyleCount]; // 5 причёсок.
        readonly List<GameObject>[] _outfitDetails = new List<GameObject>[CharacterProfile.OutfitStyleCount]; // 4 гражданских комплекта.
        bool _suitSplitDone; SkinnedMeshRenderer _suitBodySmr; Mesh _suitFullMesh, _suitFirstPersonMesh; SkinnedMeshRenderer _suitFirstPersonSmr; // v1.38: полный SuitBody остаётся на месте (в 1-м лице — ShadowsOnly, тени всего тела), а видимый меш 1-го лица (руки + ноги, без торса/воротника) рисует отдельный SMR на том же скелете.
        public bool SuitBodySplitForFirstPerson => _suitSplitDone; // Подготовлен ли меш 1-го лица (для тестов).
        public bool FirstPersonTorsoHidden => _firstPerson && _suitSplitDone && _suitFirstPersonSmr != null && _suitFirstPersonSmr.enabled && _suitBodySmr != null && _suitBodySmr.shadowCastingMode == ShadowCastingMode.ShadowsOnly; // Скрыт ли торс/воротник в 1-м лице.
        public bool FirstPersonLegsVisible => _firstPerson && _suitSplitDone && _suitFirstPersonSmr != null && _suitFirstPersonSmr.enabled && _suitFirstPersonMesh != null; // Видны ли руки+ноги в 1-м лице.
        public Renderer SuitBodyHiddenRenderer => _suitSplitDone ? _suitBodySmr : null; // Полный рендерер SuitBody (в 1-м лице — ShadowsOnly).
        public Renderer FirstPersonSuitRenderer => _suitSplitDone ? _suitFirstPersonSmr : null; // Видимый рендерер рук/ног 1-го лица.
        float _cameraPitchDeg; // v1.38: вертикальный наклон камеры 1-го лица (градусы) для привязки правой руки/предмета.
        float _firstPersonEyeLocalZ = 0.40f; // v1.47: локальная Z-координата глаз камеры относительно корпуса (0.40 + 0.16 якорь + сдвиг туловища).
        PlayerRig _ownerRig; bool _ownerRigSearched; // Владелец-игрок (для синхронизации луча резака после Pitch-доворота руки).
        readonly List<GameObject> _beardParts = new List<GameObject>(); // Борода/усы.
        readonly List<GameObject> _visorParts = new List<GameObject>(); // Тактический визор.
        struct ScalePart { public Transform T; public Vector3 Pos; public Vector3 Scale; } // Деталь, масштабируемая телосложением (гражданские комплекты/рюкзак).
        readonly List<ScalePart> _torsoScaleParts = new List<ScalePart>(); // Прямые дочерние объекты, масштабируемые по X/Z.
        bool _eqHelmet = true, _eqJacket = true, _eqPants = true, _eqShoes = true, _eqBackpack = true; bool _eqInit; // Экипировка.
        Quaternion _armLBase, _armRBase, _legLBase, _legRBase; // Базовые позы конечностей.
        Vector3 _armLBasePos, _armRBasePos; // Базовые позиции плеч.
        bool _ragdollActive; // v1.46: активен физический Ragdoll — визуальные пивоты ведёт RagdollController, Animator/IK отключены.
        public RagdollController Ragdoll { get; private set; } // v1.46: контроллер тряпичной куклы (11 костей) для этого тела.
        public Transform RagdollTorso => _torsoAnchor; public Transform RagdollHead => _headRoot; // v1.46: доступ к пивотам для RagdollController.
        public Transform RagdollArmL => _armL; public Transform RagdollElbowL => _elbowL; public Transform RagdollArmR => _armR; public Transform RagdollElbowR => _elbowR; // Руки.
        public Transform RagdollLegL => _legL; public Transform RagdollKneeL => _kneeL; public Transform RagdollLegR => _legR; public Transform RagdollKneeR => _kneeR; // Ноги.
        public Transform RagdollBackpack { get { if (_backpackParts.Count > 0 && _backpackParts[0] != null) return _backpackParts[0].transform; return transform.Find("Backpack"); } } // Рюкзак (висит на корне тела — в ragdoll следует за грудью).
        bool _firstPerson; // Режим первого лица (голова ShadowsOnly).
        float _walkPhase, _smoothedSpeed; // Процедурный fallback.
        Material _skinMat, _hairMat, _clothTopMat, _legClothMat, _civilAccentMat; // Уникальные материалы персонажа.
        // v1.17.3: уникальные материалы 4 основных слотов кастомизации скафандра (Mat_*) — цвета задаются профилем (вкл. сеть Radmin VPN).
        Material _helmetMat, _jacketMat, _pantsMat, _bootsMat, _visorMat;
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
        public bool RemoteVisibleOnly { get; private set; } // v1.63: тело удалённого напарника (!IsOwner) — 1-й вид/ShadowsOnly запрещён.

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
            // v1.63: НЕ создаём материалы через Shader.Find/с нуля в рантайме — клонируем рабочие материалы
            // персонажа из Resources/Prototype/Character/Materials (те же, что назначены на StylizedCrewMember.prefab, URP/Lit).
            Material suit = CharacterMaterial("CharSuit", false, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.45f);
            Material suitDark = CharacterMaterial("CharSuitDark", false, new Color(0.065f, 0.105f, 0.175f), 0.20f, 0.42f);
            Material accent = CharacterMaterial("CharAccent", false, new Color(0.095f, 0.165f, 0.285f), 0.25f, 0.42f);
            Material yellow = CharacterMaterial("CharHazard", false, new Color(0.84f, 0.66f, 0.24f), 0.35f, 0.40f, new Color(0.10f, 0.07f, 0.02f));
            Material glove = CharacterMaterial("CharGlove", false, new Color(0.80f, 0.79f, 0.74f), 0.02f, 0.50f); // v0.89: светлая кисть по референсу.
            Material boot = CharacterMaterial("CharBoot", false, new Color(0.70f, 0.70f, 0.67f), 0.05f, 0.48f);
            Material pack = CharacterMaterial("CharPack", false, new Color(0.78f, 0.79f, 0.76f), 0.10f, 0.46f);
            Material visor = CharacterMaterial("CharVisor", false, new Color(0.105f, 0.085f, 0.035f), 0.55f, 0.22f, new Color(0.05f, 0.035f, 0.01f)); // v0.89: бронзово-оливковый визор.
            Material led = CharacterMaterial("CharLed", false, new Color(0.92f, 0.65f, 0.28f), 0f, 0.35f, new Color(0.65f, 0.38f, 0.10f));
            Material jacketMat = CharacterMaterial("CharJacket", false, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.52f);
            Material jacketTrim = CharacterMaterial("CharJacketTrim", false, new Color(0.86f, 0.29f, 0.055f), 0.08f, 0.42f);
            Material pantsMat = CharacterMaterial("CharPants", false, new Color(0.85f, 0.82f, 0.75f), 0.05f, 0.48f);
            Material skin = CharacterMaterial("CharSkin", false, new Color(0.86f, 0.68f, 0.56f), 0.0f, 0.30f);
            Material hair = CharacterMaterial("CharHair", false, new Color(0.16f, 0.12f, 0.10f), 0.0f, 0.25f);
            Material dark = CharacterMaterial("CharDark", false, new Color(0.04f, 0.05f, 0.07f), 0.20f, 0.30f);
            Material eyeWhite = CharacterMaterial("CharEyeWhite", false, new Color(0.95f, 0.95f, 0.92f), 0.0f, 0.55f);
            Material visorMat = CharacterMaterial("CharTacticalVisor", false, new Color(0.05f, 0.25f, 0.38f), 0.65f, 0.88f, new Color(0.08f, 0.55f, 0.9f));
            // v1.17.3: чистые материалы слотов скафандра (без PBR-карт ткани — ровные цвета и чистые границы).
            Material helmetLampMat = CharacterMaterial("Mat_Helmet_Lamp", false, new Color(0.95f, 0.88f, 0.70f), 0.0f, 0.30f, new Color(0.9f, 0.8f, 0.55f));
            Material accentsMat = CharacterMaterial("Mat_Suit_Accents", false, new Color(0.86f, 0.29f, 0.055f), 0.08f, 0.42f);
            Material accentsDarkMat = CharacterMaterial("Mat_Suit_Accents_Dark", false, new Color(0.065f, 0.105f, 0.175f), 0.20f, 0.42f);
            Material accentsLightMat = CharacterMaterial("Mat_Suit_Accents_Light", false, new Color(0.78f, 0.79f, 0.76f), 0.10f, 0.46f);
            // Уникальные экземпляры (цвета профиля не влияют на других персонажей); в Edit Mode — общие ассеты, чтобы префаб сохранил рабочие ссылки.
            _skinMat = CharacterMaterial("CharSkin", true, new Color(0.86f, 0.68f, 0.56f), 0.0f, 0.30f); _hairMat = CharacterMaterial("CharHair", true, new Color(0.16f, 0.12f, 0.10f), 0.0f, 0.25f);
            _clothTopMat = CharacterMaterial("CharClothTop", true, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.45f); _legClothMat = CharacterMaterial("CharClothLegs", true, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.45f);
            _civilAccentMat = CharacterMaterial("CharCivilAccent", true, new Color(0.095f, 0.165f, 0.285f), 0.25f, 0.42f);
            _helmetMat = CharacterMaterial("Mat_Helmet_Body", true, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.44f); _visorMat = CharacterMaterial("Mat_Helmet_Visor", true, new Color(0.035f, 0.07f, 0.095f), 0.45f, 0.14f, new Color(0.015f, 0.035f, 0.055f));
            _jacketMat = CharacterMaterial("Mat_Suit_Jacket", true, new Color(0.87f, 0.84f, 0.77f), 0.05f, 0.47f); _pantsMat = CharacterMaterial("Mat_Suit_Pants", true, new Color(0.85f, 0.82f, 0.75f), 0.05f, 0.47f); _bootsMat = CharacterMaterial("Mat_Suit_Boots", true, new Color(0.64f, 0.64f, 0.62f), 0.06f, 0.44f);
            _matMap["CharSkin"] = _skinMat; _matMap["CharHair"] = _hairMat; _matMap["CharClothTop"] = _clothTopMat; _matMap["CharClothLegs"] = _legClothMat;
            _matMap["CharCivilAccent"] = _civilAccentMat; _matMap["CharGlove"] = glove; _matMap["CharBoot"] = boot; _matMap["CharSuitDark"] = suitDark;
            _matMap["CharAccent"] = accent; _matMap["CharHazard"] = yellow; _matMap["CharDark"] = dark; _matMap["CharEyeWhite"] = eyeWhite;
            _matMap["CharVisor"] = visor; _matMap["CharTacticalVisor"] = visorMat; _matMap["CharJacket"] = jacketMat; _matMap["CharJacketTrim"] = jacketTrim;
            _matMap["CharPants"] = pantsMat; _matMap["CharPack"] = pack; _matMap["CharLed"] = led; _matMap["CharSuit"] = suit;
            // v1.17.3: новые чистые слоты скафандра (и алиасы старых имён для совместимости).
            _matMap["Mat_Helmet_Body"] = _helmetMat; _matMap["Mat_Helmet_Visor"] = _visorMat; _matMap["Mat_Helmet_Lamp"] = helmetLampMat;
            _matMap["Mat_Suit_Jacket"] = _jacketMat; _matMap["Mat_Suit_Pants"] = _pantsMat; _matMap["Mat_Suit_Boots"] = _bootsMat;
            _matMap["Mat_Suit_Accents"] = accentsMat; _matMap["Mat_Suit_Accents_Dark"] = accentsDarkMat; _matMap["Mat_Suit_Accents_Light"] = accentsLightMat;
            _matMap["CharJacket"] = _jacketMat; _matMap["CharSuit"] = _jacketMat; _matMap["CharPants"] = _pantsMat; _matMap["CharBoot"] = _bootsMat; _matMap["CharGlove"] = accentsLightMat;
            _matMap["CharSuitDark"] = accentsDarkMat; _matMap["CharJacketTrim"] = accentsMat; _matMap["CharPack"] = accentsLightMat; _matMap["CharVisor"] = _visorMat; _matMap["CharLed"] = helmetLampMat;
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
            AttachSocketToRightHandBone(); // v1.17.2: RightHandSocket — жёсткий дочерний объект кости кисти HandR (а не предплечья).
            RebindSuitBodyBones(); // v1.17.3c: единый скафандр SuitBody деформируется логическими пивотами (Torso/Arm*/Leg*).
            _eqInit = false; ApplyEquipment(); // Применяем текущее состояние (всё надето).
            // Animator Controller (v0.22): Blend Tree + слои руки/шлема.
            _animator = gameObject.AddComponent<Animator>();
            RuntimeAnimatorController ctrl = Resources.Load<RuntimeAnimatorController>("Prototype/Anim/PlayerLocomotion");
            if (ctrl != null) { _animator.runtimeAnimatorController = ctrl; _animator.applyRootMotion = false; _animator.updateMode = AnimatorUpdateMode.Normal; _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; }
            else Debug.LogWarning("[LunarVan] Animator Controller Prototype/Anim/PlayerLocomotion не найден — используется процедурная анимация.");
            if (!preview) BindRagdoll(); // v1.46: RagdollController на 11 основных костях (для локального игрока и удалённых тел).
        }

        // v1.46: подключает/пересоздаёт RagdollController (в Edit Mode/preview физический скелет не строится).
        public void BindRagdoll()
        {
            if (!Application.isPlaying || IsPreviewModel) return; // Только Play Mode и не превью рюкзака.
            RagdollController rc = GetComponent<RagdollController>(); if (rc == null) rc = gameObject.AddComponent<RagdollController>(); // Компонент на корне тела.
            rc.Bind(this); Ragdoll = rc; // Привязываем пивоты и строим скелет (kinematic, коллайдеры выключены).
        }

        // v1.46: включает/выключает режим ragdoll (Animator отключается, LateUpdate больше не трогает пивоты).
        public void SetRagdollActive(bool active)
        {
            _ragdollActive = active; // Флаг.
            if (_animator != null) _animator.enabled = !active; // Animator выключен, пока тело валяется.
        }

        // v1.46: возвращает Animator и плавно переводит его в стойку Idle после подъёма на ноги.
        public void ResumeAfterRagdoll()
        {
            _ragdollActive = false; // Снова управляем телом штатно.
            if (_animator != null)
            {
                _animator.enabled = true; // Включаем Animator.
                if (_animator.runtimeAnimatorController != null)
                {
                    _animator.Rebind(); // Сброс позы/параметров к дефолту контроллера.
                    _animator.SetFloat("VelocityX", 0f); _animator.SetFloat("VelocityZ", 0f); _animator.SetFloat("Speed", 0f); // Стоим на месте.
                    _animator.SetBool("IsSeated", false); _animator.SetBool("Sprint", false); _animator.SetBool("IsGrounded", true); // Покой на земле.
                    _animator.ResetTrigger("Jump"); _animator.ResetTrigger("Land"); // Без триггеров.
                    _animator.CrossFadeInFixedTime(Animator.StringToHash("Idle"), 0.25f, 0, 0f); // Плавный CrossFade в Idle (0.25 с).
                }
            }
        }

        // v0.55: загружает чистый префаб из FBX (Resources/Prototype/Character/StylizedCrewMember) и раскладывает части по логическим пивотам.
        bool BuildStylizedVisuals(int layer)
        {
            GameObject prefab = Resources.Load<GameObject>("Prototype/Character/StylizedCrewMember");
            if (prefab == null) { Debug.LogWarning("[LunarVan] StylizedCrewMember prefab не найден в Resources/Prototype/Character — тело без FBX-визуала."); return false; }
            GameObject inst = Instantiate(prefab, transform, false); inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
            // v1.17: части FBX — обычные MeshRenderer и SkinnedMeshRenderer кистей (ArmL_Hand/ArmR_Hand с фалангами пальцев).
            Renderer[] renderers = inst.GetComponentsInChildren<Renderer>(true);
            int attached = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer mr = renderers[i]; if (mr == null) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>(); SkinnedMeshRenderer smr = mr as SkinnedMeshRenderer;
                if (smr == null && (mf == null || mf.sharedMesh == null)) continue;
                string name = mr.gameObject.name;
                Transform parent = PartParent(name); if (parent == null) continue;
                int style = OutfitStyleOf(name); int hair = HairstyleOf(name);
                mr.transform.SetParent(parent, false); mr.transform.localPosition = Vector3.zero; mr.transform.localRotation = Quaternion.identity; mr.transform.localScale = Vector3.one;
                if (layer != 0) RuntimeKit.SetLayer(mr.gameObject, layer); else RuntimeKit.SetLayer(mr.gameObject, 0);
                Material[] src = mr.sharedMaterials; Material[] dst = new Material[src.Length];
                for (int m = 0; m < src.Length; m++) { string mn = src[m] != null ? src[m].name : ""; int dot = mn.IndexOf('.'); if (dot > 0) mn = mn.Substring(0, dot); dst[m] = _matMap.TryGetValue(mn, out Material mapped) ? mapped : src[m]; }
                mr.sharedMaterials = dst;
                mr.shadowCastingMode = ShadowCastingMode.On; mr.receiveShadows = true;
                if (smr != null) smr.updateWhenOffscreen = true; // v1.67: скины не отсекаются по сбитым bounds.
                // Раскладываем по спискам экипировки/кастомизации.
                if (hair >= 0) _hairVariants[hair].Add(mr.gameObject);
                if (style >= 0) _outfitDetails[style].Add(mr.gameObject);
                if (name == "Beard" || name == "Mustache" || name == "BeardSideL" || name == "BeardSideR") _beardParts.Add(mr.gameObject);
                if (name == "TacticalVisor" || name == "VisorFrameTop" || name == "VisorFrameBottom" || name == "VisorStrapL" || name == "VisorStrapR") _visorParts.Add(mr.gameObject);
                // v1.34: в FBX осталась только новая модель (старая удалена), скрывать базовые части больше не нужно.
                if (name == "SuitBody") { _jacketParts.Add(mr.gameObject); _pantsParts.Add(mr.gameObject); }
                if (name == "SuitBootL" || name == "SuitBootR") _shoesParts.Add(mr.gameObject);
                if (name == "Backpack") _backpackParts.Add(mr.gameObject);
                if (style >= 0 || name == "Backpack") _torsoScaleParts.Add(new ScalePart { T = mr.transform, Pos = Vector3.zero, Scale = Vector3.one }); // Масштаб телосложения по X/Z.
                attached++;
            }
            RuntimeKit.DestroySafe(inst); UsingStylizedModel = attached > 0;
            CacheFingers();
            if (!UsingStylizedModel) Debug.LogWarning("[LunarVan] StylizedCrewMember: ни одна часть не привязана.");
            return UsingStylizedModel;
        }

        // Куда крепится часть FBX (по имени) — строго к логическим пивотам Animator.
        Transform PartParent(string n)
        {
            // v1.34: в FBX только новая модель — SuitBody, кисти, ботинки, рюкзак, шлем.
            if (n == "SuitBody" || n == "Backpack") return transform;
            if (n == "ArmL_Hand") return _elbowL; if (n == "ArmR_Hand") return _elbowR;
            if (n == "SuitBootL") return _kneeL; if (n == "SuitBootR") return _kneeR;
            if (IsHelmetPart(n)) return _helmetRoot;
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
            _armL = transform.Find("ArmL"); _elbowL = _armL != null ? _armL.Find("ArmLElbow") : null; _armR = transform.Find("ArmR"); _elbowR = _armR != null ? _armR.Find("ArmRElbow") : null; _rightHandSocket = _elbowR != null ? _elbowR.Find("HandSocket") : null; if (_rightHandSocket == null && _elbowR != null) { foreach (Transform tc in _elbowR.GetComponentsInChildren<Transform>(true)) if (tc.name == "HandSocket") { _rightHandSocket = tc; break; } } // Руки/кисть (сокет теперь внутри кости HandR).
            _legL = transform.Find("LegL"); _kneeL = _legL != null ? _legL.Find("LegLKnee") : null; _legR = transform.Find("LegR"); _kneeR = _legR != null ? _legR.Find("LegRKnee") : null; // Ноги.
            _headRoot = transform.Find("HeadRoot"); _helmetRoot = _headRoot != null ? _headRoot.Find("HelmetGroup") : null; _bareHeadRoot = _headRoot != null ? _headRoot.Find("BareHead") : null; _hairRoot = _bareHeadRoot != null ? _bareHeadRoot.Find("HairRoot") : null; // Голова.
            _armLBase = Quaternion.Euler(0f, 0f, -6f); _armRBase = Quaternion.Euler(0f, 0f, 6f); _armLBasePos = new Vector3(-0.35f, 1.45f, 0f); _armRBasePos = new Vector3(0.35f, 1.45f, 0f); // Базовые позы рук.
            _legLBase = Quaternion.Euler(0f, 0f, -2f); _legRBase = Quaternion.Euler(0f, 0f, 2f); // Базовые позы ног.
            _jacketParts.Clear(); _pantsParts.Clear(); _shoesParts.Clear(); _backpackParts.Clear(); _beardParts.Clear(); _visorParts.Clear(); _torsoScaleParts.Clear(); // Чистим списки.
            Transform oldFpVis = transform.Find("SuitBody/SuitBodyFirstPerson"); if (oldFpVis != null) RuntimeKit.DestroySafe(oldFpVis.gameObject); // v1.38: убираем прошлый видимый SMR 1-го лица, если он был создан.
            _suitSplitDone = false; _suitBodySmr = null; _suitFullMesh = null; _suitFirstPersonMesh = null; _suitFirstPersonSmr = null; // v1.38: пересобираем меши 1-го лица.
            for (int i = 0; i < _hairVariants.Length; i++) _hairVariants[i] = new List<GameObject>(); for (int i = 0; i < _outfitDetails.Length; i++) _outfitDetails[i] = new List<GameObject>(); // Причёски/комплекты.
            _matMap.Clear(); _skinMat = null; _hairMat = null; _clothTopMat = null; _legClothMat = null; _civilAccentMat = null; _helmetMat = null; _jacketMat = null; _pantsMat = null; _bootsMat = null; _visorMat = null; // Материалы.
            RepairMissingMaterials(); // v1.63: чиним null/сломанные материалы запечённых префабов рабочими материалами StylizedCrewMember (без Shader.Find).
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true)) // По всем рендерерам модели.
            {
                if (r == null) continue; Material[] mats = r.sharedMaterials; for (int m = 0; m < mats.Length; m++) // Материалы частей.
                {
                    Material mat = mats[m]; if (mat == null) continue; string mn = mat.name; // Имя материала.
                    if (mn == "CharSkinInstance") _skinMat = mat; else if (mn == "CharHairInstance") _hairMat = mat; else if (mn == "CharClothTopInstance") _clothTopMat = mat; else if (mn == "CharClothLegsInstance") _legClothMat = mat; else if (mn == "CharCivilAccentInstance") _civilAccentMat = mat; // Цветные экземпляры.
                    else if (mn == "Mat_Helmet_BodyInstance") _helmetMat = mat; else if (mn == "Mat_Helmet_VisorInstance") _visorMat = mat; else if (mn == "Mat_Suit_JacketInstance") _jacketMat = mat; else if (mn == "Mat_Suit_PantsInstance") _pantsMat = mat; else if (mn == "Mat_Suit_BootsInstance") _bootsMat = mat; // v1.17.3: слоты скафандра.
                    if (!_matMap.ContainsKey(mn) && !mn.EndsWith("Instance")) _matMap[mn] = mat; // Остальные материалы FBX → ключи Char*.
                }
                string name = r.gameObject.name; int style = OutfitStyleOf(name); int hair = HairstyleOf(name); // Категории части.
                if (hair >= 0) _hairVariants[hair].Add(r.gameObject); if (style >= 0) _outfitDetails[style].Add(r.gameObject); // Причёски/комплекты.
                if (name == "Beard" || name == "Mustache" || name == "BeardSideL" || name == "BeardSideR") _beardParts.Add(r.gameObject); // Борода/усы.
                if (name == "TacticalVisor" || name == "VisorFrameTop" || name == "VisorFrameBottom" || name == "VisorStrapL" || name == "VisorStrapR") _visorParts.Add(r.gameObject); // Визор.
                if (name == "SuitBody") { _jacketParts.Add(r.gameObject); _pantsParts.Add(r.gameObject); } // v1.34: только новая модель скафандра.
                if (name == "SuitBootL" || name == "SuitBootR") _shoesParts.Add(r.gameObject); // Ботинки.
                if (name == "Backpack") _backpackParts.Add(r.gameObject); // Рюкзак.
                if (style >= 0 || name == "Backpack") _torsoScaleParts.Add(new ScalePart { T = r.transform, Pos = Vector3.zero, Scale = Vector3.one }); // Масштаб телосложения (базовые поза/масштаб).
            }
            usingStylizedModelFixup(); // v1.17.3: страховка ссылок на материалы слотов скафандра (старые/материализованные сцены).
            UsingStylizedModel = _matMap.Count > 0 || _jacketParts.Count > 0 || _hairVariants[0].Count > 0; // Модель из FBX.
            _animator = GetComponent<Animator>(); _eqInit = false; _firstPerson = false; _profile = new CharacterProfile { nickname = "Пилот_01", build = 1f, skinTone = 0.5f, hairstyle = 0, hairColor = 0.2f, faceStyle = 0, outfitStyle = 0, clothColor = 0.55f }; // Animator и профиль по умолчанию.
            CacheFingers(); // v1.17: находим кости пальцев после материализации/загрузки сцены.
            AttachSocketToRightHandBone(); // v1.17.2: сокет — жёсткий ребёнок кости HandR.
            RebindSuitBodyBones(); // v1.17.3c: единый скафандр SuitBody — на логические пивоты.
            ConfigureSkinnedRenderers(); // v1.67: updateWhenOffscreen=true на всех SkinnedMeshRenderer (без отсечения по bounds).
            if (!preview) BindRagdoll(); // v1.46: перепривязываем RagdollController к восстановленному телу.
        }

        public void ApplyProfile(CharacterProfile profile, bool showNickname = false)
        {
            if (profile == null) return; _profile = profile.Clone(); _profile.Sanitize(); RefreshCustomizationVisual();
            if (showNickname && !string.IsNullOrEmpty(_profile.nickname)) ShowNameplate(_profile.nickname, true);
            else if (NicknameTag != null) NicknameTag.gameObject.SetActive(false);
        }
        public void SetWorld(WorldBootstrap world) { World = world; if (NicknameTag != null) NicknameTag.World = world; }
        public void SetNicknameVisible(bool visible) { if (NicknameTag != null) NicknameTag.gameObject.SetActive(visible && !string.IsNullOrEmpty(NicknameTag.Nickname) && !(_firstPerson && !RemoteVisibleOnly)); }
        // v1.63: удалённый напарник (!IsOwner) — плашка ника строго над головой (кость Head/пивот HeadRoot, +0.38 м вверх), билборд делает PlayerNicknameTag.
        // Скрывается только у самого себя (IsOwner вызывает SetNicknameVisible(false)/DisableOwnerProxyVisual).
        public Transform HeadNameplateAnchor()
        {
            if (_headRoot != null) { Transform head = FindDeepChild(_headRoot, "Head"); if (head != null) return head; return _headRoot; }
            Transform hr = transform.Find("HeadRoot"); return hr != null ? hr : transform;
        }
        static Transform FindDeepChild(Transform root, string name)
        {
            if (root == null) return null; if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++) { Transform f = FindDeepChild(root.GetChild(i), name); if (f != null) return f; }
            return null;
        }
        void EnsureNameplateAttached()
        {
            if (NicknameTag == null) return; Transform anchor = HeadNameplateAnchor(); if (anchor == null) return;
            if (NicknameTag.transform.parent != anchor) NicknameTag.transform.SetParent(anchor, false);
            NicknameTag.transform.localPosition = new Vector3(0f, 0.38f, 0f); NicknameTag.transform.localRotation = Quaternion.identity; NicknameTag.gameObject.layer = 0;
        }
        public void ShowNameplate(string nickname, bool visible = true)
        {
            if (IsPreviewModel) return;
            string nick = string.IsNullOrWhiteSpace(nickname) ? "" : nickname.Trim();
            if (!visible || nick.Length == 0) { if (NicknameTag != null) NicknameTag.gameObject.SetActive(false); return; }
            if (NicknameTag == null)
            {
                Transform anchor = HeadNameplateAnchor(); GameObject tagGo = new GameObject("NicknameTag"); tagGo.layer = 0;
                tagGo.transform.SetParent(anchor, false); tagGo.transform.localPosition = new Vector3(0f, 0.38f, 0f); tagGo.transform.localRotation = Quaternion.identity; tagGo.transform.localScale = Vector3.one * 0.012f;
                NicknameTag = tagGo.AddComponent<PlayerNicknameTag>();
            }
            EnsureNameplateAttached(); NicknameTag.World = World; NicknameTag.gameObject.SetActive(true); NicknameTag.Initialize(nick, World);
        }
        public void SetRemoteNickname(string nickname)
        {
            if (IsPreviewModel) return; string nick = string.IsNullOrWhiteSpace(nickname) ? "" : nickname.Trim(); if (nick.Length == 0) return;
            if (_profile == null) _profile = new CharacterProfile { nickname = nick }; _profile.nickname = nick; ShowNameplate(nick, true);
        }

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
            // v1.17.3: 4 основных слота скафандра — независимые цвета из профиля (меню кастомизации + синхронизация Radmin VPN).
            SetMatColor(_helmetMat, _profile.HelmetColor); SetMatColor(_jacketMat, _profile.JacketColor); SetMatColor(_pantsMat, _profile.PantsColor); SetMatColor(_bootsMat, _profile.BootsColor);
            SetMatColor(_clothTopMat, _profile.ClothTintColor); SetMatColor(_legClothMat, _profile.ClothPantsColor); SetMatColor(_civilAccentMat, _profile.ClothAccentColor);
            // v1.20: шлем — неотъемлемая часть скафандра; внутренняя голова/волосы/борода/тактический визор всегда скрыты.
            if (_headRoot != null) _headRoot.gameObject.SetActive(true);
            if (_helmetRoot != null) _helmetRoot.gameObject.SetActive(true);
            if (_bareHeadRoot != null) _bareHeadRoot.gameObject.SetActive(false);
            for (int i = 0; i < _hairVariants.Length; i++) for (int k = 0; k < _hairVariants[i].Count; k++) if (_hairVariants[i][k] != null) _hairVariants[i][k].SetActive(false);
            SetParts(_beardParts, false); SetParts(_visorParts, false);
            for (int s = 0; s < _outfitDetails.Length; s++) { bool on = !_eqJacket && s == os; for (int k = 0; k < _outfitDetails[s].Count; k++) if (_outfitDetails[s][k] != null) _outfitDetails[s][k].SetActive(on); }
        }
        // v1.63: ремонт отсутствующих/сломанных материалов префаба (старые запечённые Player/CoopPlayer с null-слотами) —
        // берём рабочие материалы из префаба StylizedCrewMember/ресурсов персонажа, без Shader.Find.
        static readonly Dictionary<string, Material> _baseMats = new Dictionary<string, Material>(); // Базовые материалы персонажа из Resources.
        static readonly Dictionary<string, Material[]> _crewTemplates = new Dictionary<string, Material[]>(); // Материалы частей StylizedCrewMember.
        static bool IsUniqueSlotName(string n) { return n == "Mat_Helmet_Body" || n == "Mat_Helmet_Visor" || n == "Mat_Suit_Jacket" || n == "Mat_Suit_Pants" || n == "Mat_Suit_Boots"; }
        static bool IsUsableMaterial(Material m) { return m != null && m.shader != null && m.shader.name != "Hidden/InternalErrorShader"; }
        static Material BaseMaterial(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_baseMats.TryGetValue(key, out Material cached) && cached != null) return cached;
            Material m = null;
            // v1.63: сначала берём материал, уже назначенный на префаб StylizedCrewMember (renderer.sharedMaterials) — он гарантированно рабочий.
            GameObject prefab = Resources.Load<GameObject>("Prototype/Character/StylizedCrewMember");
            if (prefab != null)
            {
                Renderer[] rs = prefab.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length && m == null; i++)
                {
                    if (rs[i] == null) continue; Material[] sm = rs[i].sharedMaterials;
                    for (int k = 0; k < sm.Length; k++) if (sm[k] != null && sm[k].name == key) { m = sm[k]; break; }
                }
            }
            if (m == null) m = Resources.Load<Material>("Prototype/Character/Materials/" + key); // Тот же ассет из Resources (Char*/Mat_*).
            if (m == null) m = Resources.Load<Material>("Prototype/Character/Materials/Mat_Suit_Jacket");
            if (m != null) _baseMats[key] = m; return m;
        }
        // Клонирует рабочий материал персонажа; уникальные слоты в Play Mode получают собственный экземпляр, в Edit Mode — общий ассет (сериализуется в префаб).
        static Material CharacterMaterial(string key, bool unique, Color color, float metallic, float smoothness, Color? emission = null)
        {
            Material baseMat = BaseMaterial(key); if (baseMat == null) return null;
            if (!unique || !Application.isPlaying) return baseMat;
            Material m = new Material(baseMat) { name = key + "Instance" };
            m.enableInstancing = true; SetMatColor(m, color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue) { m.EnableKeyword("_EMISSION"); if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; }
            return m;
        }
        static Material[] CrewTemplateMaterials(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            if (_crewTemplates.TryGetValue(partName, out Material[] cached)) return cached;
            Material[] found = null; GameObject prefab = Resources.Load<GameObject>("Prototype/Character/StylizedCrewMember");
            if (prefab != null)
            {
                Renderer[] rs = prefab.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length; i++) if (rs[i] != null && rs[i].gameObject.name == partName) { found = rs[i].sharedMaterials; break; }
            }
            _crewTemplates[partName] = found; return found;
        }
        void RepairMissingMaterials()
        {
            Dictionary<string, Material> slotInstances = new Dictionary<string, Material>();
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue; Material[] mats = r.sharedMaterials; if (mats == null || mats.Length == 0) continue;
                Material[] tpl = CrewTemplateMaterials(r.gameObject.name); bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (IsUsableMaterial(mats[i])) continue;
                    Material src = tpl != null && i < tpl.Length ? tpl[i] : null;
                    if (src == null && tpl != null && tpl.Length > 0) src = tpl[Mathf.Min(i, tpl.Length - 1)];
                    if (src == null) src = BaseMaterial(r.gameObject.name == "Helmet" ? "Mat_Helmet_Body" : "Mat_Suit_Jacket");
                    if (src == null) continue;
                    string sn = src.name; int dot = sn.IndexOf('.'); if (dot > 0) sn = sn.Substring(0, dot);
                    if (Application.isPlaying && IsUniqueSlotName(sn))
                    {
                        if (!slotInstances.TryGetValue(sn, out Material inst) || inst == null) { inst = new Material(src) { name = sn + "Instance" }; slotInstances[sn] = inst; }
                        mats[i] = inst;
                    }
                    else mats[i] = src;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }
        // v1.17.3/v1.63: единый уникальный экземпляр материала для каждого слота скафандра (клонируется из рабочего материала префаба/ресурсов).
        void usingStylizedModelFixup()
        {
            System.Func<string, Material> findAny = (key) => { foreach (Renderer r in GetComponentsInChildren<Renderer>(true)) { if (r == null) continue; foreach (Material mm in r.sharedMaterials) if (mm != null && IsUsableMaterial(mm) && (mm.name == key || mm.name == key + "Instance")) return mm; } return BaseMaterial(key); };
            System.Func<string, Material, Material> ensure = (key, cur) => { if (IsUsableMaterial(cur)) return cur; Material src = findAny(key); if (src == null) return null; return new Material(src) { name = key + "Instance" }; };
            _helmetMat = ensure("Mat_Helmet_Body", _helmetMat); _visorMat = ensure("Mat_Helmet_Visor", _visorMat);
            _jacketMat = ensure("Mat_Suit_Jacket", _jacketMat); _pantsMat = ensure("Mat_Suit_Pants", _pantsMat); _bootsMat = ensure("Mat_Suit_Boots", _bootsMat);
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue; Material[] ms = r.sharedMaterials; bool ch = false;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i] == null) continue; string n = ms[i].name; Material rep = null;
                    if (n == "Mat_Helmet_Body" || n == "Mat_Helmet_BodyInstance") rep = _helmetMat;
                    else if (n == "Mat_Helmet_Visor" || n == "Mat_Helmet_VisorInstance") rep = _visorMat;
                    else if (n == "Mat_Suit_Jacket" || n == "Mat_Suit_JacketInstance") rep = _jacketMat;
                    else if (n == "Mat_Suit_Pants" || n == "Mat_Suit_PantsInstance") rep = _pantsMat;
                    else if (n == "Mat_Suit_Boots" || n == "Mat_Suit_BootsInstance") rep = _bootsMat;
                    if (rep != null && ms[i] != rep) { ms[i] = rep; ch = true; }
                }
                if (ch) r.sharedMaterials = ms;
            }
            if (_helmetMat != null) _matMap["Mat_Helmet_Body"] = _helmetMat; if (_visorMat != null) _matMap["Mat_Helmet_Visor"] = _visorMat;
            if (_jacketMat != null) _matMap["Mat_Suit_Jacket"] = _jacketMat; if (_pantsMat != null) _matMap["Mat_Suit_Pants"] = _pantsMat; if (_bootsMat != null) _matMap["Mat_Suit_Boots"] = _bootsMat;
        }

        static void SetMatColor(Material m, Color c) { if (m == null) return; if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); if (m.HasProperty("_Color")) m.SetColor("_Color", c); }
        // v1.67: все SkinnedMeshRenderer персонажа рендерятся вне зависимости от Bounds (лечит невидимость скинов после сетевого спавна/смены костей).
        void ConfigureSkinnedRenderers()
        {
            SkinnedMeshRenderer[] smrs = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < smrs.Length; i++) if (smrs[i] != null) smrs[i].updateWhenOffscreen = true;
        }

        // v1.62: удалённый напарник (!IsOwner) ВСЕГДА полностью видим: первый вид (LocalHeadHidden/ShadowsOnly) запрещён.
        // Принудительно включает все активные SkinnedMeshRenderer/MeshRenderer модели космонавта, ставит им обычный режим теней (On)
        // и стандартный видимый слой Default (0), оставляя выключенным только служебный дубль SuitBodyFirstPerson.
        public void SetRemoteVisibleOnly(bool remote)
        {
            RemoteVisibleOnly = remote; if (remote) { _firstPerson = false; ApplyHeadRendererMode(); } // v1.63: удалённое тело никогда не скрывает голову/меш.
        }
        public void ForceRemoteVisible()
        {
            if (IsPreviewModel) return; // Превью-модель рюкзака не трогаем.
            RemoteVisibleOnly = true; _firstPerson = false; // Удалённый игрок (!IsOwner) никогда не в режиме 1-го лица.
            // v1.67: все дочерние GameObject модели (кроме служебных NicknameTag/SuitBodyFirstPerson) принудительно активны (activeSelf = true).
            Transform[] allTransforms = GetComponentsInChildren<Transform>(true);
            for (int ti = 0; ti < allTransforms.Length; ti++)
            {
                Transform t = allTransforms[ti]; if (t == null || t == transform || t.gameObject.activeSelf) continue;
                bool skip = false; for (Transform q = t; q != null && q != transform; q = q.parent) { if (q.name == "ThirdPersonHandSocket" || q.name == "NicknameTag" || q.name == "SuitBodyFirstPerson") { skip = true; break; } } // Предмет в руке/ник/служебный дубль не трогаем.
                if (!skip) t.gameObject.SetActive(true);
            }
            if (_headRoot != null) _headRoot.gameObject.SetActive(true); // Голова/шлем видны.
            if (_helmetRoot != null) _helmetRoot.gameObject.SetActive(true); // Шлем виден.
            SetParts(_jacketParts, true); SetParts(_pantsParts, true); SetParts(_shoesParts, true); SetParts(_backpackParts, true); // Скафандр/сапоги/рюкзак включены.
            if (_armL != null) _armL.gameObject.SetActive(true); if (_armR != null) _armR.gameObject.SetActive(true); if (_elbowL != null) _elbowL.gameObject.SetActive(true); if (_elbowR != null) _elbowR.gameObject.SetActive(true); // Руки/кисти активны.
            ConfigureSkinnedRenderers(); // updateWhenOffscreen = true на всех SkinnedMeshRenderer.
            ApplyHeadRendererMode(); // Голова и SuitBody — ShadowCastingMode.On (не ShadowsOnly), SuitBodyFirstPerson выключен.
            Renderer[] rs = GetComponentsInChildren<Renderer>(true); // Все рендереры тела.
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i]; if (r == null) continue; // Защита.
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue; // Частицы/линии не трогаем.
                if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue; // Только меши космонавта.
                if (r.gameObject.name == "SuitBodyFirstPerson") { r.enabled = false; continue; } // Служебный first-person дубль в 3-м лице не нужен (у удалённого тела он не создаётся).
                if (!r.gameObject.activeSelf) r.gameObject.SetActive(true); // v1.67: GameObject меша активен.
                if (r is SkinnedMeshRenderer smrPart) smrPart.updateWhenOffscreen = true; // v1.67: не отсекаем скин по bounds.
                r.enabled = true; // Принудительно включён.
                r.shadowCastingMode = ShadowCastingMode.On; // Обычная видимая отрисовка (без LocalHeadHidden/ShadowsOnly).
                r.receiveShadows = true; // Принимает тени.
                if (r.gameObject.layer != 0) r.gameObject.layer = 0; // Стандартный видимый слой Default.
            }
            if (_suitBodySmr != null) { _suitBodySmr.enabled = true; _suitBodySmr.shadowCastingMode = ShadowCastingMode.On; _suitBodySmr.gameObject.layer = 0; } // Основной SuitBody гарантированно видим.
            if (_suitFirstPersonSmr != null) _suitFirstPersonSmr.enabled = false; // Дубль рук/ног 1-го лица выключен.
            if (NicknameTag != null) { EnsureNameplateAttached(); if (!string.IsNullOrEmpty(NicknameTag.Nickname) && !NicknameTag.gameObject.activeSelf) NicknameTag.gameObject.SetActive(true); } // Ник остаётся видимым над головой.
        }

        public void SetFirstPerson(bool firstPerson)
        {
            if (RemoteVisibleOnly) firstPerson = false; // v1.63: удалённый напарник никогда не скрывает голову/тело (LocalHeadHidden только у IsOwner).
            if (_firstPerson == firstPerson && _headRoot != null) { if (_headRoot.gameObject.activeSelf && _eqInit) ApplyHeadRendererMode(); return; }
            _firstPerson = firstPerson; ApplyEquipment();
        }
        // v1.20: параметр helmet сохранён для совместимости вызовов, но шлем всегда активен и не снимается.
        // v1.38: скафандр (куртка/штаны/обувь) — единая неотъемлемая часть модели (кастомизация тела удалена), переключается только рюкзак.
        public void SetEquipment(bool helmet, bool jacket, bool pants, bool shoes, bool backpack)
        {
            jacket = true; pants = true; shoes = true; // Костюм всегда надет целиком.
            if (_eqInit && jacket == _eqJacket && pants == _eqPants && shoes == _eqShoes && backpack == _eqBackpack) return;
            _eqHelmet = true; _eqJacket = true; _eqPants = true; _eqShoes = true; _eqBackpack = backpack; _eqInit = true; ApplyEquipment();
        }
        void ApplyEquipment()
        {
            _eqHelmet = true; _eqJacket = true; _eqPants = true; _eqShoes = true; // Шлем и скафандр — неотъемлемые части модели, всегда включены.
            if (_headRoot != null) _headRoot.gameObject.SetActive(true);
            if (_helmetRoot != null) _helmetRoot.gameObject.SetActive(true);
            if (_bareHeadRoot != null) _bareHeadRoot.gameObject.SetActive(false); // Внутренняя голова/волосы/лицо убраны из видимой модели.
            SetParts(_jacketParts, true); SetParts(_pantsParts, true); SetParts(_shoesParts, true); SetParts(_backpackParts, _eqBackpack);
            RefreshCustomizationVisual(); ApplyHeadRendererMode();
            if (NicknameTag != null && _firstPerson && !RemoteVisibleOnly) NicknameTag.gameObject.SetActive(false);
        }
        void ApplyHeadRendererMode()
        {
            bool firstPersonHidden = _firstPerson && !RemoteVisibleOnly; // v1.63: ShadowsOnly/LocalHeadHidden строго не для удалённых (!IsOwner).
            ShadowCastingMode headMode = firstPersonHidden ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On; // v1.28: в 1-м лице LocalHeadHidden (ShadowsOnly) для головы/шлема.
            if (_headRoot != null)
            {
                Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length; i++) { if (rs[i] == null) continue; rs[i].shadowCastingMode = headMode; rs[i].receiveShadows = true; }
            }
            // v1.38: полный SuitBody в 1-м лице — ShadowsOnly (не виден камере, но корректно отбрасывает тень всего тела: торс, руки, ноги);
            // видимый меш 1-го лица (руки + ноги без торса/воротника) рисует отдельный SMR на том же скелете с выключенным дублирующим shadow-проходом.
            if (_suitSplitDone && _suitBodySmr != null)
            {
                _suitBodySmr.shadowCastingMode = firstPersonHidden ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On; _suitBodySmr.receiveShadows = true;
                if (_suitFirstPersonSmr != null)
                {
                    _suitFirstPersonSmr.enabled = firstPersonHidden;
                    _suitFirstPersonSmr.shadowCastingMode = ShadowCastingMode.Off; _suitFirstPersonSmr.receiveShadows = true;
                }
            }
            // v1.38: сапоги и рюкзак остаются на слое Default с тенями; в 1-м лице сапоги видны при взгляде вниз.
            SetBodyRendererCasting(_shoesParts, ShadowCastingMode.On); SetBodyRendererCasting(_backpackParts, ShadowCastingMode.On);
        }
        static void SetBodyRendererCasting(List<GameObject> parts, ShadowCastingMode mode)
        {
            if (parts == null) return;
            for (int i = 0; i < parts.Count; i++) { GameObject g = parts[i]; if (g == null) continue; Renderer r = g.GetComponent<Renderer>(); if (r != null) { r.shadowCastingMode = mode; r.receiveShadows = true; } }
        }
        public bool HeadRenderersShadowsOnly { get { if (_headRoot == null) return false; Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true); bool any = false; for (int i = 0; i < rs.Length; i++) { if (rs[i] == null) continue; any = true; if (rs[i].shadowCastingMode != ShadowCastingMode.ShadowsOnly) return false; } return any; } }
        public bool HeadRenderersVisibleOn { get { if (_headRoot == null) return false; Renderer[] rs = _headRoot.GetComponentsInChildren<Renderer>(true); bool any = false; for (int i = 0; i < rs.Length; i++) { if (rs[i] == null) continue; any = true; if (rs[i].shadowCastingMode != ShadowCastingMode.On) return false; } return any; } }
        static void SetParts(List<GameObject> parts, bool on) { for (int i = 0; i < parts.Count; i++) if (parts[i] != null && parts[i].activeSelf != on) parts[i].SetActive(on); }

        // ================= v1.17: скелет пальцев (30 фаланг: 5 пальцев × 3 фаланги × 2 кисти) =================
        public const int FingerCountPerHand = 15; // Thumb/Index/Middle/Ring/Little × Proximal/Intermediate/Distal.
        readonly Transform[,] _fingerBones = new Transform[2, FingerCountPerHand]; // [0 — левая, 1 — правая] × [finger*3 + segment].
        Transform _handBoneL, _handBoneR; // Кости запястья HandL / HandR (для возможного микроложа кисти).
        // v1.22: настоящие руки космонавта на руле (two-bone IK к дочерним точкам вращающегося SteeringWheel).
        Transform _wheelGripL, _wheelGripR; bool _wheelIK; // Цели хвата на руле и флаг активного IK водителя.
        public bool WheelIKActive => _wheelIK; // Идёт ли сейчас IK рук на руле (для HandItemVisualizer/тестов).
        public float WheelIKWeight => _wheelIK ? 1f : 0f; // Вес IK (1.0 при вождении, 0 вне кресла водителя).
        static readonly Vector3 LeftPalmGripLocal = new Vector3(0.002f, -0.108f, -0.015f); // Зеркало RightPalmGripLocal для левой кисти (оси HandL).
        // v1.30: обхват обода руля (Thumb/Index/Middle/Ring/Little × 3). Большой палец ложится на обод с передней/внутренней
        // стороны, четыре пальца уходят вперёд к торпедо и обхватывают обод с обратной стороны: сначала почти прямо вперёд
        // (проксимальные 5°), затем загибаются внутрь за ободом (средние 30°, дистальные 70°).
        static readonly float[] WheelGripFingers = { -20f, 20f, 10f, 5f, 30f, 70f, 5f, 30f, 70f, 5f, 30f, 70f, 5f, 30f, 70f };
        public bool FingerRigReady { get; private set; } // Найдены ли все 30 фаланг в префабе.
        public int FingerBonesFound { get; private set; } // Диагностика: сколько костей пальцев найдено.
        static readonly string[] FingerBoneNames = { "Thumb", "Index", "Middle", "Ring", "Little" };
        static readonly string[] FingerBoneSegs = { "Proximal", "Intermediate", "Distal" };

        public void CacheFingers()
        {
            FingerBonesFound = 0; FingerRigReady = false; _handBoneL = null; _handBoneR = null;
            for (int h = 0; h < 2; h++)
            {
                Transform elbow = h == 0 ? _elbowL : _elbowR; bool left = h == 0;
                Transform handRoot = elbow != null ? elbow.Find(left ? "ArmL_Hand" : "ArmR_Hand") : null;
                Transform handBone = null;
                Transform[] all = handRoot != null ? handRoot.GetComponentsInChildren<Transform>(true) : new Transform[0];
                string handName = left ? "HandL" : "HandR";
                for (int i = 0; i < all.Length; i++) if (all[i] != null && all[i].name == handName) { handBone = all[i]; break; }
                if (left) _handBoneL = handBone; else _handBoneR = handBone;
                for (int f = 0; f < 5; f++)
                    for (int sg = 0; sg < 3; sg++)
                    {
                        string bn = (left ? "Left" : "Right") + FingerBoneNames[f] + FingerBoneSegs[sg];
                        Transform t = null;
                        for (int i = 0; i < all.Length; i++) if (all[i] != null && all[i].name == bn) { t = all[i]; break; }
                        _fingerBones[h, f * 3 + sg] = t;
                        if (t != null) FingerBonesFound++;
                    }
            }
            FingerRigReady = FingerBonesFound == 30;
        }

        public Transform GetFingerBone(int hand, int finger, int segment)
        {
            if (hand < 0 || hand > 1 || finger < 0 || finger > 4 || segment < 0 || segment > 2) return null;
            return _fingerBones[hand, finger * 3 + segment];
        }
        public Transform LeftHandBone => _handBoneL; // HandL.
        // ================= v1.17.2: RightHandSocket — жёстко на кости правой кисти HandR =================
        // Центр сжатого кулака в локальных осях кости HandR (между большим и остальными пальцами, по обмеру перчатки).
        public static readonly Vector3 RightPalmGripLocal = new Vector3(-0.002f, -0.108f, -0.015f);
        public bool RightHandSocketAttachedToHandBone { get; private set; } // true — HandSocket является прямым ребёнком HandR.
        // ================= v1.17.3c: единый скафандр SuitBody (SMR, 9 костей: Torso/Arm*/Leg*) =================
        public bool SuitBodySkinned { get; private set; } // true — скафандр деформируется логическими пивотами (бесшовные плечи/бёдра/колени).
        public void RebindSuitBodyBones()
        {
            Transform suit = transform.Find("SuitBody"); SkinnedMeshRenderer smr = suit != null ? suit.GetComponent<SkinnedMeshRenderer>() : null;
            if (smr == null || _torsoVisual == null || _armL == null || _elbowL == null || _armR == null || _elbowR == null || _legL == null || _kneeL == null || _legR == null || _kneeR == null) { SuitBodySkinned = false; return; }
            // v1.31: порядок костей строго совпадает с bindposes меша SuitBody (11 костей: ... LegR, LegRKnee, HandL, HandR).
            // Кольцо запястья на рукаве (50% Forearm + 50% Hand) тянется за кистью и не даёт щели на стыке с перчаткой.
            smr.bones = new[] { _torsoVisual, _armL, _elbowL, _armR, _elbowR, _legL, _kneeL, _legR, _kneeR, _handBoneL != null ? _handBoneL : _elbowL, _handBoneR != null ? _handBoneR : _elbowR };
            smr.rootBone = _torsoVisual; SuitBodySkinned = true; _suitBodySmr = smr;
            smr.updateWhenOffscreen = true; // v1.67: скин SuitBody не отсекается по bounds при сетевом спавне/движении.
            SplitSuitBodyForFirstPerson(smr); // v1.28: отделяем руки (видны всегда) от торса/воротника/ног (скрываются в 1-м лице).
        }

        // v1.38: готовит для SuitBody облегчённый меш 1-го лица «руки + ноги/бёдра» (торс/воротник/грудь исключены, чтобы не лезть в камеру).
        // Полный исходный меш остаётся на основном SuitBody (в 1-м лице он ShadowsOnly и отбрасывает корректную тень всего тела), а видимый
        // подмеш рисует дочерний SkinnedMeshRenderer на том же скелете. В 3-м лице дочерний рендерер выключен, основной — On.
        void SplitSuitBodyForFirstPerson(SkinnedMeshRenderer smr)
        {
            if (!Application.isPlaying || _suitSplitDone || IsPreviewModel || RemoteVisibleOnly || smr == null || smr.sharedMesh == null) return; // Только в Play Mode и не для удалённого тела (!IsOwner): у него нет служебного дубля 1-го лица.
            _suitBodySmr = smr; _suitFullMesh = smr.sharedMesh;
            Mesh src = smr.sharedMesh; BoneWeight[] bw = src.boneWeights; int[] all = src.triangles; // Исходный меш и веса костей.
            if (bw == null || bw.Length != src.vertexCount || all == null || all.Length < 3) return; // Нет скиннинга — не трогаем.
            // Индексы костей рук (0..3) и ног (4..7) в smr.bones: 0 Torso, 1 ArmL, 2 ArmLElbow, 3 ArmR, 4 ArmRElbow, 5..8 ноги.
            int[] limbIdx = { -1, -1, -1, -1, -1, -1, -1, -1 }; Transform[] bones = smr.bones; int foundArms = 0, foundLegs = 0;
            if (bones != null) for (int i = 0; i < bones.Length; i++)
            {
                Transform b = bones[i]; if (b == null) continue;
                if (b == _armL) { limbIdx[0] = i; foundArms++; } else if (b == _elbowL) { limbIdx[1] = i; foundArms++; }
                else if (b == _armR) { limbIdx[2] = i; foundArms++; } else if (b == _elbowR) { limbIdx[3] = i; foundArms++; }
                else if (b == _legL) { limbIdx[4] = i; foundLegs++; } else if (b == _kneeL) { limbIdx[5] = i; foundLegs++; }
                else if (b == _legR) { limbIdx[6] = i; foundLegs++; } else if (b == _kneeR) { limbIdx[7] = i; foundLegs++; }
            }
            if (foundArms < 4) return; // Кости рук не найдены — оставляем как есть.
            // v1.49: высота вершин в локальных осях тела (по скиннингу в bind-позе) — отсекает верх бёдер/таза,
            // пограничные треугольники которого растягивались «простынёй» при взгляде вниз.
            float[] vh = new float[src.vertexCount]; Transform[] bonesRef = smr.bones; Matrix4x4[] bpRef = src.bindposes;
            for (int vi = 0; vi < src.vertexCount; vi++)
            {
                BoneWeight w = bw[vi]; int bi = w.boneIndex0; float bestW = w.weight0;
                if (w.weight1 > bestW) { bestW = w.weight1; bi = w.boneIndex1; } if (w.weight2 > bestW) { bestW = w.weight2; bi = w.boneIndex2; } if (w.weight3 > bestW) { bestW = w.weight3; bi = w.boneIndex3; }
                if (bi < 0 || bi >= bonesRef.Length || bonesRef[bi] == null || bpRef == null || bi >= bpRef.Length || bestW <= 0f) { vh[vi] = 0f; continue; }
                Vector3 wp = bonesRef[bi].localToWorldMatrix.MultiplyPoint3x4(bpRef[bi].MultiplyPoint3x4(src.vertices[vi])); vh[vi] = transform.InverseTransformPoint(wp).y; // Высота в осях тела (ноги/бёдра < 0.95).
            }
            const float LegCutHeight = 0.82f; // Верх бёдер/таз (y >= 0.82) в меш 1-го лица не берём — только чистые голени/бёдра/сапоги.
            int subCount = src.subMeshCount; List<int>[] limbTris = new List<int>[subCount]; bool hasLimbs = false, hasBody = false; // Треугольники рук+ног по подмешам.
            for (int s = 0; s < subCount; s++)
            {
                limbTris[s] = new List<int>(); int[] tri = src.GetTriangles(s);
                for (int t = 0; t + 2 < tri.Length; t += 3)
                {
                    int i0 = tri[t], i1 = tri[t + 1], i2 = tri[t + 2]; // Индексы вершин треугольника.
                    float a0 = LimbWeight(bw[i0], limbIdx), a1 = LimbWeight(bw[i1], limbIdx), a2 = LimbWeight(bw[i2], limbIdx); // Суммарный вес конечностей по вершинам.
                    float m0 = LimbMaxWeight(bw[i0], limbIdx), m1 = LimbMaxWeight(bw[i1], limbIdx), m2 = LimbMaxWeight(bw[i2], limbIdx); // Максимальный вес ОДНОЙ кости конечности у вершины.
                    // v1.49: в меш 1-го лица берём только треугольники, у которых КАЖДАЯ вершина почти полностью принадлежит
                    // одной кости конечности (суммарный вес >= 0.80 и максимальная доля одной кости >= 0.55).
                    bool limbTri = a0 >= 0.80f && a1 >= 0.80f && a2 >= 0.80f && m0 >= 0.55f && m1 >= 0.55f && m2 >= 0.55f;
                    if (limbTri) // Дополнительно отсекаем тазовые/смешанные треугольники.
                    {
                        float legL = SideWeight(bw[i0], limbIdx, 4) + SideWeight(bw[i1], limbIdx, 4) + SideWeight(bw[i2], limbIdx, 4); // Вес левой ноги.
                        float legR = SideWeight(bw[i0], limbIdx, 6) + SideWeight(bw[i1], limbIdx, 6) + SideWeight(bw[i2], limbIdx, 6); // Вес правой ноги.
                        float arms = (a0 + a1 + a2) - legL - legR; // Вес рук.
                        bool crossLegs = legL > 0.10f && legR > 0.10f; // Треугольник, прошивающий обе ноги (пах/таз) — исключаем.
                        bool legDominant = legL + legR > arms; // Треугольник относится к ногам.
                        bool aboveCut = legDominant && (vh[i0] > LegCutHeight || vh[i1] > LegCutHeight || vh[i2] > LegCutHeight); // Верх бедра/таз — исключаем.
                        if (crossLegs || aboveCut) limbTri = false; // Не пускаем «простыни» в 1-е лицо.
                    }
                    if (limbTri) { limbTris[s].AddRange(new[] { i0, i1, i2 }); hasLimbs = true; } else hasBody = true; // Чистые руки+ноги vs торс/таз/воротник.
                }
            }
            if (!hasLimbs) return; // Нет конечностей — не рискуем.
            _suitFirstPersonMesh = CloneSuitSubMesh(src, limbTris, "SuitBodyFirstPerson"); // Меш рук и ног (те же вершины/веса/кости).
            // Дочерний видимый рендерер 1-го лица на тех же костях/материалах (в 3-м лице выключен).
            Transform oldVis = smr.transform.Find("SuitBodyFirstPerson"); if (oldVis != null) RuntimeKit.DestroySafe(oldVis.gameObject);
            GameObject visGo = new GameObject("SuitBodyFirstPerson"); visGo.layer = smr.gameObject.layer; visGo.transform.SetParent(smr.transform, false);
            visGo.transform.localPosition = Vector3.zero; visGo.transform.localRotation = Quaternion.identity; visGo.transform.localScale = Vector3.one;
            SkinnedMeshRenderer vis = visGo.AddComponent<SkinnedMeshRenderer>();
            vis.sharedMesh = _suitFirstPersonMesh; vis.bones = smr.bones; vis.rootBone = smr.rootBone; vis.sharedMaterials = smr.sharedMaterials;
            vis.updateWhenOffscreen = true; vis.forceMatrixRecalculationPerRender = false; vis.quality = smr.quality; vis.lightProbeUsage = smr.lightProbeUsage; vis.reflectionProbeUsage = smr.reflectionProbeUsage;
            vis.motionVectorGenerationMode = smr.motionVectorGenerationMode; vis.allowOcclusionWhenDynamic = false;
            vis.shadowCastingMode = ShadowCastingMode.Off; vis.receiveShadows = true; vis.enabled = false;
            _suitFirstPersonSmr = vis;
            _suitSplitDone = true; // Готово: ApplyHeadRendererMode ниже выберет видимость по текущему режиму камеры.
            ApplyHeadRendererMode();
        }

        // Суммарный вес вершины на костях рук и ног (ArmL/ArmLElbow/ArmR/ArmRElbow/LegL/LegLKnee/LegR/LegRKnee).
        static float LimbWeight(BoneWeight w, int[] limbIdx)
        {
            float s = 0f; if (IsLimbBone(w.boneIndex0, limbIdx)) s += w.weight0; if (IsLimbBone(w.boneIndex1, limbIdx)) s += w.weight1; if (IsLimbBone(w.boneIndex2, limbIdx)) s += w.weight2; if (IsLimbBone(w.boneIndex3, limbIdx)) s += w.weight3; return s;
        }
        // Суммарный вес костей одной ноги (start=4 — левая LegL/LegLKnee, start=6 — правая LegR/LegRKnee).
        static float SideWeight(BoneWeight w, int[] limbIdx, int start)
        {
            float s = 0f; int a = limbIdx[start], b = limbIdx[start + 1];
            if (a >= 0) { if (w.boneIndex0 == a) s += w.weight0; if (w.boneIndex1 == a) s += w.weight1; if (w.boneIndex2 == a) s += w.weight2; if (w.boneIndex3 == a) s += w.weight3; }
            if (b >= 0) { if (w.boneIndex0 == b) s += w.weight0; if (w.boneIndex1 == b) s += w.weight1; if (w.boneIndex2 == b) s += w.weight2; if (w.boneIndex3 == b) s += w.weight3; }
            return s;
        }
        // Максимальный вес одной кости конечности у вершины (исключает смешанные вершины «левая+правая нога» в тазу).
        static float LimbMaxWeight(BoneWeight w, int[] limbIdx)
        {
            float m = 0f; if (IsLimbBone(w.boneIndex0, limbIdx)) m = Mathf.Max(m, w.weight0); if (IsLimbBone(w.boneIndex1, limbIdx)) m = Mathf.Max(m, w.weight1); if (IsLimbBone(w.boneIndex2, limbIdx)) m = Mathf.Max(m, w.weight2); if (IsLimbBone(w.boneIndex3, limbIdx)) m = Mathf.Max(m, w.weight3); return m;
        }
        static bool IsLimbBone(int idx, int[] limbIdx)
        {
            for (int i = 0; i < limbIdx.Length; i++) if (limbIdx[i] >= 0 && idx == limbIdx[i]) return true;
            return false;
        }

        // Копия меша SuitBody с подмножеством треугольников (все вершины/веса/кости сохраняются, чтобы скиннинг работал идентично).
        static Mesh CloneSuitSubMesh(Mesh src, List<int>[] perSub, string name)
        {
            Mesh m = new Mesh { name = name, indexFormat = src.indexFormat };
            m.vertices = src.vertices; m.normals = src.normals; m.tangents = src.tangents; m.uv = src.uv; if (src.uv2 != null && src.uv2.Length == src.vertexCount) m.uv2 = src.uv2; if (src.colors != null && src.colors.Length == src.vertexCount) m.colors = src.colors;
            m.boneWeights = src.boneWeights; m.bindposes = src.bindposes; int sc = src.subMeshCount; m.subMeshCount = sc;
            for (int s = 0; s < sc; s++) m.SetTriangles(perSub[s], s);
            m.bounds = src.bounds; return m;
        }
        public Transform RightHandBone => _handBoneR; // Кость правой кисти (HandR).
        // Привязывает контейнер HandSocket напрямую к кости кисти HandR (не к предплечью ArmRElbow).
        // Сокет наследует ВСЕ повороты/смещения кисти (анимации, перехват, дыхание, наклоны) — предмет в руке жёстко следует за ладонью.
        public void AttachSocketToRightHandBone()
        {
            if (_rightHandSocket == null && _elbowR != null) _rightHandSocket = _elbowR.Find("HandSocket");
            if (_rightHandSocket == null || _handBoneR == null) { RightHandSocketAttachedToHandBone = false; return; }
            if (_rightHandSocket.parent != _handBoneR) _rightHandSocket.SetParent(_handBoneR, false);
            _rightHandSocket.localPosition = RightPalmGripLocal; // начало сокета = центр хвата в осях HandR.
            _rightHandSocket.localRotation = Quaternion.identity; // оси сокета совпадают с осями кости кисти (ладонная система).
            _rightHandSocket.localScale = Vector3.one;
            RightHandSocketAttachedToHandBone = _rightHandSocket.parent == _handBoneR;
        }

        // Задаёт сгибание пальцев кисти: flexDeg[15] = [finger*3 + segment], градусы; >0 — сжатие в кулак, <0 — раскрытие.
        // Левая кисть сжимается поворотом вокруг +Z, правая (зеркальная) — вокруг −Z; rest-поза костей — identity.
        public void SetFingerFlex(int hand, float[] flexDeg)
        {
            if (flexDeg == null || flexDeg.Length < 15) return;
            float sign = hand == 0 ? 1f : -1f;
            for (int i = 0; i < 15; i++)
            {
                Transform t = _fingerBones[hand, i]; if (t == null) continue;
                t.localRotation = Quaternion.Euler(0f, 0f, sign * flexDeg[i]);
            }
        }
        public void SetFingerFlex(int hand, int finger, int segment, float deg)
        {
            if (finger < 0 || finger > 4 || segment < 0 || segment > 2) return;
            Transform t = _fingerBones[hand, finger * 3 + segment]; if (t == null) return;
            t.localRotation = Quaternion.Euler(0f, 0f, (hand == 0 ? 1f : -1f) * deg);
        }
        public float GetFingerFlexZ(int hand, int finger, int segment)
        {
            if (finger < 0 || finger > 4 || segment < 0 || segment > 2) return 0f;
            Transform t = _fingerBones[hand, finger * 3 + segment]; if (t == null) return 0f;
            Vector3 e = t.localRotation.eulerAngles;
            float z = e.z > 180f ? e.z - 360f : e.z; return hand == 0 ? z : -z;
        }

        // v1.54: слой верхней части тела UpperBodyEquip (поза удержания предмета в правой руке) можно временно отключить (вес 0),
        // чтобы в пассажирском кресле обе руки спокойно лежали на бёдрах/подлокотниках из клипа Seated, без «гармошки» перед лицом.
        public float RightArmEquipLayerWeight => _animator != null ? _animator.GetLayerWeight(Mathf.Max(0, _animator.GetLayerIndex("UpperBodyEquip"))) : 0f; // Текущий вес слоя (для тестов/отладки).
        public void SetRightArmEquipOverride(bool active)
        {
            if (_animator == null || !_animator.isActiveAndEnabled) return; // Нет Animator.
            int idx = _animator.GetLayerIndex("UpperBodyEquip"); if (idx < 0) return; // Слоя нет (упрощённый контроллер).
            float target = active ? 1f : 0f; // Полный вес или полностью прозрачный слой.
            if (Mathf.Abs(_animator.GetLayerWeight(idx) - target) > 0.001f) _animator.SetLayerWeight(idx, target); // Применяем только при изменении.
        }

        // ================= v1.22: настоящие руки космонавта на руле (two-bone IK, вес 1.0) =================
        // Включает/выключает удержание руля настоящими руками (водитель). Точки хвата — дочерние к вращающемуся SteeringWheel.
        public void SetDrivingWheelIK(bool active, Transform leftGrip, Transform rightGrip)
        {
            bool ok = active && leftGrip != null && rightGrip != null && _armL != null && _elbowL != null && _armR != null && _elbowR != null && _handBoneL != null && _handBoneR != null;
            if (!ok && _wheelIK) ResetWheelIKPose(); // Вышли из-за руля — вернуть локти/кисти в базовую позу (Animator подхватит Idle/Seated).
            _wheelIK = ok; _wheelGripL = ok ? leftGrip : null; _wheelGripR = ok ? rightGrip : null;
        }

        void ResetWheelIKPose()
        {
            if (_elbowL != null) _elbowL.localRotation = Quaternion.identity; if (_elbowR != null) _elbowR.localRotation = Quaternion.identity;
            if (_handBoneL != null) _handBoneL.localRotation = Quaternion.identity; if (_handBoneR != null) _handBoneR.localRotation = Quaternion.identity;
            if (_armL != null) _armL.localRotation = _armLBase; if (_armR != null) _armR.localRotation = _armRBase;
        }

        // Animator IK hook: для Humanoid-рига выставляем вес целей 1.0; фактический two-bone IK для нашего Generic-рига — в LateUpdate.
        void OnAnimatorIK(int layerIndex)
        {
            if (!_wheelIK || _animator == null) return;
            if (_animator.isHuman)
            {
                _animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 1f); _animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 1f);
                _animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 1f); _animator.SetIKRotationWeight(AvatarIKGoal.RightHand, 1f);
            }
        }

        void LateUpdate()
        {
            if (_ragdollActive) return; // v1.46: в ragdoll визуалом управляет RagdollController (пивоты = физические кости).
            if (_wheelIK) ApplyWheelIK(); // После Animator: руки подняты с колен и держат вращающийся обод.
            else if (_firstPerson && !SeatedVisual && _armR != null) ApplyFirstPersonPitch(); // v1.38: правая рука и предмет следуют вертикальному наклону камеры (Pitch).
            if (_firstPerson) { PlayerRig rig = ResolveOwnerRig(); if (rig != null) rig.OnFirstPersonArmPoseUpdated(); } // Луч резака синхронизируется по финальной (довёрнутой) кисти.
        }

        // v1.38: наклон камеры 1-го лица (градусы; положительный — взгляд вниз/вверх в знаке PlayerRig._pitch).
        public void SetCameraPitch(float pitchDeg) { _cameraPitchDeg = Mathf.Clamp(pitchDeg, -89f, 89f); }
        // v1.47: локальная Z-координата глаз 1-го лица относительно корпуса (совпадает с FirstPersonCameraAnchor + сдвигом туловища).
        public void SetFirstPersonEyeLocalZ(float eyeLocalZ) { _firstPersonEyeLocalZ = Mathf.Clamp(eyeLocalZ, 0.30f, 0.90f); }
        public float FirstPersonEyeLocalZ => _firstPersonEyeLocalZ; // Для тестов/отладки.

        PlayerRig ResolveOwnerRig()
        {
            if (!_ownerRigSearched) { _ownerRigSearched = true; _ownerRig = GetComponentInParent<PlayerRig>(); }
            return _ownerRig;
        }

        // v1.38: вращает всю цепочку правой руки (ArmR → локоть → кисть HandR → HandSocket → предмет) вокруг точки глаз камеры
        // на тот же вертикальный угол, что и камера (Quaternion.Euler(-pitch)). В 3-м лице/за рулём не применяется.
        // Корпус в 1-м лице сдвинут на 0.40 м (+0.16 м якорь камеры + сдвиг туловища при взгляде вниз) назад от корня игрока:
        // точка глаз локально (0, 1.62, _firstPersonEyeLocalZ) — рука и предмет вращаются вокруг неё.
        void ApplyFirstPersonPitch()
        {
            if (!AnimatorReady || _animator == null || !_animator.enabled) _armR.localPosition = _armRBasePos; // Процедурный fallback не пишет позицию Animator'ом.
            Vector3 eyeLocal = new Vector3(0f, 1.62f, _firstPersonEyeLocalZ);
            Quaternion pitchRot = Quaternion.Euler(-_cameraPitchDeg, 0f, 0f);
            _armR.localPosition = eyeLocal + pitchRot * (_armR.localPosition - eyeLocal);
            _armR.localRotation = pitchRot * _armR.localRotation;
        }

        // Двухзвенный IK (плечо → локоть → запястье) в локальных осях тела к точке хвата на руле; локоть — вниз и вбок вдоль рёбер.
        void ApplyWheelIK()
        {
            if (_wheelGripL == null || _wheelGripR == null) return;
            SolveWheelArm(true, _armL, _elbowL, _handBoneL, _wheelGripL, LeftPalmGripLocal);
            SolveWheelArm(false, _armR, _elbowR, _handBoneR, _wheelGripR, RightPalmGripLocal);
            SetFingerFlex(0, WheelGripFingers); SetFingerFlex(1, WheelGripFingers); // Кисти обхватывают обод.
        }

        void SolveWheelArm(bool left, Transform arm, Transform elbow, Transform hand, Transform grip, Vector3 gripOffset)
        {
            Vector3 targetLocal = transform.InverseTransformPoint(grip.position); // Точка хвата (ладонь) на ободе в осях тела.
            // v1.28: ориентация кисти берётся из localRotation точки хвата (LeftHandGrip/RightHandGrip): +Z — большой палец вверх вдоль обода,
            // +Y — к запястью/водителю, -Y (пальцы) — вперёд на обод, ладонь развёрнута внутрь к центру руля. Никакого перекручивания.
            Quaternion handRotLocal = Quaternion.Inverse(transform.rotation) * grip.rotation;
            Vector3 shoulder = arm.localPosition; // Плечо в осях тела (учитывает телосложение).
            Vector3 upperVec = elbow.localPosition; float upperLen = upperVec.magnitude; Vector3 upperDir = upperVec.normalized; // Верхняя часть руки (0,-0.34,0).
            Vector3 wristLocal = hand.localPosition; float lowerLen = wristLocal.magnitude; // Запястье относительно локтя (HandL/HandR localPosition).
            Vector3 wristTarget = targetLocal - handRotLocal * gripOffset; // Центр ладони (grip) приходит точно в точку на руле.
            Vector3 to = wristTarget - shoulder; float rawDist = to.magnitude; float maxReach = upperLen + lowerLen - 0.012f; float minReach = Mathf.Abs(upperLen - lowerLen) + 0.02f;
            if (rawDist < 1e-5f) { wristTarget = shoulder + Vector3.down * minReach; rawDist = minReach; }
            if (rawDist > maxReach) wristTarget = shoulder + to / rawDist * maxReach; else if (rawDist < minReach) wristTarget = shoulder + to / rawDist * minReach;
            to = wristTarget - shoulder; float d = to.magnitude; Vector3 dir = to / Mathf.Max(d, 1e-5f);
            float along = (upperLen * upperLen - lowerLen * lowerLen + d * d) / (2f * Mathf.Max(d, 1e-4f));
            float height = Mathf.Sqrt(Mathf.Max(0f, upperLen * upperLen - along * along));
            // v1.30b: анатомично — локти опущены вниз и разведены к бокам корпуса (не задираются к плечам и не сходятся к центру);
            // скрутка предплечья (пронация/супинация) учитывается ниже, при назначении поворота локтя.
            Vector3 bend = Vector3.ProjectOnPlane(new Vector3(left ? -0.15f : 0.15f, -0.8f, -0.25f), dir); if (bend.sqrMagnitude < 1e-5f) bend = Vector3.ProjectOnPlane(Vector3.down, dir); bend.Normalize();
            Vector3 elbowPos = shoulder + dir * along + bend * height; // Положение локтя.
            Quaternion armRot = Quaternion.FromToRotation(upperDir, (elbowPos - shoulder).normalized); // Плечо: rest -Y → на локоть.
            Vector3 foreDirLocal = Quaternion.Inverse(armRot) * (wristTarget - elbowPos).normalized; // Направление предплечья в осях плеча.
            Quaternion elbowRot = Quaternion.FromToRotation(wristLocal.normalized, foreDirLocal); // Локоть: rest-запястье → на цель.
            Quaternion foreRot = armRot * elbowRot;
            Quaternion handLocal = Quaternion.Inverse(foreRot) * handRotLocal; // Кисть: нужная ориентация в осях предплечья.
            // v1.30: анатомическая пронация/супинация предплечья. Раньше предплечье ставилось минимальным поворотом и
            // оставалось скрученным относительно кисти (в 3-м лице рукав выглядел вывернутым). Снимаем скрутку вокруг
            // оси предплечья (локальный Y) с кисти и переносим её на локоть — кисть сохраняет хват, предплечье
            // разворачивается естественно, как у человека (лучевая/локтевая кость).
            Vector3 hf = handLocal * Vector3.forward; float twistDeg = Mathf.Atan2(hf.x, hf.z) * Mathf.Rad2Deg;
            if (Mathf.Abs(twistDeg) > 0.01f)
            {
                Quaternion twistQ = Quaternion.AngleAxis(twistDeg, Vector3.up); elbowRot = elbowRot * twistQ;
                // Скрутка повернула и смещённое от оси запястье (HandL.localPosition не строго по Y) — возвращаем кисть точно
                // на цель хвата, довернув локоть вокруг плеча; скрутка предплечья при этом сохраняется.
                Vector3 curWristDir = (elbowRot * wristLocal).normalized;
                elbowRot = Quaternion.FromToRotation(curWristDir, foreDirLocal) * elbowRot;
                handLocal = Quaternion.Inverse(armRot * elbowRot) * handRotLocal;
            }
            arm.localRotation = armRot.normalized; elbow.localRotation = elbowRot.normalized; hand.localRotation = handLocal.normalized;
        }

        public bool SeatedVisual { get; private set; } // v0.95: активна ли сидячая поза (IsSeated в Animator).
        public float LastPlanarSpeed { get; private set; } // v0.95: фактическая скорость (м/с) для строгого выбора Idle/Walk/Run.

        // v0.95: seated=true — сидячая поза Seated (Idle/Walk/Run/Jump полностью выключаются, триггеры Jump/Land сбрасываются).
        // planarSpeed — фактическая скорость движения (м/с); если < 0, используется speed (совместимость со старыми вызовами).
        public void AnimateLocomotion(float velocityX, float velocityZ, float speed, bool grounded, bool sprint, bool justJumped, bool justLanded, float dt, bool seated = false, float planarSpeed = -1f)
        {
            if (_ragdollActive) return; // v1.46: Animator выключен в ragdoll — не пишем параметры/позу.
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
        public void Animate(float speed, bool grounded, float dt) { if (_ragdollActive) return; if (AnimatorReady) { AnimateLocomotion(0f, speed, speed, grounded, speed > 4.4f, false, false, dt, false, speed); return; } AnimateProcedural(speed, grounded, dt); }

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
            if (_armL != null) _armL.localRotation = _armLBase * Quaternion.Euler(armSwing, 0f, 0f); if (_armR != null) { _armR.localPosition = _armRBasePos; _armR.localRotation = _armRBase * Quaternion.Euler(-armSwing, 0f, 0f); }
            if (!grounded) { if (_legL != null) _legL.localRotation = _legLBase * Quaternion.Euler(-10f, 0f, 0f); if (_legR != null) _legR.localRotation = _legRBase * Quaternion.Euler(12f, 0f, 0f); }
        }

        public bool HelmetVisualActive => _helmetRoot != null && _helmetRoot.gameObject.activeSelf && _headRoot != null && _headRoot.gameObject.activeInHierarchy;
        public bool BareHeadVisualActive => false; // v1.20: внутренняя голова/волосы удалены из видимой модели — всегда только шлем.
        public bool HeadRootActive => _headRoot != null && _headRoot.gameObject.activeInHierarchy;
        public bool HeadVisibleToOthers => HeadRootActive && !_firstPerson;
        public bool JacketVisualActive => _jacketParts.Count > 0 && _jacketParts[0] != null && _jacketParts[0].activeSelf;
        public bool PantsVisualActive => _pantsParts.Count > 0 && _pantsParts[0] != null && _pantsParts[0].activeSelf;
        public bool ShoesVisualActive => _shoesParts.Count > 0 && _shoesParts[0] != null && _shoesParts[0].activeSelf;
        public bool BackpackVisualActive => _backpackParts.Count > 0 && _backpackParts[0] != null && _backpackParts[0].activeSelf;
        public Animator AnimatorComponent => _animator; public bool AnimatorReady => _animator != null && _animator.runtimeAnimatorController != null; public Transform RightHandSocket => _rightHandSocket;
        public const int EquipLayerIndex = 1; public bool EquipLayerReady => AnimatorReady && _animator.layerCount > EquipLayerIndex;
        public void PlayEquipState(int stateHash, float normalizedTime = 0f) { if (!EquipLayerReady) return; _animator.Play(stateHash, EquipLayerIndex, normalizedTime); }
        // v1.19: плавный CrossFade на слое UpperBodyEquip (индекс 1) — 0.15 с при смене позы кисти/пальцев под HoldPoseType.
        public void CrossFadeEquipState(int stateHash, float fadeSeconds, float normalizedTime = 0f) { if (!EquipLayerReady) return; if (fadeSeconds <= 0.0001f) _animator.Play(stateHash, EquipLayerIndex, normalizedTime); else _animator.CrossFadeInFixedTime(stateHash, fadeSeconds, EquipLayerIndex, normalizedTime); }
        public void SetEquipLayerWeight(float weight) { if (EquipLayerReady) _animator.SetLayerWeight(EquipLayerIndex, Mathf.Clamp01(weight)); }
        public float EquipLayerWeight => EquipLayerReady ? _animator.GetLayerWeight(EquipLayerIndex) : 0f;
        // v1.20: LocalHeadHidden — голова/шлем скрыты ТОЛЬКО для локальной камеры 1-го лица (рендеры в ShadowsOnly); в 3-м лице/меню/коопе видны полностью.
        public bool FirstPerson => _firstPerson; public bool LocalHeadHidden => _firstPerson && !RemoteVisibleOnly && _headRoot != null && _headRoot.gameObject.activeInHierarchy; public bool HeadHidden => LocalHeadHidden;
        public bool ArmsVisible => _armR != null && _armR.gameObject.activeInHierarchy && _armL != null && _armL.gameObject.activeInHierarchy;
        public Transform LeftArm => _armL; public Transform LeftElbow => _elbowL; public Transform RightArm => _armR; public Transform RightElbow => _elbowR;
        public int JumpAnimCount { get; private set; } public int LandAnimCount { get; private set; }
        public float LastVelocityX => _lastVelocityX; public float LastVelocityZ => _lastVelocityZ;
    }
}
