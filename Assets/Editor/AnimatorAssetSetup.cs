using System.Collections.Generic; // List/Dictionary.
using System.IO; // Directory.
using UnityEditor; // AssetDatabase, EditorUtility, AnimationUtility.
using UnityEditor.Animations; // AnimatorController, BlendTree, AnimatorState.
using UnityEngine; // AnimationClip, AnimationCurve, Keyframe, Quaternion, Vector3.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// Создаёт Animator Controller персонажа (v0.22): Blend Tree 2D (VelocityX/VelocityZ) с плавными процедурными клипами
    /// Idle / Walk / Run по направлениям, состояния Jump и Land, параметры VelocityX, VelocityZ, Sprint, IsGrounded, Jump, Land.
    /// Ассеты лежат в Assets/Resources/Prototype/Anim (Resources.Load в PlayerBody).
    /// </summary>
    [System.Serializable] public class CrewAnimClipJson { public string name; public bool loop; public float duration; public CrewAnimTrackJson[] tracks; } // v0.95: клип базовой анимации из Blender JSON.
    [System.Serializable] public class CrewAnimKeyRot { public float t, x, y, z, w; } // Ключ кватерниона localRotation.
    [System.Serializable] public class CrewAnimKeyPos { public float t, x, y, z; } // Ключ localPosition.
    [System.Serializable] public class CrewAnimTrackJson { public string path; public CrewAnimKeyRot[] rot; public CrewAnimKeyPos[] pos; }
    [System.Serializable] public class CrewAnimDataJson { public int version; public CrewAnimClipJson[] clips; } // Корневой объект CrewBaseAnimations.json.

    public static class AnimatorAssetSetup
    {
        const string Dir = "Assets/Resources/Prototype/Anim"; // Папка анимаций в Resources.
        const string ControllerPath = Dir + "/PlayerLocomotion.controller"; // Контроллер движения.
        const string EquipMaskPath = Dir + "/RightArmEquip.mask"; // v0.35: Avatar Mask только правой руки и плеча для слоя доставания предмета.
        public const string EquipLayerName = "UpperBodyEquip"; // v1.18: верхний слой тела (индекс 1) — правая рука/кисть/пальцы поверх Locomotion.
        // v1.18: длительности фаз анимации смены предмета с пояса (правого бедра) — совпадают с HandItemVisualizer.
        public const float ReachSeconds = 0.25f; // Фаза 1 (HolsterToBelt / ReachBelt): рука опускается к правому бедру/поясу.
        public const float BringSeconds = 0.30f; // Фаза 2 (EquipFromBelt): подъём нового предмета с пояса в рабочую стойку.
        public const float ReturnSeconds = 0.20f; // Возврат пустой руки с пояса в стойку Idle (ReturnFromBelt).
        public const float HoldPoseCrossFadeSeconds = 0.15f; // v1.19: CrossFade 0.15 с при переходе EquipFromBelt к позе кисти/пальцев под HoldPoseType.

        [MenuItem("Lunar Board/Анимации — пересоздать контроллер персонажа")]
        public static void EnsureAnimatorAssetsMenu()
        {
            EnsureAnimatorAssets(); // Пересоздаём.
        }

        // Создаёт/обновляет клипы и контроллер (вызывается из SetupAndTest / CreateSceneMenu / BuildWindows).
        public static void EnsureAnimatorAssets()
        {
            Directory.CreateDirectory(Dir); // Папка Resources/Prototype/Anim.
            AssetDatabase.Refresh();

            // --- v0.95: базовые клипы из Blender (generate_crew_animations.py → CrewBaseAnimations.json): Bezier-кривые, Loop Time ---
            Dictionary<string, AnimationClip> blenderClips = BuildBlenderBaseClips();
            System.Func<string, AnimationClip> pick = (key) => { AnimationClip c; return blenderClips.TryGetValue(key, out c) && c != null ? c : null; };
            AnimationClip idle = pick("Idle") ?? CreatePoseClip("Idle", true, 4.0f, 5, IdlePose); // Живое дыхание/перенос веса (4 с, loop).
            AnimationClip walkF = pick("WalkForward") ?? CreatePoseClip("WalkForward", true, 1.0f, 9, p => WalkPose(p, 1f, 1f, 0f, false));
            AnimationClip walkB = pick("WalkBackward") ?? CreatePoseClip("WalkBackward", true, 1.0f, 9, p => WalkPose(p, -1f, 1f, 0f, false));
            AnimationClip walkL = pick("WalkLeft") ?? CreatePoseClip("WalkLeft", true, 1.0f, 9, p => StrafePose(p, -1f, 1f, false));
            AnimationClip walkR = pick("WalkRight") ?? CreatePoseClip("WalkRight", true, 1.0f, 9, p => StrafePose(p, 1f, 1f, false));
            AnimationClip runF = pick("RunForward") ?? CreatePoseClip("RunForward", true, 0.60f, 9, p => WalkPose(p, 1f, 1.75f, 0f, true));
            AnimationClip runB = pick("RunBackward") ?? CreatePoseClip("RunBackward", true, 0.60f, 9, p => WalkPose(p, -1f, 1.75f, 0f, true));
            AnimationClip runL = pick("RunLeft") ?? CreatePoseClip("RunLeft", true, 0.60f, 9, p => StrafePose(p, -1f, 1.75f, true));
            AnimationClip runR = pick("RunRight") ?? CreatePoseClip("RunRight", true, 0.60f, 9, p => StrafePose(p, 1f, 1.75f, true));
            AnimationClip jump = pick("Jump") ?? CreateJumpClip(); // Толчок → полёт → подготовка к посадке.
            AnimationClip land = pick("Land") ?? CreateLandClip(); // Мягкая амортизация коленями.
            AnimationClip seated = pick("Seated") ?? CreateSeatedFallbackClip(); // v0.95: ровная сидячая поза в кресле.

            // --- v1.18/1.19: клипы верхнего слоя тела (смена предмета с пояса — правого бедра, без задирания руки вверх) ---
            // v1.19: 4 типа хвата (PistolGrip/PalmHold/CylinderGrip/FlatHold) — свои клипы удержания, убирания на пояс и доставания с пояса.
            AnimationClip reachBeltClip = CreateEquipClip("RightArmReachBelt", ReachSeconds, false, RestArmPose(), BeltArmPose()); // Пустая рука: стойка → правый бедро/пояс (пальцы разжимаются).
            AnimationClip holsterPistolClip = CreateEquipClip("RightArmHolsterBeltPistol", ReachSeconds, false, HoldArmPose(HoldPoseType.PistolGrip), BeltArmPose()); // С инструментом → пояс.
            AnimationClip holsterPalmClip = CreateEquipClip("RightArmHolsterBeltPalm", ReachSeconds, false, HoldArmPose(HoldPoseType.PalmHold), BeltArmPose()); // С предметом на ладони → пояс.
            AnimationClip holsterCylinderClip = CreateEquipClip("RightArmHolsterBeltCylinder", ReachSeconds, false, HoldArmPose(HoldPoseType.CylinderGrip), BeltArmPose()); // С цилиндром → пояс.
            AnimationClip holsterFlatClip = CreateEquipClip("RightArmHolsterBeltFlat", ReachSeconds, false, HoldArmPose(HoldPoseType.FlatHold), BeltArmPose()); // С плоским предметом → пояс.
            AnimationClip equipPistolClip = CreateEquipClip("RightArmEquipFromBeltPistol", BringSeconds, false, BeltArmPose(), HoldArmPose(HoldPoseType.PistolGrip)); // С пояса → PistolGrip (инструмент).
            AnimationClip equipPalmClip = CreateEquipClip("RightArmEquipFromBeltPalm", BringSeconds, false, BeltArmPose(), HoldArmPose(HoldPoseType.PalmHold)); // С пояса → PalmHold (ладонь «чашей»).
            AnimationClip equipCylinderClip = CreateEquipClip("RightArmEquipFromBeltCylinder", BringSeconds, false, BeltArmPose(), HoldArmPose(HoldPoseType.CylinderGrip)); // С пояса → CylinderGrip.
            AnimationClip equipFlatClip = CreateEquipClip("RightArmEquipFromBeltFlat", BringSeconds, false, BeltArmPose(), HoldArmPose(HoldPoseType.FlatHold)); // С пояса → FlatHold.
            AnimationClip returnBeltClip = CreateEquipClip("RightArmReturnFromBelt", ReturnSeconds, false, BeltArmPose(), RestArmPose()); // Пустая рука: пояс → стойка Idle.
            AnimationClip holdPistolClip = CreateHoldEquipClip("RightArmHoldPistol", HoldArmPose(HoldPoseType.PistolGrip)); // Удержание PistolGrip.
            AnimationClip holdPalmClip = CreateHoldEquipClip("RightArmHoldPalm", HoldArmPose(HoldPoseType.PalmHold)); // Удержание PalmHold.
            AnimationClip holdCylinderClip = CreateHoldEquipClip("RightArmHoldCylinder", HoldArmPose(HoldPoseType.CylinderGrip)); // Удержание CylinderGrip.
            AnimationClip holdFlatClip = CreateHoldEquipClip("RightArmHoldFlat", HoldArmPose(HoldPoseType.FlatHold)); // Удержание FlatHold.

            // --- Avatar Mask: только правая рука и плечо (работает поверх ходьбы, бега и прыжка) ---
            if (File.Exists(EquipMaskPath)) AssetDatabase.DeleteAsset(EquipMaskPath); // Пересоздаём маску.
            AvatarMask mask = new AvatarMask { name = EquipLayerName }; // Маска слоя.
            string[] fingerPathsR = FingerPaths(false); // v1.17: 15 фаланг правой кисти.
            string[] equipBasePaths = { "ArmR", "ArmR/ArmRElbow", "ArmR/ArmRElbow/ArmR_Hand", HandRPath }; // v1.17.2: вместо HandSocket — кость кисти HandR.
            mask.transformCount = equipBasePaths.Length + fingerPathsR.Length; // Плечо, локоть, кисть-кость HandR + 15 костей пальцев.
            string[] maskPaths = new string[equipBasePaths.Length + fingerPathsR.Length];
            for (int i = 0; i < equipBasePaths.Length; i++) maskPaths[i] = equipBasePaths[i];
            for (int i = 0; i < fingerPathsR.Length; i++) maskPaths[equipBasePaths.Length + i] = fingerPathsR[i];
            for (int i = 0; i < maskPaths.Length; i++) { mask.SetTransformPath(i, maskPaths[i]); mask.SetTransformActive(i, true); } // Включаем правую руку и все пальцы.
            AssetDatabase.CreateAsset(mask, EquipMaskPath); // Сохраняем маску.

            // --- Контроллер ---
            if (File.Exists(ControllerPath)) AssetDatabase.DeleteAsset(ControllerPath); // Пересоздаём контроллер с чистого листа.
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath); // Новый контроллер.
            controller.AddParameter("VelocityX", AnimatorControllerParameterType.Float); // Стрейф влево/вправо (Blend Tree Walk/Run).
            controller.AddParameter("VelocityZ", AnimatorControllerParameterType.Float); // Вперёд/назад (Blend Tree Walk/Run).
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float); // v0.95: фактическая скорость движения (м/с) — строгий выбор Idle/Walk/Run.
            controller.AddParameter("IsSeated", AnimatorControllerParameterType.Bool); // v0.95: игрок сидит в кресле водителя/пассажира — только состояние Seated.
            controller.AddParameter("Sprint", AnimatorControllerParameterType.Bool); // Бег на Shift.
            controller.AddParameter("IsGrounded", AnimatorControllerParameterType.Bool); // На земле / в полёте.
            controller.AddParameter("Jump", AnimatorControllerParameterType.Trigger); // Триггер прыжка.
            controller.AddParameter("Land", AnimatorControllerParameterType.Trigger); // Триггер приземления.
            controller.AddParameter("EquipDraw", AnimatorControllerParameterType.Trigger); // v0.35: триггер доставания (сбрасывается ResetTrigger при жёсткой отмене).
            controller.AddParameter("EquipPutAway", AnimatorControllerParameterType.Trigger); // v0.35: триггер убирания в рюкзак.

            AnimatorStateMachine sm = controller.layers[0].stateMachine; // Базовый слой (строгое разделение состояний).
            // --- v0.95: состояния Idle / Walk / Run / Jump / Land / Seated — без общего Blend Tree с Idle в центре ---
            AnimatorState idleState = sm.AddState("Idle", new Vector3(120f, 0f, 0f)); idleState.motion = idle; // Покой: строго стоим на земле, Speed == 0.
            AnimatorState walkState = sm.AddState("Walk", new Vector3(380f, -80f, 0f)); // Ходьба (Speed > 0.1, Sprint == false).
            BlendTree walkTree = new BlendTree { name = "WalkBlendTree" }; AssetDatabase.AddObjectToAsset(walkTree, controller);
            walkTree.blendType = BlendTreeType.SimpleDirectional2D; walkTree.blendParameter = "VelocityX"; walkTree.blendParameterY = "VelocityZ";
            walkTree.AddChild(walkF, new Vector2(0f, 1f)); walkTree.AddChild(walkR, new Vector2(1f, 0f)); walkTree.AddChild(walkB, new Vector2(0f, -1f)); walkTree.AddChild(walkL, new Vector2(-1f, 0f));
            walkState.motion = walkTree;
            AnimatorState runState = sm.AddState("Run", new Vector3(380f, 120f, 0f)); // Бег/спринт (Speed > 0.1, Sprint == true).
            BlendTree runTree = new BlendTree { name = "RunBlendTree" }; AssetDatabase.AddObjectToAsset(runTree, controller);
            runTree.blendType = BlendTreeType.SimpleDirectional2D; runTree.blendParameter = "VelocityX"; runTree.blendParameterY = "VelocityZ";
            runTree.AddChild(runF, new Vector2(0f, 1f)); runTree.AddChild(runR, new Vector2(1f, 0f)); runTree.AddChild(runB, new Vector2(0f, -1f)); runTree.AddChild(runL, new Vector2(-1f, 0f));
            runState.motion = runTree;
            AnimatorState jumpState = sm.AddState("Jump", new Vector3(680f, -140f, 0f)); jumpState.motion = jump; // Толчок/полёт.
            AnimatorState landState = sm.AddState("Land", new Vector3(900f, 20f, 0f)); landState.motion = land; // Мягкое приземление.
            AnimatorState seatedState = sm.AddState("Seated", new Vector3(120f, 280f, 0f)); seatedState.motion = seated; seatedState.speed = 1f; // Сидячая поза в кресле (вместо Idle/Walk/Run/Jump).
            sm.defaultState = idleState;

            // --- Переходы Idle ↔ Walk ↔ Run: Idle только при Speed <= 0.1 на земле; движение с 0.1 плавно включает Walk/Run ---
            AnimatorStateTransition idleToWalk = idleState.AddTransition(walkState); SetupMoveTransition(idleToWalk, false, 0.15f); AddMoveConds(idleToWalk, true, false, true);
            AnimatorStateTransition idleToRun = idleState.AddTransition(runState); SetupMoveTransition(idleToRun, false, 0.15f); AddMoveConds(idleToRun, true, true, true);
            AnimatorStateTransition walkToRun = walkState.AddTransition(runState); SetupMoveTransition(walkToRun, false, 0.12f); AddMoveConds(walkToRun, true, true, false);
            AnimatorStateTransition runToWalk = runState.AddTransition(walkState); SetupMoveTransition(runToWalk, false, 0.12f); AddMoveConds(runToWalk, true, false, false);
            AnimatorStateTransition walkToIdle = walkState.AddTransition(idleState); SetupMoveTransition(walkToIdle, false, 0.18f); AddStopConds(walkToIdle, true);
            AnimatorStateTransition runToIdle = runState.AddTransition(idleState); SetupMoveTransition(runToIdle, false, 0.18f); AddStopConds(runToIdle, true);

            // --- Прыжок: триггер Jump из Idle/Walk/Run; Jump → Land при касании земли ---
            foreach (AnimatorState fromSt in new[] { idleState, walkState, runState })
            {
                AnimatorStateTransition toJumpTrig = fromSt.AddTransition(jumpState); SetupMoveTransition(toJumpTrig, false, 0.08f); toJumpTrig.AddCondition(AnimatorConditionMode.If, 0f, "Jump"); toJumpTrig.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSeated");
            }
            AnimatorStateTransition jumpToLand = jumpState.AddTransition(landState); SetupMoveTransition(jumpToLand, false, 0.08f); jumpToLand.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded"); jumpToLand.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSeated");
            AnimatorStateTransition landToJump = landState.AddTransition(jumpState); SetupMoveTransition(landToJump, false, 0.06f); landToJump.AddCondition(AnimatorConditionMode.If, 0f, "Jump"); landToJump.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSeated");
            AnimatorStateTransition landToIdle = landState.AddTransition(idleState); SetupMoveTransition(landToIdle, true, 0.12f, 0.72f); AddStopConds(landToIdle, false);
            AnimatorStateTransition landToWalk = landState.AddTransition(walkState); SetupMoveTransition(landToWalk, true, 0.12f, 0.72f); AddMoveConds(landToWalk, true, false, false);
            AnimatorStateTransition landToRun = landState.AddTransition(runState); SetupMoveTransition(landToRun, true, 0.12f, 0.72f); AddMoveConds(landToRun, true, true, false);

            // --- Seated: из любого состояния при IsSeated == true (Any State, без самоперехода); Idle/Walk/Run/Jump/Land полностью выключаются ---
            AnimatorStateTransition anyToSeated = sm.AddAnyStateTransition(seatedState); SetupMoveTransition(anyToSeated, false, 0.10f); anyToSeated.canTransitionToSelf = false; anyToSeated.AddCondition(AnimatorConditionMode.If, 0f, "IsSeated");
            AnimatorStateTransition seatedToIdle = seatedState.AddTransition(idleState); SetupMoveTransition(seatedToIdle, false, 0.16f); seatedToIdle.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSeated");

            // --- v0.35: отдельный слой RightArmEquip (Avatar Mask на правую руку и плечо) ---
            AnimatorControllerLayer baseLayer = controller.layers[0]; // Базовый слой движения.
            AnimatorControllerLayer equipLayer = new AnimatorControllerLayer { name = EquipLayerName, defaultWeight = 1f, blendingMode = AnimatorLayerBlendingMode.Override, avatarMask = mask }; // Слой руки (Override поверх движения).
            equipLayer.stateMachine = new AnimatorStateMachine { name = EquipLayerName, hideFlags = HideFlags.HideInHierarchy }; // Машина состояний слоя.
            AssetDatabase.AddObjectToAsset(equipLayer.stateMachine, controller); // Саб-ассет контроллера.
            controller.layers = new[] { baseLayer, equipLayer }; // Два слоя: 0 — Locomotion, 1 — RightArmEquip.
            AnimatorStateMachine equipSm = controller.layers[1].stateMachine; // Машина слоя руки.
            AnimatorState equipIdle = equipSm.AddState("EquipIdle", new Vector3(300f, 0f, 0f)); equipIdle.motion = null; equipIdle.writeDefaultValues = false; // Покой: слой прозрачен, рукой управляет базовый Locomotion.
            AnimatorState equipReach = equipSm.AddState("ReachBelt", new Vector3(-220f, -260f, 0f)); equipReach.motion = reachBeltClip; equipReach.writeDefaultValues = false; // Пустая рука опускается к правому бедру/поясу.
            // v1.19: состояния по 4 типам хвата — HolsterToBelt<Type>, EquipFromBelt<Type>, EquipHold<Type>.
            HoldPoseType[] holdTypes = { HoldPoseType.PistolGrip, HoldPoseType.PalmHold, HoldPoseType.CylinderGrip, HoldPoseType.FlatHold };
            string[] typeNames = { "Pistol", "Palm", "Cylinder", "Flat" };
            AnimationClip[] holsterClips = { holsterPistolClip, holsterPalmClip, holsterCylinderClip, holsterFlatClip };
            AnimationClip[] equipClips = { equipPistolClip, equipPalmClip, equipCylinderClip, equipFlatClip };
            AnimationClip[] holdClips = { holdPistolClip, holdPalmClip, holdCylinderClip, holdFlatClip };
            for (int hi = 0; hi < holdTypes.Length; hi++)
            {
                AnimatorState hs = equipSm.AddState("HolsterToBelt" + typeNames[hi], new Vector3(-220f, -130f + hi * 90f, 0f)); hs.motion = holsterClips[hi]; hs.writeDefaultValues = false; // Убираем предмет на пояс.
                AnimatorState es = equipSm.AddState("EquipFromBelt" + typeNames[hi], new Vector3(-20f, -130f + hi * 90f, 0f)); es.motion = equipClips[hi]; es.writeDefaultValues = false; // Достаём предмет с пояса в позу хвата.
                AnimatorState ds = equipSm.AddState("EquipHold" + typeNames[hi], new Vector3(200f, -130f + hi * 90f, 0f)); ds.motion = holdClips[hi]; ds.writeDefaultValues = false; // Удержание предмета в позе хвата.
            }
            // Совместимость со старыми именами состояний (PistolGrip).
            AnimatorState equipHolster = equipSm.AddState("HolsterToBelt", new Vector3(-220f, 260f, 0f)); equipHolster.motion = holsterPistolClip; equipHolster.writeDefaultValues = false;
            AnimatorState equipFromBelt = equipSm.AddState("EquipFromBelt", new Vector3(-20f, 260f, 0f)); equipFromBelt.motion = equipPistolClip; equipFromBelt.writeDefaultValues = false;
            AnimatorState equipHold = equipSm.AddState("EquipHold", new Vector3(200f, 260f, 0f)); equipHold.motion = holdPistolClip; equipHold.writeDefaultValues = false;
            AnimatorState equipReturn = equipSm.AddState("ReturnFromBelt", new Vector3(420f, 60f, 0f)); equipReturn.motion = returnBeltClip; equipReturn.writeDefaultValues = false; // Возврат пустой руки с пояса в Idle.
            equipSm.defaultState = equipIdle; // По умолчанию слой не вмешивается в базовую анимацию.
            EditorUtility.SetDirty(mask); EditorUtility.SetDirty(controller); // Сохраняем контроллер.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("[LunarVan] Animator assets ready: " + ControllerPath + " (v1.20 strict states Idle/Walk/Run/Jump/Land/Seated + 30 finger tracks; layers: 0 Locomotion, 1 " + EquipLayerName + " with 4 grip poses; helmet animations removed)."); // Лог.
        }

        // ================= v0.95: строгие переходы состояний =================
        static void SetupMoveTransition(AnimatorStateTransition t, bool hasExitTime, float duration, float exitTime = 0f)
        {
            t.hasExitTime = hasExitTime; t.exitTime = exitTime; t.duration = duration; t.hasFixedDuration = true; t.offset = 0f;
        }
        static void AddMoveConds(AnimatorStateTransition t, bool speedMoving, bool sprint, bool requireGrounded)
        {
            t.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSeated");
            t.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");
            if (sprint) t.AddCondition(AnimatorConditionMode.If, 0f, "Sprint"); else t.AddCondition(AnimatorConditionMode.IfNot, 0f, "Sprint");
            if (requireGrounded) t.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
        }
        static void AddStopConds(AnimatorStateTransition t, bool requireGrounded)
        {
            t.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSeated");
            t.AddCondition(AnimatorConditionMode.Less, 0.1f, "Speed");
            if (requireGrounded) t.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
        }

        // ================= v0.95: импорт базовых анимаций из Blender JSON (Bezier-ключи, Loop Time) =================
        static Dictionary<string, AnimationClip> BuildBlenderBaseClips()
        {
            Dictionary<string, AnimationClip> result = new Dictionary<string, AnimationClip>();
            string jsonPath = Dir + "/CrewBaseAnimations.json";
            if (!File.Exists(jsonPath)) { Debug.LogWarning("[LunarVan] Animator: не найден " + jsonPath + " — используются процедурные fallback-клипы. Запустите Tools/Blender/generate_crew_animations.py"); return result; }
            CrewAnimDataJson data = null;
            try { data = JsonUtility.FromJson<CrewAnimDataJson>(File.ReadAllText(jsonPath)); }
            catch (System.Exception e) { Debug.LogWarning("[LunarVan] Animator: ошибка чтения CrewBaseAnimations.json: " + e.Message); return result; }
            if (data == null || data.clips == null) return result;
            for (int ci = 0; ci < data.clips.Length; ci++)
            {
                CrewAnimClipJson cj = data.clips[ci]; if (cj == null || string.IsNullOrEmpty(cj.name) || cj.tracks == null) continue;
                string path = Dir + "/" + cj.name + ".anim";
                AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); } else clip.ClearCurves();
                clip.name = cj.name; clip.frameRate = 60f; clip.wrapMode = cj.loop ? WrapMode.Loop : WrapMode.ClampForever;
                AnimationClipSettings st = AnimationUtility.GetAnimationClipSettings(clip); st.loopTime = cj.loop; AnimationUtility.SetAnimationClipSettings(clip, st);
                for (int ti = 0; ti < cj.tracks.Length; ti++)
                {
                    CrewAnimTrackJson tr = cj.tracks[ti]; if (tr == null || string.IsNullOrEmpty(tr.path)) continue;
                    if (tr.rot != null && tr.rot.Length > 1)
                    {
                        int n = tr.rot.Length; float[] times = new float[n]; Quaternion[] vals = new Quaternion[n];
                        for (int k = 0; k < n; k++) { CrewAnimKeyRot key = tr.rot[k]; times[k] = key.t; vals[k] = new Quaternion(key.x, key.y, key.z, key.w).normalized; }
                        BuildCurves(clip, tr.path, times, vals, cj.loop);
                    }
                    if (tr.pos != null && tr.pos.Length > 1)
                    {
                        int n = tr.pos.Length; float[] times = new float[n]; Vector3[] vals = new Vector3[n];
                        for (int k = 0; k < n; k++) { CrewAnimKeyPos key = tr.pos[k]; times[k] = key.t; vals[k] = new Vector3(key.x, key.y, key.z); }
                        bool skipX = false; // v1.02: импортируем и X плеч (ArmL/ArmR) — иначе Animator обнулял localPosition.x плеча и правая рука уезжала в центр экрана.
                        BuildPositionCurves(clip, tr.path, times, vals, cj.loop, skipX);
                    }
                }
                ApplyFootstepEvents(clip, cj.name, cj.duration); // v1.01: Animation Events OnFootstep на Walk*/Run* (левая/правая стопа).
                EditorUtility.SetDirty(clip); result[cj.name] = clip;
            }
            return result;
        }

        // v1.01: Animation Events "OnFootstep" на клипах ходьбы/бега строго в кадры постановки стоп: левая — t=0, правая — середина цикла (0.5 с Walk / 0.3 с Run).
        // Walk*/Run* — листовые клипы BlendTree состояний Walk/Run; нижняя точка покачивания камеры (HeadBobController) привязана к тем же событиям через FootstepSystem.OnStep.
        public static void ApplyFootstepEvents(AnimationClip clip, string clipName, float length)
        {
            if (clip == null || string.IsNullOrEmpty(clipName)) return; // Нет клипа/имени.
            bool walk = clipName.StartsWith("Walk"); bool run = clipName.StartsWith("Run"); // Ходьба/бег (включая стрейфы и назад).
            if (!walk && !run) return; // Остальные клипы (Idle/Jump/Land/Seated/руки/шлем) без событий шагов.
            float half = Mathf.Max(0.01f, length * 0.5f); // Середина цикла: противоположная нога (Walk 1.0 с → 0.5 с; Run 0.6 с → 0.3 с).
            AnimationEvent left = new AnimationEvent { functionName = "OnFootstep", time = 0f, stringParameter = "Left", messageOptions = SendMessageOptions.DontRequireReceiver }; // Левая стопа опускается на землю в начале цикла.
            AnimationEvent right = new AnimationEvent { functionName = "OnFootstep", time = half, stringParameter = "Right", messageOptions = SendMessageOptions.DontRequireReceiver }; // Правая стопа — в середине цикла.
            AnimationUtility.SetAnimationEvents(clip, new[] { left, right }); // Записываем события в .anim.
        }

        static void BuildPositionCurves(AnimationClip clip, string path, float[] times, Vector3[] values, bool loop, bool skipX)
        {
            for (int c = 0; c < 3; c++)
            {
                if (skipX && c == 0) continue;
                int cc = c;
                System.Func<int, float> val = (idx) => cc == 0 ? values[idx].x : (cc == 1 ? values[idx].y : values[idx].z);
                AnimationCurve curve = new AnimationCurve();
                int nKeys = times.Length; float total = nKeys > 1 ? times[nKeys - 1] - times[0] : 1f;
                for (int k = 0; k < nKeys; k++)
                {
                    float v = val(k); float pv, nv, pt, nt;
                    if (loop && k == 0) { int p = nKeys - 2, n2 = 1; pv = val(p); nv = val(n2); pt = times[p] - total; nt = times[n2]; }
                    else if (loop && k == nKeys - 1) { int p = nKeys - 2, n2 = 1; pv = val(p); nv = val(n2); pt = times[p]; nt = times[n2] + total; }
                    else { int p = Mathf.Max(0, k - 1), n2 = Mathf.Min(nKeys - 1, k + 1); pv = val(p); nv = val(n2); pt = times[p]; nt = times[n2]; }
                    float dt = Mathf.Max(0.0001f, nt - pt); float slope = (nv - pv) / dt;
                    curve.AddKey(new Keyframe(times[k], v, slope, slope));
                }
                string prop = "localPosition." + (cc == 0 ? "x" : cc == 1 ? "y" : "z");
                clip.SetCurve(path, typeof(Transform), prop, curve);
            }
        }

        static AnimationClip CreateSeatedFallbackClip()
        {
            string path = Dir + "/Seated.anim"; AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path); if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); } else clip.ClearCurves();
            clip.name = "Seated"; clip.frameRate = 60f; clip.wrapMode = WrapMode.Loop; AnimationClipSettings st = AnimationUtility.GetAnimationClipSettings(clip); st.loopTime = true; AnimationUtility.SetAnimationClipSettings(clip, st);
            float[] times = { 0f, 4f }; Dictionary<string, Quaternion> p0 = MakePose(0f, 0f, -82f, -82f, 82f, 82f, 0f); BuildClipFromPoses(clip, times, new[] { p0, p0 }, true); EditorUtility.SetDirty(clip); return clip;
        }

        // ================= v1.17: пальцы (30 фаланг) — пути Transform и пресеты сжатия =================
        static readonly string[] FingerNames = { "Thumb", "Index", "Middle", "Ring", "Little" }; // Порядок как в PlayerBody/Blender.
        static readonly string[] FingerSegs = { "Proximal", "Intermediate", "Distal" };
        // Пресеты [finger*3 + segment] в градусах (синхронно с Tools/Blender/generate_crew_animations.py и HandItemVisualizer).
        static readonly float[] FingerRelaxed = { 5f, 7f, 5f, 7f, 10f, 8f, 9f, 12f, 9f, 11f, 14f, 10f, 13f, 16f, 12f }; // Idle/Walk: естественно полусогнуты.
        static readonly float[] FingerGripTool = { 8f, 10f, 8f, 12f, 10f, 8f, 30f, 36f, 28f, 32f, 38f, 30f, 32f, 38f, 30f }; // v1.17.2: PistolGrip — обжим рукояти (большой прижат), указательный лежит на спусковом крючке.
        // v1.19: пресеты пальцев для 4 типов хвата (синхронно с HandItemVisualizer: FingerPalm/PalmHold, FingerCylinder/CylinderGrip, FingerFlat/FlatHold).
        static readonly float[] FingerGripPalm = { 10f, 12f, 10f, 18f, 22f, 16f, 20f, 24f, 18f, 22f, 26f, 20f, 24f, 28f, 22f }; // PalmHold: мягкая «чаша» — пальцы полусогнуты и поддерживают предмет.
        static readonly float[] FingerGripCylinder = { 16f, 20f, 14f, 26f, 30f, 24f, 30f, 34f, 26f, 32f, 36f, 28f, 32f, 36f, 28f }; // CylinderGrip: обхват цилиндра снаружи.
        static readonly float[] FingerGripFlat = { 16f, 20f, 14f, -6f, -8f, -6f, -8f, -10f, -8f, -8f, -10f, -8f, -10f, -12f, -8f }; // FlatHold: 4 пальца выпрямлены «полкой» снизу, большой палец прижимает сверху..
        static string FingerPath(bool left, int finger, int seg)
        {
            string arm = left ? "ArmL" : "ArmR"; string elbow = left ? "ArmLElbow" : "ArmRElbow"; string hand = left ? "HandL" : "HandR"; string pre = left ? "Left" : "Right";
            string path = arm + "/" + elbow + "/" + arm + "_Hand/" + hand + "/" + pre + FingerNames[finger] + "Proximal"; // Цепочка Proximal → Intermediate → Distal.
            if (seg >= 1) path += "/" + pre + FingerNames[finger] + "Intermediate";
            if (seg >= 2) path += "/" + pre + FingerNames[finger] + "Distal";
            return path;
        }
        static string[] FingerPaths(bool left) { string[] arr = new string[15]; for (int f = 0; f < 5; f++) for (int sg = 0; sg < 3; sg++) arr[f * 3 + sg] = FingerPath(left, f, sg); return arr; }
        static Quaternion FingerQuat(bool left, float flexDeg) => Quaternion.Euler(0f, 0f, (left ? 1f : -1f) * flexDeg).normalized; // Левая +Z, правая −Z = сжатие.
        static void AddFingerPose(Dictionary<string, Quaternion> pose, bool left, float[] preset) { for (int f = 0; f < 5; f++) for (int sg = 0; sg < 3; sg++) pose[FingerPath(left, f, sg)] = FingerQuat(left, preset[f * 3 + sg]); }

        // ================= v0.35 / v1.17.2: позы рук (IK кисти → кость кисти HandR/HandL) =================
        const float ShoulderX = 0.35f, ShoulderY = 1.45f; // Плечевой пивот ArmR/ArmL в локальных координатах CharacterBody.
        const float UpperArmLength = 0.34f; // Длина плеча (ArmR → ArmRElbow).
        const string HandRPath = "ArmR/ArmRElbow/ArmR_Hand/HandR"; // v1.17.2: кость правой кисти в иерархии CharacterBody (ребёнок части ArmR_Hand).
        const string HandLPath = "ArmL/ArmLElbow/ArmL_Hand/HandL"; // Кость левой кисти.
        const string HandRPartPath = "ArmR/ArmRElbow/ArmR_Hand"; // Корень части-перчатки (пивот локтя).
        const string HandLPartPath = "ArmL/ArmLElbow/ArmL_Hand";
        // Сустав запястья HandR/HandL в локальных осях локтя (из префаба: HandR = (+0.112, -0.242, 0.030), HandL — зеркало по X).
        static readonly Vector3 WristLocalRight = new Vector3(0.112f, -0.242f, 0.030f);
        // Центр сжатого кулака в локальных осях кости кисти (совпадает с PlayerBody.RightPalmGripLocal; слева — зеркало по X).
        static readonly Vector3 GripInHandRight = new Vector3(-0.002f, -0.108f, -0.015f);
        static Vector3 WristLocalFor(float side) => new Vector3(WristLocalRight.x * side, WristLocalRight.y, WristLocalRight.z);
        static Vector3 GripInHandFor(float side) => new Vector3(GripInHandRight.x * side, GripInHandRight.y, GripInHandRight.z);
        static readonly Vector3 HoldHandTarget = new Vector3(0.30f, 1.385f, 0.70f); // Рабочая стойка: центр кулака в правом нижнем углу кадра (x≈+0.30, y≈1.385, z≈0.70 от CharacterBody).
        static readonly Vector3 HoldItemDirection = new Vector3(-0.045f, 0.0f, 1.0f); // v1.17.2: ствол инструмента смотрит строго вперёд по оси взгляда (лёгкое сведение к центру).
        static readonly Vector3 BackHandTarget = new Vector3(0.30f, 1.60f, -0.28f); // Кисть за правым плечом у рюкзака (фаза смены предмета).
        static readonly Vector3 BackItemDirection = new Vector3(0.20f, 0.30f, -0.93f); // Предмет убран за спину.

        static Dictionary<string, Quaternion> MakeArmPose(bool left, Quaternion arm, Quaternion elbow, Quaternion hand)
        {
            Dictionary<string, Quaternion> p = new Dictionary<string, Quaternion>(); // Поза слоя руки (плечо + локоть + кость кисти HandL/HandR).
            string armN = left ? "ArmL" : "ArmR", elbowN = left ? "ArmL/ArmLElbow" : "ArmR/ArmRElbow", handN = left ? HandLPath : HandRPath;
            p[armN] = arm.normalized; p[elbowN] = elbow.normalized; p[handN] = hand.normalized;
            return p;
        }

        // Поза покоя (совпадает с базовой стойкой PlayerBody / Idle): кисть нейтральна (identity).
        static Dictionary<string, Quaternion> RestArmPose() { Dictionary<string, Quaternion> p = MakeArmPose(false, Quaternion.Euler(0f, 0f, 6f), Quaternion.identity, Quaternion.identity); AddFingerPose(p, false, FingerRelaxed); return p; }

        // Двухзвенная IK: ставит СУСТАВ ЗАПЯСТЬЯ (HandR/HandL) в wristTarget (оси CharacterBody).
        static void SolveArmIK(float side, Vector3 wristTarget, Vector3 bendHint, out Quaternion armRot, out Quaternion elbowRot, out Vector3 elbowPos)
        {
            Vector3 shoulder = new Vector3(ShoulderX * side, ShoulderY, 0f); // Плечо.
            Vector3 wristLocal = WristLocalFor(side); // Запястье в осях локтя.
            float lower = wristLocal.magnitude; // Длина предплечья до сустава запястья (~0.268 м).
            Vector3 toTarget = wristTarget - shoulder; float len = Mathf.Clamp(toTarget.magnitude, 0.05f, UpperArmLength + lower - 0.002f); // Длина до цели.
            Vector3 axis = toTarget.sqrMagnitude > 0.000001f ? toTarget.normalized : Vector3.forward; // Направление на цель.
            float along = (UpperArmLength * UpperArmLength - lower * lower + len * len) / (2f * len); // Проекция локтя на ось.
            float radius = Mathf.Sqrt(Mathf.Max(0f, UpperArmLength * UpperArmLength - along * along)); // Радиус окружности локтей.
            Vector3 hint = Vector3.ProjectOnPlane(bendHint, axis); if (hint.sqrMagnitude < 0.0001f) hint = Vector3.ProjectOnPlane(Vector3.right * side, axis); hint.Normalize(); // Куда выгнут локоть.
            elbowPos = shoulder + axis * along + hint * radius; // Позиция локтя.
            armRot = Quaternion.FromToRotation(Vector3.down, (elbowPos - shoulder).normalized); // Плечо: вниз → на локоть.
            Vector3 foreDirWorld = (wristTarget - elbowPos).normalized; // Направление предплечья на запястье.
            Vector3 foreDirLocal = Quaternion.Inverse(armRot) * foreDirWorld; // В осях плеча.
            elbowRot = Quaternion.FromToRotation(wristLocal.normalized, foreDirLocal); // Локоть: сустав запястья в цель.
        }

        // Ставит ЦЕНТР СЖАТОГО КУЛАКА в fistTarget и ориентирует ствол (ось «вниз по пальцам» = -Y кисти) вдоль itemDirWorld.
        // Поворот записывается в КОСТЬ КИСТИ (HandR/HandL), поэтому предмет, закреплённый в HandSocket под HandR, поворачивается вместе с ладонью.
        static Dictionary<string, Quaternion> SolveArmPose(float side, Vector3 fistTarget, Vector3 bendHint, Vector3 itemDirWorld)
        {
            bool left = side < 0f;
            Vector3 dir = itemDirWorld.sqrMagnitude > 1e-8f ? itemDirWorld.normalized : Vector3.forward;
            Vector3 grip = GripInHandFor(side);
            Vector3 wristTarget = fistTarget - 0.108f * dir; // начальное приближение: кулак на ~10.8 см впереди запястья.
            Quaternion armRot = Quaternion.identity, elbowRot = Quaternion.identity, handRot = Quaternion.identity; Vector3 elbowPos = Vector3.zero;
            for (int it = 0; it < 4; it++) // 2–4 итерации: цель запястья уточняется с учётом поворота кисти.
            {
                SolveArmIK(side, wristTarget, bendHint, out armRot, out elbowRot, out elbowPos);
                Quaternion q = armRot * elbowRot;
                handRot = Quaternion.FromToRotation(Vector3.down, Quaternion.Inverse(q) * dir); // -Y кисти (ствол) → itemDir.
                Vector3 fistOffset = q * (handRot * grip); // Насколько кулак уходит от сустава запястья в текущей позе.
                Vector3 next = fistTarget - fistOffset;
                bool done = (next - wristTarget).sqrMagnitude < 1e-7f; wristTarget = next;
                if (done) break;
            }
            SolveArmIK(side, wristTarget, bendHint, out armRot, out elbowRot, out elbowPos);
            handRot = Quaternion.FromToRotation(Vector3.down, Quaternion.Inverse(armRot * elbowRot) * dir);
            return MakeArmPose(left, armRot, elbowRot, handRot);
        }

        // v1.19: поза кисти по направлению пальцев и нормали ладони (локальные оси HandR: -Y — пальцы, -X — ладонь, +Z — большой палец).
        static Quaternion HandRotation(Vector3 fingersDir, Vector3 palmNormal)
        {
            Vector3 f = fingersDir.sqrMagnitude > 1e-8f ? fingersDir.normalized : Vector3.forward; // Куда смотрят пальцы.
            Vector3 n = Vector3.ProjectOnPlane(palmNormal, f); if (n.sqrMagnitude < 1e-8f) n = Vector3.left; n.Normalize(); // Нормаль ладони перпендикулярна пальцам.
            Vector3 t = Vector3.Cross(n, f); // Ось +Z кисти (к большому/указательному пальцу).
            return Quaternion.LookRotation(t, -f); // +Z → t, +Y (запястье) → -f, +X (тыл кисти) → -n.
        }

        // v1.19: двухзвенная IK с полной ориентацией кисти (для PalmHold/FlatHold/CylinderGrip): кисть поворачивается ладонью вверх/внутрь,
        // а центр хвата (GripInHand) остаётся в fistTarget.
        static Dictionary<string, Quaternion> SolveArmPoseOriented(float side, Vector3 fistTarget, Vector3 bendHint, Quaternion handRotWorld)
        {
            bool left = side < 0f; Vector3 grip = GripInHandFor(side); Quaternion rw = handRotWorld.normalized; // Целевая ориентация кисти в осях CharacterBody.
            Vector3 wristTarget = fistTarget - rw * grip; // Сустав запястья с учётом поворота кисти.
            SolveArmIK(side, wristTarget, bendHint, out Quaternion armRot, out Quaternion elbowRot, out Vector3 elbowPos); // Рука + локоть.
            Quaternion handRot = Quaternion.Inverse(armRot * elbowRot) * rw; // Локальный поворот кости кисти HandR.
            return MakeArmPose(left, armRot, elbowRot, handRot);
        }

        // v1.19: 4 позы удержания в рабочей стойке (нижняя правая часть кадра, рука не поднимается к плечу/голове).
        static Dictionary<string, Quaternion> HoldArmPose() => HoldArmPose(HoldPoseType.PistolGrip); // Совместимость: по умолчанию PistolGrip.
        static Dictionary<string, Quaternion> HoldArmPose(HoldPoseType type)
        {
            Dictionary<string, Quaternion> p; Vector3 target; Vector3 hint; Quaternion handRot; float[] fingers;
            switch (type)
            {
                case HoldPoseType.PalmHold:
                {
                    // Ладонь вверх с лёгким наклоном вперёд ~27° (пальцы вперёд-вверх, нормаль ладони вверх-назад к камере).
                    float a = 27f * Mathf.Deg2Rad; Vector3 f = new Vector3(-0.03f, Mathf.Sin(a), Mathf.Cos(a)); Vector3 n = new Vector3(0f, Mathf.Cos(a), -Mathf.Sin(a));
                    target = new Vector3(0.28f, 1.38f, 0.64f); hint = new Vector3(0.85f, -0.9f, 0.05f); handRot = HandRotation(f, n); fingers = FingerGripPalm; break;
                }
                case HoldPoseType.CylinderGrip:
                {
                    target = new Vector3(0.30f, 1.375f, 0.68f); hint = new Vector3(0.7f, -1f, 0.1f); handRot = HandRotation(HoldItemDirection, Vector3.left); fingers = FingerGripCylinder; break; // Ладонь внутрь, пальцы обхватывают корпус.
                }
                case HoldPoseType.FlatHold:
                {
                    float a = 10f * Mathf.Deg2Rad; Vector3 f = new Vector3(-0.03f, Mathf.Sin(a), Mathf.Cos(a)); Vector3 n = new Vector3(0f, Mathf.Cos(a), -Mathf.Sin(a));
                    target = new Vector3(0.28f, 1.37f, 0.64f); hint = new Vector3(0.85f, -0.9f, 0.05f); handRot = HandRotation(f, n); fingers = FingerGripFlat; break; // Ладонь вверх, 4 пальца — опорная плоскость.
                }
                default:
                {
                    target = HoldHandTarget; hint = new Vector3(0.7f, -1f, 0.1f); handRot = HandRotation(HoldItemDirection, Vector3.left); fingers = FingerGripTool; break; // PistolGrip.
                }
            }
            p = SolveArmPoseOriented(1f, target, hint, handRot); AddFingerPose(p, false, fingers); return p;
        }

        static Dictionary<string, Quaternion> BackArmPose() { Dictionary<string, Quaternion> p = SolveArmPose(1f, BackHandTarget, new Vector3(1f, 0.5f, -0.2f), BackItemDirection); AddFingerPose(p, false, FingerRelaxed); return p; } // Кисть за спиной у рюкзака.

        // ================= v1.18: смена предмета с пояса (правое бедро) =================
        static readonly Vector3 BeltHandTarget = new Vector3(0.345f, 0.99f, 0.07f); // Центр кулака у правого бедра/пояса (CharacterBody space: x>0 — право).
        static readonly Vector3 BeltItemDirection = new Vector3(0.08f, -0.95f, 0.30f); // Предмет у бедра: рукоять/ствол вниз-вперёд (естественное положение у пояса).
        static readonly float[] FingerBeltOpen = { 2f, 4f, 3f, 4f, 6f, 4f, 6f, 8f, 6f, 8f, 10f, 8f, 10f, 12f, 9f }; // Пальцы слегка разжаты у пояса (готовы отпустить/взять предмет).
        static Dictionary<string, Quaternion> BeltArmPose()
        {
            // Локоть отведён вправо-назад, кисть опускается к правому бедру; ладонь развёрнута к поясу.
            Dictionary<string, Quaternion> p = SolveArmPose(1f, BeltHandTarget, new Vector3(0.9f, 0.25f, -0.45f), BeltItemDirection);
            AddFingerPose(p, false, FingerBeltOpen); return p;
        }

        // Создаёт клип перехода между двумя позами руки (0 → 1) с плавными промежуточными ключами.
        static AnimationClip CreateEquipClip(string name, float length, bool loop, Dictionary<string, Quaternion> from, Dictionary<string, Quaternion> to)
        {
            string path = Dir + "/" + name + ".anim"; // Путь клипа.
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path); if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); } else clip.ClearCurves(); // Создаём/очищаем.
            clip.name = name; clip.frameRate = 60f; clip.wrapMode = WrapMode.ClampForever; // Не зацикливаем.
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = false; AnimationUtility.SetAnimationClipSettings(clip, settings); // Настройки.
            float[] times = { 0f, length * 0.32f, length * 0.68f, length }; // Ключи: старт, две промежуточные фазы, финиш.
            float[] blends = { 0f, 0.30f, 0.72f, 1f }; // Доли перехода.
            string[] baseBones = { "ArmR", "ArmR/ArmRElbow", HandRPath }; // Кости маски (полные пути; кисть — кость HandR).
            string[] fr = FingerPaths(false); string[] bones = new string[baseBones.Length + fr.Length]; // v1.17: + 15 фаланг правой кисти.
            for (int i = 0; i < baseBones.Length; i++) bones[i] = baseBones[i]; for (int i = 0; i < fr.Length; i++) bones[baseBones.Length + i] = fr[i];
            for (int b = 0; b < bones.Length; b++) // По костям.
            {
                Quaternion[] vals = new Quaternion[times.Length]; // Значения.
                Quaternion qa, qb; if (!from.TryGetValue(bones[b], out qa)) qa = Quaternion.identity; if (!to.TryGetValue(bones[b], out qb)) qb = Quaternion.identity;
                for (int k = 0; k < times.Length; k++) vals[k] = Quaternion.Slerp(qa, qb, blends[k]).normalized; // Плавный slerp.
                BuildCurves(clip, bones[b], times, vals, loop); // Кривые localRotation.
            }
            EditorUtility.SetDirty(clip); // Сохраняем.
            return clip; // Готово.
        }

        // Клип удержания рабочей позы (два одинаковых ключа — поза постоянна).
        static AnimationClip CreateHoldEquipClip(string name, Dictionary<string, Quaternion> pose)
        {
            string path = Dir + "/" + name + ".anim"; // Путь клипа.
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path); if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); } else clip.ClearCurves(); // Создаём/очищаем.
            clip.name = name; clip.frameRate = 60f; clip.wrapMode = WrapMode.ClampForever; // Постоянная поза.
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = false; AnimationUtility.SetAnimationClipSettings(clip, settings); // Настройки.
            string[] baseBones = { "ArmR", "ArmR/ArmRElbow", HandRPath }; string[] fr = FingerPaths(false); // v1.17.2: кисть — кость HandR + пальцы правой кисти.
            string[] bones = new string[baseBones.Length + fr.Length]; for (int i = 0; i < baseBones.Length; i++) bones[i] = baseBones[i]; for (int i = 0; i < fr.Length; i++) bones[baseBones.Length + i] = fr[i];
            float[] times = { 0f, 0.2f };
            for (int b = 0; b < bones.Length; b++) // По костям.
            {
                Quaternion q; if (!pose.TryGetValue(bones[b], out q)) q = Quaternion.identity; q = q.normalized; BuildCurves(clip, bones[b], times, new[] { q, q }, false); // Два ключа.
            }
            EditorUtility.SetDirty(clip); // Сохраняем.
            return clip; // Готово.
        }

        // Создаёт/обновляет клип с ключами локальных поворотов ArmL/ArmR/LegL/LegR/коленей.
        static AnimationClip CreatePoseClip(string name, bool loop, float length, int keys, System.Func<float, Dictionary<string, Quaternion>> pose)
        {
            string path = Dir + "/" + name + ".anim"; // Путь клипа.
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path); // Существующий.
            if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); } // Создаём.
            else clip.ClearCurves(); // Очищаем старые кривые.
            clip.name = name; clip.frameRate = 60f; clip.wrapMode = loop ? WrapMode.Loop : WrapMode.ClampForever; // Настройки.
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = loop; AnimationUtility.SetAnimationClipSettings(clip, settings); // Зацикливание.
            float[] times = new float[keys]; Dictionary<string, Quaternion>[] poses = new Dictionary<string, Quaternion>[keys]; // Тайминги и позы.
            for (int k = 0; k < keys; k++) // Ключи.
            {
                times[k] = length * k / (keys - 1); // Время ключа.
                poses[k] = pose((float)k / (keys - 1)); // Поза (0..1).
            }
            BuildClipFromPoses(clip, times, poses, loop); // Кривые всех костей.
            ApplyFootstepEvents(clip, name, length); // v1.01: fallback-клипы Walk*/Run* тоже получают Animation Events OnFootstep.
            EditorUtility.SetDirty(clip); // Сохраняем.
            return clip; // Готово.
        }

        static void BuildCurves(AnimationClip clip, string path, float[] times, Quaternion[] values, bool loop)
        {
            for (int c = 0; c < 4; c++) // x, y, z, w.
            {
                AnimationCurve curve = new AnimationCurve(); // Кривая компоненты.
                int nKeys = times.Length; float total = nKeys > 1 ? times[nKeys - 1] - times[0] : 1f; // Длительность цикла.
                System.Func<int, float> val = (idx) => c == 0 ? values[idx].x : (c == 1 ? values[idx].y : (c == 2 ? values[idx].z : values[idx].w)); // Компонента по индексу.
                for (int k = 0; k < nKeys; k++) // Ключи.
                {
                    float v = val(k); // Значение.
                    float pv, nv, pt, nt; // Соседи и их время (с учётом зацикливания).
                    if (loop && k == 0) { int p = nKeys - 2, n2 = 1; pv = val(p); nv = val(n2); pt = times[p] - total; nt = times[n2]; } // Первый ключ цикла.
                    else if (loop && k == nKeys - 1) { int p = nKeys - 2, n2 = 1; pv = val(p); nv = val(n2); pt = times[p]; nt = times[n2] + total; } // Дублирующий последний ключ.
                    else { int p = Mathf.Max(0, k - 1), n2 = Mathf.Min(nKeys - 1, k + 1); pv = val(p); nv = val(n2); pt = times[p]; nt = times[n2]; } // Обычный ключ/нецикл.
                    float dt = Mathf.Max(0.0001f, nt - pt); // Положительный интервал.
                    float slope = (nv - pv) / dt; // Плавный наклон без перехлёста.
                    curve.AddKey(new Keyframe(times[k], v, slope, slope)); // Ключ с касательными.
                }
                string prop = "localRotation." + (c == 0 ? "x" : c == 1 ? "y" : c == 2 ? "z" : "w"); // Свойство Transform.
                clip.SetCurve(path, typeof(Transform), prop, curve); // Назначаем кривую.
            }
        }

        static AnimationClip CreateJumpClip()
        {
            string path = Dir + "/Jump.anim"; AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path); if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); } else clip.ClearCurves();
            clip.name = "Jump"; clip.frameRate = 60f; clip.wrapMode = WrapMode.ClampForever; AnimationClipSettings st = AnimationUtility.GetAnimationClipSettings(clip); st.loopTime = false; AnimationUtility.SetAnimationClipSettings(clip, st);
            BuildClipFromPoses(clip, new[] { 0f, 0.14f, 0.45f }, new[] { BasePose(0f), JumpPose(0f), JumpPose(0.45f) }, false); EditorUtility.SetDirty(clip); return clip;
        }

        static AnimationClip CreateLandClip()
        {
            string path = Dir + "/Land.anim"; AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path); if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); } else clip.ClearCurves();
            clip.name = "Land"; clip.frameRate = 60f; clip.wrapMode = WrapMode.ClampForever; AnimationClipSettings st = AnimationUtility.GetAnimationClipSettings(clip); st.loopTime = false; AnimationUtility.SetAnimationClipSettings(clip, st);
            BuildClipFromPoses(clip, new[] { 0f, 0.12f, 0.30f }, new[] { LandCrouchPose(), LandCrouchPose(), BasePose(0f) }, false); EditorUtility.SetDirty(clip); return clip;
        }

        static void BuildClipFromPoses(AnimationClip clip, float[] times, Dictionary<string, Quaternion>[] poses, bool loop)
        {
            string[] tracked = { "ArmL", "ArmR", "LegL", "LegR", "LegL/LegLKnee", "LegR/LegRKnee" }; // Кости.
            foreach (string bone in tracked) // По костям.
            {
                Quaternion[] vals = new Quaternion[times.Length]; for (int i = 0; i < times.Length; i++) vals[i] = (poses[i].TryGetValue(bone, out Quaternion q) ? q : Quaternion.identity).normalized; // Значения.
                BuildCurves(clip, bone, times, vals, loop); // Кривые.
            }
        }

        // Базовая поза (как в PlayerBody: руки слегка в стороны, ноги слегка в стороны).
        static Dictionary<string, Quaternion> BasePose(float phase) => MakePose(0f, 0f, 0f, 0f, 0f, 0f, 0f);

        static Dictionary<string, Quaternion> IdlePose(float phase)
        {
            float s = Mathf.Sin(phase * Mathf.PI * 2f); // Лёгкое дыхание.
            return MakePose(s * 1.8f, -s * 1.4f, 0f, 0f, 0f, 0f, 0f); // Руки чуть покачиваются.
        }

        static Dictionary<string, Quaternion> WalkPose(float phase, float dir, float amp, float side, bool run)
        {
            float s = Mathf.Sin(phase * Mathf.PI * 2f); // Цикл шага.
            float c = Mathf.Cos(phase * Mathf.PI * 2f); // Косинус.
            float arm = s * 22f * amp * dir; // Мах рук.
            float leg = s * 28f * amp * dir; // Мах ног.
            float kneeL = Mathf.Max(0f, -s * dir) * (run ? 42f : 20f) * amp; // Сгибание колена.
            float kneeR = Mathf.Max(0f, s * dir) * (run ? 42f : 20f) * amp; // Другое колено.
            float leanArm = run ? 8f * amp : 0f; // При беге руки чуть согнуты/приподняты.
            return MakePose(arm + leanArm, -arm + leanArm, -leg, leg, kneeL, kneeR, 0f);
        }

        static Dictionary<string, Quaternion> StrafePose(float phase, float dir, float amp, bool run)
        {
            float s = Mathf.Sin(phase * Mathf.PI * 2f); // Цикл.
            float armZ = s * 12f * amp * dir; // Руки в стороны.
            float legZ = s * 16f * amp * dir; // Ноги в стороны.
            float legX = Mathf.Abs(Mathf.Cos(phase * Mathf.PI * 2f)) * 10f * amp * dir; // Небольшой шаг.
            float knee = Mathf.Abs(s) * (run ? 26f : 12f) * amp; // Колени.
            return MakePose(0f, 0f, legX, -legX, knee, knee, armZ, legZ);
        }

        static Dictionary<string, Quaternion> JumpPose(float phase)
        {
            float t = Mathf.Clamp01(phase / 0.45f); // 0..1.
            return MakePose(-22f * Mathf.Sin(t * Mathf.PI), 22f * Mathf.Sin(t * Mathf.PI), -18f, 20f, 34f, 28f, 0f); // Поджатые ноги/руки.
        }

        static Dictionary<string, Quaternion> LandCrouchPose() => MakePose(-14f, -14f, -8f, -8f, 36f, 36f, 0f); // Мягкое приседание при приземлении.

        // Собирает позу: углы Эйлера X для рук/ног/коленей, Z-разведение рук/ног, база из PlayerBody.
        static Dictionary<string, Quaternion> MakePose(float armLX, float armRX, float legLX, float legRX, float kneeX, float kneeRX, float armZ, float legZ = 0f)
        {
            Dictionary<string, Quaternion> p = new Dictionary<string, Quaternion>(); // Поза.
            p["ArmL"] = Quaternion.Euler(0f, 0f, -6f) * Quaternion.Euler(armLX, 0f, armZ); // Левая рука (база -6° по Z).
            p["ArmR"] = Quaternion.Euler(0f, 0f, 6f) * Quaternion.Euler(armRX, 0f, -armZ); // Правая рука.
            p["LegL"] = Quaternion.Euler(0f, 0f, -2f) * Quaternion.Euler(legLX, 0f, legZ); // Левая нога.
            p["LegR"] = Quaternion.Euler(0f, 0f, 2f) * Quaternion.Euler(legRX, 0f, -legZ); // Правая нога.
            p["LegL/LegLKnee"] = Quaternion.Euler(kneeX, 0f, 0f); // Колено левое.
            p["LegR/LegRKnee"] = Quaternion.Euler(kneeRX, 0f, 0f); // Колено правое.
            return p; // Готово.
        }
    }
}
