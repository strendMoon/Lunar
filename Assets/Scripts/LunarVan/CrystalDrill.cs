using System; // Serializable.
using UnityEngine; // MonoBehaviour, Transform, ParticleSystem, AudioSource, Light.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Сетевой снимок переносной мини-буровой установки (v0.23): позиция, цель, заряд, работа/выработка.</summary>
    [Serializable]
    public struct CrystalDrillNetworkState
    {
        public int index; // Индекс установки в мире.
        public int targetVeinIndex; // Индекс буримой жилы (-1 — нет).
        public Vector3 position; // Мировая позиция.
        public Quaternion rotation; // Мировой поворот (смотрит на жилу).
        public bool active; // Идёт ли бурение сейчас.
        public bool depleted; // Заряд исчерпан.
        public bool veinDepleted; // Жила выработана.
        public float charge; // Остаток заряда.
        public float maxCharge; // Максимальный заряд.
        public int workCounter; // Счётчик тиков работы (для сети/анимации).
    }

    /// <summary>
    /// Переносная мини-буровая установка (v0.23): игрок ставит её по E перед кристаллической жилой.
    /// Бур сам вгрызается в кристалл (вибрирует, вращает бур, выпускает пыль/искры, звук через SFX-группу),
    /// плавно стачивает жилу и автоматически откалывает готовые кристаллы на землю, пока не выработает жилу или заряд.
    /// Состояние синхронизируется снимком CrystalDrillNetworkState (позиция/поворот/заряд/работа/цель).
    /// </summary>
    public class CrystalDrill : MonoBehaviour
    {
        public const float DefaultMaxCharge = 100f; // Стартовый заряд установки (100%).
        public const float ChargeDrainPerSecond = 8f; // Расход заряда, %/с.
        public const float DamagePerSecond = 10f; // Скорость стачивания жилы, ед./с.
        public const float TickSeconds = 0.2f; // Интервал тиков урона/искр.

        // --- Публичное состояние (для мира, UI, тестов и сети) ---
        public int DrillIndex { get; private set; } // Индекс установки.
        public WorldBootstrap World { get; private set; } // Мир.
        public CrystalVein Target { get; private set; } // Буримая жила.
        public bool IsRemote { get; private set; } // Удалённая копия (только визуал по сети).
        public float MaxCharge { get; private set; } = DefaultMaxCharge; // Максимальный заряд.
        public float Charge { get; private set; } = DefaultMaxCharge; // Остаток заряда.
        public float Charge01 => MaxCharge > 0.001f ? Mathf.Clamp01(Charge / MaxCharge) : 0f; // Доля заряда 0..1.
        public bool IsActive { get; private set; } // Идёт ли бурение.
        public bool IsDepleted { get; private set; } // Заряд исчерпан.
        public bool VeinDepleted { get; private set; } // Жила выработана.
        public int WorkCounter { get; private set; } // Счётчик тиков работы.
        public float ActiveTime { get; private set; } // Сколько секунд бурила.
        public float VibrationOffset { get; private set; } // Текущая амплитуда вибрации (для тестов).
        public Transform ModelRoot { get; private set; } // Вибрирующая модель.
        public Transform Bit { get; private set; } // Вращающийся бур.
        public ParticleSystem DustParticles { get; private set; } // Частицы пыли/искр.
        public AudioSource DrillAudio { get; private set; } // Звук работы (SFX-группа).
        public Light IndicatorLight { get; private set; } // Янтарный индикатор.
        public Vector3 ContactPoint // Точка контакта бура с жилой.
        {
            get
            {
                if (Target != null) return Target.AimPoint - transform.forward * 1.1f; // На поверхности жилы со стороны бура.
                return transform.position + transform.forward * 1.2f + Vector3.up * 0.6f; // Запасной вариант.
            }
        }

        Transform _dustRoot; // Трансформ системы частиц (в мировых координатах).
        Vector3 _modelBasePos; // Базовая позиция модели.
        Quaternion _bitBaseRot; // Базовый поворот бура.
        float _tickTimer, _phase, _spin; // Таймеры/фаза вибрации/поворот бура.
        static Material _drillSparkMat; // Общий материал частиц бура.

        // Создаёт локальную (управляемую хостом/игроком) установку.
        public static CrystalDrill Create(Transform parent, WorldBootstrap world, CrystalVein target, Vector3 position, Vector3 lookDir, int index)
        {
            return CreateInternal(parent, world, target, position, Quaternion.LookRotation(lookDir.sqrMagnitude > 0.001f ? lookDir.normalized : Vector3.forward, Vector3.up), index, false);
        }

        // Создаёт удалённую копию по сетевому снимку (только визуал/синхронизация).
        public static CrystalDrill CreateRemote(Transform parent, WorldBootstrap world, CrystalVein target, CrystalDrillNetworkState state)
        {
            Quaternion rot = state.rotation == default ? Quaternion.identity : state.rotation; // Поворот из снимка.
            CrystalDrill d = CreateInternal(parent, world, target, state.position, rot, state.index, true); // Создаём.
            d.ApplyNetworkState(state); // Применяем состояние.
            return d; // Готово.
        }

        static CrystalDrill CreateInternal(Transform parent, WorldBootstrap world, CrystalVein target, Vector3 position, Quaternion rotation, int index, bool remote)
        {
            GameObject go = new GameObject("CrystalDrill_" + index); // Объект установки.
            if (parent != null) go.transform.SetParent(parent, false); // В контейнер мира.
            go.transform.position = position; go.transform.rotation = rotation; // Позиция/поворот к жиле.
            CrystalDrill d = go.AddComponent<CrystalDrill>(); // Компонент.
            d.Build(world, target, index, remote); // Строим модель/частицы/звук.
            return d; // Готово.
        }

        void Build(WorldBootstrap world, CrystalVein target, int index, bool remote)
        {
            World = world; Target = target; DrillIndex = index; IsRemote = remote; // Ссылки.
            MaxCharge = DefaultMaxCharge; Charge = MaxCharge; // Заряд.
            ModelRoot = RuntimeKit.Child("Model", transform, Vector3.zero); _modelBasePos = ModelRoot.localPosition; // Модель.
            Material metal = RuntimeKit.Lit("DrillMetal", new Color(0.52f, 0.56f, 0.62f), 0.55f, 0.38f); // Металл.
            Material dark = RuntimeKit.Lit("DrillDark", new Color(0.11f, 0.13f, 0.17f), 0.35f, 0.3f); // Тёмный корпус.
            Material yellow = RuntimeKit.Lit("DrillYellow", new Color(0.95f, 0.72f, 0.22f), 0.25f, 0.35f, new Color(0.35f, 0.24f, 0.05f)); // Жёлтый корпус.
            Material amber = RuntimeKit.Lit("DrillAmber", new Color(1f, 0.62f, 0.2f), 0.1f, 0.35f, new Color(1.5f, 0.7f, 0.16f)); // Янтарный индикатор.
            Material cyan = RuntimeKit.Lit("DrillCyan", new Color(0.25f, 0.82f, 0.96f), 0.2f, 0.4f, new Color(0.25f, 1.0f, 1.4f)); // Бирюзовый LED.
            // Основание и тренога.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Base", ModelRoot, new Vector3(0f, 0.06f, 0f), new Vector3(0.42f, 0.06f, 0.42f), dark, Layers.Prop, false); // Плита.
            for (int k = 0; k < 3; k++) // Три опоры.
            {
                float a = k * Mathf.PI * 2f / 3f + 0.4f; // Угол.
                Vector3 p = new Vector3(Mathf.Cos(a) * 0.28f, 0.22f, Mathf.Sin(a) * 0.28f); // Позиция.
                RuntimeKit.Primitive(PrimitiveType.Cube, "Leg" + k, ModelRoot, p, new Vector3(0.075f, 0.5f, 0.075f), metal, Layers.Prop, false, 0.25f, new Vector3(Mathf.Sin(a) * 20f, 0f, -Mathf.Cos(a) * 20f)); // Наклонная нога.
            }
            RuntimeKit.Primitive(PrimitiveType.Cube, "Motor", ModelRoot, new Vector3(0f, 0.62f, 0f), new Vector3(0.42f, 0.34f, 0.46f), yellow, Layers.Prop, false, 0.25f); // Моторный блок.
            RuntimeKit.Primitive(PrimitiveType.Cube, "MotorBand", ModelRoot, new Vector3(0f, 0.62f, 0f), new Vector3(0.44f, 0.08f, 0.48f), dark, Layers.Prop, false); // Тёмный пояс.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Vent", ModelRoot, new Vector3(0f, 0.80f, -0.05f), new Vector3(0.28f, 0.035f, 0.24f), dark, Layers.Prop, false); // Решётка.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Gearbox", ModelRoot, new Vector3(0f, 0.62f, 0.27f), new Vector3(0.26f, 0.12f, 0.26f), metal, Layers.Prop, false, 0.3f, new Vector3(90f, 0f, 0f)); // Редуктор.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "Led", ModelRoot, new Vector3(0.18f, 0.76f, -0.16f), new Vector3(0.07f, 0.07f, 0.07f), cyan, Layers.Prop, false); // LED питания.
            // Вращающийся бур (вперёд по +Z к жиле).
            Bit = RuntimeKit.Child("Bit", ModelRoot, new Vector3(0f, 0.62f, 0.34f)); // Ось бура.
            _bitBaseRot = Bit.localRotation; // Базовый поворот.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Chuck", Bit, new Vector3(0f, 0f, 0.06f), new Vector3(0.17f, 0.08f, 0.17f), dark, Layers.Prop, false, 0.3f, new Vector3(90f, 0f, 0f)); // Патрон.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Shaft", Bit, new Vector3(0f, 0f, 0.26f), new Vector3(0.09f, 0.18f, 0.09f), metal, Layers.Prop, false, 0.35f, new Vector3(90f, 0f, 0f)); // Штанга.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FluteA", Bit, new Vector3(0.055f, 0f, 0.44f), new Vector3(0.055f, 0.055f, 0.26f), metal, Layers.Prop, false, 0.35f, new Vector3(0f, 0f, 28f)); // Винтовая лопасть A.
            RuntimeKit.Primitive(PrimitiveType.Cube, "FluteB", Bit, new Vector3(-0.055f, 0f, 0.44f), new Vector3(0.055f, 0.055f, 0.26f), metal, Layers.Prop, false, 0.35f, new Vector3(0f, 0f, -28f)); // Винтовая лопасть B.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Tip", Bit, new Vector3(0f, 0f, 0.60f), new Vector3(0.11f, 0.11f, 0.11f), metal, Layers.Prop, false, 0.35f, new Vector3(45f, 0f, 45f)); // Наконечник.
            // Индикаторный свет.
            GameObject lightGo = new GameObject("DrillLight"); lightGo.transform.SetParent(ModelRoot, false); lightGo.transform.localPosition = new Vector3(0f, 0.9f, 0.1f); // Объект света.
            IndicatorLight = lightGo.AddComponent<Light>(); IndicatorLight.type = LightType.Point; IndicatorLight.color = new Color(1f, 0.62f, 0.24f); IndicatorLight.range = 4.5f; IndicatorLight.intensity = 0.15f; IndicatorLight.shadows = LightShadows.None; // Параметры.
            // Частицы пыли/искр у точки контакта.
            GameObject fx = new GameObject("DrillDust"); fx.transform.SetParent(transform, false); fx.transform.position = ContactPoint; _dustRoot = fx.transform; // Объект частиц.
            ParticleSystem ps = fx.AddComponent<ParticleSystem>(); // Система.
            ParticleSystem.MainModule main = ps.main; main.loop = true; main.playOnAwake = false; main.simulationSpace = ParticleSystemSimulationSpace.World; // Мировые частицы.
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.8f); main.startSpeed = new ParticleSystem.MinMaxCurve(1.0f, 2.8f); // Разлёт.
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.15f); main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.78f, 0.38f, 1f), new Color(0.78f, 0.74f, 0.95f, 0.85f)); // Пыль/искры.
            main.gravityModifier = 0.55f; main.maxParticles = 140; // Гравитация/лимит.
            ParticleSystem.EmissionModule em = ps.emission; em.enabled = true; em.rateOverTime = 0f; // Включается при бурении.
            ParticleSystem.ShapeModule sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 26f; sh.radius = 0.08f; // Конус от точки контакта.
            ParticleSystemRenderer pr = fx.GetComponent<ParticleSystemRenderer>(); pr.renderMode = ParticleSystemRenderMode.Billboard; pr.sharedMaterial = DrillSparkMaterial(); pr.shadowCastingMode = ShadowCastingMode.Off; pr.receiveShadows = false; // Рендерер.
            DustParticles = ps; // Сохраняем.
            // Звук работы (3D, группа SFX микшера).
            DrillAudio = gameObject.AddComponent<AudioSource>(); // Источник.
            DrillAudio.playOnAwake = false; DrillAudio.loop = true; DrillAudio.spatialBlend = 1f; DrillAudio.dopplerLevel = 0f; // 3D-петля.
            DrillAudio.rolloffMode = AudioRolloffMode.Logarithmic; DrillAudio.minDistance = 1.4f; DrillAudio.maxDistance = 22f; DrillAudio.volume = 0.5f; // Затухание.
            DrillAudio.clip = Sfx.GetOne(SfxId.DrillLoop); // Реальный клип из AudioLibrary (Assets/Audio/Mining/drill_loop.wav).
            AudioManager.Route(DrillAudio, AudioChannel.Sfx); // Группа SFX.
        }

        static Material DrillSparkMaterial()
        {
            if (_drillSparkMat != null) return _drillSparkMat; // Уже создан.
            Shader sh = Shader.Find("Sprites/Default"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit"); if (sh == null) sh = Shader.Find("Standard"); // Шейдер.
            _drillSparkMat = new Material(sh) { name = "DrillSparkMat" }; // Материал.
            if (_drillSparkMat.HasProperty("_Color")) _drillSparkMat.SetColor("_Color", Color.white); // Белый.
            return _drillSparkMat; // Готово.
        }

        void Update()
        {
            float dt = Time.deltaTime; if (dt <= 0f) return; // Пауза.
            if (!IsRemote) Simulate(dt); // Локальная установка сама бурит.
            UpdateVisual(dt); // Вибрация/вращение/частицы/звук.
        }

        // Публичный шаг симуляции (используется Update и тестами): расход заряда, урон жиле, остановка при выработке/заряде.
        public void Simulate(float dt)
        {
            if (dt <= 0f) return; // Нет времени.
            if (IsDepleted || VeinDepleted) { SetDrillingVisual(false); return; } // Уже остановлена.
            if (Target == null || Target.Depleted) { if (Target != null && Target.Depleted) VeinDepleted = true; SetDrillingVisual(false); return; } // Жила выработана.
            if (!IsActive) SetDrillingVisual(true); // Запуск визуала/звука.
            ActiveTime += dt; // Время работы.
            Charge = Mathf.Max(0f, Charge - ChargeDrainPerSecond * dt); // Расход заряда.
            _tickTimer += dt; // Накопление тика.
            int guard = 0; // Защита от бесконечного цикла.
            while (_tickTimer >= TickSeconds && Charge > 0f && Target != null && !Target.Depleted && guard++ < 2000) // Тики урона.
            {
                _tickTimer -= TickSeconds; // Следующий тик.
                Vector3 hit = ContactPoint; // Точка контакта.
                Vector3 dir = (hit - transform.position).normalized; // Направление в жилу.
                Target.ApplyHit(DamagePerSecond * TickSeconds, hit, dir, false, MiningTools.MiniDrill); // Стачиваем жилу (с искрами/тряской/отколом).
                WorkCounter++; // Счётчик работы.
            }
            if (Charge <= 0f) { IsDepleted = true; SetDrillingVisual(false); if (World != null && World.UI != null) World.UI.Toast("Мини-буровая установка выработала заряд", 2.4f); } // Заряд кончился.
            else if (Target != null && Target.Depleted) { VeinDepleted = true; SetDrillingVisual(false); } // Жила выработана.
        }

        // Ускоренная симуляция для тестов/отладки (по шагам, с обновлением визуала).
        public void AdvanceSimulation(float seconds)
        {
            float left = Mathf.Max(0f, seconds); // Остаток.
            while (left > 0.0001f) // Шагами.
            {
                float step = Mathf.Min(0.05f, left); // Шаг.
                Simulate(step); UpdateVisual(step); left -= step; // Тик + визуал.
            }
        }

        void SetDrillingVisual(bool on)
        {
            IsActive = on; // Флаг.
            if (DustParticles != null) // Частицы.
            {
                ParticleSystem.EmissionModule em = DustParticles.emission; em.enabled = true; em.rateOverTime = on ? 30f : 0f; // Плотность.
                if (on && !DustParticles.isPlaying) DustParticles.Play(); // Запуск.
            }
            if (DrillAudio != null) // Звук.
            {
                if (on) { if (!DrillAudio.isPlaying) DrillAudio.Play(); } // Играет.
                else if (DrillAudio.isPlaying) DrillAudio.Stop(); // Стоп.
            }
            if (IndicatorLight != null) IndicatorLight.intensity = on ? 1.5f : 0.15f; // Яркость индикатора.
        }

        void UpdateVisual(float dt)
        {
            if (_dustRoot != null) _dustRoot.position = ContactPoint; // Частицы в точке контакта.
            if (IsActive) // Бурение — вибрация и вращение.
            {
                _phase += dt * 42f; _spin += dt * 760f; // Фазы.
                Vector3 vib = new Vector3(Mathf.Sin(_phase) * 0.018f, Mathf.Abs(Mathf.Sin(_phase * 1.7f)) * 0.024f, Mathf.Cos(_phase * 1.3f) * 0.014f); // Микро-вибрация.
                if (ModelRoot != null) ModelRoot.localPosition = _modelBasePos + vib; // Смещение.
                VibrationOffset = vib.magnitude; // Публично.
                if (Bit != null) Bit.localRotation = _bitBaseRot * Quaternion.Euler(0f, 0f, _spin); // Вращение бура.
            }
            else // Покой.
            {
                if (ModelRoot != null) ModelRoot.localPosition = Vector3.Lerp(ModelRoot.localPosition, _modelBasePos, 1f - Mathf.Exp(-14f * dt)); // Возврат.
                VibrationOffset = (ModelRoot != null ? ModelRoot.localPosition - _modelBasePos : Vector3.zero).magnitude; // Остаток.
            }
        }

        // Устанавливает остаток заряда (сеть/сохранение/тесты): 0..MaxCharge.
        public void SetCharge(float value)
        {
            Charge = Mathf.Clamp(value, 0f, MaxCharge); // Ограничиваем.
            if (Charge <= 0f) IsDepleted = true; else if (IsDepleted && Charge > 0f) IsDepleted = false; // Синхронизируем флаг.
        }

        // Сетевой снимок установки.
        public CrystalDrillNetworkState CaptureNetworkState()
        {
            return new CrystalDrillNetworkState // Снимок.
            {
                index = DrillIndex, targetVeinIndex = Target != null ? Target.VeinIndex : -1, // Индексы.
                position = transform.position, rotation = transform.rotation, // Позиция/поворот.
                active = IsActive, depleted = IsDepleted, veinDepleted = VeinDepleted, // Состояния.
                charge = Charge, maxCharge = MaxCharge, workCounter = WorkCounter // Заряд/работа.
            };
        }

        // Применение сетевого снимка (удалённая копия/клиент): позиция, заряд, работа/остановка, визуал/звук.
        public void ApplyNetworkState(CrystalDrillNetworkState s)
        {
            transform.position = s.position; transform.rotation = s.rotation; // Позиция/поворот.
            MaxCharge = s.maxCharge > 0.01f ? s.maxCharge : DefaultMaxCharge; // Максимум заряда.
            Charge = Mathf.Clamp(s.charge, 0f, MaxCharge); // Заряд.
            IsDepleted = s.depleted; VeinDepleted = s.veinDepleted; WorkCounter = s.workCounter; // Флаги.
            bool on = s.active && !IsDepleted && !VeinDepleted; // Активна ли.
            SetDrillingVisual(on); // Визуал/звук/частицы.
            if (on) { _spin = s.workCounter * 57f; _phase = s.workCounter * 1.3f; if (Bit != null) Bit.localRotation = _bitBaseRot * Quaternion.Euler(0f, 0f, _spin); } // Синхронизируем фазу вращения.
        }
    }
}
