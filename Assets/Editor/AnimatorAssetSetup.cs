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
    public static class AnimatorAssetSetup
    {
        const string Dir = "Assets/Resources/Prototype/Anim"; // Папка анимаций в Resources.
        const string ControllerPath = Dir + "/PlayerLocomotion.controller"; // Контроллер движения.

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

            // --- Процедурные плавные клипы движения (ключи локальных поворотов рук/ног) ---
            AnimationClip idle = CreatePoseClip("Idle", true, 2.0f, 5, IdlePose); // Спокойная стойка.
            AnimationClip walkF = CreatePoseClip("WalkForward", true, 1.0f, 9, p => WalkPose(p, 1f, 1f, 0f, false)); // Ходьба вперёд.
            AnimationClip walkB = CreatePoseClip("WalkBackward", true, 1.0f, 9, p => WalkPose(p, -1f, 1f, 0f, false)); // Назад.
            AnimationClip walkL = CreatePoseClip("WalkLeft", true, 1.0f, 9, p => StrafePose(p, -1f, 1f, false)); // Стрейф влево.
            AnimationClip walkR = CreatePoseClip("WalkRight", true, 1.0f, 9, p => StrafePose(p, 1f, 1f, false)); // Стрейф вправо.
            AnimationClip runF = CreatePoseClip("RunForward", true, 0.55f, 9, p => WalkPose(p, 1f, 1.75f, 0f, true)); // Бег вперёд.
            AnimationClip runB = CreatePoseClip("RunBackward", true, 0.55f, 9, p => WalkPose(p, -1f, 1.75f, 0f, true)); // Бег назад.
            AnimationClip runL = CreatePoseClip("RunLeft", true, 0.55f, 9, p => StrafePose(p, -1f, 1.75f, true)); // Бег влево.
            AnimationClip runR = CreatePoseClip("RunRight", true, 0.55f, 9, p => StrafePose(p, 1f, 1.75f, true)); // Бег вправо.
            AnimationClip jump = CreateJumpClip(); // Отрыв/полёт.
            AnimationClip land = CreateLandClip(); // Мягкое приземление.

            // --- Контроллер ---
            if (File.Exists(ControllerPath)) AssetDatabase.DeleteAsset(ControllerPath); // Пересоздаём контроллер с чистого листа.
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath); // Новый контроллер.
            controller.AddParameter("VelocityX", AnimatorControllerParameterType.Float); // Стрейф влево/вправо.
            controller.AddParameter("VelocityZ", AnimatorControllerParameterType.Float); // Вперёд/назад.
            controller.AddParameter("Sprint", AnimatorControllerParameterType.Bool); // Бег на Shift.
            controller.AddParameter("IsGrounded", AnimatorControllerParameterType.Bool); // На земле / в полёте.
            controller.AddParameter("Jump", AnimatorControllerParameterType.Trigger); // Триггер прыжка.
            controller.AddParameter("Land", AnimatorControllerParameterType.Trigger); // Триггер приземления.

            AnimatorStateMachine sm = controller.layers[0].stateMachine; // Базовый слой.
            AnimatorState locomotion = sm.AddState("Locomotion", new Vector3(300f, 0f, 0f)); // Состояние движения с Blend Tree.
            BlendTree tree = new BlendTree { name = "LocomotionBlendTree" }; // Дерево смешивания 2D.
            AssetDatabase.AddObjectToAsset(tree, controller); // Сохраняем как саб-ассет контроллера.
            tree.blendType = BlendTreeType.SimpleDirectional2D; // Направленное 2D-смешивание по осям VelocityX/VelocityZ.
            tree.blendParameter = "VelocityX"; // Ось X (стрейфы).
            tree.blendParameterY = "VelocityZ"; // Ось Y/Z (вперёд-назад).
            tree.AddChild(idle, new Vector2(0f, 0f)); // Idle в центре.
            tree.AddChild(walkF, new Vector2(0f, 1f)); tree.AddChild(walkR, new Vector2(1f, 0f)); // Ходьба вперёд/вправо.
            tree.AddChild(walkB, new Vector2(0f, -1f)); tree.AddChild(walkL, new Vector2(-1f, 0f)); // Ходьба назад/влево.
            tree.AddChild(runF, new Vector2(0f, 2f)); tree.AddChild(runR, new Vector2(2f, 0f)); // Бег вперёд/вправо.
            tree.AddChild(runB, new Vector2(0f, -2f)); tree.AddChild(runL, new Vector2(-2f, 0f)); // Бег назад/влево.
            locomotion.motion = tree; // Назначаем Blend Tree состоянию Locomotion.

            AnimatorState jumpState = sm.AddState("Jump", new Vector3(560f, -80f, 0f)); jumpState.motion = jump; // Состояние прыжка/полёта.
            AnimatorState landState = sm.AddState("Land", new Vector3(800f, 80f, 0f)); landState.motion = land; // Состояние приземления.
            sm.defaultState = locomotion; // По умолчанию — движение/Idle.

            // Переходы: Locomotion → Jump (триггер Jump), Jump → Land (IsGrounded == true), Land → Locomotion (по времени), Land → Jump (повторный прыжок).
            AnimatorStateTransition toJump = locomotion.AddTransition(jumpState); toJump.hasExitTime = false; toJump.duration = 0.06f; toJump.AddCondition(AnimatorConditionMode.If, 0f, "Jump"); // Прыжок.
            AnimatorStateTransition jumpToLand = jumpState.AddTransition(landState); jumpToLand.hasExitTime = false; jumpToLand.duration = 0.08f; jumpToLand.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded"); // Коснулись земли.
            AnimatorStateTransition landToLoco = landState.AddTransition(locomotion); landToLoco.hasExitTime = true; landToLoco.exitTime = 0.72f; landToLoco.duration = 0.12f; // Мягкий возврат к движению.
            AnimatorStateTransition landToJump = landState.AddTransition(jumpState); landToJump.hasExitTime = false; landToJump.duration = 0.06f; landToJump.AddCondition(AnimatorConditionMode.If, 0f, "Jump"); // Прыжок сразу после приземления.

            EditorUtility.SetDirty(controller); // Сохраняем контроллер.
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("[LunarVan] Animator assets ready: " + ControllerPath + " (BlendTree VelocityX/VelocityZ: Idle, Walk/Run Fwd/Back/Left/Right, Jump, Land; 6 params)"); // Лог.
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
