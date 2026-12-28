using UnityEngine;

namespace LunarVan
{
    /// <summary>
    /// v0.98: естественное мягкое покачивание камеры от первого лица в такт ходьбе/бегу (Camera Head Bobbing).
    ///  • Верт. амплитуда: Walk 0.030 м, Run (Shift) 0.050 м; гориз. свинг: Walk 0.015 м, Run 0.021 м; микро-наклон по Z: 0.35°/0.55°.
    ///  • Нижняя точка качка синхронизирована с событиями FootstepSystem.OnStep (постановка ноги на землю) и с дистанцией шага.
    ///  • Idle / воздух (Jump) / сиденье в машине (IsSeated) / Driving — плавно затухает к нулю через Vector3.Lerp.
    ///  • Сила регулируется GameSettings.CameraShake (0..1, ползунок «Тряска камеры»): 0 — полностью выключено.
    ///  • Не влияет на прицел: PlayerRig/HandItemVisualizer берут луч прицела из BasePosition/BaseForward (без смещения качка).
    /// </summary>
    [DisallowMultipleComponent]
    public class HeadBobController : MonoBehaviour
    {
        public const float WalkVertical = 0.030f; // Вертикальная амплитуда шага (0.025–0.035 м).
        public const float WalkHorizontal = 0.015f; // Горизонтальная амплитуда шага.
        public const float RunVertical = 0.050f; // Вертикальная амплитуда бега (0.045–0.055 м).
        public const float RunHorizontal = 0.021f; // Горизонтальная амплитуда бега.
        public const float WalkRollDegrees = 0.35f; // Микро-наклон по Z на шаге.
        public const float RunRollDegrees = 0.55f; // Микро-наклон по Z на беге.
        public const float WalkStride = 1.50f; // Длина шага ходьбы (совместимость; v1.38 фаза привязана к длительности шага анимации).
        public const float RunStride = 1.65f; // Длина шага бега (совместимость).
        public const float VanStride = 1.05f; // Длина шага в салоне (совместимость).
        public const float WalkStepDuration = 0.50f; // v1.38: длительность одного шага Walk-клипа (1.0 с / 2 шага) — фаза качка совпадает с Animation Event OnFootstep.
        public const float RunStepDuration = 0.30f; // v1.38: длительность одного шага Run-клипа (0.6 с / 2 шага).
        public const float VanStepDuration = 0.50f; // v1.38: шаг в салоне идёт на Walk-клипе (1.0 с / 2 шага).
        public const float FadeSeconds = 0.22f; // Плавное появление/затухание покачивания.

        PlayerRig _player; // Игрок-владелец.
        Camera _camera; // Камера первого лица.
        FootstepSystem _subscribedFootsteps; // Система шагов, к событию которой подписан контроллер.
        bool _pendingStep; // Был ли шаг в этом кадре (нижняя точка качка — точно в момент постановки ноги).
        float _phase; // Фаза шага 0..1 (0 — нижняя точка/постановка ноги).
        float _stepSide = 1f; // Чередование стороны шага (левая/правая) для бокового свинга и наклона.
        float _blend; // 0..1 плавное включение/затухание.
        float _runBlend; // 0..1 плавный переход Walk → Run.
        int _lastFrame = -1; // Кадр последнего пересчёта (UpdateCameraTransform может вызываться несколько раз за кадр).
        bool _hasBase; // Задана ли базовая поза камеры в этом кадре.

        public Vector3 BasePosition { get; private set; } // Позиция камеры без качка (для прицела/лучей).
        public Quaternion BaseRotation { get; private set; } = Quaternion.identity; // Поворот камеры без качка.
        public Vector3 BaseForward { get; private set; } = Vector3.forward; // Направление прицела без качка.
        public bool HasBasePose => _hasBase; // Есть ли базовая поза.
        public Camera CameraComponent => _camera; // Камера, к которой применяется качок.
        public Vector3 CurrentOffset { get; private set; } // Текущее локальное смещение камеры (м): x — вправо, y — вверх/вниз.
        public float CurrentRollDegrees { get; private set; } // Текущий микро-наклон по Z (градусы).
        public float Blend => _blend; // Текущая сила включения (0..1).
        public float RunBlend => _runBlend; // Текущая примесь бега (0..1).
        public float Phase => _phase; // Текущая фаза шага (0 — нижняя точка).
        public float Strength { get; private set; } // Текущая сила из настроек (0..1).
        public int StepSyncCount { get; private set; } // Сколько шагов синхронизировано с FootstepSystem.OnStep.
        public float LastStepInterval { get; private set; } = 0.375f; // Оценка интервала между шагами (сек).

        public void Initialize(PlayerRig player, Camera cam)
        {
            _player = player; _camera = cam; EnsureFootstepSubscription(); _hasBase = false; _lastFrame = -1;
        }

        void OnEnable() { EnsureFootstepSubscription(); }

        void OnDisable()
        {
            if (_subscribedFootsteps != null) { _subscribedFootsteps.OnStep -= HandleStep; _subscribedFootsteps = null; }
            _pendingStep = false; CurrentOffset = Vector3.zero; CurrentRollDegrees = 0f; _blend = 0f; _runBlend = 0f;
        }

        void EnsureFootstepSubscription()
        {
            if (_player == null) _player = GetComponent<PlayerRig>();
            if (_camera == null && _player != null) _camera = _player.PlayerCamera;
            if (_player == null) return;
            if (_subscribedFootsteps != _player.Footsteps)
            {
                if (_subscribedFootsteps != null) _subscribedFootsteps.OnStep -= HandleStep;
                _subscribedFootsteps = _player.Footsteps;
                if (_subscribedFootsteps != null) _subscribedFootsteps.OnStep += HandleStep;
            }
        }

        // Событие постановки ноги на землю: в этом кадре качок начинается с нижней точки (phase = 0).
        void HandleStep()
        {
            _pendingStep = true;
        }

        // Вызывается из PlayerRig.UpdateCameraTransform после установки базовой позы камеры (до рендера).
        public void ApplyToCamera(Camera cam)
        {
            if (cam == null) return;
            _camera = cam; EnsureFootstepSubscription();
            BasePosition = cam.transform.position; BaseRotation = cam.transform.rotation; BaseForward = cam.transform.forward; _hasBase = true;
            if (Time.frameCount != _lastFrame) { _lastFrame = Time.frameCount; StepFrame(Mathf.Clamp(Time.deltaTime, 0f, 0.05f)); }
            if (CurrentOffset.sqrMagnitude > 1e-10f)
            {
                Vector3 right = cam.transform.right, up = cam.transform.up; // Локальные оси камеры до микро-наклона.
                cam.transform.position += right * CurrentOffset.x + up * CurrentOffset.y;
            }
            if (Mathf.Abs(CurrentRollDegrees) > 1e-4f) cam.transform.rotation *= Quaternion.Euler(0f, 0f, CurrentRollDegrees); // Микро-наклон по Z (forward не меняется).
        }

        void StepFrame(float dt)
        {
            Strength = Mathf.Clamp01(GameSettings.CameraShake); // Мгновенно читаем ползунок «Тряска камеры».
            float speed = _player != null ? _player.MoveSpeed : 0f;
            bool active = _player != null && !_player.IsSeated && _player.Mode != PlayerMode.Driving && _player.IsGrounded && !_player.IsRespawning && speed > 0.1f && Strength > 0.0001f;
            bool running = active && _player.Mode == PlayerMode.OnFoot && _player.IsSprinting; // Run на Shift (или высокая скорость бега).
            _runBlend = Mathf.MoveTowards(_runBlend, running ? 1f : 0f, dt * 4f);
            _blend = Mathf.MoveTowards(_blend, active ? 1f : 0f, dt / FadeSeconds);
            // v1.38: фаза шага идёт строго в темпе анимации (Walk 1.0 с = 2 шага → 0.5 с/шаг; Run 0.6 с = 2 шага → 0.3 с/шаг),
            // поэтому событие OnFootstep приходит ровно на границе шага (как и в FootstepSystem/анимации), без рассинхрона и рывков камеры.
            float stepDuration = _player != null && _player.Mode == PlayerMode.InVan ? VanStepDuration : (running ? RunStepDuration : WalkStepDuration);
            if (active)
            {
                float np = _phase + dt / Mathf.Max(0.05f, stepDuration); // Непрерывное продвижение фазы (без жёсткого сброса в 0).
                _phase = np - Mathf.Floor(np); // 0..1, гладкое замыкание цикла.
                if (_pendingStep) // Постановка ноги (Animation Event): переключаем сторону и мягко подтягиваем фазу к границе шага.
                {
                    _pendingStep = false; _stepSide = -_stepSide; StepSyncCount++;
                    float err = Mathf.Repeat(_phase + 0.5f, 1f) - 0.5f; // Расстояние до ближайшей границы шага (-0.5..0.5).
                    _phase = Mathf.Repeat(_phase - err * 0.25f, 1f); // Плавная коррекция (25% за шаг) вместо резкого скачка фазы.
                }
                LastStepInterval = stepDuration;
            }
            else _pendingStep = false;

            float u = _phase;
            float ampV = Mathf.Lerp(WalkVertical, RunVertical, _runBlend); // 0.030 → 0.050 м.
            float ampH = Mathf.Lerp(WalkHorizontal, RunHorizontal, _runBlend); // 0.015 → 0.021 м.
            float rollMax = Mathf.Lerp(WalkRollDegrees, RunRollDegrees, _runBlend);
            float vert = -ampV * Mathf.Cos(u * 2f * Mathf.PI); // u=0 (постановка ноги) → -ampV (нижняя точка), u=0.5 → +ampV.
            float horiz = ampH * Mathf.Sin(u * Mathf.PI) * _stepSide; // Боковой свинг с чередованием стороны шага.
            float roll = -rollMax * Mathf.Sin(u * Mathf.PI) * _stepSide; // Микро-наклон по Z.
            float scale = _blend * Strength;
            Vector3 targetOffset = new Vector3(horiz, vert, 0f) * scale;
            float targetRoll = roll * scale;
            // Плавное сглаживание и затухание к нулю (Vector3.Lerp) — при Idle/прыжке/кресле/0% уходит ровно в ноль.
            float k = 1f - Mathf.Exp(-120f * dt); // Быстрое следование за плавной волной (без потери амплитуды на беге); затухание обеспечивает _blend.
            CurrentOffset = Vector3.Lerp(CurrentOffset, targetOffset, k);
            CurrentRollDegrees = Mathf.Lerp(CurrentRollDegrees, targetRoll, k);
            if (ScaleNearZero(scale) && CurrentOffset.sqrMagnitude < 1e-8f) CurrentOffset = Vector3.zero;
            if (ScaleNearZero(scale) && Mathf.Abs(CurrentRollDegrees) < 1e-4f) CurrentRollDegrees = 0f;
        }

        static bool ScaleNearZero(float s) { return s <= 0.0001f; }

        // Для тестов/отладки: сброс фазы и плавного состояния.
        public void ResetBob() { _phase = 0f; _stepSide = 1f; _blend = 0f; _runBlend = 0f; CurrentOffset = Vector3.zero; CurrentRollDegrees = 0f; _pendingStep = false; }
    }
}
