using UnityEngine; // MonoBehaviour, Camera, RenderTexture, Material, Transform, RenderSettings.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Ретро-экран «Радар / Ночное видение» на наклонённой приборной панели броневика (v0.24).
    /// Вспомогательная камера на переднем бампере рендерит низкое разрешение 200×150 (Point) в RenderTexture
    /// с обходом густого тумана бури (RenderSettings.fog временно выключается на время рендера) и дальностью 22 м.
    /// Экран стилизуется шейдером LunarVan/RadarNightVision (монохромный зелёный фосфор, зернистость, scanlines,
    /// низкая частота 16 FPS, помехи/разрывы строк в бурю) и показывает стрелку-компас на следующий чекпоинт.
    /// Питание расходует заряд VehiclePowerSystem; состояние синхронизируется через VehicleNetworkState.
    /// </summary>
    public class CockpitRadarScreen : MonoBehaviour
    {
        public const int TextureWidth = 200; // Низкое разрешение ретро-экрана (4:3).
        public const int TextureHeight = 150; // Высота.
        public const float TargetFps = 16f; // Частота обновления картинки (15–20 FPS, ощущение старой электроники).
        public const float FarClipMeters = 22f; // Дальность радара сквозь туман (15–25 м).
        public const float FieldOfViewDegrees = 64f; // Угол обзора камеры радара.
        public const float BumperLocalY = 1.55f; // Высота камеры на переднем бампере.
        public const float BumperLocalZ = 4.72f; // Вынос вперёд за бампер (бампер ~4.42–4.57).
        public const float DefaultBrightness = 1.15f; // Яркость фосфорного изображения.
        public const float DefaultScanlineStrength = 0.40f; // Сила полос развёртки.

        // --- Публичное состояние (для VanRig, UI, тестов и сети) ---
        public VanRig Van { get; private set; } // Броневик-владелец.
        public bool IsOn { get; private set; } // Включён ли экран.
        public bool IsPowered => IsOn; // Псевдоним для тестов/UI.
        public Transform MonitorRoot { get; private set; } // Корень ретро-монитора на приборке.
        public Transform ScreenTransform { get; private set; } // Плоскость экрана.
        public Renderer ScreenRenderer { get; private set; } // Рендерер экрана.
        public Material ScreenMaterial { get; private set; } // Материал шейдера ночного видения.
        public Camera RadarCamera { get; private set; } // Вспомогательная камера на переднем бампере.
        public RenderTexture RenderTexture { get; private set; } // Низкоразрешённая текстура 200×150 Point.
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
        public Color Tint { get; private set; } = new Color(0.42f, 1f, 0.52f, 1f); // Монохромный зелёный фосфор.
        public float ScreenPower { get; private set; } // 0..1 — плавное включение/выключение экрана.
        public float CompassAngle { get; private set; } // Угол стрелки относительно направления фургона (0 — прямо).
        public bool HasCompassTarget { get; private set; } // Есть ли цель для компаса.
        public Vector3 CompassTarget { get; private set; } // Мировая точка следующего чекпоинта/маяка.
        public bool FogBypassedInLastRender { get; private set; } // Был ли отключён туман на последнем рендере радара.
        public float LastBypassedFogDensity { get; private set; } // Плотность тумана, которую обошёл радар.
        public float LastRenderTime { get; private set; } // Время последнего рендера (unscaledTime).
        public float ActiveRenderFps { get; private set; } // Оценка фактической частоты обновления (для отладки/тестов).

        float _renderTimer; // Накопление до следующего кадра 16 FPS.
        float _power01; // Плавное питание экрана 0..1.
        float _lastUnscaled; // Предыдущее время для оценки FPS.
        float _fpsSmooth; // Сглаженная частота кадров радара.
        float _grainSeed; // Случайное зерно на кадр.

        // Создаёт камеру/текстуру/материал и привязывает их к геометрии монитора (вызывается из VanRig после сборки).
        public void Setup(VanRig van, Transform monitorRoot, Transform screenTransform, Renderer screenRenderer, Transform compassArrow, TextMesh statusLabel, CockpitInteractiveButton powerButton)
        {
            Van = van; MonitorRoot = monitorRoot; ScreenTransform = screenTransform; ScreenRenderer = screenRenderer; // Ссылки.
            CompassArrow = compassArrow; StatusLabel = statusLabel; PowerButton = powerButton; // Компас/подпись/кнопка.
            // --- Низкоразрешённая RenderTexture с точечной фильтрацией (пиксельная ретро-картинка) ---
            RenderTexture rt = new RenderTexture(TextureWidth, TextureHeight, 16, RenderTextureFormat.ARGB32); // 200×150.
            rt.name = "RadarNightVisionRT"; rt.filterMode = FilterMode.Point; rt.wrapMode = TextureWrapMode.Clamp; // Пиксели/без повторов.
            rt.useMipMap = false; rt.autoGenerateMips = false; rt.antiAliasing = 1; // Без сглаживания.
            rt.Create(); // Создаём.
            RenderTexture = rt; // Запоминаем.
            // --- Вспомогательная камера на переднем бампере ---
            GameObject camGo = new GameObject("RadarBumperCamera"); // Объект камеры.
            camGo.transform.SetParent(van.transform, false); // Дочерняя фургону (едет вместе с ним).
            camGo.transform.localPosition = new Vector3(0f, BumperLocalY, BumperLocalZ); // Передний бампер.
            camGo.transform.localRotation = Quaternion.Euler(8f, 0f, 0f); // Взгляд вперёд с лёгким наклоном вниз на дорогу.
            camGo.layer = 0; // Служебный слой.
            Camera cam = camGo.AddComponent<Camera>(); // Камера.
            cam.enabled = false; // Рендерим вручную на 16 FPS (Camera.Render) — без автопоказа каждый кадр.
            cam.targetTexture = rt; // В низкоразрешённую текстуру.
            cam.fieldOfView = FieldOfViewDegrees; cam.nearClipPlane = 0.1f; cam.farClipPlane = FarClipMeters; // 22 м сквозь туман.
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.004f, 0.015f, 0.010f, 1f); // Тёмный фон ЭЛТ.
            cam.allowHDR = false; cam.allowMSAA = false; cam.depth = -4; cam.useOcclusionCulling = false; // Дешёвый рендер.
            cam.cullingMask = (1 << Layers.Terrain) | (1 << Layers.Prop) | (1 << 0) | (1 << Layers.Interactable); // Рельеф, дорога, вешки, кристаллы, чекпоинты; без кузова/игрока.
            RadarCamera = cam; // Запоминаем.
            // --- Материал экрана с шейдером ночного видения (fallback — URP Unlit) ---
            Shader sh = Resources.Load<Shader>("Shaders/RadarNightVision"); // Шейдер лежит в Resources/Shaders и попадает в билд.
            if (sh == null) sh = Shader.Find("LunarVan/RadarNightVision"); // По имени.
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit"); // Запасной.
            if (sh == null) sh = Shader.Find("Sprites/Default"); // Аварийный.
            ScreenMaterial = new Material(sh) { name = "RadarNightVisionScreenMat" }; // Экземпляр материала.
            if (ScreenMaterial.HasProperty("_MainTex")) ScreenMaterial.SetTexture("_MainTex", rt); // Текстура камеры.
            if (ScreenMaterial.HasProperty("_Tint")) ScreenMaterial.SetColor("_Tint", Tint); // Зелёный фосфор.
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

        // Рендерит один кадр радара: временно отключает туман бури глобально только на время Camera.Render() и восстанавливает.
        void RenderRadarFrame()
        {
            if (RadarCamera == null || RenderTexture == null) return; // Не готово.
            bool fog = RenderSettings.fog; FogMode mode = RenderSettings.fogMode; float density = RenderSettings.fogDensity; Color color = RenderSettings.fogColor; float start = RenderSettings.fogStartDistance; float end = RenderSettings.fogEndDistance; // Запоминаем туман.
            RenderSettings.fog = false; // Камера радара игнорирует густой туман бури.
            RadarCamera.targetTexture = RenderTexture; // В нашу RT.
            RadarCamera.Render(); // Ручной рендер (камера выключена для экономии).
            RenderSettings.fog = fog; RenderSettings.fogMode = mode; RenderSettings.fogDensity = density; RenderSettings.fogColor = color; RenderSettings.fogStartDistance = start; RenderSettings.fogEndDistance = end; // Возвращаем туман для основной камеры/бури.
            FogBypassedInLastRender = fog && density > 0.0005f; LastBypassedFogDensity = density; // Диагностика (тесты).
            RenderCount++; // Счётчик кадров радара.
            LastRenderTime = Time.unscaledTime; // Время кадра.
            float now = Time.unscaledTime; float delta = now - _lastUnscaled; _lastUnscaled = now; // Оценка частоты.
            if (delta > 0.0005f && delta < 0.5f) { float inst = 1f / delta; _fpsSmooth = Mathf.Lerp(_fpsSmooth, inst, 0.2f); ActiveRenderFps = _fpsSmooth; } // Сглаживание.
            _grainSeed = Random.Range(-0.06f, 0.10f); // Свежее зерно на кадр (как шум аналоговой электроники).
            NoiseLevel = Mathf.Clamp01(0.22f + 0.48f * StormNoise + _grainSeed); // Сильнее зернистость в бурю.
            ApplyMaterial(); // Передаём свежие параметры.
        }

        // Обновляет стрелку-компас на следующий неактивный чекпоинт (или финальный терминал/площадку).
        void UpdateCompass()
        {
            HasCompassTarget = false; // По умолчанию цели нет.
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
