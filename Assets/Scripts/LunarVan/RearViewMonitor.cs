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

        float _timer; // Накопление до следующего кадра 20 FPS.
        float _power01; // Плавное питание экрана 0..1.

        // Инициализация: вызывается из VanRig.BuildRearViewMonitor после создания геометрии/камеры/RT/материала.
        public void Setup(VanRig van, Transform monitorRoot, Transform screenTransform, Renderer screenRenderer, RenderTexture rt, Camera cam, Material mat, TextMesh statusLabel)
        {
            Van = van; MonitorRoot = monitorRoot; ScreenTransform = screenTransform; ScreenRenderer = screenRenderer; // Ссылки.
            RenderTexture = rt; Camera = cam; ScreenMaterial = mat; StatusLabel = statusLabel; // Компоненты.
            _timer = 0f; _power01 = 0f; IsOn = false; Powered = false; RenderCount = 0; // Начальное состояние.
            UpdatePower(true); // Первый кадр/подпись.
        }

        void Update()
        {
            if (Van == null) return; // Не инициализировано.
            float dt = Time.deltaTime; // Шаг.
            UpdatePower(false, dt); // Питание/плавное погасание.
            if (IsOn) // Есть питание — обновляем кадр с частотой TargetFps.
            {
                _timer -= Time.unscaledDeltaTime; // Реальный таймер (не зависит от timeScale).
                if (_timer <= 0f) { _timer = 1f / TargetFps; RenderFrame(); } // Один кадр не чаще, чем раз в 50 мс.
            }
            else _timer = 0f; // В покое таймер сброшен.
            ApplyMaterial(); // Яркость/подпись.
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
            if (ScreenMaterial != null) // Материал есть.
            {
                if (ScreenMaterial.HasProperty("_MainTex") && RenderTexture != null) ScreenMaterial.SetTexture("_MainTex", RenderTexture); // Текстура.
                if (ScreenMaterial.HasProperty("_BaseMap") && RenderTexture != null) ScreenMaterial.SetTexture("_BaseMap", RenderTexture); // URP-текстура.
                Color tint = Color.Lerp(new Color(0.01f, 0.014f, 0.022f, 1f), new Color(0.88f, 0.97f, 1f, 1f), _power01); // Погасший тёмный экран → светлая картинка.
                if (ScreenMaterial.HasProperty("_BaseColor")) ScreenMaterial.SetColor("_BaseColor", tint); // URP цвет.
                if (ScreenMaterial.HasProperty("_Color")) ScreenMaterial.SetColor("_Color", tint); // Запасной цвет.
            }
            if (StatusLabel != null) StatusLabel.text = IsOn ? $"ЗАДНИЙ ВИД · {TargetFps:0} FPS" : "ЗАДНИЙ ВИД · ВЫКЛ"; // Подпись на корпусе.
        }
    }
}
