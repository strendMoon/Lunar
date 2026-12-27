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
        public const string EquipLayerName = "RightArmEquip"; // Имя слоя (индекс 1).
        const string HelmetMaskPath = Dir + "/HelmetHands.mask"; // v0.36: Avatar Mask обеих рук для двухручной анимации шлема.
        public const string HelmetLayerName = "HelmetHands"; // Имя слоя (индекс 2).
        public const float HelmetAnimSeconds = 0.95f; // v0.36: полная длительность анимации снятия/надевания шлема (совпадает с PlayerRig).
        public const float HelmetActionSeconds = 0.60f; // v0.36: момент, когда руки у шлема и состояние шлема меняется.
        // v0.35: длительности фаз анимации доставания из-за спины (совпадают с HandItemVisualizer).
        public const float ReachSeconds = 0.22f; // Фаза 1: замах за спину к рюкзаку.
        public const float BringSeconds = 0.25f; // Фаза 3: вынос в рабочую стойку.
        public const float ReturnSeconds = 0.20f; // Возврат пустой руки в стойку Idle.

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

            // --- v0.35: клипы слоя правой руки (доставание из-за спины / убирание в рюкзак / рабочая стойка) ---
            AnimationClip reachClip = CreateEquipClip("RightArmReachFromRest", ReachSeconds, false, RestArmPose(), BackArmPose()); // Пустая рука: стойка → за спину.
            AnimationClip putClip = CreateEquipClip("RightArmPutToBack", ReachSeconds, false, HoldArmPose(), BackArmPose()); // С предметом: рабочая стойка → за спину.
            AnimationClip bringClip = CreateEquipClip("RightArmBringForward", BringSeconds, false, BackArmPose(), HoldArmPose()); // Из-за спины → рабочая стойка.
            AnimationClip returnClip = CreateEquipClip("RightArmReturn", ReturnSeconds, false, BackArmPose(), RestArmPose()); // Из-за спины → пустая стойка.
            AnimationClip holdClip = CreateHoldEquipClip("RightArmHold", HoldArmPose()); // Рабочая стойка с предметом.

            // --- v0.36: клипы двух рук для снятия/надевания шлема (ладонь у визора → подъём/нажатие → опускание) ---
            Dictionary<string, Quaternion> helmetRest = HelmetRestPose(); // Опущенные руки.
            // Локальный игрок от 1-го лица: тело на 0.40 м позади камеры, поэтому кисти поднимаются в кадр перед визором (z≈0.62).
            Dictionary<string, Quaternion> helmetHeadFP = HelmetHandsPose(HelmetFPHeadTargetL, HelmetFPHeadTargetR, HelmetFPHeadHintL, HelmetFPHeadHintR); // Кисти у визора в кадре 1-го лица.
            Dictionary<string, Quaternion> helmetUpFP = HelmetHandsPose(HelmetFPUpTargetL, HelmetFPUpTargetR, HelmetFPUpHintL, HelmetFPUpHintR); // Шлем приподнят/надет (в кадре 1-го лица).
            AnimationClip helmetRemoveClip = CreateHelmetClip("HelmetRemove", new[] { 0f, 0.34f, 0.52f, 0.62f, HelmetAnimSeconds }, new[] { helmetRest, helmetHeadFP, helmetUpFP, helmetUpFP, helmetRest }); // Снятие (1-е лицо): поднесли руки к визору → сняли → опустили.
            AnimationClip helmetWearClip = CreateHelmetClip("HelmetWear", new[] { 0f, 0.34f, 0.52f, 0.62f, HelmetAnimSeconds }, new[] { helmetRest, helmetUpFP, helmetHeadFP, helmetHeadFP, helmetRest }); // Надевание (1-е лицо): поднесли → надели → опустили.
            // Удалённые игроки (3-е лицо, полная модель): кисти реально у шлема на голове (z≈0.20–0.27).
            Dictionary<string, Quaternion> helmetHeadTP = HelmetHandsPose(HelmetHeadTargetL, HelmetHeadTargetR, HelmetHeadHintL, HelmetHeadHintR); // Кисти у шлема (3-е лицо).
            Dictionary<string, Quaternion> helmetUpTP = HelmetHandsPose(HelmetUpTargetL, HelmetUpTargetR, HelmetUpHintL, HelmetUpHintR); // Шлем приподнят (3-е лицо).
            AnimationClip helmetRemoveTpClip = CreateHelmetClip("HelmetRemoveTP", new[] { 0f, 0.34f, 0.52f, 0.62f, HelmetAnimSeconds }, new[] { helmetRest, helmetHeadTP, helmetUpTP, helmetUpTP, helmetRest }); // Снятие (3-е лицо).
            AnimationClip helmetWearTpClip = CreateHelmetClip("HelmetWearTP", new[] { 0f, 0.34f, 0.52f, 0.62f, HelmetAnimSeconds }, new[] { helmetRest, helmetUpTP, helmetHeadTP, helmetHeadTP, helmetRest }); // Надевание (3-е лицо).

            // --- Avatar Mask: только правая рука и плечо (работает поверх ходьбы, бега и прыжка) ---
            if (File.Exists(EquipMaskPath)) AssetDatabase.DeleteAsset(EquipMaskPath); // Пересоздаём маску.
            AvatarMask mask = new AvatarMask { name = EquipLayerName }; // Маска слоя.
            mask.transformCount = 3; // Три кости: плечо, локоть, кисть.
            string[] maskPaths = { "ArmR", "ArmR/ArmRElbow", "ArmR/ArmRElbow/HandSocket" }; // Пути костей относительно CharacterBody.
            for (int i = 0; i < maskPaths.Length; i++) { mask.SetTransformPath(i, maskPaths[i]); mask.SetTransformActive(i, true); } // Включаем правую руку.
            AssetDatabase.CreateAsset(mask, EquipMaskPath); // Сохраняем маску.

            // --- v0.36: Avatar Mask обеих рук для слоя HelmetHands ---
            if (File.Exists(HelmetMaskPath)) AssetDatabase.DeleteAsset(HelmetMaskPath); // Пересоздаём маску.
            AvatarMask helmetMask = new AvatarMask { name = HelmetLayerName }; // Маска слоя шлема.
            helmetMask.transformCount = 5; // Пять костей: левая рука (2) и правая рука с кистью (3).
            string[] helmetMaskPaths = { "ArmL", "ArmL/ArmLElbow", "ArmR", "ArmR/ArmRElbow", "ArmR/ArmRElbow/HandSocket" }; // Пути костей относительно CharacterBody.
            for (int i = 0; i < helmetMaskPaths.Length; i++) { helmetMask.SetTransformPath(i, helmetMaskPaths[i]); helmetMask.SetTransformActive(i, true); } // Включаем обе руки.
            AssetDatabase.CreateAsset(helmetMask, HelmetMaskPath); // Сохраняем маску.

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
            AnimatorState equipReach = equipSm.AddState("EquipReachBack", new Vector3(0f, 120f, 0f)); equipReach.motion = reachClip; equipReach.writeDefaultValues = false; // Пустая рука тянется за спину.
            AnimatorState equipPut = equipSm.AddState("EquipPutToBack", new Vector3(0f, 240f, 0f)); equipPut.motion = putClip; equipPut.writeDefaultValues = false; // Рука с предметом уходит за спину.
            AnimatorState equipBring = equipSm.AddState("EquipBringForward", new Vector3(300f, 320f, 0f)); equipBring.motion = bringClip; equipBring.writeDefaultValues = false; // Вынос предмета в рабочую стойку.
            AnimatorState equipHold = equipSm.AddState("EquipHold", new Vector3(600f, 120f, 0f)); equipHold.motion = holdClip; equipHold.writeDefaultValues = false; // Удержание предмета в правой нижней части обзора.
            AnimatorState equipReturn = equipSm.AddState("EquipReturn", new Vector3(300f, 460f, 0f)); equipReturn.motion = returnClip; equipReturn.writeDefaultValues = false; // Возврат пустой руки в Idle.
            equipSm.defaultState = equipIdle; // По умолчанию слой не вмешивается в базовую анимацию.
            // --- v0.36: слой HelmetHands (индекс 2, Override) с Avatar Mask обеих рук ---
            AnimatorControllerLayer helmetLayer = new AnimatorControllerLayer { name = HelmetLayerName, defaultWeight = 1f, blendingMode = AnimatorLayerBlendingMode.Override, avatarMask = helmetMask }; // Слой двух рук (перекрывает слои 0–1, пока активен).
            helmetLayer.stateMachine = new AnimatorStateMachine { name = HelmetLayerName, hideFlags = HideFlags.HideInHierarchy }; // Машина состояний слоя.
            AssetDatabase.AddObjectToAsset(helmetLayer.stateMachine, controller); // Саб-ассет контроллера.
            AnimatorControllerLayer[] layers = controller.layers; controller.layers = new[] { layers[0], layers[1], helmetLayer }; // Три слоя: 0 Locomotion, 1 RightArmEquip, 2 HelmetHands.
            AnimatorStateMachine helmetSm = controller.layers[2].stateMachine; // Машина слоя шлема.
            AnimatorState helmetIdle = helmetSm.AddState("HelmetIdle", new Vector3(300f, 0f, 0f)); helmetIdle.motion = null; helmetIdle.writeDefaultValues = false; // Покой: слой выключен по весу.
            AnimatorState helmetRemove = helmetSm.AddState("HelmetRemove", new Vector3(0f, 120f, 0f)); helmetRemove.motion = helmetRemoveClip; helmetRemove.writeDefaultValues = false; // Снятие шлема двумя руками (локальный игрок, 1-е лицо).
            AnimatorState helmetWear = helmetSm.AddState("HelmetWear", new Vector3(600f, 120f, 0f)); helmetWear.motion = helmetWearClip; helmetWear.writeDefaultValues = false; // Надевание шлема двумя руками (локальный игрок, 1-е лицо).
            AnimatorState helmetRemoveTp = helmetSm.AddState("HelmetRemoveTP", new Vector3(0f, 260f, 0f)); helmetRemoveTp.motion = helmetRemoveTpClip; helmetRemoveTp.writeDefaultValues = false; // Снятие шлема у удалённого игрока (3-е лицо).
            AnimatorState helmetWearTp = helmetSm.AddState("HelmetWearTP", new Vector3(600f, 260f, 0f)); helmetWearTp.motion = helmetWearTpClip; helmetWearTp.writeDefaultValues = false; // Надевание шлема у удалённого игрока (3-е лицо).
            helmetSm.defaultState = helmetIdle; // По умолчанию слой не вмешивается.
            EditorUtility.SetDirty(mask); EditorUtility.SetDirty(helmetMask); EditorUtility.SetDirty(controller); // Сохраняем контроллер.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("[LunarVan] Animator assets ready: " + ControllerPath + " (v0.95 strict states Idle/Walk/Run/Jump/Land/Seated; Blender Bezier clips; layer 1 RightArmEquip; layer 2 HelmetHands; params VelocityX/VelocityZ/Speed/IsSeated/Sprint/IsGrounded/Jump/Land/EquipDraw/EquipPutAway)"); // Лог.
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

        // ================= v0.35: позы правой руки для доставания предмета из-за спины =================
        const float ShoulderX = 0.35f, ShoulderY = 1.45f; // Плечевой пивот ArmR в локальных координатах CharacterBody.
        const float UpperArmLength = 0.34f; // Длина плеча (ArmR → ArmRElbow).
        static readonly Vector3 ForearmLocal = new Vector3(0f, -0.38f, 0.07f); // Кисть HandSocket в локальных осях локтя (как в PlayerBody).
        static readonly Vector3 HoldHandTarget = new Vector3(0.30f, 1.385f, 0.70f); // v1.02: рабочая стойка — правая рука в правом нижнем углу кадра (от глаз: x≈+0.30, y≈−0.22..−0.28), инструмент не перекрывает прицел.
        static readonly Vector3 HoldItemDirection = new Vector3(-0.07f, 0.20f, 0.98f); // Предмет направлен вперёд/чуть вверх.
        static readonly Vector3 BackHandTarget = new Vector3(0.30f, 1.60f, -0.28f); // Кисть за правым плечом у рюкзака (фаза смены предмета).
        static readonly Vector3 BackItemDirection = new Vector3(0.20f, 0.30f, -0.93f); // Предмет убран за спину.

        static Dictionary<string, Quaternion> MakeArmPose(Quaternion armR, Quaternion elbow, Quaternion socket)
        {
            Dictionary<string, Quaternion> p = new Dictionary<string, Quaternion>(); // Поза слоя руки.
            p["ArmR"] = armR.normalized; p["ArmR/ArmRElbow"] = elbow.normalized; p["ArmR/ArmRElbow/HandSocket"] = socket.normalized; // Три кости маски (полные пути от CharacterBody).
            return p; // Готово.
        }

        // Поза покоя (совпадает с базовой стойкой PlayerBody / Idle).
        static Dictionary<string, Quaternion> RestArmPose() => MakeArmPose(Quaternion.Euler(0f, 0f, 6f), Quaternion.identity, Quaternion.Euler(-12f, -8f, 0f));

        // Двухзвенная IK: подбирает повороты плеча/локтя/кисти так, чтобы HandSocket попал в target (в осях CharacterBody).
        static Dictionary<string, Quaternion> SolveArmPose(Vector3 target, Vector3 bendHint, Vector3 itemDir)
        {
            Vector3 shoulder = new Vector3(ShoulderX, ShoulderY, 0f); // Плечо.
            float lower = ForearmLocal.magnitude; // Длина предплечья до кисти.
            Vector3 toTarget = target - shoulder; float len = Mathf.Clamp(toTarget.magnitude, 0.04f, UpperArmLength + lower - 0.004f); // Длина до цели.
            Vector3 axis = toTarget.sqrMagnitude > 0.000001f ? toTarget.normalized : Vector3.forward; // Направление на цель.
            float along = (UpperArmLength * UpperArmLength - lower * lower + len * len) / (2f * len); // Проекция локтя на ось.
            float radius = Mathf.Sqrt(Mathf.Max(0f, UpperArmLength * UpperArmLength - along * along)); // Радиус окружности локтей.
            Vector3 hint = Vector3.ProjectOnPlane(bendHint, axis); if (hint.sqrMagnitude < 0.0001f) hint = Vector3.ProjectOnPlane(Vector3.right, axis); hint.Normalize(); // Куда выгнут локоть.
            Vector3 elbowPos = shoulder + axis * along + hint * radius; // Позиция локтя.
            Quaternion armRot = Quaternion.FromToRotation(Vector3.down, (elbowPos - shoulder).normalized); // Плечо: вниз → на локоть.
            Vector3 foreDirWorld = (target - elbowPos).normalized; // Направление предплечья на кисть.
            Vector3 foreDirLocal = Quaternion.Inverse(armRot) * foreDirWorld; // В осях плеча.
            Quaternion elbowRot = Quaternion.FromToRotation(ForearmLocal.normalized, foreDirLocal); // Локоть: кисть в цель.
            Vector3 itemDirLocal = Quaternion.Inverse(armRot * elbowRot) * itemDir.normalized; // Направление предмета в осях локтя.
            Quaternion socketRot = Quaternion.FromToRotation(Vector3.forward, itemDirLocal); // Кисть: +Z предмета → itemDir.
            return MakeArmPose(armRot, elbowRot, socketRot); // Поза.
        }

        static Dictionary<string, Quaternion> HoldArmPose() => SolveArmPose(HoldHandTarget, new Vector3(0.7f, -1f, 0.1f), HoldItemDirection); // Рабочая стойка с предметом.

        static Dictionary<string, Quaternion> BackArmPose() => SolveArmPose(BackHandTarget, new Vector3(1f, 0.5f, -0.2f), BackItemDirection); // Кисть за спиной у рюкзака.

        // ================= v0.36: двухручная анимация шлема =================
        // Локальный игрок (1-е лицо, тело на 0.40 м позади камеры): кисти поднимаются в кадр к визору.
        static readonly Vector3 HelmetFPHeadTargetL = new Vector3(-0.24f, 1.72f, 0.74f); // Левая кисть у визора в кадре 1-го лица (камера на 0.20 м позади тела, кисти на 0.47 м впереди камеры).
        static readonly Vector3 HelmetFPHeadTargetR = new Vector3(0.24f, 1.72f, 0.74f); // Правая кисть у визора в кадре 1-го лица.
        static readonly Vector3 HelmetFPHeadHintL = new Vector3(-1f, -0.6f, 0.2f); // Локоть левой руки вниз/наружу (за краем кадра).
        static readonly Vector3 HelmetFPHeadHintR = new Vector3(1f, -0.6f, 0.2f); // Локоть правой руки вниз/наружу.
        static readonly Vector3 HelmetFPUpTargetL = new Vector3(-0.24f, 1.78f, 0.74f); // Левая кисть приподнимает шлем (1-е лицо).
        static readonly Vector3 HelmetFPUpTargetR = new Vector3(0.24f, 1.78f, 0.74f); // Правая кисть приподнимает шлем (1-е лицо).
        static readonly Vector3 HelmetFPUpHintL = new Vector3(-1f, -0.4f, 0.2f); // Локоть левой руки.
        static readonly Vector3 HelmetFPUpHintR = new Vector3(1f, -0.4f, 0.2f); // Локоть правой руки.
        // Удалённые игроки (3-е лицо, полная модель): кисти у шлема на голове.
        static readonly Vector3 HelmetHeadTargetL = new Vector3(-0.17f, 1.66f, 0.20f); // Левая кисть у левой стороны шлема.
        static readonly Vector3 HelmetHeadTargetR = new Vector3(0.17f, 1.66f, 0.20f); // Правая кисть у правой стороны шлема.
        static readonly Vector3 HelmetHeadHintL = new Vector3(-1f, -0.6f, 0.2f); // Локоть левой руки вниз/наружу.
        static readonly Vector3 HelmetHeadHintR = new Vector3(1f, -0.6f, 0.2f); // Локоть правой руки вниз/наружу.
        static readonly Vector3 HelmetUpTargetL = new Vector3(-0.19f, 1.77f, 0.27f); // Левая кисть приподнимает шлем.
        static readonly Vector3 HelmetUpTargetR = new Vector3(0.19f, 1.77f, 0.27f); // Правая кисть приподнимает шлем.
        static readonly Vector3 HelmetUpHintL = new Vector3(-1f, 0f, 0.2f); // Локоть левой руки вверх/наружу.
        static readonly Vector3 HelmetUpHintR = new Vector3(1f, 0f, 0.2f); // Локоть правой руки вверх/наружу.

        // Поза покоя обеих рук (совпадает с базовой стойкой PlayerBody / Idle).
        static Dictionary<string, Quaternion> HelmetRestPose()
        {
            Dictionary<string, Quaternion> p = new Dictionary<string, Quaternion>(); // Поза.
            p["ArmL"] = Quaternion.Euler(0f, 0f, -6f).normalized; p["ArmL/ArmLElbow"] = Quaternion.identity; // Левая рука.
            p["ArmR"] = Quaternion.Euler(0f, 0f, 6f).normalized; p["ArmR/ArmRElbow"] = Quaternion.identity; // Правая рука.
            p["ArmR/ArmRElbow/HandSocket"] = Quaternion.Euler(-12f, -8f, 0f).normalized; // Кисть.
            return p; // Готово.
        }

        // Двухзвенная IK для одной руки (side = -1 левая, +1 правая) в локальных осях CharacterBody.
        static void SolveHelmetArm(int side, Vector3 target, Vector3 bendHint, out Quaternion armRot, out Quaternion elbowRot)
        {
            Vector3 shoulder = new Vector3(ShoulderX * side, ShoulderY, 0f); // Плечо.
            float lower = ForearmLocal.magnitude; // Длина предплечья до кисти.
            Vector3 toTarget = target - shoulder; float len = Mathf.Clamp(toTarget.magnitude, 0.04f, UpperArmLength + lower - 0.004f); // Длина до цели.
            Vector3 axis = toTarget.sqrMagnitude > 0.000001f ? toTarget.normalized : Vector3.forward; // Направление на цель.
            float along = (UpperArmLength * UpperArmLength - lower * lower + len * len) / (2f * len); // Проекция локтя на ось.
            float radius = Mathf.Sqrt(Mathf.Max(0f, UpperArmLength * UpperArmLength - along * along)); // Радиус окружности локтей.
            Vector3 hint = Vector3.ProjectOnPlane(bendHint, axis); if (hint.sqrMagnitude < 0.0001f) hint = Vector3.ProjectOnPlane(Vector3.right * side, axis); hint.Normalize(); // Куда выгнут локоть.
            Vector3 elbowPos = shoulder + axis * along + hint * radius; // Позиция локтя.
            armRot = Quaternion.FromToRotation(Vector3.down, (elbowPos - shoulder).normalized); // Плечо: вниз → на локоть.
            Vector3 foreDirLocal = Quaternion.Inverse(armRot) * (target - elbowPos).normalized; // Направление предплечья в осях плеча.
            elbowRot = Quaternion.FromToRotation(ForearmLocal.normalized, foreDirLocal); // Локоть: кисть в цель.
        }

        // Поза обеих рук у шлема (цели в локальных осях CharacterBody).
        static Dictionary<string, Quaternion> HelmetHandsPose(Vector3 targetL, Vector3 targetR, Vector3 hintL, Vector3 hintR)
        {
            Dictionary<string, Quaternion> p = new Dictionary<string, Quaternion>(); // Поза.
            SolveHelmetArm(-1, targetL, hintL, out Quaternion armL, out Quaternion elbowL); // Левая рука.
            SolveHelmetArm(1, targetR, hintR, out Quaternion armR, out Quaternion elbowR); // Правая рука.
            p["ArmL"] = armL.normalized; p["ArmL/ArmLElbow"] = elbowL.normalized; // Левая рука (плечо/локоть).
            p["ArmR"] = armR.normalized; p["ArmR/ArmRElbow"] = elbowR.normalized; // Правая рука (плечо/локоть).
            Vector3 itemDirLocal = Quaternion.Inverse(armR * elbowR) * Vector3.forward; Quaternion socket = Quaternion.FromToRotation(Vector3.forward, itemDirLocal); // Ориентация кисти (предмет скрыт).
            p["ArmR/ArmRElbow/HandSocket"] = socket.normalized; // Правая кисть.
            return p; // Готово.
        }

        // Создаёт клип шлема по массиву опорных поз (ключи в times).
        static AnimationClip CreateHelmetClip(string name, float[] times, Dictionary<string, Quaternion>[] poses)
        {
            string path = Dir + "/" + name + ".anim"; // Путь клипа.
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path); if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); } else clip.ClearCurves(); // Создаём/очищаем.
            clip.name = name; clip.frameRate = 60f; clip.wrapMode = WrapMode.ClampForever; // Без зацикливания.
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = false; AnimationUtility.SetAnimationClipSettings(clip, settings); // Настройки.
            string[] bones = { "ArmL", "ArmL/ArmLElbow", "ArmR", "ArmR/ArmRElbow", "ArmR/ArmRElbow/HandSocket" }; // Кости маски обеих рук.
            for (int b = 0; b < bones.Length; b++) // По костям.
            {
                Quaternion[] vals = new Quaternion[times.Length]; // Значения.
                for (int k = 0; k < times.Length; k++) vals[k] = (poses[k].TryGetValue(bones[b], out Quaternion q) ? q : Quaternion.identity).normalized; // Значение ключа.
                BuildCurves(clip, bones[b], times, vals, false); // Кривые localRotation.
            }
            EditorUtility.SetDirty(clip); // Сохраняем.
            return clip; // Готово.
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
            string[] bones = { "ArmR", "ArmR/ArmRElbow", "ArmR/ArmRElbow/HandSocket" }; // Кости маски (полные пути).
            for (int b = 0; b < bones.Length; b++) // По костям.
            {
                Quaternion[] vals = new Quaternion[times.Length]; // Значения.
                for (int k = 0; k < times.Length; k++) vals[k] = Quaternion.Slerp(from[bones[b]], to[bones[b]], blends[k]).normalized; // Плавный slerp.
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
            float[] times = { 0f, 0.2f }; string[] bones = { "ArmR", "ArmR/ArmRElbow", "ArmR/ArmRElbow/HandSocket" }; // Кости маски (полные пути).
            for (int b = 0; b < bones.Length; b++) // По костям.
            {
                Quaternion q = pose[bones[b]].normalized; BuildCurves(clip, bones[b], times, new[] { q, q }, false); // Два ключа.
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
