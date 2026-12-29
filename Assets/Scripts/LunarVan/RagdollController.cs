using System.Collections.Generic; // List.
using UnityEngine; // Unity API: Rigidbody, ConfigurableJoint, CapsuleCollider.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Причина перехода в ragdoll (v1.46).</summary>
    public enum RagdollTrigger
    {
        None = 0, // Не активен.
        Fall = 1, // Несмертельный урон от падения с высоты.
        ItemHit = 2, // Попадание тяжёлого/брошенного предмета.
        Death = 3 // v1.52: окончательная гибель (Health <= 0) — тело тоже падает тряпичной куклой.
    }

    /// <summary>
    /// v1.46: комедийная система Ragdoll («тряпичная кукла / падение сосиской») на 11 основных костях персонажа:
    /// Hips (таз), Chest (грудь/Spine), Head (голова), UpperArm/Forearm L/R (плечи/предплечья), Thigh/Shin L/R (бёдра/голени).
    /// Физический скелет — отдельные прокси-кости (Rigidbody + CapsuleCollider/SphereCollider + ConfigurableJoint) на слое Player;
    /// визуальные пивоты PlayerBody (Torso/HeadRoot/Arm*/Leg* и скафандр SuitBody) следуют за ними в LateUpdate.
    /// В обычном состоянии все Rigidbody kinematic, коллайдеры выключены; при Enter() физика включается, а в таз/грудь прикладывается импульс.
    /// </summary>
    public class RagdollController : MonoBehaviour
    {
        public const int BoneCount = 11; // Ровно 11 основных костей (без пальцев).
        public const float MinRagdollSeconds = 2.0f; // Минимум 2.0 с до возможности встать по Пробелу.
        public const float HitRagdollSpeedThreshold = 5.0f; // Порог скорости физического объекта (м/с) для сбивания с ног.
        public const float HitRagdollMinMass = 0.8f; // Минимальная масса «тяжёлого» предмета (кг).
        public const float HitHazardRadius = 0.65f; // Радиус попадания предмета в корпус игрока (м).
        public const float SettleLinearSpeed = 0.12f; // v1.52: порог линейной скорости костей «тело остановилось», м/с.
        public const float SettleAngularSpeed = 0.35f; // v1.52: порог угловой скорости костей «тело остановилось», рад/с.
        public const float SettleHoldSeconds = 0.35f; // v1.52: сколько секунд тело должно оставаться неподвижным, чтобы считаться остановившимся.

        // Индексы 11 костей физического скелета.
        public enum BoneId { Hips = 0, Chest = 1, Head = 2, UpperArmL = 3, UpperArmR = 4, ForearmL = 5, ForearmR = 6, ThighL = 7, ThighR = 8, ShinL = 9, ShinR = 10 }

        class Bone
        {
            public BoneId Id; // Идентификатор.
            public Transform T; // Прокси-трансформ (Rigidbody + Collider + Joint).
            public Rigidbody Rb; // Физика.
            public Collider Col; // Коллайдер (выключен в стойке).
            public ConfigurableJoint Joint; // Сустав к родительской кости (у Hips — null).
        }

        class VisualLink
        {
            public Transform Visual; // Визуальный пивот PlayerBody.
            public Transform Proxy; // Прокси-кость, за которой он следует.
            public Vector3 LocalPos; public Quaternion LocalRot; public Vector3 LocalScale; // Исходная локальная поза (для возврата).
            public Vector3 RelPos; public Quaternion RelRot; // Поза относительно прокси на момент старта ragdoll.
        }

        PlayerBody _body; // Тело-владелец.
        PlayerRig _owner; // Локальный игрок (null у удалённых тел).
        Transform _rigRoot; // Контейнер прокси-костей (дочерний корню тела).
        readonly Bone[] _bones = new Bone[BoneCount]; // 11 костей.
        readonly List<VisualLink> _visuals = new List<VisualLink>(11); // Связи визуал → прокси.
        Rigidbody[] _boneRigidbodies; Collider[] _boneColliders; // Кэш для тестов/быстрого доступа.
        readonly Collider[] _hazardBuffer = new Collider[8]; // Буфер OverlapSphereNonAlloc.
        float _nextHazardScan; // Троттлинг сканирования летящих предметов.
        bool _skeletonBuilt; // Скелет создан.
        bool _bound; // Bind выполнен.

        public bool IsRagdoll { get; private set; } // Активен ли режим тряпичной куклы.
        public float RagdollElapsed { get; private set; } // Сколько секунд длится текущее падение.
        public RagdollTrigger LastTrigger { get; set; } // Причина текущего/последнего падения.
        public bool CanStandUp => IsRagdoll && RagdollElapsed >= MinRagdollSeconds; // Прошло ли минимум 2.0 с.
        public bool BodySettled => IsRagdoll && _settledTime >= SettleHoldSeconds; // v1.52: тело полностью остановилось (все кости замерли).
        public float SettledTime => _settledTime; // v1.52: сколько секунд тело неподвижно подряд.
        public int BoneCountActual => _bones[0] != null ? BoneCount : 0; // Сколько костей реально создано.
        float _settledTime; // v1.52: накопленное время неподвижности всех костей.
        public Rigidbody[] BoneRigidbodies => _boneRigidbodies; // Все 11 Rigidbody (для тестов/отладки).
        public Collider[] BoneColliders => _boneColliders; // Все 11 коллайдеров (для тестов/отладки).
        public Rigidbody HipsBody => _bones[(int)BoneId.Hips] != null ? _bones[(int)BoneId.Hips].Rb : null; // Таз.
        public Rigidbody ChestBody => _bones[(int)BoneId.Chest] != null ? _bones[(int)BoneId.Chest].Rb : null; // Грудь.
        public Transform HipsTransform => _bones[(int)BoneId.Hips] != null ? _bones[(int)BoneId.Hips].T : null; // Кость таза (позиция для подъёма).
        public Vector3 HipsPosition => HipsTransform != null ? HipsTransform.position : transform.position; // Мировая позиция таза.
        public Vector3 CenterPosition => _bones[(int)BoneId.Hips] != null && _bones[(int)BoneId.Chest] != null ? (_bones[(int)BoneId.Hips].T.position + _bones[(int)BoneId.Chest].T.position) * 0.5f : transform.position; // Центр тела для камеры.
        public PlayerBody Body => _body; // Владелец.

        // Привязка к телу (вызывается PlayerBody.BindRagdoll). В Play Mode сразу строит kinematic-скелет с выключенными коллайдерами.
        public void Bind(PlayerBody body)
        {
            if (body == null) return; // Нет тела.
            _body = body; _owner = GetComponentInParent<PlayerRig>(); // Владелец-игрок (только у локального тела).
            _bound = true; // Привязано.
            if (Application.isPlaying) EnsureSkeleton(); // Создаём 11 костей.
        }

        void Awake()
        {
            if (Application.isPlaying && _bound) EnsureSkeleton(); // Страховка, если Bind уже был вызван.
        }

        // Создаёт 11 прокси-костей с Rigidbody, коллайдерами и ConfigurableJoint в текущей позе (kinematic, коллайдеры выключены).
        void EnsureSkeleton()
        {
            if (_skeletonBuilt || !Application.isPlaying) return; // Один раз и только в Play Mode (в Edit Mode/prefab не сохраняем).
            if (_body == null) _body = GetComponent<PlayerBody>(); if (_body == null) return; // Нет тела.
            if (_owner == null) _owner = GetComponentInParent<PlayerRig>(); // Локальный игрок (если есть).
            Transform oldRoot = transform.Find("RagdollPhysics"); if (oldRoot != null) Destroy(oldRoot.gameObject); // Убираем возможный старый контейнер.
            GameObject rootGo = new GameObject("RagdollPhysics"); rootGo.transform.SetParent(transform, false); _rigRoot = rootGo.transform; // Контейнер костей.
            _rigRoot.localPosition = Vector3.zero; _rigRoot.localRotation = Quaternion.identity; _rigRoot.localScale = Vector3.one; // Без смещения/масштаба.
            Rigidbody hips = CreateBone(BoneId.Hips, null, 9f, 0.18f, 0.36f, new Vector3(0f, 0f, 0f), false); // Таз.
            CreateBone(BoneId.Chest, hips, 14f, 0.22f, 0.62f, new Vector3(0f, 0.06f, 0f), false); // Грудь/Spine.
            CreateBone(BoneId.Head, _bones[(int)BoneId.Chest].Rb, 4.5f, 0.17f, 0.34f, new Vector3(0f, 0.14f, 0f), true); // Голова (шар).
            CreateBone(BoneId.UpperArmL, _bones[(int)BoneId.Chest].Rb, 2.2f, 0.08f, 0.36f, new Vector3(0f, -0.17f, 0f), false); // Левое плечо.
            CreateBone(BoneId.UpperArmR, _bones[(int)BoneId.Chest].Rb, 2.2f, 0.08f, 0.36f, new Vector3(0f, -0.17f, 0f), false); // Правое плечо.
            CreateBone(BoneId.ForearmL, _bones[(int)BoneId.UpperArmL].Rb, 1.5f, 0.075f, 0.44f, new Vector3(0f, -0.20f, 0f), false); // Левое предплечье.
            CreateBone(BoneId.ForearmR, _bones[(int)BoneId.UpperArmR].Rb, 1.5f, 0.075f, 0.44f, new Vector3(0f, -0.20f, 0f), false); // Правое предплечье.
            CreateBone(BoneId.ThighL, hips, 4.5f, 0.095f, 0.47f, new Vector3(0f, -0.225f, 0f), false); // Левое бедро.
            CreateBone(BoneId.ThighR, hips, 4.5f, 0.095f, 0.47f, new Vector3(0f, -0.225f, 0f), false); // Правое бедро.
            CreateBone(BoneId.ShinL, _bones[(int)BoneId.ThighL].Rb, 3f, 0.085f, 0.52f, new Vector3(0f, -0.25f, 0f), false); // Левая голень.
            CreateBone(BoneId.ShinR, _bones[(int)BoneId.ThighR].Rb, 3f, 0.085f, 0.52f, new Vector3(0f, -0.25f, 0f), false); // Правая голень.
            _boneRigidbodies = new Rigidbody[BoneCount]; _boneColliders = new Collider[BoneCount]; // Кэш.
            for (int i = 0; i < BoneCount; i++) { _boneRigidbodies[i] = _bones[i].Rb; _boneColliders[i] = _bones[i].Col; } // Заполняем.
            PlaceBonesFromPose(); // Ставим прокси по текущей стойке.
            ConfigureJoints(); // Настраиваем суставы/лимиты.
            SetPhysicsActive(false); // В стойке: kinematic + коллайдеры выключены.
            _skeletonBuilt = true; // Готово.
        }

        // Создаёт одну прокси-кость: Rigidbody + CapsuleCollider (или SphereCollider для головы) + ConfigurableJoint.
        Rigidbody CreateBone(BoneId id, Rigidbody parent, float mass, float radius, float height, Vector3 center, bool sphere)
        {
            GameObject go = new GameObject("Rag_" + id); go.transform.SetParent(_rigRoot, false); go.layer = Layers.Player; // Слой персонажа.
            Rigidbody rb = go.AddComponent<Rigidbody>(); // Физика.
            rb.mass = mass; rb.useGravity = true; rb.isKinematic = true; rb.detectCollisions = false; // В стойке выключено.
            rb.linearDamping = 0.25f; rb.angularDamping = 1.4f; rb.maxAngularVelocity = 18f; rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; // Устойчивая «мягкая» физика.
            Collider col; // Коллайдер кости.
            if (sphere) // Голова/шлем — сфера.
            {
                SphereCollider sc = go.AddComponent<SphereCollider>(); sc.radius = radius; sc.center = center; col = sc;
            }
            else // Конечности/торс — капсула вдоль локальной оси Y.
            {
                CapsuleCollider cc = go.AddComponent<CapsuleCollider>(); cc.direction = 1; cc.radius = radius; cc.height = height; cc.center = center; col = cc;
            }
            col.enabled = false; col.isTrigger = false; // В стойке коллайдер выключен.
            Bone b = new Bone { Id = id, T = go.transform, Rb = rb, Col = col }; // Запись кости.
            if (parent != null) // Сустав к родителю (у таза сустава нет — он корень ragdoll).
            {
                ConfigurableJoint j = go.AddComponent<ConfigurableJoint>(); j.connectedBody = parent; j.autoConfigureConnectedAnchor = false; j.anchor = Vector3.zero; j.enableCollision = false; j.enablePreprocessing = false; // Сустав.
                j.projectionMode = JointProjectionMode.PositionAndRotation; j.projectionDistance = 0.02f; j.projectionAngle = 6f; j.breakForce = Mathf.Infinity; j.breakTorque = Mathf.Infinity; // Не разваливается.
                b.Joint = j; // Запоминаем.
            }
            _bones[(int)id] = b; // В массив.
            return rb; // Готово.
        }

        // Лимиты углов сустава (градусы вокруг локальных осей дочерней кости): X — основной сгиб, Y/Z — скрутка/разведение.
        static void SetJointLimits(ConfigurableJoint j, float xLow, float xHigh, float yLow, float yHigh, float zLow, float zHigh)
        {
            if (j == null) return; // Нет сустава.
            j.xMotion = ConfigurableJointMotion.Locked; j.yMotion = ConfigurableJointMotion.Locked; j.zMotion = ConfigurableJointMotion.Locked; // Поступательное движение заблокировано (только вращение).
            j.angularXMotion = ConfigurableJointMotion.Limited; j.angularYMotion = ConfigurableJointMotion.Limited; j.angularZMotion = ConfigurableJointMotion.Limited; // Вращение в анатомических пределах.
            j.lowAngularXLimit = new SoftJointLimit { limit = xLow }; j.highAngularXLimit = new SoftJointLimit { limit = xHigh }; j.angularYLimit = new SoftJointLimit { limit = Mathf.Max(Mathf.Abs(yLow), Mathf.Abs(yHigh)) }; j.angularZLimit = new SoftJointLimit { limit = Mathf.Max(Mathf.Abs(zLow), Mathf.Abs(zHigh)) }; // Пределы.
            j.rotationDriveMode = RotationDriveMode.Slerp; // Режим привода (без пружин — тело обмякает).
            j.slerpDrive = new JointDrive { positionSpring = 0f, positionDamper = 1.5f, maximumForce = 40f }; // Лёгкое демпфирование, чтобы конечности не крутились волчком.
        }

        // Настраивает суставы под текущие пропорции/позу (вызывается перед каждым запуском ragdoll).
        void ConfigureJoints()
        {
            for (int i = 0; i < BoneCount; i++) // По всем костям.
            {
                Bone b = _bones[i]; if (b == null || b.Joint == null) continue; // Без сустава (таз) пропускаем.
                ConfigurableJoint j = b.Joint; // Сустав.
                BoneId parent = ParentOf(b.Id); Transform pt = _bones[(int)parent] != null ? _bones[(int)parent].T : transform; // Родительская кость.
                j.connectedBody = _bones[(int)parent] != null ? _bones[(int)parent].Rb : null; // Тело-родитель.
                j.anchor = Vector3.zero; j.connectedAnchor = pt != null ? pt.InverseTransformPoint(b.T.position) : Vector3.zero; // Точка соединения = текущая позиция дочерней кости (anchor = 0).
            }
            if (_bones[(int)BoneId.Chest] != null && _bones[(int)BoneId.Chest].Joint != null) SetJointLimits(_bones[(int)BoneId.Chest].Joint, -28f, 28f, -25f, 25f, -22f, 22f); // Грудь/Spine.
            if (_bones[(int)BoneId.Head] != null && _bones[(int)BoneId.Head].Joint != null) SetJointLimits(_bones[(int)BoneId.Head].Joint, -40f, 40f, -35f, 35f, -25f, 25f); // Голова.
            SetArmLimits(BoneId.UpperArmL); SetArmLimits(BoneId.UpperArmR); // Плечи.
            SetLimbLimits(BoneId.ForearmL, 85f, 12f, 18f); SetLimbLimits(BoneId.ForearmR, 85f, 12f, 18f); // Локти.
            SetLimbLimits(BoneId.ThighL, 65f, 35f, 50f); SetLimbLimits(BoneId.ThighR, 65f, 35f, 50f); // Бёдра.
            SetLimbLimits(BoneId.ShinL, 80f, 8f, 12f); SetLimbLimits(BoneId.ShinR, 80f, 8f, 12f); // Колени.
        }
        void SetArmLimits(BoneId id)
        {
            Bone b = _bones[(int)id]; if (b != null && b.Joint != null) SetJointLimits(b.Joint, -75f, 75f, -45f, 45f, -80f, 80f); // Плечевой сустав.
        }
        void SetLimbLimits(BoneId id, float x, float y, float z)
        {
            Bone b = _bones[(int)id]; if (b != null && b.Joint != null) SetJointLimits(b.Joint, -x, x, -y, y, -z, z); // Локоть/бедро/колено.
        }
        static BoneId ParentOf(BoneId id)
        {
            switch (id)
            {
                case BoneId.Chest: return BoneId.Hips; case BoneId.Head: return BoneId.Chest; case BoneId.UpperArmL: return BoneId.Chest; case BoneId.UpperArmR: return BoneId.Chest;
                case BoneId.ForearmL: return BoneId.UpperArmL; case BoneId.ForearmR: return BoneId.UpperArmR; case BoneId.ThighL: return BoneId.Hips; case BoneId.ThighR: return BoneId.Hips;
                case BoneId.ShinL: return BoneId.ThighL; case BoneId.ShinR: return BoneId.ThighR; default: return BoneId.Hips;
            }
        }

        // Ставит прокси-кости по текущей позе визуальных пивотов PlayerBody (вызывается в Bind и перед каждым ragdoll).
        void PlaceBonesFromPose()
        {
            if (_body == null || _bones[(int)BoneId.Hips] == null) return; // Скелет ещё не создан.
            Transform torso = _body.RagdollTorso, head = _body.RagdollHead, armL = _body.RagdollArmL, elbowL = _body.RagdollElbowL, armR = _body.RagdollArmR, elbowR = _body.RagdollElbowR; // Пивоты.
            Transform legL = _body.RagdollLegL, kneeL = _body.RagdollKneeL, legR = _body.RagdollLegR, kneeR = _body.RagdollKneeR; // Ноги.
            if (torso == null || head == null || armL == null || elbowL == null || armR == null || elbowR == null || legL == null || kneeL == null || legR == null || kneeR == null) return; // Модель не готова.
            Transform bt = _body.transform; // Корень тела.
            Vector3 hipsPos = Vector3.Lerp((legL.position + legR.position) * 0.5f, torso.position, 0.2f); // Центр таза между бёдрами и торсом.
            Quaternion bodyRot = bt.rotation; // Ориентация тела (вверх = нормаль планеты).
            SetBonePose(BoneId.Hips, hipsPos, bodyRot); // Таз.
            SetBonePose(BoneId.Chest, torso.position, torso.rotation); // Грудь.
            SetBonePose(BoneId.Head, head.position, head.rotation); // Голова.
            SetBonePose(BoneId.UpperArmL, armL.position, armL.rotation); SetBonePose(BoneId.UpperArmR, armR.position, armR.rotation); // Плечи.
            SetBonePose(BoneId.ForearmL, elbowL.position, elbowL.rotation); SetBonePose(BoneId.ForearmR, elbowR.position, elbowR.rotation); // Предплечья.
            SetBonePose(BoneId.ThighL, legL.position, legL.rotation); SetBonePose(BoneId.ThighR, legR.position, legR.rotation); // Бёдра.
            SetBonePose(BoneId.ShinL, kneeL.position, kneeL.rotation); SetBonePose(BoneId.ShinR, kneeR.position, kneeR.rotation); // Голени.
        }
        void SetBonePose(BoneId id, Vector3 pos, Quaternion rot)
        {
            Bone b = _bones[(int)id]; if (b == null) return; b.T.position = pos; b.T.rotation = rot; // Мировая поза (родитель — неподвижный корень тела).
        }

        // Фиксирует текущие локальные позы визуальных пивотов и строит связи «визуал → прокси» для текущего ragdoll.
        void CaptureVisualPoses()
        {
            _visuals.Clear(); // Заново.
            if (_body == null) return; // Нет тела.
            AddVisual(_body.RagdollTorso, BoneId.Chest); AddVisual(_body.RagdollHead, BoneId.Head); // Торс и голова.
            AddVisual(_body.RagdollArmL, BoneId.UpperArmL); AddVisual(_body.RagdollElbowL, BoneId.ForearmL); // Левая рука.
            AddVisual(_body.RagdollArmR, BoneId.UpperArmR); AddVisual(_body.RagdollElbowR, BoneId.ForearmR); // Правая рука.
            AddVisual(_body.RagdollLegL, BoneId.ThighL); AddVisual(_body.RagdollKneeL, BoneId.ShinL); // Левая нога.
            AddVisual(_body.RagdollLegR, BoneId.ThighR); AddVisual(_body.RagdollKneeR, BoneId.ShinR); // Правая нога.
            AddVisual(_body.RagdollBackpack, BoneId.Chest); // Рюкзак (на корне тела) следует за грудью.
        }
        void AddVisual(Transform visual, BoneId proxyId)
        {
            if (visual == null) return; Bone b = _bones[(int)proxyId]; if (b == null) return; // Нет визуала/кости.
            VisualLink link = new VisualLink { Visual = visual, Proxy = b.T, LocalPos = visual.localPosition, LocalRot = visual.localRotation, LocalScale = visual.localScale }; // Запоминаем исходную локальную позу.
            link.RelPos = b.T.InverseTransformPoint(visual.position); link.RelRot = Quaternion.Inverse(b.T.rotation) * visual.rotation; // Поза относительно прокси.
            _visuals.Add(link); // В список.
        }

        // Включает/выключает физику костей (в стойке — kinematic + коллайдеры выключены).
        void SetPhysicsActive(bool active)
        {
            for (int i = 0; i < BoneCount; i++) // По всем костям.
            {
                Bone b = _bones[i]; if (b == null) continue; // Пропуск.
                if (!active) // Выключаем физику (возврат в стойку).
                {
                    b.Col.enabled = false; // Коллайдер выключен.
                    b.Rb.linearVelocity = Vector3.zero; b.Rb.angularVelocity = Vector3.zero; // Гасим скорости.
                    b.Rb.isKinematic = true; b.Rb.detectCollisions = false; // Kinematic, без обнаружения коллизий.
                }
                else // Включаем физику (ragdoll).
                {
                    b.Rb.isKinematic = false; b.Rb.detectCollisions = true; b.Rb.useGravity = true; // Динамика + гравитация.
                    b.Rb.linearVelocity = Vector3.zero; b.Rb.angularVelocity = Vector3.zero; // Чистый старт.
                    b.Col.enabled = true; // Коллайдер включён.
                }
            }
        }

        // Запуск ragdoll: импульс прикладывается к груди и тазу (и лёгкий момент — комично раскидывает конечности).
        public void Enter(Vector3 impulse)
        {
            if (!Application.isPlaying) return; // Только Play Mode.
            EnsureSkeleton(); if (!_skeletonBuilt || IsRagdoll) return; // Уже в ragdoll/нет скелета.
            LastTrigger = RagdollTrigger.None; // Причину выставит владелец.
            for (int i = 0; i < _bones.Length; i++) if (_bones[i] != null) { _bones[i].Col.enabled = false; _bones[i].Rb.isKinematic = true; } // Сначала прячем физику.
            PlaceBonesFromPose(); // Ставим прокси ровно по текущей стойке (до захвата относительных поз визуала).
            CaptureVisualPoses(); // Запоминаем позу для возврата и синхронизации визуала (RelPos считается от актуальных прокси).
            ConfigureJoints(); // Пересчитываем суставы.
            Physics.SyncTransforms(); // Синхронизируем физику с новой позой.
            SetPhysicsActive(true); // Включаем Rigidbody/коллайдеры/суставы.
            RagdollElapsed = 0f; IsRagdoll = true; _settledTime = 0f; // Флаг, таймер 2.0 с и счётчик остановки (v1.52).
            if (_body != null) _body.SetRagdollActive(true); // Animator выключен, LateUpdate тела не трогает пивоты.
            // Импульс: в грудь (основной) и таз (чуть слабее), направление — от падения/прилетевшего предмета.
            Vector3 up = _body != null ? _body.transform.up : Vector3.up; // Верх тела.
            Vector3 imp = impulse.sqrMagnitude > 0.01f ? impulse : -up * 4f; // Импульс по умолчанию — вниз.
            if (_bones[(int)BoneId.Chest] != null) // Грудь.
            {
                Rigidbody rb = _bones[(int)BoneId.Chest].Rb; rb.AddForce(imp * 6.5f, ForceMode.Impulse); // Основной импульс.
                rb.AddTorque(Vector3.Cross(up, imp) * 1.4f + new Vector3(0.8f, 0.35f, -0.6f), ForceMode.Impulse); // Комичный доворот корпуса.
            }
            if (_bones[(int)BoneId.Hips] != null) // Таз.
            {
                Rigidbody rb = _bones[(int)BoneId.Hips].Rb; rb.AddForce(imp * 3.0f + up * 1.2f, ForceMode.Impulse); // Подбрасывает таз.
                rb.AddTorque(Vector3.Cross(up, imp) * -0.5f + new Vector3(-0.4f, 0.2f, 0.5f), ForceMode.Impulse); // Лёгкое вращение.
            }
            if (_bones[(int)BoneId.Head] != null) _bones[(int)BoneId.Head].Rb.AddTorque(new Vector3(-0.5f, 0.6f, 0.9f), ForceMode.Impulse); // Голова болтается.
            if (_bones[(int)BoneId.UpperArmL] != null) _bones[(int)BoneId.UpperArmL].Rb.AddForce(up * 0.6f + Vector3.right * 0.5f, ForceMode.Impulse); // Руки разлетаются.
            if (_bones[(int)BoneId.UpperArmR] != null) _bones[(int)BoneId.UpperArmR].Rb.AddForce(up * 0.6f - Vector3.right * 0.5f, ForceMode.Impulse);
            if (_bones[(int)BoneId.ThighL] != null) _bones[(int)BoneId.ThighL].Rb.AddForce(up * 0.8f + Vector3.forward * 0.6f, ForceMode.Impulse); // Ноги подлетают.
            if (_bones[(int)BoneId.ThighR] != null) _bones[(int)BoneId.ThighR].Rb.AddForce(up * 0.8f - Vector3.forward * 0.4f, ForceMode.Impulse);
        }

        // v1.56: нажатие Пробела для подъёма из ragdoll. RagdollController перехватывает Space СТРОГО только когда
        // IsRagdoll == true && !IsDead && !IsDriving; если персонаж не лежит в ragdoll (или мёртв/за рулём) — клавиша не читается
        // и не блокируется (за рулём тот же Space удерживается как рабочий тормоз броневика в VanRig).
        public bool StandUpSpacePressed()
        {
            if (!IsRagdoll) return false; // Не в ragdoll — Space не перехватываем.
            if (_owner == null) return false; // Удалённое тело/нет владельца-игрока.
            if (_owner.IsDead) return false; // Мёртвому подъём отключён.
            if (_owner.IsDriving) return false; // За рулём Space — рабочий тормоз, не подъём из ragdoll.
            return GameSettings.SpacePressed(); // KeyDown (wasPressedThisFrame) строго в кадре нажатия.
        }

        // Продвигает таймер ragdoll (локальный игрок вызывает из PlayerRig.UpdateRagdoll, удалённый — из своего Update).
        // v1.52: заодно накапливает время полной неподвижности всех костей (BodySettled) для смерти/экрана поражения.
        public void TickTimer(float dt)
        {
            if (!IsRagdoll || dt <= 0f) return; // Не активен/нет шага.
            RagdollElapsed += dt; // Общий таймер минимума 2.0 с.
            bool calm = true; // Все кости замерли?
            for (int i = 0; i < BoneCount; i++)
            {
                Bone b = _bones[i]; if (b == null || b.Rb == null) continue; // Пропуск.
                if (b.Rb.IsSleeping()) continue; // Спящее тело точно неподвижно.
                if (b.Rb.linearVelocity.sqrMagnitude > SettleLinearSpeed * SettleLinearSpeed || b.Rb.angularVelocity.sqrMagnitude > SettleAngularSpeed * SettleAngularSpeed) { calm = false; break; } // Ещё катится/машет конечностями.
            }
            _settledTime = calm ? _settledTime + dt : 0f; // Непрерывное окно неподвижности (v1.52).
        }

        // Завершение ragdoll: физика выключается, визуальные пивоты возвращаются в исходную локальную позу, Animator плавно уходит в Idle.
        public void Exit()
        {
            if (!IsRagdoll) return; // Не активен.
            IsRagdoll = false; RagdollElapsed = 0f; _settledTime = 0f; // Сброс.
            SetPhysicsActive(false); // Kinematic, коллайдеры/суставы выключены.
            for (int i = 0; i < _visuals.Count; i++) // Возвращаем локальные позы пивотов.
            {
                VisualLink v = _visuals[i]; if (v.Visual == null) continue; // Пропуск.
                v.Visual.localPosition = v.LocalPos; v.Visual.localRotation = v.LocalRot; v.Visual.localScale = v.LocalScale; // Как было до падения.
            }
            _visuals.Clear(); // Связи больше не нужны.
            if (_body != null) _body.ResumeAfterRagdoll(); // Animator включён + CrossFade в Idle.
        }

        void Update()
        {
            if (IsRagdoll && _owner == null) TickTimer(Time.deltaTime); // Удалённое тело: таймер для порядка/отладки.
        }

        void LateUpdate()
        {
            if (!IsRagdoll) return; // Только во время падения.
            for (int i = 0; i < _visuals.Count; i++) // Визуальные пивоты следуют за физическими костями.
            {
                VisualLink v = _visuals[i]; if (v.Visual == null || v.Proxy == null) continue; // Пропуск.
                v.Visual.position = v.Proxy.TransformPoint(v.RelPos); v.Visual.rotation = v.Proxy.rotation * v.RelRot; // Мировая поза от прокси.
            }
        }

        // Локальный игрок: ловим попадание быстрых физических объектов (осколки кристаллов и т.п.) в корпус.
        void FixedUpdate()
        {
            if (IsRagdoll || _owner == null || _body == null) return; // Только стоящий локальный игрок.
            if (_owner.IsDead || _owner.Mode != PlayerMode.OnFoot) return; // В фургоне/мёртв — не проверяем.
            if (Time.time < _nextHazardScan) return; // Троттлинг 20 Гц.
            _nextHazardScan = Time.time + 0.05f; // Следующая проверка.
            Vector3 up = _owner.World != null && _owner.World.Planet != null ? LunarMath.Up(_owner.transform.position, _owner.World.Planet.Center) : Vector3.up; // Нормаль планеты.
            Vector3 chest = _owner.transform.position + up * 1.1f; // Центр корпуса.
            int hazardMask = (1 << Layers.Prop) | (1 << Layers.Interactable); // v1.48: осколки и выброшенные предметы теперь на слое Interactable.
            int n = Physics.OverlapSphereNonAlloc(chest, HitHazardRadius, _hazardBuffer, hazardMask, QueryTriggerInteraction.Ignore); // Быстрые физические объекты рядом.
            for (int i = 0; i < n; i++) // По попаданиям.
            {
                Collider c = _hazardBuffer[i]; if (c == null) continue; Rigidbody rb = c.attachedRigidbody; if (rb == null || rb.isKinematic || rb.mass < HitRagdollMinMass) continue; // Только тяжёлые динамические.
                Vector3 v = rb.linearVelocity; if (v.sqrMagnitude < HitRagdollSpeedThreshold * HitRagdollSpeedThreshold) continue; // Медленные не сбивают.
                if (_owner.TryRagdollFromHit(v, rb.mass)) break; // Сбиваем с ног (и выходим).
            }
        }
    }
}
