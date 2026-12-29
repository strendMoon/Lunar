using TMPro; // TextMeshPro (3D-никнейм над головой, v0.26).
using UnityEngine; // MonoBehaviour, Camera, Transform, Color, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// 3D-никнейм над головой удалённого игрока (v0.26). Использует TextMeshPro (динамический шрифт из Resources/Prototype/Fonts),
    /// всегда повёрнут к активной камере (billboard) и плавно исчезает на большой дистанции или в густом тумане лунной бури.
    /// </summary>
    [DefaultExecutionOrder(20000)] // v1.63: билборд/позиция обновляются после IK/анимации тела (PlayerBody = 10000).
    public class PlayerNicknameTag : MonoBehaviour
    {
        public const float FadeStartDistance = 7f; // С какой дистанции начинает плавно гаснуть.
        public const float MaxDistance = 16f; // На этой дистанции полностью скрыт.
        public const float FogFadeStart = 0.05f; // Плотность тумана/бури, с которой начинает гаснуть.
        public const float FogFadeFull = 0.42f; // При такой плотности/интенсивности скрыт полностью.

        static TMP_FontAsset _worldFont; // Общий динамический TMP-шрифт для никнеймов.
        public TextMeshPro Label { get; private set; } // Текстовый компонент TextMeshPro.
        public string Nickname { get; private set; } = ""; // Текущий позывной.
        public WorldBootstrap World; // Мир (для учёта лунной бури); может быть null.
        public float Alpha { get; private set; } = 1f; // Текущая прозрачность 0..1 (для тестов/отладки).
        public float TargetAlpha { get; private set; } = 1f; // Целевая прозрачность по дистанции/погоде.
        public float LastDistance { get; private set; } // Последняя дистанция до камеры.
        public float LastStorm01 { get; private set; } // Последняя учтённая интенсивность бури/тумана.
        public static int LastFacingFrame { get; private set; } // Кадр последнего поворота к камере (для тестов).
        public static int FacingUpdates { get; private set; } // Сколько раз никнейм поворачивался к камере.

        bool _built; // Создан ли TextMeshPro.

        // Возвращает общий TMP-шрифт (создаётся из пиксельного шрифта проекта при первом обращении).
        public static TMP_FontAsset WorldFont()
        {
            if (_worldFont != null) return _worldFont; // Уже создан.
            Font f = RuntimeKit.UiFont(); // Пиксельный шрифт проекта с кириллицей.
            if (f != null && TMP_Settings.instance != null) _worldFont = TMP_FontAsset.CreateFontAsset(f); // Динамический TMP-шрифт из TTF (нужен TMP Settings).
            if (_worldFont != null) _worldFont.name = "LunarNicknameFont"; // Имя.
            if (_worldFont == null && TMP_Settings.instance != null && TMP_Settings.defaultFontAsset != null) _worldFont = TMP_Settings.defaultFontAsset; // Штатный шрифт TMP как запасной.
            return _worldFont; // Готово.
        }

        // Создаёт/обновляет 3D-никнейм.
        public void Initialize(string nickname, WorldBootstrap world = null)
        {
            World = world; // Мир для учёта бури.
            if (!_built) BuildLabel(); // Создаём TextMeshPro один раз.
            SetNickname(nickname); // Текст.
        }

        void BuildLabel()
        {
            _built = true; // Флаг.
            gameObject.layer = 0; // Обычный слой (виден всем камерам).
            Label = gameObject.AddComponent<TextMeshPro>(); // Компонент TextMeshPro (3D).
            TMP_FontAsset font = WorldFont(); // Шрифт с кириллицей.
            if (font != null) { Label.font = font; Label.fontSharedMaterial = font.material; } // Назначаем шрифт и материал.
            Label.fontSize = 34f; // Размер шрифта.
            Label.alignment = TextAlignmentOptions.Center; // По центру.
            Label.color = new Color(0.95f, 0.96f, 0.90f, 1f); // Светлый текст.
            Label.outlineWidth = 0.18f; Label.outlineColor = new Color32(6, 9, 14, 235); // Тёмная обводка для читаемости.
            Label.rectTransform.sizeDelta = new Vector2(16f, 2.4f); // Ширина/высота текстового поля.
            Label.rectTransform.localPosition = Vector3.zero; // В центре тега.
            transform.localScale = Vector3.one * 0.012f; // Мировой масштаб ~0.35 м.
            gameObject.SetActive(true); // Активен.
        }

        // Устанавливает текст позывного (пустой — скрывает).
        public void SetNickname(string nickname)
        {
            Nickname = string.IsNullOrEmpty(nickname) ? "" : nickname.Trim(); // Нормализация.
            if (Label != null) Label.text = Nickname; // Текст TMP.
            if (string.IsNullOrEmpty(Nickname)) { Alpha = 0f; TargetAlpha = 0f; if (Label != null) Label.color = new Color(0.95f, 0.96f, 0.90f, 0f); gameObject.SetActive(false); } // Пустой ник — скрыт.
            else if (!gameObject.activeSelf) gameObject.SetActive(true); // Непустой — активен.
        }

        // Вычисляет целевую прозрачность по дистанции и туману/буре (0..1); используется LateUpdate и тестами.
        public static float EvaluateAlpha(float distance, float fogDensity, float stormIntensity)
        {
            float distFactor = 1f - Mathf.Clamp01(Mathf.InverseLerp(FadeStartDistance, MaxDistance, distance)); // Плавное скрытие по дистанции.
            float storm = Mathf.Max(RenderSettings.fog ? Mathf.Max(0f, fogDensity) : 0f, Mathf.Clamp01(stormIntensity) * 0.55f); // Туман или радиационная буря.
            float stormFactor = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.InverseLerp(FogFadeStart, FogFadeFull, storm))); // Плавное скрытие в густом тумане/буре.
            return Mathf.Clamp01(distFactor * stormFactor); // Итог.
        }

        // Возвращает активную камеру для билборда (исключает камеры зеркал/радара/превью с targetTexture).
        static Camera _faceCam; static float _faceCamRefreshAt; // v1.11: кэш активной камеры (обновляется раз в 0.5 с, без Camera.allCameras каждый кадр).
        // v1.11: кэшированный поиск камеры для билбордов/ореола — вызывать из LateUpdate вместо FindFaceCamera().
        public static Camera FindFaceCameraCached(float refreshSeconds = 0.5f)
        {
            float now = Time.unscaledTime; // Реальное время.
            if (_faceCam != null && now < _faceCamRefreshAt) return _faceCam; // Кэш ещё свеж.
            _faceCam = FindFaceCamera(); _faceCamRefreshAt = now + Mathf.Max(0.1f, refreshSeconds); // Обновляем раз в 0.5 с.
            return _faceCam; // Результат.
        }

        public static Camera FindFaceCamera()
        {
            Camera best = null; float bestDepth = float.NegativeInfinity; // Лучшая камера.
            Camera[] cams = Camera.allCameras; // Все включённые камеры.
            for (int i = 0; i < cams.Length; i++) // По камерам.
            {
                Camera c = cams[i]; if (c == null || c.targetTexture != null) continue; // Только основные камеры на экран.
                if (c.depth > bestDepth) { bestDepth = c.depth; best = c; } // Самая приоритетная (cockpit depth=2 / игрок depth=1 / меню).
            }
            return best; // Результат.
        }

        // Принудительно обновляет билборд/прозрачность (вызывается LateUpdate и тестами).
        public void Refresh(Camera cam, float dt)
        {
            if (Label == null || string.IsNullOrEmpty(Nickname)) return; // Нет текста.
            if (cam == null) cam = FindFaceCamera(); // Ищем камеру.
            float dist = 0f, fog = RenderSettings.fog ? RenderSettings.fogDensity : 0f, stormIntensity = 0f; // Параметры затухания.
            if (cam != null) // Есть камера.
            {
                dist = Vector3.Distance(cam.transform.position, transform.position); // Дистанция до никнейма.
                transform.rotation = cam.transform.rotation; // Билборд: плоскость текста параллельна камере, всегда лицом к ней.
                LastFacingFrame = Time.frameCount; FacingUpdates++; // Счётчики для тестов.
            }
            if (World != null) stormIntensity = Mathf.Max(World.StormIntensity, World.StormManager != null ? World.StormManager.StormVisual : 0f); // Буря из мира.
            LastDistance = dist; LastStorm01 = Mathf.Max(fog, stormIntensity); // Диагностика.
            TargetAlpha = EvaluateAlpha(dist, fog, stormIntensity); // Целевая прозрачность.
            float step = dt > 0f ? dt * 3.2f : 1f; // Плавность (в тестах dt=0 — сразу).
            Alpha = Mathf.MoveTowards(Alpha, TargetAlpha, step); // Плавное затухание/появление.
            Color c = Label.color; c.a = Mathf.Clamp01(Alpha); Label.color = c; // Альфа текста.
            bool on = Alpha > 0.02f; // Видимость.
            if (Label.enabled != on) Label.enabled = on; // Скрываем/показываем рендер.
        }

        void LateUpdate()
        {
            Refresh(FindFaceCameraCached(0.5f), Time.unscaledDeltaTime); // v1.11: камера из кэша (без аллокации Camera.allCameras каждый кадр), билборд и затухание.
        }
    }
}
