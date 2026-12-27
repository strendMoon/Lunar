using UnityEngine; // MonoBehaviour, Camera, RenderTexture, Material, Transform, TextMesh.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.49: компактный ретро-монитор камеры заднего вида в правом верхнем углу кабины броневика.
    /// Вспомогательная камера на корме (взгляд назад с наклоном вниз, широкий угол) рендерит изображение в RenderTexture 256×144 (Point)
    /// с частотой 20 FPS (ручной Camera.Render) и выводит его на экран монитора. Работа привязана к питанию машины VehiclePowerSystem:
    /// при заряде > 0 монитор включён и обновляет кадр, при нулевом заряде экран гаснет и рендер останавливается (как монитор радара).
    /// </summary>
    public class RearViewMonitor : MonoBehaviour
    {
        public const int TextureWidth = 256; // Разрешение ретро-экрана (16:9).
        public const int TextureHeight = 144; // Высота.
        public const float TargetFps = 20f; // Частота обновления картинки.
        public const float CameraLocalY = 2.35f; // Высота камеры на корме.
        public const float CameraLocalZ = -4.28f; // Вынос назад за заднюю дверь.
        public const float CameraPitchDegrees = 48f; // Наклон вниз (взгляд на дорогу, сцепку и напарников сзади).
        public const float CameraFieldOfView = 92f; // Широкий угол обзора.

        public VanRig Van { get; private set; } // Броневик-владелец.
        public Transform MonitorRoot { get; private set; } // Корень монитора в кабине.
        public Transform ScreenTransform { get; private set; } // Плоскость экрана.
        public Renderer ScreenRenderer { get; private set; } // Рендерер экрана.
        public Material ScreenMaterial { get; private set; } // Материал экрана (Unlit + RT).
        public Camera Camera { get; private set; } // Камера заднего вида на корме.
        public RenderTexture RenderTexture { get; private set; } // RT 256×144 Point.
        public TextMesh StatusLabel { get; private set; } // Подпись состояния на корпусе монитора.
        public bool IsOn { get; private set; } // Монитор работает (есть питание).
        public bool Powered { get; private set; } // Есть ли питание в VehiclePowerSystem.
        public int RenderCount { get; private set; } // Сколько кадров отрендерено камерой заднего вида.
        public float LastRenderTime { get; private set; } // Время последнего рендера (unscaledTime).
        public float ScreenPower { get; private set; } // 0..1 — плавное включение/погасание экрана.

        float _timer; // Накопление до следующего кадра (частота зависит от пресета качества).
        float _power01; // Плавное питание экрана 0..1.
        public float EffectiveTargetFps { get; private set; } = TargetFps; // v1.11: частота обновления монитора по пресету (Low 6 / Medium 10 / High 20 / Ultra 25).
        int _idMainTex, _idBaseMap, _idBaseColor, _idColor; // v1.11: кэш ID свойств материала (без HasProperty/строк каждый кадр).
        float _lastPowerApplied = -1f; bool _lastOnApplied; int _lastLabelKey = -1; // v1.11: применяем материал/подпись только при изменении.

        // Инициализация: вызывается из VanRig.BuildRearViewMonitor после создания геометрии/камеры/RT/материала.
        public void Setup(VanRig van, Transform monitorRoot, Transform screenTransform, Renderer screenRenderer, RenderTexture rt, Camera cam, Material mat, TextMesh statusLabel)
        {
            Van = van; MonitorRoot = monitorRoot; ScreenTransform = screenTransform; ScreenRenderer = screenRenderer; // Ссылки.
            RenderTexture = rt; Camera = cam; ScreenMaterial = mat; StatusLabel = statusLabel; // Компоненты.
            _timer = 0f; _power01 = 0f; IsOn = false; Powered = false; RenderCount = 0; // Начальное состояние.
            _idMainTex = Shader.PropertyToID("_MainTex"); _idBaseMap = Shader.PropertyToID("_BaseMap"); _idBaseColor = Shader.PropertyToID("_BaseColor"); _idColor = Shader.PropertyToID("_Color"); _lastPowerApplied = -1f; _lastLabelKey = -1; // v1.11: кэш ID свойств.
            UpdatePower(true); // Первый кадр/подпись.
        }

        void Update()
        {
            if (Van == null) return; // Не инициализировано.
            float dt = Time.deltaTime; // Шаг.
            UpdatePower(false, dt); // Питание/плавное погасание.
            // v1.11: частота ручного рендера камеры заднего вида привязана к пресету графики (экономия FPS на Низком/Среднем).
            int tier = EnvironmentQuality.Tier; EffectiveTargetFps = tier <= 0 ? 6f : (tier == 1 ? 10f : (tier == 2 ? TargetFps : 25f));
            if (IsOn) // Есть питание — обновляем кадр с частотой EffectiveTargetFps.
            {
                _timer -= Time.unscaledDeltaTime; // Реальный таймер (не зависит от timeScale).
                if (_timer <= 0f) { _timer = 1f / EffectiveTargetFps; RenderFrame(); } // Один кадр не чаще заданного интервала.
            }
            else _timer = 0f; // В покое таймер сброшен.
            ApplyMaterial(); // Яркость/подпись (v1.11: только при изменении состояния/питания).
        }

        // Привязка к питанию VehiclePowerSystem: при нулевом заряде монитор гаснет и перестаёт рендерить; при заряде — снова работает.
        void UpdatePower(bool force, float dt = 0f)
        {
            Powered = Van == null || Van.Power == null || Van.Power.HasPower; // Есть ли заряд (как у монитора радара).
            bool on = Powered; // Монитор включён, пока есть питание.
            if (force || on != IsOn)
            {
                IsOn = on; // Состояние.
                if (IsOn) { _timer = 0f; if (force || _power01 <= 0.001f) { _power01 = 1f; ScreenPower = 1f; RenderFrame(); } } // Сразу первый кадр, чтобы экран не был пустым.
                else { _power01 = 0f; ScreenPower = 0f; } // Погасить.
            }
            if (!force && dt > 0f) { _power01 = Mathf.MoveTowards(_power01, IsOn ? 1f : 0f, dt * 6f); ScreenPower = _power01; } // Плавное питание ЭЛТ.
        }

        // Рендерит один кадр камерой заднего вида в RenderTexture (вручную, камера выключена для экономии).
        public void RenderFrame()
        {
            if (Camera == null || RenderTexture == null) return; // Не готово.
            Camera.targetTexture = RenderTexture; // В нашу RT.
            Camera.Render(); // Ручной рендер.
            RenderCount++; // Счётчик кадров.
            LastRenderTime = Time.unscaledTime; // Время кадра.
        }

        // Передаёт текстуру/яркость в материал экрана и обновляет подпись состояния.
        void ApplyMaterial()
        {
            // v1.11: материал обновляем только при изменении питания/состояния (без HasProperty/SetColor каждый кадр).
            if (ScreenMaterial != null && (Mathf.Abs(_power01 - _lastPowerApplied) > 0.001f || IsOn != _lastOnApplied)) // Есть изменения.
            {
                _lastPowerApplied = _power01; _lastOnApplied = IsOn; // Запоминаем.
                if (RenderTexture != null) { ScreenMaterial.SetTexture(_idMainTex, RenderTexture); ScreenMaterial.SetTexture(_idBaseMap, RenderTexture); } // Текстуры (ID кэшированы).
                Color tint = Color.Lerp(new Color(0.01f, 0.014f, 0.022f, 1f), new Color(0.88f, 0.97f, 1f, 1f), _power01); // Погасший тёмный экран → светлая картинка.
                ScreenMaterial.SetColor(_idBaseColor, tint); ScreenMaterial.SetColor(_idColor, tint); // Цвет (URP + запасной ключ).
            }
            // Подпись на корпусе — только при смене состояния/частоты (без интерполяции строк каждый кадр).
            if (StatusLabel != null) { int labelKey = IsOn ? 1000 + Mathf.RoundToInt(EffectiveTargetFps) : 0; if (labelKey != _lastLabelKey) { _lastLabelKey = labelKey; StatusLabel.text = IsOn ? $"ЗАДНИЙ ВИД · {EffectiveTargetFps:0} FPS" : "ЗАДНИЙ ВИД · ВЫКЛ"; } }
        }
    }
}
