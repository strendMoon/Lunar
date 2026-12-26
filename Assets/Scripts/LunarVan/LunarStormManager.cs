using UnityEngine; // MonoBehaviour, RenderSettings, Color, Mathf, Time.
using UnityEngine.InputSystem; // Keyboard, Key.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Менеджер лунной радиационной (полярной) бури: расписание каждые 20 минут реального времени,
    /// фазы (спокойно → приближение 45–60 с → пик 2–3 мин → плавное стихание), рассеянное холодное освещение,
    /// порывы ветра, тряска камеры, вспышки молний (по пресету качества) и сетевая синхронизация времени.
    /// Радиация, бронешторки и фильтр остаются в HealthSystem/PlayerRig/VanRig без изменений: они читают StormActive/StormIntensity.
    /// Визуал бури (туман 3 м, частицы, постобработка) применяет WorldQualityManager по своим пресетам.
    /// </summary>
    public class LunarStormManager : MonoBehaviour
    {
        // --- Публичные настройки в инспекторе (на компоненте LunarStormManager у объекта мира) ---
        [Header("Лунная радиационная буря")]
        [Tooltip("Интервал между пиками бури в секундах реального времени (1200 с = 20 минут).")]
        public float stormIntervalSeconds = 1200f; // 20 минут.
        [Tooltip("Длительность пика бури в секундах (150 с = 2.5 минуты, в пределах 2–3 минут).")]
        public float stormPeakSeconds = 150f; // Пик 2.5 минуты.
        [Tooltip("Клавиша быстрого теста бури (по умолчанию F9). Также доступна кнопка в контекстном меню компонента.")]
        public Key quickTestKey = Key.F9; // Быстрый тест.

        // --- Константы фаз и палитры ---
        public const float StormWarningLead = 50f; // Фаза приближения за 50 с до пика (в диапазоне 45–60 с).
        public const float StormFadeSeconds = 10f; // Плавное стихание визуала после пика, сек.
        // v0.57: тёмная холодная палитра пика бури (единая для салона и улицы).
        public static readonly Color StormAmbientColor = new Color(0.14f, 0.19f, 0.28f, 1f); // Рассеянный тёмно-сине-серый ambient (RenderSettings.ambientLight).
        public static readonly Color StormSunColor = new Color(0.52f, 0.62f, 0.78f, 1f); // Холодный приглушённый сине-серый свет.
        public const float StormSunIntensityFactor = 0.10f; // Доля базовой яркости солнца на пике (~0.205 при базе 2.05 → в диапазоне 0.15–0.25).
        public const float StormSunIntensityMin = 0.15f, StormSunIntensityMax = 0.25f; // Допустимый диапазон интенсивности основного Directional Light в пик бури.
        public const float StormFogColorR = 0.11f, StormFogColorG = 0.16f, StormFogColorB = 0.24f; // Плотная тёмно-сине-серая мгла (RenderSettings.fogColor).
        public static readonly Color StormFogColorPeak = new Color(StormFogColorR, StormFogColorG, StormFogColorB, 1f); // Эталонный цвет мглы на пике.
        public const float StormFogDensityPeak = 0.27f; // v0.57: Exp2-плотность на пике (0.24–0.28): объекты дальше 4–5 м растворяются в мгле.
        public const float StormVisibilityMeters = 4.0f; // Целевая практическая видимость на пике (3–5 м), м.
        public const float StormFogVisibilityOpacity = 0.80f; // Практическая видимость: дистанция, где мгла скрывает 80% объекта (едва различимый силуэт).
        public const float CalmFogDensity = 0.0056f; // Exp2-плотность спокойной атмосферной дымки: практическая видимость ≈227 м (дальний горизонт растворяется).
        public const float CalmFogVisibilityMeters = 227f; // Справочная видимость спокойной погоды (80% скрытия), м.
        public static readonly Color CalmFogColor = new Color(0.24f, 0.27f, 0.42f, 1f); // Холодный сине-фиолетовый/стальной оттенок дымки (дальний горизонт растворяется).

        // --- Состояние расписания и фаз ---
        WorldBootstrap _world; // Мир.
        float _expeditionTime; // Время экспедиции (сек, реального времени игры), детерминировано у всех игроков.
        float _nextStormAt = 1200f; // Время следующего пика бури (сек).
        float _stormPeakStart; // Время начала текущего/последнего пика.
        float _stormTimeLeft; // Остаток пика, сек.
        bool _stormWarned; // Предупреждение о приближении уже показано.
        float _time; // Локальное время для порывов/шума (не зависит от расписания).
        float _lightningTimer = 4f; // Таймер следующей вспышки молнии.

        // --- Публичное состояние для HUD, звука, радиации, визуала и тестов ---
        public bool StormActive { get; private set; } // Идёт ли пик бури (радиация и шторки работают по этому флагу).
        public float StormIntensity { get; set; } // 0..1 — интенсивность для радиации (плавный вход/выход; можно задать в тестах).
        public float StormVisual { get; private set; } // 0..1 — визуальная интенсивность (подход → пик → плавное стихание).
        public float Approach01 { get; private set; } // 0..1 — прогресс фазы приближения (0 в покое, 1 у пика).
        public float Gust01 { get; private set; } // 0..1 — текущая сила порыва ветра.
        public float WindStrength01 { get; private set; } // 0..1 — ветровое воздействие на игрока/частицы.
        public Vector3 WindDirection { get; private set; } = Vector3.right; // Горизонтальное направление ветра (единичное).
        public float WindPushSpeed => WindStrength01 * 2.4f; // Скорость сноса пешего игрока в открытом поле на пике, м/с.
        public float CameraShakeAmplitude { get; private set; } // 0..1 — амплитуда тряски камеры.
        public Vector3 CameraShakePos { get; private set; } // Локальное смещение камеры (м).
        public Vector3 CameraShakeEuler { get; private set; } // Локальный доворот камеры (град).
        public float LightningFlash { get; private set; } // 0..1 — затухающая вспышка молнии для визуала/постобработки.
        public int LightningCount { get; private set; } // Сколько вспышек молний сработало (для тестов).
        public float ExpeditionTime => _expeditionTime; // Время экспедиции.
        public float NextStormAt => _nextStormAt; // Момент следующего пика.
        public float SecondsUntilStorm => Mathf.Max(0f, _nextStormAt - _expeditionTime); // Секунд до следующего пика.
        public float StormTimeLeft => Mathf.Max(0f, _stormTimeLeft); // Секунд до конца активного пика.
        public bool StormWarning => !StormActive && _nextStormAt > _expeditionTime && (_nextStormAt - _expeditionTime) <= StormWarningLead; // Фаза приближения.
        public int StormPhase => StormActive ? 2 : (StormWarning ? 1 : 0); // 0 — ясно, 1 — приближение, 2 — пик.
        public float StormIntervalSeconds => Mathf.Max(60f, stormIntervalSeconds); // Эффективный интервал (не менее минуты).
        public float StormPeakSeconds => Mathf.Max(10f, stormPeakSeconds); // Эффективная длительность пика.
        public Color CurrentAmbient { get; private set; } // Текущий ambient (для тестов палитры).
        public Color CurrentSunColor { get; private set; } // Текущий цвет солнца.
        public float CurrentSunIntensity { get; private set; } // Текущая яркость солнца.
        // v0.57: глобальное состояние мглы бури (одинаково для камеры в салоне и снаружи, для всех камер игроков).
        public float StormDensity { get; private set; } = CalmFogDensity; // Текущая плотность RenderSettings.fogDensity (на пике = StormFogDensityPeak).
        public Color StormFogColor { get; private set; } = CalmFogColor; // Текущий цвет RenderSettings.fogColor (на пике = StormFogColorPeak).
        public bool SolarShadowsEnabled { get; private set; } = true; // Отключены ли резкие солнечные тени на пике бури.

        // Базовые значения света (запоминаем при инициализации).
        Color _baseSunColor, _baseAmbientColor; // Базовые цвета.
        float _baseSunIntensity, _baseFillIntensity, _baseSkyExposure; // Базовые яркости/экспозиция.

        // Публичная структура для сетевой синхронизации времени бури в мультиплеере (хост → клиенты).
        [System.Serializable]
        public struct StormNetworkState
        {
            public float expeditionTime; // Время экспедиции хоста.
            public float nextStormAt; // Момент следующего пика (единое расписание).
            public float stormPeakStart; // Начало текущего/последнего пика.
            public bool stormActive; // Идёт ли пик.
            public float stormTimeLeft; // Остаток пика.
            public float stormIntensity; // Радиационная интенсивность.
            public float stormVisual; // Визуальная интенсивность.
        }

        // Инициализация (вызывается из WorldBootstrap.Start после BuildSky и до BuildExpedition).
        public void Initialize(WorldBootstrap world)
        {
            _world = world; // Запоминаем мир.
            _baseSunColor = world.BaseSunColor; _baseAmbientColor = world.BaseAmbientColor; // Базовые цвета.
            _baseSunIntensity = world.BaseSunIntensity; _baseFillIntensity = world.BaseFillIntensity; _baseSkyExposure = world.BaseSkyExposure; // Базовые яркости.
            ResetStorm(); // Стартовое состояние: спокойно, первый пик через интервал (20 минут).
        }

        // Сбрасывает расписание и освещение (новая экспедиция/загрузка/перелёт).
        public void ResetStorm()
        {
            _expeditionTime = 0f; _nextStormAt = StormIntervalSeconds; _stormPeakStart = 0f; _stormTimeLeft = 0f; _stormWarned = false; // Расписание: первый пик через 20 минут.
            StormActive = false; StormIntensity = 0f; StormVisual = 0f; Approach01 = 0f; Gust01 = 0f; WindStrength01 = 0f; // Спокойно.
            CameraShakeAmplitude = 0f; CameraShakePos = Vector3.zero; CameraShakeEuler = Vector3.zero; // Без тряски.
            LightningFlash = 0f; LightningCount = 0; _lightningTimer = UnityEngine.Random.Range(4f, 9f); _time = 0f; // Молнии.
            CurrentAmbient = _baseAmbientColor; CurrentSunColor = _baseSunColor; CurrentSunIntensity = _baseSunIntensity; // Палитра.
            SolarShadowsEnabled = true; // Резкие солнечные тени снова включены в спокойную погоду.
            StormDensity = CalmFogDensity; StormFogColor = CalmFogColor; // Спокойная дымка.
            ApplyGlobalFog(0f, 0f, out _, out _); // Глобальный туман: спокойная дымка (fog=true, Exp2).
            if (_world != null) _world.RestoreBaseLighting(); // Возвращаем обычный свет.
        }

        // v0.57: плотность Exp2-тумана по визуальной интенсивности бури (0 — спокойная дымка, 1 — пик 0.27).
        public static float FogDensityFor(float visual01) => Mathf.Lerp(CalmFogDensity, StormFogDensityPeak, Mathf.Clamp01(visual01));
        // v0.57: цвет мглы по визуальной интенсивности бури: спокойный стальной → плотный тёмно-сине-серый (0.11, 0.16, 0.24).
        public static Color FogColorFor(float visual01, float flash = 0f)
        {
            float v = Mathf.Clamp01(visual01); // 0..1.
            Color c = Color.Lerp(CalmFogColor, StormFogColorPeak, Mathf.SmoothStep(0f, 1f, v)); // Плавный переход палитры.
            c += new Color(0.04f, 0.055f, 0.08f) * (Mathf.Clamp01(flash) * v); // Вспышка молнии чуть подсвечивает мглу.
            c.a = 1f; return c; // Непрозрачный цвет.
        }
        // v0.57: единое глобальное применение тумана бури (RenderSettings) — без условий «в салоне/снаружи».
        public static void ApplyGlobalFog(float visual01, float flash, out float density, out Color color)
        {
            density = FogDensityFor(visual01); color = FogColorFor(visual01, flash); // Значения на этот кадр.
            RenderSettings.fog = true; // Туман включён всегда (и в салоне, и на улице, и для всех основных камер).
            RenderSettings.fogMode = FogMode.ExponentialSquared; // Строго Exp2.
            RenderSettings.fogColor = color; // Тёмно-сине-серая мгла.
            RenderSettings.fogDensity = density; // 0.0056 (спокойно) → 0.27 (пик).
            RenderSettings.fogStartDistance = 0f; RenderSettings.fogEndDistance = 0f; // Для Exp2 не используются.
        }
        // v0.57: практическая дальность видимости (м), где Exp2-туман скрывает ~80% объекта при данной плотности.
        public static float VisibilityMetersFor(float density) => density > 0.0001f ? Mathf.Sqrt(Mathf.Log(1f / (1f - StormFogVisibilityOpacity))) / density : 999f;

        // Принудительный запуск пика бури (тесты/события/быстрый тест); seconds <= 0 — стандартный пик 2.5 минуты.
        public void ForceStorm(float seconds = 0f)
        {
            if (seconds <= 0f) seconds = StormPeakSeconds; // Стандартная длительность пика.
            StormActive = true; _stormPeakStart = _expeditionTime; _stormTimeLeft = Mathf.Max(1f, seconds); _stormWarned = true; // Пик активен.
            _nextStormAt = _expeditionTime + StormIntervalSeconds; // Следующий пик — через интервал от начала текущего.
            StormIntensity = Mathf.Max(StormIntensity, 0.5f); // Быстрый вход радиации.
            StormVisual = Mathf.Max(StormVisual, 0.85f); // Быстрый вход визуала для тестов/событий.
            if (_world != null && _world.UI != null) _world.UI.Toast("ПЛАНЕТАРНАЯ БУРЯ! Открытые бронешторки пропускают радиацию в салон — закройте их (E).", 5f); // Предупреждение.
        }

        // Кнопка/клавиша быстрого теста: мгновенно запускает полноценный пик бури на стандартную длительность.
        [ContextMenu("Быстрый тест: запустить лунную бурю")]
        public void QuickTestStorm()
        {
            ForceStorm(StormPeakSeconds); // Полный пик.
            if (_world != null && _world.UI != null) _world.UI.Toast("Быстрый тест: лунная радиационная буря запущена (F9 / контекстное меню).", 4f); // Подсказка.
        }

        // Принудительная вспышка молнии (для тестов/событий). На Низком/Среднем динамические молнии отключены.
        public bool TriggerLightning()
        {
            if (!EnvironmentQuality.Current.StormLightning) return false; // На Low/Medium молнии отключены.
            LightningFlash = 1f; LightningCount++; return true; // Вспышка.
        }

        // Главный тик расписания и атмосферы (вызывается из WorldBootstrap.UpdateStorm каждый кадр).
        public void Tick(float dt)
        {
            // Быстрый тест с клавиатуры (F9 по умолчанию).
            if (quickTestKey != Key.None && Keyboard.current != null && Keyboard.current[quickTestKey].wasPressedThisFrame) QuickTestStorm(); // Мгновенный пик.
            if (dt <= 0f) return; // Пауза — таймеры стоят.
            _time += dt; // Локальное время атмосферы.
            _expeditionTime += dt; // Время экспедиции (детерминированное расписание для мультиплеера).
            if (StormActive) // Идёт пик.
            {
                _stormTimeLeft -= dt; // Тикает длительность пика.
                if (_stormTimeLeft <= 0f) // Пик закончился — начинается плавное стихание.
                {
                    StormActive = false; _stormTimeLeft = 0f; _nextStormAt = _stormPeakStart + StormIntervalSeconds; _stormWarned = false; // Следующий пик ровно через интервал от начала этого.
                    if (_world != null && _world.UI != null) _world.UI.Toast("Буря стихла. Можно открыть бронешторки для обзора.", 4f); // Тост.
                }
            }
            else // Спокойно или фаза приближения.
            {
                float until = _nextStormAt - _expeditionTime; // Секунд до пика.
                if (!_stormWarned && until <= StormWarningLead && until > 0f) // За 45–60 с до пика.
                {
                    _stormWarned = true; // Показываем один раз.
                    if (_world != null && _world.UI != null) _world.UI.Toast($"Приближается планетарная буря! До начала ~{Mathf.CeilToInt(until)} с. Закройте все бронешторки окон (E) и дверь фургона.", 5f); // Тост.
                }
                if (until <= 0f) // Пик начинается.
                {
                    StormActive = true; _stormPeakStart = _expeditionTime; _stormTimeLeft = StormPeakSeconds; _nextStormAt = _expeditionTime + StormIntervalSeconds; // Активен 2–3 минуты.
                    StormVisual = Mathf.Max(StormVisual, 0.55f); StormIntensity = Mathf.Max(StormIntensity, 0.35f); // Плавный, но быстрый вход.
                    if (_world != null && _world.UI != null) _world.UI.Toast("ПЛАНЕТАРНАЯ БУРЯ! Открытые бронешторки пропускают радиацию в салон. Закройте их (E).", 6f); // Тост.
                }
            }
            // Радиационная интенсивность (семантика сохранена: растёт в пике, спадает после него).
            StormIntensity = Mathf.MoveTowards(StormIntensity, StormActive ? 1f : 0f, dt / (StormActive ? 2.5f : 3.5f)); // Плавный вход/выход.
            // Фаза приближения и визуальная интенсивность (подход → пик → плавное стихание).
            float untilNow = _nextStormAt - _expeditionTime; // Секунд до пика.
            bool warning = !StormActive && untilNow > 0f && untilNow <= StormWarningLead; // Фаза приближения.
            Approach01 = warning ? Mathf.Clamp01(1f - untilNow / StormWarningLead) : 0f; // 0 → 1 к пику.
            float visualTarget = StormActive ? 1f : (warning ? Mathf.Lerp(0.06f, 0.38f, Approach01) : 0f); // Цель визуала.
            float visualRate = StormActive ? 3.5f : (warning ? 5f : StormFadeSeconds); // Скорость плавного входа/стихания.
            StormVisual = Mathf.MoveTowards(StormVisual, visualTarget, dt / visualRate); // Плавно.
            // Порывы ветра: медленная волна + быстрый порывистый шум.
            Gust01 = Mathf.Clamp01(0.55f + 0.45f * Mathf.Sin(_time * 0.63f + Mathf.Sin(_time * 0.19f) * 2.1f) + 0.12f * Mathf.Sin(_time * 2.4f)); // 0..1.
            WindStrength01 = Mathf.Clamp01(StormVisual * (0.55f + 0.45f * Gust01)); // Ветер усиливается на пике и порывах.
            float wa = 0.55f + _time * 0.06f + Mathf.Sin(_time * 0.17f) * 0.8f; // Медленно вращающееся направление.
            WindDirection = new Vector3(Mathf.Cos(wa), 0f, Mathf.Sin(wa)).normalized; // Горизонтальный ветер.
            // Тряска камеры: лёгкая высокочастотная вибрация + низкочастотный порыв; в кабине мягче.
            bool inVan = _world != null && _world.Player != null && (_world.Player.Mode == PlayerMode.InVan || _world.Player.Mode == PlayerMode.Driving); // Игрок в броневике.
            CameraShakeAmplitude = Mathf.Clamp01(StormVisual * (0.45f + 0.55f * Gust01)) * (inVan ? 0.55f : 1f); // Амплитуда 0..1.
            float st = _time * 16f; // Быстрая фаза.
            float nx = (Mathf.PerlinNoise(st, 1.3f) - 0.5f) * 2f, ny = (Mathf.PerlinNoise(st * 1.13f, 4.7f) - 0.5f) * 2f; // Шум смещения.
            float rx = (Mathf.PerlinNoise(st * 0.81f, 7.1f) - 0.5f) * 2f, ry = (Mathf.PerlinNoise(st * 0.93f, 2.9f) - 0.5f) * 2f, rz = (Mathf.PerlinNoise(st * 0.71f, 5.5f) - 0.5f) * 2f; // Шум доворота.
            CameraShakePos = new Vector3(nx, ny, 0f) * (0.026f * CameraShakeAmplitude); // Локальное смещение, м.
            CameraShakeEuler = new Vector3(rx * 0.42f, ry * 0.34f, rz * 0.58f) * CameraShakeAmplitude; // Локальный доворот, град.
            // Вспышки молний: только на Высоком/Ультра и только в плотной фазе бури.
            LightningFlash = Mathf.MoveTowards(LightningFlash, 0f, dt / 0.30f); // Затухание вспышки (~0.3 с).
            bool lightningAllowed = EnvironmentQuality.Current.StormLightning; // По пресету качества.
            if (lightningAllowed && StormVisual > 0.55f) // Молнии в пылевых облаках на пике.
            {
                _lightningTimer -= dt; // Тикает таймер.
                if (_lightningTimer <= 0f) { TriggerLightning(); _lightningTimer = UnityEngine.Random.Range(3.2f, 8.5f); } // Редкая вспышка.
            }
            else { _lightningTimer = Mathf.Max(_lightningTimer, 2.5f); if (!lightningAllowed) LightningFlash = 0f; } // На Low/Medium — без молний.
            // Освещение и палитра (v0.57): тёмная холодная серость вместо солнечного дня — и в салоне, и снаружи.
            float v = Mathf.Clamp01(StormVisual); // Визуальная интенсивность.
            float flash = LightningFlash; // Вспышка.
            Color sunColor = Color.Lerp(_baseSunColor, StormSunColor, v); // Холодный приглушённый сине-серый свет.
            float peakSun = Mathf.Clamp(_baseSunIntensity * StormSunIntensityFactor, StormSunIntensityMin, StormSunIntensityMax); // 0.15–0.25 (≈0.205).
            float sunIntensity = Mathf.Lerp(_baseSunIntensity, peakSun, v) * (1f + flash * 0.05f); // На пике ~0.205 + лёгкая вспышка.
            Color ambient = Color.Lerp(_baseAmbientColor, StormAmbientColor, v) + new Color(0.03f, 0.04f, 0.055f) * (flash * v); // На пике (0.14, 0.19, 0.28).
            float fill = Mathf.Lerp(_baseFillIntensity, _baseFillIntensity * 0.20f, v); // Заполняющий свет приглушён.
            float skyExposure = Mathf.Lerp(_baseSkyExposure, 0.02f, v) + flash * 0.04f; // Небо почти погашено в бурю — яркий горизонт не просвечивает.
            bool shadowsOff = v > 0.35f; // Резкие солнечные тени на пике бури отключаются.
            SolarShadowsEnabled = !shadowsOff; // Публичное состояние для тестов/отладки.
            CurrentAmbient = ambient; CurrentSunColor = sunColor; CurrentSunIntensity = sunIntensity; // Состояние для тестов.
            ApplyGlobalFog(v, flash, out float stormDensity, out Color stormFogColor); // v0.57: глобальная стена мглы (одинаково в салоне и снаружи).
            StormDensity = stormDensity; StormFogColor = stormFogColor; // Текущее состояние мглы для тестов/камеры радара.
            if (_world != null) _world.ApplyStormLighting(sunColor, sunIntensity, ambient, fill, skyExposure, v, shadowsOff); // Применяем свет/небо к сцене.
        }

        // Сила ветра для пешего игрока в точке (у броневика — аэродинамическая тень, в открытом поле — полная).
        public float WindStrengthFor(Vector3 pos)
        {
            float shelter = 1f; // По умолчанию открытое поле.
            if (_world != null && _world.Van != null) // Есть броневик.
            {
                float dv = Vector3.Distance(pos, _world.Van.transform.position); // Расстояние до машины.
                if (dv <= 5.5f) return 0f; // Вплотную к корпусу/ступеням — аэродинамическая тень (не сдувает с трапа).
                shelter = Mathf.Clamp01((dv - 5.5f) / 6.5f); // С 5,5 до 12 м ветер плавно выходит на полную силу.
            }
            return WindStrength01 * shelter; // Итоговая сила 0..1.
        }

        // Скорость сноса ветром для пешего игрока в точке, м/с.
        public float WindPushSpeedFor(Vector3 pos) => WindStrengthFor(pos) * 2.4f;

        // ——— Сетевая синхронизация времени бури в мультиплеере ———
        // Хост рассылает снимок состояния; клиенты применяют его, чтобы фазы и таймеры совпадали у всех игроков.
        public StormNetworkState CaptureNetworkState()
        {
            return new StormNetworkState // Снимок для отправки клиентам.
            {
                expeditionTime = _expeditionTime, nextStormAt = _nextStormAt, stormPeakStart = _stormPeakStart, // Таймеры.
                stormActive = StormActive, stormTimeLeft = _stormTimeLeft, stormIntensity = StormIntensity, stormVisual = StormVisual // Фаза и интенсивность.
            };
        }

        // Применяет снимок состояния от хоста (сетевая синхронизация времени бури).
        public void ApplyNetworkState(StormNetworkState state)
        {
            _expeditionTime = state.expeditionTime; _nextStormAt = state.nextStormAt; _stormPeakStart = state.stormPeakStart; // Таймеры хоста.
            StormActive = state.stormActive; _stormTimeLeft = Mathf.Max(0f, state.stormTimeLeft); // Фаза пика.
            StormIntensity = Mathf.Clamp01(state.stormIntensity); StormVisual = Mathf.Clamp01(state.stormVisual); // Интенсивности.
            _stormWarned = StormActive || (_nextStormAt > _expeditionTime && (_nextStormAt - _expeditionTime) <= StormWarningLead); // Флаг предупреждения.
            if (!StormActive) _stormWarned = false; // В спокойной фазе предупреждение покажем по расписанию.
        }

        // Совместимое имя для внешних сетевых вызовов: синхронизировать только время экспедиции хоста.
        public void SyncStormTimeFromHost(float hostExpeditionTime)
        {
            float shift = hostExpeditionTime - _expeditionTime; // Сдвиг времени.
            _expeditionTime = hostExpeditionTime; // Время хоста.
            _nextStormAt += shift; // Расписание сдвигается вместе со временем (детерминированно).
            if (StormActive) _stormPeakStart += shift; // Начало текущего пика.
        }
    }
}
