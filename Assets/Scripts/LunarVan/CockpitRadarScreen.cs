using UnityEngine; // MonoBehaviour, Camera, RenderTexture, Material, Transform, RenderSettings.
using UnityEngine.Rendering; // RenderPipelineManager, ScriptableRenderContext (v0.57).

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Ретро-экран «Радар / Ночное видение» на наклонённой приборной панели броневика (v0.24).
    /// Вспомогательная камера перед бампером рендерит 320×240 (Bilinear) в RenderTexture с обходом густого тумана бури
    /// (RenderSettings.fog временно выключается на время рендера) и дальностью 22 м; кузов, игрок и слой StormParticles
    /// исключены из Culling Mask. Экран стилизуется шейдером LunarVan/RadarNightVision (спокойный монохромный янтарный
    /// фосфор, контуры рельефа, лёгкие scanlines, низкая частота 16 FPS, редкие помехи в бурю) и показывает стрелку-компас.
    /// Питание расходует заряд VehiclePowerSystem; состояние синхронизируется через VehicleNetworkState.
    /// </summary>
    public class CockpitRadarScreen : MonoBehaviour
    {
        public const int TextureWidth = 320; // v0.73: разрешение ретро-экрана 320×240 (4:3) — читаемая картинка ночного видения.
        public const int TextureHeight = 240; // Высота.
        public const float TargetFps = 16f; // Частота обновления картинки (15–20 FPS, ощущение старой электроники).
        public const float FarClipMeters = 22f; // Дальность радара сквозь туман (15–25 м).
        public const float FieldOfViewDegrees = 64f; // Угол обзора камеры радара.
        public const float BumperLocalY = 1.72f; // v0.73: камера чуть выше переднего бампера.
        public const float BumperLocalZ = 6.45f; // v0.73: вынесена дальше вперёд перед бампером (~5.0 м) — жёлтый край капота/бампера не попадает в кадр.
        public const float DefaultBrightness = 1.00f; // v0.73: спокойная яркость без кислотного пересвета.
        public const float DefaultScanlineStrength = 0.30f; // v0.73: лёгкие полосы сканирования.

        // --- Публичное состояние (для VanRig, UI, тестов и сети) ---
        public VanRig Van { get; private set; } // Броневик-владелец.
        public bool IsOn { get; private set; } // Включён ли экран.
        public bool IsPowered => IsOn; // Псевдоним для тестов/UI.
        public Transform MonitorRoot { get; private set; } // Корень ретро-монитора на приборке.
        public Transform ScreenTransform { get; private set; } // Плоскость экрана.
        public Renderer ScreenRenderer { get; private set; } // Рендерер экрана.
        public Material ScreenMaterial { get; private set; } // Материал шейдера ночного видения.
        public Camera RadarCamera { get; private set; } // Вспомогательная камера на переднем бампере.
        public RenderTexture RenderTexture { get; private set; } // Текстура радара 320×240 Bilinear.
        public Transform CompassArrow { get; private set; } // Стрелка-компас на следующий чекпоинт/маяк.
        public TextMesh StatusLabel { get; private set; } // Надпись состояния на корпусе.
        public CockpitInteractiveButton PowerButton { get; private set; } // Кнопка включения/выключения на корпусе (ЛКМ).
        public int RenderCount { get; private set; } // Сколько кадров отрендерено камерой радара.
        public float FrameInterval => 1f / TargetFps; // Интервал обновления, сек.
        public float StormNoise { get; private set; } // 0..1 — текущий уровень помех от бури.
        public float NoiseLevel { get; private set; } // Текущая сила зернистости, передаваемая в шейдер.
        public float NoiseAmount => NoiseLevel; // Псевдоним для тестов.
        public float Brightness { get; private set; } = DefaultBrightness; // Яркость.
        public float ScanlineStrength { get; private set; } = DefaultScanlineStrength; // Сила scanlines.
        public Color Tint { get; private set; } = new Color(1f, 0.64f, 0.22f, 1f); // v0.73: спокойный монохромный янтарный фосфор (без кислотно-зелёного).
        public float ScreenPower { get; private set; } // 0..1 — плавное включение/выключение экрана.
        public float CompassAngle { get; private set; } // Угол стрелки относительно направления фургона (0 — прямо).
        public bool HasCompassTarget { get; private set; } // Есть ли цель для компаса.
        public Vector3 CompassTarget { get; private set; } // Мировая точка следующего чекпоинта/маяка.
        public bool FogBypassedInLastRender { get; private set; } // Был ли отключён туман на последнем рендере радара.
        public float LastBypassedFogDensity { get; private set; } // Плотность тумана, которую обошёл радар.
        public float LastRenderTime { get; private set; } // Время последнего рендера (unscaledTime).
        public float ActiveRenderFps { get; private set; } // Оценка фактической частоты обновления (для отладки/тестов).
        // v0.57: туман отключается ТОЛЬКО на время рендера камеры радара (beginCameraRendering/endCameraRendering + страховка вокруг Camera.Render).
        public bool IsBypassingFogNow => _fogBypassedForCamera; // Идёт ли сейчас рендер радара без тумана (для тестов: после кадра всегда false).
        public int FogBypassRenderCount { get; private set; } // Сколько рендеров радара прошло с обходом тумана.

        float _renderTimer; // Накопление до следующего кадра 16 FPS.
        float _power01; // Плавное питание экрана 0..1.
        float _lastUnscaled; // Предыдущее время для оценки FPS.
        float _fpsSmooth; // Сглаженная частота кадров радара.
        float _grainSeed; // Случайное зерно на кадр.
        bool _fogBypassedForCamera; // v0.57: туман сейчас сохранён и отключён для рендера камеры радара.
        bool _savedFog; FogMode _savedFogMode; float _savedFogDensity; Color _savedFogColor; float _savedFogStart, _savedFogEnd; // Сохранённое состояние RenderSettings на время рендера радара.
        bool _eventsHooked; // Подписаны ли мы на события URP-пайплайна.

        // Создаёт камеру/текстуру/материал и привязывает их к геометрии монитора (вызывается из VanRig после сборки).
        public void Setup(VanRig van, Transform monitorRoot, Transform screenTransform, Renderer screenRenderer, Transform compassArrow, TextMesh statusLabel, CockpitInteractiveButton powerButton)
        {
            Van = van; MonitorRoot = monitorRoot; ScreenTransform = screenTransform; ScreenRenderer = screenRenderer; // Ссылки.
            CompassArrow = compassArrow; StatusLabel = statusLabel; PowerButton = powerButton; // Компас/подпись/кнопка.
            if (CompassArrow != null) CompassArrow.gameObject.SetActive(false); // v1.37: стрелка на чекпоинт и точка по центру убраны — на экране чистое изображение с камеры.
            // --- RenderTexture 320×240 с билинейной фильтрацией (мягкая читаемая ретро-картинка) ---
            RenderTexture rt = new RenderTexture(TextureWidth, TextureHeight, 16, RenderTextureFormat.ARGB32); // 320×240.
            rt.name = "RadarNightVisionRT"; rt.filterMode = FilterMode.Bilinear; rt.wrapMode = TextureWrapMode.Clamp; // Билинейная фильтрация/без повторов.
            rt.useMipMap = false; rt.autoGenerateMips = false; rt.antiAliasing = 1; // Без сглаживания.
            rt.Create(); // Создаём.
            RenderTexture = rt; // Запоминаем.
            // --- Вспомогательная камера на переднем бампере ---
            GameObject camGo = new GameObject("RadarBumperCamera"); // Объект камеры.
            camGo.transform.SetParent(van.transform, false); // Дочерняя фургону (едет вместе с ним).
            camGo.transform.localPosition = new Vector3(0f, BumperLocalY, BumperLocalZ); // v0.73: заметно впереди переднего бампера — кузов не попадает в кадр.
            camGo.transform.localRotation = Quaternion.Euler(6f, 0f, 0f); // Взгляд вперёд с лёгким наклоном вниз на дорогу.
            camGo.layer = 0; // Служебный слой.
            Camera cam = camGo.AddComponent<Camera>(); // Камера.
            cam.enabled = false; // Рендерим вручную на 16 FPS (Camera.Render) — без автопоказа каждый кадр.
            cam.targetTexture = rt; // В низкоразрешённую текстуру.
            cam.fieldOfView = FieldOfViewDegrees; cam.nearClipPlane = 0.30f; cam.farClipPlane = FarClipMeters; // 22 м сквозь туман; near 0.30 исключает близкие фрагменты кузова.
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.006f, 0.004f, 0.002f, 1f); // Тёмный тёплый фон ЭЛТ.
            cam.allowHDR = false; cam.allowMSAA = false; cam.depth = -4; cam.useOcclusionCulling = false; // Дешёвый рендер.
            // v0.73: только рельеф/дорога, декор/вешки и интерактивные объекты. Default (0), кузов Van, игрок Player и частицы StormParticles исключены.
            cam.cullingMask = ((1 << Layers.Terrain) | (1 << Layers.Prop) | (1 << Layers.Interactable)) & ~(1 << Layers.Default) & ~(1 << Layers.Van) & ~(1 << Layers.Player) & ~(1 << Layers.StormParticles);
            RadarCamera = cam; // Запоминаем.
            // v0.57: подписываемся на события рендера URP, чтобы густой туман бури отключался ТОЛЬКО в момент рендера этой камеры.
            if (!_eventsHooked) { RenderPipelineManager.beginCameraRendering += OnPipelineBeginCamera; RenderPipelineManager.endCameraRendering += OnPipelineEndCamera; _eventsHooked = true; }
            // --- Материал экрана с шейдером ночного видения (fallback — URP Unlit) ---
            Shader sh = Resources.Load<Shader>("Shaders/RadarNightVision"); // Шейдер лежит в Resources/Shaders и попадает в билд.
            if (sh == null) sh = Shader.Find("LunarVan/RadarNightVision"); // По имени.
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit"); // Запасной.
            if (sh == null) sh = Shader.Find("Sprites/Default"); // Аварийный.
            ScreenMaterial = new Material(sh) { name = "RadarNightVisionScreenMat" }; // Экземпляр материала.
            if (ScreenMaterial.HasProperty("_MainTex")) ScreenMaterial.SetTexture("_MainTex", rt); // Текстура камеры.
            if (ScreenMaterial.HasProperty("_Tint")) ScreenMaterial.SetColor("_Tint", Tint); // Спокойный янтарный фосфор.
            if (screenRenderer != null) screenRenderer.sharedMaterial = ScreenMaterial; // Назначаем экрану.
            IsOn = false; _power01 = 0f; ScreenPower = 0f; // По умолчанию выключен.
            NoiseLevel = 0.22f; StormNoise = 0f; // Базовый шум.
            UpdateCompass(); // Начальная цель компаса.
            ApplyMaterial(); // Начальные параметры (тёмный экран).
            if (StatusLabel != null) StatusLabel.text = "РАДАР · ВЫКЛ"; // Подпись.
        }

        // Включает/выключает экран. on=true требует заряда батареи; fromNetwork — без звука/тоста (применение снимка).
        public bool SetOn(bool on, bool playSound = false, bool fromNetwork = false, bool showToast = true)
        {
            if (on && Van != null && Van.Power != null && !Van.Power.HasPower) // Нет заряда.
            {
                if (showToast && !fromNetwork && Van.World != null && Van.World.UI != null) Van.World.UI.Toast("Батарея разряжена — экран радара не включится. Зарядите от кристалла у энергоприёмника.", 3.5f); // Сообщение.
                on = false; // Не включаем.
            }
            if (IsOn == on) return IsOn; // Уже в нужном состоянии.
            IsOn = on; // Новое состояние.
            if (on) { _renderTimer = 0f; _power01 = 1f; ScreenPower = 1f; RenderRadarFrame(); } // Сразу первый кадр, чтобы экран не был пустым.
            else { _renderTimer = 0f; _power01 = 0f; ScreenPower = 0f; } // Погасить.
            if (playSound && Van != null) Sfx.PlaySpatial(SfxId.ToggleClick, transform.position, 0.55f, on ? 1.08f : 0.92f, 0.6f, 10f, Van.transform, 0.02f); // Щелчок реле (группа SFX).
            ApplyMaterial(); // Обновить шейдер/подпись.
            if (Van != null) Van.OnRadarScreenChanged(); // LED кнопки/тосты/индикаторы.
            if (!fromNetwork && showToast && Van != null && Van.World != null && Van.World.UI != null) // Сообщение игроку.
                Van.World.UI.Toast(on ? "Ретро-экран «Радар / Ночное видение» включён (расходует заряд батареи)" : "Ретро-экран «Радар / Ночное видение» выключен", 2.5f);
            return IsOn; // Результат.
        }

        // Переключает питание экрана (вызывается кнопкой на корпусе монитора / кодом).
        public bool Toggle()
        {
            if (Van != null && Van.NetworkSyncActive) return Van.ToggleRadarScreen(); // v1.42: в коопе — через серверную NetworkVariable<bool> RadarScreenOn.
            return SetOn(!IsOn, false); // Инверсия; звук клика даёт кнопка/вызывающий код.
        }

        void Update()
        {
            if (Van == null) return; // Не инициализировано.
            float dt = Time.deltaTime; if (dt <= 0f) return; // Пауза.
            bool hasPower = Van.Power == null || Van.Power.HasPower; // Есть ли заряд.
            if (IsOn && !hasPower) // Батарея села во время работы — экран гаснет.
            {
                SetOn(false, false, false, false); // Выключаем без звука.
                if (Van.World != null && Van.World.UI != null) Van.World.UI.Toast("Экран радара погас: батарея разряжена", 3f); // Сообщение.
            }
            float storm = Van.World != null ? Mathf.Clamp01(Van.World.StormIntensity) : 0f; // Интенсивность бури 0..1.
            StormNoise = Mathf.MoveTowards(StormNoise, storm, dt * 3f); // Плавно следим за бурей.
            _power01 = Mathf.MoveTowards(_power01, IsOn ? 1f : 0f, dt * 6f); ScreenPower = _power01; // Питание ЭЛТ.
            UpdateCompass(); // Стрелка на следующий чекпоинт/маяк.
            if (IsOn) // Экран включён — рендерим с частотой 16 FPS (не чаще одного кадра на Update, по реальному времени).
            {
                _renderTimer -= Time.unscaledDeltaTime; // Реальный таймер (не зависит от timeScale).
                if (_renderTimer <= 0f) // Пора обновить кадр радара.
                {
                    _renderTimer = FrameInterval; // Следующий кадр через 1/16 с (без догоняющей серии кадров).
                    RenderRadarFrame(); // Низкое разрешение, без тумана.
                }
            }
            else _renderTimer = 0f; // В покое таймер сброшен.
            ApplyMaterial(); // Передаём параметры в шейдер (в т.ч. плавное питание/шум).
        }

        // v0.57: URP-событие перед рендером камеры: отключаем туман ТОЛЬКО для камеры ретро-монитора радара.
        void OnPipelineBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam != null && cam == RadarCamera) BeginRadarFogBypass(); // Только вспомогательная камера радара; основная камера игрока всегда рендерит полную мглу.
        }

        // v0.57: URP-событие после рендера камеры: сразу возвращаем туман для основной камеры/сцены.
        void OnPipelineEndCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam != null && cam == RadarCamera) EndRadarFogBypass(); // Возвращаем туман после кадра радара.
        }

        void OnDestroy() // Отписка от событий пайплайна при уничтожении монитора/сцены.
        {
            if (_eventsHooked) { RenderPipelineManager.beginCameraRendering -= OnPipelineBeginCamera; RenderPipelineManager.endCameraRendering -= OnPipelineEndCamera; _eventsHooked = false; } // Чистим подписки.
            EndRadarFogBypass(); // Если рендер прервался — гарантированно возвращаем туман.
        }

        // v0.57: сохраняет глобальные настройки тумана и отключает его на время рендера камеры радара (повторный вызов безопасен).
        void BeginRadarFogBypass()
        {
            if (_fogBypassedForCamera) return; // Уже отключён для этого рендера.
            _savedFog = RenderSettings.fog; _savedFogMode = RenderSettings.fogMode; _savedFogDensity = RenderSettings.fogDensity; _savedFogColor = RenderSettings.fogColor; _savedFogStart = RenderSettings.fogStartDistance; _savedFogEnd = RenderSettings.fogEndDistance; // Запоминаем туман.
            _fogBypassedForCamera = true; // Флаг.
            RenderSettings.fog = false; // Камера радара игнорирует густой туман бури.
        }

        // v0.57: восстанавливает туман для основной камеры игрока и фиксирует диагностику обхода (для тестов).
        void EndRadarFogBypass()
        {
            if (!_fogBypassedForCamera) return; // Нечего возвращать.
            RenderSettings.fog = _savedFog; RenderSettings.fogMode = _savedFogMode; RenderSettings.fogDensity = _savedFogDensity; RenderSettings.fogColor = _savedFogColor; RenderSettings.fogStartDistance = _savedFogStart; RenderSettings.fogEndDistance = _savedFogEnd; // Возвращаем туман для основной камеры/бури.
            _fogBypassedForCamera = false; // Флаг снят.
            FogBypassedInLastRender = _savedFog && _savedFogDensity > 0.0005f; LastBypassedFogDensity = _savedFogDensity; // Диагностика (тесты).
            if (FogBypassedInLastRender) FogBypassRenderCount++; // Счётчик обходов тумана.
        }

        // Рендерит один кадр радара: туман отключается только на время рендера камеры радара (begin/endCameraRendering + страховка вокруг Render).
        void RenderRadarFrame()
        {
            if (RadarCamera == null || RenderTexture == null) return; // Не готово.
            BeginRadarFogBypass(); // Страховка, если события пайплайна не сработали (в URP они сработают и повторный вызов — no-op).
            RadarCamera.targetTexture = RenderTexture; // В нашу RT.
            RadarCamera.Render(); // Ручной рендер (камера выключена для экономии).
            EndRadarFogBypass(); // Гарантированно возвращаем туман для основной камеры (если события не сработали — вернём здесь).
            RenderCount++; // Счётчик кадров радара.
            LastRenderTime = Time.unscaledTime; // Время кадра.
            float now = Time.unscaledTime; float delta = now - _lastUnscaled; _lastUnscaled = now; // Оценка частоты.
            if (delta > 0.0005f && delta < 0.5f) { float inst = 1f / delta; _fpsSmooth = Mathf.Lerp(_fpsSmooth, inst, 0.2f); ActiveRenderFps = _fpsSmooth; } // Сглаживание.
            _grainSeed = Random.Range(-0.06f, 0.10f); // Свежее зерно на кадр (как шум аналоговой электроники).
            NoiseLevel = Mathf.Clamp01(0.22f + 0.48f * StormNoise + _grainSeed); // Сильнее зернистость в бурю.
            ApplyMaterial(); // Передаём свежие параметры.
        }

        // Обновляет стрелку-компас на следующий неактивный чекпоинт (или финальный терминал/площадку).
        // v1.37: стрелка и центральная точка удалены с экрана — метод оставлен совместимости и ничего не рисует.
        void UpdateCompass()
        {
            HasCompassTarget = false; // По умолчанию цели нет.
            if (CompassArrow == null) return; // Чистое изображение с камеры без наложений (не тратим TryGetNextCheckpointTarget каждый кадр).
            if (Van != null && Van.World != null) // Мир доступен.
            {
                Vector3 target; if (Van.World.TryGetNextCheckpointTarget(Van.transform.position, out target)) // Нашли следующую цель.
                {
                    HasCompassTarget = true; CompassTarget = target; // Запоминаем.
                    Vector3 local = Van.transform.InverseTransformDirection(target - Van.transform.position); // В осях фургона (X вправо, Z вперёд).
                    CompassAngle = -Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg; // 0 — прямо, + влево, − вправо.
                }
            }
            if (CompassArrow != null) // Стрелка на экране.
            {
                bool show = IsOn && HasCompassTarget; // Видна только на включённом экране и при наличии цели.
                if (CompassArrow.gameObject.activeSelf != show) CompassArrow.gameObject.SetActive(show); // Вкл/выкл.
                if (show) CompassArrow.localRotation = Quaternion.Euler(0f, 0f, CompassAngle); // Поворот вокруг нормали экрана.
            }
        }

        // Передаёт параметры в материал (шейдер ночного видения) и обновляет подпись состояния.
        void ApplyMaterial()
        {
            if (ScreenMaterial != null) // Материал есть.
            {
                if (ScreenMaterial.HasProperty("_MainTex") && RenderTexture != null) ScreenMaterial.SetTexture("_MainTex", RenderTexture); // Текстура радара.
                if (ScreenMaterial.HasProperty("_Tint")) ScreenMaterial.SetColor("_Tint", Tint); // Фосфорный цвет.
                if (ScreenMaterial.HasProperty("_Brightness")) ScreenMaterial.SetFloat("_Brightness", Brightness); // Яркость.
                if (ScreenMaterial.HasProperty("_NoiseAmount")) ScreenMaterial.SetFloat("_NoiseAmount", NoiseLevel); // Зернистость.
                if (ScreenMaterial.HasProperty("_ScanStrength")) ScreenMaterial.SetFloat("_ScanStrength", ScanlineStrength); // Скан-линии.
                if (ScreenMaterial.HasProperty("_Storm")) ScreenMaterial.SetFloat("_Storm", StormNoise); // Помехи бури.
                if (ScreenMaterial.HasProperty("_Power")) ScreenMaterial.SetFloat("_Power", _power01); // Питание/погасание.
                if (ScreenMaterial.HasProperty("_Frame")) ScreenMaterial.SetFloat("_Frame", RenderCount); // Смена зерна на кадр.
            }
            if (StatusLabel != null) StatusLabel.text = IsOn ? $"РАДАР · {TargetFps:0} FPS" : "РАДАР · ВЫКЛ"; // Подпись на мониторе.
        }
    }
}
