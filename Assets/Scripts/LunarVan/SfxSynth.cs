using System; // Func.
using System.Collections.Generic; // Dictionary.
using UnityEngine; // AudioClip, AudioSource, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Тип поверхности под ногами для системы шагов.</summary>
    public enum SurfaceType { Regolith = 0, Metal = 1, VanInterior = 2 }

    /// <summary>Идентификаторы процедурных звуковых эффектов.</summary>
    public enum SfxId
    {
        UiOpen, UiClose, UiClick, CraftOpen, CraftClose, // Интерфейс и инвентарь.
        FootstepRegolith, FootstepMetal, FootstepVan, // Шаги.
        EngineLoop, SuspensionLoop, StairsServo, Shutter, // Броневик.
        StormWarningWind, StormRoar, StormDust, StormSand, // Слои лунной бури.
        ToggleClick, HermeticBeep, GeigerTick, GeneratorCharge, FuseReset, QuirkZap // Приборка/энергосистема/сбои (v0.17).
    }

    /// <summary>
    /// Процедурный синтез SFX и проигрывание интерфейсных/пространственных звуков через MainAudioMixer (группа SFX).
    /// UI-звуки — локальные двухмерные (не реплицируются в мультиплеере); пространственные звуки — 3D (spatialBlend = 1).
    /// </summary>
    public static class Sfx
    {
        const int Rate = 22050; // Частота дискретизации процедурных клипов.

        // --- Публичная статистика (для тестов/отладки) ---
        public static int UiPlayCount { get; private set; } // Сколько раз проигран UI-звук.
        public static int SpatialPlayCount { get; private set; } // Сколько раз создан пространственный одноразовый звук.
        public static SfxId LastUiId { get; private set; } // Последний UI-звук.
        public static SfxId LastSpatialId { get; private set; } // Последний пространственный звук.

        static readonly Dictionary<SfxId, AudioClip> Singles = new Dictionary<SfxId, AudioClip>(); // Одиночные клипы.
        static readonly Dictionary<SurfaceType, AudioClip[]> Footsteps = new Dictionary<SurfaceType, AudioClip[]>(); // Вариации шагов.
        static AudioSource _uiSource; // Глобальный 2D-источник UI-звуков (локальный для клиента).

        // Глобальный UI-источник (2D, группа SFX); переживает загрузку сцен.
        public static AudioSource UiAudioSource => GetUiSource(); // Публичный доступ к локальному UI-источнику (тесты/отладка).

        static AudioSource GetUiSource()
        {
            if (_uiSource != null) return _uiSource; // Уже есть.
            GameObject go = GameObject.Find("GlobalSfx"); // Ищем существующий объект.
            if (go == null) { go = new GameObject("GlobalSfx"); UnityEngine.Object.DontDestroyOnLoad(go); } // Создаём постоянный объект.
            _uiSource = go.GetComponent<AudioSource>(); if (_uiSource == null) _uiSource = go.AddComponent<AudioSource>(); // Компонент.
            _uiSource.playOnAwake = false; _uiSource.loop = false; _uiSource.spatialBlend = 0f; _uiSource.dopplerLevel = 0f; // 2D, чётко от игрока.
            AudioManager.Route(_uiSource, AudioChannel.Sfx); // Группа SFX.
            return _uiSource; // Готово.
        }

        // Проигрывает локальный UI-звук (инвентарь, крафт, слоты) — тихий, приглушённый, только для этого клиента.
        public static void PlayUi(SfxId id, float volume = 0.55f, float pitch = 1f)
        {
            AudioClip clip = GetOne(id); if (clip == null) return; // Нет клипа.
            AudioSource s = GetUiSource(); if (s == null) return; // Нет источника.
            s.pitch = Mathf.Clamp(pitch, 0.7f, 1.3f); // Высота (для UI почти без разброса).
            s.PlayOneShot(clip, Mathf.Clamp01(volume)); // Играем в группе SFX.
            UiPlayCount++; LastUiId = id; // Счётчики.
        }

        // Создаёт одноразовый пространственный звук (3D, spatialBlend = 1.0, группа SFX) в точке pos.
        // Используется для шторок, трапа и шагов других игроков в мультиплеере.
        public static AudioSource PlaySpatial(SfxId id, Vector3 pos, float volume = 0.8f, float pitch = 1f, float minDist = 1.5f, float maxDist = 30f, Transform parent = null, float pitchJitter = 0.03f)
        {
            AudioClip clip = GetOne(id); if (clip == null) return null; // Нет клипа.
            GameObject go = new GameObject("Sfx_" + id); // Объект звука.
            if (parent != null) go.transform.SetParent(parent, false); // Родитель (например, модель удалённого игрока).
            go.transform.position = pos; // Позиция в мире.
            AudioSource s = go.AddComponent<AudioSource>(); // Источник.
            s.playOnAwake = false; s.loop = false; s.spatialBlend = 1f; // Полностью 3D.
            s.rolloffMode = AudioRolloffMode.Logarithmic; s.minDistance = Mathf.Max(0.1f, minDist); s.maxDistance = Mathf.Max(minDist + 0.1f, maxDist); s.dopplerLevel = 0f; s.spread = 25f; // Пространственные параметры.
            s.clip = clip; s.volume = Mathf.Clamp01(volume); s.pitch = Mathf.Clamp(pitch + UnityEngine.Random.Range(-pitchJitter, pitchJitter), 0.5f, 2f); // Громкость/высота.
            AudioManager.Route(s, AudioChannel.Sfx); // Группа SFX.
            s.Play(); // Играем.
            SfxAutoDestroy.AutoDestroy(go, clip.length / Mathf.Max(0.1f, Mathf.Abs(s.pitch)) + 0.15f); // Удаляем после окончания.
            SpatialPlayCount++; LastSpatialId = id; // Счётчики.
            return s; // Для тестов/отладки.
        }

        // Возвращает случайную вариацию шага для поверхности.
        public static AudioClip RandomFootstep(SurfaceType surface, out int variant)
        {
            AudioClip[] bank = GetFootsteps(surface); // Банк вариаций.
            variant = UnityEngine.Random.Range(0, bank.Length); // Случайная вариация.
            return bank[variant]; // Клип.
        }

        // Возвращает 4 вариации шагов для поверхности (ленивая генерация и кэш).
        public static AudioClip[] GetFootsteps(SurfaceType surface)
        {
            if (Footsteps.TryGetValue(surface, out AudioClip[] cached) && cached != null && cached.Length > 0) return cached; // Из кэша.
            AudioClip[] bank = new AudioClip[4]; // Четыре вариации.
            for (int i = 0; i < bank.Length; i++) // Генерируем каждую.
            {
                uint seed = (uint)(surface.GetHashCode() * 977 + i * 131 + 17); // Детерминированный сид.
                if (surface == SurfaceType.Regolith) bank[i] = BuildRegolithStep(seed); // Рыхлый реголит.
                else if (surface == SurfaceType.Metal) bank[i] = BuildMetalStep(seed); // Металл (ступени/площадки).
                else bank[i] = BuildVanStep(seed); // Резиновый настил кабины.
            }
            Footsteps[surface] = bank; // В кэш.
            return bank; // Готово.
        }

        // Возвращает одиночный клип по идентификатору (ленивая генерация и кэш).
        public static AudioClip GetOne(SfxId id)
        {
            if (Singles.TryGetValue(id, out AudioClip cached) && cached != null) return cached; // Из кэша.
            AudioClip clip = BuildSingle(id); // Генерируем.
            if (clip != null) Singles[id] = clip; // В кэш.
            return clip; // Готово.
        }

        static AudioClip BuildSingle(SfxId id)
        {
            switch (id) // По идентификатору.
            {
                case SfxId.UiOpen: return BuildUiOpen(); // Открытие инвентаря.
                case SfxId.UiClose: return BuildUiClose(); // Закрытие инвентаря.
                case SfxId.UiClick: return BuildUiClick(); // Щелчок слота.
                case SfxId.CraftOpen: return BuildCraftOpen(); // Открытие окна крафта.
                case SfxId.CraftClose: return BuildCraftClose(); // Закрытие окна крафта.
                case SfxId.EngineLoop: return BuildEngineLoop(); // Двигатель броневика.
                case SfxId.SuspensionLoop: return BuildSuspensionLoop(); // Подвеска броневика.
                case SfxId.StairsServo: return BuildStairsServo(); // Сервопривод трапа.
                case SfxId.Shutter: return BuildShutter(); // Бронешторка окна.
                case SfxId.StormWarningWind: return BuildStormWarningWind(); // Нарастающий ветер в фазе предупреждения.
                case SfxId.StormRoar: return BuildStormRoar(); // Основной рёв бури.
                case SfxId.StormDust: return BuildStormDust(); // Свист пыли.
                case SfxId.StormSand: return BuildStormSand(); // Скрежет песка по обшивке.
                case SfxId.ToggleClick: return BuildToggleClick(); // Щелчок физического тумблера.
                case SfxId.HermeticBeep: return BuildHermeticBeep(); // Тихий писк индикатора герметичности.
                case SfxId.GeigerTick: return BuildGeigerTick(); // Треск счётчика Гейгера.
                case SfxId.GeneratorCharge: return BuildGeneratorCharge(); // Энергетическая подпитка от кристалла.
                case SfxId.FuseReset: return BuildFuseReset(); // Сброс предохранителей/перезапуск.
                case SfxId.QuirkZap: return BuildQuirkZap(); // Короткий электрический сбой/искра.
                default: return null; // Неизвестный id.
            }
        }

        // ---------- Общие утилиты синтеза ----------
        static float White(ref uint s) { s = s * 1664525u + 1013904223u; return ((s >> 9) & 0xFFFF) / 32767.5f - 1f; } // Белый шум -1..1.

        // Создаёт клип длительностью seconds из функции sample(t); для петель — кроссфейд хвоста в начало (бесшовная петля).
        static AudioClip Build(string name, float seconds, Func<float, float> sample, bool loop = false)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(seconds * Rate)); // Сэмплов.
            if (!loop) // Обычный клип.
            {
                float[] data = new float[n]; // Буфер.
                for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(sample(i / (float)Rate), -0.95f, 0.95f); // Заполняем.
                int fade = Mathf.Min(n / 8, Rate / 200); // Микро-фейды от щелчков (5 мс).
                for (int i = 0; i < fade; i++) { float k = i / (float)fade; data[i] *= k; data[n - 1 - i] *= k; } // Сглаживаем края.
                AudioClip clip = AudioClip.Create(name, n, 1, Rate, false); clip.SetData(data, 0); return clip; // Готовый клип.
            }
            int fadeLen = Mathf.Min(n / 4, Rate / 2); // Длина кроссфейда петли (0.5 с).
            float[] loopData = new float[n]; // Буфер петли.
            for (int i = 0; i < n + fadeLen; i++) // Пишем с запасом хвоста.
            {
                float v = Mathf.Clamp(sample(i / (float)Rate), -0.95f, 0.95f); // Сэмпл.
                if (i < fadeLen) loopData[i] = v * (i / (float)fadeLen); // Начало: нарастание.
                else if (i < n) loopData[i] = v; // Основная часть.
                if (i >= n) { int idx = i - n; if (idx < fadeLen) loopData[idx] += v * (1f - idx / (float)fadeLen); } // Хвост плавно вливается в начало.
            }
            AudioClip loopClip = AudioClip.Create(name, n, 1, Rate, false); loopClip.SetData(loopData, 0); return loopClip; // Готово.
        }

        // ---------- Интерфейс ----------
        static AudioClip BuildUiOpen() // Мягкий пневматический клик + короткий сервопривод (приглушённый, без резких частот).
        {
            uint ns = 101; float lp = 0f; // Шум и фильтр.
            return Build("UiOpen", 0.26f, t =>
            {
                float env = Mathf.Clamp01(t / 0.012f) * Mathf.Exp(-t * 10f); // Мягкая атака и спад.
                lp += (White(ref ns) - lp) * 0.07f; // Сильно сглаженный шум (пневматика).
                float servo = Mathf.Sin(2f * Mathf.PI * (150f - 45f * t) * t) * 0.22f + Mathf.Sin(2f * Mathf.PI * 228f * t) * 0.07f; // Низкий сервопривод.
                float air = lp * 0.55f * Mathf.Exp(-Mathf.Pow((t - 0.07f) / 0.06f, 2f)); // Мягкий выдох пневматики.
                return (servo * env + air + Mathf.Sin(2f * Mathf.PI * 86f * t) * 0.16f * env) * 0.62f; // Итог.
            });
        }

        static AudioClip BuildUiClose()
        {
            uint ns = 202; float lp = 0f;
            return Build("UiClose", 0.22f, t =>
            {
                float env = Mathf.Clamp01(t / 0.01f) * Mathf.Exp(-t * 12f); // Короткий спад.
                lp += (White(ref ns) - lp) * 0.08f; // Мягкий шум.
                float thunk = Mathf.Sin(2f * Mathf.PI * (118f - 38f * t) * t) * 0.24f + Mathf.Sin(2f * Mathf.PI * 182f * t) * 0.07f; // Приглушённый щелчок защёлки.
                float air = lp * 0.35f * Mathf.Exp(-t * 26f); // Пневматический остаток.
                return (thunk * env + air) * 0.6f;
            });
        }

        static AudioClip BuildUiClick() // Лёгкий мягкий щелчок (для слотов/кнопок).
        {
            uint ns = 303; float lp = 0f;
            return Build("UiClick", 0.075f, t =>
            {
                lp += (White(ref ns) - lp) * 0.18f;
                float tone = Mathf.Sin(2f * Mathf.PI * 520f * t) * 0.16f * Mathf.Exp(-t * 85f); // Мягкий тон.
                float tick = lp * 0.35f * Mathf.Exp(-t * 120f); // Короткий шумовой щелчок.
                return (tone + tick) * 0.72f;
            });
        }

        static AudioClip BuildCraftOpen() // Серводвигатель верстака/терминала (чуть длиннее инвентаря).
        {
            uint ns = 404; float lp = 0f;
            return Build("CraftOpen", 0.38f, t =>
            {
                float env = Mathf.Clamp01(t / 0.02f) * Mathf.Exp(-t * 4.2f) * Mathf.Clamp01((0.38f - t) / 0.05f); // Плавная огибающая.
                lp += (White(ref ns) - lp) * 0.06f;
                float f = 170f + 110f * Mathf.Clamp01(t / 0.28f); // Разгон сервопривода.
                float wobble = 1f + 0.006f * Mathf.Sin(2f * Mathf.PI * 24f * t);
                float servo = Mathf.Sin(2f * Mathf.PI * f * wobble * t) * 0.2f + Mathf.Sin(2f * Mathf.PI * f * 2f * t) * 0.05f; // Мотор.
                float air = lp * 0.4f; // Шелест.
                float stop = Mathf.Exp(-Mathf.Pow((t - 0.3f) / 0.03f, 2f)) * Mathf.Sin(2f * Mathf.PI * 95f * (t - 0.3f)) * 0.2f; // Мягкий останов.
                return (servo + air) * env * 0.8f + stop; // Итог.
            });
        }

        static AudioClip BuildCraftClose()
        {
            uint ns = 505; float lp = 0f;
            return Build("CraftClose", 0.32f, t =>
            {
                float env = Mathf.Clamp01(t / 0.02f) * Mathf.Exp(-t * 5f) * Mathf.Clamp01((0.32f - t) / 0.05f);
                lp += (White(ref ns) - lp) * 0.07f;
                float f = 270f - 110f * Mathf.Clamp01(t / 0.24f); // Замедление.
                float servo = Mathf.Sin(2f * Mathf.PI * f * t) * 0.19f + Mathf.Sin(2f * Mathf.PI * f * 2f * t) * 0.05f;
                float latch = Mathf.Sin(2f * Mathf.PI * 105f * Mathf.Max(0f, t - 0.2f)) * 0.22f * Mathf.Exp(-Mathf.Max(0f, t - 0.2f) * 28f) * (t > 0.2f ? 1f : 0f); // Мягкая защёлка в конце.
                return (servo + lp * 0.35f) * env * 0.78f + latch;
            });
        }

        // ---------- Шаги ----------
        static AudioClip BuildRegolithStep(uint seed) // Мягкий хрустящий шаг по рыхлому реголиту и мелкой гальке.
        {
            uint s = seed; float lp = 0f, lp2 = 0f;
            return Build("StepRegolith", 0.24f, t =>
            {
                float n = White(ref s); lp += (n - lp) * 0.24f; lp2 += (lp - lp2) * 0.55f; // Два сглаженных слоя шума (хруст).
                float crunchEnv = Mathf.Exp(-t * 19f) * (0.65f + 0.35f * Mathf.Exp(-Mathf.Pow((t - 0.055f) / 0.03f, 2f))); // Основной хруст + мелкая галька.
                float thump = Mathf.Sin(2f * Mathf.PI * (88f - 40f * t) * t) * 0.32f * Mathf.Exp(-t * 30f); // Мягкий удар ноги.
                float attack = Mathf.Clamp01(t / 0.006f); // Атака.
                return ((lp - lp2 * 0.35f) * crunchEnv * 1.15f + thump) * attack * 0.66f;
            });
        }

        static AudioClip BuildMetalStep(uint seed) // Звонкий металлический шаг с лязгом (ступени, площадки, конструкции).
        {
            uint s = seed; float r1 = 0.94f + ((seed >> 3) & 15) / 100f, r2 = 0.92f + ((seed >> 7) & 15) / 100f; // Небольшая расстройка.
            float[] freqs = { 430f * r1, 930f * r2, 1620f * r1, 2480f * r2 }; float[] decays = { 15f, 22f, 30f, 42f }; float[] amps = { 0.34f, 0.26f, 0.16f, 0.09f }; // Металлические партиалы.
            return Build("StepMetal", 0.32f, t =>
            {
                float clank = 0f; for (int k = 0; k < freqs.Length; k++) clank += Mathf.Sin(2f * Mathf.PI * freqs[k] * t + k) * amps[k] * Mathf.Exp(-t * decays[k]); // Звон.
                float click = White(ref s) * 0.45f * Mathf.Exp(-t * 120f); // Удар подошвы.
                float thock = Mathf.Sin(2f * Mathf.PI * 155f * t) * 0.24f * Mathf.Exp(-t * 34f); // Короткий низ.
                return (clank + click + thock) * Mathf.Clamp01(t / 0.003f) * 0.62f;
            });
        }

        static AudioClip BuildVanStep(uint seed) // Глухой приглушённый шаг по резиновому настилу кабины (дополнительно LowPass + реверб в FootstepSystem).
        {
            uint s = seed; float lp = 0f;
            return Build("StepVan", 0.19f, t =>
            {
                lp += (White(ref s) - lp) * 0.05f; // Очень мягкий шум.
                float thud = Mathf.Sin(2f * Mathf.PI * (72f - 22f * t) * t) * 0.45f * Mathf.Exp(-t * 28f); // Низкий глухой удар.
                float mat = lp * 0.75f * Mathf.Exp(-t * 26f); // Резиновый настил.
                return (thud + mat) * Mathf.Clamp01(t / 0.006f) * 0.6f;
            });
        }

        // ---------- Броневик ----------
        static AudioClip BuildEngineLoop() // Ровный низкочастотный гул двигателя (петля 2.4 с).
        {
            uint s = 777; float lp = 0f;
            return Build("EngineLoop", 2.4f, t =>
            {
                float n = White(ref s); lp += (n - lp) * 0.025f; // Низкочастотный шум.
                float pulses = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 24f * t), 2f); // Импульсы 24 Гц.
                float bass = Mathf.Sin(2f * Mathf.PI * 48f * t) * 0.28f + Mathf.Sin(2f * Mathf.PI * 96f * t) * 0.12f; // Основной тон и обертон.
                float diesel = Mathf.Sin(2f * Mathf.PI * 144f * t) * 0.05f * pulses; // Клацанье.
                return (bass * (0.55f + 0.45f * pulses) + diesel + lp * 0.9f) * 0.55f;
            }, true);
        }

        static AudioClip BuildSuspensionLoop() // Скрип/дребезг подвески (петля 2 с).
        {
            uint s = 888; float lp = 0f;
            return Build("SuspensionLoop", 2.0f, t =>
            {
                lp += (White(ref s) - lp) * 0.06f;
                float wobble = Mathf.Sin(2f * Mathf.PI * 1.5f * t) * 0.5f + 0.5f; // Медленное покачивание.
                float creak = Mathf.Sin(2f * Mathf.PI * (92f + 14f * wobble) * t) * 0.16f * (0.4f + 0.6f * wobble); // Скрип.
                float rattle = lp * 0.65f * (0.25f + 0.75f * Mathf.Abs(Mathf.Sin(2f * Mathf.PI * 3f * t))); // Дребезг.
                return (creak + rattle) * 0.55f;
            }, true);
        }

        static AudioClip BuildStairsServo() // Выдвижение/складывание трапа: мотор + пневматика + мягкий стоп.
        {
            uint s = 999; float lp = 0f;
            return Build("StairsServo", 0.95f, t =>
            {
                float env = Mathf.Clamp01(t / 0.04f) * Mathf.Clamp01((0.95f - t) / 0.08f); // Общая огибающая.
                lp += (White(ref s) - lp) * 0.12f;
                float f = t < 0.62f ? Mathf.Lerp(185f, 310f, t / 0.62f) : Mathf.Lerp(310f, 220f, (t - 0.62f) / 0.33f); // Разгон и торможение.
                float vib = 1f + 0.012f * Mathf.Sin(2f * Mathf.PI * 31f * t);
                float motor = Mathf.Sin(2f * Mathf.PI * f * vib * t) * 0.18f + Mathf.Sin(2f * Mathf.PI * f * 2f * t) * 0.06f + Mathf.Sin(2f * Mathf.PI * f * 3f * t) * 0.025f; // Мотор.
                float hiss = lp * 0.6f * Mathf.Exp(-Mathf.Pow((t - 0.08f) / 0.08f, 2f)) + lp * 0.35f * Mathf.Exp(-Mathf.Pow((t - 0.74f) / 0.1f, 2f)); // Пневматика.
                float stop = t > 0.82f ? Mathf.Sin(2f * Mathf.PI * 78f * (t - 0.82f)) * 0.3f * Mathf.Exp(-(t - 0.82f) * 34f) : 0f; // Мягкий стоп.
                return (motor + hiss) * env * 0.8f + stop;
            });
        }

        static AudioClip BuildShutter() // Бронешторка окна: скольжение металла + лязг защёлки.
        {
            uint s = 1212; float lp = 0f;
            return Build("Shutter", 0.4f, t =>
            {
                float slide = Mathf.Clamp01(t / 0.03f) * Mathf.Clamp01((0.3f - t) / 0.08f); // Скольжение 0..0.3 c.
                lp += (White(ref s) - lp) * 0.3f;
                float scrape = lp * 0.5f * slide * (0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * 46f * t)); // Металлический скрип.
                float latch = 0f; if (t > 0.24f) { float dt = t - 0.24f; latch = (Mathf.Sin(2f * Mathf.PI * 690f * dt) * 0.3f + Mathf.Sin(2f * Mathf.PI * 1320f * dt) * 0.22f + Mathf.Sin(2f * Mathf.PI * 2050f * dt) * 0.12f) * Mathf.Exp(-dt * 30f); } // Лязг.
                return (scrape + latch) * 0.65f;
            });
        }

        // ---------- Лунная буря ----------
        static AudioClip BuildStormWarningWind() // Нарастающий гул штормового ветра (фаза предупреждения): петля 5 с.
        {
            uint s = 1313; float lp = 0f, lp2 = 0f;
            return Build("StormWarningWind", 5f, t =>
            {
                float n = White(ref s); lp += (n - lp) * 0.035f; lp2 += (lp - lp2) * 0.12f; // Два слоя низкочастотного ветра.
                float gust = 0.55f + 0.25f * Mathf.Sin(2f * Mathf.PI * 0.4f * t) + 0.2f * Mathf.Sin(2f * Mathf.PI * 0.9f * t + 1.3f); // Порывы.
                float howl = Mathf.Sin(2f * Mathf.PI * 176f * t + 2.4f * Mathf.Sin(2f * Mathf.PI * 0.2f * t)) * 0.10f * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 0.3f * t)); // Протяжный вой.
                float air = lp2 * 0.8f + lp * 0.9f; // Ветер.
                return (air * gust + howl) * 0.62f;
            }, true);
        }

        static AudioClip BuildStormRoar() // Основной рёв бури: низкий гул + подтон (петля 5 с).
        {
            uint s = 1414; float lp = 0f, lp2 = 0f;
            return Build("StormRoar", 5f, t =>
            {
                float n = White(ref s); lp += (n - lp) * 0.02f; lp2 += (lp - lp2) * 0.25f; // Глубокий низ.
                float mod = 0.72f + 0.18f * Mathf.Sin(2f * Mathf.PI * 0.4f * t) + 0.10f * Mathf.Sin(2f * Mathf.PI * 1.4f * t + 0.7f); // Дыхание бури.
                float sub = Mathf.Sin(2f * Mathf.PI * 44f * t) * 0.30f + Mathf.Sin(2f * Mathf.PI * 66f * t) * 0.15f; // Инфранизкий гул.
                float roar = lp2 * 1.6f + lp * 1.2f; // Рёв.
                return (roar * mod + sub * (0.7f + 0.3f * mod)) * 0.72f;
            }, true);
        }

        static AudioClip BuildStormDust() // Свист пыли: высокочастотный «шелест» и свистящий тон (петля 4 с).
        {
            uint s = 1515; float lp = 0f, lp2 = 0f;
            return Build("StormDust", 4f, t =>
            {
                float n = White(ref s); lp += (n - lp) * 0.28f; lp2 += (lp - lp2) * 0.04f; // Полосовой шум (разность).
                float hiss = (lp - lp2) * 1.15f; // Пыль.
                float sweep = 0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * 0.5f * t); // Медленное завывание.
                float whistle = Mathf.Sin(2f * Mathf.PI * (690f + 90f * sweep) * t + 2.8f * Mathf.Sin(2f * Mathf.PI * 0.75f * t)) * 0.075f; // Свист.
                return (hiss * (0.55f + 0.45f * sweep) + whistle) * 0.72f;
            }, true);
        }

        static AudioClip BuildStormSand() // Скрежет песка по обшивке: зернистые частые щелчки и царапанье (петля 4 с).
        {
            uint s = 1616; float hp = 0f, lp = 0f;
            return Build("StormSand", 4f, t =>
            {
                float n = White(ref s); lp += (n - lp) * 0.5f; hp = n - lp; // Высокочастотная составляющая.
                float grain = Mathf.Abs(Mathf.Sin(2f * Mathf.PI * 37f * t + 3f * Mathf.Sin(2f * Mathf.PI * 5f * t))); // Зернистость.
                float hit = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * 11f * t)), 12f) * 0.6f; // Отдельные порывы песка.
                float env = 0.35f + 0.25f * Mathf.Sin(2f * Mathf.PI * 0.5f * t) + hit; // Наплывы.
                return (hp * grain * env * 0.9f + lp * 0.15f) * 0.55f;
            }, true);
        }

        // ---------- Приборная панель, энергосистема и сбои (v0.17) ----------
        static AudioClip BuildToggleClick() // Чёткий механический щелчок тумблера (SFX, 3D на приборке).
        {
            uint s = 1717; float lp = 0f;
            return Build("ToggleClick", 0.095f, t =>
            {
                lp += (White(ref s) - lp) * 0.35f; // Короткий щелчок контакта.
                float clack = lp * 0.55f * Mathf.Exp(-t * 95f); // Шумовой контакт.
                float body = (Mathf.Sin(2f * Mathf.PI * 820f * t) * 0.22f + Mathf.Sin(2f * Mathf.PI * 310f * t) * 0.18f) * Mathf.Exp(-t * 62f); // Металлический корпус.
                return (clack + body) * Mathf.Clamp01(t / 0.002f) * 0.8f;
            });
        }

        static AudioClip BuildHermeticBeep() // Тихий предупреждающий писк разгерметизации (короткий, приглушённый).
        {
            return Build("HermeticBeep", 0.20f, t =>
            {
                float env = Mathf.Clamp01(t / 0.012f) * Mathf.Clamp01((0.20f - t) / 0.04f); // Мягкие края.
                float f = t < 0.09f ? 880f : 740f; // Две ноты.
                float tone = Mathf.Sin(2f * Mathf.PI * f * t) * 0.16f + Mathf.Sin(2f * Mathf.PI * f * 2f * t) * 0.04f; // Тихий бип.
                return tone * env * 0.62f;
            });
        }

        static AudioClip BuildGeigerTick() // Одиночный сухой треск счётчика Гейгера.
        {
            uint s = 1818; float hp = 0f;
            return Build("GeigerTick", 0.055f, t =>
            {
                float n = White(ref s); hp = n - hp * 0.2f; // Высокочастотный щелчок.
                float click = (Mathf.Sin(2f * Mathf.PI * 2100f * t) * 0.28f + Mathf.Sin(2f * Mathf.PI * 3400f * t) * 0.16f) * Mathf.Exp(-t * 140f); // Резонанс трубки.
                float crackle = hp * 0.5f * Mathf.Exp(-t * 220f); // Сухой шум.
                return (click + crackle) * Mathf.Clamp01(t / 0.0015f) * 0.7f;
            });
        }

        static AudioClip BuildGeneratorCharge() // Энергетическая подпитка от кристалла: нарастающий холодный гул и шиммер.
        {
            uint s = 1919; float lp = 0f;
            return Build("GeneratorCharge", 0.95f, t =>
            {
                float env = Mathf.Clamp01(t / 0.05f) * Mathf.Clamp01((0.95f - t) / 0.18f); // Плавное нарастание/спад.
                float rise = Mathf.Clamp01(t / 0.6f); // Разгон частоты.
                float f = Mathf.Lerp(140f, 430f, rise); // Подъём тона.
                float hum = Mathf.Sin(2f * Mathf.PI * f * t) * 0.22f + Mathf.Sin(2f * Mathf.PI * f * 1.5f * t) * 0.10f + Mathf.Sin(2f * Mathf.PI * f * 2.01f * t) * 0.06f; // Гармоники.
                float shimmer = Mathf.Sin(2f * Mathf.PI * (920f + 180f * Mathf.Sin(2f * Mathf.PI * 7f * t)) * t) * 0.06f * rise; // Кристальный шиммер.
                lp += (White(ref s) - lp) * 0.18f; // Энергетический шум.
                float crackle = lp * 0.18f * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 16f * t)); // Потрескивание.
                return (hum + shimmer + crackle) * env * 0.72f;
            });
        }

        static AudioClip BuildFuseReset() // Сброс на щитке: щелчок реле, короткий перезапуск и подтверждающий тон.
        {
            uint s = 2020; float lp = 0f;
            return Build("FuseReset", 0.55f, t =>
            {
                float relay = t < 0.08f ? Mathf.Sin(2f * Mathf.PI * 240f * t) * 0.25f * Mathf.Exp(-t * 55f) + White(ref s) * 0.2f * Mathf.Exp(-t * 90f) : 0f; // Щелчок реле.
                float sweep = 0f; // Перезапуск.
                if (t > 0.10f && t < 0.34f) { float u = (t - 0.10f) / 0.24f; sweep = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(260f, 620f, u) * t) * 0.15f * Mathf.Sin(u * Mathf.PI); } // Короткий подъём.
                float ok = t > 0.36f ? Mathf.Sin(2f * Mathf.PI * 880f * (t - 0.36f)) * 0.14f * Mathf.Exp(-(t - 0.36f) * 14f) : 0f; // Тон «готово».
                lp += (White(ref s) - lp) * 0.2f; // Остаточный щелчок.
                return (relay + sweep + ok + lp * 0.05f * Mathf.Clamp01((0.55f - t) / 0.1f)) * 0.78f;
            });
        }

        static AudioClip BuildQuirkZap() // Короткий электрический сбой: треск статики и просадка тона.
        {
            uint s = 2121; float lp = 0f;
            return Build("QuirkZap", 0.30f, t =>
            {
                float env = Mathf.Clamp01(t / 0.006f) * Mathf.Clamp01((0.30f - t) / 0.08f); // Быстрая атака.
                float n = White(ref s); float hp = n - lp; lp += (n - lp) * 0.25f; // Искры.
                float gate = Mathf.Abs(Mathf.Sin(2f * Mathf.PI * 34f * t)) > 0.45f ? 1f : 0.15f; // Прерывистый треск.
                float buzz = Mathf.Sin(2f * Mathf.PI * (150f - 80f * t) * t) * 0.16f; // Просевший тон.
                return ((hp * 0.5f + lp * 0.3f) * gate + buzz) * env * 0.72f;
            });
        }
    }

    /// <summary>Уничтожает одноразовый объект звука после окончания клипа.</summary>
    public class SfxAutoDestroy : MonoBehaviour
    {
        float _life; // Сколько осталось жить.
        public static void AutoDestroy(GameObject go, float seconds) { if (go == null) return; SfxAutoDestroy d = go.AddComponent<SfxAutoDestroy>(); d._life = Mathf.Max(0.05f, seconds); } // Планируем удаление.
        void Update() { _life -= Time.unscaledDeltaTime; if (_life <= 0f) Destroy(gameObject); } // По таймеру удаляем.
    }
}
